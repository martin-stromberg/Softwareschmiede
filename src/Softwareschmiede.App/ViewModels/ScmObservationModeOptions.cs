using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.App.ViewModels;

/// <summary>
/// Anzeige-Texte der SCM-Beobachtungsmodi. Einzige Quelle für die Labels — UI und Tests
/// beziehen die Texte von hier, damit sie nicht an mehreren Stellen gepflegt werden.
/// </summary>
public static class ScmObservationModeText
{
    /// <summary>Die App fragt GitHub und andere Anbieter selbst regelmäßig ab.</summary>
    public const string InboxPull = "Bisheriger Abruf (diese App fragt GitHub regelmäßig ab)";

    /// <summary>GitHub meldet neue Ereignisse über die eingerichtete GitHub-App sofort.</summary>
    public const string GitHubApp = "GitHub-App (GitHub meldet neue Ereignisse sofort)";
}

/// <summary>
/// Auswahloption für den SCM-Beobachtungsmodus in den Einstellungen: der Steuerwert
/// (<see cref="Mode"/>) zusammen mit dem sichtbaren Anzeige-Label.
/// </summary>
/// <param name="Mode">Der persistierte Beobachtungsmodus.</param>
/// <param name="Label">Der in der Auswahlbox angezeigte Text.</param>
public sealed record ScmObservationModeOption(ScmObservationMode Mode, string Label)
{
    /// <summary>Alle wählbaren Beobachtungsmodi in Anzeigereihenfolge.</summary>
    public static IReadOnlyList<ScmObservationModeOption> All { get; } =
    [
        new(ScmObservationMode.InboxPull, ScmObservationModeText.InboxPull),
        new(ScmObservationMode.GitHubApp, ScmObservationModeText.GitHubApp)
    ];

    /// <summary>Liefert die Auswahloption zu einem gespeicherten Modus.</summary>
    public static ScmObservationModeOption ForMode(ScmObservationMode mode)
        => All.First(o => o.Mode == mode);

    /// <inheritdoc/>
    public override string ToString() => Label;
}
