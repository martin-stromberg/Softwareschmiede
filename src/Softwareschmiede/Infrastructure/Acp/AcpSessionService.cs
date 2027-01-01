using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Acp.Protocol;
using Softwareschmiede.Infrastructure.Terminal;

namespace Softwareschmiede.Infrastructure.Acp;

/// <summary>Ergebnis eines erfolgreichen ACP-Sitzungsstarts.</summary>
/// <param name="Process">Der gestartete Agentenprozess.</param>
/// <param name="Session">Die hochlevelige ACP-Session.</param>
public sealed record AcpSessionStartResult(Process Process, IAcpSession Session);

/// <summary>Factory für ACP-Sitzungen einer Aufgabe.</summary>
public interface IAcpSessionFactory
{
    /// <summary>Startet eine ACP-Session aus einer <see cref="AcpSessionSpec"/>.</summary>
    /// <param name="workItemId">ID der zugehörigen Aufgabe.</param>
    /// <param name="spec">Startbeschreibung des Agenten.</param>
    /// <param name="transcriptSink">Optionaler Mitschnitt der Protokollframes.</param>
    /// <param name="healthCheck">Optionaler Plugin-Healthcheck für Diagnosezwecke.</param>
    /// <param name="ct">Abbruch-Token.</param>
    /// <returns>Prozess und hochlevelige Session.</returns>
    Task<AcpSessionStartResult> StartAsync(Guid workItemId, AcpSessionSpec spec,
        AcpTranscriptRecorder? transcriptSink = null, Func<CancellationToken, Task<bool>>? healthCheck = null,
        CancellationToken ct = default);

    /// <summary>Startet eine ACP-Session und nutzt bei vorhandener ID sowie deklarierter Agent-Capability
    /// <c>session/load</c> statt <c>session/new</c>.</summary>
    /// <param name="workItemId">ID der zugehörigen Aufgabe.</param>
    /// <param name="spec">Startbeschreibung des Agenten.</param>
    /// <param name="previousSessionId">Bekannte frühere ACP-Session-ID oder <c>null</c>.</param>
    /// <param name="transcriptSink">Optionaler Mitschnitt der Protokollframes.</param>
    /// <param name="healthCheck">Optionaler Plugin-Healthcheck für Diagnosezwecke.</param>
    /// <param name="ct">Abbruch-Token.</param>
    /// <returns>Prozess und hochlevelige Session.</returns>
    Task<AcpSessionStartResult> StartAsync(Guid workItemId, AcpSessionSpec spec, string? previousSessionId,
        AcpTranscriptRecorder? transcriptSink = null, Func<CancellationToken, Task<bool>>? healthCheck = null,
        CancellationToken ct = default);
}

/// <summary>Prozess- und Handshake-Implementierung der ACP-Sitzungserzeugung. Nutzt denselben
/// Executable-Resolver wie der Terminalpfad, startet den Agenten mit umgeleitetem stdio und führt
/// <c>initialize</c>, bedingtes <c>authenticate</c> sowie <c>session/new</c>/<c>session/load</c> aus.</summary>
public sealed class AcpSessionService : IAcpSessionFactory
{
    private static readonly TimeSpan DefaultHandshakeTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultAuthenticationTimeout = TimeSpan.FromMinutes(5);
    private readonly ILogger<AcpSessionService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _handshakeTimeout;
    private readonly TimeSpan _authenticationTimeout;

    /// <summary>Erstellt einen neuen ACP-Session-Service.</summary>
    /// <param name="logger">Optionaler Logger.</param>
    /// <param name="timeProvider">Zeitquelle für die Session-Ereignisse.</param>
    public AcpSessionService(ILogger<AcpSessionService>? logger = null, TimeProvider? timeProvider = null)
        : this(logger, timeProvider, DefaultHandshakeTimeout, DefaultAuthenticationTimeout)
    {
    }

    internal AcpSessionService(ILogger<AcpSessionService>? logger, TimeProvider? timeProvider,
        TimeSpan handshakeTimeout, TimeSpan authenticationTimeout)
    {
        _logger = logger ?? NullLogger<AcpSessionService>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _handshakeTimeout = handshakeTimeout;
        _authenticationTimeout = authenticationTimeout;
    }

    /// <inheritdoc/>
    public Task<AcpSessionStartResult> StartAsync(Guid workItemId, AcpSessionSpec spec,
        AcpTranscriptRecorder? transcriptSink = null, Func<CancellationToken, Task<bool>>? healthCheck = null,
        CancellationToken ct = default)
        => StartAsync(workItemId, spec, null, transcriptSink, healthCheck, ct);

    /// <inheritdoc/>
    public async Task<AcpSessionStartResult> StartAsync(Guid workItemId, AcpSessionSpec spec, string? previousSessionId,
        AcpTranscriptRecorder? transcriptSink = null, Func<CancellationToken, Task<bool>>? healthCheck = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (string.IsNullOrWhiteSpace(spec.FileName))
            throw new ArgumentException("AcpSessionSpec.FileName darf nicht leer sein.", nameof(spec));

        var resolution = TerminalExecutableResolver.Resolve(ToTerminalSpec(spec));
        if (resolution.Status is TerminalExecutableStatus.NotFound or TerminalExecutableStatus.NotExecutable)
        {
            var detail = resolution.Detail ?? "Executable nicht startbar.";
            throw new InvalidOperationException(
                $"[Acp-Diagnose] Executable '{spec.FileName}' nicht startbar (Plugin '{spec.PluginName}'): {detail}");
        }

        var normalizedSpec = FromTerminalSpec(resolution.NormalizedSpec, spec);
        var process = CreateProcess(normalizedSpec);
        Process? startedProcess = null;
        var stderr = new StringBuilder();
        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Der Prozess konnte nicht gestartet werden.");
            startedProcess = process;
            _ = CaptureStderrAsync(process, stderr);

            var connection = new AcpJsonRpcConnection(process.StandardOutput.BaseStream, process.StandardInput.BaseStream, leaveOpen: true);
            AttachTranscript(connection, transcriptSink);
            try
            {
                JsonElement initializeResult;
                try
                {
                    using var initializeTimeout = CreateOperationTimeout(ct, _handshakeTimeout);
                    initializeResult = await connection.SendRequestAsync("initialize", AcpProtocol.InitializeParams(), initializeTimeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw CreateHandshakeFailure("initialize-Handshake hat das Zeitlimit überschritten", process, stderr);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    throw CreateHandshakeFailure($"initialize-Handshake fehlgeschlagen: {ex.Message}", process, stderr);
                }

                AcpProtocol.TryDeserialize<AcpInitializeResult>(initializeResult, out var initialize);
                var protocolVersion = initialize?.ProtocolVersion ?? 0;
                if (protocolVersion != AcpProtocol.SupportedProtocolVersion)
                {
                    throw CreateHandshakeFailure(
                        $"Nicht unterstützte ACP-Protokollversion {protocolVersion}; erwartet wird {AcpProtocol.SupportedProtocolVersion}",
                        process,
                        stderr);
                }

                var authMethodId = initialize?.AuthMethods?
                    .Where(method => method.IsProtocolDriven)
                    .Select(method => method.EffectiveId)
                    .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id))
                    ?? GetFirstProtocolDrivenAuthMethodId(initializeResult);
                var agentName = initialize?.AgentInfo?.EffectiveName;
                var agentVersion = initialize?.AgentInfo?.Version;
                var canLoad = initialize?.AgentCapabilities?.LoadSession == true;
                var useLoad = canLoad && !string.IsNullOrWhiteSpace(previousSessionId);
                var sessionOperation = useLoad ? "session/load" : "session/new";

                JsonElement sessionResult;
                try
                {
                    sessionResult = await SendSessionCreateAsync().ConfigureAwait(false);
                }
                catch (AcpJsonRpcException ex) when (IsAuthenticationRequired(ex))
                {
                    if (string.IsNullOrWhiteSpace(authMethodId))
                    {
                        throw CreateHandshakeFailure(
                            $"{sessionOperation} erfordert Authentifizierung, der Agent deklariert aber keine authenticate-fähige Methode",
                            process,
                            stderr);
                    }

                    try
                    {
                        using var authenticateTimeout = CreateOperationTimeout(ct, _authenticationTimeout);
                        _logger.LogInformation(
                            "ACP-Session für Aufgabe {AufgabeId} erfordert Authentifizierung mit Methode {AuthMethod}; die Softwareschmiede wartet bis zu {AuthenticationTimeout} auf den interaktiven Abschluss.",
                            workItemId, authMethodId, _authenticationTimeout);
                        await connection.SendRequestAsync("authenticate", AcpProtocol.AuthenticateParams(authMethodId), authenticateTimeout.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw CreateHandshakeFailure(
                            $"authenticate mit Methode '{authMethodId}' hat das Zeitlimit von {FormatTimeout(_authenticationTimeout)} überschritten; die interaktive Anmeldung wurde nicht rechtzeitig abgeschlossen",
                            process,
                            stderr);
                    }
                    catch (Exception authException) when (authException is not OperationCanceledException)
                    {
                        throw CreateHandshakeFailure($"authenticate mit Methode '{authMethodId}' fehlgeschlagen: {authException.Message}", process, stderr);
                    }

                    try
                    {
                        sessionResult = await SendSessionCreateAsync().ConfigureAwait(false);
                    }
                    catch (AcpJsonRpcException retryException) when (IsAuthenticationRequired(retryException))
                    {
                        throw CreateHandshakeFailure(
                            $"{sessionOperation} erfordert auch nach authenticate mit Methode '{authMethodId}' weiterhin Authentifizierung",
                            process,
                            stderr);
                    }
                }

                async Task<JsonElement> SendSessionCreateAsync()
                {
                    try
                    {
                        using var sessionCreateTimeout = CreateOperationTimeout(ct, _handshakeTimeout);
                        return await connection.SendRequestAsync(
                            sessionOperation,
                            useLoad
                                ? AcpProtocol.SessionLoadParams(previousSessionId!, normalizedSpec.WorkingDirectory)
                                : AcpProtocol.SessionNewParams(normalizedSpec.WorkingDirectory),
                            sessionCreateTimeout.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw CreateHandshakeFailure($"{sessionOperation} hat das Zeitlimit überschritten", process, stderr);
                    }
                    catch (AcpJsonRpcException ex) when (useLoad && !IsAuthenticationRequired(ex))
                    {
                        // Gemerkte Session-IDs können veralten (remote gelöscht, Arbeitsverzeichnis
                        // oder Agent gewechselt). Statt den CLI-Start dieser Aufgabe dauerhaft zu
                        // blockieren, fällt der Handshake einmalig kontrolliert auf session/new zurück;
                        // die frisch vergebene Session-ID ersetzt die veraltete in der Persistenz.
                        _logger.LogWarning(
                            "session/load für Aufgabe {AufgabeId} mit Session {SessionId} fehlgeschlagen ({Message}); es wird eine neue Session eröffnet.",
                            workItemId, previousSessionId, ex.Message);
                        useLoad = false;
                        sessionOperation = "session/new";
                        return await SendSessionCreateAsync().ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException && !IsAuthenticationRequired(ex))
                    {
                        throw CreateHandshakeFailure($"{sessionOperation} fehlgeschlagen: {ex.Message}", process, stderr);
                    }
                }

                AcpProtocol.TryDeserialize<AcpSessionCreateResult>(sessionResult, out var sessionCreate);
                // ACP v1 unterscheidet die beiden Verträge bewusst: session/new muss die frisch
                // vergebene sessionId liefern. session/load bestätigt dagegen die bereits aus dem
                // Request bekannte Session und hat im v1-Schema keine sessionId im Ergebnis.
                var sessionId = useLoad ? previousSessionId : sessionCreate?.EffectiveSessionId;
                if (string.IsNullOrWhiteSpace(sessionId))
                    throw CreateHandshakeFailure($"{(useLoad ? "session/load" : "session/new")} lieferte keine sessionId", process, stderr);

                await ApplyRequestedSessionModeAsync(connection, spec, sessionId, sessionCreate?.Modes, process, stderr, ct).ConfigureAwait(false);

                var session = new AcpSession(process, connection, sessionId, agentName, agentVersion, protocolVersion,
                    transcriptSink, _timeProvider);
                _logger.LogInformation(
                    "ACP-Session für Aufgabe {AufgabeId} gestartet (PID: {Pid}, Session: {SessionId}, Agent: {AgentName} {AgentVersion}).",
                    workItemId, process.Id, sessionId, agentName, agentVersion);
                return new AcpSessionStartResult(process, session);
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
        catch (Exception ex)
        {
            // Nach einem erfolgreichen process.Start() ist diese Methode für den Agentenprozess
            // verantwortlich, bis die vollständig initialisierte AcpSession ihn übernimmt. Deshalb
            // wird in jedem Fehlerpfad bereinigt — auch bei Benutzerabbruch und Handshake-Timeout,
            // damit keine devin-acp-Waise im Hintergrund weiterläuft.
            if (startedProcess is not null)
            {
                try { if (!startedProcess.HasExited) startedProcess.Kill(entireProcessTree: true); } catch { }
                try { startedProcess.WaitForExit(1000); } catch { }
            }
            process.Dispose();

            if (ex is OperationCanceledException && ct.IsCancellationRequested)
                throw;
            if (ex is InvalidOperationException invalidOperation && invalidOperation.Message.Contains("[Acp-Diagnose]", StringComparison.Ordinal))
                throw;
            throw new InvalidOperationException(
                $"[Acp-Diagnose] ACP-Start von '{spec.FileName}' (Plugin '{spec.PluginName}') fehlgeschlagen: {ex.Message}{StderrSuffix(stderr)}", ex);
        }
    }

    private async Task ApplyRequestedSessionModeAsync(
        AcpJsonRpcConnection connection,
        AcpSessionSpec spec,
        string sessionId,
        AcpSessionModeState? modes,
        Process process,
        StringBuilder stderr,
        CancellationToken ct)
    {
        var requestedModeId = spec.RequestedSessionModeId?.Trim();
        if (string.IsNullOrWhiteSpace(requestedModeId))
            return;

        var availableModes = modes?.AvailableModes ?? [];
        var selectedModeId = requestedModeId;
        if (availableModes.Length > 0)
        {
            var selectedMode = availableModes.FirstOrDefault(mode =>
                !string.IsNullOrWhiteSpace(mode.Id)
                && string.Equals(mode.Id, requestedModeId, StringComparison.OrdinalIgnoreCase));
            if (selectedMode?.Id is not { Length: > 0 } advertisedModeId)
            {
                var availableText = $"verfügbar: {string.Join(", ", availableModes.Select(mode => mode.Id).Where(id => !string.IsNullOrWhiteSpace(id)))}";
                throw CreateHandshakeFailure(
                    $"Der konfigurierte ACP-Session-Modus '{requestedModeId}' kann nicht aktiviert werden ({availableText})",
                    process,
                    stderr);
            }
            selectedModeId = advertisedModeId;
        }

        if (string.Equals(modes?.CurrentModeId, selectedModeId, StringComparison.Ordinal))
            return;

        try
        {
            using var timeout = CreateOperationTimeout(ct, _handshakeTimeout);
            await connection.SendRequestAsync(
                "session/set_mode",
                AcpProtocol.SessionSetModeParams(sessionId, selectedModeId),
                timeout.Token).ConfigureAwait(false);
            _logger.LogInformation(
                "ACP-Session {SessionId} wurde in den konfigurierten Modus {ModeId} versetzt.",
                sessionId,
                selectedModeId);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw CreateHandshakeFailure(
                $"session/set_mode für Modus '{selectedModeId}' hat das Zeitlimit überschritten",
                process,
                stderr);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw CreateHandshakeFailure(
                $"session/set_mode für Modus '{selectedModeId}' fehlgeschlagen: {ex.Message}",
                process,
                stderr);
        }
    }

    private InvalidOperationException CreateHandshakeFailure(string reason, Process process, StringBuilder stderr)
    {
        var processState = DescribeProcessState(process);
        return new InvalidOperationException($"[Acp-Diagnose] {reason}. {processState}{StderrSuffix(stderr)}");
    }

    private static string DescribeProcessState(Process process)
    {
        try
        {
            return process.HasExited
                ? $"Der Agentenprozess wurde bereits mit ExitCode {process.ExitCode} beendet."
                : "Der Agentenprozess läuft noch.";
        }
        catch
        {
            return "Der Zustand des Agentenprozesses ist nicht ermittelbar.";
        }
    }

    private static string StderrSuffix(StringBuilder stderr)
    {
        var text = stderr.ToString().Trim();
        if (text.Length == 0)
            return string.Empty;
        if (text.Length > 2000)
            text = text[^2000..];
        return $" | stderr: {text}";
    }

    private static bool IsAuthenticationRequired(Exception ex)
        => ex is AcpJsonRpcException rpcException
            && (rpcException.ErrorCode == -32000 || rpcException.Message.Contains("auth_required", StringComparison.OrdinalIgnoreCase));

    private static string? GetFirstProtocolDrivenAuthMethodId(JsonElement initializeResult)
    {
        if (initializeResult.ValueKind != JsonValueKind.Object
            || !initializeResult.TryGetProperty("authMethods", out var methods)
            || methods.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var method in methods.EnumerateArray())
        {
            if (method.ValueKind == JsonValueKind.String)
                return method.GetString();
            var type = AcpProtocol.GetString(method, "type");
            if (!string.IsNullOrWhiteSpace(type) && !string.Equals(type, "agent", StringComparison.Ordinal))
                continue;
            var id = AcpProtocol.GetString(method, "id", "methodId", "authMethodId");
            if (!string.IsNullOrWhiteSpace(id))
                return id;
        }
        return null;
    }

    private static void AttachTranscript(AcpJsonRpcConnection connection, AcpTranscriptRecorder? recorder)
    {
        if (recorder is null)
            return;
        connection.FrameTransmitted += frame => recorder.OnFrame(
            frame.Direction == AcpFrameDirection.Incoming ? "in" : "out",
            frame.MethodOrType,
            frame.Payload);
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
                    if (stderr.Length < 64 * 1024)
                        stderr.Append(buffer, 0, read);
                }
            }
        }
        catch (Exception)
        {
        }
    }


    private static CancellationTokenSource CreateOperationTimeout(CancellationToken ct, TimeSpan timeout)
    {
        var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        return timeoutCts;
    }

    private static string FormatTimeout(TimeSpan timeout)
        => timeout.TotalMinutes >= 1
            ? $"{timeout.TotalMinutes:0.#} Minuten"
            : $"{timeout.TotalSeconds:0.#} Sekunden";

    private static Process CreateProcess(AcpSessionSpec spec)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = spec.FileName,
            Arguments = spec.Arguments,
            WorkingDirectory = spec.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // Encoding.UTF8 trägt eine BOM-Preamble, die .NET beim Zugriff auf den
            // StandardInput-StreamWriter in die Pipe schreibt — auch dann, wenn ausschließlich
            // roh über BaseStream geschrieben wird. Strikte NDJSON-Parser (z. B. die Rust-
            // Implementierung der Devin CLI) verwerfen den ersten Frame damit als Parse-Error
            // und der initialize-Handshake läuft ins Timeout. Deshalb BOM-frei bleiben.
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        foreach (var entry in spec.EnvironmentVariables)
        {
            if (entry.Value is null)
                startInfo.Environment.Remove(entry.Key);
            else
                startInfo.Environment[entry.Key] = entry.Value;
        }
        if (!startInfo.Environment.ContainsKey("PATH"))
            startInfo.Environment["PATH"] = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        return new Process { StartInfo = startInfo, EnableRaisingEvents = true };
    }

    private static TerminalSessionStartSpec ToTerminalSpec(AcpSessionSpec spec) => new()
    {
        FileName = spec.FileName,
        Arguments = spec.Arguments,
        WorkingDirectory = spec.WorkingDirectory,
        EnvironmentVariables = spec.EnvironmentVariables,
        PluginName = spec.PluginName,
        OptionalParameters = spec.OptionalParameters,
    };

    private static AcpSessionSpec FromTerminalSpec(TerminalSessionStartSpec normalized, AcpSessionSpec original) => original with
    {
        FileName = normalized.FileName,
        Arguments = normalized.Arguments,
    };
}
