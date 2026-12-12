using Softwareschmiede.StatusServer.Statistics.Calculation;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Read-only ViewModel der Repository-Statistikseite. Kombiniert Repository-Metadaten,
/// historische Erkennungsquellen, Sync-/Fortschrittszustand inklusive Retry-Zeitpunkt,
/// Datenstand/Freshness, Kennzahlen, Trend, Monatsreihe, Altersverteilung und
/// Zeitzonenbeschreibung — ohne HTML.</summary>
public sealed record RepositoryStatisticsPageViewModel(
    long RepositoryId,
    string FullName,
    string? HtmlUrl,
    IReadOnlyList<string> SourceLabels,
    DateTimeOffset? LastSeenUtc,
    string? SyncStatus,
    string? Stage,
    bool ScanActive,
    DateTimeOffset? ScanStartedUtc,
    int ProcessedPages,
    int ProcessedIssueCount,
    int SkippedPullRequestCount,
    int DeletionCandidateCount,
    int DeletionVerifiedCount,
    DateTimeOffset? NextRetryUtc,
    string? LastError,
    DateTimeOffset? LastErrorUtc,
    DateTimeOffset? LastSuccessUtc,
    RepositoryStatisticsSnapshotViewModel? Snapshot,
    string? StatusMessage,
    string? StatusMessageKey,
    int? MetaRefreshSeconds = null)
{
    /// <summary>Semantische Art der Statusmeldung (<c>success</c>, <c>info</c>,
    /// <c>warning</c> oder <c>error</c>); <c>null</c> bedeutet neutrale Erfolgsdarstellung
    /// aus Gründen der Kompatibilität bestehender Aufrufer.</summary>
    public string? StatusMessageSeverity { get; init; }
}

/// <summary>Die berechneten Statistikdaten eines erfolgreichen Stands.</summary>
public sealed record RepositoryStatisticsSnapshotViewModel(
    DateTimeOffset ComputedUtc,
    DateTimeOffset DataThroughUtc,
    bool IsStale,
    int OpenIssuesCount,
    int ClosedIssuesCount,
    TimeSpan? AverageResolutionTime,
    TimeSpan? MedianResolutionTime,
    int Age0To7Count,
    int Age8To30Count,
    int Age31To90Count,
    int AgeOver90Count,
    RepositoryStatisticsTrendState TrendState,
    int? TrendDelta,
    int? TrendThreshold,
    bool TrendUsesShortHistory,
    int HistoryDays,
    IReadOnlyList<RepositoryStatisticsMonthlyCalculationPoint> MonthlyPoints,
    IReadOnlyList<RepositoryStatisticsBacklogCalculationPoint> BacklogPoints);
