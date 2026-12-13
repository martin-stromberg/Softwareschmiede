namespace Softwareschmiede.StatusServer.Statistics.Calculation;

/// <summary>Vollständiges, deterministisches Ergebnis der Repository-Statistikberechnung.</summary>
public sealed class RepositoryStatisticsCalculationResult
{
    /// <summary>Anzahl der aktuell offenen echten Issues.</summary>
    public int OpenIssuesCount { get; init; }

    /// <summary>Anzahl der geschlossenen echten Issues.</summary>
    public int ClosedIssuesCount { get; init; }

    /// <summary>Durchschnittliche Bearbeitungszeit geschlossener Issues in Ticks,
    /// sofern mindestens eine gültige Bearbeitungszeit vorliegt.</summary>
    public long? AverageResolutionTicks { get; init; }

    /// <summary>Median der Bearbeitungszeiten geschlossener Issues in Ticks,
    /// sofern mindestens eine gültige Bearbeitungszeit vorliegt.</summary>
    public long? MedianResolutionTicks { get; init; }

    /// <summary>Anzahl offener Issues mit einem Alter von 0 bis 7 vollständigen Tagen.</summary>
    public int Age0To7Count { get; init; }

    /// <summary>Anzahl offener Issues mit einem Alter von 8 bis 30 vollständigen Tagen.</summary>
    public int Age8To30Count { get; init; }

    /// <summary>Anzahl offener Issues mit einem Alter von 31 bis 90 vollständigen Tagen.</summary>
    public int Age31To90Count { get; init; }

    /// <summary>Anzahl offener Issues mit einem Alter von mehr als 90 vollständigen Tagen.</summary>
    public int AgeOver90Count { get; init; }

    /// <summary>Fachlicher Trendzustand des offenen Backlogs.</summary>
    public RepositoryStatisticsTrendState TrendState { get; init; }

    /// <summary>Differenz des Backlogs gegenüber dem Vergleichszeitpunkt,
    /// sofern eine Tendenz berechnet werden konnte.</summary>
    public int? TrendDelta { get; init; }

    /// <summary>Angewandte Vergleichsschwelle des Trends,
    /// sofern eine Tendenz berechnet werden konnte.</summary>
    public int? TrendThreshold { get; init; }

    /// <summary>Gibt an, ob der Trend wegen einer Historie zwischen 7 und 30 Tagen
    /// auf einem verkürzten Vergleichszeitraum beruht.</summary>
    public bool TrendUsesShortHistory { get; init; }

    /// <summary>Anzahl rekonstruierbarer Historientage des Repositories.</summary>
    public int HistoryDays { get; init; }

    /// <summary>Zwölf Monatszeilen in chronologischer Reihenfolge
    /// (ältester Monat zuerst, laufender Monat zuletzt).</summary>
    public IReadOnlyList<RepositoryStatisticsMonthlyCalculationPoint> MonthlyPoints { get; init; }
        = Array.Empty<RepositoryStatisticsMonthlyCalculationPoint>();

    /// <summary>Tägliche Backlog-Stützstellen vom Beginn des Zwölfmonatsfensters bis heute.</summary>
    public IReadOnlyList<RepositoryStatisticsBacklogCalculationPoint> BacklogPoints { get; init; }
        = Array.Empty<RepositoryStatisticsBacklogCalculationPoint>();
}
