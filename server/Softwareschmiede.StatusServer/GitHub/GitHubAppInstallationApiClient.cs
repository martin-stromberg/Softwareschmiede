using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Ruft die Installationsdaten verwalteter GitHub Apps über die GitHub-App-API
/// ab: Liste der Installationen (mit App-JWT) sowie die Repositories je Installation
/// (mit Installations-Zugriffstoken). Paginiert vollständig, damit der periodische
/// Abgleich einen verlässlichen Gesamtbestand erhält. Wird sowohl vom periodischen
/// Korrektiv als auch später von der Reconciliation (Schritt 8) wiederverwendet.</summary>
public sealed class GitHubAppInstallationApiClient
{
    private const int PageSize = 100;

    private readonly HttpClient _httpClient;
    private readonly GitHubAppAuthService _authService;

    /// <summary>Erstellt den API-Client.</summary>
    /// <param name="httpClient">Der für die GitHub-API konfigurierte HTTP-Client.</param>
    /// <param name="authService">Der Authentifizierungs-Service für App-JWT und Installations-Token.</param>
    public GitHubAppInstallationApiClient(HttpClient httpClient, GitHubAppAuthService authService)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(authService);
        _httpClient = httpClient;
        _authService = authService;
    }

    /// <summary>Lädt die öffentlichen Registrierungsmetadaten der verwalteten GitHub App
    /// (Slug, Berechtigungen und abonnierte Webhook-Ereignisse) mit App-JWT.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die nicht geheimen App-Registrierungsmetadaten.</returns>
    public async Task<GitHubApiAppMetadata> GetAppMetadataAsync(
        Guid connectionId,
        CancellationToken cancellationToken = default)
    {
        var jwt = await _authService.CreateAppJwtAsync(connectionId, cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Get, "app");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new GitHubAppInstallationApiException(
                $"GitHub lehnte das Lesen der App-Registrierungsmetadaten mit HTTP {(int)response.StatusCode} ab.",
                response.StatusCode);
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var permissions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("permissions", out var permissionsElement) && permissionsElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var permission in permissionsElement.EnumerateObject())
                if (permission.Value.ValueKind == JsonValueKind.String)
                    permissions[permission.Name] = permission.Value.GetString() ?? string.Empty;
        }

        var events = new List<string>();
        if (root.TryGetProperty("events", out var eventsElement) && eventsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var eventElement in eventsElement.EnumerateArray())
                if (eventElement.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(eventElement.GetString()))
                    events.Add(eventElement.GetString()!);
        }

        var slug = root.TryGetProperty("slug", out var slugElement) && slugElement.ValueKind == JsonValueKind.String
            ? slugElement.GetString()
            : null;
        return new GitHubApiAppMetadata(slug, permissions, events);
    }

    /// <summary>Listet alle Installationen einer verwalteten GitHub App (paginiert, ohne Repositories).</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Installationen mit Kontodaten.</returns>
    public async Task<IReadOnlyList<GitHubApiInstallationInfo>> ListInstallationsAsync(
        Guid connectionId,
        CancellationToken cancellationToken = default)
    {
        var jwt = await _authService.CreateAppJwtAsync(connectionId, cancellationToken).ConfigureAwait(false);
        var result = new List<GitHubApiInstallationInfo>();
        for (var page = 1; ; page++)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"app/installations?per_page={PageSize.ToString(CultureInfo.InvariantCulture)}&page={page.ToString(CultureInfo.InvariantCulture)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new GitHubAppInstallationApiException(
                    $"GitHub lehnte das Auflisten der Installationen mit HTTP {(int)response.StatusCode} ab.",
                    response.StatusCode);
            }

            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new GitHubAppInstallationApiException(
                    "Die GitHub-Antwort auf das Auflisten der Installationen ist kein JSON-Array.");
            }

            var count = 0;
            foreach (var element in document.RootElement.EnumerateArray())
            {
                count++;
                if (!element.TryGetProperty("id", out var idElement)
                    || idElement.ValueKind != JsonValueKind.Number
                    || !idElement.TryGetInt64(out var installationId)
                    || installationId <= 0)
                {
                    continue;
                }

                var accountLogin = string.Empty;
                var accountType = string.Empty;
                if (element.TryGetProperty("account", out var account)
                    && account.ValueKind == JsonValueKind.Object)
                {
                    if (account.TryGetProperty("login", out var login) && login.ValueKind == JsonValueKind.String)
                        accountLogin = login.GetString() ?? string.Empty;
                    if (account.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String)
                        accountType = type.GetString() ?? string.Empty;
                }

                result.Add(new GitHubApiInstallationInfo(installationId, accountLogin, accountType));
            }

            if (count < PageSize)
                return result;
        }
    }

    /// <summary>Listet alle Repositories einer Installation (paginiert, mit Installations-Token).</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische GitHub-Installations-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die der Installation zugeordneten Repositories.</returns>
    public async Task<IReadOnlyList<GitHubInstallationRepositoryInfo>> ListInstallationRepositoriesAsync(
        Guid connectionId,
        long installationId,
        CancellationToken cancellationToken = default)
    {
        var token = await _authService
            .CreateInstallationAccessTokenAsync(connectionId, installationId, cancellationToken)
            .ConfigureAwait(false);

        var result = new List<GitHubInstallationRepositoryInfo>();
        for (var page = 1; ; page++)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"installation/repositories?per_page={PageSize.ToString(CultureInfo.InvariantCulture)}&page={page.ToString(CultureInfo.InvariantCulture)}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new GitHubAppInstallationApiException(
                    $"GitHub lehnte das Auflisten der Installations-Repositories (Installation {installationId.ToString(CultureInfo.InvariantCulture)}) mit HTTP {(int)response.StatusCode} ab.",
                    response.StatusCode);
            }

            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("repositories", out var repositories)
                || repositories.ValueKind != JsonValueKind.Array)
            {
                throw new GitHubAppInstallationApiException(
                    "Die GitHub-Antwort auf das Auflisten der Installations-Repositories enthält kein Repository-Array.");
            }

            var count = 0;
            foreach (var element in repositories.EnumerateArray())
            {
                count++;
                if (!element.TryGetProperty("id", out var idElement)
                    || idElement.ValueKind != JsonValueKind.Number
                    || !idElement.TryGetInt64(out var repositoryId)
                    || repositoryId <= 0)
                {
                    continue;
                }

                var fullName = element.TryGetProperty("full_name", out var nameElement)
                    && nameElement.ValueKind == JsonValueKind.String
                        ? nameElement.GetString()
                        : null;
                if (string.IsNullOrWhiteSpace(fullName))
                    continue;

                result.Add(new GitHubInstallationRepositoryInfo(repositoryId, fullName));
            }

            if (count < PageSize)
                return result;
        }
    }
}

/// <summary>Öffentliche Registrierungsmetadaten einer verwalteten GitHub App.</summary>
/// <param name="Slug">Der URL-Slug der App, sofern GitHub ihn zurückliefert.</param>
/// <param name="Permissions">Registrierte Berechtigungen mit Zugriffsstufe (read/write/admin).</param>
/// <param name="Events">In der Registrierung abonnierte Webhook-Ereignisnamen.</param>
public sealed record GitHubApiAppMetadata(
    string? Slug,
    IReadOnlyDictionary<string, string> Permissions,
    IReadOnlyList<string> Events);

/// <summary>Eine von der GitHub-App-API gemeldete Installation (ohne Repositories).</summary>
/// <param name="InstallationId">Die numerische GitHub-Installations-Id.</param>
/// <param name="AccountLogin">Der Login des Installationskontos.</param>
/// <param name="AccountType">Der Kontotyp.</param>
public sealed record GitHubApiInstallationInfo(long InstallationId, string AccountLogin, string AccountType);

/// <summary>Fehler beim Zugriff auf die GitHub-App-Installations-API.</summary>
public sealed class GitHubAppInstallationApiException : Exception
{
    /// <summary>Erstellt den Fehler ohne HTTP-Status.</summary>
    /// <param name="message">Die Fehlermeldung.</param>
    public GitHubAppInstallationApiException(string message) : base(message)
    {
    }

    /// <summary>Erstellt den Fehler mit HTTP-Status der GitHub-Antwort.</summary>
    /// <param name="message">Die Fehlermeldung.</param>
    /// <param name="statusCode">Der HTTP-Statuscode.</param>
    public GitHubAppInstallationApiException(string message, HttpStatusCode statusCode) : base(message)
    {
        StatusCode = statusCode;
    }

    /// <summary>Der HTTP-Status der GitHub-Antwort, sofern der Fehler aus einer HTTP-Antwort stammt.</summary>
    public HttpStatusCode? StatusCode { get; }
}
