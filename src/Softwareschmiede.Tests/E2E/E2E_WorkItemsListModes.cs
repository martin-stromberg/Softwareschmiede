using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Patterns;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Tests.E2E.Views;
using Softwareschmiede.Tests.E2E.Views.Dialogs;

namespace Softwareschmiede.Tests.E2E;

/// <summary>
/// Konsolidierter E2E-Test für die kompakte Aufgabenliste (Issue 288): dreizeilige Kachel mit
/// Symbolen und Auftragsart-Badge (nur Symbol), vollflächiger Kachelklick,
/// verschachtelter To-do-Button ohne Navigation, Moduswechsel (Datum/Repository/KI/Art)
/// in Seitenleiste und Dashboard inkl. Fallback-Gruppen, Persistenz beider
/// AppEinstellung-Schlüssel und Wiederherstellung nach App-Neustart. Ergänzt um die
/// Clipping-/Sichtbarkeits-Abnahme des OpenTodos-Buttons (Issue 516) und die
/// Sichtbarkeit der Liste bei ein-/ausgeklappter Seitenleiste. Ergänzt um die
/// zeitstempelgeführte Aktivitätssortierung des Datums-Modus (Issue 560, Schritt 4):
/// sichtbare Reihenfolge nach letzter fachlicher Chat-Aktivität, Stabilität bei
/// Statuswechsel läuft/wartet und CLI-Prozessende sowie Sprung an die Spitze nur bei
/// neuem fachlichem Prompt.
/// </summary>
public partial class End2EndTest
{
    /// <param name="mainWindow">Das Hauptfenster der Anwendung.</param>
    /// <returns>Das Hauptfenster nach dem appinternen Neustart - der Uebergebene
    /// <paramref name="mainWindow"/> ist danach stale und darf von Folge-Szenarien
    /// nicht mehr verwendet werden.</returns>
    protected async Task<Window> WorkItemsList_CompactTileSymbolAndModeswitch_E2E(Window mainWindow)
    {
        var projectName = $"Modi-Projekt {Guid.NewGuid():N}"[..30];
        var titleWithRepo = $"Modi-Repo-Aufgabe {Guid.NewGuid():N}"[..30];
        var titleWithoutRepo = $"Modi-Frei-Aufgabe {Guid.NewGuid():N}"[..30];
        var runPrefix = $"Lauf-{Guid.NewGuid():N}"[..16];
        var runningTitles = Enumerable.Range(0, 21).Select(i => $"{runPrefix}-{i:00}").ToArray();
        var otherPrefix = $"Bereit-{Guid.NewGuid():N}"[..16];
        var otherTitles = Enumerable.Range(0, 2).Select(i => $"{otherPrefix}-{i}").ToArray();

        NavigateToProjects(mainWindow);
        CreateAndOpenProject(mainWindow, projectName);
        var projectDetail = new ProjectDetailView(mainWindow);
        var taskDetail = projectDetail.CreateTask();
        taskDetail.SetTaskTitle(titleWithRepo);
        taskDetail.SaveTask();
        taskDetail.WaitForPersisted();
        taskDetail.GoBack();

        var projectDetail2 = Assert.IsType<ProjectDetailView>(mainWindow.CurrentView());
        var taskDetail2 = projectDetail2.CreateTask();
        taskDetail2.SetTaskTitle(titleWithoutRepo);
        taskDetail2.SaveTask();
        taskDetail2.WaitForPersisted();
        taskDetail2.GoBack();
        Assert.IsType<ProjectDetailView>(mainWindow.CurrentView());

        Guid workItemWithRepoId;
        Guid workItemWithoutRepoId;
        Guid repoId;
        // Aktivitäts-Zeitlinien-Basis außerhalb des using-Scopes: Die Stabilitäts-/Sprung-Prüfung
        // weiter unten stellt den Ausgangszustand relativ zu dieser Basis wieder her.
        var aktivitaetsBasis = DateTimeOffset.UtcNow;
        await using (var db = OpenTestDbContext())
        {
            var project = await db.Projects.SingleAsync(p => p.Name == projectName);
            var repo = new GitRepository
            {
                Id = Guid.NewGuid(),
                ProjectId = project.Id,
                RepositoryName = "modi-repo",
                RepositoryUrl = "https://example.invalid/modi-repo.git",
                PluginType = "LocalDirectoryPlugin",
                Active = true
            };
            db.GitRepositories.Add(repo);
            repoId = repo.Id;

            // Aktivitäts-Zeitlinie für die zeitstempelgeführte flache Sortierung (Issue 560,
            // Schritt 4): Alle Werte liegen sekundenweit auseinander, damit die erwartete
            // Reihenfolge auch auf Persistenzgenauigkeit (1 ms) eindeutig ist. Die Zeitstempel
            // sind bewusst gegen die Prioritätsstaffel gedreht: Die laufende Repo-Aufgabe trägt
            // die älteste Aktivität (sortiert in der flachen Liste ans Ende), die bereite
            // Aufgabe „Bereit-…-0" die zweitneueste — der sichtbare Beweis, dass im
            // Datums-Modus der Aktivitätszeitstempel vor der Priorität führt.
            var workItemWithRepo = await db.WorkItems.SingleAsync(a => a.Title == titleWithRepo);
            workItemWithRepo.Status = WorkItemStatus.Started;
            workItemWithRepo.ExecutionStatus = WorkItemExecutionStatus.Active;
            workItemWithRepo.ActiveRunId = Guid.NewGuid().ToString("D");
            // Heartbeat bewusst in der Zukunft: Der Lauf gilt damit für die gesamte
            // Testdauer als aktiv und kippt nicht während der Ausführung auf „bereit".
            workItemWithRepo.LastHeartbeatUtc = DateTimeOffset.UtcNow.AddHours(1);
            workItemWithRepo.AiPluginPrefix = "Softwareschmiede.KiSimulator";
            workItemWithRepo.GitRepositoryId = repo.Id;
            workItemWithRepo.LastActivityUtc = aktivitaetsBasis.AddSeconds(-300);
            workItemWithRepoId = workItemWithRepo.Id;

            var workItemWithoutRepo = await db.WorkItems.SingleAsync(a => a.Title == titleWithoutRepo);
            workItemWithoutRepo.Status = WorkItemStatus.Started;
            workItemWithoutRepo.ExecutionStatus = WorkItemExecutionStatus.Active;
            workItemWithoutRepo.Kind = WorkItemKind.Alert;
            // Klärungsbedürftig, aber nur mittlere Aktivität: sortiert zwischen Lauf-00 und Lauf-01,
            // statt als Klärungsfall weit vorne — Priorität wirkt nur bei Zeitstempel-Gleichstand.
            workItemWithoutRepo.LastActivityUtc = aktivitaetsBasis.AddSeconds(-15);
            workItemWithoutRepoId = workItemWithoutRepo.Id;

            // Prioritätsstaffel (Running → NeedsClarification → Other) und die Aufhebung
            // der ehemaligen 20er-Kappung: 21 laufende Aufgaben übersteigen mit der
            // Repo-Aufgabe die alte Grenze; die freie Aufgabe erhält ein klärungsbedürftiges
            // SCM-Ereignis, zwei weitere bleiben ohne Klärung und ohne Lauf in der Stufe „Other".
            var receivedUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            db.ScmIncomingEvents.Add(new ScmIncomingEvent
            {
                EventKey = $"EV-{workItemWithoutRepo.Id:N}",
                WorkItemId = workItemWithoutRepo.Id,
                Status = ScmIncomingEventStatus.VerarbeitungUngeklärt,
                ReceivedUtc = receivedUtc,
                Reason = "Testbefund"
            });
            for (var i = 0; i < runningTitles.Length; i++)
            {
                db.WorkItems.Add(new WorkItem
                {
                    Id = Guid.NewGuid(),
                    Title = runningTitles[i],
                    ProjectId = project.Id,
                    Status = WorkItemStatus.Started,
                    ExecutionStatus = WorkItemExecutionStatus.Active,
                    ActiveRunId = Guid.NewGuid().ToString("D"),
                    LastHeartbeatUtc = DateTimeOffset.UtcNow.AddHours(1),
                    CreatedAt = DateTimeOffset.UtcNow.AddSeconds(-i),
                    // Lauf-00 trägt die neueste Lauf-Aktivität (T-10s), Lauf-20 die älteste (T-210s).
                    LastActivityUtc = aktivitaetsBasis.AddSeconds(-(i + 1) * 10)
                });
            }
            for (var i = 0; i < otherTitles.Length; i++)
            {
                db.WorkItems.Add(new WorkItem
                {
                    Id = Guid.NewGuid(),
                    Title = otherTitles[i],
                    ProjectId = project.Id,
                    Status = WorkItemStatus.Started,
                    ExecutionStatus = WorkItemExecutionStatus.NotStarted,
                    // Bereit-Aufgaben ohne jede Aktivität: Der dokumentierte Fallback ist der
                    // Erstellungszeitpunkt — Bereit-0 (T-5s) sortiert damit vor allen Läufen,
                    // Bereit-1 (T-250s) dahinter.
                    CreatedAt = aktivitaetsBasis.AddSeconds(i == 0 ? -5 : -250)
                });
            }

            db.Todos.Add(new Todo { Id = Guid.NewGuid(), WorkItemId = workItemWithRepo.Id, Description = "Offenes Todo", CreatedAt = DateTimeOffset.UtcNow });
            // Zwei offene Todos auf der freien Aufgabe erzeugen die breiteste
            // OpenTodoLabelText-Variante „2 Todos" (N ≥ 2) für die Clipping-Abnahme.
            db.Todos.Add(new Todo { Id = Guid.NewGuid(), WorkItemId = workItemWithoutRepo.Id, Description = "Offenes Todo 1", CreatedAt = DateTimeOffset.UtcNow });
            db.Todos.Add(new Todo { Id = Guid.NewGuid(), WorkItemId = workItemWithoutRepo.Id, Description = "Offenes Todo 2", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        var menu = new MenuView(mainWindow);
        WaitForElement(
            mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("ActiveWorkItemsListMenu"))!,
            cf => cf.ByName($"WorkItemNavigate:{titleWithRepo}"),
            Long);

        // Kompakte Kachel: KI-Glyph, SCM-Glyph und Status-Glyph lesbar; To-do-Button vorhanden.
        Assert.False(string.IsNullOrWhiteSpace(menu.GetActiveTaskAiPluginSymbol(titleWithRepo)));
        Assert.False(string.IsNullOrWhiteSpace(menu.GetActiveTaskScmPluginSymbol(titleWithRepo)));
        Assert.False(string.IsNullOrWhiteSpace(menu.GetActiveTaskStatusGlyph(titleWithRepo)));
        Assert.Equal("KI Simulator", menu.GetActiveTaskAiPluginName(titleWithRepo));

        // Auftragsart-Badge: nur das Symbol je Kachel (manuell angelegt → "✋",
        // per DB auf Alert gesetzt → "⚠") — der Klartext-Anker existiert nicht mehr
        // (Klartext nur noch per Tooltip/HelpText bzw. ViewModel-Ebene).
        Assert.Equal("✋", menu.GetActiveTaskKindSymbol(titleWithRepo));
        Assert.Equal("⚠", menu.GetActiveTaskKindSymbol(titleWithoutRepo));
        Assert.False(menu.HasActiveTaskKindLabel(titleWithRepo));
        Assert.False(menu.HasActiveTaskKindLabel(titleWithoutRepo));

        // Verschachtelter To-do-Button: öffnet den Dialog, ohne die Kachel-Navigation auszulösen.
        menu.ClickOpenTodosButton(titleWithRepo);
        var todosDialog = new OpenTodosDialogView(mainWindow).ForceShow();
        Assert.False(new TaskDetailView(mainWindow).IsVisible,
            "Der To-do-Klick darf nicht die Kachel-Navigation auslösen.");
        todosDialog.ForceClose(false);

        // Kachelklick navigiert zur Aufgabendetailansicht (kein separater Pfeil-Button nötig).
        var detail = menu.NavigateToTask(titleWithRepo);
        WaitForElement(mainWindow, cf => cf.ByName("Back"), Short);
        detail.GoBack();

        // Moduswechsel Seitenleiste: Repository- und KI-Gruppierung inkl. Fallback-Gruppen.
        // Der Seitenleisten-Abschnitt "Aktive Aufgaben" ist nur auf Nicht-Dashboard-Ansichten
        // sichtbar (IsDashboardVisible) - daher zuerst in die Projektliste wechseln.
        menu.NavigateToProjects();
        menu.EnsureNavigationExpanded();
        menu.SetWorkItemsListsMode("Repository");
        menu.WaitForWorkItemsGroup("modi-repo", Medium);
        menu.WaitForWorkItemsGroup("Ohne Repository", Medium);

        // Clipping-Nachweis an der schmalen Seitenleisten-Kachel: der OpenTodos-Button
        // (hier „1 Todo") muss vollständig innerhalb der Kachel liegen und sichtbar sein —
        // bei Platzmangel bricht die WrapPanel-Symbolzeile auf eine zweite Zeile um.
        // Die Repo-Aufgabe ist das einzige Element der Nicht-Fallback-Gruppe „modi-repo"
        // und steht damit oben in der Liste — ohne Scrollen sichtbar.
        AssertOpenTodosInsideTile(menu.GetWorkItemTile(titleWithRepo), menu.GetOpenTodosButton(titleWithRepo));

        // Aufgehobene 20er-Kappung + Prioritätsstaffel innerhalb einer Gruppe:
        // Die Gruppe „Ohne Repository" enthält 21 laufende, die klärungsbedürftige freie
        // Aufgabe und die beiden bereiten Aufgaben — in genau dieser Staffelreihenfolge.
        var groupOrder = WaitForTileCount(() => menu.GetWorkItemTitlesInGroupOrder("Ohne Repository"),
            runningTitles.Length + 1 + otherTitles.Length);
        Assert.Equal(runningTitles.ToHashSet(), groupOrder.Take(runningTitles.Length).ToHashSet());
        Assert.Equal(titleWithoutRepo, groupOrder[runningTitles.Length]);
        Assert.Equal(otherTitles.ToHashSet(), groupOrder.Skip(runningTitles.Length + 1).ToHashSet());
        CaptureEvidence(mainWindow, "01-seitenleiste-repository-gruppe-staffel.png");

        menu.SetWorkItemsListsMode("AI");
        menu.WaitForWorkItemsGroup("KI Simulator", Medium);
        menu.WaitForWorkItemsGroup("Nicht ausgeführt", Medium);
        // Art-Gruppierung: Klartext-Gruppenköpfe ohne Symbol.
        menu.SetWorkItemsListsMode("Kind");
        menu.WaitForWorkItemsGroup("Manuell", Medium);
        menu.WaitForWorkItemsGroup("Alert", Medium);
        menu.SetWorkItemsListsMode("Date");
        var deadlineFlach = DateTime.UtcNow + Medium;
        while (DateTime.UtcNow < deadlineFlach && menu.GetWorkItemsGroupsNames().Length > 0)
            Thread.Sleep(200);
        Assert.Empty(menu.GetWorkItemsGroupsNames());

        // Flache Liste (Datums-Modus, Issue 560 Schritt 4): 25 Kacheln übersteigen die
        // ehemalige 20er-Kappung sichtbar; die sichtbare Reihenfolge folgt allein dem
        // Aktivitätszeitstempel absteigend — die Prioritätsstaffel wirkt nur noch bei
        // Zeitstempel-Gleichstand. Erwartete exakte Ordnung aus der geseedeten Zeitlinie:
        // Bereit-0 (T-5s) → Lauf-00 (T-10s) → freie Aufgabe (T-15s) → Lauf-01 (T-20s) →
        // Lauf-02..Lauf-20 (T-30s..T-210s) → Bereit-1 (T-250s) → Repo-Aufgabe (T-300s).
        var erwarteteFlachOrder = new[] { otherTitles[0], runningTitles[0], titleWithoutRepo }
            .Concat(runningTitles.Skip(1))
            .Append(otherTitles[1])
            .Append(titleWithRepo)
            .ToArray();
        var flatOrder = WaitForFlatOrder(menu.GetActiveWorkItemTitlesInOrder,
            erwarteteFlachOrder,
            "zeitstempelgeführte Anfangsordnung");
        Assert.Equal(erwarteteFlachOrder, flatOrder);

        // Kein Badge bei unbestimmbarer Auftragsart: die Lauf-Aufgaben werden ohne Kind
        // geseedet (WorkItemKind.Unspecified → KindSymbol = null → Badge ausgeblendet).
        Assert.False(menu.HasActiveTaskKindSymbol(runningTitles[0]));

        // Fußzeilen-Zähler ohne frühere Kappung: 22 laufende Automatisierungen.
        menu.WaitForAutoShutdownRunningCountText("22 laufende Automatisierung(en)", Long);
        CaptureEvidence(mainWindow, "02-seitenleiste-flach-staffel-zaehler.png");

        // Statuswechsel-/Prozessende-Stabilität (Issue 560 Schritt 4, Akzeptanz 2+3):
        // Status flippen (Started↔Waiting), einen CLI-Prozess beenden (Laufdaten zurückgesetzt,
        // LastCliStartUtc technisch verändert) und einem anderen Lauf einen brandneuen
        // CLI-Startzeitpunkt verpassen — nichts davon ist fachliche Aktivität, die sichtbare
        // Reihenfolge muss exakt erhalten bleiben (kein Fallback-Sprung auf das Erstellungsdatum).
        var laufTitelFuerStart = runningTitles[5];
        await using (var db = OpenTestDbContext())
        {
            var frei = await db.WorkItems.SingleAsync(a => a.Title == titleWithoutRepo);
            frei.Status = WorkItemStatus.Waiting;
            var laufFlip = await db.WorkItems.SingleAsync(a => a.Title == runningTitles[3]);
            laufFlip.Status = WorkItemStatus.Waiting;
            var repoAufgabe = await db.WorkItems.SingleAsync(a => a.Title == titleWithRepo);
            repoAufgabe.ExecutionStatus = WorkItemExecutionStatus.NotStarted;
            repoAufgabe.ActiveRunId = null;
            repoAufgabe.LastHeartbeatUtc = null;
            repoAufgabe.LastCliStartUtc = null;
            var laufNeustart = await db.WorkItems.SingleAsync(a => a.Title == laufTitelFuerStart);
            laufNeustart.LastCliStartUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }

        // Zwingender Post-Mutations-Refresh-Nachweis vor der Stabilitätsbehauptung:
        // Der Fußzeilen-Zähler wird in MainWindowViewModel.RefreshActiveWorkItemsAsync aus
        // genau derselben Refresh-Instanz wie die Liste selbst berechnet (RunningAutomationsCount
        // über die frisch neu aufgebaute ActiveWorkItemsList). Die zurückgesetzte Repo-Aufgabe
        // klassifiziert mit ExecutionStatus NotStarted als „Bereit" statt „Läuft"
        // (AiExecutionStatusClassification: ExecutionStatus != Active schlägt vor jeder
        // Heartbeat-/Status-Auswertung durch) — der Zähler kann daher erst auf 21 fallen,
        // nachdem ein echter Refresh die Mutationen aus der Datenbank übernommen hat.
        // Die Status-Flips der übrigen Aufgaben ändern die Zählung dagegen nicht:
        // Bei den laufenden Aufgaben greift weiterhin der aktive Heartbeat vor dem
        // Status-zieht-Wartet-Zweig; die bereite Aufgabe bleibt wegen ExecutionStatus
        // NotStarted in jedem Fall „Bereit".
        menu.WaitForAutoShutdownRunningCountText("21 laufende Automatisierung(en)", Long);

        var stabilOrder = WaitForFlatOrder(menu.GetActiveWorkItemTitlesInOrder,
            erwarteteFlachOrder,
            "unveränderte Ordnung nach Statuswechsel und Prozessende");
        Assert.Equal(erwarteteFlachOrder, stabilOrder);
        CaptureEvidence(mainWindow, "08-flach-statuswechsel-stabil.png");

        // Neue fachliche Aktivität (simulierte bestätigte Prompt-Übergabe an die beendete
        // Repo-Aufgabe, bis dahin letzte Position): Nur sie springt an die Spitze —
        // Antwortausgaben/Statussignale aller anderen Aufgaben verändern nichts (Akzeptanz 4).
        await using (var db = OpenTestDbContext())
        {
            var repoAufgabe = await db.WorkItems.SingleAsync(a => a.Title == titleWithRepo);
            repoAufgabe.LastActivityUtc = DateTimeOffset.UtcNow.AddSeconds(1);
            await db.SaveChangesAsync();
        }

        var nachPromptOrder = WaitForFlatOrder(menu.GetActiveWorkItemTitlesInOrder,
            erwarteteFlachOrder.Skip(erwarteteFlachOrder.Length - 1).Concat(erwarteteFlachOrder.Take(erwarteteFlachOrder.Length - 1)).ToArray(),
            "Prompt-Sprung der Repo-Aufgabe an die Spitze");
        Assert.Equal(titleWithRepo, nachPromptOrder[0]);
        Assert.Equal(otherTitles[0], nachPromptOrder[1]);

        // Screenshot-Nachweis der sichtbaren Reihenfolge: an den Listenanfang scrollen —
        // die zuvor letzte Repo-Aufgabe muss nach dem neuen fachlichen Prompt sichtbar
        // an der Spitze liegen, gefolgt von der bereiten Aufgabe ohne jede Aktivität.
        var flacheListe = mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("ActiveWorkItemsListMenu"))!;
        var listenScroll = FindAncestorScrollViewer(
            flacheListe.FindFirstDescendant(cf => cf.ByName($"WorkItemNavigate:{titleWithRepo}"))!);
        listenScroll?.Patterns.Scroll.Pattern.SetScrollPercent(ScrollPatternConstants.NoScroll, 0);
        Thread.Sleep(400);
        CaptureEvidence(mainWindow, "09-flach-prompt-sprung-spitze.png");

        // Ausgangszustand wiederherstellen: die Aktivität der Repo-Aufgabe zurück auf den
        // ursprünglichen Wert, damit die nachfolgenden gruppierten/Neustart-Prüfungen auf
        // derselben Datenlage aufsetzen.
        await using (var db = OpenTestDbContext())
        {
            var repoAufgabe = await db.WorkItems.SingleAsync(a => a.Title == titleWithRepo);
            repoAufgabe.LastActivityUtc = aktivitaetsBasis.AddSeconds(-300);
            await db.SaveChangesAsync();
        }

        // Clipping-Nachweis an der breitesten Label-Variante („2 Todos"): die freie Aufgabe
        // wird vorab in den sichtbaren Bereich der Liste gescrollt.
        var menuList = mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("ActiveWorkItemsListMenu"))!;
        ScrollWorkItemIntoView(menuList, titleWithoutRepo);
        var todosButtonFrei = menu.GetOpenTodosButton(titleWithoutRepo);
        Assert.Equal("2 Todos", todosButtonFrei.HelpText);
        AssertOpenTodosInsideTile(menu.GetWorkItemTile(titleWithoutRepo), todosButtonFrei);
        CaptureEvidence(mainWindow, "06-seitenleiste-gescrollt-opentodos-sichtbar.png");

        // Bei eingeklappter Seitenleiste (48 px) ist die Aufgabenliste vollständig
        // ausgeblendet; nach dem Aufklappen erscheint sie wieder.
        menu.EnsureNavigationCollapsed();
        Assert.False(menu.IsActiveWorkItemsListVisible(),
            "Bei eingeklappter Seitenleiste darf die Aufgabenliste nicht sichtbar sein.");
        CaptureEvidence(mainWindow, "07-seitenleiste-zugeklappt-ohne-aufgabenliste.png");
        menu.EnsureNavigationExpanded();
        Assert.True(menu.IsActiveWorkItemsListVisible(),
            "Nach dem Aufklappen muss die Aufgabenliste wieder sichtbar sein.");

        // Moduswechsel Dashboard: eigene RadioButtons, eigener Persistenzschlüssel.
        var dashboard = menu.NavigateToDashboard();
        dashboard.SetWorkItemsListsMode("Repository");
        dashboard.WaitForWorkItemsGroup("modi-repo", Medium);
        dashboard.WaitForWorkItemsGroup("Ohne Repository", Medium);

        // Dashboard-Einbettung (gleiches Kachel-Template): die Repo-Aufgabe steht im
        // gruppierten Modus oben — der OpenTodos-Button muss ohne Clipping sichtbar und
        // die Symbolzeile bei verfügbarer Breite einzeilig bleiben (Top des Buttons ≈
        // Top des Status-Glyphs — der einzige Zeilen-Anker ohne Visibility-Bindung).
        AssertDashboardSymbolRowGeometryStable(mainWindow, titleWithRepo);

        CaptureEvidence(mainWindow, "03-dashboard-repository-gruppen.png");

        // Scroll-Nachweis der unbegrenzten Liste: Die Dashboard-Aufgabenliste liegt im
        // ScrollViewer — die Kopfzeile mit den Modus-Umschaltern bleibt stehen, während
        // die untersten Kacheln per Scroll ans Ende erreicht werden.
        var untersteKachel = WaitForElement(
            mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("ActiveWorkItemsListDashboard"))!,
            cf => cf.ByName($"WorkItemNavigate:{otherTitles[^1]}"), Medium);
        var dashboardScrollViewer = FindAncestorScrollViewer(untersteKachel);
        Assert.NotNull(dashboardScrollViewer);
        var dashboardScroll = dashboardScrollViewer.Patterns.Scroll.Pattern;
        Assert.True(
            dashboardScroll.VerticallyScrollable.TryGetValue(out var vertikalScrollbar) && vertikalScrollbar,
            "Die Dashboard-Aufgabenliste muss bei über 20 Einträgen vertikal scrollbar sein.");
        dashboardScroll.SetScrollPercent(ScrollPatternConstants.NoScroll, 100);
        var deadlineScroll = DateTime.UtcNow + Medium;
        var scrollPercent = 0.0;
        while (DateTime.UtcNow < deadlineScroll)
        {
            if (dashboardScroll.VerticalScrollPercent.TryGetValue(out var gelesen))
            {
                scrollPercent = gelesen;
                if (scrollPercent >= 90)
                {
                    break;
                }
            }

            Thread.Sleep(200);
        }

        Assert.True(scrollPercent >= 90,
            $"Der ScrollViewer der Dashboard-Aufgabenliste muss ans Ende scrollen (Stand: {scrollPercent} %).");
        var kachelBounds = untersteKachel.BoundingRectangle;
        var viewportBounds = dashboardScrollViewer.BoundingRectangle;
        Assert.True(
            kachelBounds.Top >= viewportBounds.Top - 1 && kachelBounds.Bottom <= viewportBounds.Bottom + 1,
            "Die unterste Kachel muss nach dem Scrollen vollständig im Viewport liegen.");
        CaptureEvidence(mainWindow, "05-dashboard-gescrollt-kopfzeile-fixiert.png");
        dashboardScroll.SetScrollPercent(ScrollPatternConstants.NoScroll, 0);

        await using (var db = OpenTestDbContext())
        {
            var entries = await db.AppSettings
                .Where(e => e.Key == AppSettingService.ActiveWorkItemsListModeKey
                            || e.Key == AppSettingService.ActiveWorkItemsListModeDashboardKey)
                .ToDictionaryAsync(e => e.Key, e => e.Value);
            Assert.Equal("Repository", entries[AppSettingService.ActiveWorkItemsListModeDashboardKey]);
            Assert.True(
                !entries.ContainsKey(AppSettingService.ActiveWorkItemsListModeKey)
                || entries[AppSettingService.ActiveWorkItemsListModeKey] == "Datum",
                "Der Dashboard-Moduswechsel darf den Menü-Schlüssel nicht verändern.");
        }

        // Menü-Modus ebenfalls auf einen Nicht-Default setzen (Persistenz beider Schlüssel).
        // Zurück auf die Projektliste, damit der Seitenleisten-Abschnitt sichtbar ist.
        menu.NavigateToProjects();
        menu.EnsureNavigationExpanded();
        menu.SetWorkItemsListsMode("Repository");
        menu.WaitForWorkItemsGroup("modi-repo", Medium);
        await using (var db = OpenTestDbContext())
        {
            var value = await db.AppSettings
                .Where(e => e.Key == AppSettingService.ActiveWorkItemsListModeKey)
                .Select(e => e.Value)
                .FirstOrDefaultAsync();
            Assert.Equal("Repository", value);
        }

        // Gruppen auf-/zuklappen (Issue 499): Der Gruppenkopf bleibt mit Name + Anzahl
        // sichtbar, die Kacheln der zugeklappten Gruppe werden verborgen (IsOffscreen —
        // sie bleiben im UIA-Rohbaum), andere Gruppen bleiben aufgeklappt.
        menu.SetWorkItemsGroupCollapsed("Ohne Repository", true);
        menu.WaitForWorkItemsGroupCollapseState("Ohne Repository", ExpandCollapseState.Collapsed, Medium);
        menu.WaitForWorkItemsGroupCollapseState("modi-repo", ExpandCollapseState.Expanded, Medium);
        Assert.Contains("Ohne Repository", menu.GetWorkItemsGroupsNames());
        var zugeklappteGruppe = mainWindow
            .FindFirstDescendant(cf => cf.ByAutomationId("ActiveWorkItemsListMenu"))!
            .FindFirstDescendant(cf => cf.ByName("WorkItemsGroup:Ohne Repository"));
        var verdeckteKachel = zugeklappteGruppe
            ?.FindFirstDescendant(cf => cf.ByName($"WorkItemNavigate:{titleWithoutRepo}"));
        Assert.True(verdeckteKachel is null || verdeckteKachel.IsOffscreen,
            "Die Kacheln einer zugeklappten Gruppe dürfen nicht mehr sichtbar sein.");
        CaptureEvidence(mainWindow, "04-seitenleiste-gruppe-zugeklappt.png");

        // Der Zustand ist modus-dimensioniert: nach einem Moduswechsel und zurück bleibt
        // die Repository-Gruppe zugeklappt, ohne dass ein erneutes Zuklappen nötig wäre.
        menu.SetWorkItemsListsMode("AI");
        menu.WaitForWorkItemsGroup("KI Simulator", Medium);
        menu.SetWorkItemsListsMode("Repository");
        menu.WaitForWorkItemsGroupCollapseState("Ohne Repository", ExpandCollapseState.Collapsed, Long);
        menu.WaitForWorkItemsGroupCollapseState("modi-repo", ExpandCollapseState.Expanded, Long);

        // Re-Apply nach View-Neuaufbau durch den 5-s-Refresh der Aufgabenliste.
        Thread.Sleep(TimeSpan.FromSeconds(6));
        menu.WaitForWorkItemsGroupCollapseState("Ohne Repository", ExpandCollapseState.Collapsed, Medium);

        // Ansichtstrennung: Das Zuklappen im Dashboard schreibt ausschließlich den
        // Dashboard-Schlüssel; der Seitenleisten-Stand bleibt unberührt.
        var dashboard2 = menu.NavigateToDashboard();
        dashboard2.WaitForWorkItemsGroup("modi-repo", Medium);
        dashboard2.SetWorkItemsGroupCollapsed("modi-repo", true);
        dashboard2.WaitForWorkItemsGroupCollapseState("Ohne Repository", ExpandCollapseState.Expanded, Medium);
        var menuRepoKeys = await WaitForGroupCollapseKeys(
            AppSettingService.ActiveWorkItemsGroupCollapseKey, "Repository", k => k.Contains("repo:none"));
        var dashboardRepoKeys = await WaitForGroupCollapseKeys(
            AppSettingService.ActiveWorkItemsGroupCollapseDashboardKey, "Repository", k => k.Contains($"repo:{repoId:D}"));
        Assert.DoesNotContain($"repo:{repoId:D}", menuRepoKeys);
        Assert.DoesNotContain("repo:none", dashboardRepoKeys);

        // Neustart mit gleicher DB: beide Ansichten stellen den gespeicherten Modus wieder her.
        // Die App landet auf dem Dashboard - die Seitenleisten-Gruppen sind erst auf einer
        // Nicht-Dashboard-Ansicht sichtbar.
        var restartedWindow = RestartAppPreservingDatabase();
        var menuAfterRestart = new MenuView(restartedWindow);
        menuAfterRestart.NavigateToProjects();
        menuAfterRestart.WaitForWorkItemsGroup("modi-repo", Long);
        menuAfterRestart.WaitForWorkItemsGroup("Ohne Repository", Long);
        // Neustart-Nachweis: Der zugeklappte Zustand der Seitenleiste wird aus dem
        // persistierten JSON wiederhergestellt (verspätete Wiederherstellung abgewartet).
        menuAfterRestart.WaitForWorkItemsGroupCollapseState("Ohne Repository", ExpandCollapseState.Collapsed, Long);
        menuAfterRestart.WaitForWorkItemsGroupCollapseState("modi-repo", ExpandCollapseState.Expanded, Long);

        var dashboardAfterRestart = menuAfterRestart.NavigateToDashboard();
        dashboardAfterRestart.WaitForWorkItemsGroup("modi-repo", Long);
        dashboardAfterRestart.WaitForWorkItemsGroup("Ohne Repository", Long);
        // Das Dashboard stellt seinen eigenen persistierten Zugeklappt-Zustand wieder her.
        dashboardAfterRestart.WaitForWorkItemsGroupCollapseState("modi-repo", ExpandCollapseState.Collapsed, Long);
        dashboardAfterRestart.WaitForWorkItemsGroupCollapseState("Ohne Repository", ExpandCollapseState.Expanded, Long);
        CaptureEvidence(restartedWindow, "06-gruppen-nach-neustart-zugeklappt.png");

        // Wiederaufklappen: beide Ansichten zurück auf aufgeklappte Gruppen — die Kacheln
        // kehren zurück, die persistierten Werte werden auf leere Listen aktualisiert
        // (sauberer Endzustand des Tests).
        dashboardAfterRestart.SetWorkItemsGroupCollapsed("modi-repo", false);
        await WaitForGroupCollapseKeys(
            AppSettingService.ActiveWorkItemsGroupCollapseDashboardKey, "Repository", k => k.Length == 0);

        // Abschluss: beide Modi auf Datum zurücksetzen, damit Folgeschritte die flache Liste sehen.
        // (Dashboard zeigt die Seitenleiste nicht - zur Projektliste wechseln.)
        menuAfterRestart.NavigateToProjects();
        menuAfterRestart.EnsureNavigationExpanded();
        menuAfterRestart.SetWorkItemsGroupCollapsed("Ohne Repository", false);
        // Die Kacheln der aufgeklappten Gruppe sind wieder sichtbar (WaitForElement
        // blendet IsOffscreen-Treffer aus).
        WaitForElement(
            restartedWindow.FindFirstDescendant(cf => cf.ByAutomationId("ActiveWorkItemsListMenu"))!,
            cf => cf.ByName($"WorkItemNavigate:{titleWithoutRepo}"), Medium);
        await WaitForGroupCollapseKeys(
            AppSettingService.ActiveWorkItemsGroupCollapseKey, "Repository", k => k.Length == 0);
        menuAfterRestart.SetWorkItemsListsMode("Date");
        // Der Dashboard-Umschalter existiert nur auf der Dashboard-Ansicht - erst zurücknavigieren.
        menuAfterRestart.NavigateToDashboard();
        dashboardAfterRestart.SetWorkItemsListsMode("Date");

        // Aufräumen.
        var projectList = menuAfterRestart.NavigateToProjects();
        var projectDetailForDelete = projectList.OpenProject(projectName);
        projectDetailForDelete.DeleteProject();
        projectDetailForDelete.Menu.NavigateToDashboard();

        return restartedWindow;
    }

    /// <summary>Scrollt die Kachel '<paramref name="taskTitle"/>' in der übergebenen
    /// Aufgabenliste in den sichtbaren Bereich: <c>SetScrollPercent</c> auf den umgebenden
    /// ScrollViewer (kein <c>ScrollItemPattern</c> — am Kachel-Button-Peer nicht garantiert)
    /// und anschließender Poll, bis der 'OpenTodos:{titel}'-Button nicht mehr
    /// <c>IsOffscreen</c> meldet. Die Elemente werden pro Iteration neu gesucht, da
    /// UIA-Elemente beim Scrollen ersetzt werden können.</summary>
    /// <param name="listenElement">Die Listenwurzel (z. B. 'ActiveWorkItemsListMenu').</param>
    /// <param name="taskTitle">Der Titel der Aufgabe.</param>
    /// <exception cref="TimeoutException">Der Button blieb nach dem Scrollen unsichtbar.</exception>
    private static void ScrollWorkItemIntoView(AutomationElement listenElement, string taskTitle)
    {
        var kachel = listenElement.FindFirstDescendant(cf => cf.ByName($"WorkItemNavigate:{taskTitle}"))
            ?? throw new TimeoutException($"Die Kachel 'WorkItemNavigate:{taskTitle}' wurde in der Liste nicht gefunden.");
        var scrollViewer = FindAncestorScrollViewer(kachel)
            ?? throw new TimeoutException($"Kein umgebender ScrollViewer für 'WorkItemNavigate:{taskTitle}' gefunden.");
        scrollViewer.Patterns.Scroll.Pattern.SetScrollPercent(ScrollPatternConstants.NoScroll, 100);

        var deadline = DateTime.UtcNow + Medium;
        while (DateTime.UtcNow < deadline)
        {
            var button = listenElement.FindFirstDescendant(cf => cf.ByName($"OpenTodos:{taskTitle}"));
            if (button is not null && !button.IsOffscreen)
                return;

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"Der 'OpenTodos:{taskTitle}'-Button blieb nach dem Scrollen ans Listenende unsichtbar.");
    }

    /// <summary>Prüft, dass der 'OpenTodos'-Button sichtbar und vollständig innerhalb der
    /// Kachel-Button-Bounds liegt (Toleranz ~4 px wegen Margin="4" des Kachel-Buttons).</summary>
    /// <param name="tileButton">Das Element des 'WorkItemNavigate:{titel}'-Kachel-Buttons.</param>
    /// <param name="todosButton">Das Element des 'OpenTodos:{titel}'-Buttons.</param>
    private static void AssertOpenTodosInsideTile(AutomationElement tileButton, AutomationElement todosButton)
    {
        Assert.False(todosButton.IsOffscreen,
            $"Der OpenTodos-Button ({todosButton.BoundingRectangle}) darf nicht IsOffscreen sein.");
        var tileBounds = tileButton.BoundingRectangle;
        var buttonBounds = todosButton.BoundingRectangle;
        Assert.True(
            buttonBounds.Left >= tileBounds.Left - 4
            && buttonBounds.Right <= tileBounds.Right + 4
            && buttonBounds.Top >= tileBounds.Top - 4
            && buttonBounds.Bottom <= tileBounds.Bottom + 4,
            $"Der OpenTodos-Button ({buttonBounds}) muss vollständig innerhalb der Kachel ({tileBounds}) liegen.");
    }

    /// <summary>Prüft die Dashboard-Einbettung des Kachel-Templates (OpenTodos ohne Clipping
    /// innerhalb der Kachel, Symbolzeile einzeilig) mit einer gegen den periodischen
    /// Listen-Refresh race-freien Messung: Die Aufgabenliste wird alle fünf Sekunden neu
    /// aufgebaut — ein zwischen getrennten UIA-Einzelabfragen ablaufender Refresh ersetzt
    /// die Item-Container, woraufhin stale Elemente leere Bounds (Top=0) liefern oder eine
    /// Ausnahme werfen. Deshalb werden Kachel, OpenTodos-Button und Status-Glyph je
    /// Messdurchlauf frisch aus demselben aktuellen Listenbaum gelesen; leere/0-Bounds,
    /// fehlende Elemente und Stale-Ausnahmen gelten als noch nicht messbar und werden bis
    /// zum Ablauf des Medium-Zeitlimits erneut versucht. Als Konsistenzprobe wird das Glyph vor und nach
    /// der Button-Messung gelesen — weicht die zweite Lesung ab, lief ein Refresh mitten in
    /// der Messung und die Werte werden verworfen. Die geometrischen Anforderungen selbst
    /// bleiben unverändert streng; ein echter Verstoß (Clipping oder zweizeilige Symbolzeile)
    /// scheitert weiterhin an derselben harten Assertion.</summary>
    /// <param name="mainWindow">Das Hauptfenster der Anwendung.</param>
    /// <param name="taskTitle">Der Titel der Aufgabe, deren Kachel gemessen wird.</param>
    private static void AssertDashboardSymbolRowGeometryStable(Window mainWindow, string taskTitle)
    {
        var deadline = DateTime.UtcNow + Medium;
        var gemessen = false;
        var tileBounds = System.Drawing.Rectangle.Empty;
        var todosBounds = System.Drawing.Rectangle.Empty;
        var glyphTop = 0.0;
        var todosOffscreen = true;

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var list = mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("ActiveWorkItemsListDashboard"));
                var tile = list?.FindFirstDescendant(cf => cf.ByName($"WorkItemNavigate:{taskTitle}"));
                var todos = list?.FindFirstDescendant(cf => cf.ByName($"OpenTodos:{taskTitle}"));
                var glyph = list?.FindFirstDescendant(cf => cf.ByAutomationId($"ActiveWorkItemStatusGlyph_{taskTitle}"));
                if (tile is null || todos is null || glyph is null)
                {
                    Thread.Sleep(200);
                    continue;
                }

                var glyphVor = glyph.BoundingRectangle;
                var tileJetzt = tile.BoundingRectangle;
                var todosJetzt = todos.BoundingRectangle;
                var offscreenJetzt = todos.IsOffscreen;
                var glyphNach = glyph.BoundingRectangle;

                if (!glyphVor.Equals(glyphNach)
                    || glyphVor.IsEmpty || tileJetzt.IsEmpty || todosJetzt.IsEmpty
                    || glyphVor.Top <= 0 || todosJetzt.Top <= 0)
                {
                    Thread.Sleep(200);
                    continue;
                }

                tileBounds = tileJetzt;
                todosBounds = todosJetzt;
                glyphTop = glyphVor.Top;
                todosOffscreen = offscreenJetzt;
                gemessen = true;

                // Ein transient durch den Refresh ausgeblendeter Button heilt sich im
                // nächsten Messdurchlauf — nur ein dauerhaft gemessener Nicht-Offscreen-Wert
                // beendet die Schleife sofort; ansonsten entscheiden am Ende die strengen
                // Assertions über den zuletzt stabil gemessenen Wert.
                if (!todosOffscreen)
                {
                    break;
                }

                Thread.Sleep(200);
            }
            catch (Exception)
            {
                // Stale-Element-Ausnahme durch einen Listen-Refresh mitten in der Messung:
                // kein Testfehler — der nächste Durchlauf misst frisch.
                Thread.Sleep(200);
            }
        }

        Assert.True(gemessen,
            $"Die Dashboard-Symbolzeile von '{taskTitle}' konnte innerhalb des Zeitlimits nicht stabil gemessen werden.");
        Assert.False(todosOffscreen,
            $"Der OpenTodos-Button ({todosBounds}) darf nicht IsOffscreen sein.");
        Assert.True(
            todosBounds.Left >= tileBounds.Left - 4
            && todosBounds.Right <= tileBounds.Right + 4
            && todosBounds.Top >= tileBounds.Top - 4
            && todosBounds.Bottom <= tileBounds.Bottom + 4,
            $"Der OpenTodos-Button ({todosBounds}) muss vollständig innerhalb der Kachel ({tileBounds}) liegen.");
        Assert.True(
            Math.Abs(todosBounds.Top - glyphTop) <= 2,
            $"Die Dashboard-Symbolzeile muss einzeilig bleiben (OpenTodos-Top={todosBounds.Top}, StatusGlyph-Top={glyphTop}).");
    }

    /// <summary>Sucht das erste übergeordnete Element mit Scroll-Pattern (den umgebenden
    /// ScrollViewer) in der UIA-Ahnenkette oberhalb von <paramref name="element"/>.</summary>
    /// <param name="element">Das Element, von dem aus aufwärts gesucht wird.</param>
    /// <returns>Das scrollbare Vorfahrenelement oder <c>null</c>, wenn keines existiert.</returns>
    private static AutomationElement? FindAncestorScrollViewer(AutomationElement element)
    {
        var current = element.Parent;
        while (current is not null)
        {
            if (current.Patterns.Scroll.PatternOrDefault is not null)
            {
                return current;
            }

            current = current.Parent;
        }

        return null;
    }

    /// <summary>Liest die persistierten Gruppenschlüssel eines Modus aus dem JSON-Sammelwert
    /// ('{"&lt;Modus&gt;": ["&lt;key&gt;"]}') — tolerant gegen fehlende/unparsbare Werte.</summary>
    /// <param name="json">Der rohe gespeicherte Wert oder <c>null</c>.</param>
    /// <param name="mode">Der Modus-Name (z. B. "Repository").</param>
    /// <returns>Die Schlüssel des Modus; leer bei fehlendem/ungültigem Wert.</returns>
    private static string[] ReadGroupCollapseKeys(string? json, string mode)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty(mode, out var element)
                || element.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return element.EnumerateArray()
                .Select(e => e.GetString())
                .Where(s => s is not null)
                .Select(s => s!)
                .ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Pollt den persistierten Gruppen-Zugeklappt-Stand eines Ansichts-Schlüssels, bis
    /// die Schlüssel des Modus <paramref name="mode"/> dem Erwartungsprädikat entsprechen — die
    /// Persistenzschreibzugriffe laufen fire-and-forget und brauchen daher etwas Vorlauf.</summary>
    /// <param name="settingsKey">Der AppEinstellung-Schlüssel der Ansicht.</param>
    /// <param name="mode">Der Modus-Name (z. B. "Repository").</param>
    /// <param name="predicate">Das Erwartungsprädikat auf den Schlüsselstand.</param>
    /// <returns>Der Schlüsselstand zum Erfüllungszeitpunkt.</returns>
    /// <exception cref="TimeoutException">Der erwartete Stand wurde nicht rechtzeitig persistiert.</exception>
    private async Task<string[]> WaitForGroupCollapseKeys(string settingsKey, string mode, Func<string[], bool> predicate)
    {
        var deadline = DateTime.UtcNow + Medium;
        var zuletzt = Array.Empty<string>();
        while (DateTime.UtcNow < deadline)
        {
            await using var db = OpenTestDbContext();
            var json = await db.AppSettings
                .Where(e => e.Key == settingsKey)
                .Select(e => e.Value)
                .FirstOrDefaultAsync();
            zuletzt = ReadGroupCollapseKeys(json, mode);
            if (predicate(zuletzt))
                return zuletzt;

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"Persistierter Gruppen-Zugeklappt-Stand '{settingsKey}' erreichte nicht innerhalb von {Medium.TotalSeconds}s den erwarteten Stand ({mode}: [{string.Join(", ", zuletzt)}]).");
    }

    /// <summary>Pollt die sichtbare flache Kachelreihenfolge, bis sie exakt der erwarteten
    /// Ordnung entspricht (der 5-s-Refresh der Aufgabenliste übernimmt DB-Änderungen zeitversetzt),
    /// und gibt den dann stabilen Stand zurück.</summary>
    /// <param name="reader">Der Titelleser der flachen Liste.</param>
    /// <param name="erwartet">Die erwartete exakte Reihenfolge der Kacheltitel.</param>
    /// <param name="beschreibung">Kurzbeschreibung des erwarteten Zustands für die Fehlermeldung.</param>
    /// <exception cref="TimeoutException">Die erwartete Ordnung wurde nicht rechtzeitig sichtbar.</exception>
    private static string[] WaitForFlatOrder(Func<string[]> reader, string[] erwartet, string beschreibung)
    {
        var deadline = DateTime.UtcNow + Long;
        string[]? zuletzt = null;
        while (DateTime.UtcNow < deadline)
        {
            zuletzt = reader();
            if (zuletzt.SequenceEqual(erwartet))
                return zuletzt;
            Thread.Sleep(300);
        }

        throw new TimeoutException(
            $"Die flache Aufgabenliste erreichte nicht rechtzeitig die erwartete Ordnung ({beschreibung}). Erwartet: {string.Join(" | ", erwartet)} — Gesehen: {string.Join(" | ", zuletzt ?? [])}");
    }

    /// <summary>Wartet, bis der Titelleser genau <paramref name="expected"/> Kacheltitel
    /// liefert (Refresh-Timer der Seitenleiste), und gibt den dann stabilen Stand zurück.</summary>
    private static string[] WaitForTileCount(Func<string[]> reader, int expected)
    {
        var deadline = DateTime.UtcNow + Medium;
        string[]? zuletzt = null;
        while (DateTime.UtcNow < deadline)
        {
            zuletzt = reader();
            if (zuletzt.Length == expected)
                return zuletzt;
            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"Erwartete {expected} Kacheln, gesehen {zuletzt?.Length ?? 0}: {string.Join(", ", zuletzt ?? [])}");
    }
}
