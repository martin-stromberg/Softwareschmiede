using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;
using Softwareschmiede.App;

namespace Softwareschmiede.Tests.App;

/// <summary>
/// Gemeinsame Basis für die thematisch aufgeteilten Testklassen von
/// <see cref="Softwareschmiede.App.AppLoggingConfiguration"/>: Verwaltung temporärer Log-Verzeichnisse
/// sowie Helfer zum Schreiben von Microsoft-Logging-Events und zum Einlesen aller Log-Dateien.
/// </summary>
public abstract class AppLoggingConfigurationTestBase : IDisposable
{
    private readonly List<string> _tempDirectories = new();

    /// <summary>Entfernt alle temporären Testverzeichnisse nach dem Test.</summary>
    public void Dispose()
    {
        foreach (var directory in _tempDirectories)
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Stellt ein isoliertes temporäres Verzeichnis bereit, das nach dem Test entfernt wird.</summary>
    protected string CreateTempLogDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "app-logging-config-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        _tempDirectories.Add(directory);
        return directory;
    }

    /// <summary>
    /// Bindet eine lokale Serilog-Konfiguration über <c>AddSerilog</c> an einen Microsoft-<c>ILogger</c>
    /// und schreibt eindeutige Testmeldungen mit exakten Kategorien: Information, Warning und Error in der
    /// EF-Core-Command-Kategorie sowie eine Information in einer anwendungseigenen Kategorie.
    /// </summary>
    protected static void WriteMicrosoftLoggerEvents(Serilog.Core.Logger serilogLogger, string markerSuffix)
    {
        using var factory = new LoggerFactory();
        factory.AddSerilog(serilogLogger, dispose: false);

        var efLogger = factory.CreateLogger(AppLoggingConfiguration.EfCoreCommandCategory);
        efLogger.LogInformation("EF-INFO-{MarkerSuffix}", markerSuffix);
        efLogger.LogWarning("EF-WARN-{MarkerSuffix}", markerSuffix);
        efLogger.LogError("EF-ERROR-{MarkerSuffix}", markerSuffix);

        var appLogger = factory.CreateLogger("Softwareschmiede.Tests.BeispielAnwendungsKategorie");
        appLogger.LogInformation("APP-INFO-{MarkerSuffix}", markerSuffix);
    }

    /// <summary>Liest alle <c>softwareschmiede-*.log</c>-Dateien eines temporären Verzeichnisses nach Dispose des Loggers.</summary>
    protected static string ReadAllLogFiles(string logDirectory)
    {
        var contents = new System.Text.StringBuilder();
        foreach (var file in Directory.GetFiles(logDirectory, "softwareschmiede-*.log").OrderBy(f => f, StringComparer.Ordinal))
        {
            contents.Append(File.ReadAllText(file));
        }

        return contents.ToString();
    }
}
