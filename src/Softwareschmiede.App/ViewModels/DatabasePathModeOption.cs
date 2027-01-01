using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.App.ViewModels;

/// <summary>
/// Auswahloption für den Datenbankpfad-Modus in den Einstellungen: der Steuerwert
/// (<see cref="Mode"/>) zusammen mit dem sichtbaren Anzeige-Label.
/// </summary>
/// <param name="Mode">Der persistierte Auflösungsmodus.</param>
/// <param name="Label">Der in der Auswahlbox angezeigte Text.</param>
public sealed record DatabasePathModeOption(DatabasePathMode Mode, string Label)
{
    /// <summary>Alle wählbaren Modi in Anzeigereihenfolge.</summary>
    public static IReadOnlyList<DatabasePathModeOption> All { get; } =
    [
        new(DatabasePathMode.Automatic, "Automatisch getrennt (Standard)"),
        new(DatabasePathMode.Custom, "Eigener Speicherort")
    ];

    /// <summary>Liefert die Auswahloption zu einem gespeicherten Modus.</summary>
    public static DatabasePathModeOption ForMode(DatabasePathMode mode)
        => All.First(o => o.Mode == mode);

    /// <inheritdoc/>
    public override string ToString() => Label;
}
