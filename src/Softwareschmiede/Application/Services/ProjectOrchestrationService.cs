using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Verwaltet die projektbezogenen Orchestrierungsdaten: persistierte SessionId der
/// Orchestrierungs-Session, projektbezogener Orchestrierungs-Prompt und projektbezogene Pause.</summary>
public sealed class ProjectOrchestrationService(SoftwareschmiedeDbContext db, ILogger<ProjectOrchestrationService> logger)
{
    /// <summary>Handlungsleitender DF-4-Befund für ein fehlendes wirksames Regelwerk: Er benennt
    /// den Grund der Pflicht (kein implizites Standardverhalten), die beiden konkreten
    /// Behebungs-Einstiegspunkte und — für den Laufzeitfall — den durable verbleibenden
    /// Ereignisbestand als beruhigenden Zusatz.</summary>
    public const string MissingRulebookMessage =
        "Die smarte Orchestrierung benötigt Ihre fachlichen Bearbeitungsregeln — ohne Anweisung, wie mit eingehenden Ereignissen umzugehen ist, kann der Agent nicht sinnvoll arbeiten; ein implizites Standardverhalten gibt es bewusst nicht. Tragen Sie einen Text im Feld „Projektbezogener Orchestrierungs-Prompt“ in der Projekt-Detailansicht (direkt unter dem Schalter) ein, oder hinterlegen Sie projektübergreifend einen globalen Orchestrierungs-Prompt in den Einstellungen (Abschnitt Smarte Orchestrierung). Bereits vorgehaltene Ereignisse bleiben erhalten und werden danach automatisch fortgesetzt.";

    /// <summary>Liefert, ob für das Projekt ein wirksames Orchestrierungsregelwerk besteht.
    /// Wirksam ist die Kombination aus globalem und projektbezogenem Ergänzungsprompt; mindestens
    /// einer muss nichtleer sein.</summary>
    public async Task<bool> HasEffectiveOrchestrationRulebookAsync(Guid projectId, CancellationToken ct = default)
    {
        var projectPrompt = await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => x.OrchestrationPrompt)
            .FirstOrDefaultAsync(ct);
        if (!string.IsNullOrWhiteSpace(projectPrompt))
            return true;

        var globalPrompt = await db.OrchestrationPrompts.AsNoTracking()
            .Where(x => x.Key == OrchestrationPrompt.GlobalKey)
            .Select(x => x.PromptText)
            .FirstOrDefaultAsync(ct);
        return !string.IsNullOrWhiteSpace(globalPrompt);
    }

    /// <summary>Liefert die persistierte SessionId der Orchestrierungs-Session des Projekts.</summary>
    public async Task<string?> GetSessionIdAsync(Guid projectId, CancellationToken ct = default)
        => await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => x.OrchestrationSessionId)
            .FirstOrDefaultAsync(ct);

    /// <summary>Liefert die gemeinsam persistierte Bindung aus SessionId und erzeugender
    /// Plugin-ID der Orchestrierungs-Session des Projekts. Beide Werte werden stets zusammen
    /// geschrieben und zusammen gelöscht; eine leere Plugin-ID bei vorhandener SessionId stammt
    /// aus Legacy-Sessions vor der Plugin-Bindung und gilt als Copilot.</summary>
    public async Task<(string? SessionId, string? PluginId)> GetSessionBindingAsync(Guid projectId, CancellationToken ct = default)
    {
        var (sessionId, pluginId, _) = await GetSessionBindingWithFingerprintAsync(projectId, ct);
        return (sessionId, pluginId);
    }

    /// <summary>Liefert die gemeinsam persistierte Bindung aus SessionId, erzeugender Plugin-ID
    /// und dem Modus-/Regelwerk-Fingerabdruck der Orchestrierungs-Session des Projekts. Alle drei
    /// Werte werden stets zusammen geschrieben und zusammen gelöscht; ein fehlender Fingerabdruck
    /// bei vorhandener SessionId stammt aus Sessions vor der Fingerabdruck-Bindung und gilt als
    /// nicht fortsetzbar (kontrollierter Neuaufbau), weil der Vertragskontext der alten
    /// Konversation unbekannt ist.</summary>
    public async Task<(string? SessionId, string? PluginId, string? Fingerprint)> GetSessionBindingWithFingerprintAsync(Guid projectId, CancellationToken ct = default)
    {
        var row = await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => new { x.OrchestrationSessionId, x.OrchestrationSessionPluginId, x.OrchestrationSessionFingerprint })
            .FirstOrDefaultAsync(ct);
        return row is null ? (null, null, null) : (row.OrchestrationSessionId, row.OrchestrationSessionPluginId, row.OrchestrationSessionFingerprint);
    }

    /// <summary>Liefert die persistierte Plugin-ID, mit der die Orchestrierungs-Session des
    /// Projekts erzeugt wurde; <see langword="null"/>, solange keine Session besteht.</summary>
    public async Task<string?> GetSessionPluginIdAsync(Guid projectId, CancellationToken ct = default)
        => await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => x.OrchestrationSessionPluginId)
            .FirstOrDefaultAsync(ct);

    /// <summary>Persistiert die SessionId samt erzeugender Plugin-ID der Orchestrierungs-Session
    /// des Projekts; <see langword="null"/> löscht beide Zuordnungen (z. B. nach kontrolliertem
    /// Session-Ende). Der optionale Pluginparameter bleibt für Altaufrufer Copilot-kompatibel.</summary>
    public async Task SetSessionIdAsync(Guid projectId, string? sessionId, CancellationToken ct = default, string? pluginId = null, string? sessionFingerprint = null)
    {
        OrchestrationPromptValidator.ValidateIdentifier(sessionId, nameof(sessionId));
        OrchestrationPromptValidator.ValidateIdentifier(pluginId, nameof(pluginId));
        OrchestrationPromptValidator.ValidateIdentifier(sessionFingerprint, nameof(sessionFingerprint));
        var project = await db.Projects.FindAsync([projectId], ct)
            ?? throw new InvalidOperationException($"Projekt {projectId} nicht gefunden.");
        var hasSession = !string.IsNullOrWhiteSpace(sessionId);
        project.OrchestrationSessionId = hasSession ? sessionId!.Trim() : null;
        project.OrchestrationSessionPluginId = hasSession
            ? (string.IsNullOrWhiteSpace(pluginId) ? AppSettingService.DefaultOrchestrationPluginId : pluginId.Trim())
            : null;
        project.OrchestrationSessionFingerprint = hasSession && !string.IsNullOrWhiteSpace(sessionFingerprint)
            ? sessionFingerprint.Trim()
            : null;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Orchestrierungs-SessionId für Projekt {ProjektId} gespeichert.", projectId);
    }

    /// <summary>Liefert den projektbezogenen Orchestrierungs-Prompt; leer bedeutet „kein zusätzlicher Prompt".</summary>
    public async Task<string> GetOrchestrationPromptAsync(Guid projectId, CancellationToken ct = default)
        => await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => x.OrchestrationPrompt ?? string.Empty)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

    /// <summary>Speichert den projektbezogenen Orchestrierungs-Prompt mit 64-KiB-Validierung.
    /// Leer/<see langword="null"/> bedeutet „kein zusätzlicher Prompt". Überschreitungen werden
    /// abgelehnt, nicht trunkiert.</summary>
    public async Task SetOrchestrationPromptAsync(Guid projectId, string? promptText, CancellationToken ct = default)
    {
        OrchestrationPromptValidator.Validate(promptText);
        var project = await db.Projects.FindAsync([projectId], ct)
            ?? throw new InvalidOperationException($"Projekt {projectId} nicht gefunden.");
        project.OrchestrationPrompt = string.IsNullOrEmpty(promptText) ? null : promptText;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Projektbezogener Orchestrierungs-Prompt für Projekt {ProjektId} gespeichert.", projectId);
    }

    /// <summary>Liefert, ob die projektbezogene Orchestrierungs-Pause aktuell aktiv ist.
    /// Eine befristete Pause gilt nach Ablauf automatisch als beendet; eine Pause ohne
    /// Endzeitpunkt ist unbefristet und endet nur explizit.</summary>
    public async Task<bool> IsPausedAsync(Guid projectId, CancellationToken ct = default)
    {
        var state = await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => new { x.OrchestrationPaused, x.OrchestrationPausedUntilUtc })
            .FirstOrDefaultAsync(ct);
        return state is not null
            && state.OrchestrationPaused
            && (!state.OrchestrationPausedUntilUtc.HasValue || state.OrchestrationPausedUntilUtc.Value > DateTimeOffset.UtcNow);
    }

    /// <summary>Liefert, ob die smarte Orchestrierung für das Projekt aktiviert ist. Fehlt der
    /// Projektdatensatz, gilt fail-safe „deaktiviert" (die bool-Projektion liefert ohne Treffer
    /// <see langword="false"/>). Der Wert wird bewusst je Aufruf frisch aus der Datenbank gelesen,
    /// damit ein Schalterwechsel ohne Anwendungsneustart wirkt.</summary>
    public async Task<bool> IsSmartOrchestrationEnabledAsync(Guid projectId, CancellationToken ct = default)
        => await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => x.SmartOrchestrationEnabled)
            .FirstOrDefaultAsync(ct);

    /// <summary>Liefert den persistenten Übergangszustand der Orchestrierung des Projekts.</summary>
    public async Task<ProjectOrchestrationTransitionState> GetTransitionStateAsync(Guid projectId, CancellationToken ct = default)
        => await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => x.OrchestrationTransitionState)
            .FirstOrDefaultAsync(ct);

    /// <summary>Setzt den persistenten Übergangszustand der Orchestrierung des Projekts.</summary>
    public async Task SetTransitionStateAsync(Guid projectId, ProjectOrchestrationTransitionState state, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(state))
            throw new ArgumentOutOfRangeException(nameof(state), state, "Unbekannter Orchestrierungs-Übergangszustand.");
        var project = await db.Projects.FindAsync([projectId], ct)
            ?? throw new InvalidOperationException($"Projekt {projectId} nicht gefunden.");
        project.OrchestrationTransitionState = state;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Orchestrierungs-Übergangszustand für Projekt {ProjektId} auf {Zustand} gesetzt.", projectId, state);
    }

    /// <summary>Setzt die projektbezogene Orchestrierungs-Pause. Die Pause unterbindet neue
    /// Orchestrierungsschritte, zerstört aber keine laufende Verarbeitung.</summary>
    public Task SetPausedAsync(Guid projectId, bool paused, CancellationToken ct = default)
        => SetPausedAsync(projectId, paused, null, ct);

    /// <summary>Setzt die projektbezogene Orchestrierungs-Pause mit optionalem Endzeitpunkt.
    /// <see langword="null"/> bei aktiver Pause bedeutet ausdrücklich unbefristet.</summary>
    public async Task SetPausedAsync(Guid projectId, bool paused, DateTimeOffset? pausedUntilUtc, CancellationToken ct = default)
    {
        var project = await db.Projects.FindAsync([projectId], ct)
            ?? throw new InvalidOperationException($"Projekt {projectId} nicht gefunden.");
        if (paused && pausedUntilUtc.HasValue && pausedUntilUtc.Value <= DateTimeOffset.UtcNow)
        {
            throw new InvalidOperationException("Der Endzeitpunkt einer projektbezogenen Orchestrierungspause muss in der Zukunft liegen.");
        }

        project.OrchestrationPaused = paused;
        project.OrchestrationPausedUntilUtc = paused ? pausedUntilUtc : null;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Projektbezogene Orchestrierungs-Pause für Projekt {ProjektId} auf {Pausiert} gesetzt (bis {Ende}).", projectId, paused, pausedUntilUtc);
    }

    /// <summary>Setzt den projektbezogenen Schalter der smarten Orchestrierung. Die Aktivierung
    /// ist ein bewusster Opt-in des Anwenders je Projekt; der Wechsel wirkt ohne Neustart der
    /// Anwendung, weil die Ingestion, die Batch-Zustellung und die Wiederanstoß-/Wiederherstellungspfade
    /// den Schalter jeweils frisch aus der Datenbank lesen. Die Deaktivierung schaltet die gesamte
    /// automatische Verarbeitung des Projekts aus: keine Aufnahme neuer Ereignisse (endgültig, ohne
    /// Nachholung), keine Batch-Zustellung
    /// vorgehaltener Ereignisse, kein ereignisgetriebener Host-/Sessionstart und keine
    /// Neustart-Wiederherstellung ereignisgetriebener Arbeit —
    /// ohne laufende Turns hart abzubrechen. Die durable vorgehaltene Arbeit bleibt erhalten;
    /// ihre gezielte Fortsetzung nach der Aktivierung obliegt dem Aufrufer
    /// (<c>ProjectOrchestrationSessionManager.NotifyProjectReactivatedAsync</c>).</summary>
    public async Task SetSmartOrchestrationEnabledAsync(Guid projectId, bool enabled, CancellationToken ct = default)
    {
        var project = await db.Projects.FindAsync([projectId], ct)
            ?? throw new InvalidOperationException($"Projekt {projectId} nicht gefunden.");
        if (enabled && !await HasEffectiveOrchestrationRulebookAsync(projectId, ct))
        {
            // DF-4: Ohne anwenderhoheitliches Regelwerk existiert bewusst keine implizite
            // Ereignis-Verhaltenspolitik. Die Aktivierung wird daher fail-closed verweigert,
            // statt ein formal aktiviertes, aber fachlich ungesteuertes Projekt zu erzeugen.
            throw new InvalidOperationException(MissingRulebookMessage);
        }

        project.SmartOrchestrationEnabled = enabled;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Smarte Orchestrierung für Projekt {ProjektId} auf {Aktiviert} gesetzt.", projectId, enabled);
    }
}
