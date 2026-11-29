using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Softwareschmiede.Tests.E2E.Views;

/// <summary>View für die Dashboard-Startansicht.</summary>
public sealed class DashboardView : BaseWindowView
{
    /// <summary>AutomationId der Aufgabenliste auf dem Dashboard.</summary>
    private const string WorkItemsListAutomationId = "ActiveWorkItemsListDashboard";

    /// <summary>Namenspräfix der Modus-Umschalter der Dashboard-Aufgabenliste.</summary>
    private const string WorkItemsModePrefix = "DashboardWorkItemsMode:";

    /// <param name="window">Das Hauptfenster der Anwendung.</param>
    public DashboardView(Window window) : base(window)
    {
    }

    /// <inheritdoc/>
    public override bool IsVisible
        => ElementExists(Window, cf => cf.ByName("Dashboard").And(cf.ByControlType(ControlType.Text)));

    /// <inheritdoc/>
    public override DashboardView ForceShow()
    {
        if (IsVisible)
            return this;

        Menu.NavigateToDashboard();
        return this;
    }

    /// <inheritdoc/>
    public override DashboardView ForceClose(bool recurseToDashboard) => this;

    /// <returns><c>true</c>, wenn das Recovery-Banner ("Aufgabe(n) benötigen Wiederherstellung.") sichtbar ist.</returns>
    public bool HasRecoveryBanner() => ElementExists(Window, cf => cf.ByName("Aufgabe(n) benötigen Wiederherstellung."));

    /// <summary>
    /// Schaltet den Anzeigemodus der Dashboard-Aufgabenliste um (Klick auf den
    /// 'DashboardWorkItemsMode:{modus}'-Umschalter — ansichtsspezifischer Anker, da die
    /// Seitenleisten-Umschalter 'WorkItemsMode:*' heißen).
    /// </summary>
    /// <param name="mode">Der anzuzeigende Modus ("Datum", "Repository", "KI" oder "Kind").</param>
    /// <returns>Diese Instanz.</returns>
    public DashboardView SetWorkItemsListsMode(string mode)
    {
        ClickWorkItemsModeSwitch(WorkItemsModePrefix, mode);
        return this;
    }

    /// <summary>
    /// Liest die Gruppennamen der Dashboard-Aufgabenliste im gruppierten Modus
    /// (UIA-Namen 'WorkItemsGroup:{Name}' der Gruppenheader, gescoped unter 'ActiveWorkItemsListDashboard').
    /// </summary>
    /// <returns>Die Gruppennamen ohne das 'WorkItemsGroup:'-Präfix; leer im flachen Modus.</returns>
    public string[] GetWorkItemsGroupsNames() => GetWorkItemsGroupsNames(WorkItemsListAutomationId);

    /// <summary>
    /// Wartet, bis der Gruppenheader 'WorkItemsGroup:{name}' in der Dashboard-Aufgabenliste
    /// erscheint (gescoped unter 'ActiveWorkItemsListDashboard').
    /// </summary>
    /// <param name="name">Der erwartete Gruppenname (z. B. ein Repository-Name).</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Diese Instanz.</returns>
    /// <exception cref="TimeoutException">Der Gruppenheader erschien nicht rechtzeitig.</exception>
    public DashboardView WaitForWorkItemsGroup(string name, TimeSpan timeout)
    {
        WaitForWorkItemsGroup(WorkItemsListAutomationId, name, timeout);
        return this;
    }

    /// <summary>
    /// Schaltet den Auf-/Zuklapp-Zustand des Gruppenkopfs 'WorkItemsGroup:{name}' der
    /// Dashboard-Aufgabenliste per ExpandCollapsePattern um und wartet den Zielzustand ab.
    /// </summary>
    /// <param name="name">Der Gruppenname ohne das 'WorkItemsGroup:'-Präfix.</param>
    /// <param name="collapsed"><c>true</c> = zuklappen, <c>false</c> = aufklappen.</param>
    /// <returns>Diese Instanz.</returns>
    /// <exception cref="TimeoutException">Der Zielzustand wurde nicht rechtzeitig gemeldet.</exception>
    public DashboardView SetWorkItemsGroupCollapsed(string name, bool collapsed)
    {
        SetWorkItemsGroupCollapsed(WorkItemsListAutomationId, name, collapsed);
        return this;
    }

    /// <summary>
    /// Liest den ExpandCollapseState des Gruppenkopfs 'WorkItemsGroup:{name}' der
    /// Dashboard-Aufgabenliste (<c>null</c>, wenn nicht gefunden).
    /// </summary>
    /// <param name="name">Der Gruppenname ohne das 'WorkItemsGroup:'-Präfix.</param>
    /// <returns>Der gemeldete Zustand oder <c>null</c>.</returns>
    public ExpandCollapseState? GetWorkItemsGroupCollapseState(string name)
        => GetWorkItemsGroupCollapseState(WorkItemsListAutomationId, name);

    /// <summary>
    /// Wartet, bis der Gruppenkopf 'WorkItemsGroup:{name}' der Dashboard-Aufgabenliste
    /// den erwarteten Zustand meldet.
    /// </summary>
    /// <param name="name">Der Gruppenname ohne das 'WorkItemsGroup:'-Präfix.</param>
    /// <param name="expected">Der erwartete Zustand.</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Der gemeldete Zielzustand.</returns>
    /// <exception cref="TimeoutException">Der Zielzustand wurde nicht rechtzeitig gemeldet.</exception>
    public ExpandCollapseState WaitForWorkItemsGroupCollapseState(string name, ExpandCollapseState expected, TimeSpan timeout)
        => WaitForWorkItemsGroupCollapseState(WorkItemsListAutomationId, name, expected, timeout);
}
