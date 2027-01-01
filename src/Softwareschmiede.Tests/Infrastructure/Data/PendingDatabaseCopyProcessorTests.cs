using FluentAssertions;
using Microsoft.Data.Sqlite;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Infrastructure.Data;

/// <summary>Tests für <see cref="PendingDatabaseCopyProcessor"/> (Integrationstests über reale Dateisystempfade).</summary>
public sealed class PendingDatabaseCopyProcessorTests : IDisposable
{
    private readonly string? _previousWaitPid = Environment.GetEnvironmentVariable(PendingDatabaseCopyProcessor.RestartWaitPidVariable);

    /// <inheritdoc/>
    public void Dispose()
    {
        Environment.SetEnvironmentVariable(PendingDatabaseCopyProcessor.RestartWaitPidVariable, _previousWaitPid);
        PendingDatabaseCopyProcessor.ResetTestHooks();
    }

    /// <summary>Erfolgsfall: Datei liegt im Ziel, Eintrag entfernt, keine temporären Artefakte;
    /// Quell- und Zieldatei sind danach exklusiv öffnenbar (physischer Handle-Nachweis).</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldCopyAndClearEntry_WhenSourceExists()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: true);

        var result = await PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath, cancellationToken: TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PendingDatabaseCopyOutcome.Success);

        // (a) Die Zieldatei existiert nur, weil der atomare Move real gelang — bei gepoolten
        // Verbindungen würde er an der eigenen Zielverbindung scheitern (Rollback statt Erfolg).
        File.Exists(context.TargetPath).Should().BeTrue();

        // Keinerlei temporäre Artefakte verbleiben.
        File.Exists(context.TempCopyPath).Should().BeFalse();
        File.Exists(context.TempCopyPath + "-journal").Should().BeFalse();
        File.Exists(context.TempCopyPath + "-wal").Should().BeFalse();
        File.Exists(context.TempCopyPath + "-shm").Should().BeFalse();

        // Eintrag entfernt, Konfiguration final gespeichert.
        var reloaded = DatabasePathConfigurationStore.Load(context.ConfigurationFilePath);
        reloaded.PendingCopy.Should().BeNull();
        reloaded.Mode.Should().Be(DatabasePathMode.Custom);
        reloaded.CustomPath.Should().Be(context.TargetPath);

        // (b) Direkter Nachweis der physischen Handle-Freigabe: Quell- und Zieldatei lassen sich
        // exklusiv öffnen — kein gepoolter Handle der Kopierverbindungen liegt mehr darauf.
        using (new FileStream(context.SourcePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        using (new FileStream(context.TargetPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }

        // (c) Die Zieldatei ist eine vollständige, lesbare SQLite-Datenbank mit dem erwarteten Inhalt.
        ReadValues(context.TargetPath).Should().Contain("basis");
    }

    /// <summary>Heißer WAL ohne Checkpoint: nicht checkpointete, aber committete Transaktionen
    /// sind in der Kopie lesbar (Recovery beim read-write-Öffnen der Quelle).</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldIncludeWalContent_InCopy()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: false);

        // Heißen WAL deterministisch herstellen: (1) Quell-DB im Hilfsverzeichnis im WAL-Modus
        // erzeugen, Basisdaten schreiben und checkpointen; (2) weitere Daten committen (unter der
        // Auto-Checkpoint-Schwelle); (3) bei noch offener Verbindung db + db-wal (ohne db-shm) in
        // das eigentliche Quellverzeichnis kopieren — das Paar bildet den Zustand nach einem
        // Prozessende ohne abschließenden Checkpoint ab.
        var stagingDirectory = Path.Combine(temp.Path, "staging");
        Directory.CreateDirectory(stagingDirectory);
        var stagingPath = Path.Combine(stagingDirectory, "softwareschmiede.db");
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = stagingPath,
            Pooling = false
        }.ToString();

        using (var connection = new SqliteConnection(connectionString))
        {
            connection.Open();
            Execute(connection, "PRAGMA journal_mode=WAL;");
            Execute(connection, "CREATE TABLE test (id INTEGER PRIMARY KEY, value TEXT);");
            Execute(connection, "INSERT INTO test (value) VALUES ('basis');");
            Execute(connection, "PRAGMA wal_checkpoint(TRUNCATE);");
            Execute(connection, "INSERT INTO test (value) VALUES ('wal-daten');");

            File.Exists(stagingPath + "-wal").Should().BeTrue("der zweite Insert liegt noch nicht checkpointet im WAL");

            Directory.CreateDirectory(Path.GetDirectoryName(context.SourcePath)!);
            File.Copy(stagingPath, context.SourcePath, overwrite: true);
            File.Copy(stagingPath + "-wal", context.SourcePath + "-wal", overwrite: true);
        }

        SqliteConnection.ClearAllPools();

        var result = await PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath, cancellationToken: TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PendingDatabaseCopyOutcome.Success);
        var values = ReadValues(context.TargetPath);
        values.Should().Contain("basis");
        values.Should().Contain("wal-daten");
    }

    /// <summary>Atomare Zielablage: Nach erfolgreicher Kopie existieren keine temporären Artefakte
    /// mehr und die Zieldatei ist vollständig lesbar (indirekter Nachweis über Erfolgs- und Fehlerfälle).</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldNotWriteTargetDirectly_UntilBackupCompletes()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: true);

        var result = await PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath, cancellationToken: TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PendingDatabaseCopyOutcome.Success);
        File.Exists(context.TargetPath).Should().BeTrue();
        ReadValues(context.TargetPath).Should().Contain("basis");
        // Die Schwesterdatei existiert nach dem Move nicht mehr — sie war nie eine Zieldatei.
        File.Exists(context.TempCopyPath).Should().BeFalse();
    }

    /// <summary>Fehlschlag mitten in der Kopie (Backup-Ziel nicht erzeugbar): Rollback der Konfiguration,
    /// keine Zieldatei entstanden, Fragment-Artefakte entfernt.</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldRollbackAndLeaveNoTargetFile_WhenBackupFails()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: true);

        // Injizierter IO-Fehler mitten im Backup: Ein Verzeichnis am temporären Kopierpfad verhindert,
        // dass die Backup-API dort ihre Zieldatei anlegen kann.
        PendingDatabaseCopyProcessor.BeforeStepHook = step =>
        {
            if (step == "copy")
            {
                Directory.CreateDirectory(context.TempCopyPath);
            }
        };

        var result = await PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath, cancellationToken: TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PendingDatabaseCopyOutcome.Rollback);
        result.Reason.Should().NotBeNullOrEmpty();
        File.Exists(context.TargetPath).Should().BeFalse("die Kopie schreibt ausschließlich in die Schwesterdatei — die Zieldatei darf niemals ein Fragment sein");
        File.Exists(context.TempCopyPath).Should().BeFalse("es existiert nur das injizierte Verzeichnis, keine Fragment-Datei");

        var reloaded = DatabasePathConfigurationStore.Load(context.ConfigurationFilePath);
        reloaded.Mode.Should().Be(DatabasePathMode.Automatic, "Rollback stellt die vorherige Konfiguration wieder her");
        reloaded.PendingCopy.Should().BeNull();
    }

    /// <summary>Wiederaufnahmeweg: Liegengebliebene Fragmente am TempCopyPath (inkl. -journal) werden
    /// vor der Kopie vollständig gelöscht; die Zieldatei ist eine vollständige Kopie, nicht das Fragment.</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldRetryCleanly_WhenStaleCopyingFragmentExists()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: true);

        // Fragment-Zustand simulieren: teilkopierte Datei mit validem SQLite-Header plus Journal.
        Directory.CreateDirectory(Path.GetDirectoryName(context.TempCopyPath)!);
        var fragmentBytes = new byte[100];
        System.Text.Encoding.ASCII.GetBytes("SQLite format 3").CopyTo(fragmentBytes, 0);
        await File.WriteAllBytesAsync(context.TempCopyPath, fragmentBytes, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(context.TempCopyPath + "-journal", "journal-fragment", TestContext.Current.CancellationToken);

        var result = await PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath, cancellationToken: TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PendingDatabaseCopyOutcome.Success);
        File.Exists(context.TempCopyPath).Should().BeFalse();
        File.Exists(context.TempCopyPath + "-journal").Should().BeFalse();
        // Vollständige Kopie statt Fragment: Der Inhalt der Quelle ist lesbar.
        ReadValues(context.TargetPath).Should().Contain("basis");

        var reloaded = DatabasePathConfigurationStore.Load(context.ConfigurationFilePath);
        reloaded.PendingCopy.Should().BeNull();
    }

    /// <summary>Fehlende Quelldatei: Rollback auf die vorherige Konfiguration; es wird weder eine
    /// leere Quell- noch eine Zieldatei erzeugt.</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldRollbackConfiguration_WhenSourceMissing()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: false);

        var result = await PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath, cancellationToken: TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PendingDatabaseCopyOutcome.Rollback);
        File.Exists(context.SourcePath).Should().BeFalse("ReadWrite ohne Create-Flag darf keine leere Quelldatei erzeugen");
        File.Exists(context.TargetPath).Should().BeFalse();

        var reloaded = DatabasePathConfigurationStore.Load(context.ConfigurationFilePath);
        reloaded.Mode.Should().Be(DatabasePathMode.Automatic);
        reloaded.CustomPath.Should().BeNull();
        reloaded.PendingCopy.Should().BeNull();
    }

    /// <summary>Bereits existierende Zieldatei (Konflikt): Rollback ohne Überschreiben,
    /// keinerlei temporäre Artefakte entstanden (Konfliktprüfung vor jeder Schreiboperation).</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldRollbackConfiguration_WhenTargetExists()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: true);
        var existingContent = "bestehende-zieldatei"u8.ToArray();
        Directory.CreateDirectory(Path.GetDirectoryName(context.TargetPath)!);
        await File.WriteAllBytesAsync(context.TargetPath, existingContent, TestContext.Current.CancellationToken);

        var result = await PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath, cancellationToken: TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PendingDatabaseCopyOutcome.Rollback);
        File.ReadAllBytes(context.TargetPath).Should().Equal(existingContent, "die bestehende Zieldatei wird nicht überschrieben");
        File.Exists(context.TempCopyPath).Should().BeFalse();

        var reloaded = DatabasePathConfigurationStore.Load(context.ConfigurationFilePath);
        reloaded.Mode.Should().Be(DatabasePathMode.Automatic);
        reloaded.PendingCopy.Should().BeNull();
    }

    /// <summary>Fehlschlag des finalen Konfigurationsspeicherns nach erfolgreichem Move:
    /// einheitliche Fehlerregel → Rollback; die vollständige Kopie bleibt am Zielpfad liegen.</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldRollback_WhenFinalConfigurationSaveFails()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: true);

        // Einmal-Fehlerinjektion: Nur die erste Speicherung (Finalisierung) schlägt fehl,
        // die Rollback-Speicherung danach gelingt.
        PendingDatabaseCopyProcessor.InjectedSaveFailureCount = 1;

        var result = await PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath, cancellationToken: TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PendingDatabaseCopyOutcome.Rollback);

        // Die vollständige Kopie bleibt am Zielpfad liegen (kein Datenverlust, Selbstheilungspfad).
        File.Exists(context.TargetPath).Should().BeTrue();
        ReadValues(context.TargetPath).Should().Contain("basis");

        // Die Konfiguration ist valide und auf die vorherige zurückgerollt.
        var reloaded = DatabasePathConfigurationStore.Load(context.ConfigurationFilePath);
        reloaded.Mode.Should().Be(DatabasePathMode.Automatic);
        reloaded.PendingCopy.Should().BeNull();
    }

    /// <summary>Doppelfehler: Kopierfehler plus blockierte Rollback-Speicherung — kein Absturz,
    /// valide Konfiguration mit erhaltenem Kopiereintrag für den konvergenten nächsten Start.</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldNotCrash_AndKeepValidConfiguration_WhenRollbackSaveAlsoFails()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: false);

        // Kopierfehler (fehlende Quelle) + jede Speicherung schlägt fehl.
        PendingDatabaseCopyProcessor.InjectedSaveFailureCount = 10;

        var result = await PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath, cancellationToken: TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PendingDatabaseCopyOutcome.Rollback);
        result.RollbackSaveFailed.Should().BeTrue();

        // Die Datei auf dem Datenträger ist weiterhin valide JSON mit erhaltenem Kopiereintrag —
        // sie wurde niemals angetastet (die injizierten Fehler traten vor jedem Schreibzugriff auf).
        var reloaded = DatabasePathConfigurationStore.Load(context.ConfigurationFilePath);
        reloaded.PendingCopy.Should().NotBeNull("der Eintrag bleibt für den konvergenten nächsten Start erhalten");
        reloaded.Mode.Should().Be(DatabasePathMode.Custom);
    }

    /// <summary>Ordnung: Die Kopie beginnt erst nach dem (simulierten) Prozessende der Altinstanz.</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldWaitForSourceProcessExit_BeforeCopying()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: true);

        // Die eigene Test-PID referenziert einen laufenden Prozess — der Wait-Seam steuert das Ergebnis.
        Environment.SetEnvironmentVariable(
            PendingDatabaseCopyProcessor.RestartWaitPidVariable,
            Environment.ProcessId.ToString());

        var waitInvokedBeforeCopy = false;
        var copyStarted = false;
        PendingDatabaseCopyProcessor.WaitForProcessExitOverride = (pid, timeout, ct) =>
        {
            waitInvokedBeforeCopy = !copyStarted;
            return Task.FromResult(true);
        };
        PendingDatabaseCopyProcessor.BeforeStepHook = step =>
        {
            if (step == "copy")
            {
                copyStarted = true;
            }
        };

        var result = await PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath, cancellationToken: TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PendingDatabaseCopyOutcome.Success);
        waitInvokedBeforeCopy.Should().BeTrue("die Kopie darf erst nach dem Prozessende-Wait beginnen");
    }

    /// <summary>Zeitüberschreitung des Prozessende-Waits: Kopierfehler → Rollback.</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldRollback_WhenWaitTimesOut()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: true);

        Environment.SetEnvironmentVariable(
            PendingDatabaseCopyProcessor.RestartWaitPidVariable,
            Environment.ProcessId.ToString());

        PendingDatabaseCopyProcessor.WaitForProcessExitOverride = (pid, timeout, ct) => Task.FromResult(false);

        var result = await PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath, cancellationToken: TestContext.Current.CancellationToken);

        result.Outcome.Should().Be(PendingDatabaseCopyOutcome.Rollback);
        File.Exists(context.TargetPath).Should().BeFalse();
    }

    /// <summary>Exception-breite Catch-Regel: Auch eine nicht vorhergesehene Ausnahme wird zu
    /// Rollback + Fehlerergebnis statt den Startprozess abstürzen zu lassen.</summary>
    [Fact]
    public async Task ProcessPendingCopy_ShouldNeverThrow_WhenUnexpectedExceptionOccurs()
    {
        using var temp = new TempDirectory();
        var context = CreateCopyContext(temp, createSource: true);

        PendingDatabaseCopyProcessor.BeforeStepHook = step =>
        {
            if (step == "validate")
            {
                throw new InvalidOperationException("Unvorhergesehener injizierter Fehler.");
            }
        };

        var act = () => PendingDatabaseCopyProcessor.ProcessPendingCopyAsync(context.Configuration, context.ConfigurationFilePath);

        var result = await act.Should().NotThrowAsync();
        result.Subject.Outcome.Should().Be(PendingDatabaseCopyOutcome.Rollback);
        result.Subject.Reason.Should().Contain("Unvorhergesehener injizierter Fehler");
    }

    private sealed class CopyTestContext
    {
        public required DatabasePathConfiguration Configuration { get; init; }
        public required string ConfigurationFilePath { get; init; }
        public required string SourcePath { get; init; }
        public required string TargetPath { get; init; }
        public required string TempCopyPath { get; init; }
    }

    private static CopyTestContext CreateCopyContext(TempDirectory temp, bool createSource)
    {
        var sourcePath = Path.Combine(temp.Path, "quelle", "softwareschmiede.db");
        var targetPath = Path.Combine(temp.Path, "ziel", "softwareschmiede.db");
        var tempCopyPath = targetPath + ".copying-" + Guid.NewGuid().ToString("N");
        var configurationFilePath = Path.Combine(temp.Path, "database-path-test.json");

        if (createSource)
        {
            CreateSourceDatabase(sourcePath);
        }

        var configuration = new DatabasePathConfiguration
        {
            Mode = DatabasePathMode.Custom,
            CustomPath = targetPath,
            PendingCopy = new PendingDatabaseCopy
            {
                SourcePath = sourcePath,
                TargetPath = targetPath,
                TempCopyPath = tempCopyPath,
                PreviousMode = DatabasePathMode.Automatic,
                PreviousCustomPath = null
            }
        };
        DatabasePathConfigurationStore.Save(configuration, configurationFilePath);

        return new CopyTestContext
        {
            Configuration = configuration,
            ConfigurationFilePath = configurationFilePath,
            SourcePath = sourcePath,
            TargetPath = targetPath,
            TempCopyPath = tempCopyPath
        };
    }

    private static void CreateSourceDatabase(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false
        }.ToString();
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        Execute(connection, "CREATE TABLE test (id INTEGER PRIMARY KEY, value TEXT);");
        Execute(connection, "INSERT INTO test (value) VALUES ('basis');");
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static List<string> ReadValues(string databasePath)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM test;";
        using var reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}
