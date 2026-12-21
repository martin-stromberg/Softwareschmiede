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
    private string? _quarantineMessage;
    private DateTimeOffset? _quarantineSinceUtc;
    private string? _hostContinuityMessage;
    private DateTimeOffset? _hostContinuitySinceUtc;

    /// <summary>Wird nach jeder tatsächlichen Zustandsänderung ausgelöst (Fehler gemeldet oder
    /// gelöscht, Quarantäne gemeldet oder gelöscht, aktiver Plugin-Kontext geändert). Das Ereignis
    /// feuert bewusst außerhalb der Sperre und ausschließlich bei echten Änderungen — wiederholte
    /// gleichlautende Meldungen erzeugen kein Ereignis. Es trägt keine Daten; Abonnenten lesen die
    /// Momentaufnahme über <see cref="Snapshot"/>.</summary>
    public event EventHandler? Changed;

    private void RaiseChanged()
    {
        try { Changed?.Invoke(this, EventArgs.Empty); }
        catch (Exception)
        {
            // Ein fehlerhafter Abonnent (z. B. eine UI-Aktualisierung) darf die Statusquelle
            // niemals stören: Der Laufzeitstatus ist reine Diagnose, keine Fachlogik.
        }
    }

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
        RaiseChanged();
    }

    /// <summary>Löscht den offenen Fehlerzustand nach einem erfolgreichen smarten Pull.
    /// Der Zustand betrifft ausschließlich die Pull-/Verbindungsdiagnose: Ein gleichzeitig
    /// bestehender Quarantänezustand ist eine unabhängige Fehlerquelle und bleibt unangetastet.</summary>
    public void Clear()
    {
        lock (_sync)
        {
            if (_errorMessage is null)
                return;
            _errorMessage = null;
            _sinceUtc = null;
        }
        RaiseChanged();
    }

    /// <summary>Meldet einen offenen Quarantänezustand der Orchestrierung: Mindestens ein Projekt
    /// ist von der Orchestrierung ausgeschlossen, weil der Beendigungsnachweis eines früheren
    /// Alt-Hosts noch aussteht. Der Zustand ist unabhängig vom Pull-/Verbindungsfehler und wird
    /// von <see cref="Clear"/> niemals mitgelöscht. Gleiche Meldungen behalten ihren ersten
    /// Sichtbarkeitszeitpunkt.</summary>
    public void ReportQuarantine(string message, DateTimeOffset nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        message = OrchestrationSecretRedactor.Redact(message);
        lock (_sync)
        {
            if (string.Equals(_quarantineMessage, message, StringComparison.Ordinal))
                return;
            _quarantineMessage = message;
            _quarantineSinceUtc = nowUtc;
        }
        RaiseChanged();
    }

    /// <summary>Löscht den offenen Quarantänezustand, nachdem der Beendigungsnachweis für alle
    /// betroffenen Projekte nachträglich erbracht wurde. Pull-/Verbindungszustände bleiben unangetastet.</summary>
    public void ClearQuarantine()
    {
        lock (_sync)
        {
            if (_quarantineMessage is null)
                return;
            _quarantineMessage = null;
            _quarantineSinceUtc = null;
        }
        RaiseChanged();
    }

    /// <summary>Meldet einen offenen Host-Kontinuitätszustand: Die Verarbeitung mindestens eines
    /// Projekts ist dauerhaft fehlgeschlagen und die automatische Wiederbelebung konnte sie bislang
    /// nicht fortsetzen. Der Zustand ist unabhängig von Pull-/Verbindungs- und Quarantänezustand
    /// und wird von deren Löschmethoden niemals angetastet. Gleiche Meldungen behalten ihren
    /// ersten Sichtbarkeitszeitpunkt.</summary>
    public void ReportHostContinuity(string message, DateTimeOffset nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        message = OrchestrationSecretRedactor.Redact(message);
        lock (_sync)
        {
            if (string.Equals(_hostContinuityMessage, message, StringComparison.Ordinal))
                return;
            _hostContinuityMessage = message;
            _hostContinuitySinceUtc = nowUtc;
        }
        RaiseChanged();
    }

    /// <summary>Löscht den offenen Host-Kontinuitätszustand, sobald keine Projektverarbeitung
    /// mehr über der Eskalationsschwelle liegt. Pull-/Verbindungs- und Quarantänezustände
    /// bleiben unangetastet.</summary>
    public void ClearHostContinuity()
    {
        lock (_sync)
        {
            if (_hostContinuityMessage is null)
                return;
            _hostContinuityMessage = null;
            _hostContinuitySinceUtc = null;
        }
        RaiseChanged();
    }

    /// <summary>Meldet den aktiven geheimnisfreien Plugin-Kontext der smarten Orchestrierung
    /// (die zuletzt verbindlich persistierte Auswahl). Der Kontext ist reine Diagnoseinformation
    /// und verändert niemals die Verarbeitung.</summary>
    public void SetActivePlugin(string? pluginId)
    {
        var normalized = string.IsNullOrWhiteSpace(pluginId) ? null : pluginId.Trim();
        lock (_sync)
        {
            if (string.Equals(_activePluginId, normalized, StringComparison.Ordinal))
                return;
            _activePluginId = normalized;
        }
        RaiseChanged();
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
                _activePluginId is null ? null : OrchestrationPluginDisplayNames.Resolve(_activePluginId),
                _quarantineMessage,
                _quarantineSinceUtc,
                _hostContinuityMessage,
                _hostContinuitySinceUtc);
        }
    }
}

/// <summary>Momentaufnahme des smarten Laufzeitstatus.</summary>
/// <param name="ErrorMessage">Die verständliche offene Fehlerdiagnose oder <see langword="null"/>.</param>
/// <param name="SinceUtc">Der erste Sichtbarkeitszeitpunkt des aktuellen Fehlers.</param>
/// <param name="ActivePluginId">Die geheimnisfreie technische Plugin-ID des aktiven Kontexts oder <see langword="null"/>.</param>
/// <param name="ActivePluginDisplayName">Der verständliche Anzeigename des aktiven Plugins oder <see langword="null"/>.</param>
/// <param name="QuarantineMessage">Die verständliche offene Quarantänediagnose oder <see langword="null"/>;
/// unabhängig von der Pull-/Verbindungsdiagnose.</param>
/// <param name="QuarantineSinceUtc">Der erste Sichtbarkeitszeitpunkt des aktuellen Quarantänezustands.</param>
/// <param name="HostContinuityMessage">Die verständliche Diagnose einer dauerhaft erfolglosen
/// Verarbeitungswiederbelebung oder <see langword="null"/>; unabhängig von den übrigen Zuständen.</param>
/// <param name="HostContinuitySinceUtc">Der erste Sichtbarkeitszeitpunkt des aktuellen Host-Kontinuitätszustands.</param>
public sealed record SmartOrchestrationRuntimeSnapshot(
    string? ErrorMessage,
    DateTimeOffset? SinceUtc,
    string? ActivePluginId = null,
    string? ActivePluginDisplayName = null,
    string? QuarantineMessage = null,
    DateTimeOffset? QuarantineSinceUtc = null,
    string? HostContinuityMessage = null,
    DateTimeOffset? HostContinuitySinceUtc = null)
{
    /// <summary>Ob aktuell ein offener Fehlerzustand vorliegt.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    /// <summary>Ob aktuell ein offener Quarantänezustand vorliegt.</summary>
    public bool HasQuarantine => !string.IsNullOrWhiteSpace(QuarantineMessage);

    /// <summary>Ob aktuell ein offener Host-Kontinuitätszustand vorliegt (dauerhaft erfolglose
    /// Verarbeitungswiederbelebung mindestens eines Projekts); unabhängig von den übrigen Zuständen.</summary>
    public bool HasHostContinuity => !string.IsNullOrWhiteSpace(HostContinuityMessage);
}
