namespace Softwareschmiede.Infrastructure.Terminal;

/// <summary>Laufzeitstatus einer aktiven CLI-Sitzung.</summary>
public enum CliRuntimeStatus
{
    /// <summary>Kein laufender CLI-Prozess ist aktiv.</summary>
    Inactive,
    /// <summary>Die CLI laeuft und hat kuerzlich Ausgabe oder Eingabe verarbeitet.</summary>
    Running,
    /// <summary>Die CLI laeuft, erzeugt aber seit laengerer Zeit keine Ausgabe und wartet vermutlich auf Benutzereingabe.</summary>
    WaitingForInput
}
