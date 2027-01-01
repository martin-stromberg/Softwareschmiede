using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace Softwareschmiede.Infrastructure.Data;

/// <summary>
/// Führt eine ausstehende Datenbankkopie (<see cref="PendingDatabaseCopy"/>) beim Anwendungsstart
/// aus — zwingend vor dem Host-Aufbau, also bevor irgendein DbContext oder eine SQLite-Verbindung
/// des neuen Prozesses existieren kann. Die Kopie nutzt die SQLite-Backup-API in eine GUID-eindeutige
/// temporäre Schwesterdatei (beide Verbindungen verbindlich mit <c>Pooling=False</c> für garantiert
/// physische Handle-Freigabe beim Dispose) und wird per atomarem Move auf den Zielpfad committet.
/// Jeder Fehlschlag der Schritte a–e führt einheitlich zum Rollback auf die im Eintrag gespeicherte
/// vorherige Konfiguration. Keine Ausnahme verlässt den Processor — sonst bliebe der Kopiereintrag
/// persistent liegen und jeder weitere Start stürzte erneut ab.
/// </summary>
public static class PendingDatabaseCopyProcessor
{
    /// <summary>Name der internen Neustart-Protokoll-Umgebungsvariablen mit der PID der Altinstanz.</summary>
    public const string RestartWaitPidVariable = "SOFTWARESCHMIEDE_RESTART_WAIT_PID";

    private static readonly TimeSpan ProcessExitWaitTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ProcessExitPollInterval = TimeSpan.FromMilliseconds(200);

    // Testbare Seams (intern, ausschließlich für Tests — niemals im Produktivcode setzen).
    internal static Func<int, TimeSpan, CancellationToken, Task<bool>>? WaitForProcessExitOverride;
    internal static int InjectedSaveFailureCount;
    internal static Action<string>? BeforeStepHook;

    /// <summary>
    /// Verarbeitet die in der Konfiguration enthaltene ausstehende Kopie (falls vorhanden).
    /// </summary>
    /// <param name="configuration">Die geladene Bootstrap-Konfiguration (wird bei Erfolg/Rollback verändert und persistiert).</param>
    /// <param name="configurationFilePath">Dateipfad der Bootstrap-Konfiguration für die Persistierung.</param>
    /// <param name="logError">Optionaler Logsink für Fehler (Fehlermeldung, Ausnahme).</param>
    /// <param name="logInfo">Optionaler Logsink für Informationsmeldungen.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Das Ergebnis der Abarbeitung für die spätere UI-Meldung.</returns>
    public static async Task<PendingDatabaseCopyResult> ProcessPendingCopyAsync(
        DatabasePathConfiguration configuration,
        string configurationFilePath,
        Action<string, Exception?>? logError = null,
        Action<string>? logInfo = null,
        CancellationToken cancellationToken = default)
    {
        var copy = configuration.PendingCopy;
        if (copy is null)
        {
            return PendingDatabaseCopyResult.None;
        }

        try
        {
            // a. Prozessende der Altinstanz abwarten (bounded), sofern eine PID referenziert ist.
            await WaitForPreviousInstanceExitAsync(logInfo, cancellationToken);

            // b. Validierung und Zielkonflikt-Prüfung gegen die echte Zieldatei — vor jeder Schreiboperation.
            BeforeStepHook?.Invoke("validate");
            if (string.IsNullOrEmpty(copy.SourcePath) || string.IsNullOrEmpty(copy.TargetPath))
            {
                throw new InvalidOperationException("Der Kopiereintrag ist unvollständig (Quell- oder Zielpfad fehlt).");
            }

            if (string.IsNullOrEmpty(copy.TempCopyPath))
            {
                throw new InvalidOperationException("Der Kopiereintrag enthält keinen temporären Kopierpfad.");
            }

            if (File.Exists(copy.TargetPath))
            {
                throw new IOException($"Die Zieldatei '{copy.TargetPath}' existiert bereits und wird nicht überschrieben.");
            }

            // c. Fragment-Bereinigung der Artefakt-Familie des temporären Kopierpfads.
            BeforeStepHook?.Invoke("cleanup-before");
            DeleteArtifactFamily(copy.TempCopyPath, throwOnFailure: true, logError);

            // d. Konsistente Kopie über die SQLite-Backup-API in die Schwesterdatei,
            //    danach atomarer Move auf den Zielpfad (Commit-Point).
            BeforeStepHook?.Invoke("copy");
            await CopyDatabaseAsync(copy.SourcePath, copy.TempCopyPath, copy.TargetPath, logInfo, cancellationToken);

            // e. Erfolg: Kopiereintrag entfernen und Konfiguration einmal atomar speichern.
            //    Ein Fehlschlag dieses Speicherns zählt einheitlich als Kopierfehler.
            BeforeStepHook?.Invoke("finalize");
            configuration.PendingCopy = null;
            SaveConfiguration(configuration, configurationFilePath);

            logInfo?.Invoke($"Ausstehende Datenbankkopie erfolgreich abgeschlossen: '{copy.SourcePath}' → '{copy.TargetPath}'.");
            return new PendingDatabaseCopyResult { Outcome = PendingDatabaseCopyOutcome.Success };
        }
        catch (Exception ex)
        {
            return await RollbackAsync(configuration, copy, configurationFilePath, ex, logError);
        }
    }

    private static async Task WaitForPreviousInstanceExitAsync(Action<string>? logInfo, CancellationToken cancellationToken)
    {
        var waitPidValue = Environment.GetEnvironmentVariable(RestartWaitPidVariable);
        if (!int.TryParse(waitPidValue, out var pid) || pid <= 0)
        {
            // Keine/unparsebare PID → kein laufender Prozess referenziert → kein Warten.
            return;
        }

        if (!IsProcessRunning(pid))
        {
            return;
        }

        logInfo?.Invoke($"Warte auf das Prozessende der vorherigen Instanz (PID {pid}) vor der Datenbankkopie.");
        BeforeStepHook?.Invoke("wait");

        var waiter = WaitForProcessExitOverride ?? WaitForProcessExitCoreAsync;
        var exited = await waiter(pid, ProcessExitWaitTimeout, cancellationToken);
        if (!exited)
        {
            throw new TimeoutException(
                $"Die vorherige Instanz (PID {pid}) hat sich nicht innerhalb von {ProcessExitWaitTimeout.TotalSeconds:0} Sekunden beendet.");
        }
    }

    private static bool IsProcessRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<bool> WaitForProcessExitCoreAsync(int pid, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!IsProcessRunning(pid))
            {
                return true;
            }

            await Task.Delay(ProcessExitPollInterval, cancellationToken);
        }

        return !IsProcessRunning(pid);
    }

    private static async Task CopyDatabaseAsync(
        string sourcePath,
        string tempCopyPath,
        string targetPath,
        Action<string>? logInfo,
        CancellationToken cancellationToken)
    {
        var targetDirectory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(targetDirectory))
        {
            Directory.CreateDirectory(targetDirectory);
        }

        logInfo?.Invoke($"Kopiere Datenbank '{sourcePath}' → '{targetPath}' (SQLite-Backup).");

        await Task.Run(
            () =>
            {
                // ReadWrite (nicht ReadWriteCreate) für die Quelle: Eine fehlende Quelldatei bleibt
                // ein Fehler statt leer neu erzeugt zu werden; die beim Öffnen ablaufende WAL-Recovery
                // benötigt den Schreibzugriff. Pooling=False in beiden Verbindungen garantiert die
                // physische Handle-Freigabe beim Dispose — andernfalls könnte der anschließende Move
                // an der eigenen gepoolten Zielverbindung scheitern.
                var sourceConnectionString = new SqliteConnectionStringBuilder
                {
                    DataSource = sourcePath,
                    Mode = SqliteOpenMode.ReadWrite,
                    Pooling = false
                }.ToString();
                var targetConnectionString = new SqliteConnectionStringBuilder
                {
                    DataSource = tempCopyPath,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    Pooling = false
                }.ToString();

                using (var source = new SqliteConnection(sourceConnectionString))
                using (var target = new SqliteConnection(targetConnectionString))
                {
                    source.Open();
                    target.Open();
                    source.BackupDatabase(target);
                }
            },
            cancellationToken);

        // Atomarer Commit-Point: Erst jetzt — nach vollständigem Backup und physisch geschlossenen
        // Verbindungen — existiert die Zieldatei. overwrite: false, da ein zwischenzeitlich
        // entstandenes Ziel ein echter Konflikt ist.
        File.Move(tempCopyPath, targetPath, overwrite: false);
    }

    private static Task<PendingDatabaseCopyResult> RollbackAsync(
        DatabasePathConfiguration configuration,
        PendingDatabaseCopy copy,
        string configurationFilePath,
        Exception copyError,
        Action<string, Exception?>? logError)
    {
        logError?.Invoke(
            $"Ausstehende Datenbankkopie '{copy.SourcePath}' → '{copy.TargetPath}' fehlgeschlagen; die bisherige Konfiguration wird wiederhergestellt: {copyError.Message}",
            copyError);

        if (!string.IsNullOrEmpty(copy.TempCopyPath))
        {
            DeleteArtifactFamily(copy.TempCopyPath, throwOnFailure: false, logError);
        }

        configuration.PendingCopy = null;
        configuration.Mode = copy.PreviousMode;
        configuration.CustomPath = copy.PreviousCustomPath;

        try
        {
            SaveConfiguration(configuration, configurationFilePath);
        }
        catch (Exception rollbackError)
        {
            // Doppelfehler: Die Konfigurationsdatei verbleibt in ihrem letzten garantiert validen
            // Zustand (atomare Speicherung) — typischerweise mit neuem Modus und erhaltenem
            // Kopiereintrag. Kein Absturz: Der Start wird fortgesetzt, es gilt ausschließlich der
            // Dateiinhalt; der erhaltene Eintrag wird beim nächsten Start erneut abgearbeitet und
            // konvergiert nach Behebung der Speicherstörung.
            logError?.Invoke(
                $"Doppelfehler: Zusätzlich zum Kopierfehler ({copyError.Message}) ist auch das Speichern der Rollback-Konfiguration fehlgeschlagen: {rollbackError.Message}. " +
                "Der Kopiereintrag bleibt persistent und wird beim nächsten Start erneut abgearbeitet.",
                rollbackError);

            return Task.FromResult(new PendingDatabaseCopyResult
            {
                Outcome = PendingDatabaseCopyOutcome.Rollback,
                Reason = copyError.Message,
                RollbackSaveFailed = true
            });
        }

        return Task.FromResult(new PendingDatabaseCopyResult
        {
            Outcome = PendingDatabaseCopyOutcome.Rollback,
            Reason = copyError.Message
        });
    }

    private static void SaveConfiguration(DatabasePathConfiguration configuration, string configurationFilePath)
    {
        // Einmal-Fehlerinjektion für deterministische Tests der Speicherfehler-Pfade.
        if (InjectedSaveFailureCount > 0)
        {
            InjectedSaveFailureCount--;
            throw new IOException("Injizierter Speicherfehler (Testhook).");
        }

        DatabasePathConfigurationStore.Save(configuration, configurationFilePath);
    }

    private static void DeleteArtifactFamily(string tempCopyPath, bool throwOnFailure, Action<string, Exception?>? logError)
    {
        string[] artifacts =
        [
            tempCopyPath,
            tempCopyPath + "-journal",
            tempCopyPath + "-wal",
            tempCopyPath + "-shm"
        ];

        foreach (var artifact in artifacts)
        {
            try
            {
                if (File.Exists(artifact))
                {
                    File.Delete(artifact);
                }
            }
            catch (Exception ex)
            {
                if (throwOnFailure)
                {
                    throw new IOException($"Das liegengebliebene Kopierfragment '{artifact}' konnte nicht gelöscht werden: {ex.Message}", ex);
                }

                // Best-effort-Bereinigung nach Fehlschlag: inerte Fragmente sind kosmetischer
                // Ballast ohne Datenrisiko und dürfen den Rollback nicht gefährden.
                logError?.Invoke($"Kopierfragment '{artifact}' konnte nicht entfernt werden: {ex.Message}", ex);
            }
        }
    }

    /// <summary>Setzt die testbaren Seams zurück (ausschließlich für Tests).</summary>
    internal static void ResetTestHooks()
    {
        WaitForProcessExitOverride = null;
        InjectedSaveFailureCount = 0;
        BeforeStepHook = null;
    }
}
