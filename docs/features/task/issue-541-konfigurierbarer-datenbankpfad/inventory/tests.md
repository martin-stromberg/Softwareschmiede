# Tests — Bestandsaufnahme

## Test-Ausgangszustand vor der Umsetzung

- Zeitpunkt (mit Zeitzone): 2026-12-04, Beginn 06:49 UTC+01:00 (Systemzeit des Rechners, TRX-Zeitstempel weisen `+01:00` aus)
- Branch und Commit-ID: `task/issue-541-konfigurierbarer-datenbankpfad` @ `01cb941cfc50345fa52b66dd54e598365bbaa255` („Backmerge from main to staging (#538)")
- Uncommittete Änderungen im getesteten Stand: ausschließlich die neuen Dokumentationsdateien unter `docs/features/task/issue-541-konfigurierbarer-datenbankpfad/` (`requirement.md`, `todo.md`, `inventory*`); **keine** Änderungen an Produktiv- oder Testcode
- Testumgebung und Runtime-/SDK-Versionen: Windows (Desktop `DESKTOP-CM8OBSG`), .NET SDK 11.0.100, Ziel-Framework `net11.0-windows10.0.17763.0` (Tests) / `net11.0`; Build-Konfiguration Debug; `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` bei allen Läufen des Testprojekts (Sandbox-Auflagen, siehe CLAUDE.md — betrifft 14 ConPTY-E2E-Tests)
- Build vor den Tests: `dotnet build Softwareschmiede.slnx` — erfolgreich, 0 Warnungen, 0 Fehler
- Ermittelte Testsuiten und Quellen der Testbefehle: CI-Workflows `.github/workflows/pr-staging-ci.yml` / `staging-ci.yml` / `release.yml` definieren fünf Lanes: (1) `Softwareschmiede.Tests` regular (`Category!=OsInterface`), (2) `Softwareschmiede.IntegrationTests` regular, (3) `Softwareschmiede.StatusServer.Tests` (ungefiltert), (4) `Softwareschmiede.Tests` OsInterface (`Category=OsInterface`), (5) `Softwareschmiede.IntegrationTests` OsInterface

### Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| Tests regular | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` | Repo-Wurzel | 0 | 3053 | 0 | 3 | [TRX](test-results/stable-lane-baseline.trx), [Konsole](test-results/stable-lane-console.log) |
| IntegrationTests regular | `dotnet test src/Softwareschmiede.IntegrationTests/... --filter "Category!=OsInterface"` (mit Skip-Var) | `src/` | 0 | 445 | 0 | 0 | [TRX](test-results/integration-regular-baseline.trx) |
| StatusServer.Tests | `dotnet test server/Softwareschmiede.StatusServer.Tests/...` (ohne Filter) | `server/` | 0 | 184 | 0 | 0 | [TRX](test-results/statusserver-baseline.trx) |
| Tests OsInterface | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface"` | Repo-Wurzel | 1 | 84 | 2 | 5 | [TRX](test-results/osinterface-lane-baseline.trx), [Konsole](test-results/osinterface-lane-console.log) |

### Nachgewiesene bestehende Testfehler

Regular-Lanes (1–3): **keine Testfehler nachgewiesen** — alle 3682 ausgeführten Tests bestanden.

OsInterface-Lane (Lauf 4, Dauer 17 m 49 s, einzelner Lauf ohne Wiederholung): **2 nachgewiesene Fehlschläge**, beides FlaUI-`TimeoutException`s in konsolidierten E2E-Bündeln:

| Test-ID | Suite / Dateipfad | Fehlerbild / Fehlermeldung | Lauf und Nachweis |
|---------|------------------|---------------------------|-------------------|
| `Softwareschmiede.Tests.E2E.End2EndTest.General_UpdateStartvarianten_E2E` | `src/Softwareschmiede.Tests/E2E/MainTest.cs:91` | `System.TimeoutException : Element verschwand nicht innerhalb von 20s.` — in `UpdateProgressDialogView.Close()` (`Views/Dialogs/UpdateProgressDialogView.cs:106`), ausgelöst im Szenario `UpdatePath_SelectsExclusiveChannelAsset` (`E2E_UpdateSettings.cs:345`); das Bündel bricht dort ab, die restlichen Szenarien (u. a. `SavedChangesInvalidatePreviousOffer`, `Startup_*`) laufen in diesem Lauf nicht mehr | OsInterface-Lauf, [Konsole](test-results/osinterface-lane-console.log) (xUnit-Zeitstempel 00:14:02), [TRX](test-results/osinterface-lane-baseline.trx) |
| `Softwareschmiede.Tests.E2E.End2EndTest.General_RepositoryAndWorkItems_E2E` | `src/Softwareschmiede.Tests/E2E/MainTest.cs:32` | `System.TimeoutException : Element wurde nicht innerhalb von 15s gefunden.` — in `ProjectListView.CreateProject` (`Views/ProjectListView.cs:74`) über `WpfTestBase.CreateAndOpenProject`, Szenario `StartWorkItem_WithPathTraversalWorkingDirectory_ShowsError_E2E` (`E2E_WorkingDirectory.cs:229`); das Bündel bricht dort ab | OsInterface-Lauf, [Konsole](test-results/osinterface-lane-console.log) (xUnit-Zeitstempel 00:16:52), [TRX](test-results/osinterface-lane-baseline.trx) |

Einordnung ohne Ursachenbehauptung: Beide Fehler sind UI-Automatisierungs-Timeouts auf einer live genutzten Desktop-Sitzung (kein dedizierter Testagent). Ob sie umgebungsbedingt/flaky oder reproduzierbar sind, ist aus diesem Einzellauf nicht bewiesen — für die Nachweisregel gelten sie als dokumentierte Ausgangslauf-Fehlschläge. Da beide Bündel beim ersten Fehler abbrechen, sind die dahinterliegenden Szenarien in diesem Lauf nicht ausgeführt worden (kein Erfolg- oder Fehler-Nachweis für diese Szenarien).

Die 3 übersprungenen Tests der regular Lane sind plattformbedingte Skips (keine Fehler):

| Test-ID | Suite / Dateipfad | Grund |
|---------|------------------|-------|
| `Softwareschmiede.Tests.Infrastructure.Services.SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged` | `src/Softwareschmiede.Tests/Infrastructure/Services/` | Skip auf Windows (Linux-spezifischer Testfall) |
| `Softwareschmiede.Tests.Infrastructure.Services.SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged` | ebenso | Skip auf Windows (macOS-spezifischer Testfall) |
| `Softwareschmiede.Tests.Application.Services.WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException` | `src/Softwareschmiede.Tests/Application/Services/` | Skip auf Windows (Nicht-Windows-Testfall) |

### Testlücken und Ausführungsprobleme

- **ConPTY-E2E-Tests**: in dieser Sandbox grundsätzlich nicht ausführbar — das ConPTY-Kindprozess-Konsolen-Attachment funktioniert hier nicht (in CLAUDE.md dokumentiertes Umgebungsproblem, kein Codebug). In der OsInterface-Lane wurden 5 Testmethoden sauber übersprungen (`SkipWhenConPtyNotAvailable` über `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`): `ConPty_LifecycleAndReplay_E2E`, `ConPty_FurtherLifecycleScenarios_E2E`, `ConPty_SessionReattach_NoDoubleoutput_E2E`, `TerminalText_LiveMarkCopyAndKeepSelection_E2E` (alle `End2EndTest`) sowie `E2E_RepositoryInitializationExecutionTests.InitializationscriptExecution`. Durch die Konsolidierung mehrerer Einzelszenarien in wenige Testmethoden decken diese 5 Methoden die in CLAUDE.md genannten 14 ConPTY-Testfälle ab.
- **Abbruchbedingt nicht ausgeführte Szenarien**: Durch den Fehlschlag von `General_UpdateStartvarianten_E2E` im Szenario `UpdatePath_SelectsExclusiveChannelAsset` liefen die nachfolgenden Szenarien desselben Bündels (`SavedChangesInvalidatePreviousOffer`, `Startup_NoUpdateOrUncheckableRemainsUsable`, `Startup_SafetyCancelAndErrorsRemainUsable`, `Startup_IsOnceAndCommandsStayBlocked`) nicht; ebenso verhält es sich bei `General_RepositoryAndWorkItems_E2E` nach dem Abbruch in `RepositoryAssignment`. Für diese Szenarien liegt im Ausgangslauf weder ein Erfolgs- noch ein Fehlschlag-Nachweis vor.
- **IntegrationTests OsInterface-Lane** (`Category=OsInterface` auf `Softwareschmiede.IntegrationTests`): nicht ausgeführt — als Lücke vermerkt (die Lane existiert in der CI; der einzelne in ihr enthaltene Umfang ist klein, sie wurde hier nicht zusätzlich gestartet).
- `E2E_IdePluginSelection` (2 FlaUI-Tests) läuft ausnahmsweise in der regular Lane (Kommentar im Testfile: „statt unter Category=OsInterface") und **bestand** dort.

## Testklassen (bestehende Abdeckung des Anforderungsbereichs)

### `DatabasePathResolverTests`
Datei: `src/Softwareschmiede.Tests/Infrastructure/Data/DatabasePathResolverTests.cs` — deckt die heutige Auflösungslogik vollständig ab:

- `ResolvePath_ShouldReturnOverride_WhenTestDbPathOverrideIsSet` — Test-Override hat höchste Priorität
- `ResolvePath_ShouldReturnOverride_EvenWhenVersionJsonIndicatesProduction` — Override schlägt auch produktive version.json
- `ResolvePath_ShouldUseBaseDirectory_WhenVersionJsonIsMissing` — versionslos → Basisverzeichnis
- `ResolvePath_ShouldUseBaseDirectory_WhenTagNameIsReleaseCandidate` (Theory: `v1.2.3-rc.1`, `V1.2.3-RC.1`) — RC → Basisverzeichnis
- `ResolvePath_ShouldUseLocalApplicationData_WhenTagNameIsProduction` — produktiv → `%LocalAppData%\Softwareschmiede`
- `ResolvePath_ShouldCaseBackToBaseDirectory_WhenVersionJsonIsBroken` (Theory: leer, ungültiges JSON) — konservativer Fallback
- `ResolvePath_ShouldCaseBackToBaseDirectory_WhenVersionJsonHasNoTagName` — fehlendes tagName → Fallback

**Keine Tests** für einen konfigurierbaren Pfadmodus, einen Pfadwechsel, eine DB-Kopie oder einen Neustart — diese Konzepte existieren im Code nicht.

### `End2EndTest` (konsolidierte FlaUI-E2E-Tests, `MainTest.cs` + Partial-Dateien)
Dateien: `src/Softwareschmiede.Tests/E2E/MainTest.cs`, `E2E_UpdateSettings.cs`, `E2E_UpdateFixture.cs` u. a.; Klasse mit `[Trait("Category","E2E")]`, `[OsInterface]`, `[Collection("E2E")]` — Ausführung in der OsInterface-Lane.

Nach der Konsolidierungskonvention (CLAUDE.md) bündelt jede öffentliche Testmethode viele private Szenario-Methoden in einem App-Lifecycle. Für die Anforderung relevante Methoden/Szenarien:

- `General_BaseAndSettings_E2E` — u. a. `Settings_GeneralContainsOnlyExistingSection_E2E` (prüft den Aufbau des Tabs „Allgemein"!), `Settings_SaveCodexAsDefaultAiPluginAndExecutablePath_PersistedBoth_E2E`, `Settings_RemoteStatusSection_TogglesAndPersists_E2E`, `Settings_ExecutionLimitGlobalAndPerPlugin_E2E`, `Settings_ConfigureIssuePreparation_E2E`
- `General_UpdateStartvarianten_E2E` — u. a. `Settings_AllModesAndUpdatePathPersist` (E-01: Update-Modi/-Pfade über echte Settings-UI setzen, speichern, **DB-erhaltender Neustart**, „Verwerfen"-Rücksetzung), `Startup_ModesDriveUpdatePipeline`, `UpdatePath_SelectsExclusiveChannelAsset` — wichtigstes Referenzmuster für die neuen Einstellungs-UI-Tests inkl. Neustart
- `General_UpdateFixtureSmoke_E2E` — `Fixture_UsesIsolatedRealUpdatePipeline` (isolierte Update-Pipeline mit kontrollierter Launcher-/Shutdown-Grenze)

Weitere Einzel-Testklassen im E2E-Verzeichnis (je eigene Klasse, meist `[OsInterface]`): `E2E_SettingsAiPluginPersistence`, `E2E_SettingsCommandLineParameters`, `E2E_SettingsFeatureFlags`, `E2E_RemoteStatusSettings`, `E2E_IdePluginSettings`, `E2E_UpdateSettings` (Partial von `End2EndTest`).

## Hilfsmethoden

### `WpfTestBase`
Datei: `src/Softwareschmiede.Tests/E2E/WpfTestBase.cs`

- `LaunchApp(bool ensureDatabaseDeleted, IReadOnlyDictionary<string,string?>? environmentVariables)` — startet die App als echten Prozess; setzt `SOFTWARESCHMIEDE_TEST_DB_PATH` auf eine pro Test eindeutige Temp-DB (`%TEMP%\softwareschmiede_e2e_{guid}.db`), weitere Env-Vars werden über `ProcessStartInfo.Environment` durchgereicht (so speist `UpdateE2EFixture.CreateStartEnvironment()` die Testkonfiguration ein)
- `RestartAppPreservingDatabase(environmentVariables)` — **DB-erhaltender Neustart**: schließt die App und startet sie mit derselben Test-DB erneut; direktes Vorbild für Neustart-Tests des Pfadwechsels
- `TestDbPath` / `OpenTestDbContext()` / `DeleteTestDatabase()` — direkter DB-Zugriff für Vorbedingungen/Nachweise, die über die UI nicht abbildbar sind
- `WaitOnRealMainwindow(app)`, `WaitForElement`, `WaitUntilGone`, `WaitForWindow` — FlaUI-Wartehilfen (Timeouts `Short`/`Medium`/`Long` aus `ElementWaitHelper`)
- `NavigateToSettings(mainWindow)`, `NavigateToProjects`, `NavigateBackToDashboard` u. a. — Navigationshilfen
- `SelectComboBoxItemByClick` / `WaitForSelectedComboBoxItem` — ComboBox-Steuerung (muster für die Modus-Auswahl)
- `WaitForProcessStartEntryAsync` / `WaitForSystemShutdownEntryAsync` — auswerten der Recording-Logs (`RecordingProcessStarter`/`RecordingSystemShutdownService`)
- Credential-Backup/Restore über `CredentialStoreSnapshot` für OS-weite Credential-Store-Einträge

### `UpdateE2EFixture`
Datei: `src/Softwareschmiede.Tests/E2E/UpdateE2EFixture.cs`

- Isolierte Update-Testumgebung: eigenes `TestRoot` mit simuliertem Installationsverzeichnis (`installed/version.json` — steuert damit auch die **Release-Art** für `DatabasePathResolver`!), simulierte GitHub-Release-API über Fixture-`HttpMessageHandler`, Stable- (`1.3.0`) und RC- (`1.4.0-rc.1`) Pakete, Gate-Dateien für Freigabe/Abbruch, JSONL-Ereignisprotokoll
- `CreateStartEnvironment()` — Dictionary der Umgebungsvariablen für `LaunchApp` (`SOFTWARESCHMIEDE_UPDATE_TEST_CONFIG`, `SOFTWARESCHMIEDE_TEST_DB_PATH`)
- `SetUpdateSettingsAsync(mode, path)` — Vorbedingung direkt in der Test-DB
- `WaitOnEventAsync(event, timeout)` / `ReadLog()` — protokollbasierte Nachweise statt Timeouts

### `MenuView` / Settings-View-Wrapper
Dateien: `src/Softwareschmiede.Tests/E2E/Views/` (u. a. `MenuView.cs`, `SettingsView`-Wrapper, `Views/Dialogs/`)

- `MenuView.NavigateToSettings()` liefert den typisierten Settings-View-Wrapper; `OpenSettingsLoadedAsync` (in `E2E_UpdateSettings.cs`, Zeile 1239) wartet auf den geladenen Zustand — Muster für alle Settings-E2E-Tests

### Sonstige Hilfen
- `TempDirectory` (`src/Softwareschmiede.Tests/Helpers/TempDirectory.cs`) — verwendbar für dateibasierte Bootstrap-Konfigurationstests; wird bereits in `DatabasePathResolverTests` genutzt
- `TestDbContextFactory` (`src/Softwareschmiede.Tests/Helpers/TestDbContextFactory.cs`) — In-Memory-/Temp-DB-Kontexte für Service-Tests
- `TestCategories` (`src/Softwareschmiede.Tests/Infrastructure/Testing/TestCategories.cs`) — `OsInterface`, `Flaky`; Attribute `OsInterfaceFact`/`OsInterfaceTheory`/`OsInterface` (Klassenattribut) in `src/Softwareschmiede.Tests/Infrastructure/Testing/`
