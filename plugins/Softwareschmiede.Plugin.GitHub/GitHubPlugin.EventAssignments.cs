using System.Text.Json;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.Infrastructure.Plugins;

public sealed partial class GitHubPlugin
{
    /// <inheritdoc />
    public async Task<ScmResponseResult> AssignViewerToIssueAsync(ScmEventReference reference, CancellationToken ct = default)
    {
        ValidateReference(reference);
        if (reference.Kind != ScmReferenceKind.Issue)
            throw Permanent("Selbstzuweisung benötigt eine Issue-Referenz.");
        var repository = reference.Repository;
        var client = ClientFor(repository.Account);
        // Wie beim Antwortkanal: Ein umbenanntes/ersetztes Repository oder ein gewechseltes Konto
        // darf eine persistierte Aktion niemals auf ein fremdes Ziel umleiten.
        var current = await GetEventRepositoryAsync(new(Guid.NewGuid(), PluginPrefix,
            $"https://{repository.Host}/{repository.Owner}/{repository.Name}", repository.Account), ct);
        if (current.RepositoryId != repository.RepositoryId || current.ViewerId != repository.ViewerId)
            throw new ScmProviderException(ScmProviderFailureKind.Permission, "Repository- oder Benutzeridentität hat sich geändert.");
        if (!current.CanWrite)
            throw new ScmProviderException(ScmProviderFailureKind.Permission, "GitHub-Schreibberechtigung fehlt.");

        var endpoint = $"{RepositoryEndpoint(repository)}/issues/{reference.Number}";
        var issue = await EventApiAsync(client, repository.Host, "GET", endpoint, null, false, ct);
        if (issue.ValueKind != JsonValueKind.Object)
            throw Permanent("Unvollständige GitHub-Antwort.");
        if (Object(issue, "pull_request").ValueKind == JsonValueKind.Object)
            throw Permanent("Die Referenz ist kein Issue.");
        if (HasViewerAssignee(issue, repository))
            return new(Required(issue, "node_id"), String(issue, "html_url"), AlreadyExisted: true);

        var updated = await EventApiAsync(client, repository.Host, "POST", endpoint + "/assignees",
            new { assignees = new[] { repository.ViewerLogin } }, true, ct);
        if (updated.ValueKind != JsonValueKind.Object)
            throw new ScmProviderException(ScmProviderFailureKind.Temporary,
                "GitHub-Zuweisungsantwort ist unvollständig.", outcomeUncertain: true);
        if (!HasViewerAssignee(updated, repository))
            throw new ScmProviderException(ScmProviderFailureKind.Temporary,
                "GitHub-Zuweisungsantwort bestätigt das Ereigniskonto nicht als Assignee.", outcomeUncertain: true);
        return new(Required(updated, "node_id"), String(updated, "html_url"), AlreadyExisted: false);
    }

    private static bool HasViewerAssignee(JsonElement issue, ScmEventRepository repository)
    {
        var assignees = Object(issue, "assignees");
        if (assignees.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var assignee in assignees.EnumerateArray())
        {
            if (IsViewer(repository, String(assignee, "node_id"), String(assignee, "login")))
                return true;
        }
        return false;
    }
}
