using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Status;
using Softwareschmiede.StatusServer.Tests.TestSupport;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>N3-Regressionstests der Request-Pfad-Latenz der Katalog-Identitätsauflösung:
/// bereits positiv katalogisierte Kandidaten werden ohne erneuten externen GitHub-Request
/// verwendet, und die synchrone Auflösung unbekannter Kandidaten ist je Aufruf begrenzt.</summary>
public sealed class RepositoryCatalogServiceResolutionTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        public int RequestCount;

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref RequestCount);
            return Task.FromResult(_responder(request));
        }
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
            var installationStore = new GitHubAppInstallationStore(Db.Context, Time);

            _tempDirectory = Path.Combine(Path.GetTempPath(), "sws-resolution-test-" + Guid.NewGuid().ToString("N"));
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
            Handler = new FakeHandler(responder);
            var apiClient = new GitHubRepositoryStatisticsApiClient(new TestHttpClientFactory(Handler), Time);
            var gitHubOptions = Microsoft.Extensions.Options.Options.Create(new GitHubOptions());
            var accessService = new GitHubStatisticsAccessService(
                installationStore, appAuth, tokenCache, apiClient, gitHubOptions, Time);
            var resolver = new GitHubRepositoryIdentityResolver(
                installationStore,
                accessService,
                apiClient,
                new GitHubRepositoryIdentityResolutionCache(Time),
                Store,
                gitHubOptions);
            Catalog = new RepositoryCatalogService(Store, resolver, installationStore, Db.Context, gitHubOptions);
        }

        public StatusServerTestDb Db { get; }

        public MutableTimeProvider Time { get; }

        public RepositoryStatisticsStore Store { get; }

        public FakeHandler Handler { get; }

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

    private static InstanceSnapshotView SnapshotWithIssueUrls(params string[] fullNames)
    {
        var snapshot = new StatusSnapshot
        {
            InstanceId = "inst",
            CreatedUtc = Now,
            WorkItems = fullNames.Select((fullName, index) => new StatusSnapshotWorkItem
            {
                Title = "t" + index,
                Status = "s",
                IssueUrl = "https://github.com/" + fullName + "/issues/" + (index + 1),
            }).ToList(),
        };
        return new InstanceSnapshotView("inst", null, snapshot, true, Now, Now, false);
    }

    /// <summary>N3: Ein bereits positiv katalogisierter Kandidat wird bei der Snapshot-Analyse
    /// ohne erneuten externen GitHub-Request verwendet — auch nach Ablauf des reinen
    /// In-Memory-Auflösungscache, weil die numerische Identität im kumulativen Katalog bekannt ist.</summary>
    [Fact]
    public async Task AnalyzeAppSnapshots_KatalogisierterKandidatErzeugtKeinenExternenRequest()
    {
        using var arrangement = new Arrangement(_ => throw new InvalidOperationException(
            "kein externer Request erwartet — der Katalog beantwortet die Identität"));
        await arrangement.Store.UpsertCatalogEntryAsync(
            42, "octo", "demo", null, null, RepositoryDiscoverySource.Configured, true,
            TestContext.Current.CancellationToken);

        var resolved = await arrangement.Catalog.AnalyzeAppSnapshotsAsync(
            [SnapshotWithIssueUrls("octo/demo")], TestContext.Current.CancellationToken);

        arrangement.Handler.RequestCount.Should().Be(0,
            "die positive Katalogbekanntheit ersetzt die erneute externe Auflösung vollständig");
        var entries = await arrangement.Db.Context.GitHubRepositoryCatalogEntries
            .ToListAsync(TestContext.Current.CancellationToken);
        entries.Should().ContainSingle();
        entries[0].RepositoryId.Should().Be(42);
    }

    /// <summary>N3: Bei mehreren unbekannten Kandidaten ist die synchrone Auflösung je Aufruf
    /// begrenzt; der nächste Aufruf löst die übrigen nach, ohne die bereits katalogisierten
    /// erneut extern aufzulösen. Die Gesamtzahl externer Requests sinkt dadurch auf genau
    /// einen je tatsächlich unbekanntem Kandidaten.</summary>
    [Fact]
    public async Task AnalyzeAppSnapshots_UnbekannteKandidatenWerdenBegrenztUndNachgezogen()
    {
        HttpResponseMessage Responder(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.StartsWith("/repos/octo/repo-", StringComparison.Ordinal))
            {
                var suffix = path["/repos/octo/repo-".Length..];
                return RepositoryJson(1000 + int.Parse(suffix), "octo/repo-" + suffix);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
        }

        using var arrangement = new Arrangement(Responder);
        var candidates = Enumerable.Range(0, 6).Select(index => "octo/repo-" + index).ToArray();
        var limit = RepositoryCatalogService.MaxSynchronousResolutionsPerInvocation;

        var firstRun = await arrangement.Catalog.AnalyzeAppSnapshotsAsync(
            [SnapshotWithIssueUrls(candidates)], TestContext.Current.CancellationToken);

        firstRun.Should().Be(limit, "je Aufruf werden höchstens die begrenzte Anzahl unbekannter Kandidaten aufgelöst");
        arrangement.Handler.RequestCount.Should().Be(limit,
            "jede Auflösung ist genau ein anonymer externer Request (keine Installationen, kein PAT)");

        var afterFirst = await arrangement.Db.Context.GitHubRepositoryCatalogEntries
            .CountAsync(TestContext.Current.CancellationToken);
        afterFirst.Should().Be(limit);

        // Zweiter Aufruf mit derselben Snapshot-Lage: die bereits katalogisierten Kandidaten
        // werden übersprungen, nur die übrigen erzeugen externe Requests.
        arrangement.Handler.RequestCount = 0;
        var secondRun = await arrangement.Catalog.AnalyzeAppSnapshotsAsync(
            [SnapshotWithIssueUrls(candidates)], TestContext.Current.CancellationToken);

        secondRun.Should().Be(candidates.Length - limit);
        arrangement.Handler.RequestCount.Should().Be(candidates.Length - limit,
            "nur die noch unbekannten Kandidaten erzeugen externe Requests");

        // Dritter Aufruf: alles katalogisiert — kein einziger externer Request mehr.
        arrangement.Handler.RequestCount = 0;
        var thirdRun = await arrangement.Catalog.AnalyzeAppSnapshotsAsync(
            [SnapshotWithIssueUrls(candidates)], TestContext.Current.CancellationToken);

        thirdRun.Should().Be(0);
        arrangement.Handler.RequestCount.Should().Be(0,
            "vollständig katalogisierte Snapshot-Kandidaten erzeugen keinerlei externe Requests mehr");

        var total = await arrangement.Db.Context.GitHubRepositoryCatalogEntries
            .CountAsync(TestContext.Current.CancellationToken);
        total.Should().Be(candidates.Length);
    }
}
