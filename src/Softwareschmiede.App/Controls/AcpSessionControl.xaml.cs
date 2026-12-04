using System.Windows;
using System.Windows.Controls;
using Softwareschmiede.App.ViewModels;

namespace Softwareschmiede.App.Controls;

/// <summary>Strukturierte ACP-Sitzungsansicht mit Verlauf, Berechtigungskarte und Prompt-Eingabe.</summary>
public partial class AcpSessionControl : UserControl
{
    private const double EndOfHistoryTolerance = 12;
    private bool _autoScrollToEnd = true;

    /// <summary>Erstellt das Control.</summary>
    public AcpSessionControl()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _autoScrollToEnd = true;
            _ = Dispatcher.InvokeAsync(() => EntriesScrollViewer.ScrollToEnd(), System.Windows.Threading.DispatcherPriority.ContextIdle);
        };
    }

    /// <summary>Hält neue Verlaufseinträge sichtbar, solange die Anwenderin nicht bewusst ältere
    /// Inhalte weiter oben liest. Der Zustand orientiert sich am Endabstand des ScrollViewers;
    /// ein manuelles Zurückscrollen ans Ende aktiviert das automatische Nachführen wieder.</summary>
    private void OnEntriesScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange != 0)
        {
            if (_autoScrollToEnd)
                EntriesScrollViewer.ScrollToEnd();
            return;
        }

        _autoScrollToEnd = e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - EndOfHistoryTolerance;
    }
}

/// <summary>Wählt je nach erkannter Eintragsart ein eigenes Verlaufstemplate aus.</summary>
public sealed class AcpSessionEntryTemplateSelector : DataTemplateSelector
{
    /// <inheritdoc/>
    public override DataTemplate? SelectTemplate(object? item, DependencyObject container)
    {
        if (item is not AcpSessionEntry entry || container is not FrameworkElement element)
            return base.SelectTemplate(item, container);

        var key = entry.Kind switch
        {
            AcpSessionEntryKind.UserMessage => "UserMessageEntryTemplate",
            AcpSessionEntryKind.Thought => "ThoughtEntryTemplate",
            AcpSessionEntryKind.ToolCall => "ToolCallEntryTemplate",
            AcpSessionEntryKind.Plan => "PlanEntryTemplate",
            AcpSessionEntryKind.Notice => "NoticeEntryTemplate",
            AcpSessionEntryKind.Error => "ErrorEntryTemplate",
            _ => "AgentMessageEntryTemplate",
        };
        return element.FindResource(key) as DataTemplate;
    }
}
