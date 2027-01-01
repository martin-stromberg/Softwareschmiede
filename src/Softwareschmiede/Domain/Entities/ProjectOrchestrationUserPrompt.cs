using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Domain.Entities;

/// <summary>Durable Warteschlangenaufnahme eines Benutzer-Zwischenprompts an die
/// projektbezogene Orchestrierungs-Session. Die Zustellung erfolgt ausschließlich durch
/// den sequenzierten Projekt-Host — niemals direkt aus der UI — damit laufende Turns nicht
/// unbestimmt unterbrochen werden.</summary>
public sealed class ProjectOrchestrationUserPrompt
{
    /// <summary>Eindeutige ID der Prompt-Aufnahme.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>ID des zugehörigen Projekts.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Vollständiger Prompt-Text (fachlich auf 64 KiB UTF-8 begrenzt, niemals trunkiert).</summary>
    public string PromptText { get; set; } = string.Empty;

    /// <summary>Annahmezeitpunkt; bestimmt die FIFO-Zustellreihenfolge.</summary>
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Aktueller Zustellstand.</summary>
    public ProjectOrchestrationUserPromptStatus Status { get; set; } = ProjectOrchestrationUserPromptStatus.Pending;

    /// <summary>Anzahl bisheriger Zustellversuche.</summary>
    public int AttemptCount { get; set; }

    /// <summary>Beginn des aktuellen/letzten Zustellversuchs.</summary>
    public DateTimeOffset? StartedUtc { get; set; }

    /// <summary>Ende des letzten Zustellversuchs.</summary>
    public DateTimeOffset? CompletedUtc { get; set; }

    /// <summary>Letzte geheimnisfreie Zustelldiagnose.</summary>
    public string? DeliveryError { get; set; }

    /// <summary>Technische Host-Session-Kennung des letzten Versuchs.</summary>
    public string? SessionId { get; set; }

    /// <summary>Navigationseigenschaft zum Projekt.</summary>
    public Project Project { get; set; } = null!;
}
