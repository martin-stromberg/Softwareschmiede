using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Statistics;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Statistics;

/// <summary>End-to-end-Tests der Stage-Maschine des <see cref="RepositoryStatisticsSyncRunner"/>
/// gegen In-Memory-SQLite und einen gefakten GitHub-API-Handler.</summary>
public sealed class RepositoryStatisticsSyncRunnerTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private const long RepositoryId = 42;

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        public List<string> Requests { get; } = [];

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.ToString());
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

        public Arrangement(Func<HttpRequestMessage, HttpResponseMessage> responder, Action<RepositoryStatisticsOptions>? configureOptions = null)
        {
            Db = new StatusServerTestDb();
            Time = new MutableTimeProvider(Now);
            Store = new RepositoryStatisticsStore(Db.Context, Time);
            Handler = new FakeHandler(responder);
            Queue = new RepositoryStatisticsSyncQueue();

            var statisticsOptions = new RepositoryStatisticsOptions
            {
                PageSize = 2,
                LeaseMinutes = 2,
                MaxPagesPerActivation = 100,
                MaxActivationSeconds = 3600,
                ScanOverlapMinutes = 5,
                ClockSkewSafetySeconds = 60,
                FullReconciliationIntervalHours = 24,
                MaxDeletionVerificationsPerFullScan = 50,
                RetryBaseSeconds = 60,
                RetryMaxSeconds = 3600,
                MaxNoProgressFailures = 8,
                FreshnessMinutes = 60,
            };
            configureOptions?.Invoke(statisticsOptions);
            StatisticsOptions = statisticsOptions;
            var options = Microsoft.Extensions.Options.Options.Create(statisticsOptions);

            _tempDirectory = Path.Combine(Path.GetTempPath(), "sws-runner-test-" + Guid.NewGuid().ToString("N"));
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
                Microsoft.Extensions.Options.Options.Create(new GitHubOptions()),
                Time);
            RequestService = new RepositoryStatisticsSyncRequestService(Store, Queue, options, Time);
            Runner = new RepositoryStatisticsSyncRunner(
                Store,
                accessService,
                apiClient,
                RequestService,
                options,
                Time,
                NullLogger<RepositoryStatisticsSyncRunner>.Instance);
        }

        public StatusServerTestDb Db { get; }

        public MutableTimeProvider Time { get; }

        public RepositoryStatisticsStore Store { get; }

        public FakeHandler Handler { get; }

        public RepositoryStatisticsSyncQueue Queue { get; }

        public RepositoryStatisticsSyncRequestService RequestService { get; }

        public RepositoryStatisticsSyncRunner Runner { get; }

        public RepositoryStatisticsOptions StatisticsOptions { get; }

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

    private static HttpResponseMessage JsonWithDate(string json, DateTimeOffset dateUtc)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        response.Headers.Date = dateUtc;
        return response;
    }

    private static string MetadataJson()
        => "{\"id\":" + RepositoryId + ",\"name\":\"demo\",\"full_name\":\"octo/demo\",\"html_url\":\"https://github.com/octo/demo\",\"created_at\":\"2024-01-01T00:00:00Z\"}";

    private static string IssueJson(long id, long number, string state, string created, string updated, string? closed, bool pullRequest = false, string? repositoryUrl = null)
        => "{\"id\":" + id + ",\"number\":" + number + ",\"state\":\"" + state + "\""
            + ",\"created_at\":\"" + created + "\",\"updated_at\":\"" + updated + "\""
            + (closed is null ? ",\"closed_at\":null" : ",\"closed_at\":\"" + closed + "\"")
            + (pullRequest ? ",\"pull_request\":{}" : string.Empty)
            + (repositoryUrl is null ? string.Empty : ",\"repository_url\":\"" + repositoryUrl + "\"")
            + "}";

    /// <summary>Standard-API: Metadaten plus zwei Issue-Seiten (PageSize=2): erste Seite voll
    /// (Issue + PR), zweite Seite ein geschlossenes Issue — danach rohe Elementzahl kleiner PageSize.</summary>
    private static HttpResponseMessage StandardResponder(HttpRequestMessage request, DateTimeOffset dateUtc)
    {
        var path = request.RequestUri!.AbsolutePath;
        var query = request.RequestUri.Query;
        if (path == "/repositories/42")
        {
            return JsonWithDate(MetadataJson(), dateUtc);
        }

        if (path == "/repositories/42/issues" && query.Contains("per_page=1"))
        {
            return JsonWithDate("[]", dateUtc);
        }

        if (path == "/repositories/42/issues")
        {
            var pageParam = query.TrimStart('?').Split('&')
                .Select(part => part.Split('=', 2))
                .Where(kv => kv.Length == 2 && kv[0] == "page")
                .Select(kv => kv[1])
                .FirstOrDefault();
            if (pageParam == "1")
            {
                return JsonWithDate("[" + string.Join(",",
                    IssueJson(1001, 1, "open", "2026-05-01T10:00:00Z", "2026-05-01T10:00:00Z", null),
                    IssueJson(1002, 2, "open", "2026-05-02T10:00:00Z", "2026-05-02T10:00:00Z", null, pullRequest: true)) + "]", dateUtc);
            }

            return JsonWithDate("[" + IssueJson(1003, 3, "closed", "2026-05-03T10:00:00Z", "2026-05-04T10:00:00Z", "2026-05-05T10:00:00Z") + "]", dateUtc);
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
    }

    private static async Task SeedCatalogAsync(Arrangement arrangement)
    {
        await arrangement.Store.UpsertCatalogEntryAsync(
            RepositoryId, "octo", "demo", "https://github.com/octo/demo", new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
            RepositoryDiscoverySource.Configured, true, TestContext.Current.CancellationToken);
    }

    private static async Task RunOnceAsync(Arrangement arrangement)
    {
        var leaseUntil = arrangement.Time.GetUtcNow() + TimeSpan.FromMinutes(5);
        (await arrangement.Store.TryAcquireLeaseAsync(RepositoryId, "test-lease", leaseUntil, TestContext.Current.CancellationToken))
            .Should().BeTrue("der eingereihte Lauf muss atomar übernommen werden können");
        await arrangement.Runner.RunAsync(RepositoryId, "test-lease", TestContext.Current.CancellationToken);
    }

    /// <summary>FullScan TraversiertSeitenSchreibtAggregateUndWatermark.</summary>
    [Fact]
    public async Task FullScan_TraversiertSeitenSchreibtAggregateUndWatermark()
    {
        using var arrangement = new Arrangement(request => StandardResponder(request, Now));
        await SeedCatalogAsync(arrangement);

        var request = await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);
        request.Outcome.Should().Be(RepositoryStatisticsSyncRequestOutcome.Enqueued);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state.Should().NotBeNull();
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded);
        state.ScanKind.Should().Be(GitHubRepositoryStatisticsScanKind.Full);
        state.LastSuccessUtc.Should().Be(Now);
        state.LastFullScanUtc.Should().Be(Now);
        state.WatermarkUtc.Should().NotBeNull();
        // Die feste Obergrenze folgt dem GitHub-Date-Header minus 10 Sekunden, sekundengefloort.
        state.WatermarkUtc.Should().Be(Floor(Now - TimeSpan.FromSeconds(10)));
        state.ProcessedIssueCount.Should().Be(2, "zwei echte Issues innerhalb des Fensters");
        state.SkippedPullRequestCount.Should().Be(1, "der PR innerhalb des Fensters wird gezählt und übersprungen");

        var issues = await arrangement.Db.Context.GitHubRepositoryIssues
            .OrderBy(i => i.Number)
            .ToListAsync(TestContext.Current.CancellationToken);
        issues.Should().HaveCount(2);
        issues.Select(i => i.Number).Should().Equal(1, 3);

        var events = await arrangement.Db.Context.GitHubRepositoryIssueEvents
            .OrderBy(e => e.IssueNumber).ThenBy(e => e.EventType)
            .ToListAsync(TestContext.Current.CancellationToken);
        events.Should().Contain(e => e.IssueNumber == 1 && e.EventType == "opened" && e.IsReconstructed);
        events.Should().Contain(e => e.IssueNumber == 3 && e.EventType == "closed" && e.IsReconstructed);

        var snapshot = await arrangement.Db.Context.GitHubRepositoryStatisticsSnapshots
            .SingleOrDefaultAsync(TestContext.Current.CancellationToken);
        snapshot.Should().NotBeNull();
        snapshot!.OpenIssuesCount.Should().Be(1);
        snapshot.ClosedIssuesCount.Should().Be(1);
        snapshot.DataThroughUtc.Should().Be(state.WatermarkUtc!.Value);

        var monthlyCount = await arrangement.Db.Context.GitHubRepositoryStatisticsMonthlyPoints
            .CountAsync(TestContext.Current.CancellationToken);
        monthlyCount.Should().BeGreaterThan(0);
    }

    /// <summary>FullScan ZweiteAnforderungWaehrendFrischeIstBereitsAktiv.</summary>
    [Fact]
    public async Task Anforderung_FrischerErfolgOhneForceWirdNichtErneutEingereiht()
    {
        using var arrangement = new Arrangement(request => StandardResponder(request, Now));
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);
        await RunOnceAsync(arrangement);

        var repeated = await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);
        repeated.Outcome.Should().Be(RepositoryStatisticsSyncRequestOutcome.AlreadyActive);

        var forced = await arrangement.RequestService.RequestAsync(RepositoryId, force: true, "manual", TestContext.Current.CancellationToken);
        forced.Outcome.Should().Be(RepositoryStatisticsSyncRequestOutcome.Enqueued);
        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.ScanKind.Should().Be(GitHubRepositoryStatisticsScanKind.Incremental,
            "mit verwertbarer Watermark ist auch ein manueller Refresh ein erzwungener Incremental-Scan");
    }

    /// <summary>IncrementalScan VerwendetSinceUndSortierungUpdated.</summary>
    [Fact]
    public async Task IncrementalScan_VerwendetSinceUndSortierungUpdated()
    {
        using var arrangement = new Arrangement(request => StandardResponder(request, Now));
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);
        await RunOnceAsync(arrangement);

        arrangement.Handler.Requests.Clear();
        await arrangement.RequestService.RequestAsync(RepositoryId, force: true, "manual", TestContext.Current.CancellationToken);
        await RunOnceAsync(arrangement);

        var issueListRequests = arrangement.Handler.Requests
            .Where(r => r.Contains("/issues?", StringComparison.Ordinal) && !r.Contains("per_page=1", StringComparison.Ordinal))
            .ToList();
        issueListRequests.Should().NotBeEmpty();
        issueListRequests.Should().OnlyContain(r =>
            r.Contains("sort=updated", StringComparison.Ordinal) && r.Contains("since=", StringComparison.Ordinal),
            "incrementelle Scans nutzen updated-Sortierung und die Watermark-Überlappung als since");
    }

    /// <summary>Fehler RateLimitWartetMitRetryAtUtc.</summary>
    [Fact]
    public async Task Fehler_RateLimitWartetMitRetryAtUtc()
    {
        var retryAt = Now + TimeSpan.FromMinutes(30);
        using var arrangement = new Arrangement(request =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)429)
            {
                Content = new StringContent("{\"message\":\"rate limited\"}", Encoding.UTF8, "application/json"),
            };
            response.Headers.Add("Retry-After", "1800");
            return response;
        });
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state.Should().NotBeNull();
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.WaitingForRetry);
        state.NextRetryUtc.Should().NotBeNull();
        state.NextRetryUtc!.Value.Should().BeCloseTo(Now + TimeSpan.FromMinutes(30) + TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(2),
            "Retry-After plus Sicherheitsabstand bestimmt den Wiederanlaufzeitpunkt");
        state.NoProgressFailureCount.Should().Be(1);
        state.QueuedAtUtc.Should().Be(state.NextRetryUtc.Value,
            "fällige Wiederholungen ordnen sich nach dem tatsächlichen Wiederanlaufzeitpunkt ein");

        // Vor NextRetryUtc startet kein erneuter Lauf.
        var blocked = await arrangement.RequestService.RequestAsync(RepositoryId, force: true, "manual", TestContext.Current.CancellationToken);
        blocked.Outcome.Should().Be(RepositoryStatisticsSyncRequestOutcome.RetryPending);
    }

    /// <summary>Fehler AuthenticationIstTerminalOhneRetry.</summary>
    [Fact]
    public async Task Fehler_NotFoundAufAllenKandidatenIstTerminalFailed()
    {
        using var arrangement = new Arrangement(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("{\"message\":\"Not Found\"}", Encoding.UTF8, "application/json"),
        });
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Failed,
            "not-found auf dem letzten Kandidaten ist terminal ohne automatischen Sofort-Retry");
        state.LastError.Should().NotBeNullOrEmpty();
    }

    /// <summary>N2: Ein alt gewordener Runner darf den Fehlerzustand einer inzwischen
    /// fremd übernommenen Lease nicht überschreiben.</summary>
    [Fact]
    public async Task Fehlerzustand_FremdeLeaseWirdNichtUeberschrieben()
    {
        using var arrangement = new Arrangement(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("{\"message\":\"boom\"}", Encoding.UTF8, "application/json"),
        });
        await SeedCatalogAsync(arrangement);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = RepositoryId,
            Status = GitHubRepositoryStatisticsSyncStatus.Running,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            LeaseOwner = "neuer-worker",
            LeaseUntilUtc = Now.AddMinutes(5),
            QueuedAtUtc = Now.AddMinutes(-10),
            CreatedUtc = Now.AddMinutes(-10),
            UpdatedUtc = Now.AddMinutes(-1),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await arrangement.Runner.RunAsync(RepositoryId, "alter-worker", TestContext.Current.CancellationToken);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Running,
            "der Fehlerzustandswechsel des alten Workers wird verworfen");
        state.LeaseOwner.Should().Be("neuer-worker");
        state.LastError.Should().BeNull("kein fremder Fehlerzustand wurde persistiert");
    }

    /// <summary>BudgetYield UndReanchor SetzenFortschrittFort.</summary>
    [Fact]
    public async Task BudgetYield_UndReanchorSetzenFortschrittFort()
    {
        // Vier Inhaltsseiten (drei voll, eine partiell) bei MaxPagesPerActivation=2:
        // die erste Aktivierung verarbeitet zwei Seiten und yieldet kooperativ; die
        // Fortsetzungen verankern binär neu und setzen idempotent fort, bis der Scan abschließt.
        HttpResponseMessage Responder(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = request.RequestUri.Query;
            if (path == "/repositories/42")
            {
                return JsonWithDate(MetadataJson(), Now);
            }

            if (query.Contains("per_page=1", StringComparison.Ordinal))
            {
                return JsonWithDate("[]", Now);
            }

            var pageParam = query.TrimStart('?').Split('&')
                .Select(part => part.Split('=', 2))
                .Where(kv => kv.Length == 2 && kv[0] == "page")
                .Select(kv => kv[1])
                .FirstOrDefault();
            return pageParam switch
            {
                "1" => JsonWithDate("[" + string.Join(",",
                    IssueJson(1001, 1, "open", "2026-05-01T10:00:00Z", "2026-05-01T10:00:00Z", null),
                    IssueJson(1002, 2, "open", "2026-05-02T10:00:00Z", "2026-05-02T10:00:00Z", null)) + "]", Now),
                "2" => JsonWithDate("[" + string.Join(",",
                    IssueJson(1003, 3, "open", "2026-05-03T10:00:00Z", "2026-05-03T10:00:00Z", null),
                    IssueJson(1004, 4, "open", "2026-05-04T10:00:00Z", "2026-05-04T10:00:00Z", null)) + "]", Now),
                "3" => JsonWithDate("[" + string.Join(",",
                    IssueJson(1005, 5, "closed", "2026-05-05T10:00:00Z", "2026-05-05T10:00:00Z", "2026-05-06T10:00:00Z"),
                    IssueJson(1006, 6, "open", "2026-05-07T10:00:00Z", "2026-05-07T10:00:00Z", null)) + "]", Now),
                _ => JsonWithDate("[" + IssueJson(1007, 7, "open", "2026-05-08T10:00:00Z", "2026-05-08T10:00:00Z", null) + "]", Now),
            };
        }

        using var arrangement = new Arrangement(
            Responder,
            options => options.MaxPagesPerActivation = 2);
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        // Erste Aktivierung: höchstens zwei Seiten, dann kooperatives Yield zurück auf Queued.
        await RunOnceAsync(arrangement);
        var intermediate = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        intermediate!.ProcessedPages.Should().BeLessThan(4, "das Seitenbudget unterbricht die Traversierung");
        intermediate.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Queued);

        // Fortsetzung mit realistischem Budget: Neuverankerung über binäre Suche,
        // idempotente Upserts des konservativen Rewinds, Abschluss in einer Aktivierung.
        arrangement.StatisticsOptions.MaxPagesPerActivation = 100;
        arrangement.Time.Advance(TimeSpan.FromMinutes(1));
        await RunOnceAsync(arrangement);
        var finalState = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        var succeeded = finalState!.Status == GitHubRepositoryStatisticsSyncStatus.Succeeded;

        succeeded.Should().BeTrue("der Scan wird nach Budget-Yields über den Reanchor fortgesetzt und abgeschlossen");
        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.ProcessedIssueCount.Should().BeGreaterThanOrEqualTo(7);
        var issues = await arrangement.Db.Context.GitHubRepositoryIssues
            .CountAsync(TestContext.Current.CancellationToken);
        issues.Should().Be(7, "idempotente Upserts erzeugen trotz Reanchor-Rewind keine Duplikate");
    }

    /// <summary>N5: Wenn das Aktivierungsbudget bereits während der binären Neuverankerung
    /// ausgeht, bleibt der Lauf konservativ an der zuletzt committed Seite statt die gesamte
    /// Traversierung wieder bei Seite 1 zu beginnen.</summary>
    [Fact]
    public async Task Reanchor_BudgetAusfallBehaeltLetzteCommittedSeiteStattSeiteEins()
    {
        HttpResponseMessage Responder(HttpRequestMessage request)
        {
            var query = request.RequestUri!.Query;
            var pageParam = query.TrimStart('?').Split('&')
                .Select(part => part.Split('=', 2))
                .Where(kv => kv.Length == 2 && kv[0] == "page")
                .Select(kv => kv[1])
                .FirstOrDefault();
            return pageParam switch
            {
                // Die Sondierung liegt vollständig vor dem Resume-Anker, sodass noch kein
                // Kandidat gefunden ist, wenn das Seitenbudget nach genau einer Probe ausgeht.
                "2" => JsonWithDate("[" + string.Join(",",
                    IssueJson(1001, 1, "open", "2026-05-01T10:00:00Z", "2026-05-01T10:00:00Z", null),
                    IssueJson(1002, 2, "open", "2026-05-02T10:00:00Z", "2026-05-02T10:00:00Z", null)) + "]", Now),
                "4" => JsonWithDate("[" + IssueJson(1004, 4, "open", "2026-05-21T10:00:00Z", "2026-05-21T10:00:00Z", null) + "]", Now),
                _ => JsonWithDate("[]", Now),
            };
        }

        using var arrangement = new Arrangement(Responder, options => options.MaxPagesPerActivation = 1);
        await SeedCatalogAsync(arrangement);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = RepositoryId,
            Status = GitHubRepositoryStatisticsSyncStatus.Running,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            Stage = "Issues",
            ScanStartedUtc = Now.AddHours(-1),
            ScanThroughUtc = Now,
            NextPage = 4,
            ResumeAnchorUtc = new DateTimeOffset(2026, 5, 20, 10, 0, 0, TimeSpan.Zero),
            CredentialKind = GitHubRepositoryStatisticsCredentialKind.Anonymous,
            LeaseOwner = "test-lease",
            LeaseUntilUtc = Now.AddMinutes(5),
            QueuedAtUtc = Now.AddHours(-1),
            CreatedUtc = Now.AddHours(-1),
            UpdatedUtc = Now.AddMinutes(-10),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await arrangement.Runner.RunAsync(RepositoryId, "test-lease", TestContext.Current.CancellationToken);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.NextPage.Should().Be(4,
            "ohne Reanchor-Kandidat ist die zuletzt committed nächste Seite der sichere Fortsetzungspunkt");
        state.NextPage.Should().NotBe(1, "ein Budget-Timing darf die bisherige Traversierung nicht vollständig wiederholen");
        state.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Queued, "das ausgeschöpfte Budget yieldet kooperativ");
        arrangement.Handler.Requests.Should().Contain(r => r.Contains("page=2", StringComparison.Ordinal));
        arrangement.Handler.Requests.Should().NotContain(r => r.Contains("page=4", StringComparison.Ordinal),
            "nach der einen budgetierten Sondierung wird keine Inhaltsseite mehr gelesen");
    }

    /// <summary>Monotonieverletzung BrichtNichtdestruktivAb.</summary>
    [Fact]
    public async Task Monotonieverletzung_BrichtNichtdestruktivAb()
    {
        using var arrangement = new Arrangement(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/repositories/42")
            {
                return JsonWithDate(MetadataJson(), Now);
            }

            return JsonWithDate("[" + string.Join(",",
                IssueJson(1001, 1, "open", "2026-05-02T10:00:00Z", "2026-05-02T10:00:00Z", null),
                IssueJson(1002, 2, "open", "2026-05-01T10:00:00Z", "2026-05-01T10:00:00Z", null)) + "]", Now);
        });
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Failed);
        state.LastError.Should().Contain("invalid-response");
        var issues = await arrangement.Db.Context.GitHubRepositoryIssues
            .CountAsync(TestContext.Current.CancellationToken);
        issues.Should().Be(0, "die verletzte Seite wird nicht teilweise committed");
    }

    /// <summary>Anforderung UnbekannteRepositoryIdWirdVerworfen.</summary>
    [Fact]
    public async Task Anforderung_UnbekannteRepositoryIdWirdVerworfen()
    {
        using var arrangement = new Arrangement(request => StandardResponder(request, Now));

        var result = await arrangement.RequestService.RequestAsync(999999, force: false, "page", TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(RepositoryStatisticsSyncRequestOutcome.UnknownRepository);
    }

    /// <summary>Anforderung BereitsAktiverLaufWirdNichtDoppeltEingereiht.</summary>
    [Fact]
    public async Task Anforderung_BereitsAktiverLaufWirdNichtDoppeltEingereiht()
    {
        using var arrangement = new Arrangement(request => StandardResponder(request, Now));
        await SeedCatalogAsync(arrangement);

        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);
        var repeated = await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        repeated.Outcome.Should().Be(RepositoryStatisticsSyncRequestOutcome.AlreadyActive);
        var count = await arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates
            .CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(1);
    }

    /// <summary>Scanfenster FehlenderDateHeaderNutztLokalenFallback.</summary>
    [Fact]
    public async Task Scanfenster_OhneDateHeaderFaelltAufLokaleUhrZurueck()
    {
        // Antworten ohne Date-Header: die konservative Obergrenze folgt der lokalen
        // Serveruhr minus ClockSkewSafetySeconds (60 s in der Testanordnung).
        static HttpResponseMessage WithoutDate(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/repositories/42")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(MetadataJson(), Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json"),
            };
        }

        using var arrangement = new Arrangement(WithoutDate);
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded);
        state.WatermarkUtc.Should().Be(Floor(Now - TimeSpan.FromSeconds(60)),
            "ohne GitHub-Date-Header bestimmt die lokale Uhr abzüglich des Schiefe-Sicherheitsabstands die Obergrenze");
    }

    /// <summary>Scanfenster DateHeaderGewinntBeiStarkAbweichenderServeruhr.</summary>
    [Fact]
    public async Task Scanfenster_DateHeaderGewinntBeiStarkAbweichenderServeruhr()
    {
        // Die Serveruhr (Now) weicht zwei Stunden von der GitHub-Zeitdomäne ab:
        // das feste Scanfenster folgt nachweislich dem GitHub-Date-Header.
        var githubTime = Now - TimeSpan.FromHours(2);
        using var arrangement = new Arrangement(request => StandardResponder(request, githubTime));
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded);
        state.WatermarkUtc.Should().Be(Floor(githubTime - TimeSpan.FromSeconds(10)),
            "die GitHub-Zeitdomäne gewinnt gegenüber der abweichenden Serveruhr");
    }

    /// <summary>Terminierung AktivWachsendeApiEndetAnFesterObergrenze.</summary>
    [Fact]
    public async Task Terminierung_AktivWachsendeApiEndetAnFesterObergrenze()
    {
        // Die Fake-API liefert unerschöpflich volle Seiten (Rohzählung stets == PageSize):
        // die Erstellungszeitpunkte wachsen über die feste Scan-Obergrenze hinaus.
        // Der Scan muss dennoch deterministisch an der Fenstergrenze enden.
        var baseTime = Now.AddSeconds(-100); // ScanThrough ist Floor(Now − 10 s); Basis 100 s davor.
        string IssueAt(long index)
        {
            var created = baseTime.AddSeconds(index * 30);
            var stamp = created.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
            return IssueJson(2000 + index, index + 1, "open", stamp, stamp, null);
        }

        HttpResponseMessage GrowingResponder(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = request.RequestUri.Query;
            if (path == "/repositories/42")
            {
                return JsonWithDate(MetadataJson(), Now);
            }

            if (query.Contains("per_page=1", StringComparison.Ordinal))
            {
                return JsonWithDate("[]", Now);
            }

            var pageParam = query.TrimStart('?').Split('&')
                .Select(part => part.Split('=', 2))
                .Where(kv => kv.Length == 2 && kv[0] == "page")
                .Select(kv => kv[1])
                .FirstOrDefault();
            var page = int.Parse(pageParam ?? "1", System.Globalization.CultureInfo.InvariantCulture);
            var firstIndex = (long)(page - 1) * 2;
            // Volle Seiten ohne Ende: die API "wächst" aktiv weiter.
            return JsonWithDate("[" + IssueAt(firstIndex) + "," + IssueAt(firstIndex + 1) + "]", Now);
        }

        using var arrangement = new Arrangement(GrowingResponder);
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded,
            "trotz unerschöpflich voller Seiten endet der Scan an der festen Obergrenze");
        // ScanThrough = 11:59:50; Basis 11:58:10 + 30 s je Rohdatensatz:
        // Index 0–3 (bis 11:59:40) im Fenster, Index 4 (12:00:10) erster Datensatz oberhalb.
        state.ProcessedIssueCount.Should().Be(4, "nur die Datensätze innerhalb des festen Fensters werden persistiert");
        var issues = await arrangement.Db.Context.GitHubRepositoryIssues.CountAsync(TestContext.Current.CancellationToken);
        issues.Should().Be(4);
        var listPages = arrangement.Handler.Requests
            .Count(r => r.Contains("/issues?", StringComparison.Ordinal) && !r.Contains("per_page=1", StringComparison.Ordinal));
        listPages.Should().BeLessThanOrEqualTo(4, "die Traversierung endet sofort an der Fenstergrenze statt weiter zu paginieren");
    }

    /// <summary>Rohzaehlung VolleSeiteMitNurPullRequestsFuehrtZuFolgeseite.</summary>
    [Fact]
    public async Task Rohzaehlung_VollePrSeiteFuehrtZuFolgeseite()
    {
        // Die erste Seite enthält roh exakt PageSize Elemente, aber ausschließlich Pull Requests.
        // Die Terminierungsregel zählt roh vor dem PR-Filter: die Folgeseite wird gelesen.
        HttpResponseMessage Responder(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = request.RequestUri.Query;
            if (path == "/repositories/42")
            {
                return JsonWithDate(MetadataJson(), Now);
            }

            if (query.Contains("per_page=1", StringComparison.Ordinal))
            {
                return JsonWithDate("[]", Now);
            }

            var pageParam = query.TrimStart('?').Split('&')
                .Select(part => part.Split('=', 2))
                .Where(kv => kv.Length == 2 && kv[0] == "page")
                .Select(kv => kv[1])
                .FirstOrDefault();
            if (pageParam == "1")
            {
                return JsonWithDate("[" + string.Join(",",
                    IssueJson(1001, 1, "open", "2026-05-01T10:00:00Z", "2026-05-01T10:00:00Z", null, pullRequest: true),
                    IssueJson(1002, 2, "open", "2026-05-02T10:00:00Z", "2026-05-02T10:00:00Z", null, pullRequest: true)) + "]", Now);
            }

            return JsonWithDate("[" + IssueJson(1003, 3, "open", "2026-05-03T10:00:00Z", "2026-05-03T10:00:00Z", null) + "]", Now);
        }

        using var arrangement = new Arrangement(Responder);
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded);
        state.SkippedPullRequestCount.Should().Be(2);
        state.ProcessedIssueCount.Should().Be(1, "das echte Issue der Folgeseite wird erreicht");
        arrangement.Handler.Requests.Should().Contain(r => r.Contains("page=2", StringComparison.Ordinal),
            "die roh volle PR-Seite ist kein Traversierungsende");
        var issues = await arrangement.Db.Context.GitHubRepositoryIssues.ToListAsync(TestContext.Current.CancellationToken);
        issues.Should().ContainSingle(i => i.Number == 3);
    }

    /// <summary>Seedet lokale Issue-Stammdaten, die im folgenden leeren Scan nicht wieder
    /// gesehen werden und damit Löschkandidaten der direkten Einzelverifikation sind.</summary>
    private static async Task SeedStaleIssuesAsync(Arrangement arrangement, params long[] numbers)
    {
        foreach (var number in numbers)
        {
            await arrangement.Store.UpsertIssueAsync(
                new GitHubRepositoryIssue
                {
                    RepositoryId = RepositoryId,
                    Number = number,
                    IssueId = 5000 + number,
                    State = "open",
                    CreatedUtc = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero),
                    UpdatedUtc = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero),
                },
                arrangement.Time.GetUtcNow(),
                TestContext.Current.CancellationToken);
        }

        await arrangement.Store.SaveChangesAsync(TestContext.Current.CancellationToken);
        // Der Scan startet erst nach dem Seed-Zeitpunkt, damit die Zeilen als nicht
        // wieder gesehene Löschkandidaten gelten.
        arrangement.Time.Advance(TimeSpan.FromMinutes(1));
    }

    private static HttpResponseMessage EmptyScanWithVerification(
        HttpRequestMessage request,
        Func<long, HttpResponseMessage?> verificationResponder)
    {
        var path = request.RequestUri!.AbsolutePath;
        var query = request.RequestUri.Query;
        if (path == "/repositories/42")
        {
            return JsonWithDate(MetadataJson(), Now);
        }

        if (path == "/repositories/42/issues")
        {
            return JsonWithDate("[]", Now);
        }

        if (path.StartsWith("/repos/octo/demo/issues/", StringComparison.Ordinal)
            && long.TryParse(path[(path.LastIndexOf('/') + 1)..], out var number))
        {
            return verificationResponder(number)
                ?? new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
        }

        if (path == "/repos/octo/demo")
        {
            // Numerische Identitätsbestätigung des Namenspfads vor einer Löschung:
            // im Regelfall gehört der Name weiterhin demselben numerischen Repository.
            return JsonWithDate(MetadataJson(), Now);
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
    }

    private static string VerificationIssueJson(long number, bool pullRequest = false)
        => IssueJson(5000 + number, number, "open", "2026-05-01T10:00:00Z", "2026-05-02T10:00:00Z", null, pullRequest);

    /// <summary>Loeschpruefung Verifikationsmatrix200404410UndPullRequest.</summary>
    [Fact]
    public async Task Loeschpruefung_Verifikationsmatrix200404410UndPullRequest()
    {
        // Kandidatenmatrix: 1 = 200 echtes Issue (bleibt), 2 = 404 (gelöscht),
        // 3 = 410 (gelöscht), 4 = 200 Pull-Request-Antwort (bleibt vorsorglich),
        // 5 = 200 echtes Issue (bleibt).
        HttpResponseMessage Responder(HttpRequestMessage request)
            => EmptyScanWithVerification(request, number => number switch
            {
                1 => JsonWithDate(VerificationIssueJson(1), Now),
                2 => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"message\":\"Not Found\"}") },
                3 => new HttpResponseMessage(HttpStatusCode.Gone) { Content = new StringContent("{\"message\":\"Gone\"}") },
                4 => JsonWithDate(VerificationIssueJson(4, pullRequest: true), Now),
                5 => JsonWithDate(VerificationIssueJson(5), Now),
                _ => null,
            });

        using var arrangement = new Arrangement(Responder);
        await SeedCatalogAsync(arrangement);
        await SeedStaleIssuesAsync(arrangement, 1, 2, 3, 4, 5);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded);
        state.DeletionCandidateCount.Should().Be(5);
        state.DeletionVerifiedCount.Should().Be(5);

        var remaining = await arrangement.Db.Context.GitHubRepositoryIssues
            .OrderBy(i => i.Number)
            .Select(i => i.Number)
            .ToListAsync(TestContext.Current.CancellationToken);
        remaining.Should().Equal([1L, 4L, 5L],
            "nur direkt per 404/410 verifizierte Zeilen werden entfernt; 200-Antworten und die PR-Antwort bleiben erhalten");
    }

    /// <summary>Loeschpruefung 403VerifikationLoeschtNichtsUndIstTerminal.</summary>
    [Fact]
    public async Task Loeschpruefung_403VerifikationLoeschtNichtsUndIstTerminal()
    {
        HttpResponseMessage Responder(HttpRequestMessage request)
            => EmptyScanWithVerification(request, _ => new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent("{\"message\":\"Forbidden\"}", Encoding.UTF8, "application/json"),
            });

        using var arrangement = new Arrangement(Responder);
        await SeedCatalogAsync(arrangement);
        await SeedStaleIssuesAsync(arrangement, 1);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Failed,
            "ein 403 der Einzelverifikation ist ein kontrollierter terminaler Fehler");
        var count = await arrangement.Db.Context.GitHubRepositoryIssues.CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(1, "ohne positive 404/410-Einzelverifikation wird niemals gelöscht");
    }

    /// <summary>Loeschpruefung 429VerifikationWartetOhneLoeschung.</summary>
    [Fact]
    public async Task Loeschpruefung_429VerifikationWartetOhneLoeschung()
    {
        HttpResponseMessage Responder(HttpRequestMessage request)
            => EmptyScanWithVerification(request, _ =>
            {
                var response = new HttpResponseMessage((HttpStatusCode)429)
                {
                    Content = new StringContent("{\"message\":\"rate limited\"}", Encoding.UTF8, "application/json"),
                };
                response.Headers.Add("Retry-After", "120");
                return response;
            });

        using var arrangement = new Arrangement(Responder);
        await SeedCatalogAsync(arrangement);
        await SeedStaleIssuesAsync(arrangement, 1);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.WaitingForRetry,
            "das Rate-Limit der Einzelverifikation führt in den kontrollierten Wiederanlauf");
        state.NextRetryUtc.Should().NotBeNull();
        var count = await arrangement.Db.Context.GitHubRepositoryIssues.CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(1, "auch bei Rate-Limit bleibt die ungeprüfte Zeile erhalten");
    }

    /// <summary>Loeschpruefung FehlgeschlageneMetadatenpruefungLoeschtNichts.</summary>
    [Fact]
    public async Task Loeschpruefung_MetadatenpruefungFehlgeschlagenLoeschtNichts()
    {
        // Vor der ersten Einzelverifikation werden die Metadaten erneut gelesen.
        // Scanstart (erste Metadatenanfrage) gelingt, die Prüfung vor der Löschphase scheitert.
        var metadataCalls = 0;
        HttpResponseMessage Responder(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/repositories/42")
            {
                metadataCalls++;
                if (metadataCalls >= 2)
                {
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    {
                        Content = new StringContent("{\"message\":\"boom\"}", Encoding.UTF8, "application/json"),
                    };
                }

                return JsonWithDate(MetadataJson(), Now);
            }

            return EmptyScanWithVerification(request, _ => null);
        }

        using var arrangement = new Arrangement(Responder);
        await SeedCatalogAsync(arrangement);
        await SeedStaleIssuesAsync(arrangement, 1);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.WaitingForRetry,
            "der Serverfehler der Metadatenprüfung führt in den Backoff statt in eine Löschung");
        var count = await arrangement.Db.Context.GitHubRepositoryIssues.CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(1, "ohne erfolgreiche Metadatenprüfung beginnt keine einzige Löschverifikation");
        arrangement.Handler.Requests.Should().NotContain(r => r.Contains("/repos/octo/demo/issues/", StringComparison.Ordinal),
            "keine Einzelverifikation ohne erfolgreiche Metadatenprüfung");
    }

    /// <summary>Backoff ServerfehlerExponentiellDeterministischMitWiederanlauf.</summary>
    [Fact]
    public async Task Backoff_ServerfehlerExponentiellDeterministischMitWiederanlauf()
    {
        using var arrangement = new Arrangement(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("{\"message\":\"boom\"}", Encoding.UTF8, "application/json"),
        });
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.WaitingForRetry);
        state.NoProgressFailureCount.Should().Be(1);
        state.NextRetryUtc.Should().Be(Now + TimeSpan.FromSeconds(60),
            "erster Serverfehler: RetryBaseSeconds × 2^0 = 60 s deterministisches Backoff");

        // Vor NextRetryUtc ist der Kandidat für den Worker nicht fällig.
        var earlyCandidate = await arrangement.Store.FindNextDueCandidateAsync(TestContext.Current.CancellationToken);
        earlyCandidate.Should().BeNull("vor dem Wiederanlaufzeitpunkt ist kein Kandidat fällig");

        // Nach NextRetryUtc wird derselbe persistente Lauf ohne Benutzeraktion wieder aufgenommen.
        arrangement.Time.Advance(TimeSpan.FromSeconds(61));
        var dueCandidate = await arrangement.Store.FindNextDueCandidateAsync(TestContext.Current.CancellationToken);
        dueCandidate.Should().NotBeNull("nach NextRetryUtc ist der wartende Lauf wieder fällig");
        dueCandidate!.RepositoryId.Should().Be(RepositoryId);

        await RunOnceAsync(arrangement);

        var retried = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        retried!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.WaitingForRetry);
        retried.NoProgressFailureCount.Should().Be(2);
        retried.NextRetryUtc.Should().Be(Now + TimeSpan.FromSeconds(61) + TimeSpan.FromSeconds(120),
            "zweiter Serverfehler: RetryBaseSeconds × 2^1 = 120 s exponentielles Backoff");
    }

    /// <summary>Catchup LangdauernderScanReihtInkrementellenCatchupEin.</summary>
    [Fact]
    public async Task Catchup_LangdauernderScanReihtInkrementellenCatchupEin()
    {
        // Jede API-Anfrage Advance die Serverzeit um eine Minute: der Scan dauert in
        // Serverzeit deutlich länger als die Überlappung (1 Minute in dieser Anordnung)
        // und beobachtet Aktivität — die Catch-up-Kette muss einen Incremental-Lauf einreihen.
        Arrangement? arrangement = null;
        HttpResponseMessage Responder(HttpRequestMessage request)
        {
            arrangement!.Time.Advance(TimeSpan.FromMinutes(1));
            return StandardResponder(request, arrangement.Time.GetUtcNow());
        }

        arrangement = new Arrangement(Responder, options =>
        {
            options.ScanOverlapMinutes = 1;
            options.CatchUpMinIntervalMinutes = 1;
        });
        try
        {
            await SeedCatalogAsync(arrangement);
            await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

            await RunOnceAsync(arrangement);

            var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
            state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Queued,
                "der Catch-up wird sofort als neuer persistenter Queue-Eintrag angestoßen");
            state.ScanKind.Should().Be(GitHubRepositoryStatisticsScanKind.Incremental,
                "der Catch-up ist mit verwertbarer Watermark ein Incremental-Scan");
            state.LastSuccessUtc.Should().NotBeNull("der erfolgreiche Abschluss des vorherigen Laufs bleibt erhalten");
        }
        finally
        {
            arrangement.Dispose();
        }
    }

    /// <summary>Catchup MindestabstandVerhindertUnmittelbareEndloskette.</summary>
    [Fact]
    public async Task Catchup_MindestabstandVerhindertUnmittelbareEndloskette()
    {
        // Erster Scan ohne Zeitvorschub: ein aktueller LastSuccess liegt vor. Der zweite
        // erzwungene Scan dauert zwar länger als die Überlappung und beobachtet Aktivität,
        // aber seit dem vorherigen Abschluss ist der Catch-up-Mindestabstand noch nicht
        // verstrichen — die automatische Kette endet bis zum regulären Frischerhythmus.
        var advanceTime = false;
        Arrangement? arrangement = null;
        HttpResponseMessage Responder(HttpRequestMessage request)
        {
            if (advanceTime)
            {
                arrangement!.Time.Advance(TimeSpan.FromMinutes(1));
            }

            return StandardResponder(request, arrangement!.Time.GetUtcNow());
        }

        arrangement = new Arrangement(Responder, options =>
        {
            options.ScanOverlapMinutes = 1;
            options.CatchUpMinIntervalMinutes = 15;
        });
        try
        {
            await SeedCatalogAsync(arrangement);
            await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);
            await RunOnceAsync(arrangement);
            var first = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
            first!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded);

            advanceTime = true;
            await arrangement.RequestService.RequestAsync(RepositoryId, force: true, "manual", TestContext.Current.CancellationToken);
            await RunOnceAsync(arrangement);

            var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
            state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded,
                "das Catch-up-Schutzventil reiht trotz langsamem Scan keinen sofortigen Folgelauf ein");
            var scanDuration = state.LastSuccessUtc!.Value - state.ScanStartedUtc!.Value;
            scanDuration.Should().BeGreaterThan(TimeSpan.FromMinutes(1),
                "die Testanordnung erzeugt nachweislich einen langen Scan oberhalb der Überlappung");
            state.ProcessedIssueCount.Should().BeGreaterThan(0,
                "die Aktivitätsbedingung allein würde ohne den Mindestabstand einen Catch-up auslösen");
        }
        finally
        {
            arrangement.Dispose();
        }
    }

    /// <summary>Fortschrittszaehler NeuerScanSetztZaehlerZurueck.</summary>
    [Fact]
    public async Task Fortschrittszaehler_NeuerScanSetztZaehlerZurueck()
    {
        using var arrangement = new Arrangement(request => StandardResponder(request, Now));
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);
        await RunOnceAsync(arrangement);

        var first = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        first!.ProcessedPages.Should().Be(2);
        first.ProcessedIssueCount.Should().Be(2);

        // Erzwungener neuer Scan: Fortschrittszähler und Scanfenster werden atomar zurückgesetzt.
        await arrangement.RequestService.RequestAsync(RepositoryId, force: true, "manual", TestContext.Current.CancellationToken);
        arrangement.Handler.Requests.Clear();
        await RunOnceAsync(arrangement);

        var second = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        second!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded);
        second.ProcessedPages.Should().Be(2,
            "die Zähler beschreiben nur den aktuellen Scan und sind nicht kumulativ");
        second.ProcessedIssueCount.Should().Be(2);
        second.SkippedPullRequestCount.Should().Be(1);
    }

    /// <summary>PersistenteQueue FindetKandidatenOhneWakeupHinweis.</summary>
    [Fact]
    public async Task PersistenteQueue_FindetKandidatenOhneWakeupHinweis()
    {
        // Authoritative ist die SQLite-Tabelle: ein direkt persistierter Queue-Eintrag
        // ganz ohne Channel-Wake-up muss der Worker-Polling-Pfad dennoch finden.
        using var arrangement = new Arrangement(request => StandardResponder(request, Now));
        await SeedCatalogAsync(arrangement);

        var inserted = await arrangement.Store.TryInsertQueuedStateAsync(
            RepositoryId, GitHubRepositoryStatisticsScanKind.Full, TestContext.Current.CancellationToken);
        inserted.Should().BeTrue();

        var candidate = await arrangement.Store.FindNextDueCandidateAsync(TestContext.Current.CancellationToken);
        candidate.Should().NotBeNull("der persistente Eintrag ist ohne jeden Wake-up-Hinweis fällig");
        candidate!.RepositoryId.Should().Be(RepositoryId);

        // Die atomare Lease und der anschließende Lauf funktionieren auf diesem Weg vollständig.
        await RunOnceAsync(arrangement);
        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded);
    }

    /// <summary>N2-neu: Ein alt gewordener Runner, dessen Lease inzwischen einem anderen
    /// Worker gehört, beendet seine Aktivierung bei der ersten owner-geprüften Lease-Erneuerung
    /// kontrolliert — ohne Fortschrittszähler, Stage-Marken oder Fehlerzustände des fremden
    /// Laufs zu überschreiben und ohne einen eigenen Fehler-/Retry-Zustand zu erzeugen.</summary>
    [Fact]
    public async Task FremdeLease_AktivierungEndetStillOhneFremdeZustaendezuUeberschreiben()
    {
        using var arrangement = new Arrangement(request => StandardResponder(request, Now));
        await SeedCatalogAsync(arrangement);
        arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates.Add(new GitHubRepositoryStatisticsSyncState
        {
            RepositoryId = RepositoryId,
            Status = GitHubRepositoryStatisticsSyncStatus.Running,
            ScanKind = GitHubRepositoryStatisticsScanKind.Full,
            LeaseOwner = "neuer-worker",
            LeaseUntilUtc = Now.AddMinutes(5),
            QueuedAtUtc = Now.AddMinutes(-10),
            CreatedUtc = Now.AddMinutes(-10),
            UpdatedUtc = Now.AddMinutes(-1),
        });
        await arrangement.Db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await arrangement.Runner.RunAsync(RepositoryId, "alter-worker", TestContext.Current.CancellationToken);

        arrangement.Db.Context.ChangeTracker.Clear();
        var state = await arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates
            .AsNoTracking()
            .SingleAsync(s => s.RepositoryId == RepositoryId, TestContext.Current.CancellationToken);
        state.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Running,
            "der fremde Laufzustand bleibt unverändert erhalten");
        state.LeaseOwner.Should().Be("neuer-worker");
        state.LeaseUntilUtc.Should().Be(Now.AddMinutes(5),
            "die fremde Lease wird nicht vom verwaisten Runner verlängert");
        state.LastError.Should().BeNull("der stille Abbruch erzeugt keinen Fehlerzustand");
        state.NextRetryUtc.Should().BeNull();
        state.ScanStartedUtc.Should().BeNull("keine Fortschrittsmarke des fremden Laufs wurde überschrieben");
        state.ProcessedPages.Should().Be(0);

        var issueCount = await arrangement.Db.Context.GitHubRepositoryIssues
            .CountAsync(TestContext.Current.CancellationToken);
        issueCount.Should().Be(0, "der verwaiste Runner persistiert keine Scaninhalte mehr");
    }

    /// <summary>Die eigene Lease wird bei einem regulären Lauf durch die owner-geprüfte
    /// Erneuerung fortlaufend verlängert — der Abschluss gelingt unverändert.</summary>
    [Fact]
    public async Task EigeneLease_OwnerGepruefteErneuerungVerlaengertLeaseWaehrendDesLaufs()
    {
        using var arrangement = new Arrangement(request => StandardResponder(request, Now));
        await SeedCatalogAsync(arrangement);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);
        await RunOnceAsync(arrangement);

        arrangement.Db.Context.ChangeTracker.Clear();
        var state = await arrangement.Db.Context.GitHubRepositoryStatisticsSyncStates
            .AsNoTracking()
            .SingleAsync(s => s.RepositoryId == RepositoryId, TestContext.Current.CancellationToken);
        state.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded,
            "der reguläre Erfolgspfad ist von der Owner-Prüfung unverändert");
    }

    /// <summary>N1-Regression: Nach einer Umbenennung verwendet die Einzelverifikation den
    /// frisch kanonischen Namen aus der numerischen Metadatenprüfung; die numerische
    /// Identitätsbestätigung über denselben Namen erlaubt die Löschung.</summary>
    [Fact]
    public async Task Loeschpruefung_UmbenennungVerwendetFrischenKanonischenNamen()
    {
        const string renamedJson = "{\"id\":42,\"name\":\"demo-neu\",\"full_name\":\"octo/demo-neu\",\"html_url\":\"https://github.com/octo/demo-neu\",\"created_at\":\"2024-01-01T00:00:00Z\"}";
        HttpResponseMessage Responder(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/repositories/42")
            {
                // Die numerische Route kennt bereits den neuen kanonischen Namen.
                return JsonWithDate(renamedJson, Now);
            }

            if (path == "/repositories/42/issues")
            {
                return JsonWithDate("[]", Now);
            }

            if (path == "/repos/octo/demo-neu")
            {
                return JsonWithDate(renamedJson, Now);
            }

            if (path.StartsWith("/repos/octo/demo-neu/issues/", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
        }

        using var arrangement = new Arrangement(Responder);
        await SeedCatalogAsync(arrangement);
        await SeedStaleIssuesAsync(arrangement, 2);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        arrangement.Handler.Requests.Should().Contain(r => r.Contains("/repos/octo/demo-neu/issues/2", StringComparison.Ordinal),
            "die Einzelverifikation folgt dem frisch kanonischen Namen der numerischen Metadatenprüfung");
        arrangement.Handler.Requests.Should().NotContain(r => r.Contains("/repos/octo/demo/issues/", StringComparison.Ordinal),
            "der beim Scanstart veraltete Name wird nicht mehr verwendet");
        var count = await arrangement.Db.Context.GitHubRepositoryIssues.CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(0,
            "die 404-Verifikation unter dem bestätigten kanonischen Namen desselben numerischen Repositorys ist ein eindeutiger Löschbeweis");
    }

    /// <summary>N1-Regression: Wurde der Name während des Scans von einem fremden Repository
    /// übernommen (die numerische Identitätsbestätigung liefert eine abweichende Id), ist der
    /// 404 der Einzelprüfung kein Löschbeweis — die Zeile bleibt konservativ erhalten.</summary>
    [Fact]
    public async Task Loeschpruefung_NamenswiedervergabeDurchFremdesRepositoryLoeschtNicht()
    {
        const string foreignJson = "{\"id\":999,\"name\":\"demo\",\"full_name\":\"octo/demo\",\"html_url\":\"https://github.com/octo/demo\",\"created_at\":\"2024-01-01T00:00:00Z\"}";
        HttpResponseMessage Responder(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/repositories/42")
            {
                return JsonWithDate(MetadataJson(), Now);
            }

            if (path == "/repositories/42/issues")
            {
                return JsonWithDate("[]", Now);
            }

            if (path == "/repos/octo/demo")
            {
                // Namenswiedervergabe: der Namenspfad gehört jetzt einem fremden numerischen Repository.
                return JsonWithDate(foreignJson, Now);
            }

            if (path.StartsWith("/repos/octo/demo/issues/", StringComparison.Ordinal))
            {
                // Im fremden namensgleichen Repository existiert die Issue-Nummer nicht.
                return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
        }

        using var arrangement = new Arrangement(Responder);
        await SeedCatalogAsync(arrangement);
        await SeedStaleIssuesAsync(arrangement, 2);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded,
            "die Identitätszweifel-Löschsperre ist kein Scanfehler");
        var count = await arrangement.Db.Context.GitHubRepositoryIssues.CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(1,
            "bei Namenswiedervergabe ist der 404 im fremden Repository kein Löschbeweis für das numerische Repository");
    }

    /// <summary>N1-Regression: Existiert der Namenspfad bei der Identitätsbestätigung nicht
    /// mehr (Umbenennung während der Prüfung), wird ebenfalls nicht gelöscht.</summary>
    [Fact]
    public async Task Loeschpruefung_VerschwundenerNamenspfadLoeschtNicht()
    {
        HttpResponseMessage Responder(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/repositories/42")
            {
                return JsonWithDate(MetadataJson(), Now);
            }

            if (path == "/repositories/42/issues")
            {
                return JsonWithDate("[]", Now);
            }

            if (path.StartsWith("/repos/octo/demo/issues/", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
            }

            // /repos/octo/demo selbst liefert 404: der Name wurde zwischenzeitlich aufgegeben.
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
        }

        using var arrangement = new Arrangement(Responder);
        await SeedCatalogAsync(arrangement);
        await SeedStaleIssuesAsync(arrangement, 2);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var count = await arrangement.Db.Context.GitHubRepositoryIssues.CountAsync(TestContext.Current.CancellationToken);
        count.Should().Be(1,
            "ohne numerische Bestätigung des Namenspfads bleibt die Zeile konservativ erhalten");
    }

    /// <summary>N1-Regression (200-Zweig): Antwortet die Einzelverifikation aus einem fremden,
    /// namenswiedervergebenden Repository mit 200 und einer kollidierenden Issue-Nummer,
    /// dürfen die fremden Stammdaten die lokale Zeile des numerischen Repositorys nicht
    /// überschreiben — obwohl die namensbasierte <c>repository_url</c> der Antwort exakt zum
    /// angefragten Namenspfad passt (der fremde Besitzer führt ja denselben Namen). Erst die
    /// numerische Bestätigung entlarvt die Fremdidentität.</summary>
    [Fact]
    public async Task Loeschpruefung_200AusFremdemRepositoryMitKollidierenderNummerUeberschreibtNicht()
    {
        const string foreignRepoJson = "{\"id\":999,\"name\":\"demo\",\"full_name\":\"octo/demo\",\"html_url\":\"https://github.com/octo/demo\",\"created_at\":\"2024-01-01T00:00:00Z\"}";
        HttpResponseMessage Responder(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/repositories/42")
            {
                return JsonWithDate(MetadataJson(), Now);
            }

            if (path == "/repositories/42/issues")
            {
                return JsonWithDate("[]", Now);
            }

            if (path.StartsWith("/repos/octo/demo/issues/", StringComparison.Ordinal))
            {
                // Das fremde namensgleiche Repository besitzt zufällig eine Issue mit derselben
                // Nummer — mit völlig anderen Stammdaten. Selbst die repository_url passt zum
                // Namenspfad, weil der Name ja jetzt dem fremden Repository gehört.
                return JsonWithDate(
                    IssueJson(777001, 2, "closed", "2025-01-01T00:00:00Z", "2025-02-01T00:00:00Z", "2025-02-02T00:00:00Z",
                        repositoryUrl: "https://api.github.com/repos/octo/demo"),
                    Now);
            }

            if (path == "/repos/octo/demo")
            {
                // Namenswiedervergabe: numerische Bestätigung entlarvt die Fremdidentität.
                return JsonWithDate(foreignRepoJson, Now);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
        }

        using var arrangement = new Arrangement(Responder);
        await SeedCatalogAsync(arrangement);
        await SeedStaleIssuesAsync(arrangement, 2);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        var state = await arrangement.Store.FindSyncStateAsync(RepositoryId, TestContext.Current.CancellationToken);
        state!.Status.Should().Be(GitHubRepositoryStatisticsSyncStatus.Succeeded,
            "der Identitätszweifel ist kein Scanfehler");
        arrangement.Db.Context.ChangeTracker.Clear();
        var row = await arrangement.Db.Context.GitHubRepositoryIssues
            .AsNoTracking()
            .SingleOrDefaultAsync(i => i.Number == 2, TestContext.Current.CancellationToken);
        row.Should().NotBeNull("die Zeile darf nicht gelöscht werden");
        row!.State.Should().Be("open", "der fremde closed-Zustand darf nicht übernommen werden");
        row.CreatedUtc.Should().Be(new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero),
            "der fremde Erstellungszeitpunkt darf die lokale Zeile nicht überschreiben");
        row.ClosedUtc.Should().BeNull("der fremde Schließzeitpunkt darf nicht übernommen werden");
        row.IssueId.Should().Be(5002, "die fremde globale Issue-Id darf nicht übernommen werden");
    }

    /// <summary>N1-Regression (200-Zweig, positiv): Passt die numerische Identitätsbestätigung
    /// und die <c>repository_url</c> der Antwort, werden die verifizierten Stammdaten wie
    /// bisher in die lokale Zeile übernommen.</summary>
    [Fact]
    public async Task Loeschpruefung_200MitBestaetigterIdentitaetUebernimmtStammdaten()
    {
        HttpResponseMessage Responder(HttpRequestMessage request)
            => EmptyScanWithVerification(request, number => number == 2
                ? JsonWithDate(
                    IssueJson(5002, 2, "closed", "2026-05-01T10:00:00Z", "2026-05-20T10:00:00Z", "2026-05-20T10:00:00Z",
                        repositoryUrl: "https://api.github.com/repos/octo/demo"),
                    Now)
                : null);

        using var arrangement = new Arrangement(Responder);
        await SeedCatalogAsync(arrangement);
        await SeedStaleIssuesAsync(arrangement, 2);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        arrangement.Db.Context.ChangeTracker.Clear();
        var row = await arrangement.Db.Context.GitHubRepositoryIssues
            .AsNoTracking()
            .SingleOrDefaultAsync(i => i.Number == 2, TestContext.Current.CancellationToken);
        row.Should().NotBeNull();
        row!.State.Should().Be("closed", "die bestätigte 200-Antwort aktualisiert den Zustand");
        row.ClosedUtc.Should().Be(new DateTimeOffset(2026, 5, 20, 10, 0, 0, TimeSpan.Zero),
            "die bestätigte 200-Antwort aktualisiert den Schließzeitpunkt");
    }

    /// <summary>N1-Regression (200-Zweig): Weicht die <c>repository_url</c> der Antwort vom
    /// angefragten Namenspfad ab (Umleitung nach erneuter Umbenennung), gilt die Antwort als
    /// identitätszweifelhaft und wird selbst dann nicht übernommen, wenn die numerische
    /// Bestätigung des Namenspfads gelingen würde — im Zweifel bleibt die Zeile unverändert.</summary>
    [Fact]
    public async Task Loeschpruefung_200MitAbweichenderRepositoryUrlUeberschreibtNicht()
    {
        HttpResponseMessage Responder(HttpRequestMessage request)
            => EmptyScanWithVerification(request, number => number == 2
                ? JsonWithDate(
                    IssueJson(5002, 2, "closed", "2026-05-01T10:00:00Z", "2026-05-20T10:00:00Z", "2026-05-20T10:00:00Z",
                        repositoryUrl: "https://api.github.com/repos/octo/demo-zwischenzeitlich-umbenannt"),
                    Now)
                : null);

        using var arrangement = new Arrangement(Responder);
        await SeedCatalogAsync(arrangement);
        await SeedStaleIssuesAsync(arrangement, 2);
        await arrangement.RequestService.RequestAsync(RepositoryId, force: false, "page", TestContext.Current.CancellationToken);

        await RunOnceAsync(arrangement);

        arrangement.Db.Context.ChangeTracker.Clear();
        var row = await arrangement.Db.Context.GitHubRepositoryIssues
            .AsNoTracking()
            .SingleOrDefaultAsync(i => i.Number == 2, TestContext.Current.CancellationToken);
        row.Should().NotBeNull();
        row!.State.Should().Be("open", "die identitätszweifelhafte Antwort wird nicht übernommen");
        row.ClosedUtc.Should().BeNull();
    }

    private static DateTimeOffset Floor(DateTimeOffset value)
        => new(value.Year, value.Month, value.Day, value.Hour, value.Minute, value.Second, TimeSpan.Zero);
}
