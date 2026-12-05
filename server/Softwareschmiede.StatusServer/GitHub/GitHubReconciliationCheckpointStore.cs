using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Persistiert und liefert den Fortschritt der repository-bezogenen
/// GitHub-Aktivitäts-Reconciliation. Der Fortschritt wird bewusst erst nach einem
/// vollständig erfolgreichen Repository-Scan vorgesetzt; ein Fehler wiederholt daher
/// denselben Zeitbereich und verliert keine Aktivität.</summary>
public sealed class GitHubReconciliationCheckpointStore
{
    private readonly StatusServerDbContext _db;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Fortschrittsspeicher.</summary>
    /// <param name="db">Der StatusServer-Datenbankkontext.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public GitHubReconciliationCheckpointStore(StatusServerDbContext db, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _db = db;
        _timeProvider = timeProvider;
    }

    /// <summary>Listet alle aktuell zugeordneten Repositories einer Anbindung samt
    /// serverseitigem Zuordnungszeitpunkt und optionalem Reconciliation-Fortschritt.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die scanbaren Ziele dieser Anbindung.</returns>
    public async Task<IReadOnlyList<GitHubReconciliationTarget>> ListTargetsAsync(
        Guid connectionId,
        CancellationToken cancellationToken = default)
    {
        var installations = await _db.GitHubAppInstallations
            .AsNoTracking()
            .Include(i => i.Repositories)
            .Where(i => i.ConnectionId == connectionId)
            .OrderBy(i => i.InstallationId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var checkpoints = await _db.GitHubReconciliationCheckpoints
            .AsNoTracking()
            .Where(c => c.ConnectionId == connectionId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var checkpointLookup = checkpoints.ToDictionary(
            c => (c.InstallationId, c.RepositoryId));

        return installations
            .SelectMany(i => i.Repositories
                .OrderBy(r => r.RepositoryId)
                .Select(r => new GitHubReconciliationTarget(
                    connectionId,
                    i.InstallationId,
                    r.RepositoryId,
                    r.FullName,
                    r.CreatedUtc,
                    checkpointLookup.TryGetValue((i.InstallationId, r.RepositoryId), out var checkpoint)
                        ? checkpoint.LastScanUtc
                        : null)))
            .ToList();
    }

    /// <summary>Setzt den Fortschritt eines vollständig erfolgreichen Repository-Scans.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische GitHub-Installations-Id.</param>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="scanStartedUtc">Der Startzeitpunkt des erfolgreich abgeschlossenen Scans.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    public async Task MarkScanCompletedAsync(
        Guid connectionId,
        long installationId,
        long repositoryId,
        DateTimeOffset scanStartedUtc,
        CancellationToken cancellationToken = default)
    {
        if (installationId <= 0)
            throw new ArgumentOutOfRangeException(nameof(installationId));
        if (repositoryId <= 0)
            throw new ArgumentOutOfRangeException(nameof(repositoryId));

        var entity = await _db.GitHubReconciliationCheckpoints
            .FirstOrDefaultAsync(
                c => c.ConnectionId == connectionId
                    && c.InstallationId == installationId
                    && c.RepositoryId == repositoryId,
                cancellationToken)
            .ConfigureAwait(false);
        var now = _timeProvider.GetUtcNow();
        if (entity is null)
        {
            _db.GitHubReconciliationCheckpoints.Add(new GitHubReconciliationCheckpoint
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                InstallationId = installationId,
                RepositoryId = repositoryId,
                LastScanUtc = scanStartedUtc,
                CreatedUtc = now,
                UpdatedUtc = now,
            });
        }
        else
        {
            entity.LastScanUtc = scanStartedUtc;
            entity.UpdatedUtc = now;
        }

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Ein aktuell zugeordnetes Repository als Ziel der Aktivitäts-Reconciliation.</summary>
/// <param name="ConnectionId">Die serverseitige Anbindungs-Id.</param>
/// <param name="InstallationId">Die numerische GitHub-Installations-Id.</param>
/// <param name="RepositoryId">Die numerische GitHub-Repository-Id.</param>
/// <param name="FullName">Der vollständige Repository-Name.</param>
/// <param name="RepositoryLinkedUtc">Der serverseitige Erkennungszeitpunkt dieser Zuordnung.</param>
/// <param name="LastScanUtc">Der letzte vollständig erfolgreiche Scanzeitpunkt, sofern vorhanden.</param>
public sealed record GitHubReconciliationTarget(
    Guid ConnectionId,
    long InstallationId,
    long RepositoryId,
    string FullName,
    DateTimeOffset RepositoryLinkedUtc,
    DateTimeOffset? LastScanUtc);
