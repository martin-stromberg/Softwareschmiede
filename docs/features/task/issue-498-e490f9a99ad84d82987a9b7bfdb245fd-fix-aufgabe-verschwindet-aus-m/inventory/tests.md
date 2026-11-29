# Tests — Bestandsaufnahme und Test-Ausgangszustand

## Test-Ausgangszustand vor der Umsetzung

- Zeitpunkt (mit Zeitzone): **2026-11-29, ca. 08:00–08:10 Uhr CET (+0100)** (Mitteleuropäische Zeit, `date` liefert `+0100`)
- Branch und Commit-ID: `task/issue-498-e490f9a99ad84d82987a9b7bfdb245fd-fix-aufgabe-verschwindet-aus-m`, HEAD `065bf64139fa561142e2aae23bcdda5917e8709d` („Backmerge from main to staging (#512)")
- Uncommittete Änderungen im getesteten Stand: ausschließlich das untracked Verzeichnis `docs/features/task/issue-498-…/` (Anforderungs-/Inventardokumente); **keine** Änderungen an Produktivcode, Tests oder Testkonfiguration (`git status --short` zeigt nur `?? docs/features/task/issue-498-…/`)
- Testumgebung und Runtime-/SDK-Versionen: Windows, .NET SDK `11.0.100`; Ziel-Frameworks `net11.0` bzw. `net11.0-windows10.0.17763.0`; xUnit; Agent-Sandbox ohne interaktive Desktop-Session
- Ermittelte Testsuiten und Quellen der Testbefehle:
  - Projektregeln (`CLAUDE.md`): Stabile regular lane `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`; OS-interface-Tests (E2E, ConPTY, Clipboard, reale Prozessstarts) separat mit `--filter "Category=OsInterface"`; voller Build vor den Tests, nie `--no-build`; in dieser Sandbox `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` setzen.
  - CI-Workflow `.github/workflows/pr-staging-ci.yml`: Build `Softwareschmiede.slnx -c Debug` (`-p:TreatWarningsAsErrors=true` im Format-/Build-Check), Tests für `src/Softwareschmiede.Tests` und `src/Softwareschmiede.IntegrationTests` mit `--filter "Category!=OsInterface"`, `server/Softwareschmiede.StatusServer.Tests` ungefiltert.
  - Vor dem Testlauf ausgeführter Build: `dotnet build Softwareschmiede.slnx -c Debug` → **0 Warnungen, 0 Fehler** (Log: [build-debug.log](test-results/build-debug.log)).

### Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| Build (Voraussetzung) | `dotnet build Softwareschmiede.slnx -c Debug` | Repo-Wurzel | 0 | — (Build: 0 Warnungen/0 Fehler) | — | — | [build-debug.log](test-results/build-debug.log) |
| Softwareschmiede.Tests (regular) | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj -c Debug --filter "Category!=OsInterface"` | Repo-Wurzel | 0 | 2880 | 0 | 3 | [softwareschmiede-tests-regular.log](test-results/softwareschmiede-tests-regular.log) |
| Softwareschmiede.IntegrationTests (regular) | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj -c Debug --filter "Category!=OsInterface"` | Repo-Wurzel | 0 | 437 | 0 | 0 | [softwareschmiede-integrationtests-regular.log](test-results/softwareschmiede-integrationtests-regular.log) |
| Softwareschmiede.StatusServer.Tests | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj -c Debug` | Repo-Wurzel | 0 | 184 | 0 | 0 | [statusserver-tests.log](test-results/statusserver-tests.log) |

### Nachgewiesene bestehende Testfehler

**Keine.** Alle ausgeführten Tests bestanden im Ausgangslauf (0 Fehler in allen drei Suiten).
Über nicht ausgeführte Tests (OS-interface-Lane, siehe unten) wird keine Aussage getroffen.

### Testlücken und Ausführungsprobleme

- **OS-interface-Lane nicht ausgeführt** (`--filter "Category=OsInterface"` in `Softwareschmiede.Tests` und `Softwareschmiede.IntegrationTests`): umfasst FlaUI-E2E-Tests (u. a. `E2E_WorkItemsListModes`, `E2E_ScmEvents`), ConPTY-Tests, Clipboard- und reale Prozessstart-Tests — laut `CLAUDE.md` umgebungssensitiv und separat auszuführen. In dieser Agent-Sandbox existiert keine interaktive Desktop-Session; ConPTY-Tests sind hier nachweislich nicht isolierbar (Projektregel: explizites Skip-Flag `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` statt Auto-Detection). Umfang der nicht ausgeführten Tests: unbekannt (nicht enumeriert). Der Ausgangszustand dieser Tests ist damit **unbekannt**, nicht „preexisting grün/rot".
- **3 übersprungene Tests in `Softwareschmiede.Tests`** — plattformbedingte, beabsichtigte Skips (kein Fehlerbild):
  - `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException` — `Assert.SkipWhen(OperatingSystem.IsWindows(), …)`, gilt nur für Nicht-Windows.
  - `SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged` — `Assert.SkipUnless(OperatingSystem.IsMacOS(), …)`.
  - `SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged` — `Assert.SkipUnless(OperatingSystem.IsLinux(), …)`.
- `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` wurde bei allen Läufen gesetzt (Sandbox-Pflicht gemäß `CLAUDE.md`); in der regular lane ohnehin kein ConPTY-Test enthalten (`Category!=OsInterface`).
- Keine Build-, Setup- oder Infrastrukturfehler aufgetreten.

## Testklassen

### `WorkItemServiceTests` (`src/Softwareschmiede.Tests/Application/Services/WorkItemServiceTests.cs`)

Getesteter Bereich `GetActiveWorkItemsAsync` (InMemory-EF-Core):

- `GetActiveWorkItemsAsync_ShouldReturnWorkItemsWithStatusStartedOrWaiting_WhenCalled` (705) — nur `Started`/`Waiting` werden zurückgegeben.
- `GetActiveWorkItemsAsync_ShouldSortByLastCliStartDescThenByCreationDate_WhenCalled` (726) — Sortierung `LastCliStartUtc ?? CreatedAt` desc.
- `GetActiveWorkItemsAsync_ShouldIgnoreLastHeartbeatForSorting_WhenLastCliStartExists` (746) — Heartbeat beeinflusst die Sortierung nicht.
- `GetActiveWorkItemsAsync_ShouldLimitTo20Results_WhenMoreThan20Exist` (775) — **legt die zu entfernende `Take(20)`-Kappung fest** (25 angelegt → 20 erwartet; bei Umsetzung umzukehren).
- `GetActiveWorkItemsAsync_ShouldIncludeProject_WhenCalled` (791) — `Include(Project)`.
- `GetActiveWorkItemsAsync_ShouldIncludeGitRepository_WhenCalled` (808) — `Include(GitRepository)`.

### `WorkItemServiceTests` (Integration, `src/Softwareschmiede.IntegrationTests/Services/WorkItemServiceTests.cs`)

- `GetActiveWorkItemsAsync_ShouldSortByLastCliStartDescThenByCreationDate_WhenUsingSqlite` (364) — Sortierverhalten gegen echte SQLite-DB.

### `RunningAutomationsCountTests` (`src/Softwareschmiede.Tests/Application/Services/RunningAutomationsCountTests.cs`)

- `CountAsync_ReturnsNull_AtEmptyCandidateset` (69), `CountAsync_CountsWorkItemWithActiveRun` (79), `CountAsync_CountsNot_WhenPersistedRunstatusWaitsOnInput` (89), `CountAsync_CountsNot_AtWaitingWorkitemstatus` (101), `CountAsync_CountsNot_AtPausedWorkItem` (114), `CountAsync_CountsNot_AtCompletedExecution` (126), `CountAsync_CountsLiveStatus_RunsOverPersistenceOver` (143), `CountAsync_CountsNot_AtLiveStatusWaitsOnInput` (158), `CountAsync_CountsNot_AtPromptInQueue` (176), `CountAsync_CountsMixedSetCorrect` (191), `CountAsync_CountsDelayedScmEvent` (214), `CountAsync_CountsNot_AtNotDelayedEventstatus` (237) — Klassifikations- und `Verzögert`-Zählsemantik; nutzt `FakeActiveWorkItemsService` (die `Take(20)`-Kappung wird nicht gegen den echten Service geprüft — Lücke für den >20-Fall).

### `WorkItemsListsViewTests` (`src/Softwareschmiede.Tests/App/ViewModels/WorkItemsListsViewTests.cs`)

- `Configure_ShouldApplyGroupingAndSorting_WhenModeIsDate` (13), `…_WhenModeIsRepository` (24), `…_WhenModeIsAi` (38), `…_WhenModeIsKind` (52) — Deskriptor-Sätze aller vier Modi.
- `Configure_ShouldPlaceFallbackGroupLast_WhenGrouped` (64) — Fallback-Gruppen sortieren ans Ende.
- `Configure_ShouldSortWithinGroupBySortTimestampDesc` (82) — Zeitkriterium innerhalb der Gruppe.
- `KindSymbol_ShouldReturnExpectedGlyph_ForEachVisibleKind` (106), `KindSymbol_ShouldReturnNull_ForUnspecifiedAndUndefined` (115), `KindSymbol_ShouldBeDefinedAndDistinct_ForAllVisibleKinds` (122) — Badge-Glyphs.

### `MainWindowViewModelTests` (`src/Softwareschmiede.Tests/App/ViewModels/MainWindowViewModelTests.cs`)

Relevante Auswahl (~60 Tests):

- `RefreshActiveWorkItemsAsync_ShouldFillObservableCollection_WhenCalled` (129), `…_ShouldSetOpenTodoCountPerTask` (146), `…_ShouldMapLiveRunStatus` (171), `…_ShouldMapPausedUntilUtc_WhenTaskIsPaused` (191), `…_ShouldMapRepositoryName_WithRepoAndProjectFallback` (832), `…_ShouldMapPluginSymbol_WithFallbackGlyphTolerance` (863), `…_ShouldMapAiGroupsName` (912), `…_ShouldMapRepositoryGroupsName` (948), `…_ShouldMapSortTimestamp` (982), `…_ShouldMapKindFieldsPerKind` (576) — Mapping auf `ActiveWorkItemPanelItem`.
- `NavigateToDashboard_ShouldShareActiveWorkItemsListWithDashboardViewModel_WhenCalled` (392), `…_ShouldWireNavigateToWorkItemActionOnDashboardViewModel_WhenCalled` (599) — geteilte Collection.
- `RefreshActiveWorkItemsAsync_ShouldMarkCurrentTaskAsActive_WhenTaskDetailIsCurrentView` (404), `…_ShouldMoveActiveMarker_WhenNavigatingToAnotherTask` (424), `…_ShouldKeepActiveMarker_WhenListIsRefreshed` (447), `…_ShouldNotMarkAnyTaskActive_WhenCurrentViewIsDashboard` (466) — `IsActive`-Marker.
- `RunningCountChanged_ShouldReloadActiveWorkItemsList_WhenRaised` (616), `Dispose_ShouldUnsubscribeFromRunningCountChanged` (726) — Event-Verdrahtung.
- `RefreshActiveWorkItemsAsync_ShouldSkip_WhenAlreadyRunning` (673) — `_refreshGate`.
- `WorkItemsListsMode_ShouldDefaultToDate` (1007), `…_ShouldBeSettableAndRaisePropertyChanged` (1016), `…_ShouldRestorePersistedMode` (1030), `…_ShouldPersistModeOnChange_WithoutWriteBackOnRestore` (1054) — Modus-Persistierung.

### `ScmEventQueueViewModelTests` (`src/Softwareschmiede.Tests/Application/Services/ScmEventQueueViewModelTests.cs`)

- `OpenCommand_MatchesUndeliveredSelectionSemantics` (58), `CancelCommand_EnabledOnlyForNonFinalEvents` (78), `RetryCommand_ProcessedEvent_RequiresOpenOutboxAction` (100), `CancelledEvent_DisablesAllMutatingCommands` (260) — Command-Freigaberegeln.
- `FailedOutgoingAction_DiagnosticNameEventAndEventRetry` (160), `…_DiagnosticMatchesEventStatus` (195), `UncertainOutgoingAction_DiagnosticAdvisesManualGitHubCheck` (228) — Diagnosetexte.
- `LoadingFailure_ExplainsInitialFailureAndClearsOldFilterRows_ThenRecovers` (23), `SourceAuthenticationFailure_IsVisibleWithoutEvents_AndClearsAfterRecovery` (298), `RetrySourcesCommand_MonitoringDisabled_StillRunsBackmergeCycle` (401), `…_StillRunsPreparationCycle` (428) — Lade-/Quellenfehler-Pfade.

### `ScmEventOrchestratorTests` (`src/Softwareschmiede.Tests/Application/Services/ScmEventOrchestratorTests.cs`)

- `MissingWriteAccess_ExplainsTokenSettingsBeforeCliStart` (20), `Dispatch_ReactedStoredObservation_Waits` (41), `BlockedTask_IsNeverActivated` (227), `Confirmation_ChannelFailureThenManualInput_DoesNotAuthorizeLaterUnknownPrompt` (247), `ConfirmReady_LiftsNextAttemptLock` (309), `UnknownCliFormat_WaitsWithoutConfirmOption` (335), `ConfirmReady_UnsupportedVersion_DeliversAfterChannelProbe` (358), `DispatchCoreAsync_EventReachesEndStatus_RequestsStartCheck` (403) u. a.

### `ScmIncomingEventStatusTests` (`src/Softwareschmiede.Tests/Domain/Entities/ScmIncomingEventStatusTests.cs`)

- `NonBlocking_ShouldContainExactlyTheFourReleasedStatuses` (14), `Constants_ShouldNameAllTenKnownStatuses` (25), `NonBlocking_ShouldClassifyAllKnownStatuses` (51), `NonBlocking_ShouldExcludeUnknownStatuses` (60), `StartSlotFreeing_ShouldContainExactlyTheNonOccupyingStatuses` (68), `StartSlotFreeing_ShouldExcludeOccupyingStatuses` (87), `StartSlotFreeing_WartendIsDecoupledFromNonBlocking` (95) — hält Literalwerte und Freigabelisten fest.

### `CliUpdateSafetyServiceTests` (`src/Softwareschmiede.Tests/Application/Services/Updates/CliUpdateSafetyServiceTests.cs`)

- `CheckAsync_ShouldTreatTaskWithFreshHeartbeatAsRisky` (42), `…_ShouldNotTreatTaskWithStaleHeartbeatAsRisky` (62), `…_ShouldNotTreatTaskWithFutureSessionLimitAsRisky` (82), `…_ShouldTreatTaskWithExpiredSessionLimitAsRisky` (100) — Update-Sicherheitsprüfung; >20-Fall nicht abgedeckt.

### `StatusSnapshotProjectorTests` (`src/Softwareschmiede.Tests/Application/Services/StatusSnapshotProjectorTests.cs`)

- `CreateAsync_ProjectsInstanceVersionAndCount` (56), `…_ProjectsOnlyActiveOrWaitingWorkItems` (75), `…_MapsWorkItemDisplayFields` (95), `…_UsesLiveRunStatusFromStatusSource` (142), `…_ProjectsScmEventsNewestFirst_WithFallbackOnBadJson` (160), `…_NullLiteralObservationJson_YieldsEventWithoutReference` (201).

### `AutoShutdownOrchestratorTests` (`src/Softwareschmiede.Tests/Application/Services/AutoShutdownOrchestratorTests.cs`)

- Countdown-/Armierungslogik mit `FakeRunningAutomationsCount` (508) und `FakeRunningAutomationStatusSource` (490): u. a. `CountdownFlow_TriggersShutdownFirstAfterToleranceOut` (51), `StatuschangeWithPositiveCount_DisarmedCountdown` (111), `ReturnToNull_ArmedNewFullTolerance` (133), `Shutdown_WillPerNullPhaseOnlyOnceTriggered` (257).

### Integrationstests `ScmEventDispatchTests_*` (`src/Softwareschmiede.IntegrationTests/Services/`)

Relevant für den `VerarbeitungUngeklärt`-Korrelationsverdacht:

- `ScmEventDispatchTests_Reconcile.cs` — Kanalabgleich; Zeile 176: `clock.Now = clock.Now.AddMinutes(31)` → `VerarbeitungUngeklärt` nach Ablauf des `CompletionTimeout` (30 min, Zeilen 176–179); weitere `VerarbeitungUngeklärt`-Assertionen (36, 39, 67, 140, 147).
- Weitere Suiten: `_AgentActions`, `_Attachments`, `_Cancel`, `_Delay`, `_Devin`, `_HostRetry`, `_IssueBodyUpdate`, `_IssuePreparation`, `_Limit`, `_Ordering`, `_PromptAppendix`, `_Stability`, `_Startcheck`, `ScmEventMonitoringServiceTests_*`, `ScmTaskCompletionMonitoringServiceTests`, `ScmPromptSessionAdapterReadySignalTests`.

### E2E (Category `OsInterface`, nicht im Ausgangslauf ausgeführt)

- `src/Softwareschmiede.Tests/E2E/E2E_WorkItemsListModes.cs` — FlaUI-Test der Listen-Modi; findet die Liste per `ActiveWorkItemsListMenu` (Zeile 82).
- `src/Softwareschmiede.Tests/E2E/Views/MenuView.cs` / `DashboardView.cs` — Page-Objects mit AutomationIds `ActiveWorkItemsListMenu`/`ActiveWorkItemsListDashboard`, Gruppenanker `WorkItemsGroup:{Name}`, Kachel-Anker `WorkItemNavigate:{Titel}`, `WorkItemStatus:{Titel}`.
- `E2E_ScmEvents.cs`, `E2E_ScmRegressionSimulator.cs`, `E2E_WorkItemPause.cs`, `E2E_WorkItemStart.cs` — weitere betroffene E2E-Pfade.

## Hilfsmethoden

### Test-Fakes (`MainWindowViewModelTests.cs`)

- `DelayingActiveWorkItemsService` (1086) — `IActiveWorkItemsService`-Fake mit steuerbarer Verzögerung (`Enable`, 1108ff.) für den `_refreshGate`-Test.
- `CountingActiveWorkItemsService` (1128) — zählt Aufrufe von `GetActiveWorkItemsAsync` für den `RunningCountChanged`-Reload-Test.

### Test-Fakes (`RunningAutomationsCountTests.cs`)

- `FakeActiveWorkItemsService` (253) — liefert eine vorgegebene `List<WorkItem>` **ohne** Kappung; die `Take(20)`-Grenze des echten `WorkItemService` wird hier nicht abgebildet.
- `FakeStatusSource` (259) — `IRunningAutomationStatusSource`-Fake mit steuerbarem Live-Status.

### Test-Fakes (`AutoShutdownOrchestratorTests.cs`)

- `FakeRunningAutomationStatusSource` (490) — löst `RunningCountChanged` steuerbar aus (`Raise`).
- `FakeRunningAutomationsCount` (508) — steuerbarer `IRunningAutomationsCount` inkl. Blockier-Gate (`BlockNextCalls`, `GetBlockingFree`).

### Test-Infrastruktur

- `MainWindowViewModelUpdateTestBase` (`src/Softwareschmiede.Tests/App/ViewModels/MainWindowViewModelUpdateTestBase.cs`) — DI-Aufbau der ViewModel-Tests; registriert `IActiveWorkItemsService` → `WorkItemService` (72) und injiziert den Service in den `MainWindowViewModel`-Konstruktor (117).
- `ScmE2EFixture` / `WpfTestBase` (`src/Softwareschmiede.Tests/E2E/`) — App-Start und UIA-Grundlagen der FlaUI-Tests; `ConPtyEnvironmentProbe`/`WpfTestBase` lesen `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS`.
