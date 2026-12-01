# Bestandsaufnahme: Tests

## Test-Ausgangszustand vor der Umsetzung

- Zeitpunkt (mit Zeitzone): 2026-12-01 ~05:03–05:10 UTC+1 (lokale Systemzeit)
- Branch und Commit-ID: `task/issue-522-3db1c9d010274009b7f3d82efc4585e5-scm-austausch-rueckkanal-fuer` @ `98243b3e23d2542fd6cc2797520be445d3cbb974` („Backmerge from main to staging (#530)")
- Uncommittete Änderungen im getesteten Stand: nur Lifecycle-Artefakte unter `docs/features/task-issue-522-3db1c9d010274009b7f3d82efc4585e5-scm-austausch-rueckkanal-fuer/` (`requirement.md`, `todo.md`, diese Bestandsaufnahme) — kein Code
- Testumgebung und Runtime-/SDK-Versionen: Windows, .NET SDK 11.0.100, Ziel `net11.0`; `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` gesetzt (Sandbox-Beschränkung, siehe Projektregeln)
- Ermittelte Testsuiten und Quellen der Testbefehle: `Softwareschmiede.Tests`, `Softwareschmiede.IntegrationTests` und `Softwareschmiede.StatusServer.Tests` — entspricht den CI-Lanes in `.github/workflows/pr-staging-ci.yml` (Zeilen 121–137); Filter `Category!=OsInterface` entspricht der stabilen Lane laut Projektregeln. Vorausgehender Vollbuild: `dotnet build Softwareschmiede.slnx -c Debug` → 0 Warnungen, 0 Fehler ([build.log](test-results/build.log)).

### Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| Baseline Unit | `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj -c Debug --filter "Category!=OsInterface" --logger "trx;LogFileName=baseline-tests.trx"` | Repo-Root | 0 | 2967 | 0 | 3 | [baseline-tests.log](test-results/baseline-tests.log) / [baseline-tests.trx](test-results/baseline-tests.trx) |
| Baseline Integration | `dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj -c Debug --filter "Category!=OsInterface" --logger "trx;LogFileName=baseline-integration-tests.trx"` | Repo-Root | 0 | 440 | 0 | 0 | [baseline-integration-tests.log](test-results/baseline-integration-tests.log) / [baseline-integration-tests.trx](test-results/baseline-integration-tests.trx) |
| Baseline StatusServer | `dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj -c Debug --logger "trx;LogFileName=baseline-statusserver-tests.trx"` | Repo-Root | 0 | 184 | 0 | 0 | [baseline-statusserver-tests.log](test-results/baseline-statusserver-tests.log) / [baseline-statusserver-tests.trx](test-results/baseline-statusserver-tests.trx) |

### Nachgewiesene bestehende Testfehler

Keine — alle drei Baseline-Läufe sind fehlerfrei (0 Fehlschläge).

### Testlücken und Ausführungsprobleme

- `Category=OsInterface`-Tests wurden entsprechend der stabilen Lane nicht ausgeführt (separate Lane in CI; umgebungssensitive E2E-/ConPTY-/Clipboard-/Prozessstart-Tests). Für diese Lane liegt kein Baseline-Nachweis vor.
- ConPTY-E2E-Tests laufen in dieser Sandbox grundsätzlich nicht isoliert (Agent-Sandbox ohne isolierte Pseudo-Konsole); mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` werden sie übersprungen statt mit `TimeoutException` zu scheitern — für diese Aufgabe nicht relevant (kein UI-/Terminal-Fluss betroffen).
- Die 3 Übersprungenen im Unit-Lauf sind OS-bedingte Skips (Windows-Umgebung), keine ConPTY-Skips: `SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged`, `SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged`, `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException`.

## Testklassen

### `ScmEventExchangeServiceTests` (`src/Softwareschmiede.Tests/Application/Services/ScmEventExchangeServiceTests.cs`)

Protokolltests gegen ein echtes Temp-Git-Repo (`ScmEventExchangeProtocol` direkt, keine Mocks). **Direkt betroffen** — die `Read_*`-/`Complete_*`-Theorien prüfen heute die `Diagnostic`-Einzelstring-Semantik.

- `Prepare_ExcludesChannelAndEscapesAllTerminalControls` — Prompt ist einzeiliges JSON, `request.json` bitgleich, Git-Ausschluss.
- `Prepare_PromptSuffixAppearsOnlyInPrompt_NotInStoredRequest` / `Prepare_EmptyPromptSuffix_OmitsField` — `promptSuffix` nur im Prompt.
- `AccessProbePrompt_NeverCarriesAPromptSuffix` / `AccessProbePrompt_WithSessionName_NameTheSession` / `AccessProbePrompt_WithoutSessionName_HasNoNameField` — Probe-Prompt-Regeln.
- `Prepare_PreservesForeignAndTrackedContents` — Fremdbelegung/versionierte Dateien → `IOException`, Inhalt bleibt erhalten.
- `Read_DoesNotExecutePartialOrFirstObservedMessages` — Zwei-Lese-Stabilität: erste Beobachtung liefert `null`, zweite identische liefert die Nachricht.
- `Read_RejectsInvalidCorrelationAndUnknownRemoteTargets` (Theory: `event`/`attempt`/`run`/`version`/`target`) — Korrelationsverstoß bzw. Fremdfeld (`JsonUnmappedMemberHandling.Disallow`) → `Diagnostic` gesetzt, `Actions` leer. **Heutiges `Diagnostic`-Verhalten; vom Rückkanal betroffen.**
- `Read_RejectsModifiedRequest` — verändertes `request.json` → `Diagnostic` enthält „verändert" (Host-Integrität, vom Rückkanal-Scope ausgeschlossen).
- `Result_AllowsRetryButNeverChangesSuccess` — `WriteResultAsync`: Fehler überschreibbar, Erfolg unveränderlich (`IOException` bei Änderungsversuch).
- `Complete_RequiresReasonForNoAction` / `Complete_SelfExecutedRemoteActions_RequireReport` / `Complete_ChannelActions_StayValidWithOrWithoutReport` / `Complete_ReportedPullRequestNumber_IsValidated` — Abschluss-Mengenregeln; ungültige Fälle landen in `Diagnostic`. **Betroffen: erwartet heute `Complete == null` bei Diagnose.**
- `Prompt_DocumentsPullRequestNumberReporting` / `Prompt_DocumentsAttachmentsPathAndCompleteAttachments` / `Prompt_InstructsSelfExecutedActionsWithRepositoryContext` — Prompt-`instruction`-/Schema-Dokumentation. **Betroffen: Rückkanal-Dokumentation muss ergänzt werden.**
- `Prepare_CreatesPrivateScreenshotsDirectory` — `screenshots/`-Konventionsverzeichnis.
- `Complete_Attachments_*` — Attachments-Toleranz (Parser kippt nie).
- Hilfsmethoden: `Request(body)` (`ScmExchangeRequest`-Factory), `Write<T>(path, value)` (JSON-Ablage), `Git(args)` (echtes git im Temp-Repo), `Dispose` (`TempDirectoryCleanup`).

### `ScmEventExchangeAttachmentTests` (`src/Softwareschmiede.Tests/Application/Services/ScmEventExchangeAttachmentTests.cs`)

`CollectAttachmentsAsync`-Toleranz: `Collect_DeclaredFirstThenScan_DedupesAndSanitizes`, `Collect_ScanWithoutDeclaration_MapsContentType` (Theory), `Collect_RejectsPathsOutsideTheAttempt`, `Collect_SkippedReasons_SanitizeDeclaredPathsAndNullEntries`, `Collect_RejectsReparsePointInDeclaredPath`, `Collect_SkipsInvalidFilesWithReasons`, `Collect_InvalidDeclarations_AreSkippedWithReasons`, `Collect_DeclarationsOverEntryLimit_AreCappedAndNoted`, `Collect_LimitAttachmentCount`, `Collect_MissingScreenshotsDirectory_KeepsDeclared`, `Collect_EmptyAttempt_ReturnsNothing`. Nicht direkt betroffen (Scope-Ausschluss), aber Referenz für „Skipped"-Grundformat.

### `ScmEventOrchestratorTests` (`src/Softwareschmiede.Tests/Application/Services/ScmEventOrchestratorTests.cs`)

Dispatch-Guards gegen `ScmDispatchFixture` (reale Services, gemockte Plugin-/Terminal-Grenze): `MissingWriteAccess_ExplainsTokenSettingsBeforeCliStart`, `Dispatch_ReactedStoredObservation_Waits`, `NoDefault_ActivatesTaskBeforeWaitingForSelection`, `SettingsDefaultCli_StartsTaskAndDelivers`, `UnresolvableSettingsDefaultCli_KeepsWaitingState`, `DisabledTaskPlugin_IfBackToGlobalDefault_Delivers`, `UnavailablePlugins_EventWaitsWithoutHardLock_ResumesAfterFix`, `ExplicitPluginPrefix_RemainsStrict_LocksOnUnavailable`, `BlockedTask_IsNeverActivated`, `Confirmation_ChannelFailureThenManualInput_DoesNotAuthorizeLaterUnknownPrompt`, `TrustDialog_BlocksUntilAnswered_ThenDeliversAutomatically`, `ConfirmReady_LiftsNextAttemptLock` u. a. — Zustellpfad, nicht direkt der `Diagnostic`-Abgleich.

### `ScmEventWireCompatibilityTests` (`src/Softwareschmiede.Tests/Application/Services/ScmEventWireCompatibilityTests.cs`)

Persistierte DTO-Wire-Namen (`ScmEventRepository.Account` ↔ `konto`). **Relevant, falls neue Wire-Typen für die Fehlerdatei entstehen** — derzeit nur `ScmEventRepository` abgedeckt, kein Test für `ScmExchange*`-Serialisierung.

### `ScmIncomingEventStatusTests` (`src/Softwareschmiede.Tests/Domain/Entities/ScmIncomingEventStatusTests.cs`)

`NonBlocking_ShouldContainExactlyTheFourReleasedStatuses`, `Constants_ShouldNameAllTenKnownStatuses`, `NonBlocking_ShouldClassifyAllKnownStatuses`/`_ExcludeUnknownStatuses`, `StartSlotFreeing_*`, `NeedsManualClarification_*` — **betroffen, falls ein neuer Statuswert für den Korrektur-Wartezustand entsteht** (Literal- und Listen-Assertions).

### `ScmEventDispatchTests_Reconcile` (`src/Softwareschmiede.IntegrationTests/Services/ScmEventDispatchTests_Reconcile.cs`)

Ende-zu-End-Abgleich über `ScmDispatchFixture` + `DispatchAsync` (mehrfach, wegen Stabilitätsprüfung): `Reconcile_CompleteWithPullRequestNumberWithoutAccepted_RegistersReference`, `Reconcile_ReportedPullRequest_RepeatedReconcile_LogsOnce`, `Reconcile_ReportedPullRequestAssignedToOtherTask_KeepsForeignAssignment`, `Reconcile_LateCompleteAfterUnresolved_RegistersReference`, `Reconcile_FailedCompletenessCheck_StillRegistersReference`, `Reconcile_AliveCorrelatedSession_PastCompletionTimeout_StaysInBearbeitung`. **Direkt betroffen — gleicher Pfad wie der neue Fehler-Rückkanal; zeigt das Seed-/Dispatch-Muster für neue E2E-Tests** (`SeedEventWithExchangeAsync`, `WriteAcceptedAsync`, `WriteCompleteAsync` als private Helfer in der Datei).

### `ScmEventDispatchTests_IssuePreparation` (`src/Softwareschmiede.IntegrationTests/Services/`)

Aufbereitungs-Abgleichspfad (`ReconcilePreparationAttemptAsync`): `Dispatch_Preparation_DeliversAnalysisPromptAndAppliesResult`, `Dispatch_Preparation_CommentDisabled_SkipsComment`, `Dispatch_Aufbereitung_KommentarFehlt_Ungeklärt`, `Dispatch_Aufbereitung_RückschreibungFehler_UngeklärtOhneFehlerkommentar`, `Dispatch_Preparation_NoRemoteAction_ProcessesWithoutWrite`, `Dispatch_Aufbereitung_IssueWährendAnalyseGeschlossen_KeinRemoteUpdate`, `Dispatch_Aufbereitung_IssueImAbgleichUnlesbar_WartetDannVerarbeitet` u. a. **Betroffen, falls der Rückkanal auch für `IssueAufbereitung` gilt** (Offene Frage 7).

### Weitere `ScmEventDispatchTests_*` (Kontext, nicht direkt betroffen)

- `_AgentActions` — `report`/`noRemoteAction`-Abschlusspfad, `Dispatch_EmptyCompletionWithoutReportOrReason_StaysUnresolved` (belegloser Abschluss → `Diagnostic`-Pfad, heute `VerarbeitungUngeklärt`).
- `_Attachments` — E2E des Attachments-Mechanismus inkl. `Dispatch_AgentUsurpsAttachmentsActionId_EventBecomesUnclear` (deterministische-ID-Kollision → `VerarbeitungUngeklärt`, unverändert).
- `_Stability` — `DeliveryStabilityPeriod` vor Prompt-Zustellung.
- `_HostRetry`, `_Cancel`, `_Delay`, `_Force`, `_Limit`, `_Ordering`, `_PromptAppendix`, `_Devin`, `_Startcheck` — übrige Dispatch-Aspekte.
- `ScmEventCliExchangeAccessTests` — Kanalprobe je CLI-Startvertrag (unverändert).

## Hilfsmethoden

### `ScmDispatchFixture` (`src/Softwareschmiede.Tests/Helpers/ScmDispatchFixture.cs`, per Compile-Link auch in `Softwareschmiede.IntegrationTests`)

- `AddAsync(status, configured, cloned, referenceKind, contentKind, body, ...)` — Projekt + `GitRepository` + `WorkItem` + `ScmIncomingEvent` via `ScmEventStore.AcceptBatchAsync`.
- `AddPreparationAsync(aiPluginPrefix, issuePreparationEnabled)` — Aufbereitungs-Aufgabe + internes Ereignis (`Purpose = IssueAufbereitung`).
- `DispatchAsync(eventId)` — `ScmEventOrchestrator.DispatchAsync` in eigenem Scope; bei `Wartend` + steuerbarer Zeit Wiederanlauf nach Stabilisierungsfrist. **Mehrfachaufruf bildet die Zwei-Lese-Stabilität ab — genau das Muster für Korrekturrunden-Tests.**
- `EventAsync(eventId)` / `SetEventStatusAsync(eventId, status)` — Ereignis lesen / Status direkt setzen (`ExecuteUpdate`).
- `RunMonitorAsync`, `Trigger`, `StartCheck`, `WaitForTriggeredDeliveryAsync` — Monitoring-/Startprüfungszyklen.
- `SetPrompt(taskId, prompt)`, `Sessions`, `StartSpecs`, `Prompts`, `Responses`, `Notifications`, `Cli` — Beobachtungspunkte der gemockten Terminal-/Plugin-Grenze.
- `CompleteProbeAsync(prompt)` — vollzieht die Dateitool-Kanalprobe.
- `SetAccountModeAsync`, `SetSettingAsync`, `ConfigureIssue`, `ConfigureMentionObservations`, `ConfigureDescriptionObservations`, `ConfigurePullRequestRead`, `ConfigureAssignmentSource` — Szenario-Vorgaben.
- `ScmAiProfile` — Terminalprofil der gemockten CLI (`Simulator` = JSON-Simulator `SCM_SIMULATOR_PROTOCOL_V1`/`SCM_READY_V1`, `Devin`).

### `TestTimeProvider` (`src/Softwareschmiede.Tests/Helpers/`)

Steuerbare Uhr (`Now`, `Advance`) — Fristen (`AcceptanceTimeout`/`CompletionTimeout`, Stabilisierungsfrist) ohne echtes Warten.

### `ScmTestServices` (`src/Softwareschmiede.Tests/Helpers/ScmTestServices.cs`)

DI-Registrierung der Fixture: u. a. `IOptions<ScmEventOptions>` (Default-Werte, Zeile 39), `ScmEventExchangeProtocol` Singleton (Zeile 46), `ScmEventOrchestrator` Scoped (Zeile 65).

### `TempDirectoryCleanup` (`src/Softwareschmiede.Tests/Helpers/`)

`DeleteBestEffort(path, normalizeAttributes)` — räumt Temp-Repos inkl. schreibgeschützter Git-Objekte auf.
