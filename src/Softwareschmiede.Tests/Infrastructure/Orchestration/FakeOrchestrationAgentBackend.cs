using System.Collections.Concurrent;
using System.Text.Json;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Prozessloses Fake des Orchestrierungs-Agenten-Backends mit ehrlicher ACP-Semantik:
/// <c>session/new</c> vergibt verwaltete Session-IDs, <c>session/load</c> kennt ausschließlich
/// zuvor vergebene (simulierte CLI-seitige Sessionpersistenz über Backend-Instanzen hinweg),
/// Prompts kehren konfigurierbar sofort, verzögert, gezielt fehlschlagend oder über ein
/// scriptbares Verhalten zurück. Der Fake erlaubt damit vollautomatisierte Tests der
/// Batch-Zustellung, der Zustell-Quittierung, der Queue-Semantik, der Neustartfestigkeit und
/// des Neuaufbau-Pfads — sowie über echte MCP-HTTP-Aufrufe die Ende-zu-Ende-Kette.</summary>
internal sealed class FakeOrchestrationAgentBackend : IOrchestrationAgentBackend
{
    /// <summary>Geteilte simulierte Sessionpersistenz (überlebt Backend-Neuerzeugung wie die
    /// CLI-seitige Ablage im COPILOT_HOME einen Prozessneustart).</summary>
    internal sealed class PersistedStore
    {
        public ConcurrentDictionary<string, byte> KnownSessionIds { get; } = new(StringComparer.Ordinal);
    }

    private readonly PersistedStore _store;
    private readonly IOrchestrationMcpServer? _mcpServer;

    internal FakeOrchestrationAgentBackend(PersistedStore store, IOrchestrationMcpServer? mcpServer = null, string? pluginId = null)
    {
        _store = store;
        _mcpServer = mcpServer;
        PluginId = string.IsNullOrWhiteSpace(pluginId) ? "github-copilot-cli" : pluginId.Trim();
    }

    /// <summary>Die beim Start erzeugten MCP-Sessionzugänge je Sessionkey — spiegelt exakt das
    /// produktive Verhalten des Copilot-Backends, das den Zugang prozessintern beim Start erzeugt
    /// und als Umgebungsvariable an den CLI-Prozess übergibt.</summary>
    public ConcurrentDictionary<string, OrchestrationMcpSessionAccess> AccessBySessionKey { get; } = new(StringComparer.Ordinal);

    /// <summary>Alle gestarteten Prozesslaunches in Reihenfolge.</summary>
    public ConcurrentBag<OrchestrationAgentProcessLaunch> Launches { get; } = [];

    /// <summary>Alle empfangenen Prompts in Reihenfolge (prozessübergreifend je Backend).</summary>
    public ConcurrentQueue<(string SessionId, string Prompt)> Prompts { get; } = [];

    /// <summary>Anzahl der session/new-Aufrufe.</summary>
    public int NewSessionCount => _newSessionCount;
    private int _newSessionCount;

    /// <summary>Anzahl der session/load-Aufrufe.</summary>
    public int LoadSessionCount => _loadSessionCount;
    private int _loadSessionCount;

    /// <summary>Session-IDs, deren Laden fehlschlagen soll (nicht ladbare/veraltete Sessions).</summary>
    public ConcurrentDictionary<string, byte> UnloadableSessionIds { get; } = new(StringComparer.Ordinal);

    /// <summary>Scriptbares Prompt-Verhalten: wird je Prompt mit dem Sitzungskontext aufgerufen.
    /// Ausnahmen simulieren Kommunikations-/Zustellfehler. <see langword="null"/> = sofortiges Turn-Ende.</summary>
    public Func<FakePromptContext, Task>? PromptHandler { get; set; }

    /// <summary>Ob das Fake nach jedem quittierten Prompt eine kurze synthetische Agentenmeldung
    /// als beobachtetes ACP-Update erzeugt (für Verlaufs-/UI-Tests).</summary>
    public bool EmitAgentResponseUpdates { get; set; }

    /// <summary>Reiht ein synthetisches Text-Update in die beobachtete ACP-Updatefolge ein.
    /// PromptHandler können damit mehrere Fragmente bereits während eines gehaltenen Turns erzeugen.</summary>
    public void EnqueueTextUpdate(string sessionId, string kind, string text, bool isReplay = false)
    {
        using var document = JsonDocument.Parse("{\"sessionUpdate\":" + JsonSerializer.Serialize(kind) + ",\"content\":{\"type\":\"text\",\"text\":" + JsonSerializer.Serialize(text) + "}}");
        _updates.Enqueue(new OrchestratedAcpUpdateObservation(sessionId, kind, document.RootElement.Clone(), isReplay, DateTimeOffset.UtcNow));
    }

    /// <summary>Reiht ein synthetisches JSON-Update (z. B. tool_call/tool_call_update) in die
    /// beobachtete ACP-Updatefolge ein.</summary>
    public void EnqueueJsonUpdate(string sessionId, string kind, string rawJson)
    {
        using var document = JsonDocument.Parse(rawJson);
        _updates.Enqueue(new OrchestratedAcpUpdateObservation(sessionId, kind, document.RootElement.Clone(), IsReplay: false, DateTimeOffset.UtcNow));
    }

    /// <summary>Anzahl der nächsten session/new-Aufrufe, die nach Zählererhöhung gezielt
    /// fehlschlagen (z. B. simulierte verbindliche Mode-Fehler beim frischen Neuaufbau).</summary>
    public int FailNewSessionCount { get; set; }

    /// <summary>Optionaler Hook im Backend-Start nach der MCP-Zugangserzeugung und vor der
    /// Rückgabe der Session — spiegelt die produktive Reihenfolge (erst Zugang, dann Prozessstart).
    /// Der erste Parameter ist die bereits erhöhte Startnummer; damit lassen sich nicht-kooperative
    /// Start-Hänger (ignorieren das Abbruchtoken) und verspätet materialisierende Starts scripten.</summary>
    public Func<int, CancellationToken, Task>? StartAsyncHook { get; set; }

    /// <summary>Optionaler Hook vor dem eigentlichen session/new-Ergebnis. Der erste Parameter ist
    /// die bereits erhöhte Aufrufnummer; damit lassen sich gezielt erste Etablierungs-Hänge und
    /// spätere gesunde Versuche scripten.</summary>
    public Func<int, CancellationToken, Task>? StartNewSessionHook { get; set; }

    /// <summary>Optionaler Hook vor dem eigentlichen session/load-Ergebnis (Parameter wie bei
    /// <see cref="StartNewSessionHook"/>).</summary>
    public Func<int, CancellationToken, Task>? LoadSessionHook { get; set; }

    /// <summary>Steuerbarer simulierter Prozessbaum-Endenachweis des prozesslosen Fakes.
    /// Der Standard ist erfolgreich; Tests sicherheitskritischer Übergänge können den Nachweis
    /// gezielt verweigern oder nach einem späten simulierten Ende wieder zulassen.</summary>
    public bool IsAgentProcessTreeTerminatedAfterDispose { get; set; } = true;

    /// <summary>Simuliert einen positiven, aber degradierten Prozessendenachweis ohne harte
    /// OS-Prozessgruppierung. Auch bei beendetem Prozessbaum darf er irreversible Übergänge
    /// nicht freigeben.</summary>
    public bool IsAgentProcessTerminationProofDegradedAfterDispose { get; set; }

    /// <summary>Geheimnisfreier simulierter Beendigungsfehler bei verweigertem Endenachweis.</summary>
    public string? AgentProcessTerminationErrorAfterDispose { get; set; }

    /// <summary>Optionale externe Barriere der Session-Entsorgung. Tests sicherheitskritischer
    /// Teardown-Überlappungen können die Entsorgung damit gezielt offen halten und kontrolliert freigeben.</summary>
    public Task? DisposeCompletionBarrier { get; set; }

    /// <summary>Projektbezogene externe Barrieren der Session-Entsorgung: Nur die Entsorgung von
    /// Sessions der eingetragenen Projekt-ID wartet die zugehörige Aufgabe ab. Damit können Tests
    /// mit mehreren Projekten die nicht endende Entsorgung eines einzelnen Projekts simulieren,
    /// während die übrigen Projekte ehrlich kontrolliert enden.</summary>
    public ConcurrentDictionary<Guid, Task> DisposeCompletionBarriersByProjectId { get; } = new();

    /// <summary>Anzahl aufgerufener Session-Entsorgungen.</summary>
    public int DisposeCallCount => _disposeCallCount;
    private int _disposeCallCount;

    /// <summary>Anzahl protokollkorrekt gesendeter Turn-Abbrüche.</summary>
    public int CancelActiveTurnCallCount => _cancelActiveTurnCallCount;
    private int _cancelActiveTurnCallCount;

    private readonly ConcurrentQueue<OrchestratedAcpUpdateObservation> _updates = [];

    /// <inheritdoc/>
    public string PluginId { get; }

    /// <summary>Kontext eines eintreffenden Prompts für das scriptbare Verhalten.</summary>
    /// <param name="SessionId">Die ACP-SessionId.</param>
    /// <param name="Prompt">Der Prompt-Text.</param>
    /// <param name="Launch">Der zugehörige Prozesslaunch (inkl. Sessionkey und MCP-Anbindungsdaten der Produktion — im Fake ohne Token).</param>
    /// <param name="CancellationToken">Das Abbruchtoken des zustellenden Turns; ein ehrlicher Handler
    /// beendet verzögerte oder gehaltene Turns bei seiner Auslösung (Turn-Abbruch des Pluginwechsels).</param>
    internal sealed record FakePromptContext(string SessionId, string Prompt, OrchestrationAgentProcessLaunch Launch, CancellationToken CancellationToken);

    private int _startInvocationCount;

    public async Task<IOrchestrationAgentSession> StartAsync(OrchestrationAgentProcessLaunch launch, CancellationToken ct)
    {
        Launches.Add(launch);
        if (_mcpServer is not null)
        {
            AccessBySessionKey[launch.SessionKey] = await _mcpServer.StartSessionAsync(launch.ProjectId, launch.SessionKey, ct, userPromptOnly: launch.UserPromptOnly);
        }

        var invocation = Interlocked.Increment(ref _startInvocationCount);
        if (StartAsyncHook is not null)
            await StartAsyncHook(invocation, ct).ConfigureAwait(false);

        return new FakeAgentSession(this, launch);
    }

    private sealed class FakeAgentSession : IOrchestrationAgentSession, IOrchestrationAgentSessionTerminationEvidence
    {
        private readonly FakeOrchestrationAgentBackend _backend;
        private readonly OrchestrationAgentProcessLaunch _launch;
        private volatile bool _disposed;

        internal FakeAgentSession(FakeOrchestrationAgentBackend backend, OrchestrationAgentProcessLaunch launch)
        {
            _backend = backend;
            _launch = launch;
        }

        public string? SessionId { get; private set; }

        public bool IsAgentProcessTreeTerminated => _disposed && _backend.IsAgentProcessTreeTerminatedAfterDispose;

        public bool IsAgentProcessTerminationProofDegraded => _backend.IsAgentProcessTerminationProofDegradedAfterDispose;

        public string? AgentProcessTerminationError => _backend.AgentProcessTerminationErrorAfterDispose;

        public bool Disposed => _disposed;

        public async Task<string> StartNewSessionAsync(CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var invocation = ++_backend._newSessionCount;
            if (_backend.StartNewSessionHook is not null)
                await _backend.StartNewSessionHook(invocation, ct).ConfigureAwait(false);
            if (_backend.FailNewSessionCount > 0)
            {
                _backend.FailNewSessionCount--;
                throw new InvalidOperationException("Simulierter Fehler beim verbindlichen Mode-Neuaufbau.");
            }
            SessionId = "fake-acp-session-" + Guid.NewGuid().ToString("N");
            _backend._store.KnownSessionIds[SessionId] = 0;
            return SessionId;
        }

        public async Task LoadSessionAsync(string sessionId, CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var invocation = ++_backend._loadSessionCount;
            if (_backend.LoadSessionHook is not null)
                await _backend.LoadSessionHook(invocation, ct).ConfigureAwait(false);
            if (_backend.UnloadableSessionIds.ContainsKey(sessionId) || !_backend._store.KnownSessionIds.ContainsKey(sessionId))
            {
                throw new OrchestrationSessionLoadException($"Die Session '{sessionId}' ist dem gefälschten Agenten nicht bekannt.");
            }

            SessionId = sessionId;
        }

        public async Task SendPromptAndWaitTurnEndAsync(string prompt, CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (SessionId is null)
                throw new InvalidOperationException("Keine Session gestartet/geladen.");
            _backend.Prompts.Enqueue((SessionId, prompt));
            if (_backend.PromptHandler is { } handler)
            {
                await handler(new FakePromptContext(SessionId, prompt, _launch, ct));
            }

            if (_backend.EmitAgentResponseUpdates)
            {
                _backend._updates.Enqueue(new OrchestratedAcpUpdateObservation(
                    SessionId,
                    "agent_message_chunk",
                    CreateTextUpdate("agent_message_chunk", "Test-Agent hat den Prompt verarbeitet."),
                    IsReplay: false,
                    DateTimeOffset.UtcNow));
            }
        }

        public Task CancelActiveTurnAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref _backend._cancelActiveTurnCallCount);
            return Task.CompletedTask;
        }

        public IReadOnlyList<OrchestratedAcpUpdateObservation> DrainUpdates()
        {
            var drained = new List<OrchestratedAcpUpdateObservation>();
            while (_backend._updates.TryDequeue(out var update))
                drained.Add(update);
            return drained;
        }

        private static JsonElement CreateTextUpdate(string kind, string text)
        {
            using var document = JsonDocument.Parse("{\"sessionUpdate\":" + JsonSerializer.Serialize(kind) + ",\"content\":{\"type\":\"text\",\"text\":" + JsonSerializer.Serialize(text) + "}}");
            return document.RootElement.Clone();
        }

        public async ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref _backend._disposeCallCount);
            if (_backend.DisposeCompletionBarriersByProjectId.TryGetValue(_launch.ProjectId, out var projectBarrier))
                await projectBarrier.ConfigureAwait(false);
            var barrier = _backend.DisposeCompletionBarrier;
            if (barrier is not null)
                await barrier.ConfigureAwait(false);
            _disposed = true;
        }
    }
}
