using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

/// <summary>Thread-sicherer, aktuell offener Laufzeitfehlerzustand des smarten
/// Orchestrierungspfads. Der Zustand ist bewusst nur eine Statussicht der laufenden
/// Anwendung: Er verändert niemals den Verarbeitungsmodus und aktiviert insbesondere keinen
/// klassischen Pull-Fallback. Bei einem Neustart wird ein weiterhin bestehender Fehler durch
/// den nächsten smarten Pull erneut gemeldet.</summary>
public sealed class SmartOrchestrationRuntimeStatus
{
    private readonly object _sync = new();
    private string? _errorMessage;
    private DateTimeOffset? _sinceUtc;
    private string? _activePluginId;

    /// <summary>Meldet einen offenen Fehlerzustand. Gleiche Fehler behalten ihren ersten
    /// Sichtbarkeitszeitpunkt; neue Fehler ersetzen den Zustand.</summary>
    public void ReportError(string message, DateTimeOffset nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        message = OrchestrationSecretRedactor.Redact(message);
        lock (_sync)
        {
            if (string.Equals(_errorMessage, message, StringComparison.Ordinal))
                return;
            _errorMessage = message;
            _sinceUtc = nowUtc;
        }
    }

    /// <summary>Löscht den offenen Fehlerzustand nach einem erfolgreichen smarten Pull.</summary>
    public void Clear()
    {
        lock (_sync)
        {
            _errorMessage = null;
            _sinceUtc = null;
        }
    }

    /// <summary>Meldet den aktiven geheimnisfreien Plugin-Kontext der smarten Orchestrierung
    /// (die zuletzt verbindlich persistierte Auswahl). Der Kontext ist reine Diagnoseinformation
    /// und verändert niemals die Verarbeitung.</summary>
    public void SetActivePlugin(string? pluginId)
    {
        lock (_sync)
        {
            _activePluginId = string.IsNullOrWhiteSpace(pluginId) ? null : pluginId.Trim();
        }
    }

    /// <summary>Liefert eine immutable Momentaufnahme des aktuellen Zustands.</summary>
    public SmartOrchestrationRuntimeSnapshot Snapshot()
    {
        lock (_sync)
        {
            return new SmartOrchestrationRuntimeSnapshot(
                _errorMessage,
                _sinceUtc,
                _activePluginId,
                _activePluginId is null ? null : OrchestrationPluginDisplayNames.Resolve(_activePluginId));
        }
    }
}

/// <summary>Momentaufnahme des smarten Laufzeitstatus.</summary>
/// <param name="ErrorMessage">Die verständliche offene Fehlerdiagnose oder <see langword="null"/>.</param>
/// <param name="SinceUtc">Der erste Sichtbarkeitszeitpunkt des aktuellen Fehlers.</param>
public sealed record SmartOrchestrationRuntimeSnapshot(
    string? ErrorMessage,
    DateTimeOffset? SinceUtc,
    string? ActivePluginId = null,
    string? ActivePluginDisplayName = null)
{
    /// <summary>Ob aktuell ein offener Fehlerzustand vorliegt.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
}
