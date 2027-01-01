using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Zentrale EF-Zugriffsschicht der Repository-Issue-Statistik.
/// Kapselt Katalog-Upserts, Issue-/Event-Persistenz, Snapshot-Transaktionen und
/// atomare Status-/Lease-Updates der authoritative SQLite-Sync-Queue nach dem
/// <c>ScmWorkOrderStore</c>-Muster.</summary>
public sealed class RepositoryStatisticsStore
{
    private readonly StatusServerDbContext _db;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Statistikspeicher.</summary>
    /// <param name="db">Der StatusServer-Datenbankkontext.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public RepositoryStatisticsStore(StatusServerDbContext db, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _db = db;
        _timeProvider = timeProvider;
    }

    /// <summary>Sucht einen Katalogeintrag anhand der numerischen Repository-Id.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Der Katalogeintrag oder <c>null</c>.</returns>
    public Task<GitHubRepositoryCatalogEntry?> FindCatalogEntryAsync(long repositoryId, CancellationToken cancellationToken = default)
    {
        return _db.GitHubRepositoryCatalogEntries
            .FirstOrDefaultAsync(c => c.RepositoryId == repositoryId, cancellationToken);
    }

    /// <summary>Listet alle deduplizierten Katalogeinträge deterministisch sortiert.</summary>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die Katalogeinträge sortiert nach <c>FullNameNormalized</c>, dann Id.</returns>
    public async Task<IReadOnlyList<GitHubRepositoryCatalogEntry>> ListCatalogEntriesAsync(CancellationToken cancellationToken = default)
    {
        return await _db.GitHubRepositoryCatalogEntries
            .OrderBy(c => c.FullNameNormalized)
            .ThenBy(c => c.RepositoryId)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Upsertet einen Katalogeintrag atomar je numerischer Repository-Id.
    /// Erste Sichtung erzeugt den Eintrag; weitere Quellen setzen <c>Sources |= source</c>
    /// und aktualisieren <c>LastSeenUtc</c>. Kanonische Metadaten werden nur übernommen,
    /// wenn <paramref name="updateCanonicalMetadata"/> gesetzt ist (vertrauenswürdige
    /// API-/installationsbasierte Quellen). Bei Umbenennung entscheidet ausschließlich
    /// die numerische Id.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="owner">Der bekannte Besitzer.</param>
    /// <param name="name">Der bekannte Repository-Name.</param>
    /// <param name="htmlUrl">Die HTML-URL, sofern bekannt.</param>
    /// <param name="repositoryCreatedUtc">Der Erstellungszeitpunkt des Repositories, sofern bekannt.</param>
    /// <param name="source">Die Erkennungsquelle dieser Sichtung.</param>
    /// <param name="updateCanonicalMetadata">Gibt an, ob kanonische Metadaten übernommen werden dürfen.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Der aktualisierte Katalogeintrag.</returns>
    public async Task<GitHubRepositoryCatalogEntry> UpsertCatalogEntryAsync(
        long repositoryId,
        string owner,
        string name,
        string? htmlUrl,
        DateTimeOffset? repositoryCreatedUtc,
        RepositoryDiscoverySource source,
        bool updateCanonicalMetadata,
        CancellationToken cancellationToken = default)
    {
        var entries = await UpsertCatalogEntriesAsync(
            [new RepositoryCatalogUpsertItem(
                repositoryId,
                owner,
                name,
                htmlUrl,
                repositoryCreatedUtc,
                source,
                updateCanonicalMetadata)],
            cancellationToken).ConfigureAwait(false);
        return entries.Single(e => e.RepositoryId == repositoryId);
    }

    /// <summary>Upsertet mehrere Katalogeinträge gebündelt: alle vorhandenen Zeilen werden
    /// mit einem einzigen SELECT geladen, im Speicher aktualisiert und höchstens einmal
    /// gespeichert. Dadurch erzeugt die regelmäßige Katalogpflege im Request-Pfad kein
    /// SELECT-/Schreib-N+1 mehr. Bei doppelten Ids innerhalb eines Aufrufs gewinnt der
    /// spätere Eintrag; Aufrufer bündeln Quellen vorab, wenn beide erhalten bleiben sollen.
    /// Rennsicherheit bei paralleler Erstsichtung: Gewinnt ein paralleler Insert derselben
    /// numerischen Id das Rennen zwischen dem gebündelten SELECT und dem SaveChanges,
    /// wird die Unique-Verletzung kontrolliert erkannt und der gesamte Upsert mit frisch
    /// gelesenem Stand wiederholt — kein Batch-Eintrag geht verloren.</summary>
    /// <param name="items">Die zu upsertenden Katalogbeobachtungen.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die aktualisierten bzw. unverändert vorhandenen Katalogeinträge.</returns>
    public async Task<IReadOnlyList<GitHubRepositoryCatalogEntry>> UpsertCatalogEntriesAsync(
        IReadOnlyCollection<RepositoryCatalogUpsertItem> items,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        const int maxAttempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await UpsertCatalogEntriesCoreAsync(items, cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException ex) when (attempt < maxAttempts && IsUniqueConstraintViolation(ex))
            {
                // Parallele Erstsichtung derselben numerischen Id: der konkurrierende Insert
                // ist inzwischen committed; alle von diesem Versuch verfolgten Katalogeinträge
                // werden abgehängt, damit der erneute Durchlauf die Zeilen frisch liest und
                // die fachliche Zusammenführung (Sources, kanonische Metadaten) vornimmt.
                foreach (var entry in _db.ChangeTracker.Entries<GitHubRepositoryCatalogEntry>().ToList())
                {
                    entry.State = EntityState.Detached;
                }
            }
        }
    }

    /// <summary>Erkennt kontrolliert wiederholbare SQLite-Nebenläufigkeitsfehler des
    /// Katalog-Upserts: Unique-Constraint-Verletzung (19, parallele Erstsichtung derselben
    /// numerischen Repository-Id) und kurzzeitige Schreib-Lock-Konkurrenz (5, SQLITE_BUSY).
    /// Beide Fälle werden durch den erneuten Durchlauf mit frisch gelesenem Stand aufgelöst.</summary>
    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
        => exception.InnerException is SqliteException sqliteException
            && sqliteException.SqliteErrorCode is 19 or 5;

    private async Task<IReadOnlyList<GitHubRepositoryCatalogEntry>> UpsertCatalogEntriesCoreAsync(
        IReadOnlyCollection<RepositoryCatalogUpsertItem> items,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return [];
        }

        foreach (var item in items)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(item.Owner);
            ArgumentException.ThrowIfNullOrWhiteSpace(item.Name);
        }

        var distinctItems = items
            .GroupBy(i => i.RepositoryId)
            .Select(g => g.Last())
            .ToList();
        var ids = distinctItems.Select(i => i.RepositoryId).ToArray();
        var existingEntries = await _db.GitHubRepositoryCatalogEntries
            .Where(e => ids.Contains(e.RepositoryId))
            .ToListAsync(cancellationToken);
        var entriesById = existingEntries.ToDictionary(e => e.RepositoryId);
        var result = new List<GitHubRepositoryCatalogEntry>(distinctItems.Count);
        var now = _timeProvider.GetUtcNow();
        var dirty = false;

        foreach (var item in distinctItems)
        {
            var owner = item.Owner.Trim();
            var name = item.Name.Trim();
            if (!entriesById.TryGetValue(item.RepositoryId, out var entry))
            {
                entry = new GitHubRepositoryCatalogEntry
                {
                    RepositoryId = item.RepositoryId,
                    Owner = owner,
                    Name = name,
                    FullName = owner + "/" + name,
                    FullNameNormalized = NormalizeFullName(owner, name),
                    HtmlUrl = item.HtmlUrl,
                    RepositoryCreatedUtc = item.RepositoryCreatedUtc,
                    Sources = (int)item.Source,
                    FirstSeenUtc = now,
                    LastSeenUtc = now,
                    UpdatedUtc = now,
                };
                _db.GitHubRepositoryCatalogEntries.Add(entry);
                entriesById[item.RepositoryId] = entry;
                dirty = true;
                result.Add(entry);
                continue;
            }

            // Schreibdrossel: ohne fachliche Änderung und mit frischer Sichtungsmarke
            // wird kein Schreibzugriff ausgelöst — wiederholte Seitenaufrufe erzeugen
            // so keine dauerhafte SQLite-Schreiblast je Katalogeintrag.
            var fullName = owner + "/" + name;
            var metadataChanged = item.UpdateCanonicalMetadata
                && (!string.Equals(entry.Owner, owner, StringComparison.Ordinal)
                    || !string.Equals(entry.Name, name, StringComparison.Ordinal)
                    || (item.HtmlUrl is not null && !string.Equals(entry.HtmlUrl, item.HtmlUrl, StringComparison.Ordinal))
                    || (item.RepositoryCreatedUtc is not null && entry.RepositoryCreatedUtc != item.RepositoryCreatedUtc));
            var sourcesChanged = (entry.Sources | (int)item.Source) != entry.Sources;
            var lastSeenStale = entry.LastSeenUtc < now - TimeSpan.FromMinutes(5);
            if (metadataChanged || sourcesChanged || lastSeenStale)
            {
                entry.Sources |= (int)item.Source;
                entry.LastSeenUtc = now;
                if (item.UpdateCanonicalMetadata)
                {
                    entry.Owner = owner;
                    entry.Name = name;
                    entry.FullName = fullName;
                    entry.FullNameNormalized = NormalizeFullName(owner, name);
                    if (item.HtmlUrl is not null)
                    {
                        entry.HtmlUrl = item.HtmlUrl;
                    }

                    if (item.RepositoryCreatedUtc is not null)
                    {
                        entry.RepositoryCreatedUtc = item.RepositoryCreatedUtc;
                    }
                }

                entry.UpdatedUtc = now;
                dirty = true;
            }

            result.Add(entry);
        }

        if (dirty)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }

        return result;
    }

    /// <summary>Listet vorhandene Katalogeinträge zu einer Menge normalisierter
    /// vollständiger Repository-Namen (<c>owner/repo</c>, kleingeschrieben) in einem
    /// einzigen SELECT.</summary>
    /// <param name="normalizedFullNames">Die normalisierten vollständigen Namen.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die gefundenen Katalogeinträge.</returns>
    public async Task<IReadOnlyList<GitHubRepositoryCatalogEntry>> ListCatalogEntriesByNormalizedFullNamesAsync(
        IReadOnlyCollection<string> normalizedFullNames,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(normalizedFullNames);
        if (normalizedFullNames.Count == 0)
        {
            return [];
        }

        var names = normalizedFullNames.ToArray();
        return await _db.GitHubRepositoryCatalogEntries
            .AsNoTracking()
            .Where(e => names.Contains(e.FullNameNormalized))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Normalisiert einen vollständigen Repository-Namen für Vergleiche.</summary>
    /// <param name="owner">Der Besitzer.</param>
    /// <param name="name">Der Repository-Name.</param>
    /// <returns>Die kleingeschriebene Normalform <c>owner/repo</c>.</returns>
    public static string NormalizeFullName(string owner, string name)
    {
        return (owner.Trim() + "/" + name.Trim()).ToLowerInvariant();
    }

    /// <summary>Sucht den Sync-Zustand eines Repositories.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Der Sync-Zustand oder <c>null</c>.</returns>
    public Task<GitHubRepositoryStatisticsSyncState?> FindSyncStateAsync(long repositoryId, CancellationToken cancellationToken = default)
    {
        return _db.GitHubRepositoryStatisticsSyncStates
            .FirstOrDefaultAsync(s => s.RepositoryId == repositoryId, cancellationToken);
    }

    /// <summary>Upsertet ein echtes Issue idempotent anhand von <c>(RepositoryId, Number)</c>.
    /// <c>FirstSeenUtc</c> bleibt bei wiederholtem Upsert unverändert.</summary>
    /// <param name="issue">Die einzufügenden bzw. zu aktualisierenden Stammdaten.</param>
    /// <param name="seenUtc">Der Sichtungszeitpunkt dieses Scans.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die persistierte Entität.</returns>
    public async Task<GitHubRepositoryIssue> UpsertIssueAsync(
        GitHubRepositoryIssue issue,
        DateTimeOffset seenUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(issue);

        var existing = await _db.GitHubRepositoryIssues
            .FirstOrDefaultAsync(i => i.RepositoryId == issue.RepositoryId && i.Number == issue.Number, cancellationToken);
        if (existing is null)
        {
            issue.FirstSeenUtc = seenUtc;
            issue.LastSeenUtc = seenUtc;
            _db.GitHubRepositoryIssues.Add(issue);
            return issue;
        }

        existing.IssueId = issue.IssueId;
        existing.State = issue.State;
        existing.CreatedUtc = issue.CreatedUtc;
        existing.UpdatedUtc = issue.UpdatedUtc;
        existing.ClosedUtc = issue.ClosedUtc;
        existing.LastSeenUtc = seenUtc;
        return existing;
    }

    /// <summary>Upsertet die echten Issues einer API-Seite mengenorientiert und pflegt ihre
    /// rekonstruierten Ereignisse im selben Arbeitsschritt. Vorhandene Stammdaten und
    /// Ereignisse der Seite werden jeweils mit nur einem SELECT geladen; die eigentliche
    /// Speicherung steuert weiterhin der Aufrufer in seiner Seitentransaktion. Dadurch fallen
    /// pro Seite nicht mehr mehrere hundert einzelne SQLite-Roundtrips an.</summary>
    /// <param name="issues">Die einzufügenden bzw. zu aktualisierenden Stammdaten.</param>
    /// <param name="seenUtc">Der Sichtungszeitpunkt dieses Scans.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die persistierten bzw. neu angehängten Entitäten in Eingabereihenfolge.</returns>
    public async Task<IReadOnlyList<GitHubRepositoryIssue>> UpsertIssueBatchAsync(
        IReadOnlyCollection<GitHubRepositoryIssue> issues,
        DateTimeOffset seenUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(issues);
        if (issues.Count == 0)
        {
            return [];
        }

        var repositoryId = issues.First().RepositoryId;
        if (issues.Any(i => i.RepositoryId != repositoryId))
        {
            throw new ArgumentException("Eine Issue-Seite darf nur ein Repository enthalten.", nameof(issues));
        }

        var numbers = issues.Select(i => i.Number).Distinct().ToArray();
        var existingIssues = await _db.GitHubRepositoryIssues
            .Where(i => i.RepositoryId == repositoryId && numbers.Contains(i.Number))
            .ToListAsync(cancellationToken);
        var existingByNumber = existingIssues.ToDictionary(i => i.Number);
        var result = new List<GitHubRepositoryIssue>(issues.Count);

        foreach (var issue in issues)
        {
            if (!existingByNumber.TryGetValue(issue.Number, out var entity))
            {
                issue.FirstSeenUtc = seenUtc;
                issue.LastSeenUtc = seenUtc;
                _db.GitHubRepositoryIssues.Add(issue);
                existingByNumber[issue.Number] = issue;
                entity = issue;
            }
            else
            {
                entity.IssueId = issue.IssueId;
                entity.State = issue.State;
                entity.CreatedUtc = issue.CreatedUtc;
                entity.UpdatedUtc = issue.UpdatedUtc;
                entity.ClosedUtc = issue.ClosedUtc;
                entity.LastSeenUtc = seenUtc;
            }

            result.Add(entity);
        }

        // Alle Events der Seiten-Issues in einem SELECT laden. Die Existenzprüfung bleibt
        // bewusst nicht auf rekonstruierte Events beschränkt: ein real beobachtetes Event
        // mit identischem Zeitpunkt macht die Rekonstruktion ebenfalls überflüssig.
        var eventRows = await _db.GitHubRepositoryIssueEvents
            .Where(v => v.RepositoryId == repositoryId && numbers.Contains(v.IssueNumber))
            .ToListAsync(cancellationToken);
        var existingEventKeys = eventRows
            .Select(v => (v.IssueNumber, v.EventType, v.OccurredUtc))
            .ToHashSet();
        var staleEvents = new List<GitHubRepositoryIssueEvent>();

        foreach (var issue in result.DistinctBy(i => i.Number))
        {
            AddReconstructedEventIfMissing(issue, "opened", issue.CreatedUtc, existingEventKeys);
            if (issue.ClosedUtc is { } closedUtc)
            {
                staleEvents.AddRange(eventRows.Where(v => v.IssueNumber == issue.Number
                    && v.EventType == "closed"
                    && v.IsReconstructed
                    && v.OccurredUtc != closedUtc));
                AddReconstructedEventIfMissing(issue, "closed", closedUtc, existingEventKeys);
            }
            else
            {
                // Wiedereröffnung: ohne aktuellen Abschlusszeitpunkt in den Stammdaten darf
                // kein rekonstruiertes closed-Ereignis bestehen bleiben.
                staleEvents.AddRange(eventRows.Where(v => v.IssueNumber == issue.Number
                    && v.EventType == "closed"
                    && v.IsReconstructed));
            }
        }

        _db.GitHubRepositoryIssueEvents.RemoveRange(staleEvents.Distinct());
        return result;

        void AddReconstructedEventIfMissing(
            GitHubRepositoryIssue issue,
            string eventType,
            DateTimeOffset occurredUtc,
            HashSet<(long IssueNumber, string EventType, DateTimeOffset OccurredUtc)> existingKeys)
        {
            if (!existingKeys.Add((issue.Number, eventType, occurredUtc)))
            {
                return;
            }

            _db.GitHubRepositoryIssueEvents.Add(new GitHubRepositoryIssueEvent
            {
                Id = Guid.NewGuid(),
                RepositoryId = issue.RepositoryId,
                IssueNumber = issue.Number,
                EventType = eventType,
                OccurredUtc = occurredUtc,
                Source = "rest-sync",
                IsReconstructed = true,
            });
        }
    }

    /// <summary>Pflegt die aus Stammdaten rekonstruierten Ereignisse eines Issues idempotent:
    /// <c>opened</c> aus <c>created_at</c>; vor einem rekonstruierten <c>closed</c> werden alte
    /// rekonstruierte <c>closed</c>-Zeilen desselben Issues entfernt. Echte beobachtete
    /// Ereignisse (<c>IsReconstructed = false</c>) bleiben unangetastet.
    /// Speichert nicht selbst; der Aufrufer steuert die Seitentransaktion.</summary>
    /// <param name="issue">Die aktuellen Stammdaten des Issues.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    public async Task MaintainReconstructedEventsAsync(GitHubRepositoryIssue issue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(issue);

        await UpsertEventIfMissingAsync(issue.RepositoryId, issue.Number, "opened", issue.CreatedUtc, cancellationToken);

        if (issue.ClosedUtc is { } closedUtc)
        {
            var staleClosed = await _db.GitHubRepositoryIssueEvents
                .Where(v => v.RepositoryId == issue.RepositoryId
                    && v.IssueNumber == issue.Number
                    && v.EventType == "closed"
                    && v.IsReconstructed
                    && v.OccurredUtc != closedUtc)
                .ToListAsync(cancellationToken);
            _db.GitHubRepositoryIssueEvents.RemoveRange(staleClosed);
            await UpsertEventIfMissingAsync(issue.RepositoryId, issue.Number, "closed", closedUtc, cancellationToken);
        }
        else
        {
            // Wiedereröffnung: ohne aktuellen Abschlusszeitpunkt in den Stammdaten darf
            // kein rekonstruiertes closed-Ereignis bestehen bleiben — symmetrisch zum Stale-Pfad.
            var reopenedStaleClosed = await _db.GitHubRepositoryIssueEvents
                .Where(v => v.RepositoryId == issue.RepositoryId
                    && v.IssueNumber == issue.Number
                    && v.EventType == "closed"
                    && v.IsReconstructed)
                .ToListAsync(cancellationToken);
            _db.GitHubRepositoryIssueEvents.RemoveRange(reopenedStaleClosed);
        }
    }

    private async Task UpsertEventIfMissingAsync(
        long repositoryId,
        long issueNumber,
        string eventType,
        DateTimeOffset occurredUtc,
        CancellationToken cancellationToken)
    {
        var exists = await _db.GitHubRepositoryIssueEvents
            .AnyAsync(v => v.RepositoryId == repositoryId
                && v.IssueNumber == issueNumber
                && v.EventType == eventType
                && v.OccurredUtc == occurredUtc, cancellationToken);
        if (exists)
        {
            return;
        }

        _db.GitHubRepositoryIssueEvents.Add(new GitHubRepositoryIssueEvent
        {
            Id = Guid.NewGuid(),
            RepositoryId = repositoryId,
            IssueNumber = issueNumber,
            EventType = eventType,
            OccurredUtc = occurredUtc,
            Source = "rest-sync",
            IsReconstructed = true,
        });
    }

    /// <summary>Versucht atomar, einen Kandidaten auf <c>Running</c> zu setzen.
    /// Das UPDATE gewinnt nur, wenn der erwartete Status/die erwartete Lease noch gilt;
    /// andernfalls wurde der Lauf bereits anderweitig übernommen.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="leaseOwner">Die eindeutige Lease-Besitzerkennung.</param>
    /// <param name="leaseUntilUtc">Der Lease-Ablaufzeitpunkt.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns><c>true</c>, wenn die Lease gewonnen wurde.</returns>
    public async Task<bool> TryAcquireLeaseAsync(
        long repositoryId,
        string leaseOwner,
        DateTimeOffset leaseUntilUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseOwner);

        var now = _timeProvider.GetUtcNow();
        var nowMs = now.ToUnixTimeMilliseconds();
        var leaseMs = leaseUntilUtc.ToUnixTimeMilliseconds();
        var queued = GitHubRepositoryStatisticsSyncStatus.Queued.ToString();
        var waiting = GitHubRepositoryStatisticsSyncStatus.WaitingForRetry.ToString();
        var running = GitHubRepositoryStatisticsSyncStatus.Running.ToString();
        var runningValue = running;

        // Atomares, bedingtes UPDATE: gewinnt nur für fällige Kandidaten
        // (Queued, fälliges WaitingForRetry oder verwaiste Running-Lease).
        var updated = await _db.Database.ExecuteSqlAsync(
            $"""
            UPDATE GitHubRepositoryStatisticsSyncStates
            SET Status = {runningValue}, LeaseOwner = {leaseOwner}, LeaseUntilUtc = {leaseMs}, NextRetryUtc = NULL, UpdatedUtc = {nowMs}
            WHERE RepositoryId = {repositoryId}
              AND (
                    Status = {queued}
                 OR (Status = {waiting} AND NextRetryUtc IS NOT NULL AND NextRetryUtc <= {nowMs})
                 OR (Status = {running} AND LeaseUntilUtc IS NOT NULL AND LeaseUntilUtc <= {nowMs})
              )
            """, cancellationToken);

        // Das rohe UPDATE umgeht den ChangeTracker; eine eventuell bereits verfolgte
        // Entität wird abgehängt, damit nachfolgende Leser den atomar gewonnenen Stand sehen.
        var tracked = _db.ChangeTracker.Entries<GitHubRepositoryStatisticsSyncState>()
            .FirstOrDefault(e => e.Entity.RepositoryId == repositoryId);
        if (tracked is not null)
        {
            tracked.State = EntityState.Detached;
        }

        return updated == 1;
    }

    /// <summary>Erneuert die Lease eines laufenden Laufs als bedingtes UPDATE: Das Statement
    /// gewinnt nur, wenn die Zeile weiterhin im Status <c>Running</c> ist und der persistierte
    /// <c>LeaseOwner</c> exakt dieser Aktivierung gehört. Bei 0 betroffenen Zeilen wurde die
    /// Lease inzwischen von einem anderen Worker übernommen (oder der Lauf beendet); der
    /// Aufrufer muss die Aktivierung dann kontrolliert beenden, statt fremde Fortschritts-
    /// zähler last-writer-wins zu überschreiben. Innerhalb einer bereits geöffneten
    /// Transaktion hält das Statement den SQLite-Schreib-Lock bis zum Commit, sodass die
    /// Prüfung und die nachfolgenden Fortschrittswrites derselben Transaktion atomar sind.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="leaseOwner">Die Lease-Besitzerkennung dieser Aktivierung.</param>
    /// <param name="leaseUntilUtc">Der neue Lease-Ablaufzeitpunkt.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns><c>true</c>, wenn die Lease dieser Aktivierung erneuert wurde.</returns>
    public async Task<bool> TryRenewLeaseOwnerCheckedAsync(
        long repositoryId,
        string leaseOwner,
        DateTimeOffset leaseUntilUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leaseOwner);

        var leaseMs = leaseUntilUtc.ToUnixTimeMilliseconds();
        var running = GitHubRepositoryStatisticsSyncStatus.Running.ToString();

        var updated = await _db.Database.ExecuteSqlAsync(
            $"""
            UPDATE GitHubRepositoryStatisticsSyncStates
            SET LeaseUntilUtc = {leaseMs}
            WHERE RepositoryId = {repositoryId}
              AND Status = {running}
              AND LeaseOwner = {leaseOwner}
            """, cancellationToken);

        // Das rohe UPDATE schreibt denselben Wert, den der Aufrufer anschließend auch der
        // verfolgten Entität zuweist; ein Abhängen ist hier nicht erforderlich und würde
        // die Fortschrittswrites der Stage-Maschine zerstören.
        return updated == 1;
    }

    /// <summary>Atomarer, bedingter Queue-Übergang eines vorhandenen Sync-Zustands auf
    /// <c>Queued</c>. Das UPDATE gewinnt nur, wenn der Lauf nicht bereits aktiv ist
    /// (nicht <c>Queued</c>, nicht <c>WaitingForRetry</c>, kein gültig laufender Lease,
    /// kein zukünftiger <c>NextRetryUtc</c>) — dadurch kann eine fachliche Anforderung
    /// niemals eine atomar gewonnene Worker-Lease oder einen parallelen Queue-Eintrag
    /// überschreiben. Bei <paramref name="resetScanWindow"/> werden Scanfenster,
    /// Fortschrittszähler und Credential-Identität atomar im selben Statement zurückgesetzt,
    /// andernfalls bleiben die Fortsetzungsmarken unverändert erhalten.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="resetScanWindow">Gibt an, ob Scanfenster/Fortschritt zurückgesetzt werden.</param>
    /// <param name="scanKind">Die Scanart für den Reset-Fall.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns><c>true</c>, wenn der Übergang atomar gewonnen wurde.</returns>
    public async Task<bool> TryEnqueueScanAsync(
        long repositoryId,
        bool resetScanWindow,
        GitHubRepositoryStatisticsScanKind scanKind,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var nowMs = now.ToUnixTimeMilliseconds();
        var reset = resetScanWindow ? 1 : 0;
        var scanKindValue = scanKind.ToString();
        var queued = GitHubRepositoryStatisticsSyncStatus.Queued.ToString();
        var waiting = GitHubRepositoryStatisticsSyncStatus.WaitingForRetry.ToString();
        var running = GitHubRepositoryStatisticsSyncStatus.Running.ToString();

        var updated = await _db.Database.ExecuteSqlAsync(
            $"""
            UPDATE GitHubRepositoryStatisticsSyncStates
            SET Status = {queued},
                Stage = NULL,
                QueuedAtUtc = {nowMs},
                LastError = NULL,
                LastErrorUtc = NULL,
                NextRetryUtc = NULL,
                NoProgressFailureCount = 0,
                LeaseOwner = NULL,
                LeaseUntilUtc = NULL,
                UpdatedUtc = {nowMs},
                ScanKind = CASE WHEN {reset} = 1 THEN {scanKindValue} ELSE ScanKind END,
                ScanStartedUtc = CASE WHEN {reset} = 1 THEN NULL ELSE ScanStartedUtc END,
                ScanSinceUtc = CASE WHEN {reset} = 1 THEN NULL ELSE ScanSinceUtc END,
                ScanThroughUtc = CASE WHEN {reset} = 1 THEN NULL ELSE ScanThroughUtc END,
                NextPage = CASE WHEN {reset} = 1 THEN 1 ELSE NextPage END,
                ResumeAnchorUtc = CASE WHEN {reset} = 1 THEN NULL ELSE ResumeAnchorUtc END,
                ProcessedPages = CASE WHEN {reset} = 1 THEN 0 ELSE ProcessedPages END,
                ProcessedIssueCount = CASE WHEN {reset} = 1 THEN 0 ELSE ProcessedIssueCount END,
                SkippedPullRequestCount = CASE WHEN {reset} = 1 THEN 0 ELSE SkippedPullRequestCount END,
                DeletionCandidateCount = CASE WHEN {reset} = 1 THEN 0 ELSE DeletionCandidateCount END,
                DeletionVerifiedCount = CASE WHEN {reset} = 1 THEN 0 ELSE DeletionVerifiedCount END,
                CredentialKind = CASE WHEN {reset} = 1 THEN NULL ELSE CredentialKind END,
                CredentialConnectionId = CASE WHEN {reset} = 1 THEN NULL ELSE CredentialConnectionId END,
                CredentialInstallationId = CASE WHEN {reset} = 1 THEN NULL ELSE CredentialInstallationId END
            WHERE RepositoryId = {repositoryId}
              AND Status <> {queued}
              AND Status <> {waiting}
              AND NOT (Status = {running} AND LeaseUntilUtc IS NOT NULL AND LeaseUntilUtc > {nowMs})
              AND (NextRetryUtc IS NULL OR NextRetryUtc <= {nowMs})
            """, cancellationToken);

        // Das rohe UPDATE umgeht den ChangeTracker; eine eventuell bereits verfolgte
        // Entität wird abgehängt, damit nachfolgende Leser den atomaren Stand sehen.
        var tracked = _db.ChangeTracker.Entries<GitHubRepositoryStatisticsSyncState>()
            .FirstOrDefault(e => e.Entity.RepositoryId == repositoryId);
        if (tracked is not null)
        {
            tracked.State = EntityState.Detached;
        }

        return updated == 1;
    }

    /// <summary>Fügt einen neuen Sync-Zustand atomar per <c>INSERT OR IGNORE</c> ein.
    /// Gewinnt ein paralleler Insert zuerst, bleibt der bestehende Datensatz unverändert
    /// und die Rückgabe ist <c>false</c> — der Aufrufer liest den Zustand dann erneut
    /// und nutzt den bedingten Queue-Übergang.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="scanKind">Die Scanart des neuen Laufs.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns><c>true</c>, wenn der Datensatz eingefügt wurde.</returns>
    public async Task<bool> TryInsertQueuedStateAsync(
        long repositoryId,
        GitHubRepositoryStatisticsScanKind scanKind,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var nowMs = now.ToUnixTimeMilliseconds();
        var queued = GitHubRepositoryStatisticsSyncStatus.Queued.ToString();
        var scanKindValue = scanKind.ToString();

        var inserted = await _db.Database.ExecuteSqlAsync(
            $"""
            INSERT OR IGNORE INTO GitHubRepositoryStatisticsSyncStates
            (RepositoryId, Status, Stage, ScanKind, ScanStartedUtc, ScanSinceUtc, ScanThroughUtc,
             NextPage, ResumeAnchorUtc, ProcessedPages, ProcessedIssueCount, SkippedPullRequestCount,
             DeletionCandidateCount, DeletionVerifiedCount, WatermarkUtc, LastFullScanUtc, LastSuccessUtc,
             LastAttemptUtc, LastErrorUtc, NextRetryUtc, LastError, LeaseOwner, LeaseUntilUtc,
             NoProgressFailureCount, QueuedAtUtc, CredentialKind, CredentialConnectionId,
             CredentialInstallationId, CreatedUtc, UpdatedUtc)
            VALUES
            ({repositoryId}, {queued}, NULL, {scanKindValue}, NULL, NULL, NULL,
             1, NULL, 0, 0, 0,
             0, 0, NULL, NULL, NULL,
             NULL, NULL, NULL, NULL, NULL, NULL,
             0, {nowMs}, NULL, NULL,
             NULL, {nowMs}, {nowMs})
            """, cancellationToken);

        return inserted == 1;
    }

    /// <summary>Sucht deterministisch genau einen fälligen Queue-Kandidaten:
    /// <c>Queued</c>, fälliges <c>WaitingForRetry</c> oder verwaistes <c>Running</c>,
    /// sortiert nach <c>QueuedAtUtc</c>, dann <c>RepositoryId</c>.</summary>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Der älteste fällige Kandidat oder <c>null</c>.</returns>
    public async Task<GitHubRepositoryStatisticsSyncState?> FindNextDueCandidateAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        return await _db.GitHubRepositoryStatisticsSyncStates
            .Where(s => s.Status == GitHubRepositoryStatisticsSyncStatus.Queued
                || (s.Status == GitHubRepositoryStatisticsSyncStatus.WaitingForRetry && s.NextRetryUtc != null && s.NextRetryUtc <= now)
                || (s.Status == GitHubRepositoryStatisticsSyncStatus.Running && s.LeaseUntilUtc != null && s.LeaseUntilUtc <= now))
            .OrderBy(s => s.QueuedAtUtc)
            .ThenBy(s => s.RepositoryId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Fügt einen neuen Sync-State in den ChangeTracker ein (Speichern steuert der Aufrufer).</summary>
    /// <param name="state">Der neue Sync-State.</param>
    public void AddSyncState(GitHubRepositoryStatisticsSyncState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _db.GitHubRepositoryStatisticsSyncStates.Add(state);
    }

    /// <summary>Speichert die anhängenden Änderungen des Kontexts.</summary>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => _db.SaveChangesAsync(cancellationToken);

    /// <summary>Hängt alle derzeit verfolgten Entities ab. Wird nach einem Seitenfehler
    /// verwendet, damit zurückgerollte Entities nicht versehentlich erneut gespeichert werden.</summary>
    public void DetachAllTracked()
    {
        foreach (var entry in _db.ChangeTracker.Entries().ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    /// <summary>Beginnt eine explizite Datenbanktransaktion.</summary>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die Transaktion.</returns>
    public Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        => _db.Database.BeginTransactionAsync(cancellationToken);

    /// <summary>Ersetzt in einer einzigen Abschlusstransaktion Snapshot, Monatszeilen und
    /// Backlog-Stützstellen eines Repositories. Alte Aggregate werden nur in dieser
    /// erfolgreichen Transaktion entfernt.</summary>
    /// <param name="snapshot">Der neue Snapshot.</param>
    /// <param name="monthlyPoints">Die zwölf Monatszeilen.</param>
    /// <param name="backlogPoints">Die täglichen Stützstellen.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    public async Task ReplaceAggregatesAsync(
        GitHubRepositoryStatisticsSnapshot snapshot,
        IReadOnlyList<GitHubRepositoryStatisticsMonthlyPoint> monthlyPoints,
        IReadOnlyList<GitHubRepositoryStatisticsBacklogPoint> backlogPoints,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(monthlyPoints);
        ArgumentNullException.ThrowIfNull(backlogPoints);

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        await _db.GitHubRepositoryStatisticsSnapshots
            .Where(s => s.RepositoryId == snapshot.RepositoryId)
            .ExecuteDeleteAsync(cancellationToken);
        await _db.GitHubRepositoryStatisticsMonthlyPoints
            .Where(p => p.RepositoryId == snapshot.RepositoryId)
            .ExecuteDeleteAsync(cancellationToken);
        await _db.GitHubRepositoryStatisticsBacklogPoints
            .Where(p => p.RepositoryId == snapshot.RepositoryId)
            .ExecuteDeleteAsync(cancellationToken);

        // Die massenhaften Löschungen umgehen den ChangeTracker; verfolgte Altinstanzen
        // dieses Repositories werden abgehängt, damit die neuen Aggregate sauber insertiert werden.
        foreach (var entry in _db.ChangeTracker.Entries()
            .Where(e => e.Entity is GitHubRepositoryStatisticsSnapshot s && s.RepositoryId == snapshot.RepositoryId
                || e.Entity is GitHubRepositoryStatisticsMonthlyPoint m && m.RepositoryId == snapshot.RepositoryId
                || e.Entity is GitHubRepositoryStatisticsBacklogPoint b && b.RepositoryId == snapshot.RepositoryId)
            .ToList())
        {
            entry.State = EntityState.Detached;
        }

        _db.GitHubRepositoryStatisticsSnapshots.Add(snapshot);
        _db.GitHubRepositoryStatisticsMonthlyPoints.AddRange(monthlyPoints);
        _db.GitHubRepositoryStatisticsBacklogPoints.AddRange(backlogPoints);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Lädt alle lokalen Issue-Stammdaten eines Repositories.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die Stammdaten sortiert nach Issue-Nummer.</returns>
    public async Task<IReadOnlyList<GitHubRepositoryIssue>> ListIssuesAsync(long repositoryId, CancellationToken cancellationToken = default)
    {
        return await _db.GitHubRepositoryIssues
            .Where(i => i.RepositoryId == repositoryId)
            .OrderBy(i => i.Number)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Lädt den berechneten Statistik-Snapshot eines Repositories, sofern vorhanden.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Den Snapshot oder <c>null</c>.</returns>
    public Task<GitHubRepositoryStatisticsSnapshot?> FindSnapshotAsync(long repositoryId, CancellationToken cancellationToken = default)
    {
        return _db.GitHubRepositoryStatisticsSnapshots
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.RepositoryId == repositoryId, cancellationToken);
    }

    /// <summary>Lädt die persistierten Monatszeilen eines Repositories in Monatsreihenfolge.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die Monatszeilen.</returns>
    public async Task<IReadOnlyList<GitHubRepositoryStatisticsMonthlyPoint>> ListMonthlyPointsAsync(long repositoryId, CancellationToken cancellationToken = default)
    {
        return await _db.GitHubRepositoryStatisticsMonthlyPoints
            .AsNoTracking()
            .Where(p => p.RepositoryId == repositoryId)
            .OrderBy(p => p.MonthKey)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Lädt die persistierten täglichen Backlog-Stützstellen eines Repositories.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die Stützstellen in Datumsreihenfolge.</returns>
    public async Task<IReadOnlyList<GitHubRepositoryStatisticsBacklogPoint>> ListBacklogPointsAsync(long repositoryId, CancellationToken cancellationToken = default)
    {
        return await _db.GitHubRepositoryStatisticsBacklogPoints
            .AsNoTracking()
            .Where(p => p.RepositoryId == repositoryId)
            .OrderBy(p => p.DateKey)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Lädt die Löschkandidaten eines abgeschlossenen Full-Scans: lokale Issues mit
    /// <c>LastSeenUtc</c> vor dem Scanstart, sortiert nach ältestem <c>LastSeenUtc</c>.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="scanStartedUtc">Der Server-Startzeitpunkt des Scans.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die Kandidaten in Verifikationsreihenfolge.</returns>
    public async Task<IReadOnlyList<GitHubRepositoryIssue>> ListDeletionCandidatesAsync(
        long repositoryId,
        DateTimeOffset scanStartedUtc,
        CancellationToken cancellationToken = default)
    {
        return await _db.GitHubRepositoryIssues
            .Where(i => i.RepositoryId == repositoryId && i.LastSeenUtc < scanStartedUtc)
            .OrderBy(i => i.LastSeenUtc)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Lädt eine batchweise Scheibe der lokalen Issue-Stammdaten eines Repositories
    /// für die Berechnungspipeline.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="skip">Die Anzahl zu überspringender Zeilen.</param>
    /// <param name="take">Die Batchgröße.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die Batchzeilen sortiert nach Issue-Nummer.</returns>
    public async Task<IReadOnlyList<GitHubRepositoryIssue>> ListIssuesBatchAsync(
        long repositoryId,
        int skip,
        int take,
        CancellationToken cancellationToken = default)
    {
        return await _db.GitHubRepositoryIssues
            .AsNoTracking()
            .Where(i => i.RepositoryId == repositoryId)
            .OrderBy(i => i.Number)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Schreibt in einer einzigen Abschlusstransaktion die neuen Aggregate und den
    /// erfolgreichen Sync-State: <c>Status=Succeeded</c>, <c>LastSuccessUtc=now</c>,
    /// <c>WatermarkUtc=ScanThroughUtc</c>, bei Full zusätzlich <c>LastFullScanUtc=now</c>;
    /// Fehler, Retry und Lease werden zurückgesetzt. Alte Aggregate werden nur in dieser
    /// erfolgreichen Transaktion entfernt.</summary>
    /// <param name="snapshot">Der neue Snapshot.</param>
    /// <param name="monthlyPoints">Die zwölf Monatszeilen.</param>
    /// <param name="backlogPoints">Die täglichen Stützstellen.</param>
    /// <param name="state">Der frisch geladene Sync-State (wird innerhalb der Transaktion erneut gelesen).</param>
    /// <param name="leaseOwner">Die Lease-Besitzerkennung der Aktivierung.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    public async Task ReplaceAggregatesAndCompleteScanAsync(
        GitHubRepositoryStatisticsSnapshot snapshot,
        IReadOnlyList<GitHubRepositoryStatisticsMonthlyPoint> monthlyPoints,
        IReadOnlyList<GitHubRepositoryStatisticsBacklogPoint> backlogPoints,
        GitHubRepositoryStatisticsSyncState state,
        string leaseOwner,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(monthlyPoints);
        ArgumentNullException.ThrowIfNull(backlogPoints);
        ArgumentNullException.ThrowIfNull(state);

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        // Lease-Owner-Verifikation unmittelbar vor dem kritischen Erfolgszustandswechsel.
        // Der AsNoTracking-Zugriff liest bewusst den aktuellen Datenbankstand statt der
        // möglicherweise älteren verfolgten Instanz; bei einem Besitzerwechsel wird die
        // Abschlusstransaktion abgebrochen, statt den fremden Lauf zu überschreiben.
        var leaseState = await _db.GitHubRepositoryStatisticsSyncStates
            .AsNoTracking()
            .Where(s => s.RepositoryId == state.RepositoryId)
            .Select(s => new { s.Status, s.LeaseOwner })
            .FirstOrDefaultAsync(cancellationToken);
        if (leaseState is null
            || leaseState.Status != GitHubRepositoryStatisticsSyncStatus.Running
            || !string.Equals(leaseState.LeaseOwner, leaseOwner, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Der Statistiklauf kann nicht abgeschlossen werden, weil die Lease nicht mehr dieser Aktivierung gehört.");
        }

        await _db.GitHubRepositoryStatisticsSnapshots
            .Where(s => s.RepositoryId == snapshot.RepositoryId)
            .ExecuteDeleteAsync(cancellationToken);
        await _db.GitHubRepositoryStatisticsMonthlyPoints
            .Where(p => p.RepositoryId == snapshot.RepositoryId)
            .ExecuteDeleteAsync(cancellationToken);
        await _db.GitHubRepositoryStatisticsBacklogPoints
            .Where(p => p.RepositoryId == snapshot.RepositoryId)
            .ExecuteDeleteAsync(cancellationToken);

        foreach (var entry in _db.ChangeTracker.Entries()
            .Where(e => e.Entity is GitHubRepositoryStatisticsSnapshot s2 && s2.RepositoryId == snapshot.RepositoryId
                || e.Entity is GitHubRepositoryStatisticsMonthlyPoint m && m.RepositoryId == snapshot.RepositoryId
                || e.Entity is GitHubRepositoryStatisticsBacklogPoint b && b.RepositoryId == snapshot.RepositoryId)
            .ToList())
        {
            entry.State = EntityState.Detached;
        }

        _db.GitHubRepositoryStatisticsSnapshots.Add(snapshot);
        _db.GitHubRepositoryStatisticsMonthlyPoints.AddRange(monthlyPoints);
        _db.GitHubRepositoryStatisticsBacklogPoints.AddRange(backlogPoints);

        var now = _timeProvider.GetUtcNow();
        state.Status = GitHubRepositoryStatisticsSyncStatus.Succeeded;
        state.Stage = null;
        state.LastSuccessUtc = now;
        state.WatermarkUtc = state.ScanThroughUtc ?? now;
        if (state.ScanKind == GitHubRepositoryStatisticsScanKind.Full)
        {
            state.LastFullScanUtc = now;
        }

        state.LastError = null;
        state.LastErrorUtc = null;
        state.NextRetryUtc = null;
        state.NoProgressFailureCount = 0;
        state.LeaseOwner = null;
        state.LeaseUntilUtc = null;
        state.UpdatedUtc = now;

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Entfernt eine einzelne Issue-Zeile nach direkter 404/410-Einzelverifikation.
    /// Dies ist der einzige destruktive Pfad; Eventzeilen fallen per Cascade mit weg.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="number">Die Issue-Nummer.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns><c>true</c>, wenn eine Zeile entfernt wurde.</returns>
    public async Task<bool> DeleteIssueAsync(long repositoryId, long number, CancellationToken cancellationToken = default)
    {
        var existing = await _db.GitHubRepositoryIssues
            .FirstOrDefaultAsync(i => i.RepositoryId == repositoryId && i.Number == number, cancellationToken);
        if (existing is null)
        {
            return false;
        }

        _db.GitHubRepositoryIssues.Remove(existing);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
