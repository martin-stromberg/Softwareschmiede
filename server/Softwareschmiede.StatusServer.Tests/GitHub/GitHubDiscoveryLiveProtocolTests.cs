using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using FluentAssertions;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>Opt-in Live-Protokollabnahme der GitHub-REST-Schnittstelle für die
/// Repository-Discovery (<c>/user/repos</c> und tokenloses <c>/users/{owner}/repos</c>).
/// Alle Methoden werden übersprungen, wenn die Umgebungsvariable
/// <c>STATUSSERVER_GITHUB_LIVE_TEST_TOKEN</c> nicht gesetzt ist — im regulären CI-/Sandbox-Lauf
/// sind sie damit wirkungslos und erzeugen keine Netzwerkabhängigkeit. Der Tokenwert wird
/// weder geloggt noch in Assertions ausgegeben; je Endpunkt wird nur eine Page abgerufen.</summary>
public sealed class GitHubDiscoveryLiveProtocolTests
{
    private const string TokenEnvironmentVariable = "STATUSSERVER_GITHUB_LIVE_TEST_TOKEN";
    private const string OwnerEnvironmentVariable = "STATUSSERVER_GITHUB_LIVE_TEST_OWNER";

    private static string RequireToken()
    {
        var token = Environment.GetEnvironmentVariable(TokenEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(token))
            Assert.Skip($"Live-Protokolltest übersprungen: {TokenEnvironmentVariable} ist nicht gesetzt.");
        return token;
    }

    private static HttpClient CreateClient(string? token = null)
    {
        var client = new HttpClient
        {
            BaseAddress = new Uri("https://api.github.com/"),
            Timeout = TimeSpan.FromSeconds(20),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("softwareschmiede-status-server-test/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        if (!string.IsNullOrEmpty(token))
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Echter GET /user/repos: Jede Zeile enthält full_name, fork, archived
    /// und private mit den erwarteten JSON-Typen.</summary>
    [Fact]
    public async Task LiveProtocol_UserRepos_ResponseShapeContainsRequiredFields()
    {
        var token = RequireToken();
        using var client = CreateClient(token);
        var ct = TestContext.Current.CancellationToken;

        using var response = await client.GetAsync(
            "user/repos?affiliation=owner&visibility=public&sort=full_name&direction=asc&per_page=100&page=1", ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        document.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            entry.GetProperty("full_name").ValueKind.Should().Be(JsonValueKind.String);
            entry.GetProperty("fork").ValueKind.Should().BeOneOf(JsonValueKind.True, JsonValueKind.False);
            entry.GetProperty("archived").ValueKind.Should().BeOneOf(JsonValueKind.True, JsonValueKind.False);
            entry.GetProperty("private").ValueKind.Should().BeOneOf(JsonValueKind.True, JsonValueKind.False);
        }
    }

    /// <summary>Der zweite Aufruf mit dem empfangenen ETag als If-None-Match liefert HTTP 304 —
    /// der geplante Cache-/Revalidierungsmechanismus funktioniert mit der echten API.</summary>
    [Fact]
    public async Task LiveProtocol_UserRepos_EtagRevalidation_Returns304()
    {
        var token = RequireToken();
        using var client = CreateClient(token);
        var ct = TestContext.Current.CancellationToken;
        const string url = "user/repos?affiliation=owner&visibility=public&sort=full_name&direction=asc&per_page=100&page=1";

        using var first = await client.GetAsync(url, ct);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var etag = first.Headers.ETag;
        if (etag is null)
            Assert.Skip("Die GitHub-Antwort enthielt kein ETag — Revalidierung nicht prüfbar.");

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(etag.Tag));
        using var second = await client.SendAsync(request, ct);

        second.StatusCode.Should().Be(HttpStatusCode.NotModified);
    }

    /// <summary>Ein nachweislich ungültiges Token liefert 401/403 — die Fehlerkategorie,
    /// auf der die discovery-spezifischen Fehlertexte aufbauen.</summary>
    [Fact]
    public async Task LiveProtocol_UserRepos_InvalidToken_Returns401Or403()
    {
        RequireToken();
        using var client = CreateClient("invalid-token-for-protocol-test");
        var ct = TestContext.Current.CancellationToken;

        using var response = await client.GetAsync("user/repos?per_page=100&page=1", ct);

        response.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
    }

    /// <summary>Tokenloser Aufruf von /users/{owner}/repos: Response-Shape und type=owner
    /// werden von der echten API akzeptiert.</summary>
    [Fact]
    public async Task LiveProtocol_PublicOwnerRepos_ResponseShapeAndPagination()
    {
        RequireToken();
        var owner = Environment.GetEnvironmentVariable(OwnerEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(owner))
            Assert.Skip($"Live-Protokolltest übersprungen: {OwnerEnvironmentVariable} ist nicht gesetzt.");

        using var client = CreateClient();
        var ct = TestContext.Current.CancellationToken;

        using var response = await client.GetAsync(
            $"users/{owner}/repos?type=owner&sort=full_name&direction=asc&per_page=100&page=1", ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        document.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            entry.GetProperty("full_name").ValueKind.Should().Be(JsonValueKind.String);
            entry.GetProperty("fork").ValueKind.Should().BeOneOf(JsonValueKind.True, JsonValueKind.False);
            entry.GetProperty("archived").ValueKind.Should().BeOneOf(JsonValueKind.True, JsonValueKind.False);
            entry.GetProperty("private").ValueKind.Should().BeOneOf(JsonValueKind.True, JsonValueKind.False);
        }
    }
}
