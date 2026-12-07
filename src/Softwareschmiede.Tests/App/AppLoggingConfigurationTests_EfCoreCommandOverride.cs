using FluentAssertions;
using Softwareschmiede.App;

namespace Softwareschmiede.Tests.App;

/// <summary>
/// Tests für den EF-Core-Command-Override von <see cref="Softwareschmiede.App.AppLoggingConfiguration"/>:
/// Standard-Filterung der EF-Informationen und Durchschalten bei aktivierter Diagnose.
/// </summary>
[OsInterface]
public sealed class AppLoggingConfigurationTests_EfCoreCommandOverride : AppLoggingConfigurationTestBase
{
    /// <summary>
    /// Im Standard werden EF-Core-Command-Informationen gefiltert, während EF-Warnungen, EF-Fehler und
    /// anwendungseigene Informationen sichtbar bleiben.
    /// </summary>
    [Fact]
    public void EfCoreCommandOverride_Default_FiltersInformationButKeepsWarningsErrorsAndAppInfo()
    {
        var logDirectory = CreateTempLogDirectory();
        var markerSuffix = Guid.NewGuid().ToString("N");
        var logger = AppLoggingConfiguration
            .CreateLoggerConfiguration(logDirectory, efCoreCommandLoggingEnabled: false)
            .CreateLogger();
        WriteMicrosoftLoggerEvents(logger, markerSuffix);
        logger.Dispose();

        var content = ReadAllLogFiles(logDirectory);
        content.Should().NotContain("EF-INFO-" + markerSuffix,
            "EF-Core-Command-Meldungen auf Information werden im Standard gefiltert");
        content.Should().Contain("EF-WARN-" + markerSuffix,
            "EF-Core-Warnungen bleiben im Standard sichtbar");
        content.Should().Contain("EF-ERROR-" + markerSuffix,
            "EF-Core-Fehler bleiben im Standard sichtbar");
        content.Should().Contain("APP-INFO-" + markerSuffix,
            "anwendungseigene Informationen anderer Kategorien bleiben im Standard sichtbar");
    }

    /// <summary>
    /// Mit aktiviertem Diagnoseparameter werden EF-Core-Command-Meldungen auf Information geschrieben.
    /// </summary>
    [Fact]
    public void EfCoreCommandOverride_DiagnosticActivation_AllowsInformation()
    {
        var logDirectory = CreateTempLogDirectory();
        var markerSuffix = Guid.NewGuid().ToString("N");
        var logger = AppLoggingConfiguration
            .CreateLoggerConfiguration(logDirectory, efCoreCommandLoggingEnabled: true)
            .CreateLogger();
        WriteMicrosoftLoggerEvents(logger, markerSuffix);
        logger.Dispose();

        ReadAllLogFiles(logDirectory).Should().Contain("EF-INFO-" + markerSuffix,
            "bei aktivierter Diagnose werden EF-Core-Command-Meldungen auf Information geschrieben");
    }
}
