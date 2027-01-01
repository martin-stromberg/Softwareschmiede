using FluentAssertions;
using Softwareschmiede.App;

namespace Softwareschmiede.Tests.App;

/// <summary>
/// Tests für den Datei-Sink von <see cref="Softwareschmiede.App.AppLoggingConfiguration"/> gegen reale
/// Dateien in temporären Verzeichnissen: größenbedingte Rollierung und Retention.
/// </summary>
[OsInterface]
public sealed class AppLoggingConfigurationTests_FileSink : AppLoggingConfigurationTestBase
{
    /// <summary>
    /// Mit kleinem Größenlimit entstehen mehrere sequenznummerierte Dateien am selben Tag, das Logging
    /// läuft in der neuesten Datei weiter und jede größenbedingte Datei zählt einzeln gegen das Retention-Limit.
    /// </summary>
    [Fact]
    public void FileSink_WithSmallSizeLimit_RollsMultipleTimesAndAppliesRetention()
    {
        var logDirectory = CreateTempLogDirectory();
        const long fileSizeLimitBytes = 4096;
        const int retainedFileCountLimit = 3;

        var logger = AppLoggingConfiguration
            .CreateLoggerConfiguration(
                logDirectory,
                efCoreCommandLoggingEnabled: false,
                fileSizeLimitBytes: fileSizeLimitBytes,
                retainedFileCountLimit: retainedFileCountLimit)
            .CreateLogger();

        // Jeder Eintrag ist durch das Padding ca. 250 Bytes groß; 150 Einträge ergeben ca. 37 KiB
        // Gesamtvolumen und damit bei 4 KiB Limit mehrfache Rollierung weit über das Retention-Limit hinaus.
        var padding = new string('x', 200);
        for (var index = 0; index < 150; index++)
        {
            logger.Information("Rollierungsmarker-{Index:D4}-{Padding}", index, padding);
        }

        var lastMarker = "Endmarker-nach-letzter-Rollierung";
        logger.Information("{LastMarker}-{Padding}", lastMarker, padding);
        logger.Dispose();

        var files = Directory.GetFiles(logDirectory, "softwareschmiede-*.log");

        files.Length.Should().BeGreaterThan(1, "das kleine Größenlimit muss mehrere größenbedingte Rollierungen auslösen");
        files.Length.Should().BeLessThanOrEqualTo(retainedFileCountLimit,
            "jede größenbedingte Sequenzdatei zählt einzeln gegen retainedFileCountLimit");
        files.Should().Contain(f => Path.GetFileNameWithoutExtension(f).Contains('_'),
            "größenbedingte Rollierung erzeugt sequenznummerierte Dateien wie softwareschmiede-YYYYMMDD_001.log");

        var allContent = ReadAllLogFiles(logDirectory);
        allContent.Should().Contain(lastMarker, "das Logging darf am Größenlimit nicht still stehen bleiben");
        allContent.Should().NotContain("Rollierungsmarker-0000-",
            "die ältesten Dateien müssen von der Retention gelöscht worden sein");

        var newestFile = files.OrderByDescending(File.GetLastWriteTimeUtc).First();
        File.ReadAllText(newestFile).Should().Contain(lastMarker,
            "neue Ereignisse werden in der neuesten sequenznummerierten Datei fortgeschrieben");
    }
}
