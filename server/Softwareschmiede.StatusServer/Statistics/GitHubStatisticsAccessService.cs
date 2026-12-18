using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Ergebnis der erfolgreichen Credential-Auswahl zu Scanbeginn.</summary>
/// <param name="Credential">Die gewählte Credential-Identität.</param>
/// <param name="Metadata">Die mit dieser Credential gelesenen kanonischen Metadaten.</param>
public sealed record GitHubStatisticsScanCredentialResult(
    GitHubStatisticsCredential Credential,
    GitHubRepositoryMetadataResult Metadata);

/// <summary>Credential-Auswahl und Token-Lebenszyklus des GitHub-Statistikzugriffs.
/// Kandidaten werden lazy in fester Reihenfolge geprüft: Ein Kandidat gilt erst dann als
/// verwendbar, wenn Repository-Metadaten lesbar sind <em>und</em> eine leichte
/// Issues-Endpunkt-Probe mit validem 200-JSON antwortet, weil Installationen Metadaten
/// über die implizite <c>Metadata:read</c>-Berechtigung ohne <c>Issues:read</c> lesen können.</summary>
public sealed class GitHubStatisticsAccessService
{
    private readonly GitHubAppInstallationStore _installationStore;
    private readonly GitHubAppAuthService _appAuthService;
    private readonly GitHubInstallationTokenCache _tokenCache;
    private readonly GitHubRepositoryStatisticsApiClient _apiClient;
    private readonly IOptions<GitHubOptions> _gitHubOptions;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Zugriffsdienst.</summary>
    /// <param name="installationStore">Der Installationsspeicher.</param>
    /// <param name="appAuthService">Der GitHub-App-Authentifizierungsdienst.</param>
    /// <param name="tokenCache">Der prozessinterne Installationstoken-Cache.</param>
    /// <param name="apiClient">Der Statistik-API-Client.</param>
    /// <param name="gitHubOptions">Die GitHub-Optionen.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public GitHubStatisticsAccessService(
        GitHubAppInstallationStore installationStore,
        GitHubAppAuthService appAuthService,
        GitHubInstallationTokenCache tokenCache,
        GitHubRepositoryStatisticsApiClient apiClient,
        IOptions<GitHubOptions> gitHubOptions,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(installationStore);
        ArgumentNullException.ThrowIfNull(appAuthService);
        ArgumentNullException.ThrowIfNull(tokenCache);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(gitHubOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _installationStore = installationStore;
        _appAuthService = appAuthService;
        _tokenCache = tokenCache;
        _apiClient = apiClient;
        _gitHubOptions = gitHubOptions;
        _timeProvider = timeProvider;
    }

    /// <summary>Das normalisierte konfigurierte <c>GitHub:Token</c> (PAT) oder <c>null</c>.
    /// Wird ausschließlich zur Rekonstruktion einer persistierten Scan-Credential-Identität
    /// verwendet und niemals in Logs oder Fehlertexte übernommen.</summary>
    public string? ConfiguredPat => GitHubTokenNormalizer.Normalize(_gitHubOptions.Value.Token);

    /// <summary>Wählt zu Scanbeginn die erste verwendbare Credential-Identität für ein
    /// Repository anhand seiner numerischen Id. Ein 401/403/404 auf Metadaten oder Probe
    /// führt zum nächsten Kandidaten; Rate-Limits, 5xx, Netzwerkfehler und ungültige
    /// Antworten werden sofort als Fehler des Scanstarts geworfen.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="fallbackFullName">Der zuletzt bekannte vollständige Name, sofern bekannt.</param>
    /// <param name="scanKind">Die Scanart der Probe.</param>
    /// <param name="sinceUtc">Die Untergrenze bei inkrementellen Scans.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die gewählte Credential samt Metadaten.</returns>
    public async Task<GitHubStatisticsScanCredentialResult> SelectCredentialForScanAsync(
        long repositoryId,
        string? fallbackFullName,
        GitHubRepositoryStatisticsScanKind scanKind,
        DateTimeOffset? sinceUtc,
        CancellationToken cancellationToken = default)
    {
        var candidates = new List<GitHubStatisticsCredential>();

        var mappings = await _installationStore.FindMappingsByRepositoryIdAsync(repositoryId, cancellationToken);
        foreach (var mapping in mappings.OrderBy(m => m.ConnectionId).ThenBy(m => m.InstallationId))
        {
            candidates.Add(GitHubStatisticsCredential.Installation(mapping.ConnectionId, mapping.InstallationId));
        }

        var pat = GitHubTokenNormalizer.Normalize(_gitHubOptions.Value.Token);
        if (pat is not null)
        {
            candidates.Add(GitHubStatisticsCredential.Pat(pat));
        }

        candidates.Add(GitHubStatisticsCredential.Anonymous());

        GitHubRepositoryStatisticsApiException? lastCandidateError = null;
        foreach (var candidate in candidates)
        {
            string? token;
            try
            {
                token = await GetTokenAsync(candidate, cancellationToken);
            }
            catch (GitHubAppAuthenticationException)
            {
                // Der Installations-Token-Bezug dieses Kandidaten schlägt fehl:
                // wie ein nicht passender Kandidat überspringen.
                continue;
            }

            GitHubRepositoryMetadataResult metadata;
            try
            {
                metadata = await _apiClient.GetRepositoryByIdAsync(repositoryId, fallbackFullName, token, cancellationToken);
            }
            catch (GitHubRepositoryStatisticsApiException ex) when (IsCandidateMiss(ex))
            {
                lastCandidateError = ex;
                continue;
            }

            try
            {
                await _apiClient.GetIssuePageAsync(
                    repositoryId, metadata.FullName, scanKind, sinceUtc, page: 1, pageSize: 1, token, cancellationToken);
            }
            catch (GitHubRepositoryStatisticsApiException ex) when (IsCandidateMiss(ex))
            {
                lastCandidateError = ex;
                continue;
            }

            return new GitHubStatisticsScanCredentialResult(candidate, metadata);
        }

        // Erst beim letzten Kandidaten entsteht der kontrollierte Fehler.
        var finalCategory = lastCandidateError?.Category ?? GitHubRepositoryStatisticsApiException.CategoryNotFound;
        throw new GitHubRepositoryStatisticsApiException(
            finalCategory,
            finalCategory == GitHubRepositoryStatisticsApiException.CategoryAuthentication
                ? "Keine der verfügbaren Zugangsmöglichkeiten konnte das Repository lesen."
                : "Das Repository konnte mit keiner Zugangsmöglichkeit gefunden werden.",
            lastCandidateError?.StatusCode);
    }

    /// <summary>Bezieht das aktuell gültige Token einer Credential. Installationstokens
    /// werden über den prozessinternen Cache bis <c>expires_at − 5min</c> wiederverwendet
    /// und danach für dieselbe Installation erneuert; ein Wechsel auf PAT/anonym mitten
    /// im Scan findet nicht statt. Der anonyme Kandidat liefert nachweislich <c>null</c>.</summary>
    /// <param name="credential">Die Credential-Identität.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Das Bearer-Token oder <c>null</c> für anonymen Zugriff.</returns>
    public async Task<string?> GetTokenAsync(GitHubStatisticsCredential credential, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credential);

        switch (credential.Kind)
        {
            case GitHubRepositoryStatisticsCredentialKind.Anonymous:
                return null;
            case GitHubRepositoryStatisticsCredentialKind.Pat:
                return credential.PatToken;
            case GitHubRepositoryStatisticsCredentialKind.Installation:
                var connectionId = credential.ConnectionId!.Value;
                var installationId = credential.InstallationId!.Value;
                if (_tokenCache.TryGet(connectionId, installationId, out var cached, out _))
                {
                    return cached;
                }

                var fresh = await _appAuthService.CreateInstallationAccessTokenAsync(connectionId, installationId, cancellationToken);
                _tokenCache.Store(connectionId, installationId, fresh.Token, fresh.ExpiresAtUtc);
                return fresh.Token;
            default:
                throw new InvalidOperationException("Unbekannte Credential-Art.");
        }
    }

    /// <summary>Verwirft das gecachte Installationstoken, damit der nächste Zugriff
    /// denselben Installations-Token erneuert (z. B. nach einem als abgelaufen
    /// klassifizierten 401 während eines Scans).</summary>
    /// <param name="credential">Die betroffene Credential.</param>
    public void InvalidateInstallationToken(GitHubStatisticsCredential credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (credential.Kind == GitHubRepositoryStatisticsCredentialKind.Installation)
        {
            _tokenCache.Invalidate(credential.ConnectionId!.Value, credential.InstallationId!.Value);
        }
    }

    /// <summary>Prüft, ob ein Fehler einen Kandidaten als nicht passend überspringen lässt
    /// (401/403/404 — GitHub tarnt fehlende Berechtigung auf private Repositories häufig
    /// bewusst als 404). Rate-Limits, 5xx, Netzwerkfehler und ungültige Antworten sind
    /// dagegen sofortige Fehler des Scanstarts.</summary>
    private static bool IsCandidateMiss(GitHubRepositoryStatisticsApiException ex)
    {
        return ex.Category is GitHubRepositoryStatisticsApiException.CategoryAuthentication
            or GitHubRepositoryStatisticsApiException.CategoryNotFound;
    }

    /// <summary>Aktuelle Serverzeit des Diensts (für Testbarkeit und Diagnose).</summary>
    /// <returns>Der aktuelle UTC-Zeitpunkt.</returns>
    public DateTimeOffset GetUtcNow() => _timeProvider.GetUtcNow();
}
