namespace Softwareschmiede.Application.Services;

/// <summary>Flüchtiger Laufzeitzustand des aktiven Orchestrierungs-Plugins eines Hosts.</summary>
public enum OrchestrationPluginRuntimeState
{
    /// <summary>Kein Plugin-Kontext bekannt (kein Host oder noch kein Sessionstart).</summary>
    Inactive = 0,

    /// <summary>Der Host läuft, aber es besteht aktuell keine aktive Agentensession.</summary>
    Ready = 1,

    /// <summary>Eine Agentensession des Plugins ist aktiv.</summary>
    Active = 2,

    /// <summary>Der Host hat einen offenen, nicht behandelten Dauerfehler.</summary>
    Faulted = 3,
}

/// <summary>Flüchtige Laufzeitinformationen eines projektbezogenen Orchestrierungs-Hosts.
/// Sie ergänzen die durable Persistenz um den aktuell sichtbaren Verarbeitungszustand und
/// werden niemals als alleinige Wahrheit für Zustellung oder Recovery verwendet.</summary>
/// <param name="CurrentSessionId">Aktuelle ACP-SessionId des laufenden Agenten.</param>
/// <param name="CurrentActivity">Endanwender-verständliche aktuelle Aktivität.</param>
/// <param name="LastUnhandledError">Letzter weiterhin offener Dauerfehler; <see langword="null"/> im fehlerfreien Lauf.</param>
/// <param name="ConsecutiveFailureCount">Anzahl aufeinanderfolgender Fehler des aktuellen Hosts.</param>
/// <param name="ControlledCompletionRequested">Ob der kontrollierte Abschluss eingeleitet ist.</param>
/// <param name="UserToolingInventorySummary">Geheimnisfreies benutzerbezogenes Devin-/MCP-Inventar, sofern das aktive Plugin eine solche Inventarisierung besitzt.</param>
/// <param name="ActivePluginId">Plugin-ID des vom Host zuletzt gestarteten/aktiven Backends; <see langword="null"/> vor dem ersten Sessionstart.</param>
/// <param name="ActivePluginDisplayName">Geheimnisfreier Anzeigename des aktiven Plugins.</param>
/// <param name="BoundSessionPluginId">Die beim letzten Lesen persistierte Plugin-Bindung der Session (Legacy-leer = Copilot).</param>
/// <param name="PluginRuntimeState">Flüchtiger Laufzeitzustand des aktiven Plugins.</param>
/// <param name="IsTurnInProgress">Ob der Host aktuell auf das quittierte Ende eines Agenten-Turns wartet.</param>
/// <param name="IdenticalFailureEscalationCount">Anzahl aufeinanderfolgender identischer Fehlschläge (Issue #604); ab der Eskalationsschwelle deterministischer Dauerfehler.</param>
/// <param name="SessionPathPollutionEntries">Zuletzt erkannte session-interne PATH-Einträge der Benutzerumgebungs-Verschmutzung; <see langword="null"/>/leer ohne Befund.</param>
public sealed record ProjectOrchestrationHostRuntimeSnapshot(
    string? CurrentSessionId,
    string CurrentActivity,
    string? LastUnhandledError,
    int ConsecutiveFailureCount,
    bool ControlledCompletionRequested,
    string? UserToolingInventorySummary = null,
    string? ActivePluginId = null,
    string? ActivePluginDisplayName = null,
    string? BoundSessionPluginId = null,
    OrchestrationPluginRuntimeState PluginRuntimeState = OrchestrationPluginRuntimeState.Inactive,
    bool IsTurnInProgress = false,
    // Ans Ende positioniert (optional), damit bestehende positionelle Konstruktionen stabil bleiben.
    int IdenticalFailureEscalationCount = 0,
    IReadOnlyList<string>? SessionPathPollutionEntries = null);
