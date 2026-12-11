namespace Softwareschmiede.StatusServer.Statistics.Calculation;

/// <summary>Reiner, persistenz- und transportunabhängiger Eingabedatensatz eines
/// einzelnen echten GitHub-Issues (kein Pull Request) für die Statistikberechnung.</summary>
public sealed class RepositoryIssueCalculationInput
{
    /// <summary>Die numerische Issue-Nummer innerhalb des Repositories.</summary>
    public long Number { get; init; }

    /// <summary>Normalisierter GitHub-Zustand (<c>open</c>/<c>closed</c>, kleingeschrieben).</summary>
    public string State { get; init; } = string.Empty;

    /// <summary>Erstellungszeitpunkt des Issues (UTC).</summary>
    public DateTimeOffset CreatedUtc { get; init; }

    /// <summary>Schließzeitpunkt des Issues (UTC), sofern geschlossen.</summary>
    public DateTimeOffset? ClosedUtc { get; init; }
}
