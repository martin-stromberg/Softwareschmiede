using System.Diagnostics;
using FluentAssertions;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Infrastructure.Acp;

/// <summary>Tests der ACP-Session für nicht-konversationelle session/update-Varianten und Extension-Notifications.</summary>
public sealed class AcpSessionTests_SessionUpdateVariants
{
    /// <summary>Standardisierte Metadaten-Updates dürfen nicht als unbekannte Sitzungsaktualisierung im Chatverlauf erscheinen.</summary>
    [Theory]
    [InlineData("available_commands_update")]
    [InlineData("config_option_update")]
    [InlineData("session_info_update")]
    [InlineData("usage_update")]
    public async Task MetadataUpdate_KnownVariant_DoesNotCreateUnknownUpdateNotice(string sessionUpdate)
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.ScriptedPromptUpdates = [CreateMetadataUpdate(sessionUpdate)];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Metadaten testen", TestContext.Current.CancellationToken).TurnCompletion;

        session.EventLog.Should().NotContain(e => e.Kind == AcpSessionEventKind.Error);
        session.EventLog.Should().NotContain(e => e.Text != null && e.Text.Contains("nicht kennt", StringComparison.Ordinal));
    }

    /// <summary>Extension-Notifications mit Unterstrich-Präfix sind gemäß ACP-Spezifikation still zu ignorieren.</summary>
    [Fact]
    public async Task CustomNotification_UnderscoreMethod_IsIgnored()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await agent.SendNotificationAsync("_cognition.ai/output", new { channel = "test", message = "intern", level = "info" }, TestContext.Current.CancellationToken);
        await session.SendPromptAsync("Extensions testen", TestContext.Current.CancellationToken).TurnCompletion;

        session.EventLog.Should().NotContain(e => e.Kind == AcpSessionEventKind.Error);
        session.EventLog.Should().NotContain(e => e.Text != null && e.Text.Contains("Benachrichtigung", StringComparison.Ordinal));
    }

    /// <summary>Eine erkannte, aber malformed usage_update-Nutzlast muss weiterhin als Protokollfehler sichtbar werden.</summary>
    [Fact]
    public async Task UsageUpdate_MissingRequiredCounters_CreatesProtocolError()
    {
        using var agent = FakeAcpAgent.CreateConnected(out var input, out var output);
        agent.ScriptedPromptUpdates =
        [
            new { sessionUpdate = "usage_update", size = 200000 },
        ];
        using var connection = new AcpJsonRpcConnection(input, output, leaveOpen: true);
        using var session = CreateSession(connection);

        await session.SendPromptAsync("Kaputte Nutzungsdaten testen", TestContext.Current.CancellationToken).TurnCompletion;

        session.EventLog.Should().Contain(e => e.Kind == AcpSessionEventKind.Error && e.Text != null && e.Text.Contains("usage_update", StringComparison.Ordinal));
    }

    private static object CreateMetadataUpdate(string sessionUpdate) => sessionUpdate switch
    {
        "available_commands_update" => new
        {
            sessionUpdate,
            availableCommands = new object[] { new { name = "login", description = "Authenticate" } },
        },
        "config_option_update" => new
        {
            sessionUpdate,
            configOptions = new object[]
            {
                new
                {
                    id = "mode",
                    name = "Session Mode",
                    type = "select",
                    currentValue = "accept-edits",
                    options = new object[] { new { value = "accept-edits", name = "Code" } },
                },
            },
        },
        "session_info_update" => new { sessionUpdate, title = "Reproduktion" },
        "usage_update" => new { sessionUpdate, used = 1200, size = 200000 },
        _ => throw new ArgumentOutOfRangeException(nameof(sessionUpdate)),
    };

    private static AcpSession CreateSession(AcpJsonRpcConnection connection)
        => new(new Process(), connection, "fake-acp-session", "Devin CLI", "3000.17.16", 1);
}
