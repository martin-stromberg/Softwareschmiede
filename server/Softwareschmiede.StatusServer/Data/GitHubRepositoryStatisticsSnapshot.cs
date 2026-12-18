using Softwareschmiede.StatusServer.Statistics.Calculation;

namespace Softwareschmiede.StatusServer.Data;

/// <summary>Vorberechneter Statistik-Snapshot eines Repositories.
/// Wird ausschließlich in der erfolgreichen Abschlusstransaktion eines Scans ersetzt.</summary>
public sealed class GitHubRepositoryStatisticsSnapshot
{
    /// <summary>Die numerische GitHub-Repository-Id (Primärschlüssel und Fremdschlüssel zum Katalog).</summary>
    public long RepositoryId { get; set; }

    /// <summary>Anzahl der aktuell offenen echten Issues.</summary>
    public int OpenIssuesCount { get; set; }

    /// <summary>Anzahl der geschlossenen echten Issues.</summary>
    public int ClosedIssuesCount { get; set; }

    /// <summary>Durchschnittliche Bearbeitungszeit in Ticks, sofern berechenbar.</summary>
    public long? AverageResolutionTicks { get; set; }

    /// <summary>Median der Bearbeitungszeiten in Ticks, sofern berechenbar.</summary>
    public long? MedianResolutionTicks { get; set; }

    /// <summary>Anzahl offener Issues mit einem Alter von 0 bis 7 Tagen.</summary>
    public int Age0To7Count { get; set; }

    /// <summary>Anzahl offener Issues mit einem Alter von 8 bis 30 Tagen.</summary>
    public int Age8To30Count { get; set; }

    /// <summary>Anzahl offener Issues mit einem Alter von 31 bis 90 Tagen.</summary>
    public int Age31To90Count { get; set; }

    /// <summary>Anzahl offener Issues mit einem Alter von mehr als 90 Tagen.</summary>
    public int AgeOver90Count { get; set; }

    /// <summary>Fachlicher Trendzustand des offenen Backlogs.</summary>
    public RepositoryStatisticsTrendState TrendState { get; set; }

    /// <summary>Differenz des Backlogs gegenüber dem Vergleichszeitpunkt, sofern berechenbar.</summary>
    public int? TrendDelta { get; set; }

    /// <summary>Angewandte Vergleichsschwelle des Trends, sofern berechenbar.</summary>
    public int? TrendThreshold { get; set; }

    /// <summary>Gibt an, ob der Trend auf einem verkürzten Vergleichszeitraum beruht.</summary>
    public bool TrendUsesShortHistory { get; set; }

    /// <summary>Anzahl rekonstruierbarer Historientage des Repositories.</summary>
    public int HistoryDays { get; set; }

    /// <summary>Zeitpunkt der Berechnung (UTC).</summary>
    public DateTimeOffset ComputedUtc { get; set; }

    /// <summary>Fachliche Obergrenze, bis zu der der Datenstand vollständig abgedeckt ist.</summary>
    public DateTimeOffset DataThroughUtc { get; set; }
}
