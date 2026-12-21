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

    /// <summary>Obergrenze der eskalierten Wartezeit zwischen zwei Abrufversuchen nach
    /// permanenten Ablehnungen. Die Kappung ist zugleich der Heilungs-Probe-Rhythmus: Eine
    /// server-/konfigurationsseitig behobene Ursache wird spätestens nach dieser Zeit erkannt.</summary>
    private static readonly TimeSpan MaximumEscalatedSuspension = TimeSpan.FromMinutes(60);

    // Flüchtiger Eskalationszustand für permanente Ablehnungen (AK3): RunOnceAsync läuft im
    // PeriodicBackgroundService streng seriell; der Zustand wird dennoch unter Sperre geführt,
    // weil Tests direkt am selben Objekt lesen. Er überlebt bewusst keinen App-Neustart —
    // nach einem Neustart ist ein sofortiger erneuter Versuch sinnvoll (z. B. nach Korrektur).
    private readonly object _escalationSync = new();
    private int _permanentFailureLevel;
    private DateTimeOffset _suspendedUntilUtc;

    private sealed record ConnectionContext(Uri ApiBaseUrl, string RelayToken, string InstanceId);

    /// <summary>Die aktuell eskalierte Wartezeit nach permanenten Ablehnungen (Diagnose/Tests).</summary>
    internal TimeSpan CurrentEscalatedSuspension
    {
        get
        {
            lock (_escalationSync)
            {
                return ComputeSuspension(_permanentFailureLevel);
            }
        }
    }

    private static TimeSpan ComputeSuspension(int permanentFailureLevel)
    {
        if (permanentFailureLevel <= 0)
            return TimeSpan.Zero;
        var minutes = Math.Min(Math.Pow(2, permanentFailureLevel), MaximumEscalatedSuspension.TotalMinutes);
        return TimeSpan.FromMinutes(minutes);
    }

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

        // Eskalierte Behandlung permanenter Ablehnungen (AK3): Solange die Sperre läuft, wird
        // kein weiterer Server-Aufruf ausgelöst — die minütlichen Takte kehren ohne Netzaufruf
        // zurück. Die gemeldete Diagnose bleibt im Laufzeitstatus sichtbar (Deduplikation im
        // SmartOrchestrationRuntimeStatus), ohne den Server und das Protokoll zu fluten.
        lock (_escalationSync)
        {
            if (_permanentFailureLevel > 0 && _time.GetUtcNow() < _suspendedUntilUtc)
            {
                logger.LogDebug("Die smarte Arbeitsauftragsabholung ist nach permanenter Ablehnung noch bis {SuspendedUntilUtc} ausgesetzt.", _suspendedUntilUtc);
                return;
            }
        }

        // Der klassische Schalter „Aufgaben automatisch starten" (ScmMonitoringEnabled) ist eine
        // untergeordnete Option der klassischen Überwachung und im smarten Modus vollständig
        // ausgeblendet. Er darf den smarten Pfad niemals beeinflussen: Der Verarbeitungsmodus
        // ist die alleinige Steuerung — ein ausgeblendeter Schalter, der die Orchestrierung
        // still und ohne sichtbaren Fehlerzustand stoppt, wäre ein nicht korrigierbarer Totlauf.
        var runtimeStatus = scope.ServiceProvider.GetRequiredService<SmartOrchestrationRuntimeStatus>();
        var resolution = await ResolveConnectionAsync(settings, ct);
        if (resolution.Connection is null)
        {
            runtimeStatus.ReportError(
                resolution.Error + " Es wird kein klassischer Pull-/Inbox-Fallback aktiviert.",
                _time.GetUtcNow());
            return;
        }

        await PullNewOrdersAsync(scope, resolution.Connection, runtimeStatus, ct);
    }

    private sealed record ConnectionResolution(ConnectionContext? Connection, string Error)
    {
        public static ConnectionResolution Success(ConnectionContext connection) => new(connection, string.Empty);
        public static ConnectionResolution Failure(string error) => new(null, error);
    }

    private async Task<ConnectionResolution> ResolveConnectionAsync(AppSettingService settings, CancellationToken ct)
    {
        var enabled = await settings.GetRemoteStatusEnabledAsync(ct);
        var url = await settings.GetRemoteStatusUrlAsync(ct);
        // Zwei-Token-Modell (Schritt-3-Entscheidung 2026-12-22): Der smarte Pull verwendet
        // ausschließlich das dedizierte Smart-Token — niemals still das Haupttoken, damit
        // beide Modi jederzeit verlustfrei wechselbar bleiben und eine fehlende Hinterlegung
        // ehrlich als solche diagnostiziert wird statt als undurchsichtige Server-Ablehnung.
        var token = RelayTokenCredentialResolution.ResolveSmartOrchestrationToken(credentialStore);
        if (!enabled || string.IsNullOrWhiteSpace(url))
        {
            return ConnectionResolution.Failure(
                "Die smarte Orchestrierung ist aktiv, aber die Verbindung zum Status-Server ist nicht vollständig konfiguriert oder ungültig.");
        }
        if (string.IsNullOrWhiteSpace(token))
        {
            return ConnectionResolution.Failure(
                "Die smarte Orchestrierung ist aktiv, aber es ist kein Token für die smarte Orchestrierung hinterlegt. Erstellen Sie in der Administration des Status-Servers einen Token der Consumer-Art „Smarte Orchestrierung“ (oder stellen Sie einen vorhandenen Token auf diese Art um) und hinterlegen Sie ihn in den Remote-Status-Einstellungen im Feld „Token für die smarte Orchestrierung“.");
        }
        if (!RemoteStatusUrlParser.TryCreateScmWorkOrderApiBaseUrl(url, out var apiBaseUrl, out var error) || apiBaseUrl is null)
        {
            logger.LogWarning("Die Status-Server-URL kann nicht für die smarte SCM-Arbeitsauftragsabholung verwendet werden: {Error}", error);
            return ConnectionResolution.Failure(
                "Die smarte Orchestrierung ist aktiv, aber die Verbindung zum Status-Server ist nicht vollständig konfiguriert oder ungültig.");
        }

        var instanceId = await settings.GetOrCreateRemoteStatusInstanceIdAsync(ct);
        return ConnectionResolution.Success(new ConnectionContext(apiBaseUrl, token, instanceId));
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
        catch (Exception ex) when (ScmWorkOrderPullErrorClassification.IsPullCommunicationError(ex))
        {
            logger.LogWarning(ex, "Die offenen smarten SCM-Arbeitsaufträge konnten nicht vom Status-Server abgerufen werden.");
            if (ScmWorkOrderPullErrorClassification.IsPermanentRejection(ex))
            {
                ReportPermanentRejection(ex, runtimeStatus);
            }
            else
            {
                runtimeStatus.ReportError(
                    "Der Status-Server für die smarte Orchestrierung ist derzeit nicht erreichbar (Netzwerk-/Verbindungsfehler oder vorübergehender Serverfehler). Der Abruf wird automatisch im Minutentakt wiederholt; es werden keine Ereignisse über den klassischen Pull-/Inbox-Weg geholt.",
                    _time.GetUtcNow());
            }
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
        // Protokollfehler ist damit geschlossen — inklusive der Eskalation nach permanenten
        // Ablehnungen, deren Ursache offensichtlich behoben wurde (AK3-Heilungspfad).
        // Fehler einzelner Aufträge werden separat wieder gemeldet.
        lock (_escalationSync)
        {
            _permanentFailureLevel = 0;
            _suspendedUntilUtc = default;
        }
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
                        catch (Exception ex) when (ScmWorkOrderPullErrorClassification.IsPullCommunicationError(ex))
                        {
                            logger.LogWarning(ex, "Der nicht lokale smarte SCM-Arbeitsauftrag {OrderId} konnte nicht sofort freigegeben werden; der Lease-Ablauf übernimmt.", order.OrderId);
                            if (ScmWorkOrderPullErrorClassification.IsPermanentRejection(ex))
                            {
                                ReportPermanentRejection(ex, runtimeStatus);
                            }
                            else
                            {
                                runtimeStatus.ReportError(
                                    "Die Freigabe eines nicht zuständigen smarten Arbeitsauftrags konnte nicht an den Status-Server übertragen werden. Der Lease-Ablauf übernimmt; ein klassischer Fallback bleibt deaktiviert.",
                                    _time.GetUtcNow());
                            }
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
                        catch (Exception ex) when (ScmWorkOrderPullErrorClassification.IsPullCommunicationError(ex))
                        {
                            // Die Lease läuft aus; der Server holt den Auftrag erneut ab und
                            // die idempotente durable Aufnahme verhindert Doppelverarbeitung.
                            logger.LogWarning(ex, "Die Endmeldung des smarten SCM-Arbeitsauftrags {OrderId} konnte nicht übertragen werden; die Lease-Ablauf-Semantik übernimmt.", order.OrderId);
                            if (ScmWorkOrderPullErrorClassification.IsPermanentRejection(ex))
                            {
                                ReportPermanentRejection(ex, runtimeStatus);
                            }
                            else
                            {
                                runtimeStatus.ReportError(
                                    "Die Endmeldung eines smarten Arbeitsauftrags konnte nicht an den Status-Server übertragen werden. Die idempotente Aufnahme verhindert Doppelverarbeitung; ein klassischer Fallback bleibt deaktiviert.",
                                    _time.GetUtcNow());
                            }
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
            catch (Exception ex) when (ScmWorkOrderPullErrorClassification.IsPullCommunicationError(ex))
            {
                logger.LogWarning(ex, "Der smarte SCM-Arbeitsauftrag {OrderId} konnte wegen eines Kommunikationsfehlers nicht verarbeitet werden.", order.OrderId);
                if (ScmWorkOrderPullErrorClassification.IsPermanentRejection(ex))
                {
                    ReportPermanentRejection(ex, runtimeStatus);
                }
                else
                {
                    runtimeStatus.ReportError(
                        "Ein smarter Arbeitsauftrag konnte wegen eines Kommunikationsfehlers nicht verarbeitet werden. Der Server-Lease sorgt für eine erneute Zustellung; ein klassischer Pull-Fallback bleibt deaktiviert.",
                        _time.GetUtcNow());
                }
            }
        }

        return pending.Orders.Count != 0 && madeProgress;
    }

    /// <summary>Meldet eine permanente serverseitige Ablehnung mit konkreter Ursache und
    /// Handlungsanleitung (AK2) und eskaliert den Wiederholungsrhythmus (AK3): Die nächste
    /// eskalierte Sperre beginnt ab sofort, weil eine Wiederholung ohne Korrektur garantiert
    /// identisch scheitert. Das serverseitige Fehlerdetail stammt aus der Vertragsantwort und
    /// ist geheimnisfrei; <see cref="SmartOrchestrationRuntimeStatus.ReportError"/> redacted
    /// zusätzlich.</summary>
    private void ReportPermanentRejection(Exception ex, SmartOrchestrationRuntimeStatus runtimeStatus)
    {
        TimeSpan suspension;
        lock (_escalationSync)
        {
            _permanentFailureLevel++;
            suspension = ComputeSuspension(_permanentFailureLevel);
            _suspendedUntilUtc = _time.GetUtcNow() + suspension;
        }

        const string consumerKindGuidance =
            "Handlungsempfehlung: Der hinterlegte Token für die smarte Orchestrierung ist auf dem Status-Server nicht für die Consumer-Art „Smarte Orchestrierung“ registriert. Öffnen Sie die Administration des Status-Servers und stellen Sie die Consumer-Art dieses Tokens auf „Smarte Orchestrierung“ um — oder erstellen Sie einen neuen Token dieser Art und hinterlegen Sie ihn in den Remote-Status-Einstellungen im Feld „Token für die smarte Orchestrierung“. Das Haupt-Relay-Token (Push und klassischer Abruf) bleibt davon unberührt.";
        const string tokenRejectedGuidance =
            "Handlungsempfehlung: Das hinterlegte Token für die smarte Orchestrierung wurde vom Status-Server abgelehnt (ungültig oder widerrufen). Hinterlegen Sie in den Remote-Status-Einstellungen im Feld „Token für die smarte Orchestrierung“ ein gültiges Token, das auf dem Server für die Consumer-Art „Smarte Orchestrierung“ registriert ist.";
        const string genericGuidance =
            "Handlungsempfehlung: Prüfen Sie die Remote-Status-Konfiguration und die Registrierung des Tokens für die smarte Orchestrierung auf dem Status-Server.";

        var guidance = ex is ScmWorkOrderPullApiException apiException
            ? apiException.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => tokenRejectedGuidance,
                // Der Vertragsbruch „consumerKind" ist die bekannte #586-Falle; ein anderes
                // BadRequest (z. B. Client-Vertragsfehler) erhält die generische Anleitung,
                // weil die Token-Umstellung dort nichts heilt.
                HttpStatusCode.BadRequest when ex.Message.Contains("consumerKind", StringComparison.OrdinalIgnoreCase) => consumerKindGuidance,
                _ => genericGuidance,
            }
            : genericGuidance;

        var minutes = (int)Math.Round(suspension.TotalMinutes);
        runtimeStatus.ReportError(
            $"Der Status-Server lehnt den Abruf der smarten Orchestrierung dauerhaft ab — dies ist keine vorübergehende Störung: {ex.Message} "
            + guidance
            + $" Da eine Wiederholung ohne diese Korrektur garantiert erneut scheitert, wird der Abruf nicht mehr im Minutentakt wiederholt, sondern in eskalierten Abständen erneut geprüft (aktuell ca. alle {minutes} Minuten, höchstens stündlich). Nach der Korrektur heilt der Zustand ohne Neustart von selbst.",
            _time.GetUtcNow());
    }
}
