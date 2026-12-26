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

    /// <summary>Die deutschen neutralen Ressourcen und der englische Satellit besitzen exakt
    /// dieselben Schlüssel — ein fehlender en-Eintrag würde sonst unter en-US unübersetzte
    /// deutsche Projekttexte zeigen.</summary>
    [Fact]
    public void UiStrings_GermanAndEnglishResources_HaveIdenticalKeys()
    {
        var root = FindRepositoryRoot();
        var germanKeys = ReadResxKeys(Path.Combine(root, "src", "Softwareschmiede.App", "Localization", "UiStrings.resx"));
        var englishKeys = ReadResxKeys(Path.Combine(root, "src", "Softwareschmiede.App", "Localization", "UiStrings.en.resx"));

        englishKeys.Should().BeEquivalentTo(germanKeys,
            "jeder lokalisierte UI-Schlüssel muss in Deutsch und Englisch vorhanden sein");
    }

    /// <summary>Die im Projektchat sichtbaren Übersetzungen unterscheiden sich in Deutsch und Englisch —
    /// damit ist die geforderte echte Zweisprachigkeit stichprobenhaft abgesichert.</summary>
    [Fact]
    public void UiStrings_ProjectChatKeys_AreActuallyTranslated()
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            var germanTitle = UiStrings.Get("Orch_TranscriptTitle");
            var germanPromptTooltip = UiStrings.Get("Acp_PromptInputToolTip");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");

            UiStrings.Get("Orch_TranscriptTitle").Should().NotBe(germanTitle);
            UiStrings.Get("Orch_TranscriptTitle").Should().Be("Project chat");
            UiStrings.Get("Acp_PromptInputToolTip").Should().NotBe(germanPromptTooltip);
            UiStrings.Get("Acp_PromptInputToolTip").Should().Contain("Ctrl+Enter");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }

    private static IReadOnlyCollection<string> ReadResxKeys(string path)
    {
        var document = System.Xml.Linq.XDocument.Load(path);
        return document.Root!.Elements("data")
            .Select(element => element.Attribute("name")?.Value)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Cast<string>()
            .ToArray();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Softwareschmiede.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Softwareschmiede.slnx wurde nicht gefunden.");
    }

}
