using System.Text.Json;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Prozessloses, aufzeichnendes Orchestrierungs-Backend ausschließlich für
/// automatisierte WPF-Ende-zu-Ende-Tests. Es startet keinen externen Agenten, erzeugt aber
/// dieselbe durable Host-/Sequenzierungsinteraktion und synthetische Agentenmeldungen. Die
/// Registrierung erfolgt nur im Testmodus mit explizit gesetztem Aufzeichnungspfad.
/// Über die atomar aktualisierbare Steuerdatei (<c>SOFTWARESCHMIEDE_TEST_ORCHESTRATION_CONTROL</c>)
/// sind je Plugin die Ack-Modi <c>immediate</c>/<c>delayed</c>/<c>manual</c> sowie einmalige,
/// verbrauchbare Fault-Controls <c>communication-error</c>, <c>process-exit</c> und
/// <c>load-failure</c> deterministisch schaltbar. Ein manuell gehaltener in-flight Turn ist
/// cancellation-echt: Der Turn-Abbruch (z. B. des Pluginwechsels) beendet das Warten ohne
/// Quittierung — die zugestellte Arbeit bleibt damit ehrlich nicht quittiert.</summary>
public sealed class RecordingOrchestrationAgentBackend : IOrchestrationAgentBackend
{
    private static readonly TimeSpan ManualHoldPollInterval = TimeSpan.FromMilliseconds(100);

    private readonly string _recordingFilePath;
    private readonly string? _controlFilePath;
    private readonly object _sync;
    private readonly RecordingOrchestrationTestControlState _controlState;
    private readonly IOrchestrationMcpServer? _mcpServer;

    /// <summary>Geteilter prozessinterner Verbrauchszustand der einmaligen Fault-Controls.
    /// Die Factory übergibt dieselbe Instanz an alle je Sessionstart neu erzeugten Backends,
    /// damit ein armiertes Fault über Backend-Instanzen hinweg wirklich nur einmal wirkt.</summary>
    public sealed class RecordingOrchestrationTestControlState
    {
        private readonly object _faultSync = new();
        private readonly Dictionary<string, int> _consumedFaultCounts = new(StringComparer.Ordinal);

        /// <summary>Verbraucht ein armiertes Fault atomar: solange die Anzahl bisheriger Verbräuche
        /// die in der Steuerdatei armierte Anzahl (<paramref name="armedCount"/>) noch nicht erreicht
        /// hat, liefert der Aufruf <see langword="true"/> und zählt einen Verbrauch; danach
        /// <see langword="false"/>. Ein einfach gelistetes Fault wirkt damit wie bisher genau einmal;
        /// eine mehrfache Listung desselben Faults armiert dieselbe Anzahl identischer Wirksamkeiten —
        /// genau der Prüfstein deterministisch identischer Dauerfehler der Eskalations-E2E-Nachweise.</summary>
        public bool TryConsumeFault(string pluginId, string fault, int armedCount = 1)
        {
            lock (_faultSync)
            {
                var key = pluginId + "|" + fault;
                _consumedFaultCounts.TryGetValue(key, out var consumed);
                if (consumed >= armedCount)
                    return false;
                _consumedFaultCounts[key] = consumed + 1;
                return true;
            }
        }
    }

    /// <summary>Erstellt das Aufzeichnungs-Backend. Im Factory-Testmodus wird die jeweils
    /// angeforderte Plugin-ID als Kontext übergeben, damit das Aufzeichnungsprotokoll den
    /// Pluginwechsel ehrlich abbildet; das geteilte Sperrobjekt serialisiert den Dateizugriff
    /// über die je Sessionstart neu erzeugten Backend-Instanzen hinweg.</summary>
    public RecordingOrchestrationAgentBackend(
        string recordingFilePath,
        string? pluginId = null,
        object? sharedSync = null,
        string? controlFilePath = null,
        RecordingOrchestrationTestControlState? controlState = null,
        IOrchestrationMcpServer? mcpServer = null)
    {
        _recordingFilePath = recordingFilePath;
        PluginId = string.IsNullOrWhiteSpace(pluginId) ? "e2e-recording" : pluginId.Trim();
        _sync = sharedSync ?? new object();
        _controlFilePath = controlFilePath;
        _controlState = controlState ?? new RecordingOrchestrationTestControlState();
        _mcpServer = mcpServer;
    }

    /// <inheritdoc/>
    public string PluginId { get; }

    /// <inheritdoc/>
    public async Task<IOrchestrationAgentSession> StartAsync(OrchestrationAgentProcessLaunch launch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_recordingFilePath)!);
            File.AppendAllText(_recordingFilePath,
                $"--- session-start project={launch.ProjectId} key={launch.SessionKey} plugin={PluginId} ---{Environment.NewLine}");
        }

        if (_mcpServer is not null)
        {
            // Test-only MCP-Zugangsnaht: Die produktiven Backends erzeugen denselben sessionbezogenen
            // Zugang und reichen ihn in den Agentenprozess; hier entsteht kein Prozess, deshalb wird der
            // Zugang atomar in eine Datei neben dem Aufzeichnungslog gelegt, damit der Test selbst als
            // Orchestrierer echte tools/call-Anfragen an den laufenden Server stellen kann. Die Datei
            // liegt ausschließlich im temporären Fixture-Verzeichnis des instrumentierten Testlaufs.
            var access = await _mcpServer.StartSessionAsync(launch.ProjectId, launch.SessionKey, ct, launch.UserPromptOnly).ConfigureAwait(false);
            var accessPath = _recordingFilePath + ".mcp-access.json";
            var temporary = accessPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var json = JsonSerializer.Serialize(new
            {
                endpointUrl = access.EndpointUrl,
                bearerToken = access.BearerToken,
                projectId = access.ProjectId,
                sessionKey = launch.SessionKey,
                createdUtc = DateTimeOffset.UtcNow,
            });
            lock (_sync)
            {
                File.WriteAllText(temporary, json);
                File.Move(temporary, accessPath, true);
                File.AppendAllText(_recordingFilePath,
                    $"mcp-access-published project={launch.ProjectId} key={launch.SessionKey} plugin={PluginId}{Environment.NewLine}");
            }
        }

        return new Session(_recordingFilePath, launch, _sync, PluginId, _controlFilePath, _controlState);
    }

    private sealed class Session(
        string recordingFilePath,
        OrchestrationAgentProcessLaunch launch,
        object sync,
        string pluginId,
        string? controlFilePath,
        RecordingOrchestrationTestControlState controlState) : IOrchestrationAgentSession, IOrchestrationAgentSessionTerminationEvidence
    {
        private readonly List<OrchestratedAcpUpdateObservation> _updates = [];
        private bool _disposed;
        private bool _processExited;
        private bool _terminationUnverified;

        public string? SessionId { get; private set; }

        public bool IsAgentProcessTreeTerminated => !_terminationUnverified;

        public bool IsAgentProcessTerminationProofDegraded => false;

        public string? AgentProcessTerminationError => _terminationUnverified
            ? "Simulierter unbewiesener Teardown (teardown-unverified) des aufzeichnenden Agenten."
            : null;

        public Task<string> StartNewSessionAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            SessionId = $"e2e-{launch.ProjectId:N}";
            Append($"session/new id={SessionId}");
            return Task.FromResult(SessionId);
        }

        public Task LoadSessionAsync(string sessionId, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (TryConsumeArmedFault("load-failure"))
            {
                Append($"fault-injected type=load-failure plugin={pluginId}");
                throw new OrchestrationSessionLoadException($"Simulierter einmaliger Ladefehler (load-failure) der Session '{sessionId}'.");
            }

            SessionId = sessionId;
            Append($"session/load id={sessionId}");
            return Task.CompletedTask;
        }

        public async Task SendPromptAndWaitTurnEndAsync(string prompt, CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ct.ThrowIfCancellationRequested();
            ThrowIfProcessExited();
            if (TryConsumeArmedFault("process-exit"))
            {
                // Prozessende-Simulation: Das Fault wirkt genau einmal, aber der Prozess bleibt
                // danach dauerhaft tot — jede weitere Interaktion dieser Session scheitert wie
                // bei einem verwaisten Kindprozess.
                _processExited = true;
                Append($"fault-injected type=process-exit plugin={pluginId}");
                throw new InvalidOperationException("Simuliertes einmaliges Prozessende (process-exit) des aufzeichnenden Agenten.");
            }

            if (TryConsumeArmedFault("communication-error"))
            {
                Append($"fault-injected type=communication-error plugin={pluginId}");
                throw new InvalidOperationException("Simulierter einmaliger Kommunikationsfehler (communication-error) des aufzeichnenden Agenten.");
            }

            Append($"--- prompt begin session={SessionId} ---{Environment.NewLine}{prompt}{Environment.NewLine}--- prompt end ---");
            var control = LoadBackendControl();
            var ackMode = string.IsNullOrWhiteSpace(control.AckMode) ? "immediate" : control.AckMode;
            if (string.Equals(ackMode, "delayed", StringComparison.Ordinal))
            {
                Append($"prompt-ack-waiting session={SessionId} mode=delayed plugin={pluginId}");
                await Task.Delay(Math.Max(control.AckDelayMilliseconds, 1), ct).ConfigureAwait(false);
            }
            else if (string.Equals(ackMode, "manual", StringComparison.Ordinal))
            {
                // Cancellation-echter in-flight Hold: Der Turn bleibt quittierungsoffen gehalten,
                // bis der Test release schreibt oder den Modus umstellt. Der Turn-Abbruch (z. B.
                // der kontrollierten Pluginwechsel-Terminierung) gewinnt immer gegen das Warten —
                // die Arbeit wird dann niemals quittiert.
                Append($"prompt-ack-waiting session={SessionId} mode=manual plugin={pluginId}");
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var current = LoadBackendControl();
                    var currentMode = string.IsNullOrWhiteSpace(current.AckMode) ? "immediate" : current.AckMode;
                    if (current.Release || !string.Equals(currentMode, "manual", StringComparison.Ordinal))
                        break;

                    await Task.Delay(ManualHoldPollInterval, ct).ConfigureAwait(false);
                }
            }
            else
            {
                await Task.Delay(50, ct).ConfigureAwait(false);
            }

            var text = prompt.Contains("Benutzer-Zwischenprompt", StringComparison.Ordinal)
                ? "Der Test-Agent hat den Zwischenprompt sequenziert entgegengenommen."
                : "Der Test-Agent hat den Orchestrierungsschritt sequenziert entgegengenommen.";
            lock (sync)
            {
                _updates.Add(new OrchestratedAcpUpdateObservation(
                    SessionId,
                    "agent_message_chunk",
                    CreateMessageUpdate(text),
                    false,
                    DateTimeOffset.UtcNow));
            }
        }

        /// <summary>Liest die Backend-Steuerung dieses Plugins frisch aus der Steuerdatei.
        /// Eine fehlerhafte Datei ist ein Testsetup-Fehler und wird nicht still ignoriert.</summary>
        private RecordingOrchestrationTestControl.BackendControl LoadBackendControl()
        {
            if (controlFilePath is null)
                return new RecordingOrchestrationTestControl.BackendControl();
            return RecordingOrchestrationTestControl.Load(controlFilePath).BackendForPlugin(pluginId);
        }

        /// <summary>Prüft, ob das benannte Fault in der Steuerdatei armiert ist, und verbraucht
        /// es in diesem Fall atomar — über alle Backend-Instanzen des Prozesses genau einmal.</summary>
        private bool TryConsumeArmedFault(string fault)
        {
            if (controlFilePath is null)
                return false;
            var control = RecordingOrchestrationTestControl.Load(controlFilePath).BackendForPlugin(pluginId);
            var armedCount = control.Faults.Count(x => string.Equals(x, fault, StringComparison.Ordinal));
            return armedCount > 0
                && controlState.TryConsumeFault(pluginId, fault, armedCount);
        }

        private void ThrowIfProcessExited()
        {
            if (_processExited)
                throw new InvalidOperationException("Der aufzeichnende Agentenprozess ist simuliert beendet (process-exit); die Session ist tot.");
        }

        public IReadOnlyList<OrchestratedAcpUpdateObservation> DrainUpdates()
        {
            lock (sync)
            {
                var updates = _updates.ToArray();
                _updates.Clear();
                return updates;
            }
        }

        public Task CancelActiveTurnAsync(CancellationToken ct)
        {
            Append($"session/cancel session={SessionId} plugin={pluginId}");
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            _disposed = true;
            if (TryConsumeArmedFault("teardown-unverified"))
            {
                _terminationUnverified = true;
                Append($"fault-injected type=teardown-unverified plugin={pluginId}");
            }
            Append($"session/end key={launch.SessionKey} plugin={pluginId}");
            return ValueTask.CompletedTask;
        }

        private void Append(string text)
        {
            lock (sync)
            {
                File.AppendAllText(recordingFilePath, text + Environment.NewLine);
            }
        }

        private static JsonElement CreateMessageUpdate(string text)
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                content = new { type = "text", text },
            }));
            return document.RootElement.Clone();
        }
    }
}
