using FlaUI.Core.AutomationElements;
using FluentAssertions;
using Softwareschmiede.Infrastructure.Services;
using Softwareschmiede.Tests.E2E.Views;

namespace Softwareschmiede.Tests.E2E;

/// <summary>Konsolidierter FlaUI-E2E-Test des ACP-Session-Modus gegen den kontrollierten ACP-Testserver.</summary>
public partial class End2EndTest
{
    private string? _devinOriginalExecutablePath;
    private string? _devinOriginalSessionMode;
    private bool _devinOriginalExecutablePathExists;
    private bool _devinOriginalSessionModeExists;
    private bool _devinCredentialBackupTaken;

    /// <summary>Der Testserver wird als Devin-Executable registriert; eine Aufgabe startet im ACP-Modus,
    /// zeigt strukturierte Updates, beantwortet eine Permission, hydratisiert den Verlauf nach UI-Neuanbindung
    /// und exportiert das Protokolltranskript. Gleichzeitig sind die Konsolen-Exporte im ACP-Modus ausgeblendet.</summary>
    protected void AcpSessionMode_StructuredUiPermissionReattachAndTranscriptExport_E2E(Window mainWindow)
    {
        ConfirmLocalDirectoryGitInitInSourceDirectory();
        const string projectName = "AcpSessionMode-Projekt";
        var settings = new SettingsView(mainWindow).ForceShow();
        settings.SwitchTab("Plugins");
        settings.SelectPluginEntry("Softwareschmiede.Devin");
        settings.SetPluginEnumValue("SessionMode", "ACP");
        settings.GetPluginEnumValue("SessionMode").Should().Be("ACP");
        settings.SaveSettings();
        settings.Menu.NavigateToDashboard();
        SetupProjectWithNewWorkItem(mainWindow, "AcpSessionMode-Repo", projectName);
        var exportPath = Path.Combine(Path.GetTempPath(), $"acp-transcript-{Guid.NewGuid():N}.acptranscript");
        TaskDetailView? taskDetail = null;

        try
        {
            taskDetail = new TaskDetailView(mainWindow).Start("Softwareschmiede.Devin", forProjectUse: false);
            taskDetail.WaitForCliRunning();
            taskDetail.SwitchPanel("CliViewButton");
            taskDetail.WaitForAcpSessionPanel();

            taskDetail.HasRibbonElement("AcpTranscriptExport").Should().BeTrue();
            taskDetail.HasRibbonElement("CliRawExport").Should().BeFalse("im ACP-Modus gibt es keine Rohbyte-Ausgabe");
            taskDetail.HasRibbonElement("CliReplayExport").Should().BeFalse("im ACP-Modus gibt es keine Terminalaufzeichnung");

            const string prompt = "ACP_E2E_PROMPT";
            taskDetail.SendAcpPrompt(prompt);
            taskDetail.HasTerminalOutput().Should().BeFalse("im ACP-Modus muss die klassische TerminalConsole verborgen sein");
            taskDetail.WaitForAcpEntryText("ACP_TEST_THOUGHT");
            taskDetail.WaitForAcpEntryText("1. ACP_TEST_PLAN_STEP");
            taskDetail.WaitForAcpEntryText("ACP_TEST_TOOL");
            // Geometrische Assertion, solange die Permission-Karte sichtbar ist: Karte, Verlaufsliste
            // und Eingabezeile müssen innerhalb der Panel-Grenzen bleiben (kein Layout-Überlauf).
            taskDetail.WaitForAcpPermissionCard();
            taskDetail.AssertAcpElementsWithinPanelBounds();

            // Mehrzeilige Prompt-Eingabe: Die Höhenbegrenzung muss verhindern, dass ein langer
            // eingefügter Prompt Verlauf und Berechtigungskarte aus der Ansicht verdrängt.
            var promptInputBox = WaitForElement(mainWindow, cf => cf.ByName("AcpPromptInput"), Medium).AsTextBox();
            promptInputBox.Text = string.Join(Environment.NewLine, Enumerable.Range(1, 30).Select(line => $"Zeile {line} eines sehr langen mehrzeiligen Prompts"));
            var heightDeadline = DateTime.UtcNow + Medium;
            while (promptInputBox.BoundingRectangle.Height <= 32 && DateTime.UtcNow < heightDeadline)
                Thread.Sleep(100);
            promptInputBox.BoundingRectangle.Height.Should().BeGreaterThan(32,
                "der mehrzeilige Text muss die Eingabezeile tatsächlich wachsen lassen (Prüfbedingung)");
            promptInputBox.BoundingRectangle.Height.Should().BeLessThan(140,
                "die mehrzeilige Eingabe muss höhenbegrenzt sein und scrollen, statt die Ansicht zu verdrängen");
            // Die Berechtigungskarte muss trotz maximal gewachsener Eingabezeile vollständig im Panel
            // sichtbar bleiben. (Die Verlaufsliste selbst ist von dieser Prüfung ausgenommen: Ihr
            // UIA-Bounds-Rechteck umfasst im gescrollten Zustand auch ausgeblendeten Inhalt oberhalb
            // des sichtbaren Ausschnitts und ist damit keine verlässliche Panel-Grenzen-Größe.)
            var panelBounds = WaitForElement(mainWindow, cf => cf.ByName("AcpSessionPanel"), Medium).BoundingRectangle;
            var cardBounds = WaitForElement(mainWindow, cf => cf.ByName("AcpPendingInteractionCard"), Medium).BoundingRectangle;
            (cardBounds.Bottom <= panelBounds.Bottom + 1).Should().BeTrue(
                $"die Berechtigungskarte ({cardBounds}) darf von der gewachsenen Eingabezeile nicht aus dem Panel ({panelBounds}) verdrängt werden");
            promptInputBox.Text = string.Empty;

            taskDetail.AnswerAcpPermission("Einmal erlauben");
            var firstDoneText = $"ACP_TEST_DONE: {prompt}";
            taskDetail.WaitForAcpEntryText(firstDoneText);
            taskDetail.WaitForAcpEntryText("Status: abgeschlossen");
            taskDetail.AssertAcpEntryTextSelectableAndCopyable(firstDoneText);

            // Zeitmarken: Bereits der erste Verlauf beginnt mit einer eigenen dezenten Marke.
            // Ihr Automation-Name ist barrierefrei und UI-automatisiert als "Ausgaben um HH:mm"
            // erkennbar; die Uhrzeit selbst ist bewusst lauffähig und wird nicht hart codiert.
            var firstTimeMarker = WaitForElement(mainWindow, cf => cf.ByAutomationId("AcpTimeMarker"), Medium);
            firstTimeMarker.Name.Should().StartWith("Ausgaben um ",
                "die Zeitmarke muss den verbindlichen barrierefreien Automation-Namen tragen");
            CaptureEvidence(
                WaitForElement(mainWindow, cf => cf.ByName("AcpEntriesViewport"), Medium),
                "21-acp-zeitmarken-dark.png");

            // Ein langer mehrzeiliger Prompt erscheint als lokales Echo im Verlauf und startet
            // zugeklappt: erst die einzeilige Vorschau, nach dem Aufklappen der vollständige Text.
            var longPrompt = string.Join(Environment.NewLine, Enumerable.Range(1, 4).Select(line => $"ACP_TEST_LONGPROMPT_ZEILE{line}"));
            taskDetail.SendAcpPromptDirect(longPrompt);
            taskDetail.WaitForAcpEntryText("ACP_TEST_LONGPROMPT_ZEILE1 \u2026");
            mainWindow.FindFirstDescendant(cf => cf.ByName(longPrompt)).Should().BeNull(
                "der vollständige lange Prompttext darf im zugeklappten Zustand nicht sichtbar sein");
            WaitForElement(mainWindow, cf => cf.ByName("Prompt ein-/ausklappen"), Short).ClickInForeground();
            taskDetail.WaitForAcpEntryText(longPrompt);
            taskDetail.WaitForAcpPermissionCard();
            taskDetail.AnswerAcpPermission("Einmal erlauben");
            taskDetail.WaitForAcpEntryText($"ACP_TEST_DONE: {longPrompt}");

            // Strg+Enter muss denselben Sendepfad auslösen wie der Button. Das kontrollierte
            // BUSY-Präfix hält den Server-Turn kurz offen, damit die Arbeitsanzeige nicht nur
            // implementiert, sondern im echten UI-Zustand sichtbar nachgewiesen wird.
            const string ctrlEnterPrompt = "ACP_TEST_BUSY: StrgEnter";
            taskDetail.SendAcpPromptWithCtrlEnter(ctrlEnterPrompt);
            taskDetail.WaitForAcpWorkingIndicator();

            // Sofortige Leerung bei bestätigter Übergabe: Das Eingabefeld muss bereits leer sein,
            // während der Busy-Turn noch läuft (der Server hält ihn ~2,5s plus Permission offen) —
            // nicht erst am Turn-Ende.
            var promptInputDuringBusy = WaitForElement(mainWindow, cf => cf.ByName("AcpPromptInput"), Medium).AsTextBox();
            var emptyDeadline = DateTime.UtcNow + Short;
            while (promptInputDuringBusy.Text.Length != 0 && DateTime.UtcNow < emptyDeadline)
                Thread.Sleep(30);
            promptInputDuringBusy.Text.Should().BeEmpty(
                "das Eingabefeld muss mit der bestätigten Übergabe geleert werden — während der Antwortschritt noch läuft, nicht erst an seinem Ende");
            mainWindow.FindFirstDescendant(cf => cf.ByName($"ACP_TEST_DONE: {ctrlEnterPrompt}")).Should().BeNull(
                "die Leerungsprüfung muss vor dem Turn-Ende stattfinden, sonst ist sie keine wirksame Prüfbedingung");
            CaptureEvidence(
                WaitForElement(mainWindow, cf => cf.ByName("AcpSessionPanel"), Medium),
                "19-acp-prompt-leerung-sofort-leer.png");

            // Sobald die Berechtigungskarte steht, ist der Turn garantiert noch in-flight (er endet
            // erst nach der Beantwortung) — ohne Zeitdruck prüfbar: Ein Folgeprompt ist während des
            // laufenden Turns formulierbar; ein Sendeversuch wird mit verständlicher Rückmeldung
            // verhindert und der formulierte Text bleibt vollständig erhalten.
            taskDetail.WaitForAcpPermissionCard();
            const string followUpDraft = "Folgeprompt-Entwurf während Busy";
            promptInputDuringBusy.Text = followUpDraft;
            promptInputDuringBusy.Text.Should().Be(followUpDraft,
                "das geleerte Feld muss während des laufenden Turns bereits wieder beschreibbar sein");
            WaitForElement(mainWindow, cf => cf.ByName("AcpSendPromptButton"), Short).AsButton().ClickInForeground();
            var busyFeedback = WaitForElement(mainWindow, cf => cf.ByName("AcpErrorMessage"), Medium).AsTextBox();
            busyFeedback.Text.Should().Contain("verarbeitet noch den vorherigen Prompt",
                "der Sendeversuch während des in-flight Turns muss eine frühe verständliche Rückmeldung zeigen");
            promptInputDuringBusy.Text.Should().Be(followUpDraft,
                "der formulierte Folgeprompt darf durch die Busy-Verhinderung nicht verloren gehen");
            CaptureEvidence(
                WaitForElement(mainWindow, cf => cf.ByName("AcpSessionPanel"), Medium),
                "20-acp-prompt-leerung-waehrend-busy.png");
            promptInputDuringBusy.Text = string.Empty;

            taskDetail.AnswerAcpPermission("Einmal erlauben");
            taskDetail.WaitForAcpEntryText($"ACP_TEST_DONE: {ctrlEnterPrompt}");

            // Fehlgeschlagener Tool-Ausgang: Der Testserver schließt den Tool-Call bei
            // ACP_TEST_FAILTOOL-Prompts mit Status "failed" ab. Zusammen mit den zuvor
            // abgeschlossenen Tool-Aufrufen liegen damit beide semantischen Statusfarben
            // (✓ SuccessBrush / ✗ ErrorBrush) als Verlaufszeilen im selben Verlauf vor.
            const string failToolPrompt = "ACP_TEST_FAILTOOL: Nachweis";
            taskDetail.SendAcpPrompt(failToolPrompt);
            taskDetail.WaitForAcpPermissionCard();
            taskDetail.AnswerAcpPermission("Einmal erlauben");
            taskDetail.WaitForAcpEntryText($"ACP_TEST_DONE: {failToolPrompt}");
            taskDetail.WaitForAcpEntryText("Status: fehlgeschlagen");
            taskDetail.WaitForAcpEntryText("Status: abgeschlossen");

            // Screenshot-Nachweise im dunklen Theme (Ausgangstheme der Test-App), getrennt für
            // (a) die Eintragsart-Symbole der linken Symbolspalte und (b) die semantischen
            // Tool-Statusfarben — die sichtbare Verlaufssicht enthält alle vier Eintragsarten
            // sowie Verlaufszeilen mit erfolgreichem (✓) und fehlgeschlagenem (✗) Tool-Ausgang.
            // (a) Eintragsart-Symbole: die Verlaufsliste selbst mit allen vier Eintragsarten.
            // Das UIA-Rechteck der ItemsControl umfasst auch ausgeblendeten Scroll-Inhalt und
            // wuerde fremde Fenster ins Bild holen — der ScrollViewer clippt auf den sichtbaren Ausschnitt.
            var acpEntriesDark = WaitForElement(mainWindow, cf => cf.ByName("AcpEntriesViewport"), Medium);
            CaptureEvidence(acpEntriesDark, "10-acp-eintragssymbole-dark.png");
            // (b) Tool-Statusfarben: das Gesamtpanel mit den Verlaufszeilen erfolgreicher (✓)
            // und fehlgeschlagener (✗) Tool-Ausgänge.
            var acpPanelDark = WaitForElement(mainWindow, cf => cf.ByName("AcpSessionPanel"), Medium);
            CaptureEvidence(acpPanelDark, "11-acp-toolstatusfarben-dark.png");

            // Chronologieprobe für den Reattach-Nachweis: Die Folge enthält ausschließlich stabile
            // Verlaufsausgaben und alle Zeitmarken in ihrer UIA-Reihenfolge. Sie vermeidet bewusst den
            // zuvor manuell aufgeklappten Langprompt, dessen Aufklappzustand reine Ansichtssache und
            // nach einer Neuanbindung erwartungsgemäß wieder eingeklappt ist.
            var liveTimeMarkers = GetAcpTimeMarkerNames(mainWindow);
            liveTimeMarkers.Should().NotBeEmpty("der Live-Verlauf muss sichtbare Zeitmarken enthalten");
            liveTimeMarkers.Should().OnlyContain(name => name.StartsWith("Ausgaben um ", StringComparison.Ordinal));
            var liveChronology = GetAcpHistoryChronologyProbe(mainWindow);

            // UI-Neuanbindung: Das neue AcpSessionViewModel muss den vollständigen Verlauf aus dem
            // geordneten Session-Eventlog hydratisieren, auch wenn die Live-Events längst gelaufen sind.
            taskDetail.GoBack();
            var projectDetail = Assert.IsType<ProjectDetailView>(mainWindow.CurrentView());
            taskDetail = projectDetail.OpenFirstTask();
            taskDetail.SwitchPanel("CliViewButton");
            taskDetail.WaitForAcpSessionPanel();
            taskDetail.WaitForAcpEntryText("ACP_TEST_THOUGHT");
            taskDetail.WaitForAcpEntryText($"ACP_TEST_DONE: {prompt}");
            taskDetail.WaitForAcpEntryText($"ACP_TEST_DONE: {failToolPrompt}");
            GetAcpTimeMarkerNames(mainWindow).Should().Equal(liveTimeMarkers,
                "die Reattach-Hydratisierung muss dieselben Zeitmarken erzeugen");
            GetAcpHistoryChronologyProbe(mainWindow).Should().Equal(liveChronology,
                "Zeitmarken, Ausgaben und verschobene Tool-Karten müssen nach Reattach positionsidentisch sein");

            taskDetail.ExportAcpTranscript(exportPath);
            var deadline = DateTime.UtcNow + Medium;
            while (DateTime.UtcNow < deadline && !File.Exists(exportPath))
                Thread.Sleep(150);
            File.Exists(exportPath).Should().BeTrue("der ACP-Export muss eine ACP-Transkriptdatei erzeugen");
            var jsonl = File.ReadAllText(exportPath);
            jsonl.Should().Contain("session/prompt");
            jsonl.Should().Contain("session/update");

            // Screenshot-Nachweise im hellen Theme: Umschaltung über die echte Einstellungs-UI,
            // erneutes Öffnen derselben Aufgabe (Verlauf wird aus dem Session-Eventlog
            // hydratisiert) und CaptureEvidence desselben Verlaufs — wieder getrennt für
            // (a) Eintragsart-Symbole und (b) Tool-Statusfarben (✓/✗ in hellen Farben).
            var themeSettings = new SettingsView(mainWindow).ForceShow();
            themeSettings.SetDesignMode("Light");
            themeSettings.SaveSettings();
            var projectListLight = themeSettings.Menu.NavigateToDashboard().Menu.NavigateToProjects();
            taskDetail = projectListLight.OpenProject(projectName).OpenFirstTask();
            taskDetail.SwitchPanel("CliViewButton");
            taskDetail.WaitForAcpSessionPanel();
            taskDetail.WaitForAcpEntryText("ACP_TEST_THOUGHT");
            taskDetail.WaitForAcpEntryText("Status: fehlgeschlagen");
            taskDetail.WaitForAcpEntryText("Status: abgeschlossen");
            var acpEntriesLight = WaitForElement(mainWindow, cf => cf.ByName("AcpEntriesViewport"), Medium);
            CaptureEvidence(acpEntriesLight, "12-acp-eintragssymbole-light.png");
            var acpPanelLight = WaitForElement(mainWindow, cf => cf.ByName("AcpSessionPanel"), Medium);
            CaptureEvidence(acpPanelLight, "13-acp-toolstatusfarben-light.png");

            // Zeitmarken-Nachweis auch im hellen Theme: Für diesen zweiten, separaten Screenshot
            // wird bewusst an den Verlaufsanfang gescrollt, damit die erste (datumsführende) Marke
            // nachweisbar sichtbar ist und die Lesbarkeit der dezenten Trenner geprüft werden kann.
            acpEntriesLight.Patterns.Scroll.Pattern.SetScrollPercent(FlaUI.Core.Patterns.ScrollPatternConstants.NoScroll, 0);
            Thread.Sleep(300);
            CaptureEvidence(acpEntriesLight, "22-acp-zeitmarken-light.png");

            // Rückwechsel ins dunkle Theme, damit das zweite Szenario desselben App-Lifecycle
            // unveränderte Ausgangsbedingungen vorfindet.
            var themeSettingsBack = new SettingsView(mainWindow).ForceShow();
            themeSettingsBack.SetDesignMode("Dark");
            themeSettingsBack.SaveSettings();
            themeSettingsBack.Menu.NavigateToDashboard();

            new ErrorView(mainWindow).IsVisible.Should().BeFalse();
        }
        finally
        {
            if (File.Exists(exportPath)) File.Delete(exportPath);
            try { taskDetail?.ForceClose(recurseToDashboard: false); } catch { }
            using var db = OpenTestDbContext();
            var project = db.Projects.SingleOrDefault(p => p.Name == projectName);
            if (project is not null)
            {
                db.Projects.Remove(project);
                db.SaveChanges();
            }
        }
    }

    /// <summary>ACP-Startfehler sind eindeutig sichtbar, die Aufgabe läuft nicht, und der
    /// Konsolen-Modus bleibt als Fallback startbar (Handshake-Fehler-Szenario des Testservers).</summary>
    protected void AcpSessionMode_StartErrorVisibleAndConsoleFallbackUsable_E2E(Window mainWindow)
    {
        ConfirmLocalDirectoryGitInitInSourceDirectory();
        const string projectName = "AcpStartError-Projekt";
        SetupProjectWithNewWorkItem(mainWindow, "AcpStartError-Repo", projectName);
        var credentials = new WindowsCredentialStore();
        var originalParameters = credentials.GetCredential("Softwareschmiede.Devin.CommandLineParameters");
        var originalMode = credentials.GetCredential("Softwareschmiede.Devin.SessionMode");
        TaskDetailView? taskDetail = null;

        // Der Testserver wählt sein Szenario im E2E-Pfad über die Szenario-Datei: Die
        // Plugin-Parameterfilterung im ACP-Modus reicht Positionsargumente und unbekannte
        // Optionen seit der ACP-Härtung nicht mehr an den Agenten durch (reales Verhalten
        // der Devin CLI) — die Datei steuert das Szenario am Produktivverhalten vorbei.
        var scenarioFile = Path.Combine(Path.GetTempPath(), "acp-testserver-scenario.txt");
        try
        {
            File.WriteAllText(scenarioFile, "handshake-error");
            taskDetail = new TaskDetailView(mainWindow).Start("Softwareschmiede.Devin", forProjectUse: false);

            var errorElement = WaitForElement(mainWindow, cf => cf.ByName("ErrorMessage"), Medium);
            var errorText = errorElement.Properties.HelpText.ValueOrDefault ?? string.Empty;
            errorText.Should().Contain("Devin konnte im ACP-Modus nicht gestartet werden",
                "der ACP-Startfehler muss laienverständlich in der Aufgabenansicht sichtbar sein");
            errorText.Should().Contain("Session-Modus");
            errorText.Should().Contain("Konsole");
            errorText.Should().NotContain("[Acp-Diagnose]", "technische Protokolldiagnose gehört ins Log, nicht in die primäre Anwenderfehlermeldung");
            taskDetail.IsCliRunning().Should().BeFalse("ein gescheiterter ACP-Start darf die Aufgabe nicht als laufend markieren");

            // Layout-Nachweis der Startfehler-Ansicht (Sichtprüfung Issue 525): Ohne je gestartete
            // ACP-Session darf kein ACP-Panel-Artefakt (leere Fehlerfläche, leere Berechtigungskarte,
            // Eingabezeile) über der Info-Ansicht überlappen, und das Fehlerbanner muss vollständig
            // innerhalb der Fenstergrenzen umbrechen statt am rechten Rand abgeschnitten zu werden.
            taskDetail.HasRibbonElement("AcpSessionPanel").Should().BeFalse(
                "ohne erfolgreich gestartete ACP-Session muss das ACP-Panel in der Info-Ansicht vollständig verborgen sein");
            taskDetail.HasRibbonElement("AcpPromptInput").Should().BeFalse(
                "die ACP-Eingabezeile darf nicht über der Info-Ansicht überlappen");
            taskDetail.HasRibbonElement("AcpPendingInteractionCard").Should().BeFalse(
                "eine nie gestartete Session darf keine Berechtigungskarte anzeigen");
            var windowBounds = mainWindow.BoundingRectangle;
            var errorBounds = errorElement.BoundingRectangle;
            (errorBounds.Right <= windowBounds.Right + 1).Should().BeTrue(
                $"das Fehlerbanner ({errorBounds}) darf nicht über den rechten Fensterrand ({windowBounds}) hinaus abgeschnitten werden");
            CaptureEvidence(mainWindow, "07c-acp-startfehler-behoben.png");

            // Konsole-Fallback: Modus und harmlose Startparameter — der Start bleibt möglich.
            // Nachweis über eine zweite, frische Aufgabe desselben Projekts (der Wiederstart
            // derselben Aufgabe ist modusunabhängig durch den bereits angelegten Aufgabenbranch
            // begrenzt und nicht Gegenstand dieses Tests).
            credentials.SetCredential("Softwareschmiede.Devin.SessionMode", "Konsole");
            credentials.SetCredential("Softwareschmiede.Devin.CommandLineParameters", "permission");
            // Das handshake-error-Szenario würde den Konsolen-Testserver sofort wieder beenden;
            // ohne Szenario-Datei läuft er im Standardszenario und der Prozess bleibt bestehen.
            if (File.Exists(scenarioFile)) File.Delete(scenarioFile);
            taskDetail.GoBack();
            var projectDetail = Assert.IsType<ProjectDetailView>(mainWindow.CurrentView());
            taskDetail = projectDetail.CreateTask();
            taskDetail.Start("Softwareschmiede.Devin", forProjectUse: false);
            taskDetail.WaitForCliRunning();
        }
        finally
        {
            if (File.Exists(scenarioFile)) File.Delete(scenarioFile);
            if (originalParameters is null) credentials.DeleteCredential("Softwareschmiede.Devin.CommandLineParameters");
            else credentials.SetCredential("Softwareschmiede.Devin.CommandLineParameters", originalParameters);
            if (originalMode is null) credentials.DeleteCredential("Softwareschmiede.Devin.SessionMode");
            else credentials.SetCredential("Softwareschmiede.Devin.SessionMode", originalMode);
            try { taskDetail?.ForceClose(recurseToDashboard: false); } catch { }
            using var db = OpenTestDbContext();
            var project = db.Projects.SingleOrDefault(p => p.Name == projectName);
            if (project is not null)
            {
                db.Projects.Remove(project);
                db.SaveChanges();
            }
        }
    }

    /// <summary>Liest alle Zeitmarken der ACP-Verlaufsliste in ihrer sichtbaren UIA-Reihenfolge.</summary>
    private static string[] GetAcpTimeMarkerNames(Window mainWindow)
    {
        var entriesList = WaitForElement(mainWindow, cf => cf.ByName("AcpEntriesList"), Medium);
        return entriesList.FindAllDescendants(cf => cf.ByAutomationId("AcpTimeMarker"))
            .Select(element => element.Name)
            .ToArray();
    }

    /// <summary>Erzeugt eine reduzierte, aber positionsgetreue Chronologie der stabilen Testserver-Ausgaben
    /// und Zeitmarken. Der Filter lässt ein-/ausklappbare Promptdarstellungen bewusst außen vor, weil ihr
    /// manuell veränderter Aufklappzustand keine Verlaufs-Chronologie ist.</summary>
    private static string[] GetAcpHistoryChronologyProbe(Window mainWindow)
    {
        var entriesList = WaitForElement(mainWindow, cf => cf.ByName("AcpEntriesList"), Medium);
        return entriesList.FindAllDescendants()
            .Select(element => element.Name)
            .Where(IsAcpChronologyProbeName)
            .ToArray();
    }

    private static bool IsAcpChronologyProbeName(string? name)
        => !string.IsNullOrEmpty(name)
           && (name.StartsWith("Ausgaben um ", StringComparison.Ordinal)
               || name.StartsWith("ACP_TEST_DONE:", StringComparison.Ordinal)
               || name.StartsWith("Status: ", StringComparison.Ordinal)
               || name is "ACP_TEST_THOUGHT" or "1. ACP_TEST_PLAN_STEP" or "ACP_TEST_TOOL");

    /// <summary>Registriert den kontrollierten ACP-Testserver als Devin-Executable und wählt den ACP-Modus.
    /// Muss vor dem App-Start geschehen, damit Plugin-Aktivierung und Healthcheck dieselbe Konfiguration sehen.</summary>
    protected void ConfigureDevinAcpTestServer()
    {
        // Verwaiste Szenario-Dateien abgebrochener Testläufe dürfen nicht in spätere
        // Testserver-Starts hineinwirken.
        var scenarioFile = Path.Combine(Path.GetTempPath(), "acp-testserver-scenario.txt");
        if (File.Exists(scenarioFile)) File.Delete(scenarioFile);
        var serverPath = Path.Combine(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.exe");
        File.Exists(serverPath).Should().BeTrue($"ACP-Testserver fehlt im Testausgabeverzeichnis: {serverPath}");
        var credentials = new WindowsCredentialStore();
        BackupDevinCredentials(credentials);
        credentials.SetCredential("Softwareschmiede.Devin.ExecutablePath", serverPath);
    }

    private void BackupDevinCredentials(WindowsCredentialStore credentials)
    {
        if (_devinCredentialBackupTaken)
            return;

        _devinOriginalExecutablePath = credentials.GetCredential("Softwareschmiede.Devin.ExecutablePath");
        _devinOriginalSessionMode = credentials.GetCredential("Softwareschmiede.Devin.SessionMode");
        _devinOriginalExecutablePathExists = _devinOriginalExecutablePath is not null;
        _devinOriginalSessionModeExists = _devinOriginalSessionMode is not null;
        _devinCredentialBackupTaken = true;
    }

    /// <summary>Stellt die für den ACP-E2E überschriebenen Devin-Credentials nach dem App-Lebenszyklus wieder her.</summary>
    protected void RestoreDevinAcpTestServerConfiguration()
    {
        if (!_devinCredentialBackupTaken)
            return;

        var credentials = new WindowsCredentialStore();
        if (_devinOriginalExecutablePathExists) credentials.SetCredential("Softwareschmiede.Devin.ExecutablePath", _devinOriginalExecutablePath!);
        else credentials.DeleteCredential("Softwareschmiede.Devin.ExecutablePath");
        if (_devinOriginalSessionModeExists) credentials.SetCredential("Softwareschmiede.Devin.SessionMode", _devinOriginalSessionMode!);
        else credentials.DeleteCredential("Softwareschmiede.Devin.SessionMode");
    }
}
