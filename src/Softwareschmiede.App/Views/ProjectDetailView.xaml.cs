using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.App.Views;

/// <summary>Code-behind für ProjectDetailView.</summary>
public sealed partial class ProjectDetailView : UserControl
{
    private readonly ILogger? _logger = App.Services?.GetService<ILogger<ProjectDetailView>>();

    /// <inheritdoc cref="ProjectDetailView"/>
    public ProjectDetailView()
    {
        InitializeComponent();
        Loaded += (_, _) => ProjectNameTextBox.Focus();
    }

    private void WorkItemDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: WorkItem workItem }
            && DataContext is ProjectDetailViewModel vm)
        {
            vm.OpenWorkItemCommand.Execute(workItem.Id);
        }
    }

    private void IssueDoubleClick(object sender, MouseButtonEventArgs e)
    {
        try
        {
            if (sender is ListBoxItem { DataContext: ScmRequirement requirement }
                && DataContext is ProjectDetailViewModel vm)
            {
                vm.CreateWorkItemFromRequirementCommand.ExecuteAsync(requirement)
                    .SafeFireAndForget(_logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
                        "ProjectDetailView.CreateWorkItemFromRequirementCommand");
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Fehler in IssueDoubleClick");
        }
    }

    private readonly ListEndAutoScroller _transcriptScroller = new();
    private readonly ListEndAutoScroller _auditScroller = new();

    private void OnOrchestrationTranscriptScrollChanged(object sender, ScrollChangedEventArgs e)
        => _transcriptScroller.HandleScrollChanged(e);

    private void OnOrchestrationAuditScrollChanged(object sender, ScrollChangedEventArgs e)
        => _auditScroller.HandleScrollChanged(e);

    /// <summary>Hält das untere — aktuelle — Ende einer chronologischen Verlaufsliste sichtbar,
    /// solange die Anwenderin nicht bewusst weiter oben liest. Liest sie ältere Einträge, bleibt
    /// die Position beim Anhängen neuer Einträge unverändert stehen; ein manuelles Zurückscrollen
    /// ans Ende aktiviert das automatische Nachführen wieder. Entspricht dem etablierten Muster
    /// der ACP-Sitzungsansicht (<c>AcpSessionControl</c>).</summary>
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
