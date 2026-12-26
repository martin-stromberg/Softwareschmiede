using System.Collections.ObjectModel;
using Softwareschmiede.App.Localization;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.App.ViewModels;

/// <summary>Gemeinsame Basisklasse der Timeline-Darstellungselemente des Session-Verlaufs.
/// Die abgeleiteten Typen (Gruppenheader, Datumstrenner, Verlaufsbeitrag) ermöglichen
/// typgebundene DataTemplates statt der früheren Flachstring-Formatierung, die keine
/// visuelle Hierarchie zuließ.</summary>
public abstract record OrchestrationTranscriptDisplayItem
{
    /// <summary>Baut die Timeline-Darstellung: chronologische Beiträge mit 5-Minuten-Zeitabschnitten
    /// als Zwischenüberschriften und Datumstrennern bei Tageswechsel. Rein und statisch testbar.</summary>
    public static IReadOnlyList<OrchestrationTranscriptDisplayItem> BuildList(
        IEnumerable<ProjectOrchestrationTranscriptEntry> entries)
    {
        var result = new List<OrchestrationTranscriptDisplayItem>();
        DateOnly? currentDate = null;
        TimeSpan? currentWindow = null;

        foreach (var entry in entries)
        {
            var local = entry.TimestampUtc.ToLocalTime();
            var date = DateOnly.FromDateTime(local.DateTime);
            // Zeitabschnitte bündig zur Uhr: [14:25, 14:30) → „14:25–14:30“.
            var windowStart = TimeSpan.FromMinutes((long)(local.TimeOfDay.TotalMinutes / 5) * 5);

            if (currentDate != date)
            {
                result.Add(new OrchestrationDateHeaderItem
                {
                    Title = local.ToString(UiStrings.Get("Orch_DateHeaderFormat")),
                });
                currentDate = date;
                currentWindow = null;
            }

            if (currentWindow != windowStart)
            {
                var windowEnd = windowStart.Add(TimeSpan.FromMinutes(5));
                result.Add(new OrchestrationSectionHeaderItem
                {
                    Title = $"{windowStart:hh\\:mm}–{windowEnd:hh\\:mm}",
                });
                currentWindow = windowStart;
            }

            result.Add(OrchestrationTranscriptEntryItem.FromDomain(entry));
        }

        return result;
    }

    internal static string ShortenTechnicalId(string id)
        => id.Length <= 8 ? id : id[..8] + "…";
}

/// <summary>Gliedernder Zeitabschnitt-Header der Timeline (z. B. „14:25–14:30“).</summary>
public sealed record OrchestrationSectionHeaderItem : OrchestrationTranscriptDisplayItem
{
    /// <summary>Anzeigetext des Zeitabschnitts (z. B. „14:25–14:30“).</summary>
    public string Title { get; init; } = string.Empty;
}

/// <summary>Datumstrenner der Timeline bei Tageswechsel (z. B. „Dienstag, 23.12.2026“).</summary>
public sealed record OrchestrationDateHeaderItem : OrchestrationTranscriptDisplayItem
{
    /// <summary>Anzeigetext des Datumstrenners (z. B. „Dienstag, 23.12.2026“).</summary>
    public string Title { get; init; } = string.Empty;
}

/// <summary>Typisierter Verlaufsbeitrag der Timeline: stabile Art aus dem Domänenwert
/// steuert über DataTrigger Badge-Farbe, Timeline-Marker und Hervorhebungen;
/// die Uhrzeit steht kompakt in der Kopfzeile statt als vollständiger Zeitstempel je Zeile.</summary>
public sealed record OrchestrationTranscriptEntryItem : OrchestrationTranscriptDisplayItem
{
    /// <summary>Stabile Domänenart des Beitrags in Kleinbuchstaben (z. B. <c>agent</c>, <c>thought</c>,
    /// <c>tool</c>, <c>plan</c>, <c>system</c>, <c>user</c>, <c>event</c>, <c>event-batch</c>, <c>error</c>) —
    /// verbindlicher Wert für die DataTrigger der Timeline-Farbgebung.</summary>
    public string EntryKind { get; init; } = string.Empty;

    /// <summary>Lokalisierter Anzeigename der Beitragsart (z. B. „Agent“, „Überlegung“).</summary>
    public string TypeLabel { get; init; } = string.Empty;

    /// <summary>Vollständiger, geheimnisfreier Beitragstext — wird in der UI umbrechend dargestellt.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Kompakte Uhrzeit mit Sekunden (HH:mm:ss), keine Datums-Wiederholung.</summary>
    public string TimeLabel { get; init; } = string.Empty;

    /// <summary>Abgesetzte, gekürzte technische Batch-Kennung zur Korrelation mit der
    /// Audit-Einsicht oder leer, wenn der Beitrag keinen Batchbezug hat.</summary>
    public string TechnicalLabel { get; init; } = string.Empty;

    /// <summary>True für Fehlerbeiträge — steuert die Warnhervorhebung der ganzen Zeile.</summary>
    public bool IsError => string.Equals(EntryKind, "error", StringComparison.Ordinal);

    internal static OrchestrationTranscriptEntryItem FromDomain(ProjectOrchestrationTranscriptEntry entry)
    {
        var local = entry.TimestampUtc.ToLocalTime();
        var technical = entry.BatchId.HasValue
            ? $" — {UiStrings.Get("Orch_BatchLabel")} {ShortenTechnicalId(entry.BatchId.Value.ToString())}"
            : string.Empty;
        return new OrchestrationTranscriptEntryItem
        {
            EntryKind = entry.EntryType,
            TypeLabel = MapTypeLabel(entry.EntryType),
            Text = entry.Text,
            TimeLabel = local.ToString("HH:mm:ss"),
            TechnicalLabel = technical,
        };
    }

    internal static string MapTypeLabel(string entryType) => entryType switch
    {
        "agent" => UiStrings.TranscriptKindAgent,
        "thought" => UiStrings.TranscriptKindThought,
        "tool" => UiStrings.TranscriptKindTool,
        "plan" => UiStrings.TranscriptKindPlan,
        "system" => UiStrings.TranscriptKindSystem,
        "user" => UiStrings.TranscriptKindUser,
        "event" => UiStrings.TranscriptKindEvent,
        "event-batch" => UiStrings.TranscriptKindEventBatch,
        "error" => UiStrings.TranscriptKindError,
        _ => entryType,
    };
}

/// <summary>Typisierter Eintrag der Zwischenprompt-Warteschlange (FIFO-Zustände):
/// Statusbadge mit farblicher Kennzeichnung, Zeitstempel mit Versuchszähler und
/// umbrechender Prompttext statt der früheren Einheitszeile.</summary>
public sealed record OrchestrationUserPromptDisplayItem
{
    /// <summary>Lokalisierter FIFO-Zustand (z. B. „vorgehalten“, „zugestellt“).</summary>
    public string StatusLabel { get; init; } = string.Empty;

    /// <summary>Kombinierte Zeitangabe mit Versuchszähler (z. B. „14:32:07 — Versuche: 2“).</summary>
    public string TimestampLabel { get; init; } = string.Empty;

    /// <summary>Vollständiger Prompttext — wird in der UI umbrechend dargestellt.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Zustellfehler, soweit vorhanden — steuert die Fehlerzeile in der UI.</summary>
    public string ErrorText { get; init; } = string.Empty;

    /// <summary>True bei erfolgreicher Zustellung — steuert die Erfolgsfarbe des Statusbadges.</summary>
    public bool IsCompleted { get; init; }

    /// <summary>True während der Zustellung — steuert die Akzentfarbe des Statusbadges.</summary>
    public bool IsProcessing { get; init; }

    /// <summary>Bildet den Domäneneintrag auf den typisierten Anzeigeeintrag ab.</summary>
    public static OrchestrationUserPromptDisplayItem FromDomain(ProjectOrchestrationUserPrompt prompt)
    {
        var label = prompt.Status switch
        {
            ProjectOrchestrationUserPromptStatus.Pending => UiStrings.UserPromptStatusPending,
            ProjectOrchestrationUserPromptStatus.Processing => UiStrings.UserPromptStatusProcessing,
            ProjectOrchestrationUserPromptStatus.Completed => UiStrings.UserPromptStatusCompleted,
            _ => prompt.Status.ToString(),
        };
        var timestamp = $"{prompt.CreatedUtc.ToLocalTime():HH:mm:ss} — {string.Format(UiStrings.UserPromptAttemptsFormat, prompt.AttemptCount)}";
        return new OrchestrationUserPromptDisplayItem
        {
            StatusLabel = label,
            TimestampLabel = timestamp,
            Text = prompt.PromptText,
            ErrorText = prompt.DeliveryError ?? string.Empty,
            IsCompleted = prompt.Status == ProjectOrchestrationUserPromptStatus.Completed,
            IsProcessing = prompt.Status == ProjectOrchestrationUserPromptStatus.Processing,
        };
    }
}

/// <summary>Typisierter Eintrag der Audit-Einsicht: komponierte Kopfzeile mit Werkzeugname,
/// farblich gekennzeichnetem Ergebnis und optionalem Fehlercode; Repository darunter;
/// gekürzte technische Kennungen klein und abgesetzt.</summary>
public sealed record OrchestrationAuditDisplayItem
{
    /// <summary>Kompakte Uhrzeit des Aufrufs (HH:mm:ss).</summary>
    public string TimeLabel { get; init; } = string.Empty;

    /// <summary>Übersetzter, verständlicher Werkzeugname.</summary>
    public string ToolLabel { get; init; } = string.Empty;

    /// <summary>Übersetztes Ergebnis des Aufrufs (z. B. „erfolgreich“).</summary>
    public string OutcomeLabel { get; init; } = string.Empty;

    /// <summary>„Fehlercode xyz“ bei Fehlschlägen, sonst leer.</summary>
    public string ErrorLabel { get; init; } = string.Empty;

    /// <summary>Kanonische Repository-Adresse der Korrelation.</summary>
    public string RepositoryAddress { get; init; } = string.Empty;

    /// <summary>Gekürzte Batch-/Vorgangskennungen in einer abgesetzten Detailangabe.</summary>
    public string TechnicalLabel { get; init; } = string.Empty;

    /// <summary>True bei erfolgreichem Ergebnis — steuert die Erfolgsfarbe.</summary>
    public bool IsSuccess { get; init; }

    /// <summary>True bei Fehlschlag — steuert die Warnfarbe.</summary>
    public bool IsFailure { get; init; }

    /// <summary>Bildet den Domäneneintrag auf den typisierten Anzeigeeintrag ab.</summary>
    public static OrchestrationAuditDisplayItem FromDomain(ProjectOrchestrationAuditEntry entry)
    {
        var technicalDetail = entry.BatchId.HasValue
            ? string.Format(UiStrings.AuditTechnicalDetailBatch,
                OrchestrationTranscriptDisplayItem.ShortenTechnicalId(entry.BatchId.Value.ToString()),
                OrchestrationTranscriptDisplayItem.ShortenTechnicalId(entry.CorrelationId))
            : string.Format(UiStrings.AuditTechnicalDetailCorrelation,
                OrchestrationTranscriptDisplayItem.ShortenTechnicalId(entry.CorrelationId));
        var isFailure = IsFailureOutcome(entry.Outcome);
        return new OrchestrationAuditDisplayItem
        {
            TimeLabel = entry.TimestampUtc.ToLocalTime().ToString("HH:mm:ss"),
            ToolLabel = ProjectOrchestrationAuditDisplayNames.FormatToolName(entry.ToolName),
            OutcomeLabel = ProjectOrchestrationAuditDisplayNames.FormatOutcome(entry.Outcome),
            ErrorLabel = string.IsNullOrWhiteSpace(entry.ErrorCode) ? string.Empty : string.Format(UiStrings.Get("Orch_AuditErrorCodeFormat"), entry.ErrorCode),
            RepositoryAddress = entry.CanonicalRepositoryAddress,
            TechnicalLabel = technicalDetail,
            IsSuccess = !isFailure && entry.Outcome.Contains("success", StringComparison.OrdinalIgnoreCase),
            IsFailure = isFailure,
        };
    }

    private static bool IsFailureOutcome(string outcome)
        => outcome.Contains("fail", StringComparison.OrdinalIgnoreCase)
           || outcome.Contains("error", StringComparison.OrdinalIgnoreCase)
           || outcome.Contains("fehl", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Synchronisationshilfe für typisierte Anzeigelisten: erhält das Append-only- und
/// Ersetzungsverhalten der früheren String-Synchronisation, damit Scrollposition und
/// Aktualisierungsrhythmus unverändert stabil bleiben. Records vergleichen per Wert.</summary>
internal static class DisplayListSync
{
    public static void SyncItems<T>(ObservableCollection<T> target, IReadOnlyList<T> items)
    {
        if (target.Count <= items.Count)
        {
            var isPrefix = true;
            for (var i = 0; i < target.Count; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(target[i], items[i]))
                {
                    isPrefix = false;
                    break;
                }
            }
            if (isPrefix)
            {
                for (var i = target.Count; i < items.Count; i++)
                    target.Add(items[i]);
                return;
            }
        }

        if (target.Count == items.Count)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(target[i], items[i]))
                    target[i] = items[i];
            }
            return;
        }

        target.Clear();
        foreach (var item in items)
            target.Add(item);
    }
}
