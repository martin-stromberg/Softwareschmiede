namespace Softwareschmiede.StatusServer.Statistics.Calculation;

/// <summary>Tägliche End-of-Day-Stützstelle des offenen Issue-Backlogs in lokaler Serverzeit.</summary>
public sealed class RepositoryStatisticsBacklogCalculationPoint
{
    /// <summary>Datumsschlüssel im Format <c>yyyy-MM-dd</c> des lokalen Kalendertags.</summary>
    public string DateKey { get; init; } = string.Empty;

    /// <summary>Offener Backlog am Ende des lokalen Kalendertags.</summary>
    public int BacklogEnd { get; init; }
}
