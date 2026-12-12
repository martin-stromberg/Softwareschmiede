using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Options;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Read-Only-Sicht eines GitHub-Pull-Requests für die Status-Seite.</summary>
/// <param name="Number">Die Pull-Request-Nummer.</param>
/// <param name="Title">Der Titel.</param>
/// <param name="Url">Die HTML-URL beim Provider.</param>
public sealed record GitHubPullRequestView(int Number, string Title, string Url);

/// <summary>Read-Only-Sicht eines GitHub-Releases für die Status-Seite.</summary>
/// <param name="Name">Der Release-Name (Fallback: Tag).</param>
/// <param name="TagName">Der Tag-Name.</param>
/// <param name="Url">Die HTML-URL beim Provider.</param>
/// <param name="PublishedUtc">Der Veröffentlichungszeitpunkt (UTC).</param>
public sealed record GitHubReleaseView(string Name, string TagName, string Url, DateTimeOffset? PublishedUtc);

/// <summary>Aggregierter, read-only GitHub-Status eines konfigurierten Repositories.</summary>
/// <param name="DisplayName">Der Anzeigename im Format <c>owner/repo</c>.</param>
/// <param name="Url">Die HTML-URL des Repositories.</param>
/// <param name="OpenPullRequests">Offene Pull Requests (Top-N).</param>
/// <param name="Releases">Letzte Releases (Top-N).</param>
/// <param name="OpenIssuesCount">Anzahl offener Issues (ohne PRs); <see langword="null"/> bei Fehler.</param>
/// <param name="FetchedUtc">Zeitpunkt des letzten erfolgreichen Abrufs (UTC); <see langword="null"/>, falls nie erfolgreich.</param>
/// <param name="Error">Letzter Fehler, falls ein Endpunkt fehlschlug.</param>
/// <param name="ErrorUtc">Zeitpunkt des letzten Fehlers (UTC).</param>
public sealed record GitHubRepositoryStatus(
    string DisplayName,
    string Url,
    IReadOnlyList<GitHubPullRequestView> OpenPullRequests,
    IReadOnlyList<GitHubReleaseView> Releases,
    int? OpenIssuesCount,
    DateTimeOffset? FetchedUtc,
    string? Error,
    DateTimeOffset? ErrorUtc)
{
    /// <summary>Die numerische GitHub-Repository-Id, sofern eindeutig aufgelöst.
    /// Interne Statistik-Metadaten; erscheinen bewusst nicht in <c>/status.json</c>.</summary>
    [JsonIgnore]
    internal long? RepositoryId { get; init; }

    /// <summary>Gibt an, ob das Repository über die automatische Erkennung (statt der
    /// expliziten Konfiguration) in der effektiven Menge steht. Interne Statistik-Metadaten.</summary>
    [JsonIgnore]
    internal bool IsAutoDiscovered { get; init; }
}

/// <summary>Ergebnis der Repository-Statusermittlung inklusive optionalem,
/// repository-übergreifendem Discovery-Status (nur bei aktiver Auto-Discovery).</summary>
/// <param name="Repositories">Die effektiv angezeigten Repository-Stati.</param>
/// <param name="Discovery">Der Discovery-Status oder <see langword="null"/> bei deaktivierter Discovery.</param>
public sealed record GitHubRepositoryStatusOverview(
    IReadOnlyList<GitHubRepositoryStatus> Repositories,
    GitHubRepositoryDiscoveryStatus? Discovery);

/// <summary>Repository-übergreifender Status der automatischen Repository-Erkennung
/// für die HTML-Anzeige und das additive <c>gitHubDiscovery</c>-JSON-Feld.</summary>
/// <param name="Mode">Der Discovery-Modus: <c>user-token</c> oder <c>public-owner</c>.</param>
/// <param name="RepositoryCount">Anzahl der zusätzlich durch Discovery übernommenen Repositories.</param>
/// <param name="IsTruncated">Ob wegen einer positiven Obergrenze Repositories weggelassen wurden.</param>
/// <param name="MaxRepositories">Die konfigurierte Obergrenze; <see langword="null"/> = unbegrenzt.</param>
/// <param name="UsesStaleData">Ob mindestens eine Discovery-Page aus einem veralteten Cache-Payload stammt.</param>
/// <param name="FetchedUtc">Ältester Datenstand aller verwendeten Discovery-Pages; <see langword="null"/>, falls nie erfolgreich.</param>
/// <param name="Error">Letzter Discovery-Fehler; <see langword="null"/> bedeutet keinen aktuellen Fehler.</param>
/// <param name="ErrorUtc">Zeitpunkt des letzten Discovery-Fehlers (UTC).</param>
public sealed record GitHubRepositoryDiscoveryStatus(
    string Mode,
    int RepositoryCount,
    bool IsTruncated,
    int? MaxRepositories,
    bool UsesStaleData,
    DateTimeOffset? FetchedUtc,
    string? Error,
    DateTimeOffset? ErrorUtc);

/// <summary>
/// Aggregiert serverseitig öffentliche GitHub-Repository-Daten mit ETag- und TTL-basiertem Cache.
/// Alle Endpunkte sind read-only; ein optionales Token erhöht lediglich das Rate-Limit.
/// </summary>
public sealed class GitHubStatusService
{
    private const int DiscoveryPageSize = 100;

    private readonly HttpClient _httpClient;
    private readonly StatusServerOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GitHubStatusService> _logger;
    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _fetchLocks = new(StringComparer.Ordinal);
    private readonly TimeSpan _ttl;

    /// <summary>Erstellt den Dienst.</summary>
    /// <param name="httpClient">Der konfigurierte <see cref="HttpClient"/> (named client <c>github</c>).</param>
    /// <param name="options">Die Server-Konfiguration.</param>
    /// <param name="timeProvider">Die Zeitquelle für den TTL-Cache.</param>
    /// <param name="logger">Der Logger.</param>
    public GitHubStatusService(
        HttpClient httpClient,
        IOptions<StatusServerOptions> options,
        TimeProvider timeProvider,
        ILogger<GitHubStatusService> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _httpClient = httpClient;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
        _ttl = TimeSpan.FromSeconds(Math.Max(5, _options.GitHub.CacheTtlSeconds));
    }

    /// <summary>Liefert den aggregierten Status aller konfigurierten Repositories.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Repository-Stati in konfigurierter Reihenfolge.</returns>
    public async Task<IReadOnlyList<GitHubRepositoryStatus>> GetRepositoryStatusesAsync(CancellationToken cancellationToken)
        => (await GetRepositoryStatusOverviewAsync(cancellationToken).ConfigureAwait(false)).Repositories;

    /// <summary>Liefert den aggregierten Status aller effektiven Repositories inklusive
    /// optionalem Discovery-Status. Bei deaktivierter Discovery (<c>GitHub:AutoDiscover=false</c>)
    /// bleiben Aufrufe, Reihenfolge und Duplikatbehandlung der expliziten Liste unverändert.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Repository-Stati und der Discovery-Status (oder <see langword="null"/>).</returns>
    public async Task<GitHubRepositoryStatusOverview> GetRepositoryStatusOverviewAsync(CancellationToken cancellationToken)
    {
        var explicitRepositories = ParseExplicitRepositories();
        GitHubDiscoveryResult? discovery = null;
        if (_options.GitHub.AutoDiscover)
            discovery = await DiscoverRepositoriesAsync(explicitRepositories, cancellationToken).ConfigureAwait(false);

        var effectiveRepositories = discovery is null
            ? explicitRepositories
            : MergeRepositories(explicitRepositories, discovery.Repositories);

        var explicitNames = new HashSet<string>(
            explicitRepositories.Select(r => r.DisplayName), StringComparer.OrdinalIgnoreCase);
        var result = new List<GitHubRepositoryStatus>();
        foreach (var repo in effectiveRepositories)
        {
            // Konfigurierte Duplikate gewinnen in der Statusaggregation; ein Eintrag gilt nur
            // dann als auto-erkannt, wenn er nicht zugleich explizit konfiguriert ist.
            var isAutoDiscovered = discovery is not null && !explicitNames.Contains(repo.DisplayName);
            long? repositoryId = null;
            if (isAutoDiscovered
                && discovery!.RepositoryIds is not null
                && discovery.RepositoryIds.TryGetValue(repo.DisplayName.ToLowerInvariant(), out var discoveredId))
            {
                repositoryId = discoveredId;
            }

            // Die Metadaten-Fallbackauflösung gilt nur für konfigurierte Repositories; auto-erkannte
            // Repositories liefern ihre Id bereits in der Discovery-Antwort mit.
            if (!isAutoDiscovered)
            {
                repositoryId ??= await TryResolveRepositoryIdAsync(repo, cancellationToken).ConfigureAwait(false);
            }
            var status = await GetRepositoryStatusAsync(repo, cancellationToken).ConfigureAwait(false);
            result.Add(status with { RepositoryId = repositoryId, IsAutoDiscovered = isAutoDiscovered });
        }

        return new GitHubRepositoryStatusOverview(result, discovery?.Status);
    }

    /// <summary>Wertet die explizit konfigurierte <c>GitHub:Repositories</c>-Liste aus;
    /// ungültige Einträge werden mit Warn-Log übersprungen.</summary>
    private List<GitHubRepositoryOptions> ParseExplicitRepositories()
    {
        var result = new List<GitHubRepositoryOptions>();
        foreach (var repoValue in _options.GitHub.Repositories)
        {
            if (!GitHubRepositoryOptions.TryParse(repoValue, out var repo) || repo is null)
            {
                _logger.LogWarning("Ungültiger GitHub-Repository-Eintrag '{Value}' – wird übersprungen.", repoValue);
                continue;
            }

            result.Add(repo);
        }

        return result;
    }

    /// <summary>Union aus expliziten Einträgen (in Originalreihenfolge zuerst) und den
    /// zusätzlich erkannten Discovery-Repositories; Duplikate werden ordinal-ignore-case
    /// dedupliziert, wobei der explizite Eintrag gewinnt.</summary>
    private static List<GitHubRepositoryOptions> MergeRepositories(
        IReadOnlyList<GitHubRepositoryOptions> explicitRepositories,
        IReadOnlyList<GitHubRepositoryOptions> discoveredRepositories)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<GitHubRepositoryOptions>();
        foreach (var repo in explicitRepositories)
        {
            seen.Add(repo.DisplayName);
            result.Add(repo);
        }

        foreach (var repo in discoveredRepositories)
        {
            if (seen.Add(repo.DisplayName))
                result.Add(repo);
        }

        return result;
    }

    /// <summary>Ermittelt die automatisch erkannten Repositories: validiert die
    /// Discovery-Konfiguration, lädt alle Pages, filtert/mappt, sortiert deterministisch
    /// und kappt optional. Explizite Repositories werden bereits geparst übergeben.</summary>
    private async Task<GitHubDiscoveryResult> DiscoverRepositoriesAsync(
        IReadOnlyList<GitHubRepositoryOptions> explicitRepositories,
        CancellationToken cancellationToken)
    {
        var gitHub = _options.GitHub;
        var hasToken = GitHubTokenNormalizer.Normalize(gitHub.Token) is not null;
        var mode = hasToken ? DiscoveryMode.UserToken : DiscoveryMode.PublicOwner;
        var modeName = mode == DiscoveryMode.UserToken ? "user-token" : "public-owner";
        int? maxRepositories = gitHub.AutoDiscoverMaxRepositories > 0 ? gitHub.AutoDiscoverMaxRepositories : null;

        if (ValidateDiscoveryConfiguration() is { } configurationError)
        {
            return new GitHubDiscoveryResult([], new GitHubRepositoryDiscoveryStatus(
                modeName, 0, false, maxRepositories, false, null,
                configurationError, _timeProvider.GetUtcNow()));
        }

        var pages = await LoadDiscoveryPagesAsync(mode, cancellationToken).ConfigureAwait(false);
        if (pages.FatalError is not null)
        {
            // Keine verwertbaren aktuellen oder stale Daten: keine unvollständige Auto-Menge anzeigen.
            return new GitHubDiscoveryResult([], new GitHubRepositoryDiscoveryStatus(
                modeName, 0, false, maxRepositories, pages.UsesStaleData, pages.OldestFetchedUtc,
                pages.FatalError, pages.FatalErrorUtc));
        }

        var items = FilterAndMapDiscoveredRepositories(pages.Entries, explicitRepositories);
        var ordered = SortDiscoveredRepositories(items);
        var limited = LimitDiscoveredRepositories(ordered, maxRepositories);
        var status = CreateDiscoveryStatus(
            modeName, limited.Repositories.Count, limited.IsTruncated, maxRepositories, pages);
        var repositoryIds = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var item in limited.Repositories)
        {
            if (item.Row.Id > 0)
                repositoryIds[item.Repository.DisplayName.ToLowerInvariant()] = item.Row.Id;
        }

        return new GitHubDiscoveryResult(
            limited.Repositories.Select(i => i.Repository).ToList(), status, repositoryIds);
    }

    /// <summary>Lädt den modusabhängigen Discovery-Endpunkt vollständig paginiert und
    /// aggregiert dabei Stale-/Fehlerzustände sowie den ältesten verwendeten Datenstand.</summary>
    private async Task<DiscoveryPagesResult> LoadDiscoveryPagesAsync(
        DiscoveryMode mode, CancellationToken cancellationToken)
    {
        var entries = new List<GitHubDiscoveredRepositoryResponse>();
        var usesStaleData = false;
        string? error = null;
        DateTimeOffset? errorUtc = null;
        DateTimeOffset? oldestFetchedUtc = null;

        for (var page = 1; ; page++)
        {
            var relativeUrl = BuildDiscoveryRelativeUrl(mode, page);
            var result = await GetCachedJsonAsync<GitHubDiscoveredRepositoryResponse[]>(
                relativeUrl, cancellationToken, ex => DescribeDiscoveryError(ex, mode)).ConfigureAwait(false);

            if (result.Value is null)
            {
                var fatalError = result.Error ?? "Die Repository-Erkennung lieferte keine verwertbaren Daten.";
                return new DiscoveryPagesResult(
                    entries, usesStaleData, error, errorUtc, oldestFetchedUtc,
                    fatalError, result.ErrorUtc ?? _timeProvider.GetUtcNow());
            }

            if (result.Error is not null)
            {
                usesStaleData = true;
                error = result.Error;
                errorUtc = result.ErrorUtc;
            }

            if (result.FetchedUtc is { } fetchedUtc)
                oldestFetchedUtc = oldestFetchedUtc is null || fetchedUtc < oldestFetchedUtc ? fetchedUtc : oldestFetchedUtc;

            entries.AddRange(result.Value);
            if (result.Value.Length < DiscoveryPageSize)
                break;
        }

        return new DiscoveryPagesResult(entries, usesStaleData, error, errorUtc, oldestFetchedUtc, null, null);
    }

    /// <summary>Filtert Forks, Archive und Sichtbarkeit, bildet gültige <c>full_name</c>-Werte
    /// auf Repository-Optionen ab und dedupliziert gegen Discovery- und explizite Einträge.</summary>
    private List<DiscoveredRepositoryItem> FilterAndMapDiscoveredRepositories(
        IReadOnlyList<GitHubDiscoveredRepositoryResponse> entries,
        IReadOnlyList<GitHubRepositoryOptions> explicitRepositories)
    {
        var gitHub = _options.GitHub;
        var visibility = gitHub.AutoDiscoverVisibility.Trim().ToLowerInvariant();
        var explicitNames = new HashSet<string>(
            explicitRepositories.Select(r => r.DisplayName), StringComparer.OrdinalIgnoreCase);

        var items = new List<DiscoveredRepositoryItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (entry.Archived && !gitHub.AutoDiscoverIncludeArchived)
                continue;
            if (entry.Fork && !gitHub.AutoDiscoverIncludeForks)
                continue;
            var visible = visibility switch
            {
                "private" => entry.Private,
                "all" => true,
                _ => !entry.Private,
            };
            if (!visible)
                continue;
            if (!GitHubRepositoryOptions.TryParse(entry.FullName, out var repo) || repo is null)
            {
                _logger.LogWarning("Unleserlicher Discovery-Eintrag '{FullName}' – wird übersprungen.", entry.FullName);
                continue;
            }

            if (!seen.Add(repo.DisplayName) || explicitNames.Contains(repo.DisplayName))
                continue;

            items.Add(new DiscoveredRepositoryItem(repo, entry));
        }

        return items;
    }

    /// <summary>Sortiert die gefilterten Repositories nach dem konfigurierten Feld und der
    /// aufgelösten Richtung; Gleichstände fallen deterministisch auf <c>full_name</c> zurück.</summary>
    private List<DiscoveredRepositoryItem> SortDiscoveredRepositories(
        IReadOnlyList<DiscoveredRepositoryItem> items)
    {
        var gitHub = _options.GitHub;
        var sort = gitHub.AutoDiscoverSort.Trim().ToLowerInvariant();
        var ascending = ResolveSortDirection() == "asc";
        var ordered = items.ToList();
        ordered.Sort((x, y) =>
        {
            int primary;
            if (sort == "full_name")
            {
                primary = string.Compare(x.Repository.DisplayName, y.Repository.DisplayName,
                    StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                var xValue = sort switch
                {
                    "created" => x.Row.CreatedAt,
                    "pushed" => x.Row.PushedAt,
                    _ => x.Row.UpdatedAt,
                };
                var yValue = sort switch
                {
                    "created" => y.Row.CreatedAt,
                    "pushed" => y.Row.PushedAt,
                    _ => y.Row.UpdatedAt,
                };
                primary = Nullable.Compare(xValue, yValue);
            }

            if (!ascending)
                primary = -primary;
            if (primary != 0)
                return primary;

            // Deterministischer Tie-Breaker: full_name (case-insensitiv, dann ordinal).
            var tie = string.Compare(x.Repository.DisplayName, y.Repository.DisplayName,
                StringComparison.OrdinalIgnoreCase);
            return tie != 0
                ? tie
                : string.Compare(x.Repository.DisplayName, y.Repository.DisplayName, StringComparison.Ordinal);
        });
        return ordered;
    }

    /// <summary>Kappt die sortierte Discovery-Menge auf eine positive Obergrenze und meldet,
    /// ob Einträge weggelassen wurden.</summary>
    private static (List<DiscoveredRepositoryItem> Repositories, bool IsTruncated) LimitDiscoveredRepositories(
        IReadOnlyList<DiscoveredRepositoryItem> ordered, int? maxRepositories)
    {
        if (maxRepositories is not { } max || ordered.Count <= max)
            return (ordered.ToList(), false);

        return (ordered.Take(max).ToList(), true);
    }

    /// <summary>Erstellt den Discovery-Anzeigestatus aus dem aggregierten Page-Ergebnis.</summary>
    private static GitHubRepositoryDiscoveryStatus CreateDiscoveryStatus(
        string modeName,
        int repositoryCount,
        bool isTruncated,
        int? maxRepositories,
        DiscoveryPagesResult pages)
        => new(
            modeName, repositoryCount, isTruncated, maxRepositories, pages.UsesStaleData,
            pages.OldestFetchedUtc, pages.Error, pages.ErrorUtc);

    /// <summary>Prüft die Discovery-Options, die Tokenform und fallback-spezifische
    /// Kombinationen; liefert bei Fehlern einen verständlichen deutschen Statustext.</summary>
    private string? ValidateDiscoveryConfiguration()
    {
        var gitHub = _options.GitHub;

        var affiliations = (gitHub.AutoDiscoverAffiliation ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries);
        if (affiliations.Length == 0
            || affiliations.Any(a => a.Length == 0)
            || affiliations.Any(a => a.ToLowerInvariant() is not ("owner" or "collaborator" or "organization_member")))
        {
            return "Die Konfiguration 'GitHub:AutoDiscoverAffiliation' ist ungültig. "
                + "Erlaubt sind kommagetrennte Werte aus owner, collaborator und organization_member.";
        }

        if (gitHub.AutoDiscoverVisibility.Trim().ToLowerInvariant() is not ("public" or "all" or "private"))
        {
            return "Die Konfiguration 'GitHub:AutoDiscoverVisibility' ist ungültig. "
                + "Erlaubt sind public, all oder private.";
        }

        if (gitHub.AutoDiscoverSort.Trim().ToLowerInvariant() is not ("created" or "updated" or "pushed" or "full_name"))
        {
            return "Die Konfiguration 'GitHub:AutoDiscoverSort' ist ungültig. "
                + "Erlaubt sind created, updated, pushed oder full_name.";
        }

        var direction = gitHub.AutoDiscoverSortDirection;
        if (!string.IsNullOrWhiteSpace(direction) && direction.Trim().ToLowerInvariant() is not ("asc" or "desc"))
        {
            return "Die Konfiguration 'GitHub:AutoDiscoverSortDirection' ist ungültig. "
                + "Erlaubt sind asc, desc oder ein leerer Wert.";
        }

        if (gitHub.AutoDiscoverMaxRepositories < 0)
        {
            return "Die Konfiguration 'GitHub:AutoDiscoverMaxRepositories' darf nicht negativ sein; "
                + "0 bedeutet unbegrenzt.";
        }

        var token = GitHubTokenNormalizer.Normalize(gitHub.Token);
        if (token is not null)
        {
            if (token.StartsWith("ghs_", StringComparison.Ordinal)
                || token.StartsWith("ghr_", StringComparison.Ordinal))
            {
                return "Das konfigurierte GitHub-Token ist kein benutzerbezogenes Token: "
                    + "GitHub-App-Installations- und Refresh-Tokens unterstützen den Endpunkt /user/repos nicht. "
                    + "Die Repository-Erkennung benötigt ein benutzerbezogenes Token (PAT) "
                    + "oder einen konfigurierten öffentlichen Owner.";
            }

            return null;
        }

        // Tokenloser Fallback: öffentlicher Owner erforderlich, nur public-Sichtbarkeit möglich.
        if (!IsValidPublicOwner(gitHub.AutoDiscoverPublicOwner))
        {
            return "Die automatische Repository-Erkennung benötigt ohne Token einen gültigen, "
                + "öffentlich sichtbaren Owner in 'GitHub:AutoDiscoverPublicOwner' "
                + "(oder ein benutzerbezogenes GitHub-Token).";
        }

        if (gitHub.AutoDiscoverVisibility.Trim().ToLowerInvariant() != "public")
        {
            return "Die tokenlose öffentliche Repository-Erkennung kann nur öffentliche Repositories liefern; "
                + "die konfigurierte Sichtbarkeit erfordert ein benutzerbezogenes GitHub-Token.";
        }

        return null;
    }

    /// <summary>GitHub-Login-nahe Formprüfung für <c>AutoDiscoverPublicOwner</c>:
    /// Buchstaben/Ziffern/Bindestrich, kein führender oder finaler Bindestrich, maximal 39 Zeichen.</summary>
    private static bool IsValidPublicOwner(string? owner)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return false;

        var trimmed = owner.Trim();
        if (trimmed.Length != owner.Length || trimmed.Length > 39
            || trimmed.StartsWith('-') || trimmed.EndsWith('-'))
        {
            return false;
        }

        return trimmed.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
    }

    /// <summary>Löst die effektive Sortierrichtung auf: konfiguriert, sonst
    /// <c>asc</c> bei <c>full_name</c> und <c>desc</c> bei allen anderen Feldern.</summary>
    private string ResolveSortDirection()
    {
        var direction = _options.GitHub.AutoDiscoverSortDirection;
        if (!string.IsNullOrWhiteSpace(direction))
            return direction.Trim().ToLowerInvariant();
        return _options.GitHub.AutoDiscoverSort.Trim().ToLowerInvariant() == "full_name" ? "asc" : "desc";
    }

    /// <summary>Erzeugt die Page-URL des Discovery-Endpunkts mit der zentralen Seitengröße
    /// und validierten/normalisierten Parametern.</summary>
    private string BuildDiscoveryRelativeUrl(DiscoveryMode mode, int page)
    {
        var gitHub = _options.GitHub;
        var sort = gitHub.AutoDiscoverSort.Trim().ToLowerInvariant();
        var direction = ResolveSortDirection();
        if (mode == DiscoveryMode.UserToken)
        {
            var affiliation = string.Join(",", gitHub.AutoDiscoverAffiliation
                .Split(',', StringSplitOptions.TrimEntries)
                .Select(a => a.ToLowerInvariant()));
            var visibility = gitHub.AutoDiscoverVisibility.Trim().ToLowerInvariant();
            return $"user/repos?affiliation={Uri.EscapeDataString(affiliation)}&visibility={Uri.EscapeDataString(visibility)}"
                + $"&sort={Uri.EscapeDataString(sort)}&direction={direction}&per_page={DiscoveryPageSize}&page={page}";
        }

        var owner = Uri.EscapeDataString(gitHub.AutoDiscoverPublicOwner!.Trim());
        return $"users/{owner}/repos?type=owner&sort={Uri.EscapeDataString(sort)}&direction={direction}"
            + $"&per_page={DiscoveryPageSize}&page={page}";
    }

    /// <summary>Modusabhängige deutsche Fehlererklärung für Discovery-Endpunkte;
    /// nutzt die bestehende <see cref="DescribeError"/>-Kategorisierung als Basis.</summary>
    private static string DescribeDiscoveryError(Exception ex, DiscoveryMode mode)
    {
        var baseText = DescribeError(ex);
        if (ex is HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests })
        {
            return mode == DiscoveryMode.UserToken
                ? baseText + " Die Repository-Erkennung über /user/repos erfordert ein benutzerbezogenes Token (PAT); "
                    + "GitHub-App-Installations-Tokens werden von diesem Endpunkt nicht unterstützt."
                : baseText + " Die tokenlose öffentliche Repository-Erkennung hat ein niedriges anonymes Rate-Limit "
                    + "und kann nur öffentliche Repositories liefern.";
        }

        return baseText;
    }

    /// <summary>Löst die numerische Repository-Id konfigurierter Repositories über den eigenen
    /// gecachten Endpunkt <c>repos/{owner}/{repo}</c> auf. Ein Fehlschlag verschlechtert die
    /// bisherige Statusanzeige nicht, sondern führt nur zu fehlender Id/keinem Statistik-Link.</summary>
    private async Task<long?> TryResolveRepositoryIdAsync(GitHubRepositoryOptions repo, CancellationToken cancellationToken)
    {
        var metadata = await GetCachedJsonAsync<GitHubRepositoryMetadataResponse>(
            $"repos/{repo.Owner}/{repo.Name}", cancellationToken).ConfigureAwait(false);
        return metadata.Value is { Id: > 0 } row ? row.Id : null;
    }

    private async Task<GitHubRepositoryStatus> GetRepositoryStatusAsync(
        GitHubRepositoryOptions repo, CancellationToken cancellationToken)
    {
        var url = $"https://github.com/{repo.Owner}/{repo.Name}";

        var pulls = await GetCachedJsonAsync<GitHubPullRequestResponse[]>(
            $"repos/{repo.Owner}/{repo.Name}/pulls?state=open&per_page=20", cancellationToken).ConfigureAwait(false);
        var releases = await GetCachedJsonAsync<GitHubReleaseResponse[]>(
            $"repos/{repo.Owner}/{repo.Name}/releases?per_page=5", cancellationToken).ConfigureAwait(false);
        var issues = await GetCachedJsonAsync<GitHubIssueResponse[]>(
            $"repos/{repo.Owner}/{repo.Name}/issues?state=open&per_page=100", cancellationToken).ConfigureAwait(false);

        var fetchedUtc = new[] { pulls.FetchedUtc, releases.FetchedUtc, issues.FetchedUtc }
            .Where(t => t is not null)
            .DefaultIfEmpty()
            .Max();
        var firstErrorUtc = pulls.Error is not null ? pulls.ErrorUtc
            : releases.Error is not null ? releases.ErrorUtc
            : issues.ErrorUtc;
        var openIssueCount = issues.Value is null
            ? (int?)null
            : issues.Value.Count(i => i.PullRequest is null);

        return new GitHubRepositoryStatus(
            repo.DisplayName,
            url,
            pulls.Value?.Select(p => new GitHubPullRequestView(p.Number, p.Title ?? string.Empty, p.HtmlUrl ?? url)).ToList()
                ?? [],
            releases.Value?.Select(r => new GitHubReleaseView(
                string.IsNullOrEmpty(r.Name) ? r.TagName ?? string.Empty : r.Name,
                r.TagName ?? string.Empty,
                r.HtmlUrl ?? url,
                r.PublishedAt)).ToList() ?? [],
            openIssueCount,
            fetchedUtc,
            pulls.Error ?? releases.Error ?? issues.Error,
            firstErrorUtc);
    }

    private async Task<EndpointResult<T>> GetCachedJsonAsync<T>(
        string relativeUrl, CancellationToken cancellationToken, Func<Exception, string>? errorDescriber = null)
    {
        // Der Check-Fetch-Store-Zyklus wird je Endpunkt serialisiert; unabhängige Endpunkte
        // blockieren sich außerhalb der kurzen Dictionary-Zugriffe nicht gegenseitig.
        var fetchLock = _fetchLocks.GetOrAdd(relativeUrl, static _ => new SemaphoreSlim(1, 1));
        await fetchLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _timeProvider.GetUtcNow();
            CacheEntry? previous;
            await _cacheLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                _cache.TryGetValue(relativeUrl, out previous);
                if (previous is not null && now - previous.FetchedUtc < _ttl)
                    return previous.ToResult<T>();
            }
            finally
            {
                _cacheLock.Release();
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, relativeUrl);
                if (previous?.ETag is { Length: > 0 } etag)
                    request.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(etag));

                using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotModified && previous?.Payload is not null)
                {
                    await StoreAsync(relativeUrl, previous.ETag, previous.Payload, null).ConfigureAwait(false);
                    return EndpointResult<T>.Ok(
                        JsonSerializer.Deserialize<T>(previous.Payload), _timeProvider.GetUtcNow());
                }

                response.EnsureSuccessStatusCode();
                var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                await StoreAsync(relativeUrl, response.Headers.ETag?.Tag, payload, null).ConfigureAwait(false);
                return EndpointResult<T>.Ok(JsonSerializer.Deserialize<T>(payload), _timeProvider.GetUtcNow());
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException
                or TaskCanceledException or OperationCanceledException)
            {
                if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested)
                    throw;

                _logger.LogWarning(ex, "GitHub-Abruf '{Url}' fehlgeschlagen.", relativeUrl);
                var errorUtc = _timeProvider.GetUtcNow();
                var friendlyError = errorDescriber is null ? DescribeError(ex) : errorDescriber(ex);
                await StoreAsync(relativeUrl, previous?.ETag, previous?.Payload, friendlyError).ConfigureAwait(false);
                var staleValue = previous?.Payload is { } oldPayload
                    ? TryDeserialize<T>(oldPayload)
                    : default;
                return EndpointResult<T>.Failed(staleValue, previous?.LastSuccessUtc, friendlyError, errorUtc);
            }
        }
        finally
        {
            fetchLock.Release();
        }
    }

    /// <summary>Übersetzt technische Ausnahmen in verständliche deutsche Kategorie-Texte
    /// für die Anzeige; die Rohmeldung bleibt im Log.</summary>
    private static string DescribeError(Exception ex)
        => ex switch
        {
            HttpRequestException { StatusCode: { } statusCode } =>
                statusCode switch
                {
                    HttpStatusCode.Unauthorized =>
                        "HTTP 401 – das konfigurierte GitHub-Token ist ungültig oder abgelaufen.",
                    HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests =>
                        $"HTTP {(int)statusCode} – Zugriff verweigert bzw. Rate-Limit erschöpft.",
                    HttpStatusCode.NotFound =>
                        "HTTP 404 – Repository oder Endpunkt nicht gefunden.",
                    _ =>
                        $"HTTP {(int)statusCode} – GitHub-Abruf fehlgeschlagen.",
                },
            HttpRequestException =>
                "Netzwerkfehler beim GitHub-Abruf (Server nicht erreichbar).",
            TaskCanceledException or OperationCanceledException =>
                "Zeitüberschreitung beim GitHub-Abruf.",
            JsonException =>
                "Die GitHub-Antwort war nicht lesbar.",
            _ =>
                "GitHub-Abruf fehlgeschlagen.",
        };

    private static T? TryDeserialize<T>(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(payload);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private async Task StoreAsync(string key, string? etag, string? payload, string? error)
    {
        await _cacheLock.WaitAsync().ConfigureAwait(false);
        try
        {
            _cache.TryGetValue(key, out var previous);
            var now = _timeProvider.GetUtcNow();
            _cache[key] = new CacheEntry(
                etag ?? string.Empty,
                payload,
                now,
                error is null ? now : previous?.LastSuccessUtc,
                error,
                error is not null ? now : previous?.ErrorUtc);
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    /// <summary>Cache-Eintrag je Endpunkt. <c>FetchedUtc</c> ist der letzte Abrufversuch
    /// (steuert den TTL-Mindestabstand); <c>LastSuccessUtc</c>/<c>ErrorUtc</c> trennen den
    /// letzten erfolgreichen Abruf vom letzten Fehler, damit die Anzeige nicht eine
    /// Fehlversuchszeit als Datenstand ausgibt.</summary>
    private sealed record CacheEntry(
        string ETag,
        string? Payload,
        DateTimeOffset FetchedUtc,
        DateTimeOffset? LastSuccessUtc,
        string? Error,
        DateTimeOffset? ErrorUtc)
    {
        public EndpointResult<T> ToResult<T>()
        {
            var value = Payload is { } payload ? TryDeserialize<T>(payload) : default;
            return Error is null
                ? EndpointResult<T>.Ok(value, LastSuccessUtc ?? FetchedUtc)
                : EndpointResult<T>.Failed(value, LastSuccessUtc, Error, ErrorUtc ?? FetchedUtc);
        }
    }

    private sealed record EndpointResult<T>(T? Value, DateTimeOffset? FetchedUtc, string? Error, DateTimeOffset? ErrorUtc)
    {
        public static EndpointResult<T> Ok(T? value, DateTimeOffset fetchedUtc)
            => new(value, fetchedUtc, null, null);

        public static EndpointResult<T> Failed(T? staleValue, DateTimeOffset? fetchedUtc, string error, DateTimeOffset errorUtc)
            => new(staleValue, fetchedUtc, error, errorUtc);
    }

    /// <summary>Unterscheidet die beiden Discovery-Betriebsmodi für URL-Aufbau und Fehlertexte.</summary>
    private enum DiscoveryMode
    {
        /// <summary>Benutzerbezogenes Token über <c>/user/repos</c>.</summary>
        UserToken,

        /// <summary>Tokenloser öffentlicher Fallback über <c>/users/{owner}/repos</c>.</summary>
        PublicOwner,
    }

    /// <summary>Ein gefilterter, gültiger Discovery-Eintrag zusammen mit seiner API-Zeile
    /// als Sortierquelle.</summary>
    private sealed record DiscoveredRepositoryItem(
        GitHubRepositoryOptions Repository,
        GitHubDiscoveredRepositoryResponse Row);

    /// <summary>Aggregiertes Ergebnis des vollständigen Page-Abrufs inklusive optionalem
    /// Fatalfehler, der die Nutzung einer unvollständigen Auto-Menge verhindert.</summary>
    private sealed record DiscoveryPagesResult(
        IReadOnlyList<GitHubDiscoveredRepositoryResponse> Entries,
        bool UsesStaleData,
        string? Error,
        DateTimeOffset? ErrorUtc,
        DateTimeOffset? OldestFetchedUtc,
        string? FatalError,
        DateTimeOffset? FatalErrorUtc);

    /// <summary>Internes Ergebnis der Discovery: die zusätzlich erkannten Repositories
    /// (bereits gefiltert, dedupliziert, sortiert und gekappt) und der aggregierte Status.</summary>
    private sealed record GitHubDiscoveryResult(
        IReadOnlyList<GitHubRepositoryOptions> Repositories,
        GitHubRepositoryDiscoveryStatus Status,
        IReadOnlyDictionary<string, long>? RepositoryIds = null);

    /// <summary>Typisierte Antwortzeile von <c>/user/repos</c> bzw. <c>/users/{owner}/repos</c>.</summary>
    private sealed class GitHubDiscoveredRepositoryResponse
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("full_name")]
        public string? FullName { get; set; }

        [JsonPropertyName("fork")]
        public bool Fork { get; set; }

        [JsonPropertyName("archived")]
        public bool Archived { get; set; }

        [JsonPropertyName("private")]
        public bool Private { get; set; }

        [JsonPropertyName("created_at")]
        public DateTimeOffset? CreatedAt { get; set; }

        [JsonPropertyName("updated_at")]
        public DateTimeOffset? UpdatedAt { get; set; }

        [JsonPropertyName("pushed_at")]
        public DateTimeOffset? PushedAt { get; set; }
    }

    /// <summary>Typisierte Metadatenzeile von <c>repos/{owner}/{repo}</c> für die numerische Id-Auflösung.</summary>
    private sealed class GitHubRepositoryMetadataResponse
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }
    }

    private sealed class GitHubPullRequestResponse
    {
        [JsonPropertyName("number")]
        public int Number { get; set; }

        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }
    }

    private sealed class GitHubReleaseResponse
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("published_at")]
        public DateTimeOffset? PublishedAt { get; set; }
    }

    private sealed class GitHubIssueResponse
    {
        [JsonPropertyName("number")]
        public int Number { get; set; }

        [JsonPropertyName("pull_request")]
        public JsonElement? PullRequest { get; set; }
    }
}
