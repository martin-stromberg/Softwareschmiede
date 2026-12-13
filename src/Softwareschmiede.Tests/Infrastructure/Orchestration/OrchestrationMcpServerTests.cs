using System.Net.Http;
using System.Net;
using System.Text;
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
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Ende-zu-Ende-Tests des internen MCP-Servers über den echten Loopback-HTTP-Stack:
/// beide Handshake-Pfade (modernes server/discover und Legacy-initialize), Token-Lebenszyklus
/// (UNAUTHORIZED/TOKEN_REVOKED) sowie die Werkzeugliste des versionierten Vertrags.</summary>
public sealed class OrchestrationMcpServerTests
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
        public bool IsRunning(Guid workItemId) => false;
        public WorkItemRunStatus? GetLiveRunStatus(Guid workItemId) => null;
        public ScheduledPromptInfo? GetScheduledPromptStatus(Guid workItemId) => null;
        public Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, CancellationToken ct) => Task.CompletedTask;
        public Task StopCliAsync(Guid workItemId, CancellationToken ct) => Task.CompletedTask;
        public Task CompleteAsync(Guid workItemId, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> SendPromptAsync(Guid workItemId, string promptText, CancellationToken ct) => Task.FromResult(true);
    }

    private sealed class ServerHarness : IDisposable
    {
        public ServiceProvider Provider { get; }
        public OrchestrationMcpServer Server { get; }
        public Guid ProjectId { get; }

        public ServerHarness()
        {
            var services = new ServiceCollection();
            var databaseName = Guid.NewGuid().ToString();
            services.AddDbContext<SoftwareschmiedeDbContext>(o => o.UseInMemoryDatabase(databaseName));
            services.AddLogging(b => b.AddProvider(NullLoggerProvider.Instance));
            services.AddSingleton<IPluginManager, FakePluginManager>();
            services.AddSingleton<IOrchestrationExecutionGateway, FakeExecutionGateway>();
            services.AddSingleton(TimeProvider.System);
            services.AddScoped<WorkItemService>();
            services.AddScoped<TodoService>();
            services.AddScoped<AppSettingService>();
            services.AddScoped<ProjectOrchestrationService>();
            services.AddScoped<ProjectOrchestrationAuditService>();
            services.AddScoped<OrchestrationMcpToolService>();
            Provider = services.BuildServiceProvider();
            using (var scope = Provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                ProjectId = Guid.NewGuid();
                db.Projects.Add(new Project { Id = ProjectId, Name = "Server-Projekt", CreatedAt = DateTimeOffset.UtcNow });
                db.SaveChanges();
            }

            Server = new OrchestrationMcpServer(
                Provider.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<OrchestrationMcpServer>.Instance);
        }

        public void Dispose()
        {
            Server.Dispose();
            Provider.Dispose();
        }
    }

    private static async Task<JsonDocument> PostAsync(HttpClient client, string url, string? bearerToken, string method, object? parameters = null, int id = 1)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (bearerToken is not null)
        {
            request.Headers.Add("Authorization", "Bearer " + bearerToken);
        }

        var payload = new Dictionary<string, object?>
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
        };
        if (parameters is not null)
        {
            payload["params"] = parameters;
        }

        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return JsonDocument.Parse(body);
    }

    private static async Task<(HttpStatusCode Status, string Body)> PostRawAsync(HttpClient client, string url, string? bearerToken, string json)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (bearerToken is not null)
        {
            request.Headers.Add("Authorization", "Bearer " + bearerToken);
        }

        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>Der moderne server/discover-Handshake liefert die Vertragsfähigkeiten, und
    /// tools/list enthält alle zehn Vertragswerkzeuge.</summary>
    [Fact]
    public async Task ModernDiscoverHandshake_AndToolsList()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var access = await harness.Server.StartSessionAsync(harness.ProjectId, "session-1", TestContext.Current.CancellationToken);
        access.BearerToken.Length.Should().BeGreaterThan(30, "das Token ist ein langes zufälliges Geheimnis");
        harness.Server.EndpointUrl.Should().StartWith("http://127.0.0.1:", "der Server lauscht ausschließlich auf dem Loopback-Interface");

        var discover = await PostAsync(client, access.EndpointUrl, access.BearerToken, "server/discover");
        discover.RootElement.GetProperty("result").GetProperty("resultType").GetString().Should().Be("complete");
        discover.RootElement.GetProperty("result").GetProperty("supportedVersions").GetArrayLength().Should().BeGreaterThan(0);

        var list = await PostAsync(client, access.EndpointUrl, access.BearerToken, "tools/list");
        var tools = list.RootElement.GetProperty("result").GetProperty("tools");
        tools.GetArrayLength().Should().Be(11);
        var names = tools.EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToList();
        names.Should().Contain(["list_project_events", "list_work_items", "get_work_item_status",
            "start_issue_task", "start_security_issue_task", "start_pull_request_task",
            "start_cli", "stop_cli", "complete_work_item", "set_project_pause", "send_prompt"]);
    }

    /// <summary>Der Legacy-initialize-Handshake wird als Fallback beantwortet, notifications/initialized wird akzeptiert.</summary>
    [Fact]
    public async Task LegacyInitializeHandshake_Fallback()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var access = await harness.Server.StartSessionAsync(harness.ProjectId, "session-1", TestContext.Current.CancellationToken);

        var initialize = await PostAsync(client, access.EndpointUrl, access.BearerToken, "initialize",
            new { protocolVersion = "2025-03-26" });
        initialize.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString().Should().Be("2025-03-26");
        initialize.RootElement.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString().Should().Be("softwareschmiede-orchestration");

        var (status, _) = await PostRawAsync(client, access.EndpointUrl, access.BearerToken,
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        status.Should().Be(HttpStatusCode.Accepted);
    }

    /// <summary>Anfragen ohne oder mit ungültigem Token werden mit UNAUTHORIZED abgelehnt.</summary>
    [Fact]
    public async Task MissingOrInvalidToken_Unauthorized()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var access = await harness.Server.StartSessionAsync(harness.ProjectId, "session-1", TestContext.Current.CancellationToken);

        var (noTokenStatus, noTokenBody) = await PostRawAsync(client, access.EndpointUrl, null, """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        noTokenStatus.Should().Be(HttpStatusCode.Unauthorized);
        noTokenBody.Should().Contain("UNAUTHORIZED");

        var (badTokenStatus, badTokenBody) = await PostRawAsync(client, access.EndpointUrl, "falsch", """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        badTokenStatus.Should().Be(HttpStatusCode.Unauthorized);
        badTokenBody.Should().Contain("UNAUTHORIZED");
    }

    /// <summary>Nach dem Session-Ende wird das Token mit dem spezifischen Code TOKEN_REVOKED abgelehnt;
    /// der Klartext-Token liegt niemals serverseitig vor (nur der Hash).</summary>
    [Fact]
    public async Task RevokedToken_TokenRevoked_AndOnlyHashStored()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var access = await harness.Server.StartSessionAsync(harness.ProjectId, "session-1", TestContext.Current.CancellationToken);

        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var stored = db.OrchestrationMcpTokens.Single();
            stored.TokenHash.Should().NotBe(access.BearerToken, "nur der Hash wird serverseitig abgelegt");
            stored.TokenHash.Should().HaveLength(64);
        }

        await harness.Server.EndSessionAsync(harness.ProjectId, "session-1", TestContext.Current.CancellationToken);

        var (status, body) = await PostRawAsync(client, access.EndpointUrl, access.BearerToken, """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        status.Should().Be(HttpStatusCode.Unauthorized);
        body.Should().Contain("TOKEN_REVOKED");
    }

    /// <summary>Ein Werkzeugaufruf über den vollen HTTP-Pfad liefert das vertragliche Ergebnisformat
    /// und schreibt einen Audit-Datensatz mit serverseitiger Batch-Korrelation.</summary>
    [Fact]
    public async Task ToolCall_OverHttp_ReturnsContractResult_AndAuditsWithServerBatchCorrelation()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var access = await harness.Server.StartSessionAsync(harness.ProjectId, "session-1", TestContext.Current.CancellationToken);
        var batchId = Guid.NewGuid();
        harness.Server.OpenDeliveryBatch("session-1", batchId);

        var call = await PostAsync(client, access.EndpointUrl, access.BearerToken, "tools/call",
            new { name = "list_work_items", arguments = new { }, _meta = new { correlation = new { batchId = "00000000-0000-0000-0000-000000000000" } } });
        var structured = call.RootElement.GetProperty("result").GetProperty("structuredContent");
        structured.GetProperty("ok").GetBoolean().Should().BeTrue();

        using var scope = harness.Provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var entries = db.ProjectOrchestrationAuditEntries.ToList();
        entries.Should().HaveCount(1);
        entries[0].BatchId.Should().Be(batchId, "die Korrelation kommt vom serverseitig geführten Batch, nicht vom LLM-_meta");
        entries[0].ToolName.Should().Be("list_work_items");
    }

    /// <summary>Der Server bindet keine fremden Interfaces: die Loopback-Adresse ist verbindlich.</summary>
    [Fact]
    public void Endpoint_LoopbackOnly()
    {
        using var harness = new ServerHarness();
        harness.Server.EndpointUrl.Should().StartWith("http://127.0.0.1:");
    }
}
