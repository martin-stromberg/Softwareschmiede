using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using Softwareschmiede.Tests.E2E;

namespace Softwareschmiede.Tests.E2E.Views;

/// <summary>
/// Basisklasse für alle UI-View-Helper des View-Patterns. Kapselt wiederholte
/// FlaUI-Interaktionsmuster (Sichtbarkeitsprüfung, Navigation, Menüzugriff) für E2E-Tests.
/// Erbt bewusst nicht von <see cref="Softwareschmiede.Tests.E2E.WpfTestBase"/>, um die
/// View-Pattern-Schicht von der Test-Basisklassen-Schicht getrennt zu halten - die gemeinsame
/// Polling-/Timeout-Logik (Timeout-Konstanten, <see cref="WaitForElement"/>, <see cref="WaitUntilGone"/>,
/// <see cref="GetHelpTextOrName"/>) ist deshalb in <see cref="ElementWaitHelper"/> ausgelagert und wird
/// von beiden Schichten referenziert, statt unabhängig dupliziert zu werden.
/// </summary>
public abstract class BaseWindowView
{
    /// <summary>Kurzes Timeout (20s) für schnell erscheinende UI-Elemente.</summary>
    protected static readonly TimeSpan Short = ElementWaitHelper.Short;

    /// <summary>Mittleres Timeout (15s) für UI-Elemente nach asynchronen Operationen.</summary>
    protected static readonly TimeSpan Medium = ElementWaitHelper.Medium;

    /// <summary>Langes Timeout (30s), z. B. für aufwendige Hintergrundoperationen wie Arbeitsverzeichnis-/Repository-Vorbereitung.</summary>
    protected static readonly TimeSpan Long = ElementWaitHelper.Long;

    /// <param name="window">Das FlaUI-Hauptfenster, auf das sich diese View bezieht.</param>
    protected BaseWindowView(Window window)
    {
        Window = window;
    }

    /// <summary>Das FlaUI-Hauptfenster, auf das sich diese View bezieht.</summary>
    public Window Window { get; }

    /// <summary>Gibt an, ob diese Ansicht gerade aktiv/fokussiert (sichtbar) ist.</summary>
    public abstract bool IsVisible { get; }

    /// <summary>Navigiert zu dieser Ansicht. No-Op, wenn sie bereits sichtbar ist.</summary>
    /// <returns>Diese Instanz (Fluent-API).</returns>
    public abstract BaseWindowView ForceShow();

    /// <summary>Schließt diese Ansicht, optional inklusive aller übergeordneten Ansichten bis zum Dashboard.</summary>
    /// <param name="recurseToDashboard">Wenn <c>true</c>, werden auch alle übergeordneten Ansichten bis zum Dashboard geschlossen.</param>
    /// <returns>Diese Instanz (Fluent-API).</returns>
    public abstract BaseWindowView ForceClose(bool recurseToDashboard);
    /// <summary>
    /// Sorgt dafür, dass die aktuelle Ansicht, sowie die darüber liegenden Ansichten geschlossen werden, bis das Dashboard sichtbar ist.
    /// </summary>
    /// <returns>Diese Instanz (Fluent-API).</returns>
    public BaseWindowView ForceReset()
    {
        return ForceClose(true);
    }

    /// <summary>Zugriff auf das Navigationsmenü der Anwendung.</summary>
    public virtual MenuView Menu => CreateMenu();

    /// <summary>Erzeugt die Ansicht des Navigationsmenüs für <see cref="Window"/>.</summary>
    protected virtual MenuView CreateMenu() => new(Window);

    /// <param name="parent">Das Element, dessen Teilbaum durchsucht wird.</param>
    /// <param name="conditionFunc">Die Suchbedingung.</param>
    /// <returns><c>true</c>, wenn ein passendes, sichtbares Element existiert.</returns>
    protected static bool ElementExists(AutomationElement parent, Func<ConditionFactory, ConditionBase> conditionFunc)
    {
        var element = parent.FindFirstDescendant(conditionFunc);
        return element is not null && IsOnScreen(element);
    }

    /// <summary>
    /// Wartet, bis ein sichtbares Element im Teilbaum von <paramref name="parent"/> gefunden wird. Lokales
    /// Gegenstück zu <see cref="Softwareschmiede.Tests.E2E.WpfTestBase.WaitForElement"/>, da View-Klassen
    /// nicht von <see cref="Softwareschmiede.Tests.E2E.WpfTestBase"/> erben. Ignoriert Treffer, die zwar im
    /// Automation-Baum vorhanden, aber <see cref="AutomationElement.IsOffscreen"/> sind - z. B. Elemente
    /// einer zuvor geöffneten, fensterumfassenden <c>TaskDetailView</c>, die nach dem Navigieren weg davon
    /// weiterhin (verdeckt) im Baum verbleiben können.
    /// </summary>
    /// <remarks>
    /// Übernimmt das Fail-Fast-Verhalten von <see cref="Softwareschmiede.Tests.E2E.WpfTestBase.WaitForElement"/>:
    /// bei jeder Polling-Iteration wird zusätzlich nach einem sichtbaren Fehlerbanner ("ErrorMessage")
    /// gesucht. Erscheint es, während auf ein *anderes* Element gewartet wird, bricht die Wartezeit sofort
    /// mit einer aussagekräftigen <see cref="InvalidOperationException"/> (inkl. Fehlertext) ab, statt bis
    /// zum vollen Timeout stur weiterzuwarten. Zielt <paramref name="conditionFunc"/> selbst auf
    /// "ErrorMessage" (z. B. Fehlerfall-Tests, die genau dieses Element als Erfolgskriterium erwarten), wird
    /// die Zielsuche unmittelbar vor dem Werfen der Exception erneut versucht und liefert in diesem Fall das
    /// gefundene Element als regulären Treffer zurück, statt fälschlich in den Fehlerpfad zu laufen.
    /// </remarks>
    /// <param name="parent">Das Element, dessen Teilbaum durchsucht wird.</param>
    /// <param name="conditionFunc">Die Suchbedingung.</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Das gefundene Element.</returns>
    /// <exception cref="TimeoutException">Wird geworfen, wenn das Element nicht rechtzeitig gefunden wird.</exception>
    /// <exception cref="InvalidOperationException">Wird geworfen, wenn während des Wartens ein Fehlerbanner erscheint, das nicht selbst das gesuchte Zielelement ist.</exception>
    protected static AutomationElement WaitForElement(
        AutomationElement parent,
        Func<ConditionFactory, ConditionBase> conditionFunc,
        TimeSpan timeout)
        => ElementWaitHelper.WaitForElement(parent, conditionFunc, timeout, IsOnScreen);

    /// <summary>
    /// Wartet, bis ein Top-Level-Fenster mit dem angegebenen Titel auf dem Desktop erscheint. Nutzt die
    /// zum Hauptfenster gehörende <c>Window.Automation</c>-Instanz, statt eine neue
    /// <c>UIA3Automation</c> zu erzeugen (vermeidet ein zusätzliches, unverwaltetes COM-Objekt pro Aufruf).
    /// </summary>
    protected AutomationElement WaitForWindow(string title, TimeSpan timeout)
        => ElementWaitHelper.WaitForTitledWindow(Window, title, timeout, IsOnScreen);

    /// <summary>
    /// Wählt einen Eintrag in einer ComboBox per Klick auf das ComboBoxItem aus (robuster als FlaUI's
    /// <c>Select(string)</c>, das bei manchen TwoWay-Bindings das Binding nicht zuverlässig aktualisiert).
    /// </summary>
    protected static void SelectComboBoxItemByClick(AutomationElement comboBoxElement, string itemText, TimeSpan timeout)
        => ElementWaitHelper.SelectComboBoxItemByClick(comboBoxElement, itemText, timeout, IsOnScreen);

    /// <param name="parent">Das Element, dessen Teilbaum durchsucht wird.</param>
    /// <param name="conditionFunc">Die Suchbedingung.</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <exception cref="TimeoutException">Wird geworfen, wenn das Element nicht rechtzeitig verschwindet.</exception>
    protected static void WaitUntilGone(
        AutomationElement parent,
        Func<ConditionFactory, ConditionBase> conditionFunc,
        TimeSpan timeout)
    {
        var element = ElementWaitHelper.PollUntilGone(parent, conditionFunc, timeout, IsOnScreen);
        if (element is not null)
            throw new TimeoutException($"Element verschwand nicht innerhalb von {timeout.TotalSeconds}s.");
    }

    /// <param name="element">Das zu prüfende Element.</param>
    /// <returns><c>true</c>, wenn das Element sichtbar (nicht <see cref="AutomationElement.IsOffscreen"/>) ist, oder die Eigenschaft nicht unterstützt wird.</returns>
    private static bool IsOnScreen(AutomationElement element)
    {
        try
        {
            return !element.IsOffscreen;
        }
        catch (FlaUI.Core.Exceptions.PropertyNotSupportedException)
        {
            return true;
        }
    }

    /// <summary>
    /// Klickt den Modus-Umschalter '<paramref name="switchPrefix"/>{modus}' einer
    /// Aufgabenliste. Gemeinsame Logik für die ansichtsspezifischen Umschalter der
    /// Seitenleiste ('WorkItemsMode:*') und des Dashboards ('DashboardWorkItemsMode:*').
    /// </summary>
    /// <param name="switchPrefix">Das ansichtsspezifische Namenspräfix inkl. Doppelpunkt (z. B. "WorkItemsMode:").</param>
    /// <param name="mode">Der anzuzeigende Modus ("Datum", "Repository" oder "KI").</param>
    protected void ClickWorkItemsModeSwitch(string switchPrefix, string mode)
        => WaitForElement(Window, cf => cf.ByName($"{switchPrefix}{mode}"), Medium).ClickInForeground();

    /// <summary>
    /// Liest die Gruppennamen einer Aufgabenliste im gruppierten Modus (UIA-Namen
    /// 'WorkItemsGroup:{Name}' der Gruppenheader, gescoped unter der Listenwurzel).
    /// </summary>
    /// <param name="listsAutomationId">Die AutomationId der Listenwurzel (z. B. "ActiveWorkItemsListMenu").</param>
    /// <returns>Die Gruppennamen ohne das 'WorkItemsGroup:'-Präfix; leer im flachen Modus.</returns>
    protected string[] GetWorkItemsGroupsNames(string listsAutomationId)
    {
        const string prefix = "WorkItemsGroup:";
        var list = Window.FindFirstDescendant(cf => cf.ByAutomationId(listsAutomationId));
        if (list is null)
            return [];

        return list.FindAllDescendants()
            // Elemente ohne lesbare Name-Property (z. B. transient im Aufbau befindliche
            // Container) dürfen den Poll-Lauf nicht abbrechen — der nächste Lauf liest
            // den dann stabilen Baum erneut.
            .Select(e => e.Properties.Name.TryGetValue(out var name) ? name : null)
            .Where(n => n is not null && n.StartsWith(prefix, StringComparison.Ordinal))
            .Select(n => n![prefix.Length..])
            .ToArray();
    }

    /// <summary>
    /// Wartet, bis der Gruppenheader 'WorkItemsGroup:{name}' in einer Aufgabenliste
    /// erscheint (gescoped unter der Listenwurzel).
    /// </summary>
    /// <param name="listsAutomationId">Die AutomationId der Listenwurzel.</param>
    /// <param name="name">Der erwartete Gruppenname (z. B. ein Repository-Name).</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <exception cref="TimeoutException">Der Gruppenheader erschien nicht rechtzeitig.</exception>
    protected void WaitForWorkItemsGroup(string listsAutomationId, string name, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        string[]? zuletzt = null;
        while (DateTime.UtcNow < deadline)
        {
            zuletzt = GetWorkItemsGroupsNames(listsAutomationId);
            if (zuletzt.Contains(name))
                return;

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"Gruppenheader 'WorkItemsGroup:{name}' erschien nicht innerhalb von {timeout.TotalSeconds}s. Vorhandene Gruppen: {string.Join(", ", zuletzt ?? [])}");
    }

    /// <summary>
    /// Schaltet den Auf-/Zuklapp-Zustand des Gruppenkopfs 'WorkItemsGroup:{name}' einer
    /// Aufgabenliste per ExpandCollapsePattern des GroupItem-Containers um und wartet,
    /// bis der gemeldete Zustand dem Ziel entspricht.
    /// </summary>
    /// <param name="listsAutomationId">Die AutomationId der Listenwurzel.</param>
    /// <param name="name">Der Gruppenname ohne das 'WorkItemsGroup:'-Präfix.</param>
    /// <param name="collapsed"><c>true</c> = zuklappen, <c>false</c> = aufklappen.</param>
    /// <exception cref="TimeoutException">Der Zielzustand wurde nicht rechtzeitig gemeldet.</exception>
    protected void SetWorkItemsGroupCollapsed(string listsAutomationId, string name, bool collapsed)
    {
        var ziel = collapsed ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded;
        var deadline = DateTime.UtcNow + Medium;
        while (DateTime.UtcNow < deadline)
        {
            if (GetWorkItemsGroupCollapseState(listsAutomationId, name) == ziel)
                return;

            var pattern = FindWorkItemsGroup(listsAutomationId, name)
                ?.Patterns.ExpandCollapse.PatternOrDefault;
            if (pattern is not null)
            {
                try
                {
                    if (collapsed)
                    {
                        pattern.Collapse();
                    }
                    else
                    {
                        pattern.Expand();
                    }
                }
                catch (FlaUI.Core.Exceptions.FlaUIException)
                {
                    // UIA-Provider des im Aufbau befindlichen Gruppen-Containers transient
                    // nicht erreichbar - die Warteschleife versucht es erneut.
                }
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"Gruppe 'WorkItemsGroup:{name}' erreichte nicht innerhalb von {Medium.TotalSeconds}s den Zustand '{ziel}'.");
    }

    /// <summary>
    /// Liest den <see cref="ExpandCollapseState"/> des Gruppenkopfs 'WorkItemsGroup:{name}' einer
    /// Aufgabenliste (<c>null</c>, wenn die Gruppe oder ihr ExpandCollapsePattern nicht gefunden wird).
    /// </summary>
    /// <param name="listsAutomationId">Die AutomationId der Listenwurzel.</param>
    /// <param name="name">Der Gruppenname ohne das 'WorkItemsGroup:'-Präfix.</param>
    /// <returns>Der gemeldete Zustand oder <c>null</c>.</returns>
    protected ExpandCollapseState? GetWorkItemsGroupCollapseState(string listsAutomationId, string name)
    {
        try
        {
            var pattern = FindWorkItemsGroup(listsAutomationId, name)
                ?.Patterns.ExpandCollapse.PatternOrDefault;
            return pattern?.ExpandCollapseState;
        }
        catch (FlaUI.Core.Exceptions.FlaUIException)
        {
            return null;
        }
    }

    /// <summary>
    /// Wartet, bis der Gruppenkopf 'WorkItemsGroup:{name}' einer Aufgabenliste den erwarteten
    /// <see cref="ExpandCollapseState"/> meldet (deckt die verspätete Wiederherstellung des
    /// gespeicherten Zugeklappt-Zustands nach Moduswechsel/Neustart ab).
    /// </summary>
    /// <param name="listsAutomationId">Die AutomationId der Listenwurzel.</param>
    /// <param name="name">Der Gruppenname ohne das 'WorkItemsGroup:'-Präfix.</param>
    /// <param name="expected">Der erwartete Zustand.</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Der gemeldete Zielzustand.</returns>
    /// <exception cref="TimeoutException">Der Zielzustand wurde nicht rechtzeitig gemeldet.</exception>
    protected ExpandCollapseState WaitForWorkItemsGroupCollapseState(
        string listsAutomationId, string name, ExpandCollapseState expected, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        ExpandCollapseState? zuletzt = null;
        while (DateTime.UtcNow < deadline)
        {
            zuletzt = GetWorkItemsGroupCollapseState(listsAutomationId, name);
            if (zuletzt == expected)
                return expected;

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"Gruppe 'WorkItemsGroup:{name}' meldete nicht innerhalb von {timeout.TotalSeconds}s '{expected}'. Zuletzt gesehen: '{zuletzt?.ToString() ?? "nicht gefunden"}'.");
    }

    /// <summary>Sucht das GroupItem-Element 'WorkItemsGroup:{name}' unter der Listenwurzel.</summary>
    private AutomationElement? FindWorkItemsGroup(string listsAutomationId, string name)
    {
        var list = Window.FindFirstDescendant(cf => cf.ByAutomationId(listsAutomationId));
        return list?.FindFirstDescendant(cf => cf.ByName($"WorkItemsGroup:{name}"));
    }

    /// <summary>Liest den <c>HelpText</c> eines Elements aus; fällt auf <c>Name</c> zurück, falls leer oder nicht unterstützt.</summary>
    /// <param name="element">Das auszulesende Element.</param>
    /// <returns>Der HelpText, oder falls leer, der Name des Elements.</returns>
    protected static string GetHelpTextOrName(AutomationElement element)
        => ElementWaitHelper.GetHelpTextOrName(element);

    /// <summary>
    /// Navigiert über <see cref="WindowExtensions.CurrentView"/> so lange zu übergeordneten Ansichten,
    /// bis das Dashboard sichtbar ist. Wird von <c>ForceClose(recurseToDashboard: true)</c>-Implementierungen genutzt.
    /// </summary>
    protected void RecurseToDashboard()
    {
        BaseWindowView current;
        try
        {
            current = Window.CurrentView();
        }
        catch (InvalidOperationException)
        {
            new DashboardView(Window).ForceShow();
            return;
        }

        if (current is DashboardView)
            return;

        current.ForceClose(true);
    }
}
