using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.E2E.Views;
using System.Diagnostics;

namespace Softwareschmiede.Tests.E2E;

/// <summary>
/// Konsolidierter E2E-Test des konfigurierbaren Datenbankpfads: verkettet alle Wechsel-Szenarien
/// auf derselben bzw. den per Selbst-Neustart entstehenden Instanzen. Startkontext ohne
/// <c>SOFTWARESCHMIEDE_TEST_DB_PATH</c> (sonst wäre der konfigurierte Pfad niemals wirksam),
/// dafür mit <c>SOFTWARESCHMIEDE_TEST_MODE=1</c> (Testmodus-Verdrahtungen bleiben aktiv) und
/// <c>SOFTWARESCHMIEDE_TEST_BOOTSTRAP_CONFIG_PATH</c> auf eine Testdatei im Temp-Verzeichnis.
/// </summary>
public partial class End2EndTest
{
    /// <summary>
    /// Verkettete Phasen: (1) Rollback-Fehlermeldung bei geseedetem Zielkonflikt, (2) Happy Path
    /// mit „Übernehmen" inkl. Ordnungsinvarianten-Nachweis, (3) „Frisch starten", (4) „Abbrechen"
    /// im Drei-Wege-Dialog, (5) ungültiger Pfad, (6) unverändertes Speichern ohne Dialog/Neustart,
    /// (7) Wechsel auf bereits vorhandene Zieldatei ohne Abfrage, (8) Automatic-Modus ohne
    /// Pfadänderung inkl. BoundingBox-/Dialog-Geometrie-Nachweisen.
    /// </summary>
    protected async Task DatabasePathSwitch_FullChain_E2E()
    {
        var testRoot = Path.Combine(Path.GetTempPath(), "sws-dbpath-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(testRoot);
        var bootstrapPath = Path.Combine(testRoot, "bootstrap.json");

        // Der Automatic-Modus ist versionslos an das App-Basisverzeichnis gebunden. Der Test startet
        // daher bewusst eine minimale, isolierte Kopie der App im Temp-Verzeichnis: Der automatische
        // Pfad kann so real geprüft werden, ohne eine Datenbank im gemeinsamen Build-Verzeichnis
        // anzulegen oder zu verändern. Die Kopie enthält keine version.json und keine vorbestehende DB.
        var isolatedAppPath = CreateIsolatedAppCopy(testRoot);
        var automaticPath = Path.Combine(Path.GetDirectoryName(isolatedAppPath)!, "softwareschmiede.db");
        var initialPath = automaticPath;
        var blockedPath = Path.Combine(testRoot, "blocked", "softwareschmiede.db");
        var targetCopyPath = Path.Combine(testRoot, "zielkopie", "softwareschmiede.db");
        var targetFreshPath = Path.Combine(testRoot, "zielfrisch", "softwareschmiede.db");
        var targetCancelPath = Path.Combine(testRoot, "zielabbruch", "softwareschmiede.db");
        var targetExistingPath = automaticPath;
        const string projectName = "BestandProjektDbPath";

        try
        {
            // --- Seed: Bootstrap-Konfiguration mit pendingCopy, dessen Zieldatei bereits existiert ---
            Directory.CreateDirectory(Path.GetDirectoryName(blockedPath)!);
            await File.WriteAllBytesAsync(blockedPath, [1, 2, 3]);
            DatabasePathConfigurationStore.Save(new DatabasePathConfiguration
            {
                Mode = DatabasePathMode.Custom,
                CustomPath = initialPath,
                PendingCopy = new PendingDatabaseCopy
                {
                    SourcePath = initialPath,
                    TargetPath = blockedPath,
                    TempCopyPath = blockedPath + ".copying-" + Guid.NewGuid().ToString("N"),
                    PreviousMode = DatabasePathMode.Custom,
                    PreviousCustomPath = initialPath
                }
            }, bootstrapPath);

            var environment = new Dictionary<string, string?>
            {
                ["SOFTWARESCHMIEDE_TEST_MODE"] = "1",
                ["SOFTWARESCHMIEDE_TEST_DB_PATH"] = null,
                ["SOFTWARESCHMIEDE_TEST_BOOTSTRAP_CONFIG_PATH"] = bootstrapPath
            };

            LaunchApp(
                ensureDatabaseDeleted: false,
                environmentVariables: environment,
                appExecutablePathOverride: isolatedAppPath);
            UseEffectiveTestDbPath(initialPath);
            var mainWindow = WaitOnRealMainwindow(FlaUiApp);

            // --- Phase 1: Rollback-Fehlermeldung (Zielkonflikt) — App startet mit altem Pfad ---
            var errorBox = WaitForProcessWindowByTitle(FlaUiApp.ProcessId, "Datenbankübernahme fehlgeschlagen", Long);
            ClickSingleMessageBoxButton(errorBox);
            WaitForWindowClose(errorBox, Short);

            NavigateToSettings(mainWindow);
            var settings = new SettingsView(mainWindow).ForceShow();
            settings.SwitchTab("Allgemein");
            Assert.Equal(initialPath, settings.GetEffectiveDatabasePath());
            Assert.True(File.Exists(blockedPath), "Die Konflikt-Zieldatei darf nicht überschrieben worden sein.");
            Assert.Equal(3, File.ReadAllBytes(blockedPath).Length);
            NavigateBackToDashboard(mainWindow);

            // --- Phase 2: Happy Path — Datenbestand anlegen, „Übernehmen", echter Neustart ---
            NavigateToProjects(mainWindow);
            CreateProject(mainWindow, projectName);
            NavigateBackToDashboard(mainWindow);

            NavigateToSettings(mainWindow);
            settings.SwitchTab("Allgemein");
            settings.SetDatabasePathMode("Eigener Speicherort");
            settings.SetCustomDatabasePath(targetCopyPath);
            settings.ClickSaveWithoutWaiting();

            var decisionDialog = WaitForProcessWindowByTitle(FlaUiApp.ProcessId, "Datenbankübernahme", Medium);
            AssertDialogContentWithinBounds(decisionDialog);
            ClickDialogButton(decisionDialog, "DatabaseCopyDecisionCopy");

            var restartHint = WaitForProcessWindowByTitle(FlaUiApp.ProcessId, "Neustart erforderlich", Medium);
            ClickYesButton(restartHint);

            mainWindow = AttachToRestartedApp();
            UseEffectiveTestDbPath(targetCopyPath);

            // Ordnungsinvariante: neuer wirksamer Pfad UND vollständig sichtbarer Datenbestand
            // können nur gemeinsam bestehen, wenn die Kopie vor jeder eigenen Datenbankerzeugung lief.
            NavigateToProjects(mainWindow);
            WaitForElement(mainWindow, cf => cf.ByName(projectName), Medium);
            Assert.True(File.Exists(targetCopyPath), "Die kopierte Datenbank muss am neuen Zielpfad liegen.");
            Assert.True(File.Exists(initialPath), "Die alte Datenbankdatei bleibt am bisherigen Ort erhalten.");
            NavigateBackToDashboard(mainWindow);

            NavigateToSettings(mainWindow);
            settings = new SettingsView(mainWindow).ForceShow();
            settings.SwitchTab("Allgemein");
            Assert.Equal(targetCopyPath, settings.GetEffectiveDatabasePath());

            // --- Phase 3: „Frisch starten" — neuer Pfad ohne Übernahme ---
            settings.SetCustomDatabasePath(targetFreshPath);
            settings.ClickSaveWithoutWaiting();

            decisionDialog = WaitForProcessWindowByTitle(FlaUiApp.ProcessId, "Datenbankübernahme", Medium);
            AssertDialogContentWithinBounds(decisionDialog);
            ClickDialogButton(decisionDialog, "DatabaseCopyDecisionFresh");

            restartHint = WaitForProcessWindowByTitle(FlaUiApp.ProcessId, "Neustart erforderlich", Medium);
            ClickYesButton(restartHint);

            mainWindow = AttachToRestartedApp();
            UseEffectiveTestDbPath(targetFreshPath);

            NavigateToProjects(mainWindow);
            // Negativprüfung einer leeren Liste: Es gibt kein Projektelement, auf das positiv gewartet
            // werden könnte. Daher wird zuerst der Projektlisten-Container und dann das Verschwinden
            // des Ladeindikators abgewartet; erst danach ist die Liste als gerendert/aktualisiert lesbar.
            // Der Indikator „Wird geladen..." hängt am Projektlisten-Ladezustand (IsLoading), der initial
            // true ist und erst nach dem vollständigen ersten Befüllen von Projects false wird — sein
            // Verschwinden beweist daher den abgeschlossenen Endzustand der Projektliste.
            var projectTiles = WaitForElement(mainWindow, cf => cf.ByAutomationId("ProjectTilesList"), Medium);
            WaitUntilGone(mainWindow, cf => cf.ByName("Wird geladen..."), Medium);
            Assert.Null(projectTiles.FindFirstDescendant(cf => cf.ByName(projectName)));
            NavigateBackToDashboard(mainWindow);

            // --- Phase 4: „Abbrechen" im Drei-Wege-Dialog — kein Neustart, Felder zurückgesetzt ---
            var pidBeforeCancel = FlaUiApp.ProcessId;
            NavigateToSettings(mainWindow);
            settings = new SettingsView(mainWindow).ForceShow();
            settings.SwitchTab("Allgemein");
            Assert.Equal(targetFreshPath, settings.GetEffectiveDatabasePath());
            settings.SetCustomDatabasePath(targetCancelPath);
            settings.ClickSaveWithoutWaiting();

            decisionDialog = WaitForProcessWindowByTitle(FlaUiApp.ProcessId, "Datenbankübernahme", Medium);
            AssertDialogContentWithinBounds(decisionDialog);
            ClickDialogButton(decisionDialog, "DatabaseCopyDecisionCancel");
            WaitForWindowClose(decisionDialog, Short);

            Assert.Equal(pidBeforeCancel, FlaUiApp.ProcessId);
            Assert.False(FlaUiApp.HasExited, "Nach Abbruch im Dialog darf kein Neustart stattfinden.");
            // Einstellungsfelder zeigen den gespeicherten (unveränderten) Stand.
            Assert.Equal(targetFreshPath, settings.GetEffectiveDatabasePath());
            Assert.False(File.Exists(targetCancelPath), "Bei Abbruch darf keine Konfiguration/Kopie wirksam werden.");

            // --- Phase 5: Ungültiger Pfad — Fehlermeldung, kein Dialog, kein Neustart ---
            settings.SetCustomDatabasePath("relativ\\unzulaessig.db");
            settings.ClickSaveWithoutWaiting();
            var errorElement = WaitForElement(mainWindow, cf => cf.ByName("ErrorMessage"), Short);
            Assert.Contains("absoluter Pfad", GetHelpTextOrName(errorElement));
            Assert.Null(mainWindow.FindFirstDescendant(cf => cf.ByName("DatabaseCopyDecisionCopy")));
            Assert.Equal(pidBeforeCancel, FlaUiApp.ProcessId);
            settings.DiscardChanges();

            // --- Phase 6: Unverändertes Speichern — kein Dialog, kein Neustart, normale Erfolgsmeldung ---
            // (Die Normalisierung abweichender Schreibweisen desselben Pfads ist durch den Unit-Test
            // PrepareSwitch_ShouldReportNoChange_WhenPathsDifferOnlyInCasingOrForm abgedeckt.)
            settings.SwitchTab("Allgemein");
            settings.SaveSettings();
            Assert.Equal(pidBeforeCancel, FlaUiApp.ProcessId);
            Assert.False(FlaUiApp.HasExited, "Unverändertes Speichern darf keinen Neustart auslösen.");
            Assert.Equal(targetFreshPath, settings.GetEffectiveDatabasePath());

            // --- Phase 8 (vor dem letzten Neustart): BoundingBox-Geometrie der Pfadanzeige ---
            var effectivePathElement = WaitForElement(mainWindow, cf => cf.ByName("DatabaseEffectivePath"), Short);
            var elementRect = effectivePathElement.BoundingRectangle;
            var windowRect = mainWindow.BoundingRectangle;
            Assert.True(elementRect.Width > 0 && elementRect.Height > 0, "Die wirksame Pfad-Anzeige muss sichtbar sein.");
            Assert.True(elementRect.Left >= windowRect.Left && elementRect.Right <= windowRect.Right,
                "Die wirksame Pfad-Anzeige darf horizontal nicht aus dem Fenster herauslaufen.");

            // --- Phase 7: Zieldatei bereits vorhanden — keine Abfrage, direkter Neustart ---
            // Die vorhandene Zieldatei ist hier bewusst die ursprüngliche Datenbank am automatischen
            // Pfad der isolierten App-Kopie. Dadurch verbindet diese Phase den Wiederverwendungsfluss
            // direkt mit der anschließenden Automatic-Prüfung — ohne eine Datenbank im Build-Verzeichnis.
            Assert.True(File.Exists(targetExistingPath), "Die Ausgangsdatenbank am isolierten automatischen Pfad muss existieren.");
            settings.SetCustomDatabasePath(targetExistingPath);
            settings.ClickSaveWithoutWaiting();

            // Kein Drei-Wege-Dialog — es erscheint direkt der Neustart-Hinweis.
            restartHint = WaitForProcessWindowByTitle(FlaUiApp.ProcessId, "Neustart erforderlich", Medium);
            ClickYesButton(restartHint);

            mainWindow = AttachToRestartedApp();
            UseEffectiveTestDbPath(targetExistingPath);

            NavigateToProjects(mainWindow);
            WaitForElement(mainWindow, cf => cf.ByName(projectName), Medium);
            Assert.True(File.Exists(targetFreshPath), "Die bisherige Datenbank bleibt unverändert am alten Ort erhalten.");
            NavigateBackToDashboard(mainWindow);

            NavigateToSettings(mainWindow);
            settings = new SettingsView(mainWindow).ForceShow();
            settings.SwitchTab("Allgemein");
            Assert.Equal(targetExistingPath, settings.GetEffectiveDatabasePath());

            // --- Phase 8: Automatic-Modus — gleicher wirksamer Pfad, keine Abfrage/kein Neustart ---
            // Der aktuelle Custom-Pfad ist bereits exakt der automatische Pfad der isolierten App-Kopie.
            // Der Moduswechsel ändert daher nur die Konfiguration, nicht den wirksamen Pfad — der planmäßig
            // geforderte No-Change-Fluss ist so ohne gefährliche Build-Verzeichnis-Datenbank real prüfbar.
            var pidBeforeAutomatic = FlaUiApp.ProcessId;
            settings.SetDatabasePathMode("Automatisch getrennt (Standard)");
            settings.SaveSettings();

            Assert.Equal(pidBeforeAutomatic, FlaUiApp.ProcessId);
            Assert.False(FlaUiApp.HasExited, "Der Wechsel auf Automatic ohne Pfadänderung darf keinen Neustart auslösen.");
            Assert.Equal(automaticPath, settings.GetEffectiveDatabasePath());
            Assert.Equal(DatabasePathMode.Automatic, DatabasePathConfigurationStore.Load(bootstrapPath).Mode);
            var topLevelTitles = ProcessWindowEnumeration.TopLevelWindowsAndTitles(FlaUiApp.ProcessId);
            Assert.False(
                topLevelTitles.Any(frame => frame.Title is "Datenbankübernahme" or "Neustart erforderlich"),
                "Beim No-Change-Wechsel auf Automatic dürfen weder Übernahme- noch Neustartdialog erscheinen.");
        }
        finally
        {
            CloseRestartedAppAndWait();
            TryDeleteDirectory(testRoot);
        }
    }

    /// <summary>
    /// Erzeugt eine startfähige, isolierte Kopie der App im Temp-Verzeichnis. Kopiert werden die
    /// Root-Dateien des Build-Outputs, die Plugins sowie ausschließlich die unter Windows benötigten
    /// nativen Laufzeitdateien — nicht jedoch Logs, version.json oder eine etwaig vorhandene
    /// Datenbank des Build-Verzeichnisses. Dadurch ist der automatische Datenbankpfad der Kopie
    /// vollständig testisoliert.
    /// </summary>
    private static string CreateIsolatedAppCopy(string testRoot)
    {
        var sourceExePath = ResolveAppExePath();
        var sourceDirectory = Path.GetDirectoryName(sourceExePath)
            ?? throw new InvalidOperationException($"Das App-Verzeichnis konnte nicht aus '{sourceExePath}' ermittelt werden.");
        var targetDirectory = Path.Combine(testRoot, "isolated-app");
        Directory.CreateDirectory(targetDirectory);

        foreach (var sourceFile in Directory.EnumerateFiles(sourceDirectory))
        {
            var fileName = Path.GetFileName(sourceFile);
            if (fileName.Equals("version.json", StringComparison.OrdinalIgnoreCase)
                || fileName.StartsWith("softwareschmiede.db", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            File.Copy(sourceFile, Path.Combine(targetDirectory, fileName), overwrite: true);
        }

        CopyDirectoryIfExists(
            Path.Combine(sourceDirectory, "plugins"),
            Path.Combine(targetDirectory, "plugins"));
        CopyDirectoryIfExists(
            Path.Combine(sourceDirectory, "runtimes", "win-x64"),
            Path.Combine(targetDirectory, "runtimes", "win-x64"));

        var isolatedExePath = Path.Combine(targetDirectory, Path.GetFileName(sourceExePath));
        if (!File.Exists(isolatedExePath))
        {
            throw new FileNotFoundException($"Die isolierte App-Kopie wurde nicht vollständig erzeugt: {isolatedExePath}");
        }

        return isolatedExePath;
    }

    private static void CopyDirectoryIfExists(string sourceDirectory, string targetDirectory)
    {
        if (!Directory.Exists(sourceDirectory))
            return;

        foreach (var directory in Directory.EnumerateDirectories(sourceDirectory, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(directory.Replace(sourceDirectory, targetDirectory, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var file in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories))
        {
            var targetFile = file.Replace(sourceDirectory, targetDirectory, StringComparison.OrdinalIgnoreCase);
            Directory.CreateDirectory(Path.GetDirectoryName(targetFile)!);
            File.Copy(file, targetFile, overwrite: true);
        }
    }

    /// <summary>Prüft die Geometrie des Drei-Wege-Dialogs: Alle sichtbaren Texte und Schaltflächen
    /// müssen vollständig innerhalb der Dialoggrenzen liegen.</summary>
    private static void AssertDialogContentWithinBounds(Window dialog)
    {
        var dialogBounds = dialog.BoundingRectangle;
        var elements = dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
            .Concat(dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)))
            .Where(element => !element.IsOffscreen)
            .ToArray();

        var violations = elements
            .Select(element => new { element.Name, Bounds = element.BoundingRectangle })
            .Where(x => x.Bounds.Width > 0 && x.Bounds.Height > 0)
            .Where(x => x.Bounds.Left < dialogBounds.Left
                || x.Bounds.Top < dialogBounds.Top
                || x.Bounds.Right > dialogBounds.Right
                || x.Bounds.Bottom > dialogBounds.Bottom)
            .Select(x => $"'{x.Name}' ({x.Bounds.Left},{x.Bounds.Top},{x.Bounds.Right},{x.Bounds.Bottom})")
            .ToArray();

        Assert.True(
            violations.Length == 0,
            $"Dialoginhalt läuft aus den Dialoggrenzen ({dialogBounds.Left},{dialogBounds.Top},{dialogBounds.Right},{dialogBounds.Bottom}): {string.Join(", ", violations)}");
    }

    /// <summary>Wartet auf ein Top-Level-Fenster des Test-App-Prozesses mit exakt dem erwarteten Titel.</summary>
    private Window WaitForProcessWindowByTitle(int processId, string title, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                foreach (var frame in ProcessWindowEnumeration.TopLevelWindowsAndTitles(processId))
                {
                    if (!string.Equals(frame.Title, title, StringComparison.Ordinal))
                        continue;

                    var window = Automation.FromHandle(frame.Hwnd)?.AsWindow();
                    if (window is not null)
                        return window;
                }
            }
            catch (FlaUI.Core.Exceptions.FlaUIException)
            {
                // Fenster können zwischen Enumeration und Element-Erzeugung verschwinden.
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // Transienter UIA-Fehler — nächster Schleifendurchlauf versucht erneut.
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException(
            $"Das Fenster '{title}' des Test-App-Prozesses {processId} erschien nicht innerhalb von {timeout.TotalSeconds}s.");
    }

    /// <summary>Klickt den einzigen Button eines MessageBox-Fensters (OK-Box).</summary>
    private static void ClickSingleMessageBoxButton(Window messageBox)
    {
        var button = messageBox.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button))
            ?? throw new InvalidOperationException("Kein Button im Meldungsfenster gefunden.");
        button.AsButton().ClickInForeground();
    }

    /// <summary>Klickt den Ja/Yes-Button eines YesNo-Meldungsfensters (locale-robust).</summary>
    private static void ClickYesButton(Window messageBox)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var buttons = messageBox.FindAllDescendants(cf => cf.ByControlType(ControlType.Button));
            var yesButton = buttons.FirstOrDefault(b =>
                string.Equals(b.Name, "Ja", StringComparison.OrdinalIgnoreCase)
                || string.Equals(b.Name, "Yes", StringComparison.OrdinalIgnoreCase));
            if (yesButton is not null)
            {
                yesButton.AsButton().ClickInForeground();
                return;
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException("Der Ja/Yes-Button des Meldungsfensters wurde nicht gefunden.");
    }

    /// <summary>Klickt einen Button eines WPF-Dialogfensters anhand seines AutomationProperties.Name.</summary>
    private static void ClickDialogButton(Window dialog, string automationName)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var button = dialog.FindFirstDescendant(cf => cf.ByName(automationName));
            if (button is not null)
            {
                button.AsButton().ClickInForeground();
                return;
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException($"Der Dialog-Button '{automationName}' wurde nicht gefunden.");
    }

    /// <summary>Wartet, bis ein Fenster geschlossen ist (nicht mehr erreichbar).</summary>
    private static void WaitForWindowClose(Window window, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (window.IsOffscreen || window.BoundingRectangle.Width == 0)
                    return;

                // Aktualisierungsversuch: wirft, sobald das Fenster nicht mehr existiert.
                _ = window.Name;
            }
            catch (Exception)
            {
                return;
            }

            Thread.Sleep(150);
        }

        throw new TimeoutException(
            $"Das Fenster '{window.Name}' wurde nicht innerhalb von {timeout.TotalSeconds}s geschlossen.");
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"E2E_DatabasePathSettings: Temp-Verzeichnis konnte nicht gelöscht werden: {ex}");
        }
    }
}
