using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.Application.Services;

/// <summary>Hintergrunddienst für serverseitig gepufferte SCM-Arbeitsaufträge der Consumer-Art
/// <see cref="ScmWorkOrderConsumerKind.SmartOrchestration"/>. Er ist ausschließlich bei
/// gesetzter interner Aktivierung der smarten Orchestrierung (Schritt 6, noch nicht
/// UI-exponiert) aktiv und deklariert seine Consumer-Art bei Claim/Release/Completion
/// ausdrücklich. Die smarte Ingestion führt synchron zum Endstatus: <c>Completed</c> bei
/// durablem Commit oder deterministischer Policy-Verwerfung, <c>Failed</c> bei Fehlern vor
/// dem Commit oder unaufgelöster Mehrfachzuordnung und Release ausschließlich bei lokaler
/// Nichtzuständigkeit. Der klassische Pull-Dienst bleibt vollständig unverändert.</summary>
public sealed class ScmSmartWorkOrderPullService(
    IServiceScopeFactory scopes,
    TimeProvider time,
    IOptions<ScmEventOptions> options,
    ScmEventStartupGate startup,
    ScmWorkOrderPullClient client,
    ICredentialStore credentialStore,
    ILogger<ScmSmartWorkOrderPullService> logger)
    : PeriodicBackgroundService(options.Value.PollInterval, time, logger, "Smarte SCM-Arbeitsauftragsabholung fehlgeschlagen.")
{
    private readonly TimeProvider _time = time;

    private const int MaxPendingOrders = 10;
    private const int LeaseDurationSeconds = 180;

    private sealed record ConnectionContext(Uri ApiBaseUrl, string RelayToken, string InstanceId);

    /// <inheritdoc/>
    public override async Task RunOnceAsync(CancellationToken ct = default)
    {
        await startup.WaitAsync(ct);
        using var scope = scopes.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        if (await settings.GetScmProcessingModeAsync(ct) != ScmProcessingMode.SmartOrchestration)
        {
            return;
        }

        // Der klassische Schalter „Aufgaben automatisch starten" (ScmMonitoringEnabled) ist eine
        // untergeordnete Option der klassischen Überwachung und im smarten Modus vollständig
        // ausgeblendet. Er darf den smarten Pfad niemals beeinflussen: Der Verarbeitungsmodus
        // ist die alleinige Steuerung — ein ausgeblendeter Schalter, der die Orchestrierung
        // still und ohne sichtbaren Fehlerzustand stoppt, wäre ein nicht korrigierbarer Totlauf.
        var runtimeStatus = scope.ServiceProvider.GetRequiredService<SmartOrchestrationRuntimeStatus>();
        var connection = await ResolveConnectionAsync(settings, ct);
        if (connection is null)
        {
            runtimeStatus.ReportError(
                "Die smarte Orchestrierung ist aktiv, aber die Verbindung zum Status-Server ist nicht vollständig konfiguriert oder ungültig. Es wird kein klassischer Pull-/Inbox-Fallback aktiviert.",
                _time.GetUtcNow());
            return;
        }

        await PullNewOrdersAsync(scope, connection, runtimeStatus, ct);
    }

    private async Task<ConnectionContext?> ResolveConnectionAsync(AppSettingService settings, CancellationToken ct)
    {
        var enabled = await settings.GetRemoteStatusEnabledAsync(ct);
        var url = await settings.GetRemoteStatusUrlAsync(ct);
        var token = credentialStore.GetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget);
        if (!enabled || string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(token))
            return null;
        if (!RemoteStatusUrlParser.TryCreateScmWorkOrderApiBaseUrl(url, out var apiBaseUrl, out var error) || apiBaseUrl is null)
        {
            logger.LogWarning("Die Status-Server-URL kann nicht für die smarte SCM-Arbeitsauftragsabholung verwendet werden: {Error}", error);
            return null;
        }

        var instanceId = await settings.GetOrCreateRemoteStatusInstanceIdAsync(ct);
        return new ConnectionContext(apiBaseUrl, token, instanceId);
    }

    private async Task PullNewOrdersAsync(IServiceScope scope, ConnectionContext connection, SmartOrchestrationRuntimeStatus runtimeStatus, CancellationToken ct)
    {
        while (await PullNewOrderBatchAsync(scope, connection, runtimeStatus, ct).ConfigureAwait(false))
        {
        }
    }

    private async Task<bool> PullNewOrderBatchAsync(IServiceScope scope, ConnectionContext connection, SmartOrchestrationRuntimeStatus runtimeStatus, CancellationToken ct)
    {
        var madeProgress = false;
        ScmWorkOrderPendingResponse pending;
        try
        {
            pending = await client.GetPendingAsync(connection.ApiBaseUrl, connection.RelayToken,
                MaxPendingOrders, ScmWorkOrderConsumerKind.SmartOrchestration, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (IsTransientCommunicationError(ex))
        {
            logger.LogWarning(ex, "Die offenen smarten SCM-Arbeitsaufträge konnten nicht vom Status-Server abgerufen werden.");
            runtimeStatus.ReportError(
                "Der Status-Server für die smarte Orchestrierung ist derzeit nicht erreichbar oder lehnt die Anfrage ab. Es werden keine Ereignisse über den klassischen Pull-/Inbox-Weg geholt.",
                _time.GetUtcNow());
            return false;
        }

        if (pending.ProtocolVersion != ScmWorkOrderPullProtocolVersion.Current)
        {
            logger.LogWarning("Die SCM-Arbeitsauftrags-Protokollversion {ServerVersion} des Servers wird von dieser App nicht unterstützt (erwartet: {ExpectedVersion}).",
                pending.ProtocolVersion, ScmWorkOrderPullProtocolVersion.Current);
            runtimeStatus.ReportError(
                $"Der Status-Server verwendet die nicht unterstützte Arbeitsauftrags-Protokollversion {pending.ProtocolVersion}. Die smarte Orchestrierung bleibt ohne klassischen Fallback offen gestört.",
                _time.GetUtcNow());
            return false;
        }

        // Der Abruf selbst war erfolgreich und protokollkompatibel: Ein früherer Verbindungs- oder
        // Protokollfehler ist damit geschlossen. Fehler einzelner Aufträge werden separat wieder gemeldet.
        runtimeStatus.Clear();

        foreach (var order in pending.Orders)
        {
            try
            {
                var claim = await client.ClaimAsync(connection.ApiBaseUrl, connection.RelayToken,
                    order.OrderId, connection.InstanceId, LeaseDurationSeconds, ScmWorkOrderConsumerKind.SmartOrchestration, ct);
                if (!claim.Claimed)
                {
                    logger.LogDebug("Die Reservierung des smarten SCM-Arbeitsauftrags {OrderId} wurde von einer anderen Instanz gewonnen.", order.OrderId);
                    continue;
                }

                var claimedOrder = claim.Order ?? order;
                SmartIngestionResult result;
                try
                {
                    var ingestion = scope.ServiceProvider.GetRequiredService<SmartOrchestrationIngestionService>();
                    result = await ingestion.IngestAsync(claimedOrder, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Die smarte Aufnahme des SCM-Arbeitsauftrags {OrderId} ist fehlgeschlagen.", order.OrderId);
                    result = new SmartIngestionResult(SmartIngestionOutcome.Failed, null,
                        "Aufnahme in den projektbezogenen Ereignisspeicher fehlgeschlagen: " + ex.GetType().Name);
                }

                switch (result.Outcome)
                {
                    case SmartIngestionOutcome.NotApplicable:
                        // Ausschließlich lokale Nichtzuständigkeit: Freigabe, damit eine andere
                        // Instanz zuständig sein kann. Bei transientem Fehler übernimmt der
                        // kurze Server-Lease-Ablauf.
                        try
                        {
                            var release = await client.ReleaseAsync(connection.ApiBaseUrl, connection.RelayToken,
                                order.OrderId, connection.InstanceId, ScmWorkOrderConsumerKind.SmartOrchestration, ct);
                            logger.LogDebug("Der nicht lokale smarte SCM-Arbeitsauftrag {OrderId} wurde wieder freigegeben (Released={Released}).", order.OrderId, release.Released);
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch (Exception ex) when (IsTransientCommunicationError(ex))
                        {
                            logger.LogWarning(ex, "Der nicht lokale smarte SCM-Arbeitsauftrag {OrderId} konnte nicht sofort freigegeben werden; der Lease-Ablauf übernimmt.", order.OrderId);
                            runtimeStatus.ReportError(
                                "Die Freigabe eines nicht zuständigen smarten Arbeitsauftrags konnte nicht an den Status-Server übertragen werden. Der Lease-Ablauf übernimmt; ein klassischer Fallback bleibt deaktiviert.",
                                _time.GetUtcNow());
                        }
                        break;

                    case SmartIngestionOutcome.Completed:
                    case SmartIngestionOutcome.Failed:
                        // Die Endmeldung erfolgt unmittelbar nach der synchronen Aufnahme:
                        // Completed bereits bei durablem Commit bzw. protokollierter
                        // Policy-Verwerfung — nicht erst bei Batch-Zustellung oder Turn-Ende.
                        try
                        {
                            var completion = await client.CompleteAsync(connection.ApiBaseUrl, connection.RelayToken,
                                order.OrderId, connection.InstanceId,
                                result.Outcome == SmartIngestionOutcome.Completed ? ScmWorkOrderCompletionKind.Completed : ScmWorkOrderCompletionKind.Failed,
                                result.Error, ScmWorkOrderConsumerKind.SmartOrchestration, ct);
                            if (!completion.Accepted)
                                logger.LogDebug("Die Endmeldung des smarten SCM-Arbeitsauftrags {OrderId} wurde nicht angenommen: {Reason}", order.OrderId, completion.Reason);
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch (Exception ex) when (IsTransientCommunicationError(ex))
                        {
                            // Die Lease läuft aus; der Server holt den Auftrag erneut ab und
                            // die idempotente durable Aufnahme verhindert Doppelverarbeitung.
                            logger.LogWarning(ex, "Die Endmeldung des smarten SCM-Arbeitsauftrags {OrderId} konnte nicht übertragen werden; die Lease-Ablauf-Semantik übernimmt.", order.OrderId);
                            runtimeStatus.ReportError(
                                "Die Endmeldung eines smarten Arbeitsauftrags konnte nicht an den Status-Server übertragen werden. Die idempotente Aufnahme verhindert Doppelverarbeitung; ein klassischer Fallback bleibt deaktiviert.",
                                _time.GetUtcNow());
                        }

                        if (result.Outcome == SmartIngestionOutcome.Completed && result.ProjectId is Guid projectId && !result.PolicyRejected && !result.ProjectDisabled)
                        {
                            try
                            {
                                var manager = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationSessionManager>();
                                await manager.NotifyEventIngestedAsync(projectId, ct);
                            }
                            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                            catch (Exception ex)
                            {
                                // Der durable Speicher trägt die Verlustfreiheit: Schlägt die
                                // Benachrichtigung fehl, holt die periodische Wiederherstellung
                                // bzw. der nächste Scan die Zustellung nach.
                                logger.LogWarning(ex, "Der Orchestrierungs-Session-Manager für Projekt {ProjektId} konnte nicht benachrichtigt werden.", projectId);
                            }
                        }

                        madeProgress = true;
                        break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ScmWorkOrderPullApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                logger.LogDebug("Der smarte SCM-Arbeitsauftrag {OrderId} ist auf dem Status-Server nicht mehr vorhanden und wird übersprungen.", order.OrderId);
            }
            catch (Exception ex) when (IsTransientCommunicationError(ex))
            {
                logger.LogWarning(ex, "Der smarte SCM-Arbeitsauftrag {OrderId} konnte wegen eines Kommunikationsfehlers nicht verarbeitet werden.", order.OrderId);
                runtimeStatus.ReportError(
                    "Ein smarter Arbeitsauftrag konnte wegen eines Kommunikationsfehlers nicht verarbeitet werden. Der Server-Lease sorgt für eine erneute Zustellung; ein klassischer Pull-Fallback bleibt deaktiviert.",
                    _time.GetUtcNow());
            }
        }

        return pending.Orders.Count != 0 && madeProgress;
    }

    private static bool IsTransientCommunicationError(Exception ex)
        => ex is HttpRequestException or ScmWorkOrderPullApiException or TaskCanceledException;
}
