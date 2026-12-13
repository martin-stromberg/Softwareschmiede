using FlaUI.Core.AutomationElements;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Tests.E2E;

/// <summary>Konsolidierte FlaUI-Abnahme des projektbezogenen Orchestrierungsbereichs:
/// modusabhängige Sichtbarkeit, Session-Verlauf und Status, asynchroner Zwischenprompt,
/// projektbezogener Prompt mit 64-KiB-Ablehnung und Reset, manuelle Pause mit Bündelung sowie
/// filterbare Audit-Einsicht. Alle Szenarien nutzen denselben App-Lebenszyklus, damit die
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

            var projectId = await SeedOrchestrationFixtureAsync(projectName);

            // Der Neustart simuliert zugleich die Wiederherstellung durable vorgehaltener Arbeit.
            // Das explizit instrumentierte Backend startet keinen externen Agentenprozess.
            mainWindow = RestartAppPreservingDatabase();
            await WaitForFileTextAsync(recordingPath, "e2e-event-initial");
            NavigateToProjects(mainWindow);
            OpenProject(mainWindow, projectName);

            var section = WaitForElement(mainWindow, cf => cf.ByName("OrchestrationSection"), Medium);
            AssertWithinWindow(mainWindow, section, "Orchestrierungsbereich im smarten Modus");
            Assert.Equal("Aktiv", WaitForTextValue(mainWindow, "OrchestrationStatus", "Aktiv"));
            Assert.Contains("e2e-", ReadElementText(mainWindow, "OrchestrationSessionId"), StringComparison.Ordinal);
            Assert.Contains("vorgehaltene Ereignisse", ReadElementText(mainWindow, "OrchestrationActivity"), StringComparison.Ordinal);
            Assert.Contains("Test-Agent", WaitForListTextAsync(mainWindow, "OrchestrationTranscript", "Test-Agent"), StringComparison.Ordinal);
            Assert.Contains("e2e-event-initial", ReadListText(mainWindow, "OrchestrationTranscript"), StringComparison.Ordinal);
            var recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            Assert.Contains("PROJEKTPROMPT-E2E", recording, StringComparison.Ordinal);
            Assert.Contains("keinen menschlichen Gesprächspartner", recording, StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-02-session-history.png");

            // Zwischenprompt: durable FIFO-Annahme über die UI, asynchrone Zustellung an denselben
            // aufzeichnenden Agenten und anschließend sichtbarer Anwender-/Agentenverlauf.
            var userPrompt = "ZWISCHENPROMPT-E2E-" + Guid.NewGuid().ToString("N")[..6];
            WaitForElement(mainWindow, cf => cf.ByName("IntermediatePromptInput"), Short).AsTextBox().Text = userPrompt;
            WaitForElement(mainWindow, cf => cf.ByName("SendIntermediatePrompt"), Short).AsButton().ClickInForeground();
            await WaitForFileTextAsync(recordingPath, userPrompt);
            await WaitForUserPromptCompletedAsync(projectId, userPrompt);
            recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            Assert.Contains("Stelle keine Rückfragen", recording, StringComparison.Ordinal);
            Assert.True(recording.IndexOf("e2e-event-initial", StringComparison.Ordinal) < recording.IndexOf(userPrompt, StringComparison.Ordinal),
                "Der Zwischenprompt wird erst nach dem initialen Ereignis-Turn zugestellt.");
            ClickButton(mainWindow, "RefreshOrchestration");
            Assert.Contains(userPrompt, WaitForListTextAsync(mainWindow, "OrchestrationTranscript", userPrompt), StringComparison.Ordinal);
            Assert.Contains("zugestellt", WaitForListTextAsync(mainWindow, "IntermediatePromptList", "zugestellt"), StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-03-intermediate-prompt.png");

            // Größenablehnung am Zwischenprompt selbst: Überschreitung der 64-KiB-Grenze wird
            // verständlich abgelehnt, es entsteht kein (trunkierter) Warteschlangeneintrag.
            var oversizedUserPrompt = new string('x', OrchestrationPromptValidator.MaximumUtf8Bytes + 1);
            WaitForElement(mainWindow, cf => cf.ByName("IntermediatePromptInput"), Short).AsTextBox().Text = oversizedUserPrompt;
            ClickButton(mainWindow, "SendIntermediatePrompt");
            Assert.Contains("64 KiB", WaitForTextValue(mainWindow, "OrchestrationOperationMessage", "64 KiB"), StringComparison.Ordinal);
            await using (var verifyDb = OpenTestDbContext())
            {
                var promptCount = await verifyDb.ProjectOrchestrationUserPrompts.CountAsync(x => x.ProjectId == projectId, TestContext.Current.CancellationToken);
                Assert.Equal(1, promptCount);
                Assert.False(await verifyDb.ProjectOrchestrationUserPrompts.AnyAsync(
                    x => x.ProjectId == projectId && x.PromptText == oversizedUserPrompt, TestContext.Current.CancellationToken),
                    "die Ablehnung nimmt den übergroßen Zwischenprompt nicht (trunkiert) durable auf");
            }

            // Das Eingabefeld wird für die Folgeschritte wieder geleert; die Ablehnung hat den Text nicht verworfen.
            WaitForElement(mainWindow, cf => cf.ByName("IntermediatePromptInput"), Short).AsTextBox().Text = string.Empty;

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
            CaptureEvidence(mainWindow, "orch-05-paused.png");

            ClickButton(mainWindow, "ToggleOrchestrationPause");
            await WaitForFileTextAsync(recordingPath, "e2e-event-pause-a");
            recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            var pauseA = recording.IndexOf("e2e-event-pause-a", StringComparison.Ordinal);
            var pauseB = recording.IndexOf("e2e-event-pause-b", StringComparison.Ordinal);
            Assert.True(pauseA >= 0 && pauseB > pauseA, "beide vorgehaltenen Ereignisse werden nach dem Pausenende gebündelt zugestellt");
            var batchStart = recording.LastIndexOf("--- prompt begin", pauseA, StringComparison.Ordinal);
            var batchEnd = recording.IndexOf("--- prompt end", pauseA, StringComparison.Ordinal);
            Assert.True(batchStart >= 0 && pauseB < batchEnd, "beide Pausenereignisse liegen in einem gemeinsamen Batch-Prompt");
            ClickButton(mainWindow, "RefreshOrchestration");
            Assert.Contains("e2e-event-pause-a", WaitForListTextAsync(mainWindow, "OrchestrationTranscript", "e2e-event-pause-a"), StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-06-resumed-batch.png");

            // Audit: chronologische Sicht mit Repository-/Batch-Korrelation und wirksamer Freitextfilter.
            Assert.Contains("audit-tool-alpha", WaitForListTextAsync(mainWindow, "OrchestrationAuditList", "audit-tool-alpha"), StringComparison.Ordinal);
            Assert.Contains("audit-tool-beta", ReadListText(mainWindow, "OrchestrationAuditList"), StringComparison.Ordinal);
            WaitForElement(mainWindow, cf => cf.ByName("OrchestrationAuditFilter"), Short).AsTextBox().Text = "audit-tool-alpha";
            ClickButton(mainWindow, "ApplyOrchestrationAuditFilter");
            var filteredAudit = WaitForListTextAsync(mainWindow, "OrchestrationAuditList", "audit-tool-alpha");
            Assert.Contains("audit-tool-alpha", filteredAudit, StringComparison.Ordinal);
            Assert.DoesNotContain("audit-tool-beta", filteredAudit, StringComparison.Ordinal);
            Assert.Contains("e2e/repo", filteredAudit, StringComparison.Ordinal);
            Assert.Contains("Batch", filteredAudit, StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "orch-07-audit-filter.png");
        }
        finally
        {
            FlaUiApp.Close();
        }
    }

    private async Task<Guid> SeedOrchestrationFixtureAsync(string projectName)
    {
        await using var db = OpenTestDbContext();
        var project = await db.Projects.SingleAsync(x => x.Name == projectName, TestContext.Current.CancellationToken);
        project.OrchestrationPrompt = "PROJEKTPROMPT-E2E";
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
            NormalizedPayload = "{\"eventKey\":\"" + eventKey + "\"}",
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

    private static async Task WaitForFileTextAsync(string path, string expected)
    {
        var deadline = DateTime.UtcNow + Medium;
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

    private static string ReadListText(Window mainWindow, string automationName)
    {
        var list = WaitForElement(mainWindow, cf => cf.ByName(automationName), Short).AsListBox();
        return string.Join("\n---\n", list.Items.Select(x => x.Text));
    }

    private static string WaitForListTextAsync(Window mainWindow, string automationName, string expected)
    {
        var deadline = DateTime.UtcNow + Medium;
        var text = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            text = ReadListText(mainWindow, automationName);
            if (text.Contains(expected, StringComparison.Ordinal))
                return text;
            Thread.Sleep(180);
        }

        throw new TimeoutException($"'{automationName}' enthielt '{expected}' nicht rechtzeitig. Zuletzt: {text}");
    }
}
