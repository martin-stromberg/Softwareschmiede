namespace Softwareschmiede.StatusServer.Options;

/// <summary>Konfiguration der repositorybezogenen Issue-Statistik
/// (Konfigurationsabschnitt <c>RepositoryStatistics</c>).</summary>
public sealed class RepositoryStatisticsOptions
{
    /// <summary>Name des Konfigurationsabschnitts.</summary>
    public const string SectionName = "RepositoryStatistics";

    /// <summary>Stundenfrische in Minuten für die On-Demand-Auslösung.</summary>
    public int FreshnessMinutes { get; set; } = 60;

    /// <summary>Überlappung in Minuten gegen Uhren- und Leserennen bei inkrementellen Scans.</summary>
    public int ScanOverlapMinutes { get; set; } = 5;

    /// <summary>Mindestabstand zwischen zwei automatisch verketteten Catch-up-Abschlüssen in Minuten.
    /// Das Schutzventil begrenzt den API-Druck aktiver oder sehr großer Repositories; reguläre
    /// frischegetriebene Aktualisierungen bleiben davon unberührt.</summary>
    public int CatchUpMinIntervalMinutes { get; set; } = 15;

    /// <summary>Konservativer Sicherheitsabstand der Scan-Obergrenze vor der Serverzeit in Sekunden.</summary>
    public int ClockSkewSafetySeconds { get; set; } = 60;

    /// <summary>Rhythmus vollständiger Bestandsabgleiche in Stunden.</summary>
    public int FullReconciliationIntervalHours { get; set; } = 24;

    /// <summary>Seitengröße der GitHub-Issues-Listenabfragen.</summary>
    public int PageSize { get; set; } = 100;

    /// <summary>Dauer der persistierten Worker-Lease in Minuten.</summary>
    public int LeaseMinutes { get; set; } = 2;

    /// <summary>Abfrageintervall der authoritative DB-Queue in Sekunden (in Tests verkürzbar).</summary>
    public int WorkerPollSeconds { get; set; } = 15;

    /// <summary>Hartes Seitenbudget je Lease-Aktivierung.</summary>
    public int MaxPagesPerActivation { get; set; } = 100;

    /// <summary>Hartes Zeitbudget je Lease-Aktivierung in Sekunden.</summary>
    public int MaxActivationSeconds { get; set; } = 90;

    /// <summary>API-Budget für die direkte Löschprüfung je Full-Scan.</summary>
    public int MaxDeletionVerificationsPerFullScan { get; set; } = 50;

    /// <summary>Basis des exponentiellen Backoffs in Sekunden.</summary>
    public int RetryBaseSeconds { get; set; } = 60;

    /// <summary>Maximales Backoff in Sekunden.</summary>
    public int RetryMaxSeconds { get; set; } = 3600;

    /// <summary>Maximale Anzahl fortschrittsloser Fehlversuche vor dem Endstatus <c>Failed</c>.</summary>
    public int MaxNoProgressFailures { get; set; } = 8;

    /// <summary>Schaltet den Hintergrund-Sync-Worker ab (hermetische Tests).</summary>
    public bool SyncWorkerEnabled { get; set; } = true;

    /// <summary>Aktiviert den Katalog-Backfill/Scan (in Tests abschaltbar).</summary>
    public bool CatalogHostedServiceEnabled { get; set; } = true;

    /// <summary>Interner Test-/Diagnose-Override der GitHub-API-Basisadresse
    /// für hermetische Abnahme; keine dokumentierte GitHub-Enterprise-Unterstützung.</summary>
    public string ApiBaseUrl { get; set; } = "https://api.github.com/";
}
