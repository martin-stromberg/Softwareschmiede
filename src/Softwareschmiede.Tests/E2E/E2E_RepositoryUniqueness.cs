using FlaUI.Core.AutomationElements;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Tests.E2E.Views;
using Softwareschmiede.Tests.E2E.Views.Dialogs;

namespace Softwareschmiede.Tests.E2E;

/// <summary>
/// E2E-Tests der Repository-Eindeutigkeit über die kanonisierte Adresse (Schritt 4, Issue #549):
/// verständliche Ablehnung doppelter Zuordnungen an der Oberfläche sowie Sichtbarkeit und
/// Auflösbarkeit historischer Mehrfachzuordnungen aus Altbeständen nach dem Start-Backfill.
///
/// Ablauf (konsolidiert in einem einzigen App-Lifecycle mit einem Neustart, damit der FlaUI-Lauf
/// kurz bleibt — ohne jede Reduzierung der geprüften Aspekte):
/// 1. Doppelte Zuordnung desselben Repositorys zu einem zweiten Projekt wird mit verständlicher
///    Meldung am Fehlerbanner abgelehnt (Screenshot).
/// 2. Simulierter Altbestand (kanonische Schlüssel entfernt, Duplikat-Zeile ergänzt) wird beim
///    App-Neustart vom idempotenten Backfill kanonisiert und als Eindeutigkeitskonflikt markiert.
/// 3. Der Konflikt ist in der Projektdetailansicht sichtbar (Screenshot) und über „Zuordnung
///    entfernen" auflösbar; die verbleibende Zuordnung wird danach service-seitig wieder als
///    eindeutig bewertet.
/// 4. Nach der Auflösung bleibt die Eindeutigkeit bestehen: Eine erneute Doppelzuordnung wird
///    weiterhin verständlich abgelehnt.
///
/// CI-Regular-Lauf: dotnet test --filter "Category!=OsInterface"
/// </summary>
[Trait("Category", "E2E")]
[OsInterface]
[Collection("E2E")]
public sealed class E2E_RepositoryUniqueness : WpfTestBase
{
    /// <summary>Führt alle Eindeutigkeits-Szenarien nacheinander im selben App-Lifecycle aus.</summary>
    [Fact]
    public async Task RepositoryUniqueness_Lifecycle()
    {
        var mainWindow = LaunchAppAndGetMainWindow();

        await DuplicateAssignment_IsRejectedUnderstandably_E2E(mainWindow);
        // Der Neustart in Phase 2 ersetzt den App-Prozess: Phase 3 arbeitet im neuen Fenster weiter.
        var restartedWindow = await LegacyConflict_IsBackfilledVisibleAndResolvable_E2E(mainWindow);
        await DuplicateAssignment_AfterResolution_StaysRejected_E2E(restartedWindow);
    }

    /// <summary>Phase 1: Die doppelte Zuordnung desselben Repositorys zu einem zweiten Projekt wird
    /// mit verständlicher Meldung am Fehlerbanner abgelehnt.</summary>
    /// <param name="mainWindow">Das bereits laufende Hauptfenster, in dem diese Phase ausgeführt wird.</param>
    private async Task DuplicateAssignment_IsRejectedUnderstandably_E2E(Window mainWindow)
    {
        var sourceDirectory = CreateLocalSourceDirectory("Eindeutigkeit-Repo");

        var settings = new SettingsView(mainWindow).ForceShow();
        var dashboard = settings.ConfigureLocalDirectoryPlugin(sourceDirectory);
        var projectList = dashboard.Menu.NavigateToProjects();
        projectList.CreateProject("Eindeutigkeit-Projekt-A");
        projectList.CreateProject("Eindeutigkeit-Projekt-B");
        var projectDetail = projectList.OpenProject("Eindeutigkeit-Projekt-A");

        var dialog = new RepositoryAssignDialogView(mainWindow).ForceShow();
        dialog.SelectFirstRepository();
        dialog.Confirm();

        await WaitForRepositoryRowCountAsync(expectedCount: 1);

        // Bewährtes Navigationsmuster (vgl. E2E_RepositoryManagementTests): erst zum Dashboard,
        // dann die Projektliste neu betreten — direkte Detail-zu-Liste-Navigation ist instabil,
        // solange die Liste ihre Daten asynchron neu lädt.
        projectDetail.Menu.NavigateToDashboard();
        projectList = new ProjectListView(mainWindow).ForceShow();
        var projectDetailB = projectList.OpenProject("Eindeutigkeit-Projekt-B");

        var duplicateDialog = new RepositoryAssignDialogView(mainWindow).ForceShow();
        duplicateDialog.SelectFirstRepository();
        duplicateDialog.Confirm();

        var message = WaitForErrorMessageAsync(mainWindow);
        Assert.Contains("bereits dem Projekt", message, StringComparison.Ordinal);
        Assert.Contains("Eindeutigkeit-Projekt-A", message, StringComparison.Ordinal);
        CaptureEvidence(mainWindow, "01-doppelzuordnung-abgelehnt.png");

        // Die Ablehnung erzeugt keinen zweiten Datensatz.
        await WaitForRepositoryRowCountAsync(expectedCount: 1);

        projectDetailB.Menu.NavigateToDashboard();
    }

    /// <summary>Phase 2: Ein simulierter Altbestand (kanonische Schlüssel entfernt, Duplikat-Zeile
    /// ergänzt) wird beim App-Neustart vom idempotenten Backfill kanonisiert und als sichtbarer,
    /// auflösbarer Eindeutigkeitskonflikt markiert.</summary>
    /// <param name="mainWindow">Das bereits laufende Hauptfenster, in dem diese Phase ausgeführt wird.</param>
    /// <returns>Das Hauptfenster der neu gestarteten App-Instanz (der Prozess wurde ersetzt).</returns>
    private async Task<Window> LegacyConflict_IsBackfilledVisibleAndResolvable_E2E(Window mainWindow)
    {
        // Altbestand simulieren: Die bestehende Zeile verliert ihren kanonischen Schlüssel (Zustand
        // vor dem Backfill), und eine zweite Zeile desselben Repositorys im anderen Projekt entsteht —
        // die historische Mehrfachzuordnung.
        await using (var db = OpenTestDbContext())
        {
            var legacyRow = await db.GitRepositories.SingleAsync();
            legacyRow.CanonicalAddress = null;
            legacyRow.UniquenessConflict = false;
            var projectB = await db.Projects.SingleAsync(x => x.Name == "Eindeutigkeit-Projekt-B");
            db.GitRepositories.Add(new GitRepository
            {
                Id = Guid.NewGuid(),
                ProjectId = projectB.Id,
                PluginType = legacyRow.PluginType,
                RepositoryUrl = legacyRow.RepositoryUrl,
                RepositoryName = legacyRow.RepositoryName,
                Active = true,
            });
            await db.SaveChangesAsync();
        }

        // Neustart mit derselben Datenbank: Der Start-Backfill kanonisiert den Altbestand und
        // markiert die Mehrfachzuordnung — wie beim Upgrade einer Bestandsinstallation.
        var restartedWindow = RestartAppPreservingDatabase();

        await using (var db = OpenTestDbContext())
        {
            var rows = await db.GitRepositories.ToListAsync();
            Assert.Equal(2, rows.Count);
            Assert.All(rows, row =>
            {
                Assert.False(string.IsNullOrEmpty(row.CanonicalAddress));
                Assert.True(row.UniquenessConflict);
            });
            Assert.Equal(rows[0].CanonicalAddress, rows[1].CanonicalAddress);
        }

        // Sichtbarkeit: Die Projektdetailansicht erklärt den Konflikt verständlich samt Auflösungsweg.
        var projectList = new ProjectListView(restartedWindow).ForceShow();
        var projectDetailA = projectList.OpenProject("Eindeutigkeit-Projekt-A");
        var warningText = projectDetailA.WaitForRepositoryConflictWarning();
        Assert.Contains("Mehrfachzuordnung", warningText, StringComparison.Ordinal);
        CaptureEvidence(restartedWindow, "02-konflikt-sichtbar.png");

        // Auflösbarkeit: „Zuordnung entfernen" löst den Konflikt in diesem Projekt auf; die
        // verbleibende Zuordnung im anderen Projekt wird wieder eindeutig.
        projectDetailA.RemoveRepositoryAssignment();
        projectDetailA.WaitForRepositoryConflictWarningGone();
        CaptureEvidence(restartedWindow, "03-konflikt-aufgeloest.png");

        var deadline = DateTime.UtcNow + Medium;
        var resolved = false;
        while (DateTime.UtcNow < deadline && !resolved)
        {
            await using var db = OpenTestDbContext();
            var remaining = await db.GitRepositories.ToListAsync();
            resolved = remaining.Count == 1 && !remaining[0].UniquenessConflict && remaining[0].CanonicalAddress is not null;
            if (!resolved)
                await Task.Delay(200);
        }

        Assert.True(resolved, "Nach dem Entfernen der doppelten Zuordnung ist die verbleibende Zeile konfliktfrei.");

        projectDetailA.Menu.NavigateToDashboard();
        return restartedWindow;
    }

    /// <summary>Phase 3: Nach der Konfliktauflösung bleibt die Eindeutigkeit bestehen — die erneute
    /// Zuordnung desselben Repositorys wird weiterhin verständlich abgelehnt.</summary>
    /// <param name="mainWindow">Das bereits laufende Hauptfenster, in dem diese Phase ausgeführt wird.</param>
    private async Task DuplicateAssignment_AfterResolution_StaysRejected_E2E(Window mainWindow)
    {
        var projectList = new ProjectListView(mainWindow).ForceShow();
        var projectDetailA = projectList.OpenProject("Eindeutigkeit-Projekt-A");

        var dialog = new RepositoryAssignDialogView(mainWindow).ForceShow();
        dialog.SelectFirstRepository();
        dialog.Confirm();

        var message = WaitForErrorMessageAsync(mainWindow);
        Assert.Contains("bereits dem Projekt", message, StringComparison.Ordinal);
        Assert.Contains("Eindeutigkeit-Projekt-B", message, StringComparison.Ordinal);
        CaptureEvidence(mainWindow, "04-eindeutigkeit-nach-aufloesung.png");

        await WaitForRepositoryRowCountAsync(expectedCount: 1);

        projectDetailA.Menu.NavigateToDashboard();
    }

    /// <summary>Wartet auf das Fehlerbanner der Projektdetailansicht und liest seinen Text. Der
    /// TextBlock trägt die AutomationId „ErrorMessageText"; sein UIA-Name ist der Fehlertext selbst.</summary>
    private string WaitForErrorMessageAsync(Window mainWindow)
    {
        var deadline = DateTime.UtcNow + Medium;
        while (DateTime.UtcNow < deadline)
        {
            var element = mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("ErrorMessageText"));
            if (element is not null && !string.IsNullOrWhiteSpace(element.Name))
                return element.Name;

            Thread.Sleep(200);
        }

        throw new TimeoutException("Das Fehlerbanner mit der Ablehnung der doppelten Zuordnung erschien nicht.");
    }

    private async Task WaitForRepositoryRowCountAsync(int expectedCount)
    {
        var deadline = DateTime.UtcNow + Medium;
        var count = -1;
        while (DateTime.UtcNow < deadline)
        {
            await using var db = OpenTestDbContext();
            count = await db.GitRepositories.CountAsync();
            if (count == expectedCount)
                return;

            await Task.Delay(200);
        }

        Assert.Equal(expectedCount, count);
    }
}
