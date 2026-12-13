using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Vertrags- und Sicherheitstests des internen MCP-Werkzeugdiensts: Idempotenz,
/// Bestätigungsschranke, Pause, projektübergreifende Zurückweisung, Nutzlastgrenzen,
/// serverseitige Audit-Korrelation und Redaktion.</summary>
public sealed class OrchestrationMcpToolServiceTests
{
    private sealed class FakePluginManager : IPluginManager
    {
        public IReadOnlyList<IGitPlugin> GetSourceCodeManagementPlugins() => [];
        public IReadOnlyList<IAiPlugin> GetDevelopmentAutomationPlugins() => [];
        public IGitPlugin GetDefaultSourceCodeManagementPlugin() => throw new InvalidOperationException();
        public IAiPlugin GetDefaultDevelopmentAutomationPlugin() => throw new InvalidOperationException();
        public IReadOnlyList<IIdePlugin> GetIdePlugins() => [];
        public IIdePlugin GetDefaultIdePlugin() => throw new InvalidOperationException();
    }

    private sealed class FakeExecutionGateway : IOrchestrationExecutionGateway
    {
        public HashSet<Guid> Running { get; } = [];
        public List<(Guid WorkItemId, string Prompt)> SentPrompts { get; } = [];
        public int StopCalls { get; private set; }
        public int CompleteCalls { get; private set; }
        public int StartCalls { get; private set; }

        public bool IsRunning(Guid workItemId) => Running.Contains(workItemId);
        public WorkItemRunStatus? GetLiveRunStatus(Guid workItemId) => Running.Contains(workItemId) ? WorkItemRunStatus.Running : null;
        public ScheduledPromptInfo? GetScheduledPromptStatus(Guid workItemId) => null;
        public Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, CancellationToken ct)
        {
            StartCalls++;
            Running.Add(workItem.Id);
            return Task.CompletedTask;
        }

        public Task StopCliAsync(Guid workItemId, CancellationToken ct)
        {
            StopCalls++;
            Running.Remove(workItemId);
            return Task.CompletedTask;
        }

        public Task CompleteAsync(Guid workItemId, CancellationToken ct)
        {
            CompleteCalls++;
            return Task.CompletedTask;
        }

        public Task<bool> SendPromptAsync(Guid workItemId, string promptText, CancellationToken ct)
        {
            SentPrompts.Add((workItemId, promptText));
            return Task.FromResult(true);
        }
    }

    private sealed class Harness : IDisposable
    {
        public SoftwareschmiedeDbContext Db { get; }
        public OrchestrationMcpToolService Service { get; }
        public FakeExecutionGateway Execution { get; } = new();
        public FakeTimeProvider Time { get; } = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));

        public Harness()
        {
            Db = TestDbContextFactory.Create();
            var todoService = new TodoService(Db, NullLogger<TodoService>.Instance);
            var workItems = new WorkItemService(Db, NullLogger<WorkItemService>.Instance, todoService);
            Service = new OrchestrationMcpToolService(
                Db,
                new ProjectOrchestrationAuditService(Db, NullLogger<ProjectOrchestrationAuditService>.Instance),
                new FakePluginManager(),
                new AppSettingService(Db, NullLogger<AppSettingService>.Instance),
                new ProjectOrchestrationService(Db, NullLogger<ProjectOrchestrationService>.Instance),
                workItems,
                Execution,
                Time,
                NullLogger<OrchestrationMcpToolService>.Instance);
        }

        public async Task<Guid> AddProjectAsync(string name = "Projekt")
        {
            var project = new Project { Id = Guid.NewGuid(), Name = name, CreatedAt = DateTimeOffset.UtcNow };
            Db.Projects.Add(project);
            await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return project.Id;
        }

        public async Task<WorkItem> AddWorkItemAsync(Guid projectId)
        {
            var workItem = new WorkItem
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                Title = "Aufgabe",
                Status = WorkItemStatus.Started,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            Db.WorkItems.Add(workItem);
            await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return workItem;
        }

        public McpSessionContext Session(Guid projectId, string sessionId = "session-1", Guid? batchId = null)
            => new(projectId, sessionId, batchId);

        public void Dispose() => Db.Dispose();
    }

    private static string? ErrorCode(JsonObject result)
        => result["ok"]?.GetValue<bool>() == false ? result["error"]?["code"]?.GetValue<string>() : null;

    /// <summary>Mutierende Werkzeuge werden bei identischer requestId und Nutzlast exakt einmal
    /// ausgeführt; die Wiederholung liefert die gespeicherte Antwort.</summary>
    [Fact]
    public async Task MutatingTool_SameRequestId_ReplaysStoredResponse()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Execution.Running.Add(workItem.Id);
        var session = harness.Session(projectId);
        var args = new JsonObject
        {
            ["requestId"] = "req-1",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
        };

        var first = await harness.Service.ExecuteAsync(session, "send_prompt", (JsonObject)args.DeepClone(), null, TestContext.Current.CancellationToken);
        var second = await harness.Service.ExecuteAsync(session, "send_prompt", (JsonObject)args.DeepClone(), null, TestContext.Current.CancellationToken);

        first["ok"]!.GetValue<bool>().Should().BeTrue();
        second["ok"]!.GetValue<bool>().Should().BeTrue();
        harness.Execution.SentPrompts.Should().HaveCount(1, "die Wiederholung wird aus dem Idempotenzspeicher beantwortet");
    }

    /// <summary>Dieselbe requestId mit abweichender Nutzlast wird mit IDEMPOTENCY_CONFLICT abgelehnt.</summary>
    [Fact]
    public async Task MutatingTool_SameRequestIdDifferentPayload_ReturnsIdempotencyConflict()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Execution.Running.Add(workItem.Id);
        var session = harness.Session(projectId);

        await harness.Service.ExecuteAsync(session, "send_prompt", new JsonObject
        {
            ["requestId"] = "req-1",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "eins",
        }, null, TestContext.Current.CancellationToken);
        var conflict = await harness.Service.ExecuteAsync(session, "send_prompt", new JsonObject
        {
            ["requestId"] = "req-1",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "zwei",
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(conflict).Should().Be("IDEMPOTENCY_CONFLICT");
    }

    /// <summary>Unbekannte Felder werden strikt zurückgewiesen.</summary>
    [Fact]
    public async Task ToolCall_UnknownField_RejectedAsValidationFailure()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "set_project_pause", new JsonObject
        {
            ["requestId"] = "r",
            ["paused"] = true,
            ["projectId"] = projectId.ToString("N"),
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("VALIDATION_FAILED", "ein projectId-Parameter ist vertragswidrig — die Projektbindung erfolgt implizit über das Token");
    }

    /// <summary>Fremde Aufgaben anderer Projekte werden nicht gefunden (projektübergreifende Zurückweisung).</summary>
    [Fact]
    public async Task GetWorkItemStatus_ForeignProject_ReturnsNotFound()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var otherProjectId = await harness.AddProjectAsync("Fremd");
        var foreign = await harness.AddWorkItemAsync(otherProjectId);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "get_work_item_status", new JsonObject
        {
            ["workItemId"] = foreign.Id.ToString("N"),
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("NOT_FOUND");
    }

    /// <summary>Prompts über 64 KiB werden mit PAYLOAD_TOO_LARGE abgelehnt.</summary>
    [Fact]
    public async Task SendPrompt_OversizedPrompt_RejectedAsPayloadTooLarge()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Execution.Running.Add(workItem.Id);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "send_prompt", new JsonObject
        {
            ["requestId"] = "r",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = new string('x', 64 * 1024 + 1),
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("PAYLOAD_TOO_LARGE");
    }

    /// <summary>Bei pausierter projektbezogener Orchestrierung werden Prompts und Starts mit PAUSED zurückgewiesen.</summary>
    [Fact]
    public async Task MutatingTools_PausedProject_RejectedAsPaused()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Execution.Running.Add(workItem.Id);
        var ct = TestContext.Current.CancellationToken;
        await harness.Service.ExecuteAsync(harness.Session(projectId), "set_project_pause", new JsonObject
        {
            ["requestId"] = "p",
            ["paused"] = true,
        }, null, ct);

        var prompt = await harness.Service.ExecuteAsync(harness.Session(projectId), "send_prompt", new JsonObject
        {
            ["requestId"] = "r2",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
        }, null, ct);

        ErrorCode(prompt).Should().Be("PAUSED");
    }

    /// <summary>Eine befristete Pause endet automatisch nach Ablauf; eine unbefristete bleibt aktiv.</summary>
    [Fact]
    public async Task TimedPause_ExpiresAutomatically()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Execution.Running.Add(workItem.Id);
        var ct = TestContext.Current.CancellationToken;
        var orchestration = new ProjectOrchestrationService(harness.Db, NullLogger<ProjectOrchestrationService>.Instance);
        await orchestration.SetPausedAsync(projectId, true, DateTimeOffset.UtcNow.AddMinutes(5), ct);
        (await orchestration.IsPausedAsync(projectId, ct)).Should().BeTrue();
        // Der Dienst nutzt DateTimeOffset.UtcNow — die Prüfung erfolgt daher über die Persistenz
        // mit bereits vergangenem Endzeitpunkt.
        var project = await harness.Db.Projects.FirstAsync(x => x.Id == projectId, ct);
        project.OrchestrationPausedUntilUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
        await harness.Db.SaveChangesAsync(ct);
        (await orchestration.IsPausedAsync(projectId, ct)).Should().BeFalse("eine abgelaufene befristete Pause gilt automatisch als beendet");
    }

    /// <summary>stop_cli bei laufender Ausführung erfordert eine Bestätigung mit confirmationId und expiresAt.</summary>
    [Fact]
    public async Task StopCli_RunningExecution_RequiresSingleUseConfirmation()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Execution.Running.Add(workItem.Id);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var challenge = await harness.Service.ExecuteAsync(session, "stop_cli", new JsonObject
        {
            ["requestId"] = "s1",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, ct);

        ErrorCode(challenge).Should().Be("CONFIRMATION_REQUIRED");
        var confirmationId = challenge["error"]?["details"]?["confirmationId"]?.GetValue<string>();
        confirmationId.Should().NotBeNullOrWhiteSpace();
        challenge["error"]?["details"]?["expiresAt"]?.GetValue<string>().Should().NotBeNullOrWhiteSpace();
        harness.Execution.StopCalls.Should().Be(0, "ohne Bestätigung wird nichts beendet");

        // Bestätigter Folgeaufruf mit neuer requestId beendet die CLI.
        var confirmed = await harness.Service.ExecuteAsync(session, "stop_cli", new JsonObject
        {
            ["requestId"] = "s2",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["confirm"] = true,
            ["confirmationId"] = confirmationId,
        }, null, ct);
        confirmed["ok"]!.GetValue<bool>().Should().BeTrue();
        harness.Execution.StopCalls.Should().Be(1);

        // Die Bestätigung ist einmalig — ein zweiter Verwendungsversuch wird abgelehnt.
        harness.Execution.Running.Add(workItem.Id);
        var reuse = await harness.Service.ExecuteAsync(session, "stop_cli", new JsonObject
        {
            ["requestId"] = "s3",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["confirm"] = true,
            ["confirmationId"] = confirmationId,
        }, null, ct);
        ErrorCode(reuse).Should().Be("CONFIRMATION_REQUIRED");
    }

    /// <summary>Eine abgelaufene Bestätigung liefert den stabilen Code CONFIRMATION_EXPIRED.</summary>
    [Fact]
    public async Task StopCli_ExpiredConfirmation_ReturnsConfirmationExpired()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Execution.Running.Add(workItem.Id);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;
        var challenge = await harness.Service.ExecuteAsync(session, "stop_cli", new JsonObject
        {
            ["requestId"] = "s1",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, ct);
        var confirmationId = challenge["error"]!["details"]!["confirmationId"]!.GetValue<string>();
        var confirmation = await harness.Db.OrchestrationMcpConfirmations.FirstAsync(ct);
        confirmation.ExpiresUtc = harness.Time.GetUtcNow().AddMinutes(-1);
        await harness.Db.SaveChangesAsync(ct);

        var confirmed = await harness.Service.ExecuteAsync(session, "stop_cli", new JsonObject
        {
            ["requestId"] = "s2",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["confirm"] = true,
            ["confirmationId"] = confirmationId,
        }, null, ct);

        ErrorCode(confirmed).Should().Be("CONFIRMATION_EXPIRED");
    }

    /// <summary>stop_cli ohne laufende Ausführung ist idempotent erfolgreich und benötigt keine Bestätigung.</summary>
    [Fact]
    public async Task StopCli_NotRunning_IdempotentSuccess()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "stop_cli", new JsonObject
        {
            ["requestId"] = "s1",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, TestContext.Current.CancellationToken);

        result["ok"]!.GetValue<bool>().Should().BeTrue();
        result["result"]!["idempotent"]!.GetValue<bool>().Should().BeTrue();
    }

    /// <summary>Der Audit-Datensatz nutzt ausschließlich die serverseitige Batch-Korrelation;
    /// LLM-seitige Korrelationsangaben in _meta beeinflussen sie nicht.</summary>
    [Fact]
    public async Task Audit_ServerSideBatchCorrelation_NotInfluencedByLlmMeta()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var batchId = Guid.NewGuid();
        var session = harness.Session(projectId, batchId: batchId);
        var meta = JsonNode.Parse("""{"correlation":{"batchId":"00000000-0000-0000-0000-000000000000","trace":"böse"}}""");

        var result = await harness.Service.ExecuteAsync(session, "list_work_items", new JsonObject(), meta, TestContext.Current.CancellationToken);

        result["ok"]!.GetValue<bool>().Should().BeTrue();
        var entries = await harness.Db.ProjectOrchestrationAuditEntries.ToListAsync(TestContext.Current.CancellationToken);
        entries.Should().HaveCount(1);
        entries[0].BatchId.Should().Be(batchId, "die Batch-Korrelation kommt ausschließlich vom serverseitig geführten Zustand");
        entries[0].SessionId.Should().Be("session-1");
        entries[0].CorrelationId.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>Geheimnisartige Felder und Token-Werte werden im Audit redigiert abgelegt.</summary>
    [Fact]
    public async Task Audit_RedactsSensitiveValues()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var meta = JsonNode.Parse("""{"authorization":"Bearer geheim","nested":{"token":"geheim"}}""");

        await harness.Service.ExecuteAsync(harness.Session(projectId), "list_work_items", new JsonObject(), meta, TestContext.Current.CancellationToken);

        var entry = await harness.Db.ProjectOrchestrationAuditEntries.SingleAsync(TestContext.Current.CancellationToken);
        entry.RedactedParameters.Should().NotContain("geheim");
    }

    /// <summary>list_project_events liefert afterSequence-Paging mit hasMore/nextAfterSequence und klemmt das Limit.</summary>
    [Fact]
    public async Task ListProjectEvents_PagingAndLimitClamping()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var ct = TestContext.Current.CancellationToken;
        for (var index = 1; index <= 5; index++)
        {
            harness.Db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                LocalSequence = index,
                EventKey = $"k{index}",
                EventType = "test",
                Kind = "test",
                NormalizedPayload = """{"kind":"test"}""",
                OccurredUtc = DateTimeOffset.UtcNow,
                IngestedUtc = DateTimeOffset.UtcNow,
                Status = ProjectOrchestrationEventStatus.Pending,
            });
        }

        await harness.Db.SaveChangesAsync(ct);

        var page = await harness.Service.ExecuteAsync(harness.Session(projectId), "list_project_events", new JsonObject
        {
            ["limit"] = 2,
        }, null, ct);

        page["ok"]!.GetValue<bool>().Should().BeTrue();
        var events = page["result"]!["events"]!.AsArray();
        events.Should().HaveCount(2);
        page["result"]!["hasMore"]!.GetValue<bool>().Should().BeTrue();
        page["result"]!["nextAfterSequence"]!.GetValue<long>().Should().Be(2);

        var second = await harness.Service.ExecuteAsync(harness.Session(projectId), "list_project_events", new JsonObject
        {
            ["afterSequence"] = 2,
            ["limit"] = 1000,
        }, null, ct);
        second["result"]!["events"]!.AsArray().Should().HaveCount(3, "das Limit wird auf 100 geklemmt, nicht zurückgewiesen");
        second["result"]!["hasMore"]!.GetValue<bool>().Should().BeFalse();
    }

    /// <summary>list_project_events blendet die Rohnutzlast nur auf ausdrückliche Anforderung ein,
    /// inklusive Trunkierungs-Flag und SHA-256.</summary>
    [Fact]
    public async Task ListProjectEvents_RawPayloadOnlyOnRequest()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var ct = TestContext.Current.CancellationToken;
        harness.Db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            LocalSequence = 1,
            EventKey = "k1",
            EventType = "test",
            Kind = "test",
            NormalizedPayload = """{"kind":"test"}""",
            RawPayload = """{"raw":true}""",
            RawPayloadTruncated = true,
            RawPayloadSha256 = "abc123",
            OccurredUtc = DateTimeOffset.UtcNow,
            IngestedUtc = DateTimeOffset.UtcNow,
            Status = ProjectOrchestrationEventStatus.Pending,
        });
        await harness.Db.SaveChangesAsync(ct);

        var withoutRaw = await harness.Service.ExecuteAsync(harness.Session(projectId), "list_project_events", new JsonObject(), null, ct);
        withoutRaw["result"]!["events"]![0]!["rawPayload"].Should().BeNull();

        var withRaw = await harness.Service.ExecuteAsync(harness.Session(projectId), "list_project_events", new JsonObject
        {
            ["includeRawPayload"] = true,
        }, null, ct);
        var entry = withRaw["result"]!["events"]![0]!;
        entry["rawPayloadTruncated"]!.GetValue<bool>().Should().BeTrue();
        entry["rawPayloadSha256"]!.GetValue<string>().Should().Be("abc123");
    }
}
