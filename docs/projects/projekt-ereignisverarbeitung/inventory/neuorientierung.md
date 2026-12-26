# Bestandsaufnahme zur Neuorientierung: Übernahme- und Neubau-Atlas

Stand: 2026-12-26, Branch `projekt-ereignisverarbeitung`.
Beantwortet die Frage: **Was existiert heute, in welcher Form, und wie stark ist es an der WPF-App/EF-Datenbank/Desktop-Lebenszyklus verklebt?** — als Grundlage der Architektur-Neuorientierung gemäß `requirement.md` Abschnitt 11 (eigenständige kopflose Windows-Anwendung, Schichtfolge a–j mit Betriebsgattern).

**Wichtige Methodik-Notiz:** Die Detailinventare vom 2026-12-20/21 (`inventory/server-ereignispipeline.md`, `inventory/client-pull-orchestrierung.md`, `inventory/prompts-plugins-worker.md`) beschreiben den Stand **vor** den Schritten 2–17. Mehrere dort als „Gap" dokumentierte Befunde wurden inzwischen behoben (Schritt 2: serverseitiges Backfill; Schritt 3: Pull-Fehlerklassifizierung und Abholfähigkeitsprobe; Schritt 4: Turn-Timeout und Watchdog; Schritt 6: Skill-Brücke; SQLite-Lock-Resilienz). Diese Datei dokumentiert den **heutigen** Stand und verweist für tiefe Detailbelege auf die älteren Inventare, wo sie noch zutreffen.

---

## 1. Status-Anwendung / Ingestion-Serverseite (`server/Softwareschmiede.StatusServer`)

### Ist-Zustand (bewährt)

Vollständige Detailanalyse in `inventory/server-ereignispipeline.md` — weiterhin zutreffend, soweit nicht unten korrigiert:

- **Webhook-Eingang** `POST /api/github-apps/{connectionId}/webhook`, anonym, HMAC-SHA-256-Signaturprüfung (`Endpoints/GitHubWebhookEndpoints.cs:19-168`). Durable Speicherung (Rohbeleg + Fanout-Arbeitsaufträge) in **einer** SQLite-Transaktion vor `202 Accepted` (`GitHub/GitHubWebhookIngestionService.cs:70-177`); Transformationsfehler → `500` → GitHub-Wiederzustellung. Duplikate über `X-GitHub-Delivery` idempotent.
- **Abrufschnittstelle für Pull** (`Endpoints/ScmWorkOrderEndpoints.cs`, Basis `/api/scm/work-orders/v1`): `GET /pending` (maxCount ≤ 50, `consumerKind`-Filter, ServerSequence-Reihenfolge, rein lesend), `POST /{id}/claims` (atomare Lease, 409 bei Konflikt), `POST /{id}/claims/release`, `POST /{id}/completion` (Completed/Failed; Failed → gestufter Retry 30 s–30 min, MaxAttempts 8). Auth: Bearer-Relay-Token (SHA-256-Hash persistiert, Konstantzeitvergleich, `Security/RelayTokenValidator.cs`); Consumer-Art serverseitig authoritative am Token, Client-Deklaration fail-closed geprüft (`TryValidateConsumerDeclaration`, Z. 169-194). Token auch als `access_token`-Query akzeptiert.
- **Consumer-Fanout:** eine `ScmWorkOrders`-Zeile je (Ereignis × aktive Consumer-Art: `Classic`/`SmartOrchestration`), consumer-spezifische Dedupe-Keys (`Scm/ScmWorkOrderStore.cs:47-105`).
- **Reconciliation** alle 6 h als API-Korrektiv gegen die GitHub-Wahrheit (`GitHub/GitHubWorkOrderReconciliationService.cs`), eingehängt in den Installationssync.

### Seit Schritt 2 hinzugekommen (hebt die älteren Gap-Befunde teilweise auf)

- **`GitHubWebhookBackfillService` + `GitHubWebhookBackfillBackgroundService`** (`server/Softwareschmiede.StatusServer/GitHub/`): Backfill-Horizont gegen das Fanout-Verwaising (#586-Zusatzbefund); Migration `20261221065402_ScmBackfillWatermarksAndWebhookRejections` legt Backfill-Watermarks und eine Webhook-Rejections-Tabelle an. Der produktive Deployment-Nachweis (AK10) ist erbracht (`schritt-2-ak10-nachweis.md`, Status „erfüllt 2026-12-21").
- Das ursprüngliche „Verwaisten ohne Fehlermeldung" ist damit adressiert, die Wirkung im Dauerbetrieb aber nur über den einen Deployment-Nachweis belegt — kein Langzeit-Betriebsnachweis.

### Bekannt defekt / fragile Punkte

- **#602 (klassische Kommentar-Ingestion):** betrifft den **klassischen** Pfad, nicht den Smart-Stream. Laut Neuorientierung **bewusst akzeptiert**, klassischer Modus wird nicht geheilt. Für die neue Anwendung irrelevant als zu heilender Defekt, relevant als Musterbeleg „stiller Funktionsverlust".
- **36-Stunden-Token-Blackout:** Ingestion lief 36 h still tot. Es existiert bis heute **keine Totalebenen-Überwachung** (kein „zuletzt erfolgreicher Pull/kein Ereignis seit X"-Alarm weder server- noch clientseitig) — Negativbefund per grep (kein entsprechender Dienst in `server/` oder `src/`).
- Kein Push (Clients müssen pollen), keine Retention nie abgeholter Pending-Aufträge, keine serverseitige Aggregation (Batching ist reine Client-Angelegenheit).
- Deployment: Linux-Server `mstromberg.ddns.net`, ASP.NET Core, SQLite (`statusserver.db`), Self-Update über msTools.Updater; Agenten-Zugang zum Server existierte zeitweise als Übergang (`pending-verification.md`).

### Verklebt-Analyse

Der Server ist **vollständig unverklebt** von WPF/Desktop — eigenständige ASP.NET-Core-Anwendung, eigene SQLite-DB, eigenes Deployment. Die Pull-Schnittstelle ist ein reines HTTP/JSON-Protokoll mit Token-Auth; die Contracts liegen in `src/Softwareschmiede.StatusContracts` (geteiltes Contract-Projekt).

### Übernahme-Empfehlung

**Direkt übernehmen/unverändert weiterbetreiben** (Vorgabe 11.2/11.5: Status-Anwendung bleibt wo sie ist). Der Pull-Client (`ScmWorkOrderPullClient`, s. Abschnitt 2) ist in der kopflosen Anwendung neu zu instanziieren — trivial, da reiner HTTP-Client. **Klärungsbedarf:** (a) Reicht das polling-basierte Abrufmodell für AK-16/AK-17, oder braucht es serverseitige Ergänzungen (Vollständigkeitsabgleich-Unterstützung)? (b) Braucht Schicht (a) ein eigenes Smart-Token — das Zwei-Token-Modell ist bereits entschieden (`schritt-3-entscheidungen.md`), aber die Token-Registrierung für eine neue Instanz muss geklärt werden. (c) Fanout-Nachrüstung für den Fall, dass die neue Anwendung mit neuem Token/neuer Consumer-Registrierung startet.

---

## 2. Orchestrierungs-Kern in `src/Softwareschmiede` (net11.0, kein WPF)

Das Kernprojekt `src/Softwareschmiede/Softwareschmiede.csproj` ist `net11.0`, **ohne WPF-/Windows-Desktop-Referenz** — Nuget: EF Core Sqlite, SignalR-Client, DI/Logging. Es referenziert `Softwareschmiede.Plugin.Contracts` und `Softwareschmiede.StatusContracts`. Das ist der entscheidende strukturelle Pluspunkt: Der Orchestrierungskern ist bereits heute eine klassenbibliotheksförmige, UI-freie Codebasis. Die Verklebung entsteht **nicht** über Compile-Abhängigkeiten zu WPF, sondern über (a) EF-Core-DbContext-Sharing mit der gesamten App-Datenhaltung, (b) DI-Composition in `src/Softwareschmiede.App/App.xaml.cs`, (c) Querschnittsdienste (CredentialStore, AppSettings), (d) den Lebenszyklus (App-Start/-Shutdown, Selbst-Hosting).

### 2.1 `ProjectOrchestrationSessionManager` / `ProjectOrchestrationSessionHost` / `ProjectOrchestrationHostRegistry`

- **Manager** (`Application/Services/ProjectOrchestrationSessionManager.cs`, 1517 Zeilen): Ein-Host-pro-Projekt, `RestoreSessionsAsync` nach Neustart, Pluginwechsel-Orchestrierung, pending-Rescan. Konstruktor (Z. 156-174): `IServiceScopeFactory`, `IOrchestrationMcpServer`, `IOrchestrationAgentBackendFactory`, `ILoggerFactory` plus zahlreiche Timeouts/Budgets — **kein direkter WPF-Bezug, aber EF über ScopeFactory**.
- **Seit Schritt 4/20-Vorlauf vorhanden:** periodischer **Watchdog** (`DefaultWatchdogInterval = 60 s`, Z. 81; `_watchdogTask`, `_watchdogUnhealthyTicks`, harte Turn-Kappe `WatchdogTurnHardCapFactor = 2.0`, Z. 70-105) — die ursprüngliche Kernlücke „kein Watchdog, Wiederbelebung nur ereignisgetriggert" ist **behoben**; der alte Catch-Block-Escape (Befund 10.2.4) wurde in Schritt 4 adressiert.
- **Host** (`ProjectOrchestrationSessionHost.cs`, 2765 Zeilen): Sessionstart/-wiederaufnahme (`EnsureSessionAsync`, `session/load` bei Plugin-Match, kontrollierter Neuaufbau sonst), Turn-sequenzierte Batch-Zustellung mit `SendPromptAndWaitTurnEndAsync`, **Turn-Timeout 10 min** (`DefaultTurnTimeout`, Z. 78; `OrchestrationTurnTimeoutException`, Z. 30-33; `SendPromptWithTurnTimeoutAsync`, Z. 1325/1406/1446), User-Prompt-FIFO mit Vorrang, `ResetUnfinishedToPendingAsync` mit Redelivery-Uncertainty-Markern.
- **Verklebung:** EF Core (SoftwareschmiedeDbContext über Scopes), SQLite-Datei der App, CredentialStore indirekt über Backend-Factory, App-Lebenszyklus (Hosts laufen als `Task.Run` im App-Prozess). Keine WPF-Typen.
- **Einordnung:** *wiederverwendbar nach Entkopplung* — die fachliche Sequenzierungs-/Batching-/Recovery-Logik ist der wertvollste, am härtesten erkämpfte Bestand (Schritte 4, 7, 11). Entkopplung bedeutet vor allem: eigener DbContext/eigene Persistenz oder bewusstes DB-Sharing (s. Abschnitt 6), eigener Prozesslebenszyklus. **Restrisiko:** Schritt-20-Lücke — Turn-Liveness/Wiederbelebung nach Stall ist trotz Turn-Timeout noch offen (#603, Schritt 20 „Offen"); der Turn-Stall beim Schritt-9-Livetest (Issue #3, „berührungsloser Test nach Turn-Stall des Orchestrierers unterbrochen") zeigt, dass die 10-min-Kappe allein den Stall nicht heilt.

### 2.2 `ProjectOrchestrationEventStore`, Stream-Watermarks, Dedupe, Batching

- `ProjectOrchestrationEventStore` (`Application/Services/ProjectOrchestrationEventStore.cs`): durable Aufnahme mit `EventKey`-Dedupe + retention-festen `ProjectOrchestrationProcessedEventMarkers` (Dedupe überlebt 30-Tage-Retention), monotone lückenlose `LocalSequence` je Projekt, Batch-Bildung ≤ 32 Ereignisse/≤ 1 MiB sequenzgetreu (`MaximumBatchEvents`/`MaximumBatchNormalizedPayloadUtf8Bytes`, Z. 144-148), `ResetUnfinishedToPendingAsync` mit Uncertainty-Marker, `CreateDeliveryBatchAsync` transaktional.
- `ProjectOrchestrationStreamWatermarks` + `ProjectOrchestrationEventLedgerEntries` (DbContext Z. 108-118): Stream-Fortschritt und Zustandsmaschinen-Ledger aus Schritt 11 (Zustandskonsistenz: Zustandsmaschine im Skill, Rekonstruktionspflicht beim Wiederanlauf).
- **Einordnung:** *wiederverwendbar als Bibliothek* — fast reine EF-/Fachlogik, keine Plattformannahmen. Direkter Kandidat für Schicht (c).

### 2.3 `OrchestrationMcpServer` + `OrchestrationMcpToolService`

- **Server** (`Infrastructure/Orchestration/Mcp/OrchestrationMcpServer.cs`, 483 Z.): `HttpListener` auf **127.0.0.1 mit dynamischem Port**, `/mcp`-Endpunkt, `server/discover`-Handshake mit Legacy-`initialize`-Fallback, sessionbezogene Bearer-Tokens (nur Hash in `OrchestrationMcpTokens` persistiert, Vorgänger-Tokens je Projekt widerrufen, Z. 39-100). Konstruktor: nur `IServiceScopeFactory` + Logger.
- **Tool-Service** (`Application/Services/OrchestrationMcpToolService.cs`, 2129 Z.): 11+ Vertragswerkzeuge (`list_project_events`, `list_work_items`, `start_issue_task`, `start_pull_request_task`, `start_cli`, `stop_cli`, `complete_work_item`, `set_project_pause`, `send_prompt`, `get_work_item_status`, `start_security_issue_task`) plus GitHub-Schreibwerkzeuge aus Schritt 9b. Idempotenz über `OrchestrationMcpIdempotentRequests` (stabile `requestId`), `CONFIRMATION_REQUIRED` mit persistierten `OrchestrationMcpConfirmations` (confirmationId + Ablauf), 64-KiB-Prompt-Limit, Absender-/Projektbinding-Prüfungen.
- **Verklebung:** hoch — die mutierenden Werkzeuge laufen „über dieselben koordinierten Services wie die manuellen UI-Pfade" (`WorkItemService`, `IOrchestrationExecutionGateway` → `DevelopmentProcessService` → klassischer Prozess-/CLI-Start, Plugin-Auflösung). Genau diese Kopplung an den **klassischen Aufgaben-Lebenszyklus** (WorkItem-Tabelle, DevelopmentProcessService, PluginSelectionService mit dem #587-Blindheitsbefund) ist der größte Entkopplungsblock der Neuorientierung: In der Zielarchitektur startet die Anwendung ACP-Sessions selbst, statt über den klassischen CLI-/ConPTY-/Prozessapparat.
- **Einordnung:** MCP-Transport/Token/Idempotenz/Confirmation *wiederverwendbar nach Entkopplung*; die Werkzeugimplementierungen dahinter überwiegend *Neubau mit übertragenem Wissen* (Vertragsform, Idempotenzmuster, Fehlercodes bleiben als Wissen erhalten).

### 2.4 `DevinOrchestrationPlugin` / `DevinOrchestrationLayoutFactory` / Isolation

- `DevinOrchestrationAgentBackend` (`Infrastructure/Orchestration/DevinOrchestrationAgentBackend.cs`): erzeugt sessiongebundenen MCP-Zugang, schreibt isoliertes Devin-Home, authentifiziert nicht-interaktiv mit realem Devin-Credential (Secret weder in Env noch in Dateien); Benutzer-Tooling-Inventarisierung fail-closed bei Namenskollision.
- `DevinNativeExecutableResolver` (`Infrastructure/Orchestration/DevinNativeExecutableResolver.cs`): native `devin.exe`-Auflösung, **Shims (npm/cmd/PowerShell) fail-closed abgelehnt** (Z. 17, 80); Mehrdeutigkeit fail-closed; Auflösungskette: persistierte Plugin-Einstellung aus **CredentialStore** (`Softwareschmiede.Devin.ExecutablePath`), Env `SOFTWARESCHMIEDE_DEVIN_EXE`, PATH. Ohne CredentialStore fail-closed — **direkte Verklebung an den App-CredentialStore** (`ICredentialStore`, DPAPI-artige Secret-Ablage der App).
- `IsolatedAcpProcessFactory` (180 Z.): Environment-Whitelist (PATH, SYSTEMROOT, Proxy, Locale …), Elternumgebung wird vollständig verworfen, stdin/stdout/stderr umgeleitet, `CreateNoWindow` — **Windows-only durch Design** (im Zielbild unproblematisch: Vorgabe Windows). Plus `WindowsJobObject`/`WindowsProcessTree` für Prozessbaum-Kontrolle.
- `OrchestrationHomeIsolation`/`OrchestrationLayoutSecurity`/`OrchestrationSessionRootLayout`: isolierte Session-Roots mit ACL-härteten Verzeichnissen; `OrchestrationSkillBridge` (s. Abschnitt 4) spiegelt den Skill in `skills/softwareschmiede-scm-events` des isolierten Homes.
- **Einordnung:** *wiederverwendbar nach Entkopplung* (CredentialStore-Auflösung ist der einzige harte App-Bezug; alles andere ist prozess-/dateisystemnah, kopflos direkt nutzbar). **Aber:** #604 (Isolationsbruch durch PATH-Verschmutzung, fail-closed-Neustart-Endlosschleife) ist **unbehoben** — Schritt 19 ist „In Arbeit", ohne Feature-Verzeichnis im Repo. Die Neuorientierung muss die Neustart-Schleifen-Problematik von Tag eins adressieren (AK-19).

### 2.5 Zustandsmaschine, Rekonstruktion, FIFO, UserPrompt-Service

- Schritt 11 (Zustandskonsistenz) verankert die Zustandsmaschine **im Skill** (anwenderseitigem SKILL.md) plus Rekonstruktionspflicht beim Wiederanlauf; Host-seitig: Ledger (`ProjectOrchestrationEventLedgerEntries`), Watermarks, Transkript als Datenquelle (`ProjectOrchestrationTranscriptEntries`, Mapper/TurnBuffer/Curator aus Schritt 13).
- `ProjectOrchestrationUserPromptService`: durable FIFO, niemals Direktzustellung, turn-sequenzierte Zustellung mit Vorrang vor Event-Batches.
- **Einordnung:** *wiederverwendbar als Bibliothek* (Persistenz/Fachlogik), wobei die Zustandsmaschinen-Fachlichkeit im Skill liegt und damit ohnehin anwendungsunabhängig ist.

### 2.6 Pull-Clientseite (Schicht-a-Vorläufer)

- `ScmSmartWorkOrderPullService` (60-s-Polling, Batch 10, Lease 180 s) und `ScmWorkOrderPullClient` (reiner HTTP-Client, consumerKind-Deklaration an allen Endpunkten).
- **Seit Schritt 3:** `ScmWorkOrderPullErrorClassification` — permanente vs. transiente Ablehnung unterschieden (die alte „alles transient"-Blindheit behoben); `SmartOrchestrationPullProbe` (Abholfähigkeitsprobe mit dediziertem Smart-Token, Zwei-Token-Modell) — die Zertifizierungslücke (Befund 10.2.8) ist adressiert; externe Verifikation AK6/Schritt 3 allerdings noch **offen** (`pending-verification.md`).
- **Einordnung:** Pull-Client und Klassifizierung *direkt wiederverwendbar* (HTTP-Client ohne jede UI-/EF-Abhängigkeit); der Pull-Service als Hintergrunddienst *nach Entkopplung* (AppSettings/CredentialStore für URL/Token, `PeriodicBackgroundService`-Appart).

---

## 3. ACP-Client-Seite (`src/Softwareschmiede/Infrastructure/Acp/`)

- `AcpSession.cs` (991 Z.): reine Protokoll-/Prozesslogik — JSON-RPC über stdin/stdout eines `Process`, `session/prompt`-Frames, Busy-Ablehnung bei in-flight Turn, Permission-Request-Beantwortung als korrelierte JSON-RPC-Results, geordnetes Ereignisprotokoll (4096 Einträge), Exit-/Failure-Beobachtung. **Keine WPF-Abhängigkeit, keine EF-Abhängigkeit** (nur optionaler `AcpTranscriptRecorder` als Datei-Recorder, `TimeProvider`).
- `AcpJsonRpcConnection`, `Protocol/` (NDJSON-Frames), `AcpSessionService` (Prozessstart/-management), `AcpPermissionRequestPolicy` — aus Schritt 12: **Auto-Response-Pfad für Permission-Requests** in unbeaufsichtigten Sessions statt Verhungern (Issue #598, abgeschlossen, in rc.21 produktiv).
- `OrchestratedAcpSession` + `AcpReplayIdempotencyProcessor` (Infrastructure/Orchestration): orchesterer-spezifische Session-Hülle mit Replay-/Idempotenzbehandlung.
- **Plattformannahmen:** Windows-Pfade, ConPTY nur im klassischen Konsolenpfad (`ScmPromptSessionAdapter`) — der ACP-Pfad ist reines Pipe-IPC, kopflos tauglich.
- **Einordnung:** *direkt wiederverwendbar als Bibliothek* — das ist der sauberste, am wenigsten verklebte Baustein des gesamten Bestands. Eine kopflose Anwendung kann `AcpSession`/`AcpSessionService` unmittelbar nutzen.

---

## 4. Event-Skill und Prompt-Vermögenswerte

- **Skill-Brücke existiert seit Schritt 6** (der ältere Befund „kein Skill-Mechanismus" ist **überholt**): `OrchestrationSkillBridge` (`Infrastructure/Orchestration/OrchestrationSkillBridge.cs`, 374 Z.) spiegelt den anwenderseitig gepflegten Skill aus `~/.agents/skills/softwareschmiede-scm-events` (kanonische Ablage, `CanonicalSkillName` Z. 17) als kohärenzgeprüften, budgetierten Snapshot (≤ 50 Dateien/1 MiB/8 Ebenen) in die isolierten Homes — Devin: `<home>/AppData/Roaming/devin/skills/…` (`DevinOrchestrationLayoutFactory.cs:174-175`), Copilot: `copilot-home/skills/…` (`CopilotOrchestrationLayoutFactory.cs:116-118`). Reparse-Points fail-closed abgelehnt, Mehrphasen-Austausch mit Backup-Rollback, Provenienzmarker. Die Anwendung erzeugt den Skill niemals — nur Spiegelung (Schritt 8: Erstellung im Nutzerinterview, abgenommen 2026-12-22).
- **Skill-Inhalt selbst liegt außerhalb des Repos** (im Benutzerverzeichnis des Anwenders). Externe Verifikation der Entdeckbarkeit durch reale Devin-/Copilot-CLI noch offen (`pending-verification.md`). Das ist ein **genuines Risiko für die Neuorientierung**: Das wichtigste fachliche Vermögenswert (Event-Behandlungsregeln, Zustandsmaschine) existiert nur als nicht versionierte Benutzerdatei.
- **Prompts:** `OrchestrationPromptComposer` (Systemprompt fest verdrahtet mit Mechanismus- und Verhaltenspolitik-Anteilen — DF-1-Abweichung dokumentiert), AGENTS.md-Profil im Devin-Layout (`DevinOrchestrationLayoutFactory.WriteAgentsProfile`, Profilmarker), globaler/projektbezogener Orchestrierungs-Prompt in DB (`OrchestrationPrompts`-Tabelle, `Project.OrchestrationPrompt`) nur im Initialprompt; Batch-Prompts mit Boundary-Injection-Schutz. `send_prompt` reicht Text wörtlich durch (kein hostseitiger Anhang); `scm.prompt.append.*` im smarten Pfad wirkungslos (dokumentierter, akzeptierter Befund).
- **Einordnung:** Skill-Brücke *direkt übernehmbar* (reine Dateilogik, keine App-Abhängigkeit); Prompt-Composer *wiederverwendbar als Bibliothek*, inhaltlich aber beim Schicht-(e)-Ausbau gegen DF-1 bis DF-4 neu zu justieren.

---

## 5. Devin-CLI-Realität

- **Native Executable zwingend:** npm-/cmd-/PowerShell-Shims werden fail-closed abgelehnt (Grund: Shim-Prozesse brechen stdio-Pipe-Verhalten/Prozessbaum-Kontrolle). Mehrdeutigkeit sperrt fail-closed. `#604`-Beleg: PATH-Verschmutzung brach die Isolation — d. h. die PATH-basierte Auflösung ist ein reeller Angriffs-/Fehlervektor, der Resolver behandelt ihn, aber die Endlosschleifen-Reaktion ist ungeheilt (Schritt 19 „In Arbeit").
- **`devin acp`-Modus:** `DevinPlugin.GetAcpSessionSpecAsync` (`plugins/Softwareschmiede.Plugin.Devin/DevinPlugin.cs:124`); Session-Modus Konsole/ACP konfigurierbar, Orchestrierung nutzt ausschließlich ACP; `permission_mode = "smart"` in der isolierten `config.json` (`WritePermissionConfig`: deny read/edit/grep/glob/exec, allow nur `mcp__softwareschmiede__*`). Berechtigungsmodus wird protokollseitig als ACP-Session-Modus abgebildet (`DevinPlugin.cs:230-267`), inkompatible Startflags werden verworfen.
- **Authentifizierung:** nicht-interaktiv mit realem Devin-Credential aus dem Benutzerprofil (`DevinCredentialProvider`), ohne Secret-Leak in Env/Dateien.
- **Betriebsrealität (Stalls/Turns):** zwei dokumentierte Turn-Stalls (#603) — Turns bleiben ohne Fortschritt hängen, kein Turn-Ende, keine Erkennung; Folge im Schritt-9-Livetest: Orchestrierer-Turn-Stall unterbrach den berührungslosen Test. Host-seitig existiert inzwischen die 10-Minuten-Turn-Kappe + Watchdog-Takt, aber die **Liveness-Heilung** (automatische Wiederbelebung nach Stall) ist Schritt 20 und **offen** — die reale Devin-CLI kann also Turns erzeugen, die nie quittieren; jede neue Architektur muss das als Normalfall behandeln.
- **Weitere Realbefunde:** Devin benötigt im Konsolenpfad 200-ms-Submit-Verzögerung + 7 Wiederholungen (nur klassischer Pfad relevant); `session/load`-Recovery funktioniert grundsätzlich (Zertifizierung Phase 6); Protokoll-Versions-/Handshake-Fehler waren der Erstbefund („falsches Protokoll" beim Start, Nutzerbewertung 10.1).

---

## 6. Datenhaltung

### Tabellen der EF-SQLite-Datenbank `softwareschmiede.db` (DbContext `Infrastructure/Data/SoftwareschmiedeDbContext.cs:25-136`)

**Orchestrierungseigen (Smart-Pfad):** `OrchestrationPrompts` (Z. 105), `ProjectOrchestrationEvents` (108), `ProjectOrchestrationEventLedgerEntries` (111), `ProjectOrchestrationStreamWatermarks` (114), `ProjectOrchestrationProcessedEventMarkers` (118), `ProjectOrchestrationAuditEntries` (121), `ProjectOrchestrationTranscriptEntries` (124), `ProjectOrchestrationUserPrompts` (127), `OrchestrationMcpTokens` (130), `OrchestrationMcpIdempotentRequests` (133), `OrchestrationMcpConfirmations` (136).

**Geteilt mit klassischem Pfad/UI:** `Projects`, `GitRepositories`, `WorkItems`, `IssueReferences`, `AlertReferences`, `PullRequestReferences`, `AppSettings`, `PluginConfigurations`, klassische SCM-Tabellen (`ScmIncomingEvents`, `ScmContentSnapshots`, `ScmObservationCheckpoints`, `ScmOutgoingActions`, `ScmTaskLeases`), UI-/Diff-/Notification-Tabellen u. a.

### Konfliktanalyse bei geteilter Nutzung

- Die orchestrierungseigenen Tabellen werden heute **ausschließlich** vom Orchestrierungspfad geschrieben — mit Ausnahme der **Lesepfade der WPF-UI**: Projektchat/Warteschlangen/Audit lesen `ProjectOrchestrationTranscriptEntries`, `ProjectOrchestrationEvents`, `ProjectOrchestrationUserPrompts`, `ProjectOrchestrationAuditEntries` (Schritte 13–16; `ProjectOrchestrationInsightService`, Display-Pfade in `src/Softwareschmiede.App`). User-Prompt-Enqueue erfolgt **aus der UI** (`ProjectOrchestrationUserPromptService.EnqueueAsync` — UI ist schreibender Mitnutzer der FIFO-Tabelle). `OrchestrationPrompts`/`Project.OrchestrationPrompt` werden in den Einstellungen/Projektverwaltung der UI editiert.
- `WorkItems` ist der härteste Konfliktpunkt: orchestrierte Aufgaben sind ununterscheidbare reguläre WorkItem-Zeilen, die sowohl vom Orchestrierungs-MCP als auch von klassischem Pfad/UI gelesen und geschrieben werden.
- SQLite-Lock-Resilienz: **inzwischen produktiv** vorhanden (`App.xaml.cs:295-296`: Busy-Timeout je Verbindung und WAL — Kommentarzeile direkt am UseSqlite; der ursprüngliche Negativbefund ist behoben). Trotzdem bleibt Mehrprozess-Zugriff (kopflose Anwendung **plus** WPF-App auf derselben Datei) ein qualitativ neues Risiko: WAL erlaubt Multi-Reader/Single-Writer über Prozessgrenzen, aber die bisherigen Kapselungsannahmen (ein Prozess, DI-Scopes) gelten dann nicht mehr.
- **Einordnung/Klärungsbedarf:** Die Persistenzfrage ist ausdrücklich **offen** (requirement.md 11.7.1 — nicht selbst beantworten). Befundseitig: Die orchestrierungseigenen Tabellen sind sauber abgrenzbar und könnten in einen eigenen Speicher der neuen Anwendung wandern; dabei gingen aber die Schritt-13-17-UI-Lesepfade und die UI-seitige Prompt-Einspeisung verloren bzw. müssten durch eine neue Schnittstelle ersetzt werden. `Projects`/`GitRepositories`/`WorkItems` sind fachlich geteilt und können nicht einfach dupliziert werden.

---

## 7. Testinfrastruktur (nutzbar für Integrationstests/Betriebsgatter)

- **`src/Softwareschmiede.AcpTestServer`** — eigenständiges Konsolenprojekt: **szenario-gesteuerter NDJSON-ACP-Server** (`Program.cs`): Szenarien `exit`, `stderr-exit`, `handshake-error`, `no-permission`, `permission`, `happy`, `auth-required`; Steuerkanal über `%TEMP%\acp-testserver-scenario.txt` oder Env; Beobachtungskanäle `ACP_TEST_PROMPT_LOG`/`ACP_TEST_REQUEST_LOG`/`ACP_TEST_MCP_LOG` (serverseitiger Nachweis, welche Prompts den Transport erreichten); Permission-Request-Emulation. **Das ist die vorhandene Grundlage des „simulierten Devin" für Schicht (b)** — protokolltreu, ohne echte CLI, deterministisch steuerbar. Lücke zum Schicht-(b)-Bedarf: kein konfigurierbares Turn-Stall-/Liveness-Szenario (Stall-Simulation für AK-19-Nachweise) und kein Orchestrierer-Verhalten (MCP-tool-callende Gegenseite) — beides müsste ergänzt werden.
- **`RecordingOrchestrationAgentBackend`** (`Infrastructure/Orchestration/RecordingOrchestrationAgentBackend.cs`): prozessloses Aufzeichnungs-Backend mit denselben durable Host-Interaktionen; Steuerdatei mit Ack-Modi `immediate`/`delayed`/`manual` und einmaligen Fault-Controls `communication-error`, `process-exit`, `load-failure`; **Test-only-MCP-Zugangsnaht**: legt den sessionbezogenen MCP-Zugang als Datei ab, sodass der Test selbst als Orchestrierer echte `tools/call`-Anfragen gegen den laufenden Server stellen kann. Direkt als Schicht-(b/c/d)-Testtreiber nutzbar — aktuell aber an den WPF-E2E-Testmodus gekoppelt.
- **`OrchestrationMcpTestServer`** (in-prozess Kontrollserver der Zertifizierung) und **`OrchestrationRealServerCertifier`** (E2E-Zertifizierung gegen den realen Loopback-MCP-Server).
- **Serverseitig:** `server/Softwareschmiede.StatusServer.Tests` mit `StatusWebApplicationFactory` (vollständiger HTTP-Testhost: Webhook→Pull-Kette, Consumer-Separation, Lease/Retry) — für Schicht-(a)-Integrationstests direkt nutzbar, inkl. der Möglichkeit, einen echten Status-Server-Prozess testweise zu hosten.
- **SCM-Simulatoren:** klassische Dispatch-Integrationstests (`src/Softwareschmiede.IntegrationTests/Services/ScmEventDispatchTests*.cs`, ~20 Dateien) mit Fake-/Simulations-Plugins unter `src/Softwareschmiede.Tests/Infrastructure/Plugins` — klassisch geprägt, aber die Simulationsmuster (Scripted-Provider) sind übertragbar.
- **Testmodus-Infrastruktur der App** (`TestModeDetector`, OsInterface-Kategorisierung, `SqliteBusyTimeoutInterceptor`) — teilweise wiederverwendbar, teilweise WPF-spezifisch.
- **Einordnung:** hoher Wiederverwendungswert; die Betriebsgatter der Neuorientierung verlangen zusätzlich etwas, das es heute nirgends gibt: **Langzeit-Dauerläufe mit Kalenderzeit** (alle bisherigen Tests sind minutenschnelle Funktionstests).

---

## 8. Bekannte Defekte als Anforderungen

| Defekt | Ursachenwissen (Fundstellen) | Was die neue Architektur von Tag eins können muss |
|---|---|---|
| **#602** klassische Kommentar-Ingestion still tot | Klassischer Pfad; wird bewusst nicht geheilt (11.5.1). Muster: totaler Funktionsverlust ohne jede Meldungsebene. | **Totalebenen-Überwachung:** die Anwendung muss selbst erkennen und melden, wenn über Zeit gar nichts mehr ankommt/fließt (Pull-Herzschlag, Ingestion-Herzschlag, Turn-Herzschlag) — existiert heute nirgends. |
| **#603** zwei Turn-Stalls | Turns ohne Fortschritt, keine Erkennung/Behandlung; 10-min-Turn-Kappe + Watchdog-Takt existieren seit Schritt 4, aber die **automatische Wiederbelebung** ist Schritt 20 und offen. Reale Devin-CLI kann nicht-quittierende Turns erzeugen. | **Turn-Liveness als Normalfall:** Fortschrittsbeobachtung je Turn (nicht nur Timeout), definierte Stall-Behandlung (Abbruch, Session-Neuaufbau, redelivery mit Uncertainty-Marker — die Marker-Mechanik existiert bereits im EventStore), Eskalationspfad statt stillem Warten. |
| **#604** Isolationsbruch + fail-closed-Neustart-Endlosschleife | PATH-Verschmutzung bricht Prozessisolation; fail-closed-Reaktion erzeugt Restart-Loop statt sichtbarem Fehlerzustand. Schritt 19 „In Arbeit" (kein Feature-Verzeichnis im Repo — Befundlage dünn). | **Startfehler-Budgetierung:** Neustart-Versuche zählen und deckeln, dauerhafter Fehlerzustand als erster klassen Zustand (sichtbar über Status-Schnittstelle/Logs), Isolationsprüfung vor jedem Start, keine Schleife ohne exponentielles Backoff + Obergrenze. AK-19 verlangt provozierte Ausfalltests. |
| **36h-Token-Blackout** | Ingestion total tot ohne Zustandsmeldung; erst Zufallsentdeckung. | **End-to-end-Totalebenen-Nachweis:** vom Webhook-Eingang bis zur Verarbeitung muss jede Ebene einen „zuletzt gesund"-Zeitstempel haben, den der Agent selbst abrufen kann (AK-18: agentseitige Selbstverifikation per Logs/Status-Abrufschnittstelle). |
| Zusatz: Fanout-Verwaising #586 | Ereignisse vor Token-Registrierung unsichtbar; Backfill seit Schritt 2 vorhanden, aber nur einmalig deployment-verifiziert. | Vollständigkeitsabgleich gegen GitHub-Wahrheit (AK-17) muss von Anfang an als wiederholbarer Abgleich implementiert sein, nicht als einmaliger Nachweis. |

---

## Zusammenfassende Tabelle

| Baustein | Übernahmeform | Aufwand grob | Hauptrisiko |
|---|---|---|---|
| Status-Server (Webhook/Queue/Lease/Reconciliation/Backfill) | **direkt** — bleibt unverändert auf dem Linux-Server | keiner (nur Betrieb) | Fanout-/Vollständigkeitslücken im Dauerbetrieb unbewiesen; keine Totalebenen-Überwachung |
| `ScmWorkOrderPullClient` + Fehlerklassifizierung + Pull-Probe | **direkt** | klein | Zwei-Token-/Registrierungsklärung für neue Instanz |
| Pull-Hintergrunddienst (`ScmSmartWorkOrderPullService`) | **entkoppeln** (AppSettings/CredentialStore/PeriodicBackgroundService) | klein-mittel | 60-s-Polling ohne Push; Fehlersichtbarkeit muss in eigene Status-Schnittstelle |
| `ProjectOrchestrationEventStore`/Watermarks/Dedupe/Batching | **als Bibliothek direkt** | klein | DB-Sharing-Frage (eigener Speicher vs. geteilte EF-DB) unentschieden (11.7.1) |
| `ProjectOrchestrationSessionManager`/`Host`/Registry | **entkoppeln** (EF-Scope-Sharing, App-Lebenszyklus, Watchdog/Recovery) | mittel | Catch-/Recovery-Pfade historisch fehleranfällig; Turn-Liveness (#603) ungeheilt |
| `OrchestrationMcpServer` (Loopback/Token/Idempotenz/Confirmation) | **entkoppeln** — Transport direkt, Scope-DB-Kopplung lösen | mittel | HttpListener/Portvergabe unter kopflosem Dienst; Token-Lebenszyklus |
| `OrchestrationMcpToolService`-Werkzeuge | **Neubau mit übertragenem Wissen** (Vertragsform/Idempotenz/Fehlercodes bleiben) | groß | heute tief in klassischen WorkItem-/DevelopmentProcess-/Plugin-Lebenszyklus verwoben (#587-Blindheitsmuster) |
| ACP-Client (`AcpSession`/`AcpJsonRpcConnection`/Permission-Policy) | **als Bibliothek direkt** | klein | gering — sauberster Baustein |
| Devin-Backend/LayoutFactory/Isolation/NativeResolver | **entkoppeln** (CredentialStore-Bezug lösen) | mittel | #604 ungeheilt: Isolationsbruch + Neustart-Endlosschleife; PATH-Verschmutzung |
| `OrchestrationSkillBridge` | **direkt** | klein | Skill-Inhalt liegt unversioniert im Benutzerverzeichnis — kein Repo-Artefakt |
| `OrchestrationPromptComposer`/Prompt-Vermögenswerte | **als Bibliothek**, inhaltlich neu justieren (DF-1-4) | klein-mittel | Verhaltenspolitik im Systemprompt widerspricht DF-1 |
| EF-SQLite-Datenhaltung (`softwareschmiede.db`) | **offen** — Klärung 11.7.1; orchestrierungseigene Tabellen abgrenzbar, `WorkItems`/`Projects` geteilt | mittel-groß | Mehrprozess-Zugriff auf dieselbe SQLite-Datei; UI-Lesepfade/Prompt-Enqueue der WPF-App als Mitnutzer |
| `AcpTestServer` (simulierter Agent) | **direkt + Erweiterung** (Stall-/Liveness-Szenarien, Orchestrierer-Verhalten) | klein-mittel | deckt heute keine Turn-Stalls ab — genau die fehlen für AK-19/AK-20 |
| `RecordingOrchestrationAgentBackend` + MCP-Zugangsnaht | **direkt** (aus WPF-E2E-Kopplung lösen) | klein | an WPF-Testmodus-Apparat gekoppelt |
| StatusServer-Testhost (`StatusWebApplicationFactory`) | **direkt** für Schicht-(a)-Tests | klein | keine Langzeit-/Kalenderzeit-Testinfrastruktur nirgends vorhanden |
| Klassischer Pfad (ScmEventOrchestrator, ConPTY, Prompt-Anhänge) | **nicht übernehmen** — fällt weg (11.5.1) | — | #602 bewusst akzeptiert |

## Offene Klärungsbedarfe (konsolidiert)

1. **Persistenzfrage** (11.7.1): eigener Speicher vs. geteilte EF-DB — der größte einzelne Architekturhebel; bestimmt, welche Bausteine „direkt" oder „entkoppelt" übernommen werden können.
2. **Skill-Versionierung:** Der fachlich zentrale Skill `softwareschmiede-scm-events` ist kein Repo-Artefakt — die neue Anwendung braucht eine Antwort auf Herkunft/Versionierung/Verteilung des Skills (insb. weil die Zustandsmaschine aus Schritt 11 darin lebt).
3. **Token-/Consumer-Registrierung** für die neue Anwendung am Status-Server (Zwei-Token-Modell, Smart-Consumer, Erstbefüllung via Backfill).
4. **Verhältnis zum laufenden Live-Test** der WPF-integrierten Orchestrierung (11.7.2) — paralleler Betrieb beider Pfade würde dieselben Smart-Streams/Projekte doppelt verarbeiten.
5. **Schritt-19/20-Ergebnisse** (#604/#603): Beide sind unabgeschlossen — ihr Erkenntnisstand muss in die Neuorientierung einfließen, egal ob der alte Pfad weiterläuft oder nicht; insbesondere die #604-Ursachenanalyse ist im Repo kaum dokumentiert.
6. **Status-Abrufschnittstelle/Logs der neuen Anwendung** (AK-18): Form der agentseitigen Selbstverifikation ist pro Schicht zu konkretisieren; dafür existiert im Bestand kein Vorbild.
