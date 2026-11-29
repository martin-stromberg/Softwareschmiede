using FlaUI.Core.AutomationElements;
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
/// Symbolen und Auftragsart-Badge (Symbol + Klartext), vollflächiger Kachelklick,
/// verschachtelter To-do-Button ohne Navigation, Moduswechsel (Datum/Repository/KI/Art)
/// in Seitenleiste und Dashboard inkl. Fallback-Gruppen, Persistenz beider
/// AppEinstellung-Schlüssel und Wiederherstellung nach App-Neustart.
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

        // Auftragsart-Badge: Symbol + Klartext je Kachel (manuell angelegt → "✋ Manuell",
        // per DB auf Alert gesetzt → "⚠ Alert").
        Assert.Equal("✋", menu.GetActiveTaskKindSymbol(titleWithRepo));
        Assert.Equal("Manuell", menu.GetActiveTaskKindLabel(titleWithRepo));
        Assert.Equal("⚠", menu.GetActiveTaskKindSymbol(titleWithoutRepo));
        Assert.Equal("Alert", menu.GetActiveTaskKindLabel(titleWithoutRepo));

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

        // Fußzeilen-Zähler ohne frühere Kappung: 22 laufende Automatisierungen.
        menu.WaitForAutoShutdownRunningCountText($"{laufendeTitel.Count} laufende Automatisierung(en)", Long);
        CaptureEvidence(mainWindow, "02-seitenleiste-flach-staffel-zaehler.png");

        // Moduswechsel Dashboard: eigene RadioButtons, eigener Persistenzschlüssel.
        var dashboard = menu.NavigateToDashboard();
        dashboard.SetWorkItemsListsMode("Repository");
        dashboard.WaitForWorkItemsGroup("modi-repo", Medium);
        dashboard.WaitForWorkItemsGroup("Ohne Repository", Medium);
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

        // Neustart mit gleicher DB: beide Ansichten stellen den gespeicherten Modus wieder her.
        // Die App landet auf dem Dashboard - die Seitenleisten-Gruppen sind erst auf einer
        // Nicht-Dashboard-Ansicht sichtbar.
        var restartedWindow = RestartAppPreservingDatabase();
        var menuAfterRestart = new MenuView(restartedWindow);
        menuAfterRestart.NavigateToProjects();
        menuAfterRestart.WaitForWorkItemsGroup("modi-repo", Long);
        menuAfterRestart.WaitForWorkItemsGroup("Ohne Repository", Long);

        var dashboardAfterRestart = menuAfterRestart.NavigateToDashboard();
        dashboardAfterRestart.WaitForWorkItemsGroup("modi-repo", Long);
        dashboardAfterRestart.WaitForWorkItemsGroup("Ohne Repository", Long);

        // Abschluss: beide Modi auf Datum zurücksetzen, damit Folgeschritte die flache Liste sehen.
        // (Dashboard zeigt die Seitenleiste nicht - zur Projektliste wechseln.)
        menuAfterRestart.NavigateToProjects();
        menuAfterRestart.EnsureNavigationExpanded();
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
