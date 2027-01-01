namespace Softwareschmiede.Infrastructure.Data;

/// <summary>Ergebnis der Abarbeitung einer ausstehenden Datenbankkopie beim Start.</summary>
public enum PendingDatabaseCopyOutcome
{
    /// <summary>Es lag keine ausstehende Kopie vor.</summary>
    None,

    /// <summary>Die Kopie wurde erfolgreich ausgeführt und der Eintrag entfernt.</summary>
    Success,

    /// <summary>Die Kopie ist fehlgeschlagen; die vorherige Konfiguration wurde wiederhergestellt (Rollback).</summary>
    Rollback
}

/// <summary>Ergebnisobjekt der Kopierabarbeitung für die spätere UI-Meldung im Hauptfenster.</summary>
public sealed class PendingDatabaseCopyResult
{
    /// <summary>Ergebnis der Abarbeitung.</summary>
    public PendingDatabaseCopyOutcome Outcome { get; init; } = PendingDatabaseCopyOutcome.None;

    /// <summary>Fehlergrund bei <see cref="PendingDatabaseCopyOutcome.Rollback"/>.</summary>
    public string? Reason { get; init; }

    /// <summary>
    /// true, wenn zusätzlich zum Kopierfehler auch das Speichern des Rollbacks fehlgeschlagen ist
    /// (Doppelfehler): Die Konfigurationsdatei verbleibt in ihrem letzten garantiert validen Zustand,
    /// der Kopiereintrag bleibt erhalten und wird beim nächsten Start erneut abgearbeitet.
    /// </summary>
    public bool RollbackSaveFailed { get; init; }

    /// <summary>Ergebnis für den Fall, dass keine ausstehende Kopie vorlag.</summary>
    public static PendingDatabaseCopyResult None { get; } = new();
}
