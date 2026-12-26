using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Softwareschmiede.App.ViewModels;

namespace Softwareschmiede.App.Controls;

/// <summary>Strukturierte ACP-Sitzungsansicht mit Verlauf, Berechtigungskarte und Prompt-Eingabe.</summary>
public partial class AcpSessionControl : UserControl
{
    private const double EndOfHistoryTolerance = 12;
    private bool _autoScrollToEnd = true;

    /// <summary>Registriert optionalen Inhalt unmittelbar oberhalb der Eingabezeile.</summary>
    public static readonly DependencyProperty PreInputContentProperty =
        DependencyProperty.Register(nameof(PreInputContent), typeof(object), typeof(AcpSessionControl), new PropertyMetadata(null));

    /// <summary>Optionaler kontextspezifischer Inhalt oberhalb der Eingabezeile; ohne gesetzten
    /// Inhalt bleibt das gemeinsame Chat-Control vollständig unverändert.</summary>
    public object? PreInputContent
    {
        get => GetValue(PreInputContentProperty);
        set => SetValue(PreInputContentProperty, value);
    }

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

    /// <summary>Strg+Enter sendet denselben Prompt-Command wie der Senden-Button. Das Ereignis wird
    /// dabei konsumiert, damit die mehrzeilige Eingabe nicht zusätzlich einen Zeilenumbruch einfügt.</summary>
    private void OnPromptInputPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsPromptSubmitKey(e.Key, Keyboard.Modifiers))
            return;

        e.Handled = true;
        if (DataContext is IAcpSessionControlViewModel viewModel && viewModel.SendPromptCommand.CanExecute(null))
            viewModel.SendPromptCommand.Execute(null);
    }

    /// <summary>Prüft unabhängig vom konkreten Tastaturfokus, ob eine Tastenkombination den Prompt absenden soll.</summary>
    internal static bool IsPromptSubmitKey(Key key, ModifierKeys modifiers)
        => key == Key.Return && (modifiers & ModifierKeys.Control) != 0;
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
            AcpSessionEntryKind.TimeMarker => "TimeMarkerEntryTemplate",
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
