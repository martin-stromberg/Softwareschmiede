using FlaUI.Core.AutomationElements;

namespace Softwareschmiede.Tests.E2E.Views.Dialogs;

/// <summary>Native Win32-MessageBox zur Bestätigung des Entfernens einer Repository-Zuordnung
/// (Titel „Zuordnung entfernen"). Automation-IDs entsprechen den stabilen, sprachunabhängigen
/// IDYES/IDNO-Konstanten.</summary>
public sealed class RemoveAssignmentConfirmationDialogView : DialogView
{
    /// <param name="window">Das Hauptfenster der Anwendung.</param>
    public RemoveAssignmentConfirmationDialogView(Window window) : base(window)
    {
    }

    /// <inheritdoc/>
    protected override string DialogTitle => "Zuordnung entfernen";

    /// <summary>Bestätigt das Entfernen über den „Ja"-Button (IDYES).</summary>
    /// <returns>Diese Instanz.</returns>
    public RemoveAssignmentConfirmationDialogView Confirm()
    {
        var dialog = GetDialogWindow();
        WaitForElement(dialog, cf => cf.ByAutomationId("6"), Short).AsButton().ClickInForeground();
        return this;
    }
}
