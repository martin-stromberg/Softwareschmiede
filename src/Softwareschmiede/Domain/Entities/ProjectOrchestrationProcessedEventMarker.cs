namespace Softwareschmiede.Domain.Entities;

/// <summary>Minimale, inhaltsfreie Verarbeitungsmarke eines smart durable aufgenommenen
/// Orchestrierungsereignisses. Sie überlebt die fachliche Retention der payloadtragenden
/// Ereigniszeile und verhindert damit auch nach langen Serverrückständen oder späterer
/// Reconciliation eine erneute klassische oder smarte Verarbeitung desselben Ereignisses.
/// Die Marke enthält bewusst keine Titel, Texte, Payloads, Logins oder Repositoryinhalte.</summary>
public sealed class ProjectOrchestrationProcessedEventMarker
{
    /// <summary>Eindeutige ID der Verarbeitungsmarke.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>ID des Projekts, dem das Ereignis bei der durable Aufnahme zugeordnet war.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Inhalts- und versionsbewusster, nicht rückrechenbarer Ereignisschlüssel.</summary>
    public string EventKey { get; set; } = string.Empty;

    /// <summary>Zustellungs-ID des Webhooks (<c>X-GitHub-Delivery</c>) soweit vorhanden.</summary>
    public string? DeliveryId { get; set; }

    /// <summary>Serverseitige Transportsequenz als Korrelationsfeld, soweit vorhanden.</summary>
    public long? ServerSequence { get; set; }

    /// <summary>UTC-Zeitpunkt der ersten durable Aufnahme des Ereignisses.</summary>
    public DateTimeOffset IngestedUtc { get; set; }

    /// <summary>Navigationseigenschaft zum Projekt.</summary>
    public Project Project { get; set; } = null!;
}
