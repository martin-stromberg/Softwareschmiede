using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Integrationsnachweise der durable konsolidierten Transkriptquelle aus Schritt 13:
/// Zusammenführung von Streaming-Fragmenten, Fortschreibung derselben Zeile bereits während des
/// Turns, Werkzeugkorrelation und kuratierte Ereigniskarten über dem echten SQLite-Harness.</summary>
public sealed class ProjectOrchestrationTranscriptConsolidationTests
{
    /// <summary>Mehrere ACP-Textfragmente desselben ununterbrochenen Agentenbeitrags werden nicht
    /// als Rohchunk-Zeilen persistiert. Die erste konsolidierte Karte ist bereits während des noch
    /// laufenden Turns durable sichtbar und wird nach Turn-Ende an derselben Id fortgeschrieben;
    /// Start und Update eines Werkzeugs laufen über dieselbe fachliche CorrelationId in einer Zeile.</summary>
    [Fact]
    public async Task Turn_ShouldPersistConsolidatedAgentAndToolRows_WhileTurnIsStillRunning()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        var firstUpdatesEnqueued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var continueTurn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Backend.PromptHandler = async context =>
        {
            if (!context.Prompt.Contains("ev-konsolidierung", StringComparison.Ordinal))
                return;

            harness.Backend.EnqueueTextUpdate(context.SessionId, "agent_message_chunk", "Die ");
            harness.Backend.EnqueueTextUpdate(context.SessionId, "agent_message_chunk", "Antwort ");
            harness.Backend.EnqueueTextUpdate(context.SessionId, "agent_message_chunk", "EDE_DEVIN_OR");
            harness.Backend.EnqueueTextUpdate(context.SessionId, "agent_message_chunk", "CHESTRATOR_PROFILE");
            firstUpdatesEnqueued.TrySetResult();
            await continueTurn.Task.WaitAsync(TimeSpan.FromSeconds(15), context.CancellationToken).ConfigureAwait(false);
            harness.Backend.EnqueueTextUpdate(context.SessionId, "agent_message_chunk", " endet.");
            harness.Backend.EnqueueTextUpdate(context.SessionId, "agent_thought_chunk", "Ich ");
            harness.Backend.EnqueueTextUpdate(context.SessionId, "agent_thought_chunk", "prüfe zuerst.");
            harness.Backend.EnqueueJsonUpdate(context.SessionId, "tool_call", "{\"title\":\"Datei lesen\",\"toolCallId\":\"tool-42\",\"status\":\"in_progress\"}");
            harness.Backend.EnqueueJsonUpdate(context.SessionId, "tool_call_update", "{\"title\":\"Datei lesen\",\"toolCallId\":\"tool-42\",\"status\":\"completed\"}");
        };

        await harness.IngestEventAsync("ev-konsolidierung");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await firstUpdatesEnqueued.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);

        ProjectOrchestrationTranscriptEntry? inTurnAgentRow = null;
        await OrchestrationSessionHarness.WaitForAsync(
            async () =>
            {
                inTurnAgentRow = (await GetTranscriptEntriesAsync(harness)).SingleOrDefault(x => x.EntryType == "agent");
                return inTurnAgentRow is not null
                    && (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 0;
            },
            "durable Teilkarte während des noch laufenden Turns");
        inTurnAgentRow.Should().NotBeNull();
        inTurnAgentRow!.Text.Should().Be("Die Antwort EDE_DEVIN_ORCHESTRATOR_PROFILE");
        inTurnAgentRow.TurnId.Should().NotBeNullOrWhiteSpace();
        inTurnAgentRow.Sequence.Should().BeGreaterThan(0);
        inTurnAgentRow.GroupId.Should().NotBeNullOrWhiteSpace();
        var inTurnRowId = inTurnAgentRow.Id;
        var turnId = inTurnAgentRow.TurnId;

        continueTurn.TrySetResult();
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "Abschluss des konsolidierten Ereignis-Turns");
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await GetTranscriptEntriesAsync(harness)).Single(x => x.EntryType == "agent").Text.EndsWith(" endet.", StringComparison.Ordinal),
            "finale Fortschreibung derselben Agentenzeile");

        var entries = await GetTranscriptEntriesAsync(harness);
        var agentRows = entries.Where(x => x.EntryType == "agent").ToArray();
        agentRows.Should().HaveCount(1, "Transportfragmente erzeugen genau eine durable Sprechkarte");
        agentRows[0].Id.Should().Be(inTurnRowId, "die in-turn sichtbare Zeile wird fortgeschrieben statt ersetzt oder dupliziert");
        agentRows[0].Text.Should().Be("Die Antwort EDE_DEVIN_ORCHESTRATOR_PROFILE endet.");
        agentRows[0].TurnId.Should().Be(turnId);
        entries.Should().NotContain(x => x.EntryType == "agent" && (x.Text == "EDE_DEVIN_OR" || x.Text == "CHESTRATOR_PROFILE"),
            "kein einzelnes Tokenfragment darf als eigenständige Verlaufszeile zurückbleiben");
        var thoughtRows = entries.Where(x => x.EntryType == "thought").ToArray();
        thoughtRows.Should().HaveCount(1, "auch Gedankenchunks werden je zusammenhängendem Lauf konsolidiert");
        thoughtRows[0].Text.Should().Be("Ich prüfe zuerst.");
        thoughtRows[0].TurnId.Should().Be(turnId);

        var toolRows = entries.Where(x => x.EntryType == "tool").ToArray();
        toolRows.Should().HaveCount(1, "Werkzeugstart und -fortschreibung konsolidieren über dieselbe CorrelationId");
        toolRows[0].CorrelationId.Should().Be("tool-42");
        toolRows[0].TurnId.Should().Be(turnId);
        toolRows[0].GroupId.Should().NotBeNullOrWhiteSpace();
        toolRows[0].Text.Should().Contain("Datei lesen").And.Contain("abgeschlossen");

        var eventRow = entries.Single(x => x.EntryType == "event");
        eventRow.TurnId.Should().Be(turnId, "Eingabe und Antwort desselben Zustellrahmens tragen dieselbe TurnId");
        eventRow.Sequence.Should().BeGreaterThan(0);
        eventRow.CorrelationId.Should().Be("ev-konsolidierung");
        eventRow.BatchId.Should().NotBeNull();
        eventRow.Text.Should().Contain("Issue erstellt");
        eventRow.Text.Should().NotContain("BEGIN_UNTRUSTED_EVENT_DATA_");
        eventRow.Text.Should().NotContain("eventKey", "die kuratierte Ereigniskarte zeigt keine rohe Normalpayload");
        entries.Should().NotContain(x => x.EntryType == "event-batch",
            "neue Zustellungen persistieren keine technische Batch-Promptzeile mehr");
        entries.Where(x => x.Sequence.HasValue).Select(x => x.Sequence!.Value).Should().OnlyHaveUniqueItems(
            "die projektbezogene Sequence ist die durable Ordnungs- und Einmaligkeitsmarke der konsolidierten Quelle");
        eventRow.Sequence!.Value.Should().BeLessThan(agentRows[0].Sequence!.Value,
            "die kuratierte Eingabe desselben Turns liegt vor der ersten Antwortkarte in der durable Sequenz");
    }

    /// <summary>Nach einem simulierten Anwendungsneustart werden replayte historische ACP-Updates
    /// nicht erneut in den durable Verlauf übernommen. Die bereits konsolidierte Zeile bleibt
    /// deshalb genau einmal erhalten, während die Session selbst regulär über session/load
    /// wiederhergestellt wird.</summary>
    [Fact]
    public async Task Restart_ShouldNotDuplicateConsolidatedRows_FromReplayedUpdates()
    {
        await using var harness = new OrchestrationSessionHarness();
        await harness.EnableSmartOrchestrationAsync();
        harness.Backend.PromptHandler = context =>
        {
            if (context.Prompt.Contains("ev-replay-quelle", StringComparison.Ordinal))
            {
                harness.Backend.EnqueueTextUpdate(context.SessionId, "agent_message_chunk", "Replay-");
                harness.Backend.EnqueueTextUpdate(context.SessionId, "agent_message_chunk", "Nachricht");
            }
            return Task.CompletedTask;
        };
        await harness.IngestEventAsync("ev-replay-quelle");
        await harness.Manager.NotifyEventIngestedAsync(harness.ProjectId, TestContext.Current.CancellationToken);
        await OrchestrationSessionHarness.WaitForAsync(
            async () => (await harness.GetProcessingStateAsync()).GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1,
            "ursprüngliche konsolidierte Zustellung");
        var beforeRestart = await GetTranscriptEntriesAsync(harness);
        beforeRestart.Count(x => x.EntryType == "agent" && x.Text == "Replay-Nachricht").Should().Be(1);
        var persistedSessionId = await harness.GetPersistedSessionIdAsync();
        persistedSessionId.Should().NotBeNullOrWhiteSpace();

        await harness.Manager.DisposeAsync();
        var backend2 = new FakeOrchestrationAgentBackend(harness.AgentStore);
        backend2.LoadSessionHook = (_, _) =>
        {
            backend2.EnqueueTextUpdate(persistedSessionId!, "agent_message_chunk", "Replay-", isReplay: true);
            backend2.EnqueueTextUpdate(persistedSessionId!, "agent_message_chunk", "Nachricht", isReplay: true);
            return Task.CompletedTask;
        };
        var manager2 = new ProjectOrchestrationSessionManager(
            harness.Provider.GetRequiredService<IServiceScopeFactory>(),
            harness.McpServer,
            new FixedOrchestrationAgentBackendFactory(backend2),
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            Path.Combine(Path.GetTempPath(), "orch-test-replay-" + Guid.NewGuid().ToString("N")),
            TimeSpan.FromMilliseconds(120));
        await using (manager2)
        {
            await manager2.RestoreSessionsAsync(TestContext.Current.CancellationToken);
            await OrchestrationSessionHarness.WaitForAsync(() => backend2.Prompts.Count >= 1, "Neustart-Initialprompt");
            await OrchestrationSessionHarness.WaitForAsync(
                async () => (await GetTranscriptEntriesAsync(harness)).Any(x => x.EntryType == "system" && x.Text.Contains("Orchestrierungs-Session wiederaufgenommen", StringComparison.Ordinal)),
                "kuratierter Neustart-Systemvermerk");

            var afterRestart = await GetTranscriptEntriesAsync(harness);
            afterRestart.Count(x => x.EntryType == "agent" && x.Text == "Replay-Nachricht")
                .Should().Be(1, "replayte historische Fragmente werden weder erneut konsolidiert noch dupliziert");
            afterRestart.Count(x => x.EntryType == "agent").Should().Be(beforeRestart.Count(x => x.EntryType == "agent"));
            backend2.LoadSessionCount.Should().BeGreaterThanOrEqualTo(1);
        }
    }

    private static async Task<List<ProjectOrchestrationTranscriptEntry>> GetTranscriptEntriesAsync(OrchestrationSessionHarness harness)
    {
        using var scope = harness.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        return await db.ProjectOrchestrationTranscriptEntries.AsNoTracking()
            .Where(x => x.ProjectId == harness.ProjectId)
            .OrderBy(x => x.TimestampUtc)
            .ThenBy(x => x.Sequence)
            .ToListAsync(TestContext.Current.CancellationToken);
    }
}
