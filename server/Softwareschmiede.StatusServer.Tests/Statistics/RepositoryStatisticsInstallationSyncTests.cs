using System.Globalization;
using System.Net;
using FluentAssertions;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>Sync-Runner-Nachweise des Installationspfads: Token-Erneuerung bei 401 ohne
/// Credential-Wechsel sowie Tokenfreiheit des persistierten und gerenderten Fehlerpfads.</summary>
public sealed class RepositoryStatisticsInstallationSyncTests
{
    private const long RepositoryId = 42;
    private const string FullName = "octo/demo";

    private static readonly string MetadataJson =
        "{\"id\":42,\"name\":\"demo\",\"full_name\":\"octo/demo\",\"html_url\":\"https://github.com/octo/demo\",\"created_at\":\"2024-01-01T00:00:00Z\"}";

    /// <summary>Ein 401 während des Scans invalidiert nur das Installationstoken. Der Retry verwendet
    /// ein neues Token derselben Connection/Installation und nicht das konfigurierte PAT oder anonymen Zugriff.</summary>
    [Fact]
    public async Task Scan_Ein401ErneuertTokenDerselbenInstallationOhneDowngrade()
    {
        const string pat = "pat-scan-test";
        var tokenRequests = 0;
        using var harness = new StatisticsCredentialTestHarness(
            request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                var query = request.RequestUri.Query;
                var authorization = request.Headers.Authorization?.ToString();
                if (path == "/repositories/42")
                {
                    return StatisticsCredentialTestHarness.JsonWithDate(MetadataJson, StatisticsCredentialTestHarness.Now);
                }

                if (path == "/repositories/42/issues" && query.Contains("per_page=1"))
                {
                    return StatisticsCredentialTestHarness.JsonWithDate("[]", StatisticsCredentialTestHarness.Now);
                }

                if (path == "/repositories/42/issues")
                {
                    if (authorization == "Bearer scan-installation-token-1")
                    {
                        return StatisticsCredentialTestHarness.Json(
                            "{\"secret\":\"response-body-secret\"}",
                            HttpStatusCode.Unauthorized);
                    }

                    if (authorization == "Bearer scan-installation-token-2")
                    {
                        return StatisticsCredentialTestHarness.JsonWithDate("[]", StatisticsCredentialTestHarness.Now);
                    }
                }

                return StatisticsCredentialTestHarness.Json("{}", HttpStatusCode.NotFound);
            },
            _ =>
            {
                tokenRequests++;
                return StatisticsCredentialTestHarness.Json(
                    "{\"token\":\"scan-installation-token-" + tokenRequests + "\",\"expires_at\":\""
                    + StatisticsCredentialTestHarness.Now.AddHours(1).ToString("O", CultureInfo.InvariantCulture) + "\"}");
            },
            pat);
        var connectionId = await harness.SeedConnectionAsync("app-a", TestContext.Current.CancellationToken);
        await harness.SeedInstallationAsync(connectionId, 801, RepositoryId, FullName, TestContext.Current.CancellationToken);
        await harness.SeedCatalogAsync(RepositoryId, FullName, TestContext.Current.CancellationToken);

        await harness.AcquireLeaseAndRunAsync(RepositoryId, TestContext.Current.CancellationToken);

        var state = await harness.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state.Should().NotBeNull();
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded);
        state.CredentialKind.Should().Be(GitHubRepositoryStatisticsCredentialKind.Installation);
        state.CredentialConnectionId.Should().Be(connectionId);
        state.CredentialInstallationId.Should().Be(801);
        tokenRequests.Should().Be(2, "der 401 veranlasst genau eine Erneuerung desselben Installationstokens");
        harness.AuthHandler.Requests.Should().OnlyContain(r => r.Uri.Contains("/app/installations/801/access_tokens"));
        harness.ApiHandler.Requests.Should().Contain(r => r.Authorization == "Bearer scan-installation-token-1");
        harness.ApiHandler.Requests.Should().Contain(r => r.Authorization == "Bearer scan-installation-token-2");
        harness.ApiHandler.Requests.Should().NotContain(r => r.Authorization == "Bearer " + pat,
            "der Scan darf nicht auf das PAT downgraden");
        harness.ApiHandler.Requests.Should().NotContain(r => r.Authorization == null,
            "der Scan darf nicht anonym downgraden");
        state.LastError.Should().BeNull();
    }

    /// <summary>Ein Serverfehler mit geheimnisartiger Antwort und einem Installationstoken erzeugt
    /// weder im gespeicherten Fehlertext noch im gerenderten HTML eine Token-, PAT- oder Body-Preisgabe.</summary>
    [Fact]
    public async Task Scan_FehlerUndHtmlEnthaltenKeineTokensOderResponseBodies()
    {
        const string installationToken = "scan-installation-token-1";
        const string pat = "pat-geheim-html";
        const string responseSecret = "response-body-secret-html";
        using var harness = new StatisticsCredentialTestHarness(
            request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                var query = request.RequestUri.Query;
                if (path == "/repositories/42")
                {
                    return StatisticsCredentialTestHarness.JsonWithDate(MetadataJson, StatisticsCredentialTestHarness.Now);
                }

                if (path == "/repositories/42/issues" && query.Contains("per_page=1"))
                {
                    return StatisticsCredentialTestHarness.JsonWithDate("[]", StatisticsCredentialTestHarness.Now);
                }

                return StatisticsCredentialTestHarness.Json(
                    "{\"secret\":\"" + responseSecret + "\"}",
                    HttpStatusCode.InternalServerError);
            },
            _ => StatisticsCredentialTestHarness.Json(
                "{\"token\":\"" + installationToken + "\",\"expires_at\":\""
                + StatisticsCredentialTestHarness.Now.AddHours(1).ToString("O", CultureInfo.InvariantCulture) + "\"}"),
            pat,
            options => options.MaxNoProgressFailures = 1);
        var connectionId = await harness.SeedConnectionAsync("app-a", TestContext.Current.CancellationToken);
        await harness.SeedInstallationAsync(connectionId, 802, RepositoryId, FullName, TestContext.Current.CancellationToken);
        await harness.SeedCatalogAsync(RepositoryId, FullName, TestContext.Current.CancellationToken);

        await harness.AcquireLeaseAndRunAsync(RepositoryId, TestContext.Current.CancellationToken);

        var state = await harness.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state.Should().NotBeNull();
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Failed);
        state.LastError.Should().NotBeNull();
        state.LastError.Should().NotContain(installationToken);
        state.LastError.Should().NotContain(pat);
        state.LastError.Should().NotContain(responseSecret);

        var model = new RepositoryStatisticsPageViewModel(
            RepositoryId,
            FullName,
            "https://github.com/octo/demo",
            [],
            null,
            state.Status.ToString(),
            state.Stage,
            ScanActive: false,
            state.ScanStartedUtc,
            state.ProcessedPages,
            state.ProcessedIssueCount,
            state.SkippedPullRequestCount,
            state.DeletionCandidateCount,
            state.DeletionVerifiedCount,
            state.NextRetryUtc,
            state.LastError,
            state.LastErrorUtc,
            state.LastSuccessUtc,
            Snapshot: null,
            StatusMessage: null,
            StatusMessageKey: null);
        var html = new RepositoryStatisticsPageComposer(harness.Time).Render(model, null);

        html.Should().NotContain(installationToken);
        html.Should().NotContain(pat);
        html.Should().NotContain(responseSecret);
    }

    /// <summary>Schlägt die fällige Erneuerung des Tokens einer bereits gewählten Installation fehl,
    /// wird der Lauf kontrolliert als authentication-Fehler persistiert statt die Stage-Maschine
    /// mit einer unbehandelten App-Auth-Ausnahme zu verlassen.</summary>
    [Fact]
    public async Task Scan_FehlgeschlageneTokenErneuerungWirdKontrolliertAlsAuthenticationPersistiert()
    {
        const string pat = "pat-kein-downgrade";
        var tokenRequests = 0;
        StatisticsCredentialTestHarness? harnessReference = null;
        using var harness = new StatisticsCredentialTestHarness(
            request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                var query = request.RequestUri.Query;
                if (path == "/repositories/42")
                {
                    return StatisticsCredentialTestHarness.JsonWithDate(MetadataJson, StatisticsCredentialTestHarness.Now);
                }

                if (path == "/repositories/42/issues" && query.Contains("per_page=1"))
                {
                    // Unmittelbar nach der erfolgreichen Scanstart-Probe wird die Restlaufzeit
                    // des zuvor bezogenen Tokens unter die fünfminütige Erneuerungsschwelle gedreht.
                    harnessReference!.Time.Advance(TimeSpan.FromMinutes(6));
                    return StatisticsCredentialTestHarness.JsonWithDate("[]", StatisticsCredentialTestHarness.Now);
                }

                return StatisticsCredentialTestHarness.Json("[]");
            },
            _ =>
            {
                tokenRequests++;
                if (tokenRequests > 1)
                {
                    return StatisticsCredentialTestHarness.Json("{}", HttpStatusCode.InternalServerError);
                }

                return StatisticsCredentialTestHarness.Json(
                    "{\"token\":\"expiring-installation-token\",\"expires_at\":\""
                    + StatisticsCredentialTestHarness.Now.AddMinutes(10).ToString("O", CultureInfo.InvariantCulture) + "\"}");
            },
            pat);
        harnessReference = harness;
        var connectionId = await harness.SeedConnectionAsync("app-a", TestContext.Current.CancellationToken);
        await harness.SeedInstallationAsync(connectionId, 803, RepositoryId, FullName, TestContext.Current.CancellationToken);
        await harness.SeedCatalogAsync(RepositoryId, FullName, TestContext.Current.CancellationToken);

        await harness.AcquireLeaseAndRunAsync(RepositoryId, TestContext.Current.CancellationToken);

        var state = await harness.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state.Should().NotBeNull();
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Failed,
            "ein Authentifizierungsfehler der bereits gewählten Installation ist terminal und kontrolliert");
        state.LastError.Should().StartWith("authentication:");
        state.LastError.Should().NotContain("expiring-installation-token");
        state.LastError.Should().NotContain(pat);
        tokenRequests.Should().Be(2, "die fällige Erneuerung wurde genau einmal versucht");
        harness.ApiHandler.Requests.Should().NotContain(r => r.Authorization == "Bearer " + pat);
        harness.ApiHandler.Requests.Should().NotContain(r => r.Authorization == null);
    }
}
