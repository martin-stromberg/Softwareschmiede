namespace Softwareschmiede.StatusServer.Data;

/// <summary>Persistenter Fortschritt der API-Reconciliation eines Repositories.
/// Der Checkpoint gehört bewusst zur Kombination aus Anbindung, Installation und
/// numerischer Repository-Id, damit überlappende Installationen getrennt und
/// namensbasierte Verwechslungen vermieden werden.</summary>
public sealed class GitHubReconciliationCheckpoint
{
    /// <summary>Eindeutige serverseitige Datensatz-Id.</summary>
    public Guid Id { get; set; }

    /// <summary>Serverseitige Id der GitHub-App-Anbindung.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>Die numerische GitHub-Installations-Id.</summary>
    public long InstallationId { get; set; }

    /// <summary>Die numerische GitHub-Repository-Id.</summary>
    public long RepositoryId { get; set; }

    /// <summary>Startzeitpunkt des letzten vollständig erfolgreichen Scans.
    /// Aktivität vor diesem Zeitpunkt wurde vollständig geprüft bzw. liegt vor
    /// der ersten serverseitigen Erkennung der Repository-Zuordnung.</summary>
    public DateTimeOffset LastScanUtc { get; set; }

    /// <summary>Erster persistenter Fortschrittsdatensatz dieses Repositories.</summary>
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Letzte Aktualisierung des Fortschrittsdatensatzes.</summary>
    public DateTimeOffset UpdatedUtc { get; set; }
}
