using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

/// <summary>Ergebnis der Aktivierungsprüfung des smarten Verarbeitungsmodus.</summary>
/// <param name="Allowed">Ob alle Voraussetzungen erfüllt sind.</param>
/// <param name="Reasons">Alle festgestellten verständlichen Verweigerungsgründe.</param>
/// <param name="CertificationCheckId">Geheimnisfreie strukturierte Prüfpunkt-ID der fehlgeschlagenen
/// Plugin-Kompatibilitätsprobe, sofern die Verweigerung aus der Zertifizierung stammt; bei anderen
/// Gate-Gründen <see langword="null"/>. Die ID ist reine Support-/Diagnoseinformation und gehört
/// nicht in die primäre Anwendermeldung.</param>
public sealed record SmartOrchestrationActivationGateResult(bool Allowed, IReadOnlyList<string> Reasons, string? CertificationCheckId = null)
{
    /// <summary>Erfolgreiches Gating.</summary>
    public static SmartOrchestrationActivationGateResult Success { get; } = new(true, []);
}

/// <summary>Ergebnis eines angefragten Verarbeitungsmoduswechsels.</summary>
/// <param name="Succeeded">Ob der Zielmodus wirksam persistiert wurde.</param>
/// <param name="PreviousMode">Der vorher wirksame Modus.</param>
/// <param name="EffectiveMode">Der nach dem Vorgang wirksame Modus.</param>
/// <param name="Reasons">Verweigerungsgründe bei <see cref="Succeeded"/> <see langword="false"/>.</param>
/// <param name="ControlledCompletionStarted">Ob ein kontrollierter Orchestrierungsabschluss eingeleitet wurde.</param>
/// <param name="CertificationCheckId">Geheimnisfreie strukturierte Prüfpunkt-ID der fehlgeschlagenen
/// Plugin-Kompatibilitätsprobe, sofern die Verweigerung aus der Zertifizierung stammt; sonst
/// <see langword="null"/>. Die ID ist reine Support-/Diagnoseinformation und gehört nicht in die
/// primäre Anwendermeldung.</param>
public sealed record ScmProcessingModeChangeResult(
    bool Succeeded,
    ScmProcessingMode PreviousMode,
    ScmProcessingMode EffectiveMode,
    IReadOnlyList<string> Reasons,
    bool ControlledCompletionStarted,
    string? CertificationCheckId = null);

/// <summary>Phase eines mehrstufigen Verarbeitungsmodus-/Pluginwechsels. Die Meldung dient
/// ausschließlich der ehrlichen UI-Zustandsführung (z. B. Ende der abbruchbaren
/// Kompatibilitätsprobe, Beginn der nicht mehr abbruchbaren Terminierungsphase); sie ist keine
/// zusätzliche Fachlogik und verändert den fail-closed Übergang selbst nicht.</summary>
public enum ScmProcessingModeChangePhase
{
    /// <summary>Die Gate-Validierung (inkl. etwaiger Kompatibilitätsprobe) ist erfolgreich
    /// abgeschlossen; nun beginnt die koordinierte Beendigung der bisherigen Sessions mit
    /// anschließendem atomarem Schreiben und Wiederanstoß. Ab diesem Punkt ist der Wechsel
    /// nicht mehr über die Probe-Abbruchschaltfläche abbrechbar.</summary>
    PluginSwitchTermination,

    /// <summary>Die billigen Gate-Vorprüfungen sind ohne Verweigerung abgeschlossen und die
    /// eigentliche Plugin-Kompatibilitätsprobe startet jetzt. Erst ab dieser Meldung darf die
    /// Oberfläche den Probe-Wartezustand samt Abbruchschaltfläche zeigen — vorher liegt eine
    /// neutrale Aktivierungsprüfung vor, bei der eine frühe Verweigerung die Probe aus
    /// Zeitersparnis gar nicht erst startet.</summary>
    CertificationProbeStarted,
}

/// <summary>Zentraler Fachdienst des globalen Verarbeitungsmodus. Er kapselt die Persistenz,
/// das fail-closed smarte Aktivierungs-Gating und den expliziten Übergangspfad. Der Dienst ist
/// bewusst die einzige produktive Schreibstelle für den Modus, damit Moduswert, Watermark und
/// kontrollierter Orchestrierungsabschluss nicht auseinanderlaufen.</summary>
public sealed class ScmProcessingModeService(
    SoftwareschmiedeDbContext db,
    AppSettingService settings,
    IGitHubAppAdminService gitHubAppAdminService,
    IOrchestrationPluginCertificationService certificationService,
    ProjectOrchestrationSessionManager sessionManager,
    TimeProvider timeProvider,
    ILogger<ScmProcessingModeService> logger,
    ScmProcessingModeTransitionLock transitionLock,
    ISmartOrchestrationPullProbe pullProbe,
    ICredentialStore? credentialStore = null)
{
    /// <summary>Liest den aktuell wirksamen Verarbeitungsmodus.</summary>
    public Task<ScmProcessingMode> GetModeAsync(CancellationToken ct = default)
        => settings.GetScmProcessingModeAsync(ct);

    /// <summary>Prüft sämtliche verbindlichen Aktivierungsvoraussetzungen der smarten
    /// Orchestrierung und sammelt alle zutreffenden Gründe statt nur den ersten.</summary>
    /// <param name="pluginId">Die angefragte Plugin-Auswahl.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <param name="devinExecutablePathOverride">Noch nicht persistierter Zielwert der
    /// Devin-Executable-Konfiguration aus demselben Speichervorgang; <see langword="null"/>
    /// bedeutet kein Override (persistierter Stand). Ein nicht-leerer Wert ersetzt die persistierte
    /// Konfiguration für die Probe, eine leere Zeichenfolge steht für die automatische Auflösung.</param>
    /// <param name="probePhaseProgress">Optionale Phasenrückmeldung: Unmittelbar vor dem
    /// tatsächlichen Start der teuren Plugin-Kompatibilitätsprobe wird
    /// <see cref="ScmProcessingModeChangePhase.CertificationProbeStarted"/> gemeldet — niemals
    /// früher, damit die Oberfläche die vorgeschalteten billigen Vorprüfungen nicht schon als
    /// laufende Probe darstellt.</param>
    public async Task<SmartOrchestrationActivationGateResult> ValidateSmartActivationAsync(
        string? pluginId,
        CancellationToken ct = default,
        string? devinExecutablePathOverride = null,
        IProgress<ScmProcessingModeChangePhase>? probePhaseProgress = null)
    {
        var reasons = new List<string>();

        var status = await gitHubAppAdminService.GetStatusAsync(ct).ConfigureAwait(false);
        if (!status.Success || status.Value is null)
        {
            reasons.Add("Die GitHub-App-Anbindung kann nicht bestätigt werden: "
                + (status.ErrorMessage ?? "Der Status-Server ist nicht erreichbar oder die Anfrage wurde abgelehnt.")
                + " Schließen Sie die GitHub-App-Einrichtung vollständig ab und prüfen Sie die Remote-Status-Verbindung.");
        }
        else if (!status.Value.IsComplete)
        {
            reasons.Add("Die GitHub-App-Anbindung ist noch nicht vollständig eingerichtet. "
                + $"Vollständig: {status.Value.CompleteCount} von {status.Value.TotalCount}; unvollständig: {status.Value.IncompleteCount}. "
                + "Öffnen Sie „GitHub-App einrichten…“ und vervollständigen Sie die Anbindung inklusive Private Key und Webhook Secret.");
        }

        var migration = await gitHubAppAdminService.GetMigrationDiagnosticsAsync(ct).ConfigureAwait(false);
        if (!migration.Success || migration.Value is null)
        {
            reasons.Add("Die Rechte- und Webhook-Migrationsdiagnose der GitHub-App kann nicht bestätigt werden: "
                + (migration.ErrorMessage ?? "Der Status-Server ist nicht erreichbar oder die Anfrage wurde abgelehnt.")
                + " Die smarte Orchestrierung wird erst nach einer erfolgreichen Diagnose aktiviert.");
        }
        else
        {
            var configured = migration.Value.Connections.Where(x => x.IsConfigured).ToArray();
            if (configured.Length == 0)
            {
                reasons.Add("Es existiert keine vollständig konfigurierte GitHub-App-Anbindung, für die die Rechte- und Webhook-Migration geprüft werden könnte.");
            }
            else
            {
                foreach (var connection in configured)
                {
                    if (!string.IsNullOrWhiteSpace(connection.MetadataError))
                    {
                        reasons.Add($"Die GitHub-Metadaten der Anbindung „{connection.Name}“ können nicht geprüft werden: {connection.MetadataError} Wiederholen Sie die Diagnose, sobald GitHub erreichbar ist.");
                    }
                    if (connection.RequiresMigration)
                    {
                        var missing = connection.EventTypes
                            .SelectMany(x => x.MissingRequirements.Select(requirement => x.EventType + ": " + requirement))
                            .Distinct(StringComparer.Ordinal)
                            .ToArray();
                        var detail = missing.Length == 0 ? string.Empty : " Fehlend: " + string.Join("; ", missing) + ".";
                        reasons.Add($"Die Anbindung „{connection.Name}“ ist noch nicht für alle erweiterten Ereignisse migriert.{detail} Migrieren Sie Berechtigungen und Webhook-Abonnements in GitHub und prüfen Sie die Diagnose erneut.");
                    }
                    else
                    {
                        var missing = connection.EventTypes
                            .SelectMany(x => x.MissingRequirements.Select(requirement => x.EventType + ": " + requirement))
                            .Distinct(StringComparer.Ordinal)
                            .ToArray();
                        if (missing.Length > 0)
                        {
                            reasons.Add($"Die Anbindung „{connection.Name}“ meldet fehlende Webhook-/Berechtigungsvoraussetzungen: {string.Join("; ", missing)}.");
                        }
                    }
                }
            }
        }

        var conflictCount = await db.GitRepositories.AsNoTracking()
            .CountAsync(x => x.UniquenessConflict, ct).ConfigureAwait(false);
        if (conflictCount > 0)
        {
            reasons.Add($"Es bestehen {conflictCount} unaufgelöste Repository-Mehrfachzuordnungen. Lösen Sie die Konflikte in der Projektverwaltung, indem jede Repository-Adresse nur noch genau einem Projekt zugeordnet ist.");
        }

        // End-to-End-Probe der Abholfähigkeit (AK1 des Projekt-Schritts „Zuverlässiger Abruf"):
        // Ohne nachgewiesenen Abruf der Pending-Schnittstelle mit deklarierter Consumer-Art darf
        // die Aktivierung niemals als erfolgreich gemeldet werden — genau das war die
        // Zertifizierungslücke des Issues #586. Die Probe ist ein einzelner lesender,
        // seitenefektfreier HTTP-Abruf und damit um Größenordnungen billiger als die
        // Plugin-Kompatibilitätsprobe; sie läuft daher vor dieser, aber nur wenn die billigen
        // Vorprüfungen nicht bereits verweigern. Eine permanente Ablehnung (Token falsch
        // registriert/widerrufen) wie eine nicht nachweisbare Abholfähigkeit (Server nicht
        // erreichbar) verweigern fail-closed — ein „Aktivieren auf Verdacht" wäre die
        // Fortsetzung der Lücke unter neuem Namen.
        if (reasons.Count == 0)
        {
            SmartOrchestrationPullProbeResult pullProbeResult;
            try
            {
                pullProbeResult = await pullProbe.ProbeAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                // Eine nicht auswertbare Probe darf niemals stillschweigend als Erfolg gelten:
                // Sie wird wie eine nicht nachweisbare Abholfähigkeit behandelt.
                logger.LogWarning(ex, "Der Probe-Abruf der smarten Arbeitsaufträge ist mit einem nicht klassifizierbaren Fehler fehlgeschlagen.");
                pullProbeResult = new SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome.TransientFailure, ex.GetType().Name);
            }

            switch (pullProbeResult.Outcome)
            {
                case SmartOrchestrationPullProbeOutcome.Success:
                    break;
                case SmartOrchestrationPullProbeOutcome.NotConfigured:
                    // Das Detail der Probe benennt bereits die konkret fehlende Konfiguration
                    // (Server-URL, Aktivierung oder Smart-Token) — der Schlusssatz wiederholt
                    // bewusst keine Einzelteile, damit er nicht irritiert, wenn z. B. nur das
                    // Smart-Token fehlt.
                    reasons.Add("Die Abholfähigkeit der Ereignisse kann nicht geprüft werden, weil die Verbindung zum Status-Server nicht vollständig konfiguriert ist: "
                        + pullProbeResult.Detail
                        + " Ergänzen Sie die benannte Konfiguration im Abschnitt „Remote-Übersicht“ der Einstellungen — die smarte Orchestrierung wird ohne nachgewiesene Abholfähigkeit nicht aktiviert.");
                    break;
                case SmartOrchestrationPullProbeOutcome.PermanentFailure:
                    reasons.Add("Der Probe-Abruf der Ereignisse wurde vom Status-Server dauerhaft abgelehnt — die smarte Orchestrierung könnte in dieser Konfiguration kein einziges Ereignis abholen: "
                        + pullProbeResult.Detail
                        + "\nHandlungsempfehlung:"
                        + "\n1. Öffnen Sie die Administration des Status-Servers."
                        + "\n2. Prüfen Sie dort die Registrierung des hinterlegten Tokens für die smarte Orchestrierung: Seine „Consumer-Art“ — das ist die Zweck-Kennzeichnung des Tokens in der Server-Administration — muss „Smarte Orchestrierung“ sein. Stellen Sie die Art um oder erstellen Sie einen neuen Token dieser Art."
                        + "\n3. Hinterlegen Sie das Token in den Einstellungen im Abschnitt „Remote-Übersicht“ im Feld „Token für die smarte Orchestrierung“."
                        + "\n4. Aktivieren Sie die smarte Orchestrierung anschließend erneut."
                        + "\nIhr Relay-Token (Push und klassischer Abruf) bleibt davon unberührt.");
                    break;
                default:
                    reasons.Add("Die Abholfähigkeit der Ereignisse kann derzeit nicht nachgewiesen werden, weil der Status-Server nicht erreichbar ist oder mit einem vorübergehenden Fehler antwortet. "
                        + "Damit die Aktivierung niemals einen funktional toten Abruf als Erfolg meldet, wird sie erst nach einem gelingenden Probe-Abruf wirksam — versuchen Sie es später erneut, sobald der Server erreichbar ist.");
                    break;
            }
        }

        // Die teure Plugin-Kompatibilitätsprobe (beim Devin-Plugin bis zu ca. 3 Minuten) läuft
        // nur, wenn die billigen Gate-Vorprüfungen die Aktivierung nicht bereits verweigern:
        // Steht die Verweigerung durch GitHub-App-Status, Migrationsdiagnose, Repository-
        // Mehrfachzuordnungen oder die Pull-Abholfähigkeitsprobe bereits fest, wird die Probe
        // fail-closed übersprungen, statt die Anwenderin minutenlang auf ein ohnehin
        // verweigertes Ergebnis warten zu lassen. Das ist bewusst geändertes Verhalten: Die
        // Gründe-Vollständigkeit über die Probe hinweg wird zugunsten der sofortigen, ehrlichen
        // Verweigerung aufgegeben.
        OrchestrationPluginCertificationResult? certification = null;
        if (reasons.Count == 0)
        {
            // Erst hier — unmittelbar vor dem tatsächlichen Start der teuren Pluginprobe — darf
            // die Oberfläche den Probe-Wartezustand samt Abbruchschaltfläche zeigen. Die
            // vorgeschalteten billigen Vorprüfungen sind keine Probe und eine frühe Verweigerung
            // startet die Probe aus Zeitersparnis gar nicht.
            probePhaseProgress?.Report(ScmProcessingModeChangePhase.CertificationProbeStarted);
            if (devinExecutablePathOverride is not null && string.Equals(pluginId, "devin-acp", StringComparison.Ordinal))
            {
                // Der im selben Speichervorgang editierte, noch nicht persistierte Devin-Pfad
                // muss die Probe bestimmen — niemals der alte persistierte Stand. Kann der
                // Zertifizierungsdienst den Override nicht entgegennehmen, wird fail-closed
                // verweigert statt still gegen den falschen Pfad zu prüfen.
                if (certificationService is IOrchestrationPluginCertificationDevinOverride overrideCapable)
                {
                    certification = await overrideCapable.ValidateDevinWithExecutableOverrideAsync(devinExecutablePathOverride, ct).ConfigureAwait(false);
                }
                else
                {
                    certification = new OrchestrationPluginCertificationResult(false,
                        "Die Devin-Executable wurde in diesem Speichervorgang geändert, aber der Zertifizierungsdienst kann den noch ungespeicherten Pfad nicht prüfen. Speichern Sie zuerst im klassischen Modus und aktivieren Sie die smarte Orchestrierung danach erneut.",
                        CheckId: "devin-override-unsupported");
                }
            }
            else
            {
                certification = await certificationService.ValidateAsync(pluginId, ct).ConfigureAwait(false);
            }
            if (!certification.IsCertified)
            {
                reasons.Add(certification.Reason ?? "Das ausgewählte Orchestrierungs-Plugin besitzt keine gültige aktuelle Zertifizierung.");
            }
        }

        if (reasons.Count == 0)
            return SmartOrchestrationActivationGateResult.Success;

        // Die strukturierte Prüfpunkt-ID der Zertifizierung ist reine Support-/Diagnoseinformation:
        // Sie wird hier geheimnisfrei ins Protokoll geführt und als eigenes Feld transportiert,
        // aber niemals in die primären Anwendergründe gemischt.
        string? certificationCheckId = null;
        if (certification is { IsCertified: false } && !string.IsNullOrWhiteSpace(certification.CheckId))
        {
            certificationCheckId = certification.CheckId;
            logger.LogInformation("Die Plugin-Kompatibilitätsprobe ist am Prüfpunkt '{Pruefpunkt}' fehlgeschlagen.", certificationCheckId);
        }

        return new SmartOrchestrationActivationGateResult(false, reasons.Select(reason => OrchestrationSecretRedactor.Redact(reason)).ToArray(), certificationCheckId);
    }

    /// <summary>Wechselt den globalen Verarbeitungsmodus kontrolliert. Smarte Aktivierung ist
    /// fail-closed; beim Wechsel zurück in die klassische Überwachung werden Modus und
    /// Umschalt-Watermark in einem Commit persistiert und anschließend der kontrollierte
    /// Orchestrierungsabschluss eingeleitet.</summary>
    /// <param name="targetMode">Der angefragte Zielmodus.</param>
    /// <param name="orchestrationPluginId">Die angefragte Orchestrierungs-Plugin-Auswahl;
    /// <see langword="null"/>/leer steht für die Standardauswahl.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <param name="phaseProgress">Optionale Phasenrückmeldung für die UI-Zustandsführung.
    /// Meldungen erfolgen synchron im Übergangspfad, nachdem die jeweilige Vorphase verbindlich
    /// abgeschlossen ist; sie schaffen keine zusätzliche Probe und keinen zusätzlichen Abbruchpunkt.</param>
    /// <param name="gateCancellationToken">Zusätzliches Abbruchtoken, das ausschließlich der
    /// Aktivierungs-Gate-/Probephase gilt (explizite UI-Aktion `Probe abbrechen`). Es wird nur
    /// innerhalb der Gate-Validierung beobachtet — auch während der vorgeschalteten billigen
    /// Vorprüfungen, bevor die teure Probe überhaupt startet. Nach dem verbindlichen
    /// Gate-Erfolg hat es keinerlei Wirkung mehr: Der atomare Pluginwechsel (koordinierte
    /// Beendigung, Schreiben der Zielauswahl, Wiederanstoß) kann über dieses Token niemals
    /// halb abgebrochen werden.</param>
    /// <param name="devinExecutablePathOverride">Noch nicht persistierter Zielwert der
    /// Devin-Executable-Konfiguration aus demselben Speichervorgang; <see langword="null"/>
    /// bedeutet kein Override (die Pfadkonfiguration wird in diesem Vorgang nicht geändert).
    /// Weicht der Wert vom persistierten Stand ab und zielt der Vorgang auf das Devin-Plugin,
    /// ist das Gate auch dann erforderlich, wenn Modus und Plugin unverändert bleiben — die
    /// künftig wirksame Installation ist sonst nicht die geprüfte.</param>
    public async Task<ScmProcessingModeChangeResult> ChangeModeAsync(
        ScmProcessingMode targetMode,
        string? orchestrationPluginId = null,
        IProgress<ScmProcessingModeChangePhase>? phaseProgress = null,
        CancellationToken ct = default,
        CancellationToken gateCancellationToken = default,
        string? devinExecutablePathOverride = null)
    {
        if (!Enum.IsDefined(targetMode))
            throw new ArgumentOutOfRangeException(nameof(targetMode), targetMode, "Unbekannter Verarbeitungsmodus.");

        // Prozessweite Serialisierung: Modus- und Pluginwechsel sind mehrstufige Übergänge
        // (Gating, Terminierung, atomares Schreiben, Wiederaufnahme) und dürfen auch aus
        // unterschiedlichen DI-Scopes niemals gleichzeitig laufen.
        using var transitionGuard = await transitionLock.AcquireAsync(ct).ConfigureAwait(false);

        var previous = await settings.GetScmProcessingModeAsync(ct).ConfigureAwait(false);
        var pluginId = string.IsNullOrWhiteSpace(orchestrationPluginId)
            ? AppSettingService.DefaultOrchestrationPluginId
            : orchestrationPluginId.Trim();

        if (targetMode == ScmProcessingMode.SmartOrchestration)
        {
            // Eine neue Aktivierung oder ein Pluginwechsel wird vollständig geprüft. Bleibt der
            // bereits wirksame smarte Modus unverändert, blockiert ein vorübergehender Serverausfall
            // nicht das Speichern unabhängiger Einstellungen; der offene Laufzeitfehler wird separat sichtbar.
            var persistedPluginId = await settings.GetScmOrchestrationPluginIdAsync(ct).ConfigureAwait(false);
            var devinExecutablePathChanged = false;
            var persistedDevinExecutablePath = string.Empty;
            var requiresGate = previous != ScmProcessingMode.SmartOrchestration
                || !string.Equals(persistedPluginId, pluginId, StringComparison.Ordinal);
            if (devinExecutablePathOverride is not null
                && string.Equals(pluginId, "devin-acp", StringComparison.Ordinal))
            {
                // Reine Pfadänderung im bereits wirksamen smarten Devin-Modus: Die künftig
                // wirksame Installation ist nicht die zuletzt geprüfte, also muss das Gate
                // erneut laufen — diesmal zwingend gegen den Zielpfad (Override). Kann der
                // persistierte Stand nicht gelesen werden, wird fail-closed als Änderung
                // behandelt: Eine unnötige Probe ist harmlos, eine fehlende ist es nicht.
                var persistedDevinExecutablePathUnreadable = credentialStore is null;
                persistedDevinExecutablePath = credentialStore?.GetCredential(DevinNativeExecutableResolver.ConfiguredExecutablePathSettingKey) ?? string.Empty;
                devinExecutablePathChanged = persistedDevinExecutablePathUnreadable
                    || !string.Equals(persistedDevinExecutablePath, devinExecutablePathOverride, StringComparison.Ordinal);
                requiresGate = requiresGate || devinExecutablePathChanged;
            }
            if (requiresGate)
            {
                // Frühverweigerung vor dem kostspieligen Probestart: Eine geänderte Executable
                // kann ohne CredentialStore niemals atomar mit der Session-Erneuerung persistiert
                // werden (PersistTargetDevinExecutablePath würde nach der bis zu dreiminütigen
                // Probe unausweichlich scheitern). Die Konstellation ist produktiv nicht
                // erreichbar, weil der Store in der DI stets registriert ist; fail-closed gehört
                // die Verweigerung dennoch vor das Gate statt hinter die Probe.
                if (devinExecutablePathChanged && credentialStore is null)
                {
                    const string earlyReason = "Die geänderte Devin-Executable kann ohne zugänglichen Zugangsdatenspeicher nicht verbindlich gespeichert werden. Die Änderung wurde daher vor der Aktivierungsprobe verweigert; der bisherige Betrieb bleibt unverändert.";
                    logger.LogWarning("Die Aktivierung der smarten Orchestrierung wurde vor der Probe verweigert, weil der CredentialStore für die geänderte Devin-Executable nicht verfügbar ist.");
                    return new ScmProcessingModeChangeResult(false, previous, previous, [earlyReason], false);
                }
                // Das gate-eigene Zusatztoken gilt ausschließlich dieser Validierungsphase: Ein
                // vor dem Probestart angeforderter Abbruch wirkt bereits während der billigen
                // Vorprüfungen; nach dem verbindlichen Gate-Erfolg wird das Token nicht mehr
                // weitergegeben und kann den atomaren Pluginwechsel nicht mehr erreichen.
                using var gateLinkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, gateCancellationToken);
                var gate = await ValidateSmartActivationAsync(pluginId, gateLinkedCancellation.Token, devinExecutablePathOverride, phaseProgress).ConfigureAwait(false);
                // Defense-in-depth unmittelbar am Phasenübergang: Selbst wenn eine einzelne
                // Vorprüfung oder ein Cache-Treffer den Abbruch nicht kooperativ beobachtet hat,
                // darf ein bereits angeforderter Gate-/Probe-Abbruch niemals in den atomaren
                // Pluginwechsel übergehen.
                gateLinkedCancellation.Token.ThrowIfCancellationRequested();
                if (!gate.Allowed)
                {
                    logger.LogInformation("Die Aktivierung der smarten Orchestrierung wurde verweigert: {Gruende}", string.Join(" | ", gate.Reasons));
                    return new ScmProcessingModeChangeResult(false, previous, previous, gate.Reasons, false, gate.CertificationCheckId);
                }
            }

            void PersistTargetDevinExecutablePath()
            {
                if (!devinExecutablePathChanged)
                    return;
                if (credentialStore is null)
                    throw new InvalidOperationException("Die geänderte Devin-Executable kann ohne CredentialStore nicht atomar mit der Session-Erneuerung wirksam werden.");
                credentialStore.SetCredential(
                    DevinNativeExecutableResolver.ConfiguredExecutablePathSettingKey,
                    devinExecutablePathOverride!);
            }

            void RestorePreviousDevinExecutablePath()
            {
                if (!devinExecutablePathChanged || credentialStore is null)
                    return;
                credentialStore.SetCredential(
                    DevinNativeExecutableResolver.ConfiguredExecutablePathSettingKey,
                    persistedDevinExecutablePath);
            }

            var pluginSwitchRequired = previous == ScmProcessingMode.SmartOrchestration
                && (!string.Equals(persistedPluginId, pluginId, StringComparison.Ordinal) || devinExecutablePathChanged);
            if (pluginSwitchRequired)
            {
                // Variante B im bereits aktiven smarten Modus: erst die koordinierte Beendigung
                // aller alten Sessions (kein Parallelbetrieb), dann das atomare Schreiben der
                // Zielauswahl, danach die deterministische zweistufige Wiederaufnahme. Bei einem
                // Fehlschlag der Beendigung bleibt die Auswahl unverändert; der Manager hat den
                // aktiven Rollback-Wiederanstoß unter der alten Auswahl bereits ausgeführt.
                // Die Phasenmeldung steht bewusst erst hier: Die Gate-Validierung inklusive
                // etwaiger Kompatibilitätsprobe ist an dieser Stelle verbindlich erfolgreich
                // abgeschlossen, sodass die UI die abbruchbare Probefase verlassen und in den
                // nicht mehr abbruchbaren Übergangszustand wechseln kann — unabhängig davon,
                // ob das Ziel-Plugin selbst eine Probe erforderte.
                phaseProgress?.Report(ScmProcessingModeChangePhase.PluginSwitchTermination);
                var begin = await sessionManager.BeginPluginSwitchAsync(
                    pluginId,
                    ct,
                    restartSessionsUsingTargetPlugin: devinExecutablePathChanged).ConfigureAwait(false);
                if (!begin.Success)
                {
                    logger.LogWarning("Der Pluginwechsel auf '{ZielPlugin}' wurde abgebrochen, ohne die Auswahl zu ändern: {Gruende}", pluginId, string.Join(" | ", begin.FailureReasons));
                    return new ScmProcessingModeChangeResult(false, previous, previous, begin.FailureReasons, false);
                }

                var executablePathWritten = false;
                try
                {
                    // Die Executable ist Teil der wirksamen Startkonfiguration und muss vor dem
                    // Commit/Wiederanstoß persistiert sein; sonst würden die erneuerten Sessions
                    // weiterhin mit dem alten Prozessbild starten. Bei einem Fehlschlag des
                    // anschließenden atomaren Modus-/Plugin-Schreibens wird der alte Pfad wieder
                    // hergestellt, bevor der reguläre Session-Rollback läuft.
                    PersistTargetDevinExecutablePath();
                    executablePathWritten = devinExecutablePathChanged;
                    await settings.SetSettingsAsync(new Dictionary<string, string?>
                    {
                        [AppSettingService.ScmOrchestrationPluginKey] = pluginId,
                        [AppSettingService.ScmProcessingModeKey] = ((int)ScmProcessingMode.SmartOrchestration).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    }, ct).ConfigureAwait(false);
                }
                catch
                {
                    if (executablePathWritten)
                    {
                        try { RestorePreviousDevinExecutablePath(); }
                        catch (Exception restoreEx) { logger.LogError(restoreEx, "Der vorherige Devin-Executable-Pfad konnte nach dem fehlgeschlagenen Modus-/Plugin-Schreiben nicht wiederhergestellt werden."); }
                    }
                    // Das atomare Schreiben ist fehlgeschlagen: Die alte Auswahl bleibt wirksam;
                    // beendete Projekte werden unter ihr wieder angestoßen (aktiver Rollback).
                    await sessionManager.RollbackPluginSwitchAsync(CancellationToken.None).ConfigureAwait(false);
                    throw;
                }

                await sessionManager.CommitPluginSwitchAsync(ct).ConfigureAwait(false);
                logger.LogInformation("Der Orchestrierungs-Pluginwechsel auf '{ZielPlugin}' wurde abgeschlossen (Terminierung, atomare Auswahl, Wiederaufnahme).", pluginId);
                return new ScmProcessingModeChangeResult(true, previous, ScmProcessingMode.SmartOrchestration, [], false);
            }

            var executablePathWrittenForActivation = false;
            try
            {
                // Auch bei der Erstaktivierung ist die Executable Teil desselben wirksamen
                // Konfigurationsstands: Sie wird vor dem Modus-Commit geschrieben, damit kein
                // früher erster Hoststart noch die alte Auflösung verwenden kann.
                PersistTargetDevinExecutablePath();
                executablePathWrittenForActivation = devinExecutablePathChanged;
                await settings.SetSettingsAsync(new Dictionary<string, string?>
                {
                    [AppSettingService.ScmOrchestrationPluginKey] = pluginId,
                    [AppSettingService.ScmProcessingModeKey] = ((int)ScmProcessingMode.SmartOrchestration).ToString(System.Globalization.CultureInfo.InvariantCulture),
                }, ct).ConfigureAwait(false);
            }
            catch
            {
                if (executablePathWrittenForActivation)
                {
                    try { RestorePreviousDevinExecutablePath(); }
                    catch (Exception restoreEx) { logger.LogError(restoreEx, "Der vorherige Devin-Executable-Pfad konnte nach dem fehlgeschlagenen Aktivierungsschreiben nicht wiederhergestellt werden."); }
                }
                throw;
            }
            return new ScmProcessingModeChangeResult(true, previous, ScmProcessingMode.SmartOrchestration, [], false);
        }

        var transitionStarted = false;
        if (previous == ScmProcessingMode.SmartOrchestration)
        {
            var watermark = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
            await settings.SetSettingsAsync(new Dictionary<string, string?>
            {
                [AppSettingService.ScmClassicResumeWatermarkUtcKey] = watermark.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [AppSettingService.ScmProcessingModeKey] = ((int)ScmProcessingMode.ClassicMonitoring).ToString(System.Globalization.CultureInfo.InvariantCulture),
                [AppSettingService.ScmOrchestrationPluginKey] = pluginId,
            }, ct).ConfigureAwait(false);
            // Konsistenzschritt nach dem atomaren Commit: Modus und Watermark sind ab hier
            // verbindlich persistiert. Ein Aufrufer-Abbruch in genau diesem Fenster darf den Beginn
            // des kontrollierten Abschlusses nicht mehr verhindern — sonst stünde der Modus auf
            // klassisch, ohne dass der Abschluss je eingeleitet würde (Halb-Übergang). Deshalb
            // läuft dieser Schritt bewusst mit CancellationToken.None. Verbleibendes Restrisiko:
            // Ein harter Infrastrukturfehler des Abschlusses selbst (z. B. Datenbank nicht
            // erreichbar) kann den Beginn weiterhin verhindern; er wird hier sichtbar protokolliert,
            // eine vollständige Recovery-Architektur dafür ist bewusst nicht Teil dieses Schritts.
            try
            {
                await sessionManager.BeginControlledCompletionAsync(CancellationToken.None).ConfigureAwait(false);
                transitionStarted = true;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Der kontrollierte Orchestrierungsabschluss konnte nach dem persistierten Moduswechsel auf klassische Überwachung nicht eingeleitet werden (Watermark {Watermark}). Der Modus ist dennoch verbindlich klassisch; der Abschlusszustand muss über den Neustart-Rescan oder einen erneuten Wechsel nachgeholt werden.", watermark);
            }
            logger.LogInformation("Der Verarbeitungsmodus wurde von smarter Orchestrierung auf klassische Überwachung gewechselt; kontrollierter Abschluss wurde eingeleitet (Watermark {Watermark}).", watermark);
        }
        else
        {
            await settings.SetSettingsAsync(new Dictionary<string, string?>
            {
                [AppSettingService.ScmProcessingModeKey] = ((int)ScmProcessingMode.ClassicMonitoring).ToString(System.Globalization.CultureInfo.InvariantCulture),
                [AppSettingService.ScmOrchestrationPluginKey] = pluginId,
            }, ct).ConfigureAwait(false);
        }

        return new ScmProcessingModeChangeResult(true, previous, ScmProcessingMode.ClassicMonitoring, [], transitionStarted);
    }

    /// <summary>Der exakte fachliche Anzeigetext eines persistenten Orchestrierungs-Übergangszustands.</summary>
    public static string GetTransitionStateText(ProjectOrchestrationTransitionState state)
        => state switch
        {
            ProjectOrchestrationTransitionState.None => string.Empty,
            ProjectOrchestrationTransitionState.Completing => "Orchestrierungs-Sessions werden kontrolliert abgeschlossen — Sie müssen nichts tun.",
            _ => string.Empty,
        };
}
