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
    OrchestrationPluginRuntimeState PluginRuntimeState = OrchestrationPluginRuntimeState.Inactive,
    ProjectOrchestrationQuarantineSnapshot? Quarantine = null,
    // Ans Ende positioniert (optional), damit bestehende positionelle Konstruktionen stabil bleiben.
    bool SmartOrchestrationEnabled = false,
    bool IsTurnInProgress = false,
    int IdenticalFailureEscalationCount = 0,
    IReadOnlyList<string>? SessionPathPollutionEntries = null);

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
                x.SmartOrchestrationEnabled,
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
            runtime?.PluginRuntimeState ?? OrchestrationPluginRuntimeState.Inactive,
            // Der projektbezogene Quarantänezustand gehört zwingend in die Einsicht: Ohne ihn
            // erschiene ein von der Orchestrierung ausgeschlossenes Projekt aus der weiterhin
            // persistierten Session-Bindung heraus fälschlich „aktiv" oder „bereit".
            sessionManager.GetQuarantine(projectId),
            SmartOrchestrationEnabled: project.SmartOrchestrationEnabled,
            IsTurnInProgress: runtime?.IsTurnInProgress ?? false,
            IdenticalFailureEscalationCount: runtime?.IdenticalFailureEscalationCount ?? 0,
            SessionPathPollutionEntries: runtime?.SessionPathPollutionEntries);
    }

    /// <summary>Listet den kuratierten Session-Verlauf chronologisch (älteste zuerst).</summary>
    public async Task<IReadOnlyList<ProjectOrchestrationTranscriptEntry>> ListTranscriptAsync(
        Guid projectId, int maxCount = 300, CancellationToken ct = default)
    {
        // Für eine chronologische Anzeige werden zunächst die neuesten Rohzeilen begrenzt und
        // anschließend im Speicher aufsteigend sortiert. Weil Legacy-Fragmente leseseitig zu
        // Karten zusammenlaufen, wird bewusst ein moderates Vielfaches des sichtbaren Limits
        // geladen; die aufbereitete Fassung wird erst danach wieder auf maxCount begrenzt. Die
        // neue durable Sequence dient als exakter Tiebreaker gleicher Zeitstempel, ohne alte
        // Zeitstempelordnung umzudeuten.
        var rawLimit = Math.Min(Math.Max(maxCount, 1) * 4, 1200);
        var newest = await db.ProjectOrchestrationTranscriptEntries.AsNoTracking()
            .Where(x => x.ProjectId == projectId)
            .OrderByDescending(x => x.TimestampUtc)
            .ThenByDescending(x => x.Sequence)
            .Take(rawLimit)
            .ToListAsync(ct).ConfigureAwait(false);
        // Der Id-Tiebreak ist reine Stabilisierung der Sortierung und trägt keine fachliche
        // Reihenfolgeaussage: Bei gleichen Zeitstempeln ohne durable Sequence (Legacy-Fragmente)
        // bleibt die echte Schreibreihenfolge unbekannt; die Kompatibilitätsschicht behandelt
        // solche Gleichstände deshalb als nicht beweisbar geordnet und verzichtet auf eine
        // wörtliche Zusammenführung.
        var chronological = newest
            .OrderBy(x => x.TimestampUtc)
            .ThenBy(x => x.Sequence ?? long.MaxValue)
            .ThenBy(x => x.Id)
            .ToArray();
        var legacyBatchIds = chronological
            .Where(x => x.BatchId.HasValue
                && string.Equals(x.EntryType, "event-batch", StringComparison.Ordinal)
                && ProjectOrchestrationTranscriptCompatibility.IsLegacy(x))
            .Select(x => x.BatchId!.Value)
            .Distinct()
            .ToArray();
        var legacyEvents = legacyBatchIds.Length == 0
            ? new List<ProjectOrchestrationEvent>()
            : await db.ProjectOrchestrationEvents.AsNoTracking()
                .Where(x => x.ProjectId == projectId && x.BatchId.HasValue && legacyBatchIds.Contains(x.BatchId.Value))
                .OrderBy(x => x.LocalSequence)
                .ToListAsync(ct)
                .ConfigureAwait(false);
        var eventsByBatch = legacyEvents
            .GroupBy(x => x.BatchId!.Value)
            .ToDictionary(
                x => x.Key,
                x => (IReadOnlyList<ProjectOrchestrationEvent>)x.OrderBy(y => y.LocalSequence).ToArray());
        var prepared = ProjectOrchestrationTranscriptCompatibility.PrepareForDisplay(chronological, eventsByBatch);
        return prepared.TakeLast(maxCount).ToArray();
    }

    /// <summary>Listet Audit-Einträge chronologisch (älteste zuerst) und optional gefiltert.
    /// Der Freitextfilter wirkt auf Repository-Korrelation, Werkzeug, Ergebnis, Fehlercode,
    /// Batch- und Korrelationskennung — bei Werkzeug und Ergebnis sowohl auf die rohen
    /// gespeicherten Werte als auch auf deren deutsche Anzeigenamen, damit die Anwenderin
    /// genau die Begriffe findet, die die Liste anzeigt. Redigierte Parameter werden nicht
    /// als Geheimnisquelle zusätzlich durchsucht.</summary>
    public async Task<IReadOnlyList<ProjectOrchestrationAuditEntry>> ListAuditAsync(
        Guid projectId,
        string? filterText = null,
        string? outcome = null,
        int maxCount = 300,
        CancellationToken ct = default)
    {
        var baseQuery = db.ProjectOrchestrationAuditEntries.AsNoTracking()
            .Where(x => x.ProjectId == projectId);
        if (!string.IsNullOrWhiteSpace(outcome))
            baseQuery = baseQuery.Where(x => x.Outcome == outcome);
        IQueryable<ProjectOrchestrationAuditEntry> query = baseQuery;
        if (!string.IsNullOrWhiteSpace(filterText))
        {
            var filter = filterText.Trim();
            var batchFilter = Guid.TryParse(filter, out var parsedBatchId) ? parsedBatchId : (Guid?)null;
            // Die Anzeige übersetzt die technischen Rohwerte der Werkzeuge und Ergebnisse ins
            // Deutsche — der Filter muss deshalb beide Welten abdecken: den rohen gespeicherten
            // Wert (technischer Support, exakte Schlüssel) und die Rohwerte, deren deutscher
            // Anzeigename den Filtertext enthält. Sonst fände die Anwenderin genau die Begriffe
            // nicht, die sie in der Liste liest. Die inverse Abbildung kommt aus derselben
            // einzigen verbindlichen Quelle wie die Anzeige selbst.
            var displayMatchedToolNames = ProjectOrchestrationAuditDisplayNames.GetToolNameRawValuesMatchingDisplayFilter(filter);
            var displayMatchedOutcomes = ProjectOrchestrationAuditDisplayNames.GetOutcomeRawValuesMatchingDisplayFilter(filter);
            query = baseQuery.Where(x =>
                x.CanonicalRepositoryAddress.Contains(filter)
                || x.ToolName.Contains(filter)
                || displayMatchedToolNames.Contains(x.ToolName)
                || x.Outcome.Contains(filter)
                || displayMatchedOutcomes.Contains(x.Outcome)
                || (x.ErrorCode != null && x.ErrorCode.Contains(filter))
                || (batchFilter != null && x.BatchId == batchFilter)
                || x.CorrelationId.Contains(filter));
            // Zusammengesetzte Ergebniswerte der produktiven Form „schlüssel:detail" (z. B.
            // Sessionfehler mit technischem Detail) werden vom exakten Mengenvergleich oben
            // nicht erfasst: Ihr Schlüsselteil ist der inverse Treffer. Je inversem Schlüssel
            // ergänzt eine eigene Unterabfrage die Präfixform „schlüssel:" — bewusst nicht das
            // bloße Schlüsselpräfix, damit keine künftig neuen, zufällig gleich beginnenden
            // Ergebniswerte als Scheintreffer einströmen. Die Union dedupliziert Einträge, die
            // bereits über die Standardbegriffe treffen; alle Terme bleiben SQL-seitig übersetzbar.
            foreach (var matchedOutcome in displayMatchedOutcomes)
            {
                var compositePrefix = matchedOutcome + ":";
                query = query.Union(baseQuery.Where(x => x.Outcome.StartsWith(compositePrefix)));
            }
        }

        var newest = await query
            .OrderByDescending(x => x.TimestampUtc)
            .Take(maxCount)
            .ToListAsync(ct).ConfigureAwait(false);
        return newest.OrderBy(x => x.TimestampUtc).ThenBy(x => x.Id).ToArray();
    }
}
