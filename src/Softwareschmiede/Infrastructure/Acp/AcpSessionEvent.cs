using System.Text.Json;

namespace Softwareschmiede.Infrastructure.Acp;

/// <summary>Art eines normalisierten ACP-Sitzungsereignisses.</summary>
public enum AcpSessionEventKind
{
    /// <summary>Textchunk der Agentenantwort.</summary>
    AgentMessage,
    /// <summary>Textchunk einer Agenten-Denkspur.</summary>
    Thought,
    /// <summary>Textchunk einer Benutzernachricht.</summary>
    UserMessage,
    /// <summary>Tool-Aufruf oder Statusaktualisierung eines Tool-Aufrufs.</summary>
    ToolCall,
    /// <summary>Planaktualisierung des Agenten.</summary>
    Plan,
    /// <summary>Modus- oder sonstige Protokollnotiz.</summary>
    Notice,
    /// <summary>Fehler- oder Diagnoseeintrag.</summary>
    Error,
}

/// <summary>Ein Eintrag eines strukturierten ACP-Plans.</summary>
/// <param name="Content">Inhalt des Planeintrags.</param>
/// <param name="Priority">Optionale Priorität aus dem Protokoll.</param>
/// <param name="Status">Optionaler Status aus dem Protokoll.</param>
public sealed record AcpPlanEntry(string Content, string? Priority, string? Status);

/// <summary>Normalisiertes, geordnetes Ereignis einer ACP-Sitzung. Grundlage für Renderer,
/// Reattach-Hydration und Diagnoseauswertung.</summary>
public sealed record AcpSessionEvent
{
    /// <summary>Fortlaufende Sequenznummer innerhalb der Sitzung.</summary>
    public long Sequence { get; init; }

    /// <summary>Art des Ereignisses.</summary>
    public AcpSessionEventKind Kind { get; init; }

    /// <summary>UTC-Zeitpunkt des Empfangs.</summary>
    public DateTimeOffset TimestampUtc { get; init; }

    /// <summary>Textnutzlast für Nachrichten-, Gedanken- und Notizereignisse.</summary>
    public string? Text { get; init; }

    /// <summary>Korrelations-ID eines Tool-Aufrufs.</summary>
    public string? ToolCallId { get; init; }

    /// <summary>Titel oder Anzeigename eines Tool-Aufrufs.</summary>
    public string? Title { get; init; }

    /// <summary>Protokollstatus eines Tool-Aufrufs.</summary>
    public string? Status { get; init; }

    /// <summary>Planeinträge bei <see cref="AcpSessionEventKind.Plan"/>.</summary>
    public IReadOnlyList<AcpPlanEntry>? PlanEntries { get; init; }

    /// <summary>Unveränderte JSON-Nutzlast des Protokollereignisses.</summary>
    public JsonElement RawPayload { get; init; }
}

/// <summary>Eine vom Agenten angebotene Options einer Berechtigungsanfrage.</summary>
/// <param name="OptionId">Protokoll-ID der Option.</param>
/// <param name="Name">Anzeigename der Option.</param>
/// <param name="Kind">Optionaler Optionskind aus dem Protokoll.</param>
public sealed record AcpPermissionOption(string OptionId, string Name, string? Kind);

/// <summary>Ausstehende <c>session/request_permission</c>-Anfrage einer ACP-Sitzung.</summary>
public sealed class AcpPendingInteraction
{
    /// <summary>Erstellt eine neue ausstehende Interaktion.</summary>
    /// <param name="requestId">JSON-RPC-Anforderungs-ID.</param>
    /// <param name="toolCallId">Optionale Tool-Call-ID des Kontexts.</param>
    /// <param name="title">Optionaler Anzeigetitel des Kontexts.</param>
    /// <param name="options">Vom Agenten angebotene Optionen.</param>
    /// <param name="rawPayload">Unveränderte JSON-Nutzlast der Anfrage.</param>
    public AcpPendingInteraction(string requestId, string? toolCallId, string? title,
        IReadOnlyList<AcpPermissionOption> options, JsonElement rawPayload)
    {
        RequestId = requestId;
        ToolCallId = toolCallId;
        Title = title;
        Options = options;
        RawPayload = rawPayload;
    }

    /// <summary>JSON-RPC-Anforderungs-ID.</summary>
    public string RequestId { get; }

    /// <summary>Tool-Call-ID des Kontexts, falls vorhanden.</summary>
    public string? ToolCallId { get; }

    /// <summary>Anzeigetitel des Kontexts, falls vorhanden.</summary>
    public string? Title { get; }

    /// <summary>Endanwender-verständlicher Titel mit Fallback bei fehlender Agentenangabe.</summary>
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title)
        ? "Der Agent benötigt eine Berechtigung für den nächsten Schritt."
        : Title!;

    /// <summary>Vom Agenten angebotene Optionen.</summary>
    public IReadOnlyList<AcpPermissionOption> Options { get; }

    /// <summary>Unveränderte JSON-Nutzlast der Anfrage.</summary>
    public JsonElement RawPayload { get; }

    /// <summary>Gibt an, ob die Anfrage bereits beantwortet oder geschlossen wurde.</summary>
    public bool IsAnswered { get; internal set; }

    /// <summary>Die gewählte Options-ID oder <c>cancelled</c>.</summary>
    public string? AnsweredOptionId { get; internal set; }
}
