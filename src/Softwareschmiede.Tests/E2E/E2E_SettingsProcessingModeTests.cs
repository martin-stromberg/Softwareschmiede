using FlaUI.Core.AutomationElements;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Tests.E2E.Views;

namespace Softwareschmiede.Tests.E2E;

/// <summary>
/// Konsolidierter FlaUI-Abnahmetest des globalen Verarbeitungsmodus-Schalters: klassische
/// Standardansicht, fail-closed-Verweigerung der smarten Aktivierung ohne Persistenz,
/// smarte Einstellungsansicht sowie kontrollierter Rückwechsel in die klassische Überwachung
/// mit Resume-Watermark. Alle drei visuellen Nachweise entstehen in demselben App-Lebenszyklus.
/// </summary>
public partial class End2EndTest
{
    /// <summary>
    /// Prüft den vollständigen sichtbaren Modusdialog in einer einzigen App-Instanz. Die Aktivierung
    /// der smarten Orchestrierung wird in der Testumgebung erwartungsgemäß fail-closed verweigert,
    /// weil keine bestätigte GitHub-App-Migration und keine zertifizierte native Copilot-Installation
    /// vorliegen. Für die anschließende Rückwechsel-Abnahme wird der bereits wirksame smarte
    /// Ausgangszustand direkt in der Testdatenbank hergestellt; der Rückwechsel selbst läuft wieder
    /// vollständig über die echte UI und den produktiven Moduswechsel-Dienst.
    /// </summary>
    [Fact]
    public async Task Settings_ProcessingMode_GatingSmartViewAndClassicReturn_E2E()
    {
        var app = LaunchApp(true);
        try
        {
            var mainWindow = WaitOnRealMainwindow(app);
            var settings = new SettingsView(mainWindow).ForceShow();
            settings.ExecuteOpenWorkItems();

            // Klassischer Standard: Der neue Schalter steht über den klassischen Dimensionen;
            // Kontomodus, Keyword und Prompt-Anhänge bleiben sichtbar, die smarten Optionen ruhen.
            Assert.Equal("Klassische Überwachung", WaitForProcessingMode(mainWindow, "Klassische Überwachung"));
            Assert.True(settings.IsClassicMonitoringModeVisible());
            Assert.True(settings.IsClassicMonitoringToggleVisible());
            Assert.True(settings.IsMaxParallelExecutionsVisible());
            Assert.True(settings.IsTriggerKeywordAreaVisible());
            Assert.True(settings.IsPromptAppendAreaVisible());
            Assert.False(settings.IsSmartOrchestrationAreaVisible());
            Assert.Contains("klassisch überwacht", settings.GetProcessingModeHint(), StringComparison.Ordinal);
            AssertWithinWindow(mainWindow, WaitForElement(mainWindow, cf => cf.ByName("ScmProcessingModeHint"), Short), "klassischer Modus-Hinweis");
            CaptureEvidence(mainWindow, "settings-mode-classic.png");

            // Smarte Auswahl zeigt sofort die zugehörige, verständlich erklärte Ansicht. Beim
            // Speichern greift das fail-closed-Gating vor jedem anderen Schreiben: Der bisherige
            // Modus bleibt persistent klassisch und der Ablehnungsgrund ist sichtbar.
            settings.SelectProcessingMode("Smarte Orchestrierung");
            Assert.False(settings.IsClassicMonitoringModeVisible());
            Assert.False(settings.IsClassicMonitoringToggleVisible());
            Assert.False(settings.IsMaxParallelExecutionsVisible());
            Assert.True(settings.IsSmartOrchestrationAreaVisible());
            Assert.Contains("GitHub Copilot CLI", settings.GetOrchestrationPlugin(), StringComparison.Ordinal);
            Assert.Contains("keinen Fallback", settings.GetProcessingModeHint(), StringComparison.Ordinal);
            Assert.Contains("Voraussetzungen", settings.GetSmartOrchestrationGateText(), StringComparison.Ordinal);
            Assert.Contains("UTF-8-Bytes", settings.GetOrchestrationPromptByteCount(), StringComparison.Ordinal);
            AssertWithinWindow(mainWindow, WaitForElement(mainWindow, cf => cf.ByName("OrchestrationPluginCombo"), Short), "smarte Einstellungsfläche");

            settings.ClickSaveWithoutWaiting();
            var errorText = WaitForErrorText(mainWindow);
            Assert.Contains("Smarte Orchestrierung kann nicht aktiviert werden", errorText, StringComparison.Ordinal);
            Assert.Contains("Verarbeitungsmodus", errorText, StringComparison.Ordinal);
            var gateText = settings.GetSmartOrchestrationGateText();
            Assert.True(gateText.Contains("GitHub-App", StringComparison.Ordinal) || gateText.Contains("copilot.exe", StringComparison.Ordinal),
                "Die Verweigerung muss inline einen fachlich verständlichen fehlenden Gate-Nachweis nennen.");
            Assert.Equal("0", ReadSetting(AppSettingService.ScmProcessingModeKey));
            AssertWithinWindow(mainWindow, WaitForElement(mainWindow, cf => cf.ByName("ErrorMessage"), Short), "Gate-Verweigerung");
            CaptureEvidence(mainWindow, "settings-mode-smart-denied.png");

            // Die Verweigerung ist dokumentiert; vor dem Navigieren wird sie durch einen erneut
            // erfolgreichen klassischen Speichervorgang fachlich zurückgesetzt.
            settings.SelectProcessingMode("Klassische Überwachung");
            settings.SaveSettings();

            // Wirksamer smarter Ausgangszustand für die Rückwechsel-Abnahme. Das Umgehen der
            // Aktivierung ist hier bewusster Testaufbau, weil die reale Zertifizierung und eine
            // migrierte GitHub-App nicht Teil dieser UI-Abnahme sind; beide sind separat durch
            // Unit-/Integrationstests und den eben geprüften Verweigerungspfad abgedeckt.
            await UpsertSettingAsync(AppSettingService.ScmProcessingModeKey, ((int)ScmProcessingMode.SmartOrchestration).ToString(System.Globalization.CultureInfo.InvariantCulture));
            await UpsertSettingAsync(AppSettingService.ScmOrchestrationPluginKey, AppSettingService.DefaultOrchestrationPluginId);
            mainWindow = RestartAppPreservingDatabase();
            settings = new SettingsView(mainWindow).ForceShow();
            settings.ExecuteOpenWorkItems();

            Assert.Equal("Smarte Orchestrierung", WaitForProcessingMode(mainWindow, "Smarte Orchestrierung"));
            Assert.True(settings.IsSmartOrchestrationAreaVisible());
            Assert.False(settings.IsClassicMonitoringModeVisible());
            Assert.False(settings.IsClassicMonitoringToggleVisible());
            Assert.False(settings.IsMaxParallelExecutionsVisible());
            Assert.False(settings.IsTriggerKeywordAreaVisible());
            Assert.False(settings.IsPromptAppendAreaVisible());
            Assert.Contains("vollständig außer Kraft", settings.GetProcessingModeHint(), StringComparison.Ordinal);
            AssertWithinWindow(mainWindow, WaitForElement(mainWindow, cf => cf.ByName("OrchestrationPluginCombo"), Short), "Orchestrierungs-Plugin-Auswahl");
            AssertWithinWindow(mainWindow, WaitForElement(mainWindow, cf => cf.ByName("OrchestrationPromptBox"), Short), "globaler Orchestrierungs-Prompt");
            CaptureEvidence(mainWindow, "settings-mode-smart.png");

            // Rückwechsel über die echte UI: Der produktive Dienst persistiert klassisch und den
            // Resume-Watermark gemeinsam und startet den kontrollierten Abschluss. Ohne Projekte/
            // Sessions ist der Abschluss sofort leer; die sichtbare klassische Dimension kehrt zurück.
            var beforeSwitchMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            settings.SelectProcessingMode("Klassische Überwachung");
            Assert.True(settings.IsClassicMonitoringModeVisible());
            Assert.False(settings.IsSmartOrchestrationAreaVisible());
            settings.ClickSaveWithoutWaiting();
            var watermarkText = WaitForClassicModeWatermark();
            var watermarkDetectedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            Assert.Equal("0", ReadSetting(AppSettingService.ScmProcessingModeKey));
            Assert.True(long.TryParse(watermarkText, out var watermarkMs), "Der Rückwechsel muss einen numerischen Resume-Watermark persistieren.");
            Assert.InRange(watermarkMs, beforeSwitchMs - 2_000, watermarkDetectedMs + 2_000);

            settings.Menu.NavigateToDashboard();
            settings = new SettingsView(mainWindow).ForceShow();
            settings.ExecuteOpenWorkItems();
            Assert.Equal("Klassische Überwachung", WaitForProcessingMode(mainWindow, "Klassische Überwachung"));
            Assert.True(settings.IsClassicMonitoringModeVisible());
            Assert.True(settings.IsClassicMonitoringToggleVisible());
            Assert.True(settings.IsMaxParallelExecutionsVisible());
            Assert.False(settings.IsSmartOrchestrationAreaVisible());
        }
        finally
        {
            FlaUiApp.Close();
        }
    }

    /// <summary>
    /// Abnahme der Devin-Pluginoption in einer einzigen realen App-Instanz (Schritt 92/107):
    /// sichtbare und auswählbare Devin-Option mit pluginabhängigem Erklär-/Hinweistext,
    /// sichtbarer Wartezustand während der manuell gehaltenen Zertifizierungsprobe, echter Klick
    /// auf „Probe abbrechen“ mit cancellation-echtem Marker ohne Ergebnis/Cache und unveränderter
    /// Auswahl, negatives Gate mit verständlichem Grund sowie positives Gate mit persistierter
    /// Devin-Auswahl. Die Probe selbst läuft über den produktiven UI-Pfad; lediglich der
    /// Zertifizierungsdienst und das Agentenbackend sind testmode-deterministisch gesteuert,
    /// die GitHub-App-Gate-Seite wird über den produktiven HTTP-Pfad des Loopback-Stubs bedient.
    /// </summary>
    [Fact]
    public async Task Settings_ProcessingMode_DevinProbeWaitCancelAndGate_E2E()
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
            var settings = new SettingsView(mainWindow).ForceShow();
            settings.ExecuteOpenWorkItems();

            // (1) Devin-Option ist im zertifizierten Katalog sichtbar und auswählbar; Erklär-,
            // Gate- und Modushinweistext sind pluginabhängig und nennen jeweils das richtige Plugin.
            settings.SelectProcessingMode("Smarte Orchestrierung");
            var options = settings.GetOrchestrationPluginOptions();
            Assert.Contains(options, x => x.Contains("Devin ACP", StringComparison.Ordinal));
            Assert.Contains(options, x => x.Contains("GitHub Copilot CLI", StringComparison.Ordinal));
            Assert.Contains("GitHub Copilot CLI", settings.GetOrchestrationPlugin(), StringComparison.Ordinal);
            Assert.Contains("zertifizierte native GitHub Copilot CLI", settings.GetSmartOrchestrationGateText(), StringComparison.Ordinal);
            Assert.Contains("Copilot", settings.GetOrchestrationPluginExplanation(), StringComparison.Ordinal);

            settings.SelectOrchestrationPlugin("Devin ACP");
            Assert.Contains("Devin ACP", settings.GetOrchestrationPlugin(), StringComparison.Ordinal);
            Assert.Contains("Aktivierungsprobe der installierten Devin CLI", settings.GetSmartOrchestrationGateText(), StringComparison.Ordinal);
            Assert.Contains("Aktivierungsprobe", settings.GetOrchestrationPluginExplanation(), StringComparison.Ordinal);
            Assert.Contains("Devin CLI orchestriert", settings.GetProcessingModeHint(), StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "settings-devin-option.png");

            // (2) Wartezustand: Die manuell gehaltene Probe zeigt den verständlichen Wartetext,
            // deaktiviert die Plugin-Auswahl und bietet ausschließlich den kontrollierten Abbruch an.
            WriteOrchestrationControl(controlPath, "{\"certification\":{\"devin-acp\":{\"manualHold\":true}}}");
            settings.ClickSaveWithoutWaiting();
            await WaitForFileTextAsync(recordingPath, "certification-start plugin=devin-acp");
            var waitText = string.Empty;
            var waitDeadline = DateTime.UtcNow + Medium;
            while (DateTime.UtcNow < waitDeadline && string.IsNullOrWhiteSpace(waitText))
            {
                waitText = settings.GetCertificationProbeWaitText();
                if (string.IsNullOrWhiteSpace(waitText))
                    Thread.Sleep(150);
            }

            Assert.False(string.IsNullOrWhiteSpace(waitText), "Der Zertifizierungs-Wartezustand muss während der laufenden Probe sichtbar sein.");
            Assert.True(settings.IsCancelCertificationProbeVisible(), "Die Schaltfläche „Probe abbrechen“ muss während der Probe sichtbar sein.");
            Assert.False(settings.IsOrchestrationPluginComboEnabled(), "Die Plugin-Auswahl ist während der laufenden Probe deaktiviert.");
            CaptureEvidence(mainWindow, "settings-devin-probe-wait.png");

            // (3) Echter Klick auf „Probe abbrechen“: cancellation-echtes Ende ohne Ergebnis,
            // ohne certification-end, ohne Cache und mit unveränderter wirksamer Auswahl.
            settings.ClickCancelCertificationProbe();
            await WaitForFileTextAsync(recordingPath, "certification-cancelled plugin=devin-acp");
            var recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            Assert.DoesNotContain("certification-end plugin=devin-acp", recording, StringComparison.Ordinal);
            // Der bewusste Abbruch ist kein Fehler: Er erscheint über den neutralen
            // Bestätigungskanal, nicht im roten Fehlerbanner.
            var cancelNotice = WaitForSuccessTextContaining(mainWindow, "Aktivierungsprobe wurde abgebrochen");
            Assert.Contains("unverändert", cancelNotice, StringComparison.Ordinal);
            Assert.Equal("0", ReadSetting(AppSettingService.ScmProcessingModeKey));
            CaptureEvidence(mainWindow, "settings-devin-probe-cancelled.png");

            // (4) Kein Cache des Abbruchs: Das erneute Speichern startet eine neue Probe.
            // Das negative Gate zeigt den verständlichen geheimnisfreien Grund und persistiert nichts.
            WriteOrchestrationControl(controlPath, "{\"certification\":{\"devin-acp\":{\"result\":\"failure\",\"reason\":\"Testharness-Zertifizierungsgrund E2E\",\"checkId\":\"e2e-negative\"}}}");
            settings.ClickSaveWithoutWaiting();
            await WaitForFileTextAsync(recordingPath, "certification-end plugin=devin-acp result=failure");
            var negativeError = WaitForErrorText(mainWindow);
            Assert.Contains("nicht aktiviert", negativeError, StringComparison.Ordinal);
            Assert.DoesNotContain("e2e-negative", negativeError, StringComparison.Ordinal);
            // Die vollständigen Verweigerungsgründe stehen entdoppelt an genau einer Stelle:
            // inline im Abschnitt „Verarbeitungsmodus" mit Aufzählungspunkten — das Fehlerbanner
            // trägt nur die Überschrift mit Verweis auf diese Stelle.
            Assert.Contains("Abschnitt", negativeError, StringComparison.Ordinal);
            var negativeGateText = WaitForGateTextContaining(settings, "Testharness-Zertifizierungsgrund E2E");
            Assert.DoesNotContain("e2e-negative", negativeGateText, StringComparison.Ordinal);
            Assert.Equal("0", ReadSetting(AppSettingService.ScmProcessingModeKey));

            // Die strukturierte Prüfpunkt-ID bleibt aus der primären Anwendermeldung heraus,
            // ist aber supporttauglich über den zugeklappten Diagnosebereich zugänglich.
            var diagnosticsExpander = WaitForElement(mainWindow, cf => cf.ByName("SmartOrchestrationGateDiagnosticsExpander"), Short);
            diagnosticsExpander.Patterns.ExpandCollapse.Pattern.Expand();
            var diagnosticsText = WaitForElement(mainWindow, cf => cf.ByName("SmartOrchestrationGateDiagnosticsText"), Medium);
            var diagnosticsValue = diagnosticsText.HelpText ?? diagnosticsText.Name ?? string.Empty;
            Assert.Contains("Prüfpunkt der Plugin-Kompatibilitätsprobe", diagnosticsValue, StringComparison.Ordinal);
            Assert.Contains("e2e-negative", diagnosticsValue, StringComparison.Ordinal);
            recording = await File.ReadAllTextAsync(recordingPath, TestContext.Current.CancellationToken);
            var startCount = recording.Split("certification-start plugin=devin-acp", StringSplitOptions.None).Length - 1;
            Assert.True(startCount >= 2, "Der Abbruch darf nicht gecacht werden — jede neue Probe startet erneut.");
            CaptureEvidence(mainWindow, "settings-devin-gate-negative.png");

            // (5) Positives Gate: bestandene Probe + migrierte GitHub-App persistieren Modus und
            // Plugin-Auswahl atomar über den produktiven Moduswechsel-Dienst.
            WriteOrchestrationControl(controlPath, "{\"certification\":{\"devin-acp\":{\"result\":\"success\"}}}");
            settings.ClickSaveWithoutWaiting();
            await WaitForFileTextAsync(recordingPath, "certification-end plugin=devin-acp result=success");
            var persistDeadline = DateTime.UtcNow + Medium;
            string? persistedMode = null;
            while (DateTime.UtcNow < persistDeadline)
            {
                persistedMode = ReadSetting(AppSettingService.ScmProcessingModeKey);
                if (persistedMode == ((int)ScmProcessingMode.SmartOrchestration).ToString(System.Globalization.CultureInfo.InvariantCulture))
                    break;
                Thread.Sleep(150);
            }

            Assert.Equal(((int)ScmProcessingMode.SmartOrchestration).ToString(System.Globalization.CultureInfo.InvariantCulture), persistedMode);
            Assert.Equal("devin-acp", ReadSetting(AppSettingService.ScmOrchestrationPluginKey));
            // Der Nachweis zeigt den abgeschlossenen Endzustand: Die Erfolgsmeldung des
            // Speicherns steht, der Probe-Wartezustand ist verschwunden und die überholten
            // Verweigerungsgründe des negativen Versuchs sind aus dem Gate-Bereich verschwunden.
            WaitForSuccessTextContaining(mainWindow, "gespeichert");
            var positiveGateText = settings.GetSmartOrchestrationGateText() ?? string.Empty;
            Assert.DoesNotContain("Testharness-Zertifizierungsgrund", positiveGateText, StringComparison.Ordinal);
            CaptureEvidence(mainWindow, "settings-devin-gate-positive.png");
        }
        finally
        {
            ConfigureRemoteStatusStub(adminStub.BaseUrl, enabled: false);
            FlaUiApp.Close();
        }
    }

    /// <summary>Schreibt die Orchestrierungs-Teststeuerdatei atomar (temporäre Datei plus
    /// Ersetzen), damit die zyklisch lesende App niemals eine halb geschriebene Datei sieht.</summary>
    private static void WriteOrchestrationControl(string controlPath, string json)
    {
        var temporary = controlPath + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, controlPath, overwrite: true);
    }

    private string WaitForProcessingMode(Window mainWindow, string expectedLabel)
    {
        var box = WaitForElement(mainWindow, cf => cf.ByName("Verarbeitungsmodus").And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.ComboBox)), Short);
        ElementWaitHelper.WaitForSelectedComboBoxItem(box, expectedLabel, Short);
        return box.AsComboBox().SelectedItem?.Name ?? string.Empty;
    }

    private string? ReadSetting(string key)
    {
        using var db = OpenTestDbContext();
        return db.AppSettings.SingleOrDefault(x => x.Key == key)?.Value;
    }

    private async Task UpsertSettingAsync(string key, string value)
    {
        await using var db = OpenTestDbContext();
        var row = db.AppSettings.SingleOrDefault(x => x.Key == key);
        if (row is null)
        {
            db.AppSettings.Add(new AppSetting { Id = Guid.NewGuid(), Key = key, Value = value, UpdatedAt = DateTimeOffset.UtcNow });
        }
        else
        {
            row.Value = value;
            row.UpdatedAt = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync();
    }

    private string WaitForClassicModeWatermark()
    {
        var deadline = DateTime.UtcNow + Long;
        while (DateTime.UtcNow < deadline)
        {
            var mode = ReadSetting(AppSettingService.ScmProcessingModeKey);
            var watermark = ReadSetting(AppSettingService.ScmClassicResumeWatermarkUtcKey);
            if (mode == "0" && long.TryParse(watermark, out _))
                return watermark!;
            Thread.Sleep(150);
        }

        using (var db = OpenTestDbContext())
        {
            var rows = db.AppSettings.Where(x => x.Key.StartsWith("scm.processing"))
                .Select(x => x.Key + "=" + x.Value)
                .ToArray();
            throw new TimeoutException($"Der Rückwechsel persistierte Modus/Resume-Watermark nicht rechtzeitig ({string.Join(", ", rows)}).");
        }
    }

    private string WaitForSuccessTextContaining(Window mainWindow, string expectedSubstring)
    {
        var deadline = DateTime.UtcNow + Medium;
        while (DateTime.UtcNow < deadline)
        {
            var elements = mainWindow.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Text));
            foreach (var element in elements)
            {
                var text = element.Name ?? string.Empty;
                if (text.Contains(expectedSubstring, StringComparison.Ordinal))
                    return text;
            }
            Thread.Sleep(100);
        }
        throw new TimeoutException($"Die neutrale Bestätigungsmeldung mit „{expectedSubstring}“ erschien nicht.");
    }

    private string WaitForErrorText(Window mainWindow)
    {
        var deadline = DateTime.UtcNow + Medium;
        while (DateTime.UtcNow < deadline)
        {
            var element = mainWindow.FindFirstDescendant(cf => cf.ByName("ErrorMessage"));
            var text = element?.HelpText ?? element?.Name ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(text))
                return text;
            Thread.Sleep(100);
        }
        throw new TimeoutException("Die Gate-Verweigerung erschien nicht im Fehlerbanner.");
    }

    /// <summary>Wartet, bis der inline im Abschnitt „Verarbeitungsmodus" geführte Gate-Text den
    /// erwarteten Verweigerungsgrund enthält, und liefert den vollständigen Text zurück.</summary>
    private string WaitForGateTextContaining(SettingsView settings, string expectedSubstring)
    {
        var deadline = DateTime.UtcNow + Medium;
        var text = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            text = settings.GetSmartOrchestrationGateText() ?? string.Empty;
            if (text.Contains(expectedSubstring, StringComparison.Ordinal))
                return text;
            Thread.Sleep(100);
        }
        throw new TimeoutException($"Der Gate-Text im Abschnitt „Verarbeitungsmodus“ enthielt „{expectedSubstring}“ nicht rechtzeitig (zuletzt: „{text}“).");
    }

    private static void AssertWithinWindow(Window mainWindow, AutomationElement element, string description)
    {
        var bounds = element.BoundingRectangle;
        var windowBounds = mainWindow.BoundingRectangle;
        Assert.True(bounds.Width > 0 && bounds.Height > 0, $"{description} muss sichtbar gerendert sein.");
        Assert.True(bounds.Left >= windowBounds.Left && bounds.Right <= windowBounds.Right
            && bounds.Top >= windowBounds.Top && bounds.Bottom <= windowBounds.Bottom,
            $"{description} darf nicht aus den Fenstergrenzen herauslaufen (Element {bounds}, Fenster {windowBounds}).");
    }
}
