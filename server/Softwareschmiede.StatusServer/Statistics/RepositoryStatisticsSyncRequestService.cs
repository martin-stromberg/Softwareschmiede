using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Options;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Ergebnis einer fachlichen Sync-Anforderung.</summary>
public enum RepositoryStatisticsSyncRequestOutcome
{
    /// <summary>Ein neuer oder fortzusetzender Lauf wurde eingereiht.</summary>
    Enqueued,

    /// <summary>Ein Lauf ist bereits aktiv (Queued, gültig laufend oder wartend).</summary>
    AlreadyActive,

    /// <summary>Die numerische Id ist dem Katalog unbekannt oder ungültig.</summary>
    UnknownRepository,

    /// <summary><c>NextRetryUtc</c> liegt noch in der Zukunft; kein neuer Lauf und kein GitHub-Request.</summary>
    RetryPending,
}

/// <summary>Ergebnisdetails einer Sync-Anforderung.</summary>
/// <param name="Outcome">Das fachliche Ergebnis.</param>
/// <param name="NextRetryUtc">Der früheste erneut versuchbare Zeitpunkt, sofern relevant.</param>
public sealed record RepositoryStatisticsSyncRequestResult(
    RepositoryStatisticsSyncRequestOutcome Outcome,
    DateTimeOffset? NextRetryUtc);

/// <summary>Fachliche Anforderung der Repository-Statistik-Synchronisation aus Route,
/// Catch-up oder Recovery. Der Statuswechsel auf <c>Queued</c> erfolgt atomar in SQLite;
/// der Channel-Wake-up ist nur ein best-effort Hinweis.</summary>
public sealed class RepositoryStatisticsSyncRequestService
{
    private readonly RepositoryStatisticsStore _store;
    private readonly RepositoryStatisticsSyncQueue _queue;
    private readonly RepositoryStatisticsOptions _options;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Anforderungsdienst.</summary>
    /// <param name="store">Der Statistikspeicher.</param>
    /// <param name="queue">Die Wake-up-Queue.</param>
    /// <param name="options">Die Statistikoptionen.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public RepositoryStatisticsSyncRequestService(
        RepositoryStatisticsStore store,
        RepositoryStatisticsSyncQueue queue,
        IOptions<RepositoryStatisticsOptions> options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _store = store;
        _queue = queue;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <summary>Fordert eine Synchronisation fachlich an.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="force">Gibt an, ob die Frischeprüfung umgangen wird (manueller Refresh).</param>
    /// <param name="reason">Der fachliche Grund (z. B. <c>page</c>, <c>manual</c>, <c>catch-up</c>).</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Das Ergebnis der Anforderung.</returns>
    public async Task<RepositoryStatisticsSyncRequestResult> RequestAsync(
        long repositoryId,
        bool force,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        var catalogEntry = await _store.FindCatalogEntryAsync(repositoryId, cancellationToken).ConfigureAwait(false);
        if (catalogEntry is null)
        {
            return new RepositoryStatisticsSyncRequestResult(RepositoryStatisticsSyncRequestOutcome.UnknownRepository, null);
        }

        // Begrenzte Wiederholungsschleife: jeder Durchlauf liest den Zustand frisch und
        // versucht den Übergang atomar per bedingtem UPDATE bzw. INSERT OR IGNORE. Verliert
        // das Rennen gegen eine parallele Worker-Lease oder eine konkurrierende Anforderung,
        // wird der Zustand erneut gelesen — niemals wird ein zuvor gelesener Snapshot
        // nicht-atomar über eine gewonnene Lease geschrieben.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var now = _timeProvider.GetUtcNow();
            var state = await _store.FindSyncStateAsync(repositoryId, cancellationToken).ConfigureAwait(false);

            // Kein GitHub-Request und kein neuer Lauf vor dem persistierten Wiederanlaufzeitpunkt.
            if (state?.NextRetryUtc is { } nextRetry && nextRetry > now)
            {
                return new RepositoryStatisticsSyncRequestResult(
                    RepositoryStatisticsSyncRequestOutcome.RetryPending, nextRetry);
            }

            if (state is not null)
            {
                var leaseActive = state.Status == GitHubRepositoryStatisticsSyncStatus.Running
                    && state.LeaseUntilUtc is { } leaseUntil
                    && leaseUntil > now;
                if (state.Status == GitHubRepositoryStatisticsSyncStatus.Queued
                    || leaseActive
                    || state.Status == GitHubRepositoryStatisticsSyncStatus.WaitingForRetry)
                {
                    return new RepositoryStatisticsSyncRequestResult(
                        RepositoryStatisticsSyncRequestOutcome.AlreadyActive, state.NextRetryUtc);
                }
            }

            // Frischeprüfung am fachlichen Datenstand: DataThroughUtc des Snapshots,
            // hilfsweise WatermarkUtc — nicht der Abschlusszeitpunkt des Laufs, damit ein
            // lange unterbrochener und erst spät abgeschlossener Scan nicht fälschlich frisch gilt.
            if (!force && state?.LastSuccessUtc is not null && !IsResumable(state))
            {
                var snapshot = await _store.FindSnapshotAsync(repositoryId, cancellationToken).ConfigureAwait(false);
                var freshnessBasis = snapshot?.DataThroughUtc ?? state.WatermarkUtc;
                if (freshnessBasis is { } basis
                    && basis >= now - TimeSpan.FromMinutes(Math.Max(1, _options.FreshnessMinutes)))
                {
                    return new RepositoryStatisticsSyncRequestResult(
                        RepositoryStatisticsSyncRequestOutcome.AlreadyActive, null);
                }
            }

            if (state is null)
            {
                // Neuer Zustand: ohne Watermark immer ein Full-Scan. INSERT OR IGNORE
                // entscheidet atomar; verliert ein paralleler Insert, wird erneut gelesen.
                var inserted = await _store.TryInsertQueuedStateAsync(
                    repositoryId, GitHubRepositoryStatisticsScanKind.Full, cancellationToken).ConfigureAwait(false);
                if (inserted)
                {
                    // Der Wake-up ist nur ein Hinweis; authoritative ist der persistierte Status.
                    _queue.WakeUp(repositoryId);
                    return new RepositoryStatisticsSyncRequestResult(RepositoryStatisticsSyncRequestOutcome.Enqueued, null);
                }

                continue;
            }

            // Fortsetzungsentscheidung: ein unterbrochener Scan behält Scanart, Zeitgrenzen,
            // Fortschrittszähler und Credential-Identität. Ein erneut angeforderter, zuvor
            // terminal gescheiterter Scan setzt nur den Fehlerzähler zurück — die Fortschrittsmarken
            // bleiben als Wiederaufnahmegrundlage erhalten.
            var resumable = IsResumable(state);
            var scanKind = GitHubRepositoryStatisticsScanKind.Full;
            if (!resumable)
            {
                var fullDue = state.LastFullScanUtc is null
                    || state.LastFullScanUtc < now - TimeSpan.FromHours(Math.Max(1, _options.FullReconciliationIntervalHours));
                scanKind = state.WatermarkUtc is null || fullDue
                    ? GitHubRepositoryStatisticsScanKind.Full
                    : GitHubRepositoryStatisticsScanKind.Incremental;
            }

            var enqueued = await _store.TryEnqueueScanAsync(
                repositoryId, resetScanWindow: !resumable, scanKind, cancellationToken).ConfigureAwait(false);
            if (enqueued)
            {
                _queue.WakeUp(repositoryId);
                return new RepositoryStatisticsSyncRequestResult(RepositoryStatisticsSyncRequestOutcome.Enqueued, null);
            }

            // Das bedingte UPDATE hat verloren: eine parallele Lease oder Einreihung
            // gewann zwischen Lesen und Schreiben — der Zustand wird erneut gelesen.
        }

        // Konservativer Fallback nach wiederholt verlorenen Rennen: es ist sehr
        // wahrscheinlich bereits ein Lauf aktiv; nichts weiter einreihen.
        return new RepositoryStatisticsSyncRequestResult(RepositoryStatisticsSyncRequestOutcome.AlreadyActive, null);
    }

    private static bool IsResumable(GitHubRepositoryStatisticsSyncState state)
        => state.ScanStartedUtc is not null
            && (state.LastSuccessUtc is null || state.LastSuccessUtc < state.ScanStartedUtc);
}
