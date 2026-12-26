using System.Text.Json;
using FlaUI.Core.AutomationElements;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Services;
using Softwareschmiede.Tests.E2E.Views;
using Xunit;

namespace Softwareschmiede.Tests.E2E;

/// <summary>Konsolidierte FlaUI-Abnahme von Schritt 17: Eine über den echten internen MCP-Server
/// orchestriert erzeugte Aufgabe erscheint in der zentralen aktiven Aufgabenliste und der
/// projektinternen Liste, ist aus beiden öffnenbar, bleibt dedupliziert und nimmt Orchestrierer-
/// <c>send_prompt</c>-Eingaben in derselben Session entgegen. Die ACP-Chat-Sichtbarkeit und die
/// unveränderte Aufgabenbedienung (eigene Prompts, Berechtigungen, kein Warteschlangen-UI) wird im
/// zweiten konsolidierten Szenario gegen den ACP-Testserver nachgewiesen. Beide Szenarien nutzen
/// den echten MCP-JSON-RPC-Weg über die test-only Zugangsnaht des Aufzeichnungs-Backends.</summary>
[Trait("Category", "E2E")]
[Trait("Scenario", "OrchestratedTaskList")]
[OsInterface]
[Collection("E2E")]
public sealed class OrchestratedTaskListE2ETests(ITestOutputHelper output) : WpfTestBase
{
    /// <summary>Szenario A (SCM-Fixture-Modus): echte MCP-Aufgabenerzeugung via start_issue_task,
    /// Sichtbarkeit und Öffnen in beiden Aufgabenlisten, send_prompt-Zustellung mit echter
    /// Bestätigungsschranke sowie sourceKey-Dedupe ohne Duplikat.</summary>
    [Fact]
    public async Task OrchestratedTaskList_McpCreationDedupeAndControl_E2E()
    {
        SkipWhenWpfE2ENotAvailable();

        var fixture = new ScmE2EFixture();
        await fixture.InitializeAsync();
        output.WriteLine("SCM fixture and evidence: " + fixture.Configuration.TestRoot);
        var recordingPath = Path.Combine(fixture.Configuration.TestRoot, "orchestration.log");
        var accessPath = recordingPath + ".mcp-access.json";

        // Orchestrierungs-Fixture im bereits gemigrierten Fixture-Bestand: Das Projekt "SCM E2E"
        // wird regelwerkgesteuert und smart orchestriert; ein vorgehaltenes Ereignis sorgt für die
        // Session-Etablierung des Orchestrierungshosts (und damit für die MCP-Zugangsnaht).
        await using (var seedDb = fixture.OpenDatabase())
        {
            var project = await seedDb.Projects.SingleAsync(x => x.Name == "SCM E2E", TestContext.Current.CancellationToken);
            project.OrchestrationPrompt = "PROJEKTPROMPT-E2E-SCHRITT17";
            project.SmartOrchestrationEnabled = true;
            seedDb.OrchestrationPrompts.Add(new OrchestrationPrompt
            {
                Key = OrchestrationPrompt.GlobalKey,
                PromptText = "GLOBALPROMPT-E2E",
            });
            UpsertSetting(seedDb, AppSettingService.ScmProcessingModeKey, "1");
            // Der Orchestrierer-Startpfad nutzt die produktive Plugin-Kette Aufgabe → Projekt →
            // globaler Default; das SCM-Fixture setzt den globalen Default bewusst auf null,
            // deshalb wird er hier für den Erzeugungsnachweis auf den einzigen Fixture-Plugin gesetzt.
            UpsertSetting(seedDb, AppSettingService.DefaultAiPluginKey, "Softwareschmiede.KiSimulator");
            seedDb.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
            {
                ProjectId = project.Id,
                LocalSequence = 1,
                EventKey = "e2e-event-seed",
                EventType = "issues.opened",
                Kind = "issueOpened",
                NormalizedPayload = "{\"eventKey\":\"e2e-event-seed\"}",
                OccurredUtc = DateTimeOffset.UtcNow,
                IngestedUtc = DateTimeOffset.UtcNow,
            });
            await seedDb.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var environment = new Dictionary<string, string?>(fixture.EnvironmentVariables())
        {
            ["SOFTWARESCHMIEDE_TEST_ORCHESTRATION_LOG"] = recordingPath,
        };
        var window = WaitOnRealMainwindow(LaunchApp(false, environment));
        try
        {
            using var mcp = await McpOrchestratorClient.WaitForAccessAsync(accessPath, Long, TestContext.Current.CancellationToken);
            await mcp.InitializeAsync(TestContext.Current.CancellationToken);

            // Echte Aufgabenerzeugung über den Orchestrierer-Werkzeugweg: Issue 42 hat im Fixture
            // keine vorbestehende Aufgabe; der Simulator liefert es als generisches Provider-Issue.
            // Die Repository-Knotenkennung wird vertragsgemäß über die akzeptierten Aliasformen
            // aufgelöst — der erste akzeptierte Kandidat gilt (NodeId, numerische ID oder FullName).
            JsonDocument? started = null;
            string? usedRepositoryNodeId = null;
            foreach (var candidate in new[] { "REPO", "scm-owner/scm-e2e", "424242" })
            {
                var attempt = await mcp.CallToolAsync("start_issue_task", new Dictionary<string, object?>
                {
                    ["requestId"] = "e2e-start42-" + candidate.GetHashCode().ToString("x8") + Guid.NewGuid().ToString("N")[..8],
                    ["repositoryNodeId"] = candidate,
                    ["issueNumber"] = 42,
                }, TestContext.Current.CancellationToken);
                if (McpToolResult.Ok(attempt))
                {
                    started = attempt;
                    usedRepositoryNodeId = candidate;
                    break;
                }

                Assert.Equal("NOT_FOUND", McpToolResult.ErrorCode(attempt));
                attempt.Dispose();
            }

            Assert.NotNull(started);
            output.WriteLine("repositoryNodeId-Kandidat: " + usedRepositoryNodeId);
            var startResult = McpToolResult.Result(started!);
            Assert.True(startResult.GetProperty("created").GetBoolean(), "die erste Anlage muss created:true melden");
            Assert.False(startResult.GetProperty("deduplicated").GetBoolean());
            Assert.True(startResult.GetProperty("started").GetBoolean());
            var workItemId = Guid.Parse(startResult.GetProperty("workItemId").GetString()!);

            // Die erzeugte Aufgabe ist ein reguläres WorkItem desselben Projekts im Status Gestartet.
            string title;
            await using (var verifyDb = fixture.OpenDatabase())
            {
                var workItem = await verifyDb.WorkItems.SingleAsync(x => x.Id == workItemId, TestContext.Current.CancellationToken);
                Assert.Equal(WorkItemStatus.Started, workItem.Status);
                Assert.Equal((await verifyDb.Projects.SingleAsync(x => x.Name == "SCM E2E", TestContext.Current.CancellationToken)).Id, workItem.ProjectId);
                title = workItem.Title;
                var issueReference = await verifyDb.IssueReferences.SingleOrDefaultAsync(x => x.WorkItemId == workItemId, TestContext.Current.CancellationToken);
                Assert.NotNull(issueReference);
                Assert.False(string.IsNullOrWhiteSpace(issueReference!.SourceKey));
            }
            output.WriteLine("Orchestrierte Aufgabe: " + title);

            // Zentrale aktive Aufgabenliste: Die orchestrierte Aufgabe erscheint wie eine klassische
            // in der Seitenleiste und ist von dort aufrufbar.
            NavigateToProjectsWithSidebar(window);
            CaptureEvidence(window, "schritt17-a-00-vor-sidebar.png");
            var sidebarEntry = WaitForElement(
                WaitForElement(window, cf => cf.ByAutomationId("ActiveWorkItemsListMenu"), Medium),
                cf => cf.ByName($"WorkItemNavigate:{title}"), Long);
            CaptureEvidence(window, "schritt17-a-01-zentrale-liste.png");
            sidebarEntry.AsButton().ClickInForeground();
            var taskDetail = new TaskDetailView(window);
            // IsVisible ist für gestartete Aufgaben nicht verwendbar (es prüft auf das EditTitle-
            // Textfeld, das nur bei ungestarteten Aufgaben existiert) — der Nachweis erfolgt über
            // das Info-Panel der geöffneten Aufgabe (etabliertes Muster aus E2E_TaskSwitchViaMenu).
            taskDetail.WaitForCliRunning();
            taskDetail.SwitchPanel("InfoCliToggle");
            taskDetail.WaitForText(title);
            CaptureEvidence(window, "schritt17-a-02-detail-aus-zentraler-liste.png");
            taskDetail.GoBack();

            // Projektinterne Aufgabenliste: dieselbe Aufgabe, ebenfalls aufrufbar.
            NavigateToProjects(window);
            OpenProject(window, "SCM E2E");
            var projectDetail = new ProjectDetailView(window);
            // Die Orchestrierungs-Kachel (mit Projektchat) schiebt die Aufgaben-Kachel bei aktiver
            // Orchestrierung unterhalb des sichtbaren Bereichs — erst an das Ende scrollen, damit
            // die virtualisierte OpenWorkItemsList ihre Elemente realisiert.
            var projectScroller = WaitForElement(window, cf => cf.ByAutomationId("ProjectDetailScrollViewer"), Medium);
            if (projectScroller.Patterns.Scroll.IsSupported)
                projectScroller.Patterns.Scroll.Pattern.SetScrollPercent(-1, 100);
            projectDetail.WaitForTask(title);
            CaptureEvidence(window, "schritt17-a-03-projektliste.png");
            taskDetail = projectDetail.OpenTask(title);
            taskDetail.WaitForCliRunning();
            taskDetail.SwitchPanel("InfoCliToggle");
            taskDetail.WaitForText(title);
            CaptureEvidence(window, "schritt17-a-04-detail-aus-projektliste.png");

            // Orchestrierer-send_prompt über denselben echten MCP-Weg in dieselbe laufende Session:
            // vertragsgemäß einmalige Bestätigungsschranke, dann bestätigte Zustellung (delivered).
            var promptText = "ORCH-PROMPT-E2E-" + Guid.NewGuid().ToString("N")[..8];
            var promptArguments = new Dictionary<string, object?>
            {
                ["requestId"] = "e2e-prompt42-" + Guid.NewGuid().ToString("N")[..12],
                ["workItemId"] = workItemId.ToString("N"),
                ["promptText"] = promptText,
            };
            using (var unconfirmed = await mcp.CallToolAsync("send_prompt", promptArguments, TestContext.Current.CancellationToken))
            {
                Assert.False(McpToolResult.Ok(unconfirmed), "send_prompt ohne Bestätigung muss die Schranke auslösen");
                Assert.Equal("CONFIRMATION_REQUIRED", McpToolResult.ErrorCode(unconfirmed));
                var confirmationId = McpToolResult.ConfirmationId(unconfirmed);
                Assert.False(string.IsNullOrWhiteSpace(confirmationId));
                promptArguments["requestId"] = "e2e-prompt42-confirm-" + Guid.NewGuid().ToString("N")[..12];
                promptArguments["confirm"] = true;
                promptArguments["confirmationId"] = confirmationId;
            }
            using (var delivered = await mcp.CallToolAsync("send_prompt", promptArguments, TestContext.Current.CancellationToken))
            {
                Assert.True(McpToolResult.Ok(delivered), "bestätigter send_prompt muss zugestellt werden: " + delivered.RootElement.GetRawText());
                Assert.Equal("delivered", McpToolResult.Result(delivered).GetProperty("state").GetString());
            }

            // sourceKey-Dedupe unverändert: erneuter start_issue_task desselben Issues mit neuer
            // requestId erzeugt kein Duplikat. Vertragsgemäß (OrchestrationMcpToolServiceTests.
            // StartIssueTask_ExecutionAlreadyRunning_ReturnsAlreadyActiveError) meldet der Aufruf
            // bei laufender Ausführung der wiederverwendeten Aufgabe den stabilen Fehlercode
            // ALREADY_ACTIVE mit der bestehenden workItemId — der deduplicated:true-Erfolgspfad
            // gilt für die nicht laufende Wiederverwendung und ist einzeln unit-getestet.
            using (var repeated = await mcp.CallToolAsync("start_issue_task", new Dictionary<string, object?>
            {
                ["requestId"] = "e2e-start42-repeat-" + Guid.NewGuid().ToString("N")[..12],
                ["repositoryNodeId"] = usedRepositoryNodeId!,
                ["issueNumber"] = 42,
            }, TestContext.Current.CancellationToken))
            {
                Assert.False(McpToolResult.Ok(repeated), "die zweite Anlage bei laufender Aufgabe muss ALREADY_ACTIVE melden: " + repeated.RootElement.GetRawText());
                Assert.Equal("ALREADY_ACTIVE", McpToolResult.ErrorCode(repeated));
                var details = repeated.RootElement.GetProperty("error").GetProperty("details");
                Assert.Equal(workItemId.ToString("N"), details.GetProperty("workItemId").GetString());
            }
            await using (var verifyDb = fixture.OpenDatabase())
            {
                var duplicateCount = await verifyDb.IssueReferences
                    .CountAsync(x => x.IssueNumber == 42, TestContext.Current.CancellationToken);
                Assert.Equal(1, duplicateCount);
            }

            // Keine separate Orchestrierungsliste und keine Doppelanzeige: In der Projektliste bleibt
            // genau ein Eintrag mit dem Aufgabentitel; ein Techniklisten-Element existiert nicht.
            taskDetail.GoBack();
            NavigateToProjects(window);
            OpenProject(window, "SCM E2E");
            var finalScroller = WaitForElement(window, cf => cf.ByAutomationId("ProjectDetailScrollViewer"), Medium);
            if (finalScroller.Patterns.Scroll.IsSupported)
                finalScroller.Patterns.Scroll.Pattern.SetScrollPercent(-1, 100);
            var listItems = window.FindAllDescendants(cf => cf.ByName(title).And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem)));
            Assert.Single(listItems);
            Assert.Null(window.FindFirstDescendant(cf => cf.ByAutomationId("OrchestrationWorkItemsList")));
            CaptureEvidence(window, "schritt17-a-05-projektliste-nach-dedupe.png");
            output.WriteLine("Szenario A bestanden: Erzeugung, beide Listen, Öffnen, send_prompt, Dedupe.");
        }
        finally
        {
            output.WriteLine("Fixture-Verzeichnis (Screenshots/Logs): " + fixture.Configuration.TestRoot);
        }
    }

    /// <summary>Szenario B (ACP-Modus gegen den kontrollierten Testserver): Der Orchestrierer steuert
    /// eine Aufgabe über echte MCP-start_cli/send_prompt-Aufrufe; die Eingaben erscheinen im selben
    /// Aufgabenchat, manuelle Prompts und Berechtigungsinteraktionen bleiben unverändert, und die
    /// Aufgabenansicht zeigt kein Warteschlangen-UI des Projektchats.</summary>
    [Fact]
    public async Task OrchestratedTaskAcp_McpSendPromptChatVisibilityAndEditing_E2E()
    {
        SkipWhenWpfE2ENotAvailable();

        var recordingPath = TestDbPath + ".orchestration.log";
        var accessPath = recordingPath + ".mcp-access.json";
        var environment = new Dictionary<string, string?>
        {
            ["SOFTWARESCHMIEDE_TEST_ORCHESTRATION_LOG"] = recordingPath,
        };

        // ACP-Konfiguration vor dem App-Start über denselben Credential-Schlüssel wie der
        // produktive Einstellungsdialog (Backup/Restore sichert den Maschinenzustand).
        var credentials = new WindowsCredentialStore();
        var originalExecutable = credentials.GetCredential("Softwareschmiede.Devin.ExecutablePath");
        var originalMode = credentials.GetCredential("Softwareschmiede.Devin.SessionMode");
        var serverPath = Path.Combine(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.exe");
        Assert.True(File.Exists(serverPath), "Der ACP-Testserver fehlt im Testausgabeverzeichnis: " + serverPath);
        credentials.SetCredential("Softwareschmiede.Devin.ExecutablePath", serverPath);
        credentials.SetCredential("Softwareschmiede.Devin.SessionMode", "ACP");
        try
        {
            var window = WaitOnRealMainwindow(LaunchApp(true, environment));
            const string projectName = "OrchestratedAcp-Projekt";
            const string taskTitle = "Orchestrierte ACP-Aufgabe";
            SetupProjectWithNewWorkItem(window, "OrchestratedAcp-Repo", projectName);
            var taskDetail = new TaskDetailView(window);
            taskDetail.SetTaskTitle(taskTitle);
            taskDetail.SaveTask();
            taskDetail.WaitForPersisted();

            // Orchestrierungs-Fixture: Projekt regelwerkgesteuert + smart orchestriert, die Aufgabe
            // erhält das Devin-Plugin (ACP-Testserver) zugeordnet; ein vorgehaltenes Ereignis
            // etabliert die Host-Session und damit die MCP-Zugangsnaht.
            Guid projectId;
            Guid workItemId;
            await using (var seedDb = OpenTestDbContext())
            {
                var project = await seedDb.Projects.SingleAsync(x => x.Name == projectName, TestContext.Current.CancellationToken);
                project.OrchestrationPrompt = "PROJEKTPROMPT-E2E-SCHRITT17";
                project.SmartOrchestrationEnabled = true;
                projectId = project.Id;
                if (!await seedDb.OrchestrationPrompts.AnyAsync(x => x.Key == OrchestrationPrompt.GlobalKey, TestContext.Current.CancellationToken))
                {
                    seedDb.OrchestrationPrompts.Add(new OrchestrationPrompt
                    {
                        Key = OrchestrationPrompt.GlobalKey,
                        PromptText = "GLOBALPROMPT-E2E",
                    });
                }

                UpsertSetting(seedDb, AppSettingService.ScmProcessingModeKey, "1");
                var workItem = await seedDb.WorkItems.SingleAsync(x => x.ProjectId == projectId && x.Title == taskTitle, TestContext.Current.CancellationToken);
                workItem.AiPluginPrefix = "Softwareschmiede.Devin";
                workItemId = workItem.Id;
                seedDb.ProjectOrchestrationEvents.Add(new ProjectOrchestrationEvent
                {
                    ProjectId = projectId,
                    LocalSequence = 1,
                    EventKey = "e2e-event-seed-acp",
                    EventType = "issues.opened",
                    Kind = "issueOpened",
                    NormalizedPayload = "{\"eventKey\":\"e2e-event-seed-acp\"}",
                    OccurredUtc = DateTimeOffset.UtcNow,
                    IngestedUtc = DateTimeOffset.UtcNow,
                });
                await seedDb.SaveChangesAsync(TestContext.Current.CancellationToken);
            }

            // Der Orchestrierungshost scannt durable vorgehaltene Arbeit am Anwendungsstart (der
            // periodische Watchdog taktet produktiv nur im 60-Sekunden-Raster): Der kontrollierte
            // Neustart derselben Testdatenbank etabliert die Session deterministisch und schnell.
            window = RestartAppPreservingDatabase();

            using var mcp = await McpOrchestratorClient.WaitForAccessAsync(accessPath, Long, TestContext.Current.CancellationToken);
            await mcp.InitializeAsync(TestContext.Current.CancellationToken);

            // Echte Orchestrierer-Steuerung: start_cli startet die ACP-Session der Aufgabe über den
            // produktiven Orchestrierer-Startpfad (statt des manuellen Start-Buttons).
            using (var startResult = await mcp.CallToolAsync("start_cli", new Dictionary<string, object?>
            {
                ["requestId"] = "e2e-startcli-" + Guid.NewGuid().ToString("N")[..12],
                ["workItemId"] = workItemId.ToString("N"),
            }, TestContext.Current.CancellationToken))
            {
                Assert.True(McpToolResult.Ok(startResult), "start_cli muss die Aufgabe starten: " + startResult.RootElement.GetRawText());
                Assert.Equal("started", McpToolResult.Result(startResult).GetProperty("state").GetString());
            }

            // Orchestrierer-send_prompt mit echter Bestätigungsschranke in dieselbe ACP-Session.
            var orchestratorPrompt = "ORCH-ACP-PROMPT-" + Guid.NewGuid().ToString("N")[..8];
            var promptArguments = new Dictionary<string, object?>
            {
                ["requestId"] = "e2e-acpprompt-" + Guid.NewGuid().ToString("N")[..12],
                ["workItemId"] = workItemId.ToString("N"),
                ["promptText"] = orchestratorPrompt,
            };
            // Die Session braucht nach dem Start einen Moment bis zur Prompt-Annahme; NOT_RUNNING
            // oder eine noch nicht laufende Session wird im Zeitfenster erneut versucht.
            string? confirmationId = null;
            var confirmationDeadline = DateTime.UtcNow + Long;
            while (DateTime.UtcNow < confirmationDeadline && confirmationId is null)
            {
                using var attempt = await mcp.CallToolAsync("send_prompt", new Dictionary<string, object?>(promptArguments), TestContext.Current.CancellationToken);
                if (McpToolResult.ErrorCode(attempt) == "CONFIRMATION_REQUIRED")
                {
                    confirmationId = McpToolResult.ConfirmationId(attempt);
                }
                else
                {
                    Assert.False(McpToolResult.Ok(attempt), "send_prompt ohne Bestätigung muss die Schranke auslösen: " + attempt.RootElement.GetRawText());
                    await Task.Delay(500, TestContext.Current.CancellationToken);
                }
            }
            Assert.NotNull(confirmationId);
            // Vertragsgemäß läuft die bestätigte Ausführung unter einer neuen requestId: Die
            // idempotente Anforderung der ersten, unbestätigten Anfrage ist verbraucht, und die
            // Bestätigung selbst wird über confirmationId + Nutzlast-Hash (ohne confirm-Felder)
            // an die ursprüngliche Aktion gebunden.
            promptArguments["requestId"] = "e2e-acpprompt-confirm-" + Guid.NewGuid().ToString("N")[..12];
            promptArguments["confirm"] = true;
            promptArguments["confirmationId"] = confirmationId;
            using (var delivered = await mcp.CallToolAsync("send_prompt", promptArguments, TestContext.Current.CancellationToken))
            {
                Assert.True(McpToolResult.Ok(delivered), "bestätigter send_prompt muss zugestellt werden: " + delivered.RootElement.GetRawText());
                Assert.Equal("delivered", McpToolResult.Result(delivered).GetProperty("state").GetString());
            }

            // Die Aufgabe erscheint in der zentralen aktiven Liste und wird von dort geöffnet
            // (die Seitenleistenliste zeigt sich in den Arbeitsansichten jenseits des Dashboards).
            NavigateToProjectsWithSidebar(window);
            var menu = new MenuView(window);
            menu.NavigateToTask(taskTitle);
            taskDetail = new TaskDetailView(window);
            taskDetail.WaitForCliRunning();
            taskDetail.SwitchPanel("CliViewButton");
            taskDetail.WaitForAcpSessionPanel();

            // Kriterium 3: Der Orchestrierer-Prompt erscheint als Benutzernachricht im selben
            // Aufgabenchat (lokales Echo der Session) — keine separate oder versteckte Technikansicht.
            taskDetail.WaitForAcpEntryText(orchestratorPrompt);
            CaptureEvidence(window, "schritt17-b-01-orchestrierer-prompt-im-chat.png");

            // Schritt-14/15-Seiteneffekt-Prüfung: Die Aufgabenansicht hat leeres PreInputContent —
            // keine Warteschlangen-UI des Projektchats.
            Assert.Null(window.FindFirstDescendant(cf => cf.ByAutomationId("OrchestrationQueueList")));
            Assert.Null(window.FindFirstDescendant(cf => cf.ByAutomationId("OrchestrationQueueTitle")));

            // Kriterium 2: Eigene Prompts können weiterhin eingegeben werden; die
            // Berechtigungsinteraktion erscheint unverändert und ist beantwortbar.
            var manualPrompt = "MANUAL-ACP-PROMPT-" + Guid.NewGuid().ToString("N")[..8];
            taskDetail.SendAcpPrompt(manualPrompt);
            taskDetail.WaitForAcpEntryText(manualPrompt);
            taskDetail.WaitForAcpPermissionCard();
            CaptureEvidence(window, "schritt17-b-02-permission-karte.png");
            taskDetail.AnswerAcpPermission("Einmal erlauben");
            taskDetail.WaitForAcpEntryText($"ACP_TEST_DONE: {manualPrompt}");
            CaptureEvidence(window, "schritt17-b-03-manueller-prompt-abgeschlossen.png");
            output.WriteLine("Szenario B bestanden: start_cli/send_prompt-Chat-Sichtbarkeit, manuelle Bedienung, Permissions, kein Queue-UI.");
        }
        finally
        {
            if (originalExecutable is null) credentials.DeleteCredential("Softwareschmiede.Devin.ExecutablePath");
            else credentials.SetCredential("Softwareschmiede.Devin.ExecutablePath", originalExecutable);
            if (originalMode is null) credentials.DeleteCredential("Softwareschmiede.Devin.SessionMode");
            else credentials.SetCredential("Softwareschmiede.Devin.SessionMode", originalMode);
        }
    }

    /// <summary>
    /// Navigiert robust zur Projektliste, bis die Seitenleisten-Aufgabenliste sichtbar ist.
    /// Die Liste zeigt sich nur in den Arbeitsansichten jenseits des Dashboards, und ein einzelner
    /// ClickInForeground kann verloren gehen (z. B. wenn ein fremdes Vordergrund-Fenster wie ein
    /// Windows-Firewall-Dialog die Maus interzeptiert) — daher wie in NavigateToSettings mit
    /// wiederholtem Klick bis zum Zielzustand. Die Navigation ist standardmäßig ausgeklappt;
    /// MenuView.EnsureNavigationExpanded ist hier kontraproduktiv, weil der Modus-Umschalter
    /// auf dem Dashboard generell verborgen ist und der Helfer dann die Navigation einklappt.
    /// </summary>
    private void NavigateToProjectsWithSidebar(Window window)
    {
        var deadline = DateTime.UtcNow + Long;
        while (DateTime.UtcNow < deadline)
        {
            NavigateToProjects(window);
            if (window.FindFirstDescendant(cf => cf.ByAutomationId("ActiveWorkItemsListMenu")) is not null)
            {
                return;
            }

            Thread.Sleep(500);
        }

        WaitForElement(window, cf => cf.ByAutomationId("ActiveWorkItemsListMenu"), Short);
    }

    private static void UpsertSetting(Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext db, string key, string value)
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
}
