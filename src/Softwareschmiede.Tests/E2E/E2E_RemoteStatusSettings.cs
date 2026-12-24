using FlaUI.Core.AutomationElements;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Infrastructure.Services;
using Softwareschmiede.Tests.E2E.Views;

namespace Softwareschmiede.Tests.E2E;

/// <summary>
/// E2E-Test für den Einstellungsabschnitt „Remote-Übersicht“ (Issue 478) im
/// „Automatisierung“-Tab: Expander mit Funktionsschalter, per <c>IsEnabled</c> gesperrter
/// Feldbereich (URL, Anzeigename, Token) mit Hinweistext, dauerhaft sichtbarer
/// Instanz-ID/Verbindungsstatus und Speichern-und-Neuladen-Persistenz.
/// </summary>
public partial class End2EndTest
{
    /// <summary>
    /// Prüft den Abschnitt „Remote-Übersicht“: Deaktiviert sind die Editierfelder gesperrt
    /// (mit Hinweistext), Instanz-ID und Verbindungsstatus bleiben sichtbar und der
    /// Header-Status zeigt „deaktiviert“; aktiviert werden die Felder bedienbar und der
    /// Header meldet „aktiviert“. Ein Speichern-Neuladen-Zyklus beweist Persistenz von
    /// Schalter, URL, Name und Instanz-ID; abschließend wird der Ursprungszustand
    /// (deaktiviert) wiederhergestellt.
    /// </summary>
    /// <param name="mainWindow">Das Hauptfenster der Anwendung.</param>
    protected void Settings_RemoteStatusSection_TogglesAndPersists_E2E(Window mainWindow)
    {
        var settings = new SettingsView(mainWindow).ForceShow();
        settings.OpenRemoteStatus();

        // Deaktiviert: Header-Status „deaktiviert“, Editierfelder gesperrt mit Hinweistext;
        // Instanz-ID und Verbindungsstatus bleiben sichtbar.
        WaitForElement(mainWindow, cf => cf.ByName("IsRemoteStatusEnabled"), Short);
        Assert.False(settings.IsRemoteStatusEnabledChecked());
        WaitForElement(mainWindow, cf => cf.ByName("RemoteStatusUrl"), Short);
        Assert.False(settings.IsRemoteStatusUrlEnabled());
        Assert.False(settings.IsRemoteStatusSmartTokenEnabled());
        Assert.True(settings.IsRemoteStatusDisabledHintVisible());
        WaitForElement(mainWindow, cf => cf.ByName("RemoteStatusInstanceId"), Short);
        WaitForElement(mainWindow, cf => cf.ByName("RemoteStatusConnectionText"), Short);
        Assert.False(string.IsNullOrWhiteSpace(settings.GetRemoteStatusConnectionText()));

        // Der GitHub-App-Wizard ist auch ohne aktive Remote-Verbindung erreichbar und führt
        // verständlich zur fehlenden Status-Webseiten-Konfiguration, statt technisch zu scheitern.
        var disabledWizard = settings.OpenGitHubAppSetupWizard();
        Assert.Contains("Status-Webseite", disabledWizard.GetConnectionStatusText());
        disabledWizard.Cancel();
        Assert.False(settings.IsGitHubAppSetupWarningVisible());

        settings.CollapseRemoteStatus();
        Assert.Equal("deaktiviert", settings.GetRemoteStatusStatus());

        // Aktivieren: Felder werden bedienbar, Hinweis verschwindet; die Instanz-ID wird
        // mit dem Speichern vergeben (Load-/Save-Pfad, nicht beim Anhaken).
        settings.OpenRemoteStatus();
        settings.SetRemoteStatusEnabledChecked(true);
        Assert.True(settings.IsRemoteStatusUrlEnabled());
        Assert.True(settings.IsRemoteStatusSmartTokenEnabled());
        Assert.False(settings.IsRemoteStatusDisabledHintVisible());
        settings.SetRemoteStatusUrl("http://localhost:5055");
        settings.SetRemoteStatusInstanceName("E2E-Instanz");
        settings.SaveSettings();
        var instanceId = settings.GetRemoteStatusInstanceId();
        Assert.False(string.IsNullOrWhiteSpace(instanceId));
        settings.CollapseRemoteStatus();
        Assert.Equal("aktiviert", settings.GetRemoteStatusStatus());

        // Einstellungen neu laden: Schalter, URL, Name und Instanz-ID bleiben erhalten;
        // die Felder sind weiterhin bedienbar. Zugleich wird das Zwei-Token-Modell belegt:
        // Ein direkt im CredentialStore hinterlegtes Smart-Orchestrierungs-Token zeigt den
        // „bereits hinterlegt"-Indikator an seiner PasswordBox, ohne das Haupttoken zu berühren.
        var smartTokenStore = new WindowsCredentialStore();
        // Der CredentialStore ist maschineweit: Ein eventuell vorhandenes echtes Token der
        // Entwicklungsinstallation wird um den Test herum vollständig wiederhergestellt.
        var preservedSmartToken = smartTokenStore.GetCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget);
        smartTokenStore.SetCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget, "e2e-smart-token");
        try
        {
            // Der Wechsel über das Dashboard erzwingt das Neuladen der Einstellungen — erst
            // dann liest das ViewModel das extern hinterlegte Smart-Token aus dem CredentialStore.
            settings.Menu.NavigateToDashboard();
            var settingsWithSmartToken = settings.Menu.NavigateToSettings();
            settingsWithSmartToken.OpenRemoteStatus();
            Assert.True(settingsWithSmartToken.IsRemoteStatusEnabledChecked());
            Assert.True(settingsWithSmartToken.IsRemoteStatusUrlEnabled());
            Assert.True(settingsWithSmartToken.IsRemoteStatusSmartTokenEnabled());
            Assert.True(settingsWithSmartToken.IsRemoteStatusSmartTokenStoredHintVisible(),
                "das hinterlegte Smart-Token wird durch den Indikator signalisiert, ohne angezeigt zu werden");

            // Visueller Nachweis des Smart-Token-Bereichs der Remote-Übersicht (Schritt 3,
            // Zwei-Token-Modell): das geöffnete Panel mit beiden Token-Feldern und dem
            // „bereits hinterlegt"-Indikator (nur bei gesetztem SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR).
            // Der Smart-Token-Abschnitt liegt unterhalb des ersten sichtbaren Ausschnitts und wird
            // daher vor der Aufnahme in den sichtbaren Bereich gescrollt (über die Fokussierung
            // der Smart-Token-Box — WPF scrollt fokussierte Elemente automatisch sichtbar).
            ScrollElementIntoView(mainWindow, "RemoteStatusSmartToken");
            CaptureEvidence(mainWindow, "smart-orchestration-token-section.png");
            Assert.Equal("http://localhost:5055", settingsWithSmartToken.GetRemoteStatusUrl());
            Assert.Equal("E2E-Instanz", settingsWithSmartToken.GetRemoteStatusInstanceName());
            Assert.Equal(instanceId, settingsWithSmartToken.GetRemoteStatusInstanceId());
        }
        finally
        {
            smartTokenStore.DeleteCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget);
            if (!string.IsNullOrEmpty(preservedSmartToken))
                smartTokenStore.SetCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget, preservedSmartToken);
        }

        settings.Menu.NavigateToDashboard();
        var settingsReopened = settings.Menu.NavigateToSettings();
        settingsReopened.OpenRemoteStatus();

        // Ursprungszustand wiederherstellen: deaktivieren, Felder sperren, speichern.
        settingsReopened.SetRemoteStatusEnabledChecked(false);
        Assert.False(settingsReopened.IsRemoteStatusUrlEnabled());
        settingsReopened.SaveSettings();
        var settingsRestored = settingsReopened.Menu.NavigateToSettings();
        settingsRestored.OpenRemoteStatus();
        Assert.False(settingsRestored.IsRemoteStatusEnabledChecked());

        // Beobachtungsmodus (Schritt 9, Issue #511): Die Auswahl ist im selben Expander sichtbar,
        // standardmäßig steht der bisherige Abruf mit neutralem Erklärtext. Ohne erreichbare
        // GitHub-App-Einrichtung warnt der Hinweis verständlich, dass der Abruf aktiv bleibt;
        // die Auswahl ist persistent über Speichern und Neuöffnen und wird abschließend
        // wieder auf den Ursprungszustand zurückgesetzt.
        Assert.Equal(Softwareschmiede.App.ViewModels.ScmObservationModeText.InboxPull, settingsRestored.GetScmObservationMode());
        Assert.Contains("regelmäßig selbst ab", settingsRestored.GetScmObservationModeHint());

        settingsRestored.SelectScmObservationMode(Softwareschmiede.App.ViewModels.ScmObservationModeText.GitHubApp);
        var warningHint = settingsRestored.GetScmObservationModeHint();
        Assert.Contains("noch nicht bestätigt", warningHint);
        Assert.Contains("bleibt", warningHint);

        // Geometrische Assertion: Der Hinweistext läuft nicht über die Fenstergrenzen hinaus.
        var hintElement = WaitForElement(mainWindow, cf => cf.ByName("ScmObservationModeHint"), Short);
        var hintBounds = hintElement.BoundingRectangle;
        var windowBounds = mainWindow.BoundingRectangle;
        Assert.True(hintBounds.Width > 0 && hintBounds.Height > 0, "Der Modus-Hinweistext muss sichtbar sein.");
        Assert.True(hintBounds.Left >= windowBounds.Left && hintBounds.Right <= windowBounds.Right,
            "Der Modus-Hinweistext darf horizontal nicht aus dem Fenster herauslaufen.");

        // Visueller Nachweis der Modusauswahl samt Warnhinweis (nur bei gesetztem
        // SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR, siehe CaptureEvidence). Der Abschnitt liegt
        // am Ende des langen Automatisierungstabs und wird deshalb bewusst in den sichtbaren
        // Bereich gerollt, bevor der Screenshot entsteht.
        settingsRestored.ScrollAutomationToBottom();
        CaptureEvidence(mainWindow, "scm-observation-mode-github-app-warning.png");

        settingsRestored.SaveSettings();
        var settingsModeReopened = settingsRestored.Menu.NavigateToSettings();
        settingsModeReopened.OpenRemoteStatus();
        Assert.Equal(Softwareschmiede.App.ViewModels.ScmObservationModeText.GitHubApp, settingsModeReopened.GetScmObservationMode());
        Assert.Contains("noch nicht bestätigt", settingsModeReopened.GetScmObservationModeHint());

        // Ursprungszustand wiederherstellen: bisheriger Abruf, speichern, Persistenz prüfen.
        settingsModeReopened.SelectScmObservationMode(Softwareschmiede.App.ViewModels.ScmObservationModeText.InboxPull);
        Assert.Contains("regelmäßig selbst ab", settingsModeReopened.GetScmObservationModeHint());
        settingsModeReopened.SaveSettings();
        var settingsModeRestored = settingsModeReopened.Menu.NavigateToSettings();
        settingsModeRestored.OpenRemoteStatus();
        Assert.Equal(Softwareschmiede.App.ViewModels.ScmObservationModeText.InboxPull, settingsModeRestored.GetScmObservationMode());

        // Ereignis-Migrationsdiagnose (Issue #549, Schritt 2): Ein loopback-lokaler
        // Admin-API-Stub liefert dieselben JSON-Verträge wie der Status-Server. Die App wird
        // bewusst über ihre produktive HTTP-/Einstellungskette gefahren. Zuerst meldet der
        // Stub eine nicht migrierte App, danach eine migrierte; beide Zustände werden in dem
        // bereits geöffneten konsolidierten Einstellungsfenster mit Screenshots belegt.
        var credentialStore = new WindowsCredentialStore();
        using (var adminStub = new LoopbackGitHubAppAdminApiStub())
        {
            try
            {
                settingsModeRestored.Menu.NavigateToDashboard();
                ConfigureRemoteStatusStub(adminStub.BaseUrl, enabled: true);

                var unmigrated = settingsModeRestored.Menu.NavigateToSettings();
                unmigrated.OpenRemoteStatus();
                unmigrated.ScrollAutomationToBottom();
                Assert.Contains("noch nicht für alle erweiterten Ereignisse migriert", unmigrated.GetGitHubAppMigrationSummary());
                var unmigratedDetails = unmigrated.GetGitHubAppMigrationEventDetails();
                Assert.Contains("workflow_run", unmigratedDetails);
                Assert.Contains("Actions (read)", unmigratedDetails);
                Assert.Contains("Workflow runs", unmigratedDetails);
                Assert.True(unmigrated.IsGitHubAppMigrationManualVisible());
                Assert.Contains("GitHub-App-Registrierung", unmigrated.GetGitHubAppMigrationManualSteps());
                CaptureEvidence(mainWindow, "github-app-migration-unmigrated.png");

                adminStub.Migrated = true;
                unmigrated.Menu.NavigateToDashboard();
                var migrated = unmigrated.Menu.NavigateToSettings();
                migrated.OpenRemoteStatus();
                migrated.ScrollAutomationToBottom();
                Assert.Equal("Die GitHub-App ist für alle erweiterten Ereignisse migriert und kann sie zustellen.", migrated.GetGitHubAppMigrationSummary());
                Assert.Contains("workflow_run", migrated.GetGitHubAppMigrationEventDetails());
                Assert.False(migrated.IsGitHubAppMigrationManualVisible());
                CaptureEvidence(mainWindow, "github-app-migration-migrated.png");
            }
            finally
            {
                ConfigureRemoteStatusStub(adminStub.BaseUrl, enabled: false);
                credentialStore.DeleteCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget);
            }
        }

        settingsModeRestored.Menu.NavigateToDashboard();
    }

    private void ConfigureRemoteStatusStub(Uri baseUrl, bool enabled)
    {
        using var db = OpenTestDbContext();
        UpsertSetting(db, AppSettingService.RemoteStatusEnabledKey, enabled.ToString());
        UpsertSetting(db, AppSettingService.RemoteStatusUrlKey, baseUrl.ToString());
        UpsertSetting(db, AppSettingService.RemoteStatusInstanceIdKey, Guid.NewGuid().ToString("D"));
        db.SaveChanges();
        if (enabled)
            new WindowsCredentialStore().SetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget, "e2e-relay-token");
    }

    private static void UpsertSetting(Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext db, string key, string value)
    {
        var setting = db.AppSettings.SingleOrDefault(item => item.Key == key);
        if (setting is null)
        {
            setting = new AppSetting { Id = Guid.NewGuid(), Key = key };
            db.AppSettings.Add(setting);
        }

        setting.Value = value;
        setting.UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>Scrollt das benannte Element schrittweise in den sichtbaren Bereich des
    /// umgebenden ScrollViewers (WPF-Elemente implementieren kein ScrollItemPattern):
    /// pro Schritt ein kleines Inkrement über das ScrollPattern des umgebenden ScrollViewers,
    /// bis die Bounds des Elements vollständig innerhalb des ScrollViewer-Viewports liegen.
    /// Der Erfolg wird hart verifiziert: Bleibt das Element unauffindbar oder unsichtbar,
    /// scheitert der Test mit einer TimeoutException — ein „Nachweis"-Screenshot, der den
    /// Bereich verfehlt, ist damit ausgeschlossen. Elemente werden pro Iteration neu gesucht,
    /// da UIA-Elemente beim Scrollen ersetzt werden können.</summary>
    /// <param name="window">Das Hauptfenster der Anwendung.</param>
    /// <param name="automationName">Der <c>AutomationProperties.Name</c> des Zielelements —
    /// die etablierte Locator-Konvention der E2E-Tests dieses Repos (<c>ByName</c>).</param>
    /// <exception cref="TimeoutException">Das Element wurde nicht gefunden oder blieb nach
    /// dem Scrollen nicht vollständig im sichtbaren Viewport des ScrollViewers.</exception>
    private static void ScrollElementIntoView(AutomationElement window, string automationName)
    {
        // Gescrollt wird programmatisch über das ScrollPattern des umgebenden ScrollViewers
        // (derselbe Mechanismus wie in ScrollAutomationToBottom/ScrollWorkItemIntoView) — nicht
        // über die physische Maus, deren Rad nur wirkt, wenn der Zeiger tatsächlich über dem
        // ScrollViewer steht, und die parallele Nutzereingriffe anderer E2E-Läufe auf demselben
        // Desktop ins Leere laufen lassen kann. Als Sichtbarkeitsgrenze dient der tatsächliche
        // Viewport des ScrollViewers statt hartkodierter Fenster-Offsets: Ribbon-/Header-Höhen
        // fließen damit automatisch korrekt ein.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        string? failureDetail = null;
        while (DateTime.UtcNow < deadline)
        {
            var element = window.FindFirstDescendant(cf => cf.ByName(automationName));
            if (element is null)
            {
                failureDetail = $"Das Element '{automationName}' wurde im Fenster nicht gefunden.";
                Thread.Sleep(250);
                continue;
            }

            var scrollViewer = FindAncestorScrollViewer(element);
            if (scrollViewer is null)
            {
                failureDetail = $"Für das Element '{automationName}' wurde kein umgebender ScrollViewer gefunden.";
                Thread.Sleep(250);
                continue;
            }

            var viewport = scrollViewer.BoundingRectangle;
            var bounds = element.BoundingRectangle;
            var fullyVisible = !element.IsOffscreen
                && bounds.Width > 0 && bounds.Height > 0
                && bounds.Top >= viewport.Top && bounds.Bottom <= viewport.Bottom
                && bounds.Left >= viewport.Left && bounds.Right <= viewport.Right;
            if (fullyVisible)
                return;

            failureDetail = $"Das Element '{automationName}' (Bounds {bounds}, IsOffscreen={element.IsOffscreen}) "
                + $"liegt nicht vollständig im Viewport des ScrollViewers ({viewport}).";

            // Richtungsabhängig scrollen: Liegt die Elementmitte unterhalb der Viewport-Mitte,
            // wird nach unten gescrollt, sonst nach oben.
            var scrollDown = bounds.Top + (bounds.Height / 2) >= viewport.Top + (viewport.Height / 2);
            scrollViewer.Patterns.Scroll.Pattern.Scroll(
                FlaUI.Core.Definitions.ScrollAmount.NoAmount,
                scrollDown ? FlaUI.Core.Definitions.ScrollAmount.SmallIncrement : FlaUI.Core.Definitions.ScrollAmount.SmallDecrement);
            Thread.Sleep(250);
        }

        throw new TimeoutException(
            $"ScrollElementIntoView: '{automationName}' konnte nicht in den sichtbaren Bereich gescrollt werden. {failureDetail}");
    }
}
