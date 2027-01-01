namespace Softwareschmiede.Domain.Enums;

/// <summary>Zustellstand eines durable angenommenen Benutzer-Zwischenprompts an die
/// projektbezogene Orchestrierungs-Session.</summary>
public enum ProjectOrchestrationUserPromptStatus
{
    /// <summary>Durable vorgehalten und noch nicht zugestellt.</summary>
    Pending,

    /// <summary>Zustellung läuft gerade im sequenzierten Orchestrierungshost.</summary>
    Processing,

    /// <summary>Der Prompt-Frame wurde am Turn-Ende quittiert.</summary>
    Completed,

    /// <summary>Die Zustellung ist endgültig als fehlerhaft sichtbar (ohne automatische Wiederholung).</summary>
    Failed,
}
