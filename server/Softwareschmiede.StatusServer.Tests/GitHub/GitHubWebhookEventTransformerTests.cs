using System.Text;
using FluentAssertions;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.GitHub;

/// <summary>Unit-Tests des GitHub-spezifischen Transformers in das generische SCM-Ereignismodell.</summary>
public sealed class GitHubWebhookEventTransformerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Created = new(2026, 12, 5, 10, 15, 30, TimeSpan.Zero);

    /// <summary>issues.opened wird vollständig als Issue-Beschreibung abgebildet; der unabhängig
    /// nach Pull-Pfad-Regeln berechnete EventKey stimmt exakt überein.</summary>
    [Fact]
    public async Task TransformIssueOpenedMapsToPullConsistentObservation()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, ct);

        var result = await transformer.TransformAsync(
            connectionId,
            "issues",
            Encoding.UTF8.GetBytes(IssueOpenedPayload()),
            "delivery-1",
            ct);

        result.IsSupported.Should().BeTrue();
        var input = result.WorkOrder!;
        input.ProviderInstallationKey.Should().Be($"github-app/{connectionId:N}/installation/424242");
        input.EventType.Should().Be("issues.opened");
        input.ReferenceNodeId.Should().Be("I_kwDOTestIssue");
        input.SourceDeliveryKey.Should().Be("delivery-1");
        var observation = input.Observation;
        observation.Reference.Kind.Should().Be(ScmReferenceKind.Issue);
        observation.Reference.Number.Should().Be(17);
        observation.ContentKind.Should().Be(ScmContentKind.Description);
        observation.RemoteNodeId.Should().Be("I_kwDOTestIssue");
        observation.RemoteCommentId.Should().BeNull();
        observation.Body.Should().Be("Bitte umsetzen.");
        observation.CreatedAt.Should().Be(Created);
        observation.UpdatedAt.Should().Be(Created);
        observation.LastEditedAt.Should().BeNull();
        observation.AuthorId.Should().Be("U_kwDOAuthor");
        observation.AuthorLogin.Should().Be("author");
        observation.ObservedAt.Should().Be(Now);
        observation.Reference.Repository.ProviderPrefix.Should().Be("Softwareschmiede.GitHub");
        observation.Reference.Repository.Host.Should().Be("github.com");
        observation.Reference.Repository.RepositoryId.Should().Be("R_kwDOTestRepo");
        observation.Reference.Repository.NumericRepositoryId.Should().Be("777001");
        observation.Reference.Repository.ViewerLogin.Should().Be("github-app");
        observation.Reference.Repository.CanWrite.Should().BeFalse();

        var expected = new ScmEventObservation(
            observation.Reference,
            ScmContentKind.Description,
            "I_kwDOTestIssue",
            null,
            Created,
            Created,
            null,
            "U_kwDOAuthor",
            "author",
            null,
            null,
            "Bitte umsetzen.",
            observation.Url,
            DateTimeOffset.MinValue);
        observation.ContentKey.Should().Be(expected.ContentKey);
        observation.EventKey.Should().Be(expected.EventKey);
    }

    /// <summary>issue_comment.created unterscheidet anhand von issue.pull_request zwischen
    /// Issue- und Pull-Request-Referenz und nutzt stets ScmContentKind.IssueComment.</summary>
    [Fact]
    public async Task TransformIssueCommentCreatedDistinguishesIssueAndPullRequest()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, ct);

        var issueResult = await transformer.TransformAsync(
            connectionId,
            "issue_comment",
            Encoding.UTF8.GetBytes(IssueCommentPayload(includePullRequestMarker: false)),
            "delivery-issue-comment",
            ct);
        issueResult.IsSupported.Should().BeTrue();
        issueResult.WorkOrder!.Observation.Reference.Kind.Should().Be(ScmReferenceKind.Issue);
        issueResult.WorkOrder.Observation.ContentKind.Should().Be(ScmContentKind.IssueComment);
        issueResult.WorkOrder.Observation.RemoteCommentId.Should().Be("881");
        issueResult.WorkOrder.ReferenceNodeId.Should().Be("I_kwDOTestIssue");
        // Inhaltskennungen des Kommentars im normalisierten Ereignis: Die Knotenkennung adressiert
        // GraphQL-/Review-Ziele, die numerische Kennung die REST-Reaktionsendpunkte der Kommentare.
        issueResult.WorkOrder.Observation.NormalizedEvent.Should().NotBeNull();
        issueResult.WorkOrder.Observation.NormalizedEvent!.ContentNodeId.Should().Be("IC_kwDOTestComment");
        issueResult.WorkOrder.Observation.NormalizedEvent.ContentDatabaseId.Should().Be(881);

        var pullResult = await transformer.TransformAsync(
            connectionId,
            "issue_comment",
            Encoding.UTF8.GetBytes(IssueCommentPayload(includePullRequestMarker: true)),
            "delivery-pr-comment",
            ct);
        pullResult.IsSupported.Should().BeTrue();
        pullResult.WorkOrder!.Observation.Reference.Kind.Should().Be(ScmReferenceKind.PullRequest);
        pullResult.WorkOrder.Observation.ContentKind.Should().Be(ScmContentKind.IssueComment);
        pullResult.WorkOrder.Observation.RemoteCommentId.Should().Be("881");
    }

    /// <summary>pull_request.opened wird als Beschreibung einer Pull-Request-Referenz abgebildet.</summary>
    [Fact]
    public async Task TransformPullRequestOpenedMapsDescription()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, ct);

        var result = await transformer.TransformAsync(
            connectionId,
            "pull_request",
            Encoding.UTF8.GetBytes(PullRequestOpenedPayload()),
            "delivery-pr",
            ct);

        result.IsSupported.Should().BeTrue();
        result.WorkOrder!.EventType.Should().Be("pull_request.opened");
        result.WorkOrder.Observation.Reference.Kind.Should().Be(ScmReferenceKind.PullRequest);
        result.WorkOrder.Observation.ContentKind.Should().Be(ScmContentKind.Description);
        result.WorkOrder.Observation.RemoteNodeId.Should().Be("PR_kwDOTestPullRequest");
        result.WorkOrder.Observation.Body.Should().Be("Pull-Request-Text.");
    }

    /// <summary>Nicht freigegebene Aktionen liefern ein explizit nicht unterstütztes Ergebnis;
    /// fehlende Installation↔Repository-Zuordnungen bei unterstützten Ereignissen sind Fehler.</summary>
    [Fact]
    public async Task UnsupportedActionReturnsNotSupportedAndMissingMappingThrows()
    {
        using var testDb = new StatusServerTestDb();
        var ct = TestContext.Current.CancellationToken;
        var (connectionId, transformer) = await CreateTransformerAsync(testDb, ct);
        var edited = Encoding.UTF8.GetBytes(IssueOpenedPayload().Replace("\"opened\"", "\"edited\""));

        var unsupported = await transformer.TransformAsync(connectionId, "issues", edited, "delivery", ct);
        unsupported.IsSupported.Should().BeFalse();
        unsupported.WorkOrder.Should().BeNull();

        var unmappedConnection = Guid.NewGuid();
        var act = async () => await transformer.TransformAsync(
            unmappedConnection,
            "issues",
            Encoding.UTF8.GetBytes(IssueOpenedPayload()),
            "delivery-unmapped",
            ct);
        await act.Should().ThrowAsync<GitHubWebhookTransformationException>();
    }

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

    private static string IssueCommentPayload(bool includePullRequestMarker)
    {
        var pullRequestMarker = includePullRequestMarker
            ? ",\n            \"pull_request\": { \"url\": \"https://api.github.com/repos/owner/repo/pulls/17\" }"
            : string.Empty;
        return "{\n"
            + "  \"action\": \"created\",\n"
            + "  \"issue\": {\n"
            + "    \"id\": 991,\n"
            + "    \"node_id\": \"I_kwDOTestIssue\",\n"
            + "    \"number\": 17"
            + pullRequestMarker + """
          },
          "comment": {
            "id": 881,
            "node_id": "IC_kwDOTestComment",
            "body": "Kommentar mit Auftrag.",
            "created_at": "2026-12-05T10:15:30Z",
            "updated_at": "2026-12-05T10:15:30Z",
            "html_url": "https://github.com/owner/repo/issues/17#issuecomment-881",
            "user": { "id": 56, "node_id": "U_kwDOCommenter", "login": "commenter" }
          }
        """ + RepositoryAndInstallationJson() + "\n}";
    }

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
