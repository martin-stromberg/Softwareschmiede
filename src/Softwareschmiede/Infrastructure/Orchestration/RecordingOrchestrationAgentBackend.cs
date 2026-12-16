using System.Text.Json;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Prozessloses, aufzeichnendes Orchestrierungs-Backend ausschließlich für
/// automatisierte WPF-Ende-zu-Ende-Tests. Es startet keinen externen Agenten, erzeugt aber
/// dieselbe durable Host-/Sequenzierungsinteraktion und synthetische Agentenmeldungen. Die
/// Registrierung erfolgt nur im Testmodus mit explizit gesetztem Aufzeichnungspfad.</summary>
public sealed class RecordingOrchestrationAgentBackend(string recordingFilePath) : IOrchestrationAgentBackend
{
    private readonly object _sync = new();

    /// <inheritdoc/>
    public string PluginId => "e2e-recording";

    /// <inheritdoc/>
    public Task<IOrchestrationAgentSession> StartAsync(OrchestrationAgentProcessLaunch launch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(recordingFilePath)!);
            File.AppendAllText(recordingFilePath,
                $"--- session-start project={launch.ProjectId} key={launch.SessionKey} ---{Environment.NewLine}");
        }

        return Task.FromResult<IOrchestrationAgentSession>(new Session(recordingFilePath, launch, _sync));
    }

    private sealed class Session(string recordingFilePath, OrchestrationAgentProcessLaunch launch, object sync) : IOrchestrationAgentSession
    {
        private readonly List<OrchestratedAcpUpdateObservation> _updates = [];
        private bool _disposed;

        public string? SessionId { get; private set; }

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
            SessionId = sessionId;
            Append($"session/load id={sessionId}");
            return Task.CompletedTask;
        }

        public async Task SendPromptAndWaitTurnEndAsync(string prompt, CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ct.ThrowIfCancellationRequested();
            Append($"--- prompt begin session={SessionId} ---{Environment.NewLine}{prompt}{Environment.NewLine}--- prompt end ---");
            await Task.Delay(50, ct).ConfigureAwait(false);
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

        public IReadOnlyList<OrchestratedAcpUpdateObservation> DrainUpdates()
        {
            lock (sync)
            {
                var updates = _updates.ToArray();
                _updates.Clear();
                return updates;
            }
        }

        public ValueTask DisposeAsync()
        {
            _disposed = true;
            Append($"session/end key={launch.SessionKey}");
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
