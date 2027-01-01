using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>HTTP-End-to-End-Tests der Transformation signaturvalidierter GitHub-Webhooks
/// in persistente SCM-neutrale Arbeitsaufträge.</summary>
public sealed class GitHubWebhookWorkOrderEndpointTests
{
    private const long InstallationId = 424242;
    private const long RepositoryId = 777001;
    private const string RepositoryNodeId = "R_kwDOTestRepo";
    private static readonly DateTimeOffset Created = new(2026, 12, 5, 10, 15, 30, TimeSpan.Zero);

    /// <summary>Ein signierter issues.opened-POST erzeugt genau einen Pending-Auftrag,
    /// dessen ContentKey/EventKey dieselben Schlüsselfelder wie der Pull-Pfad verwenden.</summary>
    [Fact]
    public async Task IssueOpenedWebhookCreatesPendingWorkOrderWithPullCompatibleEventKey()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "workorder-secret";
        var connection = await CreateConnectionAsync(factory, 6101, secret, seedMapping: true, ct);
        var payload = Encoding.UTF8.GetBytes(IssueOpenedPayload());

        using var response = await client.SendAsync(CreateRequest(connection.Id, payload, secret, Guid.NewGuid().ToString("D"), "issues"), ct);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var order = await ReadOrdersAsync(factory, ct).ContinueWith(t => t.Result.Single(), ct);
        order.Status.Should().Be(ScmWorkOrderStatus.Pending);
        order.EventType.Should().Be("issues.opened");
        order.ProviderInstallationKey.Should().Be($"github-app/{connection.Id:N}/installation/{InstallationId}");
        order.DeduplicationKey.Should().Be(order.ProviderInstallationKey + "/" + order.EventKey);
        order.RepositoryId.Should().Be(RepositoryNodeId);
        order.NumericRepositoryId.Should().Be(RepositoryId.ToString());
        order.ReferenceKind.Should().Be("Issue");
        order.ReferenceNumber.Should().Be(17);
        order.ReferenceNodeId.Should().Be("I_kwDOTestIssue");
        order.AttemptCount.Should().Be(0);
        order.SourceDeliveryKey.Should().NotBeNullOrWhiteSpace();

        var storedObservation = JsonSerializer.Deserialize<ScmEventObservation>(order.EventJson, ScmWorkOrderStore.JsonOptions);
        storedObservation.Should().NotBeNull();
        storedObservation!.Body.Should().Be("Bitte umsetzen.");
        storedObservation.RemoteNodeId.Should().Be("I_kwDOTestIssue");
        storedObservation.LastEditedAt.Should().BeNull();

        var expectedKey = ExpectedEventKey(
            ScmReferenceKind.Issue,
            17,
            ScmContentKind.Description,
            "I_kwDOTestIssue",
            Created,
            "Bitte umsetzen.");
        order.EventKey.Should().Be(expectedKey);
        storedObservation.EventKey.Should().Be(expectedKey);
    }

    /// <summary>Ein Issue-Kommentar auf einem Pull Request und ein pull_request.opened-Webhooks
    /// erzeugen die korrekten Referenz- und Inhaltsarten; eine neue Delivery desselben fachlichen
    /// Ereignisses erzeugt keinen zweiten Auftrag.</summary>
    [Fact]
    public async Task PullRequestCommentAndPullRequestOpenedCreateCorrectOrdersAndBusinessDeduplicate()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "workorder-secret";
        var connection = await CreateConnectionAsync(factory, 6201, secret, seedMapping: true, ct);

        var commentPayload = Encoding.UTF8.GetBytes(IssueCommentOnPullRequestPayload());
        using var commentResponse = await client.SendAsync(
            CreateRequest(connection.Id, commentPayload, secret, Guid.NewGuid().ToString("D"), "issue_comment"), ct);
        commentResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);

        // Neue Delivery-Kennung, aber exakt dasselbe fachliche Inhaltsereignis.
        using var businessDuplicateResponse = await client.SendAsync(
            CreateRequest(connection.Id, commentPayload, secret, Guid.NewGuid().ToString("D"), "issue_comment"), ct);
        businessDuplicateResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var pullPayload = Encoding.UTF8.GetBytes(PullRequestOpenedPayload());
        using var pullResponse = await client.SendAsync(
            CreateRequest(connection.Id, pullPayload, secret, Guid.NewGuid().ToString("D"), "pull_request"), ct);
        pullResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var orders = await ReadOrdersAsync(factory, ct);
        orders.Should().HaveCount(2);
        var deliveries = await ReadDeliveryCountAsync(factory, ct);
        deliveries.Should().Be(3);

        var commentOrder = orders.Single(o => o.EventType == "issue_comment.created");
        commentOrder.ReferenceKind.Should().Be("PullRequest");
        commentOrder.ReferenceNumber.Should().Be(18);
        commentOrder.EventKey.Should().Be(ExpectedEventKey(
            ScmReferenceKind.PullRequest,
            18,
            ScmContentKind.IssueComment,
            "IC_kwDOTestComment",
            Created,
            "Kommentar mit Auftrag."));
        commentOrder.EventJson.Should().Contain("IssueComment");

        var pullOrder = orders.Single(o => o.EventType == "pull_request.opened");
        pullOrder.ReferenceKind.Should().Be("PullRequest");
        pullOrder.ReferenceNumber.Should().Be(18);
        pullOrder.EventKey.Should().Be(ExpectedEventKey(
            ScmReferenceKind.PullRequest,
            18,
            ScmContentKind.Description,
            "PR_kwDOTestPullRequest",
            Created,
            "Pull-Request-Text."));
    }

    /// <summary>Nicht unterstützte Aktionen werden nach durable Rohablage ohne Auftrag quittiert;
    /// eine unterstützte Payload ohne Installation↔Repository-Mapping wird nicht durable angenommen,
    /// damit GitHub sie nach dem späteren Abgleich erneut zustellen kann.</summary>
    [Fact]
    public async Task UnsupportedActionsAreStoredRawOnlyAndMissingMappingFailsBeforeDurableAcceptance()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "workorder-secret";
        var connection = await CreateConnectionAsync(factory, 6301, secret, seedMapping: true, ct);

        var unsupportedPayload = Encoding.UTF8.GetBytes(IssueOpenedPayload().Replace("\"opened\"", "\"edited\""));
        using var unsupportedResponse = await client.SendAsync(
            CreateRequest(connection.Id, unsupportedPayload, secret, Guid.NewGuid().ToString("D"), "issues"), ct);
        unsupportedResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await ReadDeliveryCountAsync(factory, ct)).Should().Be(1);
        (await ReadOrdersAsync(factory, ct)).Should().BeEmpty();

        var unmapped = await CreateConnectionAsync(factory, 6302, secret, seedMapping: false, ct);
        var supportedPayload = Encoding.UTF8.GetBytes(IssueOpenedPayload());
        using var unmappedResponse = await client.SendAsync(
            CreateRequest(unmapped.Id, supportedPayload, secret, Guid.NewGuid().ToString("D"), "issues"), ct);
        unmappedResponse.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await ReadDeliveryCountAsync(factory, ct)).Should().Be(1);
        (await ReadOrdersAsync(factory, ct)).Should().BeEmpty();
    }

    private static string ExpectedEventKey(
        ScmReferenceKind referenceKind,
        int number,
        ScmContentKind contentKind,
        string contentNodeId,
        DateTimeOffset created,
        string body)
    {
        var repository = new ScmEventRepository(
            "Softwareschmiede.GitHub",
            "github.com",
            RepositoryNodeId,
            "owner",
            "repo",
            "O_kwDOOwner",
            InstallationId.ToString(),
            "github-app",
            CanWrite: false,
            NumericRepositoryId: RepositoryId.ToString());
        var observation = new ScmEventObservation(
            new ScmEventReference(repository, referenceKind, number),
            contentKind,
            contentNodeId,
            null,
            created,
            created,
            null,
            null,
            null,
            null,
            null,
            body,
            "https://github.com/unused",
            DateTimeOffset.MinValue);
        return observation.EventKey;
    }

    private static async Task<GitHubAppConnectionSummary> CreateConnectionAsync(
        StatusWebApplicationFactory factory,
        long appId,
        string webhookSecret,
        bool seedMapping,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<GitHubAppConnectionService>();
        var summary = await service.CreateAsync(
            new GitHubAppConnectionInput(
                $"Test-App {appId}",
                appId,
                TestRsaKey.CreatePrivateKeyPem(),
                webhookSecret),
            cancellationToken);
        if (!seedMapping)
            return summary;

        var store = scope.ServiceProvider.GetRequiredService<GitHubAppInstallationStore>();
        await store.UpsertInstallationAsync(summary.Id, InstallationId, "owner", "Organization", cancellationToken);
        await store.AddRepositoriesAsync(
            summary.Id,
            InstallationId,
            [new GitHubInstallationRepositoryInfo(RepositoryId, "owner/repo")],
            cancellationToken);
        return summary;
    }

    private static async Task<List<ScmWorkOrder>> ReadOrdersAsync(
        StatusWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        return await db.ScmWorkOrders.AsNoTracking().OrderBy(o => o.CreatedUtc).ToListAsync(cancellationToken);
    }

    private static async Task<int> ReadDeliveryCountAsync(
        StatusWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        return await db.GitHubWebhookDeliveries.CountAsync(cancellationToken);
    }

    private static HttpRequestMessage CreateRequest(
        Guid connectionId,
        byte[] payload,
        string secret,
        string deliveryId,
        string eventType)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/github-apps/{connectionId}/webhook")
        {
            Content = new ByteArrayContent(payload),
        };
        request.Headers.Add("X-GitHub-Delivery", deliveryId);
        request.Headers.Add("X-GitHub-Event", eventType);
        request.Headers.Add("X-Hub-Signature-256", "sha256=" + Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload)).ToLowerInvariant());
        return request;
    }

    private static string RepositoryAndInstallationJson() => """
        ,
        "repository": {
          "id": 777001,
          "node_id": "R_kwDOTestRepo",
          "name": "repo",
          "full_name": "owner/repo",
          "owner": { "id": 44, "node_id": "O_kwDOOwner", "login": "owner" }
        },
        "installation": { "id": 424242 }
        """;

    private static string IssueOpenedPayload() => """
        {
          "action": "opened",
          "issue": {
            "id": 991,
            "node_id": "I_kwDOTestIssue",
            "number": 17,
            "title": "Issue",
            "body": "Bitte umsetzen.",
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "html_url": "https://github.com/owner/repo/issues/17",
            "user": { "id": 55, "node_id": "U_kwDOAuthor", "login": "author" }
          }
        """ + RepositoryAndInstallationJson() + "\n}";

    private static string IssueCommentOnPullRequestPayload() => """
        {
          "action": "created",
          "issue": {
            "id": 992,
            "node_id": "I_kwDOTestPullIssue",
            "number": 18,
            "pull_request": { "url": "https://api.github.com/repos/owner/repo/pulls/18" }
          },
          "comment": {
            "id": 881,
            "node_id": "IC_kwDOTestComment",
            "body": "Kommentar mit Auftrag.",
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "html_url": "https://github.com/owner/repo/pull/18#issuecomment-881",
            "user": { "id": 56, "node_id": "U_kwDOCommenter", "login": "commenter" }
          }
        """ + RepositoryAndInstallationJson() + "\n}";

    private static string PullRequestOpenedPayload() => """
        {
          "action": "opened",
          "pull_request": {
            "id": 993,
            "node_id": "PR_kwDOTestPullRequest",
            "number": 18,
            "title": "PR",
            "body": "Pull-Request-Text.",
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "html_url": "https://github.com/owner/repo/pull/18",
            "user": { "id": 57, "node_id": "U_kwDOPrAuthor", "login": "pr-author" }
          }
        """ + RepositoryAndInstallationJson() + "\n}";
}
