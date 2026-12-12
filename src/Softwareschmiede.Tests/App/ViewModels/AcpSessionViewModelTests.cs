using System.Diagnostics;
using FluentAssertions;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Infrastructure;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Terminal;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.App.ViewModels;

/// <summary>Unit-Tests für das Präsentationsmodell der strukturierten ACP-Ansicht.</summary>
public sealed class AcpSessionViewModelTests
{
    /// <summary>Live-session/update-Ereignisse werden als strukturierte Einträge sichtbar; Tool-Updates aktualisieren denselben Eintrag.</summary>
    [Fact]
    public async Task SessionUpdate_PopulatesEntries()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        await session.SendPromptAsync("Zeige Einträge", TestContext.Current.CancellationToken);

        viewModel.Entries.Should().Contain(e => e.Kind == AcpSessionEntryKind.AgentMessage && e.Text == "Fake-Antwort");
        viewModel.Entries.Should().Contain(e => e.Kind == AcpSessionEntryKind.Plan && e.Text.Contains("Fake-Plan"));
        var toolEntries = viewModel.Entries.Where(e => e.Kind == AcpSessionEntryKind.ToolCall && e.ToolCallId == "tool-1").ToArray();
        toolEntries.Should().ContainSingle("tool_call_update muss den vorhandenen Tool-Eintrag aktualisieren statt ihn zu duplizieren");
        toolEntries[0].Status.Should().Be("completed");
    }

    /// <summary>Gestreamte Chunks derselben Nachricht werden als eine wachsende, lesbare Karte
    /// zusammengeführt; ein Wechsel der Sprecher-/Ereignisart beginnt korrekt einen neuen Eintrag.</summary>
    [Fact]
    public async Task SessionUpdate_MergesConsecutiveMessageChunks()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.ScriptedPromptUpdates =
        [
            new { sessionUpdate = "agent_message_chunk", content = new { type = "text", text = "Hallo" } },
            new { sessionUpdate = "agent_message_chunk", content = new { type = "text", text = " zusammen" } },
            new { sessionUpdate = "agent_thought_chunk", content = new { type = "text", text = "Ich prüfe" } },
            new { sessionUpdate = "agent_message_chunk", content = new { type = "text", text = "Neue Antwort" } },
        ];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        await session.SendPromptAsync("Chunks", TestContext.Current.CancellationToken);

        var agentEntries = viewModel.Entries.Where(e => e.Kind == AcpSessionEntryKind.AgentMessage).ToArray();
        agentEntries.Should().HaveCount(2);
        agentEntries[0].Text.Should().Be("Hallo zusammen");
        agentEntries[1].Text.Should().Be("Neue Antwort");
        viewModel.Entries.Should().Contain(e => e.Kind == AcpSessionEntryKind.Thought && e.Text == "Ich prüfe");
    }

    /// <summary>Überlappende Berechtigungsanfragen werden als Warteschlange nacheinander angezeigt;
    /// die zweite Anfrage geht beim Beantworten der ersten nicht verloren.</summary>
    [Fact]
    public async Task PendingInteraction_OverlappingRequests_AreQueued()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        agent.PermissionRequestCount = 2;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        _ = session.SendPromptAsync("Zwei Berechtigungen", TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => session.PendingInteractions.Count == 2 && viewModel.PendingInteraction is not null);
        var firstShown = viewModel.PendingInteraction!;

        await ((AsyncRelayCommand<string>)viewModel.RespondToInteractionCommand).ExecuteAsync("allow_once");

        await WaitUntilAsync(() => viewModel.PendingInteraction is not null && viewModel.PendingInteraction.RequestId != firstShown.RequestId);
        viewModel.PendingInteraction!.Title.Should().NotBe(firstShown.Title);
        await ((AsyncRelayCommand<string>)viewModel.RespondToInteractionCommand).ExecuteAsync("reject_once");
        await WaitUntilAsync(() => viewModel.PendingInteraction is null);
        session.PendingInteractions.Should().BeEmpty();
    }

    /// <summary>Eine ausstehende Berechtigung wird als Kartenmodell sichtbar und über den Options-Command beantwortet.</summary>
    [Fact]
    public async Task PendingInteraction_RenderedThenAnswered()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        var promptTask = session.SendPromptAsync("Bitte berechtigen", TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => viewModel.PendingInteraction is not null);
        viewModel.HasPendingInteraction.Should().BeTrue();

        await ((AsyncRelayCommand<string>)viewModel.RespondToInteractionCommand).ExecuteAsync("allow_once");
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        viewModel.PendingInteraction.Should().BeNull();
        viewModel.HasPendingInteraction.Should().BeFalse();
    }

    /// <summary>Bei einer UI-Neuanbindung muss das Eventlog vollständig hydratisiert werden, ohne bei Live-Ereignissen Duplikate zu erzeugen.</summary>
    [Fact]
    public async Task Reattach_HydratesFromEventLog()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        await session.SendPromptAsync("Verlauf", TestContext.Current.CancellationToken);
        var expectedCount = session.EventLog.Count(e => e.Kind != AcpSessionEventKind.ToolCall || e.Status == "completed");

        using var reattached = new AcpSessionViewModel(session, action => action());
        reattached.Entries.Should().Contain(e => e.Text == "Fake-Antwort");
        reattached.Entries.Should().Contain(e => e.Kind == AcpSessionEntryKind.Plan);
        reattached.Entries.Count.Should().Be(expectedCount);
    }

    /// <summary>Dispose meldet das ViewModel vollständig von der langlebigen Session ab; spätere
    /// Protokollereignisse dürfen die verworfene Ansicht nicht weiter am Leben halten oder aktualisieren.</summary>
    [Fact]
    public async Task Dispose_UnsubscribesFromSessionEvents()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        var viewModel = new AcpSessionViewModel(session, action => action());
        await session.SendPromptAsync("Vor Dispose", TestContext.Current.CancellationToken);
        var countBeforeDispose = viewModel.Entries.Count;

        viewModel.Dispose();
        await session.SendPromptAsync("Nach Dispose", TestContext.Current.CancellationToken);

        viewModel.Entries.Count.Should().Be(countBeforeDispose);
    }

    /// <summary>Die Eingabezeile sendet ihren Text als session/prompt und wird danach geleert.</summary>
    [Fact]
    public async Task SendPrompt_EnqueuesSessionPrompt()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var viewModel = new AcpSessionViewModel(session, action => action());
        viewModel.PromptInput = "Manueller Prompt";

        await ((AsyncRelayCommand)viewModel.SendPromptCommand).ExecuteAsync();

        agent.LastPrompt.Should().Be("Manueller Prompt");
        viewModel.PromptInput.Should().BeEmpty();
    }

    /// <summary>Der Laufzeitstatus der Session steuert die Arbeitsanzeige: Nur ein aktiver
    /// Agenten-Turn gilt als arbeitend; Eingabewarten und Turn-Ende blenden die Anzeige wieder aus.</summary>
    [Fact]
    public void RuntimeStatus_Running_TogglesAgentWorking()
    {
        using var session = new ReplayableFakeAcpSession([]);
        using var viewModel = new AcpSessionViewModel(session, action => action());
        viewModel.IsAgentWorking.Should().BeFalse();

        session.SetRuntimeStatus(CliRuntimeStatus.Running);
        viewModel.IsAgentWorking.Should().BeTrue();

        session.SetRuntimeStatus(CliRuntimeStatus.WaitingForInput);
        viewModel.IsAgentWorking.Should().BeFalse();
    }

    /// <summary>Das Hydratisierungs-Überlappungsfenster (erst abonnieren, dann EventLog-Snapshot lesen) kann
    /// dieselben Ereignisse doppelt zuspielen. Bereits in eine wachsende Karte eingeschmolzene Chunk-Sequenzen
    /// müssen trotzdem als Duplikat erkannt werden — sonst erscheinen sie als separate Doppelkarten.</summary>
    [Fact]
    public void Reattach_MergedChunks_ReplayedLive_AreDeduplicated()
    {
        var hydratedEvents = new[]
        {
            new AcpSessionEvent { Sequence = 1, Kind = AcpSessionEventKind.AgentMessage, Text = "Hallo" },
            new AcpSessionEvent { Sequence = 2, Kind = AcpSessionEventKind.AgentMessage, Text = " zusammen" },
        };
        using var session = new ReplayableFakeAcpSession(hydratedEvents);
        using var viewModel = new AcpSessionViewModel(session, action => action());

        viewModel.Entries.Where(e => e.Kind == AcpSessionEntryKind.AgentMessage).Should().ContainSingle()
            .Which.Text.Should().Be("Hallo zusammen", "die Hydratisierung muss die Folgechunks weiterhin mergen");

        // Überlappungsfenster: Dieselben beiden Ereignisse treffen nun zusätzlich live ein.
        session.FireUpdate(hydratedEvents[0]);
        session.FireUpdate(hydratedEvents[1]);

        var agentEntries = viewModel.Entries.Where(e => e.Kind == AcpSessionEntryKind.AgentMessage).ToArray();
        agentEntries.Should().ContainSingle("eingeschmolzene Zwischensequenzen dürfen keine Doppelkarten erzeugen");
        agentEntries[0].Text.Should().Be("Hallo zusammen");
    }

    private static AcpSession CreateSession(AcpJsonRpcConnection connection)
        => new(new Process(), connection, "fake-acp-session", "Devin CLI", "3000.11.0", 1);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        condition().Should().BeTrue("der erwartete ViewModel-Zustand muss innerhalb des Zeitlimits erreicht werden");
    }

    /// <summary>Minimale IAcpSession-Implementierung mit frei skriptierbarem Eventlog und manuell
    /// auslösbaren Live-Updates — für Hydratisierungs-/Deduplizierungstests ohne JSON-RPC-Stack.</summary>
    private sealed class ReplayableFakeAcpSession : IAcpSession
    {
        private readonly IReadOnlyList<AcpSessionEvent> _eventLog;

        public ReplayableFakeAcpSession(IReadOnlyList<AcpSessionEvent> eventLog) => _eventLog = eventLog;

        public Process Process { get; } = new();
        public string SessionId => "replay-fake-session";
        public string? AgentName => "Devin CLI";
        public string? AgentVersion => "3000.11.0";
        public int ProtocolVersion => 1;
        public CliRuntimeStatus RuntimeStatus { get; private set; } = CliRuntimeStatus.WaitingForInput;
        public int? ExitCode => null;
        public TerminalSessionFailedEventArgs? Failure => null;
        public IReadOnlyList<AcpSessionEvent> EventLog => _eventLog;
        public IReadOnlyList<AcpPendingInteraction> PendingInteractions => Array.Empty<AcpPendingInteraction>();
        public AcpPendingInteraction? PendingInteraction => null;

        public event EventHandler<TerminalSessionExitedEventArgs>? Exited;
        public event EventHandler<TerminalSessionFailedEventArgs>? Failed;
        public event EventHandler<CliRuntimeStatusChangedEventArgs>? RuntimeStatusChanged;
        public event Action<AcpSessionEvent>? SessionUpdate;
        public event Action<AcpPendingInteraction>? InteractionRequested;

        public void FireUpdate(AcpSessionEvent sessionEvent) => SessionUpdate?.Invoke(sessionEvent);

        public void SetRuntimeStatus(CliRuntimeStatus status)
        {
            RuntimeStatus = status;
            RuntimeStatusChanged?.Invoke(this, new CliRuntimeStatusChangedEventArgs(status));
        }

        public Task WritePromptAsync(string prompt, CancellationToken ct) => Task.CompletedTask;
        public Task SendPromptAsync(string prompt, CancellationToken ct = default) => Task.CompletedTask;
        public Task CancelTurnAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RespondToInteractionAsync(string requestId, string optionId, CancellationToken ct = default) => Task.CompletedTask;

        public void Dispose()
        {
            _ = Exited;
            _ = Failed;
            _ = RuntimeStatusChanged;
            _ = InteractionRequested;
            Process.Dispose();
        }
    }
}
