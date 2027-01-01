using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Terminal;

namespace Softwareschmiede.Application.Services;

/// <summary>Implementierung der Wechsel-Orchestrierung des Datenbankpfads (Service-Layer).</summary>
public sealed class DatabasePathSwitchService : IDatabasePathSwitchService
{
    // Testbare Seams (intern, ausschließlich für Tests — niemals im Produktivcode setzen).
    internal string? BaseDirectoryOverride;
    internal string? ConfigurationFilePathOverride;
    internal string? ActivePathOverride;

    /// <inheritdoc/>
    public async Task<DatabasePathSwitchResult> PrepareSwitchAsync(
        DatabasePathMode mode,
        string? customPath,
        Func<Task<DatabaseCopyDecision>> copyDecisionCallback,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var configurationFilePath = ConfigurationFilePathOverride ?? DatabasePathConfigurationStore.ResolveFilePath();
        var baseDirectory = BaseDirectoryOverride ?? AppContext.BaseDirectory;
        var currentConfiguration = DatabasePathConfigurationStore.Load(configurationFilePath);
        var testDbPathOverride = Environment.GetEnvironmentVariable(TerminalSessionService.TestDatabasePathVariable);

        var currentEffectivePath = DatabasePathResolver.ResolvePath(
            baseDirectory, testDbPathOverride, currentConfiguration);
        var candidateConfiguration = new DatabasePathConfiguration { Mode = mode, CustomPath = customPath };
        var newEffectivePath = DatabasePathResolver.ResolvePath(
            baseDirectory, testDbPathOverride, candidateConfiguration);

        // Prozessrealität als Kopierquelle: Solange ein gespeicherter Wechsel noch nicht durch
        // einen Neustart wirksam ist, arbeitet die laufende Instanz mit dem bisherigen Pfad —
        // die persistierte Zielkonfiguration wäre als Quelle dann eine Lüge (Daten lägen leer).
        var activeProcessPath = ActivePathOverride ?? ActiveDatabasePath.Current ?? currentEffectivePath;

        // Normalisierter Gleichheitsvergleich (Selbstkopie-Schutz): Gleichheit auch bei abweichender
        // Schreibweise desselben physikalischen Pfads = "bereits am Ziel" — kein Wechsel, keine Kopie.
        if (ArePathsEqual(currentEffectivePath, newEffectivePath))
        {
            // Ein ausstehender Kopierauftrag für dasselbe Ziel darf durch ein fachlich unverändertes
            // erneutes Speichern nicht verworfen werden: Der Anwender kann den Neustart abgelehnt
            // haben, dann ist der Wechsel noch nicht wirksam und der Auftrag weiterhin nötig.
            // Ein Auftrag mit abweichendem Ziel ist dagegen zwangsläufig veraltet und entfällt.
            if (currentConfiguration.PendingCopy?.TargetPath is not null
                && ArePathsEqual(currentConfiguration.PendingCopy.TargetPath, newEffectivePath))
            {
                candidateConfiguration.PendingCopy = currentConfiguration.PendingCopy;
            }

            return TrySaveConfiguration(candidateConfiguration, configurationFilePath, out var noChangeError, out var noChangeTechnicalDetails)
                ? new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.NoChange }
                : new DatabasePathSwitchResult
                {
                    Status = DatabasePathSwitchStatus.SaveFailed,
                    ErrorMessage = noChangeError,
                    TechnicalDetails = noChangeTechnicalDetails
                };
        }

        // Semantische Zielvalidierung: Das Zielverzeichnis muss erzeug- und beschreibbar sein
        // (Probe mit temporärer Datei, anschließend Bereinigung der Probedatei). Das Verzeichnis
        // bleibt dabei ggf. als leeres Verzeichnis zurück — akzeptierter kosmetischer Nebeneffekt.
        if (!TryValidateTargetPath(newEffectivePath, out var validationError, out var validationTechnicalDetails))
        {
            return new DatabasePathSwitchResult
            {
                Status = DatabasePathSwitchStatus.InvalidTarget,
                ErrorMessage = validationError,
                TechnicalDetails = validationTechnicalDetails
            };
        }

        var targetDatabaseExists = File.Exists(newEffectivePath);
        var sourceDatabaseExists = File.Exists(activeProcessPath);

        PendingDatabaseCopy? pendingCopy = null;
        if (!targetDatabaseExists && sourceDatabaseExists)
        {
            // Nur in diesem Fall gibt es etwas zu übernehmen und noch keine Zieldatei —
            // die Drei-Wege-Abfrage entscheidet.
            var decision = await copyDecisionCallback();
            ct.ThrowIfCancellationRequested();

            if (decision == DatabaseCopyDecision.Cancel)
            {
                return new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.Cancelled };
            }

            if (decision == DatabaseCopyDecision.CopyDatabase)
            {
                pendingCopy = new PendingDatabaseCopy
                {
                    SourcePath = activeProcessPath,
                    TargetPath = newEffectivePath,
                    TempCopyPath = newEffectivePath + ".copying-" + Guid.NewGuid().ToString("N"),
                    // Rollback-Snapshot verkettet führen: Liegt bereits ein nicht abgearbeiteter
                    // Kopierauftrag vor, beschreibt dessen Snapshot den Zustand, mit dem dieser
                    // Prozess tatsächlich läuft — der Zwischenstand (persistierte, noch nicht
                    // wirksame Zielkonfiguration) wäre als Rollback-Ziel ein Datenverlust-Verhalten.
                    PreviousMode = currentConfiguration.PendingCopy?.PreviousMode ?? currentConfiguration.Mode,
                    // Bewusst kein ??-Operator: Ein null-CustomPath ist im verketteten Snapshot ein
                    // legitimer Wert (Automatic-Modus) und darf nicht als „fehlend" durch die
                    // Zwischenkonfiguration ersetzt werden.
                    PreviousCustomPath = currentConfiguration.PendingCopy is not null
                        ? currentConfiguration.PendingCopy.PreviousCustomPath
                        : currentConfiguration.CustomPath
                };
            }
        }
        // Zieldatei vorhanden → Wiederverwendung ohne Abfrage und ohne Kopie.
        // Quelldatei fehlt → nichts übernehmbar, Wechsel läuft wie "Frisch starten" ohne Abfrage.

        ct.ThrowIfCancellationRequested();

        candidateConfiguration.PendingCopy = pendingCopy;
        return TrySaveConfiguration(candidateConfiguration, configurationFilePath, out var saveError, out var saveTechnicalDetails)
            ? new DatabasePathSwitchResult { Status = DatabasePathSwitchStatus.RestartRequired }
            : new DatabasePathSwitchResult
            {
                Status = DatabasePathSwitchStatus.SaveFailed,
                ErrorMessage = saveError,
                TechnicalDetails = saveTechnicalDetails
            };
    }

    private static bool ArePathsEqual(string firstPath, string secondPath)
    {
        string firstNormalized;
        string secondNormalized;
        try
        {
            firstNormalized = Path.GetFullPath(firstPath);
            secondNormalized = Path.GetFullPath(secondPath);
        }
        catch (Exception)
        {
            // Nicht normalisierbare Pfade sind keine Gleichheit — sie fallen in die Zielvalidierung.
            return false;
        }

        return string.Equals(firstNormalized, secondNormalized, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryValidateTargetPath(string targetPath, out string? errorMessage, out string? technicalDetails)
    {
        errorMessage = null;
        technicalDetails = null;

        string? targetDirectory;
        try
        {
            targetDirectory = Path.GetDirectoryName(Path.GetFullPath(targetPath));
        }
        catch (Exception ex)
        {
            errorMessage = "Der Datenbankpfad ist ungültig. Bitte prüfen Sie die Eingabe.";
            technicalDetails = ex.ToString();
            return false;
        }

        if (string.IsNullOrEmpty(targetDirectory))
        {
            errorMessage = "Der Datenbankpfad enthält kein Zielverzeichnis.";
            return false;
        }

        // GetInvalidPathChars enthält unter .NET auf Windows keine dateinamen-spezifischen
        // Zeichen wie '*' und '?'. Ohne diese Prüfung ließe sich ein unerzeugbarer Dateiname
        // persistieren; der nächste Start würde dann vor Erreichbarkeit der Einstellungs-UI scheitern.
        // Alle reinen Namens-/Konfliktprüfungen laufen vor der Verzeichnisprobe, damit eine
        // Ablehnung garantiert nichts im Dateisystem erzeugt.
        var targetFileName = Path.GetFileName(targetPath);
        if (string.IsNullOrEmpty(targetFileName))
        {
            errorMessage = "Der Datenbankpfad enthält keinen Dateinamen. Bitte geben Sie eine Datei mit der Endung „.db“ an.";
            return false;
        }

        if (DatabaseFileNameValidator.FindInvalidFileNameCharacter(targetFileName) is { } invalidCharacter)
        {
            errorMessage = DatabaseFileNameValidator.BuildInvalidCharacterMessage(invalidCharacter);
            return false;
        }

        // Windows-reservierte Gerätenamen (CON, NUL, COM1 …): GetInvalidFileNameChars deckt sie
        // nicht ab, aber Windows wertet den Basisnamen vor der Endung aus — „CON.db" ist als
        // reguläre Datei ebenso unerzeugbar wie „CON" und wäre eine unstartbare Konfiguration.
        if (DatabaseFileNameValidator.IsReservedDeviceFileName(targetFileName))
        {
            errorMessage = DatabaseFileNameValidator.BuildReservedDeviceNameMessage(targetFileName);
            return false;
        }

        // Ein Verzeichnis am Zielpfad passiert File.Exists unentdeckt, kann aber niemals als
        // Datenbankdatei geöffnet/erzeugt werden — ebenfalls eine unstartbare Konfiguration.
        if (Directory.Exists(targetPath))
        {
            errorMessage = $"Am Zielpfad „{targetPath}“ existiert bereits ein Verzeichnis. Bitte wählen Sie einen anderen Speicherort oder Dateinamen.";
            return false;
        }

        var probeFile = Path.Combine(targetDirectory, ".write-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(targetDirectory);
            File.WriteAllBytes(probeFile, []);
        }
        catch (Exception ex)
        {
            errorMessage = $"Das Zielverzeichnis '{targetDirectory}' kann nicht erzeugt oder beschrieben werden. Bitte wählen Sie einen anderen Speicherort oder prüfen Sie die Berechtigungen.";
            technicalDetails = ex.ToString();
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(probeFile))
                {
                    File.Delete(probeFile);
                }
            }
            catch (Exception)
            {
                // Bereinigung der Probedatei ist best-effort.
            }
        }

        return true;
    }

    private static bool TrySaveConfiguration(
        DatabasePathConfiguration configuration,
        string configurationFilePath,
        out string? errorMessage,
        out string? technicalDetails)
    {
        try
        {
            DatabasePathConfigurationStore.Save(configuration, configurationFilePath);
            errorMessage = null;
            technicalDetails = null;
            return true;
        }
        catch (Exception ex)
        {
            // Dank der atomaren Speicherung ist die Datei auf dem Datenträger garantiert unverändert
            // im bisherigen validen Zustand — der Anwender kann das Speichern erneut versuchen.
            errorMessage = "Die Datenbankpfad-Konfiguration konnte nicht gespeichert werden. Bitte versuchen Sie es erneut.";
            technicalDetails = ex.ToString();
            return false;
        }
    }
}
