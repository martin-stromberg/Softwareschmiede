using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

/// <summary>Ergebnis der Aktivierungsprüfung des smarten Verarbeitungsmodus.</summary>
/// <param name="Allowed">Ob alle Voraussetzungen erfüllt sind.</param>
/// <param name="Reasons">Alle festgestellten verständlichen Verweigerungsgründe.</param>
public sealed record SmartOrchestrationActivationGateResult(bool Allowed, IReadOnlyList<string> Reasons)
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
public sealed record ScmProcessingModeChangeResult(
    bool Succeeded,
    ScmProcessingMode PreviousMode,
    ScmProcessingMode EffectiveMode,
    IReadOnlyList<string> Reasons,
    bool ControlledCompletionStarted);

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
    ScmProcessingModeTransitionLock transitionLock)
{
    /// <summary>Liest den aktuell wirksamen Verarbeitungsmodus.</summary>
    public Task<ScmProcessingMode> GetModeAsync(CancellationToken ct = default)
        => settings.GetScmProcessingModeAsync(ct);

    /// <summary>Prüft sämtliche verbindlichen Aktivierungsvoraussetzungen der smarten
    /// Orchestrierung und sammelt alle zutreffenden Gründe statt nur den ersten.</summary>
    public async Task<SmartOrchestrationActivationGateResult> ValidateSmartActivationAsync(
        string? pluginId,
        CancellationToken ct = default)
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

        var certification = await certificationService.ValidateAsync(pluginId, ct).ConfigureAwait(false);
        if (!certification.IsCertified)
        {
            reasons.Add(certification.Reason ?? "Das ausgewählte Orchestrierungs-Plugin besitzt keine gültige aktuelle Zertifizierung.");
        }

        return reasons.Count == 0
            ? SmartOrchestrationActivationGateResult.Success
            : new SmartOrchestrationActivationGateResult(false, reasons.Select(reason => OrchestrationSecretRedactor.Redact(reason)).ToArray());
    }

    /// <summary>Wechselt den globalen Verarbeitungsmodus kontrolliert. Smarte Aktivierung ist
    /// fail-closed; beim Wechsel zurück in die klassische Überwachung werden Modus und
    /// Umschalt-Watermark in einem Commit persistiert und anschließend der kontrollierte
    /// Orchestrierungsabschluss eingeleitet.</summary>
    public async Task<ScmProcessingModeChangeResult> ChangeModeAsync(
        ScmProcessingMode targetMode,
        string? orchestrationPluginId = null,
        CancellationToken ct = default)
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
            var requiresGate = previous != ScmProcessingMode.SmartOrchestration
                || !string.Equals(persistedPluginId, pluginId, StringComparison.Ordinal);
            if (requiresGate)
            {
                var gate = await ValidateSmartActivationAsync(pluginId, ct).ConfigureAwait(false);
                if (!gate.Allowed)
                {
                    logger.LogInformation("Die Aktivierung der smarten Orchestrierung wurde verweigert: {Gruende}", string.Join(" | ", gate.Reasons));
                    return new ScmProcessingModeChangeResult(false, previous, previous, gate.Reasons, false);
                }
            }

            var pluginSwitchRequired = previous == ScmProcessingMode.SmartOrchestration
                && !string.Equals(persistedPluginId, pluginId, StringComparison.Ordinal);
            if (pluginSwitchRequired)
            {
                // Variante B im bereits aktiven smarten Modus: erst die koordinierte Beendigung
                // aller alten Sessions (kein Parallelbetrieb), dann das atomare Schreiben der
                // Zielauswahl, danach die deterministische zweistufige Wiederaufnahme. Bei einem
                // Fehlschlag der Beendigung bleibt die Auswahl unverändert; der Manager hat den
                // aktiven Rollback-Wiederanstoß unter der alten Auswahl bereits ausgeführt.
                var begin = await sessionManager.BeginPluginSwitchAsync(pluginId, ct).ConfigureAwait(false);
                if (!begin.Success)
                {
                    logger.LogWarning("Der Pluginwechsel auf '{ZielPlugin}' wurde abgebrochen, ohne die Auswahl zu ändern: {Gruende}", pluginId, string.Join(" | ", begin.FailureReasons));
                    return new ScmProcessingModeChangeResult(false, previous, previous, begin.FailureReasons, false);
                }

                try
                {
                    await settings.SetSettingsAsync(new Dictionary<string, string?>
                    {
                        [AppSettingService.ScmOrchestrationPluginKey] = pluginId,
                        [AppSettingService.ScmProcessingModeKey] = ((int)ScmProcessingMode.SmartOrchestration).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    }, ct).ConfigureAwait(false);
                }
                catch
                {
                    // Das atomare Schreiben ist fehlgeschlagen: Die alte Auswahl bleibt wirksam;
                    // beendete Projekte werden unter ihr wieder angestoßen (aktiver Rollback).
                    await sessionManager.RollbackPluginSwitchAsync(CancellationToken.None).ConfigureAwait(false);
                    throw;
                }

                await sessionManager.CommitPluginSwitchAsync(ct).ConfigureAwait(false);
                logger.LogInformation("Der Orchestrierungs-Pluginwechsel auf '{ZielPlugin}' wurde abgeschlossen (Terminierung, atomare Auswahl, Wiederaufnahme).", pluginId);
                return new ScmProcessingModeChangeResult(true, previous, ScmProcessingMode.SmartOrchestration, [], false);
            }

            await settings.SetSettingsAsync(new Dictionary<string, string?>
            {
                [AppSettingService.ScmOrchestrationPluginKey] = pluginId,
                [AppSettingService.ScmProcessingModeKey] = ((int)ScmProcessingMode.SmartOrchestration).ToString(System.Globalization.CultureInfo.InvariantCulture),
            }, ct).ConfigureAwait(false);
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
            await sessionManager.BeginControlledCompletionAsync(ct).ConfigureAwait(false);
            transitionStarted = true;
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
            ProjectOrchestrationTransitionState.Completing => "Abschluss findet statt",
            _ => string.Empty,
        };
}
