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

    /// <summary>Gibt an, ob ein korrelierter Turn in-flight ist — von der Turn-Zulassung eines
    /// <c>session/prompt</c>-Aufrufs bis zum korrelierten Turn-Abschluss bzw. einem terminalen
    /// Session-/Verbindungsende. Der Zustand besteht unabhängig davon, ob ein Aufrufer noch auf
    /// das Turn-Ende wartet, und bleibt auch während einer ausstehenden Berechtigungsanfrage
    /// <c>true</c> (die Permission gehört zum selben laufenden Turn).</summary>
    bool IsTurnInFlight { get; }

    /// <summary>Sendet einen Benutzerprompt als <c>session/prompt</c>-Request.</summary>
    /// <returns>Ein dem einzelnen Aufruf zugeordnetes <see cref="CliPromptSubmission"/>: Die Übergabe ist
    /// bestätigt, sobald der <c>session/prompt</c>-Frame vollständig unter dem Schreib-Lock in den
    /// Transportstrom geschrieben ist; das Turn-Ergebnis endet erst mit der korrelierten Response
    /// (<c>stopReason</c>). Solange ein vorheriger Turn in-flight ist (<see cref="IsTurnInFlight"/>),
    /// wird jeder weitere Aufruf atomar vor dem ersten Transportbyte synchron mit einer
    /// <see cref="InvalidOperationException"/> abgelehnt — die Übergabe ist dann nicht bestätigt, es
    /// entstehen niemals parallele <c>session/prompt</c>-Requests einer ACP-Session.</returns>
    CliPromptSubmission SendPromptAsync(string prompt, CancellationToken ct = default);

    /// <summary>Bricht den aktiven Turn per <c>session/cancel</c>-Notification ab.</summary>
    Task CancelTurnAsync(CancellationToken ct = default);

    /// <summary>Beantwortet eine ausstehende Interaktionsanfrage mit einer angebotenen Option.</summary>
    Task RespondToInteractionAsync(string requestId, string optionId, CancellationToken ct = default);

    /// <summary>Wird für jedes neu normalisierte Sitzungsereignis ausgelöst.</summary>
    event Action<AcpSessionEvent>? SessionUpdate;

    /// <summary>Wird ausgelöst, wenn eine neue Interaktionsanfrage eingeht.</summary>
    event Action<AcpPendingInteraction>? InteractionRequested;
}
