using System.Collections.Concurrent;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Thread-sicherer prozessinterner Cache von Installationstokens je
/// <c>(ConnectionId, InstallationId)</c>. Der Cache ist nur ein Optimierungsdetail,
/// besitzt keine Persistenz und vermeidet unnötige Token-Neuerzeugung bis
/// <c>expires_at − 5min</c>.</summary>
public sealed class GitHubInstallationTokenCache
{
    private readonly ConcurrentDictionary<(Guid, long), Entry> _entries = new();
    private readonly TimeProvider _timeProvider;

    private sealed record Entry(string Token, DateTimeOffset ExpiresAtUtc);

    /// <summary>Erstellt den Tokencache.</summary>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public GitHubInstallationTokenCache(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>Restlaufzeit, ab der ein Token als bald ablaufend erneuert wird.</summary>
    public static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);

    /// <summary>Versucht, ein noch ausreichend lange gültiges Token zu lesen.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische Installations-Id.</param>
    /// <param name="token">Das gefundene Token.</param>
    /// <param name="expiresAtUtc">Der Ablaufzeitpunkt des gefundenen Tokens.</param>
    /// <returns><c>true</c>, wenn ein verwendbares Token vorliegt.</returns>
    public bool TryGet(Guid connectionId, long installationId, out string? token, out DateTimeOffset expiresAtUtc)
    {
        if (_entries.TryGetValue((connectionId, installationId), out var entry)
            && entry.ExpiresAtUtc - RefreshMargin > _timeProvider.GetUtcNow())
        {
            token = entry.Token;
            expiresAtUtc = entry.ExpiresAtUtc;
            return true;
        }

        token = null;
        expiresAtUtc = default;
        return false;
    }

    /// <summary>Hinterlegt ein neu bezogenes Installationstoken.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische Installations-Id.</param>
    /// <param name="token">Das Token (nur Prozessspeicher, niemals persistiert).</param>
    /// <param name="expiresAtUtc">Der Ablaufzeitpunkt.</param>
    public void Store(Guid connectionId, long installationId, string token, DateTimeOffset expiresAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        _entries[(connectionId, installationId)] = new Entry(token, expiresAtUtc);
    }

    /// <summary>Verwirft einen Cache-Eintrag, z. B. nach einem als abgelaufen klassifizierten 401.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische Installations-Id.</param>
    public void Invalidate(Guid connectionId, long installationId)
    {
        _entries.TryRemove((connectionId, installationId), out _);
    }
}
