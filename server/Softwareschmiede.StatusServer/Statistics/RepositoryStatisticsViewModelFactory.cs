using Microsoft.Extensions.Options;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Endpoints;
using Softwareschmiede.StatusServer.Options;
using Softwareschmiede.StatusServer.Statistics.Calculation;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Kombiniert EF-Zustand (Katalog, Sync-State, Snapshot, Monats-/Backlog-Zeilen)
/// und die injizierbare Zeitquelle zum read-only <see cref="RepositoryStatisticsPageViewModel"/> —
/// ohne HTML und ohne GitHub-Zugriff.</summary>
public sealed class RepositoryStatisticsViewModelFactory
{
    private readonly RepositoryStatisticsStore _store;
    private readonly RepositoryStatisticsOptions _options;
    private readonly StatusServerOptions _statusServerOptions;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt die Factory.</summary>
    /// <param name="store">Der Statistikspeicher.</param>
    /// <param name="options">Die Statistikoptionen.</param>
    /// <param name="statusServerOptions">Die Serveroptionen für das Meta-Refresh-Intervall.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public RepositoryStatisticsViewModelFactory(
        RepositoryStatisticsStore store,
        IOptions<RepositoryStatisticsOptions> options,
        IOptions<StatusServerOptions> statusServerOptions,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(statusServerOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _store = store;
        _options = options.Value;
        _statusServerOptions = statusServerOptions.Value;
        _timeProvider = timeProvider;
    }

    /// <summary>Baut das ViewModel eines Repositories.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id.</param>
    /// <param name="statusMessageKey">Optionaler Meldungsschlüssel aus dem PRG-Redirect.</param>
    /// <param name="cancellationToken">Das Abbruchtoken.</param>
    /// <returns>Das ViewModel oder <c>null</c>, wenn die Id dem Katalog unbekannt ist.</returns>
    public async Task<RepositoryStatisticsPageViewModel?> BuildAsync(
        long repositoryId,
        string? statusMessageKey,
        CancellationToken cancellationToken = default)
    {
        var entry = await _store.FindCatalogEntryAsync(repositoryId, cancellationToken).ConfigureAwait(false);
        if (entry is null)
        {
            return null;
        }

        var now = _timeProvider.GetUtcNow();
        var state = await _store.FindSyncStateAsync(repositoryId, cancellationToken).ConfigureAwait(false);
        var snapshot = await _store.FindSnapshotAsync(repositoryId, cancellationToken).ConfigureAwait(false);
        var monthlyPoints = await _store.ListMonthlyPointsAsync(repositoryId, cancellationToken).ConfigureAwait(false);
        var backlogPoints = await _store.ListBacklogPointsAsync(repositoryId, cancellationToken).ConfigureAwait(false);

        RepositoryStatisticsSnapshotViewModel? snapshotModel = null;
        if (snapshot is not null)
        {
            // Veraltung am fachlichen Datenstand statt am Rechenzeitpunkt: ein lange
            // unterbrochener Scan mit altem Datenstand gilt auch dann als veraltet,
            // wenn er erst kürzlich abgeschlossen wurde.
            var isStale = snapshot.DataThroughUtc < now - TimeSpan.FromMinutes(Math.Max(1, _options.FreshnessMinutes));
            snapshotModel = new RepositoryStatisticsSnapshotViewModel(
                snapshot.ComputedUtc,
                snapshot.DataThroughUtc,
                isStale,
                snapshot.OpenIssuesCount,
                snapshot.ClosedIssuesCount,
                snapshot.AverageResolutionTicks is { } avg ? TimeSpan.FromTicks(avg) : null,
                snapshot.MedianResolutionTicks is { } med ? TimeSpan.FromTicks(med) : null,
                snapshot.Age0To7Count,
                snapshot.Age8To30Count,
                snapshot.Age31To90Count,
                snapshot.AgeOver90Count,
                snapshot.TrendState,
                snapshot.TrendDelta,
                snapshot.TrendThreshold,
                snapshot.TrendUsesShortHistory,
                snapshot.HistoryDays,
                monthlyPoints.Select(p => new RepositoryStatisticsMonthlyCalculationPoint
                {
                    MonthKey = p.MonthKey,
                    MonthStartUtc = p.MonthStartUtc,
                    MonthEndUtc = p.MonthEndUtc,
                    NewIssuesCount = p.NewIssuesCount,
                    ClosedIssuesCount = p.ClosedIssuesCount,
                    BacklogEnd = p.BacklogEnd,
                    IsCurrentMonth = monthlyPoints.Count > 0 && p.MonthKey == monthlyPoints[^1].MonthKey,
                }).ToList(),
                backlogPoints.Select(p => new RepositoryStatisticsBacklogCalculationPoint
                {
                    DateKey = p.DateKey,
                    BacklogEnd = p.BacklogEnd,
                }).ToList());
        }

        var scanActive = state is not null && (
            state.Status == GitHubRepositoryStatisticsSyncStatus.Queued
            || state.Status == GitHubRepositoryStatisticsSyncStatus.Running
            || (state.Status == GitHubRepositoryStatisticsSyncStatus.WaitingForRetry
                && state.NextRetryUtc is { } retry && retry <= now));

        // Meta-Refresh ohne JavaScript: wiederholend während Queued/Running/fälligem
        // WaitingForRetry; einmalig zum frühesten Wiederanlaufzeitpunkt bei noch nicht
        // fälligem Retry; kein automatischer Refresh nach Succeeded/Failed.
        var refreshSeconds = Math.Max(1, _statusServerOptions.Page.RefreshSeconds);
        int? metaRefreshSeconds = null;
        if (scanActive)
        {
            metaRefreshSeconds = refreshSeconds;
        }
        else if (state?.Status == GitHubRepositoryStatisticsSyncStatus.WaitingForRetry
            && state.NextRetryUtc is { } pendingRetry
            && pendingRetry > now)
        {
            metaRefreshSeconds = Math.Max(refreshSeconds, (int)Math.Ceiling((pendingRetry - now).TotalSeconds) + 1);
        }

        return new RepositoryStatisticsPageViewModel(
            entry.RepositoryId,
            entry.FullName,
            entry.HtmlUrl,
            BuildSourceLabels(entry.Sources),
            entry.LastSeenUtc,
            state?.Status.ToString(),
            state?.Stage,
            scanActive,
            state?.ScanStartedUtc,
            state?.ProcessedPages ?? 0,
            state?.ProcessedIssueCount ?? 0,
            state?.SkippedPullRequestCount ?? 0,
            state?.DeletionCandidateCount ?? 0,
            state?.DeletionVerifiedCount ?? 0,
            state?.NextRetryUtc,
            state?.LastError,
            state?.LastErrorUtc,
            state?.LastSuccessUtc,
            snapshotModel,
            ResolveStatusMessage(statusMessageKey, state, now),
            statusMessageKey,
            metaRefreshSeconds)
        {
            StatusMessageSeverity = ResolveStatusMessageSeverity(statusMessageKey),
        };
    }

    private static string? ResolveStatusMessage(string? key, GitHubRepositoryStatisticsSyncState? state, DateTimeOffset now)
    {
        // PRG-Meldungen sind Einmal-Rückmeldungen zum Zeitpunkt des Klicks. Sie werden
        // zusätzlich zum Query-freien Meta-Refresh zustandsabhängig unterdrückt, damit
        // eine veraltete Erfolgs-, Informations- oder Blockademeldung nicht über den
        // Abschluss bzw. Wiederanlauf der Aktualisierung hinaus sichtbar bleibt.
        if (key == StatusMessages.StatisticsRefreshQueued
            && state?.Status is not GitHubRepositoryStatisticsSyncStatus.Queued)
        {
            return null;
        }

        if (key == StatusMessages.StatisticsRefreshAlreadyActive
            && state?.Status is not GitHubRepositoryStatisticsSyncStatus.Queued
                and not GitHubRepositoryStatisticsSyncStatus.Running
                and not GitHubRepositoryStatisticsSyncStatus.WaitingForRetry)
        {
            return null;
        }

        if (key == StatusMessages.StatisticsRefreshNotBefore)
        {
            if (state?.NextRetryUtc is not { } nextRetry || nextRetry <= now)
            {
                return null;
            }

            // Der konkrete, noch zukünftige Wiederanlaufzeitpunkt wird direkt in der Meldung genannt.
            var local = TimeZoneInfo.ConvertTime(nextRetry, TimeZoneInfo.Local);
            return "Eine Aktualisierung ist frühestens um " + local.ToString("HH:mm:ss") + " Uhr möglich.";
        }

        return StatusMessages.Resolve(key);
    }

    private static string? ResolveStatusMessageSeverity(string? key)
        => key switch
        {
            StatusMessages.StatisticsRefreshQueued => "success",
            StatusMessages.StatisticsRefreshAlreadyActive => "info",
            StatusMessages.StatisticsRefreshNotBefore => "warning",
            null => null,
            _ => "info",
        };

    /// <summary>Lesbare historische Erkennungsquellen des kumulativen Katalogeintrags.</summary>
    private static IReadOnlyList<string> BuildSourceLabels(int sources)
    {
        var labels = new List<string>();
        var flags = (RepositoryDiscoverySource)sources;
        if (flags.HasFlag(RepositoryDiscoverySource.Configured))
        {
            labels.Add("Konfiguration");
        }

        if (flags.HasFlag(RepositoryDiscoverySource.AutoDiscovered))
        {
            labels.Add("Automatische Erkennung");
        }

        if (flags.HasFlag(RepositoryDiscoverySource.AppInstallation))
        {
            labels.Add("App-Installation");
        }

        if (flags.HasFlag(RepositoryDiscoverySource.Webhook))
        {
            labels.Add("Webhook");
        }

        if (flags.HasFlag(RepositoryDiscoverySource.ScmEvent))
        {
            labels.Add("SCM-Ereignis");
        }

        if (flags.HasFlag(RepositoryDiscoverySource.AppSnapshot))
        {
            labels.Add("App-Snapshot");
        }

        return labels;
    }
}
