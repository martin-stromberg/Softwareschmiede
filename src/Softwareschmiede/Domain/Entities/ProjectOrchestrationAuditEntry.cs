namespace Softwareschmiede.Domain.Entities;

/// <summary>Projektbezogener Audit-Eintrag der Orchestrierung. Korreliert eine kontrollierte
/// Orchestrierungsaktion (MCP-Werkzeugaufruf) batchbezogen mit dem zugestellten Ereigniskontext.
/// Enthält niemals Geheimnisse; Parameter werden ausschließlich redigiert abgelegt.</summary>
public sealed class ProjectOrchestrationAuditEntry
{
    /// <summary>Eindeutige ID des Audit-Eintrags.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>ID des zugehörigen Projekts (Pflichtfeld, indiziert).</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Normalisierte Repository-Korrelation (kanonischer Schlüssel der Repository-Adresse)
    /// als Pflichtfeld; indiziert.</summary>
    public string CanonicalRepositoryAddress { get; set; } = string.Empty;

    /// <summary>Node-ID des Repositories beim Provider, soweit bekannt.</summary>
    public string? RepositoryNodeId { get; set; }

    /// <summary>Interne Kennung der Orchestrierungs-Session, soweit vorhanden.</summary>
    public string? SessionId { get; set; }

    /// <summary>Kennung des CLI-Laufs, soweit vorhanden.</summary>
    public string? CliRunId { get; set; }

    /// <summary>ID des zum Aufrufzeitpunkt offenen Zustell-Batches (batchbezogene Kausalität).</summary>
    public Guid? BatchId { get; set; }

    /// <summary>Optionale Einzelereignis-ID, soweit die Aktion einem konkreten Ereignis zugeordnet ist.</summary>
    public Guid? EventId { get; set; }

    /// <summary>Name des aufgerufenen Werkzeugs.</summary>
    public string ToolName { get; set; } = string.Empty;

    /// <summary>Request-ID/Idempotenzschlüssel des Aufrufs (höchstens 128 Zeichen).</summary>
    public string? RequestId { get; set; }

    /// <summary>Wesentliche Aufrufparameter in redigierter Form (ohne Geheimnisse).</summary>
    public string? RedactedParameters { get; set; }

    /// <summary>Bestätigungs-/Konfliktkennung, soweit die Aktion eine Bestätigung erforderte.</summary>
    public string? ConfirmationId { get; set; }

    /// <summary>Vermerk, ob ein Bestätigungs-Flag verwendet wurde.</summary>
    public bool ConfirmationUsed { get; set; }

    /// <summary>Ergebnis des Aufrufs (z. B. <c>Success</c>, <c>Error</c>, <c>Conflict</c>).</summary>
    public string Outcome { get; set; } = string.Empty;

    /// <summary>Stabler Fehlercode bei einem fehlgeschlagenen Aufruf.</summary>
    public string? ErrorCode { get; set; }

    /// <summary>Zeitpunkt des Aufrufs.</summary>
    public DateTimeOffset TimestampUtc { get; set; }

    /// <summary>Technische Korrelations-ID des Aufrufs.</summary>
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>Navigationseigenschaft zum Projekt.</summary>
    public Project Project { get; set; } = null!;
}
