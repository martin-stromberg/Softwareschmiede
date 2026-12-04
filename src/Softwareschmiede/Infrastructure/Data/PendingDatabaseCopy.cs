using System.Text.Json.Serialization;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Infrastructure.Data;

/// <summary>
/// Ausstehende Datenbankkopie für einen Pfadwechsel. Wird beim nächsten Start der Anwendung
/// vor dem Host-Aufbau abgearbeitet. Der atomare Move der kopierten Schwesterdatei auf den
/// Zielpfad ist der Commit-Point der Kopie — ein Abschlusskennzeichen existiert bewusst nicht.
/// </summary>
public sealed class PendingDatabaseCopy
{
    /// <summary>Pfad der Quelldatenbank (bisher wirksamer Pfad).</summary>
    [JsonPropertyName("sourcePath")]
    public string? SourcePath { get; set; }

    /// <summary>Zielpfad der Kopie (neu wirksamer Pfad).</summary>
    [JsonPropertyName("targetPath")]
    public string? TargetPath { get; set; }

    /// <summary>
    /// GUID-eindeutiger temporärer Schwesterpfad im Zielverzeichnis, in den die Backup-API kopiert.
    /// Wird einmalig zum Entscheidungszeitpunkt erzeugt und persistent mitgeführt.
    /// </summary>
    [JsonPropertyName("tempCopyPath")]
    public string? TempCopyPath { get; set; }

    /// <summary>Rollback-Snapshot: bisheriger Auflösungsmodus.</summary>
    [JsonPropertyName("previousMode")]
    public DatabasePathMode PreviousMode { get; set; } = DatabasePathMode.Automatic;

    /// <summary>Rollback-Snapshot: bisheriger konfigurierter Pfad.</summary>
    [JsonPropertyName("previousCustomPath")]
    public string? PreviousCustomPath { get; set; }
}
