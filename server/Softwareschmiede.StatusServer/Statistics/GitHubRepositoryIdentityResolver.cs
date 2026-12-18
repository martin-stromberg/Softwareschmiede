using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Löst <c>owner/repo</c> einmalig numerisch auf und schreibt positive Ergebnisse
/// in den Repository-Katalog. Die Kandidatenreihenfolge ist: Installationen aus
/// <c>FindMappingsByFullNameAsync</c> (sortiert nach <c>(ConnectionId, InstallationId)</c>),
/// dann das normalisierte <c>GitHub:Token</c> (PAT), dann anonymer öffentlicher Zugriff.
/// Positive Ergebnisse werden 15 Minuten gecacht; negative Ergebnisse nur dann, wenn kein
/// Kandidat an einer vorübergehenden Störung (Netzwerk, Server, Rate-Limit, Timeout,
/// Authentifizierung, ungültige Antwort) scheiterte — ein kurzzeitiger Infrastrukturausfall
/// darf ein konfiguriertes Repository nicht bis zu 15 Minuten kontrolliert auf 404 sperren.</summary>
public sealed class GitHubRepositoryIdentityResolver
{
    private readonly GitHubAppInstallationStore _installationStore;
    private readonly GitHubStatisticsAccessService _accessService;
    private readonly GitHubRepositoryStatisticsApiClient _apiClient;
    private readonly GitHubRepositoryIdentityResolutionCache _cache;
    private readonly RepositoryStatisticsStore _store;
    private readonly IOptions<GitHubOptions> _gitHubOptions;

    /// <summary>Erstellt den Resolver.</summary>
    /// <param name="installationStore">Der Installationsspeicher.</param>
    /// <param name="accessService">Der Zugriffsdienst für Token.</param>
    /// <param name="apiClient">Der Statistik-API-Client.</param>
    /// <param name="cache">Der Auflösungscache.</param>
    /// <param name="store">Der Statistikspeicher für Katalog-Upserts.</param>
    /// <param name="gitHubOptions">Die GitHub-Optionen.</param>
    public GitHubRepositoryIdentityResolver(
        GitHubAppInstallationStore installationStore,
        GitHubStatisticsAccessService accessService,
        GitHubRepositoryStatisticsApiClient apiClient,
        GitHubRepositoryIdentityResolutionCache cache,
        RepositoryStatisticsStore store,
        IOptions<GitHubOptions> gitHubOptions)
    {
        ArgumentNullException.ThrowIfNull(installationStore);
        ArgumentNullException.ThrowIfNull(accessService);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(gitHubOptions);
        _installationStore = installationStore;
        _accessService = accessService;
        _apiClient = apiClient;
        _cache = cache;
        _store = store;
        _gitHubOptions = gitHubOptions;
    }

    /// <summary>Löst <c>owner/repo</c> numerisch auf. Positive Ergebnisse werden als
    /// Katalogeintrag der übergebenen Erkennungsquelle persistiert.</summary>
    /// <param name="owner">Der Besitzer.</param>
    /// <param name="name">Der Repository-Name.</param>
    /// <param name="source">Die Erkennungsquelle dieser Anforderung.</param>
    /// <param name="updateCanonicalMetadata">Gibt an, ob der Katalog kanonische Metadaten übernehmen darf.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die numerische Id oder <c>null</c> bei kontrolliertem Misserfolg.</returns>
    public async Task<long?> ResolveAsync(
        string owner,
        string name,
        RepositoryDiscoverySource source,
        bool updateCanonicalMetadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var normalized = RepositoryStatisticsStore.NormalizeFullName(owner, name);
        if (_cache.TryGet(normalized, out var cached))
        {
            return cached;
        }

        var candidates = new List<GitHubStatisticsCredential>();
        var mappings = await _installationStore.FindMappingsByFullNameAsync(owner.Trim() + "/" + name.Trim(), cancellationToken);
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

        var sawTransientFailure = false;
        foreach (var candidate in candidates)
        {
            string? token;
            try
            {
                token = await _accessService.GetTokenAsync(candidate, cancellationToken);
            }
            catch (GitHubAppAuthenticationException)
            {
                // Der Token-Bezug der Installation ist derzeit gestört; das sagt nichts
                // über die Existenz des Repositories aus und zählt daher als vorübergehend.
                sawTransientFailure = true;
                continue;
            }

            GitHubRepositoryMetadataResult metadata;
            try
            {
                metadata = await _apiClient.GetRepositoryByNameAsync(owner, name, token, cancellationToken);
            }
            catch (GitHubRepositoryStatisticsApiException ex)
            {
                // Die Katalogauflösung ist bewusst best-effort: Rate-Limits, Server-,
                // Netzwerk-, Timeout- oder ungültige Antworten dürfen niemals als
                // unbehandelte Ausnahme in einen Seitenaufruf propagieren. Der nächste
                // Credential-Kandidat wird dennoch geprüft. Für den Negativcache wird
                // unterschieden: ein echtes 404/410 ist eine definitive Auskunft, während
                // infrastrukturelle Fehler (Netzwerk, Server, Rate-Limit, Timeout,
                // Authentifizierung, ungültige Antwort) keine Aussage über die Existenz
                // des Repositories treffen.
                if (ex.Category != GitHubRepositoryStatisticsApiException.CategoryNotFound)
                {
                    sawTransientFailure = true;
                }

                continue;
            }

            await _store.UpsertCatalogEntryAsync(
                metadata.RepositoryId,
                metadata.Owner,
                metadata.Name,
                metadata.HtmlUrl,
                metadata.CreatedUtc,
                source,
                updateCanonicalMetadata,
                cancellationToken);
            _cache.Store(normalized, metadata.RepositoryId);
            return metadata.RepositoryId;
        }

        // Negatives Ergebnis nur cachen, wenn kein einziger Kandidat an einer vorübergehenden
        // Störung scheiterte: Nach einer kurzzeitigen GitHub-Störung würde ein 15-minütiger
        // Negativcache ein konfiguriertes, tatsächlich existierendes Repository kontrolliert
        // auf die 404-Seite sperren, obwohl die Störung längst vorbei ist. Ohne Negativcache
        // entsteht zwar erneuter API-Druck beim nächsten Seitenaufruf, der bleibt aber durch
        // die Kandidatenanzahl und das Client-Timeout je Kandidat begrenzt — und endet
        // automatisch, sobald die Störung vorbei ist oder ein Kandidat wieder eindeutig
        // antwortet (positiv oder definitiv nicht gefunden).
        if (!sawTransientFailure)
        {
            _cache.Store(normalized, null);
        }

        return null;
    }
}
