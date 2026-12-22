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
    private readonly Dictionary<string, (string Message, DateTimeOffset SinceUtc)> _assignmentProblems = new(StringComparer.Ordinal);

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

    /// <summary>Handlungsleitender Gesundungshinweis aller Zuordnungsdiagnosen: normalerweise heilt
    /// die Meldung durch die automatische erneute Zustellung von selbst; weil der serverseitige
    /// Besitzer-Backoff die erneute Zustellung je nach bisheriger Versuchszahl verzögert (bis zur
    /// Cap-Stufe von 30 Minuten), kann die Meldung nach der Korrektur eine Zeitlang stehen bleiben,
    /// ohne dass der terminale Fall vorliegt. Nach einem terminalen serverseitigen Endstatus ist
    /// zusätzlich der administrative Requeue erforderlich. Der Hinweis wird in der Statuszeile
    /// einmalig am Ende ausgegeben (<see cref="BuildAssignmentMessage"/>), nicht pro Ereignis
    /// wiederholt; die ereignisscharfen Meldungen selbst bleiben frei davon.</summary>
    public const string AssignmentHealingHint =
        "Nach der Behebung wird das Ereignis automatisch erneut zugestellt (je nach bisheriger Versuchszahl kann dies einige Minuten bis zu einer halben Stunde dauern); " +
        "war die maximale Versuchszahl bereits erreicht, muss der Auftrag zusätzlich in der Server-Administration (Ereignis-Fehler) erneut freigegeben werden.";

    /// <summary>Harte Obergrenze ereignisscharf offener Zuordnungsprobleme. Ein falsch
    /// zugeordnetes aktives Repository kann beliebig viele neue EventKeys erzeugen; ohne
    /// Begrenzung wüchsen Speicher und Changed-Benachrichtigungen pro Ereignis. Bei Überschreitung
    /// werden die ältesten Einträge verdrängt — die verbleibende Anzeige nennt weiterhin Anzahl
    /// und ältesten Sichtbarkeitszeitpunkt der verbliebenen Probleme.</summary>
    public const int MaxAssignmentProblems = 50;

    /// <summary>Meldet ein nicht zugeordnetes oder konfliktbehaftetes SCM-Ereignis. Der Schlüssel
    /// ist ereignisscharf, damit mehrere offene Zuordnungsprobleme nebeneinander sichtbar bleiben und
    /// eine spätere erfolgreiche Zuordnung nur das eigene Problem löscht. Die Anzahl ist über
    /// <see cref="MaxAssignmentProblems"/> begrenzt; Überschreitungen verdrängen die ältesten Einträge.</summary>
    public void ReportAssignmentProblem(string problemKey, string message, DateTimeOffset nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(problemKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        message = OrchestrationSecretRedactor.Redact(message);
        lock (_sync)
        {
            if (_assignmentProblems.TryGetValue(problemKey, out var existing)
                && string.Equals(existing.Message, message, StringComparison.Ordinal))
                return;
            _assignmentProblems[problemKey] = (message, existing.SinceUtc == default ? nowUtc : existing.SinceUtc);
            while (_assignmentProblems.Count > MaxAssignmentProblems)
            {
                var oldestKey = _assignmentProblems
                    .OrderBy(pair => pair.Value.SinceUtc)
                    .First().Key;
                _assignmentProblems.Remove(oldestKey);
            }
        }
        RaiseChanged();
    }

    /// <summary>Löscht ein ereignisscharfes Zuordnungsproblem nach erfolgreicher eindeutiger Zuordnung.</summary>
    public void ClearAssignmentProblem(string problemKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(problemKey);
        lock (_sync)
        {
            if (!_assignmentProblems.Remove(problemKey))
                return;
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
                _hostContinuitySinceUtc,
                _assignmentProblems.Count == 0 ? null : BuildAssignmentMessage(),
                _assignmentProblems.Count == 0 ? null : _assignmentProblems.Values.Min(x => x.SinceUtc),
                _assignmentProblems.Count);
        }
    }

    private string BuildAssignmentMessage()
    {
        var ordered = _assignmentProblems.Values.OrderBy(x => x.SinceUtc).ToList();
        var lines = ordered.Take(3).Select(x => x.Message).ToList();
        if (ordered.Count > 3)
            lines.Add($"… und {ordered.Count - 3} weitere nicht zugeordnete Ereignisse.");
        // Der Gesundungshinweis gilt für alle offenen Zuordnungsprobleme gleichermaßen und steht
        // daher genau einmal am Ende der Statuszeile — nicht wiederholt in jeder Ereignismeldung.
        return ordered.Count == 1
            ? lines[0] + " " + AssignmentHealingHint
            : $"{ordered.Count} Ereignisse sind aktuell nicht eindeutig zugeordnet:" + Environment.NewLine
                + string.Join(Environment.NewLine, lines) + Environment.NewLine
                + AssignmentHealingHint;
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
/// <param name="AssignmentMessage">Die kompakte Diagnose offener Ereignis-Zuordnungsprobleme oder <see langword="null"/>.</param>
/// <param name="AssignmentSinceUtc">Der erste Sichtbarkeitszeitpunkt des ältesten offenen Zuordnungsproblems.</param>
/// <param name="AssignmentProblemCount">Die Anzahl ereignisscharf offener Zuordnungsprobleme.</param>
public sealed record SmartOrchestrationRuntimeSnapshot(
    string? ErrorMessage,
    DateTimeOffset? SinceUtc,
    string? ActivePluginId = null,
    string? ActivePluginDisplayName = null,
    string? QuarantineMessage = null,
    DateTimeOffset? QuarantineSinceUtc = null,
    string? HostContinuityMessage = null,
    DateTimeOffset? HostContinuitySinceUtc = null,
    string? AssignmentMessage = null,
    DateTimeOffset? AssignmentSinceUtc = null,
    int AssignmentProblemCount = 0)
{
    /// <summary>Ob aktuell ein offener Fehlerzustand vorliegt.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    /// <summary>Ob aktuell ein offener Quarantänezustand vorliegt.</summary>
    public bool HasQuarantine => !string.IsNullOrWhiteSpace(QuarantineMessage);

    /// <summary>Ob aktuell ein offener Host-Kontinuitätszustand vorliegt (dauerhaft erfolglose
    /// Verarbeitungswiederbelebung mindestens eines Projekts); unabhängig von den übrigen Zuständen.</summary>
    public bool HasHostContinuity => !string.IsNullOrWhiteSpace(HostContinuityMessage);

    /// <summary>Ob aktuell nicht zugeordnete oder konfliktbehaftete Ereignisse offen sind.</summary>
    public bool HasAssignmentProblems => AssignmentProblemCount > 0;
}
