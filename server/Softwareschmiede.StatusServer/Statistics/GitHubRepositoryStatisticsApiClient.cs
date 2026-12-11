using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Read-only-API-Client der Repository-Issue-Statistik über den named HttpClient
/// <c>github-statistics</c>. Der Client trägt kein statisches Default-Authorization;
/// jede Anfrage setzt den Header explizit pro Credential oder lässt ihn beim anonymen
/// Kandidaten nachweislich leer. Tokens und Response-Bodies gelangen niemals in Ausnahmen.</summary>
public sealed class GitHubRepositoryStatisticsApiClient
{
    /// <summary>Name des registrierten HttpClient.</summary>
    public const string HttpClientName = "github-statistics";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den API-Client.</summary>
    /// <param name="httpClientFactory">Die HttpClient-Factory.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public GitHubRepositoryStatisticsApiClient(IHttpClientFactory httpClientFactory, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _httpClientFactory = httpClientFactory;
        _timeProvider = timeProvider;
    }

    /// <summary>Liest kanonische Repository-Metadaten primär über <c>GET /repositories/{id}</c>;
    /// bei kontrolliertem 404-Fall erfolgt ein Fallback auf den zuletzt bekannten <c>owner/name</c>.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="fallbackFullName">Der zuletzt bekannte vollständige Name für den Fallback, sofern bekannt.</param>
    /// <param name="bearerToken">Das Bearer-Token oder <c>null</c> für anonymen Zugriff.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die validierten Metadaten.</returns>
    public async Task<GitHubRepositoryMetadataResult> GetRepositoryByIdAsync(
        long repositoryId,
        string? fallbackFullName,
        string? bearerToken,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await GetRepositoryCoreAsync("repositories/" + repositoryId, bearerToken, cancellationToken);
        }
        catch (GitHubRepositoryStatisticsApiException ex) when (
            ex.Category == GitHubRepositoryStatisticsApiException.CategoryNotFound
            && !string.IsNullOrWhiteSpace(fallbackFullName))
        {
            var parts = fallbackFullName.Split('/', 2);
            if (parts.Length == 2)
            {
                return await GetRepositoryByNameAsync(parts[0], parts[1], bearerToken, cancellationToken);
            }

            throw;
        }
    }

    /// <summary>Löst <c>owner/repo</c> einmalig numerisch über <c>GET /repos/{owner}/{repo}</c> auf.</summary>
    /// <param name="owner">Der Besitzer.</param>
    /// <param name="name">Der Repository-Name.</param>
    /// <param name="bearerToken">Das Bearer-Token oder <c>null</c> für anonymen Zugriff.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die validierten Metadaten inklusive numerischer Id.</returns>
    public Task<GitHubRepositoryMetadataResult> GetRepositoryByNameAsync(
        string owner,
        string name,
        string? bearerToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return GetRepositoryCoreAsync(
            "repos/" + Uri.EscapeDataString(owner) + "/" + Uri.EscapeDataString(name), bearerToken, cancellationToken);
    }

    /// <summary>Liest eine rohe Issues-Listenseite primär über <c>/repositories/{id}/issues</c>;
    /// bei nachweislichem 404 des ID-Pfads erfolgt ein Fallback auf <c>/repos/{owner}/{repo}/issues</c>.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="fullName">Der aktuelle kanonische vollständige Name für den Fallback.</param>
    /// <param name="scanKind">Die Scanart (bestimmt Sortierung und <c>since</c>).</param>
    /// <param name="sinceUtc">Die Untergrenze bei inkrementellen Scans.</param>
    /// <param name="page">Die 1-basierte Seitennummer.</param>
    /// <param name="pageSize">Die Seitengröße.</param>
    /// <param name="bearerToken">Das Bearer-Token oder <c>null</c> für anonymen Zugriff.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die validierte Rohseite.</returns>
    public async Task<GitHubRepositoryIssuePageResult> GetIssuePageAsync(
        long repositoryId,
        string fullName,
        GitHubRepositoryStatisticsScanKind scanKind,
        DateTimeOffset? sinceUtc,
        int page,
        int pageSize,
        string? bearerToken,
        CancellationToken cancellationToken = default)
    {
        var query = BuildIssueQuery(scanKind, sinceUtc, page, pageSize);
        try
        {
            return await GetIssuePageCoreAsync("repositories/" + repositoryId + "/issues" + query, bearerToken, cancellationToken);
        }
        catch (GitHubRepositoryStatisticsApiException ex) when (
            ex.Category == GitHubRepositoryStatisticsApiException.CategoryNotFound
            && !string.IsNullOrWhiteSpace(fullName))
        {
            var parts = fullName.Split('/', 2);
            if (parts.Length != 2)
            {
                throw;
            }

            return await GetIssuePageCoreAsync(
                "repos/" + Uri.EscapeDataString(parts[0]) + "/" + Uri.EscapeDataString(parts[1]) + "/issues" + query,
                bearerToken,
                cancellationToken);
        }
    }

    /// <summary>Liest ein einzelnes Issue für die direkte Lösch-/Existenzverifikation.</summary>
    /// <param name="fullName">Der aktuelle kanonische vollständige Name.</param>
    /// <param name="number">Die Issue-Nummer.</param>
    /// <param name="bearerToken">Das Bearer-Token oder <c>null</c> für anonymen Zugriff.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Der validierte Eintrag.</returns>
    public async Task<GitHubRepositoryIssueItem> GetIssueByNumberAsync(
        string fullName,
        long number,
        string? bearerToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        var parts = fullName.Split('/', 2);
        if (parts.Length != 2)
        {
            throw new GitHubRepositoryStatisticsApiException(
                GitHubRepositoryStatisticsApiException.CategoryInvalidResponse,
                "Der vollständige Repository-Name ist ungültig.");
        }

        var path = "repos/" + Uri.EscapeDataString(parts[0]) + "/" + Uri.EscapeDataString(parts[1]) + "/issues/" + number;
        using var response = await SendAsync(path, bearerToken, cancellationToken);
        var body = await ReadBodyAsync(response, cancellationToken);
        using var document = ParseJson(body);
        var item = ParseIssueItem(document.RootElement);
        return item ?? throw InvalidResponse("Die Einzelissue-Antwort ist fachlich ungültig.");
    }

    private static string BuildIssueQuery(
        GitHubRepositoryStatisticsScanKind scanKind,
        DateTimeOffset? sinceUtc,
        int page,
        int pageSize)
    {
        var query = scanKind == GitHubRepositoryStatisticsScanKind.Full
            ? "?state=all&sort=created&direction=asc"
            : "?state=all&sort=updated&direction=asc";
        if (scanKind == GitHubRepositoryStatisticsScanKind.Incremental && sinceUtc is { } since)
        {
            query += "&since=" + Uri.EscapeDataString(since.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        }

        return query + "&per_page=" + pageSize + "&page=" + page;
    }

    private async Task<GitHubRepositoryMetadataResult> GetRepositoryCoreAsync(
        string path,
        string? bearerToken,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(path, bearerToken, cancellationToken);
        var body = await ReadBodyAsync(response, cancellationToken);
        using var document = ParseJson(body);
        var root = document.RootElement;

        if (!root.TryGetProperty("id", out var idElement) || idElement.ValueKind != JsonValueKind.Number
            || !root.TryGetProperty("full_name", out var fullNameElement) || fullNameElement.ValueKind != JsonValueKind.String)
        {
            throw InvalidResponse("Die Repository-Metadatenantwort ist fachlich ungültig.");
        }

        var fullName = fullNameElement.GetString()!;
        var parts = fullName.Split('/', 2);
        if (parts.Length != 2)
        {
            throw InvalidResponse("Der vollständige Repository-Name der Antwort ist ungültig.");
        }

        string? htmlUrl = null;
        if (root.TryGetProperty("html_url", out var htmlElement) && htmlElement.ValueKind == JsonValueKind.String)
        {
            htmlUrl = htmlElement.GetString();
        }

        DateTimeOffset? createdUtc = null;
        if (root.TryGetProperty("created_at", out var createdElement) && createdElement.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(createdElement.GetString(), out var created))
        {
            createdUtc = created;
        }

        return new GitHubRepositoryMetadataResult(
            idElement.GetInt64(),
            parts[0],
            parts[1],
            fullName,
            htmlUrl,
            createdUtc,
            ReadResponseDate(response));
    }

    private async Task<GitHubRepositoryIssuePageResult> GetIssuePageCoreAsync(
        string path,
        string? bearerToken,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(path, bearerToken, cancellationToken);
        var body = await ReadBodyAsync(response, cancellationToken);
        using var document = ParseJson(body);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw InvalidResponse("Die Issues-Listenantwort ist kein JSON-Array.");
        }

        var items = new List<GitHubRepositoryIssueItem>();
        foreach (var element in document.RootElement.EnumerateArray())
        {
            var item = ParseIssueItem(element);
            if (item is null)
            {
                throw InvalidResponse("Ein Issues-Listeneintrag ist fachlich ungültig.");
            }

            items.Add(item);
        }

        return new GitHubRepositoryIssuePageResult(items, ReadResponseDate(response));
    }

    private static GitHubRepositoryIssueItem? ParseIssueItem(JsonElement element)
    {
        // Strenge Validierung: id, number, state, created_at und updated_at sind erforderlich.
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("id", out var idElement) || idElement.ValueKind != JsonValueKind.Number
            || !element.TryGetProperty("number", out var numberElement) || numberElement.ValueKind != JsonValueKind.Number
            || !element.TryGetProperty("state", out var stateElement) || stateElement.ValueKind != JsonValueKind.String
            || !element.TryGetProperty("created_at", out var createdElement) || createdElement.ValueKind != JsonValueKind.String
            || !element.TryGetProperty("updated_at", out var updatedElement) || updatedElement.ValueKind != JsonValueKind.String
            || !DateTimeOffset.TryParse(createdElement.GetString(), out var createdUtc)
            || !DateTimeOffset.TryParse(updatedElement.GetString(), out var updatedUtc))
        {
            return null;
        }

        DateTimeOffset? closedUtc = null;
        if (element.TryGetProperty("closed_at", out var closedElement) && closedElement.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(closedElement.GetString(), out var closed))
        {
            closedUtc = closed;
        }

        var isPullRequest = element.TryGetProperty("pull_request", out var prElement)
            && prElement.ValueKind == JsonValueKind.Object;

        string? repositoryUrl = null;
        if (element.TryGetProperty("repository_url", out var repositoryUrlElement)
            && repositoryUrlElement.ValueKind == JsonValueKind.String)
        {
            repositoryUrl = repositoryUrlElement.GetString();
        }

        return new GitHubRepositoryIssueItem(
            idElement.GetInt64(),
            numberElement.GetInt64(),
            stateElement.GetString()!.ToLowerInvariant(),
            createdUtc,
            updatedUtc,
            closedUtc,
            isPullRequest,
            repositoryUrl);
    }

    private async Task<HttpResponseMessage> SendAsync(string path, string? bearerToken, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (!string.IsNullOrEmpty(bearerToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GitHubRepositoryStatisticsApiException(
                GitHubRepositoryStatisticsApiException.CategoryTimeout,
                "Die GitHub-Anfrage überschritt das Zeitlimit.");
        }
        catch (HttpRequestException ex)
        {
            throw new GitHubRepositoryStatisticsApiException(
                GitHubRepositoryStatisticsApiException.CategoryNetwork,
                "Die GitHub-Anfrage scheiterte auf Netzwerkebene.",
                innerException: ex);
        }

        if ((int)response.StatusCode >= 500)
        {
            var serverError = new GitHubRepositoryStatisticsApiException(
                GitHubRepositoryStatisticsApiException.CategoryServer,
                "GitHub meldete einen serverseitigen Fehler (HTTP " + (int)response.StatusCode + ").",
                response.StatusCode,
                ReadRetryAtUtc(response));
            response.Dispose();
            throw serverError;
        }

        if (response.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)429)
        {
            var remaining = response.Headers.TryGetValues("X-RateLimit-Remaining", out var remainingValues)
                && remainingValues.FirstOrDefault() == "0";
            var hasRetryAfter = response.Headers.RetryAfter is not null
                || response.Headers.Contains("Retry-After");
            if (remaining || response.StatusCode == (HttpStatusCode)429)
            {
                var isSecondary = hasRetryAfter && !remaining;
                var rateLimitError = new GitHubRepositoryStatisticsApiException(
                    isSecondary
                        ? GitHubRepositoryStatisticsApiException.CategorySecondaryRateLimit
                        : GitHubRepositoryStatisticsApiException.CategoryRateLimit,
                    "Das GitHub-Rate-Limit ist erreicht.",
                    response.StatusCode,
                    ReadRetryAtUtc(response));
                response.Dispose();
                throw rateLimitError;
            }

            if (hasRetryAfter)
            {
                var secondaryError = new GitHubRepositoryStatisticsApiException(
                    GitHubRepositoryStatisticsApiException.CategorySecondaryRateLimit,
                    "GitHub meldete ein sekundäres Rate-Limit.",
                    response.StatusCode,
                    ReadRetryAtUtc(response));
                response.Dispose();
                throw secondaryError;
            }

            var forbiddenError = new GitHubRepositoryStatisticsApiException(
                GitHubRepositoryStatisticsApiException.CategoryAuthentication,
                "Der Zugriff wurde von GitHub verweigert (HTTP 403).",
                response.StatusCode,
                ReadRetryAtUtc(response));
            response.Dispose();
            throw forbiddenError;
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            var unauthorizedError = new GitHubRepositoryStatisticsApiException(
                GitHubRepositoryStatisticsApiException.CategoryAuthentication,
                "Die Authentifizierung gegenüber GitHub schlug fehl (HTTP 401).",
                response.StatusCode);
            response.Dispose();
            throw unauthorizedError;
        }

        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            var notFoundError = new GitHubRepositoryStatisticsApiException(
                GitHubRepositoryStatisticsApiException.CategoryNotFound,
                "Die Ressource wurde bei GitHub nicht gefunden (HTTP " + (int)response.StatusCode + ").",
                response.StatusCode);
            response.Dispose();
            throw notFoundError;
        }

        if (!response.IsSuccessStatusCode)
        {
            var genericError = new GitHubRepositoryStatisticsApiException(
                GitHubRepositoryStatisticsApiException.CategoryServer,
                "GitHub meldete einen unerwarteten Fehler (HTTP " + (int)response.StatusCode + ").",
                response.StatusCode);
            response.Dispose();
            throw genericError;
        }

        return response;
    }

    private DateTimeOffset? ReadRetryAtUtc(HttpResponseMessage response)
    {
        DateTimeOffset? retryAfterUtc = null;
        if (response.Headers.TryGetValues("Retry-After", out var retryAfterValues))
        {
            var raw = retryAfterValues.FirstOrDefault();
            if (int.TryParse(raw, out var seconds))
            {
                retryAfterUtc = _timeProvider.GetUtcNow().AddSeconds(seconds);
            }
            else if (DateTimeOffset.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var httpDate))
            {
                retryAfterUtc = httpDate;
            }
        }

        DateTimeOffset? rateLimitResetUtc = null;
        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var resetValues)
            && long.TryParse(resetValues.FirstOrDefault(), out var unixSeconds))
        {
            rateLimitResetUtc = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        }

        DateTimeOffset? result = null;
        if (retryAfterUtc is not null && rateLimitResetUtc is not null)
        {
            // Sind beide Signale vorhanden, gewinnt der spätere der beiden Zeitpunkte.
            result = retryAfterUtc > rateLimitResetUtc ? retryAfterUtc : rateLimitResetUtc;
        }
        else
        {
            result = retryAfterUtc ?? rateLimitResetUtc;
        }

        // Zusätzlich werden 5 Sekunden Sicherheitsabstand addiert.
        return result?.AddSeconds(5);
    }

    private static DateTimeOffset? ReadResponseDate(HttpResponseMessage response)
    {
        return response.Headers.Date is { } date ? date : null;
    }

    private static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    private static JsonDocument ParseJson(string body)
    {
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new GitHubRepositoryStatisticsApiException(
                GitHubRepositoryStatisticsApiException.CategoryInvalidResponse,
                "Die GitHub-Antwort ist kein gültiges JSON.",
                innerException: ex);
        }
    }

    private static GitHubRepositoryStatisticsApiException InvalidResponse(string message)
    {
        return new GitHubRepositoryStatisticsApiException(
            GitHubRepositoryStatisticsApiException.CategoryInvalidResponse, message);
    }
}
