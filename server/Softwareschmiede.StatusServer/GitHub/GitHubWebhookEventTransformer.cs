using System.Globalization;
using System.Text.Json;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Transformiert die freigegebenen GitHub-Webhook-Ereignisse in das generische
/// SCM-Ereignismodell. Der Transformer lädt niemals GitHub-Ressourcen nach; er verwendet
/// ausschließlich den signaturvalidierten Payload und die bereits bekannte
/// Installation↔Repository-Zuordnung.</summary>
public sealed class GitHubWebhookEventTransformer
{
    private const string Host = "github.com";
    private const string ProviderPrefix = "Softwareschmiede.GitHub";
    private const string AppViewerLogin = "github-app";
    private const string DependabotAlertClass = "dependabot";

    private static readonly string[] FailingWorkflowConclusions =
        ["failure", "timed_out", "startup_failure", "action_required"];

    private readonly GitHubAppInstallationStore _installationStore;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den GitHub-spezifischen Transformer.</summary>
    /// <param name="installationStore">Der bekannte Installations-/Repository-Zuordnungsspeicher.</param>
    /// <param name="timeProvider">Die Zeitquelle des Beobachtungszeitpunkts.</param>
    public GitHubWebhookEventTransformer(GitHubAppInstallationStore installationStore, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(installationStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _installationStore = installationStore;
        _timeProvider = timeProvider;
    }

    /// <summary>Transformiert einen unterstützten Payload in eine SCM-neutrale Auftragseingabe.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id aus der Route.</param>
    /// <param name="eventType">Der Ereignistyp aus <c>X-GitHub-Event</c>.</param>
    /// <param name="rawPayload">Der exakte rohe JSON-Payload vor einer etwaigen Speicher-Trunkierung.</param>
    /// <param name="sourceDeliveryKey">Die Delivery-Kennung zu Diagnose- und Korrelationszwecken.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Das Transformationsergebnis oder <c>Unsupported</c> für andere Aktionen.</returns>
    /// <exception cref="GitHubWebhookTransformationException">Der Payload ist unvollständig oder nicht zugeordnet.</exception>
    public async Task<GitHubWebhookTransformationResult> TransformAsync(
        Guid connectionId,
        string eventType,
        byte[] rawPayload,
        string sourceDeliveryKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentNullException.ThrowIfNull(rawPayload);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDeliveryKey);

        JsonDocument document;
        try { document = JsonDocument.Parse(rawPayload); }
        catch (JsonException ex) { throw new GitHubWebhookTransformationException("Der GitHub-Payload ist kein gültiges JSON: " + ex.Message); }
        using (document)
        {
            var root = document.RootElement;
            var action = String(root, "action") ?? string.Empty;
            var trimmedEventType = eventType.Trim();
            if (!IsSupported(trimmedEventType, action, root))
                return GitHubWebhookTransformationResult.Unsupported;

            var repositoryElement = Object(root, "repository");
            var installationElement = Object(root, "installation");
            var repositoryNumericId = Int64(repositoryElement, "id");
            var repositoryNodeId = Required(repositoryElement, "node_id");
            var installationId = Int64(installationElement, "id");
            var repositoryFullName = Required(repositoryElement, "full_name");
            var parts = repositoryFullName.Split('/', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
                throw Error("Der Repository-Name ist nicht im Format besitzer/name.");

            var mappings = await _installationStore.FindMappingsByRepositoryIdAsync(repositoryNumericId, cancellationToken).ConfigureAwait(false);
            var mapping = mappings.FirstOrDefault(m => m.ConnectionId == connectionId && m.InstallationId == installationId);
            if (mapping is null)
                throw Error($"Die Repository-Installation {installationId}/{repositoryNumericId} ist der Anbindung {connectionId:N} nicht zugeordnet.");
            if (!mapping.FullName.Equals(repositoryFullName, StringComparison.OrdinalIgnoreCase))
                throw Error("Der Payload-Repository-Name widerspricht der bekannten Installationszuordnung.");

            var common = CreateCommonContext(
                root,
                repositoryElement,
                repositoryNumericId,
                repositoryNodeId,
                repositoryFullName,
                parts[0],
                parts[1],
                installationId);
            var storedPayload = GitHubWebhookPayloadLimits.TruncateForStorage(rawPayload);
            var raw = new RawPayloadInfo(
                storedPayload,
                GitHubWebhookPayloadLimits.ToTransportString(storedPayload),
                GitHubWebhookPayloadLimits.CreateOriginalSha256(rawPayload),
                storedPayload.Length != rawPayload.Length);
            var eventTypeAction = trimmedEventType + "." + action;

            Transformation transformation = trimmedEventType switch
            {
                "issues" => TransformIssue(common, raw, eventTypeAction, action, sourceDeliveryKey),
                "issue_comment" => TransformIssueComment(common, raw, eventTypeAction, sourceDeliveryKey),
                "pull_request" => TransformPullRequest(common, raw, eventTypeAction, action, sourceDeliveryKey),
                "pull_request_review_comment" => TransformPullRequestReviewComment(common, raw, eventTypeAction, sourceDeliveryKey),
                "pull_request_review" => TransformPullRequestReview(common, raw, eventTypeAction, sourceDeliveryKey),
                "dependabot_alert" => TransformDependabotAlert(common, raw, eventTypeAction, action, sourceDeliveryKey),
                "workflow_run" => TransformWorkflowRun(common, raw, eventTypeAction, sourceDeliveryKey),
                _ => throw Error("Das freigegebene Ereignis hat keine Transformationsimplementierung."),
            };

            var installationKey = $"github-app/{connectionId:N}/installation/{installationId.ToString(CultureInfo.InvariantCulture)}";
            var input = new ScmWorkOrderInput(
                installationKey,
                eventTypeAction,
                transformation.ReferenceNodeId,
                transformation.Observation,
                sourceDeliveryKey);
            return new GitHubWebhookTransformationResult(true, input);
        }
    }

    private static bool IsSupported(string eventType, string action, JsonElement root)
    {
        if (eventType is "issues")
            return action is "opened" or "assigned" or "closed" or "reopened";
        if (eventType is "issue_comment")
            return action is "created";
        if (eventType is "pull_request")
            return action is "opened" or "assigned" or "closed" or "review_requested";
        if (eventType is "pull_request_review_comment")
            return action is "created";
        if (eventType is "pull_request_review")
        {
            if (action is not "submitted")
                return false;
            var review = OptionalObject(root, "review");
            return review.ValueKind == JsonValueKind.Object && !string.IsNullOrWhiteSpace(String(review, "body"));
        }
        if (eventType is "dependabot_alert")
            return action is "created" or "reintroduced" or "auto_reopened" or "fixed" or "dismissed" or "auto_dismissed" or "withdrawn";
        if (eventType is "workflow_run")
        {
            if (action is not "completed")
                return false;
            var run = OptionalObject(root, "workflow_run");
            var conclusion = run.ValueKind == JsonValueKind.Object ? String(run, "conclusion") : null;
            return conclusion is not null && FailingWorkflowConclusions.Contains(conclusion, StringComparer.Ordinal);
        }
        return false;
    }

    private static CommonContext CreateCommonContext(
        JsonElement root,
        JsonElement repositoryElement,
        long repositoryNumericId,
        string repositoryNodeId,
        string repositoryFullName,
        string owner,
        string name,
        long installationId)
    {
        var ownerElement = Object(repositoryElement, "owner");
        var ownerActor = ToActor(ownerElement) ?? new ScmEventActor(null, null, owner, null);
        var viewerId = installationId.ToString(CultureInfo.InvariantCulture);
        var scmRepository = new ScmEventRepository(
            ProviderPrefix,
            Host,
            repositoryNodeId,
            owner,
            name,
            ownerActor.NodeId ?? ownerActor.NumericId,
            viewerId,
            AppViewerLogin,
            CanWrite: false,
            Account: ScmAccountMode.UserAccount,
            NumericRepositoryId: repositoryNumericId.ToString(CultureInfo.InvariantCulture));
        var normalizedRepository = new ScmNormalizedRepository(
            repositoryNodeId,
            repositoryNumericId.ToString(CultureInfo.InvariantCulture),
            repositoryFullName,
            String(repositoryElement, "default_branch"),
            ownerActor);
        var sender = ToActor(OptionalObject(root, "sender")) ?? new ScmEventActor(null, null, null, null);
        return new CommonContext(
            root,
            repositoryNumericId,
            repositoryNodeId,
            installationId.ToString(CultureInfo.InvariantCulture),
            scmRepository,
            normalizedRepository,
            sender);
    }

    private Transformation TransformIssue(
        CommonContext common,
        RawPayloadInfo raw,
        string eventTypeAction,
        string action,
        string deliveryId)
    {
        var issue = Object(common.Root, "issue");
        var reference = new ScmEventReference(common.ScmRepository, ScmReferenceKind.Issue, Int32(issue, "number"));
        var referenceNodeId = Required(issue, "node_id");
        var title = String(issue, "title");
        if (action is "opened")
        {
            if (OptionalObject(issue, "pull_request").ValueKind == JsonValueKind.Object)
                throw Error("Ein issues.opened-Payload darf keine Pull-Request-Referenz sein.");
            return CreateTextualTransformation(
                common, raw, eventTypeAction, ScmNormalizedEventKinds.IssueOpened, deliveryId,
                issue, reference, referenceNodeId, ScmContentKind.Description, null, null, null, title);
        }

        var logicalKind = action switch
        {
            "assigned" => ScmNormalizedEventKinds.IssueAssigned,
            "closed" => ScmNormalizedEventKinds.IssueClosed,
            "reopened" => ScmNormalizedEventKinds.IssueReopened,
            _ => throw Error("Nicht unterstützte Issue-Aktion."),
        };
        var occurred = FirstDate(issue, "updated_at", "created_at") ?? Date(issue, "created_at");
        var eventKey = CreateStateEventKey("issue", common.RepositoryNumericId, reference.Number, action, occurred);
        return CreateStateTransformation(
            common, raw, eventTypeAction, logicalKind, deliveryId,
            reference, referenceNodeId, String(issue, "html_url") ?? throw Error("Die HTML-URL der Issue fehlt."),
            title, occurred, action, eventKey,
            builder =>
            {
                builder.CloseReason = action is "closed" ? String(issue, "state_reason") : null;
                builder.Assignee = action is "assigned"
                    ? ToActor(OptionalObject(common.Root, "assignee")) ?? ToActor(OptionalObject(issue, "assignee"))
                    : null;
            });
    }

    private Transformation TransformIssueComment(
        CommonContext common,
        RawPayloadInfo raw,
        string eventTypeAction,
        string deliveryId)
    {
        var issue = Object(common.Root, "issue");
        var comment = Object(common.Root, "comment");
        var isPullRequest = OptionalObject(issue, "pull_request").ValueKind == JsonValueKind.Object;
        var referenceKind = isPullRequest ? ScmReferenceKind.PullRequest : ScmReferenceKind.Issue;
        var reference = new ScmEventReference(common.ScmRepository, referenceKind, Int32(issue, "number"));
        var referenceNodeId = Required(issue, "node_id");
        var logicalKind = isPullRequest
            ? ScmNormalizedEventKinds.PullRequestCommentAdded
            : ScmNormalizedEventKinds.IssueCommentAdded;
        return CreateTextualTransformation(
            common, raw, eventTypeAction, logicalKind, deliveryId,
            comment, reference, referenceNodeId, ScmContentKind.IssueComment,
            Scalar(comment, "id"), isPullRequest ? "issueComment" : null,
            isPullRequest ? ReadPullRequestContext(OptionalObject(issue, "pull_request")) : null,
            String(issue, "title"));
    }

    private Transformation TransformPullRequest(
        CommonContext common,
        RawPayloadInfo raw,
        string eventTypeAction,
        string action,
        string deliveryId)
    {
        var pullRequest = Object(common.Root, "pull_request");
        var reference = new ScmEventReference(common.ScmRepository, ScmReferenceKind.PullRequest, Int32(pullRequest, "number"));
        var referenceNodeId = Required(pullRequest, "node_id");
        var title = String(pullRequest, "title");
        var context = ReadPullRequestContext(pullRequest);
        if (action is "opened")
        {
            return CreateTextualTransformation(
                common, raw, eventTypeAction, ScmNormalizedEventKinds.PullRequestOpened, deliveryId,
                pullRequest, reference, referenceNodeId, ScmContentKind.Description, null, null, context, title);
        }

        var logicalKind = action switch
        {
            "assigned" => ScmNormalizedEventKinds.PullRequestAssigned,
            "closed" => ScmNormalizedEventKinds.PullRequestClosed,
            "review_requested" => ScmNormalizedEventKinds.PullRequestReviewRequested,
            _ => throw Error("Nicht unterstützte Pull-Request-Aktion."),
        };
        var occurred = action is "closed"
            ? FirstDate(pullRequest, "merged_at", "closed_at", "updated_at", "created_at") ?? Date(pullRequest, "created_at")
            : FirstDate(pullRequest, "updated_at", "created_at") ?? Date(pullRequest, "created_at");
        var keyAction = action is "closed"
            ? action + (Boolean(pullRequest, "merged") == true ? "-merged" : "-unmerged")
            : action;
        var eventKey = CreateStateEventKey("pull-request", common.RepositoryNumericId, reference.Number, keyAction, occurred);
        return CreateStateTransformation(
            common, raw, eventTypeAction, logicalKind, deliveryId,
            reference, referenceNodeId, Required(pullRequest, "html_url"), title, occurred, action, eventKey,
            builder =>
            {
                builder.PullRequest = context;
                builder.Merged = action is "closed" ? Boolean(pullRequest, "merged") : null;
                builder.Assignee = action is "assigned"
                    ? ToActor(OptionalObject(common.Root, "assignee")) ?? ToActor(OptionalObject(pullRequest, "assignee"))
                    : null;
                if (action is "review_requested")
                {
                    builder.RequestedReviewer = ToActor(OptionalObject(common.Root, "requested_reviewer"));
                    var requestedTeam = ToActor(OptionalObject(common.Root, "requested_team"));
                    builder.RequestedTeam = requestedTeam is null
                        ? null
                        : new ScmEventActor(requestedTeam.NodeId, requestedTeam.NumericId, requestedTeam.Login, requestedTeam.Type ?? "Team");
                }
            });
    }

    private Transformation TransformPullRequestReviewComment(
        CommonContext common,
        RawPayloadInfo raw,
        string eventTypeAction,
        string deliveryId)
    {
        var pullRequest = Object(common.Root, "pull_request");
        var comment = Object(common.Root, "comment");
        var reference = new ScmEventReference(common.ScmRepository, ScmReferenceKind.PullRequest, Int32(pullRequest, "number"));
        return CreateTextualTransformation(
            common, raw, eventTypeAction, ScmNormalizedEventKinds.PullRequestCommentAdded, deliveryId,
            comment, reference, Required(pullRequest, "node_id"), ScmContentKind.ReviewComment,
            Scalar(comment, "id"), "reviewComment", ReadPullRequestContext(pullRequest), String(pullRequest, "title"));
    }

    private Transformation TransformPullRequestReview(
        CommonContext common,
        RawPayloadInfo raw,
        string eventTypeAction,
        string deliveryId)
    {
        var pullRequest = Object(common.Root, "pull_request");
        var review = Object(common.Root, "review");
        var reference = new ScmEventReference(common.ScmRepository, ScmReferenceKind.PullRequest, Int32(pullRequest, "number"));
        return CreateTextualTransformation(
            common, raw, eventTypeAction, ScmNormalizedEventKinds.PullRequestCommentAdded, deliveryId,
            review, reference, Required(pullRequest, "node_id"), ScmContentKind.PullRequestReview,
            Scalar(review, "id"), "review", ReadPullRequestContext(pullRequest), String(pullRequest, "title"));
    }

    private Transformation TransformDependabotAlert(
        CommonContext common,
        RawPayloadInfo raw,
        string eventTypeAction,
        string action,
        string deliveryId)
    {
        var alert = Object(common.Root, "alert");
        var number = Int32(alert, "number");
        var reference = new ScmEventReference(common.ScmRepository, ScmReferenceKind.SecurityAlert, number);
        var referenceNodeId = String(alert, "node_id")
            ?? $"dependabot-alert/{common.RepositoryNumericId.ToString(CultureInfo.InvariantCulture)}/{number.ToString(CultureInfo.InvariantCulture)}";
        var opened = action is "created" or "reintroduced" or "auto_reopened";
        var logicalKind = opened
            ? ScmNormalizedEventKinds.SecurityVulnerabilityOpened
            : ScmNormalizedEventKinds.SecurityVulnerabilityClosed;
        var occurred = action switch
        {
            "fixed" => FirstDate(alert, "fixed_at", "updated_at", "created_at"),
            "dismissed" => FirstDate(alert, "dismissed_at", "updated_at", "created_at"),
            "auto_dismissed" => FirstDate(alert, "auto_dismissed_at", "updated_at", "created_at"),
            _ => FirstDate(alert, "updated_at", "created_at"),
        } ?? Date(alert, "created_at");
        var eventKey = CreateStateEventKey("security-alert", common.RepositoryNumericId, number, action, occurred);
        var context = ReadSecurityAlertContext(alert);
        return CreateStateTransformation(
            common, raw, eventTypeAction, logicalKind, deliveryId,
            reference, referenceNodeId, Required(alert, "html_url"), context.Summary, occurred, action, eventKey,
            builder =>
            {
                builder.AlertClass = DependabotAlertClass;
                builder.CloseReason = opened ? null : action;
                builder.DismissedBy = ToActor(OptionalObject(alert, "dismissed_by"));
                builder.SecurityAlert = context;
            });
    }

    private Transformation TransformWorkflowRun(
        CommonContext common,
        RawPayloadInfo raw,
        string eventTypeAction,
        string deliveryId)
    {
        var run = Object(common.Root, "workflow_run");
        var runId = Int64(run, "id");
        var runNumber = Int32(run, "run_number");
        var runAttempt = OptionalInt32(run, "run_attempt") ?? 1;
        var conclusion = Required(run, "conclusion");
        var reference = new ScmEventReference(common.ScmRepository, ScmReferenceKind.WorkflowRun, runNumber);
        var referenceNodeId = $"workflow-run/{runId.ToString(CultureInfo.InvariantCulture)}";
        var occurred = FirstDate(run, "updated_at", "created_at") ?? Date(run, "created_at");
        var eventKey = $"github/workflow-run/{common.RepositoryNumericId.ToString(CultureInfo.InvariantCulture)}/{runId.ToString(CultureInfo.InvariantCulture)}/{runAttempt.ToString(CultureInfo.InvariantCulture)}/{conclusion}";
        var context = ReadWorkflowRunContext(run, runId, runNumber, runAttempt, conclusion);
        return CreateStateTransformation(
            common, raw, eventTypeAction, ScmNormalizedEventKinds.WorkflowRunFailed, deliveryId,
            reference, referenceNodeId, Required(run, "html_url"), String(run, "name"), occurred, "completed", eventKey,
            builder =>
            {
                builder.Conclusion = conclusion;
                builder.Actor = ToActor(OptionalObject(run, "actor"));
                builder.WorkflowRun = context;
            });
    }

    private Transformation CreateTextualTransformation(
        CommonContext common,
        RawPayloadInfo raw,
        string eventTypeAction,
        string logicalKind,
        string deliveryId,
        JsonElement content,
        ScmEventReference reference,
        string referenceNodeId,
        ScmContentKind contentKind,
        string? remoteCommentId,
        string? commentForm,
        ScmPullRequestEventContext? pullRequestContext,
        string? referenceTitle)
    {
        var author = ToActor(OptionalObject(content, "user"));
        // Pull-Request-Reviews besitzen im GitHub-Vertrag kein eigenes created_at/updated_at;
        // ihr fachlicher Inhaltszeitpunkt ist submitted_at. Andere Textinhalte behalten ihre
        // nativen Zeitfelder unverändert.
        var created = OptionalDate(content, "created_at") ?? Date(content, "submitted_at");
        var updated = OptionalDate(content, "updated_at") ?? created;
        var body = String(content, "body") ?? string.Empty;
        var url = String(content, "html_url") ?? throw Error("Die HTML-URL des Inhalts fehlt.");
        var baseObservation = new ScmEventObservation(
            reference,
            contentKind,
            Required(content, "node_id"),
            remoteCommentId,
            created,
            updated,
            LastEditedAt: null,
            author?.NodeId ?? author?.NumericId,
            author?.Login,
            EditorId: null,
            EditorLogin: null,
            body,
            url,
            _timeProvider.GetUtcNow());
        var builder = CreateBuilder(common, raw, eventTypeAction, logicalKind, deliveryId)
            .WithBase(
                baseObservation.EventKey,
                new ScmNormalizedReference(reference.Kind.ToString(), reference.Number, referenceNodeId, url, referenceTitle),
                created,
                body);
        builder.CommentForm = commentForm;
        builder.PullRequest = pullRequestContext;
        builder.ContentNodeId = baseObservation.RemoteNodeId;
        builder.ContentDatabaseId = OptionalInt64(content, "id");
        var observation = baseObservation with { NormalizedEvent = builder.Build() };
        return new Transformation(observation, referenceNodeId);
    }

    private Transformation CreateStateTransformation(
        CommonContext common,
        RawPayloadInfo raw,
        string eventTypeAction,
        string logicalKind,
        string deliveryId,
        ScmEventReference reference,
        string referenceNodeId,
        string referenceUrl,
        string? referenceTitle,
        DateTimeOffset occurred,
        string discriminator,
        string eventKey,
        Action<NormalizedBuilder>? configure)
    {
        var remoteNodeId = referenceNodeId + "/state/" + discriminator;
        var baseObservation = new ScmEventObservation(
            reference,
            ScmContentKind.State,
            remoteNodeId,
            RemoteCommentId: null,
            occurred,
            occurred,
            LastEditedAt: null,
            common.Sender.NodeId ?? common.Sender.NumericId,
            common.Sender.Login,
            EditorId: null,
            EditorLogin: null,
            Body: string.Empty,
            referenceUrl,
            _timeProvider.GetUtcNow());
        var builder = CreateBuilder(common, raw, eventTypeAction, logicalKind, deliveryId)
            .WithBase(
                eventKey,
                new ScmNormalizedReference(reference.Kind.ToString(), reference.Number, referenceNodeId, referenceUrl, referenceTitle),
                occurred,
                body: null);
        configure?.Invoke(builder);
        var observation = baseObservation with { NormalizedEvent = builder.Build() };
        return new Transformation(observation, referenceNodeId);
    }

    private static NormalizedBuilder CreateBuilder(
        CommonContext common,
        RawPayloadInfo raw,
        string eventTypeAction,
        string logicalKind,
        string deliveryId)
        => new(common, raw, eventTypeAction, logicalKind, deliveryId);

    private static string CreateStateEventKey(
        string referenceKind,
        long repositoryNumericId,
        int number,
        string action,
        DateTimeOffset occurred)
        => $"github/{referenceKind}/{repositoryNumericId.ToString(CultureInfo.InvariantCulture)}/{number.ToString(CultureInfo.InvariantCulture)}/{action}/{occurred.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)}";

    private static ScmPullRequestEventContext? ReadPullRequestContext(JsonElement pullRequest)
    {
        if (pullRequest.ValueKind != JsonValueKind.Object)
            return null;
        var head = OptionalObject(pullRequest, "head");
        var baseElement = OptionalObject(pullRequest, "base");
        return new ScmPullRequestEventContext(
            head.ValueKind == JsonValueKind.Object ? String(head, "ref") : null,
            head.ValueKind == JsonValueKind.Object ? String(head, "sha") : null,
            baseElement.ValueKind == JsonValueKind.Object ? String(baseElement, "ref") : null,
            baseElement.ValueKind == JsonValueKind.Object ? String(baseElement, "sha") : null,
            Boolean(pullRequest, "draft"),
            Boolean(pullRequest, "merged"),
            OptionalDate(pullRequest, "merged_at"),
            String(pullRequest, "merge_commit_sha"));
    }

    private static ScmSecurityAlertEventContext ReadSecurityAlertContext(JsonElement alert)
    {
        var dependency = OptionalObject(alert, "dependency");
        var package = dependency.ValueKind == JsonValueKind.Object ? OptionalObject(dependency, "package") : default;
        var advisory = OptionalObject(alert, "security_advisory");
        var vulnerability = OptionalObject(alert, "security_vulnerability");
        return new ScmSecurityAlertEventContext(
            String(alert, "state"),
            package.ValueKind == JsonValueKind.Object ? String(package, "ecosystem") : null,
            package.ValueKind == JsonValueKind.Object ? String(package, "name") : null,
            dependency.ValueKind == JsonValueKind.Object ? String(dependency, "manifest_path") : null,
            advisory.ValueKind == JsonValueKind.Object ? String(advisory, "ghsa_id") : null,
            advisory.ValueKind == JsonValueKind.Object ? String(advisory, "cve_id") : null,
            advisory.ValueKind == JsonValueKind.Object ? String(advisory, "severity") : null,
            advisory.ValueKind == JsonValueKind.Object ? String(advisory, "summary") : null,
            vulnerability.ValueKind == JsonValueKind.Object ? String(vulnerability, "vulnerable_version_range") : null,
            vulnerability.ValueKind == JsonValueKind.Object ? ReadFirstPatchedVersion(vulnerability) : null,
            OptionalDate(alert, "fixed_at"),
            OptionalDate(alert, "dismissed_at"),
            OptionalDate(alert, "auto_dismissed_at"),
            String(alert, "dismissed_reason"),
            String(alert, "dismissed_comment"));
    }

    private static string? ReadFirstPatchedVersion(JsonElement vulnerability)
    {
        if (!vulnerability.TryGetProperty("first_patched_version", out var value))
            return null;
        if (value.ValueKind == JsonValueKind.String)
            return value.GetString();
        return value.ValueKind == JsonValueKind.Object ? String(value, "identifier") : null;
    }

    private static ScmWorkflowRunEventContext ReadWorkflowRunContext(
        JsonElement run,
        long runId,
        int runNumber,
        int runAttempt,
        string conclusion)
    {
        var pullRequests = new List<ScmWorkflowRunPullRequest>();
        if (run.TryGetProperty("pull_requests", out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in array.EnumerateArray())
            {
                var head = OptionalObject(item, "head");
                var baseElement = OptionalObject(item, "base");
                pullRequests.Add(new ScmWorkflowRunPullRequest(
                    OptionalInt32(item, "number"),
                    String(item, "url"),
                    head.ValueKind == JsonValueKind.Object ? String(head, "ref") : null,
                    head.ValueKind == JsonValueKind.Object ? String(head, "sha") : null,
                    baseElement.ValueKind == JsonValueKind.Object ? String(baseElement, "ref") : null,
                    baseElement.ValueKind == JsonValueKind.Object ? String(baseElement, "sha") : null));
            }
        }

        return new ScmWorkflowRunEventContext(
            runId,
            String(run, "name"),
            runNumber,
            runAttempt,
            String(run, "html_url"),
            conclusion,
            String(run, "event"),
            String(run, "head_branch"),
            String(run, "head_sha"),
            OptionalDate(run, "created_at"),
            OptionalDate(run, "updated_at"),
            String(run, "previous_attempt_url"),
            pullRequests);
    }

    private static ScmEventActor? ToActor(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;
        var login = String(element, "login") ?? String(element, "slug") ?? String(element, "name");
        return new ScmEventActor(
            String(element, "node_id"),
            ScalarOrNull(element, "id"),
            login,
            String(element, "type"));
    }

    private static string? ScalarOrNull(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value))
            return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    private static bool? Boolean(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static int? OptionalInt32(JsonElement element, string property)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.TryGetInt32(out var number))
            return number;
        return null;
    }

    private static DateTimeOffset? OptionalDate(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
            && value.TryGetDateTimeOffset(out var date)
            ? date.ToUniversalTime()
            : null;

    private static DateTimeOffset? FirstDate(JsonElement element, params string[] properties)
    {
        foreach (var property in properties)
            if (OptionalDate(element, property) is { } date)
                return date;
        return null;
    }

    private sealed record Transformation(ScmEventObservation Observation, string ReferenceNodeId);

    private sealed record RawPayloadInfo(byte[] StoredPayload, string TransportText, string Sha256, bool Truncated);

    private sealed record CommonContext(
        JsonElement Root,
        long RepositoryNumericId,
        string RepositoryNodeId,
        string InstallationId,
        ScmEventRepository ScmRepository,
        ScmNormalizedRepository NormalizedRepository,
        ScmEventActor Sender);

    private sealed class NormalizedBuilder(
        CommonContext common,
        RawPayloadInfo raw,
        string eventType,
        string kind,
        string deliveryId)
    {
        public string? EventKey { get; private set; }
        public string? CommentForm { get; set; }
        public bool? Merged { get; set; }
        public string? CloseReason { get; set; }
        public string? AlertClass { get; set; }
        public string? Conclusion { get; set; }
        public ScmNormalizedReference? Reference { get; private set; }
        public DateTimeOffset? OccurredAt { get; private set; }
        public ScmEventActor? Assignee { get; set; }
        public ScmEventActor? RequestedReviewer { get; set; }
        public ScmEventActor? RequestedTeam { get; set; }
        public ScmEventActor? DismissedBy { get; set; }
        public ScmEventActor? Actor { get; set; }
        public string? Body { get; private set; }
        public ScmPullRequestEventContext? PullRequest { get; set; }
        public ScmSecurityAlertEventContext? SecurityAlert { get; set; }
        public ScmWorkflowRunEventContext? WorkflowRun { get; set; }
        public string? ContentNodeId { get; set; }
        public long? ContentDatabaseId { get; set; }

        public NormalizedBuilder WithBase(
            string eventKey,
            ScmNormalizedReference reference,
            DateTimeOffset occurredAt,
            string? body)
        {
            EventKey = eventKey;
            Reference = reference;
            OccurredAt = occurredAt;
            Body = body;
            return this;
        }

        public ScmNormalizedEvent Build()
        {
            if (EventKey is null || Reference is null || OccurredAt is null)
                throw new InvalidOperationException("Das normalisierte Ereignis ist unvollständig initialisiert.");
            return new ScmNormalizedEvent(
                ScmNormalizedEventContractVersion.Current,
                EventKey,
                ServerSequence: null,
                deliveryId,
                eventType,
                kind,
                CommentForm,
                Merged,
                CloseReason,
                AlertClass,
                Conclusion,
                common.NormalizedRepository,
                common.InstallationId,
                common.Sender,
                Reference,
                OccurredAt.Value,
                Assignee,
                RequestedReviewer,
                RequestedTeam,
                DismissedBy,
                Actor,
                Body,
                raw.TransportText,
                raw.Truncated,
                raw.Sha256,
                PullRequest,
                SecurityAlert,
                WorkflowRun,
                ContentNodeId,
                ContentDatabaseId);
        }
    }

    private static GitHubWebhookTransformationException Error(string message) => new(message);

    private static JsonElement Object(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : throw Error($"Das JSON-Objektfeld '{property}' fehlt oder ist ungültig.");

    private static JsonElement OptionalObject(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) ? value : default;

    private static string Required(JsonElement element, string property)
        => String(element, property) ?? throw Error($"Das JSON-Zeichenfolgenfeld '{property}' fehlt oder ist leer.");

    private static string? String(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string Scalar(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value))
            throw Error($"Das JSON-Feld '{property}' fehlt.");
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? throw Error($"Das JSON-Feld '{property}' ist leer."),
            JsonValueKind.Number => value.GetRawText(),
            _ => throw Error($"Das JSON-Feld '{property}' hat einen ungültigen Typ."),
        };
    }

    private static long? OptionalInt64(JsonElement element, string property)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.TryGetInt64(out var number)
            ? number
            : null;

    private static long Int64(JsonElement element, string property)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.TryGetInt64(out var number))
            return number;
        throw Error($"Das numerische JSON-Feld '{property}' fehlt oder ist ungültig.");
    }

    private static int Int32(JsonElement element, string property)
    {
        var number = Int64(element, property);
        if (number is < 1 or > int.MaxValue)
            throw Error($"Die Referenznummer '{number}' ist ungültig.");
        return (int)number;
    }

    private static DateTimeOffset Date(JsonElement element, string property)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String && value.TryGetDateTimeOffset(out var date))
            return date.ToUniversalTime();
        throw Error($"Das JSON-Zeitfeld '{property}' fehlt oder ist ungültig.");
    }
}
