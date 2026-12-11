namespace Softwareschmiede.StatusServer.Statistics.Calculation;

/// <summary>Berechneter Monatswert der Issue-Aktivität eines Repositories.</summary>
public sealed class RepositoryStatisticsMonthlyCalculationPoint
{
    /// <summary>Monatsschlüssel im Format <c>yyyy-MM</c> des lokalen Kalendermonats.</summary>
    public string MonthKey { get; init; } = string.Empty;

    /// <summary>UTC-Zeitpunkt des lokalen Monatsbeginns.</summary>
    public DateTimeOffset MonthStartUtc { get; init; }

    /// <summary>UTC-Zeitpunkt des lokalen Monatsendes (letzter Zeitpunkt des Monats).</summary>
    public DateTimeOffset MonthEndUtc { get; init; }

    /// <summary>Anzahl der in diesem lokalen Monat neu erstellten Issues.</summary>
    public int NewIssuesCount { get; init; }

    /// <summary>Anzahl der in diesem lokalen Monat geschlossenen Issues.</summary>
    public int ClosedIssuesCount { get; init; }

    /// <summary>Offener Backlog am Ende des lokalen Monats
    /// (inklusive Issues vor dem Zwölfmonatsfenster).</summary>
    public int BacklogEnd { get; init; }

    /// <summary>Gibt an, ob dieser Monat der laufende, noch unvollständige Kalendermonat ist.</summary>
    public bool IsCurrentMonth { get; init; }
}
