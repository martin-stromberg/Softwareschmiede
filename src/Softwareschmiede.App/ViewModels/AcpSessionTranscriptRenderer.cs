using System.Collections.ObjectModel;
using System.Globalization;
using Softwareschmiede.App.Localization;
using Softwareschmiede.Infrastructure.Acp;

namespace Softwareschmiede.App.ViewModels;

/// <summary>Datenquellen-neutrale Aufbereitung eines chronologischen ACP-Ereignisstroms in die
/// gerenderten Chat-Karten. Diese Klasse enthält bewusst die gesamte verbindliche Verlaufslogik
/// (Chunk-Zusammenführung, Tool-Korrelation, Zeitmarken, Status- und Sprecheraufbereitung), damit
/// Aufgaben-Chat und Projektchat nachweislich dieselbe Rendering-Grundlage verwenden.</summary>
public sealed class AcpSessionTranscriptRenderer
{
    private readonly Func<string?> _agentDisplayName;
    private readonly TimeProvider _timeProvider;
    private readonly HashSet<long> _seenSequences = [];
    private readonly HashSet<DateTimeOffset> _markedLocalMinutes = [];
    private DateOnly? _lastTimeMarkerDate;
    private static string FallbackToolText => UiStrings.Get("Acp_FallbackToolText");

    /// <summary>Erstellt einen leeren Renderer.</summary>
    /// <param name="agentDisplayName">Liefert den aktuell bekannten Anzeigenamen des Agenten.</param>
    /// <param name="timeProvider">Optionaler Zeitgeber für die lokale Zeitzone der Zeitmarken.</param>
    public AcpSessionTranscriptRenderer(Func<string?> agentDisplayName, TimeProvider? timeProvider = null)
    {
        _agentDisplayName = agentDisplayName;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Gerenderte Verlaufseinträge in Protokollreihenfolge.</summary>
    public ObservableCollection<AcpSessionEntry> Entries { get; } = [];

    /// <summary>Leert den gerenderten Verlauf und sämtliche Dedupe-/Zeitmarkenzustände.</summary>
    public void Reset()
    {
        Entries.Clear();
        _seenSequences.Clear();
        _markedLocalMinutes.Clear();
        _lastTimeMarkerDate = null;
    }

    /// <summary>Fügt ein chronologisches Sitzungsereignis dem gerenderten Verlauf hinzu.</summary>
    public void AppendEvent(AcpSessionEvent sessionEvent)
    {
        // Die Deduplizierung ist bewusst von der gerenderten Liste entkoppelt: Das Chunk-Merging
        // überschreibt die Sequenznummer einer wachsenden Karte mit der des jeweils letzten Chunks,
        // wodurch die eingeschmolzenen Zwischensequenzen in Entries nicht mehr existieren. Träfe
        // eine solche Sequenz über das Hydratisierungs-Überlappungsfenster (erst abonnieren, dann
        // EventLog-Snapshot) erneut ein, würde sie ohne dieses HashSet als doppelte Teil-Karte erscheinen.
        // Sequenz 0 ist der Initialwert manuell erzeugter Testereignisse ohne echte Protokollsequenz
        // und wird deshalb nie als Duplikat gewertet.
        if (sessionEvent.Sequence > 0 && !_seenSequences.Add(sessionEvent.Sequence))
            return;

        var entry = Map(sessionEvent);
        if (entry is null)
            return;

        // Jede sichtbare Ausgabe läuft zuerst durch dieselbe ereigniszeitpunktbasierte
        // Zeitmarken-Ableitung — live wie hydratisiert. Die Marke wird höchstens einmal je
        // lokaler Minuten-Belegung eingefügt und danach niemals verändert oder entfernt.
        EnsureTimeMarker(sessionEvent);

        if (entry.Kind == AcpSessionEntryKind.ToolCall && !string.IsNullOrWhiteSpace(entry.ToolCallId))
        {
            var existingIndex = -1;
            for (var i = Entries.Count - 1; i >= 0; i--)
            {
                if (Entries[i].Kind == AcpSessionEntryKind.ToolCall && Entries[i].ToolCallId == entry.ToolCallId)
                {
                    existingIndex = i;
                    break;
                }
            }
            if (existingIndex >= 0)
            {
                // tool_call_update trägt typischerweise nur das Status-Delta und lässt Titel/Text weg.
                // Ohne Zusammenführung würde der Update-Eintrag den ursprünglichen Aufruf verdrängen
                // und Titel sowie Inhalt aus der Ansicht löschen. Die einmalige fortgeschriebene Karte
                // wird danach verbindlich ans aktuelle Verlaufsende verschoben: So bleibt ihre Position
                // eine reine Funktion der Ereignissequenz und bei Hydratisierung exakt reproduzierbar.
                var existing = Entries[existingIndex];
                var mergedTitle = entry.Title ?? existing.Title;
                var mergedText = string.IsNullOrWhiteSpace(entry.Text)
                    || string.Equals(entry.Text, entry.ToolCallId, StringComparison.Ordinal)
                    || string.Equals(entry.Text, FallbackToolText, StringComparison.Ordinal)
                    ? existing.Text
                    : entry.Text;
                var merged = entry with
                {
                    Title = mergedTitle,
                    Text = mergedText,
                    ToolLine = BuildToolLine(mergedTitle, mergedText),
                };
                Entries.RemoveAt(existingIndex);
                Entries.Add(merged);
                return;
            }
        }

        if (IsTextEntryKind(entry.Kind) && Entries.Count > 0)
        {
            var lastIndex = Entries.Count - 1;
            var last = Entries[lastIndex];
            if (last.Kind == entry.Kind
                && entry.Sequence == last.Sequence + 1
                && GetLocalMinute(last.TimestampUtc) == GetLocalMinute(entry.TimestampUtc))
            {
                // agent_*_chunk ist ein Transport-Stück einer Nachricht, keine eigene Chat-Antwort.
                // Ununterbrochen aufeinanderfolgende Chunks derselben Sprecherart werden daher als
                // eine wachsende, lesbare Karte gerendert statt als viele kleine Einzelkarten. Das
                // Merging endet ausdrücklich an jeder Minutengrenze, damit die Zeitmarke der neuen
                // Minute an ihrer chronologisch korrekten Position zwischen beiden Textteilen steht.
                Entries[lastIndex] = last with
                {
                    Sequence = entry.Sequence,
                    TimestampUtc = entry.TimestampUtc,
                    Text = last.Text + entry.Text,
                };
                return;
            }
        }

        Entries.Add(entry);
    }

    /// <summary>Fügt einen nicht aus dem Ereignisstrom abgeleiteten kurzen Hinweis direkt hinzu.
    /// Dieser Weg bleibt bewusst auf die wenigen lokalen UI-Klärungen beschränkt.</summary>
    public void AddLocalNotice(string text)
    {
        Entries.Add(new AcpSessionEntry
        {
            Kind = AcpSessionEntryKind.Notice,
            TimestampUtc = _timeProvider.GetUtcNow(),
            Heading = UiStrings.Get("Acp_HeadingNotice"),
            Text = text,
        });
    }

    /// <summary>Fügt bei der ersten sichtbaren Ausgabe einer lokalen Minute genau eine unveränderliche
    /// Zeitmarke am aktuellen Verlaufsende ein. Die Entscheidung nutzt ausschließlich den im Ereignis
    /// mitgeführten UTC-Zeitpunkt und die konfigurierte lokale Benutzerzeitzone — niemals den Render-
    /// oder Öffnungszeitpunkt. Bereits markierte Minuten bleiben markiert, auch wenn eine Tool-Karte
    /// später an das Ende verschoben wird; dies ist die verbindlich akzeptierte Voraussetzung für den
    /// dokumentierten Randfall einer verwaisten Marke.</summary>
    private void EnsureTimeMarker(AcpSessionEvent sessionEvent)
    {
        var minute = GetLocalMinute(sessionEvent.TimestampUtc);
        if (!_markedLocalMinutes.Add(minute))
            return;

        var date = DateOnly.FromDateTime(minute.DateTime);
        var includeDate = _lastTimeMarkerDate is null || _lastTimeMarkerDate.Value != date;
        _lastTimeMarkerDate = date;
        var timeText = minute.ToString("HH:mm", CultureInfo.InvariantCulture);
        Entries.Add(new AcpSessionEntry
        {
            Sequence = sessionEvent.Sequence,
            Kind = AcpSessionEntryKind.TimeMarker,
            TimestampUtc = sessionEvent.TimestampUtc,
            Text = includeDate
                ? minute.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)
                : timeText,
            AutomationName = string.Format(UiStrings.Get("Acp_TimeMarkerAutomationFormat"), timeText),
        });
    }

    private DateTimeOffset GetLocalMinute(DateTimeOffset timestampUtc)
    {
        var local = TimeZoneInfo.ConvertTime(timestampUtc, _timeProvider.LocalTimeZone);
        return new DateTimeOffset(
            local.Year,
            local.Month,
            local.Day,
            local.Hour,
            local.Minute,
            0,
            local.Offset);
    }

    private static bool IsTextEntryKind(AcpSessionEntryKind kind)
        => kind is AcpSessionEntryKind.AgentMessage or AcpSessionEntryKind.Thought or AcpSessionEntryKind.UserMessage;

    private AcpSessionEntry? Map(AcpSessionEvent sessionEvent)
    {
        var kind = sessionEvent.Kind switch
        {
            AcpSessionEventKind.AgentMessage => AcpSessionEntryKind.AgentMessage,
            AcpSessionEventKind.Thought => AcpSessionEntryKind.Thought,
            AcpSessionEventKind.UserMessage => AcpSessionEntryKind.UserMessage,
            AcpSessionEventKind.ToolCall => AcpSessionEntryKind.ToolCall,
            AcpSessionEventKind.Plan => AcpSessionEntryKind.Plan,
            AcpSessionEventKind.Error => AcpSessionEntryKind.Error,
            _ => AcpSessionEntryKind.Notice,
        };

        var agentDisplayName = string.IsNullOrWhiteSpace(_agentDisplayName()) ? UiStrings.Get("Acp_HeadingAiFallback") : _agentDisplayName()!;
        var heading = kind switch
        {
            AcpSessionEntryKind.AgentMessage => agentDisplayName,
            AcpSessionEntryKind.Thought => string.Format(UiStrings.Get("Acp_HeadingThoughtFormat"), agentDisplayName),
            AcpSessionEntryKind.UserMessage => UiStrings.Get("Acp_HeadingUser"),
            AcpSessionEntryKind.ToolCall => UiStrings.Get("Acp_HeadingTool"),
            AcpSessionEntryKind.Plan => UiStrings.Get("Acp_HeadingPlan"),
            AcpSessionEntryKind.Error => UiStrings.Get("Acp_HeadingError"),
            _ => UiStrings.Get("Acp_HeadingNotice"),
        };

        var text = sessionEvent.Text ?? string.Empty;
        if (sessionEvent.Kind == AcpSessionEventKind.Plan && sessionEvent.PlanEntries is not null)
            text = string.Join(Environment.NewLine, sessionEvent.PlanEntries.Select((entry, index) => $"{index + 1}. {entry.Content}"));

        if (string.IsNullOrWhiteSpace(text) && sessionEvent.Kind == AcpSessionEventKind.ToolCall)
            text = sessionEvent.Title ?? FallbackToolText;

        var statusText = TranslateStatus(sessionEvent.Status);
        var isCollapsible = kind == AcpSessionEntryKind.UserMessage && IsCollapsibleText(text);

        return new AcpSessionEntry
        {
            Sequence = sessionEvent.Sequence,
            Kind = kind,
            TimestampUtc = sessionEvent.TimestampUtc,
            Text = text,
            Title = sessionEvent.Title,
            Status = sessionEvent.Status,
            StatusText = statusText,
            ToolCallId = sessionEvent.ToolCallId,
            SessionId = sessionEvent.SessionId,
            Heading = heading,
            ToolLine = kind == AcpSessionEntryKind.ToolCall ? BuildToolLine(sessionEvent.Title, text) : null,
            StatusGlyph = kind == AcpSessionEntryKind.ToolCall ? StatusToGlyph(sessionEvent.Status) : null,
            StatusAutomationText = kind == AcpSessionEntryKind.ToolCall && statusText is not null ? string.Format(UiStrings.Get("Acp_ToolStatusAutomationFormat"), statusText) : null,
            IsCollapsible = isCollapsible,
            CollapsedText = isCollapsible ? BuildCollapsedText(text) : null,
        };
    }

    /// <summary>Ein Prompt gilt als aufklappbar, wenn er mehrere Zeilen umfasst oder eine einzelne
    /// Zeile deutlich über das hinausgeht, was im kompakten Verlauf ohnehin sichtbar wäre.</summary>
    private static bool IsCollapsibleText(string text)
        => text.Contains('\n', StringComparison.Ordinal) || text.Length > CollapsibleLengthThreshold;

    private const int CollapsibleLengthThreshold = 140;
    private const int CollapsedPreviewLength = 100;

    private static string BuildCollapsedText(string text)
    {
        var firstLine = text.Split('\n')[0].TrimEnd('\r');
        return firstLine.Length <= CollapsedPreviewLength
            ? firstLine + " …"
            : string.Concat(firstLine.AsSpan(0, CollapsedPreviewLength), " …");
    }

    private static string BuildToolLine(string? title, string text)
    {
        var source = !string.IsNullOrWhiteSpace(title) ? title! : text;
        var firstLine = source.Split('\n')[0].TrimEnd('\r');
        return firstLine.Trim();
    }

    private static string StatusToGlyph(string? status) => status switch
    {
        "completed" => "✓",
        "failed" => "✗",
        "cancelled" or "canceled" => "⊘",
        _ => "⟳",
    };

    private static string? TranslateStatus(string? status) => status switch
    {
        null or "" => null,
        "pending" => UiStrings.Get("Acp_StatusPending"),
        "in_progress" => UiStrings.Get("Acp_StatusInProgress"),
        "completed" => UiStrings.Get("Acp_StatusCompleted"),
        "failed" => UiStrings.Get("Acp_StatusFailed"),
        "cancelled" or "canceled" => UiStrings.Get("Acp_StatusCancelled"),
        _ => status,
    };
}
