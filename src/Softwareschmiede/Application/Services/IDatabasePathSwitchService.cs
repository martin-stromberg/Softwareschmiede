using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Application.Services;

/// <summary>Ergebnisstatus des Wechselvorgangs des Datenbankpfads.</summary>
public enum DatabasePathSwitchStatus
{
    /// <summary>Der wirksame Pfad ist unverändert („bereits am Ziel") — Konfiguration wurde ohne Dialog/Neustart/Kopie gespeichert.</summary>
    NoChange,

    /// <summary>Die Konfiguration wurde gespeichert; der Wechsel wird erst nach einem Neustart wirksam.</summary>
    RestartRequired,

    /// <summary>Der Anwender hat die Übernahme-Abfrage abgebrochen — die Konfiguration ist unverändert.</summary>
    Cancelled,

    /// <summary>Der Zielpfad ist ungültig oder nicht beschreibbar — die Konfiguration ist unverändert.</summary>
    InvalidTarget,

    /// <summary>Das atomare Speichern der Konfiguration ist fehlgeschlagen — die Datei ist garantiert unverändert valide, kein Neustart.</summary>
    SaveFailed
}

/// <summary>Ergebnis des Wechselvorgangs des Datenbankpfads.</summary>
public sealed class DatabasePathSwitchResult
{
    /// <summary>Status des Wechselvorgangs.</summary>
    public DatabasePathSwitchStatus Status { get; init; }

    /// <summary>Benutzerfreundliche Fehlermeldung für die UI bei <see cref="DatabasePathSwitchStatus.InvalidTarget"/> und <see cref="DatabasePathSwitchStatus.SaveFailed"/>.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Technische Fehlerdetails für das Protokoll — nicht für die direkte Anzeige in der Benutzeroberfläche.</summary>
    public string? TechnicalDetails { get; init; }
}

/// <summary>
/// Orchestriert den Wechselvorgang des Datenbankpfads: Validierung des Zielpfads, normalisierter
/// Pfadvergleich aktuell/neu (Selbstkopie-Schutz), Feststellung von Ziel-/Quelldatei-Existenz und
/// Schreiben der Konfiguration inkl. ausstehender Kopie.
/// </summary>
public interface IDatabasePathSwitchService
{
    /// <summary>
    /// Prüft und vollzieht den Wechsel auf die angegebene Konfiguration. Die Drei-Wege-Abfrage wird
    /// nur benötigt (und der Callback nur aufgerufen), wenn im Zielpfad keine Datenbankdatei existiert
    /// und eine Quelldatenbank übernehmbar ist.
    /// </summary>
    /// <param name="mode">Gewählter Auflösungsmodus.</param>
    /// <param name="customPath">Gewählter spezifischer Pfad (nur bei Modus <see cref="DatabasePathMode.Custom"/> relevant).</param>
    /// <param name="copyDecisionCallback">Callback für die Drei-Wege-Abfrage (Übernehmen/Frisch starten/Abbrechen).</param>
    /// <param name="ct">Abbruchtoken.</param>
    Task<DatabasePathSwitchResult> PrepareSwitchAsync(
        DatabasePathMode mode,
        string? customPath,
        Func<Task<DatabaseCopyDecision>> copyDecisionCallback,
        CancellationToken ct = default);
}
