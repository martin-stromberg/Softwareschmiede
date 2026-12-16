using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

/// <summary>Zusammengeführte durable und flüchtige Fakten zur Orchestrierungs-Session eines
/// Projekts. Der Datensatz enthält bewusst nur Darstellungsfakten; die Zustellwahrheit bleibt
/// im Ereignis-/Promptspeicher und im Session-Host.</summary>
public sealed record ProjectOrchestrationInsight(
    string? PersistedSessionId,
    string? RuntimeSessionId,
    string RuntimeActivity,
    string? LastUnhandledError,
    int ConsecutiveFailureCount,
    bool ControlledCompletionRequested,
    bool IsPaused,
    DateTimeOffset? PausedUntilUtc,
    ProjectOrchestrationTransitionState TransitionState,
    string OrchestrationPrompt,
    int PendingEventCount,
    int PendingUserPromptCount,
    int ProcessingUserPromptCount,
    int CompletedUserPromptCount,
    string? LastUserPromptError,
    string? UserToolingInventorySummary = null,
    string? ActivePluginId = null,
    string? ActivePluginDisplayName = null,
    string? BoundSessionPluginId = null,
    OrchestrationPluginRuntimeState PluginRuntimeState = OrchestrationPluginRuntimeState.Inactive);

/// <summary>Liest die projektbezogene Orchestrierungs-Einsicht: Sessionfakten, chronologischen
/// Verlauf, Zwischenprompts sowie filterbare Audit-Einträge. Es werden ausschließlich bereits
/// kuratierte/redigierte Persistenzdaten zurückgegeben — keine Zugangsdaten oder MCP-Tokens.</summary>
public sealed class ProjectOrchestrationInsightService(
    SoftwareschmiedeDbContext db,
    ProjectOrchestrationSessionManager sessionManager)
{
    /// <summary>Liefert die aktuelle zusammengeführte Session-Einsicht eines Projekts.</summary>
    public async Task<ProjectOrchestrationInsight> GetAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => new
            {
                x.OrchestrationSessionId,
                x.OrchestrationPaused,
                x.OrchestrationPausedUntilUtc,
                x.OrchestrationTransitionState,
                x.OrchestrationPrompt,
                x.OrchestrationSessionPluginId,
            })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Projekt {projectId} nicht gefunden.");

        var now = DateTimeOffset.UtcNow;
        var isPaused = project.OrchestrationPaused
            && (!project.OrchestrationPausedUntilUtc.HasValue || project.OrchestrationPausedUntilUtc.Value > now);
        var runtime = sessionManager.GetRuntimeSnapshot(projectId);
        var pendingEvents = await db.ProjectOrchestrationEvents.AsNoTracking()
            .CountAsync(x => x.ProjectId == projectId && x.Status == ProjectOrchestrationEventStatus.Pending, ct).ConfigureAwait(false);
        var promptCounts = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
            .Where(x => x.ProjectId == projectId)
            .GroupBy(x => x.Status)
            .Select(x => new { Status = x.Key, Count = x.Count() })
            .ToListAsync(ct).ConfigureAwait(false);
        var lastUserPromptError = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
            .Where(x => x.ProjectId == projectId && x.DeliveryError != null)
            .OrderByDescending(x => x.CreatedUtc)
            .Select(x => x.DeliveryError)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);

        int Count(ProjectOrchestrationUserPromptStatus status) => promptCounts.FirstOrDefault(x => x.Status == status)?.Count ?? 0;
        return new ProjectOrchestrationInsight(
            project.OrchestrationSessionId,
            runtime?.CurrentSessionId,
            runtime?.CurrentActivity ?? (isPaused ? "Pausiert" : "Keine aktive Session"),
            runtime?.LastUnhandledError,
            runtime?.ConsecutiveFailureCount ?? 0,
            runtime?.ControlledCompletionRequested ?? project.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing,
            isPaused,
            isPaused ? project.OrchestrationPausedUntilUtc : null,
            project.OrchestrationTransitionState,
            project.OrchestrationPrompt ?? string.Empty,
            pendingEvents,
            Count(ProjectOrchestrationUserPromptStatus.Pending),
            Count(ProjectOrchestrationUserPromptStatus.Processing),
            Count(ProjectOrchestrationUserPromptStatus.Completed),
            OrchestrationSecretRedactor.Redact(lastUserPromptError),
            runtime?.UserToolingInventorySummary,
            runtime?.ActivePluginId,
            // Der Anzeigename folgt dem aktiven Plugin; ohne laufenden Host wird die durable
            // Bindung (Legacy-leer = Copilot) geheimnisfrei aufgelöst, damit die Diagnose niemals
            // eine falsche Plugin-Zuordnung vortäuscht.
            runtime?.ActivePluginDisplayName ?? (project.OrchestrationSessionPluginId is not null || project.OrchestrationSessionId is not null
                ? OrchestrationPluginDisplayNames.Resolve(project.OrchestrationSessionPluginId)
                : null),
            project.OrchestrationSessionPluginId ?? runtime?.BoundSessionPluginId,
            runtime?.PluginRuntimeState ?? OrchestrationPluginRuntimeState.Inactive);
    }

    /// <summary>Listet den kuratierten Session-Verlauf chronologisch (älteste zuerst).</summary>
    public async Task<IReadOnlyList<ProjectOrchestrationTranscriptEntry>> ListTranscriptAsync(
        Guid projectId, int maxCount = 300, CancellationToken ct = default)
    {
        // Für eine chronologische Anzeige werden zunächst die neuesten maxCount Einträge begrenzt
        // und anschließend im Speicher aufsteigend sortiert. So bleibt das Ende aktuell, ohne die
        // verbindliche zeitliche Lesereihenfolge umzukehren.
        var newest = await db.ProjectOrchestrationTranscriptEntries.AsNoTracking()
            .Where(x => x.ProjectId == projectId)
            .OrderByDescending(x => x.TimestampUtc)
            .Take(maxCount)
            .ToListAsync(ct).ConfigureAwait(false);
        return newest.OrderBy(x => x.TimestampUtc).ThenBy(x => x.Id).ToArray();
    }

    /// <summary>Listet Audit-Einträge chronologisch (älteste zuerst) und optional gefiltert.
    /// Der Freitextfilter wirkt auf Repository-Korrelation, Werkzeug, Ergebnis, Fehlercode,
    /// Batch- und Korrelationskennung; redigierte Parameter werden nicht als Geheimnisquelle
    /// zusätzlich durchsucht.</summary>
    public async Task<IReadOnlyList<ProjectOrchestrationAuditEntry>> ListAuditAsync(
        Guid projectId,
        string? filterText = null,
        string? outcome = null,
        int maxCount = 300,
        CancellationToken ct = default)
    {
        var query = db.ProjectOrchestrationAuditEntries.AsNoTracking()
            .Where(x => x.ProjectId == projectId);
        if (!string.IsNullOrWhiteSpace(outcome))
            query = query.Where(x => x.Outcome == outcome);
        if (!string.IsNullOrWhiteSpace(filterText))
        {
            var filter = filterText.Trim();
            var batchFilter = Guid.TryParse(filter, out var parsedBatchId) ? parsedBatchId : (Guid?)null;
            query = query.Where(x =>
                x.CanonicalRepositoryAddress.Contains(filter)
                || x.ToolName.Contains(filter)
                || x.Outcome.Contains(filter)
                || (x.ErrorCode != null && x.ErrorCode.Contains(filter))
                || (batchFilter != null && x.BatchId == batchFilter)
                || x.CorrelationId.Contains(filter));
        }

        var newest = await query
            .OrderByDescending(x => x.TimestampUtc)
            .Take(maxCount)
            .ToListAsync(ct).ConfigureAwait(false);
        return newest.OrderBy(x => x.TimestampUtc).ThenBy(x => x.Id).ToArray();
    }
}
