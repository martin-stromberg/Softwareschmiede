using FluentAssertions;

namespace Softwareschmiede.Tests.E2E;

/// <summary>Tests für <see cref="AppStartupLogInspector"/> gegen synthetische Log-Dateien.</summary>
[OsInterface]
public sealed class AppStartupLogInspectorTests : IDisposable
{
    private readonly string _logDirectory;

    /// <summary>Erstellt ein temporäres Log-Verzeichnis für den Test.</summary>
    public AppStartupLogInspectorTests()
    {
        _logDirectory = Path.Combine(Path.GetTempPath(), "app-startup-log-inspector-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_logDirectory);
    }

    /// <summary>Löscht das temporäre Log-Verzeichnis nach dem Test.</summary>
    public void Dispose()
    {
        if (Directory.Exists(_logDirectory))
            Directory.Delete(_logDirectory, recursive: true);
    }

    /// <summary>CheckAppStartupException liefert den Fehlerauszug, wenn eine MainWindow-Fehlersignatur enthalten ist.</summary>
    [Fact]
    public void CheckAppStartupException_DetectsMainWindowError()
    {
        // Serilog-Standardformat (Serilog.Sinks.File-Default-Template): "yyyy-MM-dd HH:mm:ss.fff zzz [LVL] Message".
        var logContent = "2026-07-10 10:30:45.100 +02:00 [INF] Application started.\n" +
                          "2026-07-10 10:30:46.200 +02:00 [ERR] MainWindow konnte nicht angezeigt werden.\n";

        var result = AppStartupLogInspector.CheckAppStartupException(logContent);

        result.Should().Contain("MainWindow konnte nicht angezeigt werden.");
    }

    /// <summary>CheckAppStartupException liefert null, wenn kein [ERR]/[FTL]-Eintrag im Log enthalten ist.</summary>
    [Fact]
    public void CheckAppStartupException_WithoutError_ReturnsNull()
    {
        var logContent = "2026-07-10 10:30:45.100 +02:00 [INF] Application started.\n" +
                          "2026-07-10 10:30:46.200 +02:00 [INF] MainWindow angezeigt.\n";

        var result = AppStartupLogInspector.CheckAppStartupException(logContent);

        result.Should().BeNull();
    }

    /// <summary>GetNewEntries wertet nur den nach dem Snapshot-Offset angehängten Inhalt aus, alte Zeilen werden ignoriert.</summary>
    [Fact]
    public void GetNewEntries_ReadsOnlyContentAfterOffset()
    {
        var logFile = Path.Combine(_logDirectory, "softwareschmiede-20260710.log");
        File.WriteAllText(logFile, "2026-07-10 10:00:00.000 +02:00 [INF] Alte Zeile.\n");
        var snapshot = AppStartupLogInspector.Snapshot(_logDirectory);

        File.AppendAllText(logFile, "2026-07-10 10:00:01.000 +02:00 [ERR] Neue Fehlerzeile.\n");

        var result = AppStartupLogInspector.GetNewEntries(_logDirectory, snapshot);

        result.Should().NotContain("Alte Zeile.");
        result.Should().Contain("Neue Fehlerzeile.");
    }

    /// <summary>GetNewEntries liefert einen leeren String, wenn das Log-Verzeichnis nicht existiert.</summary>
    [Fact]
    public void GetNewEntries_NoDirectory_ReturnsEmpty()
    {
        var missingDirectory = Path.Combine(_logDirectory, "existiert-nicht");

        var result = AppStartupLogInspector.GetNewEntries(missingDirectory, new LogSnapshot(null, 0));

        result.Should().BeEmpty();
    }

    /// <summary>
    /// Ein leerer Snapshot (zum Snapshot-Zeitpunkt existierte keine Log-Datei) bedeutet, dass alle
    /// vorhandenen Log-Dateien neue Daten sind: Sie müssen vollständig und in chronologischer
    /// Reihenfolge gelesen werden — auch Fehler in einer früheren neuen Datei dürfen nicht verloren gehen.
    /// </summary>
    [Fact]
    public void GetNewEntries_EmptySnapshot_ReadsAllFilesInChronologicalOrder()
    {
        var olderLog = Path.Combine(_logDirectory, "softwareschmiede-20260708.log");
        var newLog = Path.Combine(_logDirectory, "softwareschmiede-20260710.log");
        File.WriteAllText(olderLog, "[ERR] Fehler in der frueheren neuen Datei.\n");
        File.WriteAllText(newLog, "Inhalt der spaeteren neuen Datei.\n");
        File.SetLastWriteTimeUtc(olderLog, DateTime.UtcNow.AddMinutes(-10));
        File.SetLastWriteTimeUtc(newLog, DateTime.UtcNow);

        var result = AppStartupLogInspector.GetNewEntries(_logDirectory, new LogSnapshot(null, 0));

        result.Should().Contain("[ERR] Fehler in der frueheren neuen Datei.",
            "ein leerer Snapshot bedeutet: alle nach dem Snapshot vorhandenen Dateien sind neue Daten");
        result.Should().Contain("Inhalt der spaeteren neuen Datei.");
        result.IndexOf("[ERR] Fehler in der frueheren neuen Datei.", StringComparison.Ordinal)
            .Should().BeLessThan(result.IndexOf("Inhalt der spaeteren neuen Datei.", StringComparison.Ordinal),
                "die Dateien müssen in chronologischer Reihenfolge aneinandergehängt werden");
    }

    /// <summary>
    /// Wurde die ursprünglich vorhandene Snapshot-Datei zwischenzeitlich gelöscht (z. B. durch die
    /// Retention), können die verbleibenden Dateien teilweise älter als der Snapshot sein — dann wird
    /// wie bisher nur die zuletzt geänderte Datei ab Dateianfang gelesen.
    /// </summary>
    [Fact]
    public void GetNewEntries_SnapshotFileDeleted_ReadsLatestFileFromStart()
    {
        var olderLog = Path.Combine(_logDirectory, "softwareschmiede-20260708.log");
        File.WriteAllText(olderLog, "Aeltere Datei, aelter als der Snapshot.");
        File.SetLastWriteTimeUtc(olderLog, DateTime.UtcNow.AddMinutes(-10));

        var snapshotLog = Path.Combine(_logDirectory, "softwareschmiede-20260709.log");
        File.WriteAllText(snapshotLog, "Snapshot-Datei.");
        var snapshot = AppStartupLogInspector.Snapshot(_logDirectory);

        File.Delete(snapshotLog);

        var newLog = Path.Combine(_logDirectory, "softwareschmiede-20260710.log");
        File.WriteAllText(newLog, "[ERR] Fehler nach dem Snapshot.");
        File.SetLastWriteTimeUtc(newLog, DateTime.UtcNow);

        var result = AppStartupLogInspector.GetNewEntries(_logDirectory, snapshot);

        result.Should().Be("[ERR] Fehler nach dem Snapshot.",
            "bei gelöschter Snapshot-Datei wird nur die zuletzt geänderte Datei gelesen, da übrige Dateien älter als der Snapshot sein können");
    }

    /// <summary>
    /// Bei einem Log-Rollover zwischen Snapshot und Auswertung (neue, "jüngere" Datei entsteht, z. B. durch
    /// Tageswechsel) darf der Byte-Offset der alten Datei nicht auf die neue Datei angewandt werden — sonst
    /// würde deren Anfang (inkl. eines dortigen Startup-Fehlers) übersprungen. GetNewEntries muss bei
    /// abweichendem Dateipfad ab Anfang der neuen Datei lesen.
    /// </summary>
    [Fact]
    public void GetNewEntries_AtLogRollover_ReadsNewFileFromStart()
    {
        var oldLog = Path.Combine(_logDirectory, "softwareschmiede-20260710.log");
        File.WriteAllText(oldLog, new string('A', 200) + "\n");
        var snapshot = AppStartupLogInspector.Snapshot(_logDirectory);

        // Rollover: eine neue, jüngere Datei entsteht. Deren Anfang (die ERR-Zeile) liegt innerhalb
        // der ersten `snapshot.Offset` Bytes — würde der alte Offset fälschlich angewandt, ginge sie verloren.
        var newLog = Path.Combine(_logDirectory, "softwareschmiede-20260711.log");
        File.WriteAllText(newLog, "[ERR] MainWindow konnte nicht angezeigt werden.\n" + new string('B', 300));
        File.SetLastWriteTimeUtc(oldLog, DateTime.UtcNow.AddMinutes(-1));
        File.SetLastWriteTimeUtc(newLog, DateTime.UtcNow);

        var result = AppStartupLogInspector.GetNewEntries(_logDirectory, snapshot);

        result.Should().Contain("[ERR] MainWindow konnte nicht angezeigt werden.");
    }

    /// <summary>
    /// Bei größenbedingter Rollierung entstehen sequenznummerierte Dateien (z. B. softwareschmiede-YYYYMMDD_001.log).
    /// Das Suchmuster muss sie erfassen und die Auswahl über LastWriteTimeUtc die neueste Sequenzdatei lesen,
    /// damit die Startup-Diagnose auch nach einer Größenrollierung funktioniert.
    /// </summary>
    [Fact]
    public void GetNewEntries_WithSizeRolledSequenceFile_SelectsNewestFile()
    {
        var baseLog = Path.Combine(_logDirectory, "softwareschmiede-20260710.log");
        File.WriteAllText(baseLog, "Basis-Datei vor Groessenrollierung.\n");
        var snapshot = AppStartupLogInspector.Snapshot(_logDirectory);

        var sequenceLog = Path.Combine(_logDirectory, "softwareschmiede-20260710_001.log");
        File.WriteAllText(sequenceLog, "[ERR] MainWindow konnte nicht angezeigt werden.\nNeue Inhalte der Sequenzdatei.\n");
        File.SetLastWriteTimeUtc(baseLog, DateTime.UtcNow.AddMinutes(-1));
        File.SetLastWriteTimeUtc(sequenceLog, DateTime.UtcNow);

        var result = AppStartupLogInspector.GetNewEntries(_logDirectory, snapshot);

        result.Should().Contain("[ERR] MainWindow konnte nicht angezeigt werden.",
            "die Startup-Diagnose muss Fehler aus der neuesten sequenznummerierten Datei lesen");
        result.Should().NotContain("Basis-Datei vor Groessenrollierung.",
            "die aeltere Basis-Datei desselben Tages darf nicht mehr ausgewertet werden");
    }

    /// <summary>
    /// Werden nach dem Snapshot noch Fehlerzeilen in die Snapshot-Datei geschrieben, bevor die größenbedingte
    /// Sequenzdatei entsteht, muss GetNewEntries sowohl den Rest der Snapshot-Datei ab Offset als auch den
    /// vollständigen Inhalt der Sequenzdatei liefern — die Zeilen der alten Datei dürfen nicht verloren gehen.
    /// </summary>
    [Fact]
    public void GetNewEntries_SizeRollAfterAppendingToSnapshotFile_ReadsRemainderOfSnapshotFileAndSequenceFile()
    {
        var baseLog = Path.Combine(_logDirectory, "softwareschmiede-20260710.log");
        File.WriteAllText(baseLog, "Basis vor Snapshot.\n");
        var snapshot = AppStartupLogInspector.Snapshot(_logDirectory);

        File.AppendAllText(baseLog, "[ERR] Fehler nach Snapshot in alter Datei.\n");

        var sequenceLog = Path.Combine(_logDirectory, "softwareschmiede-20260710_001.log");
        File.WriteAllText(sequenceLog, "Inhalt der Sequenzdatei.\n");
        File.SetLastWriteTimeUtc(baseLog, DateTime.UtcNow.AddMinutes(-1));
        File.SetLastWriteTimeUtc(sequenceLog, DateTime.UtcNow);

        var result = AppStartupLogInspector.GetNewEntries(_logDirectory, snapshot);

        result.Should().Contain("[ERR] Fehler nach Snapshot in alter Datei.",
            "nach dem Snapshot in die alte Datei geschriebene Zeilen dürfen bei der Rollierung nicht verloren gehen");
        result.Should().Contain("Inhalt der Sequenzdatei.",
            "der vollständige Inhalt der später entstandenen Sequenzdatei muss berücksichtigt werden");
        result.Should().NotContain("Basis vor Snapshot.",
            "Inhalt von vor dem Snapshot darf nicht erneut ausgewertet werden");
    }

    /// <summary>
    /// Bei mehreren chronologisch aufeinanderfolgenden Dateien (Sequenzdateien desselben Tages und Datei
    /// des Folgetags) müssen die Inhalte in ihrer Entstehungsreihenfolge aneinandergehängt werden:
    /// Rest der Snapshot-Datei, dann Sequenzdateien nach Nummer, dann die Datei des Folgetags.
    /// </summary>
    [Fact]
    public void GetNewEntries_MultipleLaterFiles_ReadsInChronologicalOrder()
    {
        var baseLog = Path.Combine(_logDirectory, "softwareschmiede-20260710.log");
        File.WriteAllText(baseLog, "Basis vor Snapshot.\n");
        var snapshot = AppStartupLogInspector.Snapshot(_logDirectory);

        File.AppendAllText(baseLog, "Rest der Basisdatei.\n");
        File.WriteAllText(Path.Combine(_logDirectory, "softwareschmiede-20260710_001.log"), "Erste Sequenzdatei.\n");
        File.WriteAllText(Path.Combine(_logDirectory, "softwareschmiede-20260710_002.log"), "Zweite Sequenzdatei.\n");
        File.WriteAllText(Path.Combine(_logDirectory, "softwareschmiede-20260711.log"), "Datei des Folgetags.\n");

        var result = AppStartupLogInspector.GetNewEntries(_logDirectory, snapshot);

        result.Should().NotContain("Basis vor Snapshot.");
        var remainderIndex = result.IndexOf("Rest der Basisdatei.", StringComparison.Ordinal);
        var firstSequenceIndex = result.IndexOf("Erste Sequenzdatei.", StringComparison.Ordinal);
        var secondSequenceIndex = result.IndexOf("Zweite Sequenzdatei.", StringComparison.Ordinal);
        var nextDayIndex = result.IndexOf("Datei des Folgetags.", StringComparison.Ordinal);

        remainderIndex.Should().BeGreaterThanOrEqualTo(0, "der Rest der Snapshot-Datei muss enthalten sein");
        firstSequenceIndex.Should().BeGreaterThan(remainderIndex, "die erste Sequenzdatei entsteht nach der Basisdatei");
        secondSequenceIndex.Should().BeGreaterThan(firstSequenceIndex, "die zweite Sequenzdatei entsteht nach der ersten");
        nextDayIndex.Should().BeGreaterThan(secondSequenceIndex, "die Datei des Folgetags entsteht nach allen Sequenzdateien des Vortags");
    }

    /// <summary>
    /// Wird zwischen Snapshot und Auswertung keine neue Datei angelegt (dieselbe Datei bleibt die neueste),
    /// muss der Offset weiterhin angewandt werden, damit alte Zeilen nicht erneut als "neu" gemeldet werden.
    /// </summary>
    [Fact]
    public void GetNewEntries_WithoutRollover_AppliesOffsetStillAn()
    {
        var logFile = Path.Combine(_logDirectory, "softwareschmiede-20260710.log");
        File.WriteAllText(logFile, "Alte Zeile.\n");
        var snapshot = AppStartupLogInspector.Snapshot(_logDirectory);

        File.AppendAllText(logFile, "Neue Zeile.\n");

        var result = AppStartupLogInspector.GetNewEntries(_logDirectory, snapshot);

        result.Should().NotContain("Alte Zeile.");
        result.Should().Contain("Neue Zeile.");
    }
}
