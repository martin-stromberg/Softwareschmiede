using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure;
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
        public List<IGitPlugin> ScmPlugins { get; } = [];
        public IReadOnlyList<IGitPlugin> GetSourceCodeManagementPlugins() => ScmPlugins;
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
        public bool PromptDeliverySucceeds { get; set; } = true;
        public Exception? StartException { get; set; }

        /// <summary>Simuliert das Aktivierungs-/Startrennen: Der Start wirft, die Ausführung läuft aber dennoch.</summary>
        public bool StartExceptionWhileRunning { get; set; }

        public bool IsRunning(Guid workItemId) => Running.Contains(workItemId);
        public WorkItemRunStatus? GetLiveRunStatus(Guid workItemId) => Running.Contains(workItemId) ? WorkItemRunStatus.Running : null;
        public ScheduledPromptInfo? GetScheduledPromptStatus(Guid workItemId) => null;
        public Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, CancellationToken ct)
        {
            StartCalls++;
            if (StartException is not null)
            {
                if (StartExceptionWhileRunning)
                    Running.Add(workItem.Id);
                throw StartException;
            }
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
            return Task.FromResult(PromptDeliverySucceeds);
        }
    }

    private sealed class Harness : IDisposable
    {
        public SoftwareschmiedeDbContext Db { get; }
        public OrchestrationMcpToolService Service { get; }
        public FakeExecutionGateway Execution { get; } = new();
        public FakeTimeProvider Time { get; } = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        public FakePluginManager PluginManager { get; } = new();
        public WorkItemService WorkItems { get; }

        public Harness()
        {
            Db = TestDbContextFactory.Create();
            var todoService = new TodoService(Db, NullLogger<TodoService>.Instance);
            WorkItems = new WorkItemService(Db, NullLogger<WorkItemService>.Instance, todoService);
            var appSettings = new AppSettingService(Db, NullLogger<AppSettingService>.Instance);
            Service = new OrchestrationMcpToolService(
                Db,
                new ProjectOrchestrationAuditService(Db, NullLogger<ProjectOrchestrationAuditService>.Instance),
                new PluginActivationService(appSettings, PluginManager, NullLogger<PluginActivationService>.Instance),
                appSettings,
                new ProjectOrchestrationService(Db, NullLogger<ProjectOrchestrationService>.Instance),
                WorkItems,
                Execution,
                Time,
                NullLogger<OrchestrationMcpToolService>.Instance);
        }

        public async Task<GitRepository> AddRepositoryAsync(Guid projectId, string pluginPrefix = "test-scm", bool uniquenessConflict = false)
        {
            var repository = new GitRepository
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                PluginType = pluginPrefix,
                RepositoryUrl = "https://github.com/owner/repo",
                RepositoryName = "owner/repo",
                CanonicalAddress = "github.com/owner/repo",
                Active = true,
                UniquenessConflict = uniquenessConflict,
            };
            Db.GitRepositories.Add(repository);
            await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return repository;
        }

        public async Task<Guid> AddProjectAsync(string name = "Projekt")
        {
            // Der Werkzeugvertrag wird im Kontext eines orchestrierten Projekts geprüft — der sichere
            // CLR-Default false würde die Ereignisexposition des Schutzschalters auslösen; der
            // deaktivierte Fall ist separat belegt.
            var project = new Project { Id = Guid.NewGuid(), Name = name, CreatedAt = DateTimeOffset.UtcNow, SmartOrchestrationEnabled = true, OrchestrationPrompt = "Regeln" };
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

        public McpSessionContext Session(Guid projectId, string sessionId = "session-1", Guid? batchId = null, bool userPromptOnly = false)
            => new(projectId, sessionId, batchId, userPromptOnly);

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

        var ct = TestContext.Current.CancellationToken;
        // Bei laufender Ausführung verlangt die erste Anfrage eine Bestätigung; die Ausführung
        // erfolgt erst über den bestätigten Folgeaufruf mit neuer requestId.
        var challenge = await harness.Service.ExecuteAsync(session, "send_prompt", (JsonObject)args.DeepClone(), null, ct);
        ErrorCode(challenge).Should().Be("CONFIRMATION_REQUIRED");
        var confirmationId = challenge["error"]!["details"]!["confirmationId"]!.GetValue<string>();

        var confirmedArgs = new JsonObject
        {
            ["requestId"] = "req-2",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
            ["confirm"] = true,
            ["confirmationId"] = confirmationId,
        };
        var first = await harness.Service.ExecuteAsync(session, "send_prompt", (JsonObject)confirmedArgs.DeepClone(), null, ct);
        var second = await harness.Service.ExecuteAsync(session, "send_prompt", (JsonObject)confirmedArgs.DeepClone(), null, ct);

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

        // Die Bestätigung ist einmalig — ein zweiter Verwendungsversuch wird mit
        // CONFIRMATION_INVALID abgelehnt (nicht erneut CONFIRMATION_REQUIRED).
        harness.Execution.Running.Add(workItem.Id);
        var reuse = await harness.Service.ExecuteAsync(session, "stop_cli", new JsonObject
        {
            ["requestId"] = "s3",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["confirm"] = true,
            ["confirmationId"] = confirmationId,
        }, null, ct);
        ErrorCode(reuse).Should().Be("CONFIRMATION_INVALID");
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

    /// <summary>Der deterministische Schutzschalter des projektbezogenen Schalters: Bei
    /// deaktivierter smarter Orchestrierung exponiert list_project_events keinerlei Ereignisdaten
    /// (fail-closed, je Aufruf frisch geprüft) — eine unter der Zwischenprompt-Ausnahme gestartete
    /// Session kann durable vorgehaltene Ereignisse damit nicht eigeninitiiert lesen und fachlich
    /// verarbeiten. Nach der Reaktivierung sind sie ohne Neustart sofort wieder sichtbar. Der
    /// Aufgabenstand (list_work_items) bleibt davon unberührt verfügbar, damit die
    /// Zwischenprompt-Arbeit nicht beschädigt wird.</summary>
    [Fact]
    public async Task ListProjectEvents_DisabledProject_ExposesNoEventData_UntilReactivation()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var ct = TestContext.Current.CancellationToken;
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            LocalSequence = 1,
            EventKey = "geheimer-eventkey",
            EventType = "test",
            Kind = "test",
            NormalizedPayload = """{"kind":"test","secretMarker":"darf-nicht-leaken"}""",
            OccurredUtc = DateTimeOffset.UtcNow,
            IngestedUtc = DateTimeOffset.UtcNow,
            Status = ProjectOrchestrationEventStatus.Pending,
        });
        var project = await harness.Db.Projects.SingleAsync(x => x.Id == projectId, ct);
        project.SmartOrchestrationEnabled = false;
        await harness.Db.SaveChangesAsync(ct);

        var denied = await harness.Service.ExecuteAsync(harness.Session(projectId), "list_project_events", new JsonObject(), null, ct);

        denied["ok"]!.GetValue<bool>().Should().BeFalse("bei deaktiviertem Projekt wird die Ereignisexposition verweigert");
        ErrorCode(denied).Should().Be("ORCHESTRATION_DISABLED");
        denied.ToJsonString().Should().NotContain("geheimer-eventkey").And.NotContain("darf-nicht-leaken",
            "keinerlei Ereignisdaten oder Nutzlastinhalte dürfen leaken");

        // Der Aufgabenstand und damit die Zwischenprompt-Arbeit bleiben unbeeinträchtigt verfügbar.
        var workItems = await harness.Service.ExecuteAsync(harness.Session(projectId), "list_work_items", new JsonObject(), null, ct);
        workItems["ok"]!.GetValue<bool>().Should().BeTrue("nur die Ereignisexposition ist betroffen");
        workItems["result"]!["workItems"]!.AsArray().Should().Contain(x => x!["workItemId"]!.GetValue<string>() == workItem.Id.ToString("N"));

        // Ein nicht auffindbares Projekt gilt fail-closed ebenfalls als deaktiviert.
        var unknown = await harness.Service.ExecuteAsync(harness.Session(Guid.NewGuid()), "list_project_events", new JsonObject(), null, ct);
        ErrorCode(unknown).Should().Be("ORCHESTRATION_DISABLED", "fail-closed ohne Projekt-Nachweis");

        // Reaktivierung: frischer Datenbankread je Aufruf — sofort wieder sichtbar, ohne Neustart.
        project.SmartOrchestrationEnabled = true;
        await harness.Db.SaveChangesAsync(ct);
        var visible = await harness.Service.ExecuteAsync(harness.Session(projectId), "list_project_events", new JsonObject(), null, ct);
        visible["ok"]!.GetValue<bool>().Should().BeTrue("nach der Reaktivierung ist der Bestand sofort wieder sichtbar");
        visible["result"]!["events"]!.AsArray().Should().Contain(x => x!["eventKey"]!.GetValue<string>() == "geheimer-eventkey");
    }

    /// <summary>Fail-closed auch bei fehlendem wirksamen Regelwerk: Ohne projekt- und globalen
    /// Orchestrierungs-Prompt exponiert list_project_events keinerlei Ereignisdaten — ein Aufwecken
    /// unter der Zwischenprompt-Ausnahme darf den durable vorgehaltenen Bestand nicht unangetastet
    /// lesen können. Nach dem Nacherfassen des Regelwerks ist der Bestand ohne Neustart sofort
    /// sichtbar (frische Prüfung je Aufruf). Mutierende Werkzeuge bleiben bewusst verfügbar, weil
    /// die Zwischenprompt-Ausnahme genau diesen Modus legitim freigibt.</summary>
    [Fact]
    public async Task ListProjectEvents_WithoutRulebook_ExposesNoEventData_UntilRulebookCaptured()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var ct = TestContext.Current.CancellationToken;
        harness.Db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            LocalSequence = 1,
            EventKey = "geheimer-eventkey-ohne-regelwerk",
            EventType = "test",
            Kind = "test",
            NormalizedPayload = """{"kind":"test"}""",
            OccurredUtc = DateTimeOffset.UtcNow,
            IngestedUtc = DateTimeOffset.UtcNow,
            Status = ProjectOrchestrationEventStatus.Pending,
        });
        var project = await harness.Db.Projects.SingleAsync(x => x.Id == projectId, ct);
        project.OrchestrationPrompt = null;
        await harness.Db.SaveChangesAsync(ct);

        var denied = await harness.Service.ExecuteAsync(harness.Session(projectId), "list_project_events", new JsonObject(), null, ct);

        denied["ok"]!.GetValue<bool>().Should().BeFalse("ohne wirksames Regelwerk wird die Ereignisexposition verweigert");
        ErrorCode(denied).Should().Be("ORCHESTRATION_RULEBOOK_MISSING");
        denied.ToJsonString().Should().NotContain("geheimer-eventkey-ohne-regelwerk",
            "keinerlei Ereignisdaten dürfen leaken");

        // Nacherfassung des Regelwerks: frische Prüfung je Aufruf — sofort wieder sichtbar.
        project.OrchestrationPrompt = "Regeln";
        await harness.Db.SaveChangesAsync(ct);
        var visible = await harness.Service.ExecuteAsync(harness.Session(projectId), "list_project_events", new JsonObject(), null, ct);
        visible["ok"]!.GetValue<bool>().Should().BeTrue("nach dem Nacherfassen des Regelwerks ist der Bestand sofort sichtbar");
    }

    /// <summary>Vertragskontext-Bindung der Ereignisexposition an die abfragende Session: Eine als
    /// Zwischenprompt-Session registrierte (niemals regelwerkverankerte) Session kann auch bei
    /// aktiviertem Projekt mit wirksamem Regelwerk keine Ereignisdaten lesen — sie überdauert die
    /// Aktivierung ohne offene Ereignisarbeit potenziell unbefristet, und ohne die modusgebundene
    /// Sperre läse sie historische Ereignisdaten, ohne dass das Regelwerk je in ihrem
    /// Vertragskontext existierte. Umgekehrt bleibt eine regelwerkverankerte Session desselben
    /// Projekts unverändert leseberechtigt, und die Zwischenprompt-Arbeit (Aufgabenstand) der
    /// eingeschränkten Session bleibt unbeschädigt verfügbar.</summary>
    [Fact]
    public async Task ListProjectEvents_UserPromptOnlySession_ExposesNoEventData_EvenInGovernedProject()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var ct = TestContext.Current.CancellationToken;
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            LocalSequence = 1,
            EventKey = "geheimer-eventkey-prompt-only",
            EventType = "test",
            Kind = "test",
            NormalizedPayload = """{"kind":"test","secretMarker":"darf-nicht-leaken"}""",
            OccurredUtc = DateTimeOffset.UtcNow,
            IngestedUtc = DateTimeOffset.UtcNow,
            Status = ProjectOrchestrationEventStatus.Pending,
        });
        await harness.Db.SaveChangesAsync(ct);

        // Korridor 1: Die Zwischenprompt-Session im inzwischen regelwerkgesteuerten Projekt —
        // die globalen Sperren (Schalter + wirksames Regelwerk) greifen nicht, erst der
        // Session-Modus schließt die Exposition deterministisch.
        var promptOnly = await harness.Service.ExecuteAsync(
            harness.Session(projectId, userPromptOnly: true), "list_project_events", new JsonObject(), null, ct);

        promptOnly["ok"]!.GetValue<bool>().Should().BeFalse("eine niemals regelwerkverankerte Session darf keine Ereignisdaten lesen");
        ErrorCode(promptOnly).Should().Be("ORCHESTRATION_SESSION_NOT_GOVERNED");
        promptOnly.ToJsonString().Should().NotContain("geheimer-eventkey-prompt-only").And.NotContain("darf-nicht-leaken",
            "keinerlei Ereignisdaten oder Nutzlastinhalte dürfen leaken");

        // Die Zwischenprompt-Arbeit (Aufgabenstand) bleibt derselben Session unbeschädigt verfügbar.
        var workItems = await harness.Service.ExecuteAsync(
            harness.Session(projectId, userPromptOnly: true), "list_work_items", new JsonObject(), null, ct);
        workItems["ok"]!.GetValue<bool>().Should().BeTrue("nur die Ereignisexposition ist modusgebunden");
        workItems["result"]!["workItems"]!.AsArray().Should().Contain(x => x!["workItemId"]!.GetValue<string>() == workItem.Id.ToString("N"));

        // Korridor 2: Die regelwerkverankerte Session desselben Projekts liest denselben Bestand
        // unverändert — die Sperre bindet an den Session-Modus, nicht pauschal ans Projekt.
        var governed = await harness.Service.ExecuteAsync(
            harness.Session(projectId), "list_project_events", new JsonObject(), null, ct);
        governed["ok"]!.GetValue<bool>().Should().BeTrue("die regelwerkverankerte Session bleibt leseberechtigt");
        governed["result"]!["events"]!.AsArray().Should().Contain(x => x!["eventKey"]!.GetValue<string>() == "geheimer-eventkey-prompt-only");
    }

    // ---------- Test-Doubles für die SCM-Plugin-Grenze ----------

    private static readonly ScmEventRepository EventRepository = new("test-scm", "github.com", "owner/repo",
        "owner", "repo", "U1", "U1", "viewer", true, ScmAccountMode.UserAccount, "12345");

    private static Mock<IGitPlugin> CreateEventPlugin()
    {
        var plugin = new Mock<IGitPlugin>();
        plugin.SetupGet(x => x.PluginPrefix).Returns("test-scm");
        plugin.SetupGet(x => x.PluginName).Returns("Test SCM");
        plugin.As<IScmEventSource>()
            .Setup(x => x.GetEventRepositoryAsync(It.IsAny<ScmRepositoryContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(EventRepository);
        return plugin;
    }

    private static async Task<string> IssueConfirmationAsync(Harness harness, McpSessionContext session, string tool, JsonObject baseArguments, CancellationToken ct)
    {
        var challenge = await harness.Service.ExecuteAsync(session, tool, baseArguments, null, ct);
        ErrorCode(challenge).Should().Be("CONFIRMATION_REQUIRED");
        return challenge["error"]!["details"]!["confirmationId"]!.GetValue<string>();
    }

    /// <summary>End-to-end-Naht der Orchestrierungsschicht mit dem produktiven Gateway: Eine
    /// bestätigte MCP-Zustellung erreicht den Aktivitätsrecorder genau einmal; die vorangehende
    /// Confirmation-Challenge selbst ist noch keine Übergabe.</summary>
    [Fact]
    public async Task SendPrompt_ConfirmedSuccessfulGatewayHandover_RecordsActivityOnce()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        using var aiExecution = TestAiExecutionServiceFactory.Create();
        var activityRecorder = new FakeWorkItemActivityRecorder();
        var service = CreateServiceWithProductionGateway(harness, aiExecution, activityRecorder);
        RegisterSession(aiExecution, workItem.Id, CreateSession(CliPromptSubmission.CreateCompleted()).Object);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var challenge = await service.ExecuteAsync(session, "send_prompt", new JsonObject
        {
            ["requestId"] = "act-c",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
        }, null, ct);

        ErrorCode(challenge).Should().Be("CONFIRMATION_REQUIRED");
        activityRecorder.Count.Should().Be(0, "eine Confirmation-Challenge ist noch keine Prompt-Übergabe");
        var confirmationId = challenge["error"]!["details"]!["confirmationId"]!.GetValue<string>();

        var delivered = await service.ExecuteAsync(session, "send_prompt", new JsonObject
        {
            ["requestId"] = "act-d",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
            ["confirm"] = true,
            ["confirmationId"] = confirmationId,
        }, null, ct);

        delivered["ok"]!.GetValue<bool>().Should().BeTrue();
        delivered["result"]!["state"]!.GetValue<string>().Should().Be("delivered");
        activityRecorder.RecordedWorkItemIds.Should().HaveCount(1);
        activityRecorder.RecordedWorkItemIds[0].Should().Be(workItem.Id);
    }

    /// <summary>MCP-Vorprüfungen ohne tatsächliche Übergabe — fehlende Session und aufgabenbezogene
    /// Pause — erreichen den produktiven Gateway-/Aktivitätspfad nicht.</summary>
    [Fact]
    public async Task SendPrompt_NotRunningOrPaused_DoesNotRecordActivity()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        using var aiExecution = TestAiExecutionServiceFactory.Create();
        var activityRecorder = new FakeWorkItemActivityRecorder();
        var service = CreateServiceWithProductionGateway(harness, aiExecution, activityRecorder);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var notRunning = await service.ExecuteAsync(session, "send_prompt", new JsonObject
        {
            ["requestId"] = "act-nr",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
        }, null, ct);

        ErrorCode(notRunning).Should().Be("NOT_RUNNING");

        workItem.PausedUntilUtc = DateTimeOffset.UtcNow.AddHours(1);
        await harness.Db.SaveChangesAsync(ct);
        RegisterSession(aiExecution, workItem.Id, CreateSession(CliPromptSubmission.CreateCompleted()).Object);
        var paused = await service.ExecuteAsync(session, "send_prompt", new JsonObject
        {
            ["requestId"] = "act-p",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
        }, null, ct);

        ErrorCode(paused).Should().Be("PAUSED");
        activityRecorder.Count.Should().Be(0);
    }

    /// <summary>Gateway-Rückgabe <c>false</c> bei fehlgeschlagener oder vertragsseitig busy-abgelehnter
    /// Übergabe bleibt auch über die MCP-Naht ein retrybarer Nicht-Erfolg ohne Aktivität.</summary>
    [Fact]
    public async Task SendPrompt_FailedOrBusyGatewayHandover_ReturnsErrorWithoutActivity()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        using var aiExecution = TestAiExecutionServiceFactory.Create();
        var activityRecorder = new FakeWorkItemActivityRecorder();
        var service = CreateServiceWithProductionGateway(harness, aiExecution, activityRecorder);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var failure = Task.FromException(new InvalidOperationException("Transportkanal gebrochen"));
        RegisterSession(aiExecution, workItem.Id, CreateSession(new CliPromptSubmission(failure, failure)).Object);
        var confirmationId = await IssueConfirmationAsync(service, session, "send_prompt", new JsonObject
        {
            ["requestId"] = "act-fc",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
        }, ct);
        var failed = await service.ExecuteAsync(session, "send_prompt", new JsonObject
        {
            ["requestId"] = "act-f",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
            ["confirm"] = true,
            ["confirmationId"] = confirmationId,
        }, null, ct);

        ErrorCode(failed).Should().Be("INTERNAL_ERROR");
        failed["error"]!["retryable"]!.GetValue<bool>().Should().BeTrue();

        var busySession = new Mock<ICliSession>();
        busySession.SetupGet(x => x.Process).Returns(System.Diagnostics.Process.GetCurrentProcess());
        busySession.Setup(x => x.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Throws(new InvalidOperationException("Die ACP-Session verarbeitet noch den vorherigen Prompt."));
        RegisterSession(aiExecution, workItem.Id, busySession.Object);
        confirmationId = await IssueConfirmationAsync(service, session, "send_prompt", new JsonObject
        {
            ["requestId"] = "act-bc",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
        }, ct);
        var busy = await service.ExecuteAsync(session, "send_prompt", new JsonObject
        {
            ["requestId"] = "act-b",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
            ["confirm"] = true,
            ["confirmationId"] = confirmationId,
        }, null, ct);

        ErrorCode(busy).Should().Be("INTERNAL_ERROR");
        busy["error"]!["retryable"]!.GetValue<bool>().Should().BeTrue();
        activityRecorder.Count.Should().Be(0);
    }

    private static async Task<string> IssueConfirmationAsync(OrchestrationMcpToolService service, McpSessionContext session, string tool, JsonObject baseArguments, CancellationToken ct)
    {
        var challenge = await service.ExecuteAsync(session, tool, baseArguments, null, ct);
        ErrorCode(challenge).Should().Be("CONFIRMATION_REQUIRED");
        return challenge["error"]!["details"]!["confirmationId"]!.GetValue<string>();
    }

    private static OrchestrationMcpToolService CreateServiceWithProductionGateway(
        Harness harness,
        AiExecutionService aiExecution,
        FakeWorkItemActivityRecorder activityRecorder)
    {
        var gateway = new OrchestrationExecutionGateway(null!, aiExecution, null!, null!, null!, activityRecorder);
        var appSettings = new AppSettingService(harness.Db, NullLogger<AppSettingService>.Instance);
        return new OrchestrationMcpToolService(
            harness.Db,
            new ProjectOrchestrationAuditService(harness.Db, NullLogger<ProjectOrchestrationAuditService>.Instance),
            new PluginActivationService(appSettings, harness.PluginManager, NullLogger<PluginActivationService>.Instance),
            appSettings,
            new ProjectOrchestrationService(harness.Db, NullLogger<ProjectOrchestrationService>.Instance),
            harness.WorkItems,
            gateway,
            harness.Time,
            NullLogger<OrchestrationMcpToolService>.Instance);
    }

    private static Mock<ICliSession> CreateSession(CliPromptSubmission submission)
    {
        var session = new Mock<ICliSession>();
        session.SetupGet(x => x.Process).Returns(System.Diagnostics.Process.GetCurrentProcess());
        session.Setup(x => x.WritePromptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(submission);
        return session;
    }

    private static void RegisterSession(AiExecutionService aiExecution, Guid workItemId, ICliSession session)
    {
        var handle = new CliProcessHandle(workItemId, System.Diagnostics.Process.GetCurrentProcess())
        {
            Session = session,
        };
        var handlesField = typeof(AiExecutionService).GetField("_handles", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var handles = (ConcurrentDictionary<Guid, CliProcessHandle>)handlesField.GetValue(aiExecution)!;
        handles[workItemId] = handle;
    }

    // ---------- Abweichung 1: send_prompt-Sicherheitsschranke ----------

    /// <summary>send_prompt bei laufender Ausführung unterliegt derselben einmaligen
    /// Bestätigungsschranke wie stop_cli/complete_work_item; erst der bestätigte Folgeaufruf liefert zu.</summary>
    [Fact]
    public async Task SendPrompt_RunningExecution_RequiresSingleUseConfirmation()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Execution.Running.Add(workItem.Id);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var challenge = await harness.Service.ExecuteAsync(session, "send_prompt", new JsonObject
        {
            ["requestId"] = "p1",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
        }, null, ct);

        ErrorCode(challenge).Should().Be("CONFIRMATION_REQUIRED");
        challenge["error"]!["details"]!["confirmationId"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace();
        challenge["error"]!["details"]!["expiresAt"]!.GetValue<string>().Should().NotBeNullOrWhiteSpace();
        harness.Execution.SentPrompts.Should().BeEmpty("ohne Bestätigung wird kein Prompt zugestellt");

        var confirmationId = challenge["error"]!["details"]!["confirmationId"]!.GetValue<string>();
        var confirmed = await harness.Service.ExecuteAsync(session, "send_prompt", new JsonObject
        {
            ["requestId"] = "p2",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
            ["confirm"] = true,
            ["confirmationId"] = confirmationId,
        }, null, ct);

        confirmed["ok"]!.GetValue<bool>().Should().BeTrue();
        confirmed["result"]!["state"]!.GetValue<string>().Should().Be("delivered");
        harness.Execution.SentPrompts.Should().HaveCount(1);
    }

    /// <summary>Ungültige, unbekannte, bereits verwendete oder fremdwerkzeugige Bestätigungskennungen
    /// werden mit CONFIRMATION_INVALID abgelehnt — nicht mit erneutem CONFIRMATION_REQUIRED.</summary>
    [Fact]
    public async Task Confirmation_InvalidOrReusedOrMismatched_ReturnsConfirmationInvalid()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Execution.Running.Add(workItem.Id);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        // Unbekannte Kennung.
        var unknown = await harness.Service.ExecuteAsync(session, "stop_cli", new JsonObject
        {
            ["requestId"] = "c1",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["confirm"] = true,
            ["confirmationId"] = Guid.NewGuid().ToString("N"),
        }, null, ct);
        ErrorCode(unknown).Should().Be("CONFIRMATION_INVALID");

        // Malformed Kennung.
        var malformed = await harness.Service.ExecuteAsync(session, "stop_cli", new JsonObject
        {
            ["requestId"] = "c2",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["confirm"] = true,
            ["confirmationId"] = "keine-guid",
        }, null, ct);
        ErrorCode(malformed).Should().Be("CONFIRMATION_INVALID");

        // Fremdwerkzeugige Kennung: für stop_cli ausgestellt, bei complete_work_item verwendet.
        var stopConfirmationId = await IssueConfirmationAsync(harness, session, "stop_cli", new JsonObject
        {
            ["requestId"] = "c3",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, ct);
        var wrongTool = await harness.Service.ExecuteAsync(session, "complete_work_item", new JsonObject
        {
            ["requestId"] = "c4",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["confirm"] = true,
            ["confirmationId"] = stopConfirmationId,
        }, null, ct);
        ErrorCode(wrongTool).Should().Be("CONFIRMATION_INVALID");

        // Nutzlastabweichende Kennung: andere workItemId als bestätigt.
        var mismatched = await harness.Service.ExecuteAsync(session, "stop_cli", new JsonObject
        {
            ["requestId"] = "c5",
            ["workItemId"] = Guid.NewGuid().ToString("N"),
            ["confirm"] = true,
            ["confirmationId"] = stopConfirmationId,
        }, null, ct);
        ErrorCode(mismatched).Should().Be("CONFIRMATION_INVALID");
    }

    /// <summary>send_prompt ohne laufende Ausführung liefert NOT_RUNNING im Fehlerformat — ohne Bestätigungsfluss.</summary>
    [Fact]
    public async Task SendPrompt_NotRunning_ReturnsNotRunning()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "send_prompt", new JsonObject
        {
            ["requestId"] = "nr",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("NOT_RUNNING");
        result["error"]!["retryable"]!.GetValue<bool>().Should().BeFalse();
    }

    /// <summary>Interne Zustellfehler des Ausführungspfads werden als retrybarer INTERNAL_ERROR beobachtbar.</summary>
    [Fact]
    public async Task SendPrompt_DeliveryFailure_ReturnsInternalError()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Execution.Running.Add(workItem.Id);
        harness.Execution.PromptDeliverySucceeds = false;
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;
        var confirmationId = await IssueConfirmationAsync(harness, session, "send_prompt", new JsonObject
        {
            ["requestId"] = "ie1",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
        }, ct);

        var result = await harness.Service.ExecuteAsync(session, "send_prompt", new JsonObject
        {
            ["requestId"] = "ie2",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
            ["confirm"] = true,
            ["confirmationId"] = confirmationId,
        }, null, ct);

        ErrorCode(result).Should().Be("INTERNAL_ERROR");
        result["error"]!["retryable"]!.GetValue<bool>().Should().BeTrue();
    }

    // ---------- Abweichung 8: aufgabenbezogene Pause ----------

    /// <summary>Eine einzeln pausierte Aufgabe (WorkItem.PausedUntilUtc) kann keine Prompts empfangen —
    /// deckungsgleich mit der Projektpause, aber ohne dass das Projekt pausiert ist.</summary>
    [Fact]
    public async Task SendPrompt_WorkItemPaused_ReturnsPaused()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        workItem.PausedUntilUtc = DateTimeOffset.UtcNow.AddHours(1);
        await harness.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        harness.Execution.Running.Add(workItem.Id);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "send_prompt", new JsonObject
        {
            ["requestId"] = "wp1",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["promptText"] = "hallo",
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("PAUSED");
        result["error"]!["details"]!["pausedUntilUtc"].Should().NotBeNull();
        harness.Execution.SentPrompts.Should().BeEmpty();
    }

    /// <summary>start_cli auf einer einzeln pausierten Aufgabe wird mit PAUSED abgelehnt, ohne die CLI zu starten.</summary>
    [Fact]
    public async Task StartCli_WorkItemPaused_ReturnsPaused()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        workItem.PausedUntilUtc = DateTimeOffset.UtcNow.AddHours(1);
        await harness.Db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_cli", new JsonObject
        {
            ["requestId"] = "wp2",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("PAUSED");
        harness.Execution.StartCalls.Should().Be(0);
    }

    /// <summary>Eine abgelaufene aufgabenbezogene Pause blockiert nicht mehr.</summary>
    [Fact]
    public async Task StartCli_ExpiredWorkItemPause_Starts()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        workItem.PausedUntilUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
        await harness.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await harness.AddRepositoryAsync(projectId);
        workItem.GitRepositoryId = (await harness.Db.GitRepositories.FirstAsync(TestContext.Current.CancellationToken)).Id;
        await harness.Db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_cli", new JsonObject
        {
            ["requestId"] = "wp3",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, TestContext.Current.CancellationToken);

        result["ok"]!.GetValue<bool>().Should().BeTrue();
        result["result"]!["state"]!.GetValue<string>().Should().Be("started");
    }

    // ---------- Abweichung 2: OPEN_TODOS ----------

    /// <summary>Offene To-dos blockieren complete_work_item mit dem spezifischen Code OPEN_TODOS;
    /// nach Erledigung der To-dos ist der Abschluss erfolgreich.</summary>
    [Fact]
    public async Task CompleteWorkItem_OpenTodos_BlockedWithOpenTodos()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        var ct = TestContext.Current.CancellationToken;
        harness.Db.Todos.Add(new Todo
        {
            Id = Guid.NewGuid(),
            WorkItemId = workItem.Id,
            Description = "Offen",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await harness.Db.SaveChangesAsync(ct);

        var blocked = await harness.Service.ExecuteAsync(harness.Session(projectId), "complete_work_item", new JsonObject
        {
            ["requestId"] = "t1",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, ct);

        ErrorCode(blocked).Should().Be("OPEN_TODOS");
        blocked["error"]!["retryable"]!.GetValue<bool>().Should().BeFalse();
        harness.Execution.CompleteCalls.Should().Be(0, "mit offenen To-dos wird der Abschlusspfad nicht betreten");

        foreach (var todo in harness.Db.Todos.Local)
        {
            todo.CompletedAt = DateTimeOffset.UtcNow;
        }

        await harness.Db.SaveChangesAsync(ct);
        var completed = await harness.Service.ExecuteAsync(harness.Session(projectId), "complete_work_item", new JsonObject
        {
            ["requestId"] = "t2",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, ct);
        completed["ok"]!.GetValue<bool>().Should().BeTrue();
        completed["result"]!["state"]!.GetValue<string>().Should().Be("completed");
        harness.Execution.CompleteCalls.Should().Be(1);
    }

    /// <summary>complete_work_item bei laufender Ausführung verlangt die einmalige Bestätigung und schließt danach ab.</summary>
    [Fact]
    public async Task CompleteWorkItem_RunningExecution_ConfirmationFlowCompletes()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        harness.Execution.Running.Add(workItem.Id);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var confirmationId = await IssueConfirmationAsync(harness, session, "complete_work_item", new JsonObject
        {
            ["requestId"] = "cw1",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, ct);
        harness.Execution.CompleteCalls.Should().Be(0);

        var confirmed = await harness.Service.ExecuteAsync(session, "complete_work_item", new JsonObject
        {
            ["requestId"] = "cw2",
            ["workItemId"] = workItem.Id.ToString("N"),
            ["confirm"] = true,
            ["confirmationId"] = confirmationId,
        }, null, ct);
        confirmed["ok"]!.GetValue<bool>().Should().BeTrue();
        harness.Execution.CompleteCalls.Should().Be(1);
    }

    // ---------- Abweichung 3/6: start_cli und Start-Werkzeuge ----------

    /// <summary>start_cli startet die CLI einer ruhenden Aufgabe und meldet bei bereits laufender CLI
    /// das definierte alreadyActive-Ergebnis (idempotent, kein Fehler).</summary>
    [Fact]
    public async Task StartCli_StartsAndReportsAlreadyActive()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        var repository = await harness.AddRepositoryAsync(projectId);
        workItem.GitRepositoryId = repository.Id;
        await harness.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var started = await harness.Service.ExecuteAsync(session, "start_cli", new JsonObject
        {
            ["requestId"] = "sc1",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, ct);
        started["ok"]!.GetValue<bool>().Should().BeTrue();
        started["result"]!["state"]!.GetValue<string>().Should().Be("started");
        harness.Execution.StartCalls.Should().Be(1);

        harness.Execution.Running.Add(workItem.Id);
        var again = await harness.Service.ExecuteAsync(session, "start_cli", new JsonObject
        {
            ["requestId"] = "sc2",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, ct);
        again["ok"]!.GetValue<bool>().Should().BeTrue();
        again["result"]!["state"]!.GetValue<string>().Should().Be("alreadyActive");
        again["result"]!["code"]!.GetValue<string>().Should().Be("ALREADY_ACTIVE");
        harness.Execution.StartCalls.Should().Be(1, "kein zweiter Start bei laufender CLI");

        // Idempotenznachweis: gleiche requestId + gleiche Nutzlast spielt das gespeicherte Ergebnis erneut.
        var replay = await harness.Service.ExecuteAsync(session, "start_cli", new JsonObject
        {
            ["requestId"] = "sc2",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, ct);
        replay["result"]!["state"]!.GetValue<string>().Should().Be("alreadyActive");
    }

    /// <summary>Eine nicht ausführbare CLI-Konfiguration ist ein strukturierter nicht retrybarer
    /// PLUGIN_CONFIGURATION-Fehler und wird nicht als bereits aktive Ausführung falsch positiv gemeldet.</summary>
    [Fact]
    public async Task StartCli_PluginConfigurationFailure_ReturnsDistinctError()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        var repository = await harness.AddRepositoryAsync(projectId);
        workItem.GitRepositoryId = repository.Id;
        await harness.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        harness.Execution.StartException = new PluginConfigurationException(
            "Keine ausführbare Entwicklungs-CLI konfiguriert.",
            ["deactivated-ai"]);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_cli", new JsonObject
        {
            ["requestId"] = "plugin-error",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("PLUGIN_CONFIGURATION");
        result["error"]!["retryable"]!.GetValue<bool>().Should().BeFalse();
        result["error"]!["details"]!["ignoredPluginPrefixes"]!.AsArray()
            .Select(x => x!.GetValue<string>()).Should().Equal("deactivated-ai");
        harness.Execution.Running.Should().NotContain(workItem.Id);
    }

    /// <summary>Ein nicht pluginbezogener generischer InvalidOperationException-Startfehler (fehlender
    /// Klonpfad, beendete Aufgabe o. Ä.) wird ehrlich als START_FAILED gemeldet — niemals als alreadyActive,
    /// solange tatsächlich keine Ausführung läuft.</summary>
    [Fact]
    public async Task StartCli_NonPluginInvalidOperation_ReturnsStartFailedNotAlreadyActive()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        var repository = await harness.AddRepositoryAsync(projectId);
        workItem.GitRepositoryId = repository.Id;
        await harness.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        harness.Execution.StartException = new InvalidOperationException("Aufgabe hat keinen lokalen Klonpfad.");

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_cli", new JsonObject
        {
            ["requestId"] = "start-failed",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, TestContext.Current.CancellationToken);

        result["ok"]!.GetValue<bool>().Should().BeFalse();
        ErrorCode(result).Should().Be("START_FAILED");
        result["error"]!["message"]!.GetValue<string>().Should().Contain("keinen lokalen Klonpfad");
        result["result"].Should().BeNull("kein alreadyActive-Erfolgsergebnis bei einem echten Startfehler");
    }

    /// <summary>Das Aktivierungsrennen in der anderen Richtung: Der Start wirft generisch, die Ausführung
    /// läuft aber tatsächlich — nur dann ist alreadyActive die ehrliche Klassifikation.</summary>
    [Fact]
    public async Task StartCli_InvalidOperationWhileActuallyRunning_ReturnsAlreadyActive()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        var repository = await harness.AddRepositoryAsync(projectId);
        workItem.GitRepositoryId = repository.Id;
        await harness.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        harness.Execution.StartException = new InvalidOperationException("beliebiger Startfehler");
        harness.Execution.StartExceptionWhileRunning = true;

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_cli", new JsonObject
        {
            ["requestId"] = "race-active",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, TestContext.Current.CancellationToken);

        result["ok"]!.GetValue<bool>().Should().BeTrue();
        result["result"]!["state"]!.GetValue<string>().Should().Be("alreadyActive");
    }

    /// <summary>Das Typloch der Strict-Nachprüfung ist geschlossen: Erstauflösung erfolgreich, aber die
    /// strict erneut geprüfte Aktivierung scheitert typisiert — der MCP-Vertrag meldet PLUGIN_CONFIGURATION,
    /// nicht ALREADY_ACTIVE.</summary>
    [Fact]
    public async Task StartCli_StrictRevalidationFailure_ReturnsPluginConfigurationNotAlreadyActive()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var workItem = await harness.AddWorkItemAsync(projectId);
        var repository = await harness.AddRepositoryAsync(projectId);
        workItem.GitRepositoryId = repository.Id;
        await harness.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        harness.Execution.StartException = new PluginConfigurationException(
            "Die ausgewählte CLI 'claude' ist nicht mehr installiert oder aktiviert.",
            ["claude"]);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_cli", new JsonObject
        {
            ["requestId"] = "strict-race",
            ["workItemId"] = workItem.Id.ToString("N"),
        }, null, TestContext.Current.CancellationToken);

        result["ok"]!.GetValue<bool>().Should().BeFalse();
        ErrorCode(result).Should().Be("PLUGIN_CONFIGURATION");
        result["error"]!["retryable"]!.GetValue<bool>().Should().BeFalse();
    }

    /// <summary>start_issue_task legt die Aufgabe über den Providerpfad an, stößt die Ausführung an und
    /// dedupliziert eine zweite Anlage desselben Issues; die Idempotenzwiederholung liefert das gespeicherte Ergebnis.</summary>
    [Fact]
    public async Task StartIssueTask_CreatesStartsAndDeduplicates()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var plugin = CreateEventPlugin();
        plugin.As<IScmEventSource>()
            .Setup(x => x.ReadIssueAsync(It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Issue(42, "Issue-Titel", "Issue-Text", [], null, "https://github.com/owner/repo/issues/42"));
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        JsonObject Args(string requestId) => new()
        {
            ["requestId"] = requestId,
            ["repositoryNodeId"] = "owner/repo",
            ["issueNumber"] = 42,
        };

        var first = await harness.Service.ExecuteAsync(session, "start_issue_task", Args("it1"), null, ct);
        first["ok"]!.GetValue<bool>().Should().BeTrue();
        first["result"]!["created"]!.GetValue<bool>().Should().BeTrue();
        first["result"]!["deduplicated"]!.GetValue<bool>().Should().BeFalse();
        first["result"]!["started"]!.GetValue<bool>().Should().BeTrue();
        var workItemId = first["result"]!["workItemId"]!.GetValue<string>();
        harness.Execution.StartCalls.Should().Be(1);
        var storedItem = await harness.Db.WorkItems.SingleAsync(ct);
        storedItem.Title.Should().Be("Issue-Titel");
        storedItem.IssueReference.Should().NotBeNull();

        // Zweite Anlage desselben Issues mit neuer requestId: bestehende Aufgabe wird wiederverwendet.
        harness.Execution.Running.Clear();
        var second = await harness.Service.ExecuteAsync(session, "start_issue_task", Args("it2"), null, ct);
        second["ok"]!.GetValue<bool>().Should().BeTrue();
        second["result"]!["created"]!.GetValue<bool>().Should().BeFalse();
        second["result"]!["deduplicated"]!.GetValue<bool>().Should().BeTrue();
        second["result"]!["workItemId"]!.GetValue<string>().Should().Be(workItemId);
        (await harness.Db.WorkItems.CountAsync(ct)).Should().Be(1, "kein Doppelte-Anlage desselben Issues");

        // Idempotenzwiederholung der ersten Anfrage liefert die gespeicherte Antwort ohne erneute Ausführung.
        var startsBefore = harness.Execution.StartCalls;
        var replay = await harness.Service.ExecuteAsync(session, "start_issue_task", Args("it1"), null, ct);
        replay["result"]!["created"]!.GetValue<bool>().Should().BeTrue();
        harness.Execution.StartCalls.Should().Be(startsBefore);
    }

    /// <summary>Die neu erstellten Startwerkzeuge verwenden denselben PLUGIN_CONFIGURATION-Vertrag:
    /// Ein Plugin-Konfigurationsfehler bei start_issue_task wird weder als Erfolg noch als ALREADY_ACTIVE gemeldet.</summary>
    [Fact]
    public async Task StartIssueTask_PluginConfigurationFailure_ReturnsDistinctError()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var plugin = CreateEventPlugin();
        plugin.As<IScmEventSource>()
            .Setup(x => x.ReadIssueAsync(It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Issue(42, "Issue-Titel", "Issue-Text", [], null, "https://github.com/owner/repo/issues/42"));
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        harness.Execution.StartException = new PluginConfigurationException(
            "Keine ausführbare Entwicklungs-CLI konfiguriert.",
            ["missing-ai"]);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_issue_task", new JsonObject
        {
            ["requestId"] = "it-plugin-error",
            ["repositoryNodeId"] = "owner/repo",
            ["issueNumber"] = 42,
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("PLUGIN_CONFIGURATION");
        result["error"]!["details"]!["ignoredPluginPrefixes"]!.AsArray()
            .Select(x => x!.GetValue<string>()).Should().Equal("missing-ai");
    }

    /// <summary>start_pull_request_task verwendet denselben PLUGIN_CONFIGURATION-Vertrag:
    /// Ein Plugin-Konfigurationsfehler wird weder als Erfolg noch als ALREADY_ACTIVE gemeldet.</summary>
    [Fact]
    public async Task StartPullRequestTask_PluginConfigurationFailure_ReturnsDistinctError()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var pullRequest = new PullRequest(55, "PR-Titel", "https://github.com/owner/repo/pull/55", "feature/x",
            PullRequestProvider.GitHub, "owner/repo", null, "main", "abc", null, null, "refs/pull/55/head", "PR-Text");
        var plugin = CreateEventPlugin();
        plugin.As<IScmEventSource>()
            .Setup(x => x.ReadPullRequestAsync(It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(pullRequest);
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        harness.Execution.StartException = new PluginConfigurationException(
            "Keine ausführbare Entwicklungs-CLI konfiguriert.",
            ["missing-ai"]);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_pull_request_task", new JsonObject
        {
            ["requestId"] = "pr-plugin-error",
            ["repositoryNodeId"] = "owner/repo",
            ["pullRequestNumber"] = 55,
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("PLUGIN_CONFIGURATION");
    }

    /// <summary>start_security_issue_task verwendet denselben PLUGIN_CONFIGURATION-Vertrag:
    /// Ein Plugin-Konfigurationsfehler wird weder als Erfolg noch als ALREADY_ACTIVE gemeldet.</summary>
    [Fact]
    public async Task StartSecurityIssueTask_PluginConfigurationFailure_ReturnsDistinctError()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var alert = new ScmAlert(7, "dependabot:owner/repo/7", ScmAlertType.CodeScanning, "SQL-Injection",
            "Beschreibung", "https://github.com/owner/repo/security/code-scanning/7",
            "high", "open", "codeql", "cs/sql-injection", "SQL injection", "src/DB.cs", 42);
        var plugin = CreateEventPlugin();
        plugin.As<IScmAlertProvider>()
            .Setup(x => x.GetAlertsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([alert]);
        plugin.As<IIssueCreateProvider>()
            .Setup(x => x.CanCreateIssueAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        plugin.As<IIssueCreateProvider>()
            .Setup(x => x.CreateIssueAsync(It.IsAny<string>(), It.IsAny<IssueCreateRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(IssueCreateResult.Success(new Issue(100, "t", "b", [], null, "https://github.com/owner/repo/issues/100")));
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        harness.Execution.StartException = new PluginConfigurationException(
            "Keine ausführbare Entwicklungs-CLI konfiguriert.",
            ["missing-ai"]);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_security_issue_task", new JsonObject
        {
            ["requestId"] = "sec-plugin-error",
            ["repositoryNodeId"] = "owner/repo",
            ["alertNumber"] = 7,
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("PLUGIN_CONFIGURATION");
    }

    /// <summary>Ein Issue, das beim Provider nicht existiert, liefert NOT_FOUND; ein nicht zum Projekt
    /// gehörender repositoryNodeId ebenfalls.</summary>
    [Fact]
    public async Task StartIssueTask_UnknownReferences_ReturnNotFound()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var plugin = CreateEventPlugin();
        plugin.As<IScmEventSource>()
            .Setup(x => x.ReadIssueAsync(It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Issue?)null);
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var missingIssue = await harness.Service.ExecuteAsync(session, "start_issue_task", new JsonObject
        {
            ["requestId"] = "nf1",
            ["repositoryNodeId"] = "owner/repo",
            ["issueNumber"] = 999,
        }, null, ct);
        ErrorCode(missingIssue).Should().Be("NOT_FOUND");

        var foreignRepository = await harness.Service.ExecuteAsync(session, "start_issue_task", new JsonObject
        {
            ["requestId"] = "nf2",
            ["repositoryNodeId"] = "anderer/owner",
            ["issueNumber"] = 42,
        }, null, ct);
        ErrorCode(foreignRepository).Should().Be("NOT_FOUND");
    }

    /// <summary>Ein konfliktbehaftetes Repository (unklare Plugin-Zuordnung) wird fail-closed
    /// mit PROJECT_CONFLICT abgelehnt.</summary>
    [Fact]
    public async Task StartIssueTask_ConflictedRepository_ReturnsProjectConflict()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId, uniquenessConflict: true);
        harness.PluginManager.ScmPlugins.Add(CreateEventPlugin().Object);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_issue_task", new JsonObject
        {
            ["requestId"] = "pc1",
            ["repositoryNodeId"] = "owner/repo",
            ["issueNumber"] = 42,
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("PROJECT_CONFLICT");
    }

    /// <summary>Bei bereits laufender Ausführung der wiederverwendeten Aufgabe liefert start_issue_task
    /// den stabilen Fehlercode ALREADY_ACTIVE im dokumentierten Fehlerformat.</summary>
    [Fact]
    public async Task StartIssueTask_ExecutionAlreadyRunning_ReturnsAlreadyActiveError()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var plugin = CreateEventPlugin();
        plugin.As<IScmEventSource>()
            .Setup(x => x.ReadIssueAsync(It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Issue(42, "Titel", "Text", [], null, null));
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var first = await harness.Service.ExecuteAsync(session, "start_issue_task", new JsonObject
        {
            ["requestId"] = "aa1",
            ["repositoryNodeId"] = "owner/repo",
            ["issueNumber"] = 42,
        }, null, ct);
        first["ok"]!.GetValue<bool>().Should().BeTrue();
        // Der Fake-Gateway markiert die Aufgabe nach dem Start als laufend.

        var second = await harness.Service.ExecuteAsync(session, "start_issue_task", new JsonObject
        {
            ["requestId"] = "aa2",
            ["repositoryNodeId"] = "owner/repo",
            ["issueNumber"] = 42,
        }, null, ct);
        ErrorCode(second).Should().Be("ALREADY_ACTIVE");
        second["error"]!["retryable"]!.GetValue<bool>().Should().BeFalse();
    }

    /// <summary>Aus dem normalisierten Dependabot-Ereignis entsteht über start_security_issue_task
    /// dieselbe Aufgaben-/Issue-Struktur wie über den manuellen Konvertierungspfad: identische
    /// Issue-Anfragewerte (AlertIssueCreateMapping), Aufgabenart Alert, Alert- und Issue-Referenz
    /// mit kanonischem SourceKey. Duplikate werden über den SourceKey wiederverwendet; unbekannte
    /// Alerts liefern NOT_FOUND; fehlende Plugin-Fähigkeiten VALIDATION_FAILED.</summary>
    [Fact]
    public async Task StartSecurityIssueTask_DependabotEvent_MatchesManualPath()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var repository = await harness.AddRepositoryAsync(projectId);
        var ct = TestContext.Current.CancellationToken;
        var alert = new ScmAlert(7, "dependabot:owner/repo/7", ScmAlertType.CodeScanning, "SQL-Injection",
            "Beschreibung des Alerts", "https://github.com/owner/repo/security/code-scanning/7",
            "high", "open", "codeql", "cs/sql-injection", "SQL injection", "src/DB.cs", 42);

        // Normalisiertes Dependabot-Ereignis im projektbezogenen Ereignisspeicher: die
        // repositoryNodeId wird daraus aufgelöst (nodeId ↔ numericId des Repository-Stammobjekts).
        harness.Db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            LocalSequence = 1,
            EventKey = "dependabot-7",
            EventType = "dependabot_alert",
            Kind = "security",
            NormalizedPayload = """{"kind":"dependabot_alert","repository":{"nodeId":"R_alert_node","numericId":"12345","fullName":"owner/repo"},"alert":{"number":7}}""",
            OccurredUtc = DateTimeOffset.UtcNow,
            IngestedUtc = DateTimeOffset.UtcNow,
            Status = ProjectOrchestrationEventStatus.Pending,
        });
        await harness.Db.SaveChangesAsync(ct);

        IssueCreateRequest? capturedRequest = null;
        var plugin = CreateEventPlugin();
        plugin.As<IScmAlertProvider>()
            .Setup(x => x.GetAlertsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([alert]);
        plugin.As<IIssueCreateProvider>()
            .Setup(x => x.CanCreateIssueAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        plugin.As<IIssueCreateProvider>()
            .Setup(x => x.CreateIssueAsync(It.IsAny<string>(), It.IsAny<IssueCreateRequest>(), It.IsAny<CancellationToken>()))
            .Returns((string _, IssueCreateRequest request, CancellationToken _) =>
            {
                capturedRequest = request;
                return Task.FromResult(IssueCreateResult.Success(new Issue(100, request.Title, request.Body, [], null, "https://github.com/owner/repo/issues/100")));
            });
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var session = harness.Session(projectId);

        var result = await harness.Service.ExecuteAsync(session, "start_security_issue_task", new JsonObject
        {
            ["requestId"] = "sec1",
            ["repositoryNodeId"] = "R_alert_node",
            ["alertNumber"] = 7,
        }, null, ct);

        result["ok"]!.GetValue<bool>().Should().BeTrue("fehlerfrei erwartet, war: " + result.ToJsonString());
        result["result"]!["created"]!.GetValue<bool>().Should().BeTrue();
        result["result"]!["started"]!.GetValue<bool>().Should().BeTrue();

        // Dieselbe Issue-Anfragestruktur wie im manuellen Pfad (ProjectDetailViewModel → AlertIssueCreateMapping).
        var expected = AlertIssueCreateMapping.BuildIssueCreateRequest(alert);
        capturedRequest.Should().NotBeNull();
        capturedRequest!.Title.Should().Be(expected.Title);
        capturedRequest.Body.Should().Be(expected.Body);

        // Dieselbe Aufgabenstruktur wie der manuelle Pfad über CreateFromAlertAsync.
        var workItem = await harness.Db.WorkItems
            .Include(x => x.AlertReference)
            .Include(x => x.IssueReference)
            .SingleAsync(ct);
        workItem.Kind.Should().Be(WorkItemKind.Alert);
        workItem.GitRepositoryId.Should().Be(repository.Id);
        workItem.AlertReference.Should().NotBeNull();
        workItem.AlertReference!.SourceKey.Should().Be(alert.SourceKey);
        workItem.AlertReference.AlertNumber.Should().Be(7);
        workItem.IssueReference.Should().NotBeNull();
        workItem.IssueReference!.IssueNumber.Should().Be(100);

        // Paritätsprobe: der manuelle Servicepfad erzeugt für dieselben Eingaben eine strukturell
        // identische Aufgabe (Art, Referenztypen, Titel-/Textübernahme).
        var manualProjectId = await harness.AddProjectAsync("Manuell");
        var manual = await harness.WorkItems.CreateFromAlertAsync(
            manualProjectId, new ScmAlert(8, "dependabot:owner/repo/8", alert.AlertType, alert.Title, alert.Description,
                alert.AlertUrl, alert.Severity, alert.State, alert.ToolName, alert.RuleId, alert.RuleName, alert.FilePath, alert.StartLine),
            new Issue(101, expected.Title, expected.Body, [], null, null),
            repository.Id, repository.PluginType, repository.RepositoryUrl, ct);
        manual.Kind.Should().Be(workItem.Kind);
        manual.Title.Should().Be(workItem.Title);
        (manual.AlertReference is not null).Should().Be(workItem.AlertReference is not null);
        (manual.IssueReference is not null).Should().Be(workItem.IssueReference is not null);

        // Duplikatfall: erneuter Aufruf mit neuer requestId erzeugt weder Aufgabe noch Issue erneut.
        harness.Execution.Running.Clear();
        var createCalls = 0;
        plugin.As<IIssueCreateProvider>().Setup(x => x.CreateIssueAsync(It.IsAny<string>(), It.IsAny<IssueCreateRequest>(), It.IsAny<CancellationToken>()))
            .Returns(() => { createCalls++; return Task.FromResult(IssueCreateResult.Success(new Issue(100, "x", "y", [], null, null))); });
        var duplicate = await harness.Service.ExecuteAsync(session, "start_security_issue_task", new JsonObject
        {
            ["requestId"] = "sec2",
            ["repositoryNodeId"] = "R_alert_node",
            ["alertNumber"] = 7,
        }, null, ct);
        duplicate["ok"]!.GetValue<bool>().Should().BeTrue();
        duplicate["result"]!["deduplicated"]!.GetValue<bool>().Should().BeTrue();
        duplicate["result"]!["created"]!.GetValue<bool>().Should().BeFalse();
        createCalls.Should().Be(0, "Duplikate über den Alert-SourceKey legen kein zweites Provider-Issue an");
        (await harness.Db.WorkItems.CountAsync(x => x.ProjectId == projectId, ct)).Should().Be(1);

        // Fehlerfall: unbekannte Alert-Nummer → NOT_FOUND.
        var missing = await harness.Service.ExecuteAsync(session, "start_security_issue_task", new JsonObject
        {
            ["requestId"] = "sec3",
            ["repositoryNodeId"] = "R_alert_node",
            ["alertNumber"] = 999,
        }, null, ct);
        ErrorCode(missing).Should().Be("NOT_FOUND");
    }

    /// <summary>Ein Plugin ohne Issue-Anlagefähigkeit wird im Security-Pfad mit VALIDATION_FAILED abgelehnt.</summary>
    [Fact]
    public async Task StartSecurityIssueTask_WithoutIssueCreateCapability_ReturnsValidationFailed()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var alert = new ScmAlert(7, "key-7", ScmAlertType.CodeScanning, "T", null, null, null, null, null, null, null, null, null);
        var plugin = CreateEventPlugin();
        plugin.As<IScmAlertProvider>()
            .Setup(x => x.GetAlertsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([alert]);
        // Bewusst kein IIssueCreateProvider-Setup: Moq liefert für nicht eingerichtete
        // Zusatzschnittstellen keine Instanz — der Cast schlägt wie im Produktivpfad fehl.
        harness.PluginManager.ScmPlugins.Add(plugin.Object);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_security_issue_task", new JsonObject
        {
            ["requestId"] = "secx",
            ["repositoryNodeId"] = "owner/repo",
            ["alertNumber"] = 7,
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("VALIDATION_FAILED");
    }

    /// <summary>start_pull_request_task legt die Aufgabe aus den Provider-PR-Daten an, stößt die Ausführung an
    /// und dedupliziert den wiederholten Start desselben Pull Requests.</summary>
    [Fact]
    public async Task StartPullRequestTask_CreatesAndDeduplicates()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var pullRequest = new PullRequest(55, "PR-Titel", "https://github.com/owner/repo/pull/55", "feature/x",
            PullRequestProvider.GitHub, "owner/repo", null, "main", "abc", null, null, "refs/pull/55/head", "PR-Text");
        var plugin = CreateEventPlugin();
        plugin.As<IScmEventSource>()
            .Setup(x => x.ReadPullRequestAsync(It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(pullRequest);
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var first = await harness.Service.ExecuteAsync(session, "start_pull_request_task", new JsonObject
        {
            ["requestId"] = "pr1",
            ["repositoryNodeId"] = "owner/repo",
            ["pullRequestNumber"] = 55,
        }, null, ct);
        first["ok"]!.GetValue<bool>().Should().BeTrue("war: " + first.ToJsonString());
        first["result"]!["created"]!.GetValue<bool>().Should().BeTrue();
        first["result"]!["started"]!.GetValue<bool>().Should().BeTrue();
        var workItemId = first["result"]!["workItemId"]!.GetValue<string>();
        var stored = await harness.Db.WorkItems.Include(x => x.PullRequests).SingleAsync(ct);
        stored.PullRequests.Should().ContainSingle();
        stored.PullRequests[0].PullRequestNumber.Should().Be(55);

        harness.Execution.Running.Clear();
        var second = await harness.Service.ExecuteAsync(session, "start_pull_request_task", new JsonObject
        {
            ["requestId"] = "pr2",
            ["repositoryNodeId"] = "owner/repo",
            ["pullRequestNumber"] = 55,
        }, null, ct);
        second["ok"]!.GetValue<bool>().Should().BeTrue();
        second["result"]!["deduplicated"]!.GetValue<bool>().Should().BeTrue();
        second["result"]!["workItemId"]!.GetValue<string>().Should().Be(workItemId);
        (await harness.Db.WorkItems.CountAsync(ct)).Should().Be(1);

        // Fehlerfall: unbekannter PR → NOT_FOUND.
        plugin.As<IScmEventSource>()
            .Setup(x => x.ReadPullRequestAsync(It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PullRequest?)null);
        var missing = await harness.Service.ExecuteAsync(session, "start_pull_request_task", new JsonObject
        {
            ["requestId"] = "pr3",
            ["repositoryNodeId"] = "owner/repo",
            ["pullRequestNumber"] = 77,
        }, null, ct);
        ErrorCode(missing).Should().Be("NOT_FOUND");
    }

    /// <summary>Provider-Auslesefehler im Startpfad werden als retrybarer INTERNAL_ERROR beobachtbar.</summary>
    [Fact]
    public async Task StartIssueTask_ProviderFailure_ReturnsInternalError()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var plugin = CreateEventPlugin();
        plugin.As<IScmEventSource>()
            .Setup(x => x.ReadIssueAsync(It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Provider nicht erreichbar"));
        harness.PluginManager.ScmPlugins.Add(plugin.Object);

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "start_issue_task", new JsonObject
        {
            ["requestId"] = "err1",
            ["repositoryNodeId"] = "owner/repo",
            ["issueNumber"] = 42,
        }, null, TestContext.Current.CancellationToken);

        ErrorCode(result).Should().Be("INTERNAL_ERROR");
        result["error"]!["retryable"]!.GetValue<bool>().Should().BeTrue();
    }

    // ---------- Abweichung 7: Kennungsgrenze ----------

    /// <summary>Eine requestId über 128 Zeichen wird als VALIDATION_FAILED abgelehnt;
    /// genau 128 Zeichen sind zulässig.</summary>
    [Fact]
    public async Task RequestId_Over128Characters_Rejected()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var ct = TestContext.Current.CancellationToken;

        var tooLong = await harness.Service.ExecuteAsync(harness.Session(projectId), "set_project_pause", new JsonObject
        {
            ["requestId"] = new string('r', 129),
            ["paused"] = true,
        }, null, ct);
        ErrorCode(tooLong).Should().Be("VALIDATION_FAILED");

        var exact = await harness.Service.ExecuteAsync(harness.Session(projectId), "set_project_pause", new JsonObject
        {
            ["requestId"] = new string('r', 128),
            ["paused"] = true,
        }, null, ct);
        exact["ok"]!.GetValue<bool>().Should().BeTrue();
    }

    // ---------- SCM-Schreibwerkzeuge ----------

    /// <summary>Registriert ein Ereignis-Plugin mit Antwort- und Zuweisungsfähigkeit und liefert
    /// die aufgefangenen Antwortanfragen zur fachlichen Prüfung zurück.</summary>
    private static (Mock<IGitPlugin> Plugin, List<ScmResponseRequest> Requests, List<ScmEventReference> Assignments) CreateWriteCapablePlugin(
        Func<ScmResponseRequest, ScmResponseResult>? responseFactory = null)
    {
        var plugin = CreateEventPlugin();
        var requests = new List<ScmResponseRequest>();
        plugin.As<IScmEventResponder>()
            .Setup(x => x.ExecuteResponseAsync(It.IsAny<ScmResponseRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ScmResponseRequest request, CancellationToken _) =>
            {
                requests.Add(request);
                return responseFactory?.Invoke(request) ?? new ScmResponseResult("remote-1", "https://github.com/owner/repo/issues/42#issuecomment-1");
            });
        var assignments = new List<ScmEventReference>();
        plugin.As<IScmIssueAssignmentWriter>()
            .Setup(x => x.AssignViewerToIssueAsync(It.IsAny<ScmEventReference>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ScmEventReference reference, CancellationToken _) =>
            {
                assignments.Add(reference);
                return new ScmResponseResult("issue-node-1", "https://github.com/owner/repo/issues/42");
            });
        return (plugin, requests, assignments);
    }

    private static JsonObject CommentArgs(string requestId, bool confirm = false, string? confirmationId = null) => new()
    {
        ["requestId"] = requestId,
        ["repositoryNodeId"] = "owner/repo",
        ["referenceKind"] = "issue",
        ["number"] = 42,
        ["body"] = "Kommentartext",
        ["confirm"] = confirm,
        ["confirmationId"] = confirmationId,
    };

    /// <summary>comment_add läuft über die zweiphasige Bestätigungsschranke: Die erste Anfrage
    /// schreibt nichts, die bestätigte Folgeanfrage führt genau einen Provider-Schreibvorgang mit
    /// deterministischer Aktions-ID, korrekter Referenz und Marker-tragendem Text aus; die
    /// Idempotenzwiederholung schreibt nicht erneut.</summary>
    [Fact]
    public async Task CommentAdd_ConfirmationFlow_WritesOnceWithDeterministicAction()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var (plugin, requests, _) = CreateWriteCapablePlugin();
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var challenge = await harness.Service.ExecuteAsync(session, "comment_add", CommentArgs("c1"), null, ct);
        ErrorCode(challenge).Should().Be("CONFIRMATION_REQUIRED");
        requests.Should().BeEmpty("die Challenge darf keinen öffentlichen Schreibvorgang auslösen");
        var confirmationId = challenge["error"]!["details"]!["confirmationId"]!.GetValue<string>();

        var confirmed = await harness.Service.ExecuteAsync(session, "comment_add", CommentArgs("c2", confirm: true, confirmationId), null, ct);
        confirmed["ok"]!.GetValue<bool>().Should().BeTrue();
        confirmed["result"]!["written"]!.GetValue<bool>().Should().BeTrue();
        confirmed["result"]!["alreadyExisted"]!.GetValue<bool>().Should().BeFalse();
        requests.Should().HaveCount(1);
        var request = requests[0];
        request.Kind.Should().Be(ScmResponseKind.Comment);
        request.Body.Should().Be("Kommentartext");
        request.Reference.Kind.Should().Be(ScmReferenceKind.Issue);
        request.Reference.Number.Should().Be(42);
        request.ActionId.Should().StartWith("mcp-");
        request.ActionId.Should().MatchRegex(@"\Amcp-[0-9a-f]{64}\z", "die Aktions-ID ist der kanonische Nutzlast-Hash");

        // Idempotenzwiederholung desselben bestätigten Aufrufs: gespeicherte Antwort, kein Zweitschreiben.
        var replay = await harness.Service.ExecuteAsync(session, "comment_add", CommentArgs("c2", confirm: true, confirmationId), null, ct);
        replay["ok"]!.GetValue<bool>().Should().BeTrue();
        requests.Should().HaveCount(1);
    }

    /// <summary>Eine Bestätigung bindet an die exakte Nutzlast: Ein veränderter Kommentartext wird
    /// mit CONFIRMATION_INVALID zurückgewiesen und löst keinen Schreibvorgang aus.</summary>
    [Fact]
    public async Task CommentAdd_PayloadMismatch_RejectesConfirmedWrite()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var (plugin, requests, _) = CreateWriteCapablePlugin();
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var challenge = await harness.Service.ExecuteAsync(session, "comment_add", CommentArgs("cm1"), null, ct);
        var confirmationId = challenge["error"]!["details"]!["confirmationId"]!.GetValue<string>();
        var tampered = CommentArgs("cm2", confirm: true, confirmationId);
        tampered["body"] = "veränderter Text";
        var result = await harness.Service.ExecuteAsync(session, "comment_add", tampered, null, ct);

        ErrorCode(result).Should().Be("CONFIRMATION_INVALID");
        requests.Should().BeEmpty();
    }

    /// <summary>Die Ereigniskontext-Sperren gelten für alle SCM-Schreibwerkzeuge und das Ledger:
    /// Zwischenprompt-Sessions, deaktivierte Orchestrierung und pausierte Projekte schreiben nichts.</summary>
    [Fact]
    public async Task ScmWriteTools_Gating_EnforcedBeforeAnyWrite()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var (plugin, requests, _) = CreateWriteCapablePlugin();
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var ct = TestContext.Current.CancellationToken;

        // Zwischenprompt-Session: keine regelwerkverankerte Ereignisbearbeitung.
        var promptOnly = await harness.Service.ExecuteAsync(
            harness.Session(projectId, userPromptOnly: true), "comment_add", CommentArgs("g1"), null, ct);
        ErrorCode(promptOnly).Should().Be("ORCHESTRATION_SESSION_NOT_GOVERNED");

        // Deaktivierte smarte Orchestrierung.
        var project = await harness.Db.Projects.FirstAsync(x => x.Id == projectId, ct);
        project.SmartOrchestrationEnabled = false;
        await harness.Db.SaveChangesAsync(ct);
        var disabled = await harness.Service.ExecuteAsync(harness.Session(projectId), "comment_add", CommentArgs("g2"), null, ct);
        ErrorCode(disabled).Should().Be("ORCHESTRATION_DISABLED");
        project.SmartOrchestrationEnabled = true;
        await harness.Db.SaveChangesAsync(ct);

        // Pausierte Orchestrierung.
        var orchestration = new ProjectOrchestrationService(harness.Db, NullLogger<ProjectOrchestrationService>.Instance);
        await orchestration.SetPausedAsync(projectId, true, null, ct);
        var paused = await harness.Service.ExecuteAsync(harness.Session(projectId), "comment_add", CommentArgs("g3"), null, ct);
        ErrorCode(paused).Should().Be("PAUSED");

        requests.Should().BeEmpty();
    }

    /// <summary>issue_body_update validiert die positive Issue-Nummer lokal: 0 und negative Werte
    /// erzeugen weder eine Bestätigung noch einen Provideraufruf.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-7)]
    public async Task IssueBodyUpdate_NonPositiveIssueNumber_ValidationFailedBeforeConfirmation(int issueNumber)
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var (plugin, requests, _) = CreateWriteCapablePlugin();
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var ct = TestContext.Current.CancellationToken;

        var result = await harness.Service.ExecuteAsync(harness.Session(projectId), "issue_body_update", new JsonObject
        {
            ["requestId"] = "invalid-number",
            ["repositoryNodeId"] = "owner/repo",
            ["issueNumber"] = issueNumber,
            ["body"] = "Neue Beschreibung",
        }, null, ct);

        ErrorCode(result).Should().Be("VALIDATION_FAILED");
        requests.Should().BeEmpty();
        (await harness.Db.OrchestrationMcpConfirmations.CountAsync(ct)).Should().Be(0,
            "fachlich ungültige Aufrufe dürfen keine Bestätigungsphase eröffnen");
    }

    /// <summary>Die Audit-Kopie kürzt große body-Nutzlasten auf 2000 Zeichen inklusive
    /// Trunkierungsmarkierung, statt die Auditzeile bis zur Transportgrenze wachsen zu lassen.</summary>
    [Fact]
    public async Task CommentAdd_LargeBody_AuditTruncatesBodyWithMarker()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var (plugin, requests, _) = CreateWriteCapablePlugin();
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var ct = TestContext.Current.CancellationToken;
        var arguments = CommentArgs("audit-large-body");
        arguments["body"] = new string('x', 2000) + "EINDEUTIGES-ENDE";

        var challenge = await harness.Service.ExecuteAsync(harness.Session(projectId), "comment_add", arguments, null, ct);

        ErrorCode(challenge).Should().Be("CONFIRMATION_REQUIRED");
        requests.Should().BeEmpty();
        var entry = await harness.Db.ProjectOrchestrationAuditEntries.SingleAsync(x => x.ToolName == "comment_add", ct);
        var parameters = JsonNode.Parse(entry.RedactedParameters!)!.AsObject();
        var auditedBody = parameters["body"]!.GetValue<string>();
        auditedBody.Length.Should().Be(2000);
        auditedBody.Should().EndWith("[…gekürzt]");
        auditedBody.Should().NotContain("EINDEUTIGES-ENDE");
    }

    /// <summary>Eine einmalige Bestätigung wird bei pausierter Orchestrierung nicht verbrannt:
    /// Dieselbe Bestätigung kann nach Aufheben der Pause mit neuer requestId erneut zur
    /// tatsächlichen Ausführung verwendet werden.</summary>
    [Fact]
    public async Task CommentAdd_ConfirmedWhilePaused_DoesNotConsumeConfirmation()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var (plugin, requests, _) = CreateWriteCapablePlugin();
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        var challenge = await harness.Service.ExecuteAsync(session, "comment_add", CommentArgs("pause-c1"), null, ct);
        ErrorCode(challenge).Should().Be("CONFIRMATION_REQUIRED");
        var confirmationId = challenge["error"]!["details"]!["confirmationId"]!.GetValue<string>();
        var confirmation = await harness.Db.OrchestrationMcpConfirmations.SingleAsync(ct);

        var orchestration = new ProjectOrchestrationService(harness.Db, NullLogger<ProjectOrchestrationService>.Instance);
        await orchestration.SetPausedAsync(projectId, true, null, ct);
        var paused = await harness.Service.ExecuteAsync(session, "comment_add",
            CommentArgs("pause-c2", confirm: true, confirmationId), null, ct);

        ErrorCode(paused).Should().Be("PAUSED");
        requests.Should().BeEmpty();
        confirmation.ConsumedUtc.Should().BeNull("die Pause liegt vor dem Ausführungspunkt und darf die Bestätigung nicht verbrauchen");

        await orchestration.SetPausedAsync(projectId, false, null, ct);
        var executed = await harness.Service.ExecuteAsync(session, "comment_add",
            CommentArgs("pause-c3", confirm: true, confirmationId), null, ct);

        executed["ok"]!.GetValue<bool>().Should().BeTrue();
        requests.Should().ContainSingle();
        confirmation.ConsumedUtc.Should().NotBeNull();
    }

    /// <summary>reaction_add benötigt keine Bestätigung: Die zustandsbasiert idempotente Reaktion
    /// auf die Referenzbeschreibung wird unmittelbar ausgeführt; Kommentarziele werden über die
    /// ingestierten normalisierten Ereignisse auf die numerische Provider-Kennung aufgelöst.</summary>
    [Fact]
    public async Task ReactionAdd_DescriptionAndCommentTarget_ExecuteWithoutConfirmation()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var (plugin, requests, _) = CreateWriteCapablePlugin();
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;
        harness.Db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            LocalSequence = 1,
            EventKey = "k1",
            EventType = "test",
            Kind = "test",
            NormalizedPayload = """{"kind":"issueCommentAdded","contentNodeId":"IC_node_1","contentDatabaseId":987654}""",
            OccurredUtc = DateTimeOffset.UtcNow,
            IngestedUtc = DateTimeOffset.UtcNow,
            Status = ProjectOrchestrationEventStatus.Pending,
        });
        await harness.Db.SaveChangesAsync(ct);

        var description = await harness.Service.ExecuteAsync(session, "reaction_add", new JsonObject
        {
            ["requestId"] = "r1",
            ["repositoryNodeId"] = "owner/repo",
            ["referenceKind"] = "issue",
            ["number"] = 42,
            ["reaction"] = "+1",
        }, null, ct);
        description["ok"]!.GetValue<bool>().Should().BeTrue("Reaktionen sind ohne Bestätigungsschranke ausführbar");
        requests.Should().HaveCount(1);
        requests[0].ContentKind.Should().Be(ScmContentKind.Description);
        requests[0].Reaction.Should().Be("+1");

        var comment = await harness.Service.ExecuteAsync(session, "reaction_add", new JsonObject
        {
            ["requestId"] = "r2",
            ["repositoryNodeId"] = "owner/repo",
            ["referenceKind"] = "issue",
            ["number"] = 42,
            ["reaction"] = "eyes",
            ["targetKind"] = "issueComment",
            ["targetNodeId"] = "IC_node_1",
        }, null, ct);
        comment["ok"]!.GetValue<bool>().Should().BeTrue();
        requests.Should().HaveCount(2);
        requests[1].ContentKind.Should().Be(ScmContentKind.IssueComment);
        requests[1].RemoteCommentId.Should().Be("987654", "die numerische Provider-Kennung stammt aus der ingestierten Ereignisnutzlast");

        // Unbekanntes Kommentarziel: ehrliches NOT_FOUND statt eines Schreibens auf ein falsches Ziel.
        var unknown = await harness.Service.ExecuteAsync(session, "reaction_add", new JsonObject
        {
            ["requestId"] = "r3",
            ["repositoryNodeId"] = "owner/repo",
            ["referenceKind"] = "issue",
            ["number"] = 42,
            ["reaction"] = "eyes",
            ["targetKind"] = "issueComment",
            ["targetNodeId"] = "unbekannt",
        }, null, ct);
        ErrorCode(unknown).Should().Be("NOT_FOUND");
        requests.Should().HaveCount(2);

        // Ungültige targetKind-Werte sind VALIDATION_FAILED.
        var invalid = await harness.Service.ExecuteAsync(session, "reaction_add", new JsonObject
        {
            ["requestId"] = "r4",
            ["repositoryNodeId"] = "owner/repo",
            ["referenceKind"] = "issue",
            ["number"] = 42,
            ["reaction"] = "eyes",
            ["targetKind"] = "quatsch",
            ["targetNodeId"] = "IC_node_1",
        }, null, ct);
        ErrorCode(invalid).Should().Be("VALIDATION_FAILED");
    }

    /// <summary>issue_body_update ersetzt die Beschreibung über den bestätigten Antwortvertrag;
    /// issue_assign weist das Ereigniskonto über die Plugin-Fähigkeit zu. Fehlt die Fähigkeit,
    /// ist das VALIDATION_FAILED — die fachliche Prüfung greift vor der Bestätigungsschranke.</summary>
    [Fact]
    public async Task IssueBodyUpdateAndAssign_ConfirmedFlow_ExecuteProviderCapability()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var (plugin, requests, assignments) = CreateWriteCapablePlugin();
        harness.PluginManager.ScmPlugins.Add(plugin.Object);
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        JsonObject BodyArgs(string requestId, bool confirm = false, string? confirmationId = null) => new()
        {
            ["requestId"] = requestId,
            ["repositoryNodeId"] = "owner/repo",
            ["issueNumber"] = 42,
            ["body"] = "Neue Beschreibung",
            ["confirm"] = confirm,
            ["confirmationId"] = confirmationId,
        };
        var bodyChallenge = await harness.Service.ExecuteAsync(session, "issue_body_update", BodyArgs("b1"), null, ct);
        ErrorCode(bodyChallenge).Should().Be("CONFIRMATION_REQUIRED");
        var bodyConfirmation = bodyChallenge["error"]!["details"]!["confirmationId"]!.GetValue<string>();
        var bodyResult = await harness.Service.ExecuteAsync(session, "issue_body_update",
            BodyArgs("b2", confirm: true, bodyConfirmation), null, ct);
        bodyResult["ok"]!.GetValue<bool>().Should().BeTrue();
        requests.Should().ContainSingle();
        requests[0].Kind.Should().Be(ScmResponseKind.IssueBodyUpdate);
        requests[0].Body.Should().Be("Neue Beschreibung");
        requests[0].Reference.Kind.Should().Be(ScmReferenceKind.Issue);

        JsonObject AssignArgs(string requestId, bool confirm = false, string? confirmationId = null) => new()
        {
            ["requestId"] = requestId,
            ["repositoryNodeId"] = "owner/repo",
            ["issueNumber"] = 42,
            ["confirm"] = confirm,
            ["confirmationId"] = confirmationId,
        };
        var assignChallenge = await harness.Service.ExecuteAsync(session, "issue_assign", AssignArgs("a1"), null, ct);
        ErrorCode(assignChallenge).Should().Be("CONFIRMATION_REQUIRED");
        assignments.Should().BeEmpty();
        var assignConfirmation = assignChallenge["error"]!["details"]!["confirmationId"]!.GetValue<string>();
        var assignResult = await harness.Service.ExecuteAsync(session, "issue_assign",
            AssignArgs("a2", confirm: true, assignConfirmation), null, ct);
        assignResult["ok"]!.GetValue<bool>().Should().BeTrue();
        assignments.Should().ContainSingle();
        assignments[0].Kind.Should().Be(ScmReferenceKind.Issue);
        assignments[0].Number.Should().Be(42);

        // Plugin ohne Fähigkeiten: VALIDATION_FAILED bereits ohne erzeugte Bestätigung.
        var plainPlugin = CreateEventPlugin();
        harness.PluginManager.ScmPlugins.Clear();
        harness.PluginManager.ScmPlugins.Add(plainPlugin.Object);
        var incapable = await harness.Service.ExecuteAsync(session, "issue_assign", AssignArgs("a3"), null, ct);
        ErrorCode(incapable).Should().Be("VALIDATION_FAILED");
    }

    /// <summary>Typisierte Providerfehler werden mit ehrlicher Wiederholbarkeit abgebildet:
    /// Berechtigungsfehler sind nicht wiederholbar, Ratelimits schon; die AlreadyExisted-Meldung
    /// des Providers wird als idempotenter Erfolg durchgereicht.</summary>
    [Fact]
    public async Task ScmWrite_ProviderFailuresAndReconcile_MapToHonestResults()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        await harness.AddRepositoryAsync(projectId);
        var ct = TestContext.Current.CancellationToken;

        var permissionPlugin = CreateEventPlugin();
        permissionPlugin.As<IScmEventResponder>()
            .Setup(x => x.ExecuteResponseAsync(It.IsAny<ScmResponseRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ScmProviderException(ScmProviderFailureKind.Permission, "GitHub-Schreibberechtigung fehlt."));
        harness.PluginManager.ScmPlugins.Add(permissionPlugin.Object);
        // reaction_add ohne Bestätigungsfluss isoliert die Fehlerabbildung.
        JsonObject ReactionArgs(string requestId) => new()
        {
            ["requestId"] = requestId,
            ["repositoryNodeId"] = "owner/repo",
            ["referenceKind"] = "issue",
            ["number"] = 42,
            ["reaction"] = "+1",
        };
        var permission = await harness.Service.ExecuteAsync(harness.Session(projectId), "reaction_add", ReactionArgs("pf1"), null, ct);
        ErrorCode(permission).Should().Be("SCM_PERMISSION_DENIED");
        permission["error"]!["retryable"]!.GetValue<bool>().Should().BeFalse();

        permissionPlugin.As<IScmEventResponder>()
            .Setup(x => x.ExecuteResponseAsync(It.IsAny<ScmResponseRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ScmProviderException(ScmProviderFailureKind.RateLimit, "Ratelimit", DateTimeOffset.UtcNow.AddMinutes(3), outcomeUncertain: true));
        var rateLimited = await harness.Service.ExecuteAsync(harness.Session(projectId), "reaction_add", ReactionArgs("pf2"), null, ct);
        ErrorCode(rateLimited).Should().Be("SCM_PROVIDER_ERROR");
        rateLimited["error"]!["retryable"]!.GetValue<bool>().Should().BeTrue();
        rateLimited["error"]!["details"]!["outcomeUncertain"]!.GetValue<bool>().Should().BeTrue();

        permissionPlugin.As<IScmEventResponder>()
            .Setup(x => x.ExecuteResponseAsync(It.IsAny<ScmResponseRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ScmResponseResult("remote-9", null, AlreadyExisted: true));
        var reconciled = await harness.Service.ExecuteAsync(harness.Session(projectId), "reaction_add", ReactionArgs("pf3"), null, ct);
        reconciled["ok"]!.GetValue<bool>().Should().BeTrue();
        reconciled["result"]!["alreadyExisted"]!.GetValue<bool>().Should().BeTrue();
        reconciled["result"]!["written"]!.GetValue<bool>().Should().BeFalse();
    }

    /// <summary>Ohne includeRawPayload trägt das normalisierte Ereignis keinen eingebetteten
    /// Rohpayload mehr; der Nachweis-Hash bleibt erhalten und die explizite Option liefert weiterhin alles.</summary>
    [Fact]
    public async Task ListProjectEvents_RawPayloadScrubbedUnlessRequested()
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
            NormalizedPayload = """{"kind":"test","rawPayload":"geheim-roh","rawPayloadSha256":"abc","nested":{"rawPayload":"tief"}}""",
            OccurredUtc = DateTimeOffset.UtcNow,
            IngestedUtc = DateTimeOffset.UtcNow,
            Status = ProjectOrchestrationEventStatus.Pending,
        });
        await harness.Db.SaveChangesAsync(ct);

        var scrubbed = await harness.Service.ExecuteAsync(harness.Session(projectId), "list_project_events", new JsonObject(), null, ct);
        var normalized = scrubbed["result"]!["events"]![0]!["normalizedEvent"]!;
        normalized["rawPayload"].Should().BeNull("der eingebettete Rohpayload folgt dem Schalter");
        normalized["nested"]!["rawPayload"].Should().BeNull("verschachtelte Rohpayloads werden ebenfalls entfernt");
        normalized["rawPayloadSha256"]!.GetValue<string>().Should().Be("abc", "der inhaltsfreie Nachweis bleibt erhalten");

        var full = await harness.Service.ExecuteAsync(harness.Session(projectId), "list_project_events", new JsonObject
        {
            ["includeRawPayload"] = true,
        }, null, ct);
        full["result"]!["events"]![0]!["normalizedEvent"]!["rawPayload"]!.GetValue<string>().Should().Be("geheim-roh");
    }

    // ---------- Ereignis-Ledger ----------

    /// <summary>Das Ledger bildet den vollständigen Lebenszyklus ab: Erstanlage, Aktualisierung
    /// mit Feldsemantik, Statusvalidierung, gefilterte Auflistung, Projektbindung und zustandsbasiert
    /// idempotentes Löschen.</summary>
    [Fact]
    public async Task EventLedger_FullLifecycle_EnforcedAndProjectBound()
    {
        using var harness = new Harness();
        var projectId = await harness.AddProjectAsync();
        var otherProject = await harness.AddProjectAsync("Fremd");
        var session = harness.Session(projectId);
        var ct = TestContext.Current.CancellationToken;

        JsonObject UpsertArgs(string requestId, string key, string status) => new()
        {
            ["requestId"] = requestId,
            ["eventKey"] = key,
            ["status"] = status,
        };

        // Erstanlage.
        var created = await harness.Service.ExecuteAsync(session, "upsert_event_ledger_entry", UpsertArgs("l1", "key-1", "inProgress"), null, ct);
        created["ok"]!.GetValue<bool>().Should().BeTrue();
        created["result"]!["created"]!.GetValue<bool>().Should().BeTrue();

        // Ungültige Statuswerte werden serverseitig zurückgewiesen.
        var invalid = await harness.Service.ExecuteAsync(session, "upsert_event_ledger_entry", UpsertArgs("l2", "key-1", "erledigt"), null, ct);
        ErrorCode(invalid).Should().Be("VALIDATION_FAILED");

        // Aktualisierung mit Vermerk; die Idempotenzwiederholung liefert die gespeicherte Antwort.
        var update = UpsertArgs("l3", "key-1", "completed");
        update["note"] = "Abschlussvermerk";
        var updated = await harness.Service.ExecuteAsync(session, "upsert_event_ledger_entry", (JsonObject)update.DeepClone(), null, ct);
        updated["result"]!["created"]!.GetValue<bool>().Should().BeFalse();
        var replay = await harness.Service.ExecuteAsync(session, "upsert_event_ledger_entry", (JsonObject)update.DeepClone(), null, ct);
        replay["ok"]!.GetValue<bool>().Should().BeTrue();
        (await harness.Db.ProjectOrchestrationEventLedgerEntries.CountAsync(ct)).Should().Be(1, "die Wiederholung erzeugt keinen zweiten Eintrag");

        // Auflistung mit und ohne Statusfilter.
        await harness.Service.ExecuteAsync(session, "upsert_event_ledger_entry", UpsertArgs("l4", "key-2", "discarded"), null, ct);
        var all = await harness.Service.ExecuteAsync(session, "list_event_ledger", new JsonObject(), null, ct);
        all["result"]!["entries"]!.AsArray().Should().HaveCount(2);
        var filtered = await harness.Service.ExecuteAsync(session, "list_event_ledger", new JsonObject { ["status"] = "completed" }, null, ct);
        var entries = filtered["result"]!["entries"]!.AsArray();
        entries.Should().HaveCount(1);
        entries[0]!["eventKey"]!.GetValue<string>().Should().Be("key-1");
        entries[0]!["note"]!.GetValue<string>().Should().Be("Abschlussvermerk");
        entries[0]!["updatedBySessionId"]!.GetValue<string>().Should().Be("session-1");

        // Projektbindung: Das fremde Projekt sieht und löscht keine Einträge dieses Projekts.
        var foreign = await harness.Service.ExecuteAsync(harness.Session(otherProject), "list_event_ledger", new JsonObject(), null, ct);
        foreign["result"]!["entries"]!.AsArray().Should().BeEmpty();
        var foreignDelete = await harness.Service.ExecuteAsync(harness.Session(otherProject), "delete_event_ledger_entry", new JsonObject
        {
            ["requestId"] = "f1",
            ["eventKey"] = "key-1",
        }, null, ct);
        foreignDelete["result"]!["deleted"]!.GetValue<bool>().Should().BeFalse();
        (await harness.Db.ProjectOrchestrationEventLedgerEntries.CountAsync(ct)).Should().Be(2, "fremde Projekte löschen keine Einträge");

        // Löschen ist zustandsbasiert idempotent.
        var deleted = await harness.Service.ExecuteAsync(session, "delete_event_ledger_entry", new JsonObject
        {
            ["requestId"] = "l5",
            ["eventKey"] = "key-1",
        }, null, ct);
        deleted["result"]!["deleted"]!.GetValue<bool>().Should().BeTrue();
        var deleteAgain = await harness.Service.ExecuteAsync(session, "delete_event_ledger_entry", new JsonObject
        {
            ["requestId"] = "l6",
            ["eventKey"] = "key-1",
        }, null, ct);
        deleteAgain["result"]!["deleted"]!.GetValue<bool>().Should().BeFalse();
        deleteAgain["result"]!["alreadyAbsent"]!.GetValue<bool>().Should().BeTrue();

        // Zwischenprompt-Sessions sind auch vom Ledger ausgeschlossen.
        var promptOnly = await harness.Service.ExecuteAsync(
            harness.Session(projectId, userPromptOnly: true), "list_event_ledger", new JsonObject(), null, ct);
        ErrorCode(promptOnly).Should().Be("ORCHESTRATION_SESSION_NOT_GOVERNED");
    }
}
