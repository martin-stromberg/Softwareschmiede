namespace Softwareschmiede.StatusServer.Data;

/// <summary>Art eines Statistik-Scans.</summary>
public enum GitHubRepositoryStatisticsScanKind
{
    /// <summary>Vollständiger Scan ohne <c>since</c>-Filter, sortiert nach Erstellungszeitpunkt.</summary>
    Full,

    /// <summary>Inkrementeller Scan mit <c>since</c>-Filter, sortiert nach Aktualisierungszeitpunkt.</summary>
    Incremental,
}
