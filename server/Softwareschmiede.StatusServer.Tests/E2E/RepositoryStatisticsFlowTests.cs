using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Tests.Statistics;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.E2E;

/// <summary>Konsolidierte HTTP-End-to-End-Tests des Repository-Statistikflusses gegen die
/// hermetische <c>WebApplicationFactory</c> mit aufgezeichneter Fake-GitHub-API. Die Tests
/// starten bewusst wenige, dafür vollständige fachliche Wege über Root-Link, Authentifizierung,
/// Hintergrundscan, HTML-Ergebnis, Frischesemantik, Parallelität, Rollen, PathBase,
/// Rate-Limit und kontrollierte Leerzustände — ohne FlaUI, ConPTY oder echte GitHub-Zugriffe.</summary>
public sealed class RepositoryStatisticsFlowTests
{
    private static readonly Regex StatisticsLinkRegex = new(
        "href=\"(?<path>(?:/[^\"/]+)?/repositories/(?<id>\\d+)/statistics)\"",
        RegexOptions.Compiled);

    private static async Task<AuthTestClient> RegisterAdminAsync(RepositoryStatisticsTestWebApplicationFactory factory)
    {
        var client = AuthTestClient.Create(factory);
        (await client.RegisterFirstUserAsync("admin", "Geheim-123", TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.Redirect);
        return client;
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string description, int timeoutMilliseconds = 15000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition().ConfigureAwait(false))
            {
                return;
            }

            await Task.Delay(150, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("Erwarteter Zustand wurde nicht erreicht: " + description);
    }

    private static async Task<GitHubRepositoryStatisticsSyncState?> ReadStateAsync(
        RepositoryStatisticsTestWebApplicationFactory factory,
        long repositoryId = RepositoryStatisticsTestWebApplicationFactory.RepositoryId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        return await db.GitHubRepositoryStatisticsSyncStates
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.RepositoryId == repositoryId, TestContext.Current.CancellationToken);
    }

    private static async Task WaitForSucceededAsync(
        RepositoryStatisticsTestWebApplicationFactory factory,
        long repositoryId = RepositoryStatisticsTestWebApplicationFactory.RepositoryId)
    {
        try
        {
            await WaitUntilAsync(async () =>
            {
                var state = await ReadStateAsync(factory, repositoryId);
                return state?.Status == GitHubRepositoryStatisticsSyncStatus.Succeeded;
            }, "Sync-Status Succeeded");
        }
        catch (TimeoutException ex)
        {
            var state = await ReadStateAsync(factory, repositoryId);
            throw new TimeoutException(ex.Message + "; Endzustand: " + (state is null
                ? "<null>"
                : state.Status + "/" + state.Stage + "/" + state.LastError + "/next=" + state.NextPage + "/retry=" + state.NextRetryUtc), ex);
        }
    }

    private static IReadOnlyList<RecordedRepositoryStatisticsGitHubRequest> StatisticsPageRequests(
        RepositoryStatisticsTestWebApplicationFactory factory)
    {
        return factory.GetRecordedGitHubRequests()
            .Where(r => r.Path.EndsWith("/issues", StringComparison.Ordinal)
                && r.Query.Contains("state=all", StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    private static async Task SeedCatalogEntryAsync(
        RepositoryStatisticsTestWebApplicationFactory factory,
        long repositoryId,
        string fullName,
        RepositoryDiscoverySource source)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<RepositoryStatisticsStore>();
        var parts = fullName.Split('/');
        await store.UpsertCatalogEntryAsync(
            repositoryId,
            parts[0],
            parts[1],
            "https://github.com/" + fullName,
            DateTimeOffset.UtcNow.AddYears(-2),
            source,
            updateCanonicalMetadata: true,
            TestContext.Current.CancellationToken);
    }

    /// <summary>Happy Path und Frischesemantik: Der numerische Link wird von der Root-Seite
    /// gefolgt, der Hintergrundscan erzeugt ohne PR die HTML-Statistik; frischer Datenstand
    /// verursacht keinen neuen Issues-Request, veralteter Datenstand genau einen Incremental-Scan.</summary>
    [Fact]
    public async Task HappyPath_RootLinkToCompletedStatistics_AndDataThroughFreshness()
    {
        await using var factory = new RepositoryStatisticsTestWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        using var client = await RegisterAdminAsync(factory);

        var root = await client.Http.GetStringAsync("/", ct);
        var linkMatch = StatisticsLinkRegex.Match(root);
        linkMatch.Success.Should().BeTrue("der Root-Katalog muss den numerischen Statistik-Link enthalten");
        linkMatch.Groups["id"].Value.Should().Be(RepositoryStatisticsTestWebApplicationFactory.RepositoryId.ToString());

        var firstResponse = await client.Http.GetAsync(linkMatch.Groups["path"].Value, ct);
        firstResponse.StatusCode.Should().Be(HttpStatusCode.OK, "der erste Aufruf rendert sofort Fortschritt statt auf den Scan zu warten");

        var finalHtml = await firstResponse.Content.ReadAsStringAsync(ct);
        await WaitUntilAsync(async () =>
        {
            if (finalHtml.Contains("Offene Issues", StringComparison.Ordinal)
                && finalHtml.Contains("<svg", StringComparison.Ordinal))
            {
                return true;
            }

            finalHtml = await client.Http.GetStringAsync(linkMatch.Groups["path"].Value, ct);
            return false;
        }, "fertig gerenderte Statistikseite");

        await WaitForSucceededAsync(factory);
        finalHtml.Should().Contain("Offene Issues");
        finalHtml.Should().Contain("Geschlossene Issues");
        finalHtml.Should().Contain("Backlog-Trend");
        finalHtml.Should().Contain("Datenstand der Issues");
        finalHtml.Should().Contain("<svg", "die Diagramme sind inline-SVG");
        finalHtml.Should().NotContain("<script", "die Statistikseite bleibt JavaScript-frei");
        finalHtml.Should().Contain("laufender Monat");

        var state = await ReadStateAsync(factory);
        state.Should().NotBeNull();
        state!.ProcessedIssueCount.Should().Be(4, "nur echte Issues werden verarbeitet");
        state.SkippedPullRequestCount.Should().Be(1, "der PR-Datensatz wird anhand des pull_request-Objekts übersprungen");
        state.ScanKind.Should().Be(GitHubRepositoryStatisticsScanKind.Full);
        factory.GetRecordedGitHubRequests().Should().OnlyContain(r => !r.HasAuthorizationHeader,
            "der öffentliche anonyme Testkandidat sendet niemals Authorization");
        StatisticsPageRequests(factory).Should().Contain(r => r.Query.Contains("sort=created") && !r.Query.Contains("since="),
            "der Erstscan ist ein Full-Scan ohne since");

        // Frischer fachlicher Datenstand: ein erneuter Seitenaufruf erzeugt keinen weiteren Issues-Scan.
        factory.ClearRecordedGitHubRequests();
        var freshResponse = await client.Http.GetAsync(linkMatch.Groups["path"].Value, ct);
        freshResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        await Task.Delay(1200, ct);
        StatisticsPageRequests(factory).Should().BeEmpty(
            "DataThroughUtc liegt innerhalb der Stundenfrische; kein erneuter GitHub-Issues-Abruf");

        // Veralteter fachlicher Datenstand: genau ein Incremental-Scan mit since wird angestoßen.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
            var snapshot = await db.GitHubRepositoryStatisticsSnapshots.SingleAsync(ct);
            var mutableState = await db.GitHubRepositoryStatisticsSyncStates.SingleAsync(ct);
            var stale = DateTimeOffset.UtcNow.AddHours(-2);
            snapshot.DataThroughUtc = stale;
            mutableState.WatermarkUtc = stale;
            await db.SaveChangesAsync(ct);
        }

        factory.ClearRecordedGitHubRequests();
        var staleResponse = await client.Http.GetAsync(linkMatch.Groups["path"].Value, ct);
        staleResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        await WaitUntilAsync(() => Task.FromResult(
            StatisticsPageRequests(factory).Any(r => r.Query.Contains("sort=updated") && r.Query.Contains("since="))),
            "genau ein inkrementeller Scan nach veraltetem Datenstand");
        await WaitForSucceededAsync(factory);
        StatisticsPageRequests(factory)
            .Count(r => r.Query.Contains("per_page=2") && r.Query.Contains("page=1"))
            .Should().Be(1, "die veraltete Seite löst genau einen Scan aus");
    }

    /// <summary>Parallelität: Gleichzeitige GET-/POST-Aktualisierungen desselben Repositories
    /// werden sicher serialisiert und erzeugen genau einen fachlichen Scan.</summary>
    [Fact]
    public async Task ParallelGetAndPost_ProduceExactlyOneScan()
    {
        await using var factory = new RepositoryStatisticsTestWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        factory.SetIssueApiDelay(120);
        using var client = await RegisterAdminAsync(factory);

        // Root etabliert den Katalogeintrag über den produktiven Erkennungsweg; danach
        // werden GET und POST wirklich gleichzeitig ausgelöst.
        _ = await client.Http.GetStringAsync("/", ct);
        await client.RefreshAntiforgeryAsync("/", ct);
        factory.ClearRecordedGitHubRequests();

        var getTask = client.Http.GetAsync("/repositories/" + RepositoryStatisticsTestWebApplicationFactory.RepositoryId + "/statistics", ct);
        var postTask = client.PostFormAsync(
            "/repositories/" + RepositoryStatisticsTestWebApplicationFactory.RepositoryId + "/statistics/refresh",
            cancellationToken: ct);
        var responses = await Task.WhenAll(getTask, postTask);

        responses[0].StatusCode.Should().Be(HttpStatusCode.OK);
        responses[1].StatusCode.Should().Be(HttpStatusCode.Redirect, "der manuelle Refresh bleibt PRG");
        responses[1].Headers.Location!.OriginalString.Should().Contain("statistics");

        await WaitForSucceededAsync(factory);
        StatisticsPageRequests(factory)
            .Count(r => r.Query.Contains("per_page=2") && r.Query.Contains("page=1"))
            .Should().Be(1, "parallele GET/POST-Aufrufe dürfen keinen zweiten Scan desselben Repositories erzeugen");
        var state = await ReadStateAsync(factory);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded);
    }

    /// <summary>Konsolidierter Linktest: alle sechs Erkennungsquellen erhalten im Root-Katalog
    /// numerische Links; ein Überwacher darf die Seite lesen und Links/Formular-Actions tragen
    /// den konfigurierten PathBase-Präfix.</summary>
    [Fact]
    public async Task RootLinks_AllDiscoverySources_WatcherAccess_AndPathBase()
    {
        var settings = new Dictionary<string, string?> { ["PathBase"] = "/status" };
        await using var factory = new RepositoryStatisticsTestWebApplicationFactory(
            settings,
            syncWorkerEnabled: false,
            configureConfiguredRepository: false);
        var ct = TestContext.Current.CancellationToken;
        using var admin = await RegisterAdminAsync(factory);
        var seeder = new StatusServerDbSeeder(factory);
        (await seeder.CreateUserAsync("watcher", "Geheim-123", StatusRoles.Ueberwacher)).Succeeded.Should().BeTrue();

        var sources = new[]
        {
            RepositoryDiscoverySource.Configured,
            RepositoryDiscoverySource.AutoDiscovered,
            RepositoryDiscoverySource.AppInstallation,
            RepositoryDiscoverySource.Webhook,
            RepositoryDiscoverySource.ScmEvent,
            RepositoryDiscoverySource.AppSnapshot,
        };
        for (var index = 0; index < sources.Length; index++)
        {
            await SeedCatalogEntryAsync(factory, 200000 + index, "octo/repo" + index, sources[index]);
        }

        var root = await admin.Http.GetStringAsync("/", ct);
        foreach (var index in Enumerable.Range(0, sources.Length))
        {
            root.Should().Contain("/status/repositories/" + (200000 + index) + "/statistics",
                "jede Erkennungsquelle erhält einen numerischen Statistik-Link mit PathBase");
            root.Should().Contain("octo/repo" + index);
        }

        using var watcher = AuthTestClient.Create(factory);
        (await watcher.LoginAsync("watcher", "Geheim-123", ct)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        var statistics = await watcher.Http.GetAsync("/status/repositories/200000/statistics", ct);
        statistics.StatusCode.Should().Be(HttpStatusCode.OK, "die bestehende Seitenzugriffsrolle Überwacher reicht aus");
        var html = await statistics.Content.ReadAsStringAsync(ct);
        html.Should().Contain("action=\"/status/repositories/200000/statistics/refresh\"",
            "Formular-Actions berücksichtigen den externen PathBase-Präfix");
        html.Should().Contain("href=\"/status/", "Links berücksichtigen den externen PathBase-Präfix");
    }

    /// <summary>Rate-Limit-Retry: Der erste rate-limitierte Versuch erzeugt einen sichtbaren
    /// Wiederanlaufzeitpunkt; vor Reset folgen keine weiteren statistischen Requests, nach Reset
    /// und abgeschaltetem Limit setzt der persistente Worker die Aktualisierung fort.</summary>
    [Fact]
    public async Task RateLimitRetry_WaitsBeforeResetAndContinuesAfterReset()
    {
        await using var factory = new RepositoryStatisticsTestWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        using var client = await RegisterAdminAsync(factory);
        _ = await client.Http.GetStringAsync("/", ct);
        var path = "/repositories/" + RepositoryStatisticsTestWebApplicationFactory.RepositoryId + "/statistics";
        _ = await client.Http.GetStringAsync(path, ct);
        await WaitForSucceededAsync(factory);

        factory.SetRateLimit(enabled: true, retryAfterSeconds: 2);
        var html = await client.RefreshAntiforgeryAsync(path, ct);
        var refresh = await client.PostFormAsync(path + "/refresh", cancellationToken: ct);
        refresh.StatusCode.Should().Be(HttpStatusCode.Redirect);

        await WaitUntilAsync(async () =>
        {
            var state = await ReadStateAsync(factory);
            return state?.Status == GitHubRepositoryStatisticsSyncStatus.WaitingForRetry && state.NextRetryUtc is not null;
        }, "persistierter WaitingForRetry-Zustand nach Rate-Limit");

        factory.ClearRecordedGitHubRequests();
        await Task.Delay(700, ct);
        StatisticsPageRequests(factory).Should().BeEmpty(
            "vor dem Retry-Zeitpunkt darf der Worker keine weiteren GitHub-Issues-Anfragen senden");

        var retryPage = await client.Http.GetStringAsync(path, ct);
        retryPage.Should().Contain("frühestens um", "die UI erklärt den Wiederanlaufzeitpunkt");
        retryPage.Should().Contain("gedrosselt", "die UI erklärt das Rate-Limit verständlich");
        retryPage.Should().Contain("Datenstand der Issues", "der ältere erfolgreiche Stand bleibt sichtbar");

        await Task.Delay(1600, ct);
        factory.SetRateLimit(enabled: false);
        await WaitUntilAsync(async () =>
        {
            var state = await ReadStateAsync(factory);
            return state?.Status == GitHubRepositoryStatisticsSyncStatus.Succeeded
                && state.LastError is null;
        }, "automatische Fortsetzung nach dem Retry-Zeitpunkt", timeoutMilliseconds: 8000);
        StatisticsPageRequests(factory).Should().NotBeEmpty(
            "nach dem Reset bzw. Retry-Zeitpunkt läuft der Scan automatisch erneut");
    }

    /// <summary>Leeres Repository und fehlende geschlossene Issues: Ein erfolgreicher Scan ohne
    /// Issue-Daten ist kein Fehler, sondern erhält verständliche Leerzustände an Kennzahlen und Seite.</summary>
    [Fact]
    public async Task EmptyRepository_RendersUnderstandableSuccessfulEmptyState()
    {
        await using var factory = new RepositoryStatisticsTestWebApplicationFactory();
        var ct = TestContext.Current.CancellationToken;
        factory.ReplaceIssues([]);
        using var client = await RegisterAdminAsync(factory);
        _ = await client.Http.GetStringAsync("/", ct);
        var path = "/repositories/" + RepositoryStatisticsTestWebApplicationFactory.RepositoryId + "/statistics";

        _ = await client.Http.GetStringAsync(path, ct);
        await WaitForSucceededAsync(factory);
        var html = await client.Http.GetStringAsync(path, ct);

        html.Should().Contain("Dieses Repository enthält aktuell keine Issues");
        html.Should().Contain("noch keine geschlossenen Issues",
            "der Strich bei Bearbeitungszeiten wird fachlich erklärt");
        html.Should().NotContain("Aktualisierung derzeit nicht möglich",
            "ein leeres Repository ist ein erfolgreicher Leerzustand, kein Fehlerlauf");
    }

    /// <summary>Restart/Fortsetzung: Ein persistent eingereihter, bereits begonnener Scan überlebt
    /// den Factory-Neustart auf derselben SQLite-Datei und wird vom neuen Worker mit denselben
    /// Fortschrittsmarken fortgesetzt statt erneut bei Seite eins zu beginnen.</summary>
    [Fact]
    public async Task Restart_SecondFactoryContinuesPersistedScan()
    {
        var directory = Path.Combine(Path.GetTempPath(), "statusserver-statistics-e2e-" + Guid.NewGuid().ToString("N"));
        var databasePath = Path.Combine(directory, "statusserver.db");
        try
        {
            var scanStarted = DateTimeOffset.UtcNow.AddMinutes(-1);
            await using (var factory = new RepositoryStatisticsTestWebApplicationFactory(syncWorkerEnabled: false)
            {
                DatabasePathOverride = databasePath,
            })
            {
                var ct = TestContext.Current.CancellationToken;
                using var client = await RegisterAdminAsync(factory);
                _ = await client.Http.GetStringAsync("/", ct);
                var repositoryId = RepositoryStatisticsTestWebApplicationFactory.RepositoryId;
                var path = "/repositories/" + repositoryId + "/statistics";
                _ = await client.Http.GetStringAsync(path, ct);

                await using var scope = factory.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
                var state = await db.GitHubRepositoryStatisticsSyncStates.SingleAsync(s => s.RepositoryId == repositoryId, ct);
                state.ScanStartedUtc = scanStarted;
                state.ScanSinceUtc = scanStarted.AddYears(-1);
                state.ScanThroughUtc = DateTimeOffset.UtcNow.AddSeconds(-20);
                state.Stage = "Issues";
                state.NextPage = 2;
                state.ResumeAnchorUtc = DateTimeOffset.UtcNow.AddDays(-70);
                state.ProcessedPages = 1;
                state.ProcessedIssueCount = 1;
                state.CredentialKind = GitHubRepositoryStatisticsCredentialKind.Anonymous;
                await db.SaveChangesAsync(ct);
            }

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            await using (var factory = new RepositoryStatisticsTestWebApplicationFactory
            {
                DatabasePathOverride = databasePath,
            })
            {
                // Ohne HTTP-Zugriff den Testhost ausdrücklich starten, damit auch die
                // Hintergrunddienste der zweiten Instanz laufen.
                _ = factory.Server;
                await WaitForSucceededAsync(factory);
                var state = await ReadStateAsync(factory);
                state.Should().NotBeNull();
                state!.ScanStartedUtc.Should().BeCloseTo(scanStarted, TimeSpan.FromSeconds(1),
                    "der ursprüngliche Scanstart bleibt über den Server-Neustart als Fortsetzungsmarke erhalten");
                state.ProcessedPages.Should().BeGreaterThanOrEqualTo(1,
                    "bereits persistierter Fortschritt geht beim Neustart nicht verloren");
                StatisticsPageRequests(factory).Should().Contain(r => r.Query.Contains("state=all"),
                    "der neue Worker setzt den persistent eingereihten Lauf wirklich fort");
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // SQLite-Handles können im Testhost kurz nachwirken; das Temp-Verzeichnis ist unkritisch.
            }
        }
    }
}
