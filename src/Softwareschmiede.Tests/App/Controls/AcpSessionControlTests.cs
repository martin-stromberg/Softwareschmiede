using System.Windows.Input;
using FluentAssertions;
using Softwareschmiede.App.Controls;

namespace Softwareschmiede.Tests.App.Controls;

/// <summary>Struktur- und Tastaturtests der strukturierten ACP-Sitzungsansicht.</summary>
public sealed class AcpSessionControlTests
{
    /// <summary>Verlaufstexte werden als schreibgeschützte, rahmenlose TextBox gerendert. Dadurch bleiben
    /// sie visuell Fließtext, können aber — anders als TextBlock — mit Maus/Tastatur markiert und kopiert werden.</summary>
    [Fact]
    public void Xaml_EntryText_IsSelectableReadOnlyTextBox()
    {
        var xaml = ReadControlXaml();

        xaml.Should().Contain("<Style x:Key=\"AcpSelectableTextStyle\" TargetType=\"TextBox\">");
        xaml.Should().Contain("<Setter Property=\"IsReadOnly\" Value=\"True\" />");
        xaml.Should().Contain("<Setter Property=\"BorderThickness\" Value=\"0\" />");
        xaml.Should().Contain("<Setter Property=\"Background\" Value=\"Transparent\" />");
        CountOccurrences(xaml, "Mode=OneWay}").Should().BeGreaterThanOrEqualTo(6,
            "alle inhaltlichen ACP-Verlaufstexte müssen markier- und kopierbar sein und dürfen nicht TwoWay an schreibgeschützte Anzeigeproperties binden");
        CountOccurrences(xaml, "BasedOn=\"{StaticResource AcpSelectableTextStyle}\"").Should().BeGreaterThanOrEqualTo(3,
            "die kompakten Sonderzeilen (Werkzeug, Prompt-Vorschau/Volltext) müssen auf der kopierbaren Basis-TextBox aufsetzen");
    }

    /// <summary>Die indeterminierte Arbeitsanzeige liegt im Layout oberhalb der Prompt-Eingabe und
    /// reagiert auf den ViewModel-Zustand <c>IsAgentWorking</c>.</summary>
    [Fact]
    public void Xaml_WorkingIndicator_IsAbovePromptInput()
    {
        var xaml = ReadControlXaml();

        xaml.Should().Contain("AutomationProperties.Name=\"AcpWorkingIndicator\"");
        xaml.Should().Contain("IsIndeterminate=\"True\"");
        xaml.Should().Contain("Visibility=\"{Binding IsAgentWorking, Converter={StaticResource BoolToVisibilityConverter}}\"");
        xaml.IndexOf("AcpWorkingIndicator", StringComparison.Ordinal).Should().BeLessThan(
            xaml.IndexOf("AcpPromptInput", StringComparison.Ordinal),
            "die Arbeitsanzeige muss oberhalb des Eingabefelds angeordnet sein");
    }

    /// <summary>Strg+Enter löst das Absenden aus; Enter allein bleibt in der mehrzeiligen Eingabe ein Zeilenumbruch.</summary>
    [Fact]
    public void IsPromptSubmitKey_RequiresControlAndReturn()
    {
        AcpSessionControl.IsPromptSubmitKey(Key.Return, ModifierKeys.Control).Should().BeTrue();
        AcpSessionControl.IsPromptSubmitKey(Key.Return, ModifierKeys.None).Should().BeFalse();
        AcpSessionControl.IsPromptSubmitKey(Key.A, ModifierKeys.Control).Should().BeFalse();
    }

    /// <summary>Die Eingabe leitet das Tastenkürzel an denselben Command weiter wie der Senden-Button.</summary>
    [Fact]
    public void Xaml_PromptInput_HandlesCtrlEnter()
    {
        var xaml = ReadControlXaml();

        xaml.Should().Contain("PreviewKeyDown=\"OnPromptInputPreviewKeyDown\"");
        xaml.Should().Contain("Strg+Enter sendet");
    }

    private static int CountOccurrences(string text, string token)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += token.Length;
        }
        return count;
    }

    private static string ReadControlXaml()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Softwareschmiede.slnx")))
            {
                return File.ReadAllText(Path.Combine(
                    directory.FullName,
                    "src",
                    "Softwareschmiede.App",
                    "Controls",
                    "AcpSessionControl.xaml"));
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Softwareschmiede.slnx wurde nicht gefunden.");
    }
}
