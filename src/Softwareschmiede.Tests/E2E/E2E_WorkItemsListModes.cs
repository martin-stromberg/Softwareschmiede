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
/// Sichtbarkeit der Liste bei ein-/ausgeklappter Seitenleiste.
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

            var workItemWithRepo = await db.WorkItems.SingleAsync(a => a.Title == titleWithRepo);
            workItemWithRepo.Status = WorkItemStatus.Started;
            workItemWithRepo.ExecutionStatus = WorkItemExecutionStatus.Active;
            workItemWithRepo.ActiveRunId = Guid.NewGuid().ToString("D");
            // Heartbeat bewusst in der Zukunft: Der Lauf gilt damit für die gesamte
            // Testdauer als aktiv und kippt nicht während der Ausführung auf „bereit".
            workItemWithRepo.LastHeartbeatUtc = DateTimeOffset.UtcNow.AddHours(1);
            workItemWithRepo.AiPluginPrefix = "Softwareschmiede.KiSimulator";
            workItemWithRepo.GitRepositoryId = repo.Id;
            workItemWithRepoId = workItemWithRepo.Id;

            var workItemWithoutRepo = await db.WorkItems.SingleAsync(a => a.Title == titleWithoutRepo);
            workItemWithoutRepo.Status = WorkItemStatus.Started;
            workItemWithoutRepo.ExecutionStatus = WorkItemExecutionStatus.Active;
            workItemWithoutRepo.Kind = WorkItemKind.Alert;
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
                    CreatedAt = DateTimeOffset.UtcNow.AddSeconds(-i)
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
                    CreatedAt = DateTimeOffset.UtcNow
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

        // Flache Liste: 25 Kacheln übersteigen die ehemalige 20er-Kappung sichtbar;
        // die Prioritätsstaffel ordnet Running (Repo-Aufgabe + 21 Läufe) → NeedsClarification
        // (freie Aufgabe mit ungeklärtem SCM-Ereignis) → Other (bereite Aufgaben).
        var flatOrder = WaitForTileCount(menu.GetActiveWorkItemTitlesInOrder,
            runningTitles.Length + 1 + 1 + otherTitles.Length);
        var laufendeTitel = runningTitles.Append(titleWithRepo).ToHashSet();
        Assert.Equal(laufendeTitel, flatOrder.Take(laufendeTitel.Count).ToHashSet());
        Assert.Equal(titleWithoutRepo, flatOrder[laufendeTitel.Count]);
        Assert.Equal(otherTitles.ToHashSet(), flatOrder.Skip(laufendeTitel.Count + 1).ToHashSet());

        // Kein Badge bei unbestimmbarer Auftragsart: die Lauf-Aufgaben werden ohne Kind
        // geseedet (WorkItemKind.Unspecified → KindSymbol = null → Badge ausgeblendet).
        Assert.False(menu.HasActiveTaskKindSymbol(runningTitles[0]));

        // Fußzeilen-Zähler ohne frühere Kappung: 22 laufende Automatisierungen.
        menu.WaitForAutoShutdownRunningCountText($"{laufendeTitel.Count} laufende Automatisierung(en)", Long);
        CaptureEvidence(mainWindow, "02-seitenleiste-flach-staffel-zaehler.png");

        // Clipping-Nachweis an der breitesten Label-Variante („2 Todos"): die freie Aufgabe
        // liegt in der flachen Liste an Position ~23 von 25 — unterhalb des Viewports —
        // und wird daher vorab ans Listenende gescrollt.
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
        var dashboardList = mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("ActiveWorkItemsListDashboard"))!;
        var dashboardStatusGlyph = WaitForElement(
            dashboardList,
            cf => cf.ByAutomationId($"ActiveWorkItemStatusGlyph_{titleWithRepo}"),
            Medium);
        var dashboardTodosButton = menu.GetOpenTodosButton(titleWithRepo, "ActiveWorkItemsListDashboard");
        AssertOpenTodosInsideTile(
            menu.GetWorkItemTile(titleWithRepo, "ActiveWorkItemsListDashboard"),
            dashboardTodosButton);
        Assert.True(
            Math.Abs(dashboardTodosButton.BoundingRectangle.Top - dashboardStatusGlyph.BoundingRectangle.Top) <= 2,
            $"Die Dashboard-Symbolzeile muss einzeilig bleiben (OpenTodos-Top={dashboardTodosButton.BoundingRectangle.Top}, StatusGlyph-Top={dashboardStatusGlyph.BoundingRectangle.Top}).");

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
