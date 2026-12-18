using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Statistics;

namespace Softwareschmiede.StatusServer.Tests.TestSupport;

/// <summary>Gemeinsame hermetische Infrastruktur für Credential-, Resolver- und
/// Sync-Tests mit echten geseedeten GitHub-App-Anbindungen und Installationen.</summary>
internal sealed class StatisticsCredentialTestHarness : IDisposable
{
    private static readonly Uri GitHubApiBaseAddress = new("https://api.github.test/");
    private readonly string _tempDirectory;

    /// <summary>Fester Testzeitpunkt aller TimeProvider.</summary>
    public static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Erstellt die Infrastruktur.</summary>
    /// <param name="apiResponder">Antwortfunktion des Statistik-API-Clients.</param>
    /// <param name="authResponder">Antwortfunktion des GitHub-App-Token-Endpunkts.</param>
    /// <param name="pat">Das konfigurierte PAT, sofern vorhanden.</param>
    /// <param name="configureOptions">Optionaler Konfigurator der Statistikoptionen.</param>
    public StatisticsCredentialTestHarness(
        Func<HttpRequestMessage, HttpResponseMessage> apiResponder,
        Func<HttpRequestMessage, HttpResponseMessage>? authResponder = null,
        string? pat = null,
        Action<RepositoryStatisticsOptions>? configureOptions = null)
    {
        ArgumentNullException.ThrowIfNull(apiResponder);

        Db = new StatusServerTestDb();
        Time = new MutableTimeProvider(Now);
        Store = new RepositoryStatisticsStore(Db.Context, Time);
        ApiHandler = new RecordingHttpMessageHandler(apiResponder);
        AuthHandler = new RecordingHttpMessageHandler(authResponder ?? (_ => Json("{}", HttpStatusCode.NotFound)));

        _tempDirectory = Path.Combine(Path.GetTempPath(), "sws-credential-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        var storage = new ProtectedSecretStorage(_tempDirectory, "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");
        Connections = new GitHubAppConnectionService(Db.Context, storage, Time);
        var authClient = new HttpClient(AuthHandler) { BaseAddress = GitHubApiBaseAddress };
        var appAuth = new GitHubAppAuthService(authClient, Connections, Time);
        TokenCache = new GitHubInstallationTokenCache(Time);
        ApiClient = new GitHubRepositoryStatisticsApiClient(new SingleHttpClientFactory(ApiHandler, GitHubApiBaseAddress), Time);
        InstallationStore = new GitHubAppInstallationStore(Db.Context, Time);
        var gitHubOptions = Microsoft.Extensions.Options.Options.Create(new GitHubOptions { Token = pat });
        AccessService = new GitHubStatisticsAccessService(
            InstallationStore,
            appAuth,
            TokenCache,
            ApiClient,
            gitHubOptions,
            Time);
        IdentityCache = new GitHubRepositoryIdentityResolutionCache(Time);
        Resolver = new GitHubRepositoryIdentityResolver(
            InstallationStore,
            AccessService,
            ApiClient,
            IdentityCache,
            Store,
            gitHubOptions);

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
        var queue = new RepositoryStatisticsSyncQueue();
        RequestService = new RepositoryStatisticsSyncRequestService(Store, queue, options, Time);
        Runner = new RepositoryStatisticsSyncRunner(
            Store,
            AccessService,
            ApiClient,
            RequestService,
            options,
            Time,
            NullLogger<RepositoryStatisticsSyncRunner>.Instance);
    }

    /// <summary>Die In-Memory-Datenbank.</summary>
    public StatusServerTestDb Db { get; }

    /// <summary>Die veränderliche Zeitquelle.</summary>
    public MutableTimeProvider Time { get; }

    /// <summary>Der Statistikspeicher.</summary>
    public RepositoryStatisticsStore Store { get; }

    /// <summary>Aufzeichnung der Statistik-API-Anfragen.</summary>
    public RecordingHttpMessageHandler ApiHandler { get; }

    /// <summary>Aufzeichnung der GitHub-App-Token-Anfragen.</summary>
    public RecordingHttpMessageHandler AuthHandler { get; }

    /// <summary>Der Anbindungsverwaltungsdienst.</summary>
    public GitHubAppConnectionService Connections { get; }

    /// <summary>Der Installationstoken-Cache.</summary>
    public GitHubInstallationTokenCache TokenCache { get; }

    /// <summary>Der Statistik-API-Client.</summary>
    public GitHubRepositoryStatisticsApiClient ApiClient { get; }

    /// <summary>Der Installationsspeicher.</summary>
    public GitHubAppInstallationStore InstallationStore { get; }

    /// <summary>Der Credential-Zugriffsdienst.</summary>
    public GitHubStatisticsAccessService AccessService { get; }

    /// <summary>Der Auflösungscache.</summary>
    public GitHubRepositoryIdentityResolutionCache IdentityCache { get; }

    /// <summary>Der Identity-Resolver.</summary>
    public GitHubRepositoryIdentityResolver Resolver { get; }

    /// <summary>Der Anforderungsdienst der persistenten Scan-Queue.</summary>
    public RepositoryStatisticsSyncRequestService RequestService { get; }

    /// <summary>Der Sync-Runner.</summary>
    public RepositoryStatisticsSyncRunner Runner { get; }

    /// <summary>Die verwendeten Statistikoptionen.</summary>
    public RepositoryStatisticsOptions StatisticsOptions { get; }

    /// <summary>Legt eine vollständige GitHub-App-Anbindung mit frischem RSA-Testschlüssel an.</summary>
    /// <param name="name">Der Anzeigename.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die serverseitige Anbindungs-Id.</returns>
    public async Task<Guid> SeedConnectionAsync(string name, CancellationToken cancellationToken = default)
    {
        var summary = await Connections.CreateAsync(
            new GitHubAppConnectionInput(
                name,
                77123,
                TestRsaKey.CreatePrivateKeyPem(),
                "webhook-test-secret"),
            cancellationToken);
        return summary.Id;
    }

    /// <summary>Seedet eine Installation und genau eine Repository-Zuordnung.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische GitHub-Installations-Id.</param>
    /// <param name="repositoryId">Die numerische Repository-Id.</param>
    /// <param name="fullName">Der vollständige Repository-Name.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    public async Task SeedInstallationAsync(
        Guid connectionId,
        long installationId,
        long repositoryId,
        string fullName,
        CancellationToken cancellationToken = default)
    {
        await InstallationStore.UpsertInstallationAsync(connectionId, installationId, "octo", "Organization", cancellationToken);
        await InstallationStore.AddRepositoriesAsync(
            connectionId,
            installationId,
            [new GitHubInstallationRepositoryInfo(repositoryId, fullName)],
            cancellationToken);
    }

    /// <summary>Seedet den Katalogeintrag, den der Sync-Runner als Ausgangspunkt benötigt.</summary>
    /// <param name="repositoryId">Die numerische Repository-Id.</param>
    /// <param name="fullName">Der vollständige Repository-Name.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    public async Task SeedCatalogAsync(long repositoryId, string fullName, CancellationToken cancellationToken = default)
    {
        var parts = fullName.Split('/', 2);
        await Store.UpsertCatalogEntryAsync(
            repositoryId,
            parts[0],
            parts[1],
            "https://github.com/" + fullName,
            new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
            RepositoryDiscoverySource.Configured,
            updateCanonicalMetadata: true,
            cancellationToken);
    }

    /// <summary>Übernimmt die persistente Queue-Lease und führt genau eine Runner-Aktivierung aus.</summary>
    /// <param name="repositoryId">Die numerische Repository-Id.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    public async Task AcquireLeaseAndRunAsync(long repositoryId, CancellationToken cancellationToken = default)
    {
        await RequestService.RequestAsync(repositoryId, force: false, "test", cancellationToken);
        var acquired = await Store.TryAcquireLeaseAsync(
            repositoryId,
            "test-lease",
            Time.GetUtcNow() + TimeSpan.FromMinutes(5),
            cancellationToken);
        if (!acquired)
        {
            throw new InvalidOperationException("Die Test-Lease konnte nicht übernommen werden.");
        }

        await Runner.RunAsync(repositoryId, "test-lease", cancellationToken);
    }

    /// <summary>Erzeugt eine JSON-HTTP-Antwort.</summary>
    /// <param name="body">Der JSON-Text.</param>
    /// <param name="status">Der HTTP-Status.</param>
    /// <returns>Die Antwort.</returns>
    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>Erzeugt eine JSON-HTTP-Antwort mit Date-Header.</summary>
    /// <param name="body">Der JSON-Text.</param>
    /// <param name="dateUtc">Der GitHub-Zeitstempel.</param>
    /// <returns>Die Antwort.</returns>
    public static HttpResponseMessage JsonWithDate(string body, DateTimeOffset dateUtc)
    {
        var response = Json(body);
        response.Headers.Date = dateUtc;
        return response;
    }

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
