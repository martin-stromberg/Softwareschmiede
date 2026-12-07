namespace Softwareschmiede.Application.Services;

/// <summary>Startet die Anwendung kontrolliert neu (Selbst-Neustart).</summary>
public interface IApplicationRestartService
{
    /// <summary>
    /// Startet eine neue Instanz der eigenen Anwendung und beendet anschließend die aktuelle
    /// Instanz geordnet. Schlägt der Prozessstart fehl, wird nicht beendet.
    /// </summary>
    /// <returns>true bei erfolgreichem Prozessstart; false, wenn der Prozessstart fehlschlug (kein Shutdown).</returns>
    bool Restart();
}
