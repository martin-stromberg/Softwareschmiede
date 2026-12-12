using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>
/// Injizierbarer, testbarer Zugriff auf die Bootstrap-Konfiguration des Datenbankpfads
/// für die UI-Schicht. Delegiert auf den statischen <see cref="DatabasePathConfigurationStore"/>.
/// </summary>
public interface IDatabasePathConfigurationService
{
    /// <summary>Liest die aktuelle Bootstrap-Konfiguration (Fallback bei fehlender/kaputter Datei: Default).</summary>
    DatabasePathConfiguration Load();

    /// <summary>Speichert die Bootstrap-Konfiguration atomar.</summary>
    void Save(DatabasePathConfiguration configuration);

    /// <summary>Ermittelt den aktuell wirksamen Datenbankpfad. Das ist die Prozessrealität — der beim
    /// Start dieses Prozesses tatsächlich gebundene Pfad — und nicht die persistierte Zielkonfiguration:
    /// Ein gespeicherter, noch nicht neu gestarteter Wechsel ist noch nicht wirksam.</summary>
    string GetEffectiveDatabasePath();
}
