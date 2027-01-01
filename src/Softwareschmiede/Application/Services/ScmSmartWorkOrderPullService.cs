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
    //
    // Eskalations-Semantik (Befundkorrektur W1/R3): Eskaliert wird die serverseitige permanente
    // Ablehnung des smarten Pull-Pfads als Ganzes — gleich ob sie den Pending-Abruf selbst, die
    // auftragsbezogenen Endpunkte (Release/Completion) oder die Protokollversion betrifft. Der
    // Level steigt höchstens einmal pro Zyklus (Mehrfachfehler eines Zyklus sind eine einzige
    // Eskalationsstufe). Ein erfolgreicher protokollkompatibler Pending-Abruf allein beweist die
    // Heilung NICHT, weil die Ablehnung auch ausschließlich die auftragsbezogenen Endpunkte
    // betreffen kann: Die Eskalation wird erst zurückgesetzt, wenn ein Zyklus mit gelingendem
    // Pending-Abruf vollständig ohne permanente Ablehnung endet. Zusätzlich heilt eine
    // Konfigurationskorrektur die Sperre sofort (Befund W2): Ändert sich der Verbindungs-
    // Fingerabdruck (Server-URL oder Smart-Token) oder wird der Modus deaktiviert und erneut
    // aktiviert, beginnt der nächste Versuch ohne Restwartezeit — der Anwender wartet nach
    // befolgter Handlungsanleitung nicht bis zu einer Stunde.
    private readonly object _escalationSync = new();
    private int _permanentFailureLevel;
    private DateTimeOffset _suspendedUntilUtc;
    private bool _escalationRaisedThisCycle;
    private bool _permanentFaultThisCycle;
    private bool _pendingSucceededThisCycle;
    private bool _errorReportedThisCycle;
    private string? _lastConnectionFingerprint;
    private bool _modeWasInactive;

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
            // Die Deaktivierung wird als solche registriert: Kehrt der Anwender in den smarten
            // Modus zurück, ist das eine bewusste Reaktivierungsgeste, die eine laufende
            // Eskalationssperre zurücksetzt (siehe unten).
            lock (_escalationSync)
            {
                _modeWasInactive = true;
            }
            return;
        }

        var runtimeStatus = scope.ServiceProvider.GetRequiredService<SmartOrchestrationRuntimeStatus>();
        var resolution = await ResolveConnectionAsync(settings, ct);

        // Konfigurationskorrektur- und Reaktivierungsheilung (W2): Der Eskalationszustand hängt
        // an der konkreten Verbindungskonfiguration. Hinterlegt oder ändert der Anwender das
        // Smart-Token, korrigiert er die Server-URL oder schaltet er den Modus aus und wieder
        // ein, endet die Sperre sofort — der nächste Takt versucht den Abruf ohne Restwartezeit.
        // Der Fingerabdruck ist ein reiner Speichervergleich und wird niemals protokolliert.
        lock (_escalationSync)
        {
            _escalationRaisedThisCycle = false;
            _permanentFaultThisCycle = false;
            _pendingSucceededThisCycle = false;
            _errorReportedThisCycle = false;

            var fingerprint = resolution.Fingerprint;
            var configurationChanged = !string.Equals(fingerprint, _lastConnectionFingerprint, StringComparison.Ordinal);
            _lastConnectionFingerprint = fingerprint;
            if ((configurationChanged || _modeWasInactive) && (_permanentFailureLevel > 0 || _suspendedUntilUtc != default))
            {
                logger.LogInformation("Die Eskalationssperre der smarten Arbeitsauftragsabholung wird wegen {Grund} zurückgesetzt; der nächste Versuch beginnt sofort.",
                    configurationChanged ? "einer geänderten Verbindungskonfiguration" : "der erneuten Aktivierung des Modus");
            }
            if (configurationChanged || _modeWasInactive)
            {
                _permanentFailureLevel = 0;
                _suspendedUntilUtc = default;
            }
            _modeWasInactive = false;

            // Eskalierte Behandlung permanenter Ablehnungen (AK3): Solange die Sperre läuft, wird
            // kein weiterer Server-Aufruf ausgelöst — die minütlichen Takte kehren ohne Netzaufruf
            // zurück. Die gemeldete Diagnose bleibt im Laufzeitstatus sichtbar (Deduplikation im
            // SmartOrchestrationRuntimeStatus), ohne den Server und das Protokoll zu fluten.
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
        if (resolution.Connection is null)
        {
            ReportCycleError(runtimeStatus,
                resolution.Error + " Es wird kein klassischer Pull-/Inbox-Fallback aktiviert.");
            return;
        }

        await PullNewOrdersAsync(scope, resolution.Connection, runtimeStatus, ct);

        // Zyklusabschluss der Eskalation (W1): Geheilt ist die Eskalation erst, wenn der
        // Pending-Abruf protokollkompatibel gelingt UND im gesamten Zyklus keine permanente
        // Ablehnung aufgetreten ist — der erfolgreiche Pending-Abruf allein beweist die Heilung
        // nicht, weil die Ablehnung ausschließlich die auftragsbezogenen Endpunkte betreffen kann.
        // Erst ein vollständig fehlerfreier Zyklus löscht auch den sichtbaren Fehlerzustand:
        // Ein erfolgreicher Pending-Abruf eines Folgebatches darf die im selben Zyklus gemeldete
        // auftragsbezogene Diagnose niemals wieder verdecken.
        var clearRuntimeError = false;
        lock (_escalationSync)
        {
            if (_pendingSucceededThisCycle && !_permanentFaultThisCycle
                && (_permanentFailureLevel != 0 || _suspendedUntilUtc != default))
            {
                _permanentFailureLevel = 0;
                _suspendedUntilUtc = default;
            }
            clearRuntimeError = _pendingSucceededThisCycle && !_errorReportedThisCycle;
        }
        if (clearRuntimeError)
        {
            runtimeStatus.Clear();
        }
    }

    /// <summary>Meldet einen Laufzeitfehler des aktuellen Zyklus und registriert ihn als
    /// zyklusinternen Fehler: Erst ein vollständig fehlerfreier Zyklus löscht den sichtbaren
    /// Zustand wieder — die Meldung eines Zyklus darf nicht durch den erfolgreichen
    /// Pending-Abruf eines späteren Batches desselben Zyklus verdeckt werden.</summary>
    private void ReportCycleError(SmartOrchestrationRuntimeStatus runtimeStatus, string message)
    {
        lock (_escalationSync)
        {
            _errorReportedThisCycle = true;
        }
        runtimeStatus.ReportError(message, _time.GetUtcNow());
    }

    private sealed record ConnectionResolution(ConnectionContext? Connection, string Error, string Fingerprint)
    {
        public static ConnectionResolution Success(ConnectionContext connection, string fingerprint) => new(connection, string.Empty, fingerprint);
        public static ConnectionResolution Failure(string error, string fingerprint) => new(null, error, fingerprint);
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
        // Der Verbindungs-Fingerabdruck dient ausschließlich dem Speichervergleich „hat der
        // Anwender die Konfiguration korrigiert?" (Eskalationsheilung W2). Er enthält das Token
        // und wird deshalb niemals protokolliert oder in Meldungen übernommen.
        var fingerprint = (enabled ? "1" : "0") + "\n" + (url ?? string.Empty) + "\n" + (token ?? string.Empty);
        if (!enabled || string.IsNullOrWhiteSpace(url))
        {
            return ConnectionResolution.Failure(
                "Die smarte Orchestrierung ist aktiv, aber die Verbindung zum Status-Server ist nicht vollständig konfiguriert oder ungültig.",
                fingerprint);
        }
        if (string.IsNullOrWhiteSpace(token))
        {
            return ConnectionResolution.Failure(
                "Die smarte Orchestrierung ist aktiv, aber es ist kein Token für die smarte Orchestrierung hinterlegt. Erstellen Sie in der Administration des Status-Servers einen Token mit der Consumer-Art „Smarte Orchestrierung“ — das ist die Zweck-Kennzeichnung des Tokens in der Server-Administration — (oder stellen Sie einen vorhandenen Token auf diese Art um) und hinterlegen Sie ihn im Abschnitt „Remote-Übersicht“ der Einstellungen im Feld „Token für die smarte Orchestrierung“. Ihr Relay-Token (Push und klassischer Abruf) bleibt davon unberührt.",
                fingerprint);
        }
        if (!RemoteStatusUrlParser.TryCreateScmWorkOrderApiBaseUrl(url, out var apiBaseUrl, out var error) || apiBaseUrl is null)
        {
            logger.LogWarning("Die Status-Server-URL kann nicht für die smarte SCM-Arbeitsauftragsabholung verwendet werden: {Error}", error);
            return ConnectionResolution.Failure(
                "Die smarte Orchestrierung ist aktiv, aber die hinterlegte Status-Server-URL kann für den Arbeitsauftrags-Abruf nicht verwendet werden: "
                + (error ?? "ungültige Adresse.")
                + " Korrigieren Sie die Server-URL im Abschnitt „Remote-Übersicht“ der Einstellungen.",
                fingerprint);
        }

        var instanceId = await settings.GetOrCreateRemoteStatusInstanceIdAsync(ct);
        return ConnectionResolution.Success(new ConnectionContext(apiBaseUrl, token, instanceId), fingerprint);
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
            // HTTP 404 ist auf den Einzelauftrags-Endpunkten ein normaler Fachfall (Auftrag nicht
            // mehr vorhanden) — auf dem Pending-Endpunkt selbst bedeutet es dagegen, dass die
            // Schnittstelle dort nicht existiert: falsche Server-URL, veralteter Server oder
            // Reverse-Proxy-Fehler. Das ist eine strukturell permanente Konstellation und wird
            // wie eine permanente Ablehnung eskaliert, statt endlos im Minutentakt zu hämmern.
            if (ScmWorkOrderPullErrorClassification.IsPermanentRejection(ex)
                || ex is ScmWorkOrderPullApiException { StatusCode: HttpStatusCode.NotFound })
            {
                ReportPermanentRejection(ex, runtimeStatus);
            }
            else
            {
                ReportCycleError(runtimeStatus,
                    "Der Status-Server für die smarte Orchestrierung ist derzeit nicht erreichbar (Netzwerk-/Verbindungsfehler oder vorübergehender Serverfehler). Der Abruf wird automatisch im Minutentakt wiederholt; es werden keine Ereignisse über den klassischen Pull-/Inbox-Weg geholt. Der übrige Betrieb der Anwendung bleibt davon unberührt.");
            }
            return false;
        }

        if (pending.ProtocolVersion != ScmWorkOrderPullProtocolVersion.Current)
        {
            logger.LogWarning("Die SCM-Arbeitsauftrags-Protokollversion {ServerVersion} des Servers wird von dieser App nicht unterstützt (erwartet: {ExpectedVersion}).",
                pending.ProtocolVersion, ScmWorkOrderPullProtocolVersion.Current);
            // Der Protokollversion-Mismatch ist faktisch ein permanenter Zustand: Er heilt nie
            // durch Wiederholung, sondern nur durch ein Update der Anwendung oder des Servers —
            // genau wie die Aktivierungsprobe ihn als permanent klassifiziert. Deshalb eskaliert
            // auch dieser Befund statt im Minutentakt Netzaufrufe zu erzeugen.
            var suspension = RegisterPermanentFault();
            var minutes = (int)Math.Round(suspension.TotalMinutes);
            ReportCycleError(runtimeStatus,
                $"Der Status-Server verwendet die nicht unterstützte Arbeitsauftrags-Protokollversion {pending.ProtocolVersion}. Die smarte Orchestrierung bleibt ohne klassischen Fallback offen gestört. Da eine Wiederholung ohne ein Update der Anwendung oder des Servers garantiert erneut scheitert, wird der Abruf nicht mehr im Minutentakt wiederholt, sondern in eskalierten Abständen erneut geprüft (aktuell ca. alle {minutes} Minuten, höchstens stündlich).");
            return false;
        }

        // Der Abruf selbst war erfolgreich und protokollkompatibel: Ein früherer Verbindungs- oder
        // Protokollfehler ist damit geschlossen. Die Eskalation wird hier bewusst NICHT
        // zurückgesetzt — sie endet erst am Zyklusende, wenn zusätzlich keine permanente
        // Ablehnung der auftragsbezogenen Endpunkte aufgetreten ist (W1). Fehler einzelner
        // Aufträge werden separat wieder gemeldet.
        lock (_escalationSync)
        {
            _pendingSucceededThisCycle = true;
        }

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
                            if (string.Equals(release.OrderStatus, "Failed", StringComparison.OrdinalIgnoreCase))
                                logger.LogWarning("Der smarte SCM-Arbeitsauftrag {OrderId} ist mit dieser Freigabe serverseitig terminal fehlgeschlagen; nach der Ursachenbehebung ist eine erneute Freigabe in der Server-Administration erforderlich.", order.OrderId);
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
                                ReportCycleError(runtimeStatus,
                                    "Die Freigabe eines nicht zuständigen smarten Arbeitsauftrags konnte nicht an den Status-Server übertragen werden. Der Lease-Ablauf übernimmt; ein klassischer Fallback bleibt deaktiviert.");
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
                                logger.LogDebug("Die Endmeldung des smarten SCM-Arbeitsauftrags {OrderId} wurde nicht angenommen: {Reason}", order.OrderId, ScmWorkOrderPullClient.SanitizeServerControlledText(completion.Reason));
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
                                ReportCycleError(runtimeStatus,
                                    "Die Endmeldung eines smarten Arbeitsauftrags konnte nicht an den Status-Server übertragen werden. Die idempotente Aufnahme verhindert Doppelverarbeitung; ein klassischer Fallback bleibt deaktiviert.");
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
                    ReportCycleError(runtimeStatus,
                        "Ein smarter Arbeitsauftrag konnte wegen eines Kommunikationsfehlers nicht verarbeitet werden. Der Server-Lease sorgt für eine erneute Zustellung; ein klassischer Pull-Fallback bleibt deaktiviert.");
                }
            }
        }

        return pending.Orders.Count != 0 && madeProgress;
    }

    /// <summary>Registriert einen permanenten Fehler des laufenden Zyklus und eskaliert den
    /// Wiederholungsrhythmus (AK3): Der Eskalationslevel steigt höchstens einmal pro Zyklus —
    /// mehrere permanente Fehler desselben Zyklus (z. B. mehrere scheiternde Endmeldungen eines
    /// Batches) sind eine einzige Eskalationsstufe, keine Mehrfachzählung. Die nächste eskalierte
    /// Sperre beginnt ab sofort, weil eine Wiederholung ohne Korrektur garantiert identisch
    /// scheitert.</summary>
    /// <returns>Die aktuell eskalierte Sperrzeit.</returns>
    private TimeSpan RegisterPermanentFault()
    {
        lock (_escalationSync)
        {
            _permanentFaultThisCycle = true;
            if (!_escalationRaisedThisCycle)
            {
                _escalationRaisedThisCycle = true;
                _permanentFailureLevel++;
            }
            var suspension = ComputeSuspension(_permanentFailureLevel);
            _suspendedUntilUtc = _time.GetUtcNow() + suspension;
            return suspension;
        }
    }

    /// <summary>Meldet eine permanente serverseitige Ablehnung mit konkreter Ursache und
    /// Handlungsanleitung (AK2) und eskaliert den Wiederholungsrhythmus (AK3) über
    /// <see cref="RegisterPermanentFault"/>. Das serverseitige Fehlerdetail stammt aus der
    /// Vertragsantwort, ist längenbegrenzt und kontrollzeichenbereinigt
    /// (<see cref="ScmWorkOrderPullClient"/>); <see cref="SmartOrchestrationRuntimeStatus.ReportError"/>
    /// redacted zusätzlich — die Relay-Tokens sind prozessweit im
    /// <see cref="Softwareschmiede.Infrastructure.Orchestration.OrchestrationSecretRedactor"/>
    /// registriert (siehe <see cref="RelayTokenCredentialResolution"/>).</summary>
    private void ReportPermanentRejection(Exception ex, SmartOrchestrationRuntimeStatus runtimeStatus)
    {
        var suspension = RegisterPermanentFault();

        const string consumerKindGuidance =
            "Handlungsempfehlung: Der hinterlegte Token für die smarte Orchestrierung ist auf dem Status-Server nicht für die Consumer-Art „Smarte Orchestrierung“ registriert — die „Consumer-Art“ ist die Zweck-Kennzeichnung eines Tokens in der Administration des Status-Servers. Öffnen Sie die Administration des Status-Servers und stellen Sie die Consumer-Art dieses Tokens auf „Smarte Orchestrierung“ um — oder erstellen Sie einen neuen Token dieser Art — und hinterlegen Sie ihn anschließend im Abschnitt „Remote-Übersicht“ der Einstellungen im Feld „Token für die smarte Orchestrierung“. Ihr Relay-Token (Push und klassischer Abruf) bleibt davon unberührt.";
        const string tokenRejectedGuidance =
            "Handlungsempfehlung: Das hinterlegte Token für die smarte Orchestrierung wurde vom Status-Server abgelehnt (ungültig oder widerrufen). Hinterlegen Sie im Abschnitt „Remote-Übersicht“ der Einstellungen im Feld „Token für die smarte Orchestrierung“ ein gültiges Token, das auf dem Server für die Consumer-Art „Smarte Orchestrierung“ registriert ist. Ihr Relay-Token (Push und klassischer Abruf) bleibt davon unberührt.";
        const string endpointMissingGuidance =
            "Handlungsempfehlung: Die Abruf-Schnittstelle für Arbeitsaufträge wurde auf dem Status-Server nicht gefunden. Prüfen Sie im Abschnitt „Remote-Übersicht“ der Einstellungen die Server-URL und stellen Sie sicher, dass der Status-Server aktuell ist — eine veraltete Server-Version oder eine falsche Adresse stellt diese Schnittstelle nicht bereit. Ihr Relay-Token (Push und klassischer Abruf) bleibt davon unberührt.";
        const string genericGuidance =
            "Handlungsempfehlung: Prüfen Sie die Konfiguration im Abschnitt „Remote-Übersicht“ der Einstellungen und die Registrierung des Tokens für die smarte Orchestrierung auf dem Status-Server. Ihr Relay-Token (Push und klassischer Abruf) bleibt davon unberührt.";

        var guidance = ex is ScmWorkOrderPullApiException apiException
            ? apiException.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => tokenRejectedGuidance,
                // 404 ist hier ausschließlich der Pending-Endpunkt selbst (die Einzelauftrags-404
                // wird vorab separat behandelt): Die Schnittstelle existiert auf diesem Server
                // nicht — falsche URL, veralteter Server oder Reverse-Proxy-Fehler.
                HttpStatusCode.NotFound => endpointMissingGuidance,
                // Der Vertragsbruch „consumerKind" ist die bekannte #586-Falle; ein anderes
                // BadRequest (z. B. Client-Vertragsfehler) erhält die generische Anleitung,
                // weil die Token-Umstellung dort nichts heilt.
                HttpStatusCode.BadRequest when ex.Message.Contains("consumerKind", StringComparison.OrdinalIgnoreCase) => consumerKindGuidance,
                _ => genericGuidance,
            }
            : genericGuidance;

        var minutes = (int)Math.Round(suspension.TotalMinutes);
        ReportCycleError(runtimeStatus,
            $"Der Status-Server lehnt den Abruf der smarten Orchestrierung dauerhaft ab — dies ist keine vorübergehende Störung: {ex.Message} "
            + guidance
            + $" Da eine Wiederholung ohne diese Korrektur garantiert erneut scheitert, wird der Abruf nicht mehr im Minutentakt wiederholt, sondern in eskalierten Abständen erneut geprüft (aktuell ca. alle {minutes} Minuten, höchstens stündlich). Korrigieren Sie das hinterlegte Token oder die Server-URL in den Einstellungen, wird der Abruf bereits beim nächsten Takt sofort erneut versucht; nach einer serverseitigen Korrektur spätestens nach Ablauf der aktuellen Wartezeit — der Zustand heilt ohne Neustart von selbst.");
    }
}
