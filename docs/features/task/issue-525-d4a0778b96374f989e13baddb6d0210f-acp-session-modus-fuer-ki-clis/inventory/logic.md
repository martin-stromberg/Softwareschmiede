# Logik / Klassen (Bestand)

## Plugin-Vertrag und Devin-Plugin

### `CliAiPluginBase` (abstract)
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/Abstractions/CliAiPluginBase.cs` — Basisklasse aller CLI-KI-Plugins (`DevinPlugin`, `ClaudeCliPlugin`, `CodexPlugin`, `GitHubCopilotPlugin`, `AiSimulatorPlugin`).

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `ProviderFilePrefix`, `PluginName`, `PluginPrefix`, `PluginType`, `GetSettingGroups()` | `public abstract` | Plugin-Identität und Einstellungsdeklaration. |
| `PluginSymbol` | `public virtual` | Glyph, Default `FallbackSymbol`. |
| `BuildProcessStartInfo(localRepoPath, parameters)` | `protected abstract` | Plugin-spezifische `ProcessStartInfo`. |
| `StartCliAsync` | `public` | Gibt `BuildProcessStartInfo`-Ergebnis zurück (klassischer Pfad). |
| `TerminalCapabilities` | `public virtual` | Default `SupportsPty`. |
| `PromptSubmitDelay` / `PromptSubmitRepeatCount` / `PromptSubmitRepeatInterval` | `public virtual` | Defaults `Zero`/`0`/`Zero` — Tasten-Simulations-Heuristiken, nur PTY-Pfad relevant. |
| `GetTerminalStartSpecAsync` | `public` | Liefert `BuildTerminalStartSpec` — einziger interaktiver Startvertrag. |
| `BuildTerminalStartSpec` | `public` | Mappt `ProcessStartInfo` → `TerminalSessionStartSpec` inkl. Capabilities, Submit-Parametern, Env-Variablen; wirft bei leerem `FileName`. |
| `GetCliHelpTextAsync` / `RunHelpCommandAsync` | `public virtual` / `protected static` | `--help`-Aufruf mit 10-s-Timeout. |
| `ResolveExecutablePath` | `protected static` | `<PluginPrefix>.ExecutablePath` aus Credential Store, sonst Default. |
| `AppendCommandLineParameters` | `protected static` | `<PluginPrefix>.CommandLineParameters` an `psi.Arguments` anhängen. |
| `CheckHealthWithVersionCommandAsync` | `protected static` | `--version` mit ExitCode 0 als Health-Probe. |
| `GetProcessWindowTitle` | `public virtual` | Default `string.Empty`. |
| `SupportsSessionContinuation` / `CheckHealthAsync` | `public abstract` | Plugin-spezifisch. |
| `BuildIssueTemplateFillPrompt`, `RunOneShotTextGenerationAsync`, `DiscoverAgents` | `protected static` | One-Shot-Textgenerierung/Agenten-Discovery. |

### `DevinPlugin` (sealed)
Datei: `plugins/Softwareschmiede.Plugin.Devin/DevinPlugin.cs` — liegt **im Repo** (nicht extern; Projektausgabe `Softwareschmiede.Plugin.Devin.dll`, vom `PluginManager` whitelisted geladen). Implementiert `IIssueTemplateTextGenerator`. Konstruktor: `ICredentialStore`, `ILogger<DevinPlugin>` (DI via `ActivatorUtilities.CreateInstance`).

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `PluginName` = „Devin CLI", `ProviderFilePrefix` = `devin`, `PluginPrefix` = `Softwareschmiede.Devin`, `PluginType` = `DevelopmentAutomation`, `PluginSymbol` = 🤖 | `public override` | Identität. |
| `TerminalCapabilities` = `RequiresPty \| SupportsPty` | `public override` | Kein ACP-Flag. |
| `PromptSubmitDelay` = 200 ms, `PromptSubmitRepeatCount` = 7, `PromptSubmitRepeatInterval` = 400 ms | `public override` | Empirische Devin-Submit-Korrektur (crossterm/chisel-TUI, Paste-Semantik); entfällt im ACP-Modus. |
| `GetSettingGroups()` | `public override` | Zwei Gruppen: „Ausfuehrung" (`ExecutablePath`, Text) und „CLI-Konfiguration" (`CommandLineParameters`, Typ `CommandLineParameters`). **Keine Session-Modus-Auswahl.** |
| `GetCliHelpTextAsync` | `public override` | `--help` auf `GetDevinCommand()`. |
| `SupportsSessionContinuation()` = `true` | `public override` | Fortsetzung über Parameter-Argumente. |
| `CheckHealthAsync` | `public override` | `--version`-Probe auf `GetDevinCommand()`. |
| `FillIssueTemplateAsync` / `BuildIssueTemplateFillInvocation` | `public` / `internal` | One-Shot `-p`-Aufruf mit `--respect-workspace-trust false` + `CommandLineParameters`. |
| `BuildProcessStartInfo` | `protected override` | `GetDevinCommand()` + `WorkingDirectory` = Repo-Pfad + `parameters` als `Arguments` + `AppendCommandLineParameters`. |
| `GetDevinCommand()` | `private` | `ResolveExecutablePath(store, PluginPrefix, _devinExecutablePath.Value)`. |
| `FindDevinExecutable()` | `private static` | PATH-Suche nach `devin{.exe,.cmd,.bat,}` — Lazy-Caching; Fallback `devin.exe`/`devin`. |

## Terminal-Infrastruktur (`src/Softwareschmiede/Infrastructure/Terminal/`)

### `TerminalSessionService` — `ITerminalSessionFactory`
Datei: `TerminalSessionService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `StartAsync(workItemId, spec, outputSink, healthCheck, ct)` | `public` | Validierung → `TerminalExecutableResolver.Resolve` → `TerminalSessionDiagnostics.RunPreflightAsync` → Fehlerfälle (Executable nicht startbar, `RequiresPty` ohne PTY → `InvalidOperationException` mit Diagnose-Marker) → `SelectBackend` → `launcher.Start(...)`. |
| `SelectBackend(spec, preflight, outputSink)` | `private` | E2E-Testmodus (`SOFTWARESCHMIEDE_TEST_DB_PATH`) erzwingt Pipe; sonst `BackendRecommendation`. Einzige Backend-Entscheidungsstelle — der ACP-Modus würde hier bzw. in einer parallelen Strecke ansetzen. |
| `WriteDiagnosis(outputSink, reason, preflight)` | `private` | `[Terminal-Diagnose]`-Markerzeile an `ITerminalDiagnosticsSink`/Sink + Log. |
| `ReadForcePtyUnavailableAsync(ct)` | `private` | Test-Override `Terminal.ForcePtyUnavailable` aus `AppEinstellungen`. |

Konstanten: `ForcePtyUnavailableKey` = `Terminal.ForcePtyUnavailable`, `TestDatabasePathVariable` = `SOFTWARESCHMIEDE_TEST_DB_PATH`.

### `TerminalSessionDiagnostics`
Datei: `TerminalSessionDiagnostics.cs` — Preflight-Checks: ConPTY-Verfügbarkeit (Windows ≥ Build 17763, forcierbar), Executable, CLI-Health (nicht fatal), Encoding, Terminalgröße, Pluginparameter → `TerminalPreflightResult` mit `BackendRecommendation` (einzige Backend-Entscheidungslogik, Zeilen 130–136).

### `TerminalExecutableResolver` (internal static)
Datei: `TerminalExecutableResolver.cs` — `where`-/PATHEXT-Semantik: `.exe`/endungslos → `Direct`, `.cmd`/`.bat` → `CmdWrapped` (`cmd.exe /d /s /c`), sonstige Treffer → `NotExecutable`, kein Treffer → `NotFound`.

### `PseudoConsoleSession` — `ITerminalSession`
Datei: `PseudoConsoleSession.cs` (~706 Zeilen). Leseschleife ab Konstruktion (`ReadLoopAsync`): Output-Stream → `OutputChunk`-Event → `AnsiSequenceParser` → `TerminalBuffer` → `BufferChanged` + `TerminalReplayBuffer.Append` + `OutputSink`. Runtime-Status via `Timer` + `CliRuntimeStatusEvaluator` (I/O-Inaktivität ≥ `WaitingThreshold` → `WaitingForInput`). `WritePromptAsync` normalisiert Zeilenenden zu `\r` (`NormalizeToCarriageReturn`) und sendet den Submit ggf. als separaten Batch (`PromptSubmitDelay`/`RepeatCount`/`RepeatInterval`). `RebuildBufferFromReplay` spielt die Replay-Chunks erneut durch den Parser in den Buffer. `Exited`/`Failed`/`ExitCode`/`Failure` wie im Interface.

### `CliRuntimeStatusEvaluator` (static)
Datei: `PseudoConsoleSession.cs` (Zeilen 675–706) — `Determine(isRunning, startedUtc, lastOutputUtc, lastInputUtc, nowUtc, waitingThreshold)`: `!isRunning → Inactive`; sonst `WaitingForInput` wenn `now - max(Start, LetzteAusgabe, LetzteEingabe) ≥ waitingThreshold` — die 4-s-Heuristik.

### `ScmCoordinatedTerminalSession` (internal, `ITerminalSession`-Hülle)
Datei: `ScmCoordinatedTerminalSession.cs` — serialisiert `WriteInputAsync`/`WritePromptAsync` über `ScmTaskCoordinator.Shared` und meldet jede Eingabe an `InputStarted` (→ `ScmPromptSessionAdapter.MarkInputStarted`).

### `TerminalReplayBuffer` / `TerminalReplaySession`
Dateien: `TerminalReplayBuffer.cs`, `TerminalReplaySession.cs` — Ringpuffer der Rohbytes (Neuanbindung eines Controls an laufende Session) bzw. `ITerminalSession`, die eine `CliOutputRecording` zeitreal abspielt (Konsolentestfenster; `SupportsResize` = `false`).

### `CliOutputRecorder` / `CliOutputRecording` / `CliReplayRecordingStore` / `CliOutputLogWriter` / `CompositeTerminalOutputSink` / `CliOutputLineAccumulator`
Dateien: `CliOutputRecorder.cs`, `CliOutputRecording.cs`, `CliReplayRecordingStore.cs`, `../Application/Services/CliOutputLogWriter.cs`, `CompositeTerminalOutputSink.cs`, `../Application/Services/CliOutputLineAccumulator.cs`

- `CliOutputRecorder` (`ITerminalOutputSink`): Rohbyte-Mitschnitt im Speicher, Budget-begrenzt, `GetRecording()` → `CliOutputRecording`; überlebt das Handle in `AiExecutionService._recordings` (max. 8, `MaxRecordingCount`).
- `CliReplayRecordingStore`: `.clireplay`-Binärformat (Magic `SWCLRPLY`, Version 1, Header + `[OffsetTicks][Length][Bytes]`-Records) — Save/Load (Stream/Datei).
- `CliOutputLogWriter` (`ITerminalOutputSink` + `ITerminalDiagnosticsSink`): Zeilenakkumulation → `LogEntryType.CliOutput` im Aufgabenprotokoll (`LogService`), bounded Channel (4096), `CompleteAsync` drain.
- `CompositeTerminalOutputSink`: fächert Chunks an Writer + Recorder.

## Application Services (`src/Softwareschmiede/Application/Services/`)

### `AiExecutionService` (Singleton)
Datei: `AiExecutionService.cs` — verwaltet `ConcurrentDictionary<Guid, CliProcessHandle> _handles` und `_recordings`.

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `IsRunning` / `GetRunningProcess` / `GetRunningCount` / `GetRunningWorkItemIds` | `public` | Laufzustand über `Process.HasExited`. |
| `GetLiveRunStatus` | `public` | `GetTerminalSession(...)?.RuntimeStatus.ToWorkItemRunStatus() ?? Running`. |
| `StartCliAsync` | `public` | Klassischer `Process`-Start unter `_startLock` + `ScmTaskCoordinator` (kein interaktiver Pfad). |
| `StartTerminalSessionAsync` | `public` | **Interaktiver Startpfad**: `GetTerminalStartSpecAsync` → `WithScmAgentEnvironmentAsync` → `ScmCliWorkspaceTrust.EnsureTrusted` → `ScmCliAccessEvaluator.Capture` → `CliOutputLogWriter` + optional `CliOutputRecorder` (Composite) → `_sessionFactory.StartAsync` → `ScmCoordinatedTerminalSession`-Hülle → `ScmPromptSessionAdapter` am Handle → Exited/Failed-Verdrahtung → `CliProcessStatus.Started`. Modusentscheidung für ACP müsste hier bzw. darunter greifen. |
| `GetTerminalSession` | `public` | `ITerminalSession?` des Handles — **einzige Session-Nachschlagestelle** (UI, SCM, geplante Prompts). |
| `GetScmPromptSession` | `public` | `IScmPromptSessionAdapter?` des Handles. |
| `GetCliRecording` | `public` | `CliOutputRecording?` (überlebt Session-Ende). |
| `StopCliAsync` | `public` | `CloseMainWindow` → 5 s → `Kill(entireProcessTree)`. |
| `GetLastExitCode` | `public` | `Session?.ExitCode ?? Process.ExitCode`. |
| `UpdateHeartbeat`, `NotifyRunActive` | `public` | Heartbeat / `CliRunActive`-Signal. |
| `HandleSessionEnded/Failed/ExitedCore` | `private` | Genau-einmal-Bereinigung (`TryRemove`), Status-Mapping `Started/Stopped/Error`, `PersistFailureAsync` (Logeintrag, Aufgabe bleibt „Gestartet"), `PersistExecutionFinishedAsync` (`EndActiveRunAsync`). |

Events: `CliProcessStatusChanged` (unter `_startLock` — non-blocking Pflicht), `CliRunActive`, `RunningCountChanged`.

### `DevelopmentProcessService`
Datei: `DevelopmentProcessService.cs` — einziger Produktiv-Aufrufer von `StartTerminalSessionAsync` (Zeilen 195, 312: `StartProcessAsync`/`RestartCliCoordinatedAsync`); lebt eine vorhandene Session wieder (`current.ExitCode is null && current.Failure is null && !HasExited` → `NotifyRunActive`).

### `ScmPromptSessionAdapter` — `IScmPromptSessionAdapter`
Datei: `ScmPromptSessionAdapter.cs` (siehe auch interfaces.md). Konstruktor bindet `TerminalSessionStartSpec` + `ITerminalSession` + Konfig-Fingerprint + `_isCurrent`-Guard; abonniert `OutputChunk`, `BufferChanged`, `Exited`, `Failed`. `RefreshScreen()` liest den **Bildschirmpuffer** (`Session.Buffer`) und klassifiziert Bereitschaft: Trust-Dialog-Marker, Busy-Marker („esc to interrupt" u. a.), Simulator-READY/BUSY, Promptzeichen (`›` Codex, `❯` Claude, `❭` Devin). `WritePromptAsync` prüft Steuerzeichen, Kanalzugriff und Ready, dann `Session.WritePromptAsync` (Tasten-Simulation). `CheckExchangeAccessCoreAsync` führt die Dateitool-Kanalprobe (`ScmEventExchangeProtocol.BuildAccessProbePrompt`, max. 3 Sends, 60 s Resend) durch. Im ACP-Modus: Prompterkennung/Trust/Screen-Matching entfallen, Kanalprobe/Startvertrag bleiben konzeptionell relevant.

### `ScmEventOrchestrator`
Datei: `ScmEventOrchestrator.cs` (1302 Zeilen) — Queue-/Poll-Dispatch, Lease-Verwaltung (`ScmEventStore.ClaimTaskAsync`/`ReleaseTaskAsync`, `RenewLeaseAsync`), Prompt-Zustellung über `cli.GetScmPromptSession(taskId)` → `adapter.WritePromptAsync(attempt.Prompt, ct)` (Zeilen 433, 920), Stabilisierungsfrist `DeliveryStabilityPeriod` = 10 s über `ReadySinceUtc` (`TryGetPendingStabilityDeadlineUtc`), `exchange.PrepareAsync` legt den Versuchskanal an, Antwortverarbeitung (`accepted`/`actions`/`results`/`complete` inkl. `pullRequestNumber`, Attachments) in `ReconcileAttemptAsync`/`ReconcilePreparationAttemptAsync`, `LinkReportedPullRequestAsync`. Mutations-Endpunkte: `OpenFromQueueAsync`, `ForceFromQueueAsync`, `ActivateForOpenAsync`, `RetryAsync`, `ConfirmReadyAsync`, `ResendAsync`, `CancelAsync`. `AssigneePromptPrefix`-Konstante. Abhängigkeit `IScmPromptSessionAdapter.Session` ist `ITerminalSession`-typisiert (Offene Frage der Anforderung bestätigt).

### `ScmEventExchangeProtocol`
Datei: `ScmEventExchangeProtocol.cs` — Dateikanal `.softwareschmiede-scm-exchange/<attemptId>/`: `PrepareAsync` (private Verzeichnisse `actions/`, `results/`, `screenshots/`, `request.json`), `ReadObservationAsync` (accepted/actions/complete lesen + `Correlate`), `WriteResultAsync`, `CollectAttachmentsAsync`, `BuildPrompt`/`BuildAccessProbePrompt`/`PrepareAccessProbeAsync`/`ReadAccessProbeAsync`, `EnsureSafePath`. **Dateibasiert — bleibt im ACP-Modus unverändert** (Prompt-Inhalt wird geliefert, nur der Transport zur CLI ändert sich).

### `PluginSettingsService`
Datei: `PluginSettingsService.cs` — `GetValue`/`SetValue`/`DeleteValue`/`HasValue`/`GetAllPlugins`; Schlüsselschema `BuildKey` = `<PluginPrefix>.<FieldKey>` über `ICredentialStore` — persistenter Ort auch für ein künftiges `SessionMode`-Feld.

### `PromptScheduleDispatchService`
Datei: `PromptScheduleDispatchService.cs` (`SendPromptAsync`, Zeilen 421–458) — zweiter `ITerminalSession`-Promptpfad neben SCM: `GetTerminalSession` → `session.WritePromptAsync`.

### `ScmCliPromptProfile` / `ScmCliAccessEvaluator` / `ScmCliWorkspaceTrust` / `ScmRestrictedProcessAccess`
Banner-/Versionserkennung pro `PluginPrefix` (Devin: `Devin CLI … v\d+.\d+.\d+`, Range v3000.x); Startvertrags-Auswertung (`Capture`/`Evaluate`/`IsUnchanged`); Workspace-Trust-Vorbereitung; eingeschränkte Prozess-Workspace-Capabilities für die Kanalprobe.

### `AppSettingService`
Datei: `AppSettingService.cs` — EF-Core-`AppEinstellungen`-Zugriff (`GetSettingAsync`/`SetSettingAsync`, u. a. `Terminal.ForcePtyUnavailable`, SCM-Kontomodus, Plugin-Limit-Keys `ScmEventExecutionLimitService.PluginLimitKey`).

## App/UI (`src/Softwareschmiede.App/`)

### `TaskDetailViewModel`
Datei: `ViewModels/TaskDetailViewModel.cs` (2304 Zeilen)

| Member | Typ | Kurzbeschreibung |
|--------|-----|------------------|
| `TerminalSessionStarted` | `event Action<ITerminalSession>` | Signalisiert `TaskDetailView` das (Neu-)Binden von `TerminalControl.Session`. |
| `GetTerminalSession()` | `ITerminalSession?` | Delegiert an `AiExecutionService.GetTerminalSession`. |
| `ShowCliPanel` | `bool` | Sichtbarkeit CLI-Panel (`ExecutionStatus.ShouldShowCli`). |
| `CliStatusText` | `string` | Statustext; hängt `EingeschraenkterModeNotice` („eingeschränkter Modus – kein Pseudo-Terminal") an, wenn `!IsPseudoTerminal`. |
| `AttachCliStatusSession(session)` | `private` | Abonniert `RuntimeStatusChanged`, aktualisiert `CliStatusText` (`UpdateCliStatusText`: Running/WaitingForInput/Inactive → Text). |
| `SelectPromptTemplateAsync` | `private` | `session.WritePromptAsync(prompt)` (Prompt-Template-Versand, Zeile 903). |
| `StopCliAsync` / `RestartCliAsync` / Plugin-Wechsel (`CliNeustartenAsync`-Pfad) | `private` | Lebenszyklus der Session; `CliStopped`-Event. |
| `_cliRawExportService` / `_cliReplayExportService` | Felder | `.raw`-/`.clireplay`-Export (Konstruktor-Defaults `CliRawExportService`, `CliReplayExportService` + `CliReplayRecordingStore`). |
| `PromptTemplateSent` | `event` | Fokus-Hook für `TaskDetailView`. |

### `TaskDetailView` + `TaskDetailView.xaml`
Dateien: `Views/TaskDetailView.xaml(.cs)` — `TerminalControl x:Name="TerminalConsole"` (Zeile 464); `OnDataContextChanged` abonniert `TerminalSessionStarted`/`CliStopped`/`PromptTemplateSent`; `SetTerminalSession` setzt `TerminalConsole.Session` + `AutomationProperties.HelpText` (Aufgaben-ID, E2E).

### `TerminalControl`
Datei: `Controls/TerminalControl.cs` — `Session`-DependencyProperty (`ITerminalSession`); `OnSessionChanged` → `session.RebuildBufferFromReplay()` (Zeile 161), `SupportsResize`-Beachtung, `BufferChanged`-Abonnement, Tastatur→`KeyToVt100Encoder`→`WriteInputAsync`, Renderloop über `TerminalBuffer`. **Nur für Terminal-Bytestreams geeignet — der ACP-Renderer ist eine neue Komponente.**

### `SettingsViewModel` / `PluginSettingEntry` / `PluginSettingFieldTemplateSelector` / `SettingsView.xaml`
- `SettingsViewModel.LoadPluginSettings` (Zeile 1082): `plugin.GetSettingGroups()` → `PluginSettingGroupEntry`/`PluginSettingEntry` mit gespeichertem Wert; zusätzlich Host-`ParallelLimit`-Gruppe für `IAiPlugin` (AppSetting, nicht Credential Store).
- `SavePluginSettingsAsync` (Zeile 1107): jedes `PluginSettingEntry` → `_pluginSettingsService.SetValue` (Credential Store); `HostParallelLimitField` → `AppSettingService`.
- `ValidateRequiredFieldsForSettings` (Zeile 1262): Pflicht + `Integer`-Parse + `Enum`-Wert ∈ `EnumOptions`.
- `PluginSettingEntry`: `Field`, `Value`/`BoolValue`, DefaultValue-Handling.
- `PluginSettingFieldTemplateSelector`: Template je `FieldType`; `EnumTemplate` existiert (ComboBox, `ItemsSource=Field.EnumOptions`, `SelectedItem=Value`) — **UI-Hardware für die Modus-Auswahl bereits vorhanden**.
- `SettingsView.xaml` bindet `SelectedPluginSettings`/`SelectedIdePluginSettings` über `PluginSettingGroupsItemTemplate` (Zeilen 994–1003).

### `CliRawExportService` / `CliReplayExportService`
`.raw`-Export aus Aufgabenprotokoll bzw. `.clireplay`-Export via `AiExecutionService.GetCliRecording` + `CliReplayRecordingStore`; `HasRecording` für die UI.

### `ConsoleTestViewModel` / `ConsoleTestDialog`
`ViewModels/ConsoleTestViewModel.cs`, `Views/ConsoleTestDialog.xaml` — lädt `.clireplay` und spielt sie über `TerminalReplaySession` im `TerminalControl` ab.

### `PluginManager`
Datei: `src/Softwareschmiede/Infrastructure/Plugins/PluginManager.cs` — lädt whitelisted Plugin-DLLs (`Softwareschmiede.Plugin.Devin` u. a.) und instanziiert Plugins per `ActivatorUtilities.CreateInstance` (DI-fähige Konstruktoren); `GetDevelopmentAutomationPlugins()` liefert `IAiPlugin`s.

### `ScmE2ERuntimeControl` (Test-Hook in App)
Datei: `src/Softwareschmiede.App/Services/Testing/ScmE2ERuntimeControl.cs` — E2E-Laufzeitsteuerung: startet Sessions via `StartTerminalSessionAsync` mit `--scm-exchange`, stoppt/ersetzt Läufe; Referenzpunkt für einen künftigen simulierten ACP-Server-Testpfad.
