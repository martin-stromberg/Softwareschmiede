using System.Globalization;
using System.Net;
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
    private static readonly string[] FailingWorkflowConclusions =
        ["failure", "timed_out", "startup_failure", "action_required"];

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

    /// <summary>Listet die seit einem Zeitpunkt eingetretenen freigegebenen Aktivitäten
    /// und Zustandsübergänge eines Repositories als webhook-äquivalente Payloads.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische GitHub-Installations-Id.</param>
    /// <param name="repositoryFullName">Der vollständige Repository-Name (<c>besitzer/name</c>).</param>
    /// <param name="sinceUtc">Der untere Aktivitätszeitpunkt inklusive gewünschter Überlappung.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die webhook-äquivalenten Aktivitätskandidaten in fachlicher Zeitreihenfolge.</returns>
    public async Task<IReadOnlyList<GitHubReconciliationCandidate>> ListActivityAsync(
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
        var updatedPullRequests = new List<(int Number, string DetailJson)>();
        await AddIssueActivityAsync(
                candidates, repositoryPath, repositoryJson, installationId, token.Token, sinceUtc, cancellationToken)
            .ConfigureAwait(false);
        await AddPullRequestActivityAsync(
                candidates, updatedPullRequests, repositoryPath, repositoryJson, installationId, token.Token, sinceUtc, cancellationToken)
            .ConfigureAwait(false);
        await AddIssueCommentsAsync(
                candidates, repositoryPath, repositoryJson, installationId, token.Token, sinceUtc, cancellationToken)
            .ConfigureAwait(false);
        await AddPullRequestReviewCommentsAsync(
                candidates, updatedPullRequests, repositoryPath, repositoryJson, installationId, token.Token, sinceUtc, cancellationToken)
            .ConfigureAwait(false);
        await AddPullRequestReviewsAsync(
                candidates, updatedPullRequests, repositoryPath, repositoryJson, installationId, sinceUtc, token.Token, cancellationToken)
            .ConfigureAwait(false);
        await AddDependabotAlertActivityAsync(
                candidates, repositoryPath, repositoryJson, installationId, token.Token, sinceUtc, cancellationToken)
            .ConfigureAwait(false);
        await AddWorkflowRunActivityAsync(
                candidates, repositoryPath, repositoryJson, installationId, token.Token, sinceUtc, cancellationToken)
            .ConfigureAwait(false);

        return candidates
            .OrderBy(c => c.CreatedAtUtc)
            .ThenBy(c => c.EventType, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Kompatibilitätsname des ursprünglichen Erstellungsereignis-Scans.
    /// Die Implementierung liefert inzwischen alle unterstützten Aktivitäten und
    /// Zustandsübergänge; der Name bleibt für ältere interne Aufrufer erhalten.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische GitHub-Installations-Id.</param>
    /// <param name="repositoryFullName">Der vollständige Repository-Name.</param>
    /// <param name="sinceUtc">Der untere Aktivitätszeitpunkt.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die webhook-äquivalenten Aktivitätskandidaten.</returns>
    public Task<IReadOnlyList<GitHubReconciliationCandidate>> ListCreatedActivityAsync(
        Guid connectionId,
        long installationId,
        string repositoryFullName,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken = default)
        => ListActivityAsync(connectionId, installationId, repositoryFullName, sinceUtc, cancellationToken);

    private async Task AddIssueActivityAsync(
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

            var issueJson = issue.GetRawText();
            var created = RequiredDate(issue, "created_at", "Issue");
            if (created >= sinceUtc)
            {
                candidates.Add(new GitHubReconciliationCandidate(
                    "issues",
                    created,
                    BuildPayload(
                        action: "opened",
                        repositoryJson,
                        installationId,
                        referenceJson: null,
                        contentProperty: "issue",
                        contentJson: issueJson,
                        additionalObjects: CreateSenderFromUser(issue))));
            }

            await AddTimelineStateTransitionsAsync(
                    candidates,
                    repositoryPath,
                    repositoryJson,
                    installationId,
                    token,
                    sinceUtc,
                    issue,
                    issueJson,
                    isPullRequest: false,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task AddPullRequestActivityAsync(
        List<GitHubReconciliationCandidate> candidates,
        List<(int Number, string DetailJson)> updatedPullRequests,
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

            var number = RequiredInt32(pullRequest, "number", "Pull Request");
            var detailJson = await GetJsonAsync(
                    $"{repositoryPath}/pulls/{number.ToString(CultureInfo.InvariantCulture)}",
                    token,
                    cancellationToken)
                .ConfigureAwait(false);
            using var detailDocument = JsonDocument.Parse(detailJson);
            var detail = detailDocument.RootElement;
            updatedPullRequests.Add((number, detailJson));

            var created = RequiredDate(detail, "created_at", "Pull Request");
            if (created >= sinceUtc)
            {
                candidates.Add(new GitHubReconciliationCandidate(
                    "pull_request",
                    created,
                    BuildPayload(
                        action: "opened",
                        repositoryJson,
                        installationId,
                        referenceJson: null,
                        contentProperty: "pull_request",
                        contentJson: detailJson,
                        additionalObjects: CreateSenderFromUser(detail))));
            }

            await AddTimelineStateTransitionsAsync(
                    candidates,
                    repositoryPath,
                    repositoryJson,
                    installationId,
                    token,
                    sinceUtc,
                    detail,
                    detailJson,
                    isPullRequest: true,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task AddTimelineStateTransitionsAsync(
        List<GitHubReconciliationCandidate> candidates,
        string repositoryPath,
        string repositoryJson,
        long installationId,
        string token,
        DateTimeOffset sinceUtc,
        JsonElement resource,
        string resourceJson,
        bool isPullRequest,
        CancellationToken cancellationToken)
    {
        var number = RequiredInt32(resource, "number", isPullRequest ? "Pull Request" : "Issue");
        await foreach (var timelineEvent in EnumeratePagedArrayAsync(
                $"{repositoryPath}/issues/{number.ToString(CultureInfo.InvariantCulture)}/timeline?per_page={PageSize}",
                token,
                cancellationToken)
            .ConfigureAwait(false))
        {
            if (timelineEvent.ValueKind != JsonValueKind.Object)
                continue;
            var timelineEventName = String(timelineEvent, "event");
            var action = timelineEventName switch
            {
                "assigned" => "assigned",
                "closed" => "closed",
                // Die Timeline markiert zusammengeführte Pull Requests als eigenes
                // `merged`-Ereignis; der webhook-äquivalente Vertragsaktionstyp bleibt
                // dafür wie beim ungemergten Schließen `closed`. Die Unterscheidung
                // treibt der Transformer anschließend über `merged`/`merged_at` des
                // vollständigen PR-Objekts.
                "merged" when isPullRequest => "closed",
                "reopened" when !isPullRequest => "reopened",
                "review_requested" when isPullRequest => "review_requested",
                _ => null,
            };
            if (action is null)
                continue;

            var occurred = OptionalDate(timelineEvent, "created_at");
            if (occurred is null || occurred.Value < sinceUtc)
                continue;

            // Der Transformer bestimmt Zustandszeitpunkte webhook-konform aus der
            // Ressource. Für API-Snapshots wird deshalb eine fachlich äquivalente
            // Ressourcenansicht mit dem Timeline-Zeitpunkt erzeugt.
            var replacements = new Dictionary<string, JsonNode?>
            {
                ["updated_at"] = occurred.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            };
            if (action == "closed")
            {
                var occurredText = occurred.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
                replacements["state"] = "closed";
                replacements["closed_at"] = occurredText;
                if (isPullRequest)
                {
                    // Die API liefert nur den aktuellen Endzustand des Pull Requests.
                    // Bei close/reopen/close-Verläufen wäre das sonst der jüngere
                    // Abschlusszeitpunkt auch für den früheren Timeline-Kandidaten;
                    // bei einem späteren Merge würde der frühere ungemergte Close
                    // sogar als merged interpretiert. Die Timeline-Art ist deshalb
                    // authoritative für die Merge-Diskriminatoren dieses Übergangs.
                    if (timelineEventName == "merged")
                    {
                        replacements["merged"] = JsonValue.Create(true);
                        replacements["merged_at"] = occurredText;
                    }
                    else
                    {
                        replacements["merged"] = JsonValue.Create(false);
                        replacements["merged_at"] = null;
                        replacements["merge_commit_sha"] = null;
                    }
                }
                else
                {
                    // Auch der Issue-Close-Reason ist übergangsspezifisch und kann sich
                    // über close/reopen/close-Zyklen ändern. Fehlt das Feld in einer
                    // älteren Timeline-Antwort, ist null ehrlicher als der aktuelle
                    // Endzustand der Ressource.
                    var stateReason = String(timelineEvent, "state_reason");
                    replacements["state_reason"] = stateReason is null ? null : JsonValue.Create(stateReason);
                }
            }
            var stateResourceJson = WithJsonProperties(resourceJson, replacements);
            var additionalObjects = new Dictionary<string, string?>();
            CopyObjectProperty(timelineEvent, "actor", "sender", additionalObjects);
            if (!additionalObjects.ContainsKey("sender"))
                CopyObjectProperty(timelineEvent, "review_requester", "sender", additionalObjects);
            CopyObjectProperty(timelineEvent, "assignee", "assignee", additionalObjects);
            CopyObjectProperty(timelineEvent, "requested_reviewer", "requested_reviewer", additionalObjects);
            CopyObjectProperty(timelineEvent, "requested_team", "requested_team", additionalObjects);

            candidates.Add(new GitHubReconciliationCandidate(
                isPullRequest ? "pull_request" : "issues",
                occurred.Value,
                BuildPayload(
                    action,
                    repositoryJson,
                    installationId,
                    referenceJson: null,
                    contentProperty: isPullRequest ? "pull_request" : "issue",
                    contentJson: stateResourceJson,
                    additionalObjects)));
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
                    contentJson: comment.GetRawText(),
                    additionalObjects: CreateSenderFromUser(comment))));
        }
    }

    private async Task AddPullRequestReviewCommentsAsync(
        List<GitHubReconciliationCandidate> candidates,
        List<(int Number, string DetailJson)> updatedPullRequests,
        string repositoryPath,
        string repositoryJson,
        long installationId,
        string token,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken)
    {
        var since = Uri.EscapeDataString(sinceUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        var pullRequestCache = updatedPullRequests.ToDictionary(p => p.Number, p => p.DetailJson);
        await foreach (var comment in EnumeratePagedArrayAsync(
                $"{repositoryPath}/pulls/comments?since={since}&per_page={PageSize}",
                token,
                cancellationToken)
            .ConfigureAwait(false))
        {
            var created = RequiredDate(comment, "created_at", "Pull-Request-Review-Kommentar");
            if (created < sinceUtc)
                continue;
            var number = ReadPullRequestNumber(comment);
            if (!pullRequestCache.TryGetValue(number, out var pullRequestJson))
            {
                pullRequestJson = await GetJsonAsync(
                        $"{repositoryPath}/pulls/{number.ToString(CultureInfo.InvariantCulture)}",
                        token,
                        cancellationToken)
                    .ConfigureAwait(false);
                pullRequestCache[number] = pullRequestJson;
            }

            candidates.Add(new GitHubReconciliationCandidate(
                "pull_request_review_comment",
                created,
                BuildPayload(
                    "created",
                    repositoryJson,
                    installationId,
                    referenceJson: null,
                    contentProperty: "comment",
                    contentJson: comment.GetRawText(),
                    new Dictionary<string, string?>
                    {
                        ["pull_request"] = pullRequestJson,
                        ["sender"] = RawObjectProperty(comment, "user"),
                    })));
        }
    }

    private async Task AddPullRequestReviewsAsync(
        List<GitHubReconciliationCandidate> candidates,
        List<(int Number, string DetailJson)> updatedPullRequests,
        string repositoryPath,
        string repositoryJson,
        long installationId,
        DateTimeOffset sinceUtc,
        string token,
        CancellationToken cancellationToken)
    {
        foreach (var (number, detailJson) in updatedPullRequests)
        {
            await foreach (var review in EnumeratePagedArrayAsync(
                    $"{repositoryPath}/pulls/{number.ToString(CultureInfo.InvariantCulture)}/reviews?per_page={PageSize}",
                    token,
                    cancellationToken)
                .ConfigureAwait(false))
            {
                var submitted = OptionalDate(review, "submitted_at");
                if (submitted is null || submitted.Value < sinceUtc)
                    continue;
                if (string.IsNullOrWhiteSpace(String(review, "body")))
                    continue;

                candidates.Add(new GitHubReconciliationCandidate(
                    "pull_request_review",
                    submitted.Value,
                    BuildPayload(
                        "submitted",
                        repositoryJson,
                        installationId,
                        referenceJson: null,
                        contentProperty: "review",
                        contentJson: review.GetRawText(),
                        new Dictionary<string, string?>
                        {
                            ["pull_request"] = detailJson,
                            ["sender"] = RawObjectProperty(review, "user"),
                        })));
            }
        }
    }

    private async Task AddDependabotAlertActivityAsync(
        List<GitHubReconciliationCandidate> candidates,
        string repositoryPath,
        string repositoryJson,
        long installationId,
        string token,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken)
    {
        await foreach (var alert in EnumeratePagedArrayAsync(
                $"{repositoryPath}/dependabot/alerts?state=all&per_page={PageSize}",
                token,
                cancellationToken)
            .ConfigureAwait(false))
        {
            var created = RequiredDate(alert, "created_at", "Dependabot-Alert");
            if (created >= sinceUtc)
                AddAlertCandidate("created", created);

            AddTimedAlertCandidate("fixed", "fixed_at");
            AddTimedAlertCandidate("dismissed", "dismissed_at");
            AddTimedAlertCandidate("auto_dismissed", "auto_dismissed_at");

            var state = String(alert, "state");
            var updated = OptionalDate(alert, "updated_at");
            if (updated >= sinceUtc && created < sinceUtc && state == "open")
            {
                // Die Alerts-API besitzt keine einzelne Wiedereröffnungsaktion. Ein
                // erneut offener, vor dem Fenster erzeugter Alert wird daher als die
                // webhook-kompatible Wiedereröffnungsklasse auto_reopened abgebildet;
                // der fachliche Schlüssel bleibt über den Zeitpunkt deduplizierbar.
                AddAlertCandidate("auto_reopened", updated!.Value);
            }
            if (updated >= sinceUtc && state == "withdrawn")
                AddAlertCandidate("withdrawn", updated!.Value);

            void AddTimedAlertCandidate(string action, string property)
            {
                var occurred = OptionalDate(alert, property);
                if (occurred >= sinceUtc)
                    AddAlertCandidate(action, occurred!.Value);
            }

            void AddAlertCandidate(string action, DateTimeOffset occurred)
                => candidates.Add(new GitHubReconciliationCandidate(
                    "dependabot_alert",
                    occurred,
                    BuildPayload(
                        action,
                        repositoryJson,
                        installationId,
                        referenceJson: null,
                        contentProperty: "alert",
                        contentJson: alert.GetRawText(),
                        additionalObjects: CreateSenderFromUser(alert))));
        }
    }

    private async Task AddWorkflowRunActivityAsync(
        List<GitHubReconciliationCandidate> candidates,
        string repositoryPath,
        string repositoryJson,
        long installationId,
        string token,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken)
    {
        // GitHub bietet für Workflow-Runs keinen serverseitigen updated-at-Filter.
        // Für Verlustfreiheit bei beliebig spät abschließenden Läufen wird die Liste
        // daher vollständig paginiert; das Rate-Limit-/Checkpoint-Verhalten verhindert
        // dabei Teilfortschritt. Der fachliche Filter ist das Abschluss-/updated_at-Datum.
        await foreach (var run in EnumeratePagedWorkflowRunsAsync(
                $"{repositoryPath}/actions/runs?per_page={PageSize}",
                token,
                cancellationToken)
            .ConfigureAwait(false))
        {
            if (!string.Equals(String(run, "status"), "completed", StringComparison.Ordinal))
                continue;
            var conclusion = String(run, "conclusion");
            if (conclusion is null || !FailingWorkflowConclusions.Contains(conclusion, StringComparer.Ordinal))
                continue;
            var updated = RequiredDate(run, "updated_at", "Workflow-Run");
            if (updated < sinceUtc)
                continue;

            candidates.Add(new GitHubReconciliationCandidate(
                "workflow_run",
                updated,
                BuildPayload(
                    "completed",
                    repositoryJson,
                    installationId,
                    referenceJson: null,
                    contentProperty: "workflow_run",
                    contentJson: run.GetRawText(),
                    new Dictionary<string, string?>
                    {
                        ["sender"] = RawObjectProperty(run, "actor"),
                    })));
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

    private async IAsyncEnumerable<JsonElement> EnumeratePagedWorkflowRunsAsync(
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
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("workflow_runs", out var runs)
                || runs.ValueKind != JsonValueKind.Array)
            {
                throw new GitHubAppInstallationApiException(
                    $"Die GitHub-Antwort auf '{pathAndQuery}' enthält kein workflow_runs-Array.");
            }

            var count = 0;
            foreach (var element in runs.EnumerateArray())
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
            if (IsRateLimitResponse(response))
            {
                var retryAfter = response.Headers.RetryAfter?.ToString() ?? "dem nächsten geplanten Scan";
                throw new GitHubReconciliationRateLimitException(
                    $"GitHub meldet für den Reconciliation-Abruf '{pathAndQuery}' ein Rate-Limit (HTTP {(int)response.StatusCode}); der Checkpoint bleibt unverändert und der Scan wird frühestens nach {retryAfter} erneut versucht.",
                    response.StatusCode);
            }
            throw new GitHubAppInstallationApiException(
                $"GitHub lehnte den Reconciliation-Abruf '{pathAndQuery}' mit HTTP {(int)response.StatusCode} ab.",
                response.StatusCode);
        }

        return body;
    }

    private static bool IsRateLimitResponse(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            return true;
        if (response.StatusCode != HttpStatusCode.Forbidden)
            return false;
        return response.Headers.TryGetValues("x-ratelimit-remaining", out var values)
            && values.FirstOrDefault() == "0";
    }

    private static byte[] BuildPayload(
        string action,
        string repositoryJson,
        long installationId,
        string? referenceJson,
        string contentProperty,
        string contentJson,
        IReadOnlyDictionary<string, string?>? additionalObjects = null)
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
        if (additionalObjects is not null)
        {
            foreach (var (property, json) in additionalObjects)
            {
                if (!string.IsNullOrWhiteSpace(json))
                    payload[property] = JsonNode.Parse(json);
            }
        }
        return Encoding.UTF8.GetBytes(payload.ToJsonString());
    }

    private static Dictionary<string, string?> CreateSenderFromUser(JsonElement element)
        => new() { ["sender"] = RawObjectProperty(element, "user") };

    private static void CopyObjectProperty(
        JsonElement source,
        string sourceProperty,
        string targetProperty,
        Dictionary<string, string?> target)
    {
        var json = RawObjectProperty(source, sourceProperty);
        if (json is not null)
            target[targetProperty] = json;
    }

    private static string? RawObjectProperty(JsonElement element, string property)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.Object)
        {
            return value.GetRawText();
        }
        return null;
    }

    private static string WithJsonProperties(string json, IReadOnlyDictionary<string, JsonNode?> replacements)
    {
        var node = JsonNode.Parse(json) as JsonObject
            ?? throw new GitHubAppInstallationApiException("Eine Reconciliation-Ressource ist kein JSON-Objekt.");
        foreach (var (property, value) in replacements)
            node[property] = value?.DeepClone();
        return node.ToJsonString();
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

        return ReadTrailingPositiveInt32(issueUrl, "Die issue_url eines Reconciliation-Kommentars endet nicht auf eine positive Referenznummer.");
    }

    private static int ReadPullRequestNumber(JsonElement comment)
    {
        if (!comment.TryGetProperty("pull_request_url", out var urlElement)
            || urlElement.ValueKind != JsonValueKind.String
            || !Uri.TryCreate(urlElement.GetString(), UriKind.Absolute, out var pullRequestUrl))
        {
            throw new GitHubAppInstallationApiException(
                "Ein Review-Kommentar der Reconciliation enthält keine gültige pull_request_url.");
        }

        return ReadTrailingPositiveInt32(pullRequestUrl, "Die pull_request_url eines Reconciliation-Kommentars endet nicht auf eine positive Referenznummer.");
    }

    private static int ReadTrailingPositiveInt32(Uri uri, string error)
    {
        var lastSegment = uri.AbsolutePath.TrimEnd('/').Split('/')[^1];
        if (!int.TryParse(lastSegment, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1)
            throw new GitHubAppInstallationApiException(error);
        return number;
    }

    private static DateTimeOffset RequiredDate(JsonElement element, string property, string resourceName)
        => OptionalDate(element, property)
            ?? throw new GitHubAppInstallationApiException(
                $"Die GitHub-Reconciliation konnte das Zeitfeld '{property}' von {resourceName} nicht lesen.");

    private static DateTimeOffset? OptionalDate(JsonElement element, string property)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
            && value.TryGetDateTimeOffset(out var date))
        {
            return date.ToUniversalTime();
        }
        return null;
    }

    private static int RequiredInt32(JsonElement element, string property, string resourceName)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var number))
        {
            return number;
        }
        throw new GitHubAppInstallationApiException(
            $"Die GitHub-Reconciliation konnte das Zahlenfeld '{property}' von {resourceName} nicht lesen.");
    }

    private static string? String(JsonElement element, string property)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }
        return null;
    }
}

/// <summary>Ein webhook-äquivalenter Kandidat der API-Reconciliation.</summary>
/// <param name="EventType">Der GitHub-Ereignistyp.</param>
/// <param name="CreatedAtUtc">Der fachliche Zeitpunkt der beobachteten Aktivität oder des Zustandsübergangs.</param>
/// <param name="Payload">Die exakt serialisierte webhook-äquivalente JSON-Payload.</param>
public sealed record GitHubReconciliationCandidate(
    string EventType,
    DateTimeOffset CreatedAtUtc,
    byte[] Payload);

/// <summary>Fehler der Reconciliation bei einem primären oder sekundären GitHub-Rate-Limit.
/// Der Aufrufer setzt den Ressourcen-Checkpoint bewusst nicht fort; der nächste geplante
/// Scan wiederholt dasselbe überlappende Fenster vollständig.</summary>
public sealed class GitHubReconciliationRateLimitException : Exception
{
    /// <summary>Erstellt den Rate-Limit-Fehler.</summary>
    /// <param name="message">Die credentialfreie Fehlermeldung.</param>
    /// <param name="statusCode">Der HTTP-Statuscode.</param>
    public GitHubReconciliationRateLimitException(string message, HttpStatusCode statusCode)
        : base(message)
    {
        StatusCode = statusCode;
    }

    /// <summary>Der HTTP-Status der GitHub-Antwort.</summary>
    public HttpStatusCode StatusCode { get; }
}
