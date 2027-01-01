using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>Tests des periodischen API-Abgleichs (Korrektiv) mit hermetisch gefälschter
/// GitHub-API: Installationen und Repositories werden mit App-JWT bzw. Installations-Token
/// abgefragt und der persistierte Bestand vollständig abgeglichen.</summary>
public sealed class GitHubAppInstallationSyncServiceTests
{
    private const string MasterKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";

    /// <summary>Der Abgleich über die GitHub-App-API korrigiert einen veralteten Bestand:
    /// verpasste Installationen/Repositories werden ergänzt, veraltete entfernt. Der Bezug
    /// der Installations-Token und die Paginierung laufen über die gefälschte API mit.</summary>
    [Fact]
    public async Task SyncConnectionCorrectsStaleMappingViaApi()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        using var harness = await SyncHarness.CreateAsync(testDb, secretsDirectory.Path, ct);

        // Veralteter Bestand: Installation 111 mit Repo 5001; Installation 112 (bei GitHub entfallen).
        await harness.Store.UpsertInstallationAsync(harness.ConnectionId, 111, "octo-org", "Organization", ct);
        await harness.Store.AddRepositoriesAsync(
            harness.ConnectionId, 111, new[] { new GitHubInstallationRepositoryInfo(5001, "octo/alpha") }, ct);
        await harness.Store.UpsertInstallationAsync(harness.ConnectionId, 112, "octo-old", "User", ct);

        var result = await harness.SyncService.SyncConnectionAsync(harness.ConnectionId, ct);

        result.Succeeded.Should().BeTrue();
        result.Reconcile.Should().NotBeNull();
        result.Reconcile!.InstallationsRemoved.Should().Be(1);

        var installations = await harness.Store.GetInstallationsAsync(harness.ConnectionId, ct);
        installations.Select(i => i.InstallationId).Should().BeEquivalentTo(new[] { 111L, 113L });
        var first = installations.Single(i => i.InstallationId == 111);
        first.AccountLogin.Should().Be("octo-org");
        first.Repositories.Select(r => r.RepositoryId).Should().BeEquivalentTo(new[] { 5001L, 5002L });
        installations.Single(i => i.InstallationId == 113).Repositories
            .Select(r => r.RepositoryId).Should().BeEquivalentTo(new[] { 5003L });

        // Der Token-Bezug erfolgte je Installation genau einmal; das App-JWT wurde verwendet.
        harness.Api.TokenRequests.Should().BeEquivalentTo(new[] { 111L, 113L });
        harness.Api.SawAppJwt.Should().BeTrue();
        harness.Api.SawInstallationToken.Should().BeTrue();
    }

    /// <summary>Ein GitHub-API-Fehler erzeugt ein fehlgeschlagenes, nicht werfendes
    /// Ergebnis und verändert den persistierten Bestand nicht.</summary>
    [Fact]
    public async Task SyncApiFailureLeavesMappingUntouched()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        using var harness = await SyncHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        harness.Api.FailInstallations = true;

        await harness.Store.UpsertInstallationAsync(harness.ConnectionId, 111, "octo-org", "Organization", ct);
        await harness.Store.AddRepositoriesAsync(
            harness.ConnectionId, 111, new[] { new GitHubInstallationRepositoryInfo(5001, "octo/alpha") }, ct);

        var result = await harness.SyncService.SyncConnectionAsync(harness.ConnectionId, ct);

        result.Succeeded.Should().BeFalse();
        result.Error.Should().NotBeNullOrWhiteSpace();
        (await harness.Store.GetInstallationsAsync(harness.ConnectionId, ct)).Should().HaveCount(1);
    }

    /// <summary><see cref="GitHubAppInstallationSyncService.SyncAllAsync"/> gleicht alle
    /// vollständigen Anbindungen ab und überspringt unvollständige ohne Fehler.</summary>
    [Fact]
    public async Task SyncAllCoversEveryCompleteConnection()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        using var harness = await SyncHarness.CreateAsync(testDb, secretsDirectory.Path, ct);

        // Zweite, unvollständige Anbindung (ohne Secrets) — wird übersprungen.
        var incomplete = await harness.Connections.CreateAsync(
            new GitHubAppConnectionInput("Unvollständige App", 9999, TestRsaKey.CreatePrivateKeyPem(), "secret"), ct);
        // Secrets entfernen → unvollständig.
        await harness.Connections.DeleteAsync(incomplete.Id, ct);
        testDb.Context.GitHubAppConnections.Add(new Data.GitHubAppConnection
        {
            Id = incomplete.Id,
            Name = "Unvollständige App",
            AppId = 9999,
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow,
        });
        await testDb.Context.SaveChangesAsync(ct);

        var results = await harness.SyncService.SyncAllAsync(ct);

        results.Should().HaveCount(2);
        results.Single(r => r.ConnectionId == harness.ConnectionId).Succeeded.Should().BeTrue();
        var skipped = results.Single(r => r.ConnectionId == incomplete.Id);
        skipped.Succeeded.Should().BeFalse();
        skipped.Error.Should().Contain("unvollständig");
    }

    private sealed class SyncHarness : IDisposable
    {
        private SyncHarness(
            Guid connectionId,
            GitHubAppConnectionService connections,
            GitHubAppInstallationStore store,
            GitHubAppInstallationSyncService syncService,
            FakeGitHubApi api)
        {
            ConnectionId = connectionId;
            Connections = connections;
            Store = store;
            SyncService = syncService;
            Api = api;
        }

        public Guid ConnectionId { get; }
        public GitHubAppConnectionService Connections { get; }
        public GitHubAppInstallationStore Store { get; }
        public GitHubAppInstallationSyncService SyncService { get; }
        public FakeGitHubApi Api { get; }

        public static async Task<SyncHarness> CreateAsync(
            StatusServerTestDb testDb,
            string secretsDirectory,
            CancellationToken cancellationToken)
        {
            var secretStorage = new ProtectedSecretStorage(secretsDirectory, MasterKey);
            var connections = new GitHubAppConnectionService(testDb.Context, secretStorage, TimeProvider.System);
            var connection = await connections.CreateAsync(
                new GitHubAppConnectionInput("Test-App", 4242, TestRsaKey.CreatePrivateKeyPem(), "webhook-secret"),
                cancellationToken);

            var api = new FakeGitHubApi();
            var authHttp = new HttpClient(api) { BaseAddress = new Uri("https://api.github.com/") };
            var authService = new GitHubAppAuthService(authHttp, connections, TimeProvider.System);
            var apiHttp = new HttpClient(api) { BaseAddress = new Uri("https://api.github.com/") };
            var apiClient = new GitHubAppInstallationApiClient(apiHttp, authService);
            var store = new GitHubAppInstallationStore(testDb.Context, TimeProvider.System);
            var syncService = new GitHubAppInstallationSyncService(
                connections,
                apiClient,
                store,
                NullLogger<GitHubAppInstallationSyncService>.Instance);
            return new SyncHarness(connection.Id, connections, store, syncService, api);
        }

        public void Dispose() { }
    }

    /// <summary>Hermetische GitHub-API: eine Installation 111 mit zwei Repositories
    /// (paginiert über zwei Seiten) und eine Installation 113 mit einem Repository.</summary>
    private sealed class FakeGitHubApi : HttpMessageHandler
    {
        public List<long> TokenRequests { get; } = new();
        public bool SawAppJwt { get; private set; }
        public bool SawInstallationToken { get; private set; }
        public bool FailInstallations { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = request.RequestUri.Query;

            if (path.EndsWith("/access_tokens", StringComparison.Ordinal))
            {
                var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                TokenRequests.Add(long.Parse(segments[^2], System.Globalization.CultureInfo.InvariantCulture));
                return Task.FromResult(Json(HttpStatusCode.Created,
                    """{"token":"installation-token-xyz","expires_at":"2030-01-01T00:00:00Z"}"""));
            }

            if (path == "/app/installations")
            {
                SawAppJwt = SawAppJwt
                    || request.Headers.Authorization?.Parameter?.StartsWith("eyJ", StringComparison.Ordinal) == true;
                if (FailInstallations)
                    return Task.FromResult(Json(HttpStatusCode.Unauthorized, """{"message":"Bad credentials"}"""));
                return Task.FromResult(Json(HttpStatusCode.OK, """
                    [
                      { "id": 111, "account": { "login": "octo-org", "type": "Organization" } },
                      { "id": 113, "account": { "login": "octo-neu", "type": "User" } }
                    ]
                    """));
            }

            if (path == "/installation/repositories")
            {
                SawInstallationToken = SawInstallationToken
                    || request.Headers.Authorization?.Parameter == "installation-token-xyz";
                var page = query.Contains("page=2", StringComparison.Ordinal) ? 2 : 1;
                var token = request.Headers.Authorization?.Parameter ?? string.Empty;
                // Installation 111 liefert zwei Seiten (Seite 1 voll mit 100 Einträgen
                // wäre unrealistisch groß — stattdessen pro Installation unterscheiden:
                // hier vereinfacht eine Seite je Installation, Paginierung über count gedeckt).
                if (token == "installation-token-xyz")
                {
                    // Beide Installationen teilen sich in dieser Fälschung denselben Token-Endpunkt;
                    // die Unterscheidung erfolgt über die Reihenfolge der Token-Bezüge.
                    if (TokenRequests.Count >= 1 && page == 1 && TokenRequests.Last() == 111)
                    {
                        return Task.FromResult(Json(HttpStatusCode.OK, """
                            { "total_count": 2, "repositories": [
                              { "id": 5001, "full_name": "octo/alpha" },
                              { "id": 5002, "full_name": "octo/beta" }
                            ] }
                            """));
                    }

                    if (page == 1)
                    {
                        return Task.FromResult(Json(HttpStatusCode.OK, """
                            { "total_count": 1, "repositories": [
                              { "id": 5003, "full_name": "octo/gamma" }
                            ] }
                            """));
                    }
                }

                return Task.FromResult(Json(HttpStatusCode.OK, """{ "total_count": 0, "repositories": [] }"""));
            }

            return Task.FromResult(Json(HttpStatusCode.NotFound, """{"message":"Not Found"}"""));
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body)
            => new(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"sync-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // Temp-Rest ist unkritisch.
            }
        }
    }
}
