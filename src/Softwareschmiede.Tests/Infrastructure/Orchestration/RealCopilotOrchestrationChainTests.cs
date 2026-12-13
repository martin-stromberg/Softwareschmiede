using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Ende-zu-Ende-Nachweis des Schritts 6 mit der realen, zertifizierten Copilot CLI:
/// Ein normalisiertes Test-Ereignis durchläuft Ereigniseingang → projektbezogenen durable
/// Speicher → Batch-Zustellung → Orchestrierungs-Session → Werkzeugaufruf am internen
/// MCP-Server → Wirkung in denselben Services wie manuelle Aktionen. Der Lauf verbraucht
/// Modellkapazität und ist deshalb explizit umgebungsgesteuert
/// (<c>SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION=1</c>); er gehört zur OS-interface-Lane.</summary>
public sealed class RealCopilotOrchestrationChainTests
{
    private sealed class ChainPluginManager : IPluginManager
    {
        public IReadOnlyList<IGitPlugin> GetSourceCodeManagementPlugins() => [];
        public IReadOnlyList<IAiPlugin> GetDevelopmentAutomationPlugins() => [];
        public IGitPlugin GetDefaultSourceCodeManagementPlugin() => throw new InvalidOperationException();
        public IAiPlugin GetDefaultDevelopmentAutomationPlugin() => throw new InvalidOperationException();
        public IReadOnlyList<IIdePlugin> GetIdePlugins() => [];
        public IIdePlugin GetDefaultIdePlugin() => throw new InvalidOperationException();
    }

    private sealed class ChainExecutionGateway : IOrchestrationExecutionGateway
    {
        public bool IsRunning(Guid workItemId) => false;
        public WorkItemRunStatus? GetLiveRunStatus(Guid workItemId) => null;
        public ScheduledPromptInfo? GetScheduledPromptStatus(Guid workItemId) => null;
        public Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, CancellationToken ct) => Task.CompletedTask;
        public Task StopCliAsync(Guid workItemId, CancellationToken ct) => Task.CompletedTask;
        public Task CompleteAsync(Guid workItemId, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> SendPromptAsync(Guid workItemId, string promptText, CancellationToken ct) => Task.FromResult(true);
    }

    /// <summary>Die vollständige Kette mit realer Copilot CLI: durable Aufnahme, Batch-Zustellung
    /// als ein Prompt, Turn-Ende-Quittierung, mindestens ein Werkzeugaufruf am internen
    /// MCP-Server (durable Audit-Spur) und persistente SessionId am Projekt.</summary>
    [Fact]
    [Trait("Category", "OsInterface")]
    public async Task RealCopilotCli_EventChain_ReachesMcpToolEffect()
    {
        Assert.SkipUnless(string.Equals(Environment.GetEnvironmentVariable("SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION"), "1", StringComparison.Ordinal),
            "Realer Copilot-Lauf ist wegen Modell-/CLI-Abhängigkeit explizit aktivierbar.");

        var databasePath = Path.Combine(Path.GetTempPath(), "sws-real-chain-" + Guid.NewGuid().ToString("N") + ".db");
        var sessionRoot = Path.Combine(Path.GetTempPath(), "sws-real-chain-sessions-" + Guid.NewGuid().ToString("N"));
        var services = new ServiceCollection();
        services.AddDbContext<SoftwareschmiedeDbContext>(o => o.UseSqlite($"Data Source={databasePath}"));
        services.AddLogging(b => b.AddProvider(NullLoggerProvider.Instance));
        services.AddSingleton<IPluginManager, ChainPluginManager>();
        services.AddSingleton<IOrchestrationExecutionGateway, ChainExecutionGateway>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<WorkItemService>();
        services.AddScoped<TodoService>();
        services.AddScoped<AppSettingService>();
        services.AddScoped<ProjectOrchestrationService>();
        services.AddScoped<ProjectOrchestrationEventStore>();
        services.AddScoped<ProjectOrchestrationAuditService>();
        services.AddScoped<OrchestrationPromptService>();
        services.AddScoped<OrchestrationMcpToolService>();
        var provider = services.BuildServiceProvider();
        var projectId = Guid.NewGuid();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.Database.Migrate();
            db.Projects.Add(new Project { Id = projectId, Name = "Real-Chain-Projekt", CreatedAt = DateTimeOffset.UtcNow });
            db.SaveChanges();
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetSmartOrchestrationInternalEnabledAsync(true, TestContext.Current.CancellationToken);
        }

        var mcpServer = new OrchestrationMcpServer(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<OrchestrationMcpServer>.Instance);
        var backend = new CopilotOrchestrationAgentBackend(
            mcpServer, NullLogger<CopilotOrchestrationAgentBackend>.Instance);
        var manager = new ProjectOrchestrationSessionManager(
            provider.GetRequiredService<IServiceScopeFactory>(),
            mcpServer,
            backend,
            NullLoggerFactory.Instance,
            NullLogger<ProjectOrchestrationSessionManager>.Instance,
            sessionRoot,
            TimeSpan.FromMilliseconds(500));
        try
        {
            // Ereigniseingang → projektbezogener durable Speicher.
            const string eventKey = "real-chain-ev-1";
            using (var scope = provider.CreateScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
                var input = new ProjectOrchestrationEventInput(
                    eventKey, "issues.opened", "issueOpened",
                    "{\"kind\":\"issueOpened\",\"title\":\"Testereignis der realen Kette\",\"note\":\"Lies den Projektstand über list_project_events; es ist keine mutierende Aktion erforderlich.\"}",
                    DateTimeOffset.UtcNow);
                var ingestion = await store.IngestAsync(projectId, input, TestContext.Current.CancellationToken);
                ingestion.IsDuplicate.Should().BeFalse();
            }

            await manager.NotifyEventIngestedAsync(projectId, TestContext.Current.CancellationToken);

            // Batch-Zustellung → Session → Turn-Ende-Quittierung: Der Batch endet abgeschlossen.
            var deadline = DateTime.UtcNow.AddMinutes(8);
            var completed = false;
            while (DateTime.UtcNow < deadline && !completed)
            {
                using var scope = provider.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
                var state = await store.GetProcessingStateAsync(projectId, TestContext.Current.CancellationToken);
                completed = state.GetValueOrDefault(ProjectOrchestrationEventStatus.Completed) == 1;
                if (!completed)
                    await Task.Delay(2000, TestContext.Current.CancellationToken);
            }

            completed.Should().BeTrue("der Batch wurde zugestellt, quittiert und nach dem Turn-Ende abgeschlossen");

            // SessionId ist am Projekt persistiert.
            using (var scope = provider.CreateScope())
            {
                var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
                (await projectService.GetSessionIdAsync(projectId, TestContext.Current.CancellationToken))
                    .Should().NotBeNullOrWhiteSpace("die SessionId wird am Projekt persistiert");
            }

            // Werkzeugaufruf am internen MCP-Server: Die durable Audit-Spur weist mindestens
            // einen Vertragswerkzeug-Aufruf der Session nach — die Wirkung entsteht über
            // dieselben Services wie bei manuellen Aktionen.
            using (var scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                var toolNames = await db.ProjectOrchestrationAuditEntries.AsNoTracking()
                    .Where(x => x.ProjectId == projectId)
                    .Select(x => x.ToolName)
                    .ToListAsync(TestContext.Current.CancellationToken);
                var contractToolNames = McpToolContract.Tools.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
                toolNames.Should().Contain(name => name != null && contractToolNames.Contains(name),
                    "die Session hat mindestens ein Vertragswerkzeug des internen MCP-Servers aufgerufen");
            }

        }
        finally
        {
            await manager.DisposeAsync();
            mcpServer.Dispose();
            provider.Dispose();
        }
    }
}
