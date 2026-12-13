namespace Softwareschmiede.Domain.Enums;

/// <summary>Zustell-/Verarbeitungsstand eines projektbezogenen Orchestrierungsereignisses
/// (Zustell-Batch-Lifecycle).</summary>
public enum ProjectOrchestrationEventStatus
{
    /// <summary>Durable vorgehalten, noch nicht zugestellt.</summary>
    Pending,

    /// <summary>In einem Batch an die Orchestrierung zugestellt.</summary>
    Delivered,

    /// <summary>In Verarbeitung durch die Orchestrierungs-Session.</summary>
    Processing,

    /// <summary>Verarbeitung abgeschlossen.</summary>
    Completed,
}
