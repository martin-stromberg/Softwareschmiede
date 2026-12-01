# Umsetzungsplan: ACP-Session-Modus für KI-CLIs (Einstieg: Devin, per Plugin umschaltbar)

## Übersicht

Der KI-Plugin-Vertrag wird um einen zweiten, nicht-terminalen Hosting-Modus erweitert: Neben der bestehenden Konsolen-Session (`ITerminalSession`/ConPTY) kann eine ACP-fähige CLI (`devin acp`) als JSON-RPC-Server über stdio gehostet werden. Umgesetzt werden: Vertragserweiterung (`SupportsAcp`, `AcpSessionSpec`, `CliSessionMode`), ein kompletter ACP-Client-Stack unter `Infrastructure/Acp/` (NDJSON-Framing, Handshake, `session/new|load|prompt|cancel`, `session/update`-Dispatch, `session/request_permission`-Beantwortung), ein `IAcpSession`-Pendant neben `ITerminalSession` über einen gemeinsamen Supertyp `ICliSession`, ein SCM-Adapter für den ACP-Pfad, ein strukturierter Renderer in der Aufgabenansicht, ein strukturiertes Sitzungstranskript (Nachfolger von `.raw`/`.clireplay` im ACP-Modus) sowie die Modus-Auswahl `ACP`/`Konsole` in den Devin-Plugin-Einstellungen. Das Devin-Plugin liegt im Repo (`plugins/Softwareschmiede.Plugin.Devin/`) — die Anforderungsannahme „externes Repo" ist damit hinfällig; Vertrags- und Implementierungsänderungen erfolgen beide im hiesigen Repo.

## Scope-Klärung

Verbindliche fachliche Abgrenzung vor der Umsetzung — übernommen bzw. konkretisiert aus dem Abschnitt `Fachlicher Scope` der `requirement.md`:

| Feld | Festlegung |
|------|------------|
| Verarbeitungseinheit | Eine KI-CLI-Session einer Aufgabe (Work Item) im gewählten Hosting-Modus — Session-Start, Prompt-Versand, Event-/Statusdarstellung, Interaktionsbeantwortung, Session-Ende. Gilt für den gesamten Lebenszyklus im ACP-Modus; der Konsolen-Modus selbst bleibt unverändert. |
| Auslösende Ereignisse | Aufgabenstart/-fortsetzung/-abschluss mit Devin im ACP-Modus; Auswahl des Session-Modus in den Plugin-Einstellungen (wirkt beim nächsten CLI-Start); SCM-Ereignis → `session/prompt` statt Tasten-Simulation; eingehende `session/request_permission`-Anfragen; ACP-Startfehler (Executable fehlt, Version ohne `acp`, Handshake-Fehler). |
| Erwartete Wirkung | `devin acp` startet, Prompt geht per Protokoll raus, Antworten/Tool-Calls/Pläne erscheinen strukturiert in der Aufgabenansicht; Rückfragen sind beantwortbare Protokoll-Objekte (kein Screen-Matching, keine 4-s-Heuristik); SCM-Ereignisse laufen gleichwertig über den unveränderten Dateikanal; ACP-Startfehler sind eindeutig sichtbar, Konsole bleibt nutzbar; alle anderen Plugins und der Konsolen-Modus bleiben unverändert. |
| Umgang mit fehlenden Objekten | **Kein persistierter Session-Modus:** Default `Konsole`. **Plugin ohne `SupportsAcp`:** keine Modus-Auswahl, nur Konsolenpfad (das Plugin deklariert das Feld schlicht nicht). **`devin acp` nicht startbar/Handshake fehlgeschlagen:** Fehler eindeutig in Aufgabenansicht/Status; Session nicht als „läuft" markiert; Konsolen-Modus wählbar — kein Zustandsverlust. **Ausstehende ACP-Interaktionsanfrage bei Session-Ende:** Anfrage wird mit `cancelled`-Outcome beantwortet/geschlossen und als nicht beantwortet behandelt. **UI-Neuanbindung an laufende ACP-Session:** `AcpSessionViewModel` baut sich aus dem geordneten Ereignisprotokoll der Session auf (Pendant zu `TerminalReplayBuffer`/`RebuildBufferFromReplay`). **Session-Fortsetzung:** `session/load`, falls der Agent die Capability deklariert und eine Session-ID vorliegt, sonst `session/new`. |

### Scope-Ausschlüsse

| # | Einschränkung / Ausschluss | Begründung | Status |
|---|----------------------------|------------|--------|
| 1 | ACP für GitHub Copilot (`copilot --acp`) und Claude (`claude-code-acp`-Adapter) | Dasselbe Vertragsmodell, aber eigene Issues; nur Devin implementiert den Modus in diesem Schritt. | bestätigt (2026-12-01) |
| 2 | Codex (kein natives ACP, eigenes `app-server`-Protokoll) und KI-Simulator | Bleiben Konsolen-Modus. | bestätigt (2026-12-01) |
| 3 | Automatisches Umleiten ausstehender Rückfragen in Issue-Kommentare | Baut auf diesem Issue auf (vgl. #524 für die PTY-Zwischenlösung). | bestätigt (2026-12-01) |
| 4 | Entfernen/Ablösen des PTY-/Konsolen-Modus | Konsole bleibt dauerhaft verfügbar und Default. | bestätigt (2026-12-01) |
| 5 | Änderungen am dateibasierten SCM-Austausch-Protokoll (`accepted`/`actions`/`results`/`complete` inkl. `pullRequestNumber`, Attachments) | Modusunabhängig; bleibt unverändert. | bestätigt (2026-12-01) |
| 6 | Programmatische Erkennung ausstehender Rückfragen im PTY-Modus (#524) | Entfällt nur im ACP-Modus; bleibt im Konsolen-Modus bestehen. | bestätigt (2026-12-01) |
| 7 | Client-seitige ACP-Methoden `fs/read_text_file`, `fs/write_text_file`, `terminal/*` | Werden in `initialize` nicht als Capability deklariert; der Agent nutzt seine eigenen Werkzeuge. Empfehlung, siehe Offene Punkte #5. | bestätigt (2026-12-01) |
| 8 | Auto-Antwort-/Policy-Ebene für Berechtigungsanfragen | Beantwortung erfolgt manuell über die UI; keine unbeaufsichtigte Auto-Grant-Policy in diesem Issue. | bestätigt (2026-12-01) |

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|------------------|------------|
| Session-Abstraktion | Neuer minimaler Supertyp `ICliSession` (IDisposable: `Process`, `RuntimeStatus`, `ExitCode`, `Failure`, `WritePromptAsync`, Events `Exited`/`Failed`/`RuntimeStatusChanged`); `ITerminalSession : ICliSession` und `IAcpSession : ICliSession`. `IScmPromptSessionAdapter.Session` und `CliProcessHandle.Session` werden auf `ICliSession` umtypisiert. | `ITerminalSession`-Mitglieder (`Buffer`, `Resize`, `InputStream`, `RebuildBufferFromReplay`) sind für ACP bedeutungslos; eine direkte Implementierung von `ITerminalSession` durch die ACP-Session würde Lügen-Interface erzeugen. Der Supertyp trägt exakt die von `AiExecutionService`, `ScmEventOrchestrator`, `PromptScheduleDispatchService` und `TaskDetailViewModel` gemeinsam genutzten Member. |
| `CliRuntimeStatus` für ACP wiederverwenden | `IAcpSession.RuntimeStatus` liefert `CliRuntimeStatus`: `Running` während eines Turns, `WaitingForInput` bei ausstehender `request_permission`/Leerlauf-Bereitschaft, `Inactive` nach Ende. | `WorkItemRunStatus`-Mapping (`CliRuntimeStatusExtensions.ToWorkItemRunStatus`) und `CliStatusText`-Pfad bleiben unverändert nutzbar; kein paralleles Status-Enum. `CliRuntimeStatus`/`CliRuntimeStatusChangedEventArgs` werden dafür aus `PseudoConsoleSession.cs` in eigene Dateien verschoben. |
| JSON-RPC-Implementierung | Eigener schlanker `AcpJsonRpcConnection` (NDJSON-Framing, Request-ID-Korrelation, eingehender Request-/Notification-Dispatch) — kein NuGet (kein `StreamJsonRpc`). | ACP frame't per NDJSON (eine kompakte JSON-Nachricht pro Zeile), nicht per `Content-Length`-Header — `StreamJsonRpc` brächte ohnehin einen Custom-Handler mit und eine neue externe Abhängigkeit; der Protokollumfang ist klein und genau testbar. |
| Session-Spec | Eigenes `AcpSessionSpec`-Record in `Softwareschmiede.Plugin.Contracts` (Pendant zu `TerminalSessionStartSpec`, ohne `PromptSubmit*`-Timing und ohne `Capabilities`). | Anforderung nennt `AcpSessionSpec`; Tasten-Submit-Heuristiken sind im Protokollmodus bedeutungslos — ein eigenes Value Object verhindert tote Felder. |
| Vertragsform für den ACP-Start | `CliAiPluginBase` erhält `virtual Task<AcpSessionSpec?> GetAcpSessionSpecAsync(...)` (Default `null`); `DevinPlugin` überschreibt. Capability über neues Flag `SupportsAcp` in `TerminalProviderCapabilities`. | `IAiPlugin` bleibt binär-/quellkompatibel erweiterbar (Default-Implementierung in der Basisklasse, keine neue Pflichtmethode); Plugins ohne ACP deklarieren nichts und liefern `null`. |
| Modus-Auswahl | `PluginSettingFieldType.Enum`-Feld `SessionMode` (Werte `Konsole`/`ACP`, `DefaultValue` `Konsole`) in `DevinPlugin.GetSettingGroups()`; persistiert über `PluginSettingsService`/`ICredentialStore` unter `Softwareschmiede.Devin.SessionMode`; geparst in neues Enum `CliSessionMode` (Contracts). | `Enum`+`EnumOptions` ist in `SettingsViewModel`, `PluginSettingFieldTemplateSelector` (ComboBox) und `ValidateRequiredFieldsForSettings` bereits vollständig implementiert — keine neue Persistenz- oder UI-Infrastruktur. Sichtbarkeit ergibt sich natürlich: nur Plugins mit ACP-Fähigkeit deklarieren das Feld. |
| SCM-Prompt-Pfad | `IScmPromptSessionAdapter` bleibt der einzige Vertrag gegenüber `ScmEventOrchestrator`; neue Implementierung `ScmAcpPromptSessionAdapter` liefert Bereitschaft aus Protokollzustand und `WritePromptAsync` über `session/prompt`. `ScmEventOrchestrator` selbst bleibt unverändert (ruft weiter `adapter.WritePromptAsync`). | Die Adapter-Schnittstelle kapselt bereits Bereitschaft, Kanalprobe und Prompt-Zustellung — der Orchestrator muss den Modus nicht kennen; minimale Änderung an den Zeilen ~433/~920. |
| Interaktions-UX | Ausstehende `session/request_permission`-Anfragen werden als Inline-Karte in der neuen `AcpSessionControl`-Ansicht mit Optionsbuttons (aus dem Request mitgelieferte Optionen) beantwortet; kein modaler Dialog. | Passt in den Chat-/Transkript-Kontext der Ansicht; Optionen kommen aus dem Protokoll-Objekt; konsistent mit der strukturierten Darstellung. Manuelle Beantwortung, kein Timeout-Auto-Grant. |
| UI-Neuanbindung | `IAcpSession` führt ein geordnetes, budgetiertes Ereignisprotokoll (`IReadOnlyList<AcpSessionEvent>`); `AcpSessionViewModel` hydratisiert daraus und abonniert danach den Live-Stream — Pendant zu `RebuildBufferFromReplay`. | Notwendig für „Aufgabe ohne bestehende UI-Bindung" (Reattach, Tab-Wechsel, App-Fokus-Verlust ohne Datencontext-Bindung). |
| Mitschnitt/Transkript | `AcpTranscriptRecorder` zeichnet normalisierte JSONL-Einträge (Zeitstempel, Richtung, Methode/Typ, Payload) budgetiert im Speicher auf; `AcpTranscriptRecording`-Snapshot überlebt das Session-Ende in `AiExecutionService` (analog `_recordings`/`CliOutputRecorder`); Export als `.acptranscript` (JSONL) über neuen `CliAcpTranscriptExportService`. | Entspricht dem bewährten Recorder-Store-Export-Muster; rohe NDJSON-Mitschnitte als JSONL sind verlustfrei und diffbar. |
| Eingabezeile | `AcpSessionControl` enthält eine Prompt-Eingabezeile (Textfeld + Senden), die `session/prompt` mit Text-Content-Block sendet. | Parität zum interaktiven Terminal-Pfad (Prompt-Templates, manuelle Eingabe); ohne Eingabemöglichkeit wäre die Ansicht nur lesend. |
| `session/load` für Fortsetzung | Wird nur aufgerufen, wenn der Agent `agentCapabilities.loadSession=true` meldet und eine Session-ID für die Aufgabe vorliegt (in-memory pro `CliProcessHandle`/`AiExecutionService`-Registry); sonst `session/new`. | `SupportsSessionContinuation()` der Plugins bleibt unverändert (`true` für Devin); die Abbildung auf ACP ist capability-bedingt. Persistenz der Session-ID über App-Neustarts: siehe Offene Punkte #4. |
| Keine `ScmCoordinatedTerminalSession`-Hülle für ACP | Prompts sind korrelierte JSON-RPC-Requests; die Serialisierung übernimmt `AcpJsonRpcConnection` intern (sequentielle Request-Vergabe). | Die Koordinationshülle existiert für serielle Rohbyte-Eingaben mit Submit-Timing — im Protokollmodus entbehrlich. |
| Testbarkeit | Zwei Ebenen: (a) `FakeAcpAgent` als in-process Stream-Double für Unit-/Integrationstests (analog `TestTerminalSessionFactory`/`ScmDispatchFixture`); (b) eigenständiges Testserver-Projekt `src/Softwareschmiede.AcpTestServer/` (Konsolen-Exe, NDJSON-Loop auf stdio, skriptbare Szenarien: message/tool_call/plan/request_permission/exit), auf das `Softwareschmiede.Devin.ExecutablePath` in E2E/Integration zeigt. | E2E-Tests starten die echte App, die einen realen Kindprozess spawnen muss — ein In-Process-Double reicht dort nicht; ein deterministischer ACP-Server ist Pflichtvoraussetzung für den FlaUI-Funktionsnachweis. |

## Programmabläufe

### Modus wählen und persistieren

1. `SettingsViewModel.LoadPluginSettings` lädt `DevinPlugin.GetSettingGroups()`; die neue Gruppe enthält das `Enum`-Feld `SessionMode` (`EnumOptions` = `Konsole`, `ACP`; `DefaultValue` = `Konsole`).
2. `PluginSettingFieldTemplateSelector` rendert das vorhandene ComboBox-Template; `PluginSettingEntry.Value` zeigt gespeicherten Wert oder Default.
3. `SavePluginSettingsAsync` → `PluginSettingsService.SetValue` → `ICredentialStore.SetCredential("Softwareschmiede.Devin.SessionMode", …)`.
4. Validierung: `ValidateRequiredFieldsForSettings` prüft Enum-Wert ∈ `EnumOptions` (bereits vorhanden).

Beteiligte Klassen/Komponenten: `DevinPlugin`, `SettingsViewModel`, `PluginSettingEntry`, `PluginSettingFieldTemplateSelector`, `PluginSettingsService`, `ICredentialStore`.

### Aufgabenstart im ACP-Modus (interaktiver Startpfad)

1. `DevelopmentProcessService.StartProcessAsync` → `AiExecutionService.StartTerminalSessionAsync` (Startpfad wird modusverzweigt, Einstiegspunkt bleibt).
2. `AiExecutionService` liest über `PluginSettingsService` den Modus (`Softwareschmiede.Devin.SessionMode` → `CliSessionMode`, fehlend/unbekannt → `Konsole`) und prüft `plugin.TerminalCapabilities.HasFlag(SupportsAcp)`; Modus `Acp` ohne Capability → behandelt wie `Konsole` (defensiv) bzw. Fehler mit klarem Text.
3. ACP-Zweig: `plugin.GetAcpSessionSpecAsync(localRepoPath, parameters)` → `AcpSessionSpec` (`devin`, Argumente `acp` + `CommandLineParameters`, `WorkingDirectory`, `EnvironmentVariables`).
4. `WithScmAgentEnvironmentAsync` injiziert SCM-Agent-Env-Vars in die Spec (analog Terminalpfad); `ScmCliWorkspaceTrust.EnsureTrusted` und `ScmCliAccessEvaluator.Capture` laufen unverändert.
5. `AcpSessionService` (= `IAcpSessionFactory`): `TerminalExecutableResolver.Resolve` (Executable-Auflösung inkl. `.cmd`-Shim-Normalisierung, wiederverwendet) → Prozessstart mit umgeleitetem stdin/stdout/stderr → `AcpJsonRpcConnection` über den Streams → `initialize` (protocolVersion, clientCapabilities ohne `fs`/`terminal`/`auth.terminal`) → **bedingt** `authenticate` (nur wenn `authMethods` in der `initialize`-Antwort nicht leer ist; auf bestehende Devin-CLI-Anmeldung vertrauend, empirisch beim ersten echten Handshake verifizieren) → optionale `session/load`-Entscheidung → `session/new` (cwd, ggf. mcpServers leer) → `AcpSession` + `AcpSessionStartResult`.
6. `AcpTranscriptRecorder` wird an die Connection gehängt (alle Frames, beide Richtungen).
7. Handle-Registrierung: `CliProcessHandle` (`Session` = `ICliSession`, `ScmPromptSession` = `ScmAcpPromptSessionAdapter`, `OutputSink`-Pendant = Recorder); `Exited`/`Failed`-Verdrahtung → `HandleSessionEnded/Failed` → `CliProcessStatus` (`Started`/`Stopped`/`Error`) + `PersistFailureAsync`/`PersistExecutionFinishedAsync` unverändert.
8. `TaskDetailViewModel` emittiert `AcpSessionStarted(IAcpSession)`; `TaskDetailView` bindet `AcpSessionControl` (neues `AcpSessionViewModel`), `TerminalControl` bleibt verborgen.

Beteiligte Klassen/Komponenten: `DevelopmentProcessService`, `AiExecutionService`, `PluginSettingsService`, `IAiPlugin`/`CliAiPluginBase`/`DevinPlugin`, `AcpSessionSpec`, `IAcpSessionFactory`/`AcpSessionService`, `TerminalExecutableResolver`, `AcpJsonRpcConnection`, `AcpSession`, `AcpTranscriptRecorder`, `ScmAcpPromptSessionAdapter`, `CliProcessHandle`, `TaskDetailViewModel`, `TaskDetailView`, `AcpSessionViewModel`, `AcpSessionControl`.

### Prompt-Turn im ACP-Modus

1. Prompt-Quellen: ACP-Eingabezeile (`AcpSessionViewModel.SendPromptAsync`), Prompt-Templates (`TaskDetailViewModel.SelectPromptTemplateAsync` → `ICliSession.WritePromptAsync`), geplante Prompts (`PromptScheduleDispatchService.SendPromptAsync` → `GetCliSession` statt `GetTerminalSession`), SCM-Ereignisse (`ScmAcpPromptSessionAdapter.WritePromptAsync`).
2. `IAcpSession.WritePromptAsync`/`SendPromptAsync` → `AcpJsonRpcConnection.SendRequestAsync("session/prompt", …)` mit Text-Content-Block(s).
3. Während des Turns: `session/update`-Notifications → `AcpSession` mappt auf `AcpSessionEvent` (AgentMessageChunk, ThoughtChunk, ToolCall(+Update mit Status), Plan) → Event-Stream → `AcpSessionViewModel` (aktualisiert `ObservableCollection<AcpSessionEntry>`) → gerenderte Karten.
4. `RuntimeStatus`: Turn in flight → `Running`; `session/prompt`-Response mit `stopReason` (`end_turn`/`cancelled`/…) → Leerlauf → `WaitingForInput` (sofern Interaktion aussteht) bzw. idle-bereit.
5. `session/cancel` (Notification) bei Abbruch durch Anwender/Task-Stopp.

Beteiligte Klassen/Komponenten: `AcpSession`, `AcpJsonRpcConnection`, `AcpSessionEvent`/`AcpSessionEntry`, `AcpSessionViewModel`, `AcpSessionControl`, `TaskDetailViewModel`, `PromptScheduleDispatchService`, `ScmAcpPromptSessionAdapter`.

### Berechtigungs-/Interaktionsanfrage beantworten

1. Agent → Client: `session/request_permission` (JSON-RPC-Request mit Tool-Call-Kontext + `options[]`).
2. `AcpJsonRpcConnection` dispatcht eingehende Requests an `AcpSession`; daraus wird `AcpPendingInteraction`-Objekt → `InteractionRequested`-Event + Status `WaitingForInput` (`ScmPromptReadyStatus.Busy`/`Ready`-Abbildung am Adapter).
3. `AcpSessionViewModel` zeigt Pending-Interaktion als Inline-Karte mit Optionsbuttons.
4. Anwender klickt Option → `IAcpSession.RespondToInteractionAsync(requestId, optionId)` → JSON-RPC-Result `{"outcome": {"outcome": "selected", "optionId": …}}`.
5. Session-Ende/Abbruch mit offener Anfrage → `cancelled`-Outcome, Anfrage als nicht beantwortet geschlossen; keine stillschweigende Grant-Entscheidung.

Beteiligte Klassen/Komponenten: `AcpJsonRpcConnection`, `AcpSession`, `AcpPendingInteraction`, `AcpSessionViewModel`, `AcpSessionControl`, `ScmAcpPromptSessionAdapter`.

### SCM-Ereignis-Verarbeitung im ACP-Modus

1. `ScmEventOrchestrator` (Queue-/Lease-/Dispatch-Pfad unverändert) holt `cli.GetScmPromptSession(taskId)` → liefert `ScmAcpPromptSessionAdapter`.
2. `adapter.WritePromptAsync(attempt.Prompt, ct)` → Startvertrag/Bereitschaft prüfen (`ReadyStatus` = `Ready` bei idle nach `session/new`) → `IAcpSession.WritePromptAsync` → `session/prompt`. Zeilen ~433/~920 ändern sich nicht.
3. `WaitForInputReadyAsync` → `Ready` sobald `initialize`+`session/new` abgeschlossen und kein Turn in flight; `TrustPrompt` entfällt im ACP-Modus (Workspace-Trust wird vor dem Start via `ScmCliWorkspaceTrust` sichergestellt).
4. `CheckExchangeAccessAsync` → Zugriffsprobe: `ScmEventExchangeProtocol.BuildAccessProbePrompt`/`PrepareAccessProbeAsync`/`ReadAccessProbeAsync` unverändert; der Probe-Prompt wird per `session/prompt` statt Tasten-Simulation zugestellt; Datei-Polling identisch.
5. `CliRecognition` → aus `initialize`-Response (`agentInfo.name`/`version`) gegen `ScmCliPromptProfile.Devin`-Range (`v3000.x`) → `ScmCliRecognition` (`Supported`/`Unsupported`; `Unsupported` weiterhin per `ConfirmReady` manuell bestätigbar).
6. Antwortkanal unverändert: Agent schreibt `accepted.json`/`actions/`/`results/`/`complete.json` mit eigenen Werkzeugen; `ReconcileAttemptAsync`/`LinkReportedPullRequestAsync` unverändert.

Beteiligte Klassen/Komponenten: `ScmEventOrchestrator`, `ScmAcpPromptSessionAdapter`, `IAcpSession`, `ScmEventExchangeProtocol`, `ScmCliPromptProfile`, `ScmCliAccessEvaluator`, `ScmCliWorkspaceTrust`.

### ACP-Startfehler

1. `devin`-Executable nicht auffindbar/nicht ausführbar → `TerminalExecutableResolver`-Status `NotFound`/`NotExecutable` → `InvalidOperationException` mit `[Acp-Diagnose]`-Marker (analog `[Terminal-Diagnose]`) → `HandleSessionFailed` → Status `Error`, sichtbarer Fehlertext, keine „läuft"-Markierung.
2. Prozess startet, aber `initialize` scheitert/timeoutet (alte `devin`-Version ohne `acp` → Prozess-Exit oder stderr-Fehler; Versionsmismatch in `protocolVersion`) → `AcpSession.Failure` + `Failed`-Event → gleiche Fehlersichtbarkeit.
3. `Konsole` bleibt in den Einstellungen wählbar; Moduswechsel zurück auf `Konsole` + Neustart der Aufgabe läuft über den unveränderten Terminalpfad.

Beteiligte Klassen/Komponenten: `AcpSessionService`, `TerminalExecutableResolver`, `AcpSession`, `AiExecutionService.HandleSessionFailed`, `TaskDetailViewModel.CliStatusText`.

### Session-Ende/-Abbruch und Transkript

1. Aufgabenabschluss/Stopp: `StopCliAsync` → `IAcpSession.Dispose` → `session/cancel` (falls Turn aktiv) → stdin schließen → Prozessende abwarten → `CloseMainWindow`/`Kill`-Pfad unverändert.
2. Offene `request_permission` → `cancelled`-Response; offene Requests → Faulted.
3. `AcpTranscriptRecorder.Complete()` → `AcpTranscriptRecording`-Snapshot in `AiExecutionService`-Registry (`GetAcpTranscript(workItemId)`), budgetiert, überlebt das Handle.
4. Export: `CliAcpTranscriptExportService.ExportAcpTranscriptAsync` schreibt `.acptranscript` (JSONL) über Save-Dialog; `HasRecording`-Pendant steuert Button-Sichtbarkeit.

Beteiligte Klassen/Komponenten: `AcpSession`, `AcpTranscriptRecorder`, `AiExecutionService`, `CliAcpTranscriptExportService`, `TaskDetailViewModel`.

### UI-Neuanbindung an laufende ACP-Session

1. `TaskDetailViewModel`/`TaskDetailView` bekommt Datencontext bzw. `AcpSessionStarted` erneut (Reattach-Szenario).
2. `AcpSessionViewModel` enumeriert `IAcpSession.EventLog` (geordnete, budgetierte `AcpSessionEvent`s) → füllt Entry-Collection → abonniert Live-`SessionUpdate`/`InteractionRequested` danach; keine doppelten Einträge (Sequenz-Gate).
3. Offene Interaktion erscheint sofort als Pending-Karte.

Beteiligte Klassen/Komponenten: `IAcpSession`, `AcpSessionEvent`, `AcpSessionViewModel`, `AcpSessionControl`, `TaskDetailView`.

## Neue Klassen

| Klasse | Typ | Zweck |
|--------|-----|-------|
| `CliSessionMode` | Enum (`Softwareschmiede.Plugin.Contracts/Domain/Enums`) | `Konsole=0`, `Acp=1`; Parse-Default `Konsole` bei fehlendem/unbekanntem Wert. |
| `AcpSessionSpec` | Record/Value Object (`Softwareschmiede.Plugin.Contracts/Domain/ValueObjects`) | ACP-Startbeschreibung: `FileName`, `Arguments`, `WorkingDirectory`, `EnvironmentVariables`, `PluginName`, `OptionalParameters`. |
| `ICliSession` | Interface (`src/Softwareschmiede/Infrastructure/`, z. B. `Infrastructure/ICliSession.cs`) | Minimaler gemeinsamer Session-Vertrag: `Process`, `RuntimeStatus`, `ExitCode`, `Failure`, `WritePromptAsync`, `Exited`, `Failed`, `RuntimeStatusChanged`, `IDisposable`. |
| `IAcpSession` | Interface (`Infrastructure/Acp/`) | ACP-Vertrag: erbt `ICliSession`; zusätzlich `SessionId`, `AgentInfo`/`ProtocolVersion`, `EventLog` (`IReadOnlyList<AcpSessionEvent>`), `SendPromptAsync`, `CancelTurnAsync`, `RespondToInteractionAsync`, `PendingInteraction`, Events `SessionUpdate`, `InteractionRequested`. |
| `AcpSession` | Klasse (`Infrastructure/Acp/`) | `IAcpSession`-Implementierung über `AcpJsonRpcConnection`: Handshake-Ergebnis, Event-Mapping, Statusabbildung, Pending-Interaktionen, Exit/Failure, Ereignisprotokoll. |
| `AcpJsonRpcConnection` | Klasse (`Infrastructure/Acp/`) | NDJSON-Framing (eine kompakte JSON-Zeile pro Nachricht, Leerzeilen tolerant), Request-ID-Korrelation (`TaskCompletionSource`-Map), eingehender Request-/Notification-Dispatch, Fehlerobjekte, `stderr`-Nebenkanal-Erfassung. |
| `AcpProtocol`-DTOs | Datenmodellklassen (`Infrastructure/Acp/Protocol/`, intern) | `Initialize` Request/Result (`protocolVersion`, `clientCapabilities`, `agentInfo`, `agentCapabilities`, `authMethods`), `SessionNew`/`SessionLoad`, `SessionPrompt`(Content-Blöcke)/`stopReason`, `SessionUpdate` (discriminiert: `agent_message_chunk`, `agent_thought_chunk`, `user_message_chunk`, `tool_call`, `tool_call_update`, `plan`), `RequestPermission`(options), Outcome. |
| `AcpSessionEvent` | Datenmodellklasse | Normalisiertes Session-Ereignis (Art, Zeitstempel, Text/ToolCall/Plan-Payload) — Basis für Renderer, EventLog und Transkript. |
| `AcpPendingInteraction` | Datenmodellklasse | Ausstehende `session/request_permission`: Request-ID, Tool-Call-Kontext, `options[]`, Beantwortungszustand. |
| `IAcpSessionFactory` | Interface (`Infrastructure/Acp/`) | `StartAsync(workItemId, spec, transcriptSink?, healthCheck?, ct)` → `AcpSessionStartResult`. |
| `AcpSessionService` | Klasse (`Infrastructure/Acp/`), implementiert `IAcpSessionFactory` | Executable-Auflösung (über `TerminalExecutableResolver`), Prozessstart mit stdio-Umleitung, Handshake/`session/new`, Fehlerdiagnose `[Acp-Diagnose]`. |
| `AcpSessionStartResult` | Record | `Process`, `IAcpSession Session`. |
| `AcpTranscriptRecorder` | Klasse (`Infrastructure/Acp/`) | Budgetierter Mitschnitt der ACP-Frames/Ereignisse; `GetRecording()` → `AcpTranscriptRecording`; `Complete()`. |
| `AcpTranscriptRecording` / `AcpTranscriptEntry` | Datenmodellklassen | `WorkItemId`, `PluginName`, `StartUtc`/`EndUtc`, `IsComplete`, `Entries` (Zeitstempel, Richtung, Methode/Typ, Payload-JSON). |
| `ScmAcpPromptSessionAdapter` | Klasse (`Application/Services/`), implementiert `IScmPromptSessionAdapter` | SCM-Vertrag über `IAcpSession`: `ReadyStatus` aus Protokollzustand, `WritePromptAsync`→`session/prompt`, `CheckExchangeAccessAsync` über Probe-Prompt + `ScmEventExchangeProtocol`, `CliRecognition` aus `agentInfo`. |
| `AcpSessionViewModel` | ViewModel (`src/Softwareschmiede.App/ViewModels/`) | Entry-Collection aus EventLog+Live-Events, `PendingInteraction`, `PromptInput`/`SendPromptCommand`, `RespondToInteractionCommand`. |
| `AcpSessionEntry` | Datenmodellklasse (`App/ViewModels/`) | Gerendertes Element: AgentMessage, Thought, ToolCall(mit Status), Plan, PermissionRequest, Fehler/Notice. |
| `AcpSessionControl` | UserControl (`src/Softwareschmiede.App/Views/`) bzw. `Controls/` | Scrollbare Entry-Liste (Templates je Entry-Typ), Pending-Interaktions-Karte mit Optionsbuttons, Prompt-Eingabezeile. |
| `CliAcpTranscriptExportService` + `ICliAcpTranscriptExportService` | Klasse+Interface (`src/Softwareschmiede.App/Services/`) | `ExportAcpTranscriptAsync(workItemId, targetPath)` (JSONL), `HasRecording(workItemId)`. |
| `FakeAcpAgent` | Test-Double (`src/Softwareschmiede.Tests/Helpers/` bzw. TestSupport) | In-Process-ACP-Agent über Stream-Paare: skriptbare `session/update`-Sequenzen, `request_permission`, `stopReason`; für Unit-/Integrationstests. |
| `Softwareschmiede.AcpTestServer` | Konsolenprojekt (`src/Softwareschmiede.AcpTestServer/`, test-only, in slnx) | Eigenständiger deterministischer ACP-Server (`acp`-Argument → NDJSON-Loop auf stdio); Szenarien per Env-Var/Args steuerbar (Echo-Nachricht, Tool-Call, Plan, Permission-Request, sofortiger Exit/Fehler). Voraussetzung für E2E. |

## Änderungen an bestehenden Klassen

### `TerminalProviderCapabilities` (Enum)

- **Neue Werte:** `SupportsAcp = 4` — deklariert ACP-Fähigkeit eines CLI-Plugins.

### `IAiPlugin` (Interface)

- **Neue Methoden:** `GetAcpSessionSpecAsync(localRepoPath, parameters?, ct)` → `Task<AcpSessionSpec?>` — ACP-Startspec; Default-Interface-Implementierung oder Basisklassen-Default `null` (keine ACP-Fähigkeit).

### `CliAiPluginBase` (abstrakte Klasse)

- **Neue Methoden:** `virtual GetAcpSessionSpecAsync` (Default `null`); ggf. `protected virtual BuildAcpSessionSpec`-Helfer analog `BuildTerminalStartSpec` (mappt Executable/Arguments/WorkingDirectory/Env auf `AcpSessionSpec`, wirft bei leerem `FileName`).

### `DevinPlugin` (sealed)

- **Geänderte Member:** `TerminalCapabilities` → `RequiresPty | SupportsPty | SupportsAcp`.
- **Neue Methoden:** `GetAcpSessionSpecAsync` — Spec: `GetDevinCommand()` + Argumente `acp` (+ `AppendCommandLineParameters`), `WorkingDirectory` = Repo-Pfad, Env aus Spec-Aufbau.
- **Geänderte Methoden:** `GetSettingGroups()` — neue Einstellungsgruppe (z. B. „Session") mit `PluginSettingField(Key="SessionMode", Label="Session-Modus", FieldType=Enum, EnumOptions=["Konsole","ACP"], DefaultValue="Konsole", Description=…wirkt beim nächsten CLI-Start)`.
- **Hinweis:** `PromptSubmitDelay`/`RepeatCount`/`RepeatInterval` bleiben (nur PTY-Pfad), `SupportsSessionContinuation()=true` bleibt.

### `ITerminalSession` (Interface)

- **Geändert:** erbt neu `ICliSession`; alle gemeinsamen Member (`Process`, `RuntimeStatus`, `ExitCode`, `Failure`, `WritePromptAsync`, `Exited`, `Failed`, `RuntimeStatusChanged`) ziehen in `ICliSession` um — `ITerminalSession` behält terminal-spezifische Member (`Buffer`, `Resize`, `InputStream`, `OutputStream`, `WriteInputAsync`, `RebuildBufferFromReplay`, `OutputChunk`, `BufferChanged`, `MarkInputActivity`/`MarkOutputActivity`, `DrainOutputAsync`, `IsPseudoTerminal`, `SupportsResize`).

### `CliRuntimeStatus` / `CliRuntimeStatusChangedEventArgs` (Enum / EventArgs)

- **Geändert:** aus `PseudoConsoleSession.cs` in eigene Dateien verschieben (z. B. `Infrastructure/CliRuntimeStatus.cs`), damit `ICliSession` sie ohne Terminal-Abhängigkeit referenziert.

### `IScmPromptSessionAdapter` (Interface)

- **Geänderte Member:** `Session` — Typ `ITerminalSession` → `ICliSession`. Alle externen Konsumenten, die terminal-spezifische Member nutzen (`Session.Buffer`), müssen auf `ITerminalSession` casten (Fundstellen bei Implementierung suchen; voraussichtlich `ScmPromptSessionAdapter` intern, ggf. `ScmE2ERuntimeControl`).

### `ScmPromptSessionAdapter` (Klasse)

- **Geänderte Member:** `Session`-Property implementiert Interface als `ICliSession` (intern weiter `ITerminalSession` führen — Konstruktor-Signatur bleibt); Screen-Scraping-Logik (`RefreshScreen`, `Session.Buffer`) bleibt Konsolen-Modus.

### `CliProcessHandle` (in `AiExecutionService.cs`)

- **Geänderte Member:** `Session` — `ITerminalSession?` → `ICliSession?`; `ScmPromptSession` — `ScmPromptSessionAdapter?` → `IScmPromptSessionAdapter?`; `OutputSink` bleibt (ACP nutzt Recorder, ggf. eigenes Transcript-Feld — siehe AiExecutionService).

### `AiExecutionService` (Singleton)

- **Neue Methoden:** `GetCliSession(workItemId)` → `ICliSession?` (neue zentrale Session-Nachschlagestelle); `GetAcpSession(workItemId)` → `IAcpSession?`; `GetAcpTranscript(workItemId)` → `AcpTranscriptRecording?` (Registry analog `_recordings`, inkl. `MaxRecordingCount`-Begrenzung).
- **Geänderte Methoden:**
  - `GetTerminalSession` → liefert `handle.Session as ITerminalSession` (Konsolen-Modus; ACP → `null`).
  - `StartTerminalSessionAsync` → Modusauflösung (`PluginSettingsService` → `CliSessionMode`, Capability-Prüfung `SupportsAcp`) und Verzweigung: ACP → `plugin.GetAcpSessionSpecAsync` → `WithScmAgentEnvironmentAsync` (auf `AcpSessionSpec` anpassen/überladen) → Trust/Capture unverändert → `AcpTranscriptRecorder` → `_acpSessionFactory.StartAsync` → `ScmAcpPromptSessionAdapter` am Handle → Events wie gehabt.
  - `GetLiveRunStatus` → `GetCliSession(...)?.RuntimeStatus…` (statt `GetTerminalSession`).
  - `HandleSessionEnded/Failed/ExitedCore` → arbeitet auf `ICliSession` (`ExitCode`/`Failure`/Events unverändert benannt).
- **Neue Felder:** `IAcpSessionFactory`-Dependency (DI), `_acpTranscripts`-Registry (analog `_recordings`).

### `DevelopmentProcessService`

- **Geänderte Methoden:** Revival-Prüfung (`current.ExitCode is null && current.Failure is null && !HasExited`) liest über `ICliSession` — unveränderte Logik, nur Typ; `StartProcessAsync`/`RestartCliCoordinatedAsync` bleiben Einstiegspunkt.

### `PromptScheduleDispatchService`

- **Geänderte Methoden:** `SendPromptAsync` (Zeilen ~421–458) → `GetCliSession` statt `GetTerminalSession` → `WritePromptAsync` (ACP: `session/prompt`, Konsole: Tasten-Submit).

### `ScmEventOrchestrator`

- **Geänderte Methoden:** keine fachliche Änderung — `adapter.WritePromptAsync` bleibt; lediglich Fundstellen mit `adapter.Session`-Terminal-Membern ggf. casten. `DeliveryStabilityPeriod`/`ReadySinceUtc`-Mechanik unverändert (ACP-Adapter liefert `ReadyStatus`/`ReadySinceUtc` gleichwertig).

### `CliAiPluginBase`-Verbraucher in `PluginSettingsService` / `SettingsViewModel` / `PluginSettingEntry` / `PluginSettingFieldTemplateSelector`

- Keine Änderung nötig — `Enum`-Feld bereits vollständig unterstützt (nur Aufnahme neuer Gruppe über `GetSettingGroups`).

### `TaskDetailViewModel`

- **Neue Member:** `AcpSessionStarted` (`event Action<IAcpSession>`); `CurrentAcpSession`/`IsAcpSessionActive` (`bool`); `AcpSessionViewModel`-Erzeugung/-Freigabe; ACP-Transkript-Export-Command (`ExportAcpTranscriptAsync`, sichtbar im ACP-Modus); Konstruktor-Dependency `ICliAcpTranscriptExportService` (Default-Param analog `ICliRawExportService`/`ICliReplayExportService`).
- **Festlegung Export-Buttons im ACP-Modus:** `.raw`- und `.clireplay`-Export werden im ACP-Modus ausgeblendet bzw. deaktiviert (kein Rohbyte-/Replay-Mitschnitt vorhanden — `CliOutputLogWriter`-/`CliOutputRecorder`-Pendant für `LogEntryType.CliOutput`-Einträge aus ACP-Events wird nicht gebaut); sichtbar ist ausschließlich der `.acptranscript`-Export (an `HasRecording` gekoppelt). Im Konsolen-Modus bleiben `.raw`/`.clireplay` unverändert; der `.acptranscript`-Button ist dort nicht sichtbar.
- **Geänderte Methoden:** `AttachCliStatusSession(session)` — Parameter `ITerminalSession` → `ICliSession`; `SelectPromptTemplateAsync` — `WritePromptAsync` über `ICliSession`; `GetTerminalSession()` bleibt (Konsolen); `CliStatusText` — `EingeschraenkterModeNotice`-Anhang nur wenn `is ITerminalSession { IsPseudoTerminal: false }`; Session-Start-Verdrahtung emittiert je nach Typ `TerminalSessionStarted` oder `AcpSessionStarted`; `StopCliAsync`/`RestartCliAsync` unverändert (Prozess-Stopp modusunabhängig).

### `TaskDetailView` (`TaskDetailView.xaml` + `.xaml.cs`)

- **Neu:** `AcpSessionControl` im CLI-Panel-Bereich neben `TerminalControl` (Sichtbarkeit modusgesteuert, `x:Name="AcpSessionPanel"`, `AutomationProperties` für E2E); `OnDataContextChanged` abonniert zusätzlich `AcpSessionStarted`/`CliStopped`; `SetAcpSession` erzeugt/bindet `AcpSessionViewModel`.
- **Unverändert:** `TerminalControl`-Bindung für Konsolen-Modus.

### `CliRuntimeStatusExtensions` / `WorkItemRunStatus`

- Unverändert — `ToWorkItemRunStatus` arbeitet weiter auf `CliRuntimeStatus` (jetzt über `ICliSession.RuntimeStatus` gespeist).

### DI-Registrierung (App-Startup, z. B. `App.xaml.cs`/Service-Registrierung)

- `IAcpSessionFactory` → `AcpSessionService`; `ICliAcpTranscriptExportService` → `CliAcpTranscriptExportService`; ggf. `AcpSessionViewModel`-Factory.

## Datenbankmigrationen

Keine. Die Moduswahl wird über `PluginSettingsService`/`ICredentialStore` persistiert (Schlüssel `Softwareschmiede.Devin.SessionMode`); weder `PluginKonfigurationen` noch `AppEinstellungen` benötigen Schemaänderungen.

## Validierungsregeln

Externe Schnittstellen (Werkzeuge, APIs) validieren nur Syntax und Pflichtfelder; semantische Wertebereichsprüfungen (Vorzeichen, Enum-Vollständigkeit, Null-Semantik) bleiben in der Domain bzw. im Service. Der Plan darf an der Schnittstelle keine Regel vorsehen, die den Wertebereich enger zieht als der Domain-Vertrag.

| Feld / Objekt | Regel | Fehlerfall |
|---------------|-------|------------|
| `PluginSettingField` `SessionMode` | `Enum`-Wert muss in `EnumOptions` liegen (bereits durch `ValidateRequiredFieldsForSettings` abgedeckt). | Ungültiger Wert → Validierungsfehler im Settings-Dialog, kein Speichern. |
| Persistierter Modus-Wert | Fehlend/leer/unbekannt → `CliSessionMode.Konsole` (Parse-Default). | — (kein Fehler, sicherer Fallback) |
| `AcpSessionSpec.FileName` | Nicht leer (wie `BuildTerminalStartSpec`: `ArgumentException`). | Leer → Exception vor Prozessstart. |
| `initialize`-Handshake | Antwort-`protocolVersion` muss client-seitig unterstützt sein (v1); Timeout/Fehler/Exit des Prozesses. | Mismatch/Timeout → `AcpSession.Failure` + sichtbarer `[Acp-Diagnose]`-Fehler, Session nicht „läuft". |
| `session/prompt`-Payload | Prompt-Text nicht leer; Session muss bereit (`session/new` abgeschlossen, kein Turn in flight — Adapter-Gate `ReadyStatus`). | Bereitschaft nicht gegeben → `WritePromptAsync` verweigert mit Grund (Adapter-Vertrag). |
| `session/request_permission`-Response | `optionId` muss aus den mitgelieferten `options` stammen; sonst `cancelled`. | Ungültige Option → `cancelled`-Outcome statt stiller Grant. |
| Eingehende JSON-RPC-Frames | Leerzeilen ignorieren; nicht-parsebare Zeile → Diagnose-Log + ggf. `Failed` bei Protokollbruch; unbekannte eingehende Methoden → JSON-RPC-`MethodNotFound`-Error (statt Hängen). | Protokollbruch → `Failed`-Event mit Grund. |

## Konfigurationsänderungen

| Eintrag | Typ | Standardwert | Zweck |
|---------|-----|--------------|-------|
| `Softwareschmiede.Devin.SessionMode` | Credential-Store-Schlüssel über `PluginSettingsService` (Plugin-Einstellungsfeld `Enum`) | `Konsole` | Session-Modus des Devin-Plugins (`Konsole`/`ACP`); wirkt beim nächsten CLI-Start. |

Keine neuen `appsettings`-Einträge, keine neuen `AppEinstellungen`-Keys, keine EF-Migrationen. (Transkript-Budget als Konstante in `AcpTranscriptRecorder`, analog Recorder-Defaults; keine Konfiguration gefordert.)

## Seiteneffekte und Risiken

- **Interface-Ripple `ICliSession`:** `IScmPromptSessionAdapter.Session`, `CliProcessHandle.Session`, `ITerminalSession`-Erbe — alle Konsumenten mit terminal-spezifischen Zugriffen (`.Buffer`, `.Resize`, `.InputStream`) müssen casten; betrifft `ScmPromptSessionAdapter` intern, ggf. `ScmE2ERuntimeControl`, Test-Fakes und `ScmDispatchFixture`. Kompilierfehler zeigen alle Stellen zuverlässig an.
- **`ITerminalSession`-Member-Umzug in `ICliSession`:** rein strukturell (keine Semantikänderung); Risiko nur bei externen Implementierern — alle `ITerminalSession`-Implementierungen liegen im Repo (`PseudoConsoleSession`, `ScmCoordinatedTerminalSession`, `TerminalReplaySession`, Test-Doubles).
- **`CliRuntimeStatus`-Verschiebung:** Enum zieht aus `PseudoConsoleSession.cs` um — Namespace bleibt `Softwareschmiede.Infrastructure…`; Using-Anpassungen möglich.
- **Konsolen-Modus bleibt Default:** fehlende Modus-Persistenz → `Konsole`; `SupportsAcp` nur bei Devin gesetzt → alle anderen Plugins unverändert. Fehlkonfiguration `ACP` ohne Capability → sicherer Fallback statt Crash (siehe Validierung).
- **`TerminalCapabilities`-Flag:** zusätzliches Bit `SupportsAcp=4` beeinflusst PTY-Backend-Entscheidung nicht (`SupportsPty`/`RequiresPty`-Masken unverändert).
- **SCM-Dispatch-Timing:** `ReadyStatus` im ACP-Modus ist sofort `Ready` nach `session/new` — `DeliveryStabilityPeriod` (10 s über `ReadySinceUtc`) bleibt wirksam und glättet frühe Zustellung.
- **stdout-Kanal-Reinheit:** `devin acp` darf auf stdout ausschließlich NDJSON schreiben; stderr wird als Diagnose-Nebenkanal erfasst (Log/Marker), Fremdausgaben auf stdout → Protokollbruch-`Failed` (defensiv behandelt).
- **E2E-Abhängigkeit:** der FlaUI-Nachweis hängt am neuen `Softwareschmiede.AcpTestServer` — ohne ihn ist der ACP-Benutzerfluss nicht E2E-testbar (steht daher früh in der Umsetzungsreihenfolge).
- **Bekannter Bestandsfehler:** `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` (Baseline-Timeout, dokumentiert in `inventory/tests.md`) — nicht durch dieses Issue verursacht; bei Vergleichen berücksichtigen.
- **ConPTY-Sandbox-Limitation:** unverändert `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` bei allen `dotnet test`-Läufen in dieser Sandbox (inline pro Aufruf); ACP-Tests sind davon unabhängig, da kein ConPTY im Pfad.

## Umsetzungsreihenfolge

1. **Vertragserweiterung Plugin-Contracts**
   - Voraussetzungen: Keine.
   - Beschreibung: `TerminalProviderCapabilities.SupportsAcp=4`; `CliSessionMode`-Enum; `AcpSessionSpec`-Record; `IAiPlugin.GetAcpSessionSpecAsync` + `CliAiPluginBase`-Default (`null`) bzw. `BuildAcpSessionSpec`-Helfer.

2. **`ICliSession`-Supertyp einführen und bestehende Typisierung umstellen**
   - Voraussetzungen: Keine (unabhängig von Schritt 1, sinnvoll parallel/früh).
   - Beschreibung: `ICliSession` anlegen; `CliRuntimeStatus`/`CliRuntimeStatusChangedEventArgs` in eigene Dateien verschieben; `ITerminalSession : ICliSession`; `IScmPromptSessionAdapter.Session` und `CliProcessHandle.Session`/`ScmPromptSession` umtypisieren; `ScmPromptSessionAdapter` intern auf `ITerminalSession` casten; `AiExecutionService.GetCliSession` neu, `GetTerminalSession` filtert; `PromptScheduleDispatchService`, `DevelopmentProcessService`, `TaskDetailViewModel.AttachCliStatusSession` auf `ICliSession` umstellen; alle Kompilierstellen nachziehen.

3. **`AcpJsonRpcConnection` + Protokoll-DTOs**
   - Voraussetzungen: Keine (System.Text.Json ist im Projekt Standard).
   - Beschreibung: NDJSON-Framing, Request-Korrelation, eingehender Dispatch, Error-Objekte, stderr-Nebenkanal; DTOs für `initialize`, `authenticate` (Request/Result + `authMethodId`), `session/new`, `session/load`, `session/prompt`, `session/update` (message_chunks/tool_call/plan), `session/request_permission`, `session/cancel`.

4. **`AcpTranscriptRecorder` + `AcpTranscriptRecording`**
   - Voraussetzungen: Schritt 3 (zeichnet Connection-Frames auf).
   - Beschreibung: Budgetierte Ereignis-/Frame-Liste, `GetRecording()`, `Complete()`.

5. **`IAcpSession`/`AcpSession` + `IAcpSessionFactory`/`AcpSessionService`**
   - Voraussetzungen: Schritte 1–4 (`AcpSessionSpec`, `ICliSession`, Connection, Recorder); `TerminalExecutableResolver` ist vorhanden (gleiche Assembly, `internal` — ggf. Sichtbarkeit prüfen).
   - Beschreibung: Prozessstart mit stdio-Umleitung, `initialize`-Handshake inkl. Versions-Check und `[Acp-Diagnose]`-Fehlerfällen, **bedingter `authenticate`-Aufruf** (nur wenn die `initialize`-Antwort ein nicht-leeres `authMethods` enthält — erste Methode aus der Liste, auf bestehende CLI-Anmeldung vertrauend; bei leerem `authMethods` entfällt der Schritt, vgl. Offener Punkt 1), `session/new` (bzw. `session/load` bei Capability+ID), `session/update`-Mapping auf `AcpSessionEvent`, `request_permission`-Objekt + `RespondToInteractionAsync`, `session/cancel`, `RuntimeStatus`-/`Ready`-Abbildung, Exit/Failed, EventLog für Reattach; `WritePromptAsync` (ICliSession) → `session/prompt`.

6. **Devin-Plugin: Modus-Feld + ACP-Spec + Capability**
   - Voraussetzungen: Schritt 1.
   - Beschreibung: `SupportsAcp` in `TerminalCapabilities`, `GetAcpSessionSpecAsync` (`devin acp`-Spec), `GetSettingGroups()` um `SessionMode`-Enum-Feld (Default `Konsole`) erweitern.

7. **`ScmAcpPromptSessionAdapter`**
   - Voraussetzungen: Schritte 2, 5; `ScmEventExchangeProtocol`-Probe-Methoden vorhanden.
   - Beschreibung: `IScmPromptSessionAdapter` über `IAcpSession` — Bereitschaft aus Protokollzustand, `WritePromptAsync`→`session/prompt`, `CheckExchangeAccessAsync` mit bestehender Dateiprobe, `CliRecognition` aus `agentInfo` gegen `ScmCliPromptProfile.Devin`.

8. **Startpfad-Verzweigung in `AiExecutionService` (+DI)**
   - Voraussetzungen: Schritte 5–7; `PluginSettingsService` injizierbar (bereits Service).
   - Beschreibung: Modusauflösung aus Credential Store, ACP-Startstrecke inkl. `WithScmAgentEnvironmentAsync`-Überladung für `AcpSessionSpec`, Recorder-Anbindung, Handle-Registrierung, `_acpTranscripts`-Registry + `GetAcpTranscript`; `IAcpSessionFactory` in DI registrieren.

9. **App: `AcpSessionViewModel`, `AcpSessionControl`, `TaskDetailView(Model)`-Wiring, Export**
   - Voraussetzungen: Schritte 5, 8.
   - Beschreibung: ViewModel (EventLog-Hydration + Live-Bindung, Pending-Interaktion, Prompt-Eingabe), Control mit Entry-Templates + Permission-Karte + Eingabezeile, `TaskDetailView.xaml(.cs)` modusabhängige Anzeige, `AcpSessionStarted`-Event, `CliAcpTranscriptExportService` + Export-Command + `HasRecording`-Sichtbarkeit; DI-Registrierung des Export-Service.

10. **Test-Infrastruktur: `FakeAcpAgent` + `Softwareschmiede.AcpTestServer`**
    - Voraussetzungen: Schritte 3, 5 (Protocol-DTOs/Verhalten festgelegt).
    - Beschreibung: In-Process-Double für Unit/Integration; eigenständige Testserver-Exe (in `Softwareschmiede.slnx` aufnehmen) mit skriptbaren Szenarien; `AiPluginMockExtensions.SetupAcpSpec`; ggf. `ScmDispatchFixture`-Acp-Profil (`ScmAcpProfile`-Pendant) für Orchestrator-Tests.

11. **Unit-/Integrationstests**
    - Voraussetzungen: Schritte 1–10.
    - Beschreibung: siehe Tests-Abschnitt; `dotnet test` nur synchron/foreground, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` inline.

12. **E2E-Test(s) FlaUI**
    - Voraussetzungen: Schritte 9, 10 (UI + Testserver); `WpfTestBase`-Infrastruktur vorhanden.
    - Beschreibung: konsolidierter Test `E2E_AcpSessionMode` (siehe E2E-Abschnitt); Kategorie `OsInterface`.

13. **Full Build + alle Test-Lanes (Regression)**
    - Voraussetzungen: Schritte 1–12.
    - Beschreibung: `dotnet build Softwareschmiede.slnx`, dann `Softwareschmiede.Tests` (`Category!=OsInterface` + `Category=OsInterface`), `Softwareschmiede.IntegrationTests` (beide Lanes), `Softwareschmiede.StatusServer.Tests` — jeweils synchron, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`; Vergleich gegen Baseline (3680 bestanden, 1 dokumentierter Bestandsfehler); `dotnet format Softwareschmiede.slnx --verify-no-changes` lokal prüfen (pre-push-Hook-Pendant).

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `SendRequestAsync_Roundtrip_MatchesResponseById` / `ReceiveLoop_MultipleMessagesPerChunk` / `PartialLineAcrossReads` / `BlankLinesSkipped` / `MalformedLine_Diagnosed` / `IncomingRequest_DispatchedAndAnswered` / `UnknownIncomingMethod_MethodNotFound` | `AcpJsonRpcConnectionTests` | NDJSON-Framing, Korrelation, eingehender Dispatch, Fehlerpfade über gekoppelte In-Memory-Streams. |
| `StartAsync_ExecutesInitializeAndSessionNew` / `StartAsync_UsesSessionLoad_WhenCapabilityAndSessionIdPresent` / `StartAsync_FallsBackToSessionNew_WithoutLoadCapability` / `StartAsync_FallsBackToSessionNew_WithoutSessionId` / `Initialize_WithAuthMethods_PerformsAuthenticate` / `Initialize_ProtocolMismatch_FailsWithDiagnostics` / `ExecutableNotFound_ThrowsWithAcpMarker` / `ProcessExitsDuringHandshake_Failed` / `StderrCapturedAsDiagnostics` | `AcpSessionServiceTests` | Startpfad, Preflight-/Resolver-Fehler, Handshake-Versionierung, bedingter `authenticate`-Pfad, capability-/ID-bedingte `session/load`- vs. `session/new`-Verzweigung (FakeAcpAgent/Streams). |
| `PromptTurn_UpdateNotificationsMapToEvents` / `ToolCallUpdate_TransitionsStatus` / `PlanUpdate_Recorded` / `RequestPermission_PendingThenResponded` / `SessionEnd_PendingPermission_RespondsCancelled` / `Cancel_SendsSessionCancel` / `StopReason_EndTurn_SetsReady` / `ProcessExit_RaisesExited` / `EventLog_ReplaysForReattach` | `AcpSessionTests` | `session/update`-Mapping, Permission-Lebenszyklus inkl. `cancelled`-Response auf ausstehende eingehende `request_permission` bei Session-Ende/-Abbruch (nicht nur Turn-Cancel-Notification), Statusabbildung (`Running`/`WaitingForInput`/`Inactive`), Ereignisprotokoll. |
| `ReadyStatus_ReadyAfterSessionNew` / `BusyDuringPromptTurn` / `WritePromptAsync_SendsSessionPrompt` / `WritePromptAsync_NotReady_Refused` / `CheckExchangeAccessAsync_UsesProbeViaPrompt` / `CliRecognition_FromAgentInfo_DevinRange` | `ScmAcpPromptSessionAdapterTests` | SCM-Vertrag im ACP-Modus inkl. Kanalprobe und Erkennung. |
| `GetSettingGroups_DeclaresSessionModeEnumWithKonsoleDefault` / `TerminalCapabilities_IncludesSupportsAcp` / `GetAcpSessionSpecAsync_BuildsDevinAcpSpec` / `GetAcpSessionSpecAsync_AppendsCommandLineParameters` | `DevinPluginTests` (Erweiterung) | Feld-Deklaration, Capability, Spec-Mapping. |
| `GetAcpSessionSpecAsync_Default_ReturnsNull` | `CliAiPluginBaseTests` (Erweiterung) | Basisklassen-Default ohne ACP. |
| `StartTerminalSessionAsync_AcpMode_UsesAcpFactory` / `MissingMode_DefaultsToKonsole` / `AcpMode_WithoutSupportsAcp_FallsBack` / `AcpStartFailure_SetsErrorVisibleNotRunning` / `GetCliSession_AcpMode_ReturnsSession` / `GetAcpTranscript_SurvivesSessionEnd` | `AiExecutionServiceTests` (Erweiterung) | Modusauflösung, Verzweigung, Fehlersichtbarkeit, Registry. |
| `SetAndGet_SessionMode_Roundtrips` | `PluginSettingsServiceIntegrationTests` (Erweiterung) | Persistenz der Moduswahl (Credential-Store-Roundtrip). |
| `SessionUpdate_PopulatesEntries` / `PendingInteraction_RenderedThenAnswered` / `Reattach_HydratesFromEventLog` / `SendPrompt_EnqueuesSessionPrompt` | `AcpSessionViewModelTests` | ViewModel-Mapping, Pending-Karte, Reattach-Hydration. |
| `OnFrame_AppendsBoundedEntries` / `BudgetExceeded_KeepsIntactPrefix` / `GetRecording_IndependentSnapshot` | `AcpTranscriptRecorderTests` | Mitschnitt analog `CliOutputRecorderTests`. |
| `ExportAcpTranscript_WritesJsonl` / `HasRecording_ReflectsRegistry` | `CliAcpTranscriptExportServiceTests` | Export-Service. |
| `AcpSessionStarted_RaisedInAcpMode` / `CliStatusText_ReflectsAcpRuntimeStatus` | `TaskDetailViewModelTests` (Erweiterung) | ViewModel-Verdrahtung. |
| `ScmEvent_DevinAcp_DeliversPromptViaSession` / `ScmEvent_DevinAcp_ExchangeAccessProbe` | `ScmEventDispatchTests` (Erweiterung, via `ScmDispatchFixture`-ACP-Profil) | SCM-Zustellung über ACP-Adapter ohne echten Prozess. |
| `FakeAcpAgent` | `Softwareschmiede.Tests/Helpers/` | Stream-Double: skriptbare Updates, Permissions, stopReasons. |
| `Softwareschmiede.AcpTestServer` | eigenes Projekt | Standalone-Exe; Szenarien: Standard-Turn, Tool-Call, Plan, Permission, sofortiger Fehler/Exit. |

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `ScmPromptSessionAdapter*` / `ScmPromptSessionAdapterReadySignalTests` | `IScmPromptSessionAdapter.Session`-Typ `ITerminalSession` → `ICliSession` (Property-Typwechsel; Verhalten unverändert). |
| `ScmDispatchFixture` (`Helpers/ScmDispatchFixture.cs`) | falls `.Session`-Zugriff oder Adapter-Fake typisiert — kompilergetrieben nachziehen. |
| `AiExecutionServiceTests*` | `CliProcessHandle.Session`-Typwechsel; `GetTerminalSession`-Semantik (nur Konsolen-Modus) explizit prüfen. |
| `TaskDetailViewModelTests*` | `AttachCliStatusSession`-Signatur; neue Konstruktor-Dependency `ICliAcpTranscriptExportService` (Default-Param → ggf. Fabrik-Update `TaskDetailViewModelTestFactory`). |
| `AiPluginMockExtensions` / Moq-basierte `IAiPlugin`-Setups | neues Interface-Mitglied `GetAcpSessionSpecAsync`; `SetupAcpSpec`-Helper ergänzen. Manuelle `IAiPlugin`-Fakes (falls vorhanden) kompilergetrieben fixen. |
| `CliAiPluginBaseTests` | neue Member/Defaults testbar machen (TestPlugin-Ableitung bekommt Default). |
| `TaskDetailViewModelTests_ScheduledPrompt` / `PromptScheduleDispatchService`-Aufrufer-Tests (z. B. `ScmTaskCompletionMonitoringServiceTests.Monitor_MergedPullRequest_CancelsScheduledPromptOnComplete`) | `SendPromptAsync` nutzt `GetCliSession` statt `GetTerminalSession` — semantikneutral für Konsolen-Sessions, aber Signatur-/Mock-Umstellung; kompilergetrieben verifizieren und ggf. Setups auf `GetCliSession` umhängen. |
| `ScmE2ERuntimeControl` (App-Test-Hook, `src/Softwareschmiede.App/Services/Testing/`) | Mögliche `ITerminalSession`-Cast-Stelle nach `ICliSession`-Umstellung (`IScmPromptSessionAdapter.Session`); E2E-Startpfad des Hooks ggf. um ACP-Szenario-Parameter erweitern, falls der `AcpTestServer` darüber angesteuert wird — kompilergetrieben entscheiden. |
| `E2E_Settings*` / `SettingsViewModelTests` | keine fachliche Änderung erwartet — neue Devin-Gruppe erscheint zusätzlich; Assertions, die exakte Gruppenanzahl prüfen (falls vorhanden), anpassen. |

### E2E-Tests (primärer Funktionsnachweis)

| Priorität | Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium | Warum E2E nötig ist |
|-----------|----------|------------------------|-------------------------------|-------------------|
| Pflicht | Modus-Wechsel + kompletter ACP-Aufgabenfluss: Settings öffnen → Devin-Plugin → `ExecutablePath` auf `AcpTestServer` setzen (oder via Test-Store seeden) → `Session-Modus`-ComboBox auf `ACP` → speichern → Aufgabe anlegen/starten → ACP-Panel sichtbar (statt `TerminalConsole`), Agent-Nachricht + Tool-Call mit Status + Plan gerendert → Text in die Prompt-Eingabezeile des `AcpSessionControl` eingeben → Senden → `session/prompt` ausgelöst, Antwort-Eintrag erscheint → Permission-Karte erscheint → Option klicken → Turn endet → **UI-Neuanbindung:** von der Aufgabe weg- und zurücknavigieren (bzw. View-Neuaufbau bei laufender Session, Parität zu `ConPty_SessionReattach_NoDoubleoutput_E2E`) → vollständiger bisheriger Verlauf + ggf. offene Interaktions-Karte ohne Duplikate sichtbar → Transkript-Export produziert JSONL; `.raw`/`.clireplay`-Export im ACP-Modus nicht sichtbar/deaktiviert | `src/Softwareschmiede.Tests/E2E/E2E_AcpSessionMode.cs` — **eine** konsolidierte FlaUI-Testmethode (CLAUDE.md: minimale Methodenzahl, volle Abdeckung auf einer App-Instanz) | „Moduswahl gespeichert + wirkt beim nächsten Start"; „`devin acp` startet, Prompt per Protokoll, strukturierte Darstellung"; „Rückfrage als beantwortbares Protokoll-Objekt"; Akzeptanzszenario 6 (UI-Neuanbindung an laufende Session) | Echter Benutzerfluss (UI-Bindung, Prozessstart, Protokoll, Rendering, Interaktion, Reattach-Hydration) — Unit/Integration können FlaUI-Bindung und den echten Subprozess-Handshake nicht absichern. |
| Pflicht | ACP-Startfehler sichtbar: `ExecutablePath` zeigt auf nicht-existentes Target bzw. Testserver mit „Handshake-Fehler"-Szenario → Aufgabe starten → Fehler eindeutig in Aufgabenansicht, Aufgabe nicht „läuft"; zurück auf `Konsole` → Start bleibt möglich | in `E2E_AcpSessionMode` als zweite konsolidierte Methode oder in dieselbe Klasse integriert | „ACP-Startfehler eindeutig sichtbar, Konsole bleibt nutzbar — kein stiller Zustandsverlust" | Fehlersichtbarkeit ist eine UI-Wirkung; nur E2E belegt sie vom Nutzerstandpunkt. |
| Optional | Geometrische Assertion: Permission-Karte und Entry-Liste liegen vollständig innerhalb der ACP-Panel-Grenzen (BoundingBox-Vergleich) | Teil der Pflicht-Methode in `E2E_AcpSessionMode` | Layout-Überlauf CI-erzwungen | Panels/Karten sind neue UI-Fläche — geometrische Assertion laut Plan-Richtlinie. |

Welche bestehenden E2E-Tests müssen angepasst werden?

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `E2E_AutoStartCli` / `E2E_CliPanelVisibility` / `E2E_ConPty*` | Keine Anpassung erwartet — Konsolen-Modus ist Default und unverändert; lediglich bei CI-Regression beobachten. |

Sonst: keine bestehenden E2E-Tests fachlich betroffen (Konsole bleibt Default-Pfad aller bisherigen E2E-Szenarien).

## Akzeptanzszenarien

| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
|---|----------|----------|------------------|----------|-------------------|----------|
| 1 | Happy Path: ACP-Aufgabenlauf | Anwender stellt Devin-Modus auf `ACP` und startet Aufgabe | Session-Modus war `Konsole`/nicht gesetzt; `devin`-Executable zeigt auf ACP-fähige CLI (bzw. Testserver); keine laufende Session | Settings → Combo `ACP` → Speichern (Credential Store) → Aufgabenstart → `GetAcpSessionSpecAsync` → Prozessstart `devin acp` → `initialize` → `session/new` → Prompt per `session/prompt` → `session/update`-Stream → strukturierte Einträge | ACP-Panel zeigt Nachrichten-Chunks, Tool-Calls mit Status, Plan; `CliStatusText` läuft/idle; kein `TerminalControl`-Inhalt | E2E `E2E_AcpSessionMode` (Pflicht) + Unit-Kette |
| 2 | Berechtigungsanfrage beantworten | Agent sendet `session/request_permission` | ACP-Session läuft, Turn aktiv | Request → `AcpPendingInteraction` → `WaitingForInput` → Karte mit Optionen → Klick `allow_once` → JSON-RPC-Result → Tool-Call läuft weiter → `stopReason` | Inline-Karte mit Optionen; nach Antwort Turn-Fortsetzung; Status zurück auf `Running`→idle | E2E (Pflicht-Methode) + `AcpSessionTests`/`AcpSessionViewModelTests` |
| 3 | Modus-Persistenz / Wirkung erst beim nächsten Start | Anwender wechselt `ACP`→`Konsole` während ACP-Session läuft | Laufende ACP-Session | Einstellung speichern → laufende Session bleibt ACP → nächster Start nutzt `Konsole` (Terminalpfad) | Laufende Session unverändert; Folgestart rendert `TerminalControl` | Unit (`AiExecutionServiceTests`-Modusauflösung) + Settings-Roundtrip-Test |
| 4 | ACP-Startfehler | `devin`-Executable fehlt oder antwortet nicht mit `initialize` | Modus `ACP`, kaputte Installation | Start → `NotFound`/`Handshake-Timeout` → `Failed`/`Failure` → `CliProcessStatus.Error` + `[Acp-Diagnose]`-Text | Fehler eindeutig sichtbar; Aufgabe nicht „läuft"; `Konsole` wählbar und startbar | `AcpSessionServiceTests` + E2E-Fehler-Szenario |
| 5 | SCM-Ereignis im ACP-Modus | SCM-Event queued → Dispatch | ACP-Session bereit (`Ready`) | Orchestrator → `adapter.WritePromptAsync` → `session/prompt`; Agent schreibt `accepted`/`actions`/`complete` (inkl. `pullRequestNumber`, Attachments) über Dateikanal | Gleichwertige SCM-Verarbeitung wie Konsolen-Modus | `ScmEventDispatchTests`-ACP-Profil (Integration) |
| 6 | UI-Neuanbindung an laufende Session | Anwender navigiert von der Aufgabe weg und zurück (View-Neuaufbau bei laufender Session) | ACP-Session läuft, EventLog nicht leer | `AcpSessionViewModel` enumeriert `EventLog` → abonniert Live-Events | Vollständiger bisheriger Verlauf + nahtlose Fortsetzung ohne Duplikate; offene Interaktion sofort sichtbar | Reattach-Schritt in E2E `E2E_AcpSessionMode` (Pflicht-Methode, Parität zu `ConPty_SessionReattach_NoDoubleoutput_E2E`) + `AcpSessionViewModelTests.Reattach_*` |
| 7 | Wartesituation offene Anfrage bei Abbruch | Aufgabenstopp während `request_permission` aussteht | Pending-Interaktion | Stopp → `cancelled`-Outcome → stdin zu → Prozessende → Transkript abgeschlossen | Anfrage als nicht beantwortet geschlossen; kein Hänger; Transkript exportierbar | `AcpSessionTests.SessionEnd_PendingPermission_RespondsCancelled` + Recorder-Test |
| 8 | Andere Plugins/Konsolen-Modus unverändert | Start mit Codex/Claude/Simulator oder Devin=`Konsole` | beliebig | Start → Terminalpfad wie bisher | `TerminalControl`, ConPTY-Mechanik, Submit-Timing unverändert | Bestehende Suite bleibt grün (Regression) |

## Offene Punkte

Alle Punkte wurden dem Anwender vorgelegt; er hat am 2026-12-01 bestätigt, dass die empfohlenen Vorschläge jeweils als verbindliche Festlegung gelten.

| # | Offener Punkt | Empfohlener Vorschlag |
|---|---------------|----------------------|
| 1 | **Authentifizierung:** Meldet `devin acp` in der `initialize`-Antwort `authMethods` (dann wäre `authenticate` bzw. ein Terminal-Auth-Flow nötig)? | `authenticate`-Unterstützung vorsehen, sobald `authMethods` nicht leer ist; zunächst auf bestehende Devin-Anmeldung des Benutzers vertrauen (CLI-Login-State), empirisch beim ersten echten `devin acp`-Handshake verifizieren; `auth.terminal`-Client-Capability nicht deklarieren. |
| 2 | **Interaktions-UX-Details:** Inline-Karte vs. modaler Dialog; Button-Beschriftungen direkt aus `options[]`? | Inline-Karte in `AcpSessionControl` mit den vom Agent gelieferten Options-Labels (`allow_once`/`allow_always`/`reject_once`/`reject_always` → lesbare Texte); kein Auto-Grant, kein Timeout-Default; bei Session-Ende `cancelled`. |
| 3 | **Transkript-Format/-Ablage:** Roh-NDJSON-JSONL vs. normalisiertes Ereignismodell; Ablageort und Dateiendung. | Normalisierte Einträge als JSONL mit Original-Payload (verlustfrei + lesbar); In-Memory-Registry wie `CliOutputRecorder` (`GetAcpTranscript`); Export über Save-Dialog als `.acptranscript` (JSONL). Persistenter Store-Pfad analog `CliReplayRecordingStore` nur falls nachträglicher Zugriff nach App-Neustart gefordert ist — ansonsten Export-only. |
| 4 | **Session-Fortsetzung über App-Neustart hinweg:** `session/load` nur bei `loadSession`-Capability; wo die ACP-Session-ID je WorkItem persistiert wird. | `session/load` nutzen, wenn Agent es deklariert; Session-ID pro WorkItem in der `AiExecutionService`-Registry halten (App-Lebenszeit). Persistenz über App-Neustarts (z. B. `AppEinstellungen`-Key je WorkItem) nur wenn gefordert — Empfehlung: nicht Teil des Minimalumfangs, nach App-Neustart `session/new`. |
| 5 | **Client-seitige Agent-Methoden `fs/*`, `terminal/*`:** nicht implementieren (Capabilities in `initialize` weglassen)? | Ja — Capabilities nicht deklarieren; Devin führt Datei-/Terminal-Operationen selbst aus. SCM-Dateikanal funktioniert dadurch unverändert (Agent-eigene Tools). Bestätigung erwünscht, da die Spec sie als optionale Client-Methoden führt. |
| 6 | **Mindest-`devin`-Version / Erkennung im ACP-Modus:** `agentInfo.version` gegen `ScmCliPromptProfile.Devin` (v3000.x) prüfen wie im Konsolenpfad? | Ja — `CliRecognition` aus `agentInfo` ableiten und dieselbe Range bewerten (`Supported`/`Unsupported`, `Unsupported` → `ConfirmReady`-Pfad). Falls `devin acp` eine andere Versionsachse führt, Range beim ersten echten Handshake kalibrieren. |
| 7 | **`session/set_mode` / Agent-Modi:** Devin könnte Betriebsmodi (`current_mode_update`) exponieren — UI für Modus-Umschaltung im Scope? | Nein — `session/set_mode` nicht implementieren; `current_mode_update`-Notifications nur als Eintrag rendern, falls sie eingehen. |
