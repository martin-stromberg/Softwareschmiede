using System.Net;
using System.Text.Json;
using FluentAssertions;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>Hermetische Endpunkt-zu-Endpunkt-Tests der automatischen Repository-Erkennung:
/// echte HTTP-Anfragen durch die produktive Endpunktpipeline von <c>GET /</c> und
/// <c>GET /status.json</c> gegen eine kontrollierte Fake-GitHub-API.</summary>
public sealed class GitHubDiscoveryEndpointTests
{
    private static string DiscoveryRepoJson(string fullName, bool isPrivate = false)
        => "{\"full_name\":\"" + fullName + "\""
            + ",\"fork\":false,\"archived\":false"
            + ",\"private\":" + (isPrivate ? "true" : "false")
            + ",\"created_at\":\"2025-01-01T00:00:00Z\""
            + ",\"updated_at\":\"2025-06-01T00:00:00Z\""
            + ",\"pushed_at\":\"2025-06-01T00:00:00Z\"}";

    private static HttpResponseMessage Json(string content)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(content, System.Text.Encoding.UTF8, "application/json"),
        };

    /// <summary>Standard-Responder: Discovery-Endpunkte liefern <paramref name="discoveryPayload"/>,
    /// die drei repository-bezogenen Endpunkte liefern leere Arrays.</summary>
    private static Func<HttpRequestMessage, HttpResponseMessage> Responder(string discoveryPayload)
        => request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (uri.Contains("/user/repos", StringComparison.Ordinal)
                || uri.Contains("/users/", StringComparison.Ordinal))
            {
                return Json(discoveryPayload);
            }

            return Json("[]");
        };

    private static Dictionary<string, string?> BaseSettings(params (string Key, string? Value)[] extra)
    {
        var settings = new Dictionary<string, string?>
        {
            ["GitHub:Repositories:0"] = "owner/explizit",
        };
        foreach (var (key, value) in extra)
            settings[key] = value;
        return settings;
    }

    private static async Task<AuthTestClient> CreateAuthenticatedClientAsync(
        StatusWebApplicationFactory factory, CancellationToken ct)
    {
        var client = AuthTestClient.Create(factory);
        (await client.RegisterFirstUserAsync("admin", "Geheim-123", ct)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        return client;
    }

    private static async Task<JsonDocument> GetStatusJsonAsync(AuthTestClient client, CancellationToken ct)
    {
        var response = await client.Http.GetAsync("/status.json", ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }

    private static bool IsDiscoveryRequest(string uri)
        => uri.Contains("/user/repos", StringComparison.Ordinal)
            || uri.Contains("/users/", StringComparison.Ordinal);

    /// <summary>Bei deaktivierter Discovery existiert kein gitHubDiscovery-Feld; gitHub bleibt ein Array.</summary>
    [Fact]
    public async Task StatusJson_AutoDiscoverDisabled_KeepsLegacyJsonShape()
    {
        await using var factory = new GitHubDiscoveryTestWebApplicationFactory(
            Responder("[" + DiscoveryRepoJson("owner/auto") + "]"), BaseSettings());
        var ct = TestContext.Current.CancellationToken;
        using var client = await CreateAuthenticatedClientAsync(factory, ct);

        using var json = await GetStatusJsonAsync(client, ct);

        json.RootElement.TryGetProperty("gitHubDiscovery", out _).Should().BeFalse();
        json.RootElement.GetProperty("gitHub").ValueKind.Should().Be(JsonValueKind.Array);
        json.RootElement.GetProperty("gitHub").EnumerateArray()
            .Select(e => e.GetProperty("displayName").GetString()).Should().Equal("owner/explizit");
        json.RootElement.TryGetProperty("generatedUtc", out _).Should().BeTrue();
        json.RootElement.TryGetProperty("instances", out _).Should().BeTrue();
        factory.RecordedRequests.Should().NotContain(r => IsDiscoveryRequest(r.Uri));

        var html = await client.Http.GetStringAsync("/", ct);
        html.Should().NotContain("GitHub Repository-Erkennung");
    }

    /// <summary>Token-Discovery-Happy-Path: explizites Repository plus zwei auto-erkannte
    /// Repositories werden in HTML und JSON sichtbar.</summary>
    [Fact]
    public async Task StatusEndpoints_TokenDiscovery_ShowDiscoveredRepositoriesInHtmlAndJson()
    {
        var payload = "[" + DiscoveryRepoJson("owner/auto-a") + "," + DiscoveryRepoJson("owner/auto-b") + "]";
        await using var factory = new GitHubDiscoveryTestWebApplicationFactory(
            Responder(payload), BaseSettings(
                ("GitHub:AutoDiscover", "true"),
                ("GitHub:Token", "test-endpoint-token")));
        var ct = TestContext.Current.CancellationToken;
        using var client = await CreateAuthenticatedClientAsync(factory, ct);

        var html = await client.Http.GetStringAsync("/", ct);
        using var json = await GetStatusJsonAsync(client, ct);

        html.Should().Contain("owner/explizit");
        html.Should().Contain("owner/auto-a");
        html.Should().Contain("owner/auto-b");
        json.RootElement.GetProperty("gitHub").EnumerateArray()
            .Select(e => e.GetProperty("displayName").GetString())
            .Should().Equal("owner/explizit", "owner/auto-a", "owner/auto-b");
        var discovery = json.RootElement.GetProperty("gitHubDiscovery");
        discovery.GetProperty("mode").GetString().Should().Be("user-token");
        discovery.GetProperty("repositoryCount").GetInt32().Should().Be(2);
        discovery.GetProperty("error").ValueKind.Should().Be(JsonValueKind.Null);
        factory.RecordedRequests.Should().Contain(r => r.Uri.Contains("/user/repos", StringComparison.Ordinal));
    }

    /// <summary>Fehlendes Token ohne Fallback: sichtbarer Fehler in HTML/gitHubDiscovery;
    /// das explizite Repository bleibt in gitHub.</summary>
    [Fact]
    public async Task StatusEndpoints_DiscoveryConfigurationError_ShowsErrorAndKeepsExplicitRepository()
    {
        await using var factory = new GitHubDiscoveryTestWebApplicationFactory(
            Responder("[]"), BaseSettings(("GitHub:AutoDiscover", "true")));
        var ct = TestContext.Current.CancellationToken;
        using var client = await CreateAuthenticatedClientAsync(factory, ct);

        var html = await client.Http.GetStringAsync("/", ct);
        using var json = await GetStatusJsonAsync(client, ct);

        factory.RecordedRequests.Should().NotContain(r => IsDiscoveryRequest(r.Uri));
        var discovery = json.RootElement.GetProperty("gitHubDiscovery");
        discovery.GetProperty("error").GetString().Should().NotBeNullOrEmpty();
        discovery.GetProperty("errorUtc").ValueKind.Should().NotBe(JsonValueKind.Null);
        json.RootElement.GetProperty("gitHub").EnumerateArray()
            .Select(e => e.GetProperty("displayName").GetString()).Should().Equal("owner/explizit");
        html.Should().Contain("GitHub Repository-Erkennung");
        html.Should().Contain("class=\"err-card\"");
        html.Should().Contain("owner/explizit");
    }

    /// <summary>Tokenloser Fallback über AutoDiscoverPublicOwner nutzt den public-owner-Modus.</summary>
    [Fact]
    public async Task StatusEndpoints_PublicOwnerFallback_ShowsPublicOwnerRepositories()
    {
        var payload = "[" + DiscoveryRepoJson("octocat/hello-world") + "]";
        await using var factory = new GitHubDiscoveryTestWebApplicationFactory(
            Responder(payload), BaseSettings(
                ("GitHub:AutoDiscover", "true"),
                ("GitHub:AutoDiscoverPublicOwner", "octocat")));
        var ct = TestContext.Current.CancellationToken;
        using var client = await CreateAuthenticatedClientAsync(factory, ct);

        var html = await client.Http.GetStringAsync("/", ct);
        using var json = await GetStatusJsonAsync(client, ct);

        factory.RecordedRequests.Should().Contain(r => r.Uri.Contains("/users/octocat/repos", StringComparison.Ordinal));
        factory.RecordedRequests.Should().NotContain(r => r.Uri.Contains("/user/repos", StringComparison.Ordinal));
        var discovery = json.RootElement.GetProperty("gitHubDiscovery");
        discovery.GetProperty("mode").GetString().Should().Be("public-owner");
        html.Should().Contain("octocat/hello-world");
        json.RootElement.GetProperty("gitHub").EnumerateArray()
            .Select(e => e.GetProperty("displayName").GetString())
            .Should().Equal("owner/explizit", "octocat/hello-world");
    }

    /// <summary>Ein whitespace-only Token gilt einheitlich als nicht konfiguriert: Discovery nutzt
    /// den public-owner-Fallback und kein GitHub-Request trägt einen Authorization-Header.</summary>
    [Fact]
    public async Task StatusEndpoints_WhitespaceOnlyToken_UsesPublicOwnerFallbackWithoutAuthorizationHeader()
    {
        var authorizationParameters = new List<string?>();
        var payload = "[" + DiscoveryRepoJson("octocat/hello-world") + "]";
        await using var factory = new GitHubDiscoveryTestWebApplicationFactory(
            request =>
            {
                lock (authorizationParameters)
                    authorizationParameters.Add(request.Headers.Authorization?.Parameter);
                return Responder(payload)(request);
            }, BaseSettings(
                ("GitHub:AutoDiscover", "true"),
                ("GitHub:Token", "   "),
                ("GitHub:AutoDiscoverPublicOwner", "octocat")));
        var ct = TestContext.Current.CancellationToken;
        using var client = await CreateAuthenticatedClientAsync(factory, ct);

        await client.Http.GetStringAsync("/", ct);

        factory.RecordedRequests.Should().Contain(r => r.Uri.Contains("/users/octocat/repos", StringComparison.Ordinal));
        factory.RecordedRequests.Should().NotContain(r => r.Uri.Contains("/user/repos", StringComparison.Ordinal));
        authorizationParameters.Should().NotBeEmpty();
        authorizationParameters.Should().OnlyContain(parameter => parameter == null);
    }

    /// <summary>Führende/folgende Leerzeichen eines realen Tokens werden zentral normalisiert:
    /// Der Bearer-Header enthält ausschließlich das getrimmte Token.</summary>
    [Fact]
    public async Task StatusEndpoints_TokenWithSurroundingWhitespace_SendsTrimmedAuthorizationHeader()
    {
        var authorizationParameters = new List<string?>();
        await using var factory = new GitHubDiscoveryTestWebApplicationFactory(
            request =>
            {
                lock (authorizationParameters)
                    authorizationParameters.Add(request.Headers.Authorization?.Parameter);
                return Responder("[]")(request);
            }, BaseSettings(
                ("GitHub:AutoDiscover", "true"),
                ("GitHub:Token", "  test-endpoint-token  ")));
        var ct = TestContext.Current.CancellationToken;
        using var client = await CreateAuthenticatedClientAsync(factory, ct);

        await client.Http.GetStringAsync("/", ct);

        factory.RecordedRequests.Should().Contain(r => r.Uri.Contains("/user/repos", StringComparison.Ordinal));
        authorizationParameters.Should().NotBeEmpty();
        authorizationParameters.Should().OnlyContain(parameter => parameter == "test-endpoint-token");
    }

    private static async Task AssertVisibilityConfigurationAsync(
        string? visibility, string expectedVisible, string expectedHidden, CancellationToken ct)
    {
        var payload = "[" + DiscoveryRepoJson("owner/oeffentlich") + "," + DiscoveryRepoJson("owner/privat", isPrivate: true) + "]";
        var settings = new List<(string Key, string? Value)>
        {
            ("GitHub:AutoDiscover", "true"),
            ("GitHub:Token", "test-endpoint-token"),
        };
        if (visibility is not null)
            settings.Add(("GitHub:AutoDiscoverVisibility", visibility));

        await using var factory = new GitHubDiscoveryTestWebApplicationFactory(
            Responder(payload), BaseSettings(settings.ToArray()));
        using var client = await CreateAuthenticatedClientAsync(factory, ct);

        var html = await client.Http.GetStringAsync("/", ct);
        using var json = await GetStatusJsonAsync(client, ct);

        html.Should().Contain(expectedVisible);
        html.Should().NotContain(expectedHidden);
        json.RootElement.GetProperty("gitHub").EnumerateArray()
            .Select(e => e.GetProperty("displayName").GetString())
            .Should().Equal("owner/explizit", expectedVisible);
    }

    /// <summary>Default-Sichtbarkeit public blendet private Repositories am realen
    /// Render-/Serialisierungsweg aus.</summary>
    [Fact]
    public async Task StatusEndpoints_DefaultVisibility_HidesPrivateRepositoriesInHtmlAndJson()
    {
        await AssertVisibilityConfigurationAsync(
            null, "owner/oeffentlich", "owner/privat", TestContext.Current.CancellationToken);
    }

    /// <summary>Sichtbarkeit private zeigt am realen Render-/Serialisierungsweg ausschließlich
    /// private Repositories.</summary>
    [Fact]
    public async Task StatusEndpoints_PrivateVisibility_ShowsOnlyPrivateRepositoriesInHtmlAndJson()
    {
        await AssertVisibilityConfigurationAsync(
            "private", "owner/privat", "owner/oeffentlich", TestContext.Current.CancellationToken);
    }

    /// <summary>403 bei /user/repos: verständliche Fehleranzeige ohne Token-Leak;
    /// das explizite Repository bleibt sichtbar.</summary>
    [Fact]
    public async Task StatusEndpoints_DiscoveryForbidden_ShowsUnderstandableErrorWithoutTokenLeak()
    {
        const string token = "test-geheim-token-12345";
        await using var factory = new GitHubDiscoveryTestWebApplicationFactory(
            request =>
            {
                var uri = request.RequestUri!.AbsoluteUri;
                if (uri.Contains("/user/repos", StringComparison.Ordinal))
                    return new HttpResponseMessage(HttpStatusCode.Forbidden);
                return Json("[]");
            }, BaseSettings(
                ("GitHub:AutoDiscover", "true"),
                ("GitHub:Token", token)));
        var ct = TestContext.Current.CancellationToken;
        using var client = await CreateAuthenticatedClientAsync(factory, ct);

        var html = await client.Http.GetStringAsync("/", ct);
        using var json = await GetStatusJsonAsync(client, ct);
        var jsonText = json.RootElement.GetRawText();

        html.Should().Contain("GitHub Repository-Erkennung");
        html.Should().Contain("benutzerbezogenes Token");
        html.Should().NotContain(token);
        jsonText.Should().NotContain(token);
        var discovery = json.RootElement.GetProperty("gitHubDiscovery");
        discovery.GetProperty("error").GetString().Should().Contain("403");
        json.RootElement.GetProperty("gitHub").EnumerateArray()
            .Select(e => e.GetProperty("displayName").GetString()).Should().Equal("owner/explizit");
    }

    /// <summary>Kappung: AutoDiscoverMaxRepositories=1 bei zwei erkennbaren Repositories —
    /// genau ein zusätzliches Repository, isTruncated/maxRepositories in JSON, Hinweis in HTML.</summary>
    [Fact]
    public async Task StatusEndpoints_TruncatedDiscovery_ShowsIsTruncatedInHtmlAndJson()
    {
        var payload = "[" + DiscoveryRepoJson("owner/aaa") + "," + DiscoveryRepoJson("owner/bbb") + "]";
        await using var factory = new GitHubDiscoveryTestWebApplicationFactory(
            Responder(payload), BaseSettings(
                ("GitHub:AutoDiscover", "true"),
                ("GitHub:Token", "test-endpoint-token"),
                ("GitHub:AutoDiscoverMaxRepositories", "1")));
        var ct = TestContext.Current.CancellationToken;
        using var client = await CreateAuthenticatedClientAsync(factory, ct);

        var html = await client.Http.GetStringAsync("/", ct);
        using var json = await GetStatusJsonAsync(client, ct);

        json.RootElement.GetProperty("gitHub").EnumerateArray()
            .Select(e => e.GetProperty("displayName").GetString())
            .Should().Equal("owner/explizit", "owner/aaa");
        var discovery = json.RootElement.GetProperty("gitHubDiscovery");
        discovery.GetProperty("isTruncated").GetBoolean().Should().BeTrue();
        discovery.GetProperty("maxRepositories").GetInt32().Should().Be(1);
        discovery.GetProperty("repositoryCount").GetInt32().Should().Be(1);
        html.Should().Contain("owner/aaa");
        html.Should().NotContain("owner/bbb");
        html.Should().Contain("AutoDiscoverMaxRepositories");
    }

    /// <summary>Stale-Nutzung: erfolgreicher Erstaufruf, dann GitHub-Fehler bei abgelaufener TTL —
    /// Repositories bleiben sichtbar, usesStaleData/error in JSON, Stale-Hinweis in HTML.</summary>
    [Fact]
    public async Task StatusEndpoints_StaleDiscovery_ShowsUsesStaleDataInHtmlAndJson()
    {
        var payload = "[" + DiscoveryRepoJson("owner/auto") + "]";
        var failing = false;
        await using var factory = new GitHubDiscoveryTestWebApplicationFactory(
            request =>
            {
                if (failing)
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                var uri = request.RequestUri!.AbsoluteUri;
                if (uri.Contains("/user/repos", StringComparison.Ordinal))
                    return Json(payload);
                return Json("[]");
            }, BaseSettings(
                ("GitHub:AutoDiscover", "true"),
                ("GitHub:Token", "test-endpoint-token"),
                ("GitHub:CacheTtlSeconds", "5")),
            useMutableTimeProvider: true);
        var ct = TestContext.Current.CancellationToken;
        using var client = await CreateAuthenticatedClientAsync(factory, ct);

        var firstHtml = await client.Http.GetStringAsync("/", ct);
        firstHtml.Should().Contain("owner/auto");

        failing = true;
        factory.Time.Advance(TimeSpan.FromSeconds(6));
        var html = await client.Http.GetStringAsync("/", ct);
        using var json = await GetStatusJsonAsync(client, ct);

        var discovery = json.RootElement.GetProperty("gitHubDiscovery");
        discovery.GetProperty("usesStaleData").GetBoolean().Should().BeTrue(
            $"JSON: {json.RootElement.GetRawText()}");
        html.Should().Contain("owner/auto");
        html.Should().Contain("GitHub Repository-Erkennung");
        html.Should().Contain("Erkennungsdaten sind veraltet");
        discovery.GetProperty("error").ValueKind.Should().NotBe(JsonValueKind.Null);
        discovery.GetProperty("errorUtc").ValueKind.Should().NotBe(JsonValueKind.Null);
        json.RootElement.GetProperty("gitHub").EnumerateArray()
            .Select(e => e.GetProperty("displayName").GetString())
            .Should().Contain("owner/auto");
    }
}
