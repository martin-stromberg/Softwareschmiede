using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Plugins;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Infrastructure.Plugins;

/// <summary>Schreibschutz-Tests der GitHub-Ereignisaktionen mit ausgetauschtem API-Transport.</summary>
public sealed class GitHubPluginWriteGuardTests
{
    private static readonly ScmEventRepository Repository = new(
        "Softwareschmiede.GitHub", "github.com", "R_1", "owner", "repo", "U_owner", "U_1", "viewer", true);

    /// <summary>Eine Review-Reaktion wird abgelehnt, wenn die geladene Review nicht zum persistierten
    /// Repository und Pull Request gehört; die fremde Herkunft führt zu keiner Schreibmutation.</summary>
    [Fact]
    public async Task ExecuteResponseAsync_ForeignReviewReaction_ThrowsPermanentWithoutWrite()
    {
        var api = new FakeGitHubEventApi();
        Identity(api);
        api.AddGraph(new
        {
            node = new
            {
                pullRequest = new
                {
                    number = 8,
                    repository = new { id = "R_fremd" },
                },
                reactions = new
                {
                    nodes = Array.Empty<object>(),
                    pageInfo = new { hasNextPage = false, endCursor = (string?)null },
                },
            },
        });
        var request = new ScmResponseRequest(
            new ScmEventReference(Repository, ScmReferenceKind.PullRequest, 8),
            "action-review-1", ScmResponseKind.Reaction,
            Reaction: "+1", ContentKind: ScmContentKind.PullRequestReview, RemoteNodeId: "PRR_review");

        var error = await Assert.ThrowsAsync<ScmProviderException>(
            () => Plugin(api).ExecuteResponseAsync(request, TestContext.Current.CancellationToken));

        error.FailureKind.Should().Be(ScmProviderFailureKind.Permanent);
        api.Requests.Should().HaveCount(2, "nur Auflösung und Reconcile-Lesung dürfen ausgeführt werden");
        api.Requests.Should().NotContain(x => x.JsonBody != null && x.JsonBody.Contains("addReaction", StringComparison.Ordinal));
        api.AssertComplete();
    }

    /// <summary>Die Selbstzuweisung erkennt einen Pull Request am pull_request-Feld der Issue-Antwort
    /// und lehnt permanent ab, bevor der assignees-Endpunkt geschrieben wird.</summary>
    [Fact]
    public async Task AssignViewerToIssueAsync_PullRequestBehindIssueNumber_ThrowsPermanentWithoutWrite()
    {
        var api = new FakeGitHubEventApi();
        Identity(api);
        api.Add("issues/7", new
        {
            id = 7007,
            node_id = "PR_7",
            html_url = "https://github.com/owner/repo/pull/7",
            pull_request = new { url = "https://api.github.com/repos/owner/repo/pulls/7" },
            assignees = Array.Empty<object>(),
        });

        var error = await Assert.ThrowsAsync<ScmProviderException>(
            () => Plugin(api).AssignViewerToIssueAsync(
                new ScmEventReference(Repository, ScmReferenceKind.Issue, 7), TestContext.Current.CancellationToken));

        error.FailureKind.Should().Be(ScmProviderFailureKind.Permanent);
        api.Requests.Should().HaveCount(2, "nur Auflösung und Issue-Lesung dürfen ausgeführt werden");
        api.Requests.Should().NotContain(x => x.Method == "POST" && x.Endpoint.Contains("/assignees", StringComparison.Ordinal));
        api.AssertComplete();
    }

    /// <summary>Auch der eigenständige Zuweisungspfad verifiziert Konto und Schreibberechtigung frisch;
    /// eine geänderte Viewer-ID oder fehlendes CanWrite stoppt bereits vor der Issue-Lesung.</summary>
    [Theory]
    [InlineData("U_anderer", "WRITE")]
    [InlineData("U_1", "READ")]
    public async Task AssignViewerToIssueAsync_IdentityOrCanWriteMismatch_ThrowsPermissionBeforeAnyWrite(string viewerId, string viewerPermission)
    {
        var api = new FakeGitHubEventApi();
        Identity(api, viewerId, viewerPermission);

        var error = await Assert.ThrowsAsync<ScmProviderException>(
            () => Plugin(api).AssignViewerToIssueAsync(
                new ScmEventReference(Repository, ScmReferenceKind.Issue, 7), TestContext.Current.CancellationToken));

        error.FailureKind.Should().Be(ScmProviderFailureKind.Permission);
        api.Requests.Should().ContainSingle("die frische Auflösung entscheidet vor jedem weiteren Zugriff");
        api.AssertComplete();
    }

    /// <summary>Der Identitätswächter bricht vor jeder Schreibwirkung ab, wenn die frisch verifizierte
    /// Viewer-Identität nicht mehr zum persistierten Ereigniskonto passt.</summary>
    [Fact]
    public async Task ExecuteResponseAsync_ChangedViewerIdentity_ThrowsPermissionBeforeAnyWrite()
    {
        var api = new FakeGitHubEventApi();
        Identity(api, viewerId: "U_anderer");
        var request = CommentRequest();

        var error = await Assert.ThrowsAsync<ScmProviderException>(
            () => Plugin(api).ExecuteResponseAsync(request, TestContext.Current.CancellationToken));

        error.FailureKind.Should().Be(ScmProviderFailureKind.Permission);
        api.Requests.Should().ContainSingle("die Identitätsverifikation liegt vor Reconcile und Schreibzugriff");
        api.AssertComplete();
    }

    /// <summary>Ohne frisch verifizierte Schreibberechtigung wird die Aktion als Permission-Fehler
    /// abgelehnt; selbst der Reconcile-Lesepfad und erst recht die Mutation bleiben unausgeführt.</summary>
    [Fact]
    public async Task ExecuteResponseAsync_WithoutCanWrite_ThrowsPermissionBeforeAnyWrite()
    {
        var api = new FakeGitHubEventApi();
        Identity(api, viewerPermission: "READ");
        var request = CommentRequest();

        var error = await Assert.ThrowsAsync<ScmProviderException>(
            () => Plugin(api).ExecuteResponseAsync(request, TestContext.Current.CancellationToken));

        error.FailureKind.Should().Be(ScmProviderFailureKind.Permission);
        api.Requests.Should().ContainSingle("CanWrite wird vor jeder weiteren Ereignisaktion geprüft");
        api.AssertComplete();
    }

    /// <summary>Ein Issue-Body-Update erkennt die GitHub-Nummernüberlappung von Issues und Pull Requests:
    /// Das pull_request-Feld macht die Referenz permanent unzulässig und verhindert den PATCH.</summary>
    [Fact]
    public async Task ExecuteResponseAsync_IssueBodyUpdateOnPullRequest_ThrowsPermanentWithoutPatch()
    {
        var api = new FakeGitHubEventApi();
        Identity(api);
        api.Add("issues/7", new
        {
            id = 7007,
            node_id = "PR_7",
            html_url = "https://github.com/owner/repo/pull/7",
            body = "Pull-Request-Text",
            pull_request = new { url = "https://api.github.com/repos/owner/repo/pulls/7" },
        });
        var request = new ScmResponseRequest(
            new ScmEventReference(Repository, ScmReferenceKind.Issue, 7),
            "action-body-1", ScmResponseKind.IssueBodyUpdate, Body: "ersetzt");

        var error = await Assert.ThrowsAsync<ScmProviderException>(
            () => Plugin(api).ExecuteResponseAsync(request, TestContext.Current.CancellationToken));

        error.FailureKind.Should().Be(ScmProviderFailureKind.Permanent);
        api.Requests.Should().HaveCount(2, "nur Auflösung und Reconcile-Lesung dürfen ausgeführt werden");
        api.Requests.Should().NotContain(x => x.Method == "PATCH");
        api.AssertComplete();
    }

    private static ScmResponseRequest CommentRequest()
        => new(new ScmEventReference(Repository, ScmReferenceKind.Issue, 7),
            "action-comment-1", ScmResponseKind.Comment, Body: "Kommentar");

    private static GitHubPlugin Plugin(FakeGitHubEventApi api)
        => new(Mock.Of<ICliRunner>(), Mock.Of<ICredentialStore>(), NullLogger<GitHubPlugin>.Instance,
            api, null, netrcPath: GitHubPluginTests.CreateMissingNetrcPath());

    private static void Identity(FakeGitHubEventApi api, string viewerId = "U_1", string viewerPermission = "WRITE")
    {
        api.AddGraph(new
        {
            viewer = new { id = viewerId, login = "viewer" },
            repository = new
            {
                id = "R_1",
                databaseId = 12345,
                name = "repo",
                owner = new { id = "U_owner", login = "owner" },
                viewerPermission,
            },
        });
    }
}
