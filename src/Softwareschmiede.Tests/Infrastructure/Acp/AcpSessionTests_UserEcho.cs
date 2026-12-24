using System.Diagnostics;
using FluentAssertions;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Infrastructure.Acp;

/// <summary>Tests des clientseitigen Prompt-Echos: Der eigene Prompt wird lokal ins Ereignisprotokoll
/// geschrieben, weil reale Agenten (u. a. die Devin CLI) die optionale user_message_chunk-Spiegelung
/// nicht senden. Ein dann doch eintreffendes Agenten-Echo desselben Prompts wird verschluckt.</summary>
public sealed class AcpSessionTests_UserEcho
{
    /// <summary>Der gesendete Prompt erscheint unmittelbar als UserMessage im Ereignisprotokoll,
    /// auch wenn der Agent keinerlei user_message_chunk sendet.</summary>
    [Fact]
    public async Task SendPrompt_WithoutAgentEcho_AppendsLocalUserMessage()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Implementiere den Test", TestContext.Current.CancellationToken).TurnCompletion;

        session.EventLog.Should().ContainSingle(
            e => e.Kind == AcpSessionEventKind.UserMessage && e.Text == "Implementiere den Test",
            "der eigene Prompt muss auch ohne Agenten-Echo genau einmal im Verlauf stehen");
    }

    /// <summary>Eine exakte Agenten-Spiegelung des Prompts wird verschluckt, damit der Verlauf
    /// den Prompt nicht doppelt zeigt.</summary>
    [Fact]
    public async Task SendPrompt_AgentEchoesSameText_EchoIsSwallowed()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.ScriptedPromptUpdates =
        [
            new { sessionUpdate = "user_message_chunk", content = new { type = "text", text = "Implementiere den Test" } },
            new { sessionUpdate = "agent_message_chunk", content = new { type = "text", text = "Fake-Antwort" } },
        ];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Implementiere den Test", TestContext.Current.CancellationToken).TurnCompletion;

        session.EventLog.Should().ContainSingle(
            e => e.Kind == AcpSessionEventKind.UserMessage && e.Text == "Implementiere den Test",
            "das Agenten-Echo darf kein zweites UserMessage-Ereignis erzeugen");
    }

    /// <summary>Aufgeteilte Echo-Chunks werden als Präfix-Folge desselben Prompts erkannt und verschluckt.</summary>
    [Fact]
    public async Task SendPrompt_AgentEchoesInChunks_AllChunksSwallowed()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.ScriptedPromptUpdates =
        [
            new { sessionUpdate = "user_message_chunk", content = new { type = "text", text = "Implementiere " } },
            new { sessionUpdate = "user_message_chunk", content = new { type = "text", text = "den Test" } },
        ];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Implementiere den Test", TestContext.Current.CancellationToken).TurnCompletion;

        session.EventLog.Should().ContainSingle(e => e.Kind == AcpSessionEventKind.UserMessage);
    }

    /// <summary>Ein vom Prompt abweichender user_message_chunk ist echtes Protokollgeschehen
    /// (z. B. eine agentenseitige Klarstellung) und muss sichtbar bleiben.</summary>
    [Fact]
    public async Task SendPrompt_AgentUserMessageDeviates_IsRendered()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.ScriptedPromptUpdates =
        [
            new { sessionUpdate = "user_message_chunk", content = new { type = "text", text = "Ganz andere Nutzernachricht" } },
        ];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Implementiere den Test", TestContext.Current.CancellationToken).TurnCompletion;

        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.UserMessage && e.Text == "Implementiere den Test");
        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.UserMessage && e.Text == "Ganz andere Nutzernachricht");
    }

    private static AcpSession CreateSession(AcpJsonRpcConnection connection)
        => new(new Process(), connection, "fake-acp-session", "Devin CLI", "3000.11.0", 1);
}
