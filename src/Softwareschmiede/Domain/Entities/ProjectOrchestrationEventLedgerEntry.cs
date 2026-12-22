namespace Softwareschmiede.Domain.Entities;

/// <summary>Persistenter, projektgebundener Bearbeitungszustand eines Orchestrierungsereignisses.
/// Das Ledger ersetzt eine agentenverwaltete Workspace-Datei und überlebt Sessionwechsel sowie
/// Host-Neustarts. Der fachliche Status bleibt bewusst ein kurzer stabiler Textwert des MCP-Vertrags.</summary>
public sealed class ProjectOrchestrationEventLedgerEntry
{
    /// <summary>Eindeutige ID des Ledger-Eintrags.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Token-gebundenes Projekt.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Stabiler Deduplizierungsschlüssel des Ereignisses.</summary>
    public string EventKey { get; set; } = string.Empty;

    /// <summary>Zuletzt bekannte lokale Zustellsequenz des Ereignisses; optional für manuelle Korrekturen.</summary>
    public long? LocalSequence { get; set; }

    /// <summary>Stabiler Bearbeitungszustand (<c>new</c>, <c>inProgress</c>, <c>completed</c>, <c>discarded</c>).</summary>
    public string Status { get; set; } = "new";

    /// <summary>Kurzer sachlicher Vermerk, insbesondere der Verwerfungsgrund.</summary>
    public string? Note { get; set; }

    /// <summary>Session, die den Eintrag zuletzt geändert hat.</summary>
    public string UpdatedBySessionId { get; set; } = string.Empty;

    /// <summary>Erzeugungszeitpunkt.</summary>
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Letzter Änderungszeitpunkt.</summary>
    public DateTimeOffset UpdatedUtc { get; set; }

    /// <summary>Navigationseigenschaft zum Projekt.</summary>
    public Project Project { get; set; } = null!;
}
