# Tests — Ausgangszustand und Bestand

## Test-Ausgangszustand vor der Umsetzung

- Zeitpunkt (mit Zeitzone): 2026-11-29, ca. 18:04–18:15 Uhr +0100 (CET)
- Branch und Commit-ID: `task/issue-516-31b77324048142248cb031291edd9274-fix-n-todos-button-in-aufgaben`, Commit `15194d1b9927e0f8f5b6e2df325df7056f860987` (2026-11-29 12:01:05 +0100). `git diff staging --stat` ist leer — der Branch entspricht inhaltlich `staging`.
- Uncommittete Änderungen im getesteten Stand: nur die untracked Feature-Dokumentation unter `docs/features/task/issue-516-…/` (requirement.md, todo.md, diese inventory-Dateien); **keine** Änderungen an `src/`.
- Testumgebung und Runtime-/SDK-Versionen: Windows (Host `DESKTOP-CM8OBSG`), interaktive Desktop-Session (FlaUI-E2E nachweislich lauffähig), .NET SDK `11.0.100`, Laufzeit `.NET 11.0.0`, xUnit.net VSTest Adapter `4.0.1`, Konfiguration `Debug`. Bei allen `dotnet test`-Aufrufen wurde `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` inline gesetzt (Sandbox-Regel aus CLAUDE.md). Es lief eine Desktop-Installation `C:\Users\Martin\Desktop\Softwareschmiede\Softwareschmiede.exe` (PID 14472) **außerhalb** des Repo-`bin` — wurde nicht beendet und verursachte keine Build-Sperre.
- Ermittelte Testsuiten und Quellen der Testbefehle: `.github/workflows/pr-staging-ci.yml`/`staging-ci.yml` und CLAUDE.md definieren drei Testprojekte — `src/Softwareschmiede.Tests/` (Unit + FlaUI-E2E), `src/Softwareschmiede.IntegrationTests/`, `server/Softwareschmiede.StatusServer.Tests/` — jeweils in den Lanes `Category!=OsInterface` (regulär) und `Category=OsInterface` (E2E, ConPTY, Clipboard, echte Prozessstarts). `OsInterfaceAttribute` (`src/Softwareschmiede.Tests/Infrastructure/Testing/OsInterfaceAttribute.cs`) ist ein `ITraitAttribute` (Category=OsInterface); 8 Testklassen sind so markiert.

### Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| Build | `dotnet build Softwareschmiede.slnx -c Debug` | Repo-Root | 0 | — (0 Warnungen, 0 Fehler, 11,7 s) | — | — | [build-baseline.log](test-results/build-baseline.log) |
| Reguläre Lane | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj -c Debug --filter "Category!=OsInterface" --logger "trx;LogFileName=test-results-regular-tests-baseline.trx" --logger "console;verbosity=normal"` | Repo-Root | 0 der Shell-Pipeline (tee/tail); `dotnet test` meldet „Fehler beim Testlauf" | 2895 | 1 | 3 | [testrun-regular-lane.log](test-results/testrun-regular-lane.log), [test-results-regular-tests-baseline.trx](test-results/test-results-regular-tests-baseline.trx) |
| Integration regulär | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj -c Debug --filter "Category!=OsInterface" --logger "trx;…baseline.trx" --logger "console;verbosity=normal"` | Repo-Root | 0 | 438 | 0 | 0 | [testrun-integration-lane.log](test-results/testrun-integration-lane.log), [test-results-regular-integration-baseline.trx](test-results/test-results-regular-integration-baseline.trx) |
| StatusServer | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj -c Debug --logger "trx;…baseline.trx" --logger "console;verbosity=normal"` | Repo-Root | 0 | 184 | 0 | 0 | [testrun-statusserver.log](test-results/testrun-statusserver.log), [test-results-statusserver-baseline.trx](test-results/test-results-statusserver-baseline.trx) |
| OsInterface (betroffene Tests) | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj -c Debug --filter "Category=OsInterface&(FullyQualifiedName~End2EndTest.General_RepositoryAndWorkItems_E2E|FullyQualifiedName~ScmEventsE2ETests.ScmEvents_NewIssueWithTriggerComment_CreatesSingleTask_E2E)" --logger "trx;…baseline.trx" --logger "console;verbosity=normal"` | Repo-Root | 0 | 2 | 0 | 0 | [testrun-osinterface-affected.log](test-results/testrun-osinterface-affected.log), [test-results-osinterface-affected-baseline.trx](test-results/test-results-osinterface-affected-baseline.trx) |

Gesamtzahlen je Lauf laut `dotnet test`-Zusammenfassung: reguläre Lane 2899 Tests (3,99 min), Integration 438 (1,07 min), StatusServer 184 (8 s), OsInterface-Teilmenge 2 (3,22 min).

### Nachgewiesene bestehende Testfehler

| Test-ID inkl. Testfall | Suite / Dateipfad | Fehlerbild / Fehlermeldung | Lauf und Nachweis |
|-----------------------|------------------|---------------------------|-------------------|
| `Softwareschmiede.Tests.Infrastructure.Terminal.PseudoConsoleSessionTests.ReadLoopAsync_ReportsOutputChunksAnSink_AndUpdatesBufferStill` | `src/Softwareschmiede.Tests/Infrastructure/Terminal/PseudoConsoleSessionTests.cs` (Z. 245) | FluentAssertions: `Expected bufferChanged.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken) to be True, but found False.` — das `BufferChanged`-Event des Pseudo-Console-ReadLoops kam nicht innerhalb von 5 s; timing-/umgebungssensitiv, fachlich außerhalb des Anforderungsscopes (Terminal-Infrastruktur) | Lauf „Reguläre Lane", [testrun-regular-lane.log](test-results/testrun-regular-lane.log) + TRX |

Einmalig beobachtet, nicht wiederholt; für spätere „preexisting"-Einstufungen gilt ausschließlich dieser dokumentierte Lauf als Nachweis.

### Testlücken und Ausführungsprobleme

- **Nicht ausgeführte OsInterface-Tests:** Die volle Lane `Category=OsInterface` in `Softwareschmiede.Tests` (8 `[OsInterface]`-Klassen: `End2EndTest` in `MainTest.cs` mit den gebündelten Szenarien, `WpfE2ETests`, `ScmEventsE2ETests`, `ProjectDetailE2ETests`, `AppStartupLogInspectorTests`, `E2E_RepositoryInitialization*`, `E2E_RepositoryManagementTests` sowie weitere `[OsInterface]`-markierte Facts außerhalb `E2E/`) wurde nur für die zwei direkt von der Anforderung betroffenen Tests ausgeführt. Grund: sehr lange Gesamtlaufzeit der FlaUI-Suite; die zwei gezielt gewählten Tests decken exakt die zu ändernden UIA-Anker ab (`ActiveWorkItemKindLabel_*`, `OpenTodos:*`, `WorkItemsMode:*`, Navigation-Toggle).
- **Übersprungene Tests (reguläre Lane, 3 Stück):** `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException`, `SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged`, `SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged` — plattformbedingte Skips (Linux/macOS-Fälle unter Windows nicht ausführbar).
- **ConPTY:** Mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` melden ConPTY-abhängige Tests (`SkipWhenConPtyNotAvailable`) „Skipped" statt zu scheitern — in der regulären Lane sind keine solchen Tests enthalten (alle ConPTY-E2E tragen `[OsInterface]`); in der gezielten OsInterface-Teilmenge waren beide Tests nicht ConPTY-abhängig und liefen real.
- **Coverage-Collector der CI** (`--collect:"XPlat Code Coverage"`) wurde lokal nicht verwendet — reine Testergebnis-Erfassung.
- Es wurden keine Tests, kein Code und keine Testkonfiguration verändert.

## Testklassen (betroffener Bereich)

### `End2EndTest` (`src/Softwareschmiede.Tests/E2E/MainTest.cs` + partielle `E2E_*.cs`, `[OsInterface]`, `[Collection("E2E")]`)

- `General_RepositoryAndWorkItems_E2E` (MainTest.cs Z. 31) — gebündeltes Szenario; enthält u. a. `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (`E2E_WorkItemsListModes.cs` Z. 25–309). **Direkt betroffen:** prüft kompakte Kachel (KI-/SCM-/Status-Glyph, `KI Simulator`-HelpText), Auftragsart-Badge via `GetActiveTaskKindSymbol`/`GetActiveTaskKindLabel` („✋"/„Manuell", „⚠"/„Alert", Z. 143–146), `ClickOpenTodosButton` + `OpenTodosDialogView` ohne Kachel-Navigation (Z. 149–153), Moduswechsel Seitenleiste/Dashboard inkl. `EnsureNavigationExpanded`, Staffel-/Gruppenreihenfolge, Scroll-Nachweis, Modus-Persistenz und 4 `CaptureEvidence`-Screenshots (Z. 177, 204, 211, 249).
- `General_RepositoryAndWorkItems_E2E` enthält außerdem `Todo_CreateCheckoffDeleteAndCompletionValidation_E2E` (`E2E_TodoManagement.cs`), `SessionLimit_MarkerPauseLogAndUpdateSafe_E2E` u. a. — indirekt über die Kachel-Marker (`WorkItemCard:{Title}`) betroffen.
- **Baseline:** bestanden (2 min 35 s).

### `ScmEventsE2ETests` (`src/Softwareschmiede.Tests/E2E/E2E_ScmEvents.cs`, `[OsInterface]`)

- `ScmEvents_NewIssueWithTriggerComment_CreatesSingleTask_E2E` (Z. 838–949) — **direkt betroffen:** Warteanker `WaitForElement(window, cf => cf.ByAutomationId("ActiveWorkItemKindLabel_SCM Referenz 30"), Long)` (Z. 934) und `Assert.Single`-Zählung auf denselben Anker (Z. 936) als Nachweis „genau ein Aufgabeneintrag". Muss auf einen verbleibenden Anker umgestellt werden (voraussichtlich `ActiveWorkItemKindSymbol_…`).
- `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline`, `ScmEvents_RepositoryResolution_StaysWithinBudgetAndGates_OnRateLimit` — nicht direkt betroffen, nicht ausgeführt.
- **Baseline:** bestanden (35 s).

### `MainWindowViewModelTests` (`src/Softwareschmiede.Tests/App/ViewModels/MainWindowViewModelTests.cs`)

- `RefreshActiveWorkItemsAsync_ShouldMapKindFieldsPerKind` (Z. ~570–599, `[Theory]` je Auftragsart) — prüft `Kind`, `KindSymbol`, `KindLabel`, `KindGroupName`-Mapping; bleibt gültig, da `KindLabel` weiterhin befüllt wird.
- `RefreshActiveWorkItemsAsync_ShouldSetOpenTodoCountPerTask` (Z. 149) — `OpenTodoLabelText` „2 Todos"/„0 Todos".
- `ShowOpenTodosCommand_ShouldOpenDialogForSelectedTask` (Z. 214) — Dialog-Kette `IDialogService.ShowOpenTodosDialogAsync`.
- `IsDashboardVisible_ShouldReturnTrue_WhenCurrentViewIsDashboardViewModel` / `…False_WhenCurrentViewIsNotDashboard` (Z. 241/252) — Sichtbarkeitsquelle des ScrollViewers.
- **Keine** Tests für `IsNavigationExpanded`/`ToggleNavigationCommand`/die XAML-Sichtbarkeit der Seitenleiste — diese Logik ist nur per FlaUI-E2E verifizierbar.

### `WorkItemsListsViewTests` (`src/Softwareschmiede.Tests/App/ViewModels/WorkItemsListsViewTests.cs`)

- `KindSymbol_ShouldReturnExpectedGlyph_ForEachVisibleKind` (Z. 138–145), `KindSymbol_ShouldReturnNull_ForUnspecifiedAndUndefined` (Z. 150–154), `KindSymbol_ShouldBeDefinedAndDistinct_ForAllVisibleKinds` (Z. 159+) — Glyph-Mapping, Grundlage der neuen Badge-Sichtbarkeitsbindung.
- `Configure_ShouldApplyGroupingAndSorting_WhenModeIs*` / `Configure_ShouldPlaceFallbackGroupLast_WhenGrouped` / `Configure_ShouldOrderByPriorityWithinGroup_AndFlat` — `WorkItemListLayout`.

### `OpenTodosDialogViewModelTests` (`src/Softwareschmiede.Tests/App/ViewModels/OpenTodosDialogViewModelTests.cs`)

- Unit-Tests des Todos-Dialogs — nicht betroffen (Anforderung ändert Dialog nicht).

## Hilfsmethoden

### `MenuView` (`src/Softwareschmiede.Tests/E2E/Views/MenuView.cs`)

- `GetActiveTaskKindLabel(taskTitle)` (Z. 535–539) — liest UIA-Name von `ActiveWorkItemKindLabel_{titel}`; **entfällt**, da der XAML-Anker entfällt.
- `GetActiveTaskKindSymbol(taskTitle)` (Z. 526–530) — liest `ActiveWorkItemKindSymbol_{titel}`; verbleibt (Kommentar verweist bereits: Badge-`Border` erzeugt keinen `AutomationPeer`).
- `GetActiveTaskAiPluginSymbol`/`GetActiveTaskAiPluginName`/`GetActiveTaskScmPluginSymbol` (Z. 490–521) — Plugin-Glyphen/HelpText.
- `GetActiveTaskStatusGlyph` (Z. 547–562) — Status-Glyph via `WorkItemStatus:{titel}` + `TextPattern`, Fallback `ActiveWorkItemStatusGlyph_{titel}`.
- `ClickOpenTodosButton(taskTitle)` (Z. 567–574) — Klick auf `OpenTodos:{titel}`.
- `EnsureNavigationExpanded()` (Z. 387–412) — klappt die Navigation via „☰"-Button auf, erkennt den Zustand an `WorkItemsMode:Date`-Sichtbarkeit; **kein** `EnsureNavigationCollapsed()`-Gegenstück vorhanden (für die Zuklapp-Abnahme der Anforderung fehlt es).
- `SetWorkItemsListsMode(mode)`, `GetWorkItemsGroupsNames`, `WaitForWorkItemsGroup`, `GetActiveWorkItemTitlesInOrder`, `GetWorkItemTitlesInGroupOrder`, `WaitForTaskStatus`, `NavigateToTask` — Listen-/Gruppen-Helfer, gescoped auf `ActiveWorkItemsListMenu` (Konstante `WorkItemsListAutomationId`, Z. 14).

### `DashboardView` (`src/Softwareschmiede.Tests/E2E/Views/DashboardView.cs`)

- Spiegel-Helfer für die Dashboard-Einbettung: `WorkItemsListAutomationId = "ActiveWorkItemsListDashboard"`, `WorkItemsModePrefix = "DashboardWorkItemsMode:"`, `SetWorkItemsListsMode`, `GetWorkItemsGroupsNames`, `WaitForWorkItemsGroup`.

### `WpfTestBase` (`src/Softwareschmiede.Tests/E2E/WpfTestBase.cs`)

- `CaptureEvidence(AutomationElement, string)` (Z. 1016–1027) — **Screenshot-Konvention:** speichert `element.Capture()` als PNG in `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR`; ohne gesetzte Variable No-Op → reguläre Läufe erzeugen keine Bilder, Abnahme-Screenshots sind opt-in. Benennungsschema bisher `NN-<beschreibung>.png` (z. B. `01-seitenleiste-repository-gruppe-staffel.png`).
- `WaitForElement`, `LaunchApp`, `RestartAppPreservingDatabase`, `WaitOnRealMainwindow`, `SkipWhenWpfE2ENotAvailable` (`SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS`), `SkipWhenConPtyNotAvailable` (`SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS` via `ConPtyEnvironmentProbe`), `ResolveAppExePath` inkl. Override `SOFTWARESCHMIEDE_E2E_APP_PATH`.
- `ElementWaitHelper`: Timeouts `Short` = 20 s, `Medium` = 15 s, `Long` = 30 s.

### `E2E_WorkItemsListModes` (lokale Helfer)

- `FindAncestorScrollViewer(element)` (Z. 315–329) — findet den umgebenden ScrollViewer via `ScrollPattern` in der Ahnenkette; wiederverwendbar für Viewport-/Clipping-Abnahmen.
- `WaitForTileCount(reader, expected)` (Z. 333–347) — wartet auf stabile Kachelzahl.

### `OpenTodosDialogView` (`src/Softwareschmiede.Tests/E2E/Views/Dialogs/OpenTodosDialogView.cs`)

- `DialogView` mit `DialogTitle = "Offene Todos"`; per `WindowExtensions` im View-Pattern registriert.
