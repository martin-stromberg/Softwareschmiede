using FlaUI.Core.AutomationElements;

namespace Softwareschmiede.Tests.E2E.Views.Dialogs;

/// <summary>View für den modalen Wizard „GitHub-App einrichten“.</summary>
public sealed class GitHubAppSetupWizardDialogView : DialogView
{
    /// <param name="window">Das Hauptfenster der Anwendung.</param>
    public GitHubAppSetupWizardDialogView(Window window) : base(window)
    {
    }

    /// <inheritdoc/>
    protected override string DialogTitle => "GitHub-App einrichten";

    /// <summary>Liest den Verbindungs-/Führungstext des ersten Wizard-Schritts.</summary>
    /// <returns>Der angezeigte Text.</returns>
    public string GetConnectionStatusText()
    {
        var dialog = GetDialogWindow();
        var deadline = DateTime.UtcNow + Short;
        while (DateTime.UtcNow < deadline)
        {
            var element = WaitForElement(dialog, cf => cf.ByName("GitHubAppWizardConnectionStatus"), Short);
            var text = element.HelpText;
            if (!string.IsNullOrWhiteSpace(text)
                && !text.Contains("wird geprüft", StringComparison.Ordinal))
                return text;
            Thread.Sleep(50);
        }

        throw new TimeoutException("Der Verbindungsstatus des GitHub-App-Wizards wurde nicht rechtzeitig aktualisiert.");
    }

    /// <summary>Bricht den Wizard über die Abbrechen-Schaltfläche ab.</summary>
    public void Cancel()
    {
        var dialog = GetDialogWindow();
        WaitForElement(dialog, cf => cf.ByName("GitHubAppWizardCancel"), Short).AsButton().ClickInForeground();
        ElementWaitHelper.WaitUntilProcessWindowGone(Window, DialogWindowCondition, Short);
    }
}
