# Code-Review

## Ergebnis

**Status:** Befunde vorhanden

Vorbemerkung: Die acht kritischen Designinvarianten aus dem Plan werden eingehalten — Kopierabarbeitung als erster Schritt von `StartupAsync` vor `Host.CreateDefaultBuilder` (`App.xaml.cs` Z. 81–92), `Pooling=False` in beiden Backup-Verbindungen (`PendingDatabaseCopyProcessor.CopyDatabaseAsync`), Backup in `<ziel>.copying-<guid>` mit `File.Move(overwrite: false)` als Commit-Point inkl. Seitendateien-Bereinigung, atomare Speicherung im `DatabasePathConfigurationStore` (tmp + Move), exception-breite Fehlerbehandlung im Processor ohne Unstartbarkeits-Schleife, bounded Wait (60 s) nur bei vorhandener Kopie mit Timeout → Rollback, höchste Priorität von `SOFTWARESCHMIEDE_TEST_DB_PATH` im `DatabasePathResolver`, Pfadgleichheit über `GetFullPath` + `OrdinalIgnoreCase` (`DatabasePathSwitchService.ArePathsEqual`). Die Befunde betreffen Nebenaspekte.

## Befunde

### SettingsViewModel.cs (SettingsViewModel)

- **Fehlerbehandlung / irreführender Dialogfluss** — In `ApplyDatabasePathSwitchAsync` (Fall `DatabasePathSwitchStatus.RestartRequired`) wird `_dialogService.ConfirmDialog(...)` als reine Hinweisanzeige missbraucht: `ConfirmDialog` zeigt einen Ja/Nein-Dialog (`MessageBoxButton.YesNo`, siehe `WpfDialogService.ConfirmDialog`), dessen Ergebnis vollständig ignoriert wird — der Neustart erfolgt auch bei „Nein“. Der Anwender wird eine Entscheidung gefragt, die keine Wirkung hat.

  Empfehlung: Entweder einen reinen OK-Hinweisdialog verwenden (z. B. `IDialogService` um eine Informationsmethode mit `MessageBoxButton.OK` erweitern) oder die Nein-Antwort tatsächlich behandeln (kein automatischer Neustart, Hinweis auf manuellen Neustart).

- **Testqualität / fehlende Testabdeckung** — Die neue Orchestrationslogik des ViewModels ist unit-testseitig nicht abgedeckt: kein Test für `ValidateCustomDatabasePath` (Pflichtfeld, relativer Pfad, ungültige Zeichen, fehlende `.db`-Endung — nur der Relative-Pfad-Zweig ist indirekt über den E2E-Test abgedeckt) und kein Test der Statusbehandlung in `ApplyDatabasePathSwitchAsync` (`RestartRequired` ruft `IApplicationRestartService.Restart()` auf; `InvalidTarget`/`SaveFailed` setzen `ErrorMessage` ohne Neustart; `Cancelled` setzt die Felder auf den gespeicherten Stand zurück; Fehlschlag des Neustarts → Fehlermeldung). Die vorhandenen `DatabasePathSettingsTestMocks` liefern die Infrastruktur dafür bereits, werden aber nur als neutraler Default verdrahtet.

  Empfehlung: Unit-Tests für die genannten Branches ergänzen — sie sind mit den vorhandenen Mocks kostengünstig und decken Verhalten ab, das der konsolidierte E2E-Test nur punktuell erreicht.

### E2E_DatabasePathSettings.cs (End2EndTest)

- **Testqualität / wirkungslose Verifikation** — `WaitForWindowClose` (Z. 294–314) kehrt nach Ablauf des Timeouts still zurück, statt fehlzuschlagen: Verlässt die Schleife die Deadline, ohne dass das Fenster geschlossen wurde, endet die Methode ohne jede Assertion. Beide Aufrufstellen (Schließen der Rollback-MessageBox, Schließen des Abbruch-Dialogs) verifizieren damit faktisch nichts — ein nicht schließender Dialog bliebe unentdeckt.

  Empfehlung: Nach der Schleife eine `TimeoutException` werfen (analog zu den übrigen Wait-Helfern in derselben Datei), damit der Helfer seinem Namen entsprechend das Schließen garantiert.

### DatabasePathSwitchService.cs (DatabasePathSwitchService) / IDatabasePathSwitchService.cs

- **Toter Code / unbenutzter Parameter** — Der `CancellationToken ct` von `PrepareSwitchAsync` wird im Methodenrumpf nie verwendet: keine Weitergabe, kein `ThrowIfCancellationRequested`, auch nicht rund um den Dialog-Callback. Damit ist der Parameter an der Interface-Signatur deklarierte, aber nicht existente Funktionalität — Aufrufer (z. B. `SettingsViewModel`) übergeben den Token in der Erwartung, er wirke.

  Empfehlung: Entweder den Token tatsächlich einsetzen (mindestens `ct.ThrowIfCancellationRequested()` vor dem Speichern der Konfiguration, damit ein abgebrochener Speichern-Vorgang keine halbe Orchestrierung hinterlässt) oder ihn aus Interface und Implementierung entfernen.

### WpfApplicationRestartService.cs (WpfApplicationRestartService)

- **Dokumentation / vermeidbare Compiler-Warnung (CS0419)** — `<inheritdoc cref="WpfApplicationRestartService"/>` am öffentlichen Konstruktor (Z. 22) verweist auf den eigenen Typ: Für einen Konstruktor gibt es nichts zu „erben“, und der Verweis ist mehrdeutig — die vom Implementierer genannte CS0419-Warnung ist damit nicht zwangsläufig, sondern trivial vermeidbar. Die anderen neuen Dateien zeigen das korrekte Muster bereits (z. B. `DatabaseCopyDecisionDialog.xaml.cs` mit normaler `<summary>`).

  Empfehlung: Durch eine normale `<summary>`-Dokumentationszeile ersetzen (z. B. „Erstellt eine neue Instanz von `<see cref="WpfApplicationRestartService"/>`.“) — die Warnung verschwindet ohne Unterdrückung.

### PendingDatabaseCopyProcessorTests.cs / WpfTestBase.cs (Testisolation)

- **Testqualität / Isolation** — `PendingDatabaseCopyProcessorTests` mutiert die prozessweite Umgebungsvariable `SOFTWARESCHMIEDE_RESTART_WAIT_PID` auf die PID des Testhosts (eines garantiert laufenden Prozesses). Da `ProcessStartInfo.Environment` beim Anlagen die aktuelle Prozessumgebung erbt und xUnit Testklassen verschiedener Collections parallel ausführt, kann ein zeitgleich von einem E2E-Test gestarteter App-Prozess die Variable unbeabsichtigt erben. In Szenarien mit ausstehender Kopie (genau der Datenbankpfad-E2E) wartete die neue Instanz dann bis zu 60 s auf das nie eintretende Ende des Testhosts → Rollback/Timeout-Flakiness ohne Codefehler.

  Empfehlung: In `WpfTestBase.LaunchApp` die Variable `SOFTWARESCHMIEDE_RESTART_WAIT_PID` aus der Kind-Umgebung entfernen, sofern sie nicht explizit in `environmentVariables` gesetzt ist (analog zum vorhandenen Explizit-Entfernen anderer Variablen im E2E-Test).

## Geprüfte Dateien

- `src/Softwareschmiede/Infrastructure/Data/DatabasePathConfigurationStore.cs`
- `src/Softwareschmiede/Infrastructure/Data/DatabasePathConfiguration.cs`
- `src/Softwareschmiede/Infrastructure/Data/PendingDatabaseCopy.cs`
- `src/Softwareschmiede/Infrastructure/Data/PendingDatabaseCopyProcessor.cs`
- `src/Softwareschmiede/Infrastructure/Data/PendingDatabaseCopyResult.cs`
- `src/Softwareschmiede/Infrastructure/Data/DatabasePathResolver.cs`
- `src/Softwareschmiede/Infrastructure/Testing/TestModeDetector.cs`
- `src/Softwareschmiede/Infrastructure/Plugins/PluginManager.cs` (Diff)
- `src/Softwareschmiede/Infrastructure/Terminal/TerminalSessionService.cs` (Diff)
- `src/Softwareschmiede/Application/Services/DatabasePathSwitchService.cs`
- `src/Softwareschmiede/Application/Services/DatabasePathConfigurationService.cs`
- `src/Softwareschmiede/Application/Services/IDatabasePathSwitchService.cs`
- `src/Softwareschmiede/Application/Services/IDatabasePathConfigurationService.cs`
- `src/Softwareschmiede/Application/Services/IApplicationRestartService.cs`
- `src/Softwareschmiede/Domain/Enums/DatabaseCopyDecision.cs`
- `src/Softwareschmiede/Domain/Enums/DatabasePathMode.cs`
- `src/Softwareschmiede.App/App.xaml.cs`
- `src/Softwareschmiede.App/Services/WpfApplicationRestartService.cs`
- `src/Softwareschmiede.App/Services/IDialogService.cs` (Diff)
- `src/Softwareschmiede.App/Services/WpfDialogService.cs` (Diff)
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs` (Diff)
- `src/Softwareschmiede.App/ViewModels/DatabaseCopyDecisionDialogViewModel.cs`
- `src/Softwareschmiede.App/ViewModels/DatabasePathModeOption.cs`
- `src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml` / `.xaml.cs`
- `src/Softwareschmiede.App/Views/SettingsView.xaml` (Diff)
- `src/Softwareschmiede.Tests/E2E/E2E_DatabasePathSettings.cs`
- `src/Softwareschmiede.Tests/E2E/WpfTestBase.cs` (Diff)
- `src/Softwareschmiede.Tests/E2E/Views/SettingsView.cs` (Diff)
- `src/Softwareschmiede.Tests/E2E/MainTest.cs` (Diff)
- `src/Softwareschmiede.Tests/E2E/E2E_SettingsFeatureFlags.cs` (Diff)
- `src/Softwareschmiede.Tests/Infrastructure/Data/PendingDatabaseCopyProcessorTests.cs`
- `src/Softwareschmiede.Tests/Infrastructure/Data/DatabasePathConfigurationStoreTests.cs`
- `src/Softwareschmiede.Tests/Infrastructure/Data/DatabasePathResolverTests.cs`
- `src/Softwareschmiede.Tests/Infrastructure/Testing/TestModeDetectorTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/DatabasePathSwitchServiceTests.cs`
- `src/Softwareschmiede.Tests/App/ApplicationRestartServiceTests.cs`
- `src/Softwareschmiede.Tests/App/ViewModels/DatabasePathSettingsTestMocks.cs`
- `src/Softwareschmiede.Tests/App/ViewModels/SettingsViewModelTests*.cs` / `MainWindowViewModelUpdateTestBase.cs` (Diffs)
