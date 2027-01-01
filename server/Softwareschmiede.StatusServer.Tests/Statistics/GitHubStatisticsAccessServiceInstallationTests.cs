using System.Globalization;
using System.Net;
using FluentAssertions;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Installationsbezogene Tests der Credential-Matrix des
/// <see cref="GitHubStatisticsAccessService"/> mit echten geseedeten App-Anbindungen,
/// SecretStorage-Material und Installations-Repository-Mappings.</summary>
public sealed class GitHubStatisticsAccessServiceInstallationTests
{
    private const long RepositoryId = 123456789;
    private const string FullName = "octo/demo";

    private static readonly string MetadataJson =
        "{\"id\":123456789,\"full_name\":\"octo/demo\",\"html_url\":\"https://github.com/octo/demo\",\"created_at\":\"2024-01-15T10:00:00Z\"}";

    private static long InstallationIdFromTokenRequest(HttpRequestMessage request)
    {
        var segments = request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return long.Parse(segments[2], CultureInfo.InvariantCulture);
    }

    private static Func<HttpRequestMessage, HttpResponseMessage> StaticTokenResponder(DateTimeOffset expiresAtUtc)
    {
        return request =>
        {
            var installationId = InstallationIdFromTokenRequest(request);
            return StatisticsCredentialTestHarness.Json(
                "{\"token\":\"installation-token-" + installationId + "\",\"expires_at\":\"" + expiresAtUtc.ToString("O", CultureInfo.InvariantCulture) + "\"}");
        };
    }

    /// <summary>Bei ausgeschöpften Installations- und PAT-Kandidaten gewinnt anonym erst als
    /// letzter Kandidat; die beobachtete Authorization-Reihenfolge ist Installation → PAT → anonym.</summary>
    [Fact]
    public async Task Reihenfolge_InstallationPatAnonymWirdExaktEingehalten()
    {
        const string pat = "pat-test";
        using var harness = new StatisticsCredentialTestHarness(
            request =>
            {
                var authorization = request.Headers.Authorization?.ToString();
                var isIssueProbe = request.RequestUri!.AbsolutePath.EndsWith("/issues", StringComparison.Ordinal);
                if (!isIssueProbe)
                {
                    return StatisticsCredentialTestHarness.Json(MetadataJson);
                }

                return authorization is not null
                    ? StatisticsCredentialTestHarness.Json("{}", HttpStatusCode.Forbidden)
                    : StatisticsCredentialTestHarness.Json("[]");
            },
            StaticTokenResponder(StatisticsCredentialTestHarness.Now.AddHours(1)),
            pat);
        var connectionId = await harness.SeedConnectionAsync("app-a", TestContext.Current.CancellationToken);
        await harness.SeedInstallationAsync(connectionId, 501, RepositoryId, FullName, TestContext.Current.CancellationToken);

        var result = await harness.AccessService.SelectCredentialForScanAsync(
            RepositoryId,
            FullName,
            GitHubRepositoryStatisticsScanKind.Full,
            sinceUtc: null,
            TestContext.Current.CancellationToken);

        result.Credential.Kind.Should().Be(GitHubRepositoryStatisticsCredentialKind.Anonymous);
        harness.ApiHandler.Requests.Select(r => r.Authorization).Should().Equal(
            new string?[]
            {
                "Bearer installation-token-501",
                "Bearer installation-token-501",
                "Bearer " + pat,
                "Bearer " + pat,
                null,
                null,
            },
            "jeder Kandidat liest zuerst Metadaten und dann die leichte Issues-Probe, bevor der nächste Kandidat folgt");
        harness.ApiHandler.Requests[1].Uri.Should().Contain("per_page=1");
        harness.ApiHandler.Requests[1].Uri.Should().Contain("page=1");
    }

    /// <summary>Mehrere gefundene Installationen werden vor allen anderen Kandidaten streng nach
    /// <c>(ConnectionId, InstallationId)</c> durchprobiert.</summary>
    [Fact]
    public async Task MehrereInstallationen_WerdenNachConnectionUndInstallationSortiert()
    {
        using var harness = new StatisticsCredentialTestHarness(
            request =>
            {
                var authorization = request.Headers.Authorization?.ToString();
                var isIssueProbe = request.RequestUri!.AbsolutePath.EndsWith("/issues", StringComparison.Ordinal);
                if (!isIssueProbe)
                {
                    return StatisticsCredentialTestHarness.Json(MetadataJson);
                }

                return authorization == "Bearer installation-token-5"
                    ? StatisticsCredentialTestHarness.Json("[]")
                    : StatisticsCredentialTestHarness.Json("{}", HttpStatusCode.Forbidden);
            },
            StaticTokenResponder(StatisticsCredentialTestHarness.Now.AddHours(1)),
            pat: "pat-test");
        var createdA = await harness.SeedConnectionAsync("app-a", TestContext.Current.CancellationToken);
        var createdB = await harness.SeedConnectionAsync("app-b", TestContext.Current.CancellationToken);
        var orderedConnections = new[] { createdA, createdB }.OrderBy(id => id).ToArray();
        var firstConnection = orderedConnections[0];
        var secondConnection = orderedConnections[1];

        // Bewusst unsortiert seeden: Die produktive Kandidatenbildung muss die Ordnung herstellen.
        await harness.SeedInstallationAsync(firstConnection, 30, RepositoryId, FullName, TestContext.Current.CancellationToken);
        await harness.SeedInstallationAsync(secondConnection, 5, RepositoryId, FullName, TestContext.Current.CancellationToken);
        await harness.SeedInstallationAsync(firstConnection, 10, RepositoryId, FullName, TestContext.Current.CancellationToken);

        var result = await harness.AccessService.SelectCredentialForScanAsync(
            RepositoryId,
            FullName,
            GitHubRepositoryStatisticsScanKind.Full,
            sinceUtc: null,
            TestContext.Current.CancellationToken);

        result.Credential.Kind.Should().Be(GitHubRepositoryStatisticsCredentialKind.Installation);
        result.Credential.ConnectionId.Should().Be(secondConnection);
        result.Credential.InstallationId.Should().Be(5);
        harness.ApiHandler.Requests.Select(r => r.Authorization).Should().Equal(
            new[]
            {
                "Bearer installation-token-10",
                "Bearer installation-token-10",
                "Bearer installation-token-30",
                "Bearer installation-token-30",
                "Bearer installation-token-5",
                "Bearer installation-token-5",
            },
            "die kleinere Installation derselben Connection kommt vor der größeren; Connections sind vorher sortiert");
        harness.AuthHandler.Requests.Select(r => r.Uri).Should().Equal(
            "https://api.github.test/app/installations/10/access_tokens",
            "https://api.github.test/app/installations/30/access_tokens",
            "https://api.github.test/app/installations/5/access_tokens");
    }

    /// <summary>Der Zugriffsdienst nutzt gecachte Installationstokens bis kurz vor Ablauf und bezieht
    /// danach ein neues Token für dieselbe Connection/Installation statt auf PAT oder anonym zu wechseln.</summary>
    [Fact]
    public async Task Installationstoken_WirdKurzVorAblaufFuerDieselbeInstallationErneuert()
    {
        var tokenRequests = 0;
        using var harness = new StatisticsCredentialTestHarness(
            _ => StatisticsCredentialTestHarness.Json(MetadataJson),
            request =>
            {
                tokenRequests++;
                var installationId = InstallationIdFromTokenRequest(request);
                var expiresAt = StatisticsCredentialTestHarness.Now.AddMinutes(tokenRequests == 1 ? 60 : 120);
                return StatisticsCredentialTestHarness.Json(
                    "{\"token\":\"renewed-token-" + tokenRequests + "-" + installationId + "\",\"expires_at\":\"" + expiresAt.ToString("O", CultureInfo.InvariantCulture) + "\"}");
            },
            pat: "pat-test");
        var connectionId = await harness.SeedConnectionAsync("app-a", TestContext.Current.CancellationToken);
        await harness.SeedInstallationAsync(connectionId, 601, RepositoryId, FullName, TestContext.Current.CancellationToken);
        var credential = GitHubStatisticsCredential.Installation(connectionId, 601);

        var first = await harness.AccessService.GetTokenAsync(credential, TestContext.Current.CancellationToken);
        var cached = await harness.AccessService.GetTokenAsync(credential, TestContext.Current.CancellationToken);
        harness.Time.Advance(TimeSpan.FromMinutes(56));
        var renewed = await harness.AccessService.GetTokenAsync(credential, TestContext.Current.CancellationToken);

        first.Should().Be("renewed-token-1-601");
        cached.Should().Be(first, "innerhalb der fünfminütigen Sicherheitsmarge wird der Cache verwendet");
        renewed.Should().Be("renewed-token-2-601", "unterhalb der Marge wird dasselbe Installationskonto erneut authentifiziert");
        tokenRequests.Should().Be(2, "genau die erste Beschaffung und die Erneuerung erreichen den Token-Endpunkt");
        harness.AuthHandler.Requests.Should().OnlyContain(r => r.Uri.Contains("/app/installations/601/access_tokens"),
            "die Erneuerung wechselt weder Installation noch Credential-Art");
        harness.ApiHandler.Requests.Should().BeEmpty("die reine Tokenbeschaffung erzeugt keinen Repository-API-Request");
    }
}
