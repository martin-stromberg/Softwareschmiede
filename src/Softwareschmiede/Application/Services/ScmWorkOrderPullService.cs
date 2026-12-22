using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.Application.Services;

/// <summary>Ergänzender Hintergrunddienst der Softwareschmiede für serverseitig gepufferte
/// SCM-Arbeitsaufträge. Er beansprucht Aufträge über die atomare Server-Lease, überführt nur das
/// generische SCM-Modell in den bestehenden Ereigniskern und meldet anschließend ausschließlich
/// den groben Endstatus zurück. Der flüchtige In-Memory-Claim-Zustand ist bewusst keine zweite,
/// persistente Verarbeitungspipeline: Nach einem Absturz übernimmt der Lease-Ablauf des Servers.</summary>
public sealed class ScmWorkOrderPullService(
    IServiceScopeFactory scopes,
    TimeProvider time,
    IOptions<ScmEventOptions> options,
    ScmEventStartupGate startup,
    ScmWorkOrderPullClient client,
    ICredentialStore credentialStore,
    ILogger<ScmWorkOrderPullService> logger)
    : PeriodicBackgroundService(options.Value.PollInterval, time, logger, "SCM-Arbeitsauftragsabholung fehlgeschlagen.")
{
    private const int MaxPendingOrders = 10;
    private const int LeaseDurationSeconds = 180;

    private readonly Dictionary<Guid, TrackedWorkOrder> _tracked = [];

    private sealed class TrackedWorkOrder(Guid orderId, string eventKey, Guid? eventId, string? ingestionError)
    {
        public Guid OrderId { get; } = orderId;
        public string EventKey { get; } = eventKey;
        public Guid? EventId { get; } = eventId;
        public string? IngestionError { get; } = ingestionError;
    }

    private sealed record ConnectionContext(Uri ApiBaseUrl, string RelayToken, string InstanceId);

    /// <inheritdoc/>
    public override async Task RunOnceAsync(CancellationToken ct = default)
    {
        await startup.WaitAsync(ct);
        using var scope = scopes.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        if (!await settings.GetScmMonitoringEnabledAsync(ct))
        {
            logger.LogDebug("SCM-Arbeitsauftragsabholung ist mit der SCM-Ereignisüberwachung deaktiviert; Durchlauf wird übersprungen.");
            return;
        }
        if (await settings.GetScmProcessingModeAsync(ct) == ScmProcessingMode.SmartOrchestration)
        {
            // Harter Modus-Ausschluss: Die Consumer-Trennung bleibt serverseitig führend, aber
            // bereits die lokale klassische Consumer-Deklaration darf im smarten Modus nicht
            // stattfinden — auch nicht als Verfügbarkeits-Fallback.
            logger.LogDebug("Der Verarbeitungsmodus „Smarte Orchestrierung“ ist aktiv; die klassische SCM-Arbeitsauftragsabholung wird hart übersprungen.");
            return;
        }

        var connection = await ResolveConnectionAsync(settings, ct);
        if (connection is null)
            return;

        await RefreshTrackedOrdersAsync(scope, connection, ct);
        await PullNewOrdersAsync(scope, connection, ct);
        // Die Aufnahme endet nicht in einer eigenen Warteschlange: Neu aufgenommene Ereignisse
        // werden unmittelbar demselben Orchestrator angeboten, der auch die bisherigen
        // Pull-/Inbox-Ereignisse zustellt. Der periodische Dispatch bleibt zusätzlich bestehen.
        await scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>().DispatchDueEventsAsync(ct);
    }

    private async Task<ConnectionContext?> ResolveConnectionAsync(AppSettingService settings, CancellationToken ct)
    {
        var enabled = await settings.GetRemoteStatusEnabledAsync(ct);
        var url = await settings.GetRemoteStatusUrlAsync(ct);
        var token = RelayTokenCredentialResolution.ResolveMainToken(credentialStore);
        if (!enabled || string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(token))
            return null;
        if (!RemoteStatusUrlParser.TryCreateScmWorkOrderApiBaseUrl(url, out var apiBaseUrl, out var error) || apiBaseUrl is null)
        {
            logger.LogWarning("Die Status-Server-URL kann nicht für die SCM-Arbeitsauftragsabholung verwendet werden: {Error}", error);
            return null;
        }
        var instanceId = await settings.GetOrCreateRemoteStatusInstanceIdAsync(ct);
        return new ConnectionContext(apiBaseUrl, token, instanceId);
    }

    private async Task RefreshTrackedOrdersAsync(IServiceScope scope, ConnectionContext connection, CancellationToken ct)
    {
        foreach (var tracked in _tracked.Values.ToArray())
        {
            try
            {
                var outcome = await DetermineOutcomeAsync(scope, tracked, ct);
                if (outcome is null)
                {
                    var renewal = await client.ClaimAsync(connection.ApiBaseUrl, connection.RelayToken,
                        tracked.OrderId, connection.InstanceId, LeaseDurationSeconds, ct);
                    if (!renewal.Claimed)
                    {
                        _tracked.Remove(tracked.OrderId);
                        logger.LogDebug("Die Lease des SCM-Arbeitsauftrags {OrderId} ist verloren oder abgelaufen; die führende Server-Instanz übernimmt.", tracked.OrderId);
                    }
                    continue;
                }

                var completion = await client.CompleteAsync(connection.ApiBaseUrl, connection.RelayToken,
                    tracked.OrderId, connection.InstanceId, outcome.Value.Kind, outcome.Value.Error, ct);
                // Auch eine abgelehnte Endmeldung entfernt den lokalen Zustand: Der Server hat die
                // Lease dann bereits einer anderen Instanz gegeben oder den Auftrag abgeschlossen.
                if (!completion.Accepted)
                    logger.LogDebug("Die Endmeldung des SCM-Arbeitsauftrags {OrderId} wurde nicht angenommen: {Reason}", tracked.OrderId, ScmWorkOrderPullClient.SanitizeServerControlledText(completion.Reason));
                _tracked.Remove(tracked.OrderId);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ScmWorkOrderPullApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // Ein vom Server nicht mehr geführter Auftrag kann niemals mehr abgeschlossen
                // werden (z. B. nach Retention). Den flüchtigen Claim-Zustand nicht weitertragen.
                _tracked.Remove(tracked.OrderId);
                logger.LogDebug("Der SCM-Arbeitsauftrag {OrderId} ist auf dem Status-Server nicht mehr vorhanden; der flüchtige Nachführzustand wird verworfen.", tracked.OrderId);
            }
            catch (Exception ex) when (ScmWorkOrderPullErrorClassification.IsPullCommunicationError(ex))
            {
                logger.LogWarning(ex, "Der Status-Server ist für die Nachführung des SCM-Arbeitsauftrags {OrderId} vorübergehend nicht erreichbar.", tracked.OrderId);
            }
        }
    }

    private async Task<(ScmWorkOrderCompletionKind Kind, string? Error)?> DetermineOutcomeAsync(
        IServiceScope scope, TrackedWorkOrder tracked, CancellationToken ct)
    {
        if (tracked.IngestionError is not null)
            return (ScmWorkOrderCompletionKind.Failed, tracked.IngestionError);

        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var state = await db.ScmIncomingEvents.AsNoTracking()
            .Where(x => x.EventKey == tracked.EventKey)
            .Select(x => new { x.Status, x.NextAttemptUtc, x.ErrorCode, x.Reason })
            .FirstOrDefaultAsync(ct);
        // Kein Kernereignis bedeutet hier: Die Beobachtung wurde vollständig geprüft und
        // validierungsseitig als nicht auslösend verworfen (ein vorhandenes Ereignis wäre über
        // denselben EventKey gefunden worden; eine fehlerhafte Aufgabenauflösung läge bereits
        // als IngestionError vor). Das ist eine abgeschlossene Filterentscheidung, kein Serverfehler.
        if (state is null)
            return (ScmWorkOrderCompletionKind.Completed, null);
        if (state.Status == ScmIncomingEventStatus.Verarbeitet)
            return (ScmWorkOrderCompletionKind.Completed, null);
        var hardStopped = state.Status == ScmIncomingEventStatus.Wartend && state.NextAttemptUtc == long.MaxValue;
        if (state.Status is ScmIncomingEventStatus.Abgebrochen
                or ScmIncomingEventStatus.VerarbeitungUngeklärt
                or ScmIncomingEventStatus.ZustellungUngewiss
            || hardStopped)
        {
            var detail = state.Reason ?? state.ErrorCode ?? "keine weitere Diagnose vorhanden";
            return (ScmWorkOrderCompletionKind.Failed,
                $"Das SCM-Ereignis endete im Status {state.Status}: {detail}");
        }
        return null;
    }

    private async Task PullNewOrdersAsync(IServiceScope scope, ConnectionContext connection, CancellationToken ct)
    {
        // Start- und Periodikabgleich leeren den aktuell sichtbaren Server-Puffer vollständig,
        // statt nach jeweils zehn Aufträgen eine Minute zu warten. Eine erneute Abfrage ist
        // sicher, weil erfolgreich geclaimte Aufträge bis zu ihrer Endmeldung eine aktive
        // Server-Lease besitzen und daher nicht erneut angeboten werden. Die Schleife endet
        // zusätzlich, wenn eine Seite keinen Fortschritt erzeugt (z. B. ausschließlich nicht
        // lokale Repositories oder verlorene Claims) — sonst könnten sofort wieder freigegebene
        // Aufträge dieselbe Instanz endlos beschäftigen.
        while (await PullNewOrderBatchAsync(scope, connection, ct).ConfigureAwait(false))
        {
        }
    }

    private async Task<bool> PullNewOrderBatchAsync(IServiceScope scope, ConnectionContext connection, CancellationToken ct)
    {
        var madeProgress = false;
        ScmWorkOrderPendingResponse pending;
        try
        {
            pending = await client.GetPendingAsync(connection.ApiBaseUrl, connection.RelayToken, MaxPendingOrders, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ScmWorkOrderPullErrorClassification.IsPullCommunicationError(ex))
        {
            logger.LogWarning(ex, "Die offenen SCM-Arbeitsaufträge konnten nicht vom Status-Server abgerufen werden.");
            return false;
        }

        if (pending.ProtocolVersion != ScmWorkOrderPullProtocolVersion.Current)
        {
            logger.LogWarning("Die SCM-Arbeitsauftrags-Protokollversion {ServerVersion} des Servers wird von dieser App nicht unterstützt (erwartet: {ExpectedVersion}).",
                pending.ProtocolVersion, ScmWorkOrderPullProtocolVersion.Current);
            return false;
        }

        foreach (var order in pending.Orders)
        {
            if (_tracked.ContainsKey(order.OrderId))
                continue;
            try
            {
                var claim = await client.ClaimAsync(connection.ApiBaseUrl, connection.RelayToken,
                    order.OrderId, connection.InstanceId, LeaseDurationSeconds, ct);
                if (!claim.Claimed)
                {
                    logger.LogDebug("Die Reservierung des SCM-Arbeitsauftrags {OrderId} wurde von einer anderen Instanz gewonnen.", order.OrderId);
                    continue;
                }

                var claimedOrder = claim.Order ?? order;
                var eventKey = claimedOrder.Event.EventKey;
                ScmWorkOrderIngestionResult result;
                try
                {
                    var ingestion = scope.ServiceProvider.GetRequiredService<ScmWorkOrderEventIngestionService>();
                    result = await ingestion.IngestAsync(claimedOrder, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Die Aufnahme des SCM-Arbeitsauftrags {OrderId} in den generischen Ereigniskern ist fehlgeschlagen.", order.OrderId);
                    _tracked[order.OrderId] = new TrackedWorkOrder(order.OrderId, eventKey, null,
                        "Aufnahme in den generischen Ereigniskern fehlgeschlagen: " + ex.Message);
                    madeProgress = true;
                    continue;
                }

                if (result.Kind == ScmWorkOrderIngestionKind.NotApplicable)
                {
                    try
                    {
                        var release = await client.ReleaseAsync(connection.ApiBaseUrl, connection.RelayToken,
                            order.OrderId, connection.InstanceId, ct);
                        logger.LogDebug("Der nicht lokale SCM-Arbeitsauftrag {OrderId} wurde wieder freigegeben (Released={Released}).", order.OrderId, release.Released);
                        if (string.Equals(release.OrderStatus, "Failed", StringComparison.OrdinalIgnoreCase))
                            logger.LogWarning("Der SCM-Arbeitsauftrag {OrderId} ist mit dieser Freigabe serverseitig terminal fehlgeschlagen; nach der Ursachenbehebung ist eine erneute Freigabe in der Server-Administration erforderlich.", order.OrderId);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception ex) when (ScmWorkOrderPullErrorClassification.IsPullCommunicationError(ex))
                    {
                        // Ohne persistenten Claim-Zustand ist auch dieser Fehler unkritisch:
                        // Die kurze Server-Lease läuft aus und der Auftrag wird erneut abholbar.
                        logger.LogWarning(ex, "Der nicht lokale SCM-Arbeitsauftrag {OrderId} konnte nicht sofort freigegeben werden; der Lease-Ablauf übernimmt.", order.OrderId);
                    }
                    continue;
                }

                _tracked[order.OrderId] = new TrackedWorkOrder(order.OrderId, eventKey, result.EventId, result.ProcessingError);
                madeProgress = true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ScmWorkOrderPullApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                logger.LogDebug("Der SCM-Arbeitsauftrag {OrderId} ist auf dem Status-Server nicht mehr vorhanden und wird übersprungen.", order.OrderId);
            }
            catch (Exception ex) when (ScmWorkOrderPullErrorClassification.IsPullCommunicationError(ex))
            {
                logger.LogWarning(ex, "Der SCM-Arbeitsauftrag {OrderId} konnte wegen eines Kommunikationsfehlers nicht verarbeitet werden.", order.OrderId);
            }
        }

        return pending.Orders.Count != 0 && madeProgress;
    }
}
