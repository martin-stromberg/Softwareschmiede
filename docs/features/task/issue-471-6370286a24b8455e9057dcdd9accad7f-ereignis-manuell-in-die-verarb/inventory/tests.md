# Tests — SCM-Ereignis-Warteschlange und projektweiter Test-Ausgangszustand

## Test-Ausgangszustand vor der Umsetzung

- Zeitpunkt (mit Zeitzone): 2026-11-30, ca. 04:53–05:12 UTC+01:00 (`W. Europe Standard Time`)
- Branch und Commit-ID: `task/issue-471-6370286a24b8455e9057dcdd9accad7f-ereignis-manuell-in-die-verarb` @ `a5eb9677179e6c3d702b679d4b27306b3b2a1dd8` („fix: „N Todos"-Button in Aufgabenkachel wird bei schmaler Seitenleiste beschnitten (#520)")
- Uncommittete Änderungen im getesteten Stand: keine Code-Änderungen; ausschließlich das ungetrackte Feature-Verzeichnis `docs/features/task/issue-471-.../` (Übersetzung `requirement.md` und die hier erzeugten Inventar-Nachweise).
- Testumgebung und Runtime-/SDK-Versionen: Windows, .NET SDK 11.0.100, Ziel-Framework `net11.0` (App `net11.0-windows10.0.17763.0`), xUnit.net VSTest Adapter v4.0.1.
- Ermittelte Testsuiten und Quellen der Testbefehle: `.github/workflows/pr-staging-ci.yml` (Jobs `build-and-test` = reguläre Lane `Category!=OsInterface` für `Softwareschmiede.Tests`, `Softwareschmiede.IntegrationTests`, `server/Softwareschmiede.StatusServer.Tests`; Job `os-interface-tests` = nicht-blockierende Lane `Category=OsInterface` mit `SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS=1` + `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`) sowie `CLAUDE.md` (reguläre Lane als stabile Referenz; OsInterface separat; ConPTY-Skip-Variable in dieser Sandbox verpflichtend).

### Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| Build | `dotnet build Softwareschmiede.slnx -c Debug` | Repo-Root | 0 | — (0 Warnungen, 0 Fehler, ~8,5 s) | — | — | Konsolenausgabe (nicht gesichert; Ergebnis „erfolgreich") |
| Regular `Softwareschmiede.Tests` | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj -c Debug --filter "Category!=OsInterface" --logger "trx;LogFileName=regular-tests.trx"` | Repo-Root | 0 | 2926 | 0 | 3 | [trx](test-results/regular-tests.trx), [Konsolen-Log](test-results/regular-tests-console.log) |
| Regular `Softwareschmiede.IntegrationTests` | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj -c Debug --filter "Category!=OsInterface"` | Repo-Root | 0 | 438 | 0 | 0 | [trx](test-results/regular-integration.trx), [Konsolen-Log](test-results/regular-integration-console.log) |
| Regular `Softwareschmiede.StatusServer.Tests` | `dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj -c Debug` | Repo-Root | 0 | 184 | 0 | 0 | [trx](test-results/regular-statusserver.trx), [Konsolen-Log](test-results/regular-statusserver-console.log) |
| OsInterface `Softwareschmiede.Tests` | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj -c Debug --filter "Category=OsInterface"` | Repo-Root | 0* | 53 | 1 | 22 | [trx](test-results/os-interface-tests.trx), [Konsolen-Log](test-results/os-interface-tests-console.log) |
| OsInterface `Softwareschmiede.IntegrationTests` | gleiche Env-Variablen, `--filter "Category=OsInterface"` | Repo-Root | 0 | 19 | 0 | 0 | [trx](test-results/os-interface-integration.trx), [Konsolen-Log](test-results/os-interface-integration-console.log) |

\* Der `dotnet test`-Prozess endete mit gemeldeter Zusammenfassung „Fehler beim Testlauf" (1 fehlgeschlagener Test); der von `tee` weitergegebene Exit-Code des Pipelinesegments war 0 — maßgeblich ist der dokumentierte Fehlschlag unten.

### Nachgewiesene bestehende Testfehler

| Test-ID inkl. Testfall | Suite / Dateipfad | Fehlerbild / Fehlermeldung | Lauf und Nachweis |
|-----------------------|------------------|---------------------------|-------------------|
| `Softwareschmiede.Tests.App.Controls.TerminalControlTests.ReadClipboardAndInsertAsync_ClipboardAccessThrows_LogsWarningAndContinues` | `Softwareschmiede.Tests` (OsInterface), `src/Softwareschmiede.Tests/App/Controls/TerminalControlTests.ClipboardPaste.cs:191` | `Moq.MockException`: „ein Fehler beim Zwischenablage-Einfügen muss geloggt werden statt still verworfen zu werden" — erwarteter `ILogger.Log`-Aufruf mit `LogLevel.Warning` wurde nie ausgeführt (0 Invocations). Umgebungsabhängiger Zwischenablage-/STA-Test ohne Bezug zum SCM-Ereignisbereich. | OsInterface-Lauf `Softwareschmiede.Tests`, [Konsolen-Log](test-results/os-interface-tests-console.log) (Zeilen ~32–55), [trx](test-results/os-interface-tests.trx) |

In den drei regulären Lanes (blockierende CI-Gates) wurden **keine** Testfehler nachgewiesen.

### Testlücken und Ausführungsprobleme

- **3 übersprungene Tests in der regulären Lane** (`Softwareschmiede.Tests`): `SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged`, `..._MacOS_RemainsUnchanged`, `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException` — plattformbedingte Skips (nur für Linux/macOS relevant, hier Windows).
- **22 übersprungene Tests in der OsInterface-Lane** (`Softwareschmiede.Tests`), mit ehrlichem Skip-Grund statt Timeout:
  - `SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS=1` (Agenten-Sandbox ohne interaktive Desktop-Session; gleiche Behandlung wie CI auf gehosteten Runnern): alle FlaUI-Fenstertests, darunter die drei SCM-Queue-E2E-Methoden `ScmEventsE2ETests.ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline`, `ScmEvents_RepositoryResolution_StaysWithinBudgetAndGates_OnRateLimit`, `ScmEvents_NewIssueWithTriggerComment_CreatesSingleTask_E2E`. → **Die Queue-UI (Buttons, Sichtbarkeit, Dialoge) ist in dieser Umgebung nicht automatisiert ausgeführt worden.**
  - `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` (per `CLAUDE.md` in dieser Sandbox verpflichtend; bestätigte Umgebungslimitation, kein Code-Defekt): ConPTY-E2E-Tests (u. a. `E2E_RepositoryInitializationExecutionTests.InitializationscriptExecution`, `End2EndTest.ConPty_*`).
- Ein übersprungener Test ist weder Erfolg noch Beleg für einen bereits vorhandenen Fehler: Der Stand der WPF-/ConPTY-E2E-Tests ist für diese Umgebung **unbekannt**; für die Anforderung relevant wäre ein Lauf in einer interaktiven Session (lokaler Entwickler-PC oder CI-Job `os-interface-tests`, dort nicht-blockierend).
- Es wurden weder Code noch Tests oder Testkonfiguration verändert; die Läufe basieren auf dem frisch gebauten `Debug`-Stand der Solution.

## Testklassen (bestehende Abdeckung des Bereichs)

### Unit-/Fixture-Tests `Softwareschmiede.Tests` (reguläre Lane, SQLite + gemockte Terminal-/Plugin-Grenzen)

#### `ScmEventOrchestratorTests`
Datei: `src/Softwareschmiede.Tests/Application/Services/ScmEventOrchestratorTests.cs`
- `MissingWriteAccess_ExplainsTokenSettingsBeforeCliStart` — `CanWrite`-Validierung bleibt Gate.
- `Dispatch_ReactedStoredObservation_Waits` — `AlreadyReactedRejection`-Gegenprüfung.
- `NoDefault_ActivatesTaskBeforeWaitingForSelection`, `SettingsDefaultCli_StartsTaskAndDelivers`, `UnresolvableSettingsDefaultCli_KeepsWaitingState`, `DisabledTaskPlugin_IfBackToGlobalDefault_Delivers`, `UnavailablePlugins_EventWaitsWithoutHardLock_ResumesAfterFix`, `ExplicitPluginPrefix_RemainsStrict_LocksOnUnavailable` — Plugin-Auflösung/Startkette.
- `BlockedTask_IsNeverActivated(status, paused)` — `BlockReason`-Gate für beendete/pausierte Aufgaben.
- `Confirmation_ChannelFailureThenManualInput_DoesNotAuthorizeLaterUnknownPrompt`, `TrustDialog_BlocksUntilAnswered_ThenDeliversAutomatically`, `ConfirmReady_LiftsNextAttemptLock`, `UnknownCliFormat_WaitsWithoutConfirmOption`, `ConfirmReady_UnsupportedVersion_DeliversAfterChannelProbe` — Bereitschafts-/Bestätigungsregeln.
- `DispatchCoreAsync_EventReachesEndStatus_RequestsStartCheck` — `RequestStartCheck` bei Endstati.

#### `ScmEventQueueViewModelTests`
Datei: `src/Softwareschmiede.Tests/Application/Services/ScmEventQueueViewModelTests.cs`
- `OpenCommand_MatchesUndeliveredSelectionSemantics(status, attempt, enabled)` — Freigabe-Matrix des Öffnen-Befehls.
- `CancelCommand_EnabledOnlyForNonFinalEvents`, `CancelledEvent_DisablesAllMutatingCommands`, `CancelledEvent_ListsAndCancelledAndAll_NotWaiting` — Abbrechen-Freigabe/-Wirkung.
- `RetryCommand_ProcessedEvent_RequiresOpenOutboxAction`, `ProcessedEvent_WithFailedAttachmentsAction_OffersWorkingRetry` — `CanRetryProcessed`.
- `FailedOutgoingAction_DiagnosticNameEventAndEventRetry`, `FailedOutgoingAction_DiagnosticMatchesEventStatus`, `UncertainOutgoingAction_DiagnosticAdvisesManualGitHubCheck` — Diagnose-/Recovery-Hinweise.
- `ResendCommand_WhenAttemptNoLongerMatches_ShowsExplainingMessage` — Resend-Bestätigungslogik.
- `LoadingFailure_...`, `SourceAuthenticationFailure_...`, `UnassignedSources_...`, `InboxDiscardDiagnostic_...`, `RetrySourcesCommand_MonitoringDisabled_StillRunsBackmergeCycle`, `RetrySourcesCommand_StillRunsPreparationCycle` — Laden/Diagnose/Überwachungs-Schalter.

#### `ScmEventStoreTests`
Datei: `src/Softwareschmiede.Tests/Application/Services/ScmEventStoreTests.cs`
- `GetWorkItemIdsNeedingClarificationAsync_*` (5 Methoden) — Klärungs-Abfrage inkl. `Wartend` + `long.MaxValue`-Hard-Stop.

#### `ScmEventExecutionLimitServiceTests`
Datei: `src/Softwareschmiede.Tests/Application/Services/ScmEventExecutionLimitServiceTests.cs`
- `GetStartBlockReasonAsync_*` (20 Methoden) — globale/Plugin-Limits, Pausen- und `Ready`-Prompt-Freigaberegeln, `StartSlotFreeing`-Statusmatrix.
- `CheckAndReserveStartSlotAsync_*` (7 Methoden) — atomare Reservierung, Parallel-Claims, Verfall, Belegung.

#### `ScmEventCancelTests`
Datei: `src/Softwareschmiede.Tests/Application/Services/ScmEventCancelTests.cs`
- `Cancel_WaitingEvent_EndsAllProcessing`, `Cancel_FinalEvent_IsRejected`, `Cancel_PredecessorEvent_LetsSuccessorDispatchContinue`, `Cancel_DuringPromptWrite_ClosesEventWithoutDeliveredStatus`, `Cancel_DeliveredEvent_StopsReconciliation`.

#### `ScmIncomingEventStatusTests`
Datei: `src/Softwareschmiede.Tests/Domain/Entities/ScmIncomingEventStatusTests.cs`
- Fixiert alle zehn Statusliterale sowie die Listen `NonBlocking`, `StartSlotFreeing`, `NeedsManualClarification` (10 Methoden).

#### `ScmDispatchPriorityTests` / `ScmDelayDirectiveTests` / `ScmEventWireCompatibilityTests` / `ScmCliWorkspaceTrustTests`
Dateien: `src/Softwareschmiede.Tests/Application/Services/`
- Priorisierungs-Klassen/-Sortierung (13), Direktiven-Parsing (16), Serialisierungs-Kompatibilität (3), Trust-Konfigurationsdateien (8).

#### `ScmEventQueueViewTests_Theme`
Datei: `src/Softwareschmiede.Tests/App/Views/ScmEventQueueViewTests_Theme.cs`
- `Queue_ThemeChanges_RowsHeadersAndSelectionKeepReadableContrast` — Theme-Kontrast der Queue-View (reine View-Logik, kein FlaUI).

### Integrations-Tests `Softwareschmiede.IntegrationTests` (reguläre Lane, gleiche `ScmDispatchFixture`-Infrastruktur auf echtem SQLite)

#### `ScmEventDispatchTests*` (Dateigruppe `src/Softwareschmiede.IntegrationTests/Services/ScmEventDispatchTests*.cs`)
- `_Ordering`: `Dispatch_FollowUpBehindTerminalUnresolved_IsDelivered`, `Dispatch_FollowUpBehindTransientPredecessor_StaysWaiting`, `Dispatch_MultipleFollowUps_KeepRelativeOrder` — Vorgängerprüfung.
- `_Limit`: `Dispatch_GlobalLimitReached_EventWaitsWithReason`, `Dispatch_SlotFreed_WaitingEventStarts`, `Dispatch_PluginLimitReached_OnlyThatPluginWaits`, `Dispatch_BothLimit_GlobalDecidesWhenReached`, `Dispatch_ReconcileAttempt_IgnoresLimit`, `Dispatch_EndedOrArchivedTask_MarkedUndeliverable`, `Dispatch_RemovedTask_MarkedUndeliverable`, `Dispatch_TaskWithoutRepository_MarkedUndeliverable`, `OpenFromQueue_LimitReached_WaitsWithReason`, `Dispatch_ConcurrentStartDuringHealthCheck_GlobalLimitOne_ExactlyOneStarts`, `Dispatch_StartFails_ReservationReleasedForNextDispatch`, `Dispatch_HostActions_UnlimitedWhileSlotOccupied`, `Dispatch_TaskPaused_*`, `Dispatch_TaskReadyAtPrompt_SlotFreed_*`, `Dispatch_TaskReadyWithPendingEvent_SlotStaysOccupied`, `Monitor_PrioritizedDispatch_*`, `Monitor_GlobalLimitOne_ContinuationWinsSlotOverSequence`.
- `_Stability`: `Dispatch_ReadySinceYoungerThanDeadline_StaysWaiting`, `Dispatch_ReadyFlipsWithinDeadline_ResetsDeadline` — 10-s-Stabilisierungsfrist.
- `_Cancel`: `Monitor_SkipsCancelledEventEntirely`, `Monitor_CancelledEvent_DoesNotFlushPendingOutbox`.
- `_Delay`: `DeferredEvent_ReceivesWaitingCommentAndDeliversAfterTarget`, `Cancel_DeferredEvent_LiftsTaskPause`.
- `_HostRetry`: `DueHostResponse_DoesNotBypassDispatchDelay`, `CompletedEvent_RetriesHostResponseWithoutNewDispatch`.
- `_Startcheck`: `StartCheck_*` (9 Methoden) — ereignisgesteuerte Startprüfung inkl. `MonitoringDisabled_NoDispatch`.
- `_IssuePreparation`: `Dispatch_Preparation_*` (12 Methoden) — Aufbereitungspfad inkl. Schalter-, Limit- und Stabilisierungs-Gates.
- `_AgentActions`, `_Attachments`, `_Devin`, `_IssueBodyUpdate`, `_PromptAppendix`, `_Reconcile` — weitere Dispatch-Aspekte.
- Kern: `Monitor_ProcessesPastOneHundredWaitingEvents`, `Dispatch_GitHubActionsAuthoredObservation_Delivers`, `ConcurrentDispatchAndManualStart_PreserveWorkspaceAndStartOneProcess`, `Monitor_RepositoryAliases*`.

#### `ScmEventDelayIntakeTests` / `ScmEventCliExchangeAccessTests*` / `ScmEventMonitoringServiceTests_*` / `ScmEventPersistenceTests` / `ScmIssuePreparationMonitoringServiceTests` / `ScmTaskCompletionMonitoringServiceTests` / `ScmResolutionBudgetTests` / `ScmPromptSessionAdapterReadySignalTests`
Verzeichnis: `src/Softwareschmiede.IntegrationTests/Services/`
- Verzögerungsaufnahme (7), Kanalzugriff/Erkennung (12+3 OsInterface), Monitoring-Pfade, Persistenz, Aufbereitungs-Discovery, Abschluss-Gate-Matrix (`Monitor_EventWithStatus_CompletionGate` spiegelt `NonBlocking`), Budget, Ready-Signale.

### E2E-Tests `Softwareschmiede.Tests` (OsInterface-Lane — hier übersprungen)

#### `ScmEventsE2ETests`
Datei: `src/Softwareschmiede.Tests/E2E/E2E_ScmEvents.cs` (`[OsInterface]`, `[Collection("E2E")]`, `WpfTestBase`)
- `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` — konsolidierte FlaUI-Strecke: Queue-Navigation, `ScmEventOpen` (CLI-Auswahl), Zustellung, Filter, blockierte Aufgaben, `ScmEventRetry`, `ScmEventConfirmReady`, `ScmEventCheckStatus`, `ScmEventResend` inkl. Bestätigungsdialoge.
- `ScmEvents_RepositoryResolution_StaysWithinBudgetAndGates_OnRateLimit`, `ScmEvents_NewIssueWithTriggerComment_CreatesSingleTask_E2E`.

#### `E2E_ExecutionLimits`
Datei: `src/Softwareschmiede.Tests/E2E/E2E_ExecutionLimits.cs`
- Setzt `ScmEventExecutionLimitService.GlobalLimitKey`/`PluginLimitKey` über die echte Einstellungs-UI (OsInterface).

## Hilfsmethoden / Testinfrastruktur

### `ScmDispatchFixture`
Datei: `src/Softwareschmiede.Tests/Helpers/ScmDispatchFixture.cs` (`internal sealed`, `IAsyncDisposable`)
- Echtes SQLite + echter Dienststapel (`AddScmTestServices`), nur Grenzen gemockt: `IGitPlugin` (als `IScmEventSource`/`IScmEventResponder`/`IScmAgentAccess`/`IScmNotificationSource`, optional `IScmAssignmentSource`), `IAiPlugin`, `IWorkingDirectoryResolver`, `ITerminalSessionFactory` (startet `cmd.exe ping`-Dummyprozess + gemockte `ITerminalSession` mit Banner/Prompt).
- `InitializeAsync` (DB `EnsureCreated` + `ScmEventStartupGate.Ready`), `AddAsync(...)` (Projekt/Repo/Aufgabe/Ereignis anlegen), `RunMonitorAsync` (Zyklus + Stabilisierungsfrist via `AdvancePastStabilityPeriod`), `ConfigureIssue`/`ConfigureMentionObservations`/`ConfigureDescriptionObservations`/`ConfigurePullRequestRead`/`ConfigureAssignmentSource`, `AddNotification`, `Prompts`/`Responses`/`Sessions`/`StartSpecs` zur Beobachtung.
- `ScmAiProfile`: Terminal-Profile `Simulator` (JSON-Simulator) und `Devin` (Banner/Prompt/`OnWritePrompt`-Hook).

### `ScmTestServices`
Datei: `src/Softwareschmiede.Tests/Helpers/ScmTestServices.cs` (`internal static`)
- `AddScmTestServices(...)`: registriert den kompletten SCM-Dienststapel inkl. `ScmEventOrchestrator`, `ScmEventExecutionLimitService` + eigener `ScmStartSlotReservationPool` (Test-Isolation), `ScmStartCheckService`, `DevelopmentProcessService` etc.

### `TestTimeProvider`
Datei: `src/Softwareschmiede.Tests/Helpers/TestTimeProvider.cs`
- Steuerbare `TimeProvider`-Uhr; `AdvancePastStabilityPeriod` überwindet `DeliveryStabilityPeriod` ohne echtes Warten.

### `ScmE2EFixture` / `WpfTestBase`
Dateien: `src/Softwareschmiede.Tests/E2E/ScmE2EFixture.cs`, `WpfTestBase.cs`
- FlaUI-Fixture (`ScmE2EFixture` mit isoliertem GitHub-Transport/`ScmE2E*` Diensten) und Fenster-Helfer (`Element`, `Click`, `WaitText`, `WaitContains`, `SkipWhenWpfE2ENotAvailable`).

### `ClipboardTestLock` / `OsInterface`-Attribute
Dateien: `src/Softwareschmiede.Tests/Infrastructure/Testing/` (`OsInterfaceAttribute`, `OsInterfaceFactAttribute`, `OsInterfaceTheoryAttribute`)
- `OsInterface`-Trait (`Category=OsInterface`) markiert umgebungssensitive Tests; Env-Skips `SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS`/`SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS` melden ehrliches „Skipped".
