using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Acp.Protocol;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Transiente MCP-Serverbeschreibung für den ACP-Injektionsmodus
/// <see cref="OrchestrationPluginMcpInjectionMode.SessionNewMcpServers"/>. Der Authorization-Header
/// enthält bewusst nur eine Umgebungsvariablenreferenz, niemals das Secret selbst.</summary>
internal sealed record OrchestratedAcpMcpServerInjection(
    string ServerName,
    string ServerUrl,
    string TokenEnvironmentVariable);

/// <summary>Geheimnisfreie Diagnose der Berechtigungsbehandlung. Sie zählt ausschließlich
/// Ereignisse und Zeitpunkte; Tooltitel, Parameter und sonstige potenziell vertrauliche Inhalte
/// werden bewusst nicht übernommen.</summary>
internal sealed record OrchestratedAcpPermissionDiagnostics(
    int RequestCount,
    int GrantedCount,
    int CancelledCount,
    DateTimeOffset? LastRequestUtc);

internal sealed class OrchestratedAcpSession : IAsyncDisposable
{
    private readonly Process _process;
    private readonly AcpJsonRpcConnection _connection;
    private readonly object _sync = new();
    private readonly List<OrchestratedAcpUpdateObservation> _updates = [];
    private readonly Dictionary<string, string> _requiredSessionModes = new(StringComparer.Ordinal);
    // Dauerhafter Modus-Beobachtungsstand je Session (Schlüssel "" für nicht zugeordnete
    // Updates), unabhängig vom Transcript-Draining: DrainUpdates leert die Anzeigeliste, aber
    // ein einmal beobachteter abweichender Modus bleibt für die Vor-Prompt-Validierung bestehen.
    private readonly Dictionary<string, (string Mode, long Sequence)> _lastObservedModes = new(StringComparer.Ordinal);
    // Autoritative Baseline je Session: die monotone Sequenz des jeweils letzten erfolgreichen
    // set_mode-RPC. Mode-Beobachtungen mit älterer oder gleicher Eingangssequenz sind stale und
    // werden bei der Validierung nicht mehr berücksichtigt.
    private readonly Dictionary<string, long> _sessionModeBaselines = new(StringComparer.Ordinal);
    private bool _loadReplayWindow;
    private int _permissionRequestCount;
    private int _permissionRequestsGranted;
    private int _permissionRequestsCancelled;
    private DateTimeOffset? _lastPermissionRequestUtc;
    private bool _disposed;
    private readonly OrchestratedAcpMcpServerInjection? _mcpServerInjection;
    // Beobachtete Nachkommen als Identitätspaare (PID + Startzeit-UTC): Die Startzeit schützt
    // den nachträglichen Nachweis vor PID-Reuse — eine wiederverwendete PID gehört nachweislich
    // einem anderen Prozess und darf das Ende des ursprünglichen Baums weder belegen noch
    // verstellen.
    private readonly Dictionary<int, DateTime?> _observedDescendantProcessIdentities = [];
    private readonly WindowsJobObject? _jobObject;
    private readonly DateTime? _rootProcessStartTimeUtc;
    private volatile bool _processEndVerified;
    private volatile bool _processEndProofDegraded;
    private string? _processTerminationError;
    private int _disposedRootProcessId = -1;
    private DateTime? _disposedRootProcessStartTimeUtc;
    private KeyValuePair<int, DateTime?>[] _disposedObservedDescendantIdentities = [];

    internal OrchestratedAcpSession(
        Process process,
        AcpJsonRpcConnection connection,
        JsonElement initializeResult,
        OrchestratedAcpMcpServerInjection? mcpServerInjection = null,
        WindowsJobObject? jobObject = null)
    {
        _process = process;
        _connection = connection;
        InitializeResult = initializeResult;
        _mcpServerInjection = mcpServerInjection;
        _jobObject = jobObject;
        _rootProcessStartTimeUtc = WindowsProcessTree.TryGetProcessStartTime(process.Id)?.ToUniversalTime();
        _connection.NotificationReceived += OnNotification;
        _connection.IncomingRequestHandler = HandleIncomingRequestAsync;
    }

    internal Process Process => _process;

    /// <summary>Beim Start eingefrorene Startzeit des Wurzelprozesses (UTC); dient als
    /// Kausalitätsfilter der Descendant-Enumeration gegen Fehladoption durch
    /// Parent-PID-Wiederverwendung.</summary>
    internal DateTime? RootProcessStartTimeUtc => _rootProcessStartTimeUtc;

    /// <summary>Nachweis, dass der Wurzelprozess und die beim Beenden beobachteten Kindprozesse nicht mehr existieren.
    /// Nach dem Dispose ist die Prüfung dynamisch: Ein zunächst nicht nachweisbares Ende kann nachträglich
    /// anhand der gespeicherten Root-/Kind-PIDs erkannt werden (transiente Nachweisfehler sind damit
    /// nicht terminal); ein einmal nachgewiesenes Ende bleibt eingefroren.</summary>
    internal bool ProcessEndVerified => _processEndVerified || ReproveProcessTreeEnded();

    /// <summary>Ob der positive Endennachweis ohne harte OS-Prozessgruppierung erbracht wurde
    /// und daher nach dem letzten beobachteten Snapshot erzeugte Nachkommen nicht zuverlässig
    /// erfassen kann. Der Wert bleibt auch für die dynamische Nachprüfung am Dispose-Snapshot.</summary>
    internal bool ProcessEndProofDegraded => _processEndProofDegraded;

    /// <summary>Dynamische nachträgliche Nachprüfung des Prozessbaumendes anhand der beim Dispose
    /// gespeicherten PIDs. Läuft die Prüfung vor dem Dispose oder sind keine Referenzen gespeichert,
    /// ist sie wirkungslos; ein nachträglich nachgewiesenes Ende wird eingefroren.</summary>
    private bool ReproveProcessTreeEnded()
    {
        if (!_disposed || _disposedRootProcessId < 0)
            return false;
        // Identitätsbewusste Prüfung: Eine wiederverwendete PID mit abweichender Startzeit ist
        // ein fremder Prozess und darf die Quarantäne nicht festhalten; ein identitätsloser
        // Nachweis würde umgekehrt falsche Enden erzeugen.
        if (WindowsProcessTree.ProcessExists(_disposedRootProcessId, _disposedRootProcessStartTimeUtc))
            return false;
        KeyValuePair<int, DateTime?>[] descendants;
        lock (_sync)
        {
            descendants = _disposedObservedDescendantIdentities;
        }
        if (descendants.Any(x => WindowsProcessTree.ProcessExists(x.Key, x.Value)))
            return false;
        // Bei fehlendem Job Object ist auch die nachträgliche positive Prüfung nur ein
        // degradierter Snapshot-Nachweis: Sie kann niemals ausschließen, dass ein bereits
        // toter Zwischenprozess nach dem Dispose-Snapshot einen weiteren Nachkommen erzeugt hat.
        // Darum wird hier keine neue Beobachtung erfunden; die Unsicherheit bleibt explizit
        // über ProcessEndProofDegraded sichtbar und darf nicht als verlässlicher Nachweis zählen.
        _processEndVerified = true;
        return true;
    }

    /// <summary>Geheimnisfreier Fehler des Prozessbaumendes, falls ein Nachweis nicht möglich war.</summary>
    internal string? ProcessTerminationError => _processTerminationError;

    internal JsonElement InitializeResult { get; private set; }

    internal IReadOnlyList<OrchestratedAcpUpdateObservation> Updates
    {
        get { lock (_sync) return _updates.ToArray(); }
    }

    /// <summary>Entnimmt alle seit der letzten Entnahme beobachteten Session-Updates.</summary>
    internal IReadOnlyList<OrchestratedAcpUpdateObservation> DrainUpdates()
    {
        lock (_sync)
        {
            var drained = _updates.ToArray();
            _updates.Clear();
            return drained;
        }
    }

    internal int PermissionRequestCount
    {
        get { lock (_sync) return _permissionRequestCount; }
    }

    internal OrchestratedAcpPermissionDiagnostics PermissionDiagnostics
    {
        get
        {
            lock (_sync)
            {
                return new OrchestratedAcpPermissionDiagnostics(
                    _permissionRequestCount,
                    _permissionRequestsGranted,
                    _permissionRequestsCancelled,
                    _lastPermissionRequestUtc);
            }
        }
    }

    internal async Task<JsonElement> NewSessionAsync(string workingDirectory, CancellationToken ct, string? requiredSessionModeId = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var result = await _connection.SendRequestAsync("session/new", new
        {
            cwd = workingDirectory,
            mcpServers = CreateMcpServersPayload(),
        }, ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(requiredSessionModeId))
        {
            var sessionId = GetString(result, "sessionId") ?? GetString(result, "id")
                ?? throw new InvalidOperationException("session/new lieferte keine Session-ID; der verbindliche Orchestrierungsmodus kann nicht etabliert werden.");
            await SetValidatedSessionModeAsync(sessionId, requiredSessionModeId, result, "session/new", requireAdvertisedMode: true, ct).ConfigureAwait(false);
        }
        return result;
    }

    internal async Task<JsonElement> LoadSessionAsync(string sessionId, string workingDirectory, CancellationToken ct, string? requiredSessionModeId = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_sync) _loadReplayWindow = true;
        try
        {
            var result = await _connection.SendRequestAsync("session/load", new
            {
                sessionId,
                cwd = workingDirectory,
                mcpServers = CreateMcpServersPayload(),
            }, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(requiredSessionModeId))
            {
                // Eine geladene Session ist für den verbindlichen Modus nur nutzbar, wenn der Agent
                // seine Mode-Liste erneut offenlegt. Andernfalls ist die Load-Optimierung fail-closed
                // unbrauchbar; das Backend fällt dann kontrolliert auf session/new zurück.
                await SetValidatedSessionModeAsync(sessionId, requiredSessionModeId, result, "session/load", requireAdvertisedMode: true, ct).ConfigureAwait(false);
            }
            return result;
        }
        finally
        {
            lock (_sync) _loadReplayWindow = false;
        }
    }

    private object[] CreateMcpServersPayload()
    {
        if (_mcpServerInjection is null)
            return Array.Empty<object>();
        return
        [
            new
            {
                name = _mcpServerInjection.ServerName,
                transport = "http",
                url = _mcpServerInjection.ServerUrl,
                headers = new Dictionary<string, string>
                {
                    ["Authorization"] = "Bearer ${" + _mcpServerInjection.TokenEnvironmentVariable + "}",
                },
            },
        ];
    }

    private async Task SetValidatedSessionModeAsync(string sessionId, string modeId, JsonElement sessionSetupResult, string operationName, bool requireAdvertisedMode, CancellationToken ct)
    {
        var availableModes = GetAvailableModes(sessionSetupResult);
        if (availableModes.Length == 0 && requireAdvertisedMode)
            throw new InvalidOperationException("Der Agent advertisiert in " + operationName + " keine verfügbaren Modi; der verbindliche Orchestrierungsmodus '" + modeId + "' kann nicht fail-closed validiert werden.");
        if (availableModes.Length > 0 && !availableModes.Contains(modeId, StringComparer.Ordinal))
            throw new InvalidOperationException("Der verbindliche Orchestrierungsmodus '" + modeId + "' ist nicht in availableModes enthalten (" + string.Join(",", availableModes) + ").");

        var (result, responseSequence) = await SetSessionModeAsync(sessionId, modeId, ct).ConfigureAwait(false);
        lock (_sync) _requiredSessionModes[sessionId] = modeId;
        var reportedCurrentMode = GetString(result, "currentModeId") ?? GetNestedString(result, "modes", "currentModeId");
        if (!string.IsNullOrWhiteSpace(reportedCurrentMode) && !string.Equals(reportedCurrentMode, modeId, StringComparison.Ordinal))
            throw new InvalidOperationException("Der Agent meldet nach session/set_mode den abweichenden Modus '" + reportedCurrentMode + "' statt '" + modeId + "'.");

        // Der erfolgreiche set_mode-RPC ist die autoritative neue Baseline: Erst jetzt, nach der
        // Response-Validierung, wird sie registriert. Grundlage ist die Stream-Position der RPC-
        // Response selbst — nicht der Registrierungszeitpunkt auf dem Fortsetzungsthread —, sodass
        // trailing Updates unmittelbar hinter der Response racefrei als Nach-Baseline-Beobachtungen
        // erkannt werden. Ältere — etwa vor dem Setup eingegangene Default-Modus-Updates — überlagert
        // die Baseline damit verbindlich: weder falsche fail-closed-Abweisungen durch stale
        // Beobachtungen noch falsche positive Validierungen durch ein veraltetes Zielmodus-Update.
        lock (_sync)
        {
            _sessionModeBaselines[sessionId] = responseSequence;
        }

        // Viele Agenten bestätigen die Umstellung zusätzlich als trailing current_mode_update.
        // Das Update liegt transportseitig unmittelbar hinter der RPC-Antwort; ein kurzes,
        // begrenztes Nachlesen erkennt eine explizite Abweichung, ohne Agenten zu bestrafen,
        // die bei erfolgreichem RPC gar keine Bestätigungsnotification senden. Maßgeblich sind
        // ausschließlich Updates, deren Eingangssequenz nach der Baseline liegt.
        var waitUntil = DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(150);
        while (!HasObservedPostBaselineModeUpdate(sessionId) && DateTimeOffset.UtcNow < waitUntil && !ct.IsCancellationRequested)
            await Task.Delay(10, ct).ConfigureAwait(false);
        ValidateObservedModeConsistency(sessionId, modeId);
    }

    private bool HasObservedPostBaselineModeUpdate(string sessionId)
    {
        lock (_sync)
        {
            return TryGetLatestPostBaselineMode(sessionId, out _);
        }
    }

    /// <summary>Ermittelt unter <see cref="_sync"/> die jüngste Mode-Beobachtung dieser Session
    /// bzw. die jüngste nicht zugeordnete Beobachtung, sofern sie nach der registrierten
    /// set_mode-Baseline der Session eingegangen ist. Ohne registrierte Baseline (Baseline 0)
    /// zählt jede Beobachtung — das ist der konservative Ausgangszustand vor dem ersten set_mode.</summary>
    private bool TryGetLatestPostBaselineMode(string sessionId, out string? observedMode)
    {
        _sessionModeBaselines.TryGetValue(sessionId, out var baseline);
        (string Mode, long Sequence)? latest = null;
        foreach (var key in new[] { sessionId, string.Empty })
        {
            if (!_lastObservedModes.TryGetValue(key, out var candidate) || candidate.Sequence <= baseline)
                continue;
            if (latest is null || candidate.Sequence > latest.Value.Sequence)
                latest = candidate;
        }

        observedMode = latest?.Mode;
        return latest is not null;
    }

    private void ValidateObservedModeConsistency(string sessionId, string requiredModeId)
    {
        string? observedMode = null;
        lock (_sync)
        {
            // Der Beobachtungsstand ist drainfest: Ein während eines Turns gemeldeter
            // abweichender Modus bleibt auch nach der Transcript-Entnahme der Updates erhalten,
            // sodass der nächste Prompt die Abweichung fail-closed erkennt. Maßgeblich ist die
            // jüngste Beobachtung dieser Session bzw. die jüngste nicht zugeordnete Beobachtung
            // nach der autoritativen set_mode-Baseline; stale Vor-Baseline-Updates überlagert sie.
            TryGetLatestPostBaselineMode(sessionId, out observedMode);
        }
        if (!string.IsNullOrWhiteSpace(observedMode) && !string.Equals(observedMode, requiredModeId, StringComparison.Ordinal))
            throw new InvalidOperationException("Der Agent meldet per current_mode_update den abweichenden Modus '" + observedMode + "' statt '" + requiredModeId + "'.");
    }

    private void ValidateRequiredModeBeforePrompt(string sessionId)
    {
        string? requiredModeId;
        lock (_sync)
        {
            if (!_requiredSessionModes.TryGetValue(sessionId, out requiredModeId))
                return;
        }
        ValidateObservedModeConsistency(sessionId, requiredModeId);
    }

    private static string[] GetAvailableModes(JsonElement sessionSetupResult)
        => sessionSetupResult.ValueKind == JsonValueKind.Object
            && sessionSetupResult.TryGetProperty("modes", out var modes)
            && modes.ValueKind == JsonValueKind.Object
            && modes.TryGetProperty("availableModes", out var availableElement)
            && availableElement.ValueKind == JsonValueKind.Array
                ? availableElement.EnumerateArray()
                    .Select(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Cast<string>()
                    .ToArray()
                : [];

    private static string? GetString(JsonElement element, string propertyName)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName, out var property)
            && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static string? GetNestedString(JsonElement element, string objectName, string propertyName)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(objectName, out var nested)
            ? GetString(nested, propertyName)
            : null;

    internal async Task<(JsonElement Result, long ResponseSequence)> SetSessionModeAsync(string sessionId, string modeId, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return await _connection.SendRequestWithResponseSequenceAsync("session/set_mode", new
        {
            sessionId,
            modeId,
        }, ct).ConfigureAwait(false);
    }

    internal async Task<JsonElement> PromptAsync(string sessionId, string prompt, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateRequiredModeBeforePrompt(sessionId);
        return await _connection.SendRequestAsync("session/prompt", new
        {
            sessionId,
            prompt = new[] { new { type = "text", text = prompt } },
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Sendet die protokollgemäße <c>session/cancel</c>-Notification für einen aktiven
    /// Turn. Der Aufruf ist bewusst nur die kooperative Vorstufe des Teardowns; Prozessende und
    /// Tokenwiderruf bleiben die verbindliche Beendigungssicherung.</summary>
    internal Task CancelTurnAsync(string sessionId, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _connection.SendNotificationAsync("session/cancel", AcpProtocol.SessionCancelParams(sessionId), ct);
    }

    private static void KillProcessTreeIfRunning(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // HasExited und Kill sind kein atomarer Schritt. Endet der Prozess genau in diesem
            // Fenster, ist das gewünschte Ergebnis bereits erreicht; nur ein weiterhin lebender
            // Prozess ist ein echter Kill-Fehler.
            var exited = false;
            try
            {
                exited = process.HasExited;
            }
            catch (InvalidOperationException)
            {
                exited = true;
            }
            if (!exited)
                throw;
        }
    }

    internal async Task TerminateAsync(CancellationToken ct = default)
    {
        if (_disposed)
            return;
        try
        {
            // stdin zu schließen ist der geordnete ACP-Endepfad. Copilot beendet sich danach erfahrungsgemäß
            // nicht immer zuverlässig; deshalb folgt eine kurze Gnadenfrist und anschließend ausschließlich
            // für diesen von der Anwendung gestarteten Wurzelprozess eine Prozessbaum-Beendigung.
            CaptureCurrentDescendants();
            try { _process.StandardInput.Close(); } catch (Exception) { }
            using var graceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            graceCts.CancelAfter(TimeSpan.FromMilliseconds(900));
            try
            {
                await _process.WaitForExitAsync(graceCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                KillProcessTreeIfRunning(_process);
                using var killWaitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                killWaitCts.CancelAfter(TimeSpan.FromSeconds(3));
                try { await _process.WaitForExitAsync(killWaitCts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            }
        }
        finally
        {
            await DisposeAsync().ConfigureAwait(false);
        }
    }

    internal IReadOnlyList<int> GetCurrentDescendantProcessIds()
    {
        try
        {
            // Der gespeicherte Root-Startzeitpunkt ist der Kausalitätsfilter gegen
            // Fehladoption: Verwaiste Fremdprozesse, deren toter Elternprozess früher
            // dieselbe numerische PID trug, erscheinen nach der PID-Wiederverwendung als
            // scheinbare Kinder der Wurzel; ihre Startzeit liegt aber nachweislich vor
            // dem Root-Start und schließt sie samt Teilbaum aus der Enumeration aus.
            // Auf tieferen Ebenen wirkt ergänzend die kantenbasierte Kausalitätsprüfung
            // der Auswahl gegen PID-Wiederverwendung bei Zwischenprozessen.
            return GetCurrentDescendantProcessIdentities()
                .Select(identity => identity.ProcessId)
                .ToArray();
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>Identitätsbewusste Variante von <see cref="GetCurrentDescendantProcessIds"/>:
    /// Liefert zu jedem aktuellen Descendant die Startzeit aus demselben Prozess-Snapshot.
    /// Descendants mit unlesbarer Startzeit bleiben als Identität mit
    /// <see langword="null"/>-Startzeit enthalten, damit Aufrufer sie fail-closed
    /// weiterprüfen können, statt sie still aus dem Nachweis zu verlieren.</summary>
    internal IReadOnlyList<(int ProcessId, DateTime? StartTimeUtc)> GetCurrentDescendantProcessIdentities()
    {
        try
        {
            var descendants = WindowsProcessTree.GetDescendantProcessIdentities(_process.Id, _rootProcessStartTimeUtc);
            lock (_sync)
            {
                foreach (var (processId, snapshotStartTimeUtc) in descendants)
                {
                    // Die Startzeit wird zum Erfassungszeitpunkt mit eingefroren: Sie ist das
                    // einzige verfügbare Identitätsmerkmal gegen spätere PID-Reuse. Ohne lesbare
                    // Startzeit wird in die dauerhafte Beobachtungsmenge gar nicht aufgezeichnet:
                    // Ein bereits beendeter Prozess kann definitionsgemäß kein Überlebender sein,
                    // und die leere Identität würde jeden späteren, zufällig dieselbe PID
                    // recyclenden fremden Prozess fail-closed als Überlebenden werten und dessen
                    // fremde Kindprozesse in den Nachweis adoptieren (beobachtet als
                    // parallellaufabhängiger Fehlnachweis mit Überlebenden außerhalb des leeren
                    // Jobs). Die Startzeit stammt aus demselben Snapshot wie die Enumeration
                    // selbst — eine separate Existenz-/Startzeit-Sequenz hätte dazwischen eine
                    // Mikro-Race, in der ein sterbender Prozess erneut identitätslos einläuft.
                    // Der theoretische Restfall eines lebenden Prozesses mit unlesbarer Startzeit
                    // bleibt in der Beobachtungsmenge unverfolgt; das trägt das Job-Object als
                    // primärer Nachweis. Für den Aufrufer bleibt er dennoch als null-Identität
                    // in der Rückgabe sichtbar.
                    if (!_observedDescendantProcessIdentities.ContainsKey(processId)
                        && snapshotStartTimeUtc is not null)
                        _observedDescendantProcessIdentities[processId] = snapshotStartTimeUtc;
                }
            }
            return descendants;
        }
        catch (Exception)
        {
            return [];
        }
    }

    // Direkt die Identitätsmethode: Die Aufzeichnung der Beobachtungsmenge liegt dort;
    // die IDs-Projektion ist nur die schmale Sicht für Aufrufer, die keine Startzeiten
    // benötigen. Beide Aufrufe wären funktional gleichwertig, aber nur dieser Pfad
    // drückt aus, dass der Nebenzweck die identitätsbewusste Beobachtung ist.
    private void CaptureCurrentDescendants()
        => _ = GetCurrentDescendantProcessIdentities();

    /// <summary>Erweitert die beobachtete Nachkommenmenge über alle bereits beobachteten,
    /// noch lebenden Mitglieder. Ohne OS-Prozessgruppierung ist das die strengste noch mögliche
    /// nachträgliche Re-Enumeration: Stirbt die Wurzel, können direkte Kinder dennoch neue
    /// Kindbäume haben; ihre Nachkommen werden damit weiter identitätsbewusst in den Nachweis
    /// aufgenommen. Die verbleibende Unmöglichkeit, Nachkommen bereits toter Zwischenprozesse
    /// nachträglich zu entdecken, wird separat als Degradation ausgewiesen.</summary>
    private void CaptureDescendantsOfObservedLiveMembers()
    {
        KeyValuePair<int, DateTime?>[] observed;
        lock (_sync)
        {
            observed = _observedDescendantProcessIdentities.ToArray();
        }
        foreach (var member in observed)
        {
            // Identitätslose Mitglieder (lebend, aber ohne lesbare Startzeit aufgezeichnet)
            // können zwar selbst noch als Überlebende gewertet werden, eignen sich aber nicht
            // als Expansionsquelle: Stirbt ein solches Mitglied und wird seine PID recycelt,
            // ist die Expansion nicht von einer echten Nachkommenschaft des Agenten zu
            // unterscheiden — sie würde fremde Prozessbäume in den Nachweis adoptieren.
            if (member.Value is null)
                continue;
            if (!WindowsProcessTree.ProcessExists(member.Key, member.Value))
                continue;
            IReadOnlyList<(int ProcessId, DateTime? StartTimeUtc)> descendants;
            try
            {
                descendants = WindowsProcessTree.GetDescendantProcessIdentities(member.Key, member.Value);
            }
            catch (Exception)
            {
                continue;
            }
            // Nachweis-Integrität der Expansion: Stirbt das Mitglied zwischen der Eingangsprüfung
            // und der Enumeration und wird seine PID in diesem Fenster recycelt, stammte die
            // enumerierte Menge aus einem fremden Baum. Die erneute Identitätsprüfung verwirft
            // eine solche Runde, bevor fremde Prozesse adoptiert werden.
            if (!WindowsProcessTree.ProcessExists(member.Key, member.Value))
                continue;
            lock (_sync)
            {
                foreach (var (processId, snapshotStartTimeUtc) in descendants)
                {
                    // Wie bei der Wurzel-Expansion: Ohne lesbare Startzeit wird nichts
                    // aufgezeichnet — die leere Identität wäre eine PID-Reuse-Falle.
                    // Die Startzeit stammt aus demselben Snapshot wie die Enumeration;
                    // eine erneute Einzelabfrage hätte die Mikro-Race, in der der Prozess
                    // zwischen Snapshot und Abfrage stirbt oder seine PID recycelt wird.
                    if (!_observedDescendantProcessIdentities.ContainsKey(processId)
                        && snapshotStartTimeUtc is not null)
                        _observedDescendantProcessIdentities[processId] = snapshotStartTimeUtc;
                }
            }
        }
    }

    private void OnNotification(string method, JsonElement parameters)
    {
        if (!string.Equals(method, "session/update", StringComparison.Ordinal))
            return;
        var update = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("update", out var updateElement)
            ? AcpProtocol.Clone(updateElement)
            : AcpProtocol.Clone(parameters);
        var kind = AcpProtocol.GetString(update, "sessionUpdate", "type") ?? string.Empty;
        var sessionId = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("sessionId", out var sessionElement) && sessionElement.ValueKind == JsonValueKind.String
            ? sessionElement.GetString()
            : null;
        lock (_sync)
        {
            _updates.Add(new OrchestratedAcpUpdateObservation(sessionId, kind, update, _loadReplayWindow, DateTimeOffset.UtcNow));
            if (string.Equals(kind, "current_mode_update", StringComparison.Ordinal))
            {
                var observedMode = GetString(update, "currentModeId");
                // Sequenzbasis ist die Stream-Position der Notification selbst: Der Handler läuft
                // synchron auf dem Empfangsthread, sodass InboundSequence exakt die Position dieses
                // Frames ist und racefrei mit den Response-Positionen der set_mode-Baselines
                // vergleichbar bleibt.
                if (!string.IsNullOrWhiteSpace(observedMode))
                    _lastObservedModes[sessionId ?? string.Empty] = (observedMode, _connection.InboundSequence);
            }
        }
    }

    private Task<object?> HandleIncomingRequestAsync(string method, string requestId, JsonElement parameters, CancellationToken ct)
    {
        if (!string.Equals(method, "session/request_permission", StringComparison.Ordinal))
            throw new AcpJsonRpcException($"Methode '{method}' ist nicht implementiert.", -32601);

        var details = AcpPermissionRequestPolicy.Parse(parameters);
        var allowOption = AcpPermissionRequestPolicy.SelectBestAllowOption(details.Options);
        var granted = allowOption is not null;
        var now = DateTimeOffset.UtcNow;
        var auditUpdate = JsonSerializer.SerializeToElement(new
        {
            decision = granted ? "granted" : "cancelled",
            reason = "unattended_session",
            optionId = allowOption?.OptionId,
            optionName = allowOption?.Name,
            optionKind = allowOption?.Kind,
            toolCallId = details.ToolCallId,
            title = details.Title,
        });
        lock (_sync)
        {
            _permissionRequestCount++;
            if (granted)
                _permissionRequestsGranted++;
            else
                _permissionRequestsCancelled++;
            _lastPermissionRequestUtc = now;
            // Die Orchestrierung ist definitionsgemäß unbeaufsichtigt. Die Entscheidung wird als
            // kuratiertes hostseitiges Update in denselben drainbaren Verlaufskanal gestellt wie
            // Agentenupdates; Rohparameter und etwaige Secretinhalte der Anfrage werden nicht übernommen.
            _updates.Add(new OrchestratedAcpUpdateObservation(
                details.SessionId,
                "host_permission_decision",
                auditUpdate,
                IsReplay: false,
                now,
                IsHostGenerated: true));
        }

        return Task.FromResult<object?>(granted
            ? AcpProtocol.PermissionSelectedOutcome(allowOption!.OptionId)
            : AcpProtocol.PermissionCancelledOutcome());
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        _connection.Dispose();
        var rootPid = -1;
        try
        {
            rootPid = _process.Id;
            CaptureCurrentDescendants();
            CaptureDescendantsOfObservedLiveMembers();
            // Nicht-geheime Teardown-Referenzen für die dynamische nachträgliche Nachprüfung:
            // Nach dem Dispose verwirft diese Hülle den Prozess; die gespeicherten Root-/Kind-PIDs
            // erlauben dennoch den späteren Nachweis, dass der Baum nachträglich vollständig
            // geendet ist (z. B. durch den Quarantäne-Reaper nach einem transienten Nachweisfehler).
            _disposedRootProcessId = rootPid;
            _disposedRootProcessStartTimeUtc = _rootProcessStartTimeUtc;
            lock (_sync)
            {
                _disposedObservedDescendantIdentities = _observedDescendantProcessIdentities.ToArray();
            }
            if (!_process.HasExited)
            {
                KillProcessTreeIfRunning(_process);
                using var killWaitCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _process.WaitForExitAsync(killWaitCts.Token).ConfigureAwait(false);
            }

            // Die OS-verwaltete Job-Gruppierung ist der tragende Nachweis: Sie erfasst auch
            // Nachkommen, die erst im oder nach dem Kill-Fenster entstanden sind und der
            // eingefrorenen PID-Menge entkommen wären. Die Gruppe wird wiederholt beendet,
            // bis ihre Mitgliedermenge stabil leer ist.
            if (_jobObject is not null)
                _jobObject.Terminate();

            KeyValuePair<int, DateTime?>[] observedDescendants;
            lock (_sync)
            {
                observedDescendants = _observedDescendantProcessIdentities.ToArray();
            }
            var survivors = Array.Empty<int>();
            var rootExists = false;
            int[]? jobMembers = [];
            for (var attempt = 0; attempt < 20; attempt++)
            {
                // Re-Enumeration nach dem Kill: Zum einen die OS-verwaltete Job-Mitgliedermenge
                // (elternunabhängig), zum anderen eine erneute Descendant-Erfassung nicht nur
                // von der inzwischen häufig toten Wurzel, sondern von allen beobachteten noch
                // lebenden Mitgliedern. Neufunde fließen identitätsbewusst in den Nachweis ein.
                CaptureCurrentDescendants();
                CaptureDescendantsOfObservedLiveMembers();
                lock (_sync)
                {
                    observedDescendants = _observedDescendantProcessIdentities.ToArray();
                }
                survivors = observedDescendants.Where(x => WindowsProcessTree.ProcessExists(x.Key, x.Value)).Select(x => x.Key).ToArray();
                rootExists = rootPid >= 0 && WindowsProcessTree.ProcessExists(rootPid, _rootProcessStartTimeUtc);
                jobMembers = _jobObject?.GetProcessIds();
                // Ein Abfragefehler der Job-Mitglieder (null) ist kein leerer Nachweis:
                // fail-closed gilt die Gruppe dann als nicht nachweisbar beendet.
                var jobProvenEmpty = _jobObject is null ? true : jobMembers is { Length: 0 };
                if (_jobObject is not null && jobMembers is { Length: > 0 })
                    _jobObject.Terminate();
                _processEndVerified = _process.HasExited && !rootExists && survivors.Length == 0 && jobProvenEmpty;
                if (_processEndVerified)
                    break;
                await Task.Delay(50, CancellationToken.None).ConfigureAwait(false);
            }

            _processEndProofDegraded = _jobObject is null;
            if (!_processEndVerified)
            {
                var jobPart = _jobObject is null
                    ? "jobObject=nicht verfügbar (degradierter PID-/Startzeit-Nachweis)"
                    : $"jobMembers={(jobMembers is null ? "nicht abfragbar" : jobMembers.Length.ToString(System.Globalization.CultureInfo.InvariantCulture))}";
                _processTerminationError = "Wurzelprozess oder Kindprozesse existieren weiterhin oder ihr Ende ist nicht nachweisbar (rootExists=" + rootExists + ", survivors=" + survivors.Length + ", " + jobPart + ").";
                // Der Wurf trägt bewusst nur den Detailtext: Das umgebende catch ergänzt genau
                // einmal das einordnende Präfix — ein bereits final formulierter Fehler darf nicht
                // erneut eingewickelt werden, sonst entstünde eine gedoppelte, redundant
                // verschachtelte Nachricht auf der Diagnoseoberfläche des Nachweises.
                throw new InvalidOperationException(_processTerminationError);
            }
        }
        catch (Exception ex)
        {
            _processEndVerified = false;
            _processTerminationError = OrchestrationSecretRedactor.Redact(ex.Message);
            throw new InvalidOperationException("Der Agentenprozessbaum konnte nicht nachweisbar beendet werden: " + _processTerminationError);
        }
        finally
        {
            if (_disposedRootProcessId >= 0)
            {
                lock (_sync)
                {
                    // Während der Kill-/Nachweisschleife neu beobachtete Nachkommen gehören
                    // ebenfalls zur durable gespeicherten Referenzmenge; sonst könnte die
                    // nachträgliche Nachprüfung genau die zuletzt gefundenen Überlebenden verlieren.
                    _disposedObservedDescendantIdentities = _observedDescendantProcessIdentities.ToArray();
                }
            }
            _process.Dispose();
            // Erst nach dem Nachweisversuch wird das Job-Handle geschlossen: kill-on-close
            // beendet etwaige verbleibende Mitglieder hart (letzter Rückhalt gegen Waisen —
            // auch beim unfreiwilligen Prozessende der Anwendung). Der Nachweis selbst beruht
            // bewusst auf der beobachteten leeren Mitgliedermenge, nicht auf diesem Rückhalt.
            _jobObject?.Dispose();
        }
    }
}

internal sealed class OrchestratedAcpSessionFactory
{
    private static readonly TimeSpan DefaultHandshakeTimeout = TimeSpan.FromSeconds(20);

    private readonly TimeSpan _handshakeTimeout;
    private readonly TimeSpan _startCleanupKillWaitTimeout;

    internal OrchestratedAcpSessionFactory(TimeSpan? handshakeTimeout = null, TimeSpan? startCleanupKillWaitTimeout = null)
    {
        _handshakeTimeout = !handshakeTimeout.HasValue || handshakeTimeout.Value <= TimeSpan.Zero ? DefaultHandshakeTimeout : handshakeTimeout.Value;
        // Endliches internes Timeout des Wartens auf das Prozessende im Startfehler-Cleanup
        // (Produktivstandard 5 s): Ein nicht nachweisbares Prozessende darf weder das harte
        // Probe-Budget noch den Anwendungs-Shutdown unterlaufen.
        _startCleanupKillWaitTimeout = !startCleanupKillWaitTimeout.HasValue || startCleanupKillWaitTimeout.Value <= TimeSpan.Zero ? TimeSpan.FromSeconds(5) : startCleanupKillWaitTimeout.Value;
    }

    private static void KillProcessTreeIfRunning(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            var exited = false;
            try
            {
                exited = process.HasExited;
            }
            catch (InvalidOperationException)
            {
                exited = true;
            }
            if (!exited)
                throw;
        }
    }

    internal Task<OrchestratedAcpSession> StartAsync(IsolatedAcpProcessStart processStart, CancellationToken ct = default)
        => StartAsync(processStart, OrchestrationPluginAuthSpec.None, null, ct);

    internal Task<OrchestratedAcpSession> StartAsync(
        IsolatedAcpProcessStart processStart,
        OrchestrationPluginAuthSpec authSpec,
        string? authenticationSecret,
        CancellationToken ct = default)
        => StartAsync(processStart, authSpec, authenticationSecret, null, ct);

    internal async Task<OrchestratedAcpSession> StartAsync(
        IsolatedAcpProcessStart processStart,
        OrchestrationPluginAuthSpec authSpec,
        string? authenticationSecret,
        OrchestratedAcpMcpServerInjection? mcpServerInjection,
        CancellationToken ct = default)
    {
        var process = new Process
        {
            StartInfo = processStart.StartInfo,
            EnableRaisingEvents = true,
        };
        var stderr = new StringBuilder();
        WindowsJobObject? jobObject = null;
        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Der Orchestrierungsprozess konnte nicht gestartet werden.");
            // Harte OS-Gruppierung des Agentenbaums: Das Job Object verfolgt die Mitgliedschaft
            // unabhängig von der brüchigen Eltern-Kind-Kette — auch spät erzeugte Nachkommen
            // gehören ihm an. Die Zuweisung erfolgt unmittelbar nach dem Start, damit das
            // verbleibende Fenster vor dem ersten möglichen Nachkommen minimal ist. Schlägt
            // Erzeugung oder Zuweisung fehl, läuft die Session im degradierten PID-/Startzeit-
            // Nachweis weiter — kein Sicherheitsverlust gegenüber dem bisherigen Stand, aber
            // sichtbar im Nachweistext des Teardowns.
            jobObject = WindowsJobObject.TryCreate();
            if (jobObject is not null && !jobObject.TryAssign(process))
            {
                jobObject.Dispose();
                jobObject = null;
            }
            _ = CaptureStderrAsync(process, stderr);
            var connection = new AcpJsonRpcConnection(process.StandardOutput.BaseStream, process.StandardInput.BaseStream, leaveOpen: true, [authenticationSecret]);
            try
            {
                using var initializeTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                initializeTimeoutCts.CancelAfter(_handshakeTimeout);
                var initialize = await connection.SendRequestAsync("initialize", new
                {
                    protocolVersion = AcpProtocol.SupportedProtocolVersion,
                    clientCapabilities = new { },
                    clientInfo = new { name = "Softwareschmiede", version = "1.0.0" },
                }, initializeTimeoutCts.Token).ConfigureAwait(false);
                if (authSpec.RequiresAuthentication)
                {
                    var methodId = authSpec.MethodId ?? throw new InvalidOperationException("Das Plugin deklariert Authentifizierung ohne Methoden-ID.");
                    var metaName = authSpec.MetaApiKeyParameterName ?? throw new InvalidOperationException("Das Plugin deklariert Authentifizierung ohne API-Key-Metafeld.");
                    if (!AdvertisesAuthMethod(initialize, methodId))
                        throw new InvalidOperationException("Der Agent advertisiert die verbindliche Authentifizierungsmethode '" + methodId + "' nicht.");
                    if (string.IsNullOrWhiteSpace(authenticationSecret))
                        throw new InvalidOperationException("Für die nicht-interaktive Agentenauthentifizierung liegt kein Secret vor.");
                    using var authenticateTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    authenticateTimeoutCts.CancelAfter(_handshakeTimeout);
                    try
                    {
                        await connection.SendRequestAsync("authenticate", new Dictionary<string, object?>
                        {
                            ["methodId"] = methodId,
                            ["_meta"] = new Dictionary<string, string> { [metaName] = authenticationSecret },
                        }, authenticateTimeoutCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new InvalidOperationException("Der authenticate-Schritt des Agenten überschreitet das konfigurierte Zeitlimit.");
                    }
                }
                return new OrchestratedAcpSession(process, connection, initialize, mcpServerInjection, jobObject);
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
        catch (Exception ex)
        {
            // Der Start ist fehlgeschlagen: Die Job-Zugehörigkeit geht nicht auf eine Session
            // über. Das Schließen des Handles beendet durch kill-on-close alle bereits
            // zugewiesenen Mitglieder hart — unabhängig vom Ausgang des Kill-/Warte-Pfads.
            jobObject?.Dispose();
            try
            {
                if (!process.HasExited)
                {
                    KillProcessTreeIfRunning(process);
                    // Endliches internes Timeout auch im Fehler-Cleanup: Dieser Pfad liegt innerhalb
                    // der hart budgetierten Aktivierungsprobe und im Shutdown-Wartefenster; ein
                    // Prozess, dessen Beendigung nach dem Kill aussteht (z. B. kernel-/treiberbedingt
                    // blockiert), darf die Probe niemals unbegrenzt offen halten. Nach Ablauf gilt
                    // das Prozessende als nicht nachgewiesen — der Start ist ohnehin fehlgeschlagen
                    // und der verbleibende Prozesszustand wird über den geheimnisfreien Fehlertext
                    // sichtbar, statt den Abbruch zu unterlaufen.
                    using var cleanupCts = new CancellationTokenSource(_startCleanupKillWaitTimeout);
                    try
                    {
                        await process.WaitForExitAsync(cleanupCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        stderr.Append(" [Das Prozessende nach dem Kill war innerhalb von ")
                            .Append(_startCleanupKillWaitTimeout.TotalSeconds)
                            .Append(" s nicht nachweisbar.]");
                    }
                }
            }
            catch (Exception)
            {
            }
            process.Dispose();
            var stderrText = OrchestrationSecretRedactor.Redact(stderr.ToString().Trim(), authenticationSecret);
            if (stderrText.Length > 1000)
                stderrText = stderrText[^1000..];
            var redactedMessage = OrchestrationSecretRedactor.Redact(ex.Message, authenticationSecret);
            throw new InvalidOperationException(
                "Isolierter ACP-Orchestrierungsstart fehlgeschlagen: " + redactedMessage +
                (stderrText.Length == 0 ? string.Empty : " | stderr: " + stderrText));
        }
    }

    private static bool AdvertisesAuthMethod(JsonElement initialize, string methodId)
    {
        if (initialize.ValueKind != JsonValueKind.Object
            || !initialize.TryGetProperty("authMethods", out var methods)
            || methods.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var method in methods.EnumerateArray())
        {
            if (method.ValueKind == JsonValueKind.Object
                && method.TryGetProperty("id", out var id)
                && id.ValueKind == JsonValueKind.String
                && string.Equals(id.GetString(), methodId, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static async Task CaptureStderrAsync(Process process, StringBuilder stderr)
    {
        try
        {
            var buffer = new char[1024];
            while (true)
            {
                var read = await process.StandardError.ReadAsync(buffer).ConfigureAwait(false);
                if (read == 0)
                    break;
                lock (stderr)
                {
                    if (stderr.Length < 32 * 1024)
                        stderr.Append(buffer, 0, read);
                }
            }
        }
        catch (Exception)
        {
        }
    }
}
