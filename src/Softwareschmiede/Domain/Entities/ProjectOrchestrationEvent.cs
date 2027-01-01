using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Domain.Entities;

/// <summary>Projektbezogener durabler Ereignisspeicher-Eintrag der smarten Orchestrierung.
/// Hält normalisierte SCM-Ereignisse verlustfrei vor der Zustellung vor, führt den
/// Zustell-/Verarbeitungsstand (Batch-Lifecycle) und trägt die lokale monotone, lückenlose
/// Zustellsequenz je Projekt sowie die serverseitige Transportsequenz als reines
/// Herkunfts-/Korrelationsfeld.</summary>
public sealed class ProjectOrchestrationEvent
{
    /// <summary>Eindeutige ID des Ereigniseintrags.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>ID des zugehörigen Projekts.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Lokale monotone, lückenlose Zustellsequenz je Projekt (ab 1). Verbindliche
    /// Ordnungs- und Fortschrittsmarke für Batchbildung, Zustellstand und die
    /// <c>afterSequence</c>-Abrufsemantik; unabhängig vom serverseitigen Transport.</summary>
    public long LocalSequence { get; set; }

    /// <summary>Serverseitige Transportsequenz der Work-Order als reines Herkunfts-/Korrelationsfeld
    /// (Diagnose, Moduswechsel-Verarbeitungsstand); <see langword="null"/> für Ereignisse ohne
    /// serverseitige Herkunft.</summary>
    public long? ServerSequence { get; set; }

    /// <summary>Deduplizierungsschlüssel des normalisierten Ereignisses (eindeutig je Projekt).</summary>
    public string EventKey { get; set; } = string.Empty;

    /// <summary>Roher Ereignistyp (<c>event.action</c>), z. B. <c>issues.opened</c>.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Normalisierte Ereignisart (logischer Typ).</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Zustellungs-ID des Webhooks (<c>X-GitHub-Delivery</c>) soweit vorhanden.</summary>
    public string? DeliveryId { get; set; }

    /// <summary>Normalisiertes Ereignis als JSON (unbegrenztes Textfeld).</summary>
    public string NormalizedPayload { get; set; } = string.Empty;

    /// <summary>Rohpayload des Ereignisses, ggf. auf 256 KiB trunkiert; <see langword="null"/>,
    /// wenn keine Rohpayload übermittelt wurde.</summary>
    public string? RawPayload { get; set; }

    /// <summary>Kennzeichnet, dass die Rohpayload trunkiert gespeichert wurde.</summary>
    public bool RawPayloadTruncated { get; set; }

    /// <summary>SHA-256-Hash (hex, kleingeschrieben) der vollständigen Original-Rohpayload,
    /// vor einer etwaigen Trunkierung gebildet; <see langword="null"/> ohne Rohpayload.</summary>
    public string? RawPayloadSha256 { get; set; }

    /// <summary>Fachlicher Zeitpunkt des Ereignisses aus der Payload.</summary>
    public DateTimeOffset OccurredUtc { get; set; }

    /// <summary>Zeitpunkt der durablen Aufnahme in den projektbezogenen Speicher.</summary>
    public DateTimeOffset IngestedUtc { get; set; }

    /// <summary>Zustell-/Verarbeitungsstand (Batch-Lifecycle).</summary>
    public ProjectOrchestrationEventStatus Status { get; set; } = ProjectOrchestrationEventStatus.Pending;

    /// <summary>ID des Zustell-Batches, dem das Ereignis zugeordnet ist; <see langword="null"/>
    /// solange es vorgehalten wird.</summary>
    public Guid? BatchId { get; set; }

    /// <summary>Zeitpunkt der Zustellung im Batch.</summary>
    public DateTimeOffset? DeliveredUtc { get; set; }

    /// <summary>Zeitpunkt des Verarbeitungsabschlusses.</summary>
    public DateTimeOffset? CompletedUtc { get; set; }

    /// <summary>Letzte Verarbeitungsdiagnose bei einem fehlgeschlagenen Verarbeitungsversuch.</summary>
    public string? ProcessingError { get; set; }

    /// <summary>Navigationseigenschaft zum Projekt.</summary>
    public Project Project { get; set; } = null!;
}
