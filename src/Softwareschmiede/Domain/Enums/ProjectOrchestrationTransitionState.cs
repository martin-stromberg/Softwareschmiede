namespace Softwareschmiede.Domain.Enums;

/// <summary>Persistierter Übergangszustand der projektverankerten Orchestrierung beim
/// Moduswechsel. Der Zustand ist bewusst unabhängig vom eigentlichen Verarbeitungsmodus,
/// damit ein kontrollierter Abschluss auch über einen Anwendungsneustart nachvollziehbar bleibt.</summary>
public enum ProjectOrchestrationTransitionState
{
    /// <summary>Kein Übergang aktiv.</summary>
    None = 0,

    /// <summary>„Abschluss findet statt“: Bereits zugestellte/in Verarbeitung befindliche
    /// Ereignisse werden noch abgeschlossen; neue Ereignisse werden nicht mehr zugestellt.</summary>
    Completing = 1,
}
