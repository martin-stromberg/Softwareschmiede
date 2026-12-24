using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using System.Globalization;
using FlowDirection = System.Windows.FlowDirection;
using Softwareschmiede.Tests.E2E.Views.Dialogs;

namespace Softwareschmiede.Tests.E2E.Views;

/// <summary>View für die Aufgabendetail-Ansicht.</summary>
public sealed class TaskDetailView : BaseWindowView
{
    /// <param name="window">Das Hauptfenster der Anwendung.</param>
    public TaskDetailView(Window window) : base(window)
    {
    }

    /// <inheritdoc/>
    public override bool IsVisible
        => ElementExists(Window, cf => cf.ByName("EditTitle"))
           && (ElementExists(Window, cf => cf.ByName("Save")) || ElementExists(Window, cf => cf.ByName("Back")));

    /// <returns>Diese Instanz, wenn die Ansicht bereits sichtbar ist.</returns>
    /// <exception cref="InvalidOperationException">Wird geworfen, wenn die Ansicht noch nicht sichtbar ist.</exception>
    public override TaskDetailView ForceShow()
    {
        if (IsVisible)
            return this;

        throw new InvalidOperationException(
            "TaskDetailView.ForceShow() kann ohne bekannten Aufgabentitel keine Ansicht öffnen. " +
            "Nutze ProjectDetailView.CreateTask() oder eine Navigation über die Aufgabenliste.");
    }

    /// <inheritdoc/>
    public override TaskDetailView ForceClose(bool recurseToDashboard)
    {
        GoBack();

        if (recurseToDashboard)
            RecurseToDashboard();

        return this;
    }

    /// <returns>Der aktuelle Aufgabentitel. Bei neuen Aufgaben ist das Bearbeitungsfeld die
    /// maßgebliche Quelle; nach dem Start bleibt nur das Anzeigeelement sichtbar.</returns>
    public string GetTaskTitle()
    {
        var editTitle = Window.FindFirstDescendant(cf => cf.ByName("EditTitle"));
        if (editTitle is not null && !editTitle.IsOffscreen)
            return editTitle.AsTextBox().Text;

        return WaitForElement(Window, cf => cf.ByName("WorkItemTitle"), Short).Name;
    }

    /// <param name="title">Der neue Aufgabentitel.</param>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView SetTaskTitle(string title)
    {
        var box = WaitForElement(Window, cf => cf.ByName("EditTitle"), Short);
        ElementWaitHelper.ReplaceTextBoxText(box, title);

        return this;
    }

    /// <summary>Klickt den "Speichern"-Button.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView SaveTask()
    {
        WaitForElement(Window, cf => cf.ByName("Save"), Short).AsButton().ClickInForeground();
        return this;
    }

    /// <summary>
    /// Wartet, bis der "Starten"-Button sichtbar ist. Dient als Signal dafür, dass die Aufgabe
    /// persistiert wurde (der Button ist erst nach dem ersten Speichern verfügbar) - die TaskDetailView
    /// bleibt nach dem Speichern geöffnet, statt zur Projektdetailansicht zurückzufallen.
    /// </summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView WaitForPersisted()
    {
        WaitForElement(Window, cf => cf.ByName("Start"), Medium);
        return this;
    }

    /// <summary>Löscht die aktuelle Aufgabe über den "Löschen"-Button und bestätigt den nativen Löschdialog.</summary>
    /// <returns>Die Projektdetailansicht, die nach dem Löschen sichtbar wird.</returns>
    public ProjectDetailView DeleteTask()
    {
        WaitForElement(Window, cf => cf.ByName("Start"), Short);

        WaitForElement(Window, cf => cf.ByName("Delete"), Short).AsButton().ClickInForeground();
        new DeleteConfirmationDialogView(Window).Confirm();

        WaitUntilGone(Window, cf => cf.ByName("Start"), Short);

        return new ProjectDetailView(Window);
    }

    /// <summary>
    /// Klickt den "Zurück"-Button und wartet, bis die Aufgabendetailansicht verlassen wurde. Wartet
    /// bewusst nicht fest auf "ProjectName" (Projektdetailansicht): Wurde die Aufgabe zuvor über die
    /// Aufgabenliste in der Seitenleiste geöffnet (<see cref="MenuView.NavigateToTask"/>), führt "Zurück"
    /// stattdessen zum Dashboard (siehe MainWindowViewModel.NavigateZuAufgabe). Aufrufer ermitteln die
    /// tatsächliche Zielansicht danach selbst über <see cref="WindowExtensions.CurrentView"/>.
    /// </summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView GoBack()
    {
        WaitForElement(Window, cf => cf.ByName("Back"), Short).AsButton().ClickInForeground();

        var deadline = DateTime.UtcNow + Medium;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (Window.CurrentView() is not TaskDetailView)
                    return this;
            }
            catch (InvalidOperationException)
            {
                // Übergangszustand zwischen den Ansichten - weiter warten.
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"Nach Klick auf 'Zurück' wurde innerhalb von {Medium.TotalSeconds}s keine neue Ansicht sichtbar.");
    }

    /// <summary>
    /// Startet die Ausführung der Aufgabe über den "Starten"-Button und bedient den anschließend
    /// erscheinenden Plugin-Auswahl-Dialog (<see cref="PluginSelectionDialogView"/>): wählt das
    /// angegebene KI-Plugin aus, setzt optional "UseForProject" und bestätigt mit "OK". Wartet
    /// nicht auf das Ergebnis (Erfolg oder Fehlermeldung) - Aufrufer prüfen danach den erwarteten
    /// Zustand selbst, z. B. über <see cref="WaitForCliRunning"/> oder
    /// <c>Assert.IsType&lt;ErrorView&gt;(mainWindow.CurrentView())</c>.
    /// </summary>
    /// <param name="pluginName">Der Name des im Dialog auszuwählenden KI-Plugins.</param>
    /// <param name="forProjectUse">Wenn <c>true</c>, wird die "UseForProject"-Checkbox gesetzt, damit das gewählte Plugin als Projekt-Standard gespeichert wird.</param>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView Start(string pluginName, bool forProjectUse)
    {
        new PluginSelectionDialogView(Window)
            .ForceShow()
            .SelectPlugin(pluginName, forProjectUse)
            .Confirm();

        return this;
    }

    /// <summary>
    /// Klickt den "Starten"-Button, ohne einen Plugin-Auswahl-Dialog zu erwarten.
    /// Verwendbar, wenn das KI-Plugin bereits persistiert ist und der Start direkt beginnt.
    /// </summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView StartClick()
    {
        WaitForElement(Window, cf => cf.ByName("Start"), Short).AsButton().ClickInForeground();
        return this;
    }

    /// <summary>Wartet, bis die CLI gestartet ist (Stoppen-Button sichtbar und Status "Gestartet" angezeigt).</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView WaitForCliRunning()
    {
        WaitForElement(Window, cf => cf.ByName("StopCli"), Medium);
        WaitForElement(Window, cf => cf.ByName("Gestartet"), Short);

        return this;
    }

    /// <returns><c>true</c>, wenn der "CliStoppen"-Button aktuell sichtbar ist (CLI läuft).</returns>
    public bool IsCliRunning() => ElementExists(Window, cf => cf.ByName("StopCli"));

    /// <summary>Klickt den "CliStoppen"-Button, um die laufende CLI manuell zu beenden, und wartet, bis er verschwindet.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView StopCli()
    {
        WaitForElement(Window, cf => cf.ByName("StopCli"), Short).AsButton().ClickInForeground();
        WaitUntilGone(Window, cf => cf.ByName("StopCli"), Medium);

        return this;
    }

    /// <returns><c>true</c>, wenn das CLI-Panel ("CliViewButton") sichtbar ist.</returns>
    public bool HasCliPanel() => ElementExists(Window, cf => cf.ByName("CliViewButton"));

    /// <returns><c>true</c>, wenn die letzte CLI-Ausgabe ("TerminalConsole") sichtbar ist.</returns>
    public bool HasTerminalOutput() => ElementExists(Window, cf => cf.ByName("TerminalConsole"));

    /// <returns><c>true</c>, wenn der "CliNeustarten"-Button (manueller CLI-Neustart nach Beendigung) sichtbar ist.</returns>
    public bool CanRestartCli() => ElementExists(Window, cf => cf.ByName("RestartCli"));

    /// <returns><c>true</c>, wenn die Statusleiste den Aufgabenstatus "Gestartet" anzeigt.</returns>
    public bool IsTaskStarted() => ElementExists(Window, cf => cf.ByName("Gestartet"));

    /// <summary>Klickt den "Beenden"-Button.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView Finish()
    {
        WaitForElement(Window, cf => cf.ByName("Exit"), Short).AsButton().ClickInForeground();
        return this;
    }

    /// <summary>Wartet, bis die Statusleiste den Aufgabenstatus "Beendet" anzeigt.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView WaitForFinished()
    {
        WaitForElement(Window, cf => cf.ByName("Beendet"), Short);
        return this;
    }

    /// <summary>Klickt einen View-Umschalt-Button innerhalb der Aufgabendetailansicht (z. B. "InfoCliToggle", "CliViewButton").</summary>
    /// <param name="viewButtonName">Der Automation-Name des Umschalt-Buttons.</param>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView SwitchPanel(string viewButtonName)
    {
        WaitForElement(Window, cf => cf.ByName(viewButtonName), Short).AsButton().ClickInForeground();
        return this;
    }

    /// <summary>Wartet, bis ein Protokolleintrag des angegebenen Typs ("LogKind-{Typ}") sichtbar ist.</summary>
    /// <param name="type">Der Protokolltyp (z. B. "GitAktion").</param>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView WaitForLogEntry(string type)
    {
        WaitForElement(Window, cf => cf.ByName($"LogKind-{type}"), Long);
        return this;
    }

    /// <summary>Wartet, bis der "CliStoppen"-Button verschwunden ist (CLI nicht mehr aktiv).</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView WaitForCliStopped()
    {
        WaitUntilGone(Window, cf => cf.ByName("StopCli"), Short);
        return this;
    }

    /// <summary>Wartet, bis ein Element mit dem angegebenen Namen sichtbar ist (z. B. der Aufgabentitel im Info-Panel).</summary>
    /// <param name="text">Der erwartete Automation-Name.</param>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView WaitForText(string text)
    {
        WaitForElement(Window, cf => cf.ByName(text), Short);
        return this;
    }

    /// <summary>Wartet, bis der "Starten"-Button verfügbar ist.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView WaitForStartAvailable()
    {
        WaitForElement(Window, cf => cf.ByName("Start"), Short);
        return this;
    }

    /// <summary>
    /// Klickt den "Starten"-Button erneut, ohne den Plugin-Auswahl-Dialog zu bedienen - für den manuellen
    /// Neustart einer bereits zuvor mit einem Plugin gestarteten Aufgabe (der Dialog erscheint nur beim
    /// ersten Start, danach wird das zuletzt gewählte Plugin wiederverwendet).
    /// </summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView Restart()
    {
        WaitForElement(Window, cf => cf.ByName("Start"), Short).AsButton().ClickInForeground();
        return this;
    }

    /// <summary>Trägt Stunde und Minute für den zeitgesteuerten Prompt-Versand ein.</summary>
    /// <param name="hour">Die Zielstunde (0-23).</param>
    /// <param name="minute">Die Zielminute (0-59).</param>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView SetScheduledPromptTime(int hour, int minute)
    {
        var hourBox = WaitForElement(Window, cf => cf.ByName("ScheduledPromptHour"), Short);
        hourBox.ClickInForeground();
        Keyboard.Type(hour.ToString("00"));

        var minuteBox = WaitForElement(Window, cf => cf.ByName("ScheduledPromptMinute"), Short);
        minuteBox.ClickInForeground();
        Keyboard.Type(minute.ToString("00"));

        return this;
    }

    /// <summary>Wählt eine Promptvorlage in der "PromptTemplateSelection"-ComboBox aus.</summary>
    /// <param name="name">Der Name der Promptvorlage.</param>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView SelectPromptTemplate(string name)
    {
        var box = WaitForElement(Window, cf => cf.ByName("PromptTemplateSelection"), Short);
        SelectComboBoxItemByClick(box, name, Short);
        return this;
    }

    /// <summary>Klickt "Zeitgesteuert senden" und wartet auf die Statusanzeige "Prompt in Wartestellung".</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView SendScheduledPrompt()
    {
        WaitForElement(Window, cf => cf.ByName("ScheduledSend"), Short).AsButton().ClickInForeground();
        WaitForElement(Window, cf => cf.ByName("ScheduledPromptStatus"), Medium);
        return this;
    }

    /// <summary>Wartet, bis die Statusanzeige "Prompt in Wartestellung" sichtbar ist.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView WaitForScheduledPromptStatus()
    {
        WaitForElement(Window, cf => cf.ByName("ScheduledPromptStatus"), Medium);
        return this;
    }

    /// <summary>Klickt den "Wartestellung aufheben"-Button und wartet, bis die Statusanzeige verschwunden ist.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView CancelScheduledPrompt()
    {
        WaitForElement(Window, cf => cf.ByName("ReleaseWaiting"), Short).AsButton().ClickInForeground();
        WaitUntilGone(Window, cf => cf.ByName("ScheduledPromptStatus"), Medium);
        return this;
    }

    /// <summary>Klickt den Haupt-Button "IdeOeffnen" des IDE-Öffnen-Split-Buttons.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView OpenIde()
    {
        WaitForElement(Window, cf => cf.ByName("OpenIde"), Short).AsButton().ClickInForeground();
        return this;
    }

    /// <returns><c>true</c>, wenn der Dropdown-Button "OpenIdeDropdown" sichtbar ist (mindestens zwei Einstiegspunkte gefunden).</returns>
    public bool HasIdeDropdown() => ElementExists(Window, cf => cf.ByName("OpenIdeDropdown"));

    /// <returns><c>true</c>, wenn der Haupt-Button "IdeOeffnen" aktuell aktiviert ist.</returns>
    public bool IsIdeButtonEnabled() => WaitForElement(Window, cf => cf.ByName("OpenIde"), Short).Properties.IsEnabled.Value;

    /// <summary>Klickt den "ArbeitsverzeichnisOeffnen"-Button im Ribbon.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView OpenWorkingDirectory()
    {
        WaitForElement(Window, cf => cf.ByName("OpenWorkingDirectory"), Short).AsButton().ClickInForeground();
        return this;
    }

    /// <returns><c>true</c>, wenn der "SwitchPlugin"-Button (Plugin-Wechsel-Selector, nur bei mehreren aktiven KI-Plugins sichtbar) angezeigt wird.</returns>
    public bool HasPluginChangeButton() => ElementExists(Window, cf => cf.ByName("SwitchPlugin"));

    /// <summary>Wartet, bis der "SwitchPlugin"-Button (CLI-Ribbon-Gruppe) sichtbar ist.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView WaitForPluginChangeButton()
    {
        WaitForElement(Window, cf => cf.ByName("SwitchPlugin"), Short);
        return this;
    }

    /// <summary>Wartet auf die strukturierte ACP-Ansicht und damit indirekt auf den erfolgreichen ACP-Sitzungsstart.</summary>
    public TaskDetailView WaitForAcpSessionPanel()
    {
        WaitForElement(Window, cf => cf.ByName("AcpSessionPanel"), Medium);
        return this;
    }

    /// <summary>Geometrische Assertion: Verlaufsliste, Permission-Karte und Eingabezeile müssen
    /// vollständig innerhalb der Grenzen des ACP-Panels liegen (Layout-Überlauf CI-erzwungen). Für den Verlauf
    /// wird der clippende ScrollViewer geprüft, nicht die innere ItemsControl: Deren UIA-Bounds umfassen
    /// im gescrollten Zustand auch ausgeblendeten Inhalt außerhalb des sichtbaren Ausschnitts.</summary>
    public TaskDetailView AssertAcpElementsWithinPanelBounds()
    {
        var panel = WaitForElement(Window, cf => cf.ByName("AcpSessionPanel"), Short);
        var entriesViewport = WaitForElement(Window, cf => cf.ByName("AcpEntriesViewport"), Short);
        var promptInput = WaitForElement(Window, cf => cf.ByName("AcpPromptInput"), Short);
        var panelBounds = panel.BoundingRectangle;

        foreach (var (name, element) in new[] { ("AcpEntriesViewport", entriesViewport), ("AcpPromptInput", promptInput) })
        {
            var bounds = element.BoundingRectangle;
            Assert.True(
                bounds.Left >= panelBounds.Left - 1
                && bounds.Top >= panelBounds.Top - 1
                && bounds.Right <= panelBounds.Right + 1
                && bounds.Bottom <= panelBounds.Bottom + 1,
                $"{name} ({bounds}) muss vollständig innerhalb des ACP-Panels ({panelBounds}) liegen.");
        }

        var card = Window.FindFirstDescendant(cf => cf.ByName("AcpPendingInteractionCard"));
        if (card is not null)
        {
            var cardBounds = card.BoundingRectangle;
            Assert.True(
                cardBounds.Left >= panelBounds.Left - 1
                && cardBounds.Top >= panelBounds.Top - 1
                && cardBounds.Right <= panelBounds.Right + 1
                && cardBounds.Bottom <= panelBounds.Bottom + 1,
                $"Die Permission-Karte ({cardBounds}) muss vollständig innerhalb des ACP-Panels ({panelBounds}) liegen.");
        }

        return this;
    }

    /// <summary>Wartet auf einen Text innerhalb der strukturierten ACP-Verlaufsliste.</summary>
    public TaskDetailView WaitForAcpEntryText(string text)
    {
        WaitForElement(Window, cf => cf.ByName(text), Medium);
        return this;
    }

    /// <summary>Sendet einen Prompt über die ACP-Eingabezeile.</summary>
    public TaskDetailView SendAcpPrompt(string prompt)
    {
        var input = WaitForElement(Window, cf => cf.ByName("AcpPromptInput"), Short).AsTextBox();
        ElementWaitHelper.ReplaceTextBoxText(input, prompt);
        WaitForEnabledElement(Window, "AcpSendPromptButton", Short).AsButton().ClickInForeground();
        return this;
    }

    /// <summary>Sendet einen ACP-Prompt, wobei der Text direkt über die UIA-Value-Schnittstelle gesetzt
    /// wird — nötig für mehrzeilige Prompts, die sich nicht als Tastatureingabe simulieren lassen.</summary>
    public TaskDetailView SendAcpPromptDirect(string prompt)
    {
        var input = WaitForElement(Window, cf => cf.ByName("AcpPromptInput"), Short).AsTextBox();
        input.Text = prompt;
        WaitForEnabledElement(Window, "AcpSendPromptButton", Short).AsButton().ClickInForeground();
        return this;
    }

    /// <summary>Sendet einen Prompt über die ACP-Eingabezeile mit Strg+Enter statt über den Senden-Button.</summary>
    public TaskDetailView SendAcpPromptWithCtrlEnter(string prompt)
    {
        var input = WaitForElement(Window, cf => cf.ByName("AcpPromptInput"), Short).AsTextBox();
        ElementWaitHelper.ReplaceTextBoxText(input, prompt);
        input.ClickInForeground();
        input.Focus();
        Assert.True(input.Properties.HasKeyboardFocus.Value, "das ACP-Eingabefeld muss für Strg+Enter den Tastaturfokus besitzen");
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.RETURN);
        return this;
    }

    /// <summary>Wartet auf die sichtbare ACP-Arbeitsanzeige oberhalb der Eingabezeile.</summary>
    public TaskDetailView WaitForAcpWorkingIndicator()
    {
        WaitForElement(Window, cf => cf.ByName("AcpWorkingIndicator"), Medium);
        return this;
    }

    /// <summary>Weist nach, dass ein ACP-Verlaufstext als echtes Textsteuerelement ausgewählt
    /// und über Strg+C in die Zwischenablage kopiert werden kann.</summary>
    public TaskDetailView AssertAcpEntryTextSelectableAndCopyable(string text)
    {
        var element = WaitForElement(Window, cf => cf.ByName(text), Short);
        Assert.Equal(ControlType.Edit, element.ControlType);
        Assert.True(element.Patterns.Text.IsSupported, $"der ACP-Text '{text}' muss das UIA-TextPattern unterstützen");

        using (ClipboardTestLock.Halten())
        {
            RunOnSta(() =>
            {
                ClipboardTestHelper.SetTextWithRetry("E2E-ACP-Clipboard-vor-Kopie");
                return true;
            });
            element.ClickInForeground();
            element.Focus();
            Assert.True(element.Properties.HasKeyboardFocus.Value, $"der ACP-Text '{text}' muss für Strg+A/Strg+C den Tastaturfokus besitzen");
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
            Thread.Sleep(150);
            var selection = element.Patterns.Text.Pattern.GetSelection();
            Assert.True(selection.Length > 0 && selection.Any(range => range.GetText(-1).Contains(text, StringComparison.Ordinal)),
                $"Strg+A muss den ACP-Text '{text}' im Edit-Control tatsächlich selektieren");
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_C);
            var copied = string.Empty;
            var clipboardDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
            while (DateTime.UtcNow < clipboardDeadline)
            {
                copied = RunOnSta(() => ClipboardTestHelper.GetTextWithRetry());
                if (copied.Contains(text, StringComparison.Ordinal))
                    break;
                Thread.Sleep(100);
            }
            Assert.Contains(text, copied, StringComparison.Ordinal);
        }

        return this;
    }

    /// <summary>Wartet, bis die ACP-Berechtigungskarte sichtbar ist.</summary>
    public TaskDetailView WaitForAcpPermissionCard()
    {
        WaitForElement(Window, cf => cf.ByName("AcpPendingInteractionCard"), Medium);
        return this;
    }

    /// <summary>Beantwortet die sichtbare ACP-Berechtigungsanfrage über den benannten Optionsbutton.</summary>
    public TaskDetailView AnswerAcpPermission(string optionName)
    {
        WaitForElement(Window, cf => cf.ByName("AcpPendingInteractionCard"), Medium);
        WaitForElement(Window, cf => cf.ByName(optionName), Short).AsButton().ClickInForeground();
        WaitUntilGone(Window, cf => cf.ByName("AcpPendingInteractionCard"), Medium);
        return this;
    }

    /// <summary>Exportiert das ACP-Transkript über den nativen Save-Dialog.</summary>
    public TaskDetailView ExportAcpTranscript(string targetPath)
    {
        WaitForEnabledElement(Window, "AcpTranscriptExport", Medium).AsButton().ClickInForeground();
        return HandleSaveFileDialog(targetPath);
    }

    /// <summary>Prüft, ob ein Ribbon-Element aktuell sichtbar ist.</summary>
    public bool HasRibbonElement(string automationName) => ElementExists(Window, cf => cf.ByName(automationName));

    /// <summary>Klickt den CLI-Raw-Export-Button und bedient den nativen Save-Dialog.</summary>
    /// <param name="targetPath">Der Zielpfad der zu speichernden *.raw-Datei oder null/leer für Abbruch.</param>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView ExportCliRaw(string? targetPath)
    {
        WaitForEnabledElement(Window, "CliRawExport", Medium).AsButton().ClickInForeground();
        return HandleSaveFileDialog(targetPath);
    }

    /// <summary>Klickt den "Aufzeichnung exportieren"-Button (CLI-Replay) und bedient den nativen Save-Dialog.</summary>
    /// <param name="targetPath">Der Zielpfad der zu speichernden *.clireplay-Datei oder null/leer für Abbruch.</param>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView ExportCliReplay(string? targetPath)
    {
        WaitForEnabledElement(Window, "CliReplayExport", Medium).AsButton().ClickInForeground();
        return HandleSaveFileDialog(targetPath);
    }

    /// <summary>Bedient den nativen Save-Dialog: schreibt den Zielpfad und bestätigt, oder bricht per ESC ab.</summary>
    /// <param name="targetPath">Der Zielpfad oder null/leer zum Abbrechen.</param>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView HandleSaveFileDialog(string? targetPath)
    {
        var dialog = WaitForSaveDialog();
        dialog.Focus();

        if (string.IsNullOrWhiteSpace(targetPath))
        {
            Keyboard.Press(VirtualKeyShort.ESCAPE);
        }
        else
        {
            Keyboard.Type(targetPath);
            Keyboard.Press(VirtualKeyShort.RETURN);
        }

        ElementWaitHelper.WaitUntilProcessWindowGone(Window, SaveDialogCondition, Medium);
        return this;
    }

    /// <summary>Wartet, bis der "SwitchPlugin"-Button (CLI-Ribbon-Gruppe) verschwindet.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView WaitUntilPluginChangeButtonGone()
    {
        WaitUntilGone(Window, cf => cf.ByName("SwitchPlugin"), Short);
        return this;
    }

    /// <summary>
    /// Klickt den "SwitchPlugin"-Button, um bei laufender CLI ein anderes KI-Plugin zu wählen. Ruft
    /// bewusst nicht <see cref="Dialogs.PluginSelectionDialogView.ForceShow"/> auf, da dessen
    /// Navigationslogik über den "Starten"-Button ausgelöst wird, der hier (CLI läuft bereits) nicht
    /// sichtbar ist - die zurückgegebene Instanz wartet stattdessen passiv (wie
    /// <see cref="DialogView.ForceShow"/>), sobald eine ihrer Methoden aufgerufen wird.
    /// </summary>
    /// <returns>Der KI-Plugin-Auswahl-Dialog, mit dem aktuellen Plugin vorselektiert.</returns>
    public Dialogs.PluginSelectionDialogView OpenPluginChangeDialog()
    {
        WaitForElement(Window, cf => cf.ByName("SwitchPlugin"), Short).AsButton().ClickInForeground();
        return new Dialogs.PluginSelectionDialogView(Window);
    }

    /// <summary>Wartet, bis die letzte CLI-Ausgabe ("TerminalConsole") sichtbar ist.</summary>
    /// <returns>Diese Instanz.</returns>
    public TaskDetailView WaitForTerminalOutput()
    {
        WaitForElement(Window, cf => cf.ByName("TerminalConsole"), Short);
        return this;
    }

    /// <summary>Ermittelt die sichtbare Zellgeometrie des echten Live-Terminals aus dessen
    /// schreibgeschütztem UIA-ItemStatus. Anders als eine lokale Font-/DPI-Rechnung kann diese
    /// Information nicht vom Renderer, der Windows-Skalierung oder einer abweichenden
    /// ConPTY-Größe auseinanderlaufen.</summary>
    public LiveTerminalGeometry GetLiveTerminalGeometry()
    {
        var terminal = WaitForElement(Window, cf => cf.ByName("TerminalConsole"), Short);
        var deadline = DateTime.UtcNow + Short;
        while (DateTime.UtcNow < deadline)
        {
            var status = terminal.Properties.ItemStatus.ValueOrDefault;
            if (TryReadLiveTerminalGeometry(terminal, status, out var geometry))
                return geometry;

            Thread.Sleep(50);
        }

        throw new TimeoutException(
            "TerminalConsole veröffentlichte innerhalb des Zeitlimits keine gültige sichtbare "
            + $"Viewport-Geometrie über UIA ItemStatus (letzter Wert: '{terminal.Properties.ItemStatus.ValueOrDefault}').");
    }

    /// <summary>Markiert eine sichtbare Zeile des Live-Terminals mit einem echten Mausdrag.</summary>
    public void MarkLiveTerminalLine(LiveTerminalGeometry geometry, int viewportRow, int startCol, int endCol)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(viewportRow);
        ArgumentOutOfRangeException.ThrowIfNegative(startCol);
        if (viewportRow >= geometry.Rows || endCol < startCol || endCol >= geometry.Cols)
            throw new ArgumentOutOfRangeException(nameof(endCol));

        var start = geometry.CellCenter(viewportRow, startCol);
        var end = geometry.CellCenter(viewportRow, endCol);
        Mouse.MoveTo(start);
        Thread.Sleep(50);
        Mouse.Down(MouseButton.Left);
        Mouse.MoveTo(end);
        Thread.Sleep(50);
        Mouse.Up(MouseButton.Left);
        Thread.Sleep(100);
    }

    /// <summary>Erfasst ausschließlich die Pixel eines berechneten Zellrechtecks im Live-Terminal.</summary>
    public byte[] ErfasseLiveZellPixel(LiveTerminalGeometry geometry, int viewportRow, int startCol, int endCol)
    {
        using var screenshot = geometry.Terminal.Capture();
        var left = Math.Clamp((int)Math.Floor(startCol * geometry.CellWidth), 0, screenshot.Width - 1);
        var top = Math.Clamp((int)Math.Floor(viewportRow * geometry.CellHeight), 0, screenshot.Height - 1);
        var right = Math.Clamp((int)Math.Ceiling((endCol + 1) * geometry.CellWidth), left + 1, screenshot.Width);
        var bottom = Math.Clamp((int)Math.Ceiling((viewportRow + 1) * geometry.CellHeight), top + 1, screenshot.Height);
        var pixels = new byte[(right - left) * (bottom - top) * 3];
        var index = 0;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var color = screenshot.GetPixel(x, y);
                pixels[index++] = color.R;
                pixels[index++] = color.G;
                pixels[index++] = color.B;
            }
        }
        return pixels;
    }

    /// <summary>Fokussiert die Auswahl und löst den realen Strg+Umschalt+C-Kopierpfad aus.</summary>
    public void CopyLiveSelection()
    {
        var terminal = WaitForElement(Window, cf => cf.ByName("TerminalConsole"), Short);
        terminal.Focus();
        Thread.Sleep(100);
        Keyboard.Release(VirtualKeyShort.LCONTROL);
        Keyboard.Release(VirtualKeyShort.RCONTROL);
        Keyboard.Release(VirtualKeyShort.LSHIFT);
        Keyboard.Release(VirtualKeyShort.RSHIFT);
        Keyboard.TypeSimultaneously(VirtualKeyShort.LCONTROL, VirtualKeyShort.LSHIFT, VirtualKeyShort.KEY_C);
        Thread.Sleep(100);
    }

    /// <summary>Liefert den diagnosefähigen UIA-Status des Live-Terminals.</summary>
    public string GetLiveTerminalStatus()
        => WaitForElement(Window, cf => cf.ByName("TerminalConsole"), Short).ItemStatus;

    private static bool TryReadLiveTerminalGeometry(AutomationElement terminal, string? status, out LiveTerminalGeometry geometry)
    {
        geometry = default!;
        if (string.IsNullOrWhiteSpace(status) || !status.StartsWith("TerminalViewport;State=Ready;", StringComparison.Ordinal))
            return false;

        var values = status.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(part => part.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);

        if (!TryGetInt(values, "StartRow", out var startRow)
            || !TryGetInt(values, "Rows", out var rows)
            || !TryGetInt(values, "FirstColumn", out var firstColumn)
            || !TryGetInt(values, "Columns", out var columns)
            || !TryGetInt(values, "CursorRow", out var cursorRow)
            || !TryGetInt(values, "CursorColumn", out var cursorColumn)
            || !TryGetDouble(values, "CellWidth", out var cellWidth)
            || !TryGetDouble(values, "CellHeight", out var cellHeight)
            || rows < 1 || columns < 1 || cellWidth <= 0 || cellHeight <= 0)
            return false;

        geometry = new LiveTerminalGeometry(
            terminal,
            terminal.BoundingRectangle,
            startRow,
            firstColumn,
            cursorRow,
            cursorColumn,
            cellWidth,
            cellHeight,
            columns,
            rows);
        return true;
    }

    private static bool TryGetInt(IReadOnlyDictionary<string, string> values, string name, out int value)
    {
        value = default;
        return values.TryGetValue(name, out var text)
               && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryGetDouble(IReadOnlyDictionary<string, string> values, string name, out double value)
    {
        value = default;
        return values.TryGetValue(name, out var text)
               && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Wartet, bis das TerminalConsole-Element eine nicht-leere Aufgaben-ID (AutomationProperties.HelpText,
    /// siehe TaskDetailView.xaml.cs) anzeigt, und gibt diese zurück.
    /// </summary>
    /// <param name="timeout">Maximale Wartezeit.</param>
    /// <returns>Die als HelpText hinterlegte Aufgaben-ID der aktuell eingebetteten CLI-Sitzung.</returns>
    /// <exception cref="TimeoutException">Wird geworfen, wenn innerhalb des Timeouts keine Aufgaben-ID angezeigt wird.</exception>
    public string WaitForTerminalTaskId(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            // Beim Wechsel zwischen zwei fensterumfassenden Aufgabenansichten kann die zuvor
            // verwendete Ansicht noch verdeckt im UIA-Baum stehen. Die Aufgaben-ID muss vom
            // sichtbaren Terminal stammen, sonst würde der Test die Sitzung der alten Aufgabe
            // auswerten.
            var terminal = Window.FindAllDescendants(cf => cf.ByName("TerminalConsole"))
                .FirstOrDefault(element => !element.IsOffscreen);
            var taskId = terminal?.HelpText;
            if (!string.IsNullOrWhiteSpace(taskId))
                return taskId;

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            "TerminalConsole zeigte innerhalb des Timeouts keine Aufgaben-ID (HelpText) an. "
            + $"Vorhandene Descendants von Window: {DescribeDescendants(Window)}");
    }

    /// <returns>Der aktuell in der Fußzeile angezeigte CLI-Statustext. Das Element trägt die feste
    /// AutomationId "CliStatusText" — für einen TextBlock (ohne gesetztes AutomationProperties.Name)
    /// liefert die UIA-Name-Property den Textinhalt (wie bei "ActiveCliName").</returns>
    public string GetCliStatusText()
    {
        var element = WaitForElement(Window, cf => cf.ByAutomationId("CliStatusText"), Short);
        return element.Patterns.Text.IsSupported
            ? element.Patterns.Text.Pattern.DocumentRange.GetText(int.MaxValue)
            : element.Name;
    }

    /// <returns>Der in der Fußzeile angezeigte aktive CLI-Name (ohne das Präfix "CLI: ").</returns>
    public string GetActiveCliName()
    {
        var text = WaitForElement(Window, cf => cf.ByAutomationId("ActiveCliName"), Short).Name;
        return text.StartsWith("CLI: ", StringComparison.Ordinal)
            ? text.Substring(5)
            : text;
    }

    /// <summary>
    /// Listet zu Diagnosezwecken ControlType und Name aller Nachfahren eines Elements auf (z. B. für die
    /// Fehlermeldung einer TimeoutException, um zu sehen, welche Elemente statt des erwarteten tatsächlich
    /// im Automation-Baum vorhanden sind). Einzelne Elemente, deren Eigenschaften nicht mehr abrufbar sind
    /// (z. B. bereits entfernt), werden übersprungen statt die Diagnose selbst scheitern zu lassen.
    /// </summary>
    /// <param name="parent">Das Element, dessen Nachfahren aufgelistet werden.</param>
    /// <returns>Kommagetrennte Liste aus "ControlType:'Name'" je Nachfahre.</returns>
    private static string DescribeDescendants(AutomationElement parent)
    {
        try
        {
            var descendants = parent.FindAllDescendants();
            var description = new List<string>(descendants.Length);
            foreach (var element in descendants)
            {
                try
                {
                    description.Add($"{element.ControlType}:'{element.Name}'");
                }
                catch
                {
                    // Element nicht mehr abrufbar (z. B. bereits aus dem Baum entfernt) — überspringen.
                }
            }
            return description.Count == 0
                ? "(keine)"
                : $"[{description.Count}] {string.Join(", ", description)}";
        }
        catch (Exception ex)
        {
            return $"(Descendants-Abfrage fehlgeschlagen: {ex.Message})";
        }
    }

    private static T RunOnSta<T>(Func<T> action)
    {
        Exception? error = null;
        T? result = default;
        var thread = new Thread(() =>
        {
            try { result = action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
            throw error;
        return result!;
    }

    private AutomationElement WaitForSaveDialog()
    {
        var deadline = DateTime.UtcNow + Long;
        while (DateTime.UtcNow < deadline)
        {
            var dialog = ElementWaitHelper.FindInProcessWindows(Window, SaveDialogCondition);
            if (dialog is not null)
                return dialog;

            Thread.Sleep(200);
        }
        throw new TimeoutException("Der Speichern-Dialog wurde nicht innerhalb des Timeouts geöffnet.");
    }

    private static Func<FlaUI.Core.Conditions.ConditionFactory, FlaUI.Core.Conditions.ConditionBase> SaveDialogCondition
        => cf => cf.ByControlType(ControlType.Window)
            .And(cf.ByName("Speichern unter")
                .Or(cf.ByName("Save As"))
                .Or(cf.ByName("Save"))
                .Or(cf.ByName("CLI-Rohausgabe exportieren"))
                .Or(cf.ByName("CLI-Aufzeichnung exportieren"))
                .Or(cf.ByName("ACP-Transkript exportieren")));

    private static AutomationElement WaitForEnabledElement(AutomationElement parent, string automationName, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var element = parent.FindFirstDescendant(cf => cf.ByName(automationName));
            if (element is not null && element.IsEnabled)
                return element;

            Thread.Sleep(200);
        }

        throw new TimeoutException($"Element '{automationName}' wurde nicht innerhalb von {timeout.TotalSeconds}s aktiviert gefunden.");
    }

    /// <summary>Klickt den Dropdown-Button "OpenIdeDropdown" und öffnet den Solution-Auswahl-Dialog.</summary>
    /// <returns>Der geöffnete Solution-Auswahl-Dialog.</returns>
    public SolutionSelectionDialogView OpenIdeDropdown()
    {
        WaitForElement(Window, cf => cf.ByName("OpenIdeDropdown"), Short).AsButton().ClickInForeground();

        var dialog = new SolutionSelectionDialogView(Window);
        dialog.ForceShow();
        return dialog;
    }

    /// <summary>
    /// Verlässt die Aufgabendetailansicht und öffnet dieselbe (einzige) Aufgabe des Projekts erneut, um
    /// einen frischen ViewModel-Initialisierungsaufruf zu erzwingen, der extern (im Testprozess)
    /// vorgenommene Änderungen (z. B. neu angelegte Dateien im Arbeitsverzeichnis) erfasst.
    /// </summary>
    /// <returns>Die neu geöffnete Aufgabendetailansicht.</returns>
    public TaskDetailView Reload()
    {
        GoBack();
        var projectDetail = new ProjectDetailView(Window);
        return projectDetail.OpenFirstTask();
    }
}

/// <summary>Sichtbare, physische Zellgeometrie eines <c>TerminalControl</c> im E2E-Fenster.</summary>
public sealed record LiveTerminalGeometry(
    AutomationElement Terminal,
    System.Drawing.Rectangle Rect,
    int StartRow,
    int FirstColumn,
    int CursorRow,
    int CursorColumn,
    double CellWidth,
    double CellHeight,
    int Cols,
    int Rows)
{
    /// <summary>Gibt den Mittelpunkt einer sichtbaren Terminalzelle in Bildschirmkoordinaten zurück.</summary>
    public System.Drawing.Point CellCenter(int viewportRow, int col)
        => new(
            (int)Math.Round(Rect.Left + (col + 0.5) * CellWidth),
            (int)Math.Round(Rect.Top + (viewportRow + 0.5) * CellHeight));
}
