# Bestandsaufnahme: Aufgaben-, CLI- und Session-Architektur (Issue #549)

Untersuchungsstand: Branch `task/issue-549-…-strategiewechsel-modus-fuer-ki`. Alle Angaben mit
Datei-/Typ-/Methodenreferenzen belegt. Pfadkürzel: `src/Softwareschmiede` → `SW`, `src/Softwareschmiede.App` → `App`,
`src/Softwareschmiede.Plugin.Contracts` → `Contracts`.

## 1. Kernmodell der Aufgaben (WorkItem)

### 1.1 Entität `WorkItem` (`SW/Domain/Entities/WorkItem.cs`)

Zentrale Felder für den Lebenszyklus:

- `Status` (`WorkItemStatus`, Z. 26): `New`, `Started`, `Waiting` (Rate-Limit), `Completed`, `Archived`
  (`SW/Domain/Enums/WorkItemStatus.cs`).
- `ExecutionStatus` (`WorkItemExecutionStatus`, Z. 29): `NotStarted`/`Active`/`Completed` — persistierter
  KI-Ausführungszustand, getrennt vom fachlichen Aufgabenstatus.
- Laufdaten eines aktiven CLI-Laufs: `ActiveRunId` (Z. 71), `LastHeartbeatUtc` (Z. 74),
  `LastCliStartUtc` (Z. 77), `RunStatus` (`WorkItemRunStatus?`, Z. 86: `Running`/`WaitingForInput`),
  `RecoveryVersion` als Concurrency-Token (Z. 89).
- Zeitgesteuerte Prompts: `SuggestedPrompt`, `SuggestedExecuteAfterUtc` (Z. 92/95).
- **Pause:** `PausedUntilUtc` (Z. 97–103) — UTC-Zeitpunkt, bis zu dem die Aufgabe pausiert ist; blockiert
  neue Starts, CLI-Neustarts, Recovery und zeitgesteuerte Prompts; **ein laufender CLI-Prozess wird nicht
  unterbrochen**. `null`/Vergangenheit = nicht pausiert. Es existiert **nur eine aufgabenbezogene Pause,
  keine projektbezogene Pause** — die in der Anforderung geforderte Projekt-Pause ist neu zu schaffen.
- SCM-Abschlussüberwachung: `ScmCompletionDetectedUtc`, `ScmCompletionReference` (Z. 105–115).
- **`Purpose` (Z. 117–120):** freie Zweck-Markierung (`string?`); `null` = reguläre Arbeitsaufgabe.
  Einziger bisher produktiv genutzter Wert: `"IssueAufbereitung"` (Konstante
  `ScmIssuePreparationService.Purpose`, `SW/Application/Services/ScmIssuePreparationService.cs` Z. 30).
  Zweck-markierte Aufgaben werden von der kanonischen SCM-Ereignisauflösung ausdrücklich ausgeschlossen
  bzw. gesondert behandelt (`ScmEventTaskResolver.cs` Z. 87–99). **Dieser Mechanismus ist der
  naheliegende Träger für eine Orchestrierungs-Session als spezielle Aufgabe.**
- **`Kind` (`WorkItemKind`, Z. 122–126):** fachliche Auftragsart — `Unspecified`, `Manual`, `Instruction`,
  `PullRequest`, `Alert`, `IssuePreparation` (`SW/Domain/Enums/WorkItemKind.cs`). Anzeige/Gruppierung;
  darf sich im Lebenszyklus ändern (Aufbereitung → Instruction nach Zustellung). Kein Orchestrierungs-Wert vorhanden.
- Git-Bezug: `BranchName`/`LocalClonePath`/`BaseBranchName` (flach persistiert; Convenience-VO
  `GitWorkspace` `[NotMapped]`, Z. 40–53). **Eine Orchestrierungs-Session benötigt ggf. kein
  Repository-Klon/keinen Branch — das Startgerüst ist aber derzeit fest auf Klon+Branch ausgelegt.**
- Referenzen: `IssueReference`, `AlertReference`, `PullRequests` (1:n), `LogEntries`, `Todos` u. a.

### 1.2 Entität `Project` (`SW/Domain/Entities/Project.cs`)

Minimal: `Id`, `Name`, `Description`, `CreatedAt`, Navigationen `WorkItems`, — über `GitRepository`
indirekt Repositories. **Keinerlei Session-/Orchestrierungs-/Prompt-Felder.** Die geforderte
Persistierung der Orchestrierungs-SessionId und des projektbezogenen Orchestrierungs-Prompts erfordert
eine Schema-Erweiterung (Migration). Ein Repository ist heute über `GitRepository.ProjectId` genau einem
Projekt zugeordnet (1:n-Beziehung); eine technische Eindeutigkeit „ein Remote-Repository nur einmal
systemweit" existiert nicht als Constraint — dieselbe URL kann in mehreren Projekten als separates
`GitRepository` registriert sein (die Auflösung arbeitet mit Kandidatenlisten, vgl.
`ScmWorkOrderEventIngestionService.cs` Z. 76–92: `candidates` kann mehrere Treffer enthalten, verwendet
wird `candidates[0]`).

## 2. Aufgaben-Service-Schicht

### 2.1 `WorkItemService` (`SW/Application/Services/WorkItemService.cs`, scoped)

- **CRUD/Anlage:** `CreateAsync` (Z. 200, `Kind=Manual`), `CreateFromIssueAsync` (Z. 230, manuelle
  Issue-Konvertierung), **`CreateFromIssueEventAsync` (Z. 284)** — kanonischer `sourceKey` auf der
  `IssueReference` verhindert Anlageduplikate; bei paralleler Anlage (DbUpdateException) wird die
  bestehende Aufgabe zurückgegeben (Dedup, Z. 336–351). Optional `purpose`/`aiPluginPrefix`; Purpose
  `"IssueAufbereitung"` → `Kind.IssuePreparation`, sonst `Kind.Instruction`.
  `CreateFromPullRequestAsync` (Z. 358): wirft bei bereits verlinktem PR (`InvalidOperationException`,
  Z. 397–398) — **PR-Dedup ist hart, aber als Exception statt als Abfrageergebnis**; Vorabprüfung über
  `IsPullRequestLinkedAsync` (Z. 139). `CreateFromAlertAsync` (Z. 505) für Security-Alerts
  (Dedup über `AlertReference.SourceKey`, Abfrage `GetByAlertSourceKeyAsync` Z. 127).
- **Lebenszyklus:** `StartAsync` (Z. 804, setzt Branch/Klonpfad + Status Started), `CompleteAsync`
  (Z. 929), `SetStatusAsync` mit Transitionsvalidierung (Z. 960) / `SetStatusUncheckedAsync` (Z. 976),
  `ResetStartAsync` (Z. 990), `DeleteAsync` (Z. 740), `DiscardAsync` (Z. 760), `ArchiveAsync` (Z. 785).
- **Pause:** `SetPauseAsync(workItemId, pausedUntilUtc)` (Z. 882–928): validiert Status
  (nur New/Started/Waiting pausierbar) und Zukünftigkeit des Endzeitpunkts, schreibt einen
  `LogEntry` (Audit) und triggert `ScmStartCheckTrigger.RequestStartCheck()`.
- **Laufdaten:** `SetActiveRunAsync` (Z. 1033), `EndActiveRunAsync` (Z. 1078), `EnsureActiveRunAsync`
  (Z. 1134) — alle serialisiert über die prozessweite statische `RunGates`-Sperre (Z. 33) mit
  `runningGuard`-TOCTOU-Absicherung (Issue 342); `runningGuard` wird innerhalb der Sperre erneut
  ausgewertet. `GetHeartbeatAgeMinutesAsync` (Z. 1189).
- **Abschlussprüfung:** `CanCompleteTaskAsync` (Z. 1225) — u. a. offene Todos blockieren.
- Lesen: `GetByProjectAsync` (aktive, Z. 60), `GetActiveWorkItemsAsync` (Z. 1208, implementiert
  `IActiveWorkItemsService`), `GetActiveAndWaitingCountAsync` (Z. 85), `GetDetailAsync` (Z. 109).

### 2.2 `DevelopmentProcessService` (`SW/Application/Services/DevelopmentProcessService.cs`)

Koordiniert Repository-Setup und CLI-Start; **alle Startpfade laufen unter
`ScmTaskCoordinator.Shared.RunAsync(workItemId, …)`** — einer prozessweiten, aufgabenbezogenen
Serialisierungssperre (zentraler Nebenläufigkeitsbaustein, wiederverwendbar für die Orchestrierung).

- **`StartProcessAndCliAsync` (Z. 129–211):** kombinierte Aktion „Aufgabe starten" = Klon+Branch
  (`StartProcessCoreAsync`, Z. 213: Repository-Auflösung, Base-Branch-Validierung, Klonverzeichnis,
  optionale `GitOrchestrationService`-Validierung, Branch-Setup) + CLI-Start über
  `AiExecutionService.StartTerminalSessionAsync` (Z. 195). Fehler → Rollback (Klon löschen, Status-Reset,
  Z. 202/208). Pausen-Guard `ThrowIfPaused` **vor** dem try-Block (Z. 152–154); beendete/archivierte
  Aufgaben werden abgelehnt (Z. 155); `allowPaused` nur für einmalig erzwungene SCM-Zustellung
  („Jetzt verarbeiten"). Konkurrierender Start mit vorhandenem Klon → Umleitung in `RestartCliAsync`
  (Z. 160–164, Wiederverwendung statt Doppelstart).
- **`RestartCliAsync` (Z. 249–321):** CLI-Neustart im vorhandenen Klon. **Wiederverwendung lebender
  Sessions:** läuft die aktuelle Session noch (Z. 278–292), wird **kein neuer Prozess** gestartet,
  sondern nur `AiExecutionService.NotifyRunActive` gefeuert — eingebaute Idempotenz des CLI-Starts.
  Pausen-Guard Z. 276; Plugin-Auflösung strikt oder mit Fallback (`PluginSelectionService`).
- **`CompleteAsync` (Z. 450):** Aufgabenabschluss (inkl. Zurückziehen geplanter Prompts über
  `PromptScheduleDispatchService`).
- Git-Aktionen (manuell): `ExecuteCommitAsync`/`ExecuteResetAsync`/`ExecutePushAsync`/`ExecutePullAsync`
  (Z. 327–402), `CreatePullRequestAsync` (Z. 411), `ExecuteRepositoryStartScriptAsync` (Z. 507).
- Optionale Abhängigkeiten über `DevelopmentProcessServiceOptions` (Z. 21–27) — u. a.
  `AiExecutionService` ist optional; ohne ihn wirft der Start.

### 2.3 `AiExecutionService` (`SW/Application/Services/AiExecutionService.cs`, Singleton, IDisposable)

Zentrale Verwaltung aller laufenden CLI-Prozesse, `ConcurrentDictionary<Guid, CliProcessHandle> _handles`
pro Aufgabe (Z. 28). Implementiert `IRunningAutomationStatusSource`, `ICliExecutionLimitSource`.

- **Start:** `StartCliAsync` (Z. 189, klassischer Pipe-Start) und **`StartTerminalSessionAsync`
  (Z. 287)** — der produktive Pfad. Beide unter `ScmTaskCoordinator` + klassenweiter `_startLock` (Z. 175).
  Doppelstart-Schutz: lebender Prozess → Early-Return mit `CliRunActive`-Event statt neuem Start
  (Z. 206–218 / 306–318). `StartTerminalSessionCoreAsync` (Z. 299):
  1. `TryStartAcpSessionCoreAsync` (Z. 322 ff.) — ACP-Modus, wenn Plugin ihn kann und
     `SessionMode=ACP` eingestellt ist (`ResolveCliSessionMode`, Z. 470: konservativer Fallback Konsole).
  2. Sonst Konsolenpfad: `ITerminalSessionFactory.StartAsync` (PTY via ConPTY oder diagnostizierter
     Pipe-Fallback), `ScmCoordinatedTerminalSession`-Wrapper, `CliOutputLogWriter` + optionaler
     `CliOutputRecorder` (Rohbyte-Mitschnitt, Budget aus `TerminalSessionOptions.RecordingByteBudget`).
  3. In beiden Modi wird ein **rungebundener `IScmPromptSessionAdapter`** erzeugt und am Handle
     hinterlegt (Konsole: `ScmPromptSessionAdapter` Z. 401; ACP: `ScmAcpPromptSessionAdapter` Z. 583);
     `ReadyStatusChanged` → `ScmStartCheckTrigger.RequestStartCheck()` (ereignisgesteuerte Platzfreigabe).
  4. SCM-Agenten-Anbindung (`WithScmAgentEnvironmentAsync`, Z. 650): Geheimnisse wie `GH_TOKEN` werden
     in die Prozessumgebung gelegt, nie protokolliert.
- **Session-Zugriff:** `GetCliSession` (Z. 719, zentrale Nachschlagestelle), `GetTerminalSession` /
  `GetAcpSession` (Z. 731/741), `GetScmPromptSession` (Z. 779), `GetCliRecording` (Z. 789),
  `GetAcpTranscript` (Z. 747).
- **`StopCliAsync` (Z. 811–918):** „CLI beenden". ACP: geordnetes Ende — offene Berechtigungen mit
  `cancelled` schließen, laufenden Turn per `session/cancel` abbrechen, stdin schließen, 1,5 s Gnadenfrist,
  dann `Kill(entireProcessTree: true)`; Konsole: `CloseMainWindow` → 5 s → Kill. Finale Bereinigung im
  `finally` cancellation-sicher. `IntentionallyStopped`-Flag am Handle (Z. 816).
- **Zustand/Events:** `IsRunning` (Z. 103), `GetRunningCount` (Z. 126), `GetRunningWorkItemIds` (Z. 150),
  `GetLiveRunStatus` (Z. 161), `GetLastExitCode` (Z. 921); Events `CliProcessStatusChanged`
  (Started/Stopped/Error), `CliRunActive`, `RunningCountChanged`. **Wichtige Vertragsfalle:**
  Event-Invokes laufen unter `_startLock` — Abonnenten müssen non-blocking sein und dürfen nicht
  reentrant Start-Methoden aufrufen (Z. 76–97).
- Fehlerpersistierung als `LogEntry` (Z. 970 ff., `PersistFailureAsync`).
- `CliProcessHandle` (Z. 1229): `CliRunId` (Guid des Starts), `LastHeartbeat`, `IntentionallyStopped`,
  `Session`, `ScmPromptSession`, `OutputSink`.

### 2.4 `CliProcessManager` (`SW/Application/Services/CliProcessManager.cs`, Singleton)

- Reine Beobachtungs-/Persistenzbrücke, **kein eigener Start/Stop**: abonniert
  `AiExecutionService.CliProcessStatusChanged`/`CliRunActive` (Z. 74–75).
- Heartbeat-Timer 30 s pro Aufgabe (Z. 22, `StartHeartbeat`/`StopHeartbeat`), persistiert
  `ActiveRunId`/`LastHeartbeatUtc` über `WorkItemService` in eigenem DI-Scope.
- `SubscribeRuntimeStatus` (Z. 251): `ICliSession.RuntimeStatusChanged` → `EnsureActiveRunAsync` mit
  Live-Substatus — persistiert `RunStatus` (`Running`/`WaitingForInput`).
- Periodischer Reconcile-Timer (30 s, Z. 26) als letztes Sicherheitsnetz der Laufdaten-Selbstheilung.
- Sorgfältiges Dispose-/Race-Design (`_lifecycleLock`, Z. 40).

### 2.5 `WorkItemRecoveryService` (`SW/Application/Services/WorkItemRecoveryService.cs`)

- `ScanForRecoveryCandidatesAsync` (Z. 37): Status aktiv/wartend + `ExecutionStatus.Active` + Heartbeat
  älter als 5 min (`HeartbeatTimeoutMinutes`, Z. 19) + kein laufender Prozess + nicht pausiert.
- `RecoverManuallyAsync` (Z. 62): **nur manuell ausgelöst** (Dashboard), optimistische Konkurrenzkontrolle
  über `RecoveryVersion`, Audit-`LogEntry` mit CorrelationId — ein bereits vorhandenes
  **Audit-Muster mit ReasonCodes und Korrelations-IDs**, direkt als Vorbild für die
  Orchestrierungs-Protokollierung nutzbar.
- Es gibt **keine automatische Wiederaufnahme von CLI-Sessions nach App-Neustart**: `App.xaml.cs`
  stellt nur zeitgesteuerte Prompts wieder her (`RestoreScheduledPromptsAsync`, Z. 114) und initialisiert
  den `CliProcessManager`; laufende Aufgaben mit `ExecutionStatus.Active` werden als Recovery-Kandidaten
  sichtbar, nicht automatisch neu gestartet.

## 3. Session-Architektur: Konsole (Terminal) und ACP

### 3.1 Gemeinsamer Vertrag `ICliSession` (`SW/Infrastructure/ICliSession.cs`)

`Process`, `RuntimeStatus` (`CliRuntimeStatus`), `ExitCode`, `Failure`, **`WritePromptAsync(prompt, ct)`**
(modusabhängig: Tasten-Simulation vs. `session/prompt`), Events `Exited`/`Failed`/`RuntimeStatusChanged`.
**Der modusübergreifende Prompt-Versand ist bereits auf diesen einen Vertrag vereinheitlicht.**

### 3.2 Konsolen-/Terminal-Sessions (`SW/Infrastructure/Terminal/`)

- `ITerminalSession` (erbt `ICliSession`): `TerminalBuffer`, Input/Output-Streams, `IsPseudoTerminal`,
  `WriteInputAsync`, Replay (`RebuildBufferFromReplay`), `OutputChunk`/`BufferChanged`.
- Implementierungen: `PseudoConsoleSession` (ConPTY), Pipe-Fallback, `TerminalReplaySession`
  (Wiedergabe), `ScmCoordinatedTerminalSession` (Wrapper, der Schreibzugriffe aufgabenbezogen
  serialisiert). Erzeugung zentral über `ITerminalSessionFactory`/`TerminalSessionService` inkl.
  Executable-Auflösung und Health-Preflight.
- Der Anwender kann **direkt im Terminal tippen** (`TerminalControl`) — manuelle Eingaben gehen nicht
  durch den Adapter; der Adapter beobachtet sie nur (`MarkInputStarted` invalidiert die Bereitschaft,
  `ScmPromptSessionAdapter` Z. 281).

### 3.3 ACP-Sessions (`SW/Infrastructure/Acp/`)

- `IAcpSession` (erbt `ICliSession`): **`SessionId`**, `AgentName`/`AgentVersion`, `ProtocolVersion`,
  geordnetes `EventLog` (budgetiert, für UI-Neuanbindung), `PendingInteractions` (Berechtigungskarten),
  `SendPromptAsync` (`session/prompt`), `CancelTurnAsync` (`session/cancel`),
  `RespondToInteractionAsync`, Events `SessionUpdate`/`InteractionRequested`.
- `AcpSessionService`/`IAcpSessionFactory` (`AcpSessionService.cs`): Prozessstart mit stdio-Umleitung,
  JSON-RPC-Handshake `initialize` → optional `authenticate` → **`session/new` oder `session/load`**
  (Z. 120 ff.: `canLoad` aus Agent-Capability `LoadSession`; `previousSessionId`-Parameter der Factory,
  Z. 36–46). **Session-Kontinuation existiert also protokollseitig bereits** — aber: die bisherige
  SessionId wird ausschließlich **flüchtig im Speicher** gehalten (`AiExecutionService._acpSessionIds`,
  Z. 31; Übernahme beim Neustart innerhalb derselben App-Laufzeit, Z. 550–556). **Keine Persistierung
  der SessionId in der Datenbank** — weder am WorkItem noch am Projekt. Nach App-Neustart ist keine
  Fortsetzung möglich. Das ist die zentrale Lücke für Anforderung 4.3 (SessionId am Projekt persistiert).
- `AcpTranscriptRecorder`/`AcpTranscriptRecording`: strukturierter Mitschnitt der Protokollframes,
  **bewusst flüchtig** (nur RAM, max. 8 Aufgaben, `MaxRecordingCount`); bei ACP-Start wird ein
  dauerhafter Volatilitätshinweis als `LogEntry` geschrieben (`PersistAcpTranscriptVolatilityNoticeAsync`,
  Z. 626). Export über UI („ACP-Transkript"). **Nach App-Neustart ist kein Transkript verfügbar** —
  für die geforderte Einsichtbarkeit der Orchestrierungs-Session relevant.

### 3.4 Chat-/Verlaufsanzeige

- ACP: `AcpSessionViewModel` (`App/ViewModels/AcpSessionViewModel.cs`) hydratisiert den Verlauf aus dem
  `EventLog` und hält ihn über `SessionUpdate` live; Eintragsarten `AgentMessage`, `Thought`,
  `UserMessage`, `ToolCall`, `Plan`, `Notice`, `Error`. **Eingabezeile mit `SendPromptCommand` →
  `session.SendPromptAsync` — der heutige „Zwischendurch-Prompt" des Anwenders**; Berechtigungskarten
  über `RespondToInteractionCommand`. Darstellung in `App/Controls/AcpSessionControl.xaml.cs`.
- Konsole: `TerminalControl` bindet den `TerminalBuffer`; Benutzereingaben direkt als Tastaturinput.
  Zusätzlich Prompt-Vorlagen: `TaskDetailViewModel.SelectPromptTemplateAsync` (Z. 950–967) sendet einen
  aufgelösten Vorlagentext über `session.WritePromptAsync`.
- Zeitgesteuerte Prompts: `PromptScheduleDispatchService` (`SW/Application/Services/`,
  `SchedulePromptAsync` Z. 83, `CancelScheduledPromptAsync` Z. 147, `RestoreScheduledPromptsAsync`
  Z. 173) — persistiert über `ScheduledPromptStore`; pausierte Aufgaben werden umgeplant
  (Pausen-Prüfung bei der Zustellung). `TaskDetailViewModel.SchedulePromptAsync` (Z. 1941).

## 4. Prompt-Zustellung und SCM-Exchange-Protokoll

### 4.1 `IScmPromptSessionAdapter` (`SW/Application/Services/ScmPromptSessionAdapter.cs` Z. 24–63)

Rungebundener, sicherer Prompt-Kanal: `CliRunId` (Identität des tatsächlichen Starts — Schutz gegen
Prompt-Zustellung in eine Ersatz-Session), `IsAlive`, `IsBusy`, `ReadyStatus`
(`Unknown`/`Ready`/`Busy`/`TrustPrompt`/`Exited`, Z. 9–22), `ReadySinceUtc`, `CliRecognition`,
`WaitForInputReadyAsync`, **`CheckExchangeAccessAsync`** (Kanalnachweis), `ConfirmReady` (explizite
einmalige manuelle Bestätigung), **`WritePromptAsync`** — prüft unmittelbar vor dem Schreiben erneut
Sessionidentität, Kanalzugriff und Bereitschaft; lehnt Steuerzeichen ab (Z. 295); läuft unter
`ScmTaskCoordinator`. **Dieser Adapter ist der heutige „kontrollierte" Prompt-Pfad und das nächste
Vorbild für die kontrollierte Schnittstelle der Orchestrierung.**

- Konsolen-Implementierung `ScmPromptSessionAdapter` (Z. 70): Screen-Scraping-Erkennung gepinnter
  CLI-Profile (`ScmCliPromptProfile`: Codex/Claude/Devin/Simulator), monotone Versionserkennung,
  Trust-Dialog-Erkennung, Eingabebereitschafts-Nachweis.
- ACP-Implementierung `ScmAcpPromptSessionAdapter` (`SW/Application/Services/ScmAcpPromptSessionAdapter.cs`):
  Bereitschaft aus dem Protokollzustand statt Screen-Scraping; dateibasierter Antwortkanal identisch.
- Kanalnachweis: `ScmCliAccessEvaluator` (Startvertrag/Konfigurationsfingerprint) +
  **Dateitool-Kanalprobe** (`PrepareAccessProbeAsync`/`ReadAccessProbeAsync`): die CLI muss unter der
  privaten Kanal-ACL tatsächlich lesen/schreiben/umbenennen nachweisen, bevor Ereignisinhalte fließen
  (max. 3 Sondierungen, 60-s-Resend).

### 4.2 `ScmEventExchangeProtocol` (`SW/Application/Services/ScmEventExchangeProtocol.cs`)

Das „lokale, credentialfreie Informationsaustauschprotokoll" aus der Anforderung (Abschnitt 2.1):

- Konventionsverzeichnis `.softwareschmiede-scm-exchange` (Konstante `DirectoryName`, Z. 196) im
  Arbeitsverzeichnis der Aufgabe; Unterverzeichnisse pro Lauf/Versuch mit `request.json`
  (unveränderlicher Auftrag `ScmExchangeRequest`: EventId, AttemptId, CliRunId, WorkItemId, Body,
  EventKind, Repository, OriginUrl; Protokollversion 1, Z. 14–22).
- ACL-geschützte private Verzeichnisse (`CreatePrivateDirectory`/`VerifyPrivateDirectory`,
  `RestrictedWriteSids` des Arbeitsbereichs); `EnsureSafePath`-Symlink-/Pfadprüfung überall.
- Rückkanal der KI über Dateien: `ScmExchangeAccepted` (Annahme), `ScmExchangeAction` (gewählte
  Remoteaktionen: Kommentar/Reaktion/Review/Merge-nahe Aktionen), `ScmExchangeComplete` (Abschluss mit
  `ActionIds`, optionalem `Report` über selbst ausgeführte Remoteaktionen, `PullRequestNumber`,
  `Attachments` — fehlertolerant gelesen), `error.json` für korrigierbare Schemafehler.
- Der Prompt selbst ist einzeiliges JSON (`ScmExchangeAttempt.Prompt`/`BuildPrompt`, Z. 42);
  optionaler anwenderkonfigurierter Anhang (`ScmPromptAppendix`) nur im Prompt, nicht im gespeicherten
  Auftrag (bitgleiche Rekonstruktion beim Wiederanlauf).
- **Einordnung für Issue #549:** Das Protokoll ist ein **Einweg-Auftragskanal pro Ereignis** (Host →
  Agent schreibt Auftrag, Agent antwortet über Dateien, Host führt Remoteaktionen über die Outbox aus).
  Es ist credentialfrei und ACL-gehärtet, aber **kein bidirektionales Werkzeugprotokoll** — die im Issue
  bereits entschiedene interne MCP-Schnittstelle ersetzt/ergänzt genau diese Lücke (typisierte Aktionen
  statt Dateikonvention). Die ACL-/Pfad-Härtung (`EnsureSafePath`, private Verzeichnisse, SID-Nachweis)
  ist als Baustein wiederverwendbar.

### 4.3 Regelbasierter Zustellpfad heute (`ScmEventOrchestrator`, `SW/Application/Services/`)

Fester, regelbasierter Ausführungspfad der GitHub-App-/Inbox-Ereignisse — die „klassische Überwachung":

- `DispatchDueEventsAsync` (Z. 45): priorisierter Batch-Dispatch (Fortsetzungen → fällige Verzögerungen →
  Eingangsreihenfolge, `ScmDispatchPriority`); wird vom Poll (`ScmEventMonitoringService`) und
  ereignisgesteuert (`ScmStartCheckService`) aufgerufen.
- `DispatchAsync`/`DispatchCoreAsync` (Z. 80/35 ff.) pro Ereignis unter Aufgabenlease
  (`ScmEventStore.ClaimTaskAsync` mit Renewal) + `ScmTaskCoordinator`:
  1. Hostaktionen (Empfangsbestätigungs-Reaktion „eyes") über `ScmEventOutbox` nachholen.
  2. Pausierte/blockierte/unzustellbare Aufgaben → ehrlich wartend (`WaitAsync`/`WaitWithCommentAsync`).
  3. Kein lebender Adapter → **CLI-Start durch die Anwendung**: Plugin-Auflösung, Zulassungskontrolle
     (`ScmEventExecutionLimitService.CheckAndReserveStartSlotAsync` — atomare Platzreservierung,
     Z. 184), Health-Check, dann `StartProcessAndCliAsync` oder `RestartCliAsync` mit
     `strictPluginSelection` (Z. 197–203).
  4. Bereitschaftsnachweis: `WaitForInputReadyAsync`, 10-s-Stabilisierungsfrist
     (`DeliveryStabilityPeriod`, Z. 28), Kanalnachweis `CheckExchangeAccessAsync`.
  5. Versuch anlegen: `exchange.PrepareAsync` schreibt `request.json`; Statusübergang
     `ZustellungVorbereitet` → `adapter.WritePromptAsync(attempt.Prompt)` → `Zugestellt`;
     Schreibfehler → `ZustellungUngewiss` (**kein automatischer Neuversand** — manuelle Klärung).
  6. Annahme/Abschluss werden über den Exchange-Abgleich (Dateien) korreliert; Endstatus `Verarbeitet`.
- Persistente Ereignisstati (`SW/Domain/Entities/ScmIncomingEventStatus.cs`): `Aufgenommen`,
  `Verzögert`, `Wartend`, `ZustellungVorbereitet`, `Zugestellt`, `ZustellungUngewiss`, `InBearbeitung`,
  `VerarbeitungUngeklärt`, `Verarbeitet`, `Abgebrochen` — mit ausdrücklichen Freigabelisten
  `NonBlocking`/`StartSlotFreeing`/`NeedsManualClarification`. **Dieses Statusmodell ist ein direkt
  wiederverwendbares Vorbild für „angefordert/gestartet/abgeschlossen" der Orchestrierungsaktionen
  (Anforderung 2.6).**
- Manuelle Queue-Eingriffe: `OpenFromQueueAsync` (Z. 121, CLI-Auswahl + Aktivierung),
  `ForceFromQueueAsync` (Z. 149, „Jetzt verarbeiten" — einmalige persistierte Freischaltung
  `ForceRequestedUtc`, überstimmt Pause/Limits), `RetryAsync`, `ConfirmReadyAsync` (Z. 505),
  `ResendAsync` (Z. 530), `CancelAsync` (Z. 552), `ActivateForOpenAsync` (Z. 478).
  Bedient über `ScmEventQueueViewModel` (`App/ViewModels/ScmEventQueueViewModel.cs`, Commands Z. 141–157).

### 4.4 Ereigniseingang

- Pull/Inbox: `ScmEventMonitoringService` + `ScmEventStore` (Dedup über `EventKey`,
  Trigger-/Verzögerungs-Keywords, `ScmEventValidationService.GetRejection`).
- **GitHub-App:** serverseitige Arbeitsaufträge → `ScmWorkOrderPullService`/`ScmWorkOrderPullClient` →
  **`ScmWorkOrderEventIngestionService.IngestAsync`** (`SW/Application/Services/`, Z. 55): prüft lokale
  Zuständigkeit (Repository-Matching über `ScmRepositoryAliasKey`/`ScmPluginMatcher`), Dedup über
  `EventKey`, Rebasierung der Repository-Identität (Viewer/Owner), Aufgabenauflösung über
  `ScmEventTaskResolver`, Aufnahme in denselben generischen Kern (`ScmEventStore.AcceptPushedObservationAsync`).
  Heute nur `issues.opened`, `issue_comment.created`, `pull_request.opened` serverseitig freigegeben
  (Anforderung 2.1). Der Ereignisumfang muss für den smarten Modus erweitert werden — die Aufnahme-
  Pipeline selbst ist bereits generisch (`ScmEventObservation`), die Normalisierung liegt server-/pluginseitig.
- **Absendersicherheit heute:** `ScmEventValidationService` (`SW/Application/Services/`):
  Identitätsvergleich Owner/Viewer über **Id + Login** (`SameIdentity`, Z. 70/77), vertrauenswürdige
  Automatisierungskonten `TrustedAutomationLogins = ["github-actions[bot]", "app/github-actions"]`
  (Z. 37), Assignee-Auslöser-Prüfung (Z. 85–114). **Erfillt bereits die Grundrichtung von
  Anforderung 2.5** (verifizierbare Identitäten statt Anzeigenamen), gilt aber nur für den klassischen
  Triggerpfad und ist für den erweiterten Ereignisumfang zu verallgemeinern.

## 5. Manuelle Aktionen heute — wo die geforderten Orchestrator-Aktionen bereits existieren

| Geforderte Aktion (2.4) | Heutige manuelle Entsprechung | Ausführender Code |
|---|---|---|
| Aufgabe zu einem Issue starten | „Issue konvertieren" in der Projektansicht | `ProjectDetailViewModel.CreateWorkItemFromIssueAsync` (Z. 1069) → `WorkItemService.CreateFromIssueAsync`; Start anschließend über Aufgabendetail `TaskDetailViewModel.StartAsync` (Z. 1666) → `DevelopmentProcessService.StartProcessAndCliAsync` |
| Aufgabe zu einem Security-Issue starten | „Alert konvertieren" (erstellt erst GitHub-Issue, dann Aufgabe) | `ProjectDetailViewModel.CreateWorkItemFromAlertAsync` (Z. 1108) → `IIssueCreateProvider.CreateIssueAsync` + `WorkItemService.CreateFromAlertAsync` (Dedup über `GetByAlertSourceKeyAsync`, `_runningAlertConversion`-In-Flight-Set) |
| Aufgabe zu einem Pull Request starten | „Pull Request konvertieren" | `ProjectDetailViewModel.CreateWorkItemFromPullRequestAsync` (Z. 1026) → `WorkItemService.CreateFromPullRequestAsync` (hart verlinkt-dedupiert) |
| Status/Ausführungsstatus abfragen | Listen/Detailansichten | `WorkItemService.GetByProjectAsync`/`GetDetailAsync`/`GetActiveWorkItemsAsync`; Laufstatus `AiExecutionService.IsRunning`/`GetLiveRunStatus`; `AiExecutionState`-Klassifikation (`SW/Domain/Enums/AiExecutionState.cs`: Paused/PromptQueued/Running/Waiting/Ready) |
| CLI starten | „Start"/„CLI neu starten" im Aufgabendetail | `TaskDetailViewModel.StartAsync`/`RestartCliAsync` (Z. 1016) → `DevelopmentProcessService.StartProcessAndCliAsync`/`RestartCliAsync` → `AiExecutionService.StartTerminalSessionAsync` |
| CLI beenden | „CLI beenden" im Aufgabendetail | `TaskDetailViewModel.StopCliAsync` (Z. 969) → `AiExecutionService.StopCliAsync`; danach `WorkItemService.EndActiveRunAsync` + `ExecutionStatus=Completed` |
| Aufgabe beenden | „Aufgabe abschließen" | `TaskDetailViewModel.CompleteWorkItemAsync` (Z. 1150) → `WorkItemService.CanCompleteTaskAsync` + `DevelopmentProcessService.CompleteAsync`/`WorkItemService.CompleteAsync` |
| Pause einstellen | „Pausieren" im Aufgabendetail | `TaskDetailViewModel.SetPauseAsync` (Z. 2419) → Dialog `PauseWorkItemDialogViewModel` → `WorkItemService.SetPauseAsync` |
| Prompt an laufende Aufgabe senden | ACP-Eingabezeile / Prompt-Vorlagen / Terminal-Tastatur / zeitgesteuerte Prompts | `AcpSessionViewModel.SendPromptCommand` → `IAcpSession.SendPromptAsync`; `TaskDetailViewModel.SelectPromptTemplateAsync` → `ICliSession.WritePromptAsync`; `PromptScheduleDispatchService` |

Zusätzlich existieren die Queue-Eingriffe (Öffnen/Erzwingen/Retry/Resend/Cancel, siehe 4.3) als
manuelle Klärungswege des klassischen Modus.

**Wichtige Gemeinsamkeit aller geforderten Aktionen:** Jede von ihnen ist heute bereits eine
Service-Operation **unterhalb** der ViewModel-Ebene (`WorkItemService`, `DevelopmentProcessService`,
`AiExecutionService`, `PromptScheduleDispatchService`). Der ViewModel-Layer trägt nur Dialoge,
Fehleranzeige und UI-State. Damit ist die Anforderung „Aktionen werden über die Anwendung ausgeführt,
sodass vorhandene fachliche Prüfungen, Sperren und Statusübergänge wirksam bleiben" ohne Umweg über die
UI erfüllbar — ein interner MCP-Server kann direkt dieselben scoped Services aufrufen.

## 6. Nebenläufigkeits- und Sperrbausteine (wiederverwendbar)

- **`ScmTaskCoordinator.Shared`** (`SW/Application/Services/ScmTaskCoordinator.cs`): prozessweite
  aufgabenbezogene `RunAsync(workItemId, …)`-Serialisierung — wird von allen Start-/Dispatch-/Schreibpfaden
  genutzt. Für projektbezogene Orchestrierung ist ein analoger projektbezogener Koordinator denkbar;
  für aufgabenbezogene Aktionen reicht der bestehende.
- **`WorkItemService.RunGates`** (statische `ConcurrentDictionary<Guid, SemaphoreSlim>`, Z. 33):
  serialisiert Laufdaten-Mutationen mit `runningGuard`-TOCTOU-Muster.
- **Aufgabenlease der SCM-Queue:** `ScmEventStore.ClaimTaskAsync`/`ReleaseTaskAsync` mit Renewal
  (verteilbarer als reine In-Process-Sperren — persistiert).
- **Startplatz-Reservierung:** `ScmEventExecutionLimitService.CheckAndReserveStartSlotAsync` +
  `ScmStartSlotReservationPool` — atomare Zulassungskontrolle (globale/Plugin-Limits) über das gesamte
  Startfenster.
- **Issue-Gate:** `ScmEventTaskResolver` serialisiert Kandidatenabfrage + Anlage über einen
  deterministischen Gate-Key (Z. 78–99) — verhindert doppelte Aufgaben bei parallelen Ereignissen
  (direkt relevant für Anforderung 2.6).
- **Doppelstart-Idempotenz des CLI-Starts:** Early-Return + `CliRunActive` (siehe 2.3) — eine
  „Aktion bereits angefordert/gestartet"-Semantik existiert damit faktisch schon für CLI-Starts.

## 7. Beobachtungsmodi und Einstellungen heute

- `ScmObservationMode` (`SW/Domain/Enums/ScmObservationMode.cs`): `InboxPull` vs. `GitHubApp`
  (Texte in `App/ViewModels/ScmObservationModeOptions.cs` Z. 12–15) — der **Beobachtungsweg**, ausdrücklich
  zu unterscheiden vom neuen Verarbeitungsmodus. `ScmObservationModeService.IsInboxPullReplacedAsync`
  (Z. 27) kapselt die Moduslogik.
- Kontomodi (Benutzerkonto/separates Konto) über `AppSettingService.GetScmAccountModeAsync`;
  Trigger-/Verzögerungs-Keywords über `GetScmTriggerKeywordAsync`/`GetScmDelayKeywordAsync`;
  Prompt-Anhänge `GetScmPromptAppendicesAsync`. **Ein globaler Verarbeitungsmodus-Schalter existiert
  noch nicht** — `SettingsViewModel`/`AppSettingService` sind die vorgesehenen Anker.
- Plugin-Auswahl für Entwicklungsautomatisierung: `PluginSelectionService`
  (`ResolveDevelopmentAutomationPluginAsync`/`…StrictAsync`/`…WithProjectScopeAsync` — inkl.
  projektbezogener Overrides). **Wiederverwendbar für die Plugin-Wahl der Orchestrierung.**
- KI-Plugin-Vertrag: `IAiPlugin` (`Contracts/Domain/Interfaces/IAiPlugin.cs`) —
  `SupportsSessionContinuation()` (Z. 22), `GetTerminalStartSpecAsync`, `GetAcpSessionSpecAsync`,
  `CheckHealthAsync`, `TerminalCapabilities` mit `SupportsAcp`-Flag.

## 8. Eignungsabwägung: Orchestrierungs-Session als spezielle WorkItem vs. separate Session-Verwaltung

### Variante A — Orchestrierung als zweck-markierte Aufgabe (`WorkItem.Purpose`, z. B. `"Orchestrierung"`, neuer `WorkItemKind`)

**Spricht dafür:**

- Der Purpose-Mechanismus existiert und ist erprobt (`IssueAufbereitung`): Isolation aus der
  kanonischen Ereignisauflösung, dedizierte Dispatch-Pfade (`DispatchPreparationAsync` als Muster),
  eigener `WorkItemKind` für Anzeige/Gruppierung.
- **Gesamte CLI-/Session-Infrastruktur ist aufgabenbezogen**: `AiExecutionService._handles`,
  Heartbeats, Laufdaten, Aufzeichnungen, Adapter, `ScmTaskCoordinator`, Ausführungslimits — alles
  keyed by `workItemId`. Eine Aufgabe pro Projekt erbt das alles ohne Neuimplementierung.
- Einsichtbarkeit „beim Projekt, vergleichbar mit der Chat-Ansicht bei Aufgaben" (2.9) wäre mit der
  vorhandenen Aufgaben-Detailansicht/ACP-Ansicht fast frei.
- Pause, Protokoll (`LogEntries`), Statusmodelle, Recovery-Scan greifen ohne Zusatz.
- Projektbezug ist inhärent (`ProjectId`).

**Risiken/Einschränkungen:**

- **Der Startpfad erzwingt ein Repository-Klon + Branch** (`StartProcessCoreAsync` wirft ohne
  Repository/Klonpfad; `DevelopmentProcessService` ist ein Git-Setup-Service). Eine
  Orchestrierungs-Session braucht fachlich keinen eigenen Branch; entweder muss ein klonloser
  Startpfad her (neu) oder ein Arbeitsverzeichnis konventionell bestimmt werden.
  `AiExecutionService.StartTerminalSessionAsync` selbst braucht nur `localRepoPath` — die Git-Bindung
  sitzt ausschließlich im `DevelopmentProcessService`, die Umgehung ist also machbar, aber neu.
- Dedup-/Statuslogik der SCM-Pipeline nimmt auf Aufgaben Bezug (Queue, Abschlussüberwachung
  `ScmTaskCompletionMonitoringService`, `CanCompleteTaskAsync`, Todos) — eine dauerhafte,
  nie abschließbare Orchestrierungs-Aufgabe muss von diesen automatischen Abschluss-/Beobachtungspfaden
  ausdrücklich ausgenommen werden (Purpose-Ausschluss existiert als Muster, muss aber an jeder
  Stelle gepflegt werden — fehleranfällige Streuung).
- UI-Gruppierung/Filter (`WorkItemListMode`, Dashboard, `ActiveWorkItemPanelItem`) müssten die
  Sonderaufgabe ausblenden oder gesondert darstellen.
- Die geforderte „höchstens eine Session pro Projekt"-Invariante bräuchte einen eigenen
  Eindeutigkeitsmechanismus (z. B. dedup über `Purpose`+`ProjectId` analog `SourceKey`).

### Variante B — separate, projektbezogene Session-Verwaltung (kein WorkItem)

**Spricht dafür:**

- Fachlich sauber: Die Orchestrierung ist **keine Arbeitsaufgabe** — sie hat keinen Branch, keinen
  Abschluss, keine Todos, keine SCM-Referenz; das WorkItem-Modell würde aufgeweicht (Nullable-Umwege,
  Ausschlussregeln an vielen Stellen).
- Projektbezogene Invarianten (SessionId am Projekt persistiert, Projekt-Pause, projektbezogener
  Prompt) gehören ohnehin ans **Project**-Aggregat, das derzeit fast leer ist — die Erweiterung ist
  klein und migrationstechnisch einfach.
- Die Laufzeitverwaltung kann trotzdem denselben `AiExecutionService` nutzen, wenn dort eine
  projektkeyed Handle-Registrierung ergänzt wird — oder einen eigenen, schlankeren Session-Manager
  mit derselben `ICliSession`/`IAcpSession`-Basis. Der ACP-Modus mit `session/load`-Kontinuation
  (`AcpSessionService`, Factory-Parameter `previousSessionId`) ist für eine langlebige Session der
  natürliche Träger; der Konsolenpfad (Screen-Scraping, Trust-Dialoge, kein strukturiertes Eventlog)
  ist für eine unbeaufsichtigte Dauersession deutlich schlechter geeignet.

**Risiken/Einschränkungen:**

- Heartbeat-/Laufdaten-/Recovery-Maschinerie (`CliProcessManager`, `WorkItemRunDataChangedNotifier`)
  ist workitem-keyed und scoped-auf-WorkItemService — müsste verallgemeinert oder dupliziert werden.
- Einsichtbarkeit/Zwischendurch-Prompts brauchen eine neue projektbezogene UI-Anbindung
  (`AcpSessionViewModel` selbst ist generisch an `IAcpSession` gebunden und **direkt
  wiederverwendbar** — nur das Hosting in der Projektansicht ist neu).

### Zwischenfazit

Die Laufzeitbausteine (Session-Vertrag, ACP mit `session/load`, Adapter, Exchange-Härtung,
Koordinator-Sperren, Audit-Muster) sind in beiden Varianten dieselben und wiederverwendbar. Die
eigentliche Entscheidungsfrage ist die **Identität und Persistenz** der Session: Die Anforderungen
4.3/5.2 (SessionId am Projekt, projektbezogener Prompt, Projekt-Pause, höchstens eine Session pro
Projekt, Projekt-Einsicht) sprechen strukturell für eine **projektverankerte Verwaltung (Variante B oder
Hybrids: projektbezogene Orchestrierungs-Session-Entität, die intern eine unsichtbare Träger-WorkItem-
Laufzeit nutzt)**. Variante A maximiert Wiederverwendung, erkauft das aber mit einer wachsenden Zahl
von Ausschluss-Sonderregeln in der bestehenden Aufgabenautomatik — dieselbe Kostenstelle, die bereits
die Issue-Aufbereitung geprägt hat.

## 9. Weitere belegte Einschränkungen und Lücken für Issue #549

1. **Keine persistierte ACP-SessionId** — `_acpSessionIds` ist flüchtig (`AiExecutionService` Z. 31);
   nach App-Neustart kein `session/load` möglich. Anforderung 4.3 verlangt Persistierung.
2. **Kein automatischer CLI-Neustart nach App-Neustart** — nur manuelle Recovery
   (`WorkItemRecoveryService`, Dashboard `DashboardViewModel` Z. 139). Der geforderte automatische
   Wiederstart inkl. Initialprompt ist neu.
3. **Aufzeichnungen sind flüchtig**: `MaxRecordingCount=8`, nur RAM; ACP-Transkript bewusst nicht
   persistent. Für die geforderte dauerhafte Einsichtbarkeit/Auditfähigkeit reicht das nicht.
4. **Keine projektbezogene Pause** — nur `WorkItem.PausedUntilUtc`; pausierte Aufgaben lehnen
   SCM-Zustellung heute ab (wartend), Prompt-Versand über Adapter/Scheduler wird blockiert bzw.
   umgeplant — die Fehlerbilder sind aber auf den klassischen Pfad zugeschnitten, nicht auf eine
   Schnittstellen-Fehlerrückmeldung mit eindeutigem Status.
5. **Keine Sicherheitsschranke mit Bestätigungs-Flag** (Anforderung 2.7) — heute stoppt der Anwender
   einfach direkt (`StopCliAsync` fragt nicht, ob ein Turn läuft); `RunStatus`/`RuntimeStatus` und
   `adapter.IsBusy` liefern aber die Erkennungsgrundlage. Das Confirm-Flag-Muster existiert einzig als
   einmalige `ForceRequestedUtc`-Freischaltung (persistiert, genau einmal konsumierbar — Z. 52–60 des
   DispatchCore) und als `ConfirmReady` des Adapters: beides geeignete Muster für „explizit, protokolliert,
   nicht implizit/dauerhaft".
6. **Kein MCP-Server / keine typisierte interne Werkzeugschnittstelle** im Repo (kein Treffer für
   MCP-Server-Implementierungen in `src/`); das Exchange-Protokoll ist die einzige bestehende
   Agentenschnittstelle (siehe 4.2).
7. **Repository-Eindeutigkeit** nicht erzwungen: ein Remote kann in mehreren Projekten registriert sein
   (`candidates[0]`-Willkür in `ScmWorkOrderEventIngestionService` Z. 116); Anforderung 4.7 verlangt
   technische Eindeutigkeit.
8. **Audit-Protokollierung** existiert als Muster: `LogEntry` pro Aufgabe (mit `LogEntryType.SystemMessage`/
   `StatusTransition`), strukturierte ReasonCodes + CorrelationIds im Recovery-Pfad,
   `NotificationAuditService` für Benachrichtigungen. Ein projekt-/schnittstellenbezogenes Audit-Log
   (ohne Geheimnisse) ist neu, kann aber auf `LogService`/`LogEntry` aufsetzen — Geheimnisse werden im
   heutigen Code bereits konsequent nicht protokolliert (z. B. SCM-Agenten-Umgebung, Z. 650 ff.).
9. **SCM-Ereignis-Persistenz** (`ScmIncomingEvent` mit `Sequence`, `EventKey`, `ObservationJson`,
   Versuchs-/Kanalfeldern `CliRunId`, `ExchangePath`, `DeliveryAttemptId`) ist ein fertiges,
   deduplizierendes Ereignis-Journal — für „Ereignisse vorhalten/erneut zustellen" (4.3) und
   „Ereignisse über die Schnittstelle abrufbar" (Akzeptanzkriterium) direkt nutzbar, sofern die
   GitHub-App-Ereignisse weiter durch denselben Kern laufen.
10. **Statusui/Ausführungsstatus**: `AiExecutionState`-Klassifikation (Paused/PromptQueued/Running/
    Waiting/Ready) plus `WorkItemExecutionStatus`/`WorkItemRunStatus` decken die geforderte
    Statusabfrage-Aktion vollständig ab.
