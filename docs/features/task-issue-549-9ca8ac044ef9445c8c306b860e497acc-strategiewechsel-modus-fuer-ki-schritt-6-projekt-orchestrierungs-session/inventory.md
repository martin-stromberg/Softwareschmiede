# Bestandsaufnahme — Schritt 6: Produktive Orchestrierungs-Session

Projektweite Inventory-Dokumente (verbindlich): `docs/projects/task/issue-549-.../inventory/app-contract-decisions.md`, `github-event-mapping.md`, `acp-orchestration-feasibility.md`.

## Vorhandene Bausteine (Schritte 1–5, auf diesem Branch vollständig)

### ACP-/Session-Fundament (Schritt 1, `src/Softwareschmiede/Infrastructure/Orchestration/`)
- `OrchestratedAcpSession` + Factory: initialize-Handshake (20 s Timeout), `NewSessionAsync(cwd)`, `LoadSessionAsync(sessionId, cwd)` mit Replay-Fenster-Markierung, `PromptAsync(sessionId, prompt)` — die Antwort kommt beim Turn-Ende (Reihenfolgegarantie der ACP-Anfrage), `session/request_permission` wird fail-closed mit Cancelled beantwortet, `TerminateAsync` mit Gnadenfrist + Prozessbaum-Kill.
- `AcpJsonRpcConnection` (`Infrastructure/Acp`): JSON-RPC über Prozess-stdio.
- `CopilotOrchestrationPlugin`: Launch-Spec mit `--acp`, `--additional-mcp-config @<pfad>`, `--disable-builtin-mcps`, `--no-custom-instructions`, `--no-ask-user`, `--no-remote(-export)`, `--available-tools`/`--allow-tool` je MCP-Werkzeug, `--agent <name>`; Env: COPILOT_HOME/CACHE_HOME/AUTO_UPDATE=false + Token-Variable. Zertifizierte Version 1.0.125.
- `CopilotOrchestrationLayoutFactory`: erzeugt leeres, repo-fernes, ACL-geschütztes Sessionroot mit `copilot-home` (minimaler Login-Metadatensatz aus Benutzer-`config.json`, keine Tokens), `work`, `mcp-config.json` (Bearer `${ENV}`-Platzhalter, Tool-Whitelist) und Agentenprofil `copilot-home/agents/<name>.agent.md` mit Frontmatter-Toolliste und einem kurzen generischen Markdown-Body. **Lücke für Schritt 6: der Body trägt noch nicht den vollständigen Orchestrierungs-Systemprompt.**
- `IsolatedAcpProcessFactory`: Umgebung wird vollständig neu aufgebaut (System-Whitelist + deklarierte Schlüssel).
- `OrchestrationPluginCertificationRegistry`: fail-closed, versionsgleiche Zertifizierung.
- `CopilotOrchestrationCertifier`/`OrchestrationRealServerCertifier` (Zertifizierung), `AcpReplayIdempotencyProcessor` (Fingerprint-basierte Duplikaterkennung für Replay-Updates).
- `Softwareschmiede.AcpTestServer`: eigenes Testprojekt — gefälschter ACP-Agent als realer Prozess.

### Datenhaltung (Schritt 4)
- `ProjectOrchestrationEvent`/`Store`: durable Ingest mit EventKey-Idempotenz, lokale monotone Zustellsequenz (MAX+1 in SQLite-Transaktion), `CreateDeliveryBatchAsync(projectId, maxEvents≤32)` — markiert sofort Delivered+BatchId, `MarkBatchProcessingAsync`, `CompleteBatchAsync`, `GetProcessingStateAsync`, Retention-Löschung. Rawpayload 256 KiB trunkiert + SHA-256. **Lücke: keine Byte-Budget-Bildung (1 MiB), kein Reset eines Batches auf Pending bei fehlgeschlagener Zustellung/Recovery.**
- `Project.OrchestrationSessionId/OrchestrationPrompt/OrchestrationPaused(+UntilUtc)`; `ProjectOrchestrationService` (SessionId, Prompt, Pause mit befristet/unbefristet).
- `OrchestrationPrompt`-Entität + `OrchestrationPromptService` (globaler Prompt, 64 KiB, SHA-256).
- `ProjectOrchestrationAuditEntry`/`Service`: batchbezogene Kausalität, Pflichtfelder ProjectId/CanonicalRepositoryAddress/ToolName/Outcome/CorrelationId.

### Interner MCP-Server (Schritt 5)
- `OrchestrationMcpServer` (Singleton in `App.xaml.cs` registriert): Loopback, server/discover+initialize, Token-Hash-only, `StartSessionAsync(projectId, sessionId)` → Bearer-Token; `EndSessionAsync` widerruft; `OpenDeliveryBatch/CloseDeliveryBatch/GetCurrentDeliveryBatch` für die Batch-Korrelation.
- `OrchestrationMcpToolService`: 10 Werkzeuge (`list_project_events`, `list_work_items`, `get_work_item_status`, `start_issue_task`, `start_security_issue_task`, `start_pull_request_task`, `start_cli`, `stop_cli`, `complete_work_item`, `set_project_pause`, `send_prompt` — 11 Definitionen in Vertragsreihenfolge) über dieselben Services wie die UI; Idempotenz über `OrchestrationMcpIdempotentRequest`, Bestätigungen über `OrchestrationMcpConfirmation`.
- **Kein `reject_pull_request`-Werkzeug vorhanden — Invariante erfüllt, muss test-abgesichert werden.**

### Ereigniseingang (Schritte 2/3, App-Seite)
- `ScmWorkOrderPullService` (PeriodicBackgroundService): klassischer Pfad — Claim → `ScmWorkOrderEventIngestionService` → generischer Ereigniskern → Endmeldung. Consumer-Deklaration im Claim: aktuell ohne explizite Consumer-Art (klassisch per Mischstand). **Lücke: kein Smart-Consumer-Pfad.**
- `ScmWorkOrderDto` trägt `ConsumerKind` + `ServerSequence`; `ScmEventObservation.NormalizedEvent` (Vertrag v2) trägt `Sender` (NodeId/NumericId/Login/Type), `Repository.Owner` (NodeId!), `InstallationId`, `EventKey`, `ServerSequence`, `RawPayload(Truncated/Sha256)`, Kontexte (PullRequest/SecurityAlert/WorkflowRun).
- Repository-Zuordnung im klassischen Pfad über `ScmRepositoryAliasKey.CanonicalOrRaw` + `ScmPluginMatcher` + `UniquenessConflict`-Prüfung; Mehrfachzuordnung → redigierte Konfliktdiagnose.
- `IScmEventSource.GetEventRepositoryAsync` zur Identitätsverifikation (Host/RepositoryId/Alias).

### Settings/Infrastruktur
- `AppSettingService`: Key-Value mit Konstanten (`scm.*`); Wert max 2000 Zeichen — nur für Flags geeignet.
- `PeriodicBackgroundService`-Muster für Hintergrunddienste; `ScmEventStartupGate`.
- DI-Registrierung zentral in `src/Softwareschmiede.App/App.xaml.cs` (Orchestration bereits teilweise registriert: Zeilen 281–288).
- Testmuster: InMemory-EF-Core + ServiceCollection-Harness (siehe `OrchestrationMcpServerTests`), FluentAssertions, xUnit; `TemporaryTestDirectories`.

## Lücken für Schritt 6

1. **Kein Smart-Orchestration-Verarbeitungspfad:** weder Pull/Deklaration der Consumer-Art noch Ingestion in den projektbezogenen Speicher noch die transportseitige Endmeldungssemantik.
2. **Keine Absenderprüfung** (Owner-Node-Gleichheit, eigene App `<slug>[bot]`, Bot-Allowlist).
3. **Kein Session-Laufzeitkern:** kein Manager/Host, der Prozesse startet, session/new+load orchestriert, Batch-Prompts sequenziert zustellt, neustartet und nach App-Neustart wiederherstellt.
4. **Systemprompt unvollständig:** Agentenprofil-Body generisch; Verstärkungsabschnitt/Initialprompt, globaler+projektbezogener Prompt-Transport und Untrusted-Data-Markierung fehlen.
5. **Batchbildung ohne 1-MiB-Budget** und ohne Recovery-Reset.
6. **Keine interne Aktivierung** (kein Schalter/Setting, das den smarten Pfad ohne UI einschaltet).
7. **Dedup-Regeln für PRs/Security-Issues** sind implizit (Unique-Indizes), aber nicht als Regelwerk dokumentiert/testbelegt im Orchestrierungspfad.

## Querschnittsliste (repoweite Verwendungsstellen betroffener Muster)

- `App.xaml.cs` — einzige DI-Registrierungsstelle; neue Dienste müssen hier verdrahtet werden.
- `PeriodicBackgroundService`-Ableitungen: `ScmWorkOrderPullService`, `ScmEventMonitoringService` u. a. — neuer Smart-Pull-Dienst folgt demselben Muster und darf den klassischen nicht verändern.
- `OrchestrationMcpServer` wird als Singleton bereits beim App-Start erzeugt — Session-Manager muss ihn konsumieren, nicht neu erzeugen.
- Keine UI-/Razor-/XAML-Änderung in diesem Schritt (kein Modus-Schalter, keine Projekt-UI — Schritte 7/8).
