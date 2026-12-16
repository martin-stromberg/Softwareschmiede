using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Acp.Protocol;

namespace Softwareschmiede.Infrastructure.Orchestration;

internal sealed class OrchestratedAcpSession : IAsyncDisposable
{
    private readonly Process _process;
    private readonly AcpJsonRpcConnection _connection;
    private readonly object _sync = new();
    private readonly List<OrchestratedAcpUpdateObservation> _updates = [];
    private bool _loadReplayWindow;
    private int _permissionRequestsCancelled;
    private bool _disposed;

    internal OrchestratedAcpSession(Process process, AcpJsonRpcConnection connection, JsonElement initializeResult)
    {
        _process = process;
        _connection = connection;
        InitializeResult = initializeResult;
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

    internal async Task<JsonElement> NewSessionAsync(string workingDirectory, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return await _connection.SendRequestAsync("session/new", new
        {
            cwd = workingDirectory,
            mcpServers = Array.Empty<object>(),
        }, ct).ConfigureAwait(false);
    }

    internal async Task<JsonElement> LoadSessionAsync(string sessionId, string workingDirectory, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_sync) _loadReplayWindow = true;
        try
        {
            return await _connection.SendRequestAsync("session/load", new
            {
                sessionId,
                cwd = workingDirectory,
                mcpServers = Array.Empty<object>(),
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            lock (_sync) _loadReplayWindow = false;
        }
    }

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
        lock (_sync) _permissionRequestsCancelled++;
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
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(20);

    internal Task<OrchestratedAcpSession> StartAsync(IsolatedAcpProcessStart processStart, CancellationToken ct = default)
        => StartAsync(processStart, OrchestrationPluginAuthSpec.None, null, ct);

    internal async Task<OrchestratedAcpSession> StartAsync(
        IsolatedAcpProcessStart processStart,
        OrchestrationPluginAuthSpec authSpec,
        string? authenticationSecret,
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
            var connection = new AcpJsonRpcConnection(process.StandardOutput.BaseStream, process.StandardInput.BaseStream, leaveOpen: true);
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(HandshakeTimeout);
                var initialize = await connection.SendRequestAsync("initialize", new
                {
                    protocolVersion = AcpProtocol.SupportedProtocolVersion,
                    clientCapabilities = new { },
                    clientInfo = new { name = "Softwareschmiede", version = "1.0.0" },
                }, timeoutCts.Token).ConfigureAwait(false);
                if (authSpec.RequiresAuthentication)
                {
                    var methodId = authSpec.MethodId ?? throw new InvalidOperationException("Das Plugin deklariert Authentifizierung ohne Methoden-ID.");
                    var metaName = authSpec.MetaApiKeyParameterName ?? throw new InvalidOperationException("Das Plugin deklariert Authentifizierung ohne API-Key-Metafeld.");
                    if (!AdvertisesAuthMethod(initialize, methodId))
                        throw new InvalidOperationException("Der Agent advertisiert die verbindliche Authentifizierungsmethode '" + methodId + "' nicht.");
                    if (string.IsNullOrWhiteSpace(authenticationSecret))
                        throw new InvalidOperationException("Für die nicht-interaktive Agentenauthentifizierung liegt kein Secret vor.");
                    await connection.SendRequestAsync("authenticate", new Dictionary<string, object?>
                    {
                        ["methodId"] = methodId,
                        ["_meta"] = new Dictionary<string, string> { [metaName] = authenticationSecret },
                    }, timeoutCts.Token).ConfigureAwait(false);
                }
                return new OrchestratedAcpSession(process, connection, initialize);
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
