using System.Globalization;
using FluentAssertions;
using Softwareschmiede.App.Localization;

namespace Softwareschmiede.Tests.App.Localization;

/// <summary>Kulturauflösung der lokalisierten UI-Texte: Die Testassembly läuft
/// assembly-weit unter der deutschen Kultur (siehe <c>TestCultureInitializer</c>),
/// damit die deutschsprachigen Erwartungen der Suite deterministisch sind. Diese Tests
/// prüfen kontrolliert die Gegenrichtung: Unter englischer UI-Kultur greifen die
/// en-Satelliten, unter deutscher und unter nicht englischer Kultur die deutschen
/// neutralen Ressourcen. Die Kultur wird je Testfall gesichert und wiederhergestellt.</summary>
public sealed class UiStringsTests
{
    /// <summary>Die assembly-weite Kulturfestlegung liefert ohne weiteres Zutun die
    /// deutschen neutralen Ressourcen — die Grundannahme der gesamten Suite.</summary>
    [Fact]
    public void UiStrings_UnderPinnedGermanCulture_ResolvesGermanNeutralResources()
    {
        CultureInfo.CurrentUICulture.Name.Should().StartWith("de",
            "die Testassembly ist kulturseitig auf Deutsch festgelegt");
        UiStrings.Get("Orch_PluginStatusActiveFormat").Should().Be("Plugin: {0} — aktiv");
        UiStrings.Get("Orch_StatusFaulted").Should().Be("Fehlerhaft");
    }

    /// <summary>Unter englischer UI-Kultur greifen die en-Satelliten — genau das
    /// Produktverhalten, das auf en-US-CI-Runnern ohne Kulturfestlegung die
    /// deutschsprachigen Erwartungen der Suite bricht.</summary>
    [Fact]
    public void UiStrings_UnderEnglishCulture_ResolvesEnglishSatelliteResources()
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");

            UiStrings.Get("Orch_PluginStatusActiveFormat").Should().Be("Plugin: {0} — active");
            UiStrings.Get("Orch_StatusFaulted").Should().Be("Faulted");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }

        UiStrings.Get("Orch_StatusFaulted").Should().Be("Fehlerhaft",
            "die Wiederherstellung der ursprünglichen Kultur greift unmittelbar");
    }

    /// <summary>Kulturen ohne eigene Satelliten-Ressource fallen auf die deutschen
    /// neutralen Ressourcen zurück statt leere oder englische Texte zu zeigen.</summary>
    [Fact]
    public void UiStrings_UnderUnsupportedCulture_FallsBackToGermanNeutralResources()
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");

            UiStrings.Get("Orch_StatusFaulted").Should().Be("Fehlerhaft");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }
}
