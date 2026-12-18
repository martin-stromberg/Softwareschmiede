namespace Softwareschmiede.StatusServer.Data;

/// <summary>Lokal persistierte Stammdaten eines echten GitHub-Issues (kein Pull Request).
/// Titel, Bodies und Kommentare werden bewusst nicht gespeichert, weil die Statistik
/// sie nicht benötigt und unnötig persistierte Fremdinhalte vermieden werden.</summary>
public sealed class GitHubRepositoryIssue
{
    /// <summary>Die numerische GitHub-Repository-Id (Teil des zusammengesetzten Primärschlüssels).</summary>
    public long RepositoryId { get; set; }

    /// <summary>Die Issue-Nummer innerhalb des Repositories (Teil des zusammengesetzten Primärschlüssels).</summary>
    public long Number { get; set; }

    /// <summary>Die globale numerische GitHub-Issue-Id.</summary>
    public long IssueId { get; set; }

    /// <summary>Normalisierter GitHub-Zustand (<c>open</c>/<c>closed</c>).</summary>
    public string State { get; set; } = string.Empty;

    /// <summary>Erstellungszeitpunkt des Issues (UTC).</summary>
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Letzter Aktualisierungszeitpunkt des Issues bei GitHub (UTC).</summary>
    public DateTimeOffset UpdatedUtc { get; set; }

    /// <summary>Schließzeitpunkt des Issues (UTC), sofern geschlossen.</summary>
    public DateTimeOffset? ClosedUtc { get; set; }

    /// <summary>Zeitpunkt, an dem der Server dieses Issue erstmals gesehen hat.</summary>
    public DateTimeOffset FirstSeenUtc { get; set; }

    /// <summary>Zeitpunkt, an dem der Server dieses Issue zuletzt in einer Scanseite gesehen hat.</summary>
    public DateTimeOffset LastSeenUtc { get; set; }
}
