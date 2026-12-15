using System.Diagnostics;
using FluentAssertions;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Terminal;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Infrastructure.Acp;

/// <summary>Regressionstests für die technische Submit-Semantik von <see cref="AcpSession.WritePromptAsync"/>.</summary>
public sealed class AcpSessionTests_WritePromptAsync
{
    /// <summary>Ein offener Agenten-Turn darf den technischen Schreibaufruf nicht blockieren.</summary>
    [Fact]
    public async Task WritePromptAsync_HeldPromptResponse_ReturnsBeforeTurnEnd()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.WritePromptAsync("Langer SCM-Prompt", TestContext.Current.CancellationToken).Handover
            .WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => agent.LastPrompt == "Langer SCM-Prompt");
        session.RuntimeStatus.Should().Be(CliRuntimeStatus.Running);
    }

    /// <summary>Die späte session/prompt-Response muss den offenen Turn auch ohne wartenden Aufrufer abschließen.</summary>
    [Fact]
    public async Task WritePromptAsync_LatePromptResponse_CompletesTurnInBackground()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.HoldPromptOpen = true;
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.WritePromptAsync("Langer SCM-Prompt", TestContext.Current.CancellationToken).Handover
            .WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => agent.LastPrompt == "Langer SCM-Prompt" && agent.IsPromptHeld && session.RuntimeStatus == CliRuntimeStatus.Running);

        agent.CompletePrompt();

        await WaitUntilAsync(() => session.RuntimeStatus == CliRuntimeStatus.WaitingForInput
            && session.EventLog.Any(e => e.Kind == AcpSessionEventKind.Notice && e.Text == "Der Antwortschritt ist abgeschlossen."));
    }

    /// <summary>Eine späte JSON-RPC-Fehlerresponse darf weder unbeobachtet bleiben noch die Session dauerhaft Running lassen.</summary>
    [Fact]
    public async Task WritePromptAsync_LateJsonRpcError_IsRecordedAndResetsTurn()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.PromptErrorMessage = "Prompt wurde abgelehnt";
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.WritePromptAsync("Fehlerhafter Prompt", TestContext.Current.CancellationToken).Handover
            .WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

        await WaitUntilAsync(() => session.RuntimeStatus == CliRuntimeStatus.WaitingForInput
            && session.EventLog.Any(e => e.Kind == AcpSessionEventKind.Error && e.Text != null && e.Text.Contains("Prompt wurde abgelehnt", StringComparison.Ordinal)));
    }

    private static AcpSession CreateSession(AcpJsonRpcConnection connection)
        => new(new Process(), connection, "fake-acp-session", "Devin CLI", "3000.11.0", 1);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        condition().Should().BeTrue("die erwartete ACP-Zustandsänderung muss innerhalb des Zeitlimits erfolgen");
    }
}
