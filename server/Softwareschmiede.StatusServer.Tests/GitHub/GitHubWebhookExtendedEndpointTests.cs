using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>HTTP-End-to-End-Nachweise der erweiterten Ereignisarten, Payloadgrenze und Vertragsfilterung.</summary>
public sealed class GitHubWebhookExtendedEndpointTests
{
    private const long InstallationId = 424242;
    private const long RepositoryId = 777001;

    /// <summary>Ein signierter Workflow-Run-Webhook erzeugt einen Auftrag, dessen normalisiertes
    /// Ereignis über den produktiven App-Pullclient deserialisierbar ist. Alte Clients ohne
    /// Fähigkeitsdeklaration sehen nur die drei bisherigen Kombinationen.</summary>
    [Fact]
    public async Task ExtendedWebhookReachesAppPullClientWhileLegacyFilteredViewStaysCompatible()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var webhookClient = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "extended-secret";
        var connection = await CreateConnectionAsync(factory, 7101, secret, ct);

        using var issueResponse = await webhookClient.SendAsync(CreateRequest(
            connection.Id, Bytes(IssueOpenedPayload()), secret, Guid.NewGuid().ToString("D"), "issues"), ct);
        using var workflowResponse = await webhookClient.SendAsync(CreateRequest(
            connection.Id, Bytes(WorkflowRunPayload("failure")), secret, Guid.NewGuid().ToString("D"), "workflow_run"), ct);
        issueResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        workflowResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await ReadOrdersAsync(factory, ct)).Should().HaveCount(2);

        var (client, token) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(factory);
        using (client)
        {
            using var legacyResponse = await client.GetAsync(
                ScmWorkOrderEndpointTestHelpers.BaseRoute + "/pending?maxCount=20", ct);
            legacyResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var legacyPayload = await legacyResponse.Content.ReadFromJsonAsync<ScmWorkOrderPendingResponse>(ct);
            legacyPayload.Should().NotBeNull();
            legacyPayload!.Orders.Should().ContainSingle(o => o.EventType == "issues.opened");
            legacyPayload.Orders.Should().NotContain(o => o.EventType == "workflow_run.completed");

            var pullClient = new ScmWorkOrderPullClient(client);
            var appPayload = await pullClient.GetPendingAsync(
                new Uri(client.BaseAddress!, ScmWorkOrderEndpointTestHelpers.BaseRoute.TrimStart('/') + "/"),
                token,
                20,
                ct);
            appPayload.ProtocolVersion.Should().Be(ScmWorkOrderPullProtocolVersion.Current);
            appPayload.Orders.Should().HaveCount(2);
            var workflow = appPayload.Orders.Single(o => o.EventType == "workflow_run.completed");
            workflow.Event.Reference.Kind.Should().Be(ScmReferenceKind.WorkflowRun);
            workflow.Event.ContentKind.Should().Be(ScmContentKind.State);
            var normalized = workflow.Event.NormalizedEvent;
            normalized.Should().NotBeNull();
            normalized!.EventContractVersion.Should().Be(ScmNormalizedEventContractVersion.Current);
            normalized.Kind.Should().Be(ScmNormalizedEventKinds.WorkflowRunFailed);
            normalized.DeliveryId.Should().NotBeNullOrWhiteSpace();
            normalized.Sender.NodeId.Should().Be("U_kwDOSender");
            normalized.RawPayload.Should().Contain("workflow_run");
            normalized.WorkflowRun!.RunAttempt.Should().Be(3);
            normalized.EventKey.Should().Contain("/987654321/3/");
            workflow.ServerSequence.Should().BePositive();
            normalized.ServerSequence.Should().Be(workflow.ServerSequence);
        }
    }

    /// <summary>Alle 13 logischen Ereignistypen inklusive der verbindlichen Varianten werden
    /// als signierte Webhooks durable abgelegt und erreichen den produktiven App-Pull-Vertrag
    /// mit normalisiertem Kind, Diskriminator und Mindest-Vertragsdaten.</summary>
    [Fact]
    public async Task AllLogicalEventTypesReachAppPullContractWithVariantsAndDurablePayloads()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var webhookClient = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "all-events-secret";
        var connection = await CreateConnectionAsync(factory, 7151, secret, ct);
        var cases = new (string WebhookEvent, string Payload)[]
        {
            ("issues", IssueOpenedPayload()),
            ("issue_comment", GitHubWebhookEventTransformerExpandedTests.IssueCommentOnIssuePayload()),
            ("pull_request", GitHubWebhookEventTransformerExpandedTests.PullRequestOpenedPayload()),
            ("issue_comment", GitHubWebhookEventTransformerExpandedTests.IssueCommentOnPullRequestPayload()),
            ("pull_request_review_comment", GitHubWebhookEventTransformerExpandedTests.ReviewCommentPayload()),
            ("pull_request_review", GitHubWebhookEventTransformerExpandedTests.ReviewPayload("Review-Kommentar")),
            ("issues", GitHubWebhookEventTransformerExpandedTests.IssueStatePayload("assigned")),
            ("pull_request", GitHubWebhookEventTransformerExpandedTests.PullRequestStatePayload("assigned", merged: false)),
            ("pull_request", GitHubWebhookEventTransformerExpandedTests.PullRequestStatePayload("review_requested", merged: false)),
            ("issues", GitHubWebhookEventTransformerExpandedTests.IssueStatePayload("closed")),
            ("pull_request", GitHubWebhookEventTransformerExpandedTests.PullRequestStatePayload("closed", merged: true)),
            ("pull_request", GitHubWebhookEventTransformerExpandedTests.PullRequestStatePayload("closed", merged: false)),
            ("issues", GitHubWebhookEventTransformerExpandedTests.IssueStatePayload("reopened")),
            ("dependabot_alert", GitHubWebhookEventTransformerExpandedTests.DependabotPayload("created")),
            ("dependabot_alert", GitHubWebhookEventTransformerExpandedTests.DependabotPayload("reintroduced")),
            ("dependabot_alert", GitHubWebhookEventTransformerExpandedTests.DependabotPayload("auto_reopened")),
            ("dependabot_alert", GitHubWebhookEventTransformerExpandedTests.DependabotPayload("fixed")),
            ("dependabot_alert", GitHubWebhookEventTransformerExpandedTests.DependabotPayload("dismissed")),
            ("dependabot_alert", GitHubWebhookEventTransformerExpandedTests.DependabotPayload("auto_dismissed")),
            ("dependabot_alert", GitHubWebhookEventTransformerExpandedTests.DependabotPayload("withdrawn")),
            ("workflow_run", GitHubWebhookEventTransformerExpandedTests.WorkflowRunPayload("failure")),
            ("workflow_run", GitHubWebhookEventTransformerExpandedTests.WorkflowRunPayload("timed_out")),
            ("workflow_run", GitHubWebhookEventTransformerExpandedTests.WorkflowRunPayload("startup_failure")),
            ("workflow_run", GitHubWebhookEventTransformerExpandedTests.WorkflowRunPayload("action_required")),
        };

        foreach (var (webhookEvent, payloadText) in cases)
        {
            using var response = await webhookClient.SendAsync(CreateRequest(
                connection.Id, Bytes(payloadText), secret, Guid.NewGuid().ToString("D"), webhookEvent), ct);
            response.StatusCode.Should().Be(HttpStatusCode.Accepted, webhookEvent + ": " + payloadText[..Math.Min(120, payloadText.Length)]);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
            (await db.GitHubWebhookDeliveries.CountAsync(ct)).Should().Be(cases.Length);
            (await db.ScmWorkOrders.CountAsync(ct)).Should().Be(cases.Length);
        }

        var (client, token) = await ScmWorkOrderEndpointTestHelpers.CreateAuthorizedClientAsync(factory);
        using (client)
        {
            var payload = await new ScmWorkOrderPullClient(client).GetPendingAsync(
                new Uri(client.BaseAddress!, ScmWorkOrderEndpointTestHelpers.BaseRoute.TrimStart('/') + "/"),
                token,
                50,
                ct);
            payload.Orders.Should().HaveCount(cases.Length);
            var normalizedEvents = payload.Orders.Select(order => order.Event.NormalizedEvent).ToArray();
            normalizedEvents.Should().OnlyContain(normalized => normalized != null);
            payload.Orders.Should().OnlyContain(order =>
                order.ServerSequence > 0
                && order.Event.NormalizedEvent!.ServerSequence == order.ServerSequence);
            normalizedEvents.Select(normalized => normalized!.Kind).Distinct().Should().BeEquivalentTo(
                [
                    ScmNormalizedEventKinds.IssueOpened,
                    ScmNormalizedEventKinds.IssueCommentAdded,
                    ScmNormalizedEventKinds.PullRequestOpened,
                    ScmNormalizedEventKinds.PullRequestCommentAdded,
                    ScmNormalizedEventKinds.IssueAssigned,
                    ScmNormalizedEventKinds.PullRequestAssigned,
                    ScmNormalizedEventKinds.PullRequestReviewRequested,
                    ScmNormalizedEventKinds.IssueClosed,
                    ScmNormalizedEventKinds.PullRequestClosed,
                    ScmNormalizedEventKinds.IssueReopened,
                    ScmNormalizedEventKinds.SecurityVulnerabilityOpened,
                    ScmNormalizedEventKinds.SecurityVulnerabilityClosed,
                    ScmNormalizedEventKinds.WorkflowRunFailed,
                ]);
            normalizedEvents.Where(normalized => normalized!.Kind == ScmNormalizedEventKinds.PullRequestCommentAdded)
                .Select(normalized => normalized!.CommentForm).Should().BeEquivalentTo(["issueComment", "reviewComment", "review"]);
            normalizedEvents.Where(normalized => normalized!.Kind == ScmNormalizedEventKinds.PullRequestClosed)
                .Select(normalized => normalized!.Merged).Should().BeEquivalentTo([true, false]);
            normalizedEvents.Where(normalized => normalized!.Kind == ScmNormalizedEventKinds.SecurityVulnerabilityOpened)
                .Select(normalized => normalized!.EventType).Should().BeEquivalentTo(
                    ["dependabot_alert.created", "dependabot_alert.reintroduced", "dependabot_alert.auto_reopened"]);
            normalizedEvents.Where(normalized => normalized!.Kind == ScmNormalizedEventKinds.SecurityVulnerabilityClosed)
                .Select(normalized => normalized!.CloseReason).Should().BeEquivalentTo(
                    ["fixed", "dismissed", "auto_dismissed", "withdrawn"]);
            normalizedEvents.Where(normalized => normalized!.Kind == ScmNormalizedEventKinds.WorkflowRunFailed)
                .Select(normalized => normalized!.Conclusion).Should().BeEquivalentTo(
                    ["failure", "timed_out", "startup_failure", "action_required"]);
            normalizedEvents.Should().OnlyContain(normalized =>
                normalized!.EventContractVersion == ScmNormalizedEventContractVersion.Current
                && normalized.Sender.NodeId == "U_kwDOSender"
                && normalized.Repository.DefaultBranch == "main"
                && normalized.InstallationId == "424242"
                && !string.IsNullOrWhiteSpace(normalized.RawPayload)
                && normalized.RawPayloadSha256.Length == 64);
        }
    }

    /// <summary>Die 256-KiB-Grenze gilt für durable Ablage und normalisierten Transport; der Hash
    /// wird vor der Trunkierung über die vollständige Originalpayload gebildet.</summary>
    [Fact]
    public async Task OversizeWebhookPayloadIsStoredAndTransportedTruncatedWithOriginalHash()
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "oversize-secret";
        var connection = await CreateConnectionAsync(factory, 7201, secret, ct);
        var largeBody = new string('x', GitHubWebhookPayloadLimits.MaximumRawPayloadBytes);
        var payloadText = IssueOpenedPayload().Replace("Bitte umsetzen.", largeBody);
        var payload = Bytes(payloadText);
        payload.Length.Should().BeGreaterThan(GitHubWebhookPayloadLimits.MaximumRawPayloadBytes);

        using var response = await client.SendAsync(CreateRequest(
            connection.Id, payload, secret, Guid.NewGuid().ToString("D"), "issues"), ct);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var delivery = await ReadDeliveryAsync(factory, ct);
        delivery.RawPayload.Should().HaveCount(GitHubWebhookPayloadLimits.MaximumRawPayloadBytes);
        delivery.RawPayloadTruncated.Should().BeTrue();
        delivery.PayloadSha256.Should().Be(GitHubWebhookPayloadLimits.CreateOriginalSha256(payload));

        var order = (await ReadOrdersAsync(factory, ct)).Should().ContainSingle().Subject;
        var observation = System.Text.Json.JsonSerializer.Deserialize<ScmEventObservation>(order.EventJson, ScmWorkOrderStore.JsonOptions);
        observation.Should().NotBeNull();
        observation!.NormalizedEvent.Should().NotBeNull();
        observation.NormalizedEvent!.RawPayloadTruncated.Should().BeTrue();
        observation.NormalizedEvent.RawPayloadSha256.Should().Be(delivery.PayloadSha256);
        Encoding.UTF8.GetByteCount(observation.NormalizedEvent.RawPayload).Should().BeLessThanOrEqualTo(GitHubWebhookPayloadLimits.MaximumRawPayloadBytes);
    }

    /// <summary>check_run-/check_suite-Webhooks bleiben durable Rohbelege, erzeugen aber v1 keinen Auftrag.</summary>
    [Theory]
    [InlineData("check_run")]
    [InlineData("check_suite")]
    public async Task CheckEventsAreStoredRawOnly(string eventType)
    {
        await using var factory = new StatusWebApplicationFactory();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        const string secret = "check-secret";
        var connection = await CreateConnectionAsync(factory, 7301, secret, ct);
        var payload = Bytes("{\"action\":\"completed\"" + RepositoryAndInstallationJson() + "\n}");

        using var response = await client.SendAsync(CreateRequest(
            connection.Id, payload, secret, Guid.NewGuid().ToString("D"), eventType), ct);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var delivery = await ReadDeliveryAsync(factory, ct);
        delivery.EventType.Should().Be(eventType);
        delivery.RawPayloadTruncated.Should().BeFalse();
        (await ReadOrdersAsync(factory, ct)).Should().BeEmpty();
    }

    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);

    private static async Task<GitHubAppConnectionSummary> CreateConnectionAsync(
        StatusWebApplicationFactory factory,
        long appId,
        string webhookSecret,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<GitHubAppConnectionService>();
        var summary = await service.CreateAsync(
            new GitHubAppConnectionInput($"Test-App {appId}", appId, TestRsaKey.CreatePrivateKeyPem(), webhookSecret),
            cancellationToken);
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

    private static async Task<GitHubWebhookDelivery> ReadDeliveryAsync(
        StatusWebApplicationFactory factory,
        CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StatusServerDbContext>();
        return await db.GitHubWebhookDeliveries.AsNoTracking().SingleAsync(cancellationToken);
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
          "default_branch": "main",
          "owner": { "id": 44, "node_id": "O_kwDOOwner", "login": "owner", "type": "Organization" }
        },
        "installation": { "id": 424242 },
        "sender": { "id": 88, "node_id": "U_kwDOSender", "login": "octo", "type": "User" }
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

    private static string WorkflowRunPayload(string conclusion) => """
        {
          "action": "completed",
          "workflow_run": {
            "id": 987654321,
            "name": "CI",
            "run_number": 77,
            "run_attempt": 3,
            "html_url": "https://github.com/owner/repo/actions/runs/987654321",
            "conclusion": "%CONCLUSION%",
            "event": "pull_request",
            "head_branch": "staging",
            "head_sha": "4444444444444444444444444444444444444444",
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "actor": { "id": 70, "node_id": "U_kwDOActionsBot", "login": "github-actions[bot]", "type": "Bot" },
            "pull_requests": []
          }
        """.Replace("%CONCLUSION%", conclusion) + RepositoryAndInstallationJson() + "\n}";
}
