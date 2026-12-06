using System.Globalization;
using System.Text.Json;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Transformiert die drei freigegebenen GitHub-Webhook-Ereignisse in das
/// generische SCM-Ereignismodell. Der Transformer lädt niemals GitHub-Ressourcen nach;
/// er verwendet ausschließlich den signaturvalidierten Payload und die bereits bekannte
/// Installation↔Repository-Zuordnung.</summary>
public sealed class GitHubWebhookEventTransformer
{
    private const string Host = "github.com";
    private const string ProviderPrefix = "Softwareschmiede.GitHub";
    private const string AppViewerLogin = "github-app";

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
    /// <param name="rawPayload">Der exakte rohe JSON-Payload.</param>
    /// <param name="sourceDeliveryKey">Die Delivery-Kennung zu Diagnosezwecken.</param>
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
            var supported = (eventType.Trim(), action) switch
            {
                ("issues", "opened") => true,
                ("issue_comment", "created") => true,
                ("pull_request", "opened") => true,
                _ => false,
            };
            if (!supported)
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

            JsonElement content;
            ScmReferenceKind referenceKind;
            ScmContentKind contentKind;
            int referenceNumber;
            string referenceNodeId;
            string? remoteCommentId = null;
            switch (eventType.Trim())
            {
                case "issues":
                    content = Object(root, "issue");
                    if (OptionalObject(content, "pull_request").ValueKind == JsonValueKind.Object)
                        throw Error("Ein issues.opened-Payload darf keine Pull-Request-Referenz sein.");
                    referenceKind = ScmReferenceKind.Issue;
                    contentKind = ScmContentKind.Description;
                    referenceNumber = Int32(content, "number");
                    referenceNodeId = Required(content, "node_id");
                    break;
                case "pull_request":
                    content = Object(root, "pull_request");
                    referenceKind = ScmReferenceKind.PullRequest;
                    contentKind = ScmContentKind.Description;
                    referenceNumber = Int32(content, "number");
                    referenceNodeId = Required(content, "node_id");
                    break;
                default:
                    var issue = Object(root, "issue");
                    content = Object(root, "comment");
                    referenceKind = OptionalObject(issue, "pull_request").ValueKind == JsonValueKind.Object
                        ? ScmReferenceKind.PullRequest
                        : ScmReferenceKind.Issue;
                    contentKind = ScmContentKind.IssueComment;
                    referenceNumber = Int32(issue, "number");
                    referenceNodeId = Required(issue, "node_id");
                    remoteCommentId = Scalar(content, "id");
                    break;
            }

            var ownerElement = Object(repositoryElement, "owner");
            var viewerId = installationId.ToString(CultureInfo.InvariantCulture);
            var scmRepository = new ScmEventRepository(
                ProviderPrefix,
                Host,
                repositoryNodeId,
                parts[0],
                parts[1],
                String(ownerElement, "node_id") ?? Scalar(ownerElement, "id"),
                viewerId,
                AppViewerLogin,
                CanWrite: false,
                Account: ScmAccountMode.UserAccount,
                NumericRepositoryId: repositoryNumericId.ToString(CultureInfo.InvariantCulture));
            var reference = new ScmEventReference(scmRepository, referenceKind, referenceNumber);
            var author = Object(content, "user");
            var created = Date(content, "created_at");
            var updated = Date(content, "updated_at");
            var body = String(content, "body") ?? string.Empty;
            var url = String(content, "html_url") ?? throw Error("Die HTML-URL des Inhalts fehlt.");
            var observation = new ScmEventObservation(
                reference,
                contentKind,
                Required(content, "node_id"),
                remoteCommentId,
                created,
                updated,
                LastEditedAt: null,
                String(author, "node_id") ?? Scalar(author, "id"),
                String(author, "login"),
                EditorId: null,
                EditorLogin: null,
                body,
                url,
                _timeProvider.GetUtcNow());
            var installationKey = $"github-app/{connectionId:N}/installation/{installationId.ToString(CultureInfo.InvariantCulture)}";
            var input = new ScmWorkOrderInput(
                installationKey,
                eventType.Trim() + "." + action,
                referenceNodeId,
                observation,
                sourceDeliveryKey);
            return new GitHubWebhookTransformationResult(true, input);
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
