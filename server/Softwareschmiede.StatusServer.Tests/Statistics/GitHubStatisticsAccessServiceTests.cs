using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Tests der Credential-Matrix des <see cref="GitHubStatisticsAccessService"/>.</summary>
public sealed class GitHubStatisticsAccessServiceTests
{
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

    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed class Arrangement : IDisposable
    {
        private readonly StatusServerTestDb _db;
        private readonly string _tempDirectory;

        public Arrangement(Func<HttpRequestMessage, HttpResponseMessage> responder, string? pat)
        {
            Handler = new FakeHandler(responder);
            Time = new MutableTimeProvider(Now);
            _db = new StatusServerTestDb();
            _tempDirectory = Path.Combine(Path.GetTempPath(), "sws-access-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDirectory);
            var storage = new ProtectedSecretStorage(_tempDirectory, "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");
            var connections = new GitHubAppConnectionService(_db.Context, storage, Time);
            var authClient = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("{}"),
            }))
            { BaseAddress = new Uri("https://api.github.test/") };
            var appAuth = new GitHubAppAuthService(authClient, connections, Time);
            TokenCache = new GitHubInstallationTokenCache(Time);
            var apiClient = new GitHubRepositoryStatisticsApiClient(new TestHttpClientFactory(Handler), Time);
            var installationStore = new GitHubAppInstallationStore(_db.Context, Time);
            Service = new GitHubStatisticsAccessService(
                installationStore,
                appAuth,
                TokenCache,
                apiClient,
                Microsoft.Extensions.Options.Options.Create(new GitHubOptions { Token = pat }),
                Time);
        }

        public FakeHandler Handler { get; }

        public MutableTimeProvider Time { get; }

        public GitHubInstallationTokenCache TokenCache { get; }

        public GitHubStatisticsAccessService Service { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            _db.Dispose();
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
    {
        return new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
    }

    private static readonly string MetadataJson =
        "{\"id\":123456789,\"full_name\":\"octo/demo\",\"html_url\":\"https://github.com/octo/demo\",\"created_at\":\"2024-01-15T10:00:00Z\"}";

    private static Func<HttpRequestMessage, HttpResponseMessage> FullyPublicRepo()
    {
        return request =>
        {
            var uri = request.RequestUri!.ToString();
            if (uri.Contains("/issues"))
            {
                return Json("[]");
            }

            return Json(MetadataJson);
        };
    }

    /// <summary>Öffentliches Repository ohne PAT: Der anonyme Kandidat wird gewählt und sendet keinen Authorization-Header.</summary>
    [Fact]
    public async Task AnonymerKandidat_WirdFuerOeffentlichesRepositoryGewaehlt()
    {
        using var arrangement = new Arrangement(FullyPublicRepo(), pat: null);

        var result = await arrangement.Service.SelectCredentialForScanAsync(123456789, "octo/demo", GitHubRepositoryStatisticsScanKind.Full, null, TestContext.Current.CancellationToken);

        result.Credential.Kind.Should().Be(GitHubRepositoryStatisticsCredentialKind.Anonymous);
        result.Metadata.RepositoryId.Should().Be(123456789);
        arrangement.Handler.Requests.Should().OnlyContain(r => r.Authorization == null,
            "der anonyme Kandidat sendet nachweislich keinen Authorization-Header");
        // Probe: state=all, per_page=1, page=1.
        arrangement.Handler.Requests.Should().Contain(r => r.Uri.Contains("per_page=1") && r.Uri.Contains("page=1"));
    }

    /// <summary>Mit konfiguriertem PAT wird dieser vor dem anonymen Kandidaten gewählt.</summary>
    [Fact]
    public async Task Pat_WirdVorAnonymGewaehlt()
    {
        using var arrangement = new Arrangement(FullyPublicRepo(), pat: "pat-test");

        var result = await arrangement.Service.SelectCredentialForScanAsync(123456789, "octo/demo", GitHubRepositoryStatisticsScanKind.Full, null, TestContext.Current.CancellationToken);

        result.Credential.Kind.Should().Be(GitHubRepositoryStatisticsCredentialKind.Pat);
        arrangement.Handler.Requests.Should().OnlyContain(r => r.Authorization == "Bearer pat-test");
    }

    /// <summary>Ein Kandidat mit lesbaren Metadaten, aber 403 auf der Issues-Probe wird nicht gewählt;
    /// der nächste Kandidat kann den Scan übernehmen.</summary>
    [Fact]
    public async Task Probe403_LaesstKandidatenUeberspringen()
    {
        var responder = (HttpRequestMessage request) =>
        {
            var uri = request.RequestUri!.ToString();
            var isPat = request.Headers.Authorization?.ToString() == "Bearer pat-test";
            if (uri.Contains("/issues"))
            {
                // PAT darf Metadaten lesen, aber die Issues-Probe schlägt mit 403 fehl.
                if (isPat)
                {
                    return new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{}") };
                }

                return Json("[]");
            }

            return Json(MetadataJson);
        };
        using var arrangement = new Arrangement(responder, pat: "pat-test");

        var result = await arrangement.Service.SelectCredentialForScanAsync(123456789, "octo/demo", GitHubRepositoryStatisticsScanKind.Full, null, TestContext.Current.CancellationToken);

        result.Credential.Kind.Should().Be(GitHubRepositoryStatisticsCredentialKind.Anonymous,
            "der anonyme Fallback übernimmt, weil das PAT keine Issues lesen darf");
    }

    /// <summary>Rate-Limit auf der Probe erzeugt kein stilles Durchprobieren aller Credentials.</summary>
    [Fact]
    public async Task RateLimitAufProbe_BrichtSofortAbStattZuEnumerieren()
    {
        var responder = (HttpRequestMessage request) =>
        {
            var uri = request.RequestUri!.ToString();
            if (uri.Contains("/issues"))
            {
                var response = new HttpResponseMessage((HttpStatusCode)429) { Content = new StringContent("{}") };
                response.Headers.Add("X-RateLimit-Remaining", "0");
                response.Headers.Add("X-RateLimit-Reset", Now.AddMinutes(15).ToUnixTimeSeconds().ToString());
                return response;
            }

            return Json(MetadataJson);
        };
        using var arrangement = new Arrangement(responder, pat: "pat-test");

        var act = () => arrangement.Service.SelectCredentialForScanAsync(
            123456789, "octo/demo", GitHubRepositoryStatisticsScanKind.Full, null);

        var ex = await act.Should().ThrowAsync<GitHubRepositoryStatisticsApiException>();
        ex.Which.Category.Should().Be(GitHubRepositoryStatisticsApiException.CategoryRateLimit);
        arrangement.Handler.Requests.Should().HaveCount(2,
            "nur Metadaten + Probe des ersten Kandidaten; kein Credential-Enumeration-Druck");
    }

    /// <summary>Scheitern alle Kandidaten mit 401/403/404, entsteht der kontrollierte authentication-/not-found-Fehler.</summary>
    [Fact]
    public async Task AlleKandidatenOhneZugriff_ErzeugenKontrolliertenFehler()
    {
        var responder = (HttpRequestMessage _) => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("{}"),
        };
        using var arrangement = new Arrangement(responder, pat: "pat-test");

        var act = () => arrangement.Service.SelectCredentialForScanAsync(
            123456789, "octo/demo", GitHubRepositoryStatisticsScanKind.Full, null);

        var ex = await act.Should().ThrowAsync<GitHubRepositoryStatisticsApiException>();
        ex.Which.Category.Should().Be(GitHubRepositoryStatisticsApiException.CategoryNotFound);
        ex.Which.Message.Should().NotContain("pat-test", "Tokens erscheinen niemals in Fehlertexten");
    }

    /// <summary>Der Installationstoken-Cache liefert Tokens bis expires_at − 5min erneut aus.</summary>
    [Fact]
    public void TokenCache_HaeltTokensBisKurzVorAblauf()
    {
        var time = new MutableTimeProvider(Now);
        var cache = new GitHubInstallationTokenCache(time);
        var connectionId = Guid.NewGuid();

        cache.Store(connectionId, 42, "token-1", Now.AddMinutes(60));

        cache.TryGet(connectionId, 42, out var token, out _).Should().BeTrue();
        token.Should().Be("token-1");

        // 56 Minuten später: Restlaufzeit unter 5 Minuten → nicht mehr verwendbar.
        time.Advance(TimeSpan.FromMinutes(56));
        cache.TryGet(connectionId, 42, out _, out _).Should().BeFalse();

        cache.Invalidate(connectionId, 42);
        cache.Store(connectionId, 42, "token-2", time.GetUtcNow().AddMinutes(60));
        cache.TryGet(connectionId, 42, out var renewed, out _).Should().BeTrue();
        renewed.Should().Be("token-2");
    }
}
