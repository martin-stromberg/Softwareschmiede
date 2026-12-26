using System.Collections.ObjectModel;
using Softwareschmiede.App.Localization;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.App.ViewModels;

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
                ShortenTechnicalId(entry.BatchId.Value.ToString()),
                ShortenTechnicalId(entry.CorrelationId))
            : string.Format(UiStrings.AuditTechnicalDetailCorrelation,
                ShortenTechnicalId(entry.CorrelationId));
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

    private static string ShortenTechnicalId(string id)
        => id.Length <= 8 ? id : id[..8] + "…";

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
    /// <summary>Synchronisiert eine sichtbare Liste positionsweise mit dem neuen fachlichen Stand.
    /// Unveränderte Präfixe bleiben objektstabil, echte Fortschreibungen werden einzeln ersetzt,
    /// einfache Einfügungen/Entfernungen werden gezielt abgebildet und neue Endelemente append-only
    /// angehängt. Nur wenn der Bestand am Ende überschüssig ist, wird dieser Rest entfernt; ein
    /// pauschaler Reset wird bewusst vermieden, damit Scrollposition und Selektion erhalten bleiben.</summary>
    public static void SyncItems<T>(ObservableCollection<T> target, IReadOnlyList<T> items)
    {
        var index = 0;
        while (index < items.Count)
        {
            if (index >= target.Count)
            {
                for (var appendIndex = index; appendIndex < items.Count; appendIndex++)
                    target.Add(items[appendIndex]);
                return;
            }

            if (EqualityComparer<T>.Default.Equals(target[index], items[index]))
            {
                index++;
                continue;
            }

            // Das aktuelle Ziel entspricht bereits dem nächsten Soll-Element: Es fehlt genau
            // das aktuelle Soll-Element an dieser Position.
            if (index + 1 < items.Count && EqualityComparer<T>.Default.Equals(target[index], items[index + 1]))
            {
                target.Insert(index, items[index]);
                index++;
                continue;
            }

            // Das nächste Ziel entspricht bereits dem aktuellen Soll-Element: Das aktuelle
            // Ziel-Element ist im neuen Stand entfallen.
            if (index + 1 < target.Count && EqualityComparer<T>.Default.Equals(target[index + 1], items[index]))
            {
                target.RemoveAt(index);
                continue;
            }

            // Keine erkennbare Verschiebung: Dasselbe logische Element wurde inhaltlich
            // fortgeschrieben und wird gezielt an seiner Position ersetzt.
            target[index] = items[index];
            index++;
        }

        while (target.Count > items.Count)
            target.RemoveAt(target.Count - 1);
    }
}
