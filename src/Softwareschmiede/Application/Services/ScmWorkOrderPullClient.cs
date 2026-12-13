using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.Application.Services;

/// <summary>HTTP-Fehler der SCM-Arbeitsauftrags-Pull-API ohne Geheimnis- oder Tokeninhalte.</summary>
public sealed class ScmWorkOrderPullApiException : Exception
{
    /// <summary>Erstellt die Ausnahme.</summary>
    public ScmWorkOrderPullApiException(HttpStatusCode statusCode, string message) : base(message)
        => StatusCode = statusCode;

    /// <summary>Der HTTP-Statuscode der Antwort.</summary>
    public HttpStatusCode StatusCode { get; }
}

/// <summary>Dünner relay-token-authentifizierter HTTP-Client der versionierten
/// SCM-Arbeitsauftrags-Pull-API. 409-Antworten der fachlichen Lease-Endpunkte werden
/// als Vertragsantwort gelesen, weil sie den normalen Multi-Instanz-Verliererfall darstellen.</summary>
public sealed class ScmWorkOrderPullClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _httpClient;

    /// <summary>Erstellt den Client.</summary>
    public ScmWorkOrderPullClient(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
    }

    /// <summary>Listet aktuell abholbare Aufträge.</summary>
    public Task<ScmWorkOrderPendingResponse> GetPendingAsync(
        Uri apiBaseUrl, string relayToken, int maxCount, CancellationToken cancellationToken = default)
        => GetPendingAsync(apiBaseUrl, relayToken, maxCount, ScmWorkOrderConsumerKind.Classic, cancellationToken);

    /// <summary>Listet aktuell abholbare Aufträge einer bestimmten Consumer-Art.</summary>
    public Task<ScmWorkOrderPendingResponse> GetPendingAsync(
        Uri apiBaseUrl, string relayToken, int maxCount, ScmWorkOrderConsumerKind consumerKind, CancellationToken cancellationToken = default)
        => SendAsync<ScmWorkOrderPendingResponse>(HttpMethod.Get, apiBaseUrl,
            $"pending?maxCount={maxCount.ToString(System.Globalization.CultureInfo.InvariantCulture)}&eventContractVersion={Softwareschmiede.Domain.ValueObjects.ScmNormalizedEventContractVersion.Current.ToString(System.Globalization.CultureInfo.InvariantCulture)}&consumerKind={consumerKind}",
            relayToken, body: null, allowConflict: false, cancellationToken);

    /// <summary>Reserviert einen Auftrag oder erneuert die eigene Lease.</summary>
    public Task<ScmWorkOrderClaimResponse> ClaimAsync(
        Uri apiBaseUrl, string relayToken, Guid orderId, string instanceId, int leaseDurationSeconds,
        CancellationToken cancellationToken = default)
        => ClaimAsync(apiBaseUrl, relayToken, orderId, instanceId, leaseDurationSeconds, ScmWorkOrderConsumerKind.Classic, cancellationToken);

    /// <summary>Reserviert einen Auftrag mit deklarierter Consumer-Art oder erneuert die eigene Lease.</summary>
    public Task<ScmWorkOrderClaimResponse> ClaimAsync(
        Uri apiBaseUrl, string relayToken, Guid orderId, string instanceId, int leaseDurationSeconds,
        ScmWorkOrderConsumerKind consumerKind, CancellationToken cancellationToken = default)
        => SendAsync<ScmWorkOrderClaimResponse>(HttpMethod.Post, apiBaseUrl,
            $"{orderId:D}/claims", relayToken,
            new ScmWorkOrderClaimRequest(instanceId, leaseDurationSeconds, consumerKind), allowConflict: true, cancellationToken);

    /// <summary>Gibt eine eigene Reservierung ohne Endstatus wieder frei.</summary>
    public Task<ScmWorkOrderReleaseResponse> ReleaseAsync(
        Uri apiBaseUrl, string relayToken, Guid orderId, string instanceId,
        CancellationToken cancellationToken = default)
        => ReleaseAsync(apiBaseUrl, relayToken, orderId, instanceId, ScmWorkOrderConsumerKind.Classic, cancellationToken);

    /// <summary>Gibt eine eigene Reservierung mit deklarierter Consumer-Art ohne Endstatus wieder frei.</summary>
    public Task<ScmWorkOrderReleaseResponse> ReleaseAsync(
        Uri apiBaseUrl, string relayToken, Guid orderId, string instanceId,
        ScmWorkOrderConsumerKind consumerKind, CancellationToken cancellationToken = default)
        => SendAsync<ScmWorkOrderReleaseResponse>(HttpMethod.Post, apiBaseUrl,
            $"{orderId:D}/claims/release", relayToken,
            new ScmWorkOrderReleaseRequest(instanceId, consumerKind), allowConflict: true, cancellationToken);

    /// <summary>Meldet den groben Endstatus einer eigenen Reservierung zurück.</summary>
    public Task<ScmWorkOrderCompletionResponse> CompleteAsync(
        Uri apiBaseUrl, string relayToken, Guid orderId, string instanceId,
        ScmWorkOrderCompletionKind status, string? error, CancellationToken cancellationToken = default)
        => CompleteAsync(apiBaseUrl, relayToken, orderId, instanceId, status, error, ScmWorkOrderConsumerKind.Classic, cancellationToken);

    /// <summary>Meldet den groben Endstatus einer eigenen Reservierung mit deklarierter Consumer-Art zurück.</summary>
    public Task<ScmWorkOrderCompletionResponse> CompleteAsync(
        Uri apiBaseUrl, string relayToken, Guid orderId, string instanceId,
        ScmWorkOrderCompletionKind status, string? error, ScmWorkOrderConsumerKind consumerKind, CancellationToken cancellationToken = default)
        => SendAsync<ScmWorkOrderCompletionResponse>(HttpMethod.Post, apiBaseUrl,
            $"{orderId:D}/completion", relayToken,
            new ScmWorkOrderCompletionRequest(instanceId, status, error, consumerKind), allowConflict: true, cancellationToken);

    private async Task<T> SendAsync<T>(
        HttpMethod method,
        Uri apiBaseUrl,
        string relativePath,
        string relayToken,
        object? body,
        bool allowConflict,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiBaseUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(relayToken);

        using var request = new HttpRequestMessage(method, new Uri(apiBaseUrl, relativePath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", relayToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
            request.Content = JsonContent.Create(body, options: JsonOptions);

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode || (allowConflict && response.StatusCode == HttpStatusCode.Conflict))
        {
            var value = await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken).ConfigureAwait(false);
            return value ?? throw new ScmWorkOrderPullApiException(response.StatusCode,
                "Der Status-Server hat eine leere oder ungültige Vertragsantwort gesendet.");
        }

        var detail = await ReadErrorDetailAsync(response, cancellationToken).ConfigureAwait(false);
        var message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Der Status-Server hat das Relay-Token für die SCM-Arbeitsaufträge abgelehnt.",
            HttpStatusCode.NotFound => "Der SCM-Arbeitsauftrag wurde auf dem Status-Server nicht gefunden.",
            HttpStatusCode.BadRequest => "Der Status-Server hat die SCM-Arbeitsauftrags-Anfrage als ungültig abgelehnt.",
            _ => $"Der Status-Server hat die SCM-Arbeitsauftrags-Anfrage mit dem Fehlercode {(int)response.StatusCode} abgelehnt.",
        };
        if (!string.IsNullOrWhiteSpace(detail))
            message += " " + detail;
        throw new ScmWorkOrderPullApiException(response.StatusCode, message);
    }

    private static async Task<string?> ReadErrorDetailAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(body))
                return null;
            using var document = JsonDocument.Parse(body);
            foreach (var property in new[] { "error", "detail", "title" })
                if (document.RootElement.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String)
                    return value.GetString();
        }
        catch (JsonException)
        {
            // Dann bleibt die generische Statuscode-Meldung.
        }
        return null;
    }
}
