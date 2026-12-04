using System.Text.Json.Serialization;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Infrastructure.Data;

/// <summary>
/// Bootstrap-Konfiguration des Datenbankpfads. Wird als JSON-Datei außerhalb der Datenbank
/// und außerhalb des Installationsverzeichnisses persistiert (update-überlebend) und synchron
/// vor dem Host-/DI-Aufbau gelesen.
/// </summary>
public sealed class DatabasePathConfiguration
{
    /// <summary>Auflösungsmodus des Datenbankpfads (numerisch persistiert).</summary>
    [JsonPropertyName("mode")]
    public DatabasePathMode Mode { get; set; } = DatabasePathMode.Automatic;

    /// <summary>Spezifischer Datenbankpfad für den Modus <see cref="DatabasePathMode.Custom"/>.</summary>
    [JsonPropertyName("customPath")]
    public string? CustomPath { get; set; }

    /// <summary>Ausstehende Kopieroperation für einen anstehenden Pfadwechsel; null, wenn keine aussteht.</summary>
    [JsonPropertyName("pendingCopy")]
    public PendingDatabaseCopy? PendingCopy { get; set; }
}
