using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Terminal;

namespace Softwareschmiede.Application.Services;

/// <summary><see cref="IScmPromptSessionAdapter"/> für den ACP-Modus: Bereitschaft und Prompt-Zustellung
/// kommen aus dem Protokollzustand der <see cref="IAcpSession"/> statt aus Screen-Scraping; der
/// dateibasierte SCM-Antwortkanal und seine Kanalprobe bleiben unverändert.</summary>
public sealed class ScmAcpPromptSessionAdapter : IScmPromptSessionAdapter, IDisposable
{
    private static readonly TimeSpan AccessProbeResendDelay = TimeSpan.FromSeconds(60);
    private const int AccessProbeMaxSends = 3;
    private readonly IAcpSession _session;
    private readonly Guid _taskId;
    private readonly ScmExchangeAccess _access;
    private readonly IReadOnlyList<ScmCliConfigurationFile> _files;
    private readonly Func<bool> _isCurrent;
    private readonly TimeProvider _time;
    private readonly object _sync = new();
    private readonly ScmEventExchangeProtocol _probeProtocol = new();
    private ScmExchangeAccessProbe? _accessProbe;
    private DateTimeOffset _accessProbeSentUtc;
    private int _accessProbeSends;
    private string? _sessionName;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ScmPromptReadyStatus _ready = ScmPromptReadyStatus.Ready;
    private DateTimeOffset? _readySinceUtc;
    private readonly ScmCliRecognition _cliRecognition;
    private bool _formatUserConfirmed;

    /// <summary>Bindet die ACP-Startspec, erfasste Dateirechte und eine ACP-Session an den SCM-Vertrag.</summary>
    public ScmAcpPromptSessionAdapter(Guid taskId, Guid runId, string pluginPrefix, AcpSessionSpec spec,
        IAcpSession session, IReadOnlyList<ScmCliConfigurationFile> files, Func<bool> isCurrent,
        TimeProvider? timeProvider = null)
    {
        _taskId = taskId;
        CliRunId = runId;
        PluginPrefix = pluginPrefix;
        _session = session;
        WorkingDirectory = string.IsNullOrWhiteSpace(spec.WorkingDirectory) ? string.Empty : Path.GetFullPath(spec.WorkingDirectory);
        _files = files;
        _isCurrent = isCurrent;
        _time = timeProvider ?? TimeProvider.System;
        _readySinceUtc = _time.GetUtcNow();
        _access = ScmCliAccessEvaluator.EvaluateAcp(pluginPrefix, spec, runId, files);
        _cliRecognition = Recognize(pluginPrefix, session.AgentName, session.AgentVersion);
        if (_cliRecognition.State != ScmCliRecognitionState.Supported)
        {
            _ready = ScmPromptReadyStatus.Unknown;
            _readySinceUtc = null;
        }

        session.RuntimeStatusChanged += OnRuntimeStatusChanged;
        session.Exited += OnExited;
        session.Failed += OnFailed;
    }

    /// <inheritdoc/>
    public Guid CliRunId { get; }

    /// <inheritdoc/>
    public string WorkingDirectory { get; }

    /// <inheritdoc/>
    public string PluginPrefix { get; }

    /// <inheritdoc/>
    public ICliSession Session => _session;

    /// <inheritdoc/>
    public bool IsAlive
    {
        get
        {
            try { return _isCurrent() && _session.Failure is null && _session.ExitCode is null && !_session.Process.HasExited; }
            catch (InvalidOperationException)
            {
                // Test- und streambasierte Sessions können ein nicht-assoziiertes Process-Objekt tragen;
                // ihr Endzustand ist dann ausschließlich über ExitCode/Failure der Session beobachtbar.
                return _isCurrent() && _session.Failure is null && _session.ExitCode is null;
            }
        }
    }

    /// <inheritdoc/>
    public bool IsBusy => ReadyStatus == ScmPromptReadyStatus.Busy;

    /// <inheritdoc/>
    public event Action<ScmPromptReadyStatus>? ReadyStatusChanged;

    /// <inheritdoc/>
    public ScmPromptReadyStatus ReadyStatus
    {
        get
        {
            if (!IsAlive)
                return ScmPromptReadyStatus.Exited;
            lock (_sync)
                return _ready;
        }
    }

    /// <inheritdoc/>
    public DateTimeOffset? ReadySinceUtc
    {
        get
        {
            if (!IsAlive)
                return null;
            lock (_sync)
                return _readySinceUtc;
        }
    }

    /// <inheritdoc/>
    public ScmCliRecognition CliRecognition
    {
        get { lock (_sync) return _cliRecognition; }
    }

    /// <inheritdoc/>
    public async Task<ScmPromptReadyStatus> WaitForInputReadyAsync(CancellationToken ct = default)
    {
        var current = EvaluateReadyStatus();
        if (current is ScmPromptReadyStatus.Ready or ScmPromptReadyStatus.Exited)
            return current;
        Task signal;
        lock (_sync)
            signal = _changed.Task;
        await Task.WhenAny(signal, Task.Delay(TimeSpan.FromSeconds(2), ct)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return EvaluateReadyStatus();
    }

    /// <inheritdoc/>
    public Task<ScmExchangeAccess> CheckExchangeAccessAsync(string exchangePath, CancellationToken ct = default, string? sessionName = null)
        => ScmTaskCoordinator.Shared.RunAsync(_taskId, () => CheckExchangeAccessCoreAsync(exchangePath, sessionName, ct), ct);

    private async Task<ScmExchangeAccess> CheckExchangeAccessCoreAsync(string exchangePath, string? sessionName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(sessionName))
            _sessionName = sessionName;
        var access = _access;
        ScmCliRecognition recognition;
        bool formatUserConfirmed;
        lock (_sync)
        {
            recognition = _cliRecognition;
            formatUserConfirmed = _formatUserConfirmed;
        }

        if (!IsAlive)
        {
            access = access with { Status = ScmExchangeAccessStatus.Unknown, Reason = "CLI-Sitzung hat sich geändert oder wurde beendet." };
        }
        else if (!ScmCliAccessEvaluator.IsUnchanged(_files))
        {
            access = access with { Status = ScmExchangeAccessStatus.Unknown, Reason = "CLI-Konfiguration wurde seit dem Start geändert; regulärer Neustart erforderlich." };
        }
        else
        {
            try
            {
                ScmEventExchangeProtocol.EnsureSafePath(exchangePath);
                var root = Path.Combine(WorkingDirectory, ScmEventExchangeProtocol.DirectoryName);
                var relative = Path.GetRelativePath(root, Path.GetFullPath(exchangePath));
                if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relative))
                {
                    access = access with { Status = ScmExchangeAccessStatus.Denied, Reason = "Antwortkanal liegt außerhalb der erfassten CLI-Schreibwurzel." };
                }
                else if (recognition.State != ScmCliRecognitionState.Supported && !formatUserConfirmed && access.Status == ScmExchangeAccessStatus.Supported)
                {
                    access = access with { Status = ScmExchangeAccessStatus.Unknown, Reason = ScmCliWaitReason.Describe(recognition) };
                }
                else if (access.Status == ScmExchangeAccessStatus.Supported && PluginPrefix != "Softwareschmiede.KiSimulator")
                {
                    var capabilities = ScmRestrictedProcessAccess.CaptureWorkspaceCapabilities(WorkingDirectory);
                    if (_accessProbe is not null && !_accessProbe.RestrictedWriteSids.SequenceEqual(capabilities))
                    {
                        access = access with { Status = ScmExchangeAccessStatus.Unknown, Reason = "Schreibidentitäten des Arbeitsbereichs wurden geändert; regulärer Neustart erforderlich." };
                    }
                    else if (_accessProbe is not null && await _probeProtocol.ReadAccessProbeAsync(_accessProbe, ct).ConfigureAwait(false))
                    {
                        access = access with { RestrictedWriteSids = capabilities, Reason = "Dateitool hat Lesen, Schreiben und Umbenennen im rungebundenen Antwortkanal nachgewiesen." };
                    }
                    else
                    {
                        if (_accessProbe is null && EvaluateReadyStatus() == ScmPromptReadyStatus.Ready)
                        {
                            _accessProbe = await _probeProtocol.PrepareAccessProbeAsync(CliRunId, access.ConfigurationFingerprint,
                                WorkingDirectory, capabilities, ct).ConfigureAwait(false);
                            if (!IsAlive || EvaluateReadyStatus() != ScmPromptReadyStatus.Ready)
                                return access with { Status = ScmExchangeAccessStatus.Unknown, Reason = "CLI ist vor der Dateitool-Probe nicht mehr eingabebereit; regulärer Neustart erforderlich." };
                            await SendAccessProbeAsync(ct).ConfigureAwait(false);
                        }
                        else if (_accessProbe is not null && EvaluateReadyStatus() == ScmPromptReadyStatus.Ready &&
                            _accessProbeSends < AccessProbeMaxSends &&
                            _time.GetUtcNow() - _accessProbeSentUtc >= AccessProbeResendDelay)
                        {
                            await SendAccessProbeAsync(ct).ConfigureAwait(false);
                        }

                        access = access with
                        {
                            Status = ScmExchangeAccessStatus.Unknown,
                            Reason = _accessProbeSends >= AccessProbeMaxSends
                                ? "Nachweis des tatsächlichen Dateitool-Zugriffs steht aus; die lokale Kanalprobe wurde wiederholt ohne Nachweis gesendet. CLI-Sitzung regulär neu starten."
                                : "Nachweis des tatsächlichen Dateitool-Zugriffs steht aus; separate lokale Kanalprobe muss erfolgreich abgeschlossen werden.",
                        };
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
                access = access with { Status = ScmExchangeAccessStatus.Denied, Reason = "Antwortkanal enthält einen unsicheren oder nicht zugänglichen Pfad." };
            }
        }
        return access;
    }

    private async Task SendAccessProbeAsync(CancellationToken ct)
    {
        SetReady(ScmPromptReadyStatus.Busy);
        await _session.WritePromptAsync(ScmEventExchangeProtocol.BuildAccessProbePrompt(_accessProbe!, _sessionName), ct).Handover.WaitAsync(ct).ConfigureAwait(false);
        _accessProbeSends++;
        _accessProbeSentUtc = _time.GetUtcNow();
    }

    /// <inheritdoc/>
    public bool ConfirmReady(Guid runId)
    {
        if (runId != CliRunId || !IsAlive)
            return false;
        lock (_sync)
        {
            if (_cliRecognition.State == ScmCliRecognitionState.Unknown || _ready == ScmPromptReadyStatus.Busy)
                return false;
            if (_cliRecognition.State == ScmCliRecognitionState.Unsupported)
                _formatUserConfirmed = true;
        }

        // SetReady löst ReadyStatusChanged bewusst außerhalb des Adapter-Locks aus; deshalb darf es
        // auch nicht aus einem bereits lock-haltenden ConfirmReady heraus aufgerufen werden.
        SetReady(ScmPromptReadyStatus.Ready);
        return true;
    }

    /// <inheritdoc/>
    public async Task WritePromptAsync(string prompt, CancellationToken ct = default)
    {
        await ScmTaskCoordinator.Shared.RunAsync(_taskId, async () =>
        {
            // Im Gegensatz zur Tastatur-Simulation des Terminalpfads transportiert ACP den Prompt
            // als JSON-String. Mehrzeilige SCM-Prompts sind daher zulässig und müssen nicht auf
            // einzeilige Eingaben beschnitten werden.
            var access = await CheckExchangeAccessAsync(Path.Combine(WorkingDirectory, ScmEventExchangeProtocol.DirectoryName), ct).ConfigureAwait(false);
            if (access.Status != ScmExchangeAccessStatus.Supported)
                throw new InvalidOperationException(access.Reason);
            if (!IsAlive || EvaluateReadyStatus() != ScmPromptReadyStatus.Ready)
                throw new InvalidOperationException("CLI ist nicht mehr am bestätigten Eingabeprompt.");
            SetReady(ScmPromptReadyStatus.Busy);
            // SCM-Zustellungen sind bewusst an die bestätigte technische Übergabe gekoppelt, nicht
            // an das protokollseitige Turn-Ende: Langlaufende Agenten-Turns dürfen das sequenzielle
            // SCM-Polling nicht blockieren. Die vertragsseitige Busy-Ablehnung propagiert als nicht
            // bestätigte Übergabe; die weitere fachliche Zustellstatus-Differenzierung erfolgt im
            // Aktivitätsschritt.
            await _session.WritePromptAsync(prompt, ct).Handover.WaitAsync(ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    private ScmPromptReadyStatus EvaluateReadyStatus()
    {
        if (!IsAlive)
            return ScmPromptReadyStatus.Exited;
        lock (_sync)
        {
            // Ein Permission-Request gehört zum selben laufenden Turn: Solange er unbeantwortet
            // ist, darf SCM keine weitere Zustellung erwarten, auch wenn der protokollische
            // RuntimeStatus dafür WaitingForInput (statt Running) lautet.
            if (_session.RuntimeStatus == CliRuntimeStatus.Running || _session.PendingInteraction is not null)
                return ScmPromptReadyStatus.Busy;
            if (_cliRecognition.State != ScmCliRecognitionState.Supported && !_formatUserConfirmed)
                return ScmPromptReadyStatus.Unknown;
            return ScmPromptReadyStatus.Ready;
        }
    }

    private void OnRuntimeStatusChanged(object? sender, CliRuntimeStatusChangedEventArgs args)
    {
        if (args.Status == CliRuntimeStatus.Running)
        {
            SetReady(ScmPromptReadyStatus.Busy);
            return;
        }
        if (args.Status == CliRuntimeStatus.Inactive)
        {
            SetReady(ScmPromptReadyStatus.Exited);
            return;
        }
        SetReady(EvaluateReadyStatus());
    }

    private void SetReady(ScmPromptReadyStatus ready)
    {
        lock (_sync)
        {
            if (_ready == ready)
                return;
            _ready = ready;
            _readySinceUtc = ready == ScmPromptReadyStatus.Ready ? _time.GetUtcNow() : null;
            var previous = _changed;
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            previous.TrySetResult();
        }

        // Ereignisse niemals unter _sync auslösen: UI-Subscriber marshallen synchron und lesen
        // anschließend ReadyStatus/ReadySinceUtc, die denselben Lock nehmen (Lock-Ordering-Deadlock).
        try { ReadyStatusChanged?.Invoke(ready); }
        catch (Exception) { }
    }

    private void OnExited(object? sender, TerminalSessionExitedEventArgs args) => SetReady(ScmPromptReadyStatus.Exited);
    private void OnFailed(object? sender, TerminalSessionFailedEventArgs args) => SetReady(ScmPromptReadyStatus.Exited);

    private static ScmCliRecognition Recognize(string pluginPrefix, string? agentName, string? agentVersion)
    {
        if (!ScmCliPromptProfile.TryGet(pluginPrefix, out var profile))
            return new ScmCliRecognition(ScmCliRecognitionState.Unknown, null, null, null);
        var matchesAgent = !string.IsNullOrWhiteSpace(agentName)
            && (agentName.Contains(profile.BannerAnchor, StringComparison.OrdinalIgnoreCase)
                || profile.AcpAgentNames.Any(acpAgentName => string.Equals(agentName, acpAgentName, StringComparison.OrdinalIgnoreCase)));
        if (!matchesAgent)
            return new ScmCliRecognition(ScmCliRecognitionState.Unknown, profile.DisplayName, null, profile.SupportedVersionsText);
        if (!Version.TryParse(agentVersion, out var version))
            return new ScmCliRecognition(ScmCliRecognitionState.Unsupported, profile.DisplayName, null, profile.SupportedVersionsText);
        var supported = profile.SupportedRanges.Any(range => range.Contains(version));
        return new ScmCliRecognition(supported ? ScmCliRecognitionState.Supported : ScmCliRecognitionState.Unsupported,
            profile.DisplayName, version, profile.SupportedVersionsText);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _session.RuntimeStatusChanged -= OnRuntimeStatusChanged;
        _session.Exited -= OnExited;
        _session.Failed -= OnFailed;
    }
}
