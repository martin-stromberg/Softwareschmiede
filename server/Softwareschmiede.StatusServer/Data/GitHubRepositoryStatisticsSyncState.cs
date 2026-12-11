namespace Softwareschmiede.StatusServer.Data;

/// <summary>Persistenter Synchronisationszustand und Fortschritt der Issue-Statistik
/// eines Repositories. Diese Tabelle ist die authoritative Sync-Queue; Statuswechsel
/// und Leases erfolgen atomar. Es wird niemals Tokenmaterial gespeichert.</summary>
public sealed class GitHubRepositoryStatisticsSyncState
{
    /// <summary>Die numerische GitHub-Repository-Id (Primärschlüssel und Fremdschlüssel zum Katalog).</summary>
    public long RepositoryId { get; set; }

    /// <summary>Aktueller fachlicher Status des Laufs.</summary>
    public GitHubRepositoryStatisticsSyncStatus Status { get; set; }

    /// <summary>Aktuelle fachliche Bearbeitungsstufe des Laufs
    /// (<c>Metadaten</c>/<c>Issues</c>/<c>Loeschpruefung</c>/<c>Berechnung</c>), sofern begonnen.</summary>
    public string? Stage { get; set; }

    /// <summary>Art des aktuellen Scans.</summary>
    public GitHubRepositoryStatisticsScanKind ScanKind { get; set; }

    /// <summary>Startzeitpunkt des Scans in Serverzeit; bleibt über alle Fortsetzungen unverändert.</summary>
    public DateTimeOffset? ScanStartedUtc { get; set; }

    /// <summary>Untergrenze des Scanfensters (<c>since</c>) bei inkrementellen Scans.</summary>
    public DateTimeOffset? ScanSinceUtc { get; set; }

    /// <summary>Feste, sekundengenau normalisierte Obergrenze des Scanfensters.</summary>
    public DateTimeOffset? ScanThroughUtc { get; set; }

    /// <summary>Zuletzt angefragte Seitennummer (nur Hinweis/Diagnose,
    /// keine verlässliche Fortsetzungsmarke).</summary>
    public int NextPage { get; set; }

    /// <summary>Persistierter Sortierungs-Anker der zuletzt committed Seite:
    /// bei <c>Full</c> der <c>created_at</c>-Schlüssel, bei <c>Incremental</c> der
    /// <c>updated_at</c>-Schlüssel des letzten Rohdatensatzes vor dem PR-Filter.</summary>
    public DateTimeOffset? ResumeAnchorUtc { get; set; }

    /// <summary>Anzahl vollständig verarbeiteter Scanseiten.</summary>
    public int ProcessedPages { get; set; }

    /// <summary>Anzahl verarbeiteter echter Issues.</summary>
    public int ProcessedIssueCount { get; set; }

    /// <summary>Anzahl übersprungener Pull-Request-Einträge innerhalb des Scanfensters.</summary>
    public int SkippedPullRequestCount { get; set; }

    /// <summary>Anzahl ermittelter Löschkandidaten des aktuellen Full-Scans.</summary>
    public int DeletionCandidateCount { get; set; }

    /// <summary>Anzahl bereits direkt verifizierter Löschkandidaten.</summary>
    public int DeletionVerifiedCount { get; set; }

    /// <summary>Fachliche Watermark: Obergrenze des letzten erfolgreich abgeschlossenen Scanfensters.</summary>
    public DateTimeOffset? WatermarkUtc { get; set; }

    /// <summary>Abschlusszeitpunkt des letzten erfolgreichen Full-Scans.</summary>
    public DateTimeOffset? LastFullScanUtc { get; set; }

    /// <summary>Abschlusszeitpunkt des letzten erfolgreichen Laufs.</summary>
    public DateTimeOffset? LastSuccessUtc { get; set; }

    /// <summary>Zeitpunkt des letzten Ausführungsversuchs.</summary>
    public DateTimeOffset? LastAttemptUtc { get; set; }

    /// <summary>Zeitpunkt des letzten Fehlers.</summary>
    public DateTimeOffset? LastErrorUtc { get; set; }

    /// <summary>Frühester Zeitpunkt eines erneuten Versuchs (Rate-Limit/Backoff).</summary>
    public DateTimeOffset? NextRetryUtc { get; set; }

    /// <summary>Kategorisierter, tokenfreier deutscher Fehlertext des letzten Fehlers.</summary>
    public string? LastError { get; set; }

    /// <summary>Eindeutige Kennung des aktuellen Lease-Besitzers.</summary>
    public string? LeaseOwner { get; set; }

    /// <summary>Ablaufzeitpunkt der aktuellen Lease.</summary>
    public DateTimeOffset? LeaseUntilUtc { get; set; }

    /// <summary>Anzahl fortschrittsloser Fehlversuche seit dem letzten persistenten Fortschritt.</summary>
    public int NoProgressFailureCount { get; set; }

    /// <summary>Einreihzeitpunkt des Laufs; bei Wiederholungen der tatsächliche Wiederanlaufzeitpunkt.</summary>
    public DateTimeOffset QueuedAtUtc { get; set; }

    /// <summary>Art der beim Scanstart gewählten Credential-Identität (ohne Tokenmaterial).</summary>
    public GitHubRepositoryStatisticsCredentialKind? CredentialKind { get; set; }

    /// <summary>Serverseitige Id der GitHub-App-Anbindung der gewählten Credential, sofern Installation.</summary>
    public Guid? CredentialConnectionId { get; set; }

    /// <summary>Numerische Installations-Id der gewählten Credential, sofern Installation.</summary>
    public long? CredentialInstallationId { get; set; }

    /// <summary>Erstellungszeitpunkt des Zustandsdatensatzes.</summary>
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Letzte Aktualisierung des Zustandsdatensatzes.</summary>
    public DateTimeOffset UpdatedUtc { get; set; }
}
