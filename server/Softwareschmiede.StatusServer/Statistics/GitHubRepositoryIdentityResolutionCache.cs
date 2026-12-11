using System.Collections.Concurrent;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Prozessinterner Auflösungscache für <c>owner/repo</c> → numerische Id.
/// Positive und negative Ergebnisse werden jeweils 15 Minuten gehalten. Positive
/// Ergebnisse werden bewusst nicht prozesslebenslang gehalten, weil ein frei gewordener
/// Name später von einem anderen Repository mit neuer numerischer Id übernommen werden
/// kann; negative Ergebnisse verhindern dennoch API-Druck bei jedem Seitenaufruf.</summary>
public sealed class GitHubRepositoryIdentityResolutionCache
{
    /// <summary>Cache-Dauer positiver und negativer Ergebnisse.</summary>
    public static readonly TimeSpan EntryLifetime = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;

    private sealed record Entry(long? RepositoryId, DateTimeOffset ExpiresAtUtc);

    /// <summary>Erstellt den Auflösungscache.</summary>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public GitHubRepositoryIdentityResolutionCache(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>Versucht, ein noch gültiges Ergebnis zu lesen.</summary>
    /// <param name="normalizedFullName">Die kleingeschriebene Normalform <c>owner/repo</c>.</param>
    /// <param name="repositoryId">Die numerische Id oder <c>null</c> bei negativem Ergebnis.</param>
    /// <returns><c>true</c>, wenn ein gültiger Cache-Eintrag vorliegt.</returns>
    public bool TryGet(string normalizedFullName, out long? repositoryId)
    {
        if (_entries.TryGetValue(normalizedFullName, out var entry)
            && entry.ExpiresAtUtc > _timeProvider.GetUtcNow())
        {
            repositoryId = entry.RepositoryId;
            return true;
        }

        repositoryId = null;
        return false;
    }

    /// <summary>Hinterlegt ein positives oder negatives Ergebnis.</summary>
    /// <param name="normalizedFullName">Die kleingeschriebene Normalform.</param>
    /// <param name="repositoryId">Die numerische Id oder <c>null</c> für ein negatives Ergebnis.</param>
    public void Store(string normalizedFullName, long? repositoryId)
    {
        _entries[normalizedFullName] = new Entry(repositoryId, _timeProvider.GetUtcNow().Add(EntryLifetime));
    }
}
