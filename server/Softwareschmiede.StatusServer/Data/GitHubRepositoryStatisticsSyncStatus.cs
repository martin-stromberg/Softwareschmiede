namespace Softwareschmiede.StatusServer.Data;

/// <summary>Persistenter Status des Synchronisationslaufs eines Repositories.
/// Die SQLite-Tabelle ist die authoritative Queue; dieser Status ist fachlich maßgeblich.</summary>
public enum GitHubRepositoryStatisticsSyncStatus
{
    /// <summary>Der Lauf ist persistent eingereiht und wartet auf den Worker.</summary>
    Queued,

    /// <summary>Der Lauf wird unter einer atomaren Lease ausgeführt.</summary>
    Running,

    /// <summary>Der Lauf wartet wegen Rate-Limit oder Backoff auf einen erneuten Versuch.</summary>
    WaitingForRetry,

    /// <summary>Der letzte Lauf wurde erfolgreich abgeschlossen.</summary>
    Succeeded,

    /// <summary>Der Lauf ist terminal fehlgeschlagen und erfordert eine neue Anforderung.</summary>
    Failed,
}
