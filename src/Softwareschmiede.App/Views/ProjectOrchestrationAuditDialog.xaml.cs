using System.Windows;
using System.Windows.Controls;
using Softwareschmiede.App.ViewModels;

namespace Softwareschmiede.App.Views;

/// <summary>Eigenständige Dialogfläche der projektbezogenen Orchestrierungs-Audit-Einsicht.</summary>
public sealed partial class ProjectOrchestrationAuditDialog : Window
{
    /// <summary>Erstellt den Dialog für das übergebene Audit-ViewModel.</summary>
    public ProjectOrchestrationAuditDialog(ProjectOrchestrationAuditDialogViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Closed += (_, _) => viewModel.Dispose();
    }

    private readonly ListEndAutoScroller _auditScroller = new();

    private void OnOrchestrationAuditScrollChanged(object sender, ScrollChangedEventArgs e)
        => _auditScroller.HandleScrollChanged(e);

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private sealed class ListEndAutoScroller
    {
        private const double EndOfHistoryTolerance = 12;
        private bool _autoScrollToEnd = true;

        public void HandleScrollChanged(ScrollChangedEventArgs e)
        {
            if (e.OriginalSource is not ScrollViewer viewer)
                return;
            if (e.ExtentHeightChange != 0)
            {
                if (_autoScrollToEnd)
                    viewer.ScrollToEnd();
                return;
            }

            _autoScrollToEnd = viewer.VerticalOffset + viewer.ViewportHeight >= viewer.ExtentHeight - EndOfHistoryTolerance;
        }
    }
}
