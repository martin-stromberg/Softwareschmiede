using FluentAssertions;
using System.Windows;
using System.Windows.Media;
using static Softwareschmiede.Tests.Helpers.WpfUnitTestHelpers;

namespace Softwareschmiede.Tests.App.Controls;

/// <summary>Die für die ACP-Eintragsart-Symbole und Tool-Statusglyphen verwendeten Theme-Brushes
/// müssen in beiden Themes ausreichenden Kontrast zum Verlaufshintergrund besitzen.</summary>
public sealed class AcpSessionControlTests_Theme
{
    /// <summary>SecondaryTextBrush (Eintragsart-Symbole) erreicht in beiden Themes mindestens
    /// Textkontrast 4,5:1 gegenüber dem Verlaufshintergrund.</summary>
    [Fact]
    public void Theme_EntrySymbolBrush_HasTextContrastInBothThemes()
    {
        RunOnSta(() =>
        {
            foreach (var theme in new[] { "Dark", "Light" })
            {
                var resources = LoadTheme(theme);
                foreach (var backgroundKey in new[] { "BackgroundBrush", "SurfaceBrush" })
                {
                    AssertContrast(resources, "SecondaryTextBrush", backgroundKey, 4.5, theme);
                }
            }
        });
    }

    /// <summary>Die semantischen Statusfarben der Tool-Ausgänge (✓ SuccessBrush, ✗ ErrorBrush,
    /// ⟳ AccentBrush, ⊘ SecondaryTextBrush) erreichen in beiden Themes mindestens den
    /// Nicht-Text-Kontrast 3:1 gegenüber dem Verlaufshintergrund.</summary>
    [Fact]
    public void Theme_ToolStatusBrushes_HaveNonTextContrastInBothThemes()
    {
        RunOnSta(() =>
        {
            foreach (var theme in new[] { "Dark", "Light" })
            {
                var resources = LoadTheme(theme);
                foreach (var brushKey in new[] { "SuccessBrush", "ErrorBrush", "AccentBrush", "SecondaryTextBrush" })
                {
                    foreach (var backgroundKey in new[] { "BackgroundBrush", "SurfaceBrush" })
                    {
                        AssertContrast(resources, brushKey, backgroundKey, 3.0, theme);
                    }
                }
            }
        });
    }

    private static ResourceDictionary LoadTheme(string theme)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Softwareschmiede.slnx"))) root = root.Parent;
        var path = Path.Combine(root!.FullName, "src", "Softwareschmiede.App", "Themes", $"{theme}Theme.xaml");
        using var stream = File.OpenRead(path);
        return (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream);
    }

    private static void AssertContrast(ResourceDictionary resources, string brushKey, string backgroundKey, double minimum, string theme)
    {
        resources.Contains(brushKey).Should().BeTrue($"{theme}: der Schlüssel {brushKey} muss im Theme gepflegt sein");
        resources.Contains(backgroundKey).Should().BeTrue($"{theme}: der Schlüssel {backgroundKey} muss im Theme gepflegt sein");
        var foreground = ((SolidColorBrush)resources[brushKey]).Color;
        var background = ((SolidColorBrush)resources[backgroundKey]).Color;
        var a = Luminance(foreground);
        var b = Luminance(background);
        var contrast = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        Assert.True(contrast >= minimum,
            $"{theme}: {brushKey} ({foreground}) auf {backgroundKey} ({background}) — Kontrast {contrast:F2}:1 unterschreitet {minimum:F1}:1");
    }

    private static double Luminance(Color color)
    {
        static double Channel(byte value) => value / 255d <= 0.04045 ? value / 255d / 12.92 : Math.Pow((value / 255d + 0.055) / 1.055, 2.4);
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }
}
