using System.Windows.Markup;

namespace Softwareschmiede.App.Localization;

/// <summary>XAML-Markuperweiterung für lokalisierte UI-Texte: <c>Text="{loc:Loc Orch_Title}"</c>.
/// Löst den Schlüssel einmalig gegen <see cref="UiStrings"/> auf — ein Kulturwechsel zur
/// Laufzeit ist nicht vorgesehen (Anwendungsstartsprache), dafür bleibt die Bindung schlank.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    /// <summary>Parameterloser Konstruktor für die XAML-Verwendung mit Eigenschaftszuweisung.</summary>
    public LocExtension()
    {
    }

    /// <summary>Konstruktor mit direkter Schlüsselübergabe: <c>{loc:Loc Schlüssel}</c>.</summary>
    public LocExtension(string key)
    {
        Key = key;
    }

    /// <summary>Ressourcenschlüssel in <c>UiStrings.resx</c>.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Löst den Schlüssel einmalig gegen die Ressourcen auf.</summary>
    public override object ProvideValue(IServiceProvider serviceProvider)
        => UiStrings.Get(Key);
}
