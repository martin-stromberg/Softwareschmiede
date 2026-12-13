using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.GitHub;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Status;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Zentrale Upsert-/Abfragestelle des kumulativ-historischen Repository-Katalogs.
/// Der Katalog ist kumulativ („einmal bekannt, immer bekannt“): Konfiguration, Discovery-Filter,
/// Installationen oder SCM-Retention entfernen Einträge nicht automatisch; <c>Sources</c> bedeutet
/// „über mindestens eine dieser Quellen jemals eindeutig erkannt“.</summary>
public sealed class RepositoryCatalogService
{
    /// <summary>Maximale Anzahl synchroner externer Identitätsauflösungen je
    /// Snapshot-Analyse-Aufruf im Request-Pfad. Parallelisierung ist fachlich nicht sicher,
    /// weil Resolver, Store und Datenbankkontext scoped an denselben EF-Core-Kontext
    /// gebunden sind; die Begrenzung hält die Request-Latenz auch während einer
    /// GitHub-Störung kontrolliert, übrige Kandidaten folgen beim nächsten Aufruf.</summary>
    internal const int MaxSynchronousResolutionsPerInvocation = 4;

    private readonly RepositoryStatisticsStore _store;
    private readonly GitHubRepositoryIdentityResolver _resolver;
    private readonly GitHubAppInstallationStore _installationStore;
    private readonly StatusServerDbContext _db;
    private readonly IOptions<GitHubOptions> _gitHubOptions;

    /// <summary>Erstellt den Katalogdienst.</summary>
    /// <param name="store">Der Statistikspeicher.</param>
    /// <param name="resolver">Der numerische Identitäts-Resolver.</param>
    /// <param name="installationStore">Der Installationsspeicher.</param>
    /// <param name="db">Der Datenbankkontext für indizierte SCM-Bestände.</param>
    /// <param name="gitHubOptions">Die GitHub-Optionen mit der konfigurierten Repository-Liste.</param>
    public RepositoryCatalogService(
        RepositoryStatisticsStore store,
        GitHubRepositoryIdentityResolver resolver,
        GitHubAppInstallationStore installationStore,
        StatusServerDbContext db,
        IOptions<GitHubOptions> gitHubOptions)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(installationStore);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(gitHubOptions);
        _store = store;
        _resolver = resolver;
        _installationStore = installationStore;
        _db = db;
        _gitHubOptions = gitHubOptions;
    }

    /// <summary>Übernimmt die in der Statusaggregation aufgelösten konfigurierten und
    /// auto-erkannten Repositories in den Katalog. Einträge ohne aufgelöste numerische
    /// Id erzeugen keinen geratenen Katalogeintrag.</summary>
    /// <param name="repositories">Die effektiven Repository-Stati der Statusaggregation.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    public async Task UpsertFromStatusRepositoriesAsync(
        IReadOnlyList<GitHubRepositoryStatus> repositories,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repositories);

        var itemsById = new Dictionary<long, RepositoryCatalogUpsertItem>();
        foreach (var repository in repositories)
        {
            if (repository.RepositoryId is not { } repositoryId || repositoryId <= 0)
            {
                continue;
            }

            var parts = repository.DisplayName.Split('/', 2);
            if (parts.Length != 2)
            {
                continue;
            }

            // Konfiguration und Discovery gelten als vertrauenswürdige Quellen für kanonische Metadaten.
            AddMerged(itemsById, new RepositoryCatalogUpsertItem(
                repositoryId,
                parts[0],
                parts[1],
                repository.Url,
                RepositoryCreatedUtc: null,
                repository.IsAutoDiscovered ? RepositoryDiscoverySource.AutoDiscovered : RepositoryDiscoverySource.Configured,
                UpdateCanonicalMetadata: true));
        }

        // Gebündelte Pflege: ein SELECT für alle vorhandenen Einträge und höchstens ein
        // SaveChanges je Seitenaufruf statt eines Upsert-Zyklus je Repository. Gleiche
        // numerische Ids wurden vorab quellenverbindend zusammengeführt.
        await _store.UpsertCatalogEntriesAsync(itemsById.Values.ToArray(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gezielte Auffrischung vor der 404-Entscheidung der Statistikroute:
    /// die konfigurierten <c>GitHub:Repositories</c> werden über den numerischen
    /// Identitäts-Resolver aufgelöst (positive und negative Ergebnisse sind jeweils
    /// 15 Minuten gecacht, sodass wiederholte Seitenaufrufe keinen API-Druck erzeugen)
    /// und die kleinen indizierten Installations-/SCM-Bestände werden ergänzt.
    /// Rohpayload-Backfill und App-Snapshot-Auswertung bleiben ihren vorgesehenen Pfaden;
    /// es wird kein Issue-Vollscan ausgelöst.</summary>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    public async Task EnsureConfiguredAndSystemSourcesAsync(CancellationToken cancellationToken = default)
    {
        var configuredRepositories = new List<GitHubRepositoryOptions>();
        foreach (var configured in _gitHubOptions.Value.Repositories)
        {
            if (GitHubRepositoryOptions.TryParse(configured, out var repository) && repository is not null)
            {
                configuredRepositories.Add(repository);
            }
        }

        // Bereits numerisch katalogisierte Konfigurationen werden im Request-Pfad nicht
        // erneut synchron bei GitHub aufgelöst. Das begrenzt die Latenz von Erst- und
        // Cache-Ablauf-Aufrufen auf tatsächlich noch unbekannte Repositories; Namensänderungen
        // lösen weiterhin eine Auflösung aus, weil der normalisierte konfigurierte Name dann fehlt.
        var normalizedNames = configuredRepositories
            .Select(r => RepositoryStatisticsStore.NormalizeFullName(r.Owner, r.Name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var knownEntries = await _store.ListCatalogEntriesByNormalizedFullNamesAsync(
            normalizedNames, cancellationToken).ConfigureAwait(false);
        var knownNames = knownEntries
            .Select(e => e.FullNameNormalized)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var repository in configuredRepositories)
        {
            if (knownNames.Contains(RepositoryStatisticsStore.NormalizeFullName(repository.Owner, repository.Name)))
            {
                continue;
            }

            // Konfigurierte Repositories sind vertrauenswürdige Metadatenquellen; die einmalige
            // numerische Auflösung nutzt den bestehenden positiv/negativ gecachten Resolver.
            await _resolver.ResolveAsync(
                repository.Owner,
                repository.Name,
                RepositoryDiscoverySource.Configured,
                updateCanonicalMetadata: true,
                cancellationToken).ConfigureAwait(false);
        }

        await EnsureSystemSourcesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gezielte Auffrischung der indizierten Systemquellen: GitHub-App-Installationen
    /// (numerische Ids und <c>full_name</c>) sowie SCM-Arbeitsaufträge mit <c>Host=github.com</c>
    /// und numerisch parsebarer <c>NumericRepositoryId</c>. Löst selbst keine Issue-Synchronisation aus.</summary>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    public async Task EnsureSystemSourcesAsync(CancellationToken cancellationToken = default)
    {
        var itemsById = new Dictionary<long, RepositoryCatalogUpsertItem>();
        var installations = await _installationStore.GetAllInstallationsAsync(cancellationToken);
        foreach (var installation in installations)
        {
            foreach (var repository in installation.Repositories)
            {
                var parts = repository.FullName.Split('/', 2);
                if (parts.Length != 2 || repository.RepositoryId <= 0)
                {
                    continue;
                }

                // Installationsbasierte API-Bestände sind vertrauenswürdige Metadatenquellen.
                AddMerged(itemsById, new RepositoryCatalogUpsertItem(
                    repository.RepositoryId,
                    parts[0],
                    parts[1],
                    HtmlUrl: null,
                    RepositoryCreatedUtc: null,
                    RepositoryDiscoverySource.AppInstallation,
                    UpdateCanonicalMetadata: true));
            }
        }

        var scmRows = await _db.ScmWorkOrders
            .AsNoTracking()
            .Where(o => o.Host == "github.com" && o.NumericRepositoryId != null)
            .Select(o => new { o.NumericRepositoryId, o.RepositoryOwner, o.RepositoryName })
            .ToListAsync(cancellationToken);
        foreach (var row in scmRows)
        {
            if (!long.TryParse(row.NumericRepositoryId, out var repositoryId) || repositoryId <= 0)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(row.RepositoryOwner) || string.IsNullOrWhiteSpace(row.RepositoryName))
            {
                continue;
            }

            // SCM-Ereignisse liefern nur Anzeigemetadaten; sie überschreiben keine kanonischen Daten.
            AddMerged(itemsById, new RepositoryCatalogUpsertItem(
                repositoryId,
                row.RepositoryOwner,
                row.RepositoryName,
                HtmlUrl: null,
                RepositoryCreatedUtc: null,
                RepositoryDiscoverySource.ScmEvent,
                UpdateCanonicalMetadata: false));
        }

        // Installations- und SCM-Bestände werden ebenfalls gebündelt statt je Repository
        // einzeln gelesen/geschrieben. Gleiche numerische Ids wurden vorab quellenverbindend
        // zusammengeführt, damit keine Quelle durch die Deduplizierung verloren geht.
        await _store.UpsertCatalogEntriesAsync(itemsById.Values.ToArray(), cancellationToken).ConfigureAwait(false);
    }

    private static void AddMerged(
        IDictionary<long, RepositoryCatalogUpsertItem> itemsById,
        RepositoryCatalogUpsertItem item)
    {
        if (!itemsById.TryGetValue(item.RepositoryId, out var existing))
        {
            itemsById[item.RepositoryId] = item;
            return;
        }

        var canonical = item.UpdateCanonicalMetadata ? item : existing.UpdateCanonicalMetadata ? existing : item;
        var fallback = ReferenceEquals(canonical, item) ? existing : item;
        itemsById[item.RepositoryId] = new RepositoryCatalogUpsertItem(
            item.RepositoryId,
            canonical.Owner,
            canonical.Name,
            canonical.HtmlUrl ?? fallback.HtmlUrl,
            canonical.RepositoryCreatedUtc ?? fallback.RepositoryCreatedUtc,
            (RepositoryDiscoverySource)((int)existing.Source | (int)item.Source),
            existing.UpdateCanonicalMetadata || item.UpdateCanonicalMetadata);
    }

    /// <summary>Übernimmt die Repository-Beobachtung einer signaturvalidierten Webhook-Payload
    /// (<c>repository.id</c>/<c>repository.full_name</c>) als <c>Webhook</c>-Quelle in den Katalog.
    /// Payloads werden nicht geloggt und nicht dargestellt.</summary>
    /// <param name="rawPayload">Die rohe, bereits signaturvalidierte Webhook-Payload.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns><c>true</c>, wenn eine eindeutige Beobachtung übernommen wurde.</returns>
    public async Task<bool> IngestWebhookRepositoryAsync(byte[] rawPayload, CancellationToken cancellationToken = default)
    {
        var parsed = GitHubRepositoryObservationParser.TryParseWebhookRepository(rawPayload);
        if (parsed is not { } observation)
        {
            return false;
        }

        var parts = observation.FullName.Split('/', 2);
        if (parts.Length != 2)
        {
            return false;
        }

        // Signaturvalidierte Webhook-Payloads stammen nachweislich von GitHub und sind vertrauenswürdig.
        await _store.UpsertCatalogEntryAsync(
            observation.RepositoryId,
            parts[0],
            parts[1],
            htmlUrl: null,
            repositoryCreatedUtc: null,
            RepositoryDiscoverySource.Webhook,
            updateCanonicalMetadata: true,
            cancellationToken);
        return true;
    }

    /// <summary>Führt den einmaligen Backfill historischer Webhook-Deliverys batchweise
    /// (maximal <paramref name="batchSize"/> Zeilen je Lesevorgang) vollständig aus.
    /// Pro Batch werden alle Payloads zunächst geparst und nach numerischer Repository-Id
    /// quellenverbindend zusammengeführt; der Katalog-Upsert erfolgt dann einmal gebündelt
    /// über die Mengen-Infrastruktur statt zeilenweise mit je einem eigenen SELECT.
    /// Upserts sind idempotent; die Abschlussmarkierung liegt im aufrufenden Hintergrunddienst.</summary>
    /// <param name="batchSize">Maximale Zeilenzahl je Batch.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die Anzahl insgesamt verarbeiteter Zeilen.</returns>
    public async Task<int> BackfillWebhookRepositoriesAsync(
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        var processed = 0;
        for (; ; )
        {
            // Offset-freier Fortschritt über die bereits verarbeitete Zeilenzahl:
            // Duplikats-Upserts sind idempotent, die Tabelle wächst nur am Ende.
            var rows = await _db.GitHubWebhookDeliveries
                .AsNoTracking()
                .OrderBy(d => d.ReceivedUtc)
                .ThenBy(d => d.Id)
                .Skip(processed)
                .Take(batchSize)
                .Select(d => new { d.Id, d.RawPayload })
                .ToListAsync(cancellationToken);
            if (rows.Count == 0)
            {
                break;
            }

            // Alle Payloads des Batches zunächst parsen und je numerischer Id zusammenführen,
            // damit der eigentliche Upsert gebündelt mit einem einzigen SELECT erfolgt statt
            // mit einem eigenen Upsert-Zyklus je Delivery-Zeile.
            var itemsById = new Dictionary<long, RepositoryCatalogUpsertItem>();
            foreach (var row in rows)
            {
                var parsed = GitHubRepositoryObservationParser.TryParseWebhookRepository(row.RawPayload);
                if (parsed is not { } observation)
                {
                    continue;
                }

                var parts = observation.FullName.Split('/', 2);
                if (parts.Length != 2)
                {
                    continue;
                }

                // Signaturvalidierte Webhook-Payloads stammen nachweislich von GitHub und sind vertrauenswürdig.
                AddMerged(itemsById, new RepositoryCatalogUpsertItem(
                    observation.RepositoryId,
                    parts[0],
                    parts[1],
                    HtmlUrl: null,
                    RepositoryCreatedUtc: null,
                    RepositoryDiscoverySource.Webhook,
                    UpdateCanonicalMetadata: true));
            }

            await _store.UpsertCatalogEntriesAsync(itemsById.Values.ToArray(), cancellationToken).ConfigureAwait(false);

            processed += rows.Count;
            if (rows.Count < batchSize)
            {
                break;
            }
        }

        return processed;
    }

    /// <summary>Listet alle deduplizierten Katalogeinträge für die kompakte Root-Darstellung.</summary>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die Katalogeinträge.</returns>
    public Task<IReadOnlyList<GitHubRepositoryCatalogEntry>> ListEntriesAsync(CancellationToken cancellationToken = default)
        => _store.ListCatalogEntriesAsync(cancellationToken);

    /// <summary>Zählt die historischen Webhook-Deliverys für die Backfill-Abschlussprüfung.</summary>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die Gesamtzeilenzahl.</returns>
    public Task<int> CountWebhookDeliveriesAsync(CancellationToken cancellationToken = default)
    {
        return _db.GitHubWebhookDeliveries.CountAsync(cancellationToken);
    }

    /// <summary>Analysiert die aktuellen App-Snapshots und löst eindeutige GitHub-Identitäten
    /// (<c>IssueUrl</c>, PR-URL, SCM-Ereignis-URL oder PR-<c>RepositoryId</c> im Format
    /// <c>owner/repo</c>) numerisch auf. Nur <c>github.com</c> wird berücksichtigt; ein lokaler
    /// reiner Anzeigename wird nicht geraten.</summary>
    /// <param name="instances">Die aktuellen Instanz-Sichten des Snapshot-Caches.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Die Anzahl eindeutiger, neu aufgelöster Kandidaten.</returns>
    public async Task<int> AnalyzeAppSnapshotsAsync(
        IReadOnlyList<InstanceSnapshotView> instances,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(instances);

        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var instance in instances)
        {
            var snapshot = instance.Snapshot;
            if (snapshot is null)
            {
                continue;
            }

            foreach (var workItem in snapshot.WorkItems)
            {
                AddUrlCandidate(candidates, workItem.IssueUrl);
                foreach (var pullRequest in workItem.PullRequests)
                {
                    AddUrlCandidate(candidates, pullRequest.Url);
                    if (!string.IsNullOrWhiteSpace(pullRequest.RepositoryId)
                        && pullRequest.RepositoryId.Contains('/'))
                    {
                        var parts = pullRequest.RepositoryId.Split('/', 2);
                        if (parts.Length == 2
                            && !string.IsNullOrWhiteSpace(parts[0])
                            && !string.IsNullOrWhiteSpace(parts[1]))
                        {
                            candidates.Add(parts[0].Trim() + "/" + parts[1].Trim());
                        }
                    }
                }
            }

            foreach (var scmEvent in snapshot.ScmEvents)
            {
                AddUrlCandidate(candidates, scmEvent.Url);
            }
        }

        // Katalog-Vorprüfung gebündelt in einem SELECT: Kandidaten, deren normalisierter
        // Name bereits positiv katalogisiert ist, werden nicht erneut extern aufgelöst.
        // Ohne diese Prüfung würde jede Root-/Meta-Abfrage nach Ablauf des 15-minütigen
        // Auflösungscache erneut serielle GitHub-Requests im Request-Pfad auslösen, obwohl
        // die numerische Identität längst bekannt ist. Die numerische Id entscheidet bei
        // Umbenennungen ohnehin allein; ein erkannter Namenswechsel entfernt den Eintrag
        // aus dieser Treffermenge und löst die Auflösung korrekt erneut aus.
        var candidatesByNormalizedName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            var parts = candidate.Split('/', 2);
            candidatesByNormalizedName.TryAdd(
                RepositoryStatisticsStore.NormalizeFullName(parts[0], parts[1]), candidate);
        }

        var knownEntries = await _store.ListCatalogEntriesByNormalizedFullNamesAsync(
            candidatesByNormalizedName.Keys.ToArray(), cancellationToken).ConfigureAwait(false);
        var knownNames = knownEntries
            .Select(e => e.FullNameNormalized)
            .ToHashSet(StringComparer.Ordinal);

        // Bereits katalogisierte Kandidaten erhalten das AppSnapshot-Quellenbit rein lokal
        // (kein externer Request): die numerische Id steht im Katalogeintrag, und die
        // Schreibdrossel des Upserts vermeidet Schreiblast ohne fachliche Änderung.
        var localSightings = new List<RepositoryCatalogUpsertItem>();
        foreach (var entry in knownEntries)
        {
            if (!candidatesByNormalizedName.TryGetValue(entry.FullNameNormalized, out var knownCandidate))
            {
                continue;
            }

            var knownParts = knownCandidate.Split('/', 2);
            localSightings.Add(new RepositoryCatalogUpsertItem(
                entry.RepositoryId,
                knownParts[0],
                knownParts[1],
                HtmlUrl: null,
                RepositoryCreatedUtc: null,
                RepositoryDiscoverySource.AppSnapshot,
                UpdateCanonicalMetadata: false));
        }

        if (localSightings.Count > 0)
        {
            await _store.UpsertCatalogEntriesAsync(localSightings, cancellationToken).ConfigureAwait(false);
        }

        var resolved = 0;
        var resolutions = 0;
        foreach (var pair in candidatesByNormalizedName)
        {
            if (knownNames.Contains(pair.Key))
            {
                continue;
            }

            // Begrenzte synchrone Auflösung je Aufruf: Während einer GitHub-/Netzwerkstörung
            // werden negative Ergebnisse bewusst nicht gecacht; ohne Obergrenze würde jede
            // Statusabfrage die volle serielle Kandidatenmenge erneut auflösen. Übrige
            // Kandidaten werden beim nächsten Aufruf nachgezogen — der Katalog ist kumulativ,
            // und keine Darstellung hängt von der sofortigen Auflösung aller Kandidaten ab.
            if (resolutions >= MaxSynchronousResolutionsPerInvocation)
            {
                break;
            }

            resolutions++;
            var parts = pair.Value.Split('/', 2);
            // App-Snapshots sind keine vertrauenswürdige Quelle für kanonische Metadaten.
            var id = await _resolver.ResolveAsync(
                parts[0], parts[1], RepositoryDiscoverySource.AppSnapshot,
                updateCanonicalMetadata: false, cancellationToken);
            if (id is not null)
            {
                resolved++;
            }
        }

        return resolved;
    }

    private static void AddUrlCandidate(HashSet<string> candidates, string? url)
    {
        var fullName = GitHubRepositoryObservationParser.TryParseFullNameFromUrl(url);
        if (fullName is not null)
        {
            candidates.Add(fullName);
        }
    }
}
