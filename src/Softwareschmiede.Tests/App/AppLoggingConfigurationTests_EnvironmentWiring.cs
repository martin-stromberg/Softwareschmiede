using FluentAssertions;
using Softwareschmiede.App;

namespace Softwareschmiede.Tests.App;

/// <summary>
/// Tests für die Verdrahtung Umgebungsvariable → Fabrikparameter von
/// <see cref="Softwareschmiede.App.AppLoggingConfiguration.CreateLoggerConfiguration"/>.
/// </summary>
[OsInterface]
public sealed class AppLoggingConfigurationTests_EnvironmentWiring : AppLoggingConfigurationTestBase
{
    /// <summary>
    /// Bei gesetzter Umgebungsvariable <c>1</c> lässt die Konfiguration ohne expliziten Diagnoseparameter
    /// EF-Core-Command-Informationen durch — die Fabrik wertet den Umgebungsschalter selbst aus.
    /// </summary>
    [Fact]
    public void CreateLoggerConfiguration_EnvironmentVariableOne_ActivatesEfCoreCommandLogging()
    {
        var originalValue = Environment.GetEnvironmentVariable(AppLoggingConfiguration.EfCoreCommandLoggingEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(AppLoggingConfiguration.EfCoreCommandLoggingEnvironmentVariable, "1");

            var logDirectory = CreateTempLogDirectory();
            var markerSuffix = Guid.NewGuid().ToString("N");
            var logger = AppLoggingConfiguration
                .CreateLoggerConfiguration(logDirectory)
                .CreateLogger();
            WriteMicrosoftLoggerEvents(logger, markerSuffix);
            logger.Dispose();

            ReadAllLogFiles(logDirectory).Should().Contain("EF-INFO-" + markerSuffix,
                "bei gesetzter Umgebungsvariable '1' lässt die Standardkonfiguration EF-Command-Informationen durch");
        }
        finally
        {
            Environment.SetEnvironmentVariable(AppLoggingConfiguration.EfCoreCommandLoggingEnvironmentVariable, originalValue);
        }
    }
}
