using FluentAssertions;

namespace Softwareschmiede.Tests.App.Views;

/// <summary>Textnahe Regressionstests der Orchestrierungs-Prompt-Oberflächen. Sie prüfen ohne
/// zusätzliche FlaUI-Startkosten die verbindlichen Anwenderaussagen in den XAML-Quellen:
/// klassische Prompt-Anhänge sind eindeutig als klassisch gekennzeichnet, und die Regelwerkpflicht
/// sowie die Skill-Ablage werden an den tatsächlichen Pflegestellen erklärt.</summary>
public sealed class OrchestrationPromptUiTextTests
{
    /// <summary>Die Einstellungen kennzeichnen alle klassischen Anhänge eindeutig und erklären Regelwerkpflicht sowie Skill-Ablage.</summary>
    [Fact]
    public void SettingsView_ShouldMarkAllClassicAppendicesAndExplainSmartRulebook()
    {
        var xaml = ReadAppView("SettingsView.xaml");

        xaml.Should().Contain("Prompt-Anhänge (wirken nur im klassischen Modus)");
        xaml.Should().Contain("Allgemein (alle Ereignisarten — wirkt nur im klassischen Modus)");
        xaml.Should().Contain("Issue (wirkt nur im klassischen Modus)");
        xaml.Should().Contain("Issue-Kommentar (wirkt nur im klassischen Modus)");
        xaml.Should().Contain("Pull Request (wirkt nur im klassischen Modus)");
        xaml.Should().Contain("Pull-Request-Kommentar (inkl. Reviews — wirkt nur im klassischen Modus)");
        xaml.Should().Contain("im smarten Orchestrierungsmodus weder ausgewertet noch migriert");
        xaml.Should().Contain("wenn weder ein globaler noch ein projektbezogener Prompt gefüllt ist, ist die smarte Orchestrierung eines Projekts nicht aktivierbar");
        xaml.Should().Contain("softwareschmiede-scm-events");
        xaml.Should().Contain("%USERPROFILE%\\.agents\\skills\\softwareschmiede-scm-events\\SKILL.md");
        xaml.Should().NotContain("`softwareschmiede-scm-events`", "technische Bezeichner werden in der Oberfläche nicht als Markdown-Code literalisiert");
    }

    /// <summary>Die Projektdetailansicht erklärt das kombinierte Regelwerk und den behebbaren Aktivierungsbefund.</summary>
    [Fact]
    public void ProjectDetailView_ShouldExplainCombinedRulebookAndActivationFinding()
    {
        var xaml = ReadAppView("ProjectDetailView.xaml");

        xaml.Should().Contain("Das wirksame Regelwerk kombiniert diesen Text mit dem globalen Orchestrierungs-Prompt");
        xaml.Should().Contain("mindestens einer der beiden muss gefüllt sein");
        xaml.Should().Contain("nicht aktiviert beziehungsweise die Ereignisverarbeitung mit einem behebbaren Befund angehalten");
    }

    private static string ReadAppView(string fileName)
    {
        var root = LocateRepositoryRoot();
        var path = Path.Combine(root, "src", "Softwareschmiede.App", "Views", fileName);
        File.Exists(path).Should().BeTrue("die geprüfte View-Quelle muss im Repository vorhanden sein: " + path);
        return File.ReadAllText(path);
    }

    private static string LocateRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Softwareschmiede.slnx")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Der Repository-Stamm mit Softwareschmiede.slnx wurde nicht gefunden.");
    }
}
