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
    int CancelledCount,
    DateTimeOffset? LastRequestUtc);

internal sealed class OrchestratedAcpSession : IAsyncDisposable
{
    private readonly Process _process;
    private readonly AcpJsonRpcConnection _connection;
    private readonly object _sync = new();
    private readonly List<OrchestratedAcpUpdateObservation> _updates = [];
    private readonly Dictionary<string, string> _requiredSessionModes = new(StringComparer.Ordinal);
    private bool _loadReplayWindow;
    private int _permissionRequestsCancelled;
    private DateTimeOffset? _lastPermissionRequestUtc;
    private bool _disposed;
    private readonly OrchestratedAcpMcpServerInjection? _mcpServerInjection;

    internal OrchestratedAcpSession(
        Process process,
        AcpJsonRpcConnection connection,
        JsonElement initializeResult,
        OrchestratedAcpMcpServerInjection? mcpServerInjection = null)
    {
        _process = process;
        _connection = connection;
        InitializeResult = initializeResult;
        _mcpServerInjection = mcpServerInjection;
        _connection.NotificationReceived += OnNotification;
        _connection.IncomingRequestHandler = HandleIncomingRequestAsync;
    }

    internal Process Process => _process;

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

    internal int PermissionRequestsCancelled
    {
        get { lock (_sync) return _permissionRequestsCancelled; }
    }

    internal OrchestratedAcpPermissionDiagnostics PermissionDiagnostics
    {
        get
        {
            lock (_sync)
            {
                return new OrchestratedAcpPermissionDiagnostics(
                    _permissionRequestsCancelled,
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

        var result = await SetSessionModeAsync(sessionId, modeId, ct).ConfigureAwait(false);
        lock (_sync) _requiredSessionModes[sessionId] = modeId;
        var reportedCurrentMode = GetString(result, "currentModeId") ?? GetNestedString(result, "modes", "currentModeId");
        if (!string.IsNullOrWhiteSpace(reportedCurrentMode) && !string.Equals(reportedCurrentMode, modeId, StringComparison.Ordinal))
            throw new InvalidOperationException("Der Agent meldet nach session/set_mode den abweichenden Modus '" + reportedCurrentMode + "' statt '" + modeId + "'.");

        // Viele Agenten bestätigen die Umstellung zusätzlich als trailing current_mode_update.
        // Das Update liegt transportseitig unmittelbar hinter der RPC-Antwort; ein kurzes,
        // begrenztes Nachlesen erkennt eine explizite Abweichung, ohne Agenten zu bestrafen,
        // die bei erfolgreichem RPC gar keine Bestätigungsnotification senden.
        var waitUntil = DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(150);
        while (!HasObservedModeUpdate(sessionId) && DateTimeOffset.UtcNow < waitUntil && !ct.IsCancellationRequested)
            await Task.Delay(10, ct).ConfigureAwait(false);
        ValidateObservedModeConsistency(sessionId, modeId);
    }

    private bool HasObservedModeUpdate(string sessionId)
    {
        lock (_sync)
        {
            return _updates.Any(update => string.Equals(update.Kind, "current_mode_update", StringComparison.Ordinal)
                && (update.SessionId is null || string.Equals(update.SessionId, sessionId, StringComparison.Ordinal)));
        }
    }

    private void ValidateObservedModeConsistency(string sessionId, string requiredModeId)
    {
        string? observedMode = null;
        lock (_sync)
        {
            for (var index = _updates.Count - 1; index >= 0; index--)
            {
                var update = _updates[index];
                if (!string.Equals(update.Kind, "current_mode_update", StringComparison.Ordinal)
                    || (update.SessionId is not null && !string.Equals(update.SessionId, sessionId, StringComparison.Ordinal)))
                    continue;
                observedMode = GetString(update.RawUpdate, "currentModeId");
                break;
            }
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

    internal async Task<JsonElement> SetSessionModeAsync(string sessionId, string modeId, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return await _connection.SendRequestAsync("session/set_mode", new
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

    internal async Task TerminateAsync(CancellationToken ct = default)
    {
        if (_disposed)
            return;
        try
        {
            // stdin zu schließen ist der geordnete ACP-Endepfad. Copilot beendet sich danach erfahrungsgemäß
            // nicht immer zuverlässig; deshalb folgt eine kurze Gnadenfrist und anschließend ausschließlich
            // für diesen von der Anwendung gestarteten Wurzelprozess eine Prozessbaum-Beendigung.
            try { _process.StandardInput.Close(); } catch (Exception) { }
            using var graceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            graceCts.CancelAfter(TimeSpan.FromMilliseconds(900));
            try
            {
                await _process.WaitForExitAsync(graceCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                if (!_process.HasExited)
                    _process.Kill(entireProcessTree: true);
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
            return WindowsProcessTree.GetDescendantProcessIds(_process.Id);
        }
        catch (Exception)
        {
            return [];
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
        }
    }

    private Task<object?> HandleIncomingRequestAsync(string method, string requestId, JsonElement parameters, CancellationToken ct)
    {
        if (!string.Equals(method, "session/request_permission", StringComparison.Ordinal))
            throw new AcpJsonRpcException($"Methode '{method}' ist nicht implementiert.", -32601);
        lock (_sync)
        {
            _permissionRequestsCancelled++;
            _lastPermissionRequestUtc = DateTimeOffset.UtcNow;
        }
        // Die Orchestrierung erlaubt keine interaktive Eskalation. Erlaubte MCP-Werkzeuge sind bereits
        // per CLI-Flag automatisiert freigegeben; alles andere wird fail-closed abgebrochen.
        return Task.FromResult<object?>(AcpProtocol.PermissionCancelledOutcome());
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        _connection.Dispose();
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Dispose darf keinen zusätzlichen Fehler erzeugen; die Zertifizierung bewertet das Prozessende explizit.
        }
        _process.Dispose();
    }
}

internal sealed class OrchestratedAcpSessionFactory
{
    private static readonly TimeSpan DefaultHandshakeTimeout = TimeSpan.FromSeconds(20);
    private readonly TimeSpan _handshakeTimeout;

    internal OrchestratedAcpSessionFactory(TimeSpan? handshakeTimeout = null)
    {
        _handshakeTimeout = !handshakeTimeout.HasValue || handshakeTimeout.Value <= TimeSpan.Zero ? DefaultHandshakeTimeout : handshakeTimeout.Value;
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
        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Der Orchestrierungsprozess konnte nicht gestartet werden.");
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
                return new OrchestratedAcpSession(process, connection, initialize, mcpServerInjection);
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
        catch (Exception ex)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
            }
            process.Dispose();
            var stderrText = stderr.ToString().Trim();
            if (stderrText.Length > 1000)
                stderrText = stderrText[^1000..];
            throw new InvalidOperationException(
                "Isolierter ACP-Orchestrierungsstart fehlgeschlagen: " + ex.Message +
                (stderrText.Length == 0 ? string.Empty : " | stderr: " + stderrText), ex);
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
