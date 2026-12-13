using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Softwareschmiede.Application.Services;

/// <summary>Dünner HTTP-Client für die relay-token-geschützte GitHub-App-Admin-API
/// des Status-Servers. Der Client hält keine Geheimnisse über einen einzelnen Aufruf hinaus.</summary>
public sealed class GitHubAppAdminClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _httpClient;

    /// <summary>Erstellt den Client.</summary>
    /// <param name="httpClient">Der zugrunde liegende HTTP-Client.</param>
    public GitHubAppAdminClient(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
    }

    /// <summary>Listet alle Anbindungen ohne Geheimnisse.</summary>
    /// <param name="apiBaseUrl">Die Admin-API-Basis-URL mit abschließendem Schrägstrich.</param>
    /// <param name="relayToken">Das Relay-Zugangstoken.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Anbindungen.</returns>
    public async Task<GitHubAppAdminConnectionSummary[]> ListAsync(
        Uri apiBaseUrl,
        string relayToken,
        CancellationToken cancellationToken = default)
        => await SendAsync<GitHubAppAdminConnectionSummary[]>(
            HttpMethod.Get, apiBaseUrl, string.Empty, relayToken, null, cancellationToken).ConfigureAwait(false)
            ?? [];

    /// <summary>Lädt den aggregierten Vollständigkeitsstatus aller Anbindungen.</summary>
    /// <param name="apiBaseUrl">Die Admin-API-Basis-URL mit abschließendem Schrägstrich.</param>
    /// <param name="relayToken">Das Relay-Zugangstoken.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Der Gesamtstatus.</returns>
    public async Task<GitHubAppAdminConnectionsStatus> GetStatusAsync(
        Uri apiBaseUrl,
        string relayToken,
        CancellationToken cancellationToken = default)
        => await SendAsync<GitHubAppAdminConnectionsStatus>(
            HttpMethod.Get, apiBaseUrl, "status", relayToken, null, cancellationToken).ConfigureAwait(false)
            ?? throw new GitHubAppAdminApiException(HttpStatusCode.NoContent, "Der Server hat keinen Status geliefert.");

    /// <summary>Lädt die nicht geheime Migrationsdiagnose aller Anbindungen.</summary>
    /// <param name="apiBaseUrl">Die Admin-API-Basis-URL mit abschließendem Schrägstrich.</param>
    /// <param name="relayToken">Das Relay-Zugangstoken.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Migrationsdiagnose.</returns>
    public async Task<GitHubAppAdminMigrationDiagnostics> GetMigrationDiagnosticsAsync(
        Uri apiBaseUrl,
        string relayToken,
        CancellationToken cancellationToken = default)
        => await SendAsync<GitHubAppAdminMigrationDiagnostics>(
            HttpMethod.Get, apiBaseUrl, "migration", relayToken, null, cancellationToken).ConfigureAwait(false)
            ?? throw new GitHubAppAdminApiException(HttpStatusCode.NoContent, "Der Server hat keine Migrationsdiagnose geliefert.");

    /// <summary>Legt eine neue Anbindung an.</summary>
    /// <param name="apiBaseUrl">Die Admin-API-Basis-URL mit abschließendem Schrägstrich.</param>
    /// <param name="relayToken">Das Relay-Zugangstoken.</param>
    /// <param name="input">Die vollständigen Anbindungsdaten inklusive Geheimnissen.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die angelegte Anbindung ohne Geheimnisse.</returns>
    public async Task<GitHubAppAdminConnectionSummary> CreateAsync(
        Uri apiBaseUrl,
        string relayToken,
        GitHubAppAdminConnectionInput input,
        CancellationToken cancellationToken = default)
        => await SendAsync<GitHubAppAdminConnectionSummary>(
            HttpMethod.Post, apiBaseUrl, string.Empty, relayToken, input, cancellationToken).ConfigureAwait(false)
            ?? throw new GitHubAppAdminApiException(HttpStatusCode.NoContent, "Der Server hat keine Anbindung zurückgegeben.");

    /// <summary>Ersetzt eine vorhandene Anbindung vollständig.</summary>
    /// <param name="apiBaseUrl">Die Admin-API-Basis-URL mit abschließendem Schrägstrich.</param>
    /// <param name="relayToken">Das Relay-Zugangstoken.</param>
    /// <param name="id">Die serverseitige Anbindungs-ID.</param>
    /// <param name="input">Die vollständigen Anbindungsdaten inklusive Geheimnissen.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die aktualisierte Anbindung ohne Geheimnisse.</returns>
    public async Task<GitHubAppAdminConnectionSummary> UpdateAsync(
        Uri apiBaseUrl,
        string relayToken,
        Guid id,
        GitHubAppAdminConnectionInput input,
        CancellationToken cancellationToken = default)
        => await SendAsync<GitHubAppAdminConnectionSummary>(
            HttpMethod.Put, apiBaseUrl, id.ToString("D"), relayToken, input, cancellationToken).ConfigureAwait(false)
            ?? throw new GitHubAppAdminApiException(HttpStatusCode.NoContent, "Der Server hat keine Anbindung zurückgegeben.");

    private async Task<T?> SendAsync<T>(
        HttpMethod method,
        Uri apiBaseUrl,
        string relativePath,
        string relayToken,
        GitHubAppAdminConnectionInput? input,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiBaseUrl);
        ArgumentException.ThrowIfNullOrEmpty(relayToken);

        using var request = new HttpRequestMessage(method, new Uri(apiBaseUrl, relativePath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", relayToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (input is not null)
            request.Content = JsonContent.Create(input, options: JsonOptions);

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadErrorDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new GitHubAppAdminApiException(
                response.StatusCode,
                BuildErrorMessage(response.StatusCode, detail),
                detail);
        }

        if (response.StatusCode == HttpStatusCode.NoContent)
            return default;

        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string?> ReadErrorDetailAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
                return null;

            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("detail", out var detail)
                && detail.ValueKind == JsonValueKind.String)
                return detail.GetString();
            if (document.RootElement.TryGetProperty("title", out var title)
                && title.ValueKind == JsonValueKind.String)
                return title.GetString();
        }
        catch (JsonException)
        {
            // Die Fehlermeldung bleibt dann bei der generischen Statuscode-Erklärung.
        }

        return null;
    }

    private static string BuildErrorMessage(HttpStatusCode statusCode, string? detail)
    {
        var baseMessage = statusCode switch
        {
            HttpStatusCode.Unauthorized => "Der Status-Server hat das Relay-Token abgelehnt.",
            HttpStatusCode.BadRequest => "Der Status-Server hat die eingegebenen Daten abgelehnt.",
            HttpStatusCode.NotFound => "Die zu aktualisierende GitHub-App-Anbindung wurde auf dem Server nicht gefunden.",
            _ => $"Der Status-Server hat die Anfrage mit dem Fehlercode {(int)statusCode} abgelehnt.",
        };
        return string.IsNullOrWhiteSpace(detail) ? baseMessage : $"{baseMessage} {detail}";
    }
}
