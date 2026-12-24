namespace Softwareschmiede.StatusServer.Data;

/// <summary>Persistierte Monatszeile der Issue-Aktivität eines Repositories.</summary>
public sealed class GitHubRepositoryStatisticsMonthlyPoint
{
    /// <summary>Die numerische GitHub-Repository-Id (Teil des zusammengesetzten Primärschlüssels).</summary>
    public long RepositoryId { get; set; }

    /// <summary>Monatsschlüssel im Format <c>yyyy-MM</c> (Teil des zusammengesetzten Primärschlüssels).</summary>
    public string MonthKey { get; set; } = string.Empty;

    /// <summary>UTC-Zeitpunkt des lokalen Monatsbeginns.</summary>
    public DateTimeOffset MonthStartUtc { get; set; }

    /// <summary>UTC-Zeitpunkt des lokalen Monatsendes.</summary>
    public DateTimeOffset MonthEndUtc { get; set; }

    /// <summary>Anzahl der in diesem Monat neu erstellten Issues.</summary>
    public int NewIssuesCount { get; set; }

    /// <summary>Anzahl der in diesem Monat geschlossenen Issues.</summary>
    public int ClosedIssuesCount { get; set; }

    /// <summary>Offener Backlog am Ende des Monats.</summary>
    public int BacklogEnd { get; set; }
}
