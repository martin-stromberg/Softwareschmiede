using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Softwareschmiede.Tests.E2E.Views;

/// <summary>View für das persistente Navigationsmenü der Anwendung (Dashboard/Projects/Settings).</summary>
public sealed class MenuView : BaseWindowView
{
    private static readonly string[] DashboardButtonNames = ["Dashboard"];
    private static readonly string[] ProjectsButtonNames = [" Projekte", "Projekte"];
    private static readonly string[] SettingsButtonNames = [" Einstellungen", "Einstellungen"];

    /// <summary>AutomationId der Aufgabenliste in der Seitenleiste.</summary>
    private const string WorkItemsListAutomationId = "ActiveWorkItemsListMenu";

    /// <summary>Namenspräfix der Modus-Umschalter der Seitenleisten-Aufgabenliste.</summary>
    private const string WorkItemsModePrefix = "WorkItemsMode:";

    /// <param name="window">Das Hauptfenster der Anwendung.</param>
    public MenuView(Window window) : base(window)
    {
    }

    /// <inheritdoc/>
    public override bool IsVisible
        => ElementExists(Window, cf => cf.ByName("Dashboard"))
           && TryFindNavigationButton(ProjectsButtonNames) is not null
           && TryFindNavigationButton(SettingsButtonNames) is not null;

    /// <inheritdoc/>
    public override MenuView ForceShow() => this;

    /// <inheritdoc/>
    public override MenuView ForceClose(bool recurseToDashboard) => this;

    /// <summary>Klickt den "Dashboard"-Button und wartet auf den Dashboard-Seitentitel.</summary>
    /// <returns>Die Dashboard-Ansicht.</returns>
    public DashboardView NavigateToDashboard()
    {
        var dashboard = new DashboardView(Window);
        NavigateUntilVisible(
            DashboardButtonNames,
            () => dashboard.IsVisible,
            "Dashboard sollte nach Klick auf 'Dashboard' sichtbar sein.");
        return dashboard;
    }

    /// <summary>Klickt den "Projects"-Button und wartet auf die Projektliste.</summary>
    /// <returns>Die Projektlisten-Ansicht.</returns>
    public ProjectListView NavigateToProjects()
    {
        var projectList = new ProjectListView(Window);
        NavigateUntilVisible(
            ProjectsButtonNames,
            () => projectList.IsVisible,
            "Projektliste sollte nach Klick auf 'Projects' sichtbar sein.");
        return projectList;
    }

    /// <summary>Klickt den "Settings"-Button und wartet auf die Einstellungs-Tabs.</summary>
    /// <returns>Die Settings-Ansicht.</returns>
    public SettingsView NavigateToSettings()
    {
        var settings = new SettingsView(Window);
        NavigateUntilVisible(
            SettingsButtonNames,
            () => settings.IsVisible,
            "Settings sollten nach Klick auf 'Settings' sichtbar sein.");
        return settings;
    }

    /// <returns>Der in der Fußzeile der Navigations-Seitenleiste angezeigte Versionstext ("AppVersionText").</returns>
    public string GetVersionText() => WaitForElement(Window, cf => cf.ByAutomationId("AppVersionText"), Short).Name;

    /// <summary>Liest den Anzahl-Text des Auto-Shutdown-Blocks ("AutoShutdownRunningCount").</summary>
    /// <returns>Der Anzeigetext oder <c>null</c>, wenn das Element nicht sichtbar ist.</returns>
    public string? GetAutoShutdownRunningCountText()
        => ReadElementText("AutoShutdownRunningCount");

    /// <summary>Wartet, bis der Anzahl-Text des Auto-Shutdown-Blocks <paramref name="partText"/> enthält.</summary>
    /// <param name="partText">Der erwartete Teiltext (z. B. "1 laufende").</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Der vollständige Anzeigetext.</returns>
    /// <exception cref="TimeoutException">Der Text erschien nicht rechtzeitig.</exception>
    public string WaitForAutoShutdownRunningCountText(string partText, TimeSpan timeout)
        => WaitOnElementText("AutoShutdownRunningCount", partText, timeout);

    /// <summary>Gibt an, ob die Aktivierungs-Checkbox des Auto-Shutdowns sichtbar ist.</summary>
    /// <returns><c>true</c>, wenn die Checkbox vorhanden und nicht ausgeblendet ist.</returns>
    public bool IsAutoShutdownActivateVisible()
        => IsElementVisible("ActivateAutoShutdown");

    /// <summary>Wartet, bis die Aktivierungs-Checkbox des Auto-Shutdowns nicht mehr sichtbar ist.</summary>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Diese Instanz.</returns>
    /// <exception cref="TimeoutException">Die Checkbox blieb sichtbar.</exception>
    public MenuView WaitForAutoShutdownActivateDisappeared(TimeSpan timeout)
        => WaitOnElementInvisible("ActivateAutoShutdown", timeout);

    /// <summary>Liest den gesetzten Zustand der Aktivierungs-Checkbox (<c>null</c> bei nicht gefundener Checkbox).</summary>
    /// <returns>Der Checked-Zustand oder <c>null</c>.</returns>
    public bool? GetAutoShutdownEnabledChecked()
        => GetCheckBoxChecked("ActivateAutoShutdown");

    /// <summary>Setzt die Aktivierungs-Checkbox auf den gewünschten Zustand (Togglen nur bei Abweichung).</summary>
    /// <param name="enabled">Der Zielzustand.</param>
    /// <returns>Diese Instanz.</returns>
    /// <exception cref="TimeoutException">Die Checkbox wurde nicht rechtzeitig sichtbar.</exception>
    public MenuView SetAutoShutdownEnabled(bool enabled)
        => SetCheckBoxState(
            "ActivateAutoShutdown",
            enabled,
            "Die Auto-Shutdown-Aktivierungs-Checkbox wurde nicht rechtzeitig sichtbar.");

    /// <summary>Gibt an, ob das Toleranz-Textfeld sichtbar ist (Optionen nur bei aktiviertem Schalter).</summary>
    /// <returns><c>true</c>, wenn das Feld vorhanden und nicht ausgeblendet ist.</returns>
    public bool IsAutoShutdownToleranceVisible()
        => IsElementVisible("AutoShutdownToleranceMinutes");

    /// <summary>
    /// Wartet, bis das Toleranz-Textfeld sichtbar ist. Das Options-Panel blendet sich über
    /// <c>AutoShutdownOptionenSichtbar</c> frühestens im selben Render-Pass wie die
    /// Aktivierungs-Checkbox ein — nach <see cref="SetAutoShutdownEnabled"/> kann ein
    /// direkter Read das Feld daher noch nicht sehen.
    /// </summary>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Diese Instanz.</returns>
    /// <exception cref="TimeoutException">Das Toleranz-Feld wurde nicht rechtzeitig sichtbar.</exception>
    public MenuView WaitForAutoShutdownToleranceVisible(TimeSpan timeout)
    {
        WaitForElement(Window, cf => cf.ByAutomationId("AutoShutdownToleranceMinutes"), timeout);
        return this;
    }

    /// <summary>Setzt den Toleranzwert (Minuten) im Auto-Shutdown-Optionsfeld.</summary>
    /// <param name="minutes">Der einzugebende Wert als Text.</param>
    /// <returns>Diese Instanz.</returns>
    public MenuView SetAutoShutdownTolerance(string minutes)
    {
        var field = WaitForElement(Window, cf => cf.ByAutomationId("AutoShutdownToleranceMinutes"), Medium).AsTextBox();
        field.Focus();
        field.Text = minutes;
        return this;
    }

    /// <summary>Liest den aktuellen Text des Toleranz-Feldes.</summary>
    /// <returns>Der Feldtext oder <c>null</c>, wenn das Feld nicht gefunden wurde.</returns>
    public string? GetAutoShutdownToleranceText()
        => Window.FindFirstDescendant(cf => cf.ByAutomationId("AutoShutdownToleranceMinutes"))
            ?.AsTextBox().Text;

    /// <summary>Liest den gesetzten Zustand der Erzwingen-Checkbox (<c>null</c> bei nicht gefundener Checkbox).</summary>
    /// <returns>Der Checked-Zustand oder <c>null</c>.</returns>
    public bool? GetAutoShutdownForceChecked()
        => GetCheckBoxChecked("ForceAutoShutdown");

    /// <summary>Setzt die Erzwingen-Checkbox auf den gewünschten Zustand (Togglen nur bei Abweichung).</summary>
    /// <param name="force">Der Zielzustand.</param>
    /// <returns>Diese Instanz.</returns>
    /// <exception cref="TimeoutException">Die Checkbox wurde nicht rechtzeitig sichtbar.</exception>
    public MenuView SetAutoShutdownForce(bool force)
        => SetCheckBoxState(
            "ForceAutoShutdown",
            force,
            "Die Auto-Shutdown-Erzwingen-Checkbox wurde nicht rechtzeitig sichtbar.");

    /// <summary>Liest den Countdown-Text des Auto-Shutdown-Blocks ("AutoShutdownCountdown").</summary>
    /// <returns>Der Anzeigetext oder <c>null</c>, wenn kein Countdown sichtbar ist.</returns>
    public string? GetAutoShutdownCountdownText()
        => ReadElementText("AutoShutdownCountdown");

    /// <summary>Wartet, bis der Countdown-Text sichtbar ist und <paramref name="partText"/> enthält.</summary>
    /// <param name="partText">Der erwartete Teiltext (z. B. "Herunterfahren in").</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Der vollständige Anzeigetext.</returns>
    /// <exception cref="TimeoutException">Der Countdown-Text erschien nicht rechtzeitig.</exception>
    public string WaitForAutoShutdownCountdownText(string partText, TimeSpan timeout)
        => WaitOnElementText("AutoShutdownCountdown", partText, timeout);

    /// <summary>Wartet, bis kein Countdown-Text mehr sichtbar ist.</summary>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Diese Instanz.</returns>
    /// <exception cref="TimeoutException">Der Countdown-Text blieb sichtbar.</exception>
    public MenuView WaitForAutoShutdownCountdownDisappeared(TimeSpan timeout)
        => WaitOnElementDisappeared("AutoShutdownCountdown", timeout);

    /// <summary>
    /// Klickt den "Programmupdate prüfen"-Button der Seitenleiste. Der Button ist erst nach dem
    /// Laden der Update--Einstellungen aktiviert - der Klick wartet daher begrenzt auf die
    /// Aktivierung, damit ein Klick nicht wirkungslos auf einen noch gesperrten Button trifft.
    /// </summary>
    /// <returns>Diese Instanz.</returns>
    public MenuView CheckClickUpdate()
    {
        var deadline = DateTime.UtcNow + Medium;
        while (DateTime.UtcNow < deadline)
        {
            var button = Window.FindFirstDescendant(
                cf => cf.ByName("Programmupdate prüfen").And(cf.ByControlType(ControlType.Button)));
            if (button is not null && !button.IsOffscreen && button.IsEnabled)
            {
                try
                {
                    button.ClickInForeground();
                    return this;
                }
                catch (FlaUI.Core.Exceptions.FlaUIException)
                {
                    // Element kann zwischen Prüfung und Klick kurzzeitig keinen klickbaren
                    // Punkt haben (Layout-Umbau) - nächster Schleifendurchlauf versucht erneut.
                }
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException("Der 'Programmupdate prüfen'-Button wurde nicht rechtzeitig aktiviert.");
    }

    /// <summary>Klickt den "Programmupdate starten"-Button der Seitenleiste (nur bei Updateangebot sichtbar).</summary>
    /// <returns>Diese Instanz.</returns>
    /// <exception cref="TimeoutException">Der Button ist nicht sichtbar, weil kein Update angeboten wird.</exception>
    public MenuView StartClickUpdate()
    {
        var deadline = DateTime.UtcNow + Medium;
        while (DateTime.UtcNow < deadline)
        {
            var button = Window.FindFirstDescendant(
                cf => cf.ByName("Programmupdate starten").And(cf.ByControlType(ControlType.Button)));
            if (button is not null && !button.IsOffscreen)
            {
                try
                {
                    button.ClickInForeground();
                    return this;
                }
                catch (FlaUI.Core.Exceptions.FlaUIException)
                {
                    // Element kann zwischen Prüfung und Klick kurzzeitig keinen klickbaren
                    // Punkt haben (Layout-Umbau) - nächster Schleifendurchlauf versucht erneut.
                }
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException("Der 'Programmupdate starten'-Button wurde nicht rechtzeitig sichtbar.");
    }

    /// <summary>Gibt an, ob der "Programmupdate starten"-Button aktuell sichtbar ist (Updateangebot liegt an).</summary>
    /// <returns><c>true</c>, wenn der Button im Automation-Baum vorhanden und nicht ausgeblendet ist.</returns>
    public bool IsUpdateStartButtonVisible()
    {
        var button = Window.FindFirstDescendant(
            cf => cf.ByName("Programmupdate starten").And(cf.ByControlType(ControlType.Button)));
        return button is not null && !button.IsOffscreen;
    }

    /// <summary>Gibt an, ob der "Programmupdate starten"-Button sichtbar und aktiviert ist.</summary>
    /// <returns><c>true</c>, wenn der Button sichtbar und klickbar ist.</returns>
    public bool IsUpdateStartButtonEnabled()
    {
        var button = Window.FindFirstDescendant(
            cf => cf.ByName("Programmupdate starten").And(cf.ByControlType(ControlType.Button)));
        return button is not null && !button.IsOffscreen && button.IsEnabled;
    }

    /// <summary>Gibt an, ob der "Programmupdate prüfen"-Button aktuell aktiviert ist.</summary>
    /// <returns><c>true</c>, wenn der Button klickbar ist.</returns>
    public bool IsUpdateCheckButtonEnabled()
    {
        var button = Window.FindFirstDescendant(
            cf => cf.ByName("Programmupdate prüfen").And(cf.ByControlType(ControlType.Button)));
        return button is not null && button.IsEnabled;
    }

    /// <summary>
    /// Liest die angebotene Update-Version aus dem ToolTip des "Programmupdate starten"-Buttons.
    /// WPF bildet <c>ToolTip</c> auf die UIA-Eigenschaft <c>HelpText</c> ab; diese enthält den
    /// gebundenen Rohwert (die Versionszeichenkette), nicht die StringFormat-Maske
    /// ("Update auf Version {0} vorbereiten"). Beide Formen werden akzeptiert.
    /// </summary>
    /// <returns>Die angebotene Versionszeichenkette oder <c>null</c>, wenn kein Update angeboten wird.</returns>
    public string? GetOfferedUpdateVersion()
    {
        var button = Window.FindFirstDescendant(
            cf => cf.ByName("Programmupdate starten").And(cf.ByControlType(ControlType.Button)));
        if (button is null || button.IsOffscreen)
            return null;

        var helpText = button.HelpText;
        const string prefix = "Update auf Version ";
        const string suffix = " vorbereiten";
        if (helpText is not null
            && helpText.StartsWith(prefix, StringComparison.Ordinal)
            && helpText.EndsWith(suffix, StringComparison.Ordinal))
        {
            return helpText[prefix.Length..^suffix.Length];
        }

        // UIA liefert in HelpText den gebundenen Rohwert (die Version), nicht die
        // StringFormat-Maske - der nicht maskierte Text ist das Updateangebot.
        return string.IsNullOrEmpty(helpText) ? null : helpText;
    }

    /// <summary>
    /// Wartet, bis der "Programmupdate starten"-Button erscheint, und liefert die angebotene Version.
    /// </summary>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Die angebotene Versionszeichenkette.</returns>
    /// <exception cref="TimeoutException">Es wurde kein Update angeboten.</exception>
    public string WaitForOfferedUpdateVersion(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var version = GetOfferedUpdateVersion();
            if (version is not null)
                return version;

            Thread.Sleep(200);
        }

        var button = Window.FindFirstDescendant(
            cf => cf.ByName("Programmupdate starten").And(cf.ByControlType(ControlType.Button)));
        throw new TimeoutException(
            $"Innerhalb von {timeout.TotalSeconds}s wurde kein Updateangebot angezeigt. " +
            $"Diagnose: Button={(button is null ? "nicht gefunden" : $"gefunden, IsOffscreen={button.IsOffscreen}, HelpText='{button.HelpText}'")}, " +
            $"Hinweis='{GetUpdateNotice()}'");
    }

    /// <summary>Liest den aktuellen "UpdateNotice"-Text der Seitenleiste.</summary>
    /// <returns>Der Hinweistext oder <c>null</c>, wenn kein Hinweis angezeigt wird.</returns>
    /// <remarks>
    /// Das Element trägt kein <c>AutomationProperties.Name</c> - der gebundene Hinweistext ist
    /// daher als UIA-Name des TextBlocks lesbar.
    /// </remarks>
    public string? GetUpdateNotice()
    {
        var element = Window.FindFirstDescendant(cf => cf.ByAutomationId("UpdateNotice"));
        if (element is null || element.IsOffscreen)
            return null;

        return element.Name;
    }

    /// <summary>Wartet, bis der "UpdateNotice" einen Text enthält, der <paramref name="partText"/> umfasst.</summary>
    /// <param name="partText">Der erwartete Teiltext.</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Der vollständige Hinweistext.</returns>
    /// <exception cref="TimeoutException">Der Hinweis erschien nicht rechtzeitig.</exception>
    public string WaitForUpdateNotice(string partText, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        string? last = null;
        while (DateTime.UtcNow < deadline)
        {
            last = GetUpdateNotice();
            if (last is not null && last.Contains(partText, StringComparison.Ordinal))
                return last;

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"UpdateNotice enthielt nicht innerhalb von {timeout.TotalSeconds}s '{partText}'. Zuletzt gesehen: '{last}'.");
    }

    /// <summary>
    /// Wechselt über die Aufgabenliste in der Seitenleiste ("Aktive Aufgaben") direkt zur angegebenen
    /// Aufgabe, ohne über "Zurück" zu navigieren.
    /// </summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <returns>Die Aufgabendetailansicht der Zielaufgabe.</returns>
    public TaskDetailView NavigateToTask(string taskTitle)
    {
        WaitForElement(ActiveWorkItemsListMenuElement(), cf => cf.ByName($"WorkItemNavigate:{taskTitle}"), Medium).AsButton().ClickInForeground();
        return new TaskDetailView(Window);
    }

    /// <summary>
    /// Klappt die Navigation aus, falls sie eingeklappt ist (in der 48-px-Leiste sind die
    /// Modus-Umschalter der Aufgabenliste verborgen). Erkennt den Zustand an der Sichtbarkeit
    /// des 'WorkItemsMode:Date'-Umschalters.
    /// </summary>
    /// <returns>Diese Instanz.</returns>
    public MenuView EnsureNavigationExpanded()
        => EnsureNavigationState(
            expanded: true,
            "Die Navigation konnte nicht ausgeklappt werden (WorkItemsMode:Date nicht sichtbar).");

    /// <summary>
    /// Klappt die Navigation ein, falls sie ausgeklappt ist (in der 48-px-Leiste sind die
    /// Modus-Umschalter der Aufgabenliste verborgen). Erkennt den Zustand an der Sichtbarkeit
    /// des 'WorkItemsMode:Date'-Umschalters.
    /// </summary>
    /// <returns>Diese Instanz.</returns>
    public MenuView EnsureNavigationCollapsed()
        => EnsureNavigationState(
            expanded: false,
            "Die Navigation konnte nicht eingeklappt werden (WorkItemsMode:Date blieb sichtbar).");

    /// <summary>Klappt die Navigation in den gewünschten Zustand und wartet auf die zugehörige
    /// Sichtbarkeit des 'WorkItemsMode:Date'-Umschalters.</summary>
    /// <param name="expanded"><c>true</c> für ausgeklappt, <c>false</c> für eingeklappt.</param>
    /// <param name="timeoutMessage">Die Timeout-Meldung bei ausbleibendem Zielzustand.</param>
    /// <returns>Diese Instanz.</returns>
    private MenuView EnsureNavigationState(bool expanded, string timeoutMessage)
    {
        var deadline = DateTime.UtcNow + Medium;
        var toggleClicked = false;
        while (DateTime.UtcNow < deadline)
        {
            var modeButton = Window.FindFirstDescendant(cf => cf.ByName($"{WorkItemsModePrefix}Date"));
            var modeVisible = modeButton is not null && !modeButton.IsOffscreen;
            if (modeVisible == expanded)
                return this;

            if (!toggleClicked)
            {
                var toggle = Window.FindFirstDescendant(
                    cf => cf.ByName("☰").And(cf.ByControlType(ControlType.Button)));
                if (toggle is not null)
                {
                    toggle.ClickInForeground();
                    toggleClicked = true;
                }
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException(timeoutMessage);
    }

    /// <summary>
    /// Schaltet den Anzeigemodus der Seitenleisten-Aufgabenliste um (Klick auf den
    /// 'WorkItemsMode:{modus}'-Umschalter). Fensterweit eindeutig, da die Dashboard-Umschalter
    /// 'DashboardWorkItemsMode:*' heißen.
    /// </summary>
    /// <param name="mode">Der anzuzeigende Modus ("Datum", "Repository", "KI" oder "Kind").</param>
    /// <returns>Diese Instanz.</returns>
    public MenuView SetWorkItemsListsMode(string mode)
    {
        ClickWorkItemsModeSwitch(WorkItemsModePrefix, mode);
        return this;
    }

    /// <summary>
    /// Liest die Gruppennamen der Seitenleisten-Aufgabenliste im gruppierten Modus
    /// (UIA-Namen 'WorkItemsGroup:{Name}' der Gruppenheader, gescoped unter 'ActiveWorkItemsListMenu').
    /// </summary>
    /// <returns>Die Gruppennamen ohne das 'WorkItemsGroup:'-Präfix; leer im flachen Modus.</returns>
    public string[] GetWorkItemsGroupsNames() => GetWorkItemsGroupsNames(WorkItemsListAutomationId);

    /// <summary>
    /// Wartet, bis der Gruppenheader 'WorkItemsGroup:{name}' in der Seitenleisten-Aufgabenliste
    /// erscheint (gescoped unter 'ActiveWorkItemsListMenu').
    /// </summary>
    /// <param name="name">Der erwartete Gruppenname (z. B. ein Repository-Name).</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Diese Instanz.</returns>
    /// <exception cref="TimeoutException">Der Gruppenheader erschien nicht rechtzeitig.</exception>
    public MenuView WaitForWorkItemsGroup(string name, TimeSpan timeout)
    {
        WaitForWorkItemsGroup(WorkItemsListAutomationId, name, timeout);
        return this;
    }

    /// <summary>
    /// Schaltet den Auf-/Zuklapp-Zustand des Gruppenkopfs 'WorkItemsGroup:{name}' der
    /// Seitenleisten-Aufgabenliste per ExpandCollapsePattern um und wartet den Zielzustand ab.
    /// </summary>
    /// <param name="name">Der Gruppenname ohne das 'WorkItemsGroup:'-Präfix.</param>
    /// <param name="collapsed"><c>true</c> = zuklappen, <c>false</c> = aufklappen.</param>
    /// <returns>Diese Instanz.</returns>
    /// <exception cref="TimeoutException">Der Zielzustand wurde nicht rechtzeitig gemeldet.</exception>
    public MenuView SetWorkItemsGroupCollapsed(string name, bool collapsed)
    {
        SetWorkItemsGroupCollapsed(WorkItemsListAutomationId, name, collapsed);
        return this;
    }

    /// <summary>
    /// Liest den ExpandCollapseState des Gruppenkopfs 'WorkItemsGroup:{name}' der
    /// Seitenleisten-Aufgabenliste (<c>null</c>, wenn nicht gefunden).
    /// </summary>
    /// <param name="name">Der Gruppenname ohne das 'WorkItemsGroup:'-Präfix.</param>
    /// <returns>Der gemeldete Zustand oder <c>null</c>.</returns>
    public ExpandCollapseState? GetWorkItemsGroupCollapseState(string name)
        => GetWorkItemsGroupCollapseState(WorkItemsListAutomationId, name);

    /// <summary>
    /// Wartet, bis der Gruppenkopf 'WorkItemsGroup:{name}' der Seitenleisten-Aufgabenliste
    /// den erwarteten Zustand meldet.
    /// </summary>
    /// <param name="name">Der Gruppenname ohne das 'WorkItemsGroup:'-Präfix.</param>
    /// <param name="expected">Der erwartete Zustand.</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Der gemeldete Zielzustand.</returns>
    /// <exception cref="TimeoutException">Der Zielzustand wurde nicht rechtzeitig gemeldet.</exception>
    public ExpandCollapseState WaitForWorkItemsGroupCollapseState(string name, ExpandCollapseState expected, TimeSpan timeout)
        => WaitForWorkItemsGroupCollapseState(WorkItemsListAutomationId, name, expected, timeout);

    /// <summary>
    /// Liest die Kacheltitel der Seitenleisten-Aufgabenliste in ihrer sichtbaren Reihenfolge
    /// (Baumreihenfolge der 'WorkItemNavigate:{titel}'-Buttons, gescoped unter
    /// 'ActiveWorkItemsListMenu') — Grundlage für Staffelreihenfolge-Prüfungen im flachen Modus.
    /// </summary>
    /// <returns>Die Kacheltitel in sichtbarer Reihenfolge.</returns>
    public string[] GetActiveWorkItemTitlesInOrder()
        => ReadNavigateTitlesInOrder(ActiveWorkItemsListMenuElement());

    /// <summary>
    /// Liest die Kacheltitel innerhalb der Gruppe 'WorkItemsGroup:{groupName}' der
    /// Seitenleisten-Aufgabenliste in sichtbarer Reihenfolge — Grundlage für
    /// Staffelreihenfolge-Prüfungen innerhalb einer Gruppe.
    /// </summary>
    /// <param name="groupName">Der Gruppenname ohne das 'WorkItemsGroup:'-Präfix.</param>
    /// <returns>Die Kacheltitel der Gruppe in sichtbarer Reihenfolge.</returns>
    /// <exception cref="TimeoutException">Der Gruppenheader erschien nicht rechtzeitig.</exception>
    public string[] GetWorkItemTitlesInGroupOrder(string groupName)
    {
        var group = WaitForElement(
            ActiveWorkItemsListMenuElement(),
            cf => cf.ByName($"WorkItemsGroup:{groupName}"),
            Short);
        return ReadNavigateTitlesInOrder(group);
    }

    private static string[] ReadNavigateTitlesInOrder(AutomationElement scope)
    {
        const string prefix = "WorkItemNavigate:";
        return scope.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
            .Select(e => e.Name)
            .Where(n => n is not null && n.StartsWith(prefix, StringComparison.Ordinal))
            .Select(n => n![prefix.Length..])
            .ToArray();
    }

    /// <summary>
    /// Liest den in der Seitenleiste für die angegebene aktive Aufgabe angezeigten KI-Plugin-Namen
    /// (HelpText "KI: {Name}" - der UIA-Name des Elements ist seit der Symbolzeile der Glyph).
    /// </summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <returns>Der reine Plugin-Name ohne das "KI: "-Präfix.</returns>
    public string GetActiveTaskAiPluginName(string taskTitle)
    {
        var aiPluginText = WaitForElement(
            ActiveWorkItemsListMenuElement(),
            cf => cf.ByAutomationId($"ActiveWorkItemAiPlugin_{taskTitle}"),
            Short);
        var helpText = aiPluginText.HelpText;
        if (helpText is not null && helpText.StartsWith("KI: ", StringComparison.Ordinal))
        {
            return helpText.Substring(4);
        }

        throw new InvalidOperationException($"Für Aufgabe '{taskTitle}' wurde kein 'KI: '-Eintrag in der Seitenleiste gefunden. Gesehen: '{helpText}'.");
    }

    /// <summary>Liest den KI-Plugin-Glyph (UIA-Name des 'ActiveWorkItemAiPlugin_{titel}'-Elements) der Kachel.</summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <returns>Der angezeigte Glyph.</returns>
    public string GetActiveTaskAiPluginSymbol(string taskTitle)
        => WaitForElement(
            ActiveWorkItemsListMenuElement(),
            cf => cf.ByAutomationId($"ActiveWorkItemAiPlugin_{taskTitle}"),
            Short).Name;

    /// <summary>Liest den SCM-Plugin-Glyph (UIA-Name des 'ActiveWorkItemScmPlugin_{titel}'-Elements) der Kachel.</summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <returns>Der angezeigte Glyph.</returns>
    public string GetActiveTaskScmPluginSymbol(string taskTitle)
        => WaitForElement(
            ActiveWorkItemsListMenuElement(),
            cf => cf.ByAutomationId($"ActiveWorkItemScmPlugin_{taskTitle}"),
            Short).Name;

    /// <summary>Liest den Auftragsart-Glyph des Kachel-Badges (UIA-Name des 'ActiveWorkItemKindSymbol_{titel}'-TextBlocks; der Badge-Border selbst erzeugt keinen AutomationPeer).</summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <returns>Der angezeigte Glyph (z. B. "✋").</returns>
    public string GetActiveTaskKindSymbol(string taskTitle)
        => WaitForElement(
            ActiveWorkItemsListMenuElement(),
            cf => cf.ByAutomationId($"ActiveWorkItemKindSymbol_{taskTitle}"),
            Short).Name;

    /// <summary>
    /// Liest den Status-Glyph der Kachel. Der UIA-Name des Elements 'WorkItemStatus:{titel}' ist der
    /// E2E-Anker selbst - der sichtbare Text (Glyph) wird daher über das TextPattern gelesen.
    /// </summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <returns>Der angezeigte Status-Glyph (z. B. "▶", "⏸", "✓").</returns>
    public string GetActiveTaskStatusGlyph(string taskTitle)
    {
        var element = WaitForElement(
            ActiveWorkItemsListMenuElement(),
            cf => cf.ByName($"WorkItemStatus:{taskTitle}"),
            Short);
        if (element.Patterns.Text.IsSupported)
        {
            return element.Patterns.Text.Pattern.DocumentRange.GetText(-1);
        }

        // Fallback: AutomationId-Element ohne Name-Überschreibung lesen.
        var glyphElement = ActiveWorkItemsListMenuElement()
            .FindFirstDescendant(cf => cf.ByAutomationId($"ActiveWorkItemStatusGlyph_{taskTitle}"));
        return glyphElement?.Name ?? string.Empty;
    }

    /// <summary>Klickt den 'OffeneTodos:{titel}'-Button innerhalb der Kachel (verschachtelter Button, löst keine Kachel-Navigation aus).</summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <returns>Diese Instanz.</returns>
    public MenuView ClickOpenTodosButton(string taskTitle)
    {
        WaitForElement(
            ActiveWorkItemsListMenuElement(),
            cf => cf.ByName($"OpenTodos:{taskTitle}"),
            Medium).ClickInForeground();
        return this;
    }

    /// <summary>Gibt an, ob die Seitenleisten-Aufgabenliste ('ActiveWorkItemsListMenu')
    /// aktuell sichtbar ist — bei eingeklapptem Menü (48 px) ist sie ausgeblendet.</summary>
    /// <returns><c>true</c>, wenn das Listenelement gefunden wird und nicht ausgeblendet ist.</returns>
    public bool IsActiveWorkItemsListVisible()
        => IsElementVisible(WorkItemsListAutomationId);

    /// <summary>
    /// Liefert das Element des 'OpenTodos:{titel}'-Buttons einer Aufgabenliste — Grundlage
    /// für geometrische Assertions (BoundingRectangle/IsOffscreen); der HelpText enthält
    /// die OpenTodoLabelText-Variante (z. B. "2 Todos").
    /// </summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <param name="listAutomationId">Die AutomationId der Listenwurzel (Seitenleiste oder Dashboard).</param>
    /// <returns>Das Button-Element.</returns>
    /// <exception cref="TimeoutException">Der Button wurde nicht rechtzeitig sichtbar.</exception>
    public AutomationElement GetOpenTodosButton(string taskTitle, string listAutomationId = WorkItemsListAutomationId)
        => WaitForElement(
            WorkItemsListElement(listAutomationId),
            cf => cf.ByName($"OpenTodos:{taskTitle}"),
            Medium);

    /// <summary>
    /// Liefert das Element des 'WorkItemNavigate:{titel}'-Kachel-Buttons einer Aufgabenliste —
    /// UIA-sichtbarer Ersatz für die Kachelgrenzen (Bounds ≈ Kachel minus Margin="4"; der
    /// 'WorkItem:{titel}'-Border erzeugt keinen AutomationPeer).
    /// </summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <param name="listAutomationId">Die AutomationId der Listenwurzel (Seitenleiste oder Dashboard).</param>
    /// <returns>Das Kachel-Button-Element.</returns>
    /// <exception cref="TimeoutException">Die Kachel wurde nicht rechtzeitig sichtbar.</exception>
    public AutomationElement GetWorkItemTile(string taskTitle, string listAutomationId = WorkItemsListAutomationId)
        => WaitForElement(
            WorkItemsListElement(listAutomationId),
            cf => cf.ByName($"WorkItemNavigate:{taskTitle}"),
            Medium);

    /// <summary>Gibt an, ob noch ein 'ActiveWorkItemKindLabel_{titel}'-Element in der
    /// Seitenleisten-Aufgabenliste existiert (Badge-Klartext — seit Badge-nur-Symbol nicht
    /// mehr vorhanden).</summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <returns><c>true</c>, wenn das Element im Automation-Baum gefunden wird.</returns>
    public bool HasActiveTaskKindLabel(string taskTitle)
        => ActiveWorkItemsListMenuElement()
            .FindFirstDescendant(cf => cf.ByAutomationId($"ActiveWorkItemKindLabel_{taskTitle}")) is not null;

    /// <summary>Gibt an, ob ein 'ActiveWorkItemKindSymbol_{titel}'-Element in der
    /// Seitenleisten-Aufgabenliste existiert (<c>false</c> bei Aufgaben ohne bestimmbare
    /// Auftragsart — der Badge-Border ist dann ausgeblendet).</summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <returns><c>true</c>, wenn das Element im Automation-Baum gefunden wird.</returns>
    public bool HasActiveTaskKindSymbol(string taskTitle)
        => ActiveWorkItemsListMenuElement()
            .FindFirstDescendant(cf => cf.ByAutomationId($"ActiveWorkItemKindSymbol_{taskTitle}")) is not null;

    private AutomationElement ActiveWorkItemsListMenuElement()
        => WorkItemsListElement(WorkItemsListAutomationId);

    private AutomationElement WorkItemsListElement(string listAutomationId)
    {
        var list = Window.FindFirstDescendant(cf => cf.ByAutomationId(listAutomationId));
        return list ?? throw new InvalidOperationException(
            $"Das Element '{listAutomationId}' wurde im Hauptfenster nicht gefunden.");
    }

    /// <summary>
    /// Wartet, bis die Status-Kachel der Aufgabe in der Seitenleiste den erwarteten Status-Text als
    /// <c>AutomationProperties.HelpText</c> anzeigt (siehe ActiveTasksListControl.xaml).
    /// </summary>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <param name="expectedStatus">Der erwartete Status-Text (z. B. "▶ Läuft").</param>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Diese Instanz.</returns>
    /// <exception cref="TimeoutException">Wird geworfen, wenn der erwartete Status nicht rechtzeitig erscheint.</exception>
    public MenuView WaitForTaskStatus(string taskTitle, string expectedStatus, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        string? lastStatus = null;
        while (DateTime.UtcNow < deadline)
        {
            var statusElement = ActiveWorkItemsListMenuElement().FindFirstDescendant(cf => cf.ByName($"WorkItemStatus:{taskTitle}"));
            lastStatus = statusElement?.HelpText;
            if (lastStatus == expectedStatus)
                return this;

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"Statuskachel zeigte innerhalb von {timeout.TotalSeconds}s nicht den erwarteten Status '{expectedStatus}' an. Zuletzt gesehen: '{lastStatus}'.");
    }

    /// <summary>
    /// Klickt einen Navigations-Button und wartet, bis die Zielansicht sichtbar ist. Unter
    /// Systemlast kann ein einzelner Invoke-Klick ohne Reaktion bleiben (Element im UIA-Baum
    /// gefunden, die Command-Auslösung führte jedoch nicht zum Ansichtswechsel) - der Klick
    /// wird deshalb innerhalb des Gesamtzeitfensters in Intervallen wiederholt. Das ist für
    /// alle drei Navigationsziele idempotent (erneuter <c>CurrentView</c>-Wechsel auf dieselbe
    /// Ansicht; bei "Projects" schließt ein Wiederholungsklick lediglich ein ggf. offenes
    /// Detail). Das Fehlerbanner-Fail-Fast ("ErrorMessage") bleibt während des Wartens aktiv.
    /// </summary>
    /// <param name="buttonNames">Akzeptierte UIA-Namen des Navigations-Buttons.</param>
    /// <param name="targetVisible">Prädikat für die sichtbare Zielansicht.</param>
    /// <param name="errorText">Assert-Meldung bei ausbleibender Zielansicht.</param>
    private void NavigateUntilVisible(
        IReadOnlyList<string> buttonNames,
        Func<bool> targetVisible,
        string errorText)
    {
        // Erst auf den Button warten - fehlt er ganz, ist das eine andere Fehlerart als ein
        // verschluckter Klick und soll weiterhin mit eigenem Timeout diagnostiziert werden.
        WaitForNavigationButton(buttonNames, Short);

        var deadline = DateTime.UtcNow + Medium;
        var nextClick = DateTime.UtcNow;
        while (DateTime.UtcNow < deadline)
        {
            if (targetVisible())
                return;

            var errorMessage = Window.FindFirstDescendant(cf => cf.ByName("ErrorMessage"));
            if (errorMessage is not null && !errorMessage.IsOffscreen)
            {
                throw new InvalidOperationException(
                    $"In der Anwendung wird eine Fehlermeldung angezeigt: {GetHelpTextOrName(errorMessage)}");
            }

            if (DateTime.UtcNow >= nextClick)
            {
                try
                {
                    var button = TryFindNavigationButton(buttonNames);
                    if (button is not null)
                        button.ClickInForeground();
                }
                catch (FlaUI.Core.Exceptions.FlaUIException)
                {
                    // Das Element kann zwischen Fund und Klick ersetzt werden - der nächste
                    // Schleifendurchlauf versucht erneut.
                }

                nextClick = DateTime.UtcNow + TimeSpan.FromSeconds(2);
            }

            Thread.Sleep(200);
        }

        Assert.True(targetVisible(), errorText + " " + TryFindNavigationButton(buttonNames)?.DescribeClickTarget()
            + "; Window=" + Window.BoundingRectangle + "; Children=" + string.Join(" | ", Window.FindAllChildren().Select(e => e.ControlType + ":" + e.Name)));
    }

    private AutomationElement WaitForNavigationButton(IReadOnlyList<string> name, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var button = TryFindNavigationButton(name);
            if (button is not null)
                return button;

            Thread.Sleep(200);
        }

        var windowTitle = string.Empty;
        var children = string.Empty;
        try
        {
            windowTitle = Window.Title;
            children = string.Join(" | ", Window.FindAllChildren()
                .Select(k => $"{k.ControlType}:{k.Name}")
                .Take(20));
        }
        catch (Exception ex)
        {
            windowTitle = $"<Fehler: {ex.GetType().Name}: {ex.Message}>";
        }

        throw new TimeoutException(
            $"Navigations-Button wurde nicht innerhalb von {timeout.TotalSeconds}s gefunden. Gesucht: {string.Join(", ", name)}. " +
            $"Fenster: '{windowTitle}'. Kinder: {children}");
    }

    private AutomationElement? TryFindNavigationButton(IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            AutomationElement? button;
            try
            {
                button = Window.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.Button)));
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // UIA-Provider des Fensters transient nicht erreichbar - die
                // Warteschleife versucht es erneut statt hart zu scheitern.
                return null;
            }
            if (button is not null)
                return button;
        }

        return null;
    }

    /// <summary>Liest den UIA-Namen (Anzeigetext) eines Elements; <c>null</c>, wenn es fehlt oder ausgeblendet ist.</summary>
    private string? ReadElementText(string automationId)
    {
        var element = Window.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
        return element is null || element.IsOffscreen ? null : element.Name;
    }

    /// <summary>Gibt an, ob ein Element vorhanden und nicht ausgeblendet ist.</summary>
    private bool IsElementVisible(string automationId)
    {
        var element = Window.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
        return element is not null && !element.IsOffscreen;
    }

    /// <summary>Liest den Checked-Zustand einer Checkbox; <c>null</c>, wenn sie nicht gefunden wurde.</summary>
    private bool? GetCheckBoxChecked(string automationId)
        => Window.FindFirstDescendant(cf => cf.ByAutomationId(automationId))?.AsCheckBox().IsChecked;

    /// <summary>
    /// Setzt eine Checkbox auf den gewünschten Zustand: wartet auf Sichtbarkeit, klickt bei
    /// Abweichung (ggf. wiederholt) und kehrt erst zurück, wenn <c>IsChecked</c> den Zielzustand
    /// meldet — ein wirkungslos bleibender UIA-Klick wird so erkannt statt erst an späteren,
    /// nicht zusammenhängenden Asserts aufzuschlagen. Sonderfall <paramref name="target"/>
    /// <c>false</c>: Sichtbarkeitsregeln können die Checkbox synchron mit dem Ausschalten aus
    /// dem UIA-Baum kollabieren lassen (z. B. <c>AutoShutdownUiSichtbar</c> bei Anzahl 0 +
    /// Deaktivierung). War sie zuvor sichtbar und verschwindet nun, ist das Ausschalten damit
    /// bereits bewiesen — der Helper wartet nicht vergeblich auf einen lesbaren Zustand.
    /// </summary>
    /// <exception cref="TimeoutException">Die Checkbox wurde nicht rechtzeitig sichtbar oder erreichte den Zielzustand nicht.</exception>
    private MenuView SetCheckBoxState(string automationId, bool target, string errorText)
    {
        var deadline = DateTime.UtcNow + Medium;
        var nextClick = DateTime.UtcNow;
        var found = false;
        bool? lastIsChecked = null;
        while (DateTime.UtcNow < deadline)
        {
            var element = Window.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
            if (element is null || element.IsOffscreen)
            {
                // Verschwinden NACH dem ersten Sichtbarwerden beweist bei ziel == false
                // den ausgeschalteten Zustand (siehe Methoden-Dokumentation).
                if (!target && found)
                {
                    return this;
                }
            }
            else
            {
                found = true;
                var checkbox = element.AsCheckBox();
                try
                {
                    lastIsChecked = checkbox.IsChecked;
                }
                catch (FlaUI.Core.Exceptions.FlaUIException)
                {
                    // Das Element kollabierte zwischen Fund und Zustandsabfrage - der
                    // nächste Schleifendurchlauf bewertet den Baum erneut (siehe oben).
                }
                catch (System.Runtime.InteropServices.COMException)
                {
                    // UIA-Provider des kollabierenden Elements transient nicht erreichbar.
                }

                if (lastIsChecked == target)
                {
                    return this;
                }

                // Erneuter Klick erst nach Abstand: UIA kann den Zustand kurz verzögert
                // melden; ein Sofort-Doppelklick würde den Zielzustand wieder zurückdrehen.
                if (DateTime.UtcNow >= nextClick)
                {
                    try
                    {
                        checkbox.Click();
                        nextClick = DateTime.UtcNow + TimeSpan.FromSeconds(1);
                    }
                    catch (FlaUI.Core.Exceptions.FlaUIException)
                    {
                        // Kollabierendes Element ohne klickbaren Punkt - der nächste
                        // Schleifendurchlauf bewertet den Baum erneut.
                    }
                    catch (System.Runtime.InteropServices.COMException)
                    {
                        // UIA-Provider transient nicht erreichbar - erneut versuchen.
                    }
                }
            }

            Thread.Sleep(200);
        }

        var diagnostics = found
            ? $" Zuletzt gesehen: IsChecked={lastIsChecked?.ToString() ?? "null"}, Ziel={target}."
            : string.Empty;
        throw new TimeoutException(errorText + diagnostics);
    }

    /// <summary>Wartet, bis der Anzeigetext eines Elements <paramref name="partText"/> enthält.</summary>
    /// <exception cref="TimeoutException">Der Text erschien nicht rechtzeitig.</exception>
    private string WaitOnElementText(string automationId, string partText, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        string? last = null;
        while (DateTime.UtcNow < deadline)
        {
            last = ReadElementText(automationId);
            if (last is not null && last.Contains(partText, StringComparison.Ordinal))
                return last;

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"{automationId} enthielt nicht innerhalb von {timeout.TotalSeconds}s '{partText}'. Zuletzt gesehen: '{last}'.");
    }

    /// <summary>Wartet, bis ein Element keinen sichtbaren Anzeigetext mehr liefert.</summary>
    /// <exception cref="TimeoutException">Der Text blieb sichtbar.</exception>
    private MenuView WaitOnElementDisappeared(string automationId, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (ReadElementText(automationId) is null)
                return this;

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"{automationId} blieb länger als {timeout.TotalSeconds}s sichtbar. Zuletzt gesehen: '{ReadElementText(automationId)}'.");
    }

    /// <summary>Wartet, bis ein Element nicht mehr vorhanden oder ausgeblendet ist.</summary>
    /// <exception cref="TimeoutException">Das Element blieb sichtbar.</exception>
    private MenuView WaitOnElementInvisible(string automationId, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!IsElementVisible(automationId))
                return this;

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"{automationId} blieb länger als {timeout.TotalSeconds}s sichtbar.");
    }
}
