namespace Softwareschmiede.Domain.Entities;

/// <summary>Durable monotone Verarbeitungsmarke eines logischen serverseitigen Ereignisstroms
/// der smarten Orchestrierung. Sie dokumentiert die höchste erfolgreich durable aufgenommene
/// serverseitige Transportsequenz samt EventKey und ist Grundlage des Nachweises, dass beim
/// Rückwechsel in die klassische Überwachung keine smart verarbeiteten Ereignisse erneut
/// klassisch verarbeitet werden.</summary>
public sealed class ProjectOrchestrationStreamWatermark
{
    /// <summary>Eindeutige ID des Watermark-Eintrags.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Lesbarer, geheimnisfreier logischer Stromschlüssel aus Provider-Installations schlüssel,
    /// Host und Repository-Identität.</summary>
    public string StreamKey { get; set; } = string.Empty;

    /// <summary>SHA-256-Hash (hex, kleingeschrieben) des normierten <see cref="StreamKey"/> als
    /// fester Eindeutigkeitsindex unabhängig von der Länge des lesbaren Schlüssels.</summary>
    public string StreamKeySha256 { get; set; } = string.Empty;

    /// <summary>Projekt, dem der Strom zuletzt eindeutig zugeordnet wurde.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Höchste durable aufgenommene monotone serverseitige Transportsequenz dieses Stroms.</summary>
    public long LastServerSequence { get; set; }

    /// <summary>EventKey der zuletzt durable aufgenommenen höchsten Sequenzmarke.</summary>
    public string LastEventKey { get; set; } = string.Empty;

    /// <summary>UTC-Zeitpunkt der letzten Watermark-Aktualisierung.</summary>
    public DateTimeOffset UpdatedUtc { get; set; }

    /// <summary>Navigationseigenschaft zum Projekt.</summary>
    public Project Project { get; set; } = null!;
}
