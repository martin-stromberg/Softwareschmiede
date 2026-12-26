using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Tests.E2E.Views;

namespace Softwareschmiede.Tests.E2E;

/// <summary>Konsolidierte FlaUI-Abnahme des projektbezogenen Orchestrierungsbereichs:
/// modusabhängige Sichtbarkeit, Session-Verlauf und Status, asynchroner Zwischenprompt,
/// projektbezogener Prompt mit 64-KiB-Ablehnung und Reset, manuelle Pause mit Bündelung sowie
/// dialogbezogene filterbare Audit-Einsicht. Alle Szenarien nutzen denselben App-Lebenszyklus, damit die
/// Laufzeit der echten Fensterautomatisierung minimal bleibt.</summary>
public partial class End2EndTest
{
    /// <summary>Abnahme aller vier Schritt-8-UI-Blöcke in einer einzigen realen App-Instanz
    /// mit kontrolliertem Neustart derselben Testdatenbank und sichtgeprüften Screenshots.</summary>
    [Fact]
    public async Task ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E()
    {
        var recordingPath = TestDbPath + ".orchestration.log";
        var environment = new Dictionary<string, string?>
        {
            ["SOFTWARESCHMIEDE_TEST_ORCHESTRATION_LOG"] = recordingPath,
        };
        var app = LaunchApp(true, environment);
        try
        {
            var mainWindow = WaitOnRealMainwindow(app);
            var projectName = "Orchestrierung E2E " + Guid.NewGuid().ToString("N")[..8];
            NavigateToProjects(mainWindow);
            CreateAndOpenProject(mainWindow, projectName);

            // Klassischer Modus: Der Bereich ist vollständig verborgen, nicht nur deaktiviert.
            Assert.Null(mainWindow.FindFirstDescendant(cf => cf.ByName("OrchestrationSection")));
            CaptureEvidence(mainWindow, "orch-01-hidden-classic.png");

            // Sicherer Default: Ein neu angelegtes Projekt startet mit deaktiviertem Schalter
            // der smarten Orchestrierung — die Aktivierung ist bewusster Opt-in des Anwenders.
            await using (var verifyDb = OpenTestDbContext())
            {
                var created = await verifyDb.Projects.SingleAsync(x => x.Name == projectName, TestContext.Current.CancellationToken);
                Assert.False(created.SmartOrchestrationEnabled, "neu angelegte Projekte starten mit deaktivierter smarter Orchestrierung (sicherer Default)");
            }

            var projectId = await SeedOrchestrationFixtureAsync(projectName);

            // Der Neustart simuliert die Wiederherstellung durable vorgehaltener Arbeit bei
            // noch deaktiviertem Projektschalter: Die Neustart-Wiederherstellung erzeugt weder
            // einen Host noch eine Session und stellt das vorgehaltene Ereignis nicht zu —
            // der Schalter gilt vollständig downstream, nicht nur an der Ingestion.
            mainWindow = RestartAppPreservingDatabase();
            await Task.Delay(2500, TestContext.Current.CancellationToken);
            var recordingBeforeActivation = File.Exists(recordingPath)
                ? await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken)
                : string.Empty;
            Assert.DoesNotContain("e2e-event-initial", recordingBeforeActivation, StringComparison.Ordinal);
            await using (var verifyDb = OpenTestDbContext())
            {
                var pendingBeforeActivation = await verifyDb.ProjectOrchestrationEvents
                    .SingleAsync(x => x.ProjectId == projectId && x.EventKey == "e2e-event-initial", TestContext.Current.CancellationToken);
                Assert.Equal(ProjectOrchestrationEventStatus.Pending, pendingBeforeActivation.Status);
            }

            NavigateToProjects(mainWindow);
            OpenProject(mainWindow, projectName);

            var section = WaitForElement(mainWindow, cf => cf.ByName("OrchestrationSection"), Medium);
            AssertWithinWindow(mainWindow, section, "Orchestrierungsbereich im smarten Modus");
            CaptureEvidence(mainWindow, "orch-02-before-project-chat.png");
            var chatContainer = WaitForElement(mainWindow, cf => cf.ByAutomationId("AcpSessionPanel"), Medium);
            ScrollElementIntoWindow(mainWindow, chatContainer);
            AssertWithinWindow(mainWindow, chatContainer, "Projektchat-Container");
            var entriesViewport = WaitForElement(mainWindow, cf => cf.ByAutomationId("AcpEntriesViewport"), Medium);
            var promptInputGeometry = WaitForElement(mainWindow, cf => cf.ByAutomationId("AcpPromptInput"), Medium);
            Assert.True(promptInputGeometry.BoundingRectangle.Top >= entriesViewport.BoundingRectangle.Bottom - 1,
                "Das Projektchat-Eingabefeld liegt unterhalb des Gesprächsstroms.");

            // Projektschalter: Der deaktivierte sichere Default ist sichtbar und verständlich
            // beschriftet; die Aktivierung erfolgt als bewusster Opt-in über die UI und wird
            // ohne Neustart persistent wirksam. Erst sie setzt den durable Bestand fort.
            var toggleSection = WaitForElement(mainWindow, cf => cf.ByName("SmartOrchestrationEnabledSection"), Medium);
            AssertWithinWindow(mainWindow, toggleSection, "Schalter der smarten Orchestrierung");
            Assert.Contains("nicht verarbeitet", WaitForTextValue(mainWindow, "SmartOrchestrationEnabledStatus", "nicht verarbeitet"), StringComparison.Ordinal);
            ClickButton(mainWindow, "ToggleSmartOrchestrationEnabled");
            Assert.Contains("werden orchestriert", WaitForTextValue(mainWindow, "SmartOrchestrationEnabledStatus", "werden orchestriert"), StringComparison.Ordinal);
            Assert.Contains("Projekt aktiviert", WaitForTextValue(mainWindow, "OrchestrationOperationMessage", "Projekt aktiviert"), StringComparison.Ordinal);
            await WaitForFileTextAsync(recordingPath, "e2e-event-initial");
            await using (var verifyDb = OpenTestDbContext())
            {
                Assert.True((await verifyDb.Projects.SingleAsync(x => x.Id == projectId, TestContext.Current.CancellationToken)).SmartOrchestrationEnabled,
                    "die Aktivierung über die UI wird ohne Neustart persistent wirksam");
            }

            CaptureEvidence(mainWindow, "orch-02b-smart-toggle-active.png");
            Assert.Equal("Aktiv", WaitForTextValue(mainWindow, "OrchestrationStatus", "Aktiv"));
            Assert.Contains("e2e-", ReadElementText(mainWindow, "OrchestrationSessionId"), StringComparison.Ordinal);
            Assert.Contains("vorgehaltene Ereignisse", ReadElementText(mainWindow, "OrchestrationActivity"), StringComparison.Ordinal);
            Assert.Contains("Test-Agent", WaitForChatTextAsync(mainWindow, "Test-Agent"), StringComparison.Ordinal);
            var initialTranscriptText = ReadChatText(mainWindow);
            Assert.Contains("Issue erstellt", initialTranscriptText, StringComparison.Ordinal);
            Assert.DoesNotContain("BEGIN_UNTRUSTED_EVENT_DATA_", initialTranscriptText, StringComparison.Ordinal);
            var recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            Assert.Contains("PROJEKTPROMPT-E2E", recording, StringComparison.Ordinal);
            Assert.Contains("keinen menschlichen Gesprächspartner", recording, StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-02-session-history.png");

            // Zwischenprompt: durable FIFO-Annahme über die UI, asynchrone Zustellung an denselben
            // aufzeichnenden Agenten und anschließend sichtbarer Anwender-/Agentenverlauf.
            var userPrompt = "ZWISCHENPROMPT-E2E-" + Guid.NewGuid().ToString("N")[..6];
            var chatPromptInput = WaitForElement(mainWindow, cf => cf.ByAutomationId("AcpPromptInput"), Short).AsTextBox();
            chatPromptInput.Text = userPrompt;
            chatPromptInput.ClickInForeground();
            chatPromptInput.Focus();
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.RETURN);
            await WaitForFileTextAsync(recordingPath, userPrompt);
            await WaitForUserPromptCompletedAsync(projectId, userPrompt);
            recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            Assert.Contains("Stelle keine Rückfragen", recording, StringComparison.Ordinal);
            Assert.True(recording.IndexOf("e2e-event-initial", StringComparison.Ordinal) < recording.IndexOf(userPrompt, StringComparison.Ordinal),
                "Der Zwischenprompt wird erst nach dem initialen Ereignis-Turn zugestellt.");
            ClickButton(mainWindow, "RefreshOrchestration");
            Assert.Contains(userPrompt, WaitForChatTextAsync(mainWindow, userPrompt), StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-03-intermediate-prompt.png");

            // Größenablehnung am Zwischenprompt selbst: Überschreitung der 64-KiB-Grenze wird
            // verständlich abgelehnt, es entsteht kein (trunkierter) Warteschlangeneintrag.
            var oversizedUserPrompt = new string('x', OrchestrationPromptValidator.MaximumUtf8Bytes + 1);
            WaitForElement(mainWindow, cf => cf.ByAutomationId("AcpPromptInput"), Short).AsTextBox().Text = oversizedUserPrompt;
            WaitForElement(mainWindow, cf => cf.ByAutomationId("AcpSendPromptButton"), Short).AsButton().ClickInForeground();
            Assert.Contains("64 KiB", WaitForTextBoxValue(mainWindow, "AcpErrorMessage", "64 KiB"), StringComparison.Ordinal);
            await using (var verifyDb = OpenTestDbContext())
            {
                var promptCount = await verifyDb.ProjectOrchestrationUserPrompts.CountAsync(x => x.ProjectId == projectId, TestContext.Current.CancellationToken);
                Assert.Equal(1, promptCount);
                Assert.False(await verifyDb.ProjectOrchestrationUserPrompts.AnyAsync(
                    x => x.ProjectId == projectId && x.PromptText == oversizedUserPrompt, TestContext.Current.CancellationToken),
                    "die Ablehnung nimmt den übergroßen Zwischenprompt nicht (trunkiert) durable auf");
            }

            // Das Eingabefeld wird für die Folgeschritte wieder geleert; die Ablehnung hat den Text nicht verworfen.
            WaitForElement(mainWindow, cf => cf.ByAutomationId("AcpPromptInput"), Short).AsTextBox().Text = string.Empty;

            // Projektbezogener Prompt: Speichern und Persistenz, verständliche 64-KiB-Ablehnung
            // ohne Trunkierung, danach Zurücksetzen auf „kein Prompt“.
            var promptBox = WaitForElement(mainWindow, cf => cf.ByName("OrchestrationPromptInput"), Short).AsTextBox();
            promptBox.Text = "PROJEKTPROMPT-E2E-GEAENDERT";
            ClickButton(mainWindow, "SaveOrchestrationPrompt");
            Assert.Contains("beim nächsten Sessionstart", WaitForTextValue(mainWindow, "OrchestrationOperationMessage", "beim nächsten Sessionstart"), StringComparison.Ordinal);
            await using (var verifyDb = OpenTestDbContext())
            {
                Assert.Equal("PROJEKTPROMPT-E2E-GEAENDERT", (await verifyDb.Projects.SingleAsync(x => x.Id == projectId, TestContext.Current.CancellationToken)).OrchestrationPrompt);
            }

            var oversized = new string('x', OrchestrationPromptValidator.MaximumUtf8Bytes + 1);
            promptBox = WaitForElement(mainWindow, cf => cf.ByName("OrchestrationPromptInput"), Short).AsTextBox();
            promptBox.Text = oversized;
            ClickButton(mainWindow, "SaveOrchestrationPrompt");
            Assert.Contains("64 KiB", WaitForTextValue(mainWindow, "OrchestrationOperationMessage", "64 KiB"), StringComparison.Ordinal);
            await using (var verifyDb = OpenTestDbContext())
            {
                var persistedPrompt = (await verifyDb.Projects.SingleAsync(x => x.Id == projectId, TestContext.Current.CancellationToken)).OrchestrationPrompt;
                Assert.True(persistedPrompt == "PROJEKTPROMPT-E2E-GEAENDERT", "die Ablehnung trunkiert oder überschreibt nichts");
            }

            ClickButton(mainWindow, "ResetOrchestrationPrompt");
            Assert.Contains("zurückgesetzt", WaitForTextValue(mainWindow, "OrchestrationOperationMessage", "zurückgesetzt"), StringComparison.Ordinal);
            await using (var verifyDb = OpenTestDbContext())
            {
                Assert.Null((await verifyDb.Projects.SingleAsync(x => x.Id == projectId, TestContext.Current.CancellationToken)).OrchestrationPrompt);
            }
            CaptureEvidence(mainWindow, "orch-04-project-prompt.png");

            // Pause: Ein zusätzliches durable Ereignis wird während der Pause nicht zugestellt.
            // Beim Pausenende weckt die UI den bereits vorhandenen Host; beide vorgehaltenen
            // Ereignisse erscheinen gebündelt im selben Aufzeichnungs-Prompt.
            ClickButton(mainWindow, "ToggleOrchestrationPause");
            Assert.Contains("Pausiert", WaitForTextValue(mainWindow, "OrchestrationStatus", "Pausiert"), StringComparison.Ordinal);
            await AppendPendingEventAsync(projectId, "e2e-event-pause-a");
            await AppendPendingEventAsync(projectId, "e2e-event-pause-b");
            ClickButton(mainWindow, "RefreshOrchestration");
            await Task.Delay(900, TestContext.Current.CancellationToken);
            recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            Assert.DoesNotContain("e2e-event-pause-a", recording, StringComparison.Ordinal);

            // Pausierte durable Ereignisse stehen sichtbar in der neuen kombinierten Warteschlange
            // oberhalb der Chateingabe: kuratierte Ereigniszeile statt technischem Batchprompt,
            // verständlicher Wartungszustand und niemals Rohpayload/Boundary-Marker.
            var pausedQueue = WaitForListTextAsync(mainWindow, "OrchestrationQueueList", "e2e-event-pause-a");
            Assert.Contains("e2e-event-pause-b", pausedQueue, StringComparison.Ordinal);
            Assert.Contains("Ereignis", pausedQueue, StringComparison.Ordinal);
            Assert.Contains("wartend", pausedQueue, StringComparison.Ordinal);
            Assert.Contains("Issue erstellt", pausedQueue, StringComparison.Ordinal);
            Assert.DoesNotContain("BEGIN_UNTRUSTED_EVENT_DATA_", pausedQueue, StringComparison.Ordinal);
            Assert.DoesNotContain("NormalizedPayload", pausedQueue, StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-05a-queue-paused-events.png");

            // Ein während der Pause formulierter Zwischenprompt wird durable vorgehalten, aber noch
            // nicht zugestellt. Genau dieser wartende Stand ist einzeln entfernbar; die ehrliche
            // Pending-only-Löschung verhindert durable die spätere Zustellung.
            var deletedPrompt = "PAUSENPROMPT-LOESCHEN-" + Guid.NewGuid().ToString("N")[..6];
            WaitForElement(mainWindow, cf => cf.ByAutomationId("AcpPromptInput"), Short).AsTextBox().Text = deletedPrompt;
            WaitForElement(mainWindow, cf => cf.ByAutomationId("AcpSendPromptButton"), Short).AsButton().ClickInForeground();
            await WaitForUserPromptStatusAsync(projectId, deletedPrompt, ProjectOrchestrationUserPromptStatus.Pending);
            ClickButton(mainWindow, "RefreshOrchestration");
            var queueWithPrompt = WaitForListTextAsync(mainWindow, "OrchestrationQueueList", deletedPrompt);
            Assert.Contains("Zwischenprompt", queueWithPrompt, StringComparison.Ordinal);
            Assert.Contains("wartend", queueWithPrompt, StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-05b-queue-pending-prompt.png");
            WaitForElement(mainWindow, cf => cf.ByAutomationId("DeleteQueuedPrompt"), Short).AsButton().ClickInForeground();
            Assert.Contains("entfernt", WaitForTextValue(mainWindow, "OrchestrationOperationMessage", "entfernt"), StringComparison.Ordinal);
            await using (var verifyDb = OpenTestDbContext())
            {
                Assert.False(await verifyDb.ProjectOrchestrationUserPrompts.AnyAsync(
                    x => x.ProjectId == projectId && x.PromptText == deletedPrompt,
                    TestContext.Current.CancellationToken),
                    "die gelöschte Pending-Aufnahme ist durable entfernt und kann später nicht mehr zugestellt werden");
            }
            CaptureEvidence(mainWindow, "orch-05-paused.png");

            ClickButton(mainWindow, "ToggleOrchestrationPause");
            await WaitForFileTextAsync(recordingPath, "e2e-event-pause-a");
            recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            Assert.DoesNotContain(deletedPrompt, recording, StringComparison.Ordinal);
            var pauseA = recording.IndexOf("e2e-event-pause-a", StringComparison.Ordinal);
            var pauseB = recording.IndexOf("e2e-event-pause-b", StringComparison.Ordinal);
            Assert.True(pauseA >= 0 && pauseB > pauseA, "beide vorgehaltenen Ereignisse werden nach dem Pausenende gebündelt zugestellt");
            var batchStart = recording.LastIndexOf("--- prompt begin", pauseA, StringComparison.Ordinal);
            var batchEnd = recording.IndexOf("--- prompt end", pauseA, StringComparison.Ordinal);
            Assert.True(batchStart >= 0 && pauseB < batchEnd, "beide Pausenereignisse liegen in einem gemeinsamen Batch-Prompt");
            ClickButton(mainWindow, "RefreshOrchestration");
            Assert.Contains("e2e-event-pause-a", WaitForChatTextAsync(mainWindow, "e2e-event-pause-a"), StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-06-resumed-batch.png");

            // Audit: Die Liste ist nicht mehr Teil der dauerhaften Projektansicht. Der Ribbon-Aufruf
            // öffnet einen eigenen Dialog mit derselben chronologischen Datenquelle, Repository-/Batch-
            // Korrelation und wirksamem Freitextfilter; nach dem Schließen bleibt die Projektansicht auditfrei.
            Assert.Null(mainWindow.FindFirstDescendant(cf => cf.ByName("OrchestrationAuditList")));
            Assert.Null(mainWindow.FindFirstDescendant(cf => cf.ByName("OrchestrationAuditFilter")));
            ClickButton(mainWindow, "OpenOrchestrationAudit");
            var auditDialogElement = ElementWaitHelper.WaitForProcessWindow(
                mainWindow,
                cf => cf.ByName("Audit-Einsicht").And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.Window)),
                Short);
            var auditDialog = auditDialogElement.AsWindow();
            Assert.Contains(projectName, ReadElementText(auditDialog, "AuditDialogProject"), StringComparison.Ordinal);
            var unfilteredAudit = WaitForListTextAsync(auditDialog, "OrchestrationAuditList", "audit-tool-alpha");
            Assert.Contains("audit-tool-alpha", unfilteredAudit, StringComparison.Ordinal);
            Assert.Contains("audit-tool-beta", unfilteredAudit, StringComparison.Ordinal);
            Assert.Contains("Ereignis-Absenderprüfung", unfilteredAudit, StringComparison.Ordinal);
            Assert.Contains("abgelehnt", unfilteredAudit, StringComparison.Ordinal);
            CaptureEvidence(auditDialog, "orch-07a-audit-dialog.png");
            // Der Audit-Filter wirkt live während der Eingabe (keine explizite Anwenden-Schaltfläche):
            // die automatische Aktualisierung übernimmt den Text in die nächste gefilterte Ansicht.
            WaitForElement(auditDialog, cf => cf.ByName("OrchestrationAuditFilter"), Short).AsTextBox().Text = "audit-tool-alpha";
            var filteredAudit = WaitForListTextAsync(auditDialog, "OrchestrationAuditList", "audit-tool-alpha", absent: "audit-tool-beta");
            Assert.Contains("audit-tool-alpha", filteredAudit, StringComparison.Ordinal);
            Assert.DoesNotContain("audit-tool-beta", filteredAudit, StringComparison.Ordinal);
            Assert.Contains("e2e/repo", filteredAudit, StringComparison.Ordinal);
            Assert.Contains("Batch", filteredAudit, StringComparison.Ordinal);
            Assert.DoesNotContain("Ereignis-Absenderprüfung", filteredAudit, StringComparison.Ordinal);

            // Die produktiv geformte Absenderprüfungs-Ablehnung bleibt über denselben Filter gezielt
            // auffindbar; das Mapping zeigt den übersetzten Werkzeug- und Ergebnisnamen.
            WaitForElement(auditDialog, cf => cf.ByName("OrchestrationAuditFilter"), Short).AsTextBox().Text = "absender";
            var senderAudit = WaitForListTextAsync(auditDialog, "OrchestrationAuditList", "Ereignis-Absenderprüfung", absent: "audit-tool-alpha");
            Assert.Contains("abgelehnt", senderAudit, StringComparison.Ordinal);
            Assert.Contains("e2e/repo", senderAudit, StringComparison.Ordinal);
            CaptureEvidence(auditDialog, "orch-07b-audit-dialog-filter.png");
            ClickButton(auditDialog, "CloseAuditDialog");
            ElementWaitHelper.WaitUntilProcessWindowGone(
                mainWindow,
                cf => cf.ByName("Audit-Einsicht").And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.Window)),
                Short);
            Assert.Null(mainWindow.FindFirstDescendant(cf => cf.ByName("OrchestrationAuditList")));
            Assert.Null(mainWindow.FindFirstDescendant(cf => cf.ByName("OrchestrationAuditFilter")));

            // Deaktivierung: Der Schalter wirkt in beide Richtungen ohne Neustart; der
            // deaktivierte Zustand ist verständlich ausgewiesen und persistent.
            ClickButton(mainWindow, "ToggleSmartOrchestrationEnabled");
            Assert.Contains("nicht verarbeitet", WaitForTextValue(mainWindow, "SmartOrchestrationEnabledStatus", "nicht verarbeitet"), StringComparison.Ordinal);
            Assert.Contains("Projekt deaktiviert", WaitForTextValue(mainWindow, "OrchestrationOperationMessage", "Projekt deaktiviert"), StringComparison.Ordinal);
            await using (var verifyDb = OpenTestDbContext())
            {
                Assert.False((await verifyDb.Projects.SingleAsync(x => x.Id == projectId, TestContext.Current.CancellationToken)).SmartOrchestrationEnabled,
                    "die Deaktivierung über die UI wird ohne Neustart persistent wirksam");
            }

            CaptureEvidence(mainWindow, "orch-08-smart-toggle-disabled.png");
        }
        finally
        {
            FlaUiApp.Close();
        }
    }

    /// <summary>Abnahme des echten Orchestrierungs-Pluginwechsels Copilot → Devin über die reale
    /// Einstellungs-UI in einer einzigen App-Instanz (Schritt 93): cancellation-echt gehaltener
    /// in-flight Turn des alten Plugins während des Wechsels, serielle Terminierung vor dem Neuaufbau
    /// (keine Parallelität), durable Ereigniserhaltung mit genau-einmal-Zustellung über den Wechsel,
    /// sichtbare Plugin-Diagnose im Projektdetail sowie einmalige Fault-Injection
    /// (communication-error, process-exit, load-failure) mit sichtbarem Fehlerzustand und
    /// kontrollierter Wiederherstellung. Zertifizierung und Agentenbackend sind testmode-deterministisch
    /// gesteuert; der Wechsel selbst läuft vollständig über die produktive Zustandsmaschine.</summary>
    [Fact]
    public async Task ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E()
    {
        var recordingPath = TestDbPath + ".orchestration.log";
        var controlPath = TestDbPath + ".orchestration-control.json";
        var environment = new Dictionary<string, string?>
        {
            ["SOFTWARESCHMIEDE_TEST_ORCHESTRATION_LOG"] = recordingPath,
            ["SOFTWARESCHMIEDE_TEST_ORCHESTRATION_CONTROL"] = controlPath,
        };
        var app = LaunchApp(true, environment);
        using var adminStub = new LoopbackGitHubAppAdminApiStub();
        try
        {
            var mainWindow = WaitOnRealMainwindow(app);
            adminStub.Migrated = true;
            ConfigureRemoteStatusStub(adminStub.BaseUrl, enabled: true);
            var projectName = "Pluginwechsel E2E " + Guid.NewGuid().ToString("N")[..8];
            NavigateToProjects(mainWindow);
            CreateAndOpenProject(mainWindow, projectName);
            var projectId = await SeedOrchestrationFixtureAsync(projectName, enableSmartOrchestration: true);

            // Zuerst läuft die Copilot-Strecke ungehalten: Der initiale Systemprompt-Turn und der
            // Ereignis-Batch werden regulär quittiert, e2e-event-initial ist unter Copilot abgeschlossen.
            mainWindow = RestartAppPreservingDatabase();
            await WaitForFileTextAsync(recordingPath, "e2e-event-initial");
            await WaitForEventCompletedAsync(projectId, "e2e-event-initial");

            // Erst danach wird der nächste Copilot-Turn cancellation-echt in-flight gehalten: Das
            // Folgeereignis ist zugestellt, seine Quittierung bleibt zum Wechselzeitpunkt offen.
            WriteOrchestrationControl(controlPath, "{\"backend\":{\"github-copilot-cli\":{\"ackMode\":\"manual\"}}}");
            await AppendPendingEventAsync(projectId, "ev-inflight");
            await WaitForFileTextAsync(recordingPath, "ev-inflight");
            await WaitForFileTextAsync(recordingPath, "mode=manual plugin=github-copilot-cli");
            var recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);

            // Echter Pluginwechsel über die Einstellungs-UI: Die Devin-Probe ist im Testmodus
            // standardmäßig erfolgreich; die GitHub-App-Gate-Seite bedient der migrierte Loopback-Stub.
            var settings = new SettingsView(mainWindow).ForceShow();
            settings.ExecuteOpenWorkItems();
            Assert.Equal("Smarte Orchestrierung", WaitForProcessingMode(mainWindow, "Smarte Orchestrierung"));
            settings.SelectOrchestrationPlugin("Devin ACP");
            settings.ClickSaveWithoutWaiting();

            // Serielle Ordnung: Die kontrollierte Terminierung des Copilot-Hosts (inkl. Abbruch des
            // gehaltenen in-flight Turns ohne Quittierung) liegt vollständig vor dem ersten
            // Devin-Sessionstart — zu keinem Zeitpunkt laufen beide Plugins parallel.
            await WaitForFileTextAsync(recordingPath, "session/end");
            await WaitForFileTextAsync(recordingPath, "plugin=devin-acp");
            recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            var copilotEnd = recording.IndexOf("session/end", StringComparison.Ordinal);
            var devinStart = recording.IndexOf("plugin=devin-acp ---", StringComparison.Ordinal);
            Assert.True(copilotEnd >= 0 && devinStart > copilotEnd,
                "Der Copilot-Host muss vollständig terminiert sein, bevor die erste Devin-Session startet (keine Parallelität).");

            // Persistenz der atomaren Auswahl und Ereigniserhalt: Das unquittierte in-flight Ereignis
            // wird der neuen Devin-Session erneut zugestellt und dort genau einmal abgeschlossen; das
            // bereits unter Copilot abgeschlossene initiale Ereignis wird nicht erneut zugestellt.
            var persistDeadline = DateTime.UtcNow + Medium;
            string? persistedPlugin = null;
            while (DateTime.UtcNow < persistDeadline && persistedPlugin != "devin-acp")
            {
                persistedPlugin = ReadSetting(AppSettingService.ScmOrchestrationPluginKey);
                if (persistedPlugin != "devin-acp")
                    Thread.Sleep(150);
            }

            Assert.Equal("devin-acp", persistedPlugin);
            await WaitForEventCompletedAsync(projectId, "ev-inflight");
            recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            var devinSection = recording[devinStart..];
            Assert.Contains("ev-inflight", devinSection, StringComparison.Ordinal);
            Assert.DoesNotContain("e2e-event-initial", devinSection, StringComparison.Ordinal);

            // Plugin-Diagnose im Projektdetail: Die gebundene/aktive Plugin-Zeile nennt Devin.
            NavigateToProjects(mainWindow);
            OpenProject(mainWindow, projectName);
            ClickButton(mainWindow, "RefreshOrchestration");
            Assert.Contains("Devin ACP", WaitForPluginStatusTextAsync(mainWindow, "Devin ACP"), StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-switch-devin-active.png");

            // Fault 1 — communication-error: genau einmal wirksam; der Fehlerzustand ist in der
            // Plugin-Diagnose sichtbar, die Wiederholung danach erfolgreich.
            WriteOrchestrationControl(controlPath, "{\"backend\":{\"devin-acp\":{\"faults\":[\"communication-error\"]}}}");
            await AppendPendingEventAsync(projectId, "ev-fault-comm");
            await WaitForFileTextAsync(recordingPath, "fault-injected type=communication-error plugin=devin-acp");
            var faultSeen = false;
            var faultDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(6);
            while (DateTime.UtcNow < faultDeadline && !faultSeen)
            {
                ClickButton(mainWindow, "RefreshOrchestration");
                faultSeen = ReadElementText(mainWindow, "OrchestrationPluginStatusText").Contains("fehlerhaft", StringComparison.Ordinal)
                    || ReadElementText(mainWindow, "OrchestrationStatus").Contains("Fehlerhaft", StringComparison.Ordinal);
                if (!faultSeen)
                    Thread.Sleep(200);
            }

            Assert.True(faultSeen, "Der Fehlerzustand des communication-error muss in der Plugin-Diagnose des Projektdetails sichtbar sein.");
            CaptureEvidence(mainWindow, "orch-switch-fault-visible.png");
            await WaitForEventCompletedAsync(projectId, "ev-fault-comm");

            // Fault 2+3 — process-exit und load-failure: Der Prozess stirbt während des Turns;
            // der kontrollierte Neuaufbau scheitert einmal am Laden der gebundenen Session und
            // baut die Session daraufhin verbindlich neu auf statt eine inkompatible Historie zu laden.
            WriteOrchestrationControl(controlPath, "{\"backend\":{\"devin-acp\":{\"faults\":[\"process-exit\",\"load-failure\"]}}}");
            await AppendPendingEventAsync(projectId, "ev-fault-exit");
            await WaitForFileTextAsync(recordingPath, "fault-injected type=process-exit plugin=devin-acp", Long);
            await WaitForFileTextAsync(recordingPath, "fault-injected type=load-failure plugin=devin-acp", Long);
            await WaitForEventCompletedAsync(projectId, "ev-fault-exit");

            // Genau-einmal-Zustellung über den gesamten Wechsel und alle Faults: Jedes Ereignis
            // existiert durable genau einmal im abgeschlossenen Endzustand.
            await using (var verifyDb = OpenTestDbContext())
            {
                foreach (var eventKey in new[] { "e2e-event-initial", "ev-inflight", "ev-fault-comm", "ev-fault-exit" })
                {
                    var rows = await verifyDb.ProjectOrchestrationEvents
                        .Where(x => x.ProjectId == projectId && x.EventKey == eventKey)
                        .ToListAsync(TestContext.Current.CancellationToken);
                    Assert.Single(rows);
                    Assert.Equal(ProjectOrchestrationEventStatus.Completed, rows[0].Status);
                }
            }

            recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            var faultIndex = recording.IndexOf("fault-injected type=load-failure", StringComparison.Ordinal);
            Assert.Contains("session/new", recording[faultIndex..], StringComparison.Ordinal);
            ClickButton(mainWindow, "RefreshOrchestration");
            Assert.Contains("Devin ACP", ReadElementText(mainWindow, "OrchestrationPluginStatusText"), StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-switch-recovered.png");

            // Eskalations-Nachweis (Issue #604, AK-3) an derselben laufenden Instanz: Mehrfach
            // armierte identische Kommunikationsfehler erzeugen den deterministischen Dauerfehler.
            // Ab dem dritten identischen Fehlschlag trägt die Projektansicht die eskalierende
            // Dauerfehler-Rahmung mit Abhilfe — nicht mehr die verharmlosende transitorische
            // Sessionfehler-Rahmung. Die Armierung ist bewusst großzügig: Bereits im selben Test
            // wurde ein communication-error desselben Plugins verbraucht (die Verbrauchsverfolgung
            // ist prozessweit), und jede weitere Wirksamkeit hält den eskalierten Zustand für die
            // verlässliche Sichtprüfung stabil; nach dem letzten Verbrauch heilt die Verarbeitung
            // ohne jeden manuellen Eingriff selbst (das Kernversprechen des Wiederanlaufs).
            WriteOrchestrationControl(controlPath, "{\"backend\":{\"devin-acp\":{\"faults\":[\"communication-error\",\"communication-error\",\"communication-error\",\"communication-error\",\"communication-error\"]}}}");
            await AppendPendingEventAsync(projectId, "ev-escalation");
            await WaitForFileTextAsync(recordingPath, "fault-injected type=communication-error plugin=devin-acp", Long);

            var escalationSeen = false;
            var escalationDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(90);
            while (DateTime.UtcNow < escalationDeadline && !escalationSeen)
            {
                try
                {
                    ClickButton(mainWindow, "RefreshOrchestration");
                    escalationSeen = ReadElementText(mainWindow, "OrchestrationError").Contains("Dauerhafte Verarbeitungsunterbrechung", StringComparison.Ordinal);
                }
                catch (FlaUI.Core.Exceptions.FlaUIException)
                {
                    // Der Fehlerbereich kann während der UIA-Abfrage kurzzeitig verschwinden.
                }
                catch (TimeoutException)
                {
                    // Noch kein Fehlerbereich im UIA-Baum — weiter pollen.
                }
                if (!escalationSeen)
                    Thread.Sleep(400);
            }

            Assert.True(escalationSeen, "Die eskalierende Dauerfehler-Rahmung muss im Fehlerbereich der Projektansicht sichtbar sein (AK-3).");
            var errorElement = WaitForElement(mainWindow, cf => cf.ByAutomationId("OrchestrationError"), Short);
            ScrollElementIntoWindow(mainWindow, errorElement);
            AssertWithinWindow(mainWindow, errorElement, "Eskalations-Fehlerbereich der Projektansicht");
            var escalationText = ReadElementText(mainWindow, "OrchestrationError");
            Assert.Contains("in Folge", escalationText, StringComparison.Ordinal);
            Assert.DoesNotContain("Die Session wird automatisch kontrolliert neu aufgebaut", escalationText, StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-escalation-visible.png");

            // Selbstheilung nach Verbrauch des letzten armierten Faults: Das Ereignis wird ohne
            // manuellen Eingriff abgeschlossen und die Dauerfehler-Anzeige verschwindet wieder.
            // Der Wartehorizont ist großzügig: Der eskalierende Backoff der Produktivwerte
            // (5 s → 10 s → 20 s → 40 s) verzögert den erfolgreichen Wiederanlauf erwartbar.
            var healDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(180);
            var healed = false;
            while (DateTime.UtcNow < healDeadline && !healed)
            {
                await using var healDb = OpenTestDbContext();
                healed = await healDb.ProjectOrchestrationEvents.AnyAsync(x => x.ProjectId == projectId
                        && x.EventKey == "ev-escalation"
                        && x.Status == ProjectOrchestrationEventStatus.Completed,
                    TestContext.Current.CancellationToken);
                if (!healed)
                    await Task.Delay(500, TestContext.Current.CancellationToken);
            }
            Assert.True(healed, "Nach dem Verbrauch der armierten Faults muss das Ereignis ohne manuellen Eingriff abgeschlossen werden (Selbstheilung des Wiederanlaufs).");

            // Sichtbarkeitsnachweis der Selbstheilung in der Projektansicht: Nach einer echten
            // Aktualisierung der Einsicht verschwindet die eskalierende Dauerfehler-Rahmung wieder —
            // der zentral sichtbare Zustand kehrt ohne manuellen Eingriff in den fehlerfreien Lauf
            // zurück. Der Fehlerbereich ist im fehlerfreien Zustand ausgeblendet: Sein Fehlen im
            // UIA-Baum gilt ebenfalls als geheilt, nachdem er zuvor nachweislich sichtbar war.
            var uiHealed = false;
            var uiHealDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
            while (DateTime.UtcNow < uiHealDeadline && !uiHealed)
            {
                try
                {
                    ClickButton(mainWindow, "RefreshOrchestration");
                    uiHealed = !ReadElementText(mainWindow, "OrchestrationError").Contains("Dauerhafte Verarbeitungsunterbrechung", StringComparison.Ordinal);
                }
                catch (FlaUI.Core.Exceptions.FlaUIException)
                {
                    // UIA-Abfrage während eines Neuaufbaus des Bereichs — weiter pollen.
                }
                catch (TimeoutException)
                {
                    // Der Fehlerbereich ist im fehlerfreien Lauf ausgeblendet und damit nicht mehr
                    // im UIA-Baum — genau der erwartete Endzustand der Selbstheilung.
                    uiHealed = true;
                }
                if (!uiHealed)
                    Thread.Sleep(400);
            }
            Assert.True(uiHealed, "Die eskalierende Dauerfehler-Rahmung muss nach der Selbstheilung auch in der Projektansicht verschwinden.");

            // Für den Nachweis der Ausgangslage wird die Ansicht wieder an den Anfang des
            // Orchestrierungsbereichs gescrollt — der zuvor ins Bild geholte Fehlerbereich ist
            // im geheilten Zustand nicht mehr vorhanden.
            var scrollViewer = WaitForElement(mainWindow, cf => cf.ByAutomationId("ProjectDetailScrollViewer"), Medium);
            scrollViewer.Patterns.Scroll.Pattern.SetScrollPercent(-1, 0);
            Thread.Sleep(300);
            CaptureEvidence(mainWindow, "orch-escalation-healed.png");
        }
        finally
        {
            ConfigureRemoteStatusStub(adminStub.BaseUrl, enabled: false);
            FlaUiApp.Close();
        }
    }

    /// <summary>Wartet tolerant auf einen erwarteten Teiltext der Plugin-Statuszeile: Die Zeile
    /// ist bei leerem Text ausgeblendet und kann daher zwischenzeitlich im UIA-Baum fehlen;
    /// jeder Poll erzwingt zudem eine echte Aktualisierung der Einsicht über die UI.</summary>
    private static string WaitForPluginStatusTextAsync(Window mainWindow, string expected)
    {
        var deadline = DateTime.UtcNow + Medium;
        var last = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                ClickButton(mainWindow, "RefreshOrchestration");
                var element = mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("OrchestrationPluginStatusText"));
                last = element?.AsLabel().Text ?? string.Empty;
                if (last.Contains(expected, StringComparison.Ordinal))
                    return last;
            }
            catch (FlaUI.Core.Exceptions.FlaUIException)
            {
                // Elemente können während der UIA-Abfrage kurzzeitig verschwinden.
            }
            catch (TimeoutException)
            {
                // Die ausgeblendete Zeile existiert noch nicht im UIA-Baum — weiter pollen.
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException($"'OrchestrationPluginStatusText' enthielt '{expected}' nicht rechtzeitig. Zuletzt: {last}");
    }

    private async Task WaitForEventCompletedAsync(Guid projectId, string eventKey)
    {
        var deadline = DateTime.UtcNow + Long;
        while (DateTime.UtcNow < deadline)
        {
            await using var db = OpenTestDbContext();
            if (await db.ProjectOrchestrationEvents.AnyAsync(x => x.ProjectId == projectId
                    && x.EventKey == eventKey
                    && x.Status == ProjectOrchestrationEventStatus.Completed,
                    TestContext.Current.CancellationToken))
                return;
            await Task.Delay(200, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException($"Das Ereignis '{eventKey}' wurde nicht rechtzeitig durable abgeschlossen.");
    }


    private async Task<Guid> SeedOrchestrationFixtureAsync(string projectName, bool enableSmartOrchestration = false)
    {
        await using var db = OpenTestDbContext();
        var project = await db.Projects.SingleAsync(x => x.Name == projectName, TestContext.Current.CancellationToken);
        project.OrchestrationPrompt = "PROJEKTPROMPT-E2E";
        // Diese konsolidierte UI-Abnahme setzt später den projektbezogenen Prompt bewusst auf
        // leer zurück, während das Projekt aktiviert bleibt und weitere Ereignisse zugestellt
        // werden sollen. Das globale Regelwerk hält die DF-4-Voraussetzung dann wirksam; die
        // projektbezogene Prompt-Aufbewahrung bleibt dennoch real geprüft.
        var globalPrompt = db.OrchestrationPrompts.SingleOrDefault(x => x.Key == OrchestrationPrompt.GlobalKey);
        if (globalPrompt is null)
        {
            db.OrchestrationPrompts.Add(new OrchestrationPrompt
            {
                Key = OrchestrationPrompt.GlobalKey,
                PromptText = "GLOBALPROMPT-E2E",
            });
        }
        else
        {
            globalPrompt.PromptText = "GLOBALPROMPT-E2E";
            globalPrompt.UpdatedUtc = DateTimeOffset.UtcNow;
        }

        // Der projektbezogene Schalter gilt seit der vollständigen Downstream-Wirkung auch für
        // durable Bestände: Szenarien, die die Orchestrierungsverarbeitung selbst prüfen,
        // aktivieren ihn als Fixture-Vorgabe; die Schalterabnahme selbst startet bewusst
        // deaktiviert (sicherer Default).
        project.SmartOrchestrationEnabled = enableSmartOrchestration;
        UpsertSettingInContext(db, AppSettingService.ScmProcessingModeKey, "1");
        db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
        {
            ProjectId = project.Id,
            LocalSequence = 1,
            EventKey = "e2e-event-initial",
            EventType = "issues.opened",
            Kind = "issueOpened",
            NormalizedPayload = "{\"eventKey\":\"e2e-event-initial\"}",
            OccurredUtc = DateTimeOffset.UtcNow,
            IngestedUtc = DateTimeOffset.UtcNow,
        });
        var batchId = Guid.NewGuid();
        db.ProjectOrchestrationAuditEntries.Add(new ProjectOrchestrationAuditEntry
        {
            ProjectId = project.Id,
            CanonicalRepositoryAddress = "test|e2e/repo",
            ToolName = "ingestion_sender_policy",
            Outcome = "rejected",
            ErrorCode = "sender-not-allowed",
            CorrelationId = "corr-sender-policy",
            BatchId = batchId,
            TimestampUtc = DateTimeOffset.UtcNow.AddMinutes(-3),
        });
        db.ProjectOrchestrationAuditEntries.Add(new ProjectOrchestrationAuditEntry
        {
            ProjectId = project.Id,
            CanonicalRepositoryAddress = "test|e2e/repo",
            ToolName = "audit-tool-alpha",
            Outcome = "Success",
            CorrelationId = "corr-alpha",
            BatchId = batchId,
            TimestampUtc = DateTimeOffset.UtcNow.AddMinutes(-2),
        });
        db.ProjectOrchestrationAuditEntries.Add(new ProjectOrchestrationAuditEntry
        {
            ProjectId = project.Id,
            CanonicalRepositoryAddress = "test|e2e/repo",
            ToolName = "audit-tool-beta",
            Outcome = "Error",
            ErrorCode = "E2E-FEHLER",
            CorrelationId = "corr-beta",
            BatchId = batchId,
            TimestampUtc = DateTimeOffset.UtcNow.AddMinutes(-1),
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return project.Id;
    }

    private static void UpsertSettingInContext(Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext db, string key, string value)
    {
        var row = db.AppSettings.SingleOrDefault(x => x.Key == key);
        if (row is null)
            db.AppSettings.Add(new AppSetting { Id = Guid.NewGuid(), Key = key, Value = value, UpdatedAt = DateTimeOffset.UtcNow });
        else
        {
            row.Value = value;
            row.UpdatedAt = DateTimeOffset.UtcNow;
        }
    }

    private async Task AppendPendingEventAsync(Guid projectId, string eventKey)
    {
        await using var db = OpenTestDbContext();
        var nextSequence = await db.ProjectOrchestrationEvents.Where(x => x.ProjectId == projectId).MaxAsync(x => (long?)x.LocalSequence, TestContext.Current.CancellationToken) + 1 ?? 1;
        db.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
        {
            ProjectId = projectId,
            LocalSequence = nextSequence,
            EventKey = eventKey,
            EventType = "issues.opened",
            Kind = "issueOpened",
            // Die Nutzlast bildet bewusst die kuratierten Kernfelder des normalisierten
            // SCM-Vertrags nach: Der sichtbare Verlauf soll den fachlichen Titel/die Referenz
            // zeigen, nicht den internen Batchprompt oder die Rohpayload. Der Titel enthält den
            // EventKey nur als eindeutiges Testmerkmal; produktiv wäre es der reale Issue-Titel.
            NormalizedPayload = "{\"eventKey\":\"" + eventKey + "\",\"reference\":{\"titleOrName\":\"Pausen-Issue " + eventKey + "\"},\"repository\":{\"fullName\":\"e2e/repo\"},\"sender\":{\"login\":\"e2e-user\"}}",
            OccurredUtc = DateTimeOffset.UtcNow,
            IngestedUtc = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task WaitForUserPromptCompletedAsync(Guid projectId, string promptText)
    {
        var deadline = DateTime.UtcNow + Medium;
        while (DateTime.UtcNow < deadline)
        {
            await using var db = OpenTestDbContext();
            if (await db.ProjectOrchestrationUserPrompts.AnyAsync(x => x.ProjectId == projectId
                    && x.PromptText == promptText
                    && x.Status == ProjectOrchestrationUserPromptStatus.Completed,
                    TestContext.Current.CancellationToken))
                return;
            await Task.Delay(150, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("Der Zwischenprompt wurde nicht durable als zugestellt abgeschlossen.");
    }

    private async Task WaitForUserPromptStatusAsync(Guid projectId, string promptText, ProjectOrchestrationUserPromptStatus status)
    {
        var deadline = DateTime.UtcNow + Medium;
        while (DateTime.UtcNow < deadline)
        {
            await using var db = OpenTestDbContext();
            if (await db.ProjectOrchestrationUserPrompts.AnyAsync(x => x.ProjectId == projectId
                    && x.PromptText == promptText
                    && x.Status == status,
                    TestContext.Current.CancellationToken))
                return;
            await Task.Delay(150, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException($"Der Zwischenprompt erreichte den durable Zustand {status} nicht rechtzeitig.");
    }

    private static async Task WaitForFileTextAsync(string path, string expected, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? Medium);
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(path))
            {
                try
                {
                    if ((await File.ReadAllTextAsync(path)).Contains(expected, StringComparison.Ordinal))
                        return;
                }
                catch (IOException)
                {
                    // Append-only-Datei des Test-Agenten: nächster Poll liest erneut.
                }
            }
            await Task.Delay(150);
        }

        throw new TimeoutException($"Die Orchestrierungs-Aufzeichnung enthielt '{expected}' nicht rechtzeitig.");
    }

    private static void ClickButton(Window mainWindow, string automationName)
        => WaitForElement(mainWindow, cf => cf.ByName(automationName), Short).AsButton().ClickInForeground();

    private static string ReadElementText(Window mainWindow, string automationName)
    {
        var element = WaitForElement(mainWindow, cf => cf.ByAutomationId(automationName), Short);
        return element.AsLabel().Text;
    }

    private static string WaitForTextValue(Window mainWindow, string automationName, string expected)
    {
        var deadline = DateTime.UtcNow + Medium;
        var text = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            text = ReadElementText(mainWindow, automationName);
            if (text.Contains(expected, StringComparison.Ordinal))
                return text;
            Thread.Sleep(150);
        }

        throw new TimeoutException($"'{automationName}' enthielt '{expected}' nicht rechtzeitig. Zuletzt: {text}");
    }


    /// <summary>Liest alle im Projektchat sichtbaren Text- und Edit-Nachkommen. Der Chat verwendet
    /// bewusst dieselbe ItemsControl-/TextBox-Struktur wie der Aufgaben-Chat statt einer ListBox.</summary>
    private static string ReadChatText(Window mainWindow)
    {
        var chat = WaitForElement(mainWindow, cf => cf.ByAutomationId("AcpEntriesList"), Short);
        var texts = chat.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Text))
            .Select(x => x.Name)
            .Concat(chat.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Edit))
                .Select(x => x.Name))
            .Where(x => !string.IsNullOrWhiteSpace(x));
        return string.Join("\n---\n", texts);
    }

    private static string WaitForChatTextAsync(Window mainWindow, string expected)
    {
        var deadline = DateTime.UtcNow + Medium;
        var text = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            text = ReadChatText(mainWindow);
            if (text.Contains(expected, StringComparison.Ordinal))
                return text;
            Thread.Sleep(180);
        }

        throw new TimeoutException($"Der Projektchat enthielt '{expected}' nicht rechtzeitig. Zuletzt: {text}");
    }


    private static string WaitForTextBoxValue(Window mainWindow, string automationId, string expected)
    {
        var deadline = DateTime.UtcNow + Medium;
        var text = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            text = WaitForElement(mainWindow, cf => cf.ByAutomationId(automationId), Short).AsTextBox().Text;
            if (text.Contains(expected, StringComparison.Ordinal))
                return text;
            Thread.Sleep(150);
        }

        throw new TimeoutException($"'{automationId}' enthielt '{expected}' nicht rechtzeitig. Zuletzt: {text}");
    }

    private static string ReadListText(Window mainWindow, string automationName)
    {
        var list = WaitForElement(mainWindow, cf => cf.ByName(automationName), Short).AsListBox();
        return string.Join("\n---\n", list.Items.Select(ReadItemText));
    }

    /// <summary>Liest den vollständigen sichtbaren Text eines Listeneintrags. Die Einträge
    /// sind komponierte visuelle Bäume (Badge, Kopfzeile, umbrechender Beitragstext); der
    /// aggregierte UIA-Name des Eintrags enthält dann nur einen Ausschnitt. Die Abnahme liest
    /// deshalb alle enthaltenen Textelemente — sie prüft denselben sichtbaren Inhalt, den die
    /// Anwenderin tatsächlich sieht.</summary>
    private static string ReadItemText(ListBoxItem item)
    {
        var texts = item.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Text))
            .Select(x => x.Name)
            .Concat(item.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Edit))
                .Select(x => string.IsNullOrWhiteSpace(x.Name) ? x.AsTextBox().Text : x.Name))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToList();
        return texts.Count == 0 ? item.Text : string.Join("\n", texts);
    }

    private static string WaitForListTextAsync(Window mainWindow, string automationName, string expected, string? absent = null)
    {
        var deadline = DateTime.UtcNow + Medium;
        var text = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            text = ReadListText(mainWindow, automationName);
            if (text.Contains(expected, StringComparison.Ordinal)
                && (absent is null || !text.Contains(absent, StringComparison.Ordinal)))
                return text;
            Thread.Sleep(180);
        }

        throw new TimeoutException($"'{automationName}' enthielt '{expected}' nicht rechtzeitig. Zuletzt: {text}");
    }
    /// <summary>Scrollt den Projekt-Detailbereich in kleinen, benutzerentsprechenden Schritten,
    /// bis ein Element vollständig im sichtbaren Fensterausschnitt liegt. Damit prüft die
    /// geometrische Abnahme denselben sichtbaren Zustand, den ein Anwender nach dem Scrollen sieht,
    /// statt scrollbare Inhalte fälschlich als Überlauf zu werten.</summary>
    private void ScrollElementIntoWindow(Window mainWindow, AutomationElement element)
    {
        var scrollViewer = WaitForElement(mainWindow, cf => cf.ByAutomationId("ProjectDetailScrollViewer"), Medium);
        var scrollPattern = scrollViewer.Patterns.Scroll.Pattern;
        for (var attempt = 0; attempt < 24; attempt++)
        {
            var bounds = element.BoundingRectangle;
            var windowBounds = mainWindow.BoundingRectangle;
            if (bounds.Top >= windowBounds.Top && bounds.Bottom <= windowBounds.Bottom)
                return;

            scrollPattern.Scroll(
                FlaUI.Core.Definitions.ScrollAmount.NoAmount,
                bounds.Bottom > windowBounds.Bottom
                    ? FlaUI.Core.Definitions.ScrollAmount.SmallIncrement
                    : FlaUI.Core.Definitions.ScrollAmount.SmallDecrement);
            Thread.Sleep(150);
        }
    }

}
