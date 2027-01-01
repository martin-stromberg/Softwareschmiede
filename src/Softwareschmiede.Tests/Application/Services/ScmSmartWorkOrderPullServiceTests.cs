using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.Tests.Helpers;
using Softwareschmiede.Tests.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests des smarten Arbeitsauftrags-Pull-Dienstes gegen einen vertragsgemäßen
/// HTTP-Serverdoubles: die verbindliche Server-Transportendmeldung — Completed unmittelbar nach
/// durablem Commit oder deterministischer Policy-Verwerfung, Failed bei Konflikt/Fehler vor dem
/// Commit, Release ausschließlich bei lokaler Nichtzuständigkeit — sowie die deklarierte
/// Consumer-Art und die interne Aktivierung als Schalter.</summary>
public sealed class SmartWorkOrderPullServiceTests
{
    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "sws-smart-pull-" + Guid.NewGuid().ToString("N") + ".db");
        internal ServiceProvider Provider { get; }
        internal Mock<IGitPlugin> Git { get; } = new();
        // Das Fixture-Projekt aktiviert die smarte Orchestrierung explizit (Opt-in); der sichere
        // Default „deaktiviert" wird in eigenen Tests des Projektschalters geprüft.
        internal Project Project { get; } = new() { Id = Guid.NewGuid(), Name = "p", CreatedAt = DateTimeOffset.UtcNow, SmartOrchestrationEnabled = true, OrchestrationPrompt = "Fixture-Regelwerk" };
        internal ScmEventStartupGate StartupGate { get; } = new();
        internal InMemoryCredentialStore Credentials { get; } = new();
        internal OrchestrationMcpServer McpServer { get; }

        internal Fixture()
        {
            var repository = new ScmEventRepository("test-scm", "github.com", "R_1", "owner", "repo", "U_1", "U_1", "owner", true);
            Git.SetupGet(x => x.PluginPrefix).Returns("test-scm");
            Git.SetupGet(x => x.PluginName).Returns("Test SCM");
            Git.As<IScmEventSource>().Setup(x => x.GetEventRepositoryAsync(It.IsAny<ScmRepositoryContext>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(repository);
            var services = new ServiceCollection();
            services.AddDbContext<SoftwareschmiedeDbContext>(o => o.UseSqlite($"Data Source={_databasePath}"));
            services.AddLogging(b => b.AddProvider(NullLoggerProvider.Instance));
            var plugins = new Mock<IPluginManager>();
            plugins.Setup(x => x.GetSourceCodeManagementPlugins()).Returns([Git.Object]);
            services.AddSingleton(plugins.Object);
            services.AddSingleton(TimeProvider.System);
            services.AddScoped<AppSettingService>();
            services.AddScoped<PluginActivationService>();
            services.AddScoped<ProjectOrchestrationService>();
            services.AddScoped<ProjectOrchestrationEventStore>();
            services.AddScoped<ProjectOrchestrationAuditService>();
            services.AddScoped<OrchestrationPromptService>();
            services.AddScoped<SmartOrchestrationIngestionService>();
            services.AddSingleton<SmartOrchestrationRuntimeStatus>();
            services.AddScoped<WorkItemService>();
            services.AddScoped<TodoService>();
            services.AddScoped<OrchestrationMcpToolService>();
            services.AddSingleton<IOrchestrationExecutionGateway>(new FakeExecutionGateway());
            var agentStore = new FakeOrchestrationAgentBackend.PersistedStore();
            services.AddSingleton<IOrchestrationMcpServer>(sp => new OrchestrationMcpServer(
                sp.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<OrchestrationMcpServer>.Instance));
            services.AddSingleton<IOrchestrationAgentBackend>(sp => new FakeOrchestrationAgentBackend(
                agentStore, sp.GetRequiredService<IOrchestrationMcpServer>()));
            services.AddSingleton<ProjectOrchestrationSessionManager>(sp => new ProjectOrchestrationSessionManager(
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<IOrchestrationMcpServer>(),
                new Softwareschmiede.Tests.Infrastructure.Orchestration.FixedOrchestrationAgentBackendFactory(sp.GetRequiredService<IOrchestrationAgentBackend>()),
                NullLoggerFactory.Instance,
                NullLogger<ProjectOrchestrationSessionManager>.Instance,
                Path.Combine(Path.GetTempPath(), "orch-pull-test-" + Guid.NewGuid().ToString("N")),
                TimeSpan.FromMilliseconds(150)));
            Provider = services.BuildServiceProvider();
            using (var scope = Provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                db.Database.Migrate();
                db.Projects.Add(Project);
                db.GitRepositories.Add(new GitRepository
                {
                    Id = Guid.NewGuid(),
                    ProjectId = Project.Id,
                    PluginType = "test-scm",
                    RepositoryUrl = "owner/repo",
                    RepositoryName = "repo",
                    Active = true,
                });
                db.SaveChanges();
            }

            McpServer = (OrchestrationMcpServer)Provider.GetRequiredService<IOrchestrationMcpServer>();
            StartupGate.Ready();
        }

        internal async Task ConfigureSettingsAsync(bool smartEnabled = true)
        {
            using var scope = Provider.CreateScope();
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetSmartOrchestrationInternalEnabledAsync(smartEnabled, TestContext.Current.CancellationToken);
            await settings.SetScmProcessingModeAsync(smartEnabled ? Softwareschmiede.Domain.Enums.ScmProcessingMode.SmartOrchestration : Softwareschmiede.Domain.Enums.ScmProcessingMode.ClassicMonitoring, TestContext.Current.CancellationToken);
            await settings.SetRemoteStatusEnabledAsync(true, TestContext.Current.CancellationToken);
            await settings.SetRemoteStatusUrlAsync("https://status.example.org/status", TestContext.Current.CancellationToken);
            Credentials.SetCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget, "smart-secret");
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Provider.GetRequiredService<ProjectOrchestrationSessionManager>().DisposeAsync();
            }
            catch (Exception)
            {
            }

            McpServer.Dispose();
            Provider.Dispose();
            await Task.CompletedTask;
            try
            {
                if (File.Exists(_databasePath))
                    File.Delete(_databasePath);
            }
            catch (IOException)
            {
            }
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
    }

    private sealed class SmartPullApiHarness : HttpMessageHandler
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private readonly Dictionary<Guid, ServerOrder> _orders = [];

        public List<(Guid OrderId, ScmWorkOrderCompletionKind Status, string? Error, ScmWorkOrderConsumerKind? ConsumerKind)> Completions { get; } = [];
        public List<(Guid OrderId, ScmWorkOrderConsumerKind ConsumerKind)> Releases { get; } = [];
        public List<ScmWorkOrderConsumerKind> ClaimConsumerKinds { get; } = [];
        public int PendingRequestCount { get; private set; }
        public string? PendingConsumerKind { get; private set; }
        public string? LastBearerToken { get; private set; }

        /// <summary>Optionaler Statuscode, mit dem jeder Pending-Abruf beantwortet wird (Fehlerinjektion).</summary>
        public HttpStatusCode? PendingStatusOverride { get; set; }

        /// <summary>Der serverseitige Fehlertext der Fehlerinjektion (error-Property der Vertragsantwort).</summary>
        public string? PendingErrorText { get; set; }

        /// <summary>Ob der Pending-Abruf mit einem Netzwerkfehler (statt einer HTTP-Antwort) scheitert.</summary>
        public bool PendingNetworkFailure { get; set; }

        /// <summary>Optionaler Statuscode, mit dem jede Endmeldung (completion) beantwortet wird (Fehlerinjektion).</summary>
        public HttpStatusCode? CompletionStatusOverride { get; set; }

        /// <summary>Der serverseitige Fehlertext der Endmeldungs-Fehlerinjektion.</summary>
        public string? CompletionErrorText { get; set; }

        /// <summary>Ob der Pending-Abruf mit syntaktisch ungültigem JSON bei HTTP 200 antwortet (Fehlerinjektion).</summary>
        public bool PendingMalformedSuccessPayload { get; set; }

        /// <summary>Optionale abweichende Protokollversion der Pending-Antwort (Fehlerinjektion).</summary>
        public int? ProtocolVersionOverride { get; set; }

        /// <summary>Setzt die Lease-/Eigentümerzustände aller nicht abgeschlossenen Aufträge zurück,
        /// sodass sie beim nächsten Pending-Abruf erneut angeboten werden. Der Harness lease-t in
        /// Echtzeit, während die Tests mit FakeTimeProvider arbeiten — der Aufruf simuliert den
        /// serverseitigen Lease-Ablauf zwischen zwei Zyklen, ohne die zyklusinterne Abbruchlogik
        /// der Batch-Schleife zu umgehen.</summary>
        public void ResetLeases()
        {
            foreach (var order in _orders.Values)
            {
                order.Owner = null;
                order.LeaseUntilUtc = null;
            }
        }

        public void Add(ScmWorkOrderDto order) => _orders.Add(order.OrderId, new ServerOrder(order));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastBearerToken = request.Headers.Authorization?.Parameter ?? LastBearerToken;
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (request.Method == HttpMethod.Get && path.EndsWith("/pending", StringComparison.Ordinal))
            {
                PendingRequestCount++;
                if (PendingNetworkFailure)
                    throw new HttpRequestException("Netzwerkfehler (Testinjektion)");
                if (PendingStatusOverride is { } overrideStatus)
                {
                    return new HttpResponseMessage(overrideStatus)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new { error = PendingErrorText ?? "fehler" }, JsonOptions), Encoding.UTF8, "application/json"),
                    };
                }
                if (PendingMalformedSuccessPayload)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"protocolVersion\": 1, verstümmelt[", Encoding.UTF8, "application/json"),
                    };
                }
                PendingConsumerKind = request.RequestUri?.Query.Split('&')
                    .Select(x => x.Split('=', 2))
                    .Where(x => x.Length == 2 && x[0] == "consumerKind")
                    .Select(x => x[1]).FirstOrDefault();
                var now = DateTimeOffset.UtcNow;
                var pending = _orders.Values.Where(x => x.Completion is null
                        && (x.Owner is null || x.LeaseUntilUtc is null || x.LeaseUntilUtc <= now))
                    .Select(x => x.Dto).Take(10).ToArray();
                return Json(new ScmWorkOrderPendingResponse(ProtocolVersionOverride ?? ScmWorkOrderPullProtocolVersion.Current, pending));
            }

            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var versionIndex = Array.IndexOf(segments, "v1");
            var orderId = Guid.Parse(segments[versionIndex + 1]);
            var action = string.Join('/', segments.Skip(versionIndex + 2));
            var order = _orders[orderId];
            using var document = body is null ? null : JsonDocument.Parse(body);
            var instanceId = document?.RootElement.GetProperty("instanceId").GetString() ?? string.Empty;
            var consumerKind = document?.RootElement.TryGetProperty("consumerKind", out var kindElement) == true
                && kindElement.ValueKind == JsonValueKind.String
                ? Enum.Parse<ScmWorkOrderConsumerKind>(kindElement.GetString() ?? "Classic")
                : ScmWorkOrderConsumerKind.Classic;

            if (action == "claims")
            {
                order.ClaimCount++;
                ClaimConsumerKinds.Add(consumerKind);
                order.Owner = instanceId;
                order.LeaseUntilUtc = DateTimeOffset.UtcNow.AddSeconds(180);
                return Json(new ScmWorkOrderClaimResponse(true, order.Dto, order.LeaseUntilUtc, null));
            }

            if (action == "claims/release")
            {
                Releases.Add((orderId, consumerKind));
                order.Owner = null;
                return Json(new ScmWorkOrderReleaseResponse(true, null));
            }

            if (action == "completion")
            {
                if (CompletionStatusOverride is { } completionOverride)
                {
                    return new HttpResponseMessage(completionOverride)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new { error = CompletionErrorText ?? "endmeldung abgelehnt" }, JsonOptions), Encoding.UTF8, "application/json"),
                    };
                }
                var completion = JsonSerializer.Deserialize<ScmWorkOrderCompletionRequest>(body!, JsonOptions)!;
                order.Completion = completion;
                Completions.Add((orderId, completion.Status, completion.Error, completion.ConsumerKind));
                return Json(new ScmWorkOrderCompletionResponse(true, completion.Status.ToString(), null));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json<T>(T value, HttpStatusCode statusCode = HttpStatusCode.OK)
            => new(statusCode)
            {
                Content = new StringContent(JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8, "application/json")
            };

        private sealed class ServerOrder(ScmWorkOrderDto dto)
        {
            public ScmWorkOrderDto Dto { get; } = dto;
            public string? Owner { get; set; }
            public DateTimeOffset? LeaseUntilUtc { get; set; }
            public int ClaimCount { get; set; }
            public ScmWorkOrderCompletionRequest? Completion { get; set; }
        }
    }

    private static ScmNormalizedEvent CreateNormalizedEvent(ScmEventActor? sender = null, string eventKey = "ev-pull")
    {
        var repository = new ScmNormalizedRepository("R_node", "42", "owner/repo", "main",
            new ScmEventActor("U_owner", "7", "owner", "User"));
        return new ScmNormalizedEvent(
            1, eventKey, 5, "delivery-1", "issues.opened", "issueOpened", null, null, null, null, null,
            repository, "inst-1", sender ?? new ScmEventActor("U_owner", "7", "owner", "User"),
            new ScmNormalizedReference("issue", 7, "I_7", "https://x", "t"),
            DateTimeOffset.UtcNow, null, null, null, null, null, "Rumpf", "{}", false, "sha", null, null, null);
    }

    private static ScmWorkOrderDto CreateOrder(ScmNormalizedEvent normalized, string providerPrefix = "test-scm")
    {
        var serverRepository = new ScmEventRepository(providerPrefix, "github.com", "R_1", "owner", "repo", "U_1", "U_1", "owner", true);
        var now = DateTimeOffset.UtcNow;
        var observation = new ScmEventObservation(
            new ScmEventReference(serverRepository, ScmReferenceKind.Issue, 7),
            ScmContentKind.Description, "I_7", null, now, now, null, "U_1", "owner", null, null,
            "text", "https://github.com/owner/repo/issues/7", now, NormalizedEvent: normalized);
        return new ScmWorkOrderDto(Guid.NewGuid(), providerPrefix, "installation", "issues.opened",
            "Issue", 7, "I_7", observation.Url, now, 0, now, null, observation, 5,
            ScmWorkOrderConsumerKind.SmartOrchestration);
    }

    private static ScmSmartWorkOrderPullService CreateService(Fixture fixture, SmartPullApiHarness harness, TimeProvider? timeProvider = null)
        => new(
            fixture.Provider.GetRequiredService<IServiceScopeFactory>(),
            timeProvider ?? TimeProvider.System,
            Options.Create(new ScmEventOptions()),
            fixture.StartupGate,
            new ScmWorkOrderPullClient(new HttpClient(harness)),
            fixture.Credentials,
            NullLogger<ScmSmartWorkOrderPullService>.Instance);

    /// <summary>Die erfolgreiche durable Aufnahme wird unmittelbar als Completed gemeldet —
    /// mit deklarierter smarter Consumer-Art bei Pending, Claim und Completion.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldCompleteImmediately_AfterDurableCommit()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness();
        var order = CreateOrder(CreateNormalizedEvent());
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.Completions.Should().ContainSingle(x => x.OrderId == order.OrderId
            && x.Status == ScmWorkOrderCompletionKind.Completed && x.Error == null,
            "der Transportauftrag endet bereits mit dem durablem Commit — nicht erst bei Zustellung oder Turn-Ende");
        harness.Completions[0].ConsumerKind.Should().Be(ScmWorkOrderConsumerKind.SmartOrchestration);
        harness.ClaimConsumerKinds.Should().OnlyContain(x => x == ScmWorkOrderConsumerKind.SmartOrchestration,
            "die Consumer-Art wird bei jeder Reservierung deklariert");
        harness.PendingConsumerKind.Should().Be("SmartOrchestration");
        harness.Releases.Should().BeEmpty();
    }

    /// <summary>Die deterministische Policy-Verwerfung wird als Completed gemeldet —
    /// kein Endlos-Retry für geprüfte, verworfene Ereignisse.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldComplete_PolicyRejectionsWithoutRetry()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness();
        var order = CreateOrder(CreateNormalizedEvent(
            sender: new ScmEventActor("U_fremder", "99", "evil-user", "User"), eventKey: "ev-verworfen"));
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.Completions.Should().ContainSingle(x => x.OrderId == order.OrderId
            && x.Status == ScmWorkOrderCompletionKind.Completed);
    }

    /// <summary>Die projektbedingte Ablehnung bei deaktiviertem Schalter wird als Completed
    /// gemeldet — kein Endlos-Retry. Es entsteht kein durables Ereignis (damit kann niemals eine
    /// Orchestrierung oder ein Aufgabenstart erfolgen) und der Vermerk ist im Audit nachvollziehbar.
    /// Die Konstellation „globaler Smart-Modus aktiv, Projekt deaktiviert" belegt zugleich die
    /// Unabhängigkeit des Schalters vom globalen Aktivierungszustand.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldCompleteWithoutOrchestration_WhenProjectSmartOrchestrationDisabled()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        // Das Fixture-Projekt ist standardmäßig aktiviert (Opt-in); für diesen Test wird der
        // Schalter über den produktiven Service deaktiviert.
        using (var scope = fixture.Provider.CreateScope())
        {
            var orchestration = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
            await orchestration.SetSmartOrchestrationEnabledAsync(fixture.Project.Id, false, TestContext.Current.CancellationToken);
        }

        var harness = new SmartPullApiHarness();
        var order = CreateOrder(CreateNormalizedEvent(eventKey: "ev-projekt-deaktiviert"));
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.Completions.Should().ContainSingle(x => x.OrderId == order.OrderId
            && x.Status == ScmWorkOrderCompletionKind.Completed,
            "die projektbedingte Ablehnung endet transportseitig als Completed — kein Endlos-Retry");
        harness.Releases.Should().BeEmpty("das Projekt ist lokal zuständig — keine Freigabe");
        using (var scope = fixture.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            (await db.ProjectOrchestrationEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0,
                "ohne durable Aufnahme kann niemals eine Orchestrierung oder ein Aufgabenstart erfolgen");
            var audit = await db.ProjectOrchestrationAuditEntries.SingleAsync(TestContext.Current.CancellationToken);
            audit.ToolName.Should().Be("ingestion_project_disabled");
            audit.Outcome.Should().Be("rejected");
            (await db.Projects.AsNoTracking().SingleAsync(x => x.Id == fixture.Project.Id, TestContext.Current.CancellationToken))
                .OrchestrationSessionId.Should().BeNull("es wird keine Orchestrierungs-Session angestoßen");
        }
    }

    /// <summary>Eine unaufgelöste Repository-Mehrfachzuordnung wird als Failed mit verständlicher,
    /// redigierter Konfliktdiagnose gemeldet — niemals freigegeben.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldReportFailed_WithConflictDiagnosis()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        using (var scope = fixture.Provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            db.GitRepositories.Add(new GitRepository
            {
                Id = Guid.NewGuid(),
                ProjectId = fixture.Project.Id,
                PluginType = "test-scm",
                RepositoryUrl = "owner/repo",
                RepositoryName = "repo",
                Active = true,
            });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var harness = new SmartPullApiHarness();
        var order = CreateOrder(CreateNormalizedEvent());
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.Completions.Should().ContainSingle(x => x.OrderId == order.OrderId
            && x.Status == ScmWorkOrderCompletionKind.Failed
            && x.Error != null && x.Error.Contains("Mehrfachzuordnung"),
            "Repository-Konflikte werden vor dem Commit als Failed mit Konfliktdiagnose gemeldet");
        harness.Releases.Should().BeEmpty("Konflikte sind keine lokale Nichtzuständigkeit");
    }

    /// <summary>Lokale Nichtzuständigkeit (fremdes Repository) ist das einzige Release —
    /// der Auftrag wird für andere Instanzen wieder freigegeben.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldRelease_OnlyWhenLocallyNotResponsible()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness();
        // Fremdes Repository: andere owner/name-Kombination, die lokal nicht registriert ist.
        var foreignRepository = new ScmNormalizedRepository("R_fremd", "43", "fremder/extern", "main",
            new ScmEventActor("U_fremd", "8", "fremder", "User"));
        var normalized = new ScmNormalizedEvent(
            1, "ev-fremd", 5, "delivery-1", "issues.opened", "issueOpened", null, null, null, null, null,
            foreignRepository, "inst-1", new ScmEventActor("U_fremd", "8", "fremder", "User"),
            new ScmNormalizedReference("issue", 7, "I_7", "https://x", "t"),
            DateTimeOffset.UtcNow, null, null, null, null, null, "Rumpf", "{}", false, "sha", null, null, null);
        var serverRepository = new ScmEventRepository("test-scm", "github.com", "R_fremd", "fremder", "extern", "U_fremd", "U_1", "owner", true);
        var now = DateTimeOffset.UtcNow;
        var observation = new ScmEventObservation(
            new ScmEventReference(serverRepository, ScmReferenceKind.Issue, 7),
            ScmContentKind.Description, "I_7", null, now, now, null, "U_1", "owner", null, null,
            "text", "https://github.com/fremder/extern/issues/7", now, NormalizedEvent: normalized);
        var order = new ScmWorkOrderDto(Guid.NewGuid(), "test-scm", "installation", "issues.opened",
            "Issue", 7, "I_7", observation.Url, now, 0, now, null, observation, 5,
            ScmWorkOrderConsumerKind.SmartOrchestration);
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.Releases.Should().ContainSingle(x => x.OrderId == order.OrderId,
            "lokale Nichtzuständigkeit ist die einzige Freigabe");
        harness.Completions.Should().BeEmpty();
    }

    /// <summary>Bei aktivem smarten Modus ohne vollständige Status-Server-Verbindung entsteht ein
    /// sichtbarer offener Fehlerzustand. Der Dienst fällt dabei niemals klassisch zurück.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldExposeOpenError_WithoutClassicFallback_WhenServerConnectionMissing()
    {
        await using var fixture = new Fixture();
        using (var scope = fixture.Provider.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        }
        var harness = new SmartPullApiHarness();
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.PendingRequestCount.Should().Be(0, "ohne verwendbare Serververbindung darf kein Lesevorgang stattfinden");
        var snapshot = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>().Snapshot();
        snapshot.HasError.Should().BeTrue();
        snapshot.ErrorMessage.Should().Contain("kein klassischer Pull-/Inbox-Fallback");
        snapshot.SinceUtc.Should().NotBeNull();
    }

    /// <summary>Zwei-Token-Modell (Schritt-3-Entscheidung 2026-12-22): Bei aktivem smarten Modus
    /// und vollständig konfigurierter Verbindung, aber ohne hinterlegtes Smart-Token — selbst wenn
    /// das Haupttoken vorhanden ist — meldet der Dienst die fehlende Hinterlegung ehrlich mit dem
    /// manuellen Provisionierungspfad, statt eine undurchsichtige Server-Ablehnung zu erzeugen.
    /// Ein stiller Fallback auf das Haupttoken findet nicht statt.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldReportMissingSmartToken_WhenOnlyMainTokenStored()
    {
        await using var fixture = new Fixture();
        using (var scope = fixture.Provider.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
            await settings.SetRemoteStatusEnabledAsync(true, TestContext.Current.CancellationToken);
            await settings.SetRemoteStatusUrlAsync("https://status.example.org/status", TestContext.Current.CancellationToken);
        }
        fixture.Credentials.SetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget, "haupttoken-vorhanden");
        var harness = new SmartPullApiHarness();
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.PendingRequestCount.Should().Be(0,
            "ohne Smart-Token darf kein Abruf mit dem Haupttoken stattfinden — kein stiller Fallback");
        var snapshot = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>().Snapshot();
        snapshot.HasError.Should().BeTrue();
        snapshot.ErrorMessage.Should().Contain("kein Token für die smarte Orchestrierung hinterlegt",
            "die fehlende Smart-Token-Hinterlegung wird als solche benannt");
        snapshot.ErrorMessage.Should().Contain("Administration des Status-Servers",
            "die Anleitung beschreibt den manuellen Provisionierungspfad");
        snapshot.ErrorMessage.Should().Contain("kein klassischer Pull-/Inbox-Fallback");
    }

    /// <summary>Auflösungstrennung im Laufzeitdienst: Der smarte Pull überträgt das Smart-Token
    /// als Bearer-Token, selbst wenn ein abweichendes Haupttoken hinterlegt ist.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldTransmitSmartToken_WhenBothTokensStored()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        fixture.Credentials.SetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget, "haupttoken-abweichend");
        var harness = new SmartPullApiHarness();
        harness.Add(CreateOrder(CreateNormalizedEvent()));
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.LastBearerToken.Should().Be("smart-secret",
            "der Laufzeit-Pull verwendet ausschließlich das dedizierte Smart-Token");
    }

    /// <summary>Der klassische, im smarten Modus ausgeblendete Schalter „Aufgaben automatisch
    /// starten" darf den smarten Pull nicht beeinflussen: Der Verarbeitungsmodus ist die alleinige
    /// Steuerung — ein vor dem Wechsel deaktivierter Monitoringschalter erzeugt keinen Totlauf.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldPull_WhenClassicMonitoringSwitchIsDisabled()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        using (var scope = fixture.Provider.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetBoolSettingAsync(AppSettingService.ScmMonitoringEnabledKey, false, TestContext.Current.CancellationToken);
        }
        var harness = new SmartPullApiHarness();
        var order = CreateOrder(CreateNormalizedEvent());
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.PendingRequestCount.Should().BeGreaterThan(0,
            "der ausgeblendete klassische Monitoringschalter darf den smarten Pfad nicht still stoppen");
        harness.Completions.Should().ContainSingle(x => x.OrderId == order.OrderId
            && x.Status == ScmWorkOrderCompletionKind.Completed);
    }

    /// <summary>Im klassischen Verarbeitungsmodus bleibt der smarte Pull vollständig inaktiv —
    /// der klassische Modus bleibt dann der einzige Verarbeitungspfad.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldStayInactive_InClassicProcessingMode()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync(smartEnabled: false);
        var harness = new SmartPullApiHarness();
        harness.Add(CreateOrder(CreateNormalizedEvent()));
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.PendingRequestCount.Should().Be(0, "ohne interne Aktivierung wird niemals gezogen");
        harness.Completions.Should().BeEmpty();
    }
    /// <summary>AK2+AK4/AS4 — Die permanente fail-closed-Ablehnung (Consumer-Art-Konflikt,
    /// der #586-Originalbefund) wird als dauerhafte Ablehnung mit konkreter Server-Ursache
    /// und Handlungsanleitung gemeldet — nicht mehr als vermeintliche Unerreichbarkeit.</summary>
    [Fact]
    public async Task RunOnceAsync_PermanentConsumerKindRejection_ReportsCauseAndGuidance()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness
        {
            PendingStatusOverride = System.Net.HttpStatusCode.BadRequest,
            PendingErrorText = "consumerKind passt nicht zur serverseitig registrierten Consumer-Art des Tokens.",
        };
        var sut = CreateService(fixture, harness);
        var runtimeStatus = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>();

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        var snapshot = runtimeStatus.Snapshot();
        snapshot.HasError.Should().BeTrue();
        snapshot.ErrorMessage.Should().Contain("dauerhaft ab", "die permanente Ablehnung ist von der transienten Unerreichbarkeit unterscheidbar");
        snapshot.ErrorMessage.Should().Contain("consumerKind passt nicht zur serverseitig registrierten Consumer-Art des Tokens",
            "die konkrete serverseitige Ursache wird übernommen");
        snapshot.ErrorMessage.Should().Contain("Handlungsempfehlung");
        snapshot.ErrorMessage.Should().Contain("Smarte Orchestrierung", "die Anleitung benennt die erforderliche Consumer-Art");
        snapshot.ErrorMessage.Should().NotContain("derzeit nicht erreichbar", "die irreführende Unerreichbarkeits-Deutung ist beseitigt");
    }

    /// <summary>AK3/AS4 — Permanente Ablehnungen werden nicht endlos im Minutentakt wiederholt:
    /// Die Server-Aufrufe eskalieren (2 → 4 Minuten), während die Diagnose stabil sichtbar bleibt.</summary>
    [Fact]
    public async Task RunOnceAsync_PermanentRejection_EscalatesInsteadOfMinutelyRetry()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness
        {
            PendingStatusOverride = System.Net.HttpStatusCode.BadRequest,
            PendingErrorText = "consumerKind passt nicht zur serverseitig registrierten Consumer-Art des Tokens.",
        };
        var time = new FakeTimeProvider();
        var sut = CreateService(fixture, harness, time);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(1);
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.FromMinutes(2), "die erste Sperre beträgt zwei Minuten");

        // Die nächsten beiden Minuten-Takte dürfen keinen Server-Aufruf auslösen.
        time.Advance(TimeSpan.FromMinutes(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(1, "während der eskalierten Sperre gibt es keinen Minutentakt-Aufruf");

        time.Advance(TimeSpan.FromMinutes(1));
        time.Advance(TimeSpan.FromSeconds(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(2, "nach Ablauf der ersten Sperre wird erneut geprüft");
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.FromMinutes(4), "die Eskalation verdoppelt die Wartezeit");

        // Innerhalb der nun vierminütigen Sperre bleiben die Minutentakte ohne Netzaufruf.
        for (var i = 0; i < 3; i++)
        {
            time.Advance(TimeSpan.FromMinutes(1));
            await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        }
        harness.PendingRequestCount.Should().Be(2, "die eskalierte vierminütige Sperre unterbindet drei weitere Minutentakte");
    }

    /// <summary>AK2/AS5 — Transiente Störungen werden als „Server nicht erreichbar" gemeldet
    /// und weiterhin automatisch im Minutentakt wiederholt — ohne Eskalation.</summary>
    [Fact]
    public async Task RunOnceAsync_TransientFailure_ReportsUnreachableAndRetriesMinutely()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness { PendingNetworkFailure = true };
        var time = new FakeTimeProvider();
        var sut = CreateService(fixture, harness, time);
        var runtimeStatus = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>();

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        var snapshot = runtimeStatus.Snapshot();
        snapshot.ErrorMessage.Should().Contain("nicht erreichbar", "transiente Störungen bleiben ehrliche Unerreichbarkeits-Meldungen");
        snapshot.ErrorMessage.Should().NotContain("dauerhaft ab");
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.Zero, "transiente Fehler lösen keine Eskalation aus");

        time.Advance(TimeSpan.FromMinutes(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(2, "transiente Fehler werden weiterhin im Minutentakt wiederholt");

        // Dasselbe gilt für serverseitige temporäre Fehler (5xx).
        harness.PendingNetworkFailure = false;
        harness.PendingStatusOverride = System.Net.HttpStatusCode.InternalServerError;
        time.Advance(TimeSpan.FromMinutes(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(3);
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.Zero);
    }

    /// <summary>AK2 — HTTP 401 (Token ungültig/widerrufen) ist eine permanente Ablehnung
    /// mit tokenbezogener Handlungsanleitung.</summary>
    [Fact]
    public async Task RunOnceAsync_UnauthorizedRejection_ReportsTokenGuidance()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness { PendingStatusOverride = System.Net.HttpStatusCode.Unauthorized };
        var sut = CreateService(fixture, harness);
        var runtimeStatus = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>();

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        var snapshot = runtimeStatus.Snapshot();
        snapshot.ErrorMessage.Should().Contain("dauerhaft ab");
        snapshot.ErrorMessage.Should().Contain("ungültig oder widerrufen");
        snapshot.ErrorMessage.Should().Contain("Handlungsempfehlung");
    }

    /// <summary>AK3/AS6 — Heilung nach Korrektur: Nach der eskalierten Sperre gelingt der Abruf
    /// mit dem nun korrekt registrierten Token; der Fehlerzustand wird gelöscht, die Eskalation
    /// vollständig zurückgesetzt und der reguläre Minutentakt läuft wieder.</summary>
    [Fact]
    public async Task RunOnceAsync_AfterCorrection_HealsAndResetsEscalation()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness
        {
            PendingStatusOverride = System.Net.HttpStatusCode.BadRequest,
            PendingErrorText = "consumerKind passt nicht zur serverseitig registrierten Consumer-Art des Tokens.",
        };
        var time = new FakeTimeProvider();
        var sut = CreateService(fixture, harness, time);
        var runtimeStatus = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>();

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        runtimeStatus.Snapshot().HasError.Should().BeTrue();

        // Der Anwender korrigiert die Token-Registrierung; der nächste eskalierte Versuch gelingt.
        harness.PendingStatusOverride = null;
        harness.PendingErrorText = null;
        time.Advance(TimeSpan.FromMinutes(2));
        time.Advance(TimeSpan.FromSeconds(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        runtimeStatus.Snapshot().HasError.Should().BeFalse("der erfolgreiche Abruf heilt den sichtbaren Fehlerzustand ohne Neustart");
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.Zero, "die Eskalation ist vollständig zurückgesetzt");

        time.Advance(TimeSpan.FromMinutes(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(3, "der reguläre Minutentakt läuft nach der Heilung wieder");
    }

    /// <summary>W1/R3 — Mehrere permanente Einzelfehler desselben Zyklus (hier: drei scheiternde
    /// Endmeldungen) sind eine einzige Eskalationsstufe: Der Level steigt höchstens einmal pro
    /// Zyklus, nicht pro Fehler-Ereignis.</summary>
    [Fact]
    public async Task RunOnceAsync_MultiplePermanentOrderFailuresInOneCycle_EscalatesOnlyOncePerCycle()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness { CompletionStatusOverride = System.Net.HttpStatusCode.Forbidden };
        harness.Add(CreateOrder(CreateNormalizedEvent(eventKey: "ev-1")));
        harness.Add(CreateOrder(CreateNormalizedEvent(eventKey: "ev-2")));
        harness.Add(CreateOrder(CreateNormalizedEvent(eventKey: "ev-3")));
        var time = new FakeTimeProvider();
        var sut = CreateService(fixture, harness, time);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.FromMinutes(2),
            "drei permanente Fehler in einem Zyklus ergeben genau eine Eskalationsstufe — nicht Level 3 oder mehr");
    }

    /// <summary>W1 — Gemischter Fall: Der Pending-Abruf gelingt, aber die auftragsbezogenen
    /// Endmeldungen werden dauerhaft abgelehnt. Der erfolgreiche Pending-Abruf darf die
    /// Eskalation NICHT zurücksetzen — die Sperre wächst über die Zyklen (2 → 4 Minuten),
    /// statt bei jeder Wiederholung wieder bei 2 Minuten zu beginnen. Nach der Korrektur
    /// heilt ein vollständig sauberer Zyklus die Eskalation vollständig.</summary>
    [Fact]
    public async Task RunOnceAsync_OrderLevelPermanentRejection_EscalatesAcrossCyclesDespiteSuccessfulPending()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness
        {
            CompletionStatusOverride = System.Net.HttpStatusCode.Forbidden,
        };
        harness.Add(CreateOrder(CreateNormalizedEvent(eventKey: "ev-dauerhaft")));
        var time = new FakeTimeProvider();
        var sut = CreateService(fixture, harness, time);
        var runtimeStatus = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>();

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().BeGreaterThan(0, "der Pending-Abruf selbst gelingt");
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.FromMinutes(2));

        harness.ResetLeases();
        time.Advance(TimeSpan.FromMinutes(2));
        time.Advance(TimeSpan.FromSeconds(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.FromMinutes(4),
            "der erfolgreiche Pending-Abruf setzt die Eskalation der auftragsbezogenen Ablehnung nicht zurück — sie wächst über die Zyklen");
        runtimeStatus.Snapshot().ErrorMessage.Should().Contain("dauerhaft ab");

        // Nach der Korrektur (hier serverseitig) heilt der erste vollständig saubere Zyklus.
        harness.CompletionStatusOverride = null;
        harness.ResetLeases();
        time.Advance(TimeSpan.FromMinutes(4));
        time.Advance(TimeSpan.FromSeconds(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.Zero,
            "ein Zyklus mit gelingendem Pending-Abruf und ohne permanente Ablehnung heilt die Eskalation");
        runtimeStatus.Snapshot().HasError.Should().BeFalse();
    }

    /// <summary>W2 — Korrigiert der Anwender das Smart-Token während einer laufenden
    /// Eskalationssperre, endet die Sperre sofort: Der nächste Takt versucht den Abruf
    /// ohne Restwartezeit erneut.</summary>
    [Fact]
    public async Task RunOnceAsync_TokenCorrection_ResetsEscalationImmediately()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness { PendingStatusOverride = System.Net.HttpStatusCode.Unauthorized };
        var time = new FakeTimeProvider();
        var sut = CreateService(fixture, harness, time);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(1);
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.FromMinutes(2));

        // Der Anwender hinterlegt das korrigierte Token — schon 30 Sekunden später, mitten in
        // der zweiminütigen Sperre. Die Konfigurationsänderung beendet die Sperre sofort.
        fixture.Credentials.SetCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget, "smart-secret-korrigiert");
        harness.PendingStatusOverride = null;
        time.Advance(TimeSpan.FromSeconds(30));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.PendingRequestCount.Should().Be(2,
            "nach der Token-Korrektur wird nicht die Restlaufzeit der Sperre abgewartet");
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.Zero, "der korrigierte Abruf heilt sofort");
    }

    /// <summary>W2 — Auch die bewusste Reaktivierungsgeste (Moduswechsel aus und wieder ein)
    /// setzt eine laufende Eskalationssperre zurück.</summary>
    [Fact]
    public async Task RunOnceAsync_ModeReactivation_ResetsEscalation()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness { PendingStatusOverride = System.Net.HttpStatusCode.Unauthorized };
        var time = new FakeTimeProvider();
        var sut = CreateService(fixture, harness, time);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(1);
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.FromMinutes(2));

        using (var scope = fixture.Provider.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetScmProcessingModeAsync(ScmProcessingMode.ClassicMonitoring, TestContext.Current.CancellationToken);
        }
        time.Advance(TimeSpan.FromSeconds(30));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(1, "im klassischen Modus findet kein smarter Abruf statt");

        using (var scope = fixture.Provider.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        }
        harness.PendingStatusOverride = null;
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.PendingRequestCount.Should().Be(2,
            "die erneute Aktivierung des Modus beendet die Sperre sofort — der Versuch beginnt ohne Restwartezeit");
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.Zero);
    }

    /// <summary>W3 — HTTP 404 auf dem Pending-Endpunkt selbst ist keine transiente
    /// Unerreichbarkeit, sondern eine strukturell permanente Konstellation (die Schnittstelle
    /// existiert dort nicht): eskalierte Behandlung mit URL-/Versionsanleitung statt
    /// endlosem Minutentakt.</summary>
    [Fact]
    public async Task RunOnceAsync_PendingEndpointNotFound_IsPermanentWithUrlGuidance()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness { PendingStatusOverride = System.Net.HttpStatusCode.NotFound };
        var time = new FakeTimeProvider();
        var sut = CreateService(fixture, harness, time);
        var runtimeStatus = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>();

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        var snapshot = runtimeStatus.Snapshot();
        snapshot.ErrorMessage.Should().Contain("dauerhaft ab", "die Pending-404 ist eine permanente Konstellation, keine vorübergehende Störung");
        snapshot.ErrorMessage.Should().Contain("Server-URL", "die Anleitung benennt die wahrscheinliche Ursache (falsche URL/alter Server)");
        snapshot.ErrorMessage.Should().NotContain("derzeit nicht erreichbar");
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.FromMinutes(2), "die Pending-404 eskaliert wie eine permanente Ablehnung");

        time.Advance(TimeSpan.FromMinutes(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(1, "kein endloser Minutentakt gegen eine nicht existierende Schnittstelle");
    }

    /// <summary>R1 — Eine nicht parsebare Erfolgsantwort entkommt der Klassifizierung nicht
    /// mehr: Sie wird als transiente Störung im Laufzeitstatus sichtbar gemeldet und im
    /// Minutentakt wiederholt — statt still und unsichtbar nur im Protokoll zu landen.</summary>
    [Fact]
    public async Task RunOnceAsync_MalformedSuccessResponse_IsVisibleTransientFailure()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness { PendingMalformedSuccessPayload = true };
        var time = new FakeTimeProvider();
        var sut = CreateService(fixture, harness, time);
        var runtimeStatus = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>();

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        var snapshot = runtimeStatus.Snapshot();
        snapshot.HasError.Should().BeTrue("die nicht auswertbare Antwort erzeugt einen sichtbaren Laufzeitstatus statt eines stillen Minutentakts");
        snapshot.ErrorMessage.Should().NotContain("dauerhaft ab", "eine verstümmelte Antwort ist keine permanente Ablehnung");
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.Zero, "keine Eskalation auf Vermutung");

        time.Advance(TimeSpan.FromMinutes(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(2, "die Wiederholung im regulären Takt bleibt erhalten");
    }

    /// <summary>R2 — Der Protokollversion-Mismatch ist zur Laufzeit ein permanenter Zustand
    /// und wird — konsistent zur Aktivierungsprobe — eskaliert statt im Minutentakt
    /// Netzaufrufe zu erzeugen.</summary>
    [Fact]
    public async Task RunOnceAsync_ProtocolVersionMismatch_EscalatesInsteadOfMinutelyRetry()
    {
        await using var fixture = new Fixture();
        await fixture.ConfigureSettingsAsync();
        var harness = new SmartPullApiHarness { ProtocolVersionOverride = 999 };
        var time = new FakeTimeProvider();
        var sut = CreateService(fixture, harness, time);
        var runtimeStatus = fixture.Provider.GetRequiredService<SmartOrchestrationRuntimeStatus>();

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        var snapshot = runtimeStatus.Snapshot();
        snapshot.ErrorMessage.Should().Contain("Protokollversion");
        snapshot.ErrorMessage.Should().Contain("eskalierten Abständen", "die Meldung benennt den eskalierten Rhythmus ehrlich");
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.FromMinutes(2),
            "der permanente Vertragsbefund eskaliert statt im Minutentakt zu hämmern");

        time.Advance(TimeSpan.FromMinutes(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(1, "während der eskalierten Sperre gibt es keinen Minutentakt-Aufruf");

        // Nach dem Server-Update heilt der nächste eskalierte Versuch.
        harness.ProtocolVersionOverride = null;
        time.Advance(TimeSpan.FromMinutes(1));
        time.Advance(TimeSpan.FromSeconds(1));
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.PendingRequestCount.Should().Be(2);
        sut.CurrentEscalatedSuspension.Should().Be(TimeSpan.Zero);
    }
}
