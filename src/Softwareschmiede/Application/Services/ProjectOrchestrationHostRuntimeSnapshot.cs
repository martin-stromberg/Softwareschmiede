namespace Softwareschmiede.Application.Services;

/// <summary>Flüchtige Laufzeitinformationen eines projektbezogenen Orchestrierungs-Hosts.
/// Sie ergänzen die durable Persistenz um den aktuell sichtbaren Verarbeitungszustand und
/// werden niemals als alleinige Wahrheit für Zustellung oder Recovery verwendet.</summary>
/// <param name="CurrentSessionId">Aktuelle ACP-SessionId des laufenden Agenten.</param>
/// <param name="CurrentActivity">Endanwender-verständliche aktuelle Aktivität.</param>
/// <param name="LastUnhandledError">Letzter weiterhin offener Dauerfehler; <see langword="null"/> im fehlerfreien Lauf.</param>
/// <param name="ConsecutiveFailureCount">Anzahl aufeinanderfolgender Fehler des aktuellen Hosts.</param>
/// <param name="ControlledCompletionRequested">Ob der kontrollierte Abschluss eingeleitet ist.</param>
/// <param name="UserToolingInventorySummary">Geheimnisfreies benutzerbezogenes Devin-/MCP-Inventar, sofern das aktive Plugin eine solche Inventarisierung besitzt.</param>
public sealed record ProjectOrchestrationHostRuntimeSnapshot(
    string? CurrentSessionId,
    string CurrentActivity,
    string? LastUnhandledError,
    int ConsecutiveFailureCount,
    bool ControlledCompletionRequested,
    string? UserToolingInventorySummary = null);
