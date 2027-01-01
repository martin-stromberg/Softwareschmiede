using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Persistenz und Abfrage der Installation↔Repository-Zuordnung verwalteter
/// GitHub Apps. Alle Mutationspfade (reaktive Webhook-Auswertung wie periodischer
/// API-Abgleich) laufen über diesen Speicher, damit die Zuordnung konsistent entsteht
/// und für nachgelagerte Verarbeitungsschritte abrufbar bleibt. Überlappende
/// Repositories mehrerer Installationen bleiben getrennte Datensätze — die Zuordnung
/// hängt ausschließlich an der Installations-Zeile.</summary>
public sealed class GitHubAppInstallationStore
{
    private readonly StatusServerDbContext _db;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Zuordnungs-Speicher.</summary>
    /// <param name="db">Der StatusServer-Datenbankkontext.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public GitHubAppInstallationStore(StatusServerDbContext db, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _db = db;
        _timeProvider = timeProvider;
    }

    /// <summary>Legt eine Installation an oder aktualisiert ihre Kontodaten.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische GitHub-Installations-Id.</param>
    /// <param name="accountLogin">Der Login des Installationskontos.</param>
    /// <param name="accountType">Der Kontotyp, sofern bekannt.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die serverseitige Zeilen-Id der Installation.</returns>
    public async Task<Guid> UpsertInstallationAsync(
        Guid connectionId,
        long installationId,
        string? accountLogin,
        string? accountType,
        CancellationToken cancellationToken = default)
    {
        if (installationId <= 0)
            throw new ArgumentException("Die Installations-Id muss eine positive Zahl sein.", nameof(installationId));

        var entity = await _db.GitHubAppInstallations
            .Include(i => i.Repositories)
            .FirstOrDefaultAsync(
                i => i.ConnectionId == connectionId && i.InstallationId == installationId,
                cancellationToken)
            .ConfigureAwait(false);

        var now = _timeProvider.GetUtcNow();
        if (entity is null)
        {
            entity = new GitHubAppInstallation
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                InstallationId = installationId,
                AccountLogin = (accountLogin ?? string.Empty).Trim(),
                AccountType = (accountType ?? string.Empty).Trim(),
                CreatedUtc = now,
                UpdatedUtc = now,
            };
            _db.GitHubAppInstallations.Add(entity);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(accountLogin))
                entity.AccountLogin = accountLogin.Trim();
            if (!string.IsNullOrWhiteSpace(accountType))
                entity.AccountType = accountType.Trim();
            entity.UpdatedUtc = now;
        }

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return entity.Id;
    }

    /// <summary>Entfernt eine Installation samt ihrer Repository-Zuordnung.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische GitHub-Installations-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die Installation vorlag.</returns>
    public async Task<bool> RemoveInstallationAsync(
        Guid connectionId,
        long installationId,
        CancellationToken cancellationToken = default)
    {
        var entity = await _db.GitHubAppInstallations
            .FirstOrDefaultAsync(
                i => i.ConnectionId == connectionId && i.InstallationId == installationId,
                cancellationToken)
            .ConfigureAwait(false);
        if (entity is null)
            return false;

        _db.GitHubAppInstallations.Remove(entity);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Fügt einer Installation Repositories hinzu. Bereits zugeordnete
    /// Repositories werden aktualisiert (Namensänderung) statt verdoppelt.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische GitHub-Installations-Id.</param>
    /// <param name="repositories">Die hinzuzufügenden Repositories.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Anzahl tatsächlich neu hinzugefügter Zuordnungen.</returns>
    public async Task<int> AddRepositoriesAsync(
        Guid connectionId,
        long installationId,
        IReadOnlyCollection<GitHubInstallationRepositoryInfo> repositories,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repositories);
        if (repositories.Count == 0)
            return 0;

        var installation = await _db.GitHubAppInstallations
            .Include(i => i.Repositories)
            .FirstOrDefaultAsync(
                i => i.ConnectionId == connectionId && i.InstallationId == installationId,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException(
                $"Die Installation {installationId} ist der Anbindung {connectionId} nicht bekannt.");

        var now = _timeProvider.GetUtcNow();
        var added = 0;
        foreach (var repository in repositories
                     .Where(r => r.RepositoryId > 0 && !string.IsNullOrWhiteSpace(r.FullName))
                     .GroupBy(r => r.RepositoryId)
                     .Select(g => g.First()))
        {

            var existing = installation.Repositories
                .FirstOrDefault(r => r.RepositoryId == repository.RepositoryId);
            if (existing is not null)
            {
                existing.FullName = repository.FullName.Trim();
                continue;
            }

            // Bewusst über das DbSet statt über die Navigationsauflistung hinzufügen:
            // Bei explizit gesetztem Guid-Schlüssel würde EF Core eine über die
            // Auflistung angehängte Entität als vorhanden (UPDATE) statt als neu
            // (INSERT) behandeln.
            _db.GitHubAppInstallationRepositories.Add(new GitHubAppInstallationRepository
            {
                Id = Guid.NewGuid(),
                InstallationRowId = installation.Id,
                RepositoryId = repository.RepositoryId,
                FullName = repository.FullName.Trim(),
                CreatedUtc = now,
            });
            added++;
        }

        installation.UpdatedUtc = now;
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return added;
    }

    /// <summary>Entfernt Repositories aus der Zuordnung einer Installation.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische GitHub-Installations-Id.</param>
    /// <param name="repositoryIds">Die numerischen GitHub-Repository-Ids.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Anzahl entfernter Zuordnungen.</returns>
    public async Task<int> RemoveRepositoriesAsync(
        Guid connectionId,
        long installationId,
        IReadOnlyCollection<long> repositoryIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repositoryIds);
        if (repositoryIds.Count == 0)
            return 0;

        var installation = await _db.GitHubAppInstallations
            .Include(i => i.Repositories)
            .FirstOrDefaultAsync(
                i => i.ConnectionId == connectionId && i.InstallationId == installationId,
                cancellationToken)
            .ConfigureAwait(false);
        if (installation is null)
            return 0;

        var ids = repositoryIds.ToHashSet();
        var toRemove = installation.Repositories.Where(r => ids.Contains(r.RepositoryId)).ToList();
        foreach (var repository in toRemove)
            _db.GitHubAppInstallationRepositories.Remove(repository);

        installation.UpdatedUtc = _timeProvider.GetUtcNow();
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return toRemove.Count;
    }

    /// <summary>Gleicht den gespeicherten Bestand einer Anbindung vollständig mit dem
    /// von der GitHub-App-API gemeldeten Bestand ab: fehlende Installationen und
    /// Repositories werden ergänzt, entfallene entfernt, bestehende bestätigt.
    /// Installationen, die GitHub nicht mehr meldet, werden samt Zuordnung entfernt.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="snapshot">Der vollständige API-Bestand dieser Anbindung.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Statistik des Abgleichs.</returns>
    public async Task<GitHubInstallationReconcileResult> ReconcileAsync(
        Guid connectionId,
        IReadOnlyCollection<GitHubApiInstallationSnapshot> snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var known = await _db.GitHubAppInstallations
            .Include(i => i.Repositories)
            .Where(i => i.ConnectionId == connectionId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var now = _timeProvider.GetUtcNow();
        var snapshotIds = snapshot.Select(s => s.InstallationId).ToHashSet();
        var installationsAdded = 0;
        var installationsRemoved = 0;
        var repositoriesAdded = 0;
        var repositoriesRemoved = 0;

        foreach (var stale in known.Where(k => !snapshotIds.Contains(k.InstallationId)).ToList())
        {
            _db.GitHubAppInstallations.Remove(stale);
            repositoriesRemoved += stale.Repositories.Count;
            installationsRemoved++;
        }

        foreach (var apiInstallation in snapshot)
        {
            var entity = known.FirstOrDefault(k => k.InstallationId == apiInstallation.InstallationId);
            if (entity is null)
            {
                entity = new GitHubAppInstallation
                {
                    Id = Guid.NewGuid(),
                    ConnectionId = connectionId,
                    InstallationId = apiInstallation.InstallationId,
                    AccountLogin = apiInstallation.AccountLogin.Trim(),
                    AccountType = apiInstallation.AccountType.Trim(),
                    CreatedUtc = now,
                    UpdatedUtc = now,
                };
                _db.GitHubAppInstallations.Add(entity);
                installationsAdded++;
            }
            else
            {
                entity.AccountLogin = apiInstallation.AccountLogin.Trim();
                entity.AccountType = apiInstallation.AccountType.Trim();
                entity.UpdatedUtc = now;
            }

            var apiRepositories = apiInstallation.Repositories
                .Where(r => r.RepositoryId > 0 && !string.IsNullOrWhiteSpace(r.FullName))
                .GroupBy(r => r.RepositoryId)
                .Select(g => g.First())
                .ToList();
            var apiRepositoryIds = apiRepositories.Select(r => r.RepositoryId).ToHashSet();

            foreach (var staleRepository in entity.Repositories
                         .Where(r => !apiRepositoryIds.Contains(r.RepositoryId))
                         .ToList())
            {
                _db.GitHubAppInstallationRepositories.Remove(staleRepository);
                entity.Repositories.Remove(staleRepository);
                repositoriesRemoved++;
            }

            foreach (var apiRepository in apiRepositories)
            {
                var existing = entity.Repositories
                    .FirstOrDefault(r => r.RepositoryId == apiRepository.RepositoryId);
                if (existing is not null)
                {
                    existing.FullName = apiRepository.FullName.Trim();
                    continue;
                }

                _db.GitHubAppInstallationRepositories.Add(new GitHubAppInstallationRepository
                {
                    Id = Guid.NewGuid(),
                    InstallationRowId = entity.Id,
                    RepositoryId = apiRepository.RepositoryId,
                    FullName = apiRepository.FullName.Trim(),
                    CreatedUtc = now,
                });
                repositoriesAdded++;
            }
        }

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new GitHubInstallationReconcileResult(
            installationsAdded,
            installationsRemoved,
            repositoriesAdded,
            repositoriesRemoved);
    }

    /// <summary>Listet die Installationen einer Anbindung inklusive Repository-Zuordnung.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Installationen, sortiert nach GitHub-Installations-Id.</returns>
    public async Task<IReadOnlyList<GitHubInstallationMapping>> GetInstallationsAsync(
        Guid connectionId,
        CancellationToken cancellationToken = default)
    {
        var entities = await _db.GitHubAppInstallations
            .AsNoTracking()
            .Include(i => i.Repositories)
            .Where(i => i.ConnectionId == connectionId)
            .OrderBy(i => i.InstallationId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return entities.Select(ToMapping).ToList();
    }

    /// <summary>Listet die Installationen aller Anbindungen inklusive Repository-Zuordnung.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Alle Installationen, sortiert nach Anbindung und Installations-Id.</returns>
    public async Task<IReadOnlyList<GitHubInstallationMapping>> GetAllInstallationsAsync(
        CancellationToken cancellationToken = default)
    {
        var entities = await _db.GitHubAppInstallations
            .AsNoTracking()
            .Include(i => i.Repositories)
            .OrderBy(i => i.ConnectionId)
            .ThenBy(i => i.InstallationId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return entities.Select(ToMapping).ToList();
    }

    /// <summary>Findet alle Installation↔Repository-Zuordnungen zu einer numerischen
    /// GitHub-Repository-Id — installations- und anbindungsübergreifend getrennt.
    /// Dieser Abruf ist der Einstiegspunkt für die spätere Ereignis-Zuordnung (Schritt 5).</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Alle betroffenen Zuordnungen (pro Installation ein Eintrag).</returns>
    public async Task<IReadOnlyList<GitHubRepositoryMappingHit>> FindMappingsByRepositoryIdAsync(
        long repositoryId,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.GitHubAppInstallationRepositories
            .AsNoTracking()
            .Where(r => r.RepositoryId == repositoryId)
            .Join(
                _db.GitHubAppInstallations.AsNoTracking(),
                r => r.InstallationRowId,
                i => i.Id,
                (r, i) => new GitHubRepositoryMappingHit(
                    i.ConnectionId,
                    i.InstallationId,
                    i.AccountLogin,
                    r.RepositoryId,
                    r.FullName))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows;
    }

    /// <summary>Findet alle Zuordnungen zu einem vollständigen Repository-Namen
    /// (<c>besitzer/name</c>, Groß-/Kleinschreibung wird nicht beachtet).</summary>
    /// <param name="fullName">Der vollständige Repository-Name.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Alle betroffenen Zuordnungen (pro Installation ein Eintrag).</returns>
    public async Task<IReadOnlyList<GitHubRepositoryMappingHit>> FindMappingsByFullNameAsync(
        string fullName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        var normalized = fullName.Trim().ToLowerInvariant();
        var rows = await _db.GitHubAppInstallationRepositories
            .AsNoTracking()
            .Where(r => r.FullName.ToLower() == normalized)
            .Join(
                _db.GitHubAppInstallations.AsNoTracking(),
                r => r.InstallationRowId,
                i => i.Id,
                (r, i) => new GitHubRepositoryMappingHit(
                    i.ConnectionId,
                    i.InstallationId,
                    i.AccountLogin,
                    r.RepositoryId,
                    r.FullName))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows;
    }

    private static GitHubInstallationMapping ToMapping(GitHubAppInstallation entity)
        => new(
            entity.ConnectionId,
            entity.InstallationId,
            entity.AccountLogin,
            entity.AccountType,
            entity.CreatedUtc,
            entity.UpdatedUtc,
            entity.Repositories
                .OrderBy(r => r.RepositoryId)
                .Select(r => new GitHubInstallationRepositoryInfo(r.RepositoryId, r.FullName))
                .ToList());
}

/// <summary>Ein Repository im Kontext einer Installations-Zuordnung.</summary>
/// <param name="RepositoryId">Die numerische GitHub-Repository-Id.</param>
/// <param name="FullName">Der vollständige Repository-Name im Format <c>besitzer/name</c>.</param>
public sealed record GitHubInstallationRepositoryInfo(long RepositoryId, string FullName);

/// <summary>Vollständiger API-Bestand einer einzelnen Installation.</summary>
/// <param name="InstallationId">Die numerische GitHub-Installations-Id.</param>
/// <param name="AccountLogin">Der Login des Installationskontos.</param>
/// <param name="AccountType">Der Kontotyp.</param>
/// <param name="Repositories">Die der Installation zugeordneten Repositories.</param>
public sealed record GitHubApiInstallationSnapshot(
    long InstallationId,
    string AccountLogin,
    string AccountType,
    IReadOnlyList<GitHubInstallationRepositoryInfo> Repositories);

/// <summary>Nicht geheime Sicht auf eine gespeicherte Installation samt Zuordnung.</summary>
/// <param name="ConnectionId">Die serverseitige Anbindungs-Id.</param>
/// <param name="InstallationId">Die numerische GitHub-Installations-Id.</param>
/// <param name="AccountLogin">Der Login des Installationskontos.</param>
/// <param name="AccountType">Der Kontotyp.</param>
/// <param name="CreatedUtc">Der erste serverseitige Erkennungszeitpunkt.</param>
/// <param name="UpdatedUtc">Der letzte Aktualisierungszeitpunkt.</param>
/// <param name="Repositories">Die zugeordneten Repositories.</param>
public sealed record GitHubInstallationMapping(
    Guid ConnectionId,
    long InstallationId,
    string AccountLogin,
    string AccountType,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    IReadOnlyList<GitHubInstallationRepositoryInfo> Repositories);

/// <summary>Eine einzelne Zuordnung eines Repositories zu einer Installation.</summary>
/// <param name="ConnectionId">Die serverseitige Anbindungs-Id.</param>
/// <param name="InstallationId">Die numerische GitHub-Installations-Id.</param>
/// <param name="AccountLogin">Der Login des Installationskontos.</param>
/// <param name="RepositoryId">Die numerische GitHub-Repository-Id.</param>
/// <param name="FullName">Der vollständige Repository-Name.</param>
public sealed record GitHubRepositoryMappingHit(
    Guid ConnectionId,
    long InstallationId,
    string AccountLogin,
    long RepositoryId,
    string FullName);

/// <summary>Statistik eines vollständigen Bestandsabgleichs.</summary>
/// <param name="InstallationsAdded">Neu erkannte Installationen.</param>
/// <param name="InstallationsRemoved">Entfallene Installationen.</param>
/// <param name="RepositoriesAdded">Neu zugeordnete Repositories.</param>
/// <param name="RepositoriesRemoved">Entfallene Repository-Zuordnungen.</param>
public sealed record GitHubInstallationReconcileResult(
    int InstallationsAdded,
    int InstallationsRemoved,
    int RepositoriesAdded,
    int RepositoriesRemoved);
