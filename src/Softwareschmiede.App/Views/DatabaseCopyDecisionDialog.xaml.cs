using System.Windows;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.App.Views;

/// <summary>Drei-Wege-Dialog zur Datenbankübernahme beim Pfadwechsel (Übernehmen / Frisch starten / Abbrechen).</summary>
public partial class DatabaseCopyDecisionDialog : Window
{
    private readonly DatabaseCopyDecisionDialogViewModel _viewModel;

    /// <summary>Erstellt eine neue Instanz von <see cref="DatabaseCopyDecisionDialog"/>.</summary>
    public DatabaseCopyDecisionDialog(DatabaseCopyDecisionDialogViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        _viewModel.Decision = DatabaseCopyDecision.CopyDatabase;
        Close();
    }

    private void OnStartFreshClick(object sender, RoutedEventArgs e)
    {
        _viewModel.Decision = DatabaseCopyDecision.StartFresh;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        _viewModel.Decision = DatabaseCopyDecision.Cancel;
        Close();
    }
}
