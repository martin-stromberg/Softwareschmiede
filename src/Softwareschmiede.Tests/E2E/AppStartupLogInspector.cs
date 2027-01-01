namespace Softwareschmiede.Tests.E2E;

/// <summary>
/// Reine Hilfsklasse zum Auslesen und Filtern der Anwendungs-Log-Dateien während E2E-Tests.
/// Trennt die parse-Logik von der FlaUI-/Prozess-Steuerung in <see cref="WpfTestBase"/>, damit sie
/// ohne laufende App unit-testbar bleibt.
/// </summary>
internal static class AppStartupLogInspector
{
    private const string LogFileSearchPattern = "softwareschmiede-*.log";

    /// <summary>
    /// Ermittelt den aktuellen Byte-Offset (Länge) der neuesten Log-Datei in <paramref name="logDirectory"/>.
    /// Dient als Snapshot vor dem App-Start, damit spätere Auswertungen nur neu angehängte Zeilen betrachten.
    /// Merkt sich zusätzlich den Pfad der zum Snapshot-Zeitpunkt neuesten Datei, damit <see cref="GetNewEntries"/>
    /// bei einem zwischenzeitlichen Log-Rollover (z. B. Tageswechsel) den Offset nicht fälschlich auf eine
    /// andere, neu angelegte Datei anwendet.
    /// </summary>
    /// <param name="logDirectory">Verzeichnis mit den App-Log-Dateien.</param>
    /// <returns>Snapshot aus Dateipfad und Länge der neuesten Log-Datei, oder ein leerer Snapshot, falls keine Log-Datei existiert.</returns>
    internal static LogSnapshot Snapshot(string logDirectory)
    {
        var latestLogFile = FindLatestLogFile(logDirectory);
        return new LogSnapshot(latestLogFile?.FullName, latestLogFile?.Length ?? 0);
    }

    /// <summary>
    /// Liest den seit <paramref name="snapshot"/> angehängten Inhalt der Log-Dateien in
    /// <paramref name="logDirectory"/>. Die Dateien werden mit <see cref="FileShare.ReadWrite"/> geöffnet,
    /// da Serilog sie während des App-Laufs offen hält. Existiert die Snapshot-Datei noch, wird zunächst
    /// deren Rest ab dem Snapshot-Offset gelesen und danach der vollständige Inhalt aller chronologisch
    /// später entstandenen Log-Dateien angehängt — damit gehen bei einer größenbedingten Rollierung nach
    /// dem Snapshot keine Zeilen verloren, die noch in die alte Datei geschrieben wurden, bevor die
    /// Sequenzdatei entstand. Ein leerer Snapshot (zum Snapshot-Zeitpunkt existierte keine Log-Datei)
    /// bedeutet, dass alle vorhandenen Log-Dateien neue Daten sind — sie werden vollständig in
    /// chronologischer Reihenfolge gelesen. Existiert dagegen eine ursprünglich vorhandene Snapshot-Datei
    /// nicht mehr (etwa weil sie von der Retention gelöscht wurde), wird die zuletzt geänderte Datei ab
    /// Dateianfang gelesen, da der Offset einer anderen Datei keine Aussagekraft hat und die verbleibenden
    /// Dateien teilweise älter als der Snapshot sein können.
    /// </summary>
    /// <param name="logDirectory">Verzeichnis mit den App-Log-Dateien.</param>
    /// <param name="snapshot">Der zuvor per <see cref="Snapshot"/> erstellte Snapshot.</param>
    /// <returns>Seit dem Snapshot angehängter Inhalt, oder ein leerer String, falls keine Log-Datei existiert oder kein neuer Inhalt vorliegt.</returns>
    internal static string GetNewEntries(string logDirectory, LogSnapshot snapshot)
    {
        if (!Directory.Exists(logDirectory))
            return string.Empty;

        var logFiles = new DirectoryInfo(logDirectory)
            .GetFiles(LogFileSearchPattern)
            .ToList();
        if (logFiles.Count == 0)
            return string.Empty;

        logFiles.Sort((first, second) => CompareLogFileNamesChronologically(first.Name, second.Name));

        if (snapshot.FilePath is null)
        {
            var allNewContent = new System.Text.StringBuilder();
            foreach (var logFile in logFiles)
            {
                allNewContent.Append(ReadFileFromOffset(logFile.FullName, offset: 0));
            }

            return allNewContent.ToString();
        }

        var snapshotIndex = logFiles.FindIndex(file => string.Equals(file.FullName, snapshot.FilePath, StringComparison.OrdinalIgnoreCase));

        if (snapshotIndex < 0)
        {
            var latestLogFile = logFiles.OrderByDescending(file => file.LastWriteTimeUtc).First();
            return ReadFileFromOffset(latestLogFile.FullName, offset: 0);
        }

        var content = new System.Text.StringBuilder();
        content.Append(ReadFileFromOffset(logFiles[snapshotIndex].FullName, snapshot.Offset));
        for (var index = snapshotIndex + 1; index < logFiles.Count; index++)
        {
            content.Append(ReadFileFromOffset(logFiles[index].FullName, offset: 0));
        }

        return content.ToString();
    }

    /// <summary>
    /// Filtert aus <paramref name="logContent"/> die Startup-Fehlerzeilen (<c>[ERR]</c>/<c>[FTL]</c>).
    /// </summary>
    /// <param name="logContent">Log-Inhalt, z. B. das Ergebnis von <see cref="GetNewEntries"/>.</param>
    /// <returns>Zusammengefasster Diagnosetext der Fehlerzeilen, oder <c>null</c>, falls keine gefunden wurden.</returns>
    internal static string? CheckAppStartupException(string logContent)
    {
        if (string.IsNullOrWhiteSpace(logContent))
            return null;

        var errorLines = logContent
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.Contains("[ERR]", StringComparison.Ordinal) || line.Contains("[FTL]", StringComparison.Ordinal))
            .ToArray();

        return errorLines.Length == 0 ? null : string.Join(Environment.NewLine, errorLines);
    }

    private static FileInfo? FindLatestLogFile(string logDirectory)
    {
        if (!Directory.Exists(logDirectory))
            return null;

        return new DirectoryInfo(logDirectory)
            .GetFiles(LogFileSearchPattern)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static string ReadFileFromOffset(string filePath, long offset)
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var seekOffset = offset >= 0 && offset <= stream.Length ? offset : 0;
        stream.Seek(seekOffset, SeekOrigin.Begin);

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Ordnet Serilog-Dateinamen der Form <c>softwareschmiede-YYYYMMDD[_NNN].log</c> chronologisch:
    /// zuerst nach dem Datum, dann nach der größenbedingten Sequenznummer. Die Basisdatei eines Tages
    /// (ohne Sequenznummer) entsteht vor ihren Sequenzdateien und sortiert daher vor ihnen.
    /// Nicht dem Muster entsprechende Dateien sortieren vor allen Serilog-Dateien, untereinander ordinal.
    /// </summary>
    private static int CompareLogFileNamesChronologically(string firstName, string secondName)
    {
        var firstKey = GetChronologicalKey(firstName);
        var secondKey = GetChronologicalKey(secondName);

        var dateComparison = string.CompareOrdinal(firstKey.Date, secondKey.Date);
        if (dateComparison != 0)
            return dateComparison;

        var sequenceComparison = firstKey.Sequence.CompareTo(secondKey.Sequence);
        return sequenceComparison != 0
            ? sequenceComparison
            : string.CompareOrdinal(firstName, secondName);
    }

    private static (string Date, long Sequence) GetChronologicalKey(string fileName)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            fileName,
            @"^softwareschmiede-(\d{8})(?:_(\d+))?\.log$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!match.Success)
            return (string.Empty, -1);

        var sequence = match.Groups[2].Success
            ? long.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)
            : 0;
        return (match.Groups[1].Value, sequence);
    }
}

/// <summary>
/// Snapshot des Zustands der neuesten App-Log-Datei zu einem Zeitpunkt (Dateipfad und Byte-Offset).
/// Wird von <see cref="AppStartupLogInspector.Snapshot"/> erzeugt und an <see cref="AppStartupLogInspector.GetNewEntries"/>
/// übergeben, damit ein zwischenzeitlicher Log-Rollover erkannt werden kann.
/// </summary>
internal readonly record struct LogSnapshot
{
    /// <summary>Voller Pfad der zum Snapshot-Zeitpunkt neuesten Log-Datei, oder <c>null</c> wenn keine existierte.</summary>
    public string? FilePath { get; init; }

    /// <summary>Länge der Datei zum Snapshot-Zeitpunkt in Bytes.</summary>
    public long Offset { get; init; }

    /// <summary>Erstellt einen neuen Snapshot.</summary>
    /// <param name="filePath">Voller Pfad der zum Snapshot-Zeitpunkt neuesten Log-Datei, oder <c>null</c> wenn keine existierte.</param>
    /// <param name="offset">Länge der Datei zum Snapshot-Zeitpunkt in Bytes.</param>
    public LogSnapshot(string? filePath, long offset)
    {
        FilePath = filePath;
        Offset = offset;
    }
}
