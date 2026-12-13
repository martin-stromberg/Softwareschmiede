namespace Softwareschmiede.Domain.Entities;

/// <summary>Durable abgelegtes Ergebnis eines mutierenden MCP-Werkzeugaufrufs. Ermöglicht exakte
/// Idempotenz je Orchestrierungs-Session, Werkzeug und Request-ID, ohne Aktionen doppelt auszuführen.</summary>
public sealed class OrchestrationMcpIdempotentRequest
{
    /// <summary>Eindeutige ID des Idempotenzdatensatzes.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Token-gebundenes Projekt des Aufrufs.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Interne Orchestrierungs-Session des Aufrufs.</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>Name des mutierenden Werkzeugs.</summary>
    public string ToolName { get; set; } = string.Empty;

    /// <summary>Vom Aufrufer vergebener Idempotenzschlüssel (höchstens 128 Zeichen).</summary>
    public string RequestId { get; set; } = string.Empty;

    /// <summary>Kanonische JSON-Darstellung der validierten Aufrufargumente.</summary>
    public string CanonicalPayload { get; set; } = string.Empty;

    /// <summary>Serialisiertes fachliches Ergebnis im verbindlichen MCP-Ergebnisformat.</summary>
    public string ResponseJson { get; set; } = string.Empty;

    /// <summary>Erstausführungszeitpunkt.</summary>
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Navigationseigenschaft zum Projekt.</summary>
    public Project Project { get; set; } = null!;
}
