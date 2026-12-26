using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FluentAssertions;
using Softwareschmiede.App.Controls;
using Softwareschmiede.App.ViewModels;
using static Softwareschmiede.Tests.Helpers.WpfUnitTestHelpers;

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
        xaml.Should().Contain("ToolTip=\"{loc:Loc Acp_PromptInputToolTip}\"",
            "der Ctrl+Enter-Hinweis muss lokalisiert aus den UiStrings kommen statt fest im XAML zu stehen");
    }

    /// <summary>Alle vier Eintragsart-Symbole der linken Symbolspalte (💬/🗨/💭/🛠) beziehen ihre
    /// Vordergrundfarbe einheitlich über den zentralen Style <c>AcpEntrySymbolStyle</c>, der die Farbe
    /// ausschließlich als DynamicResource (<c>SecondaryTextBrush</c>) auflöst — keine feste Farbe,
    /// die nur in einem Theme funktionieren würde.</summary>
    [Fact]
    public void Xaml_EntrySymbols_UseCentralThemeAwareStyle()
    {
        var xaml = ReadControlXaml();

        xaml.Should().Contain("<Style x:Key=\"AcpEntrySymbolStyle\" TargetType=\"TextBlock\">",
            "die Eintragsart-Symbole müssen über einen zentralen Style einheitlich gefärbt werden");
        xaml.Should().Contain("<Setter Property=\"Foreground\" Value=\"{DynamicResource SecondaryTextBrush}\" />",
            "die Symbolfarbe muss als DynamicResource aufgelöst werden, damit sie dem aktiven Theme folgt");

        foreach (var glyph in new[] { "&#x1F4AC;", "&#x1F5E8;", "&#x1F4AD;", "&#x1F6E0;" })
        {
            var glyphIndex = xaml.IndexOf(glyph, StringComparison.Ordinal);
            glyphIndex.Should().BeGreaterThanOrEqualTo(0, $"das Eintragsart-Symbol {glyph} muss im Template vorhanden sein");
            var lineEnd = xaml.IndexOf("/>", glyphIndex, StringComparison.Ordinal);
            var elementText = xaml.Substring(glyphIndex, lineEnd - glyphIndex);
            elementText.Should().Contain("Style=\"{StaticResource AcpEntrySymbolStyle}\"",
                $"das Eintragsart-Symbol {glyph} muss den zentralen Symbol-Style verwenden");
            elementText.Should().NotContain("Foreground=",
                $"das Eintragsart-Symbol {glyph} darf keine eigene (feste) Vordergrundfarbe setzen — die Farbe kommt zentral aus dem Style");
        }

        CountOccurrences(xaml, "Style=\"{StaticResource AcpEntrySymbolStyle}\"").Should().Be(4,
            "alle vier Eintragsart-Symbole (Agentennachricht, Benutzernachricht, Denkspur, Tool-Aufruf) müssen den zentralen Style nutzen");
    }

    /// <summary>Die Statusglyphen der Tool-Ausgänge (✓/✗/⊘/⟳) verwenden ausschließlich
    /// DynamicResource-Theme-Schlüssel (AccentBrush/SuccessBrush/ErrorBrush/SecondaryTextBrush)
    /// und keine festen Farben — getrennt von der Eintragsart-Symbol-Färbung.</summary>
    [Fact]
    public void Xaml_ToolStatusGlyph_UsesOnlyDynamicResourceThemeKeys()
    {
        var xaml = ReadControlXaml();

        var glyphIndex = xaml.IndexOf("{Binding StatusGlyph}", StringComparison.Ordinal);
        glyphIndex.Should().BeGreaterThanOrEqualTo(0, "das Tool-Statusglyph muss im ToolCallEntryTemplate vorhanden sein");
        var styleEnd = xaml.IndexOf("</TextBlock>", glyphIndex, StringComparison.Ordinal);
        var glyphSection = xaml.Substring(glyphIndex, styleEnd - glyphIndex);

        glyphSection.Should().Contain("<Setter Property=\"Foreground\" Value=\"{DynamicResource AccentBrush}\" />",
            "der laufende Status (⟳) muss über die AccentBrush-Theme-Ressource gefärbt werden");
        glyphSection.Should().Contain("<Setter Property=\"Foreground\" Value=\"{DynamicResource SuccessBrush}\" />",
            "der erfolgreiche Status (✓) muss über die SuccessBrush-Theme-Ressource gefärbt werden");
        glyphSection.Should().Contain("<Setter Property=\"Foreground\" Value=\"{DynamicResource ErrorBrush}\" />",
            "der fehlgeschlagene Status (✗) muss über die ErrorBrush-Theme-Ressource gefärbt werden");
        glyphSection.Should().Contain("<Setter Property=\"Foreground\" Value=\"{DynamicResource SecondaryTextBrush}\" />",
            "der abgebrochene Status (⊘) muss über die SecondaryTextBrush-Theme-Ressource gefärbt werden");

        CountOccurrences(glyphSection, "Foreground").Should().Be(
            CountOccurrences(glyphSection, "Foreground\" Value=\"{DynamicResource "),
            "jede Foreground-Setzung des Statusglyphs muss eine DynamicResource verwenden — feste Farben sind unzulässig");
    }

    /// <summary>Das Zeitmarken-Template ist ein eigener dezenter Trenner mit gebundenem
    /// Automation-Namen und ausschließlich theme-gepflegten Ressourcen.</summary>
    [Fact]
    public void Xaml_TimeMarkerTemplate_IsSubtleThemeAwareSeparator()
    {
        var xaml = ReadControlXaml();

        xaml.Should().Contain("<DataTemplate x:Key=\"TimeMarkerEntryTemplate\">");
        xaml.Should().Contain("AutomationProperties.AutomationId=\"AcpTimeMarker\"");
        xaml.Should().Contain("AutomationProperties.Name=\"{Binding AutomationName}\"");
        xaml.Should().Contain("Foreground=\"{DynamicResource SecondaryTextBrush}\"");
        xaml.Should().Contain("Background=\"{DynamicResource BorderBrush}\"");
    }

    /// <summary>Der Template-Selector bildet den neuen Eintragstyp auf das eigene Template ab.</summary>
    [Fact]
    public void TemplateSelector_TimeMarker_SelectsDedicatedTemplate()
    {
        RunOnSta(() =>
        {
            var container = new ContentControl();
            var expected = new DataTemplate();
            container.Resources.Add("TimeMarkerEntryTemplate", expected);
            var selector = new AcpSessionEntryTemplateSelector();

            var selected = selector.SelectTemplate(
                new AcpSessionEntry { Kind = AcpSessionEntryKind.TimeMarker },
                container);

            selected.Should().BeSameAs(expected);
        });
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
