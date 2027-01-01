using System.Text.Json;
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

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Zertifizierungstests der Copilot-Orchestrierung. Der reale Modell-/CLI-Lauf ist bewusst umgebungsgesteuert und gehört zur OS-interface-Lane.</summary>
public sealed class CopilotOrchestrationCertificationTests
{
    private static readonly JsonSerializerOptions ReportJsonOptions = new() { WriteIndented = true };

    /// <summary>Eine nicht unterstützte moderne MCP-Discover-Antwort des kontrollierten Servers muss die Zertifizierung vor einem Copilot-/Modellstart fail-closed abbrechen.</summary>
    [Fact]
    public async Task Certification_FailsClosed_WhenModernMcpVersionIsUnsupported()
    {
        var certifier = new CopilotOrchestrationCertifier(new CopilotOrchestrationCertificationOptions
        {
            SimulateUnsupportedDiscoverVersion = true,
        });

        var report = await certifier.CertifyAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(check => check.Id == "mcp-modern-discover");
        report.Checks.Should().NotContain(check => check.Id == "initialize-version",
            "ein ungeeigneter kontrollierter MCP-Server darf gar nicht erst zu einem realen Agentenstart führen");
    }

    /// <summary>Realer Zertifizierungslauf gegen die installierte Copilot CLI 1.0.125. Er wird nur mit
    /// `SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION=1` ausgeführt, damit die reguläre Suite keinen Modellverbrauch erzeugt.</summary>
    [Fact]
    [Trait("Category", "OsInterface")]
    public async Task RealCopilotCli_OrchestrationCertification_Succeeds()
    {
        Assert.SkipUnless(string.Equals(Environment.GetEnvironmentVariable("SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION"), "1", StringComparison.Ordinal),
            "Realer Copilot-Zertifizierungslauf ist wegen Modell-/CLI-Abhängigkeit explizit aktivierbar.");

        var certifier = new CopilotOrchestrationCertifier();
        var report = await certifier.CertifyAsync(TestContext.Current.CancellationToken);
        var reportJson = JsonSerializer.Serialize(report, ReportJsonOptions);
        var outputPath = Environment.GetEnvironmentVariable("SWS_COPILOT_ORCHESTRATION_CERTIFICATION_REPORT");
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            await File.WriteAllTextAsync(outputPath, reportJson, TestContext.Current.CancellationToken);
        }

        report.AgentVersion.Should().Be(CopilotOrchestrationPlugin.CertifiedVersion);
        report.Succeeded.Should().BeTrue("fehlgeschlagene Prüfpunkte: " + string.Join(" | ",
            report.FailedChecks.Select(check => check.Id + ": " + check.Detail)));
    }

    private sealed class CertPluginManager : IPluginManager
    {
        public IReadOnlyList<IGitPlugin> GetSourceCodeManagementPlugins() => [];
        public IReadOnlyList<IAiPlugin> GetDevelopmentAutomationPlugins() => [];
        public IGitPlugin GetDefaultSourceCodeManagementPlugin() => throw new InvalidOperationException();
        public IAiPlugin GetDefaultDevelopmentAutomationPlugin() => throw new InvalidOperationException();
        public IReadOnlyList<IIdePlugin> GetIdePlugins() => [];
        public IIdePlugin GetDefaultIdePlugin() => throw new InvalidOperationException();
    }

    private sealed class CertExecutionGateway : IOrchestrationExecutionGateway
    {
        public bool IsRunning(Guid workItemId) => false;
        public WorkItemRunStatus? GetLiveRunStatus(Guid workItemId) => null;
        public ScheduledPromptInfo? GetScheduledPromptStatus(Guid workItemId) => null;
        public Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, CancellationToken ct) => Task.CompletedTask;
        public Task StopCliAsync(Guid workItemId, CancellationToken ct) => Task.CompletedTask;
        public Task CompleteAsync(Guid workItemId, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> SendPromptAsync(Guid workItemId, string promptText, CancellationToken ct) => Task.FromResult(true);
    }

    /// <summary>Ende-zu-Ende-Zertifizierung aus Schritt 1 gegen den realen Orchestrierungs-MCP-Server:
    /// Die reale Copilot CLI ruft ein Vertragswerkzeug mit dem aus der Prozessumgebung expandierten
    /// Bearer-Header gegen den real gehosteten Server auf; der Nachweis wird serverseitig über die
    /// durable Audit-Spur maschinell ausgewertet. Wird nur mit
    /// `SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION=1` ausgeführt (Modellverbrauch).</summary>
    [Fact]
    [Trait("Category", "OsInterface")]
    public async Task RealCopilotCli_ToolCallAgainstRealOrchestrationMcpServer_Succeeds()
    {
        Assert.SkipUnless(string.Equals(Environment.GetEnvironmentVariable("SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION"), "1", StringComparison.Ordinal),
            "Realer Copilot-Zertifizierungslauf ist wegen Modell-/CLI-Abhängigkeit explizit aktivierbar.");

        var services = new ServiceCollection();
        var databaseName = Guid.NewGuid().ToString();
        services.AddDbContext<SoftwareschmiedeDbContext>(o => o.UseInMemoryDatabase(databaseName));
        services.AddLogging(b => b.AddProvider(NullLoggerProvider.Instance));
        services.AddSingleton<IPluginManager, CertPluginManager>();
        services.AddSingleton<IOrchestrationExecutionGateway, CertExecutionGateway>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<WorkItemService>();
        services.AddScoped<TodoService>();
        services.AddScoped<AppSettingService>();
        services.AddScoped<ProjectOrchestrationService>();
        services.AddScoped<ProjectOrchestrationAuditService>();
        services.AddScoped<PluginActivationService>();
        services.AddScoped<OrchestrationMcpToolService>();
        var provider = services.BuildServiceProvider();
        Guid projectId;
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            projectId = Guid.NewGuid();
            db.Projects.Add(new Project { Id = projectId, Name = "Zertifizierungsprojekt", CreatedAt = DateTimeOffset.UtcNow });
            db.SaveChanges();
        }

        var certifier = new OrchestrationRealServerCertifier();
        var report = await certifier.CertifyAsync(
            provider.GetRequiredService<IServiceScopeFactory>(), projectId, TestContext.Current.CancellationToken);
        var reportJson = JsonSerializer.Serialize(report, ReportJsonOptions);
        var outputPath = Environment.GetEnvironmentVariable("SWS_COPILOT_REALSERVER_CERTIFICATION_REPORT");
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            await File.WriteAllTextAsync(outputPath, reportJson, TestContext.Current.CancellationToken);
        }

        report.Succeeded.Should().BeTrue("fehlgeschlagene Prüfpunkte: " + string.Join(" | ",
            report.FailedChecks.Select(check => check.Id + ": " + check.Detail)));
    }
}
