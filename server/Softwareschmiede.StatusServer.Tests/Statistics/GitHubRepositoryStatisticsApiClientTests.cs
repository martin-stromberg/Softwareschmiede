using System.Globalization;
using System.Net;
using FluentAssertions;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Tests des <see cref="GitHubRepositoryStatisticsApiClient"/> mit aufzeichnendem Fake-Handler.</summary>
public sealed class GitHubRepositoryStatisticsApiClientTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        public List<(string Method, string Uri, string? Authorization)> Requests { get; } = [];

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method.ToString(), request.RequestUri!.ToString(), request.Headers.Authorization?.ToString()));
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

    private static (GitHubRepositoryStatisticsApiClient Client, FakeHandler Handler) CreateClient(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var handler = new FakeHandler(responder);
        return (new GitHubRepositoryStatisticsApiClient(new TestHttpClientFactory(handler), new MutableTimeProvider(Now)), handler);
    }

    private static HttpResponseMessage JsonResponse(string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        return new HttpResponseMessage(status)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
    }

    private static string RepositoryJson(long id = 123456789, string fullName = "octo/demo")
    {
        return "{\"id\":" + id + ",\"full_name\":\"" + fullName + "\",\"html_url\":\"https://github.com/" + fullName
            + "\",\"created_at\":\"2024-01-15T10:00:00Z\"}";
    }

    /// <summary>Anonyme Requests enthalten nachweislich keinen Authorization-Header.</summary>
    [Fact]
    public async Task AnonymerRequest_EnthaeltKeinenAuthorizationHeader()
    {
        var (client, handler) = CreateClient(_ => JsonResponse(RepositoryJson()));

        await client.GetRepositoryByIdAsync(123456789, null, bearerToken: null, cancellationToken: TestContext.Current.CancellationToken);

        handler.Requests.Should().ContainSingle();
        handler.Requests[0].Authorization.Should().BeNull("anonyme Requests senden keinen Authorization-Header");
        handler.Requests[0].Uri.Should().Be("https://api.github.test/repositories/123456789");
    }

    /// <summary>PAT-Requests setzen den Bearer-Header explizit pro Anfrage.</summary>
    [Fact]
    public async Task PatRequest_SetztBearerHeaderExplizit()
    {
        var (client, handler) = CreateClient(_ => JsonResponse(RepositoryJson()));

        await client.GetRepositoryByIdAsync(123456789, null, bearerToken: "pat-geheim", cancellationToken: TestContext.Current.CancellationToken);

        handler.Requests[0].Authorization.Should().Be("Bearer pat-geheim");
    }

    /// <summary>Metadaten werden streng validiert und enthalten Id, Namen und CreatedUtc.</summary>
    [Fact]
    public async Task GetRepositoryById_LiefertValidierteKanonischeMetadaten()
    {
        var (client, _) = CreateClient(_ => JsonResponse(RepositoryJson()));

        var metadata = await client.GetRepositoryByIdAsync(123456789, null, null, TestContext.Current.CancellationToken);

        metadata.RepositoryId.Should().Be(123456789);
        metadata.Owner.Should().Be("octo");
        metadata.Name.Should().Be("demo");
        metadata.FullName.Should().Be("octo/demo");
        metadata.CreatedUtc.Should().Be(new DateTimeOffset(2024, 1, 15, 10, 0, 0, TimeSpan.Zero));
    }

    /// <summary>Bei 404 des ID-Pfads erfolgt der Fallback auf den zuletzt bekannten owner/name.</summary>
    [Fact]
    public async Task GetRepositoryById_FaelltBei404AufOwnerNameZurueck()
    {
        var (client, handler) = CreateClient(request =>
            request.RequestUri!.ToString().Contains("/repositories/")
                ? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") }
                : JsonResponse(RepositoryJson()));

        var metadata = await client.GetRepositoryByIdAsync(123456789, "octo/demo", null, TestContext.Current.CancellationToken);

        metadata.RepositoryId.Should().Be(123456789);
        handler.Requests.Should().HaveCount(2);
        handler.Requests[1].Uri.Should().Be("https://api.github.test/repos/octo/demo");
    }

    /// <summary>Ein Full-Scan nutzt sort=created ohne since.</summary>
    [Fact]
    public async Task GetIssuePage_FullNutztSortCreatedOhneSince()
    {
        var (client, handler) = CreateClient(_ => JsonResponse("[]"));

        await client.GetIssuePageAsync(1, "octo/demo", GitHubRepositoryStatisticsScanKind.Full, null, 3, 100, null, TestContext.Current.CancellationToken);

        handler.Requests[0].Uri.Should().Contain("sort=created");
        handler.Requests[0].Uri.Should().Contain("direction=asc");
        handler.Requests[0].Uri.Should().Contain("state=all");
        handler.Requests[0].Uri.Should().Contain("per_page=100");
        handler.Requests[0].Uri.Should().Contain("page=3");
        handler.Requests[0].Uri.Should().NotContain("since=");
    }

    /// <summary>Ein Incremental-Scan nutzt sort=updated mit korrektem since.</summary>
    [Fact]
    public async Task GetIssuePage_IncrementalNutztSortUpdatedMitSince()
    {
        var (client, handler) = CreateClient(_ => JsonResponse("[]"));
        var since = new DateTimeOffset(2026, 5, 30, 10, 0, 0, TimeSpan.Zero);

        await client.GetIssuePageAsync(1, "octo/demo", GitHubRepositoryStatisticsScanKind.Incremental, since, 1, 100, null, TestContext.Current.CancellationToken);

        handler.Requests[0].Uri.Should().Contain("sort=updated");
        handler.Requests[0].Uri.Should().Contain("since=2026-05-30T10%3A00%3A00Z");
    }

    /// <summary>Der since-Parameter wird auch unter nicht-gregorianischer/nicht-lateinischer Host-Kultur
    /// (hier ar-SA mit Um-Al-Qura-Kalender und arabisch-indischen Ziffern) invariant gregorianisch mit
    /// lateinischen ASCII-Ziffern formatiert, weil er protokollrelevant an die GitHub-API geht.</summary>
    [Fact]
    public async Task GetIssuePage_IncrementalSinceIstKulturinvariantGregorianisch()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
            CultureInfo.CurrentUICulture = new CultureInfo("ar-SA");
            var since = new DateTimeOffset(2026, 5, 30, 10, 0, 0, TimeSpan.Zero);

            // Kontrollprobe: Die Kultur ist tatsächlich aktiv und wirkt sich auf die nicht-invariante Formatierung aus.
            since.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'").Should().NotBe("2026-05-30T10:00:00Z",
                "die Kontrollprobe muss beweisen, dass die nicht-gregorianische Kultur im Test wirksam ist");

            var (client, handler) = CreateClient(_ => JsonResponse("[]"));

            await client.GetIssuePageAsync(1, "octo/demo", GitHubRepositoryStatisticsScanKind.Incremental, since, 1, 100, null, TestContext.Current.CancellationToken);

            handler.Requests[0].Uri.Should().Contain("since=2026-05-30T10%3A00%3A00Z",
                "der protokollrelevante since-Parameter muss invariant gregorianisch mit lateinischen Ziffern gesendet werden");
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    /// <summary>PR-Einträge werden im Rohdatensatz als solche erkannt.</summary>
    [Fact]
    public async Task GetIssuePage_ErkenntPullRequestEintraege()
    {
        var body = "[" +
            "{\"id\":1,\"number\":5,\"state\":\"open\",\"created_at\":\"2026-01-01T00:00:00Z\",\"updated_at\":\"2026-01-01T00:00:00Z\"}," +
            "{\"id\":2,\"number\":6,\"state\":\"open\",\"created_at\":\"2026-01-01T00:00:00Z\",\"updated_at\":\"2026-01-01T00:00:00Z\",\"pull_request\":{\"url\":\"x\"}}" +
            "]";
        var (client, _) = CreateClient(_ => JsonResponse(body));

        var page = await client.GetIssuePageAsync(1, "octo/demo", GitHubRepositoryStatisticsScanKind.Full, null, 1, 100, null, TestContext.Current.CancellationToken);

        page.Items.Should().HaveCount(2);
        page.Items[0].IsPullRequest.Should().BeFalse();
        page.Items[1].IsPullRequest.Should().BeTrue();
    }

    /// <summary>Unvollständige JSON-Einträge erzeugen invalid-response.</summary>
    [Fact]
    public async Task GetIssuePage_UnvollstaendigesJsonErzeugtInvalidResponse()
    {
        var (client, _) = CreateClient(_ => JsonResponse("[{\"id\":1}]"));

        var act = () => client.GetIssuePageAsync(1, "octo/demo", GitHubRepositoryStatisticsScanKind.Full, null, 1, 100, null);

        var ex = await act.Should().ThrowAsync<GitHubRepositoryStatisticsApiException>();
        ex.Which.Category.Should().Be(GitHubRepositoryStatisticsApiException.CategoryInvalidResponse);
    }

    /// <summary>Rate-Limit mit Reset-Header liefert RetryAtUtc mit 5 Sekunden Sicherheitsabstand.</summary>
    [Fact]
    public async Task RateLimit_NutztRateLimitResetPlusFuenfSekunden()
    {
        var resetUnix = Now.AddMinutes(10).ToUnixTimeSeconds();
        var (client, _) = CreateClient(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{}") };
            response.Headers.Add("X-RateLimit-Remaining", "0");
            response.Headers.Add("X-RateLimit-Reset", resetUnix.ToString());
            return response;
        });

        var act = () => client.GetRepositoryByIdAsync(1, null, null);

        var ex = await act.Should().ThrowAsync<GitHubRepositoryStatisticsApiException>();
        ex.Which.Category.Should().Be(GitHubRepositoryStatisticsApiException.CategoryRateLimit);
        ex.Which.RetryAtUtc.Should().Be(DateTimeOffset.FromUnixTimeSeconds(resetUnix).AddSeconds(5));
    }

    /// <summary>Retry-After wird als Sekundenzahl und als HTTP-Datum ausgewertet; bei beiden gewinnt der spätere Zeitpunkt.</summary>
    [Fact]
    public async Task RetryAfter_SekundenUndHttpDatumWerdenAusgewertet()
    {
        var (client, _) = CreateClient(_ =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)429) { Content = new StringContent("{}") };
            response.Headers.Add("Retry-After", "120");
            return response;
        });

        var act = () => client.GetRepositoryByIdAsync(1, null, null);

        var ex = await act.Should().ThrowAsync<GitHubRepositoryStatisticsApiException>();
        ex.Which.RetryAtUtc.Should().Be(Now.AddSeconds(120).AddSeconds(5));

        // Sekundärer Fall: HTTP-Datum später als Sekundenwert → das Datum gewinnt.
        var httpDate = Now.AddMinutes(30);
        var (client2, _) = CreateClient(_ =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)429) { Content = new StringContent("{}") };
            response.Headers.Add("Retry-After", "120");
            response.Headers.Add("X-RateLimit-Reset", httpDate.ToUnixTimeSeconds().ToString());
            return response;
        });

        var act2 = () => client2.GetRepositoryByIdAsync(1, null, null);
        var ex2 = await act2.Should().ThrowAsync<GitHubRepositoryStatisticsApiException>();
        ex2.Which.RetryAtUtc.Should().Be(httpDate.AddSeconds(5), "der spätere der beiden Zeitpunkte gewinnt");
    }

    /// <summary>401 wird als authentication klassifiziert, 404 als not-found, 5xx als server.</summary>
    [Fact]
    public async Task Fehlerklassifikation_401_404_5xx()
    {
        var (client401, _) = CreateClient(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{}") });
        var ex401 = await ((Func<Task>)(() => client401.GetRepositoryByIdAsync(1, null, null))).Should().ThrowAsync<GitHubRepositoryStatisticsApiException>();
        ex401.Which.Category.Should().Be(GitHubRepositoryStatisticsApiException.CategoryAuthentication);

        var (client404, _) = CreateClient(_ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") });
        var ex404 = await ((Func<Task>)(() => client404.GetRepositoryByNameAsync("octo", "demo", null))).Should().ThrowAsync<GitHubRepositoryStatisticsApiException>();
        ex404.Which.Category.Should().Be(GitHubRepositoryStatisticsApiException.CategoryNotFound);

        var (client500, _) = CreateClient(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") });
        var ex500 = await ((Func<Task>)(() => client500.GetRepositoryByIdAsync(1, null, null))).Should().ThrowAsync<GitHubRepositoryStatisticsApiException>();
        ex500.Which.Category.Should().Be(GitHubRepositoryStatisticsApiException.CategoryServer);
    }

    /// <summary>Tokens und Response-Bodies erscheinen nicht in Fehlermeldungen.</summary>
    [Fact]
    public async Task Fehlermeldungen_EnthaltenKeineTokensOderBodies()
    {
        var (client, _) = CreateClient(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("{\"secret\":\"geheim-body\"}"),
        });

        var act = () => client.GetRepositoryByIdAsync(1, null, "token-geheimwert");

        var ex = await act.Should().ThrowAsync<GitHubRepositoryStatisticsApiException>();
        ex.Which.Message.Should().NotContain("token-geheimwert");
        ex.Which.Message.Should().NotContain("geheim-body");
    }
}
