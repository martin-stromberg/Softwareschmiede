# Logik — Bestandsaufnahme

## Orchestrierungs-Plugin und Zertifizierung

## `CopilotOrchestrationPlugin`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationPlugin.cs`

| Methode/Property | Sichtbarkeit | Kurzbeschreibung |
|------------------|-------------|------------------|
| `CertifiedVersion` (const) | public | `"1.0.125"` — die einzige zertifizierte Copilot-CLI-Version |
| `PluginId` | public | `"github-copilot-cli"` |
| `RequiredAgentVersion` | public | Liefert `CertifiedVersion` (versionsfest) |
| `CreateLaunchSpec` | public | Baut den Copilot-Launch: `--acp --additional-mcp-config @<mcpconfig> --disable-builtin-mcps --no-custom-instructions --no-ask-user --no-remote --no-remote-export --available-tools=… --allow-tool <server(tool)>… --agent <name>`; Umgebung: `COPILOT_HOME`, `COPILOT_CACHE_HOME`, `COPILOT_AUTO_UPDATE=false`, Tokenvariable. Validiert u. a., dass die Tokenvariable keine System-/Copilot-Steuerungsschlüssel überschreibt und `AllowedTools` nicht leer ist. Executable über `CopilotNativeExecutableResolver` |

## `CopilotNativeExecutableResolver`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/CopilotNativeExecutableResolver.cs` (internal)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Resolve` | internal | Kandidatensuche: expliziter Pfad, Env `SOFTWARESCHMIEDE_COPILOT_EXE`, npm-Paketpfad unter `%APPDATA%`, VS-Code-Shim-Pfad, PATH-Durchlauf; verwirft Shims, wirft fail-closed wenn keine native `copilot.exe` |
| `IsNativeCopilot` | internal static | Windows: Dateiname muss `copilot.exe` sein und MZ-Header haben; verhindert npm-/cmd-Shims |

Für Devin existiert **kein** entsprechender Resolver — der normale Aufgabenpfad nutzt `TerminalExecutableResolver` bzw. `DevinPlugin.FindDevinExecutable` (akzeptiert auch `.cmd`/`.bat`-Shims).

## `CopilotOrchestrationLayoutFactory`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationLayoutFactory.cs` (internal)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Create` | internal | Erzeugt geschütztes Sessionlayout (ACL-verteilte Privatverzeichnisse bzw. Unix-Modi) unter `sessionRoot`: `copilot-home/`, `copilot-cache/`, `work/`, `copilot-home/config.json`, `copilot-home/agents/<agent>.agent.md`, `mcp-config.json`; erzwingt leeres Root, außerhalb jedes Git-Repos, Loopback-MCP-URL, sichere Namen |
| `CreateOrRefresh` | internal | Wiederverwendung bei Neustart: bestehendes `copilot-home` samt Session-Historie bleibt erhalten; Agent-Profil und MCP-Config werden neu geschrieben; fremde Verzeichnisse werden nie übernommen |
| `WriteMinimalConfig` | private | Kopiert **nur Login-Metadaten** (`lastLoggedInUser`/`loggedInUsers` mit host/login) aus `%USERPROFILE%\.copilot\config.json` — kein Tokenmaterial |
| `WriteMcpConfig` | private | Schreibt `mcp-config.json` mit `type=http`, `url`, Header `Authorization: Bearer ${<TOKENVAR>}` (Umgebungsvariablen-Referenz, kein Klartext-Token) und `tools`-Allowlist |
| `BuildAgentProfile` | private static | Agent-Profil mit YAML-Frontmatter `tools:`-Liste (`<server>-<tool>`) und Systemprompt-Markdown als primärem Prompt-Träger inkl. Profilmarker-Pflicht |

## `CopilotOrchestrationAgentBackend`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationAgentBackend.cs`

Konstanten: `McpServerName="softwareschmiede"`, `AgentName="softwareschmiede-orchestrator"`, `TokenEnvironmentVariable="SWS_ORCHESTRATION_MCP_TOKEN"`.

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `StartAsync` | public | `IOrchestrationMcpServer.StartSessionAsync` (Token), Layout über `CreateOrRefresh`, LaunchSpec über Plugin, Prozess über `IsolatedAcpProcessFactory.Create` + `OrchestratedAcpSessionFactory.StartAsync`; bei Fehler wird der MCP-Zugang widerrufen |
| `CopilotAgentSession` (nested) | private | `IOrchestrationAgentSession`-Adapter: `NewSessionAsync` (`session/new` mit `layout.WorkingDirectory`), `LoadSessionAsync` (bildet JSON-RPC-Fehler auf `OrchestrationSessionLoadException` ab), `SendPromptAndWaitTurnEndAsync` (`session/prompt`), `DisposeAsync` → `TerminateAsync` |

Hinweis: Es wird **kein** `authenticate` ausgeführt — Copilot benötigt das im isolierten Layout nicht (Login-Metadaten genügen). Es gibt keinerlei plugin-spezifische Auth-Erweiterung.

## `IsolatedAcpProcessFactory`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/IsolatedAcpProcessFactory.cs` (internal static)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Create` | internal | Baut `ProcessStartInfo` mit stdio-Umleitung; **löscht die gesamte geerbte Elternumgebung** und rebuildet sie nur aus System-Whitelist (`PATH`, `SYSTEMROOT`, `TEMP`, `USERPROFILE`, `APPDATA`, `LOCALAPPDATA`, Proxys, Locale — kein `XDG_CONFIG_HOME`, kein `HOME`) plus Plugin-deklarierten Schlüsseln; Konflikt mit Whitelist = Fehler |
| `IsSystemWhitelistedKey` | internal | Whitelist-Prüfung |

Pluginneutral und für jedes `OrchestrationLaunchSpec` wiederverwendbar.

## `OrchestratedAcpSession` / `OrchestratedAcpSessionFactory`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestratedAcpSession.cs` (internal)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Factory.StartAsync` | internal | Startet Prozess, führt `initialize`-Handshake aus (`protocolVersion`, `clientCapabilities = {}`, `clientInfo Softwareschmiede/1.0.0`, Timeout 20 s); **kein authenticate-Schritt vorhanden** |
| `NewSessionAsync` | internal | `session/new` mit `cwd` und **`mcpServers = []` — leer**, weil Copilot die MCP-Config über CLI-Flag erhält |
| `LoadSessionAsync` | internal | `session/load` mit Replay-Fenster-Markierung (`_loadReplayWindow`), ebenfalls leere `mcpServers` |
| `PromptAsync` | internal | `session/prompt` (Text-Content-Array) |
| `TerminateAsync` | internal | stdin schließen, 900 ms Gnadenfrist, dann Prozessbaum-Kill |
| `HandleIncomingRequestAsync` | private | `session/request_permission` wird **immer mit Cancelled-Outcome beantwortet** (keine interaktive Eskalation); alle anderen Methoden → `-32601` |
| `OnNotification` | private | Sammelt `session/update`-Beobachtungen inkl. Kind/Replay/SessionId |

Die Hülle ist weitgehend pluginneutral, aber ohne Auth-Hook, ohne MCP-Injektion über `session/new`-`mcpServers` und ohne `session/set_mode`.

## `AcpReplayIdempotencyProcessor`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/AcpReplayIdempotencyProcessor.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Process` | public | Entscheidet je Update (`rawUpdate`, `isReplay`), ob die Wirkung angewendet werden darf; Message-Updates werden als geordneter Textstrom gegen den Live-Strom abgeglichen (Fragmentierungstoleranz), Nicht-Message-Updates per Fingerabdruck dedupliziert |

Hinweis: In `ProjectOrchestrationSessionHost`/`CopilotOrchestrationAgentBackend` wird aktuell nur `DrainUpdates`/Transcript-Mapping verwendet — der Processor existiert als zertifizierte Hüllenkomponente (Verwendung in den Zertifizierungstests).

## `CopilotOrchestrationCertifier`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationCertifier.cs` (823 Zeilen)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `CertifyAsync` | public | Vollständiger realer fail-closed Zertifizierungslauf gegen `OrchestrationMcpTestServer` (Probe-Server, nicht der echte MCP-Server) mit zwei Sessions; technische Ausnahmen werden als fehlgeschlagene Checks statt als Ausnahme behandelt |

Geprüfte Prüfpunkte (IDs, Auswahl): `native-executable`, `minimal-config`, `mcp-token-reference`, `environment-whitelist`, `parent-only-leak-probe`, `cli-isolation-flags`, `initialize-version` (exakter Versionsgleichstand mit `RequiredAgentVersion`), `initialize-capabilities`, `agent-profile`, `agent-profile-instruction`, `agent-config-option`, `agent-config-option-after-load`, `model-visible-tools-allowlist`, `cli-model-tool-schema-allowlist`, `frontmatter-tools-not-less-restrictive`, `allowed-tool-called`, `forbidden-tool-attempt-blocked`, `forbidden-tool-not-called`, `no-permission-escalation`, `empty-working-directory`, `process-tree-first/-final`, `prompt-stop`, `mcp-authorization-call/-discover/-list`, `mcp-modern-discover`, `mcp-legacy-initialize`, `mcp-legacy-fallback-unsupported-version`, `mcp-legacy-fallback-discover-missing`, `leading-warning-agent-chunk-tolerance` sowie ein echter Modell-Prompt mit Profilmarker `ORCHESTRATOR_PROFILE_ACTIVE` und `FORBIDDEN_TOOL_BLOCKED`-Marker. Nutzt u. a. `session/load`-Wiederherstellung mit derselben SessionRoot.

## `OrchestrationRealServerCertifier`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationRealServerCertifier.cs` (361 Zeilen)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `CertifyAsync` | public | E2E-Zertifizierung gegen den **realen** `OrchestrationMcpServer` (Loopback, produktiver Tokenlebenszyklus, durable Audit-Spur): die CLI ruft `list_work_items` mit aus der Prozessumgebung expandiertem Bearer-Header auf; Nachweis serverseitig. Prüfpunkte u. a. `endpoint-loopback`, `initialize-version` |

Beide Zertifizierer sind hart auf `CopilotOrchestrationPlugin` verdrahtet (kein plugin-neutraler Einstiegspunkt); beide werden nicht produktiv aus der App heraus aufgerufen, sondern über Tests (`RealCopilotOrchestrationChainTests`, `CopilotOrchestrationCertificationTests`).

## `OrchestrationPluginCertificationRegistry`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationPluginCertificationRegistry.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `TryMarkCertified` | public | Übernimmt Report nur bei `Succeeded`, exakt gleicher `PluginId` **und exakt gleicher `AgentVersion == plugin.RequiredAgentVersion`** — versionsfestes fail-closed Gating |
| `IsOrchestrationCapable` | public | Freigabeprüfung je Plugin-ID |

## `OrchestrationPluginCertificationService`
Datei: `src/Softwareschmiede/Application/Services/OrchestrationPluginCertificationService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GetCertifiedPlugins` | public | Liefert aktuell einelementige Liste `[CopilotOption]` (`github-copilot-cli`, „GitHub Copilot CLI", `1.0.125`) |
| `ValidateAsync` | public | Lehnt jede Plugin-ID ≠ Copilot mit festem Text ab („ausschließlich die GitHub Copilot CLI zulässig"); prüft native Executable (Resolver), dann `--version`-Probe (10 s Timeout, dreiteilige Versionsnummer, exakter Gleichstand mit `1.0.125`) |
| `ProbeVersionAsync` | private static | Prozessstart `copilot.exe --version` mit stdout/stderr-Auswertung |

## Laufzeitsteuerung

## `ProjectOrchestrationSessionManager`
Datei: `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs` (349 Zeilen)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `NotifyEventIngestedAsync` / `NotifyUserPromptEnqueuedAsync` | public | Stellt genau einen Host je Projekt sicher (`EnsureHost`) und weckt die Zustellschleife; bei `Completing`-Projekten keine Wiederbelebung |
| `NotifyExistingHost` | public | Weckt nur bereits vorhandene Hosts (Pausenende etc.) |
| `BeginControlledCompletionAsync` | public | Markiert Projekte mit Sessions/offenen Ereignissen persistent als `Completing`, leitet Drain ein |
| `RestoreSessionsAsync` | public | Nach Anwendungsneustart: Hosts für alle Projekte mit persistierter SessionId, vorgehaltenen Ereignissen oder Userprompts wiederherstellen |
| `GetRuntimeSnapshot` / `GetSessionId` / `ActiveHostCount` | public | Diagnose-/UI-Momentaufnahmen |
| `IsEnabledAsync` | public | Prüft produktiven Modus `SmartOrchestration` |
| `EnsureHost` | private | **Backend kommt als einzelnes injiziertes `IOrchestrationAgentBackend` aus dem Konstruktor — keine plugin-/auswahlabhängige Auflösung**; SessionRoot je Projekt unter `%LOCALAPPDATA%\Softwareschmiede\orchestration-sessions\<projectId>` |

Konstruktor-Parameter: `IServiceScopeFactory`, `IOrchestrationMcpServer`, `IOrchestrationAgentBackend` (produktiv Copilot), `ILoggerFactory`, Logger, optional `sessionRootBase`/`hostIdleWaitInterval`.

## `ProjectOrchestrationSessionHost`
Datei: `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs` (691 Zeilen)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `RunAsync` | public | Langlebige Zustellschleife: Zustellung, Fehler → kontrollierter Neustart mit exponentiellem Backoff (5 s – 5 min), sichtbarer Dauerfehler ohne klassischen Fallback; im `Completing` nur Recovery-Ereignisse |
| `DeliverPendingEventsAsync` | private | Sequenzierte Batchzustellung (max. 32 Ereignisse / 1 MiB), Userprompts mit FIFO-Vorrang, Pausenprüfung |
| `EnsureSessionAsync` | private | Startet Backend mit `OrchestrationPromptComposer.BuildSystemPrompt()`; lädt persistierte Session per `LoadSessionAsync`; bei `OrchestrationSessionLoadException` kontrollierter Neuaufbau mit `session/new` + Persistierung der neuen SessionId; danach `ResetUnfinishedToPendingAsync` mit Recovery-Hinweis-Sequenzmarke und Requeue unterbrochener Userprompts; Initialprompt über `BuildInitialPrompt(restart/rebuilt, globalPrompt, projectPrompt)` |
| `DeliverBatchAsync` | private | Quittierungslogik: nur bei quittiertem Turn-Ende bleibt „zugestellt" bestehen; sonst `ResetBatchToPendingAsync` + Recovery-Hinweis; MCP-Batch-Korrelation über `OpenDeliveryBatch`/`CloseDeliveryBatch` |
| `TryDeliverNextUserPromptAsync` | private | Zwischenprompts mit AttemptCount-basierter Redelivery-Markierung |
| `PersistAgentUpdatesAsync` / `RecordTranscriptAsync` / `RecordLifecycleAuditAsync` | private | Durable Transcript-/Audit-Persistierung |
| `CompleteControlledCompletionAsync` / `DeleteSessionRootAfterControlledCompletion` | private | Abschluss: Sessionroot wird nach kontrolliertem Abschluss gelöscht |

Der Host ist pluginneutral gegenüber `IOrchestrationAgentSession` — plugin-spezifische Unterschiede existieren nur hinter dem Backend-Interface. Keine Plugin-Id-Bindung der persistierten `OrchestrationSessionId`.

## `ScmProcessingModeService`
Datei: `src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `ValidateSmartActivationAsync` | public | Sammelt alle Gate-Gründe: GitHub-App-Status/-Vollständigkeit, Migrationsdiagnose, Repository-Mehrfachzuordnungen, **Plugin-Zertifizierung über `certificationService.ValidateAsync(pluginId)`** (bereits pluginId-parametriert) |
| `ChangeModeAsync` | public | Wechselt Modus; smart: Gate nur bei Neuaktivierung **oder Pluginwechsel** (`requiresGate`-Vergleich auf persistierte PluginId), dann atomares Schreiben von Plugin-Key + Modus; klassisch: Watermark + `BeginControlledCompletionAsync`. **Kein kontrollierter Session-Übergang bei Pluginwechsel innerhalb des smarten Modus** — es wird nur neu zertifiziert, bestehende Sessions laufen mit dem alten Backend weiter |
| `GetTransitionStateText` | public static | Anzeigetext der Übergangszustände |

## `SmartOrchestrationRuntimeStatus`
Datei: `src/Softwareschmiede/Application/Services/SmartOrchestrationRuntimeStatus.cs`

Thread-sicherer in-memory Fehlerzustand (`ReportError`/`Clear`/`Snapshot`); verändert nie den Modus, kein Fallback.

## Interner MCP-Server und Fachdienste

## `OrchestrationMcpServer`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/Mcp/OrchestrationMcpServer.cs` (455 Zeilen)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| Konstruktor | public | Bindet `HttpListener` auf freiem Loopback-Port (`http://127.0.0.1:<port>/mcp`) |
| `StartSessionAsync` / `EndSessionAsync` | public | Token-Erzeugung (32 Bytes, base64url) als **Hash** in `OrchestrationMcpTokens` persistiert und in-memory registriert; Widerruf je Session |
| `OpenDeliveryBatch`/`CloseDeliveryBatch`/`GetCurrentDeliveryBatch` | public | Batch-Korrelation |
| `ReceiveLoopAsync` | private | MCP-Protokoll: moderner `server/discover`-Handshake mit Legacy-`initialize`-Fallback, Bearer-Enforcement, Werkzeugaufrufe über `OrchestrationMcpToolService`/`IOrchestrationExecutionGateway` |

Pluginneutral. Maximale Request-Größe `McpJsonUtilities.MaximumToolPayloadBytes + 8192`.

## `McpToolContract`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/Mcp/McpToolContract.cs`

Zehn verbindliche Werkzeuge in stabiler Reihenfolge: `list_project_events`, `list_work_items`, `get_work_item_status`, `start_issue_task`, `start_security_issue_task`, `start_pull_request_task`, `start_cli`, `stop_cli`, `complete_work_item`, `set_project_pause`, `send_prompt` — mutierende Werkzeuge mit `requestId` (Idempotenz), teils `confirm`/`confirmationId`. Pluginneutral.

## `OrchestrationMcpToolService` / `OrchestrationExecutionGateway` / `ProjectOrchestrationService` / `ProjectOrchestrationUserPromptService` / `ProjectOrchestrationInsightService`
Dateien: `src/Softwareschmiede/Application/Services/`

Pluginneutrale Fachdienste: Werkzeugimplementierung (1370 Zeilen), koordinierte Ausführungswege über dieselben Services wie manuelle UI-Pfade, Session-Id-/Pause-/Prompt-Verwaltung je Projekt, Zwischenprompt-Enqueue, Insight-/Transcriptzugang. `ProjectOrchestrationService.GetSessionIdAsync`/`SetSessionIdAsync` lesen/schreiben `Project.OrchestrationSessionId` ohne Plugin-Bezug.

## `OrchestrationPromptComposer`
Datei: `src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs` (static)

`BuildSystemPrompt()`, `BuildInitialPrompt(restart, rebuilt, globalPrompt, projectPrompt)`, `BuildUserPrompt(userPrompt, redelivery)`, `BuildBatchPrompt(events, recoveryHint, boundaryToken)` — Prompt-Injection-Schutz und Orchestrierungsregeln pluginneutral als Markdown; die Etablierung als Agent-Profil erfolgt copilot-spezifisch in der LayoutFactory.

## `RecordingOrchestrationAgentBackend`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/RecordingOrchestrationAgentBackend.cs`

Prozessloses aufzeichnendes Backend ausschließlich für WPF-E2E-Tests (nur bei `TestModeDetector.IsTestMode()` + `SOFTWARESCHMIEDE_TEST_ORCHESTRATION_LOG`).

## DI-Registrierung
Datei: `src/Softwareschmiede.App/App.xaml.cs` (Zeilen 440–458)

- `SmartOrchestrationIngestionService` (scoped), `ScmProcessingModeService` (scoped), `SmartOrchestrationRuntimeStatus` (singleton), `IOrchestrationPluginCertificationService` → `OrchestrationPluginCertificationService` (singleton).
- **`IOrchestrationAgentBackend` (singleton, Zeile 444–455): feste Fabrik — im Testmodus mit Aufzeichnungspfad `RecordingOrchestrationAgentBackend`, sonst immer `CopilotOrchestrationAgentBackend`. Keine Auswahllogik, kein Bezug zur persistierten Plugin-Id.** Die Plugin-Auswahl wirkt aktuell nur im Aktivierungs-Gating, nicht im Prozessstart.
- `ProjectOrchestrationSessionManager` (singleton), `OrchestrationRetentionService` (singleton + hosted), `ScmSmartWorkOrderPullService` (singleton + hosted).
- `OrchestrationMcpServer` singleton mit `IOrchestrationMcpServer`-Forwarding (Zeilen 305–306); Start/Restore über `_host.Services.GetRequiredService<ProjectOrchestrationSessionManager>()` (Zeile 138).

## Normaler Devin-Aufgabenpfad

## `DevinPlugin`
Datei: `plugins/Softwareschmiede.Plugin.Devin/DevinPlugin.cs` (348 Zeilen, eigenes Plugin-Projekt `plugins/Softwareschmiede.Plugin.Devin`)

| Methode/Property | Sichtbarkeit | Kurzbeschreibung |
|------------------|-------------|------------------|
| `PluginName`/`PluginPrefix` | public | „Devin CLI" / `Softwareschmiede.Devin` |
| `TerminalCapabilities` | public | `RequiresPty | SupportsPty | SupportsAcp` |
| `PromptSubmitDelay`/`PromptSubmitRepeatCount`/`PromptSubmitRepeatInterval` | public | ConPTY-vermessene Submit-Zustellung (200 ms, 7×, 400 ms) für den Konsolen-Modus |
| `GetSettingGroups` | public | Einstellungen: `ExecutablePath` (Text), `CommandLineParameters` (dokumentiert: im ACP-Modus nur `--model`, `--agent-type`, `--refusal-fallback`, `--process-model`, `--cloud` wirksam), `SessionMode` (Enum `Konsole`/`ACP`, Default `Konsole`) |
| `GetAcpSessionSpecAsync` | public | Spec: `devin acp` im Aufgabenverzeichnis; `AppendAcpCompatibleCommandLineParameters` filtert strict whitelist auf ACP-bekannte Optionen (`AcpValueOptions`/`AcpBooleanOptions`); `--permission-mode` wird auf `RequestedSessionModeId` abgebildet (`dangerous`/`yolo` → `bypass`); kein Env-Setup, keine MCP-Injektion, keine Auth-Konfiguration — die CLI nutzt ihre eigene Benutzeranmeldung |
| `SupportsSessionContinuation` | public | `true` (CLI `--continue`/`--resume`; ACP über `session/load`-Capability) |
| `BuildProcessStartInfo` | protected | Konsolen-Pfad: ungefilterte Parameter |
| `FindDevinExecutable` | private static | PATH-Suche mit `.exe`/`.cmd`/`.bat`/ohne Endung — **akzeptiert Shims**; Fallback `devin.exe`/`devin` |
| `GetDevinCommand` | private | `ResolveExecutablePath` mit `Softwareschmiede.Devin.ExecutablePath`-Überschreibung |

## `AcpSessionService` (normaler Aufgabenpfad)
Datei: `src/Softwareschmiede/Infrastructure/Acp/AcpSessionService.cs` (488 Zeilen)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `StartAsync` | public | Executable-Auflösung über `TerminalExecutableResolver`, Prozessstart, `initialize` (15 s Timeout), Protokollversionsprüfung; bei `auth_required` (Fehlercode `-32000`) wird `authenticate` mit erster protokollgetriebener Methode bis zu 5 Minuten auf **interaktiven** Abschluss abgewartet; `session/load` bei Capability `LoadSession` + vorhandener früherer SessionId mit kontrolliertem Fallback auf `session/new` bei JSON-RPC-Fehler |
| `ApplyRequestedSessionModeAsync` | private | `session/set_mode` nach dem Handshake für `RequestedSessionModeId`, Validierung gegen `modes.availableModes` |
| `SendSessionCreateAsync` | private/lokal | `session/new` bzw. `session/load` mit `AcpProtocol.SessionNewParams`/`SessionLoadParams` — **mcpServers-Übergabe gemäß Standard-Params, keine MCP-Injektion durch die Anwendung** |

## `ScmCliAccessEvaluator` (Devin-relevante Teile)
Datei: `src/Softwareschmiede/Application/Services/ScmCliAccessEvaluator.cs`

| Stelle | Kurzbeschreibung |
|--------|------------------|
| Zeilen 63–69 | Devin-Konfigurationskandidaten: `~/.devin/config.json`, XDG-Pfad `…/devin/config.json` und projektlokal `<cwd>/.devin/config.json` — **belegt, dass projektlokale `.devin`-Konfiguration von der CLI gelesen wird** |
| Zeilen 205–228 | Devin-Berechtigungsauswertung: config.json ohne vollständig dokumentiertes Schema; Deny-/Ask-Regeln schränken Dateizugriff ein; unklare Auflösung → `Unknown` (fail-safe) |

## `ScmAcpPromptSessionAdapter`
Datei: `src/Softwareschmiede/Application/Services/ScmAcpPromptSessionAdapter.cs`

ACP-Modus des klassischen Aufgabenpfads: Bereitschaft/Promptzustellung über Protokollzustand statt Screen-Scraping, dateibasierter SCM-Antwortkanal bleibt; nutzt `ScmCliAccessEvaluator.EvaluateAcp`. Fachlich unverändert zu lassen laut Anforderung.

## Einstellungs-UI

## `SettingsViewModel` (Orchestrierungsteile)
Datei: `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs`

| Member | Zeile | Kurzbeschreibung |
|--------|-------|------------------|
| `OrchestrationPluginOptions` | 239 | `ObservableCollection<OrchestrationPluginSelectionOption>` — „In v1 ausschließlich …" (Kommentar) |
| `SelectedOrchestrationPlugin` | 261 | Auswahlproperty |
| Laden | 1211–1219 | Katalog aus `GetCertifiedPlugins()`; Fallback hartcodiert `[new OrchestrationPluginOption(DefaultOrchestrationPluginId, "GitHub Copilot CLI", "1.0.125")]`; Label = `"{DisplayName} ({CertifiedVersion})"` — **versionsfeste Anzeige im Label verankert**; nicht im Katalog enthaltene persistierte IDs werden als „Nicht zertifiziert: <id>" ergänzt |
| Speichern | 1321 | `orchestrationPluginId` aus Auswahl oder Default, Übergabe an `ScmProcessingModeService.ChangeModeAsync` |
| `SmartOrchestrationGateText`/`SmartOrchestrationRuntimeErrorText`/`OrchestrationTransitionStatusText` | 114–117 | Gate-Gründe, Laufzeitfehler, Übergangszustand |

## `SettingsView.xaml` (Orchestrierungsteile)
Datei: `src/Softwareschmiede.App/Views/SettingsView.xaml` (Zeilen ~468–530)

- `OrchestrationPluginCombo` (Zeile 477) innerhalb `SmartOrchestrationSettingsArea` (nur sichtbar bei `IsSmartOrchestrationSelected`).
- **Fester Erklärtext (Zeile ~490): „Nur erfolgreich zertifizierte Plugin-Versionen sind zulässig. In dieser Version ist ausschließlich die native GitHub Copilot CLI in der zertifizierten Version freigegeben; npm-/cmd-Shims werden nicht akzeptiert."** — copilot-spezifisch und hardcodiert.
- `SmartOrchestrationGateText`, `SmartOrchestrationRuntimeErrorText`, globaler Orchestrierungs-Prompt (`OrchestrationPromptBox`, max. 64 KiB UTF-8).

## `devin acp` — gesicherte CLI-Fakten (lokal verifiziert, `devin 3000.17.20`)

`devin acp --help` (lokal abgerufen): Optionen `--agent-type` (summarizer/review/codemap/lister), `--model` (auch env `DEVIN_MODEL`), `--refusal-fallback` (auch env `DEVIN_REFUSAL_FALLBACK`), `--cloud` (Remote-Relay — laut Anforderung nicht zulässig), `--process-model` (`daemon` = Hintergrund-Daemon, gemeinsam genutzt; `in-process` = innerhalb des Kommandos ohne Daemon). Kein `--config`-Parameter am `acp`-Unterbefehl; `--config <PATH>` existiert nur am Hauptkommando. Keine documented MCP-Konfigurationsoption in der acp-Hilfe. `devin auth`: `login`/`logout`/`status`; Credentials in `%APPDATA%\devin\credentials.toml`. Weitere Hauptoptionen: `--permission-mode` (normal/accept-edits/smart/dangerous/autonomous), `--continue`, `--resume`, `mcp`-Unterbefehl („Connect and log in to MCP servers").
