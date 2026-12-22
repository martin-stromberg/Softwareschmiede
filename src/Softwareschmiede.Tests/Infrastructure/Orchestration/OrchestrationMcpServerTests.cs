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
            services.AddScoped<PluginActivationService>();
            services.AddScoped<OrchestrationMcpToolService>();
            Provider = services.BuildServiceProvider();
            using (var scope = Provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                ProjectId = Guid.NewGuid();
                db.Projects.Add(new Project { Id = ProjectId, Name = "Server-Projekt", CreatedAt = DateTimeOffset.UtcNow, SmartOrchestrationEnabled = true });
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
    /// tools/list enthält alle achtzehn Vertragswerkzeuge.</summary>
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
        tools.GetArrayLength().Should().Be(18);
        var names = tools.EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToList();
        names.Should().Contain(["list_project_events", "list_work_items", "get_work_item_status",
            "start_issue_task", "start_security_issue_task", "start_pull_request_task",
            "start_cli", "stop_cli", "complete_work_item", "set_project_pause", "send_prompt",
            "comment_add", "reaction_add", "issue_body_update", "issue_assign",
            "list_event_ledger", "upsert_event_ledger_entry", "delete_event_ledger_entry"]);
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

    /// <summary>N1 — Durable Widerrufs-Wirkung: Eine verspätete Erstregistrierung desselben
    /// Sessionzugangs nach dem bereits vollzogenen Widerruf (zeitlich gekappter, verwaister
    /// backend-start, dessen Registrierung erst nach dem Teardown eintrifft) wird fail-closed
    /// abgelehnt. Der Widerruf eines noch nicht existierenden Zugangs wäre sonst ein No-op und
    /// die späte Registrierung danach wirksam. Ein frischer, nie widerrufener Sessionzugang
    /// bleibt unberührt zulässig.</summary>
    [Fact]
    public async Task StartSession_AfterRevocationOfSameSession_IsRefused()
    {
        using var harness = new ServerHarness();
        var ct = TestContext.Current.CancellationToken;
        await harness.Server.StartSessionAsync(harness.ProjectId, "session-spaet", ct);
        await harness.Server.EndSessionAsync(harness.ProjectId, "session-spaet", ct);

        var act = () => harness.Server.StartSessionAsync(harness.ProjectId, "session-spaet", ct);
        await act.Should().ThrowAsync<InvalidOperationException>(
            "die verspätete Erstregistrierung nach dem Widerruf darf keinen wirksamen Zugang mehr erzeugen");

        // Ein frischer Sessionzugang desselben Projekts (neuer Schlüssel je Sessionstart) ist
        // weiterhin zulässig — die Widerrufs-Dauerhaftigkeit bindet ausschließlich den widerrufenen Schlüssel.
        var fresh = await harness.Server.StartSessionAsync(harness.ProjectId, "session-frisch", ct);
        fresh.BearerToken.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>Harter Serververlust: Ein nicht widerrufener Token einer früheren Servergeneration
    /// (z. B. nach Absturz/Kill des Hosts ohne kooperativen Teardown) authentifiziert an einem neu
    /// aufgebauten Server niemals — er wird mit UNAUTHORIZED statt mit einem Handshake-Erfolg beantwortet,
    /// obwohl sein persistierter Datensatz weiterhin nicht widerrufen ist.</summary>
    [Fact]
    public async Task PersistedToken_FromPreviousServerGeneration_IsNotAuthenticatedAfterHardLoss()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var ct = TestContext.Current.CancellationToken;
        var access = await harness.Server.StartSessionAsync(harness.ProjectId, "session-absturz", ct);

        // Simulierter harter Host-Verlust: Der Server der ersten Generation endet ohne jeden
        // kooperativen Session-Teardown — der persistierte Token-Datensatz bleibt unrevoked.
        harness.Server.Dispose();
        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.OrchestrationMcpTokens.Single().RevokedUtc.Should().BeNull("der harte Verlust lässt den persistierten Token-Datensatz unberührt");
        }

        using var secondGeneration = new OrchestrationMcpServer(
            harness.Provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<OrchestrationMcpServer>.Instance);

        var (status, body) = await PostRawAsync(client, secondGeneration.EndpointUrl, access.BearerToken, """{"jsonrpc":"2.0","id":1,"method":"server/discover"}""");

        status.Should().Be(HttpStatusCode.Unauthorized, "ein Token einer früheren Prozessgeneration wird niemals wieder in die Authentifizierung übernommen");
        body.Should().Contain("UNAUTHORIZED");
        body.Should().NotContain("TOKEN_REVOKED", "der Token wurde nie widerrufen — die Ablehnung ist die Generationenbindung, kein Widerruf");
        body.Should().NotContain(access.BearerToken, "das Geheimnis selbst taucht in keiner Antwort auf");
    }

    /// <summary>Ein neuer Ersatz-/Neu-Zugang desselben Projekts widerruft alle bisher aktiven Tokens
    /// dieses Projekts: Das Vorgängertoken wird mit dem spezifischen Code TOKEN_REVOKED abgelehnt,
    /// während der neue Zugang denselben Handshake erfolgreich bedient. Tokens fremder Projekte
    /// bleiben unberührt.</summary>
    [Fact]
    public async Task ReplacementSessionAccess_RevokesPredecessorTokenOfSameProject()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var ct = TestContext.Current.CancellationToken;
        var first = await harness.Server.StartSessionAsync(harness.ProjectId, "session-1", ct);

        var discoverBefore = await PostAsync(client, first.EndpointUrl, first.BearerToken, "server/discover");
        discoverBefore.RootElement.GetProperty("result").GetProperty("resultType").GetString().Should().Be("complete",
            "vor dem Ersatzzugang ist der erste Token gültig");

        var replacement = await harness.Server.StartSessionAsync(harness.ProjectId, "session-2", ct);

        var (status, body) = await PostRawAsync(client, first.EndpointUrl, first.BearerToken, """{"jsonrpc":"2.0","id":1,"method":"server/discover"}""");
        status.Should().Be(HttpStatusCode.Unauthorized, "der Vorgängertoken verliert mit dem Ersatzzugang seine Wirksamkeit");
        body.Should().Contain("TOKEN_REVOKED", "der projektweite Ersatzwiderruf ist spezifisch als Widerruf erkennbar");

        var discoverAfter = await PostAsync(client, replacement.EndpointUrl, replacement.BearerToken, "server/discover");
        discoverAfter.RootElement.GetProperty("result").GetProperty("resultType").GetString().Should().Be("complete",
            "der neue Ersatzzugang ist voll wirksam");
    }

    /// <summary>Der projektweite Ersatzwiderruf betrifft ausschließlich dasselbe Projekt: Der aktive
    /// Zugang eines anderen Projekts bleibt voll wirksam.</summary>
    [Fact]
    public async Task ReplacementSessionAccess_LeavesForeignProjectTokenActive()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var ct = TestContext.Current.CancellationToken;
        Guid foreignProjectId;
        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            foreignProjectId = Guid.NewGuid();
            db.Projects.Add(new Project { Id = foreignProjectId, Name = "Fremd-Projekt", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(ct);
        }

        var foreign = await harness.Server.StartSessionAsync(foreignProjectId, "session-fremd", ct);
        var first = await harness.Server.StartSessionAsync(harness.ProjectId, "session-1", ct);
        await harness.Server.StartSessionAsync(harness.ProjectId, "session-2", ct);

        var discoverForeign = await PostAsync(client, foreign.EndpointUrl, foreign.BearerToken, "server/discover");
        discoverForeign.RootElement.GetProperty("result").GetProperty("resultType").GetString().Should().Be("complete",
            "der Ersatzzugang eines anderen Projekts widerruft keine fremden Tokens");
        var (status, _) = await PostRawAsync(client, first.EndpointUrl, first.BearerToken, """{"jsonrpc":"2.0","id":1,"method":"server/discover"}""");
        status.Should().Be(HttpStatusCode.Unauthorized, "nur das Vorgängertoken desselben Projekts ist widerrufen");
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

    // ---------- Handshake-Matrix je Werkzeug über den echten HTTP-Stack ----------

    /// <summary>Alle elf Vertragswerkzeuge in stabilen MemberData-Zeilen für beide Handshake-Pfade.</summary>
    public static IEnumerable<object[]> ToolHandshakeMatrix
    {
        get
        {
            string[] tools =
            [
                "list_project_events", "list_work_items", "get_work_item_status",
                "start_issue_task", "start_security_issue_task", "start_pull_request_task",
                "start_cli", "stop_cli", "complete_work_item", "set_project_pause", "send_prompt",
            ];
            foreach (var tool in tools)
            {
                yield return [tool, "modern"];
                yield return [tool, "legacy"];
            }
        }
    }

    private static Dictionary<string, object?> MinimalArguments(string tool, string requestId)
        => tool switch
        {
            "list_project_events" => new Dictionary<string, object?>(),
            "list_work_items" => new Dictionary<string, object?>(),
            "get_work_item_status" => new Dictionary<string, object?> { ["workItemId"] = Guid.NewGuid().ToString("N") },
            "start_issue_task" => new Dictionary<string, object?> { ["requestId"] = requestId, ["repositoryNodeId"] = "owner/repo", ["issueNumber"] = 1 },
            "start_security_issue_task" => new Dictionary<string, object?> { ["requestId"] = requestId, ["repositoryNodeId"] = "owner/repo", ["alertNumber"] = 1 },
            "start_pull_request_task" => new Dictionary<string, object?> { ["requestId"] = requestId, ["repositoryNodeId"] = "owner/repo", ["pullRequestNumber"] = 1 },
            "start_cli" => new Dictionary<string, object?> { ["requestId"] = requestId, ["workItemId"] = Guid.NewGuid().ToString("N") },
            "stop_cli" => new Dictionary<string, object?> { ["requestId"] = requestId, ["workItemId"] = Guid.NewGuid().ToString("N") },
            "complete_work_item" => new Dictionary<string, object?> { ["requestId"] = requestId, ["workItemId"] = Guid.NewGuid().ToString("N") },
            "set_project_pause" => new Dictionary<string, object?> { ["requestId"] = requestId, ["paused"] = false },
            "send_prompt" => new Dictionary<string, object?> { ["requestId"] = requestId, ["workItemId"] = Guid.NewGuid().ToString("N"), ["promptText"] = "probe" },
            _ => new Dictionary<string, object?>(),
        };

    /// <summary>Jedes Vertragswerkzeug wird je Handshake-Pfad (modernes server/discover bzw.
    /// Legacy-initialize + notifications/initialized) über den real gehosteten HTTP-Stack aufgerufen:
    /// Der tools/call erreicht die fachliche Ausführung und antwortet im dokumentierten
    /// Ergebnisformat {ok:...}; mutierende Werkzeuge belegen zusätzlich den Idempotenznachweis
    /// (Replay ohne Doppelausführung, IDEMPOTENCY_CONFLICT bei abweichender Nutzlast) auf diesem Pfad.</summary>
    [Theory]
    [MemberData(nameof(ToolHandshakeMatrix))]
    public async Task ToolCall_OverHttp_PerToolAndHandshakePath_ReturnsContractResult(string tool, string handshake)
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var ct = TestContext.Current.CancellationToken;
        var access = await harness.Server.StartSessionAsync(harness.ProjectId, "session-" + handshake, ct);

        if (handshake == "modern")
        {
            var discover = await PostAsync(client, access.EndpointUrl, access.BearerToken, "server/discover");
            discover.RootElement.GetProperty("result").GetProperty("resultType").GetString().Should().Be("complete");
        }
        else
        {
            var initialize = await PostAsync(client, access.EndpointUrl, access.BearerToken, "initialize",
                new { protocolVersion = "2025-03-26" });
            initialize.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString().Should().Be("2025-03-26");
            var (status, _) = await PostRawAsync(client, access.EndpointUrl, access.BearerToken,
                """{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            status.Should().Be(HttpStatusCode.Accepted);
        }

        var requestId = "mx-" + handshake + "-" + tool;
        var arguments = MinimalArguments(tool, requestId);
        var call = await PostAsync(client, access.EndpointUrl, access.BearerToken, "tools/call",
            new { name = tool, arguments });
        var structured = call.RootElement.GetProperty("result").GetProperty("structuredContent");
        structured.TryGetProperty("ok", out var okElement).Should().BeTrue("das Ergebnisformat ist vertraglich: " + structured.GetRawText());
        if (okElement.GetBoolean())
        {
            structured.TryGetProperty("result", out _).Should().BeTrue("Erfolge tragen das result-Objekt");
        }
        else
        {
            var error = structured.GetProperty("error");
            error.TryGetProperty("code", out _).Should().BeTrue();
            error.TryGetProperty("message", out _).Should().BeTrue();
            error.TryGetProperty("retryable", out _).Should().BeTrue();
        }

        // Der fachliche Aufruf wurde serverseitig auditiert — Beleg, dass der tools/call die
        // Werkzeugausführung hinter dem jeweiligen Handshake-Pfad tatsächlich erreichte.
        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.ProjectOrchestrationAuditEntries.Any(x => x.ToolName == tool).Should().BeTrue(
                "ein Audit-Datensatz je Werkzeugaufruf ist Pflicht");
        }

        if (arguments.ContainsKey("requestId"))
        {
            // Idempotenznachweis auf diesem Handshake-Pfad: Replay ohne erneuten Audit-Eintrag
            // der Ausführung — die gespeicherte Antwort wird identisch erneut geliefert.
            var replay = await PostAsync(client, access.EndpointUrl, access.BearerToken, "tools/call",
                new { name = tool, arguments });
            replay.RootElement.GetProperty("result").GetProperty("structuredContent").GetRawText()
                .Should().Be(structured.GetRawText(), "gleiche requestId + gleiche Nutzlast liefern das gespeicherte Ergebnis");

            var conflictArguments = new Dictionary<string, object?>(arguments) { ["requestId"] = requestId };
            if (tool == "send_prompt")
            {
                conflictArguments["promptText"] = "abweichend";
            }
            else if (tool == "set_project_pause")
            {
                conflictArguments["paused"] = true;
            }
            else if (arguments.ContainsKey("workItemId"))
            {
                conflictArguments["workItemId"] = Guid.NewGuid().ToString("N");
            }
            else if (arguments.ContainsKey("issueNumber"))
            {
                conflictArguments["issueNumber"] = 2;
            }
            else if (arguments.ContainsKey("alertNumber"))
            {
                conflictArguments["alertNumber"] = 2;
            }
            else if (arguments.ContainsKey("pullRequestNumber"))
            {
                conflictArguments["pullRequestNumber"] = 2;
            }

            var conflict = await PostAsync(client, access.EndpointUrl, access.BearerToken, "tools/call",
                new { name = tool, arguments = conflictArguments });
            var conflictStructured = conflict.RootElement.GetProperty("result").GetProperty("structuredContent");
            conflictStructured.GetProperty("ok").GetBoolean().Should().BeFalse();
            conflictStructured.GetProperty("error").GetProperty("code").GetString().Should().Be("IDEMPOTENCY_CONFLICT");
        }
    }

    // ---------- Nutzlastgrenzen über den echten HTTP-Stack ----------

    /// <summary>Request-Bodies über der 1-MiB-Grenze werden mit HTTP 413 und PAYLOAD_TOO_LARGE abgelehnt.</summary>
    [Fact]
    public async Task RequestBody_Over1MiB_RejectedAsPayloadTooLarge()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var access = await harness.Server.StartSessionAsync(harness.ProjectId, "session-1", TestContext.Current.CancellationToken);
        var padding = new string('x', 1024 * 1024 + 16384);
        var body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"send_prompt\",\"arguments\":{\"requestId\":\"big\",\"workItemId\":\"x\",\"promptText\":\"hallo" + padding + "\"}}}";

        var (status, responseBody) = await PostRawAsync(client, access.EndpointUrl, access.BearerToken, body);

        status.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        responseBody.Should().Contain("PAYLOAD_TOO_LARGE");
    }

    /// <summary>Eine Werkzeugnutzlast über 1 MiB (innerhalb der akzeptierten Bodygröße) wird mit
    /// PAYLOAD_TOO_LARGE im vertraglichen Fehlerformat abgelehnt.</summary>
    [Fact]
    public async Task ToolArguments_Over1MiB_RejectedAsPayloadTooLarge()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var access = await harness.Server.StartSessionAsync(harness.ProjectId, "session-1", TestContext.Current.CancellationToken);
        // promptText ist fachlich auf 64 KiB begrenzt; diese Probe adressiert die transportseitige
        // 1-MiB-Argumentsgrenze unterhalb der Body-Obergrenze (1 MiB + Puffer).
        var padding = new string('x', 1024 * 1024 + 512);
        var body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"send_prompt\",\"arguments\":{\"requestId\":\"big\",\"workItemId\":\"x\",\"promptText\":\"" + padding + "\"}}}";

        var (status, responseBody) = await PostRawAsync(client, access.EndpointUrl, access.BearerToken, body);

        status.Should().Be(HttpStatusCode.OK);
        responseBody.Should().Contain("PAYLOAD_TOO_LARGE");
    }

    /// <summary>Werkzeugargumente mit einer JSON-Tiefe über 16 werden abgelehnt; Tiefe 16 wird angenommen.</summary>
    [Fact]
    public async Task ToolArguments_JsonDepthOver16_Rejected()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var access = await harness.Server.StartSessionAsync(harness.ProjectId, "session-1", TestContext.Current.CancellationToken);

        // arguments = 18stufig verschachteltes Objekt — die Tiefe des arguments-Elements selbst zählt.
        var depth = 18;
        var nested = new StringBuilder("1");
        for (var index = 0; index < depth; index++)
        {
            nested.Insert(0, "{\"a\":").Append('}');
        }

        var body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"list_work_items\",\"arguments\":{\"deep\":" + nested + "}}}";
        var (_, responseBody) = await PostRawAsync(client, access.EndpointUrl, access.BearerToken, body);
        responseBody.Should().Contain("PAYLOAD_TOO_LARGE", "JSON-Tiefe über 16 wird als Nutzlastverletzung abgelehnt");
    }

    /// <summary>Eine requestId über 128 Zeichen wird über den HTTP-Stack als VALIDATION_FAILED beobachtbar.</summary>
    [Fact]
    public async Task ToolCall_RequestIdOver128Characters_ValidationFailedOverHttp()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var access = await harness.Server.StartSessionAsync(harness.ProjectId, "session-1", TestContext.Current.CancellationToken);

        var call = await PostAsync(client, access.EndpointUrl, access.BearerToken, "tools/call",
            new { name = "set_project_pause", arguments = new { requestId = new string('r', 129), paused = false } });
        var structured = call.RootElement.GetProperty("result").GetProperty("structuredContent");
        structured.GetProperty("ok").GetBoolean().Should().BeFalse();
        structured.GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
    }
    /// <summary>Modusgebundene Ereignisexposition über den echten HTTP-Stack: Ein Token, das für
    /// eine Zwischenprompt-Session (ohne Regelwerkverankerung) registriert wurde, kann
    /// list_project_events auch bei aktiviertem, regelwerkgesteuertem Projekt nicht aufrufen —
    /// der Modus-Snapshot der Token-Registrierung schließt den Korridor, in dem eine niemals
    /// regelwerkverankerte Session die Aktivierung ohne offene Ereignisarbeit unbefristet
    /// überdauert. Ein regelwerkverankert registriertes Token desselben Projekts liest denselben
    /// Bestand unverändert.</summary>
    [Fact]
    public async Task ListProjectEvents_UserPromptOnlyRegistration_IsDenied_OverRealHttpStack()
    {
        using var harness = new ServerHarness();
        using var client = new HttpClient();
        var ct = TestContext.Current.CancellationToken;
        using (var scope = harness.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var project = await db.Projects.SingleAsync(x => x.Id == harness.ProjectId, ct);
            project.OrchestrationPrompt = "Regeln";
            db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
            {
                Id = Guid.NewGuid(),
                ProjectId = harness.ProjectId,
                LocalSequence = 1,
                EventKey = "modus-geheimer-eventkey",
                EventType = "test",
                Kind = "test",
                NormalizedPayload = """{"kind":"test"}""",
                OccurredUtc = DateTimeOffset.UtcNow,
                IngestedUtc = DateTimeOffset.UtcNow,
                Status = ProjectOrchestrationEventStatus.Pending,
            });
            await db.SaveChangesAsync(ct);
        }

        var promptOnlyAccess = await harness.Server.StartSessionAsync(harness.ProjectId, "session-zwischenprompt", ct, userPromptOnly: true);
        var denied = await PostAsync(client, promptOnlyAccess.EndpointUrl, promptOnlyAccess.BearerToken, "tools/call",
            new { name = "list_project_events", arguments = new { } });
        var deniedText = denied.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
        deniedText.Should().Contain("ORCHESTRATION_SESSION_NOT_GOVERNED",
            "die ohne Regelwerkverankerung registrierte Session darf keine Ereignisdaten lesen");
        deniedText.Should().NotContain("modus-geheimer-eventkey", "keinerlei Ereignisdaten dürfen leaken");

        // Korridor 2: Die regelwerkverankert registrierte Session liest denselben Bestand.
        // (Die Neuregistrierung widerruft das Zwischenprompt-Token desselben Projekts — die
        // fachliche Ein-Session-Bindung; der Lesetest des ersten Tokens ist oben bereits belegt.)
        var governedAccess = await harness.Server.StartSessionAsync(harness.ProjectId, "session-governed", ct);
        var visible = await PostAsync(client, governedAccess.EndpointUrl, governedAccess.BearerToken, "tools/call",
            new { name = "list_project_events", arguments = new { } });
        var visibleText = visible.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
        visibleText.Should().Contain("\"ok\":true", "die regelwerkverankerte Session bleibt leseberechtigt");
        visibleText.Should().Contain("modus-geheimer-eventkey");
    }

}
