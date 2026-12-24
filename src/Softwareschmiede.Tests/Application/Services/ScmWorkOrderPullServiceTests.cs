using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.TestSupport;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Isolierte End-zu-End-Tests des clientseitigen Arbeitsauftrags-Pull-Dienstes
/// gegen einen vertragsgemäßen HTTP-Serverdouble.</summary>
public sealed class ScmWorkOrderPullServiceTests
{
    /// <summary>Ein gültiger Auftrag wird atomar geclaimt, als generisches Kernereignis aufgenommen,
    /// während der Verarbeitung lease-verlängert und nach dem terminalen Kernstatus als Completed gemeldet.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldClaimIngestRenewAndComplete_TerminalCoreEvent()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.ConfigureIssue(7);
        await AddLocalRepositoryAsync(fixture);
        await ConfigureRemoteStatusAsync(fixture);
        var harness = new PullApiHarness();
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.ClaimCount(order.OrderId).Should().Be(1);
        harness.Completions.Should().BeEmpty();
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            (await db.ScmIncomingEvents.CountAsync(x => x.EventKey == order.Event.EventKey, TestContext.Current.CancellationToken)).Should().Be(1);
        }

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.ClaimCount(order.OrderId).Should().Be(2, "der laufende Auftrag verlängert seine Server-Lease");
        harness.Completions.Should().BeEmpty();

        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var item = await db.ScmIncomingEvents.SingleAsync(x => x.EventKey == order.Event.EventKey, TestContext.Current.CancellationToken);
            item.Status = ScmIncomingEventStatus.Verarbeitet;
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.Completions.Should().ContainSingle(x => x.OrderId == order.OrderId
            && x.Status == ScmWorkOrderCompletionKind.Completed && x.Error == null);
    }

    /// <summary>Im global smarten Verarbeitungsmodus ist der klassische Arbeitsauftrags-Pull hart
    /// ausgeschlossen: Es erfolgt nicht einmal ein pending-Abruf, auch nicht als Verfügbarkeits-Fallback.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldNotPollAtAll_WhenSmartOrchestrationModeIsActive()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.ConfigureIssue(7);
        await AddLocalRepositoryAsync(fixture);
        await ConfigureRemoteStatusAsync(fixture);
        using (var scope = fixture.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
            await settings.SetScmProcessingModeAsync(ScmProcessingMode.SmartOrchestration, TestContext.Current.CancellationToken);
        }
        var harness = new PullApiHarness();
        harness.Add(CreateOrder(fixture, "$Softwareschmiede bitte umsetzen"));
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.PendingRequestCount.Should().Be(0, "der klassische Pull darf im smarten Modus nicht einmal als Fallback oder Verfügbarkeitsprobe lesen");
        harness.Completions.Should().BeEmpty();
        using var verifyScope = fixture.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Eine triggerlose Beobachtung erzeugt bewusst kein Kernereignis. Trotzdem ist der
    /// Transportauftrag nach der vollständigen Validierung erfolgreich abgeschlossen und bleibt nicht hängen.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldCompleteWithoutEvent_WhenTriggerValidationRejects()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        await AddLocalRepositoryAsync(fixture);
        await ConfigureRemoteStatusAsync(fixture);
        var harness = new PullApiHarness();
        var order = CreateOrder(fixture, "kommentar ohne auslöser");
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.Completions.Should().ContainSingle(x => x.OrderId == order.OrderId
            && x.Status == ScmWorkOrderCompletionKind.Completed);
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        (await db.WorkItems.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Ein fremdes/nicht lokal aktives Repository wird sofort wieder freigegeben,
    /// damit eine zuständige Instanz den Auftrag übernehmen kann.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldReleaseOrder_ForRepositoryOutsideLocalInstance()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        await ConfigureRemoteStatusAsync(fixture);
        var harness = new PullApiHarness();
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.ReleaseCount(order.OrderId).Should().Be(1);
        harness.OwnerOf(order.OrderId).Should().BeNull();
        harness.Completions.Should().BeEmpty();
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Der Verlierer einer atomaren Server-Reservierung nimmt den Auftrag nicht auf:
    /// kein Kernereignis, keine Completion und keine lokale Parallelverarbeitung.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldSkipOrder_WhenServerClaimIsWonByAnotherInstance()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.ConfigureIssue(7);
        await AddLocalRepositoryAsync(fixture);
        await ConfigureRemoteStatusAsync(fixture);
        var harness = new PullApiHarness();
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        harness.Add(order);
        harness.ClaimOwnerOverride = "other-instance";
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.ClaimCount(order.OrderId).Should().Be(1);
        harness.Completions.Should().BeEmpty();
        harness.ReleaseCount(order.OrderId).Should().Be(0);
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        (await db.ScmIncomingEvents.CountAsync(x => x.EventKey == order.Event.EventKey, TestContext.Current.CancellationToken)).Should().Be(0);
        (await db.WorkItems.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>Geht die eigene Server-Lease während der Bearbeitung verloren, verwirft der Dienst
    /// nur den flüchtigen Claim-Zustand. Er meldet keinen fremden Auftrag als beendet.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldDropVolatileClaim_WhenLeaseIsLost()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.ConfigureIssue(7);
        await AddLocalRepositoryAsync(fixture);
        await ConfigureRemoteStatusAsync(fixture);
        var harness = new PullApiHarness();
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.StealLease(order.OrderId);
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.ClaimCount(order.OrderId).Should().Be(2, "die Verlängerung wurde versucht und vom Server owner-gebunden abgelehnt");
        harness.Completions.Should().BeEmpty();
    }

    /// <summary>Der Start-/Periodikabgleich beschränkt sich nicht auf die erste zehnerseitige
    /// Serverseite: Ein beim Start vorgefundener größerer Puffer wird im selben Abgleichlauf
    /// batchweise vollständig übernommen, während die Server-Lease jede bereits übernommene
    /// Seite sofort aus dem erneuten Angebot entfernt.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldDrainAllPendingBatches_InSingleStartupReconciliation()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.ConfigureIssue(7);
        await AddLocalRepositoryAsync(fixture);
        await ConfigureRemoteStatusAsync(fixture);
        var harness = new PullApiHarness();
        var orders = Enumerable.Range(0, 12)
            .Select(_ => CreateOrder(fixture, "$Softwareschmiede bitte umsetzen"))
            .ToArray();
        foreach (var order in orders)
            harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        orders.Should().OnlyContain(o => harness.ClaimCount(o.OrderId) == 1);
        harness.PendingRequestCount.Should().Be(3, "zehn Aufträge, zwei Aufträge und die abschließende leere Bestätigung");
    }

    /// <summary>Der fachliche Neustart-Fall: Eine neue Dienstinstanz ohne flüchtige Claims
    /// findet einen während des App-Ausfalls lease-frei gewordenen Auftrag erneut im
    /// Server-Puffer, übernimmt ihn atomar und dedupliziert das bereits aufgenommene
    /// Kernereignis über denselben EventKey statt eine zweite Bearbeitung zu erzeugen.</summary>
    [Fact]
    public async Task RunOnceAsync_AfterRestart_ShouldReclaimExpiredLease_WithoutDuplicateCoreEvent()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.ConfigureIssue(7);
        await AddLocalRepositoryAsync(fixture);
        await ConfigureRemoteStatusAsync(fixture);
        var harness = new PullApiHarness();
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        harness.Add(order);
        var beforeCrash = CreateService(fixture, harness);

        await beforeCrash.RunOnceAsync(TestContext.Current.CancellationToken);
        harness.ClaimCount(order.OrderId).Should().Be(1);

        // App-Ausfall ohne Endmeldung: Der flüchtige Client-Zustand geht verloren; der
        // Serverauftrag bleibt bestehen und wird erst durch den Lease-Ablauf wieder abholbar.
        harness.ExpireLease(order.OrderId);
        var afterRestart = CreateService(fixture, harness);
        await afterRestart.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.ClaimCount(order.OrderId).Should().Be(2, "die neue Instanz übernimmt den lease-freien Auftrag erneut");
        harness.OwnerOf(order.OrderId).Should().NotBeNull();
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        (await db.ScmIncomingEvents.CountAsync(x => x.EventKey == order.Event.EventKey, TestContext.Current.CancellationToken))
            .Should().Be(1, "die erneute Auftragseinlieferung wird über den konsistenten EventKey dedupliziert");
    }

    /// <summary>Ein Fehler vor der Kernaufnahme wird als Failed mit Diagnose zurückgemeldet,
    /// statt den Serverauftrag ohne Endmeldung verfallen zu lassen.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldReportFailed_WhenIngestionThrows()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        fixture.Git.As<IScmEventSource>().Setup(x => x.GetEventRepositoryAsync(It.IsAny<ScmRepositoryContext>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Repository temporär nicht lesbar"));
        await AddLocalRepositoryAsync(fixture);
        await ConfigureRemoteStatusAsync(fixture);
        var harness = new PullApiHarness();
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.Completions.Should().ContainSingle(x => x.OrderId == order.OrderId
            && x.Status == ScmWorkOrderCompletionKind.Failed
            && x.Error != null && x.Error.Contains("Aufnahme in den generischen Ereigniskern fehlgeschlagen"));
    }

    /// <summary>Ein auslösender Auftrag ohne auflösbare Aufgabe ist keine erfolgreiche Filterung:
    /// der Kern verwirft die Beobachtung nachvollziehbar, der Serverauftrag erhält Failed statt Completed.</summary>
    [Fact]
    public async Task RunOnceAsync_ShouldReportFailed_WhenTriggeredTaskCannotBeResolved()
    {
        await using var fixture = new ScmDispatchFixture();
        await fixture.InitializeAsync();
        await AddLocalRepositoryAsync(fixture);
        await ConfigureRemoteStatusAsync(fixture);
        var harness = new PullApiHarness();
        var order = CreateOrder(fixture, "$Softwareschmiede bitte umsetzen");
        harness.Add(order);
        var sut = CreateService(fixture, harness);

        await sut.RunOnceAsync(TestContext.Current.CancellationToken);
        await sut.RunOnceAsync(TestContext.Current.CancellationToken);

        harness.Completions.Should().ContainSingle(x => x.OrderId == order.OrderId
            && x.Status == ScmWorkOrderCompletionKind.Failed
            && x.Error == ScmEventStore.UnassignedDiagnostic);
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        (await db.ScmIncomingEvents.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    private static ScmWorkOrderPullService CreateService(ScmDispatchFixture fixture, PullApiHarness harness)
    {
        var credentials = new InMemoryCredentialStore();
        credentials.SetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget, "relay-secret");
        return new ScmWorkOrderPullService(
            fixture.Services.GetRequiredService<IServiceScopeFactory>(),
            fixture.Time,
            fixture.Services.GetRequiredService<IOptions<ScmEventOptions>>(),
            fixture.Services.GetRequiredService<ScmEventStartupGate>(),
            new ScmWorkOrderPullClient(new HttpClient(harness)),
            credentials,
            NullLogger<ScmWorkOrderPullService>.Instance);
    }

    private static async Task ConfigureRemoteStatusAsync(ScmDispatchFixture fixture)
    {
        using var scope = fixture.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        await settings.SetRemoteStatusEnabledAsync(true, TestContext.Current.CancellationToken);
        await settings.SetRemoteStatusUrlAsync("https://status.example.org/status", TestContext.Current.CancellationToken);
    }

    private static async Task AddLocalRepositoryAsync(ScmDispatchFixture fixture)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var project = new Project { Id = Guid.NewGuid(), Name = "SCM" };
        var repository = new GitRepository
        {
            Id = Guid.NewGuid(),
            ProjectId = project.Id,
            RepositoryUrl = "owner/repo",
            RepositoryName = "repo",
            PluginType = fixture.Repository.ProviderPrefix,
            Active = true,
        };
        db.AddRange(project, repository);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static ScmWorkOrderDto CreateOrder(ScmDispatchFixture fixture, string body)
    {
        var serverRepository = fixture.Repository with
        {
            ViewerId = "installation-1",
            ViewerLogin = "github-app",
            CanWrite = false,
        };
        var now = DateTimeOffset.UtcNow;
        var observation = new ScmEventObservation(new ScmEventReference(serverRepository, ScmReferenceKind.Issue, 7),
            ScmContentKind.Description, "I_7", null, now, now, null, "U_1", "owner", null, null,
            body, "https://github.com/owner/repo/issues/7", now);
        return new ScmWorkOrderDto(Guid.NewGuid(), serverRepository.ProviderPrefix, "installation", "issues.opened",
            "Issue", 7, "I_7", observation.Url, now, 0, now, null, observation);
    }

    private sealed record CompletionRecord(Guid OrderId, ScmWorkOrderCompletionKind Status, string? Error);

    /// <summary>Kleines zustandsbehaftetes Serverdouble: ausstehende unreservierte Aufträge,
    /// owner-gebundene Claims, Releases und Completions. Es modelliert die atomare Serverzusage;
    /// die Serverimplementierung selbst ist durch Schritt-6-Tests abgedeckt.</summary>
    private sealed class PullApiHarness : HttpMessageHandler
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private readonly Dictionary<Guid, ServerOrder> _orders = [];

        public List<CompletionRecord> Completions { get; } = [];
        public int PendingRequestCount { get; private set; }
        public string? ClaimOwnerOverride { get; set; }

        public void Add(ScmWorkOrderDto order) => _orders.Add(order.OrderId, new ServerOrder(order));

        public void StealLease(Guid orderId)
        {
            _orders[orderId].Owner = "other-instance";
            _orders[orderId].LeaseUntilUtc = DateTimeOffset.UtcNow.AddMinutes(3);
        }

        public void ExpireLease(Guid orderId) => _orders[orderId].LeaseUntilUtc = DateTimeOffset.UtcNow.AddSeconds(-1);

        public string? OwnerOf(Guid orderId) => _orders[orderId].Owner;

        public int ClaimCount(Guid orderId) => _orders[orderId].ClaimCount;

        public int ReleaseCount(Guid orderId) => _orders.TryGetValue(orderId, out var order) ? order.ReleaseCount : 0;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (request.Method == HttpMethod.Get && path.EndsWith("/pending", StringComparison.Ordinal))
            {
                PendingRequestCount++;
                var now = DateTimeOffset.UtcNow;
                var maxCountText = request.RequestUri?.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Split('=', 2))
                    .Where(x => x.Length == 2 && x[0] == "maxCount")
                    .Select(x => x[1])
                    .FirstOrDefault();
                var maxCount = int.TryParse(maxCountText, out var parsedMaxCount) ? parsedMaxCount : 10;
                var pending = _orders.Values.Where(x => x.Completion is null
                        && (x.Owner is null || x.LeaseUntilUtc is null || x.LeaseUntilUtc <= now))
                    .Select(x => x.Dto)
                    .Take(maxCount)
                    .ToArray();
                return Json(new ScmWorkOrderPendingResponse(ScmWorkOrderPullProtocolVersion.Current, pending));
            }

            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var versionIndex = Array.IndexOf(segments, "v1");
            var orderId = Guid.Parse(segments[versionIndex + 1]);
            var action = string.Join('/', segments.Skip(versionIndex + 2));
            var order = _orders[orderId];
            using var document = body is null ? null : JsonDocument.Parse(body);
            var instanceId = document?.RootElement.GetProperty("instanceId").GetString() ?? string.Empty;

            if (action == "claims")
            {
                order.ClaimCount++;
                var now = DateTimeOffset.UtcNow;
                var leaseActive = order.LeaseUntilUtc is not null && order.LeaseUntilUtc > now;
                if (order.Completion is not null || (leaseActive && order.Owner is not null && order.Owner != instanceId))
                    return Json(new ScmWorkOrderClaimResponse(false, null, null, "already-claimed-or-not-due"), HttpStatusCode.Conflict);
                if (ClaimOwnerOverride is not null)
                {
                    order.Owner = ClaimOwnerOverride;
                    order.LeaseUntilUtc = now.AddMinutes(3);
                    return Json(new ScmWorkOrderClaimResponse(false, null, null, "already-claimed-or-not-due"), HttpStatusCode.Conflict);
                }
                order.Owner = instanceId;
                order.LeaseUntilUtc = now.AddSeconds(180);
                return Json(new ScmWorkOrderClaimResponse(true, order.Dto, order.LeaseUntilUtc, null));
            }

            if (action == "claims/release")
            {
                order.ReleaseCount++;
                if (order.Owner != instanceId)
                    return Json(new ScmWorkOrderReleaseResponse(false, "not-owner"), HttpStatusCode.Conflict);
                order.Owner = null;
                return Json(new ScmWorkOrderReleaseResponse(true, null));
            }

            if (action == "completion")
            {
                var completion = JsonSerializer.Deserialize<ScmWorkOrderCompletionRequest>(body!, JsonOptions)!;
                if (order.Owner != instanceId || order.Completion is not null)
                    return Json(new ScmWorkOrderCompletionResponse(false, null, "not-owner-or-already-completed"), HttpStatusCode.Conflict);
                order.Completion = completion;
                Completions.Add(new CompletionRecord(orderId, completion.Status, completion.Error));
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
            public int ReleaseCount { get; set; }
            public ScmWorkOrderCompletionRequest? Completion { get; set; }
        }
    }
}
