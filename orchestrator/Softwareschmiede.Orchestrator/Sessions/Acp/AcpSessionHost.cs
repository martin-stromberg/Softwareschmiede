using System.Diagnostics;
using System.Text.Json;

namespace Softwareschmiede.Orchestrator.Sessions.Acp;

/// <summary>Schlanker kopfloser ACP-Session-Host (B5): Handshake (initialize → optional
/// authenticate → session/new), minimaler Prompt-Roundtrip mit Liveness-Zeitstempel und
/// kontrolliertem Stop. Bewusst ohne die WPF-/Terminal-/Transkript-Last der alten Welt.</summary>
internal sealed class AcpSessionHost : IDisposable
{
    private readonly Process _process;
    private readonly AcpJsonRpcConnection _connection;
    private readonly Action<string> _log;
    private bool _disposed;

    private AcpSessionHost(Process process, AcpJsonRpcConnection connection, Action<string> log)
    {
        _process = process;
        _connection = connection;
        _log = log;
    }

    /// <summary>Die ACP-Session-ID nach erfolgreichem session/new.</summary>
    public string SessionId { get; private set; } = string.Empty;

    public int ProcessId => _process.Id;

    public bool HasExited => _process.HasExited;

    /// <summary>Startet den Prozess und führt den vollständigen ACP-Handshake durch.
    /// Wirft bei jedem Handshake-Versagen — der Aufrufer (Supervisor) klassifiziert.</summary>
    public static async Task<AcpSessionHost> StartAsync(
        OrchestrationLaunchSpec spec,
        bool requiresAuthentication,
        string? authMethodId,
        string? authApiKey,
        TimeSpan handshakeTimeout,
        Action<string> log,
        CancellationToken ct)
    {
        var start = IsolatedAcpProcessFactory.Create(spec);
        var process = new Process { StartInfo = start.StartInfo, EnableRaisingEvents = true };
        if (!process.Start())
            throw new InvalidOperationException("Der ACP-Prozess konnte nicht gestartet werden.");

        try
        {
            var connection = new AcpJsonRpcConnection(
                process.StandardOutput.BaseStream,
                process.StandardInput.BaseStream,
                redactionSecrets: authApiKey is null ? null : new[] { authApiKey });
            var host = new AcpSessionHost(process, connection, log);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(handshakeTimeout);

            // Schritt 1: initialize
            var initResult = await connection.SendRequestAsync("initialize", AcpProtocol.InitializeParams(), timeoutCts.Token)
                .ConfigureAwait(false);
            log($"initialize beantwortet (prozess {process.Id})");

            // Schritt 2: optional authenticate
            if (requiresAuthentication)
            {
                var authParams = BuildAuthenticateParams(authMethodId, authApiKey);
                await connection.SendRequestAsync("authenticate", authParams, timeoutCts.Token).ConfigureAwait(false);
                log("authenticate beantwortet");
            }

            // Schritt 3: session/new
            var sessionResult = await connection.SendRequestAsync(
                "session/new", AcpProtocol.SessionNewParams(spec.WorkingDirectory), timeoutCts.Token).ConfigureAwait(false);
            if (AcpProtocol.TryDeserialize<AcpSessionCreateResult>(sessionResult, out var created) && created is not null)
                host.SessionId = created.SessionId ?? created.Id ?? string.Empty;
            if (string.IsNullOrEmpty(host.SessionId))
                throw new InvalidOperationException("session/new ohne Session-ID beantwortet.");
            log($"session/new beantwortet: session {host.SessionId}");
            return host;
        }
        catch
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
            process.Dispose();
            throw;
        }
    }

    /// <summary>Minimaler Prompt-Roundtrip — die Lebenszuckung der Idle-Session (B5).
    /// Liefert die Roundtrip-Dauer; jede erfolgreiche Antwort ist ein Liveness-Beweis.</summary>
    public async Task<TimeSpan> PingRoundtripAsync(string prompt, TimeSpan timeout, CancellationToken ct)
    {
        var stoppuhr = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var result = await _connection.SendRequestAsync(
            "session/prompt", AcpProtocol.SessionPromptParams(SessionId, prompt), timeoutCts.Token).ConfigureAwait(false);
        stoppuhr.Stop();
        return stoppuhr.Elapsed;
    }

    /// <summary>Kontrolliertes Stoppen: stdin schließen, kurze Gnadenfrist, dann Kill.</summary>
    public async Task StopAsync(TimeSpan gnadenfrist)
    {
        try
        {
            if (!_process.HasExited)
            {
                try
                {
                    _process.StandardInput.Close();
                }
                catch (IOException)
                {
                }
                using var cts = new CancellationTokenSource(gnadenfrist);
                try
                {
                    await _process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (!_process.HasExited)
                        _process.Kill(entireProcessTree: true);
                }
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _connection.Dispose();
        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        _process.Dispose();
    }

    /// <summary>Baut die authenticate-Parameter. Der Testserver erwartet den API-Key unter
    /// `_meta.api_key` (ACP_TEST_META_KEY überschreibbar); Devin nutzt methodId devin-browser.</summary>
    private static object BuildAuthenticateParams(string? authMethodId, string? authApiKey)
    {
        var methodId = authMethodId ?? "devin-browser";
        if (authApiKey is null)
            return AcpProtocol.AuthenticateParams(methodId);
        return new
        {
            methodId,
            _meta = new Dictionary<string, JsonElement>
            {
                ["api_key"] = JsonSerializer.SerializeToElement(authApiKey),
            },
        };
    }
}
