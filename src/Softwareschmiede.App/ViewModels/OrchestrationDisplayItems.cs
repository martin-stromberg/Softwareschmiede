using System.Collections.ObjectModel;
using Softwareschmiede.App.Localization;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.App.ViewModels;

/// <summary>Fachliche Art eines kombinierten Orchestrierungs-Warteschlangeneintrags.</summary>
public enum OrchestrationQueueEntryKind
{
    /// <summary>Vom Anwender formulierter Zwischenprompt.</summary>
    UserPrompt,

    /// <summary>Durable vorgehaltenes oder aktuell verarbeitetes Orchestrierungsereignis.</summary>
    Event,
}

/// <summary>Typsicherer, geheimnisfreier Eintrag der kombinierten Orchestrierungs-Warteschlange.
/// Ereignistexte werden ausschließlich aus der kuratierten Anzeigezeile gebildet; Rohpayloads und
/// technische Zustellprompts werden niemals in dieses Anzeigemodell übernommen.</summary>
public sealed record OrchestrationQueueDisplayItem
{
    /// <summary>Fachliche Art des Eintrags.</summary>
    public OrchestrationQueueEntryKind Kind { get; init; }

    /// <summary>Durable Prompt-ID für die Pending-only-Löschung; bei Ereignissen leer.</summary>
    public Guid? PromptId { get; init; }

    /// <summary>Lokalisierte Artbezeichnung (Zwischenprompt/Ereignis).</summary>
    public string KindLabel { get; init; } = string.Empty;

    /// <summary>Lokalisierter, verständlicher Zustand des Eintrags.</summary>
    public string StatusLabel { get; init; } = string.Empty;

    /// <summary>Kompakte lokale Zeitangabe, bei Prompts ergänzt um den Versuchszähler.</summary>
    public string TimestampLabel { get; init; } = string.Empty;

    /// <summary>Sichtbarer vollständiger Prompttext oder kuratierte Ereigniszeile.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Verständlicher Fehler-/Wiederherstellungshinweis ohne technische Rohdaten.</summary>
    public string ErrorText { get; init; } = string.Empty;

    /// <summary>True, während Zustellung oder Verarbeitung aktiv läuft.</summary>
    public bool IsProcessing { get; init; }

    /// <summary>True nur für noch wartende Zwischenprompts; Ereignisse sind grundsätzlich nicht löschbar.</summary>
    public bool CanDelete { get; init; }

    /// <summary>Bildet einen durable Zwischenprompt auf den Warteschlangeneintrag ab.</summary>
    public static OrchestrationQueueDisplayItem FromUserPrompt(ProjectOrchestrationUserPrompt prompt)
    {
        var retryPending = prompt.Status == ProjectOrchestrationUserPromptStatus.Pending && !string.IsNullOrWhiteSpace(prompt.DeliveryError);
        var label = prompt.Status switch
        {
            ProjectOrchestrationUserPromptStatus.Pending when retryPending => UiStrings.Get("Orch_QueueStatusRetryPending"),
            ProjectOrchestrationUserPromptStatus.Pending => UiStrings.Get("Orch_QueueStatusWaiting"),
            ProjectOrchestrationUserPromptStatus.Processing => UiStrings.Get("Orch_QueueStatusDelivering"),
            ProjectOrchestrationUserPromptStatus.Failed => UiStrings.Get("Orch_QueueStatusFailed"),
            _ => UiStrings.UserPromptStatusCompleted,
        };
        return new OrchestrationQueueDisplayItem
        {
            Kind = OrchestrationQueueEntryKind.UserPrompt,
            PromptId = prompt.Id,
            KindLabel = UiStrings.Get("Orch_QueueKindUserPrompt"),
            StatusLabel = label,
            TimestampLabel = $"{prompt.CreatedUtc.ToLocalTime():HH:mm:ss} — {string.Format(UiStrings.UserPromptAttemptsFormat, prompt.AttemptCount)}",
            Text = prompt.PromptText,
            ErrorText = prompt.DeliveryError ?? string.Empty,
            IsProcessing = prompt.Status == ProjectOrchestrationUserPromptStatus.Processing,
            CanDelete = prompt.Status == ProjectOrchestrationUserPromptStatus.Pending,
        };
    }

    /// <summary>Bildet ein durable Orchestrierungsereignis ausschließlich über den kuratierten,
    /// geheimnisfreien Text der Schritt-13-Kuratierung ab.</summary>
    public static OrchestrationQueueDisplayItem FromEvent(ProjectOrchestrationEvent orchestrationEvent)
    {
        var label = orchestrationEvent.Status switch
        {
            ProjectOrchestrationEventStatus.Pending => UiStrings.Get("Orch_QueueStatusWaiting"),
            ProjectOrchestrationEventStatus.Delivered => UiStrings.Get("Orch_QueueStatusDelivering"),
            ProjectOrchestrationEventStatus.Processing => UiStrings.Get("Orch_QueueStatusProcessing"),
            _ => UiStrings.UserPromptStatusCompleted,
        };
        return new OrchestrationQueueDisplayItem
        {
            Kind = OrchestrationQueueEntryKind.Event,
            KindLabel = UiStrings.Get("Orch_QueueKindEvent"),
            StatusLabel = label,
            TimestampLabel = orchestrationEvent.IngestedUtc.ToLocalTime().ToString("HH:mm:ss"),
            Text = ProjectOrchestrationEventTranscriptCurator.Curate(orchestrationEvent),
            ErrorText = string.IsNullOrWhiteSpace(orchestrationEvent.ProcessingError)
                ? string.Empty
                : UiStrings.Get("Orch_QueueEventRedeliveryHint"),
            IsProcessing = orchestrationEvent.Status is ProjectOrchestrationEventStatus.Delivered or ProjectOrchestrationEventStatus.Processing,
            CanDelete = false,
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
