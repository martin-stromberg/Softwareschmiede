using System.IO;
using Serilog;
using Serilog.Events;

namespace Softwareschmiede.App;

/// <summary>
/// Zentrale Fabrik für die produktive Serilog-<see cref="LoggerConfiguration"/> der Anwendung.
/// Kapselt die Grenzwerte des File-Sinks (Größenlimit, Rollierung, Retention) sowie den
/// EF-Core-Command-Override samt Auswertung des Diagnose-Umgebungsschalters, damit dieselbe
/// Konfiguration in Tests mit kleinen Limits reproduzierbar ausgeführt werden kann.
/// </summary>
internal static class AppLoggingConfiguration
{
    /// <summary>Maximale Größe einer einzelnen Logdatei in Bytes (100 MiB); bei Erreichen wird in eine sequenznummerierte Folgedatei rolliert.</summary>
    internal const long FileSizeLimitBytes = 100L * 1024 * 1024;

    /// <summary>Anzahl aller aufbewahrten Logdateien einschließlich Sequenzdateien und aktueller Datei.</summary>
    internal const int RetainedFileCountLimit = 14;

    /// <summary>Microsoft-Logging-Kategorie der EF-Core-<c>Executed DbCommand</c>-Meldungen.</summary>
    internal const string EfCoreCommandCategory = "Microsoft.EntityFrameworkCore.Database.Command";

    /// <summary>Name der Umgebungsvariable, mit der detaillierte EF-Core-Command-Logs temporär aktiviert werden (nur der Wert <c>1</c>).</summary>
    internal const string EfCoreCommandLoggingEnvironmentVariable = "SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING";

    private const string LogFileName = "softwareschmiede-.log";

    /// <summary>
    /// Wertet den Diagnose-Umgebungsschalter <see cref="EfCoreCommandLoggingEnvironmentVariable"/> aus.
    /// Nur exakt der Wert <c>1</c> aktiviert detaillierte EF-Core-Command-Logs; nicht gesetzt, leer
    /// oder jeder andere Wert bedeutet deaktiviert.
    /// </summary>
    internal static bool IsEfCoreCommandLoggingEnabled()
        => Environment.GetEnvironmentVariable(EfCoreCommandLoggingEnvironmentVariable) == "1";

    /// <summary>
    /// Erzeugt die produktive <see cref="LoggerConfiguration"/>: globales Minimum-Level <c>Information</c>,
    /// enger Override der EF-Core-Command-Kategorie auf <c>Warning</c> (bzw. <c>Information</c> bei aktivierter
    /// Diagnose), Console-Sink und täglich rollierender File-Sink mit Größenlimit, sequenznummerierter
    /// Rollierung am Größenlimit und dateibasierter Retention.
    /// </summary>
    /// <param name="logDirectory">Verzeichnis, in das die Logdateien geschrieben werden.</param>
    /// <param name="efCoreCommandLoggingEnabled">Optionaler expliziter Diagnosewert; <c>null</c> wertet den Umgebungsschalter über <see cref="IsEfCoreCommandLoggingEnabled"/> aus.</param>
    /// <param name="fileSizeLimitBytes">Optional übersteuerbares Größenlimit (für Tests); Standard ist <see cref="FileSizeLimitBytes"/>.</param>
    /// <param name="retainedFileCountLimit">Optional übersteuerbares Retention-Limit (für Tests); Standard ist <see cref="RetainedFileCountLimit"/>.</param>
    internal static LoggerConfiguration CreateLoggerConfiguration(
        string logDirectory,
        bool? efCoreCommandLoggingEnabled = null,
        long? fileSizeLimitBytes = null,
        int? retainedFileCountLimit = null)
    {
        var efCommandDiagnosticsEnabled = efCoreCommandLoggingEnabled ?? IsEfCoreCommandLoggingEnabled();

        return new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override(
                EfCoreCommandCategory,
                efCommandDiagnosticsEnabled ? LogEventLevel.Information : LogEventLevel.Warning)
            .WriteTo.Console()
            .WriteTo.File(
                Path.Combine(logDirectory, LogFileName),
                rollingInterval: RollingInterval.Day,
                fileSizeLimitBytes: fileSizeLimitBytes ?? FileSizeLimitBytes,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: retainedFileCountLimit ?? RetainedFileCountLimit);
    }
}
