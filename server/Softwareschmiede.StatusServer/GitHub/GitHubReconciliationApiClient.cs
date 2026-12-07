using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Liest repository-bezogene Aktivität verwalteter GitHub-App-Installationen
/// für die Reconciliation. Der Client erzeugt bewusst webhook-äquivalente Rohpayloads,
/// damit die fachliche Abbildung ausschließlich im bereits vorhandenen
/// <see cref="GitHubWebhookEventTransformer"/> liegt und Aufträge denselben
/// deduplizierenden EventKey erhalten wie signaturvalidierte Webhooks.</summary>
public sealed class GitHubReconciliationApiClient
{
    private const int PageSize = 100;

    private readonly HttpClient _httpClient;
    private readonly GitHubAppAuthService _authService;

    /// <summary>Erstellt den Reconciliation-API-Client.</summary>
    /// <param name="httpClient">Der für die GitHub-API konfigurierte HTTP-Client.</param>
    /// <param name="authService">Der Authentifizierungs-Service für Installations-Token.</param>
    public GitHubReconciliationApiClient(HttpClient httpClient, GitHubAppAuthService authService)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(authService);
        _httpClient = httpClient;
        _authService = authService;
    }

    /// <summary>Listet die seit einem Zeitpunkt erzeugten freigegebenen Aktivitäten eines
    /// Repositories als webhook-äquivalente Payloads. Der Zeitpunkt ist bewusst ein
    /// Aktivitäts-/Aktualisierungsfilter der GitHub-API; die eigentliche fachliche
    /// Entscheidung trifft der <c>created_at</c>-Vergleich in diesem Client.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische GitHub-Installations-Id.</param>
    /// <param name="repositoryFullName">Der vollständige Repository-Name (<c>besitzer/name</c>).</param>
    /// <param name="sinceUtc">Der untere Aktivitätszeitpunkt inklusive gewünschter Überlappung.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die webhook-äquivalenten Aktivitätskandidaten in Erstellungsreihenfolge.</returns>
    public async Task<IReadOnlyList<GitHubReconciliationCandidate>> ListCreatedActivityAsync(
        Guid connectionId,
        long installationId,
        string repositoryFullName,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryFullName);
        if (installationId <= 0)
            throw new ArgumentOutOfRangeException(nameof(installationId));

        var parts = repositoryFullName.Split('/', 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
            throw new ArgumentException("Der Repository-Name muss im Format besitzer/name vorliegen.", nameof(repositoryFullName));

        var token = await _authService
            .CreateInstallationAccessTokenAsync(connectionId, installationId, cancellationToken)
            .ConfigureAwait(false);
        var owner = Uri.EscapeDataString(parts[0]);
        var name = Uri.EscapeDataString(parts[1]);
        var repositoryPath = $"repos/{owner}/{name}";
        var repositoryJson = await GetJsonAsync(repositoryPath, token.Token, cancellationToken)
            .ConfigureAwait(false);

        var candidates = new List<GitHubReconciliationCandidate>();
        await AddIssueDescriptionsAsync(
                candidates, repositoryPath, repositoryJson, installationId, token.Token, sinceUtc, cancellationToken)
            .ConfigureAwait(false);
        await AddPullRequestDescriptionsAsync(
                candidates, repositoryPath, repositoryJson, installationId, token.Token, sinceUtc, cancellationToken)
            .ConfigureAwait(false);
        await AddIssueCommentsAsync(
                candidates, repositoryPath, repositoryJson, installationId, token.Token, sinceUtc, cancellationToken)
            .ConfigureAwait(false);

        return candidates
            .OrderBy(c => c.CreatedAtUtc)
            .ThenBy(c => c.EventType, StringComparer.Ordinal)
            .ToList();
    }

    private async Task AddIssueDescriptionsAsync(
        List<GitHubReconciliationCandidate> candidates,
        string repositoryPath,
        string repositoryJson,
        long installationId,
        string token,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken)
    {
        var since = Uri.EscapeDataString(sinceUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        await foreach (var issue in EnumeratePagedArrayAsync(
                $"{repositoryPath}/issues?state=all&since={since}&per_page={PageSize}",
                token,
                cancellationToken)
            .ConfigureAwait(false))
        {
            // Pull Requests erscheinen in der Issues-API ebenfalls, besitzen dort aber
            // nicht die webhook-konsistente Pull-Request-Sicht. Sie werden über den
            // separaten Pulls-Endpunkt gelesen.
            if (issue.TryGetProperty("pull_request", out var pullRequestMarker)
                && pullRequestMarker.ValueKind == JsonValueKind.Object)
                continue;

            var created = RequiredDate(issue, "created_at", "Issue");
            if (created < sinceUtc)
                continue;

            candidates.Add(new GitHubReconciliationCandidate(
                "issues",
                created,
                BuildPayload(
                    action: "opened",
                    repositoryJson,
                    installationId,
                    referenceJson: null,
                    contentProperty: "issue",
                    contentJson: issue.GetRawText())));
        }
    }

    private async Task AddPullRequestDescriptionsAsync(
        List<GitHubReconciliationCandidate> candidates,
        string repositoryPath,
        string repositoryJson,
        long installationId,
        string token,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken)
    {
        await foreach (var pullRequest in EnumeratePagedArrayAsync(
                $"{repositoryPath}/pulls?state=all&sort=updated&direction=desc&per_page={PageSize}",
                token,
                cancellationToken)
            .ConfigureAwait(false))
        {
            var updated = RequiredDate(pullRequest, "updated_at", "Pull Request");
            if (updated < sinceUtc)
            {
                // Der Endpunkt ist nach updated absteigend sortiert; alle folgenden
                // Einträge liegen erst recht außerhalb des Scanfensters.
                break;
            }

            var created = RequiredDate(pullRequest, "created_at", "Pull Request");
            if (created < sinceUtc)
                continue;

            candidates.Add(new GitHubReconciliationCandidate(
                "pull_request",
                created,
                BuildPayload(
                    action: "opened",
                    repositoryJson,
                    installationId,
                    referenceJson: null,
                    contentProperty: "pull_request",
                    contentJson: pullRequest.GetRawText())));
        }
    }

    private async Task AddIssueCommentsAsync(
        List<GitHubReconciliationCandidate> candidates,
        string repositoryPath,
        string repositoryJson,
        long installationId,
        string token,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken)
    {
        var since = Uri.EscapeDataString(sinceUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        var references = new Dictionary<int, string>();
        await foreach (var comment in EnumeratePagedArrayAsync(
                $"{repositoryPath}/issues/comments?since={since}&per_page={PageSize}",
                token,
                cancellationToken)
            .ConfigureAwait(false))
        {
            var created = RequiredDate(comment, "created_at", "Issue-Kommentar");
            if (created < sinceUtc)
                continue;

            var referenceNumber = ReadReferenceNumber(comment);
            if (!references.TryGetValue(referenceNumber, out var referenceJson))
            {
                referenceJson = await GetJsonAsync(
                        $"{repositoryPath}/issues/{referenceNumber.ToString(CultureInfo.InvariantCulture)}",
                        token,
                        cancellationToken)
                    .ConfigureAwait(false);
                references[referenceNumber] = referenceJson;
            }

            candidates.Add(new GitHubReconciliationCandidate(
                "issue_comment",
                created,
                BuildPayload(
                    action: "created",
                    repositoryJson,
                    installationId,
                    referenceJson,
                    contentProperty: "comment",
                    contentJson: comment.GetRawText())));
        }
    }

    private async IAsyncEnumerable<JsonElement> EnumeratePagedArrayAsync(
        string pathAndQuery,
        string token,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var separator = pathAndQuery.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        for (var page = 1; ; page++)
        {
            var body = await GetJsonAsync(
                    pathAndQuery + separator + "page=" + page.ToString(CultureInfo.InvariantCulture),
                    token,
                    cancellationToken)
                .ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new GitHubAppInstallationApiException(
                    $"Die GitHub-Antwort auf '{pathAndQuery}' ist kein JSON-Array.");
            }

            var count = 0;
            foreach (var element in document.RootElement.EnumerateArray())
            {
                count++;
                yield return element.Clone();
            }

            if (count < PageSize)
                yield break;
        }
    }

    private async Task<string> GetJsonAsync(
        string pathAndQuery,
        string token,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new GitHubAppInstallationApiException(
                $"GitHub lehnte den Reconciliation-Abruf '{pathAndQuery}' mit HTTP {(int)response.StatusCode} ab.",
                response.StatusCode);
        }

        return body;
    }

    private static byte[] BuildPayload(
        string action,
        string repositoryJson,
        long installationId,
        string? referenceJson,
        string contentProperty,
        string contentJson)
    {
        var payload = new JsonObject
        {
            ["action"] = action,
            ["repository"] = JsonNode.Parse(repositoryJson),
            ["installation"] = new JsonObject
            {
                ["id"] = installationId,
            },
        };
        if (referenceJson is not null)
            payload["issue"] = JsonNode.Parse(referenceJson);
        payload[contentProperty] = JsonNode.Parse(contentJson);
        return Encoding.UTF8.GetBytes(payload.ToJsonString());
    }

    private static int ReadReferenceNumber(JsonElement comment)
    {
        if (!comment.TryGetProperty("issue_url", out var issueUrlElement)
            || issueUrlElement.ValueKind != JsonValueKind.String
            || !Uri.TryCreate(issueUrlElement.GetString(), UriKind.Absolute, out var issueUrl))
        {
            throw new GitHubAppInstallationApiException(
                "Ein Issue-Kommentar der Reconciliation enthält keine gültige issue_url.");
        }

        var lastSegment = issueUrl.AbsolutePath.TrimEnd('/').Split('/')[^1];
        if (!int.TryParse(lastSegment, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1)
        {
            throw new GitHubAppInstallationApiException(
                "Die issue_url eines Reconciliation-Kommentars endet nicht auf eine positive Referenznummer.");
        }

        return number;
    }

    private static DateTimeOffset RequiredDate(JsonElement element, string property, string resourceName)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
            && value.TryGetDateTimeOffset(out var date))
        {
            return date.ToUniversalTime();
        }

        throw new GitHubAppInstallationApiException(
            $"Die GitHub-Reconciliation konnte das Zeitfeld '{property}' von {resourceName} nicht lesen.");
    }
}

/// <summary>Ein webhook-äquivalenter Kandidat der API-Reconciliation.</summary>
/// <param name="EventType">Der GitHub-Ereignistyp (<c>issues</c>, <c>pull_request</c> oder <c>issue_comment</c>).</param>
/// <param name="CreatedAtUtc">Der Erstellungszeitpunkt der beobachteten Ressource.</param>
/// <param name="Payload">Die exakt serialisierte webhook-äquivalente JSON-Payload.</param>
public sealed record GitHubReconciliationCandidate(
    string EventType,
    DateTimeOffset CreatedAtUtc,
    byte[] Payload);
