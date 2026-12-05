using FlaUI.Core.AutomationElements;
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
        Assert.False(settings.IsRemoteStatusDisabledHintVisible());
        settings.SetRemoteStatusUrl("http://localhost:5055");
        settings.SetRemoteStatusInstanceName("E2E-Instanz");
        settings.SaveSettings();
        var instanceId = settings.GetRemoteStatusInstanceId();
        Assert.False(string.IsNullOrWhiteSpace(instanceId));
        settings.CollapseRemoteStatus();
        Assert.Equal("aktiviert", settings.GetRemoteStatusStatus());

        // Einstellungen neu laden: Schalter, URL, Name und Instanz-ID bleiben erhalten;
        // die Felder sind weiterhin bedienbar.
        var settingsReopened = settings.Menu.NavigateToSettings();
        settingsReopened.OpenRemoteStatus();
        Assert.True(settingsReopened.IsRemoteStatusEnabledChecked());
        Assert.True(settingsReopened.IsRemoteStatusUrlEnabled());
        Assert.Equal("http://localhost:5055", settingsReopened.GetRemoteStatusUrl());
        Assert.Equal("E2E-Instanz", settingsReopened.GetRemoteStatusInstanceName());
        Assert.Equal(instanceId, settingsReopened.GetRemoteStatusInstanceId());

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
        // SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR, siehe CaptureEvidence).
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

        settingsModeRestored.Menu.NavigateToDashboard();
    }
}
