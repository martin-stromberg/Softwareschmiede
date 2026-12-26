using Softwareschmiede.Domain.Entities;

namespace Softwareschmiede.Application.Services;

/// <summary>Rein lesende Kompatibilitätsaufbereitung des Orchestrierungsverlaufs. Die
/// Originaldatenbankzeilen werden niemals verändert: Diese Komponente erzeugt ausschließlich
/// Klone für die Chat-/Timeline-Lesefassung. Neue konsolidierte Einträge bleiben unverändert;
/// Legacy-Fragmente und technische Host-Prompt-Alteinträge werden so aufbereitet, dass niemals
/// einzelne Tokenfragmente oder technische Prompttexte als Chat-Nachrichten erscheinen.</summary>
public static class ProjectOrchestrationTranscriptCompatibility
{
    private static readonly TimeSpan ConservativeChunkGap = TimeSpan.FromSeconds(2);

    /// <summary>Bereitet eine chronologisch sortierte Rohfolge für die nutzerseitige Lesefassung auf.</summary>
    /// <param name="entries">Rohzeilen aus der Datenbank.</param>
    /// <param name="eventsByBatchId">Auflösbare durable Ereignisse je Batch-ID für Legacy-`event-batch`-Zeilen.</param>
    public static IReadOnlyList<ProjectOrchestrationTranscriptEntry> PrepareForDisplay(
        IReadOnlyList<ProjectOrchestrationTranscriptEntry> entries,
        IReadOnlyDictionary<Guid, IReadOnlyList<ProjectOrchestrationEvent>> eventsByBatchId)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(eventsByBatchId);

        var result = new List<ProjectOrchestrationTranscriptEntry>();
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (!IsLegacy(entry))
            {
                result.Add(Clone(entry));
                continue;
            }

            if (string.Equals(entry.EntryType, "event-batch", StringComparison.Ordinal))
            {
                AddLegacyEventBatch(result, entry, eventsByBatchId);
                continue;
            }

            if (IsTechnicalHostPrompt(entry))
            {
                result.Add(Clone(entry, text: ProjectOrchestrationEventTranscriptCurator.CreateLegacyTechnicalHostText()));
                continue;
            }

            if (entry.EntryType is "agent" or "thought")
            {
                var runEnd = index;
                while (runEnd + 1 < entries.Count
                       && IsLegacy(entries[runEnd + 1])
                       && string.Equals(entries[runEnd + 1].EntryType, entry.EntryType, StringComparison.Ordinal)
                       && string.Equals(entries[runEnd + 1].SessionId ?? string.Empty, entry.SessionId ?? string.Empty, StringComparison.Ordinal))
                {
                    runEnd++;
                }

                var run = new List<ProjectOrchestrationTranscriptEntry>();
                for (var runIndex = index; runIndex <= runEnd; runIndex++)
                    run.Add(entries[runIndex]);
                result.Add(PrepareLegacyTextRun(run));
                index = runEnd;
                continue;
            }

            result.Add(Clone(entry));
        }

        return result;
    }

    /// <summary>Ob ein Eintrag aus dem Schema vor der Konsolidierung stammt. Neue Einträge tragen
    /// mindestens eine durable Konsolidierungsmarke; bewusst einzelne neue Hinweise tragen dann
    /// zumindest Turn oder Sequence.</summary>
    public static bool IsLegacy(ProjectOrchestrationTranscriptEntry entry)
        => entry.TurnId is null && entry.Sequence is null && entry.GroupId is null && entry.CorrelationId is null;

    private static void AddLegacyEventBatch(
        ICollection<ProjectOrchestrationTranscriptEntry> result,
        ProjectOrchestrationTranscriptEntry entry,
        IReadOnlyDictionary<Guid, IReadOnlyList<ProjectOrchestrationEvent>> eventsByBatchId)
    {
        if (entry.BatchId.HasValue
            && eventsByBatchId.TryGetValue(entry.BatchId.Value, out var batchEvents)
            && batchEvents.Count > 0)
        {
            foreach (var orchestrationEvent in batchEvents.OrderBy(x => x.LocalSequence))
            {
                result.Add(Clone(
                    entry,
                    id: Guid.NewGuid(),
                    entryType: "event",
                    text: ProjectOrchestrationEventTranscriptCurator.Curate(orchestrationEvent),
                    correlationId: orchestrationEvent.EventKey));
            }
            return;
        }

        result.Add(Clone(
            entry,
            entryType: "event",
            text: ProjectOrchestrationEventTranscriptCurator.CreateLegacyUnavailableText()));
    }

    private static ProjectOrchestrationTranscriptEntry PrepareLegacyTextRun(IReadOnlyList<ProjectOrchestrationTranscriptEntry> run)
    {
        var first = run[0];
        if (run.Count == 1 && LooksLikeCompleteMessage(run[0].Text))
            return Clone(first);

        var joined = string.Concat(run.Select(x => x.Text));
        // Wörtlich zusammengeführt wird nur bei beweisbar sicherer Zusammengehörigkeit: alle
        // Abstände müssen echt positiv und klein sein. Ein Gleichstand (Abstand Null) bedeutet
        // identische Millisekunden-Zeitstempel — tokenweise ACP-Fragmente können innerhalb
        // derselben gespeicherten Millisekunde in beliebiger Reihenfolge durable liegen, und
        // Legacy-Zeilen besitzen per Definition keine durable Sequence als Tiebreaker. Die
        // Speicherreihenfolge (SQLite-rowid) steht dieser lesenden Projektion nicht zur Verfügung
        // und wird bewusst nicht als Ordnungsbeweis behandelt: Die Sortierung der Eingabefolge
        // bricht Gleichstände über die zufällige GUID-Id, trägt also keine fachliche
        // Reihenfolgeaussage. In diesem Fall gilt die Reihenfolge als unbekannt und der Lauf wird
        // als unsichere ältere Aufzeichnung gekennzeichnet statt wörtlich konkateniert.
        var conservative = run.Count > 1 && run
            .Skip(1)
            .Select((entry, index) => entry.TimestampUtc - run[index].TimestampUtc)
            .All(gap => gap > TimeSpan.Zero && gap <= ConservativeChunkGap);
        if (conservative)
            return Clone(first, text: joined);

        var prefix = run.Count == 1
            ? "Ältere Aufzeichnung: Ein einzelnes Fragment der früheren Rohaufzeichnung wird nicht als eigene Chat-Nachricht dargestellt."
            : $"Ältere Aufzeichnung: {run.Count} fragmentierte Zeilen der früheren Rohaufzeichnung; die Zusammengehörigkeit ist nicht eindeutig rekonstruierbar.";
        return Clone(first, text: prefix + Environment.NewLine + joined);
    }

    private static bool LooksLikeCompleteMessage(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
            return false;
        if (!trimmed.Any(char.IsWhiteSpace))
            return false;
        return trimmed.Length >= 120 || trimmed.EndsWith('.') || trimmed.EndsWith('!') || trimmed.EndsWith('?') || trimmed.EndsWith(':');
    }

    private static bool IsTechnicalHostPrompt(ProjectOrchestrationTranscriptEntry entry)
    {
        var text = entry.Text;
        return text.Contains("BEGIN_UNTRUSTED_EVENT_DATA_", StringComparison.Ordinal)
            || text.Contains("END_UNTRUSTED_EVENT_DATA_", StringComparison.Ordinal)
            || text.Contains("## Verstärkung des Systemprompts", StringComparison.Ordinal)
            || text.Contains("UNVERTRAUENSWÜRDIGE EREIGNISDATEN", StringComparison.Ordinal)
            || text.Contains("Du bist der von der Softwareschmiede kontrollierte Orchestrierungsagent", StringComparison.Ordinal);
    }

    private static ProjectOrchestrationTranscriptEntry Clone(
        ProjectOrchestrationTranscriptEntry source,
        Guid? id = null,
        string? entryType = null,
        string? text = null,
        string? correlationId = null)
    {
        return new ProjectOrchestrationTranscriptEntry
        {
            Id = id ?? source.Id,
            ProjectId = source.ProjectId,
            TimestampUtc = source.TimestampUtc,
            EntryType = entryType ?? source.EntryType,
            Text = text ?? source.Text,
            SessionId = source.SessionId,
            BatchId = source.BatchId,
            TurnId = source.TurnId,
            Sequence = source.Sequence,
            GroupId = source.GroupId,
            CorrelationId = correlationId ?? source.CorrelationId,
        };
    }
}
