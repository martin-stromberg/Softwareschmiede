using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Status;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Tests der Dedup-Matrix des Repository-Katalogs über alle Erkennungsquellen.</summary>
public sealed class RepositoryCatalogServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_responder(request));
    }

    private sealed class TestHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;

        public TestHttpClientFactory(HttpMessageHandler handler)
        {
            _client = new HttpClient(handler) { BaseAddress = new Uri("https://api.github.test/") };
        }

        /// <inheritdoc/>
        public HttpClient CreateClient(string name) => _client;
    }

    private sealed class Arrangement : IDisposable
    {
        private readonly string _tempDirectory;

        public Arrangement(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            Db = new StatusServerTestDb();
            Time = new MutableTimeProvider(Now);
            Store = new RepositoryStatisticsStore(Db.Context, Time);
            InstallationStore = new GitHubAppInstallationStore(Db.Context, Time);

            _tempDirectory = Path.Combine(Path.GetTempPath(), "sws-catalog-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDirectory);
            var storage = new ProtectedSecretStorage(_tempDirectory, "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");
            var connections = new GitHubAppConnectionService(Db.Context, storage, Time);
            var authClient = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("{}"),
            }))
            { BaseAddress = new Uri("https://api.github.test/") };
            var appAuth = new GitHubAppAuthService(authClient, connections, Time);
            var tokenCache = new GitHubInstallationTokenCache(Time);
            var apiClient = new GitHubRepositoryStatisticsApiClient(new TestHttpClientFactory(new FakeHandler(responder)), Time);
            var gitHubOptions = Microsoft.Extensions.Options.Options.Create(new GitHubOptions());
            var accessService = new GitHubStatisticsAccessService(
                InstallationStore, appAuth, tokenCache, apiClient, gitHubOptions, Time);
            var resolver = new GitHubRepositoryIdentityResolver(
                InstallationStore,
                accessService,
                apiClient,
                new GitHubRepositoryIdentityResolutionCache(Time),
                Store,
                gitHubOptions);
            Catalog = new RepositoryCatalogService(Store, resolver, InstallationStore, Db.Context, gitHubOptions);
        }

        public StatusServerTestDb Db { get; }

        public MutableTimeProvider Time { get; }

        public RepositoryStatisticsStore Store { get; }

        public GitHubAppInstallationStore InstallationStore { get; }

        public RepositoryCatalogService Catalog { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            Db.Dispose();
            try
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static HttpResponseMessage RepositoryJson(long id, string fullName)
    {
        var parts = fullName.Split('/');
        var json = "{\"id\":" + id + ",\"name\":\"" + parts[1] + "\",\"full_name\":\"" + fullName
            + "\",\"html_url\":\"https://github.com/" + fullName + "\",\"created_at\":\"2024-01-01T00:00:00Z\"}";
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private static GitHubRepositoryStatus StatusEntry(string displayName, long? repositoryId, bool isAutoDiscovered)
        => new(displayName, "https://github.com/" + displayName, [], [], null, Now, null, null)
        {
            RepositoryId = repositoryId,
            IsAutoDiscovered = isAutoDiscovered,
        };

    private static byte[] WebhookPayload(long id, string fullName)
        => Encoding.UTF8.GetBytes("{\"repository\":{\"id\":" + id + ",\"full_name\":\"" + fullName + "\"}}");

    private async Task SeedScmWorkOrderAsync(Arrangement arrangement, string host, string? numericId, string owner, string name)
    {
        arrangement.Db.Context.ScmWorkOrders.Add(new ScmWorkOrder
        {
            Id = Guid.NewGuid(),
            ScmType = "github",
            ProviderInstallationKey = "key",
            Host = host,
            RepositoryId = owner + "/" + name,
            NumericRepositoryId = numericId,
            RepositoryOwner = owner,
            RepositoryName = name,
            EventType = "push",
            ReferenceKind = "issue",
            ReferenceNumber = 1,
            ReferenceNodeId = "node",
            ReferenceUrl = "https://github.com/" + owner + "/" + name + "/issues/1",
            EventTimestampUtc = Now,
            Status = ScmWorkOrderStatus.Pending,
            EventJson = "{}",
            EventKey = Guid.NewGuid().ToString("N"),
            EventVersionKey = Guid.NewGuid().ToString("N"),
            DeduplicationKey = Guid.NewGuid().ToString("N"),
            // Jede Zeile erhält einen eigenen Transportstrom: der eindeutige Index auf
            // (EventStreamKey, ServerSequence) aus der Consumer-Sequenz-Nachrüstung verbietet
            // mehrere Zeilen mit dem leeren Standardstrom und Sequenz 0.
            EventStreamKey = "test-stream-" + Guid.NewGuid().ToString("N"),
            ServerSequence = 1,
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<Guid> SeedConnectionAsync(Arrangement arrangement)
    {
        var connectionId = Guid.NewGuid();
        arrangement.Db.Context.GitHubAppConnections.Add(new GitHubAppConnection
        {
            Id = connectionId,
            Name = "Test-App",
            AppId = 12345,
            CreatedUtc = Now,
            UpdatedUtc = Now,
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return connectionId;
    }

    /// <summary>DedupMatrix DieselbeIdUeberAlleQuellenGenauEinmal.</summary>
    [Fact]
    public async Task DedupMatrix_DieselbeIdUeberAlleQuellenGenauEinmal()
    {
        using var arrangement = new Arrangement(request =>
            request.RequestUri!.AbsolutePath.Contains("repos/octo/demo", StringComparison.OrdinalIgnoreCase)
                ? RepositoryJson(42, "octo/demo")
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });

        // Quelle 1+2: Konfiguration und Auto-Discovery (Statusaggregation).
        await arrangement.Catalog.UpsertFromStatusRepositoriesAsync(
            [StatusEntry("octo/demo", 42, isAutoDiscovered: false)],
            TestContext.Current.CancellationToken);
        await arrangement.Catalog.UpsertFromStatusRepositoriesAsync(
            [StatusEntry("octo/demo", 42, isAutoDiscovered: true)],
            TestContext.Current.CancellationToken);

        // Quelle 3: GitHub-App-Installation.
        var connectionId = await SeedConnectionAsync(arrangement);
        await arrangement.InstallationStore.UpsertInstallationAsync(connectionId, 5001, "octo", "Organization", TestContext.Current.CancellationToken);
        await arrangement.InstallationStore.AddRepositoriesAsync(
            connectionId, 5001, [new GitHubInstallationRepositoryInfo(42, "octo/demo")], TestContext.Current.CancellationToken);

        // Quelle 5: SCM-Arbeitsauftrag.
        await SeedScmWorkOrderAsync(arrangement, "github.com", "42", "octo", "demo");
        await arrangement.Catalog.EnsureSystemSourcesAsync(TestContext.Current.CancellationToken);

        // Quelle 4: Webhook.
        (await arrangement.Catalog.IngestWebhookRepositoryAsync(WebhookPayload(42, "octo/demo"), TestContext.Current.CancellationToken))
            .Should().BeTrue();

        // Quelle 6: App-Snapshot (IssueUrl wird numerisch aufgelöst).
        var snapshot = new StatusSnapshot
        {
            InstanceId = "inst",
            CreatedUtc = Now,
            WorkItems =
            [
                new StatusSnapshotWorkItem
                {
                    Title = "t",
                    Status = "s",
                    IssueUrl = "https://github.com/octo/demo/issues/7",
                },
            ],
        };
        var view = new InstanceSnapshotView("inst", null, snapshot, true, Now, Now, false);
        await arrangement.Catalog.AnalyzeAppSnapshotsAsync([view], TestContext.Current.CancellationToken);

        var entries = await arrangement.Db.Context.GitHubRepositoryCatalogEntries
            .ToListAsync(TestContext.Current.CancellationToken);
        entries.Should().ContainSingle("dieselbe numerische Id erzeugt über alle sechs Quellen genau einen Eintrag");
        var expected = (int)(RepositoryDiscoverySource.Configured
            | RepositoryDiscoverySource.AutoDiscovered
            | RepositoryDiscoverySource.AppInstallation
            | RepositoryDiscoverySource.Webhook
            | RepositoryDiscoverySource.ScmEvent
            | RepositoryDiscoverySource.AppSnapshot);
        entries[0].Sources.Should().Be(expected);
        entries[0].RepositoryId.Should().Be(42);
    }

    /// <summary>DedupMatrix UmbenennungAktualisiertKanonischenNamenOhneDublette.</summary>
    [Fact]
    public async Task DedupMatrix_UmbenennungAktualisiertKanonischenNamenOhneDublette()
    {
        using var arrangement = new Arrangement(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });

        await arrangement.Catalog.IngestWebhookRepositoryAsync(WebhookPayload(42, "octo/demo-alt"), TestContext.Current.CancellationToken);
        await arrangement.Catalog.IngestWebhookRepositoryAsync(WebhookPayload(42, "octo/demo-neu"), TestContext.Current.CancellationToken);

        var entries = await arrangement.Db.Context.GitHubRepositoryCatalogEntries
            .ToListAsync(TestContext.Current.CancellationToken);
        entries.Should().ContainSingle();
        entries[0].FullName.Should().Be("octo/demo-neu", "die numerische Id entscheidet bei Umbenennung");
        entries[0].FullNameNormalized.Should().Be("octo/demo-neu");
    }

    /// <summary>Systemquellen NichtGithubHostUndFehlendeNumerischeIdErzeugenKeinenEintrag.</summary>
    [Fact]
    public async Task Systemquellen_NichtGithubHostUndFehlendeNumerischeIdErzeugenKeinenEintrag()
    {
        using var arrangement = new Arrangement(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });

        await SeedScmWorkOrderAsync(arrangement, "gitlab.example.com", "42", "octo", "demo");
        await SeedScmWorkOrderAsync(arrangement, "github.com", null, "octo", "demo");
        await SeedScmWorkOrderAsync(arrangement, "github.com", "nicht-numerisch", "octo", "demo");

        await arrangement.Catalog.EnsureSystemSourcesAsync(TestContext.Current.CancellationToken);

        var count = await arrangement.Db.Context.GitHubRepositoryCatalogEntries
            .CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(0, "nur github.com mit numerisch parsebarer Id erzeugt einen Eintrag");
    }

    /// <summary>Webhook PayloadOhneRepositoryErzeugtKeinenEintrag.</summary>
    [Fact]
    public async Task Webhook_PayloadOhneRepositoryErzeugtKeinenEintrag()
    {
        using var arrangement = new Arrangement(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });

        var result = await arrangement.Catalog.IngestWebhookRepositoryAsync(
            Encoding.UTF8.GetBytes("{\"action\":\"opened\"}"), TestContext.Current.CancellationToken);

        result.Should().BeFalse();
        var count = await arrangement.Db.Context.GitHubRepositoryCatalogEntries
            .CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(0);
    }

    /// <summary>WebhookBackfill VerarbeitetHistorischeDeliveriesBatchweise.</summary>
    [Fact]
    public async Task WebhookBackfill_VerarbeitetHistorischeDeliveriesBatchweise()
    {
        using var arrangement = new Arrangement(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });
        var connectionId = await SeedConnectionAsync(arrangement);

        for (var index = 0; index < 5; index++)
        {
            arrangement.Db.Context.GitHubWebhookDeliveries.Add(new GitHubWebhookDelivery
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                DeliveryId = "delivery-" + index,
                EventType = "push",
                PayloadSha256 = "hash-" + index,
                ReceivedUtc = Now.AddMinutes(index),
                RawPayload = WebhookPayload(100 + index, "octo/repo-" + index),
            });
        }

        // Zwei historische Deliverys desselben Repositories: keine Dublette.
        arrangement.Db.Context.GitHubWebhookDeliveries.Add(new GitHubWebhookDelivery
        {
            Id = Guid.NewGuid(),
            ConnectionId = connectionId,
            DeliveryId = "delivery-dup",
            EventType = "push",
            PayloadSha256 = "hash-dup",
            ReceivedUtc = Now.AddMinutes(9),
            RawPayload = WebhookPayload(100, "octo/repo-0"),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var processed = await arrangement.Catalog.BackfillWebhookRepositoriesAsync(2, TestContext.Current.CancellationToken);

        processed.Should().Be(6);
        var count = await arrangement.Db.Context.GitHubRepositoryCatalogEntries
            .CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(5, "die Duplikat-Delivery erzeugt keinen zweiten Katalogeintrag");
    }

    /// <summary>StatusRepositories OhneNumerischeIdWirdNichtGeraten.</summary>
    [Fact]
    public async Task StatusRepositories_OhneNumerischeIdWirdNichtGeraten()
    {
        using var arrangement = new Arrangement(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });

        await arrangement.Catalog.UpsertFromStatusRepositoriesAsync(
            [StatusEntry("octo/demo", null, isAutoDiscovered: false)],
            TestContext.Current.CancellationToken);

        var count = await arrangement.Db.Context.GitHubRepositoryCatalogEntries
            .CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(0, "ohne aufgelöste numerische Id wird kein Katalogeintrag geraten");
    }

    /// <summary>N4: Der gebündelte Backfill verarbeitet einen Batch mit gemischten Payloads
    /// (ungültige, mehrfache und verschiedene Repositories) korrekt: Ungültige Zeilen werden
    /// übersprungen, Duplikate desselben Repositories werden quellenverbindend zusammengeführt,
    /// und das Ergebnis entspricht exakt dem der früheren zeilenweisen Verarbeitung.</summary>
    [Fact]
    public async Task WebhookBackfill_GebuendeltVerarbeitetGemischtePayloadsKorrekt()
    {
        using var arrangement = new Arrangement(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });
        var connectionId = await SeedConnectionAsync(arrangement);

        void AddDelivery(string suffix, byte[] payload, int minute)
        {
            arrangement.Db.Context.GitHubWebhookDeliveries.Add(new GitHubWebhookDelivery
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                DeliveryId = "delivery-" + suffix,
                EventType = "push",
                PayloadSha256 = "hash-" + suffix,
                ReceivedUtc = Now.AddMinutes(minute),
                RawPayload = payload,
            });
        }

        // Ein Batch (batchSize 10): ungültige Payload, zwei Deliverys desselben Repositories,
        // ein weiteres Repository sowie eine Payload ohne vollständigen Namen.
        AddDelivery("invalid", Encoding.UTF8.GetBytes("{\"action\":\"opened\"}"), 0);
        AddDelivery("a1", WebhookPayload(500, "octo/repo-a"), 1);
        AddDelivery("a2", WebhookPayload(500, "octo/repo-a"), 2);
        AddDelivery("b1", WebhookPayload(501, "octo/repo-b"), 3);
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var processed = await arrangement.Catalog.BackfillWebhookRepositoriesAsync(10, TestContext.Current.CancellationToken);

        processed.Should().Be(4, "alle Zeilen werden als verarbeitet gezählt, auch die ungültige");
        var entries = await arrangement.Db.Context.GitHubRepositoryCatalogEntries
            .OrderBy(e => e.RepositoryId)
            .ToListAsync(TestContext.Current.CancellationToken);
        entries.Should().HaveCount(2, "die Duplikat-Delivery erzeugt keinen zweiten Katalogeintrag");
        entries[0].RepositoryId.Should().Be(500);
        entries[0].FullName.Should().Be("octo/repo-a");
        entries[0].Sources.Should().Be((int)RepositoryDiscoverySource.Webhook);
        entries[1].RepositoryId.Should().Be(501);
        entries[1].FullName.Should().Be("octo/repo-b");
    }
}
