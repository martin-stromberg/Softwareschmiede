using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Exceptions;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Fachliche Repository-Eindeutigkeit über die kanonisierte Repository-Adresse:
/// Ablehnung doppelter Zuordnungen bei Anlage/Zuweisung/Import, Konfliktmarkierung und
/// -auflösung für historische Mehrfachzuordnungen in Altbeständen sowie der idempotente
/// Backfill der kanonischen Schlüssel beim Anwendungsstart nach der Schema-Migration.</summary>
public sealed class RepositoryUniquenessService(
    SoftwareschmiedeDbContext db,
    RepositoryCanonicalizer canonicalizer,
    ILogger<RepositoryUniquenessService> logger)
{
    /// <summary>Ermittelt den kanonischen Schlüssel einer Repository-Adresse.</summary>
    public string Canonicalize(string pluginType, string repositoryUrl)
        => canonicalizer.Canonicalize(pluginType, repositoryUrl);

    /// <summary>Prüft vor dem Hinzufügen eines Repositories, ob dessen kanonische Adresse bereits
    /// einem (auch archivierten) Projekt zugeordnet ist, und lehnt doppelte Zuordnungen mit einer
    /// verständlichen Meldung ab. Die Prüfung erfasst auch konfliktmarkierte Altbestandszeilen —
    /// neue Duplikate sind damit in keinem Fall möglich.</summary>
    /// <returns>Den berechneten kanonischen Schlüssel für die neue Zeile.</returns>
    public async Task<string> EnsureAssignableAsync(
        string pluginType, string repositoryUrl, string repositoryName, CancellationToken ct = default)
    {
        var canonical = canonicalizer.Canonicalize(pluginType, repositoryUrl);

        var existing = await (
            from repo in db.GitRepositories.AsNoTracking()
            join project in db.Projects.AsNoTracking() on repo.ProjectId equals project.Id
            where repo.CanonicalAddress == canonical
            select new { project.Name, repo.UniquenessConflict })
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            logger.LogInformation("Repository-Zuordnung abgelehnt: kanonische Adresse bereits Projekt {ProjektName} zugeordnet.", existing.Name);
            throw new RepositoryAlreadyAssignedException(repositoryName, existing.Name, existing.UniquenessConflict);
        }

        return canonical;
    }

    /// <summary>Liefert alle Repositories mit unaufgelöster Mehrfachzuordnung samt Projektbezug
    /// (Konfliktsichtbarkeit).</summary>
    public async Task<IReadOnlyList<(GitRepository Repository, string ProjectName)>> GetConflictsAsync(CancellationToken ct = default)
    {
        var rows = await (
            from repo in db.GitRepositories.AsNoTracking()
            join project in db.Projects.AsNoTracking() on repo.ProjectId equals project.Id
            where repo.UniquenessConflict
            select new { repo, project.Name })
            .ToListAsync(ct);
        return rows.Select(x => (x.repo, x.Name)).ToList();
    }

    /// <summary>Liefert die Konfliktmarkierungen der Repositories eines Projekts.</summary>
    public async Task<IReadOnlyList<GitRepository>> GetConflictsByProjectAsync(Guid projectId, CancellationToken ct = default)
        => await db.GitRepositories.AsNoTracking()
            .Where(x => x.ProjectId == projectId && x.UniquenessConflict)
            .ToListAsync(ct);

    /// <summary>Liefert, ob ein Repository wegen eines unaufgelösten Konflikts nicht eindeutig
    /// zugeordnet ist.</summary>
    public async Task<bool> IsConflictedAsync(Guid repositoryId, CancellationToken ct = default)
        => await db.GitRepositories.AsNoTracking()
            .Where(x => x.Id == repositoryId)
            .Select(x => x.UniquenessConflict)
            .FirstOrDefaultAsync(ct);

    /// <summary>Idempotenter Backfill nach der Schema-Migration: füllt fehlende kanonische
    /// Schlüssel, markiert Gruppen mit mehreren Zeilen desselben Schlüssels als Konflikt und räumt
    /// Konfliktmarkierungen wieder ab, sobald eine Gruppe auf höchstens eine Zeile aufgelöst ist.
    /// Niemals zerstörerisch: Zeilen werden weder gelöscht noch umgehängt.</summary>
    public async Task<int> EnsureCanonicalAddressesAsync(CancellationToken ct = default)
    {
        var repositories = await db.GitRepositories.ToListAsync(ct);
        var changed = 0;

        foreach (var repository in repositories.Where(x => x.CanonicalAddress is null && !string.IsNullOrWhiteSpace(x.RepositoryUrl)))
        {
            try
            {
                repository.CanonicalAddress = canonicalizer.Canonicalize(repository.PluginType, repository.RepositoryUrl);
                changed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Ein nicht kanonisierbarer Altbestand darf den Start nicht blockieren:
                // Die Zeile bleibt ohne Schlüssel (weiterhin nicht eindeutig zugeordnet) und der
                // Backfill wird beim nächsten Start erneut versucht.
                logger.LogWarning(ex, "Die Repository-Adresse von Repository {RepositoryId} konnte nicht kanonisiert werden.", repository.Id);
            }
        }

        changed += await ReevaluateConflictFlagsAsync(repositories, ct);

        if (changed > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Repository-Kanonisierungs-Backfill abgeschlossen ({Anzahl} Änderungen).", changed);
        }

        return changed;
    }

    /// <summary>Evaluiert die Konfliktmarkierungen aller kanonischen Gruppen neu — nach dem
    /// Backfill, nach dem Entfernen einer Zuordnung oder nach sonstigen Bestandsänderungen.</summary>
    /// <param name="tracked">Bereits geladene Zeilen; <see langword="null"/> lädt frisch.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Die Anzahl geänderter Zeilen (noch nicht gespeichert).</returns>
    public async Task<int> ReevaluateConflictFlagsAsync(List<GitRepository>? tracked = null, CancellationToken ct = default)
    {
        var repositories = tracked ?? await db.GitRepositories.ToListAsync(ct);
        var changed = 0;
        foreach (var group in repositories
                     .Where(x => x.CanonicalAddress is not null)
                     .GroupBy(x => x.CanonicalAddress!, StringComparer.Ordinal))
        {
            var conflicted = group.Count() > 1;
            foreach (var repository in group)
            {
                if (repository.UniquenessConflict != conflicted)
                {
                    repository.UniquenessConflict = conflicted;
                    changed++;
                    if (conflicted)
                    {
                        logger.LogWarning("Mehrfachzuordnung erkannt: Die kanonische Repository-Adresse {KanonischerSchluessel} ist mehreren Projekten zugeordnet und bis zur Auflösung nicht eindeutig zugeordnet.",
                            group.Key);
                    }
                }
            }
        }

        return changed;
    }
}
