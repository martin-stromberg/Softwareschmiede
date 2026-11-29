using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Softwareschmiede.App.Services;
using Softwareschmiede.App.ViewModels;

namespace Softwareschmiede.App.Controls;

/// <summary>Control für die Anzeige aktiver Aufgaben als Kachelliste (Seitenleiste und Dashboard).</summary>
public sealed partial class ActiveTasksListControl : UserControl
{
    /// <summary>Dependency Property für die anzuzeigenden aktiven Aufgaben.</summary>
    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(
            nameof(ItemsSource),
            typeof(IEnumerable),
            typeof(ActiveTasksListControl),
            new PropertyMetadata(null, OnItemsSourceChanged));

    /// <summary>Dependency Property für den Navigations-Command.</summary>
    public static readonly DependencyProperty NavigateCommandProperty =
        DependencyProperty.Register(
            nameof(NavigateCommand),
            typeof(ICommand),
            typeof(ActiveTasksListControl),
            new PropertyMetadata(null));

    /// <summary>Dependency Property für den Anzeigemodus der Liste (flach oder gruppiert).</summary>
    public static readonly DependencyProperty ListModeProperty =
        DependencyProperty.Register(
            nameof(ListMode),
            typeof(WorkItemListMode),
            typeof(ActiveTasksListControl),
            new PropertyMetadata(WorkItemListMode.Date, OnListModeChanged));

    /// <summary>Dependency Property für den ansichtsgebundenen Zugeklappt-Zustand der Gruppenköpfe.</summary>
    public static readonly DependencyProperty GroupCollapseStateProperty =
        DependencyProperty.Register(
            nameof(GroupCollapseState),
            typeof(WorkItemGroupCollapseBinding),
            typeof(ActiveTasksListControl),
            new PropertyMetadata(null, OnGroupCollapseStateChanged));

    // Instanz-eigene Collection-View: Die ItemsSource wird zwischen Seitenleiste und Dashboard
    // geteilt - CollectionViewSource.GetDefaultView wäre eine gemeinsame Default-View und würde
    // die Gruppierung einer Ansicht in die andere leaken.
    private ListCollectionView? _view;

    /// <summary>Die anzuzeigenden aktiven Aufgaben.</summary>
    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>Command für die Navigation zu einer Aufgabe.</summary>
    public ICommand? NavigateCommand
    {
        get => (ICommand?)GetValue(NavigateCommandProperty);
        set => SetValue(NavigateCommandProperty, value);
    }

    /// <summary>Der Anzeigemodus der Liste (flach nach Datum oder gruppiert nach Repository/KI).</summary>
    public WorkItemListMode ListMode
    {
        get => (WorkItemListMode)GetValue(ListModeProperty);
        set => SetValue(ListModeProperty, value);
    }

    /// <summary>
    /// Ansichtsgebundener Zugeklappt-Zustand der Gruppenköpfe (Bindungsobjekt des ViewModels).
    /// <c>null</c> (Design-Time-/Testkontexte ohne injizierten Dienst): alle Gruppen bleiben
    /// aufgeklappt, Umschalt-Events werden ignoriert.
    /// </summary>
    public WorkItemGroupCollapseBinding? GroupCollapseState
    {
        get => (WorkItemGroupCollapseBinding?)GetValue(GroupCollapseStateProperty);
        set => SetValue(GroupCollapseStateProperty, value);
    }

    /// <inheritdoc cref="ActiveTasksListControl"/>
    public ActiveTasksListControl()
    {
        InitializeComponent();
    }

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (ActiveTasksListControl)d;
        control.CreateView(e.NewValue);
    }

    private static void OnListModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (ActiveTasksListControl)d;
        if (control._view is not null)
        {
            WorkItemListLayout.Configure(control._view, (WorkItemListMode)e.NewValue);
        }
    }

    private static void OnGroupCollapseStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (ActiveTasksListControl)d;
        if (e.OldValue is WorkItemGroupCollapseBinding oldBinding)
        {
            oldBinding.Changed -= control.ApplyCollapseState;
        }

        if (e.NewValue is WorkItemGroupCollapseBinding newBinding)
        {
            newBinding.Changed += control.ApplyCollapseState;
        }

        control.ApplyCollapseState();
    }

    private void CreateView(object? itemsSource)
    {
        if (itemsSource is IList list)
        {
            _view = new ListCollectionView(list);
            WorkItemListLayout.Configure(_view, ListMode);
        }
        else
        {
            _view = null;
        }

        // Die View wird direkt zugewiesen (nicht über ein ItemsSource-Binding am ItemsControl):
        // Ein Binding auf die gemeinsame Auflistung würde die Default-View verwenden, auf der
        // die Sort-/Gruppendeskriptoren dieser Instanz nicht liegen.
        WorkItemsItemsControl.ItemsSource = _view ?? (IEnumerable?)itemsSource;
    }

    private void OpenTodosButtonClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
    }

    // Beim Materialisieren eines GroupItem-Containers (Erstanzeige, Moduswechsel,
    // View-Neuaufbau durch ItemsSource-Refresh) wird der Zugeklappt-Zustand aus dem
    // view-unabhängigen Binding auf den neuen Expander angewendet; Gruppen ohne
    // gespeicherten Zustand bleiben aufgeklappt.
    private void OnGroupExpanderLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander expander || expander.DataContext is not CollectionViewGroup group)
        {
            return;
        }

        var key = ResolveGroupKey(group);
        expander.IsExpanded = key is null || GroupCollapseState?.IsCollapsed(ListMode, key) != true;
    }

    // Nutzerklick auf den Expander-Kopf: den stabilen Gruppenschlüssel auflösen und den
    // Zustand in der Binding ablegen (persistiert bei effektiver Änderung). Das vom
    // Loaded-Handler programmatisch gesetzte IsExpanded feuert dasselbe Event, ist aber
    // idempotent — SetCollapsed erkennt den unveränderten Zustand und persistiert nicht.
    private void OnGroupExpanderToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander expander
            || expander.DataContext is not CollectionViewGroup group
            || GroupCollapseState is null)
        {
            return;
        }

        var key = ResolveGroupKey(group);
        if (key is not null)
        {
            GroupCollapseState.SetCollapsed(ListMode, key, !expander.IsExpanded);
        }
    }

    // Löst den stabilen Gruppenschlüssel des aktiven Modus über die auflösbaren Items der
    // CollectionViewGroup auf (der Gruppenname ist ein lokalisierter Anzeigestring und taugt
    // nicht als Persistenzschlüssel). Die Ableitung liefert nur bei einem für alle Elemente
    // einheitlichen Schlüssel einen Wert — bei Uneinigkeit (namensgleiche Gruppen mit
    // divergenter Element-Identität) und bei leeren Gruppen null: die Gruppe bleibt dann
    // visuell klappbar, ihr Zustand wird aber weder persistiert noch wiederhergestellt,
    // damit kein sortierabhängig flippender/verwaister Schlüssel ins Zustands-JSON gelangt.
    private string? ResolveGroupKey(CollectionViewGroup group)
        => WorkItemListLayout.ResolveGroupKey(ListMode, group.Items.OfType<ActiveWorkItemPanelItem>());

    // Wendet den Zugeklappt-Zustand auf alle bereits realisierten Gruppen-Expander an
    // (verspätete Wiederherstellung oder externe Zustandsänderung über das Changed-Event).
    // Nicht realisierte GroupItems liefert ContainerFromItem als null — sie erhalten ihren
    // Zustand beim Materialisieren über OnGroupExpanderLoaded.
    private void ApplyCollapseState()
    {
        if (_view?.Groups is null)
        {
            return;
        }

        foreach (var group in _view.Groups.OfType<CollectionViewGroup>())
        {
            var key = ResolveGroupKey(group);
            if (key is null
                || WorkItemsItemsControl.ItemContainerGenerator.ContainerFromItem(group) is not GroupItem groupItem)
            {
                continue;
            }

            var expander = FindDescendant<Expander>(groupItem);
            if (expander is not null)
            {
                expander.IsExpanded = GroupCollapseState?.IsCollapsed(ListMode, key) != true;
            }
        }
    }

    private static T? FindDescendant<T>(DependencyObject parent)
        where T : DependencyObject
    {
        var childCount = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < childCount; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                return match;
            }

            var nested = FindDescendant<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}
