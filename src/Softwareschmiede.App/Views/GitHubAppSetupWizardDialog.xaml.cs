using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Softwareschmiede.App.ViewModels;

namespace Softwareschmiede.App.Views;

/// <summary>Modaler Wizard zur Einrichtung der GitHub-App-Anbindung auf dem Status-Server.</summary>
public partial class GitHubAppSetupWizardDialog : Window
{
    private readonly GitHubAppSetupWizardViewModel? _viewModel;

    private GitHubAppSetupWizardDialog()
    {
        InitializeComponent();
    }

    /// <summary>Erstellt den Dialog.</summary>
    /// <param name="viewModel">Das Wizard-ViewModel.</param>
    public GitHubAppSetupWizardDialog(GitHubAppSetupWizardViewModel viewModel) : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.CloseRequested += OnCloseRequested;
        Closed += (_, _) =>
        {
            viewModel.CloseRequested -= OnCloseRequested;
            viewModel.ClearSecrets();
        };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null)
            _ = _viewModel.InitializeAsync();
    }

    private void OnWebhookSecretPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox passwordBox && _viewModel is not null)
            _viewModel.WebhookSecret = passwordBox.Password;
    }

    private void OnCopyWebhookUrlClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null || string.IsNullOrWhiteSpace(_viewModel.WebhookUrl))
            return;

        try
        {
            Clipboard.SetText(_viewModel.WebhookUrl);
        }
        catch (Exception)
        {
            // Die Zwischenablage kann in seltenen Fällen gesperrt sein. Die Adresse bleibt
            // im selektierbaren Textfeld weiterhin manuell kopierbar.
        }
    }

    /// <inheritdoc/>
    protected override void OnClosing(CancelEventArgs e)
    {
        // Nach erfolgreicher Übertragung ist auch das Schließen über den Fenster-Schließen-Button
        // fachlich ein erfolgreicher Abschluss; die Einstellungen müssen dann ihren Status aktualisieren.
        if (_viewModel?.IsResultStep == true && DialogResult != true)
            DialogResult = true;

        base.OnClosing(e);
    }

    private void OnCloseRequested(object? sender, bool dialogResult)
    {
        DialogResult = dialogResult;
        Close();
    }
}
