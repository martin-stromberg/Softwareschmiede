using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>End-to-end-artige Unit-Tests der serverseitigen Aktivitäts-Reconciliation:
/// hermetische GitHub-API, echter Transformer, echte SQLite-Dedup-Grenze und echte
/// persistente Checkpoints. Der Test nutzt bewusst kein gemocktes Auftragsmodell.</summary>
public sealed class GitHubWorkOrderReconciliationServiceTests
{
    private const string MasterKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";
    private static readonly DateTimeOffset LinkedAt = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ScanAt = new(2026, 12, 5, 13, 0, 0, TimeSpan.Zero);

    /// <summary>Ein API-Scan nach Serverausfall erzeugt alle drei freigegebenen
    /// Ereignisarten als SCM-Arbeitsaufträge, unterscheidet Issue-/PR-Kommentare und
    /// persistiert den Fortschritt. Ein erneuter Scan erzeugt trotz Überlappung keinen
    /// zweiten Auftrag, weil derselbe Transformer/EventKey und dieselbe Unique-Grenze gelten.</summary>
    [Fact]
    public async Task ReconcileCreatesMissingOrdersIdempotentlyAndAdvancesCheckpoint()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);

        var first = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        first.Failures.Should().BeEmpty();
        first.TargetsFound.Should().Be(1);
        first.RepositoriesScanned.Should().Be(1);
        first.CandidatesSeen.Should().Be(4);
        first.OrdersCreated.Should().Be(4);

        var orders = testDb.Context.ScmWorkOrders.OrderBy(o => o.EventTimestampUtc).ToList();
        orders.Select(o => o.EventType).Should().Equal(
            "issues.opened",
            "pull_request.opened",
            "issue_comment.created",
            "issue_comment.created");
        orders.Select(o => o.Status).Should().OnlyContain(s => s == ScmWorkOrderStatus.Pending);
        orders.Select(o => o.SourceDeliveryKey).Should().OnlyContain(k => k.StartsWith("api-reconciliation/", StringComparison.Ordinal));
        orders.Select(o => o.DeduplicationKey).Should().OnlyHaveUniqueItems();
        orders.Should().OnlyContain(o => o.ProviderInstallationKey == $"github-app/{harness.ConnectionId:N}/installation/424242");

        var issueObservation = JsonSerializer.Deserialize<ScmEventObservation>(
            orders.Single(o => o.EventType == "issues.opened").EventJson,
            ScmWorkOrderStore.JsonOptions)!;
        issueObservation.Reference.Kind.Should().Be(ScmReferenceKind.Issue);
        issueObservation.Reference.Number.Should().Be(17);
        issueObservation.ContentKind.Should().Be(ScmContentKind.Description);
        issueObservation.RemoteNodeId.Should().Be("I_kwDOIssue17");
        issueObservation.Body.Should().Be("Issue-Text");
        issueObservation.EventKey.Should().Be(orders.Single(o => o.EventType == "issues.opened").EventKey);

        var comments = orders.Where(o => o.EventType == "issue_comment.created").ToList();
        comments.Select(o => o.ReferenceKind).Should().BeEquivalentTo("Issue", "PullRequest");
        comments.Select(o => o.ReferenceNodeId).Should().BeEquivalentTo("I_kwDOIssue17", "I_kwDOIssue18");
        comments.Select(o => JsonSerializer.Deserialize<ScmEventObservation>(o.EventJson, ScmWorkOrderStore.JsonOptions)!.ContentKind)
            .Should().OnlyContain(k => k == ScmContentKind.IssueComment);

        var checkpoint = testDb.Context.GitHubReconciliationCheckpoints.Single();
        checkpoint.ConnectionId.Should().Be(harness.ConnectionId);
        checkpoint.InstallationId.Should().Be(424242);
        checkpoint.RepositoryId.Should().Be(777001);
        checkpoint.LastScanUtc.Should().Be(ScanAt);

        var orderCount = testDb.Context.ScmWorkOrders.Count();
        var second = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        // Der zweite Scan startet bei 13:00 abzüglich fünf Minuten Überlappung; der
        // späteste Testkommentar (12:58) wird daher erneut gelesen, aber fachlich dedupliziert.
        second.Failures.Should().BeEmpty();
        second.CandidatesSeen.Should().Be(1);
        second.OrdersCreated.Should().Be(0);
        testDb.Context.ScmWorkOrders.Count().Should().Be(orderCount);
    }

    /// <summary>Ein API-Fehler erzeugt keine Teil-Checkpoint-Führung: Der Scan wird nicht
    /// fortgeschrieben, und nach Behebung des Fehlers werden dieselben Aktivitäten erneut
    /// geprüft und als Aufträge nachgezogen.</summary>
    [Fact]
    public async Task ApiFailureKeepsCheckpointAndRetryRecoversMissedActivity()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        harness.Api.FailComments = true;

        var failed = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        failed.RepositoriesScanned.Should().Be(0);
        failed.Failures.Should().HaveCount(1);
        failed.Failures[0].RepositoryFullName.Should().Be("owner/repo");
        testDb.Context.GitHubReconciliationCheckpoints.Should().BeEmpty();
        testDb.Context.ScmWorkOrders.Should().BeEmpty();

        harness.Api.FailComments = false;
        var recovered = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        recovered.Failures.Should().BeEmpty();
        recovered.OrdersCreated.Should().Be(4);
        testDb.Context.ScmWorkOrders.Count().Should().Be(4);
        testDb.Context.GitHubReconciliationCheckpoints.Single().LastScanUtc.Should().Be(ScanAt);
    }

    /// <summary>Aktivität vor dem ersten serverseitigen Zuordnungszeitpunkt (abzüglich
    /// der bewussten kleinen Überlappung) wird nicht als verspäteter Systemereignisauftrag
    /// erzeugt; die Reconciliation bleibt auf den Ausfallzeitraum dieses Systems begrenzt.</summary>
    [Fact]
    public async Task ActivityBeforeRepositoryLinkIsNotRecreated()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        harness.Api.IncludePreLinkIssue = true;

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.Failures.Should().BeEmpty();
        result.CandidatesSeen.Should().Be(4);
        testDb.Context.ScmWorkOrders.Count(o => o.EventType == "issues.opened").Should().Be(1);
        testDb.Context.ScmWorkOrders.Should().NotContain(o => o.ReferenceNodeId == "I_kwDOAncient");
    }

    /// <summary>Die robuste Reconciliation-Grenze verhindert eine Doppelbearbeitung,
    /// wenn der ursprüngliche Webhook bereits einen Auftrag erzeugt hat, die API aber
    /// inzwischen den nachträglich bearbeiteten Text desselben Erstellungsereignisses
    /// liefert. EventKeys unterscheiden sich dann zwingend; der body-unabhängige
    /// EventVersionKey ist dagegen identisch und eindeutig.</summary>
    [Fact]
    public async Task EditedApiBodyDoesNotDuplicateAlreadyDeliveredCreationEvent()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);

        var original = await harness.Transformer.TransformAsync(
            harness.ConnectionId,
            "issues",
            Encoding.UTF8.GetBytes(IssueOpenedPayload("Ursprünglicher Issue-Text")),
            "delivery-original",
            ct);
        var edited = await harness.Transformer.TransformAsync(
            harness.ConnectionId,
            "issues",
            Encoding.UTF8.GetBytes(IssueOpenedPayload("Issue-Text")),
            "delivery-edited-view",
            ct);
        original.WorkOrder!.Observation.EventKey.Should().NotBe(edited.WorkOrder!.Observation.EventKey);
        ScmWorkOrderStore.CreateEventVersionKey(original.WorkOrder.ProviderInstallationKey, original.WorkOrder.Observation)
            .Should().Be(ScmWorkOrderStore.CreateEventVersionKey(edited.WorkOrder.ProviderInstallationKey, edited.WorkOrder.Observation));
        (await harness.WorkOrders.TryAddPendingIfAbsentAsync(original.WorkOrder, ct)).Should().BeTrue();

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.Failures.Should().BeEmpty();
        result.OrdersCreated.Should().Be(3);
        testDb.Context.ScmWorkOrders.Count().Should().Be(4);
        testDb.Context.ScmWorkOrders.Count(o => o.EventType == "issues.opened").Should().Be(1);
        var issueOrder = testDb.Context.ScmWorkOrders.Single(o => o.EventType == "issues.opened");
        issueOrder.SourceDeliveryKey.Should().Be("delivery-original");
        issueOrder.EventKey.Should().Be(original.WorkOrder.Observation.EventKey);
    }

    private static string IssueOpenedPayload(string body) => $$"""
        {
          "action": "opened",
          "repository": {
            "id": 777001,
            "node_id": "R_kwDOTestRepo",
            "full_name": "owner/repo",
            "owner": { "id": 55, "node_id": "U_kwDOOwner", "login": "owner" }
          },
          "installation": { "id": 424242 },
          "issue": {
            "id": 9001,
            "node_id": "I_kwDOIssue17",
            "number": 17,
            "created_at": "2026-12-05T12:10:00Z",
            "updated_at": "2026-12-05T12:10:00Z",
            "body": {{System.Text.Json.JsonSerializer.Serialize(body)}},
            "html_url": "https://github.com/owner/repo/issues/17",
            "user": { "id": 66, "node_id": "U_kwDOAuthor", "login": "author" }
          }
        }
        """;

    private sealed class ReconciliationHarness
    {
        private ReconciliationHarness(
            Guid connectionId,
            GitHubWorkOrderReconciliationService service,
            GitHubWebhookEventTransformer transformer,
            ScmWorkOrderStore workOrders,
            FakeGitHubApi api)
        {
            ConnectionId = connectionId;
            Service = service;
            Transformer = transformer;
            WorkOrders = workOrders;
            Api = api;
        }

        public Guid ConnectionId { get; }
        public GitHubWorkOrderReconciliationService Service { get; }
        public GitHubWebhookEventTransformer Transformer { get; }
        public ScmWorkOrderStore WorkOrders { get; }
        public FakeGitHubApi Api { get; }

        public static async Task<ReconciliationHarness> CreateAsync(
            StatusServerTestDb testDb,
            string secretsDirectory,
            CancellationToken cancellationToken)
        {
            var time = new MutableTimeProvider(LinkedAt);
            var secretStorage = new ProtectedSecretStorage(secretsDirectory, MasterKey);
            var connections = new GitHubAppConnectionService(testDb.Context, secretStorage, time);
            var connection = await connections.CreateAsync(
                new GitHubAppConnectionInput("Reconciliation-Test-App", 4242, TestRsaKey.CreatePrivateKeyPem(), "webhook-secret"),
                cancellationToken);

            var installationStore = new GitHubAppInstallationStore(testDb.Context, time);
            await installationStore.UpsertInstallationAsync(connection.Id, 424242, "owner", "Organization", cancellationToken);
            await installationStore.AddRepositoriesAsync(
                connection.Id,
                424242,
                [new GitHubInstallationRepositoryInfo(777001, "owner/repo")],
                cancellationToken);

            var api = new FakeGitHubApi();
            var authHttp = new HttpClient(api) { BaseAddress = new Uri("https://api.github.com/") };
            var authService = new GitHubAppAuthService(authHttp, connections, time);
            var reconciliationHttp = new HttpClient(api) { BaseAddress = new Uri("https://api.github.com/") };
            var reconciliationApi = new GitHubReconciliationApiClient(reconciliationHttp, authService);
            time.UtcNow = ScanAt;
            var transformer = new GitHubWebhookEventTransformer(installationStore, time);
            var workOrders = new ScmWorkOrderStore(testDb.Context, time);
            var checkpoints = new GitHubReconciliationCheckpointStore(testDb.Context, time);
            var service = new GitHubWorkOrderReconciliationService(
                checkpoints,
                reconciliationApi,
                transformer,
                workOrders,
                time,
                NullLogger<GitHubWorkOrderReconciliationService>.Instance);
            return new ReconciliationHarness(connection.Id, service, transformer, workOrders, api);
        }
    }

    /// <summary>Hermetische GitHub-API mit einem Repository, einem Issue, einem Pull Request
    /// und je einem Kommentar auf Issue und Pull Request.</summary>
    private sealed class FakeGitHubApi : HttpMessageHandler
    {
        public bool FailComments { get; set; }
        public bool IncludePreLinkIssue { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/access_tokens", StringComparison.Ordinal))
            {
                return Task.FromResult(Json(HttpStatusCode.Created,
                    """{"token":"installation-token","expires_at":"2030-01-01T00:00:00Z"}"""));
            }

            if (request.Headers.Authorization?.Parameter != "installation-token")
                return Task.FromResult(Json(HttpStatusCode.Unauthorized, """{"message":"installation token required"}"""));

            return (request.Method, path) switch
            {
                _ when path == "/repos/owner/repo" => Task.FromResult(Json(HttpStatusCode.OK, RepositoryJson)),
                _ when path == "/repos/owner/repo/issues" => Task.FromResult(Json(HttpStatusCode.OK, IssuesJson)),
                _ when path == "/repos/owner/repo/pulls" => Task.FromResult(Json(HttpStatusCode.OK, PullRequestsJson)),
                _ when path == "/repos/owner/repo/issues/comments" => Task.FromResult(FailComments
                    ? Json(HttpStatusCode.InternalServerError, """{"message":"simulated outage"}""")
                    : Json(HttpStatusCode.OK, CommentsJson)),
                _ when path == "/repos/owner/repo/issues/17" => Task.FromResult(Json(HttpStatusCode.OK, Issue17Json)),
                _ when path == "/repos/owner/repo/issues/18" => Task.FromResult(Json(HttpStatusCode.OK, Issue18AsPullJson)),
                _ => Task.FromResult(Json(HttpStatusCode.NotFound, """{"message":"not found"}""")),
            };
        }

        private string IssuesJson
        {
            get
            {
                var ancient = IncludePreLinkIssue ? "," + AncientIssueJson : string.Empty;
                return "[" + Issue17Json + ancient + "]";
            }
        }

        private const string RepositoryJson = """
            {
              "id": 777001,
              "node_id": "R_kwDOTestRepo",
              "full_name": "owner/repo",
              "owner": { "id": 55, "node_id": "U_kwDOOwner", "login": "owner" }
            }
            """;

        private const string Issue17Json = """
            {
              "id": 9001,
              "node_id": "I_kwDOIssue17",
              "number": 17,
              "created_at": "2026-12-05T12:10:00Z",
              "updated_at": "2026-12-05T12:10:00Z",
              "body": "Issue-Text",
              "html_url": "https://github.com/owner/repo/issues/17",
              "user": { "id": 66, "node_id": "U_kwDOAuthor", "login": "author" }
            }
            """;

        private const string AncientIssueJson = """
            {
              "id": 8999,
              "node_id": "I_kwDOAncient",
              "number": 1,
              "created_at": "2026-12-05T10:00:00Z",
              "updated_at": "2026-12-05T12:59:00Z",
              "body": "Vor Systemerkennung",
              "html_url": "https://github.com/owner/repo/issues/1",
              "user": { "id": 66, "node_id": "U_kwDOAuthor", "login": "author" }
            }
            """;

        private const string PullRequestsJson = """
            [
              {
                "id": 9101,
                "node_id": "PR_kwDOPull18",
                "number": 18,
                "created_at": "2026-12-05T12:20:00Z",
                "updated_at": "2026-12-05T12:20:00Z",
                "body": "PR-Text",
                "html_url": "https://github.com/owner/repo/pull/18",
                "user": { "id": 66, "node_id": "U_kwDOAuthor", "login": "author" }
              }
            ]
            """;

        private const string Issue18AsPullJson = """
            {
              "id": 9102,
              "node_id": "I_kwDOIssue18",
              "number": 18,
              "created_at": "2026-12-05T12:20:00Z",
              "updated_at": "2026-12-05T12:20:00Z",
              "body": "PR-Text",
              "html_url": "https://github.com/owner/repo/issues/18",
              "pull_request": { "url": "https://api.github.com/repos/owner/repo/pulls/18" },
              "user": { "id": 66, "node_id": "U_kwDOAuthor", "login": "author" }
            }
            """;

        private const string CommentsJson = """
            [
              {
                "id": 881,
                "node_id": "IC_kwDOComment881",
                "created_at": "2026-12-05T12:30:00Z",
                "updated_at": "2026-12-05T12:30:00Z",
                "body": "Issue-Kommentar",
                "html_url": "https://github.com/owner/repo/issues/17#issuecomment-881",
                "issue_url": "https://api.github.com/repos/owner/repo/issues/17",
                "user": { "id": 77, "node_id": "U_kwDOCommenter", "login": "commenter" }
              },
              {
                "id": 882,
                "node_id": "IC_kwDOComment882",
                "created_at": "2026-12-05T12:58:00Z",
                "updated_at": "2026-12-05T12:58:00Z",
                "body": "PR-Kommentar",
                "html_url": "https://github.com/owner/repo/pull/18#issuecomment-882",
                "issue_url": "https://api.github.com/repos/owner/repo/issues/18",
                "user": { "id": 77, "node_id": "U_kwDOCommenter", "login": "commenter" }
              }
            ]
            """;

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
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"reconciliation-tests-{Guid.NewGuid():N}");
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
