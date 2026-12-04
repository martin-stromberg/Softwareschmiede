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

        // Normalisierter Gleichheitsvergleich (Selbstkopie-Schutz): Gleichheit auch bei abweichender
        // Schreibweise desselben physikalischen Pfads = "bereits am Ziel" — kein Wechsel, keine Kopie.
        if (ArePathsEqual(currentEffectivePath, newEffectivePath))
        {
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
        var sourceDatabaseExists = File.Exists(currentEffectivePath);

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
                    SourcePath = currentEffectivePath,
                    TargetPath = newEffectivePath,
                    TempCopyPath = newEffectivePath + ".copying-" + Guid.NewGuid().ToString("N"),
                    PreviousMode = currentConfiguration.Mode,
                    PreviousCustomPath = currentConfiguration.CustomPath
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
        var targetFileName = Path.GetFileName(targetPath);
        if (string.IsNullOrEmpty(targetFileName) || targetFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            errorMessage = "Der Dateiname des Datenbankpfads enthält ungültige Zeichen. Bitte prüfen Sie die Eingabe.";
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
