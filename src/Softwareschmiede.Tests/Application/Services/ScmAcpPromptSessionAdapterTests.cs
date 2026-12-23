using System.Diagnostics;
using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Unit-Tests für den SCM-Promptadapter im ACP-Modus.</summary>
public sealed class ScmAcpPromptSessionAdapterTests
{
    /// <summary>Nach abgeschlossenem session/new ist eine unterstützte Devin-ACP-Session ohne Screen-Scraping bereit.</summary>
    [Fact]
    public void ReadyStatus_ReadyAfterSessionNew()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var adapter = CreateAdapter(session);

        adapter.ReadyStatus.Should().Be(ScmPromptReadyStatus.Ready);
        adapter.IsBusy.Should().BeFalse();
    }

    /// <summary>Prompts des SCM-Vertrags müssen als session/prompt über die ACP-Session gesendet werden.</summary>
    [Fact]
    public async Task WritePromptAsync_SendsSessionPrompt()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection, simulator: true);
        using var adapter = CreateAdapter(session, useSimulator: true);
        adapter.ConfirmReady(adapter.CliRunId).Should().BeTrue();

        await adapter.WritePromptAsync("SCM-Prompt", TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => agent.LastPrompt == "SCM-Prompt" && adapter.ReadyStatus == ScmPromptReadyStatus.Ready);
    }

    /// <summary>Während eines offenen Prompt-Turns muss der Adapter Busy melden und danach wieder bereit werden.</summary>
    [Fact]
    public async Task BusyDuringPromptTurn()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection, simulator: true);
        using var adapter = CreateAdapter(session, useSimulator: true);
        adapter.ConfirmReady(adapter.CliRunId).Should().BeTrue();

        var promptTask = adapter.WritePromptAsync("SCM-Prompt", TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => adapter.IsBusy);
        adapter.ReadyStatus.Should().Be(ScmPromptReadyStatus.Busy);
        await WaitUntilAsync(() => agent.IsPromptHeld);

        await session.CancelTurnAsync(TestContext.Current.CancellationToken);
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => adapter.ReadyStatus == ScmPromptReadyStatus.Ready);
    }

    /// <summary>Die SCM-Zustellung darf nicht erst nach dem ACP-Turn-Ende zurückkehren. Erst die
    /// späte Response beendet danach den Busy-Zustand wieder.</summary>
    [Fact]
    public async Task WritePromptAsync_HeldPromptResponse_ReturnsBeforeTurnEndAndKeepsBusy()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection, simulator: true);
        using var adapter = CreateAdapter(session, useSimulator: true);
        adapter.ConfirmReady(adapter.CliRunId).Should().BeTrue();

        await adapter.WritePromptAsync("SCM-Prompt", TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

        adapter.IsBusy.Should().BeTrue();
        adapter.ReadyStatus.Should().Be(ScmPromptReadyStatus.Busy);
        await WaitUntilAsync(() => agent.IsPromptHeld);

        await session.CancelTurnAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => adapter.ReadyStatus == ScmPromptReadyStatus.Ready);
    }

    /// <summary>Während einer unbeantworteten Permission ist der Adapter Busy, obwohl der
    /// protokollische Status WaitingForInput lautet; auch nach der Antwort bleibt er bis zum
    /// Turn-Ende busy und wird erst dann wieder bereit.</summary>
    [Fact]
    public async Task BusyDuringPendingPermissionAndRemainderOfTurn()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection, simulator: true);
        using var adapter = CreateAdapter(session, useSimulator: true);
        adapter.ConfirmReady(adapter.CliRunId).Should().BeTrue();

        var promptTask = session.SendPromptAsync("Permission-Turn", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null);
        adapter.ReadyStatus.Should().Be(ScmPromptReadyStatus.Busy);

        await session.RespondToInteractionAsync(session.PendingInteraction!.RequestId, "allow_once", TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => session.RuntimeStatus == Softwareschmiede.Infrastructure.Terminal.CliRuntimeStatus.Running);
        adapter.ReadyStatus.Should().Be(ScmPromptReadyStatus.Busy);

        await session.CancelTurnAsync(TestContext.Current.CancellationToken);
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => adapter.ReadyStatus == ScmPromptReadyStatus.Ready);
    }

    /// <summary>Ein Prompt darf nicht gesendet werden, wenn die Session nicht am bestätigten Eingabeprompt steht.</summary>
    [Fact]
    public async Task WritePromptAsync_NotReady_Refused()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection, simulator: true);
        using var adapter = CreateAdapter(session, useSimulator: true);
        adapter.ConfirmReady(adapter.CliRunId).Should().BeTrue();
        var holdingPrompt = session.SendPromptAsync("Turn blockiert", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.RuntimeStatus == Softwareschmiede.Infrastructure.Terminal.CliRuntimeStatus.Running && agent.IsPromptHeld);

        var act = async () => await adapter.WritePromptAsync("SCM-Prompt", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*nicht mehr am bestätigten Eingabeprompt*");
        agent.LastPrompt.Should().Be("Turn blockiert");
        await session.CancelTurnAsync(TestContext.Current.CancellationToken);
        await holdingPrompt.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
    }

    /// <summary>Die Exchange-Zugriffsprüfung muss im ACP-Modus die Dateitool-Kanalprobe als session/prompt senden.</summary>
    [Fact]
    public async Task CheckExchangeAccessAsync_UsesProbeViaPrompt()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        var workdir = Path.Combine(Path.GetTempPath(), "scm-acp-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workdir);
        InitializeGitRepository(workdir);
        try
        {
            using var adapter = CreateAdapter(session, workdir: workdir);
            adapter.ConfirmReady(adapter.CliRunId).Should().BeTrue();
            var exchangePath = Path.Combine(workdir, ScmEventExchangeProtocol.DirectoryName);

            var access = await adapter.CheckExchangeAccessAsync(exchangePath, TestContext.Current.CancellationToken, "ACP-Probe-Test");

            access.Status.Should().Be(ScmExchangeAccessStatus.Unknown);
            access.Reason.Should().Contain("Dateitool-Zugriff");
            // Die Übergabequittierung des Probe-Prompts (Handover) ist clientseitig: Sie bestätigt
            // den vollständigen Transport-Schreibvorgang, aber noch nicht die Verarbeitung des
            // Frames durch den Agenten — die läuft in dessen eigener Leseschleife asynchron nach.
            // Wie in den übrigen Adaptertests wird daher deterministisch auf die Verarbeitung gewartet.
            await WaitUntilAsync(() => !string.IsNullOrWhiteSpace(agent.LastPrompt));
            agent.LastPrompt.Should().Contain("challengePath");
            agent.LastPrompt.Should().Contain("proofPath");
            agent.LastPrompt.Should().Contain("ACP-Probe-Test");
        }
        finally
        {
            try { Directory.Delete(workdir, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>Mehrzeilige Prompts sind im JSON-basierten ACP-Transport zulässig.</summary>
    [Fact]
    public async Task WritePromptAsync_MultilinePrompt_IsAccepted()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection, simulator: true);
        using var adapter = CreateAdapter(session, useSimulator: true);
        adapter.ConfirmReady(adapter.CliRunId).Should().BeTrue();

        await adapter.WritePromptAsync("Zeile 1\nZeile 2", TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => agent.LastPrompt == "Zeile 1\nZeile 2");
    }

    /// <summary>Die CLI-Erkennung nutzt im ACP-Modus agentInfo statt Terminal-Bannern und akzeptiert die unterstützte Devin-v3000-Achse.</summary>
    [Fact]
    public void CliRecognition_FromAgentInfo_DevinRange()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);
        using var adapter = CreateAdapter(session);

        adapter.CliRecognition.State.Should().Be(ScmCliRecognitionState.Supported);
        adapter.CliRecognition.Version.Should().Be(new Version(3000, 11, 0));
    }

    /// <summary>Die reale Devin-ACP-Implementierung meldet sich derzeit als 'affogato'; diese
    /// protokollseitige Identität muss ebenfalls als unterstützte Devin-v3000-Achse gelten, damit
    /// die Sitzung nach Turn-Ende tatsächlich Ready wird und ihren Ausführungsplatz freigibt.</summary>
    [Fact]
    public void CliRecognition_FromRealDevinAcpAgentInfo_AffogatoRange()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection, agentName: "affogato", agentVersion: "3000.17.16");
        using var adapter = CreateAdapter(session);

        adapter.CliRecognition.State.Should().Be(ScmCliRecognitionState.Supported);
        adapter.CliRecognition.Version.Should().Be(new Version(3000, 17, 16));
        adapter.ReadyStatus.Should().Be(ScmPromptReadyStatus.Ready);
    }

    /// <summary>Endet ein Turn trotz noch unbeantworteter Berechtigungsanfrage, ist diese Anfrage
    /// protokollisch veraltet: Sie wird als cancelled abgeschlossen und darf die wieder bereite
    /// Sitzung nicht dauerhaft als Busy blockieren.</summary>
    [Fact]
    public async Task PromptEnd_UnansweredPermission_IsCancelledAndDoesNotKeepSessionBusy()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.RequestPermission = true;
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection, simulator: true);
        using var adapter = CreateAdapter(session, useSimulator: true);
        adapter.ConfirmReady(adapter.CliRunId).Should().BeTrue();

        var promptTask = session.SendPromptAsync("Permission-Turn", TestContext.Current.CancellationToken).TurnCompletion;
        await WaitUntilAsync(() => session.PendingInteraction is not null);
        adapter.ReadyStatus.Should().Be(ScmPromptReadyStatus.Busy);

        agent.CompletePrompt();
        await promptTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => adapter.ReadyStatus == ScmPromptReadyStatus.Ready && session.PendingInteraction is null);
        session.PendingInteractions.Should().BeEmpty();
        await WaitUntilAsync(() => agent.PermissionOutcomeJson?.Contains("cancelled", StringComparison.Ordinal) == true);
    }

    private static AcpSession CreateSession(AcpJsonRpcConnection connection, bool simulator = false, string? agentName = null, string? agentVersion = null)
    {
        var session = new AcpSession(new Process(), connection, "fake-acp-session", agentName ?? (simulator ? "SCM_SIMULATOR_PROTOCOL_V1" : "Devin CLI"), agentVersion ?? (simulator ? null : "3000.11.0"), 1);
        // Diese Adaptertests prüfen den manuellen/zustandsbasierten Permission-Pfad. Der neutrale
        // Subscriber markiert die Session deshalb als beaufsichtigt, damit die neue Auto-Antwort
        // unbeaufsichtigter Sessions die etablierten Zwischenzustände nicht bereits vorab abschließt.
        session.InteractionRequested += _ => { };
        return session;
    }

    private static ScmAcpPromptSessionAdapter CreateAdapter(IAcpSession session, bool useSimulator = false, string? workdir = null)
        => new(Guid.NewGuid(), Guid.NewGuid(), useSimulator ? "Softwareschmiede.KiSimulator" : "Softwareschmiede.Devin", new AcpSessionSpec
        {
            FileName = "devin",
            Arguments = "acp",
            WorkingDirectory = workdir ?? Path.GetFullPath(AppContext.BaseDirectory),
            PluginName = useSimulator ? "KI-Simulator" : "Devin CLI",
            EnvironmentVariables = CreateEnvironmentVariables(useSimulator),
            RequestedSessionModeId = useSimulator ? null : "accept-edits",
        }, session, [], () => true);

    private static IReadOnlyDictionary<string, string?> CreateEnvironmentVariables(bool useSimulator)
        => useSimulator
            ? new Dictionary<string, string?> { ["SOFTWARESCHMIEDE_SCM_SIMULATOR"] = "1" }
            : new Dictionary<string, string?>();

    private static void InitializeGitRepository(string workdir)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "git",
            Arguments = "init",
            WorkingDirectory = workdir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException("git konnte für den Test nicht gestartet werden.");
        process.WaitForExit(5000).Should().BeTrue("git init muss im Testzeitbudget enden");
        process.ExitCode.Should().Be(0);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        condition().Should().BeTrue("der erwartete Adapterzustand muss innerhalb des Zeitlimits erreicht werden");
    }
}
