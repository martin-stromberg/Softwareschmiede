using System.Text;
using FluentAssertions;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>Verbindliche Mapping- und Mindestdatenvertragstests der erweiterten GitHub-Ereignisse.</summary>
public sealed class GitHubWebhookEventTransformerExpandedTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Occurred = new(2026, 12, 5, 10, 15, 30, TimeSpan.Zero);

    /// <summary>Die drei technischen Formen des einen logischen Pull-Request-Kommentartyps werden
    /// unterschieden; eine leere Review ist verbindlich kein Kommentarereignis.</summary>
    [Fact]
    public async Task PullRequestCommentFormsAreNormalizedWithDistinctCommentForm()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, ct);

        var conversation = await TransformAsync(transformer, connectionId, "issue_comment", IssueCommentOnPullRequestPayload(), "delivery-c", ct);
        var inline = await TransformAsync(transformer, connectionId, "pull_request_review_comment", ReviewCommentPayload(), "delivery-i", ct);
        var review = await TransformAsync(transformer, connectionId, "pull_request_review", ReviewPayload("Review-Kommentar"), "delivery-r", ct);
        var emptyReview = await transformer.TransformAsync(connectionId, "pull_request_review", Bytes(ReviewPayload("")), "delivery-empty", ct);

        conversation.Kind.Should().Be(ScmNormalizedEventKinds.PullRequestCommentAdded);
        conversation.CommentForm.Should().Be("issueComment");
        inline.Kind.Should().Be(ScmNormalizedEventKinds.PullRequestCommentAdded);
        inline.CommentForm.Should().Be("reviewComment");
        review.Kind.Should().Be(ScmNormalizedEventKinds.PullRequestCommentAdded);
        review.CommentForm.Should().Be("review");
        review.PullRequest!.HeadRef.Should().Be("feature/x");
        review.PullRequest.HeadSha.Should().Be("1111111111111111111111111111111111111111");
        review.PullRequest.BaseRef.Should().Be("main");
        review.PullRequest.BaseSha.Should().Be("2222222222222222222222222222222222222222");
        emptyReview.IsSupported.Should().BeFalse();
    }

    /// <summary>Issue- und Pull-Request-Zuweisungen sowie Reviewer-Anforderungen transportieren
    /// die verbindlichen Akteure und Zustandsereignisse ohne Text.</summary>
    [Fact]
    public async Task AssignmentAndReviewRequestEventsAreNormalizedStateEvents()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, ct);

        var issueAssigned = await TransformAsync(transformer, connectionId, "issues", IssueStatePayload("assigned"), "delivery-ia", ct);
        var prAssigned = await TransformAsync(transformer, connectionId, "pull_request", PullRequestStatePayload("assigned", merged: false), "delivery-pa", ct);
        var reviewRequested = await TransformAsync(transformer, connectionId, "pull_request", PullRequestStatePayload("review_requested", merged: false), "delivery-rr", ct);

        issueAssigned.Kind.Should().Be(ScmNormalizedEventKinds.IssueAssigned);
        issueAssigned.Assignee!.Login.Should().Be("assignee");
        prAssigned.Kind.Should().Be(ScmNormalizedEventKinds.PullRequestAssigned);
        prAssigned.Assignee!.NodeId.Should().Be("U_kwDOAssignee");
        reviewRequested.Kind.Should().Be(ScmNormalizedEventKinds.PullRequestReviewRequested);
        reviewRequested.RequestedReviewer!.Login.Should().Be("reviewer");
        reviewRequested.RequestedTeam!.Login.Should().Be("maintainers");
        reviewRequested.RequestedTeam.Type.Should().Be("Team");
        foreach (var normalized in new[] { issueAssigned, prAssigned, reviewRequested })
        {
            normalized.Body.Should().BeNull();
            normalized.Reference.Kind.Should().BeOneOf("Issue", "PullRequest");
        }
    }

    /// <summary>Issue- und Pull-Request-Zustandsübergänge sind vollständig unterscheidbar;
    /// der eine PR-close-Typ trägt merged in beiden verbindlichen Ausprägungen.</summary>
    [Fact]
    public async Task CloseAndReopenEventsCarryRequiredDiscriminators()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, ct);

        var issueClosed = await TransformAsync(transformer, connectionId, "issues", IssueStatePayload("closed"), "delivery-ic", ct);
        var issueReopened = await TransformAsync(transformer, connectionId, "issues", IssueStatePayload("reopened"), "delivery-ir", ct);
        var merged = await TransformAsync(transformer, connectionId, "pull_request", PullRequestStatePayload("closed", merged: true), "delivery-pm", ct);
        var unmerged = await TransformAsync(transformer, connectionId, "pull_request", PullRequestStatePayload("closed", merged: false), "delivery-pu", ct);

        issueClosed.Kind.Should().Be(ScmNormalizedEventKinds.IssueClosed);
        issueClosed.CloseReason.Should().Be("completed");
        issueReopened.Kind.Should().Be(ScmNormalizedEventKinds.IssueReopened);
        merged.Kind.Should().Be(ScmNormalizedEventKinds.PullRequestClosed);
        merged.Merged.Should().BeTrue();
        merged.PullRequest!.MergedAt.Should().NotBeNull();
        merged.PullRequest.MergeCommitSha.Should().Be("3333333333333333333333333333333333333333");
        unmerged.Kind.Should().Be(ScmNormalizedEventKinds.PullRequestClosed);
        unmerged.Merged.Should().BeFalse();
        unmerged.EventKey.Should().NotBe(merged.EventKey);
    }

    /// <summary>Dependabot-Alerts werden als einzige v1-alertClass mit allen Advisory-, Paket-,
    /// Manifest- und Patchfeldern sowie den Wiedereröffnungsklassen normalisiert.</summary>
    [Theory]
    [InlineData("created")]
    [InlineData("reintroduced")]
    [InlineData("auto_reopened")]
    public async Task DependabotOpenedVariantsCarrySecurityContract(string action)
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, ct);

        var normalized = await TransformAsync(transformer, connectionId, "dependabot_alert", DependabotPayload(action), "delivery-" + action, ct);

        normalized.Kind.Should().Be(ScmNormalizedEventKinds.SecurityVulnerabilityOpened);
        normalized.AlertClass.Should().Be("dependabot");
        normalized.CloseReason.Should().BeNull();
        normalized.Reference.Kind.Should().Be("SecurityAlert");
        normalized.SecurityAlert!.PackageEcosystem.Should().Be("nuget");
        normalized.SecurityAlert.PackageName.Should().Be("Example.Package");
        normalized.SecurityAlert.ManifestPath.Should().Be("src/Project.csproj");
        normalized.SecurityAlert.GhsaId.Should().Be("GHSA-xxxx-yyyy-zzzz");
        normalized.SecurityAlert.CveId.Should().Be("CVE-2026-0001");
        normalized.SecurityAlert.Severity.Should().Be("high");
        normalized.SecurityAlert.Summary.Should().Be("Verwundbare Abhängigkeit");
        normalized.SecurityAlert.VulnerableVersionRange.Should().Be("< 2.0.0");
        normalized.SecurityAlert.FirstPatchedVersion.Should().Be("2.0.0");
    }

    /// <summary>Alle vier Dependabot-Schließaktionen bleiben über closeReason unterscheidbar;
    /// dismissal-spezifische Felder werden übernommen.</summary>
    [Theory]
    [InlineData("fixed")]
    [InlineData("dismissed")]
    [InlineData("auto_dismissed")]
    [InlineData("withdrawn")]
    public async Task DependabotCloseVariantsCarryDistinctCloseReason(string action)
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, ct);

        var normalized = await TransformAsync(transformer, connectionId, "dependabot_alert", DependabotPayload(action), "delivery-close-" + action, ct);

        normalized.Kind.Should().Be(ScmNormalizedEventKinds.SecurityVulnerabilityClosed);
        normalized.CloseReason.Should().Be(action);
        normalized.AlertClass.Should().Be("dependabot");
        if (action is "dismissed")
        {
            normalized.DismissedBy!.Login.Should().Be("maintainer");
            normalized.SecurityAlert!.DismissedReason.Should().Be("tolerable_risk");
            normalized.SecurityAlert.DismissedComment.Should().Be("Risiko akzeptiert");
        }
    }

    /// <summary>Alle vier relevanten Workflow-Conclusions werden normalisiert; run id und
    /// run_attempt sind sichtbarer Teil des EventKeys und Branch/SHA/Auslöser/PR-Bezüge bleiben erhalten.</summary>
    [Theory]
    [InlineData("failure")]
    [InlineData("timed_out")]
    [InlineData("startup_failure")]
    [InlineData("action_required")]
    public async Task WorkflowRunFailureConclusionsCarryWorkflowContract(string conclusion)
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, ct);

        var normalized = await TransformAsync(transformer, connectionId, "workflow_run", WorkflowRunPayload(conclusion), "delivery-wf-" + conclusion, ct);

        normalized.Kind.Should().Be(ScmNormalizedEventKinds.WorkflowRunFailed);
        normalized.Conclusion.Should().Be(conclusion);
        normalized.Reference.Kind.Should().Be("WorkflowRun");
        normalized.EventKey.Should().Contain("/987654321/");
        normalized.EventKey.Should().Contain("/3/");
        normalized.WorkflowRun!.RunId.Should().Be(987654321);
        normalized.WorkflowRun.RunNumber.Should().Be(77);
        normalized.WorkflowRun.RunAttempt.Should().Be(3);
        normalized.WorkflowRun.HeadBranch.Should().Be("staging");
        normalized.WorkflowRun.HeadSha.Should().Be("4444444444444444444444444444444444444444");
        normalized.WorkflowRun.TriggerEvent.Should().Be("pull_request");
        normalized.WorkflowRun.PreviousAttemptUrl.Should().Contain("/attempts/2");
        normalized.WorkflowRun.PullRequests.Should().ContainSingle(x => x.Number == 18 && x.HeadRef == "feature/x");
        normalized.Actor!.Login.Should().Be("github-actions[bot]");
    }

    /// <summary>Die 256-KiB-Trunkierung endet an einer UTF-8-Zeichengrenze, damit auch die
    /// transportierte Textform die Grenze einhält und keine Ersatzzeichen erzeugt.</summary>
    [Fact]
    public void PayloadTruncationEndsAtUtf8CharacterBoundary()
    {
        var payload = Enumerable.Repeat((byte)'a', GitHubWebhookPayloadLimits.MaximumRawPayloadBytes + 1).ToArray();
        payload[GitHubWebhookPayloadLimits.MaximumRawPayloadBytes - 2] = 0xE2;
        payload[GitHubWebhookPayloadLimits.MaximumRawPayloadBytes - 1] = 0x82;
        payload[GitHubWebhookPayloadLimits.MaximumRawPayloadBytes] = 0xAC;

        var truncated = GitHubWebhookPayloadLimits.TruncateForStorage(payload);
        var transport = GitHubWebhookPayloadLimits.ToTransportString(truncated);

        truncated.Length.Should().BeLessThanOrEqualTo(GitHubWebhookPayloadLimits.MaximumRawPayloadBytes);
        Encoding.UTF8.GetByteCount(transport).Should().BeLessThanOrEqualTo(GitHubWebhookPayloadLimits.MaximumRawPayloadBytes);
        transport.Should().NotContain("\uFFFD");
    }

    /// <summary>check_run und check_suite bleiben v1 bewusst ohne normalisiertes Ereignis.</summary>
    [Theory]
    [InlineData("check_run")]
    [InlineData("check_suite")]
    public async Task CheckEventsRemainUnsupported(string eventType)
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, ct);

        var result = await transformer.TransformAsync(connectionId, eventType, Bytes("{\"action\":\"completed\"" + RepositoryAndInstallationJson() + "\n}"), "delivery-check", ct);

        result.IsSupported.Should().BeFalse();
    }

    private static async Task<ScmNormalizedEvent> TransformAsync(
        GitHubWebhookEventTransformer transformer,
        Guid connectionId,
        string eventType,
        string payload,
        string deliveryId,
        CancellationToken ct)
    {
        var result = await transformer.TransformAsync(connectionId, eventType, Bytes(payload), deliveryId, ct);
        result.IsSupported.Should().BeTrue();
        var normalized = result.WorkOrder!.Observation.NormalizedEvent;
        normalized.Should().NotBeNull();
        normalized!.EventContractVersion.Should().Be(ScmNormalizedEventContractVersion.Current);
        normalized.DeliveryId.Should().Be(deliveryId);
        normalized.EventType.Should().Be(result.WorkOrder.EventType);
        normalized.EventKey.Should().Be(result.WorkOrder.Observation.EventKey);
        normalized.Repository.NodeId.Should().Be("R_kwDOTestRepo");
        normalized.Repository.NumericId.Should().Be("777001");
        normalized.Repository.FullName.Should().Be("owner/repo");
        normalized.Repository.DefaultBranch.Should().Be("main");
        normalized.Repository.Owner.NodeId.Should().Be("O_kwDOOwner");
        normalized.Repository.Owner.Type.Should().Be("Organization");
        normalized.InstallationId.Should().Be("424242");
        normalized.Sender.NodeId.Should().Be("U_kwDOSender");
        normalized.Sender.NumericId.Should().Be("88");
        normalized.RawPayload.Should().NotBeNullOrWhiteSpace();
        normalized.RawPayloadSha256.Should().HaveLength(64);
        normalized.RawPayloadTruncated.Should().BeFalse();
        return normalized;
    }

    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);

    private static async Task<(Guid ConnectionId, GitHubWebhookEventTransformer Transformer)> CreateTransformerAsync(
        StatusServerTestDb testDb,
        CancellationToken cancellationToken)
    {
        var connection = new GitHubAppConnection
        {
            Id = Guid.NewGuid(),
            Name = "Transformer-Test-App",
            AppId = 9901,
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow,
        };
        testDb.Context.GitHubAppConnections.Add(connection);
        await testDb.Context.SaveChangesAsync(cancellationToken);
        var store = new GitHubAppInstallationStore(testDb.Context, new MutableTimeProvider(Now));
        await store.UpsertInstallationAsync(connection.Id, 424242, "owner", "Organization", cancellationToken);
        await store.AddRepositoriesAsync(
            connection.Id,
            424242,
            [new GitHubInstallationRepositoryInfo(777001, "owner/repo")],
            cancellationToken);
        return (connection.Id, new GitHubWebhookEventTransformer(store, new MutableTimeProvider(Now)));
    }

    internal static string RepositoryAndInstallationJson() => """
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

    internal static string IssueStatePayload(string action) => """
        {
          "action": "%ACTION%",
          "issue": {
            "id": 991,
            "node_id": "I_kwDOTestIssue",
            "number": 17,
            "title": "Issue",
            "state_reason": "completed",
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "html_url": "https://github.com/owner/repo/issues/17",
            "user": { "id": 55, "node_id": "U_kwDOAuthor", "login": "author" },
            "assignee": { "id": 66, "node_id": "U_kwDOAssignee", "login": "assignee", "type": "User" }
          },
          "assignee": { "id": 66, "node_id": "U_kwDOAssignee", "login": "assignee", "type": "User" }
        """.Replace("%ACTION%", action) + RepositoryAndInstallationJson() + "\n}";

    internal static string PullRequestStatePayload(string action, bool merged) => """
        {
          "action": "%ACTION%",
          "pull_request": %PR%,
          "assignee": { "id": 66, "node_id": "U_kwDOAssignee", "login": "assignee", "type": "User" },
          "requested_reviewer": { "id": 67, "node_id": "U_kwDOReviewer", "login": "reviewer", "type": "User" },
          "requested_team": { "id": 68, "node_id": "T_kwDOTeam", "slug": "maintainers", "name": "Maintainers" }
        """.Replace("%ACTION%", action).Replace("%PR%", PullRequestJson(merged)) + RepositoryAndInstallationJson() + "\n}";

    internal static string PullRequestJson(bool merged) => """
        {
          "id": 993,
          "node_id": "PR_kwDOTestPullRequest",
          "number": 18,
          "title": "PR",
          "body": "Pull-Request-Text.",
          "draft": false,
          "merged": %MERGED%,
          "merged_at": %MERGEDAT%,
          "merge_commit_sha": %MERGESHA%,
          "created_at": "2026-12-05T10:15:30Z",
          "updated_at": "2026-12-05T10:15:30Z",
          "closed_at": "2026-12-05T10:15:30Z",
          "html_url": "https://github.com/owner/repo/pull/18",
          "head": { "ref": "feature/x", "sha": "1111111111111111111111111111111111111111" },
          "base": { "ref": "main", "sha": "2222222222222222222222222222222222222222" },
          "user": { "id": 57, "node_id": "U_kwDOPrAuthor", "login": "pr-author" }
        }
        """.Replace("%MERGED%", merged ? "true" : "false")
           .Replace("%MERGEDAT%", merged ? "\"2026-12-05T10:15:30Z\"" : "null")
           .Replace("%MERGESHA%", merged ? "\"3333333333333333333333333333333333333333\"" : "null");

    internal static string PullRequestOpenedPayload() => """
        {
          "action": "opened",
          "pull_request": %PR%
        """.Replace("%PR%", PullRequestJson(false)) + RepositoryAndInstallationJson() + "\n}";

    internal static string IssueCommentOnIssuePayload() => """
        {
          "action": "created",
          "issue": {
            "id": 991,
            "node_id": "I_kwDOTestIssue",
            "number": 17,
            "title": "Issue"
          },
          "comment": {
            "id": 880,
            "node_id": "IC_kwDOTestIssueComment",
            "body": "Issue-Kommentar.",
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "html_url": "https://github.com/owner/repo/issues/17#issuecomment-880",
            "user": { "id": 56, "node_id": "U_kwDOCommenter", "login": "commenter" }
          }
        """ + RepositoryAndInstallationJson() + "\n}";

    internal static string IssueCommentOnPullRequestPayload() => """
        {
          "action": "created",
          "issue": {
            "id": 992,
            "node_id": "I_kwDOTestPullIssue",
            "number": 18,
            "title": "PR",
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

    internal static string ReviewCommentPayload() => """
        {
          "action": "created",
          "pull_request": %PR%,
          "comment": {
            "id": 882,
            "node_id": "PRRC_kwDOInline",
            "body": "Inline-Kommentar.",
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "html_url": "https://github.com/owner/repo/pull/18#discussion_r882",
            "user": { "id": 56, "node_id": "U_kwDOCommenter", "login": "commenter" }
          }
        """.Replace("%PR%", PullRequestJson(false)) + RepositoryAndInstallationJson() + "\n}";

    internal static string ReviewPayload(string body) => """
        {
          "action": "submitted",
          "pull_request": %PR%,
          "review": {
            "id": 883,
            "node_id": "PRR_kwDOReview",
            "body": %BODY%,
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "submitted_at": "2026-12-05T10:15:30Z",
            "html_url": "https://github.com/owner/repo/pull/18#pullrequestreview-883",
            "user": { "id": 56, "node_id": "U_kwDOReviewer", "login": "reviewer" }
          }
        """.Replace("%PR%", PullRequestJson(false)).Replace("%BODY%", System.Text.Json.JsonSerializer.Serialize(body)) + RepositoryAndInstallationJson() + "\n}";

    internal static string DependabotPayload(string action) => """
        {
          "action": "%ACTION%",
          "alert": {
            "number": 42,
            "state": "open",
            "node_id": "DA_kwDOAlert",
            "html_url": "https://github.com/owner/repo/security/dependabot/42",
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "fixed_at": "2026-12-05T10:15:30Z",
            "dismissed_at": "2026-12-05T10:15:30Z",
            "auto_dismissed_at": "2026-12-05T10:15:30Z",
            "dismissed_by": { "id": 69, "node_id": "U_kwDOMaintainer", "login": "maintainer", "type": "User" },
            "dismissed_reason": "tolerable_risk",
            "dismissed_comment": "Risiko akzeptiert",
            "dependency": {
              "package": { "ecosystem": "nuget", "name": "Example.Package" },
              "manifest_path": "src/Project.csproj"
            },
            "security_advisory": {
              "ghsa_id": "GHSA-xxxx-yyyy-zzzz",
              "cve_id": "CVE-2026-0001",
              "severity": "high",
              "summary": "Verwundbare Abhängigkeit"
            },
            "security_vulnerability": {
              "vulnerable_version_range": "< 2.0.0",
              "first_patched_version": { "identifier": "2.0.0" }
            }
          }
        """.Replace("%ACTION%", action) + RepositoryAndInstallationJson() + "\n}";

    internal static string WorkflowRunPayload(string conclusion) => """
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
            "previous_attempt_url": "https://api.github.com/repos/owner/repo/actions/runs/987654321/attempts/2",
            "actor": { "id": 70, "node_id": "U_kwDOActionsBot", "login": "github-actions[bot]", "type": "Bot" },
            "pull_requests": [
              {
                "number": 18,
                "url": "https://api.github.com/repos/owner/repo/pulls/18",
                "head": { "ref": "feature/x", "sha": "1111111111111111111111111111111111111111" },
                "base": { "ref": "main", "sha": "2222222222222222222222222222222222222222" }
              }
            ]
          }
        """.Replace("%CONCLUSION%", conclusion) + RepositoryAndInstallationJson() + "\n}";
}
