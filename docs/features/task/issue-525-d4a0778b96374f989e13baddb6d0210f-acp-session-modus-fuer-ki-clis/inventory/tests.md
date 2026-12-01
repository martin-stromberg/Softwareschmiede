# Tests (Bestand und Ausgangszustand)

## Test-Ausgangszustand vor der Umsetzung

- **Zeitpunkt (mit Zeitzone):** 2026-12-01, 20:41–21:35 UTC+01:00 (Beginn Baseline-Erfassung 20:41:33 +0100; letzter Lauf ~21:3x +0100).
- **Branch und Commit-ID:** `task/issue-525-d4a0778b96374f989e13baddb6d0210f-acp-session-modus-fuer-ki-clis`, Commit `98243b3e23d2542fd6cc2797520be445d3cbb974`.
- **Uncommittete Änderungen im getesteten Stand:** Keine Codeänderungen; nur die neu angelegten, noch unversionierten Dokumentationsdateien unter `docs/features/task/issue-525-…/` (`requirement.md`, `inventory/`). Getesteter Stand = HEAD.
- **Testumgebung und Runtime-/SDK-Versionen:** Windows, .NET SDK 11.0.100 (zusätzlich 10.0.404 installiert); Testziel `net11.0` bzw. `net11.0-windows10.0.17763.0`. Agenten-Sandbox **ohne** funktionierende ConPTY-Isolation — daher bei allen `dotnet test`-Läufen `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` gesetzt (vgl. CLAUDE.md, Abschnitt Testing).
- **Voraussetzung Build:** `dotnet build Softwareschmiede.slnx` (Debug) — **erfolgreich, 0 Warnungen, 0 Fehler** (~24 s).
- **Ermittelte Testsuiten und Quellen der Testbefehle:** CI-Workflows `.github/workflows/pr-staging-ci.yml` / `staging-ci.yml` / `release.yml` definieren drei Testprojekte mit je Regular- (`Category!=OsInterface`) und OS-Interface-Lane (`Category=OsInterface`), StatusServer-Tests ungefiltert. Zusätzlich CLAUDE.md: stabile Lane = `Softwareschmiede.Tests` mit `Category!=OsInterface`, OS-Interface separat, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` in dieser Sandbox.

### Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| 1 – Tests, regular | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` | Repo-Root | 0 | 2967 | 0 | 3 (gesamt 2970) | [TRX](test-results/baseline-nosinterface.trx), [Log](test-results/baseline-nosinterface-console.log) |
| 2 – Tests, OS-Interface | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface"` | Repo-Root | 1 (Testfehler) | 70 | 1 | 5 (gesamt 76) | [TRX](test-results/baseline-osinterface.trx), [Log](test-results/baseline-osinterface-console.log) |
| 3 – IntegrationTests, regular | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj --filter "Category!=OsInterface"` | Repo-Root | 0 | 440 | 0 | 0 | [TRX](test-results/baseline-integration-nosinterface.trx), [Log](test-results/baseline-integration-nosinterface-console.log) |
| 4 – IntegrationTests, OS-Interface | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj --filter "Category=OsInterface"` | Repo-Root | 0 | 19 | 0 | 0 | [TRX](test-results/baseline-integration-osinterface.trx), [Log](test-results/baseline-integration-osinterface-console.log) |
| 5 – StatusServer.Tests | `dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` | Repo-Root | 0 | 184 | 0 | 0 | [TRX](test-results/baseline-statusserver.trx), [Log](test-results/baseline-statusserver-console.log) |

### Nachgewiesene bestehende Testfehler

| Test-ID inkl. Testfall | Suite / Dateipfad | Fehlerbild / Fehlermeldung | Lauf und Nachweis |
|-----------------------|-------------------|----------------------------|-------------------|
| `Softwareschmiede.Tests.E2E.ScmEventsE2ETests.ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` | `src/Softwareschmiede.Tests/E2E/E2E_ScmEvents.cs` (Aufrufkette Zeile 275 → `MissingVariantsAsync` Zeile 807 → `ScmE2EFixture.WaitEventCoreAsync` Zeile 205) | `System.TimeoutException` nach 5 m 22 s: „SCM Aufgabe 2: erwartet Verarbeitet, tatsächlich Wartend: Eingabebereitschaft unbekannt. Für die angezeigte CLI-Sitzung bestätigen." — der konsolidierte SCM-E2E-Lauf (real App + Simulator-Pipeline) bleibt im Schritt „E3-Bereitschaft/Varianten" an der Eingabebereitschafts-Erkennung hängen; alle vorherigen Teilaspekte des Tests (E1–E6) liefen laut Standardausgabe erfolgreich durch. Fixture/Evidence: `C:\Users\Martin\AppData\Local\Temp\softwareschmiede_scm_e2e_c52ee6fd87144869a16fd29ad9d17ebc`. | Lauf 2, [TRX](test-results/baseline-osinterface.trx) |

Einziger nachgewiesener Fehlschlag des Ausgangsstands. Ob dieser Fehlschlag umgebungsbedingt ist (dieselbe Sandbox-Einschränkung wie die ConPTY-Isolationsproblematik, für die `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS` existiert) oder flaky, ist aus einem Einzellauf nicht ableitbar — er gilt jedenfalls als **preexisting dokumentiert** für spätere Vergleiche.

### Übersprungene Tests im Ausgangslauf

| Test | Suite | Grund |
|------|-------|-------|
| `End2EndTest.TerminalText_LiveMarkCopyAndKeepSelection_E2E`, `End2EndTest.ConPty_LifecycleAndReplay_E2E`, `End2EndTest.ConPty_SessionReattach_NoDoubleoutput_E2E`, `End2EndTest.ConPty_FurtherLifecycleScenarios_E2E`, `E2E_RepositoryInitializationExecutionTests.InitializationscriptExecution` | `Softwareschmiede.Tests` (Lauf 2) | `SkipWhenConPtyNotAvailable()` / `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` — bestätigte Sandbox-Limitation (ConPTY-Kindprozess nicht auf Pseudo-Console isolierbar), kein Codefehler; laufen in VS/interaktiv normal. |
| `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException` | `Softwareschmiede.Tests` (Lauf 1) | Plattformbedingt (nur Nicht-Windows). |
| `SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged`, `…_Linux_RemainsUnchanged` | `Softwareschmiede.Tests` (Lauf 1) | Plattformbedingt (nur macOS/Linux). |

### Testlücken und Ausführungsprobleme

- Kein Build-, Setup- oder Infrastrukturfehler aufgetreten; alle fünf Läufe liefen vollständig durch.
- ConPTY-abhängige E2E-Tests (5 Methoden, siehe oben) waren in dieser Umgebung bewusst nicht ausführbar — kein Erfolg, kein Fehlschlagsnachweis; Zustand in interaktiver Session unbekannt.
- Keine Tests für ACP/JSON-RPC vorhanden — der gesamte ACP-Pfad (Framing, Handshake, `session/update`-Mapping, `request_permission`, Modus-Persistenz, strukturiertes Transkript, ACP-Startfehler) ist testseitig Neuland.

## Testklassen (relevante Bestandsabdeckung)

### Terminal-Infrastruktur (`src/Softwareschmiede.Tests/Infrastructure/Terminal/`)

#### `TerminalSessionServiceTests`
- `StartAsync_SpecWithoutFileName_ThrowsArgumentException`, `StartAsync_ExecutableNotFound/NotExecutable_ThrowsWithMarkerAndDiagnostics`, `StartAsync_CmdShimSpec_LauncherReceivesNormalizedSpec`, `StartAsync_HealthCheckWillAnPreflightPassedthrough`, `StartAsync_WithoutSupportsPty_PipeWithDiagnostics`, `StartAsync_ForcePtyUnavailable_PipeWithDiagnosticsMarker`, `StartAsync_RequiresPtyWithoutPty_ThrowsWithMarkerAndDiagnostics`, `StartAsync_DiagnosticsCapableSink_ReceivesMarkerOverDiagnosticsChannel`, `StartAsync_ReplayBudgetInvalid/TerminalsizeInvalid_ThrowsArgumentOutOfRange` — Startpfad-Validierung, Fehlermarker, Backend-Auswahl.

#### `TerminalSessionDiagnosticsTests`
- `RunPreflightAsync_AllOk_SuggestsPtyAndCallsHealthCheck`, `…_ForcePtyUnavailable_SuggestsPipe`, `…_RequiresPtyWithoutPty_SuggestsError`, `…_ExecutableNotStartable_ErrorAndNoHealthCheck`, `…_WithoutSupportsPty_SuggestsPipe`, `…_Terminalsize_CheckMirrorsHardvalidation`, `…_HealthCheckFalse/ThrowsException_NotFatalErrorEntry` — Preflight-Logik (Vorlage für ACP-Preflight).

#### `TerminalExecutableResolverTests`
- `Resolve_AbsoluteExePath_RemainsDirect`, `…_BareName_FindsExeOnSpecPath/OnlyCmdShimExisting_WrapsCmdExeC`, `…_CmdBatPath_WillToCmdExeCNormalizes`, `…_NotFound_StatusNotFound`, `…_FoundButNotExecutable_StatusNotExecutable`, `…_ExtensionlessScriptBesideCmdShim_WrapsCmdShim`, `…_EmptyFileName_StatusNotFound` u. a. — PATHEXT/`where`-Auflösung (auch für `devin`-Executable im ACP-Start relevant).

#### `PseudoConsoleSessionTests` (+ `_WriteInputAsync`, `_WritePromptAsync`)
- Leseschleife (`ReadLoopAsync_*`), Buffer/Replay (`RebuildBufferFromReplay_*`, `BufferChanged`), Output-Sink-Verdrahtung, `Resize`-Deduplikation, `Exited`/`Failure`/`Failed`-Semantik, `WriteInputAsync`-Chunking/Serialisierung, `WritePromptAsync`-Submit-Verhalten inkl. `PromptSubmitDelay`/`RepeatCount` (Devin-Szenarien: getrennte Batches, Wiederholungen, Fremd-Input serialisiert).

#### `CliRuntimeStatusEvaluatorTests`
- `Determine_ReturnsInactive_WhenProcessIsNotRunning`, `…_Runs_WhenOutputIsRecent`, `…_WaitsOnInput_WhenActivityIsStale`, `…_Runs_WhenInputIsRecent` — die 4-s-Heuristik (im ACP-Modus durch Protokollzustand ersetzt).

#### `CliOutputRecorderTests`
- `OnOutputChunk_DrawsChunksWithOffsetAndBytecopy`, `…_BudgetExceeded_StopsKeepsIntactPrefix`, `Complete_SetsEndUtc_Idempotent`, `GetRecording_ReturnsIndependentSnapshot`, `Recorder_ImplementsNotITerminalDiagnosticsSink` — Rohbyte-Mitschnitt.

#### `CliReplayRecordingStoreTests`
- Roundtrip, `EndUtc`-Null, Fehlerfälle (Magic, Version, Truncated Header/Records, Geometrie, PluginName-Länge), UTC-Normalisierung, Datei-Wrapper — `.clireplay`-Format.

#### `TerminalReplayBufferTests` / `TerminalReplaySessionTests`
- Ringpuffer-Budget; Replay: `Replay_CreatesSameBufferAsLiveSession`, Pause/Resume, `StepBefore`/`StepBack` (Schrittmodus), `Exited`, Geometrie — Neuanbindung/Replay-Pendant für ACP-Transkript.

#### `CompositeTerminalOutputSinkTests` / `AnsiSequenceParserTests` / `SimulatedPseudoConsoleProcessLauncherTests`
- Sink-Fächerung inkl. Diagnose-Kanal; ANSI-Parsing (für ACP-Modus ungenutzt); simulierter Launcher inkl. CR-Übersetzung.

### Plugin-Vertrag und Plugins

#### `CliAiPluginBaseTests` (`Domain/Abstractions/`)
- `StartCliAsync_*`, `GetCliHelpTextAsync_*`, `AppendCommandLineParameter_*`, `RunOneShotTextGenerationAsync_*`, `GetTerminalStartSpecAsync_MapsProcessStartInfoAndCapabilities`, `BuildTerminalStartSpec_FileNameEmpty_Throws`, `GetTerminalStartSpecAsync_RequiresPtyPlugin_ReturnsRequiresPtyCapability` — Spec-Mapping/Capabilities (Anker für `SupportsAcp`/`AcpSessionSpec`-Tests).

#### `DevinPluginTests` (`Infrastructure/Plugins/`)
- `PluginMetadata_ShouldExposeExpectedValues`, `SupportsSessionContinuation_ShouldReturnTrue`, `PromptSubmitDelay_ShouldRequireSeparateDelayedSubmit`, `GetTerminalStartSpecAsync_MapsPromptSubmitDelayIntoSpec`, `StartCliAsync_*` (Executable-Auflösung, konfigurierter Pfad, Parameter, CommandLineParameters, keine Auth-Env-Vars), `GetCliHelpTextAsync_*`, `BuildIssueTemplateFillInvocation_*` — alles Konsolenpfad; keine Modus-Tests.

#### Weitere Plugin-Tests
- `ClaudeCliPluginTests`, `CodexPluginTests`, `GitHubCopilotPluginTests`, `AiSimulatorPluginTests` (u. a. `GetTerminalStartSpecAsync_ReturnsInteractiveShellWithBanner`), `PluginManagerTests`/`_Whitelist` — unverändert grüne Regression.

### Application Services

#### `AiExecutionServiceTests` (+ `_WorkingDirectory`, `…_InSourceDirectory`, `AiExecutionServiceCliRecordingTests`)
- `StartTerminalSessionAsync_*` (Started, Früh-Exit, Failed-vor-Verdrahtung → Error, Fehlerstatt-Stopped, Log-Trennung pro WorkItem, Tail-Output-Drain), `SecondStart_FiresCliRunActive_InsteadStarted`, `GetLiveRunStatus_*`, `GetCliRecording_*` (Budget, MaxRecordingCount, TimeProvider) — zentrale Session-Registry (ACP-Strecke wird hier angebunden).

#### `SettingsViewModelTests*` / `TaskDetailViewModelTests*`
- `SettingsViewModelTests(.cs, _ExecutionLimit, _IdePlugin, _IssuePreparation, _RemoteStatus)` — Plugin-Einstellungen laden/speichern/validieren (Enum-Validierung in `ValidateRequiredFieldsForSettings`, Zeile 1285 ff.).
- `TaskDetailViewModelTests(.cs + _CliRawExport, _CliReplayExport, _Pause, _PluginActivation, _ScheduledPrompt, _Todos, _IdeSelection, _VisualStudioCode, _WorkingDirectory)` — Session-Bindung, `CliStatusText`, Export-Commands, geplante Prompts.

#### SCM (`Application/Services/` + IntegrationTests)
- `ScmEventOrchestratorTests`, `ScmEventCancelTests`, `ScmEventForceTests`, `ScmEventExchangeServiceTests`, `ScmEventExchangeAttachmentTests`, `ScmEventWireCompatibilityTests`, `ScmCliPromptProfileTests`, `ScmCliWorkspaceTrustTests`, `ScmDispatchPriorityTests`, `ScmPromptAppendixTests`, `ScmEventStoreTests`, `ScmEventValidationServiceTests`, `ScmResolutionBudgetTests` (IntegrationTests), `ScmEventCliExchangeAccessTests` (+`.PendingProbe`, `.RestrictedProcess`), `ScmPromptSessionAdapterReadySignalTests` (`SetReady_*`), `ScmEventDispatchTests*` inkl. **`ScmEventDispatchTests_Devin`** (`DevinTask_WithGrantingStartContract_DeliversEvent`, `…_WithNewerMinorVersion`, `…_WithUnsupportedVersion_WaitsWithHonestReason`, `…_WithAutoPermissionMode_WaitsWithoutPrompt`, `DevinEnvironmentPermissionMode_IsEvaluated`, `DevinPermissionModeArgument_OverridesEnvironment`) — Devin-Dispatch via `ScmDispatchFixture`/`ScmAiProfile.Devin` (Simulator-Session, kein echter devin-Prozess).

### Service-Integration / UI-Unit

- `PluginSettingsServiceIntegrationTests` — `SetValue`/`GetValue`/`DeleteValue`/`HasValue` Roundtrip über Credential Store (Persistenzvorlage für Moduswahl).
- `CliAiPluginCommandLineParametersIntegrationTests` — `DevinPlugin_ShouldAppendCommandLineParameter_FromCredentialStore` u. a.
- `TerminalControlTests(.cs, .KeyInput, .ClipboardPaste)`, `TerminalBufferTests`, `CliReplayExportServiceTests`, `TaskDetailViewModelTests_CliRawExport/_CliReplayExport`, `ConsoleTestViewModelTests`, `TaskDetailViewTests`, `IssueCreateDialogUiTests` — Terminal-Control/Export/Replay.

### E2E (`src/Softwareschmiede.Tests/E2E/`, Kategorie `OsInterface`, FlaUI)

- `End2EndTest` (partial; `[Fact]`s in `MainTest.cs`): `ConPty_LifecycleAndReplay_E2E`, `ConPty_SessionReattach_NoDoubleoutput_E2E`, `ConPty_FurtherLifecycleScenarios_E2E`, `TerminalText_LiveMarkCopyAndKeepSelection_E2E` (ConPTY, in Sandbox geskippt), `ReplayText_*` (Konsolentestfenster), `General_Update*`.
- `ScmEventsE2ETests` (`E2E_ScmEvents.cs`): `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` (**Baseline-Fehlschlag**, siehe oben), `ScmEvents_RepositoryResolution_*`, `ScmEvents_NewIssueWithTriggerComment_*` — kompletter SCM-Ereignisfluss über die echte App mit Simulator-CLI.
- `ScmSimulatorE2ETests` (`E2E_ScmRegressionSimulator.cs`): `Simulator_PluginswitchProjectdefaultWorkitemstartAndNavigation_E2E`.
- Weitere: `E2E_AutoStartCli`, `E2E_CliPanelVisibility`, `E2E_CliRawExport`, `E2E_ConsoleTestWindow`, `E2E_TerminalFallbackDiagnostics`, `E2E_TaskExecutionCommandLineParameters`, `E2E_SettingsAiPluginPersistence`, `E2E_SettingsCommandLineParameters`, `E2E_PluginActivation`, `E2E_PluginSelectionAndSwitch`, `E2E_PluginProjectDefault`, `E2E_TaskSwitchViaMenu`, `E2E_TaskDetailNavigation` — alle bestanden (Lauf 2).

## Hilfsmethoden / Test-Infrastruktur

### `WpfTestBase` (`E2E/WpfTestBase.cs`)
- `LaunchApp`, `WaitForElement`, `WaitWhileMainHandleIsMissing`, `WaitOnRealMainwindow`, `SetupProjectWithNewWorkItem`, `SeedCliOutputForCurrentWorkItem`, `CaptureEvidence`, `NavigateQueue` — FlaUI-Basis.
- `SkipWhenConPtyNotAvailable()` / `SkipWhenWpfE2ENotAvailable()` — Umgebungs-Skips (`SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS`, `SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS`).

### `ConPtyEnvironmentProbe` / `WpfE2EEnvironmentProbe`
- `IsAvailable`, `UnavailableReason` — explicit env-var-gesteuerte Skips (bewusst keine Auto-Detektion).

### `ScmE2EFixture` (`E2E/ScmE2EFixture.cs`)
- `InitializeAsync`, `AddText`, `WaitEventAsync`/`WaitEventCoreAsync`, `Prompts()`, `Control(...)` (Simulator-Szenarien wie `uncertain-write`, `unknown-banner`, `ignore-next-attempt`), `OpenDatabase`, `EnvironmentVariables`, `SetTaskCompletionCheckMode` — real-App-SCM-E2E-Steuerung.

### `ScmDispatchFixture` / `ScmAiProfile` (`Helpers/ScmDispatchFixture.cs`, in `Softwareschmiede.TestSupport`)
- Echtes SQLite + echte Services, deterministische Terminal-Grenze über `Mock<ITerminalSession>` (`Sessions`), `StartSpecs`, `Prompts`; `ScmAiProfile.Simulator` und **`ScmAiProfile.Devin`** (Banner `Devin CLI\nv3000.11.92`, Prompt `❭`, `onWritePrompt`-Callback inkl. `CompleteProbeAsync`) — Vorlage für simulierte ACP-Sessions.

### `TestTerminalSessionFactory` (`Helpers/TestTerminalSessionFactory.cs`)
- `ITerminalSessionFactory`-Double: Launcher-Injektion oder deterministische In-Memory-`PseudoConsoleSession` (MemoryStreams, `Process.GetCurrentProcess()`), `ChunkFeedingLauncher` für Recorder-Tests.

### `AiPluginMockExtensions` (`Helpers/AiPluginMockExtensions.cs`)
- `SetupTerminalSpec(fileName, arguments)` — `IAiPlugin.GetTerminalStartSpecAsync`-Mock; wird mit einem ACP-Gegenstück erweitert werden müssen.

### `TaskDetailViewModelTestFactory` / `ScmTestServices` / `SimulatedPseudoConsoleProcessLauncher` / `GitPluginMockExtensions`
- ViewModel-/Service-Konstruktion für Unit-Tests; simulierter PTY/Pipe-Launcher für Service-Tests.
