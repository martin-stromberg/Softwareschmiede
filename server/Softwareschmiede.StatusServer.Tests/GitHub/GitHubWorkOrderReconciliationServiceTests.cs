using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusContracts;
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
    private static readonly DateTimeOffset DeploymentAt = new(2026, 12, 5, 12, 45, 0, TimeSpan.Zero);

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



    /// <summary>Sobald klassische und smarte Tokens aktiv registriert sind, erzeugt dieselbe
    /// fachliche Reconciliation zwei getrennte Transportaufträge mit eigenen Consumer-Dedup-
    /// und Sequenzströmen. Ohne ein smartes Token bleibt das System aus Mischstandsgründen
    /// beim klassischen Einzelstrom.</summary>
    [Fact]
    public async Task ReconciliationFansOutIntoDisjointConsumerStreams()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        var tokens = new RelayTokenService(testDb.Context, TimeProvider.System, new ScmConsumerKindWatermarkService(testDb.Context, TimeProvider.System));
        await tokens.CreateAsync("classic", ScmWorkOrderConsumerKind.Classic, ct);
        await tokens.CreateAsync("smart", ScmWorkOrderConsumerKind.SmartOrchestration, ct);

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.Failures.Should().BeEmpty();
        result.OrdersCreated.Should().Be(8);
        var orders = testDb.Context.ScmWorkOrders.ToList();
        orders.GroupBy(o => o.ConsumerKind).Should().HaveCount(2);
        orders.Where(o => o.ConsumerKind == ScmWorkOrderConsumerKind.Classic).Should().HaveCount(4);
        orders.Where(o => o.ConsumerKind == ScmWorkOrderConsumerKind.SmartOrchestration).Should().HaveCount(4);
        orders.Select(o => o.DeduplicationKey).Should().OnlyHaveUniqueItems();
        orders.Where(o => o.ConsumerKind == ScmWorkOrderConsumerKind.SmartOrchestration)
            .Should().OnlyContain(o => o.DeduplicationKey.StartsWith("consumer/SmartOrchestration/", StringComparison.Ordinal));
        foreach (var consumerKind in new[] { ScmWorkOrderConsumerKind.Classic, ScmWorkOrderConsumerKind.SmartOrchestration })
        {
            var sequences = orders.Where(o => o.ConsumerKind == consumerKind)
                .OrderBy(o => o.ServerSequence)
                .Select(o => o.ServerSequence)
                .ToList();
            sequences.Should().Equal(1, 2, 3, 4);
        }
    }

    /// <summary>AK2-Kernnachweis mit historischem Datenbestand: Ohne je gesetzten
    /// Scan-Fortschritt startet das initiale Scanfenster nicht bei RepositoryLinkedUtc,
    /// sondern am Bereitstellungs-Watermark (abzüglich Überlappung). Die Repository-Historie
    /// vor dem Watermark — hier über dreißig Alt-Ereignisse — erzeugt keinen einzigen Auftrag
    /// (keine Massenanlage); exakt die Kandidaten nach dem Watermark werden nachgerüstet.
    /// Der Kandidat innerhalb des Überlappungsfensters, aber vor dem Watermark, belegt
    /// zusätzlich den harten Kandidatenfilter jenseits der reinen Fensterbegrenzung.</summary>
    [Fact]
    public async Task InitialScanWithoutCheckpointFloorsAtDeploymentWatermarkAndPreventsMassBackfill()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);

        // Historischer Datenbestand: 25 Alt-Kommentare weit vor der Bereitstellung,
        // ein Kandidat im späteren Scanfenster vor dem Watermark (12:42), einer danach (12:50).
        for (var i = 0; i < 25; i++)
            harness.Api.AdditionalIssueComments.Add(IssueCommentJson(100 + i, "2026-12-05T11:00:00Z"));
        harness.Api.AdditionalIssueComments.Add(IssueCommentJson(742, "2026-12-05T12:42:00Z"));
        harness.Api.AdditionalIssueComments.Add(IssueCommentJson(750, "2026-12-05T12:50:00Z"));

        // Bereitstellungs-Watermark 12:45 — NACH der Repository-Verknüpfung (12:00);
        // ohne den Bereitstellungs-Floor würde der Scan bei RepositoryLinkedUtc beginnen.
        harness.Time.UtcNow = DeploymentAt;
        await harness.Watermarks.EnsureDeploymentWatermarkAsync(ct);
        harness.Time.UtcNow = ScanAt;

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.Failures.Should().BeEmpty();
        // Der an die API gesendete since-Wert ist 12:40 (Watermark 12:45 minus 5 Minuten
        // Überlappung) — nicht 11:55 (RepositoryLinkedUtc minus Überlappung).
        harness.Api.RequestedPathsAndQueries.Should().Contain(
            p => p.Contains("since=2026-12-05T12%3A40", StringComparison.Ordinal));
        harness.Api.RequestedPathsAndQueries.Should().NotContain(
            p => p.Contains("11%3A55", StringComparison.Ordinal));

        // Im Fenster liegen nur die Kandidaten 12:42, 12:50 und 12:58; die 25 Alt-Kommentare
        // und die übrigen Vor-Watermark-Ereignisse erreichen nicht einmal das Scanfenster.
        result.CandidatesSeen.Should().Be(3);
        // Massenanlage-Nachweis: von über dreißig historischen Ereignissen wird kein einziges
        // nachgerüstet — exakt die zwei Nach-Watermark-Kandidaten erzeugen Aufträge.
        result.OrdersCreated.Should().Be(2);
        var orders = testDb.Context.ScmWorkOrders.ToList();
        orders.Should().HaveCount(2);
        orders.Should().OnlyContain(o => o.EventTimestampUtc >= DeploymentAt);
        orders.Select(o => o.EventTimestampUtc).Should().BeEquivalentTo(
            new[]
            {
                new DateTimeOffset(2026, 12, 5, 12, 50, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 5, 12, 58, 0, TimeSpan.Zero),
            });
    }

    /// <summary>Auch mit einem alten, weit zurückreichenden Scan-Fortschritt (lange
    /// Unterbrechung) stellt die Reconciliation keine Vor-Watermark-Ereignisse ein:
    /// Das überlappende Scanfenster reicht hier bewusst vor die Bereitstellung zurück,
    /// sodass der consumer-art-scharfe Kandidatenfilter die alleinige Schutzgrenze ist —
    /// und greifen muss.</summary>
    [Fact]
    public async Task ExistingCheckpointOverlapIsStillFilteredByDeploymentWatermark()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        harness.Api.AdditionalIssueComments.Add(IssueCommentJson(742, "2026-12-05T12:42:00Z"));
        harness.Api.AdditionalIssueComments.Add(IssueCommentJson(750, "2026-12-05T12:50:00Z"));

        harness.Time.UtcNow = DeploymentAt;
        await harness.Watermarks.EnsureDeploymentWatermarkAsync(ct);
        harness.Time.UtcNow = ScanAt;

        // Alter Checkpoint 12:20 — VOR dem Bereitstellungs-Watermark: since = 12:15,
        // das Fenster überlappt die Vor-Watermark-Zeit erheblich.
        var checkpoints = new GitHubReconciliationCheckpointStore(testDb.Context, harness.Time);
        await checkpoints.MarkScanCompletedAsync(
            harness.ConnectionId,
            424242,
            777001,
            new DateTimeOffset(2026, 12, 5, 12, 20, 0, TimeSpan.Zero),
            ct);

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.Failures.Should().BeEmpty();
        // Das Fenster reicht nachweislich vor den Watermark zurück: fünf Kandidaten werden
        // gesehen (PR-Erstellung 12:20, Kommentare 12:30/12:42/12:50/12:58) — ohne den
        // Kandidatenfilter wären alle fünf eingestellt worden.
        result.CandidatesSeen.Should().Be(5);
        result.OrdersCreated.Should().Be(2);
        var orders = testDb.Context.ScmWorkOrders.ToList();
        orders.Should().HaveCount(2);
        orders.Should().OnlyContain(o => o.EventTimestampUtc >= DeploymentAt);
        orders.Select(o => o.EventTimestampUtc).Should().BeEquivalentTo(
            new[]
            {
                new DateTimeOffset(2026, 12, 5, 12, 50, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 5, 12, 58, 0, TimeSpan.Zero),
            });
    }

    /// <summary>Der Kandidatenfilter gilt je Consumer-Art mit deren eigenem effektivem
    /// Watermark: Ein Ereignis nach dem Classic-Horizont, aber vor dem späteren
    /// Smart-Horizont (Erstregistrierung der Smart-Generation) wird ausschließlich für
    /// Classic eingestellt; ein Ereignis nach beiden Horizonten für beide Arten; ein
    /// Ereignis vor beiden Horizonten für keine.</summary>
    [Fact]
    public async Task CandidateWatermarkFilterIsSharpPerConsumerKind()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        harness.Api.AdditionalIssueComments.Add(IssueCommentJson(742, "2026-12-05T12:42:00Z"));
        harness.Api.AdditionalIssueComments.Add(IssueCommentJson(750, "2026-12-05T12:50:00Z"));

        // Classic-Generation beginnt 12:05 (vor der Bereitstellung → effektiv gilt der
        // Bereitstellungs-Watermark 12:45); die Smart-Generation beginnt erst 12:55
        // (nach der Bereitstellung → effektiv gilt 12:55).
        var tokens = new RelayTokenService(testDb.Context, harness.Time, harness.Watermarks);
        harness.Time.UtcNow = new DateTimeOffset(2026, 12, 5, 12, 5, 0, TimeSpan.Zero);
        await tokens.CreateAsync("classic", ScmWorkOrderConsumerKind.Classic, ct);
        harness.Time.UtcNow = DeploymentAt;
        await harness.Watermarks.EnsureDeploymentWatermarkAsync(ct);
        harness.Time.UtcNow = new DateTimeOffset(2026, 12, 5, 12, 55, 0, TimeSpan.Zero);
        await tokens.CreateAsync("smart", ScmWorkOrderConsumerKind.SmartOrchestration, ct);
        harness.Time.UtcNow = ScanAt;

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.Failures.Should().BeEmpty();
        result.CandidatesSeen.Should().Be(3);
        // 12:42 vor beiden Horizonten → nichts; 12:50 nur Classic; 12:58 beide Arten.
        result.OrdersCreated.Should().Be(3);
        var orders = testDb.Context.ScmWorkOrders.ToList();
        var classic = orders.Where(o => o.ConsumerKind == ScmWorkOrderConsumerKind.Classic).ToList();
        var smart = orders.Where(o => o.ConsumerKind == ScmWorkOrderConsumerKind.SmartOrchestration).ToList();
        classic.Select(o => o.EventTimestampUtc).Should().BeEquivalentTo(
            new[]
            {
                new DateTimeOffset(2026, 12, 5, 12, 50, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 5, 12, 58, 0, TimeSpan.Zero),
            });
        smart.Should().ContainSingle()
            .Which.EventTimestampUtc.Should().Be(new DateTimeOffset(2026, 12, 5, 12, 58, 0, TimeSpan.Zero));
        orders.Should().NotContain(o => o.EventTimestampUtc == new DateTimeOffset(2026, 12, 5, 12, 42, 0, TimeSpan.Zero));
    }

    private static string IssueCommentJson(int id, string createdAt) => $$"""
        {
          "id": {{id}},
          "node_id": "IC_kwDOComment{{id}}",
          "created_at": "{{createdAt}}",
          "updated_at": "{{createdAt}}",
          "body": "Kommentar {{id}}",
          "html_url": "https://github.com/owner/repo/issues/17#issuecomment-{{id}}",
          "issue_url": "https://api.github.com/repos/owner/repo/issues/17",
          "user": { "id": 77, "node_id": "U_kwDOCommenter", "login": "commenter" }
        }
        """;

    /// <summary>Die neu entworfene Ressourcen-Reconciliation erkennt Zustandsübergänge
    /// innerhalb des Scanfensters auch dann, wenn die Ressource selbst zuvor erstellt
    /// wurde: Issue- und Pull-Request-Timeline, spät geschlossener Dependabot-Alert und
    /// spät fehlgeschlagener Workflow-Run werden als webhook-äquivalente Ereignisse
    /// durch denselben Transformer übernommen.</summary>
    [Fact]
    public async Task ReconcileDetectsResourceStateTransitionsWithinScanWindow()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        harness.Api.Issue17TimelineJson = """
            [
              {
                "event": "assigned",
                "created_at": "2026-12-05T12:44:00Z",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" },
                "assignee": { "id": 99, "node_id": "U_kwDOAssignee", "login": "assignee" }
              },
              {
                "event": "closed",
                "created_at": "2026-12-05T12:50:00Z",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" }
              },
              {
                "event": "reopened",
                "created_at": "2026-12-05T12:56:00Z",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" }
              }
            ]
            """;
        harness.Api.PullRequest18TimelineJson = """
            [
              {
                "event": "assigned",
                "created_at": "2026-12-05T12:45:00Z",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" },
                "assignee": { "id": 99, "node_id": "U_kwDOAssignee", "login": "assignee" }
              },
              {
                "event": "review_requested",
                "created_at": "2026-12-05T12:47:00Z",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" },
                "requested_reviewer": { "id": 98, "node_id": "U_kwDOReviewer", "login": "reviewer" }
              },
              {
                "event": "merged",
                "created_at": "2026-12-05T12:53:00Z",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" }
              }
            ]
            """;
        harness.Api.PullRequest18Detail = harness.Api.PullRequest18Detail.Replace(
                "\"updated_at\": \"2026-12-05T12:20:00Z\",",
                "\"updated_at\": \"2026-12-05T12:53:00Z\",\n              \"state\": \"closed\",\n              \"closed_at\": \"2026-12-05T12:53:00Z\",",
                StringComparison.Ordinal)
            .Replace(
                "\"merged\": false",
                "\"merged\": true,\n              \"merged_at\": \"2026-12-05T12:53:00Z\"",
                StringComparison.Ordinal);
        harness.Api.DependabotAlertsJson = """
            [
              {
                "number": 42,
                "node_id": "DA_kwDOAlert42",
                "state": "fixed",
                "created_at": "2026-12-05T10:30:00Z",
                "updated_at": "2026-12-05T12:54:00Z",
                "fixed_at": "2026-12-05T12:54:00Z",
                "html_url": "https://github.com/owner/repo/security/dependabot/42",
                "dependency": {
                  "package": { "ecosystem": "nuget", "name": "Example.Package" },
                  "manifest_path": "src/Example.csproj"
                },
                "security_advisory": {
                  "ghsa_id": "GHSA-aaaa-bbbb-cccc",
                  "cve_id": "CVE-2026-0001",
                  "severity": "high",
                  "summary": "Kritische Test-Schwachstelle"
                },
                "security_vulnerability": {
                  "vulnerable_version_range": "< 2.0.0",
                  "first_patched_version": { "identifier": "2.0.0" }
                }
              }
            ]
            """;
        harness.Api.WorkflowRunsJson = """
            {
              "total_count": 1,
              "workflow_runs": [
                {
                  "id": 987654321,
                  "name": "CI",
                  "run_number": 77,
                  "run_attempt": 2,
                  "status": "completed",
                  "conclusion": "failure",
                  "created_at": "2026-12-05T10:00:00Z",
                  "updated_at": "2026-12-05T12:55:00Z",
                  "html_url": "https://github.com/owner/repo/actions/runs/987654321",
                  "event": "push",
                  "head_branch": "main",
                  "head_sha": "0123456789abcdef0123456789abcdef01234567",
                  "actor": { "id": 66, "node_id": "U_kwDOAuthor", "login": "author" },
                  "pull_requests": []
                }
              ]
            }
            """;

        harness.Api.PullReviewCommentsJson = """
            [
              {
                "id": 884,
                "node_id": "PRRC_kwDOInline884",
                "created_at": "2026-12-05T12:57:00Z",
                "updated_at": "2026-12-05T12:57:00Z",
                "body": "Inline-Hinweis",
                "html_url": "https://github.com/owner/repo/pull/18#discussion_r884",
                "pull_request_url": "https://api.github.com/repos/owner/repo/pulls/18",
                "user": { "id": 77, "node_id": "U_kwDOCommenter", "login": "commenter" }
              }
            ]
            """;
        harness.Api.PullRequest18ReviewsJson = """
            [
              {
                "id": 885,
                "node_id": "PRR_kwDOReview885",
                "body": "Review-Zusammenfassung",
                "submitted_at": "2026-12-05T12:58:00Z",
                "state": "commented",
                "html_url": "https://github.com/owner/repo/pull/18#pullrequestreview-885",
                "user": { "id": 78, "node_id": "U_kwDOReviewer", "login": "reviewer" }
              }
            ]
            """;

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.Failures.Should().BeEmpty();
        result.CandidatesSeen.Should().Be(14);
        result.OrdersCreated.Should().Be(14);
        var eventTypes = testDb.Context.ScmWorkOrders.Select(o => o.EventType).ToList();
        eventTypes.Should().Contain([
            "issues.assigned",
            "issues.closed",
            "issues.reopened",
            "pull_request.assigned",
            "pull_request.review_requested",
            "pull_request.closed",
            "dependabot_alert.fixed",
            "workflow_run.completed"]);

        var issueAssigned = ReadObservation(testDb, "issues.assigned");
        issueAssigned.NormalizedEvent!.Kind.Should().Be(ScmNormalizedEventKinds.IssueAssigned);
        issueAssigned.NormalizedEvent.Assignee!.Login.Should().Be("assignee");
        issueAssigned.CreatedAt.Should().Be(new DateTimeOffset(2026, 12, 5, 12, 44, 0, TimeSpan.Zero));

        var pullClosed = ReadObservation(testDb, "pull_request.closed");
        pullClosed.NormalizedEvent!.Kind.Should().Be(ScmNormalizedEventKinds.PullRequestClosed);
        pullClosed.NormalizedEvent.Merged.Should().BeTrue();
        pullClosed.CreatedAt.Should().Be(new DateTimeOffset(2026, 12, 5, 12, 53, 0, TimeSpan.Zero));

        var alertClosed = ReadObservation(testDb, "dependabot_alert.fixed");
        alertClosed.NormalizedEvent!.Kind.Should().Be(ScmNormalizedEventKinds.SecurityVulnerabilityClosed);
        alertClosed.NormalizedEvent.CloseReason.Should().Be("fixed");
        alertClosed.NormalizedEvent.SecurityAlert!.GhsaId.Should().Be("GHSA-aaaa-bbbb-cccc");

        var workflowFailed = ReadObservation(testDb, "workflow_run.completed");
        workflowFailed.NormalizedEvent!.Kind.Should().Be(ScmNormalizedEventKinds.WorkflowRunFailed);
        workflowFailed.NormalizedEvent.Conclusion.Should().Be("failure");
        workflowFailed.NormalizedEvent.WorkflowRun!.RunAttempt.Should().Be(2);
        workflowFailed.EventKey.Should().Contain("/987654321/2/failure");

        var inlineComment = ReadObservation(testDb, "pull_request_review_comment.created");
        inlineComment.ContentKind.Should().Be(ScmContentKind.ReviewComment);
        inlineComment.NormalizedEvent!.CommentForm.Should().Be("reviewComment");
        inlineComment.NormalizedEvent.Reference.Kind.Should().Be("PullRequest");

        var review = ReadObservation(testDb, "pull_request_review.submitted");
        review.ContentKind.Should().Be(ScmContentKind.PullRequestReview);
        review.CreatedAt.Should().Be(new DateTimeOffset(2026, 12, 5, 12, 58, 0, TimeSpan.Zero));
        review.NormalizedEvent!.CommentForm.Should().Be("review");
        review.NormalizedEvent.Body.Should().Be("Review-Zusammenfassung");

        var orderCount = testDb.Context.ScmWorkOrders.Count();
        var second = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);
        second.Failures.Should().BeEmpty();
        second.OrdersCreated.Should().Be(0);
        testDb.Context.ScmWorkOrders.Count().Should().Be(orderCount);
    }

    /// <summary>Bei mehreren Issue-Schließereignissen nach einer Wiedereröffnung wird
    /// das historische `state_reason` des jeweiligen Timeline-Ereignisses übernommen.
    /// Der aktuelle Endzustand der API-Ressource darf einen früheren Abschluss nicht
    /// nachträglich von completed zu not_planned (oder umgekehrt) uminterpretieren.</summary>
    [Fact]
    public async Task RepeatedIssueClosesKeepTheirOwnStateReason()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        harness.Api.Issue17ResourceJson = harness.Api.Issue17ResourceJson.Replace(
            "\"updated_at\": \"2026-12-05T12:10:00Z\",",
            "\"updated_at\": \"2026-12-05T12:50:00Z\",\n              \"state\": \"closed\",\n              \"closed_at\": \"2026-12-05T12:50:00Z\",\n              \"state_reason\": \"not_planned\",",
            StringComparison.Ordinal);
        harness.Api.Issue17TimelineJson = """
            [
              {
                "event": "closed",
                "created_at": "2026-12-05T12:40:00Z",
                "state_reason": "completed",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" }
              },
              {
                "event": "reopened",
                "created_at": "2026-12-05T12:45:00Z",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" }
              },
              {
                "event": "closed",
                "created_at": "2026-12-05T12:50:00Z",
                "state_reason": "not_planned",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" }
              }
            ]
            """;

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.Failures.Should().BeEmpty();
        var closedOrders = testDb.Context.ScmWorkOrders
            .Where(o => o.EventType == "issues.closed")
            .OrderBy(o => o.EventTimestampUtc)
            .ToList();
        closedOrders.Should().HaveCount(2);
        var observations = closedOrders
            .Select(o => JsonSerializer.Deserialize<ScmEventObservation>(o.EventJson, ScmWorkOrderStore.JsonOptions)!)
            .ToList();
        observations.Select(o => o.NormalizedEvent!.CloseReason).Should().Equal("completed", "not_planned");
    }

    /// <summary>Mehrere ungemergte Schließereignisse desselben Pull Requests nach einer
    /// Wiedereröffnung bleiben auch dann getrennte webhook-äquivalente Ereignisse, wenn
    /// die aktuelle API-Ressource bereits den neueren Abschlusszustand trägt. Die Timeline-
    /// Rekonstruktion muss `closed_at` und die Merge-Diskriminatoren daher auf den jeweiligen
    /// Übergangszeitpunkt normieren statt den Endzustand unverändert zu übernehmen.</summary>
    [Fact]
    public async Task RepeatedUnmergedPullRequestClosesKeepTheirOwnTimelineOccurrence()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        harness.Api.PullRequest18TimelineJson = """
            [
              {
                "event": "closed",
                "created_at": "2026-12-05T12:45:00Z",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" }
              },
              {
                "event": "reopened",
                "created_at": "2026-12-05T12:49:00Z",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" }
              },
              {
                "event": "closed",
                "created_at": "2026-12-05T12:55:00Z",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" }
              }
            ]
            """;
        harness.Api.PullRequest18Detail = harness.Api.PullRequest18Detail.Replace(
            "\"updated_at\": \"2026-12-05T12:20:00Z\",",
            "\"updated_at\": \"2026-12-05T12:55:00Z\",\n              \"state\": \"closed\",\n              \"closed_at\": \"2026-12-05T12:55:00Z\",",
            StringComparison.Ordinal);

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.Failures.Should().BeEmpty();
        var closedOrders = testDb.Context.ScmWorkOrders
            .Where(o => o.EventType == "pull_request.closed")
            .OrderBy(o => o.EventTimestampUtc)
            .ToList();
        closedOrders.Should().HaveCount(2);
        closedOrders.Select(o => o.EventTimestampUtc).Should().Equal(
            new DateTimeOffset(2026, 12, 5, 12, 45, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 5, 12, 55, 0, TimeSpan.Zero));
        closedOrders.Select(o => o.EventKey).Should().OnlyHaveUniqueItems();
        var observations = closedOrders
            .Select(o => JsonSerializer.Deserialize<ScmEventObservation>(o.EventJson, ScmWorkOrderStore.JsonOptions)!)
            .ToList();
        observations.Should().OnlyContain(o => o.NormalizedEvent!.Merged == false);
        observations.Select(o => o.CreatedAt).Should().Equal(
            new DateTimeOffset(2026, 12, 5, 12, 45, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 5, 12, 55, 0, TimeSpan.Zero));
    }

    /// <summary>Ein bereits über den Webhook-Primärweg eingestellter Zustandsübergang
    /// wird durch die API-Reconciliation nicht erneut erzeugt. Der Nachweis nutzt denselben
    /// fachlichen Occurred-/EventKey des webhook-äquivalenten Timeline-Kandidaten.</summary>
    [Fact]
    public async Task WebhookDeliveredStateTransitionIsNotDuplicatedByReconciliation()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        harness.Api.Issue17TimelineJson = """
            [
              {
                "event": "closed",
                "created_at": "2026-12-05T12:50:00Z",
                "actor": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" }
              }
            ]
            """;
        var webhookTransformation = await harness.Transformer.TransformAsync(
            harness.ConnectionId,
            "issues",
            Encoding.UTF8.GetBytes(IssueClosedWebhookPayload()),
            "delivery-webhook-closed",
            ct);
        webhookTransformation.IsSupported.Should().BeTrue();
        (await harness.WorkOrders.TryAddPendingIfAbsentAsync(webhookTransformation.WorkOrder!, ct)).Should().BeTrue();

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.Failures.Should().BeEmpty();
        var closedOrders = testDb.Context.ScmWorkOrders.Where(o => o.EventType == "issues.closed").ToList();
        closedOrders.Should().ContainSingle();
        closedOrders[0].SourceDeliveryKey.Should().Be("delivery-webhook-closed");
        closedOrders[0].EventKey.Should().Be(webhookTransformation.WorkOrder!.Observation.EventKey);
    }

    private static string IssueClosedWebhookPayload() => """
        {
          "action": "closed",
          "repository": {
            "id": 777001,
            "node_id": "R_kwDOTestRepo",
            "full_name": "owner/repo",
            "owner": { "id": 55, "node_id": "U_kwDOOwner", "login": "owner" }
          },
          "installation": { "id": 424242 },
          "sender": { "id": 88, "node_id": "U_kwDOActor", "login": "maintainer" },
          "issue": {
            "id": 9001,
            "node_id": "I_kwDOIssue17",
            "number": 17,
            "created_at": "2026-12-05T12:10:00Z",
            "updated_at": "2026-12-05T12:50:00Z",
            "closed_at": "2026-12-05T12:50:00Z",
            "state_reason": "completed",
            "html_url": "https://github.com/owner/repo/issues/17",
            "user": { "id": 66, "node_id": "U_kwDOAuthor", "login": "author" }
          }
        }
        """;

    /// <summary>Volle API-Seiten werden seitenweise bis zur ersten Teilmenge gelesen;
    /// die Pagination ist damit nicht auf die ersten 100 Ressourcen begrenzt.</summary>
    [Fact]
    public async Task ReconciliationPaginatesFullApiPages()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        harness.Api.PaginateComments = true;

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.Failures.Should().BeEmpty();
        result.OrdersCreated.Should().Be(102);
        harness.Api.RequestedPathsAndQueries.Should().Contain(p => p.StartsWith("/repos/owner/repo/issues/comments", StringComparison.Ordinal) && p.Contains("page=1", StringComparison.Ordinal));
        harness.Api.RequestedPathsAndQueries.Should().Contain(p => p.StartsWith("/repos/owner/repo/issues/comments", StringComparison.Ordinal) && p.Contains("page=2", StringComparison.Ordinal));
        testDb.Context.ScmWorkOrders.Count(o => o.EventType == "issue_comment.created").Should().Be(100);
    }

    /// <summary>Ein GitHub-Rate-Limit ist ein kontrollierter Scanabbruch: Der Checkpoint
    /// wird nicht fortgeschrieben, damit dieselbe überlappende Fenstersemantik später
    /// vollständig wiederholt wird.</summary>
    [Fact]
    public async Task RateLimitKeepsCheckpointForFullLaterRetry()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        using var secretsDirectory = new TempDirectory();
        var harness = await ReconciliationHarness.CreateAsync(testDb, secretsDirectory.Path, ct);
        harness.Api.RateLimitComments = true;

        var result = await harness.Service.ReconcileConnectionAsync(harness.ConnectionId, ct);

        result.RepositoriesScanned.Should().Be(0);
        result.Failures.Should().ContainSingle()
            .Which.Error.Should().Contain("Rate-Limit");
        testDb.Context.GitHubReconciliationCheckpoints.Should().BeEmpty();
    }

    private static ScmEventObservation ReadObservation(StatusServerTestDb testDb, string eventType)
        => JsonSerializer.Deserialize<ScmEventObservation>(
            testDb.Context.ScmWorkOrders.Single(o => o.EventType == eventType).EventJson,
            ScmWorkOrderStore.JsonOptions)!;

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
            FakeGitHubApi api,
            MutableTimeProvider time,
            ScmConsumerKindWatermarkService watermarks)
        {
            ConnectionId = connectionId;
            Service = service;
            Transformer = transformer;
            WorkOrders = workOrders;
            Api = api;
            Time = time;
            Watermarks = watermarks;
        }

        public Guid ConnectionId { get; }
        public GitHubWorkOrderReconciliationService Service { get; }
        public GitHubWebhookEventTransformer Transformer { get; }
        public ScmWorkOrderStore WorkOrders { get; }
        public FakeGitHubApi Api { get; }
        public MutableTimeProvider Time { get; }
        public ScmConsumerKindWatermarkService Watermarks { get; }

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
            var watermarks = new ScmConsumerKindWatermarkService(testDb.Context, time);
            var service = new GitHubWorkOrderReconciliationService(
                checkpoints,
                reconciliationApi,
                transformer,
                workOrders,
                watermarks,
                time,
                NullLogger<GitHubWorkOrderReconciliationService>.Instance);
            return new ReconciliationHarness(connection.Id, service, transformer, workOrders, api, time, watermarks);
        }
    }

    /// <summary>Hermetische GitHub-API mit einem Repository, einem Issue, einem Pull Request
    /// und je einem Kommentar auf Issue und Pull Request.</summary>
    private sealed class FakeGitHubApi : HttpMessageHandler
    {
        public bool FailComments { get; set; }
        public bool RateLimitComments { get; set; }
        public bool PaginateComments { get; set; }
        public List<string> RequestedPathsAndQueries { get; } = [];
        public bool IncludePreLinkIssue { get; set; }
        public List<string> AdditionalIssueComments { get; } = [];
        public string Issue17ResourceJson { get; set; } = DefaultIssue17Json;
        public string Issue17TimelineJson { get; set; } = "[]";
        public string PullRequest18TimelineJson { get; set; } = "[]";
        public string PullRequest18Detail { get; set; } = DefaultPullRequest18DetailJson;
        public string PullReviewCommentsJson { get; set; } = "[]";
        public string PullRequest18ReviewsJson { get; set; } = "[]";
        public string DependabotAlertsJson { get; set; } = "[]";
        public string WorkflowRunsJson { get; set; } = """{"total_count":0,"workflow_runs":[]}""";

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            RequestedPathsAndQueries.Add(path + request.RequestUri.Query);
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
                _ when path == "/repos/owner/repo/pulls/18" => Task.FromResult(Json(HttpStatusCode.OK, PullRequest18Detail)),
                _ when path == "/repos/owner/repo/pulls/18/reviews" => Task.FromResult(Json(HttpStatusCode.OK, PullRequest18ReviewsJson)),
                _ when path == "/repos/owner/repo/pulls/comments" => Task.FromResult(Json(HttpStatusCode.OK, PullReviewCommentsJson)),
                _ when path == "/repos/owner/repo/issues/comments" => Task.FromResult(CreateCommentsResponse(request)),
                _ when path == "/repos/owner/repo/issues/17" => Task.FromResult(Json(HttpStatusCode.OK, Issue17ResourceJson)),
                _ when path == "/repos/owner/repo/issues/18" => Task.FromResult(Json(HttpStatusCode.OK, Issue18AsPullJson)),
                _ when path == "/repos/owner/repo/issues/1/timeline" => Task.FromResult(Json(HttpStatusCode.OK, "[]")),
                _ when path == "/repos/owner/repo/issues/17/timeline" => Task.FromResult(Json(HttpStatusCode.OK, Issue17TimelineJson)),
                _ when path == "/repos/owner/repo/issues/18/timeline" => Task.FromResult(Json(HttpStatusCode.OK, PullRequest18TimelineJson)),
                _ when path == "/repos/owner/repo/dependabot/alerts" => Task.FromResult(Json(HttpStatusCode.OK, DependabotAlertsJson)),
                _ when path == "/repos/owner/repo/actions/runs" => Task.FromResult(Json(HttpStatusCode.OK, WorkflowRunsJson)),
                _ => Task.FromResult(Json(HttpStatusCode.NotFound, """{"message":"not found"}""")),
            };
        }

        private HttpResponseMessage CreateCommentsResponse(HttpRequestMessage request)
        {
            if (RateLimitComments)
            {
                var response = Json((HttpStatusCode)429, """{"message":"rate limited"}""");
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
                return response;
            }
            if (FailComments)
                return Json(HttpStatusCode.InternalServerError, """{"message":"simulated outage"}""");
            if (!PaginateComments)
                return Json(HttpStatusCode.OK, EffectiveCommentsJson);

            var page = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["page"];
            if (page != "1")
                return Json(HttpStatusCode.OK, "[]");
            var comments = Enumerable.Range(900, 100).Select(id => $$"""
                {
                  "id": {{id}},
                  "node_id": "IC_kwDOComment{{id}}",
                  "created_at": "2026-12-05T12:30:00Z",
                  "updated_at": "2026-12-05T12:30:00Z",
                  "body": "Kommentar {{id}}",
                  "html_url": "https://github.com/owner/repo/issues/17#issuecomment-{{id}}",
                  "issue_url": "https://api.github.com/repos/owner/repo/issues/17",
                  "user": { "id": 77, "node_id": "U_kwDOCommenter", "login": "commenter" }
                }
                """);
            return Json(HttpStatusCode.OK, "[" + string.Join(",", comments) + "]");
        }

        private string IssuesJson
        {
            get
            {
                var ancient = IncludePreLinkIssue ? "," + AncientIssueJson : string.Empty;
                return "[" + Issue17ResourceJson + ancient + "]";
            }
        }

        private string EffectiveCommentsJson
        {
            get
            {
                if (AdditionalIssueComments.Count == 0)
                    return CommentsJson;
                var inner = CommentsJson.Trim();
                inner = inner.Substring(1, inner.Length - 2);
                return "[" + inner + "," + string.Join(",", AdditionalIssueComments) + "]";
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

        private const string DefaultIssue17Json = """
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

        private const string DefaultPullRequest18DetailJson = """
            {
              "id": 9101,
              "node_id": "PR_kwDOPull18",
              "number": 18,
              "created_at": "2026-12-05T12:20:00Z",
              "updated_at": "2026-12-05T12:20:00Z",
              "body": "PR-Text",
              "html_url": "https://github.com/owner/repo/pull/18",
              "draft": false,
              "merged": false,
              "head": { "ref": "feature", "sha": "0123456789abcdef0123456789abcdef01234567" },
              "base": { "ref": "main", "sha": "fedcba9876543210fedcba9876543210fedcba98" },
              "user": { "id": 66, "node_id": "U_kwDOAuthor", "login": "author" }
            }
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
