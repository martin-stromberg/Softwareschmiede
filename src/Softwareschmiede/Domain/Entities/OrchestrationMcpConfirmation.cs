namespace Softwareschmiede.Domain.Entities;

/// <summary>Einmalige Bestätigungskennung der MCP-Sicherheitsschranke bei laufender KI-Ausführung.
/// Die Kennung ist projekt-, session-, werkzeug-, aufgaben- und payloadgebunden, verfällt nach
/// fünf Minuten und wird beim ersten erfolgreichen Konsum invalidiert.</summary>
public sealed class OrchestrationMcpConfirmation
{
    /// <summary>Eindeutige ID des Bestätigungsdatensatzes; zugleich die externe confirmationId.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Token-gebundenes Projekt.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Interne Orchestrierungs-Session.</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>Aufgabe, auf die sich die bestätigte Aktion bezieht.</summary>
    public Guid WorkItemId { get; set; }

    /// <summary>Name des bestätigungspflichtigen Werkzeugs.</summary>
    public string ToolName { get; set; } = string.Empty;

    /// <summary>SHA-256-Hash der fachlichen Aktionspayload ohne Idempotenz-/Bestätigungsfelder.</summary>
    public string ActionPayloadHash { get; set; } = string.Empty;

    /// <summary>Erzeugungszeitpunkt.</summary>
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Ablaufzeitpunkt der Bestätigung.</summary>
    public DateTimeOffset ExpiresUtc { get; set; }

    /// <summary>Konsumzeitpunkt; <see langword="null"/> solange die Kennung unbenutzt ist.</summary>
    public DateTimeOffset? ConsumedUtc { get; set; }

    /// <summary>Navigationseigenschaft zum Projekt.</summary>
    public Project Project { get; set; } = null!;
}
