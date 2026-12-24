using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Tests des <see cref="GitHubRepositoryIdentityResolver"/>: Kandidatenreihenfolge,
/// Positiv-/Negativcache, kontrolliertes 404/403/429/5xx-Verhalten, Katalog-Upsert und
/// nachgewiesene Token-Freiheit der anonymen Anfragen.</summary>
public sealed class GitHubRepositoryIdentityResolverTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        public List<(string Uri, string? Authorization)> Requests { get; } = [];

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString()));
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

        public Arrangement(Func<HttpRequestMessage, HttpResponseMessage> responder, string? pat = null)
        {
            Db = new StatusServerTestDb();
            Time = new MutableTimeProvider(Now);
            Store = new RepositoryStatisticsStore(Db.Context, Time);
            Handler = new FakeHandler(responder);

            _tempDirectory = Path.Combine(Path.GetTempPath(), "sws-resolver-test-" + Guid.NewGuid().ToString("N"));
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
            var apiClient = new GitHubRepositoryStatisticsApiClient(new TestHttpClientFactory(Handler), Time);
            var installationStore = new GitHubAppInstallationStore(Db.Context, Time);
            var accessService = new GitHubStatisticsAccessService(
                installationStore,
                appAuth,
                tokenCache,
                apiClient,
                Microsoft.Extensions.Options.Options.Create(new GitHubOptions { Token = pat }),
                Time);
            Cache = new GitHubRepositoryIdentityResolutionCache(Time);
            Resolver = new GitHubRepositoryIdentityResolver(
                installationStore,
                accessService,
                apiClient,
                Cache,
                Store,
                Microsoft.Extensions.Options.Options.Create(new GitHubOptions { Token = pat }));
        }

        public StatusServerTestDb Db { get; }

        public MutableTimeProvider Time { get; }

        public RepositoryStatisticsStore Store { get; }

        public FakeHandler Handler { get; }

        public GitHubRepositoryIdentityResolutionCache Cache { get; }

        public GitHubRepositoryIdentityResolver Resolver { get; }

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
                // Temp-Verzeichnis kann im Fehlerfall verbleiben.
            }
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static readonly string MetadataJson =
        "{\"id\":123456789,\"name\":\"demo\",\"full_name\":\"octo/demo\",\"html_url\":\"https://github.com/octo/demo\",\"created_at\":\"2024-01-15T10:00:00Z\"}";

    /// <summary>Positive Auflösung über den anonymen Kandidaten schreibt den Katalogeintrag
    /// und sendet nachweislich keinen Authorization-Header.</summary>
    [Fact]
    public async Task Resolve_PositiveAufloesungSchreibtKatalogOhneToken()
    {
        using var arrangement = new Arrangement(_ => Json(MetadataJson));

        var id = await arrangement.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.Configured, updateCanonicalMetadata: true, TestContext.Current.CancellationToken);

        id.Should().Be(123456789);
        var entry = await arrangement.Db.Context.GitHubRepositoryCatalogEntries.SingleAsync(TestContext.Current.CancellationToken);
        entry.RepositoryId.Should().Be(123456789);
        entry.FullName.Should().Be("octo/demo");
        (entry.Sources & (int)RepositoryDiscoverySource.Configured).Should().Be((int)RepositoryDiscoverySource.Configured);
        arrangement.Handler.Requests.Should().OnlyContain(r => r.Authorization == null,
            "ohne Installationen und PAT ist nur der anonyme Kandidat aktiv");
        arrangement.Handler.Requests.Should().ContainSingle(r => r.Uri.Contains("/repos/octo/demo"),
            "die Auflösung erfolgt über den owner/name-Endpunkt");
    }

    /// <summary>Der Positivcache bedient die zweite Auflösung ohne erneuten API-Request.</summary>
    [Fact]
    public async Task Resolve_PositivcacheVermeidetZweitenApiRequest()
    {
        using var arrangement = new Arrangement(_ => Json(MetadataJson));

        var first = await arrangement.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);
        var requestsAfterFirst = arrangement.Handler.Requests.Count;
        var second = await arrangement.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.AppSnapshot, true, TestContext.Current.CancellationToken);

        first.Should().Be(123456789);
        second.Should().Be(first);
        arrangement.Handler.Requests.Count.Should().Be(requestsAfterFirst,
            "die zweite Auflösung kommt aus dem Positivcache");

        // Nach Ablauf der 15-Minuten-Cache-Dauer wird erneut aufgelöst.
        arrangement.Time.Advance(GitHubRepositoryIdentityResolutionCache.EntryLifetime + TimeSpan.FromSeconds(1));
        var third = await arrangement.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.AppSnapshot, true, TestContext.Current.CancellationToken);
        third.Should().Be(first);
        arrangement.Handler.Requests.Count.Should().BeGreaterThan(requestsAfterFirst,
            "nach dem Cache-Ablauf wird die numerische Id erneut bei GitHub geprüft");
    }

    /// <summary>404 auf allen Kandidaten ergibt ein kontrolliertes negatives Ergebnis,
    /// das gecacht wird und keinen weiteren API-Druck erzeugt.</summary>
    [Fact]
    public async Task Resolve_NotFoundAufAllenKandidatenWirdNegativGecacht()
    {
        using var arrangement = new Arrangement(_ => Json("{\"message\":\"Not Found\"}", HttpStatusCode.NotFound), pat: "pat-geheim");

        var first = await arrangement.Resolver.ResolveAsync(
            "octo", "missing", RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);
        first.Should().BeNull();
        var requestsAfterFirst = arrangement.Handler.Requests.Count;
        requestsAfterFirst.Should().Be(2, "PAT- und anonymer Kandidat werden beide ohne Erfolg geprüft");

        var second = await arrangement.Resolver.ResolveAsync(
            "octo", "missing", RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);
        second.Should().BeNull();
        arrangement.Handler.Requests.Count.Should().Be(requestsAfterFirst,
            "das negative Ergebnis wird 15 Minuten gecacht");

        var count = await arrangement.Db.Context.GitHubRepositoryCatalogEntries.CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(0, "eine nicht auflösbare Identität erzeugt keinen geratenen Katalogeintrag");
    }

    /// <summary>403 ohne Rate-Limit-Signale ist ein Kandidatenfehler: der nächste Kandidat wird geprüft.</summary>
    [Fact]
    public async Task Resolve_ForbiddenAufPatFaelltAufAnonymenKandidatenZurueck()
    {
        using var arrangement = new Arrangement(request =>
        {
            if (request.Headers.Authorization is not null)
            {
                return Json("{\"message\":\"Forbidden\"}", HttpStatusCode.Forbidden);
            }

            return Json(MetadataJson);
        }, pat: "pat-geheim");

        var id = await arrangement.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);

        id.Should().Be(123456789, "nach dem 403 des PAT-Kandidaten gewinnt der anonyme Kandidat");
        arrangement.Handler.Requests.Should().Contain(r => r.Authorization == "Bearer pat-geheim");
        arrangement.Handler.Requests.Should().Contain(r => r.Authorization == null);
    }

    /// <summary>429 ist best-effort: die Ausnahme verlässt den Resolver nicht als Seitenfehler
    /// und verbleibende Kandidaten werden geprüft. Ein Rate-Limit ist jedoch eine vorübergehende
    /// Störung und keine Existenzauskunft — das negative Ergebnis wird deshalb bewusst nicht
    /// 15 Minuten negativ gecacht, damit die Route nach Ende der Drosselung sofort wieder funktioniert.</summary>
    [Fact]
    public async Task Resolve_RateLimitWirdNichtNegativGecacht()
    {
        const string pat = "pat-geheim-12345";
        using var arrangement = new Arrangement(_ =>
        {
            var response = Json("{\"message\":\"rate limited\"}", (HttpStatusCode)429);
            response.Headers.Add("X-RateLimit-Remaining", "0");
            response.Headers.Add("X-RateLimit-Reset", "1790000000");
            return response;
        }, pat: pat);

        var id = await arrangement.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);

        id.Should().BeNull("das Rate-Limit darf nicht als unbehandelte Ausnahme in einen Seitenaufruf propagieren");
        arrangement.Handler.Requests.Should().HaveCount(2,
            "PAT- und anonymer Kandidat werden best-effort geprüft, bevor das negative Ergebnis entsteht");
        arrangement.Cache.TryGet("octo/demo", out _).Should().BeFalse(
            "ein vorübergehendes Rate-Limit ist keine Existenzauskunft und wird nicht negativ gecacht");
    }

    /// <summary>5xx-Antworten sind best-effort-Kandidatenfehler, die nicht als Seitenfehler
    /// propagieren. Als vorübergehende Infrastrukturstörung erzeugen sie bewusst keinen
    /// Negativcache-Eintrag: Ein konfiguriertes, tatsächlich existierendes Repository darf
    /// nach einer kurzen GitHub-Störung nicht bis zu 15 Minuten kontrolliert 404en —
    /// nach Störungsende löst die Route ohne Negativcache-Wartezeit sofort wieder auf.</summary>
    [Fact]
    public async Task Resolve_ServerfehlerWerdenNichtNegativGecachtUndHeilenSofort()
    {
        var outage = true;
        using var arrangement = new Arrangement(_ => outage
            ? Json("{\"message\":\"boom\"}", HttpStatusCode.InternalServerError)
            : Json(MetadataJson));

        var id = await arrangement.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);

        id.Should().BeNull("ein GitHub-Serverfehler darf die Statistik- oder Statusseite nicht selbst zum Fehler machen");
        arrangement.Cache.TryGet("octo/demo", out _).Should().BeFalse(
            "vorübergehende Infrastrukturfehler erzeugen keinen 15-minütigen Negativcache");

        // Störungsende: die sofort nächste Auflösung erreicht GitHub erneut und heilt ohne Wartezeit.
        outage = false;
        var healed = await arrangement.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);
        healed.Should().Be(123456789,
            "nach der Störung muss die Auflösung ohne Negativcache-Wartezeit wieder funktionieren");
    }

    /// <summary>Die Normalisierung der Identität ist schreibweisebeständig: Groß-/Kleinschreibung
    /// trifft denselben Cache-Eintrag und erzeugt keinen zusätzlichen API-Request.</summary>
    [Fact]
    public async Task Resolve_NormalisierungIstSchreibweisebestaendig()
    {
        using var arrangement = new Arrangement(_ => Json(MetadataJson));

        await arrangement.Resolver.ResolveAsync(
            "Octo", "DEMO", RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);
        var requestsAfterFirst = arrangement.Handler.Requests.Count;
        var second = await arrangement.Resolver.ResolveAsync(
            "octo", "demo", RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);

        second.Should().Be(123456789);
        arrangement.Handler.Requests.Count.Should().Be(requestsAfterFirst,
            "die normalisierte Form teilt sich denselben Cache-Eintrag");
    }
}
