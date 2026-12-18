namespace Softwareschmiede.StatusServer.Data;

/// <summary>Ereigniszeile zu einem Issue (<c>opened</c>/<c>closed</c>/<c>reopened</c>).
/// Version 1 schreibt idempotent nur aus Stammdaten ableitbare Beobachtungen mit
/// <see cref="IsReconstructed"/> = <c>true</c>; die Tabelle erlaubt später echte
/// Webhook-Ereignisse ohne Neuentwurf.</summary>
public sealed class GitHubRepositoryIssueEvent
{
    /// <summary>Eindeutige serverseitige Ereignis-Id.</summary>
    public Guid Id { get; set; }

    /// <summary>Die numerische GitHub-Repository-Id des zugehörigen Issues.</summary>
    public long RepositoryId { get; set; }

    /// <summary>Die Issue-Nummer innerhalb des Repositories.</summary>
    public long IssueNumber { get; set; }

    /// <summary>Ereignistyp (<c>opened</c>/<c>closed</c>/<c>reopened</c>).</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Fachlicher Zeitpunkt des Ereignisses (UTC).</summary>
    public DateTimeOffset OccurredUtc { get; set; }

    /// <summary>Herkunft des Ereignisses (<c>rest-sync</c>/<c>webhook</c>).</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Gibt an, ob das Ereignis aus aktuellen Stammdaten rekonstruiert wurde
    /// (<c>true</c>) oder ein echtes beobachtetes Ereignis darstellt (<c>false</c>).</summary>
    public bool IsReconstructed { get; set; }
}
