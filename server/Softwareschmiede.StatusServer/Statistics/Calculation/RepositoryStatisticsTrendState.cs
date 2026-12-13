namespace Softwareschmiede.StatusServer.Statistics.Calculation;

/// <summary>Fachlicher Trendzustand des offenen Issue-Backlogs eines Repositories.</summary>
public enum RepositoryStatisticsTrendState
{
    /// <summary>Der Backlog wächst über die Vergleichsschwelle hinaus.</summary>
    Growing,

    /// <summary>Der Backlog schrumpft über die Vergleichsschwelle hinaus.</summary>
    Shrinking,

    /// <summary>Der Backlog bleibt innerhalb der Vergleichsschwelle stabil.</summary>
    Stable,

    /// <summary>Die rekonstruierbare Historie reicht für eine Tendenzaussage nicht aus.</summary>
    InsufficientHistory,
}
