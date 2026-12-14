using Softwareschmiede.Infrastructure.Terminal;

namespace Softwareschmiede.Infrastructure.Acp;

/// <summary>Session-Vertrag einer als Agent-Client-Protocol-Server gehosteten KI-CLI.</summary>
public interface IAcpSession : ICliSession
{
    /// <summary>Die vom Agenten vergebene ACP-Sitzungs-ID.</summary>
    string SessionId { get; }

    /// <summary>Name des Agents aus der <c>initialize</c>-Antwort, falls vorhanden.</summary>
    string? AgentName { get; }

    /// <summary>Version des Agents aus der <c>initialize</c>-Antwort, falls vorhanden.</summary>
    string? AgentVersion { get; }

    /// <summary>Ausgehandelte ACP-Protokollversion.</summary>
    int ProtocolVersion { get; }

    /// <summary>Geordnetes, budgetiertes Ereignisprotokoll für die UI-Neuanbindung.</summary>
    IReadOnlyList<AcpSessionEvent> EventLog { get; }

    /// <summary>Alle aktuell ausstehenden Berechtigungs-/Interaktionsanfragen in Eingangsreihenfolge.</summary>
    IReadOnlyList<AcpPendingInteraction> PendingInteractions { get; }

    /// <summary>Älteste aktuell ausstehende Berechtigungs-/Interaktionsanfrage, falls vorhanden.</summary>
    AcpPendingInteraction? PendingInteraction { get; }

    /// <summary>Sendet einen Benutzerprompt als <c>session/prompt</c>-Request und wartet im
    /// Gegensatz zu <see cref="ICliSession.WritePromptAsync"/> die protokollseitige Antwort samt
    /// Turn-Ende/<c>stopReason</c> ab.</summary>
    Task SendPromptAsync(string prompt, CancellationToken ct = default);

    /// <summary>Bricht den aktiven Turn per <c>session/cancel</c>-Notification ab.</summary>
    Task CancelTurnAsync(CancellationToken ct = default);

    /// <summary>Beantwortet eine ausstehende Interaktionsanfrage mit einer angebotenen Option.</summary>
    Task RespondToInteractionAsync(string requestId, string optionId, CancellationToken ct = default);

    /// <summary>Wird für jedes neu normalisierte Sitzungsereignis ausgelöst.</summary>
    event Action<AcpSessionEvent>? SessionUpdate;

    /// <summary>Wird ausgelöst, wenn eine neue Interaktionsanfrage eingeht.</summary>
    event Action<AcpPendingInteraction>? InteractionRequested;
}
