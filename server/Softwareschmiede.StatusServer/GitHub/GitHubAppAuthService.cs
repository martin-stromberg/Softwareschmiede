using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Führt GitHub-App-Authentifizierungen serverseitig durch: Erzeugung des
/// App-JWT aus App-Id und Private Key sowie Bezug von Installations-Zugriffstoken
/// über die GitHub-API. Geheimnisse werden nur serverintern entschlüsselt und niemals
/// über einen Endpunkt zurückgegeben.</summary>
public sealed class GitHubAppAuthService
{
    private static readonly TimeSpan JwtLifetime = TimeSpan.FromMinutes(9);
    private static readonly TimeSpan JwtClockSkew = TimeSpan.FromSeconds(60);

    private readonly HttpClient _httpClient;
    private readonly GitHubAppConnectionService _connections;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Authentifizierungs-Service.</summary>
    /// <param name="httpClient">Der für die GitHub-API konfigurierte HTTP-Client.</param>
    /// <param name="connections">Der Anbindungs-Verwaltungsservice als Secret-Quelle.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public GitHubAppAuthService(
        HttpClient httpClient,
        GitHubAppConnectionService connections,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _httpClient = httpClient;
        _connections = connections;
        _timeProvider = timeProvider;
    }

    /// <summary>Erzeugt ein RS256-signiertes GitHub-App-JWT für eine verwaltete Anbindung.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Das signierte JWT.</returns>
    public async Task<string> CreateAppJwtAsync(Guid connectionId, CancellationToken cancellationToken = default)
    {
        var material = await _connections.GetAuthenticationMaterialAsync(connectionId, cancellationToken).ConfigureAwait(false);
        if (material is null)
        {
            throw new GitHubAppAuthenticationException(
                "Die GitHub-App-Anbindung existiert nicht oder ist unvollständig.");
        }

        return CreateAppJwt(material.AppId, material.PrivateKey, _timeProvider.GetUtcNow());
    }

    /// <summary>Bezieht ein Installations-Zugriffstoken für eine verwaltete Anbindung.
    /// Das Token wird an den Aufrufer innerhalb des Servers zurückgegeben, aber nicht persistiert.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische GitHub-Installations-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Token und Ablaufzeitpunkt.</returns>
    public async Task<GitHubInstallationAccessToken> CreateInstallationAccessTokenAsync(
        Guid connectionId,
        long installationId,
        CancellationToken cancellationToken = default)
    {
        if (installationId <= 0)
            throw new ArgumentException("Die Installations-Id muss eine positive Zahl sein.", nameof(installationId));

        var jwt = await CreateAppJwtAsync(connectionId, cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"app/installations/{installationId.ToString(CultureInfo.InvariantCulture)}/access_tokens");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new GitHubAppAuthenticationException(
                $"GitHub lehnte den Installations-Token-Bezug mit HTTP {(int)response.StatusCode} ab.",
                response.StatusCode);
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var token = root.TryGetProperty("token", out var tokenElement) ? tokenElement.GetString() : null;
        var expiresAtText = root.TryGetProperty("expires_at", out var expiresElement) ? expiresElement.GetString() : null;
        if (string.IsNullOrWhiteSpace(token)
            || !DateTimeOffset.TryParse(expiresAtText, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var expiresAt))
        {
            throw new GitHubAppAuthenticationException(
                "Die GitHub-Antwort enthielt kein vollständiges Installations-Zugriffstoken.");
        }

        return new GitHubInstallationAccessToken(token, expiresAt);
    }

    /// <summary>Erzeugt ein RS256-signiertes JWT gemäß GitHub-App-Spezifikation.</summary>
    /// <param name="appId">Die numerische GitHub-App-Id.</param>
    /// <param name="privateKeyPem">Der PEM-kodierte RSA-Private-Key.</param>
    /// <param name="now">Der aktuelle UTC-Zeitpunkt.</param>
    /// <returns>Das signierte JWT.</returns>
    public static string CreateAppJwt(long appId, string privateKeyPem, DateTimeOffset now)
    {
        if (appId <= 0)
            throw new ArgumentException("Die App-Id muss eine positive Zahl sein.", nameof(appId));
        ArgumentException.ThrowIfNullOrWhiteSpace(privateKeyPem);

        var header = Base64UrlEncode(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"));
        var issuedAt = now.Add(-JwtClockSkew).ToUnixTimeSeconds();
        var expiresAt = now.Add(JwtLifetime).ToUnixTimeSeconds();
        var payloadJson = JsonSerializer.Serialize(new
        {
            iat = issuedAt,
            exp = expiresAt,
            iss = appId.ToString(CultureInfo.InvariantCulture),
        });
        var payload = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        var unsigned = $"{header}.{payload}";

        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var signature = rsa.SignData(
            Encoding.ASCII.GetBytes(unsigned),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        return $"{unsigned}.{Base64UrlEncode(signature)}";
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
}

/// <summary>Ein von GitHub bezogenes Installations-Zugriffstoken.</summary>
/// <param name="Token">Der Token-Klartext für unmittelbare GitHub-API-Aufrufe.</param>
/// <param name="ExpiresAtUtc">Der von GitHub gemeldete Ablaufzeitpunkt.</param>
public sealed record GitHubInstallationAccessToken(string Token, DateTimeOffset ExpiresAtUtc);

/// <summary>Fehler bei der GitHub-App-Authentifizierung oder beim Installations-Token-Bezug.</summary>
public sealed class GitHubAppAuthenticationException : Exception
{
    /// <summary>Erstellt den Fehler ohne HTTP-Status.</summary>
    /// <param name="message">Die Fehlermeldung.</param>
    public GitHubAppAuthenticationException(string message) : base(message)
    {
    }

    /// <summary>Erstellt den Fehler mit HTTP-Status der GitHub-Antwort.</summary>
    /// <param name="message">Die Fehlermeldung.</param>
    /// <param name="statusCode">Der HTTP-Statuscode.</param>
    public GitHubAppAuthenticationException(string message, HttpStatusCode statusCode) : base(message)
    {
        StatusCode = statusCode;
    }

    /// <summary>Der HTTP-Status der GitHub-Antwort, sofern der Fehler aus einer HTTP-Antwort stammt.</summary>
    public HttpStatusCode? StatusCode { get; }
}
