namespace Softwareschmiede.Domain.Enums;

/// <summary>Ergebnis der Drei-Wege-Abfrage zur Datenbankübernahme beim Pfadwechsel.</summary>
public enum DatabaseCopyDecision
{
    /// <summary>Die bisherige Datenbank wird in den neuen Pfad übernommen (kopiert).</summary>
    CopyDatabase,

    /// <summary>Ohne Übernahme mit einer frischen, leeren Datenbank am neuen Pfad starten.</summary>
    StartFresh,

    /// <summary>Der Wechsel wird abgebrochen; die Konfiguration bleibt unverändert.</summary>
    Cancel
}
