using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Verwaltet die projektbezogenen Orchestrierungsdaten: persistierte SessionId der
/// Orchestrierungs-Session, projektbezogener Orchestrierungs-Prompt und projektbezogene Pause.</summary>
public sealed class ProjectOrchestrationService(SoftwareschmiedeDbContext db, ILogger<ProjectOrchestrationService> logger)
{
    /// <summary>Liefert die persistierte SessionId der Orchestrierungs-Session des Projekts.</summary>
    public async Task<string?> GetSessionIdAsync(Guid projectId, CancellationToken ct = default)
        => await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => x.OrchestrationSessionId)
            .FirstOrDefaultAsync(ct);

    /// <summary>Persistiert die SessionId der Orchestrierungs-Session des Projekts;
    /// <see langword="null"/> löscht die Zuordnung (z. B. nach kontrolliertem Session-Ende).</summary>
    public async Task SetSessionIdAsync(Guid projectId, string? sessionId, CancellationToken ct = default)
    {
        OrchestrationPromptValidator.ValidateIdentifier(sessionId, nameof(sessionId));
        var project = await db.Projects.FindAsync([projectId], ct)
            ?? throw new InvalidOperationException($"Projekt {projectId} nicht gefunden.");
        project.OrchestrationSessionId = string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim();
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

    /// <summary>Liefert, ob die projektbezogene Orchestrierungs-Pause aktiv ist.</summary>
    public async Task<bool> IsPausedAsync(Guid projectId, CancellationToken ct = default)
        => await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => x.OrchestrationPaused)
            .FirstOrDefaultAsync(ct);

    /// <summary>Setzt die projektbezogene Orchestrierungs-Pause. Die Pause unterbindet neue
    /// Orchestrierungsschritte, zerstört aber keine laufende Verarbeitung.</summary>
    public async Task SetPausedAsync(Guid projectId, bool paused, CancellationToken ct = default)
    {
        var project = await db.Projects.FindAsync([projectId], ct)
            ?? throw new InvalidOperationException($"Projekt {projectId} nicht gefunden.");
        project.OrchestrationPaused = paused;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Projektbezogene Orchestrierungs-Pause für Projekt {ProjektId} auf {Pausiert} gesetzt.", projectId, paused);
    }
}
