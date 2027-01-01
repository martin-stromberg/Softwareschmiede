using FluentAssertions;
using Softwareschmiede.App;

namespace Softwareschmiede.Tests.App;

/// <summary>
/// Tests für die reine Auswertefunktion <see cref="AppLoggingConfiguration.IsEfCoreCommandLoggingEnabled"/>:
/// die Wertematrix des Diagnose-Umgebungsschalters.
/// </summary>
[OsInterface]
public sealed class AppLoggingConfigurationTests_IsEfCoreCommandLoggingEnabled
{
    /// <summary>
    /// Nur exakt der Wert <c>1</c> der Umgebungsvariable aktiviert die EF-Command-Diagnose; nicht gesetzt,
    /// leer oder andere Werte sind deaktiviert.
    /// </summary>
    [Fact]
    public void IsEfCoreCommandLoggingEnabled_OnlyExactValueOneActivates()
    {
        var originalValue = Environment.GetEnvironmentVariable(AppLoggingConfiguration.EfCoreCommandLoggingEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(AppLoggingConfiguration.EfCoreCommandLoggingEnvironmentVariable, "1");
            AppLoggingConfiguration.IsEfCoreCommandLoggingEnabled().Should().BeTrue(
                "nur exakt der Wert '1' aktiviert die Diagnose");

            foreach (var deactivatedValue in new string?[] { null, "", "0", "true", "2" })
            {
                Environment.SetEnvironmentVariable(AppLoggingConfiguration.EfCoreCommandLoggingEnvironmentVariable, deactivatedValue);
                AppLoggingConfiguration.IsEfCoreCommandLoggingEnabled().Should().BeFalse(
                    $"der Wert '{deactivatedValue ?? "<nicht gesetzt>"}' darf die Diagnose nicht aktivieren");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(AppLoggingConfiguration.EfCoreCommandLoggingEnvironmentVariable, originalValue);
        }
    }
}
