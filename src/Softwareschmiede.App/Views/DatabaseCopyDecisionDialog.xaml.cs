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
        // ENTER löst in WPF den fokussierten Button aus (unabhängig von IsDefault). Damit ein
        // unbedachtes ENTER unmittelbar nach dem Öffnen nicht eine der datenwirksamen Optionen
        // auslöst, liegt der initiale Fokus auf der folgenlosen Abbruch-Option.
        Loaded += (_, _) => CancelButton.Focus();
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
