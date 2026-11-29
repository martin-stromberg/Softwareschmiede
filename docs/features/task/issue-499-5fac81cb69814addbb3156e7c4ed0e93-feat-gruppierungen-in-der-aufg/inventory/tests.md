# Tests

## Test-Ausgangszustand vor der Umsetzung

- Zeitpunkt (mit Zeitzone): 2026-11-29, Testläufe zwischen 14:10 und 14:36 Uhr (UTC+01:00, „W. Europe Standard Time")
- Branch und Commit-ID: `task/issue-499-5fac81cb69814addbb3156e7c4ed0e93-feat-gruppierungen-in-der-aufg`, Commit `15194d1b9927e0f8f5b6e2df325df7056f860987`
- Uncommittete Änderungen im getesteten Stand: keine Quellcode-Änderungen — lediglich das untrackte Feature-Verzeichnis `docs/features/task/issue-499-…/` (`requirement.md`, `todo.md` sowie die im Lauf dieses Schritts entstandenen `inventory`-Artefakte inkl. der Test-Reports). Der getestete Stand entspricht also exakt dem genannten Commit.
- Testumgebung und Runtime-/SDK-Versionen: Windows (MINGW64, DESKTOP-CM8OBSG), .NET SDK `11.0.100` (zusätzlich `10.0.404` installiert), Target `net11.0-windows10.0.17763.0`, Konfiguration `Debug`. Auf allen `dotnet test`-Aufrufen war `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` gesetzt (Sandbox-Auflage, siehe CLAUDE.md); `SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS` war **nicht** gesetzt — die FlaUI-Fenster-Tests liefen real in der interaktiven Desktop-Session.
- Ermittelte Testsuiten und Quellen der Testbefehle: Projektdokumentation `CLAUDE.md` (Abschnitt Testing: stabile Lane `--filter "Category!=OsInterface"`, OS-Interface-Lane separat `--filter "Category=OsInterface"`) und CI-Workflow `.github/workflows/pr-staging-ci.yml` (Jobs `build-and-test`/`os-interface-tests`). Suites: `src/Softwareschmiede.Tests`, `src/Softwareschmiede.IntegrationTests`, `server/Softwareschmiede.StatusServer.Tests`. Voraussetzung: vollständiger Build (`dotnet build Softwareschmiede.slnx`) — erfolgreich, 0 Warnungen/0 Fehler ([build-debug.log](test-results/build-debug.log)).

### Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| Build | `dotnet build Softwareschmiede.slnx -c Debug` | Repo-Root | 0 | – (0 Warnungen, 0 Fehler, 12,9 s) | – | – | [build-debug.log](test-results/build-debug.log) |
| Regular Tests | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj -c Debug --filter "Category!=OsInterface"` | Repo-Root | 0 | 2896 | 0 | 3 | [test-results-regular-inventory.trx](test-results/test-results-regular-inventory.trx) |
| Regular IntegrationTests | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj -c Debug --filter "Category!=OsInterface"` | Repo-Root | 0 | 438 | 0 | 0 | [test-results-regular-integration-inventory.trx](test-results/test-results-regular-integration-inventory.trx) |
| Regular StatusServer.Tests | `dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj -c Debug` | Repo-Root | 0 | 184 | 0 | 0 | [test-results-regular-statusserver-inventory.trx](test-results/test-results-regular-statusserver-inventory.trx) |
| OsInterface IntegrationTests | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj -c Debug --filter "Category=OsInterface"` | Repo-Root | 0 | 19 | 0 | 0 | [test-results-os-interface-integration-inventory.trx](test-results/test-results-os-interface-integration-inventory.trx) |
| OsInterface Tests | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj -c Debug --filter "Category=OsInterface"` | Repo-Root | 0 | 71 | 0 | 5 | [test-results-os-interface-tests-inventory.trx](test-results/test-results-os-interface-tests-inventory.trx) |

Alle Läufe wurden zusätzlich mit `--logger "trx"` und `--results-directory docs/features/task/issue-499-…/inventory/test-results` ausgeführt; die TRX-Dateien liegen als maschinenlesbare Nachweise vor. Es waren keine Zugangsdaten oder Geheimnisse in den Ausgaben enthalten.

### Nachgewiesene bestehende Testfehler

Keine. In keinem der fünf Läufe trat ein `Failed`-Ergebnis auf (TRX-Auswertung: kein `outcome="Failed"`-Eintrag).

Der für die Anforderung relevanteste Einzeltest — der konsolidierte FlaUI-E2E-Sammeltest `Softwareschmiede.Tests.E2E.End2EndTest.General_RepositoryAndWorkItems_E2E` (ruft u. a. `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` auf: Moduswechsel, Gruppenheader `WorkItemsGroup:*`, Fallback-Gruppen, Modus-Persistenz beider Ansichten, App-Neustart) — ist im OsInterface-Lauf **bestanden** (Dauer 2:24 min).

### Testlücken und Ausführungsprobleme

Übersprungene Tests (keine Fehlschläge):

| Test-ID | Suite / Dateipfad | Grund | Umfang |
|---------|------------------|-------|--------|
| `Softwareschmiede.Tests.Application.Services.WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException` | `src/Softwareschmiede.Tests/Application/Services/` | Plattform-Skip (Test gilt nur für Nicht-Windows) | 1 Test |
| `Softwareschmiede.Tests.Infrastructure.Services.SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged` | `src/Softwareschmiede.Tests/Infrastructure/Services/` | Plattform-Skip (macOS-Fall) | 1 Test |
| `Softwareschmiede.Tests.Infrastructure.Services.SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged` | `src/Softwareschmiede.Tests/Infrastructure/Services/` | Plattform-Skip (Linux-Fall) | 1 Test |
| `Softwareschmiede.Tests.E2E.End2EndTest.ConPty_SessionReattach_NoDoubleoutput_E2E` | `src/Softwareschmiede.Tests/E2E/MainTest.cs` | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` — ConPTY-Isolation funktioniert in dieser Sandbox nicht (dokumentierter Umgebungsbefund, kein Code-Bug) | Teil der 14 ConPTY-abhängigen Tests |
| `Softwareschmiede.Tests.E2E.End2EndTest.ConPty_LifecycleAndReplay_E2E` | `src/Softwareschmiede.Tests/E2E/MainTest.cs` | dto. | dto. |
| `Softwareschmiede.Tests.E2E.End2EndTest.ConPty_FurtherLifecycleScenarios_E2E` | `src/Softwareschmiede.Tests/E2E/MainTest.cs` | dto. | dto. |
| `Softwareschmiede.Tests.E2E.End2EndTest.TerminalText_LiveMarkCopyAndKeepSelection_E2E` | `src/Softwareschmiede.Tests/E2E/MainTest.cs` | dto. | dto. |
| `Softwareschmiede.Tests.E2E.E2E_RepositoryInitializationExecutionTests.InitializationscriptExecution` | `src/Softwareschmiede.Tests/E2E/E2E_RepositoryInitializationExecutionTests.cs` | dto. (ConPTY) | 1 Test |

Hinweis: In dieser OsInterface-Lauf-Konfiguration wurden 5 Tests übersprungen (4 in `End2EndTest` + 1 in `E2E_RepositoryInitializationExecutionTests`). Die CLAUDE.md-Dokumentation nennt 14 ConPTY-abhängige Tests gesamt — der Rest davon verteilt sich auf Szenarien, die im hier ausgeführten Test-Set (Discovery nach Filter) zusätzlich in übersprungenen Methoden gebündelt sind bzw. bereits durch die 4 geskippten Sammelmethoden abgedeckt wären; ein nicht ausgeführter/übersprungener Test gilt per Definition weder als Erfolg noch als Beleg für einen Fehler.

Keine Build-, Setup- oder Infrastrukturfehler aufgetreten. Der FlaUI-E2E-Teil der OsInterface-Lane lief vollständig (inkl. echter App-Neustarts via `RestartAppPreservingDatabase`).

## Testklassen

### `WorkItemsListsModeServiceTests`
Datei: `src/Softwareschmiede.Tests/ServiceIntegration/WorkItemsListsModeServiceTests.cs`
Integrationstests für die Modus-Persistenz (je Ansicht eigener Schlüssel) — direktes Pendant für einen künftigen Gruppenzustands-Persistenzdienst.

- `SaveAndLoad_MenuMode_RoundtripOverDisconnectedScopes` — Schreiben + Lesen des Menü-Modus über getrennte DI-Scopes (Neustart-Semantik).
- `SaveAndLoad_DashboardMode_RoundtripOverDisconnectedScopes` — dto. für den Dashboard-Modus.
- `Load_MenuMode_ReturnsDate_WhenMissing` — Default `Date` ohne gespeicherten Wert.
- `Load_MenuMode_ReturnsDate_WhenInvalid` — ungültiger Wert (`"UnbekannterModus"`) → `Date`.
- `Load_DashboardMode_ReturnsDate_WhenEmpty` — leerer Wert → `Date`.
- `KeyIndependent_MenuAndDashboardInfluenceSelfNot` — Schlüsseltrennung Menü vs. Dashboard.

### `WorkItemsListsViewTests`
Datei: `src/Softwareschmiede.Tests/App/ViewModels/WorkItemsListsViewTests.cs`
Tests der Sort-/Gruppierungsdeskriptoren von `WorkItemListLayout`.

- `Configure_ShouldApplyGroupingAndSorting_WhenModeIsDate` — flacher Modus: `Priority` führend, kein Gruppendeskriptor.
- `Configure_ShouldApplyGroupingAndSorting_WhenModeIsRepository` — `PropertyGroupDescription(RepositoryGroupName)` + Fallback-Flag-Sortierung.
- `Configure_ShouldApplyGroupingAndSorting_WhenModeIsAi` — `PropertyGroupDescription(AiGroupName)` + Fallback-Flag-Sortierung.
- `Configure_ShouldApplyGroupingAndSorting_WhenModeIsKind` — `PropertyGroupDescription(KindGroupName)` + `KindSortOrder`.
- `Configure_ShouldPlaceFallbackGroupLast_WhenGrouped` — Fallback-Gruppe `Ohne Repository` am Ende.
- `Configure_ShouldOrderByPriorityWithinGroup_AndFlat` — Prioritätsstaffel in Gruppe und flacher Liste.
- `Configure_ShouldSortWithinGroupBySortTimestampDesc` — Zeit-Tie-Breaker innerhalb der Gruppe.
- `KindSymbol_ShouldReturnExpectedGlyph_ForEachVisibleKind` (Theory) — Glyphen-Mapping.
- `KindSymbol_ShouldReturnNull_ForUnspecifiedAndUndefined` (Theory) — Badge-Ausblendung.
- `KindSymbol_ShouldBeDefinedAndDistinct_ForAllVisibleKinds` — Eindeutigkeit der Symbole.

### `MainWindowViewModelTests` (relevante Tests)
Datei: `src/Softwareschmiede.Tests/App/ViewModels/MainWindowViewModelTests.cs`

- `WorkItemsListsMode_ShouldDefaultToDate` — Default `Date`.
- `WorkItemsListsMode_ShouldBeSettableAndRaisePropertyChanged` — Setter + `PropertyChanged`.
- `WorkItemsListsMode_ShouldRestorePersistedMode` — Wiederherstellung via `LoadSavedWorkItemsListModeAsync` mit injiziertem `WorkItemListModeService` (über `WorkItemsListsModeServiceTestFactory`, `MainWindowOptionalServices`-Parameter).
- `WorkItemsListsMode_ShouldPersistModeOnChange_WithoutWriteBackOnRestore` — Persistenz + kein Write-Back beim Laden.
- `RefreshActiveWorkItemsAsync_ShouldMapAiGroupsName` / `…MapRepositoryGroupsName` / `…MapKindFieldsPerKind` / `…MapRepositoryName_WithRepoAndProjectFallback` — Mapping der Gruppen-Anzeigenamen und Fallback-Logik.
- `RefreshActiveWorkItemsAsync_ShouldFillObservableCollection_WhenCalled`, `…ShouldSkip_WhenAlreadyRunning` (`_refreshGate`), `RunningCountChanged_ShouldReloadActiveWorkItemsList_WhenRaised` — Refresh-Verhalten.
- `NavigateToDashboard_ShouldShareActiveWorkItemsListWithDashboardViewModel_WhenCalled` — geteilte Datenquelle.

### `DashboardViewModelTests` (relevante Tests)
Datei: `src/Softwareschmiede.Tests/App/ViewModels/DashboardViewModelTests.cs`

- `WorkItemsListsMode_ShouldDefaultToDate`, `…ShouldBeSettableAndRaisePropertyChanged` — Default/Setter.
- `WorkItemsListsMode_ShouldRestorePersistedDashboardMode` — Wiederherstellung aus dem Dashboard-Schlüssel.
- `WorkItemsListsMode_ShouldPersistDashboardModeOnChange_WithoutTouchingMenuKey` — Schlüsseltrennung zum Menü-Schlüssel.
- `Initialize_ShouldSetActiveWorkItemsListToProvidedInstance_WhenCalled` — geteilte Liste.

### `End2EndTest` (FlaUI, `Category=OsInterface` + `E2E`, Collection `E2E`)
Dateien: `src/Softwareschmiede.Tests/E2E/MainTest.cs` (Testmethoden/Sammelläufe), `src/Softwareschmiede.Tests/E2E/E2E_WorkItemsListModes.cs` (Szenario)

- `General_RepositoryAndWorkItems_E2E` — Sammeltest; ruft u. a. `WorkItemsList_CompactTileSymbolAndModeswitch_E2E(mainWindow)` auf: erzeugt Projekt + Aufgaben mit/ohne Repository (direkter DB-Zugriff via `OpenTestDbContext`), prüft Kachelinhalte, To-do-Button, Kachel-Navigation, Moduswechsel `Repository`/`AI`/`Kind`/`Date` in Seitenleiste (inkl. Fallback-Gruppen `Ohne Repository`/`Nicht ausgeführt` und Staffelreihenfolge innerhalb der Gruppe mit >20 Kacheln) und Dashboard, Persistenz beider `AppSetting`-Schlüssel in der Test-DB, Wiederherstellung nach `RestartAppPreservingDatabase`. **Bestanden** im Ausgangslauf — das ist der Pflicht-Regressionstest für jede Änderung am `GroupStyle`.
- Weitere Sammelläufe (`General_*`), Einzeltests `ReplayText_*`, `ConPty_*` — unverändert grün bzw. ConPTY-übersprungen.

## Hilfsmethoden

### `BaseWindowView`
Datei: `src/Softwareschmiede.Tests/E2E/Views/BaseWindowView.cs`

- `ClickWorkItemsModeSwitch(switchPrefix, mode)` — klickt den `'{prefix}{modus}'`-Umschalter fensterweit (`Medium`-Timeout). Gemeinsam für `WorkItemsMode:*` und `DashboardWorkItemsMode:*`.
- `GetWorkItemsGroupsNames(listsAutomationId)` — liest die Gruppennamen aus den `WorkItemsGroup:{Name}`-UIA-Namen unterhalb der Listenwurzel (leer im flachen Modus).
- `WaitForWorkItemsGroup(listsAutomationId, name, timeout)` — pollendet Warten auf einen Gruppenheader.
- `WaitForElement`/`WaitUntilGone`/`WaitForWindow`/`SelectComboBoxItemByClick`/`GetHelpTextOrName`/`RecurseToDashboard` — generische FlaUI-Polling-Helfer (Timeout-Konstanten `Short`/`Medium`/`Long` aus `ElementWaitHelper`).

### `MenuView`
Datei: `src/Softwareschmiede.Tests/E2E/Views/MenuView.cs`

- `SetWorkItemsListsMode(mode)` — Seitenleisten-Umschaltung (`WorkItemsMode:`-Präfix).
- `GetWorkItemsGroupsNames()` / `WaitForWorkItemsGroup(name, timeout)` — Gruppen der `ActiveWorkItemsListMenu`.
- `GetWorkItemTitlesInGroupOrder(groupName)` — Kacheltitel innerhalb eines `WorkItemsGroup:{name}`-Elements in Baumreihenfolge.
- `GetActiveWorkItemTitlesInOrder()` — Kacheltitel der flachen Liste in sichtbarer Reihenfolge.
- `EnsureNavigationExpanded()` — klappt die 48-px-Navigation aus (Modus-Buttons sind sonst verborgen).
- `NavigateToDashboard()` / `NavigateToProjects()` / `NavigateToSettings()` / `NavigateToTask(title)` / `ClickOpenTodosButton(title)` — Navigation.
- `GetActiveTask*Symbol/-Name/-Label/-StatusGlyph(title)` — Kachel-Attributleser über die `ActiveWorkItem*`/`WorkItemStatus:*`-Anker.
- `WaitForTaskStatus(title, expected, timeout)` / `WaitForAutoShutdownRunningCountText(partText, timeout)` — Text-Polling.

### `DashboardView`
Datei: `src/Softwareschmiede.Tests/E2E/Views/DashboardView.cs`

- `SetWorkItemsListsMode(mode)` — Dashboard-Umschaltung (`DashboardWorkItemsMode:`-Präfix).
- `GetWorkItemsGroupsNames()` / `WaitForWorkItemsGroup(name, timeout)` — Gruppen der `ActiveWorkItemsListDashboard`.

### `WorkItemsListsModeServiceTestFactory`
Datei: `src/Softwareschmiede.Tests/Helpers/WorkItemsListsModeServiceTestFactory.cs`

- `CreateModeService()` — DI-Container mit `SoftwareschmiedeDbContext` auf temporärer SQLite-Datei + scoped `AppSettingService`; liefert `WorkItemListModeService` über `IServiceScopeFactory` + den `ServiceProvider` für direkte Scope-/DB-Zugriffe. Direkt wiederverwendbar für einen Gruppenzustands-Service.

### `WpfTestBase` (nur relevante Helfer)
Datei: `src/Softwareschmiede.Tests/E2E/WpfTestBase.cs`

- `LaunchApp(ensureDatabaseDeleted, environmentVariables)` — zentraler App-Start (inkl. `SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS`-Skip-Punkt); setzt `SOFTWARESCHMIEDE_TEST_DB_PATH` im Kindprozess.
- `RestartAppPreservingDatabase(environmentVariables?)` — reguläres Schließen des **testeigenen** Fensters (kein Kill) + Neustart mit gleicher Test-DB — für Persistenz-nach-Neustart-Nachweise.
- `OpenTestDbContext()` — direkter EF-Zugriff auf die Test-DB (Vorbedingungen wie Aufgaben-Status, `AppSettings`-Auswertung).
- `WaitOnRealMainwindow(app)` / `WaitForElement` / `WaitForTileCount(reader, expected)` — Fenster-/Element-Polling.
- `SkipWhenConPtyNotAvailable()` / `SkipWhenWpfE2ENotAvailable()` — Umgebungs-Skips.

## Befund zur Anforderung (Testlücke)

Es existiert **kein** Test, der ein Auf-/Zuklappen von Gruppen prüft — weder unit- noch E2E-seitig; ein solches Verhalten ist im Code schlicht nicht vorhanden. Die bestehenden Anker (`WorkItemsGroup:{Name}` am `GroupItem`) und Helfer (`GetWorkItemsGroupsNames`, `WaitForWorkItemsGroup`, `GetWorkItemTitlesInGroupOrder`, `SetWorkItemsListsMode`, `RestartAppPreservingDatabase`, `OpenTestDbContext`) bilden aber bereits alle Bausteine, die ein konsolidierter E2E-Test für Zuklappen → Persistenz → Moduswechsel → Neustart benötigt; neu nötig ist lediglich ein UIA-sichtbarer Schalter-Anker (siehe UIA-Befund in `inventory/logic.md`).
