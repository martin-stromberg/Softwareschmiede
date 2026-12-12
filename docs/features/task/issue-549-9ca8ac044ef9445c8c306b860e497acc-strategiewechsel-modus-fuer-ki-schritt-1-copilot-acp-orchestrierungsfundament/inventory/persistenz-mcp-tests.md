# Bestandsaufnahme: Persistenz, interne Schnittstelle (MCP/JSON-RPC/HTTP), Testinfrastruktur

Issue #549 – Strategiewechsel: Verarbeitungsmodus für KI-Orchestrierung.
Alle Angaben beziehen sich auf den Branch `task/issue-549-...-strategiewechsel-modus-fuer-ki`.
Pfade relativ zum Repo-Wurzelverzeichnis.

---

## 1. Persistenz (EF Core / SQLite)

### 1.1 DbContext und Migrationsprozess

- **`SoftwareschmiedeDbContext`** (`src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs`, ~795 Zeilen, `sealed`):
  - SQLite über `Microsoft.EntityFrameworkCore.Sqlite` 11.0.0, Zielframework `net11.0`.
  - Zentrale Konvention: `DateTimeOffset` wird über statische `ValueConverter` (`UnixMillisConverter`, `NullableUnixMillisConverter`, Zeilen 13–19) als Unix-Millisekunden (`long`) gespeichert, damit SQLite-`ORDER BY` funktioniert. **Neue Entities mit Zeitstempeln müssen diese Konvention übernehmen.**
  - Enums werden durchweg `HasConversion<string>()` persistiert.
  - `IsConcurrencyToken()`-Beispiel: `WorkItem.RecoveryVersion` (Zeile 210–212) – wiederverwendbares Muster für den geforderten Nebenläufigkeitsschutz.
- **Design-Time-Factory**: `SoftwareschmiedeDbContextDesignTimeFactory` (gleiches Verzeichnis) mit Dummy-Connection-String `Data Source=softwareschmiede-design.db` → `dotnet ef migrations add <Name> -p src/Softwareschmiede` funktioniert ohne weitere Konfiguration.
- **Migrationsprozess** (belegt aus `src/Softwareschmiede/Migrations/` und Projektplänen in `docs/features/task/`):
  - Konvention: `yyyyMMddHHmmss_<Name>.cs` + `.Designer.cs` + zentraler `SoftwareschmiedeDbContextModelSnapshot.cs`; aktuell ~40 Migrationen, jüngste `20261201043847_AddScmEventResponseCorrection`.
  - Zur Laufzeit wird in `src/Softwareschmiede.App/App.xaml.cs` Zeile 103 `await db.Database.MigrateAsync()` beim Start ausgeführt – neue Migrationen werden also automatisch angewendet.
  - Migrationstest-Infrastruktur vorhanden: `src/Softwareschmiede.IntegrationTests/Infrastructure/` (`MigrationTestSql.cs`, `WorkdirMigrationTests.cs`, `RemoveAutonomWorkItemModelsMigrationTests.cs`, `DatabaseFixture.cs`, `SqliteBusyTimeoutInterceptor.cs`) – Migrations können gegen echte SQLite-Dateien getestet werden.
  - Es existiert eine Migration `20261120194435_SchemaStabilityCheck` – Namensgebung/Schema-Stabilität ist ein etabliertes Thema.

### 1.2 Relevante Entities (`src/Softwareschmiede/Domain/Entities/`)

| Entity | Kernfelder | Relevanz für #549 |
|---|---|---|
| `AppSetting.cs` | `Id`, `Key` (unique, max 200), `Value` (max 2000), `UpdatedAt` | Generischer Key-Value-Store für globale Einstellungen – der globale **Verarbeitungsmodus-Schalter**, Orchestrierungs-Plugin-Auswahl und globaler Orchestrierungs-Prompt passen in dieses Muster (Achtung: 2000-Zeichen-Limit für Prompts prüfen!). |
| `Project.cs` | `Id`, `Name`, `Description`, `CreatedAt`, `Status`, Navigationen `Repositories`, `WorkItems` | **Sehr schlank** – keine Felder für Orchestrierungs-SessionId, projektbezogenen Orchestrierungs-Prompt oder projektbezogene Pause. Diese müssen per Migration ergänzt werden (Akzeptanzkriterium „SessionId beim Projekt persistiert"). |
| `GitRepository.cs` | u. a. `DefaultSourceBranchName`, `IssuePreparationEnabled`, 1:1-`StartConfiguration`/`InitializationConfiguration` | Eindeutigkeitsanforderung „ein Repository nur einem Projekt": aktuell FK `ProjectId` + Cascade, **kein Unique-Constraint auf Repository-URL** – technische Erzwingung fehlt noch. |
| `ScmIncomingEvent.cs` | `Sequence` (PK, autoincrement), `Id` (unique), `EventKey` (**unique** → Dedup-Anker), `WorkItemId`, `ObservationJson`, `Status` (string, siehe `ScmIncomingEventStatus`), `Reason`, `ReceivedUtc`/`NextAttemptUtc`/`LeaseUntilUtc`/`DeliveredUtc`/`AcceptedUtc` als `long`, `Attempts`, `LeaseOwner`, `DeliveryAttemptId`, `CliRunId`, `ExchangePath`, `ExchangeRestrictedWriteSidsJson`, `ExchangeCorrectionCount`, `ExchangeErrorJson`, `ReadyConfirmedRunId`, `Purpose` (interne Ereignisarten wie `"IssueAufbereitung"` umgehen Trigger-Validierung), `ForceRequestedUtc` | Voll ausgebaute **dauerhafte Inbox mit Lease-/Retry-/Dedup-Mechanik** – direkt wiederverwendbar als Rückstau-Puffer für die Orchestrierung (Vorgabe „Ereignisse vor Zustellung dauerhaft vorhalten"). Indizes: `{WorkItemId, Sequence}`, `{Status, NextAttemptUtc}`. Wichtig: Ereignisse sind heute **auftragsbezogen** (`WorkItemId` required `Guid`), die Orchestrierung ist aber **projektbezogen** – Modelllücke. |
| `ScmIncomingEventStatus.cs` | String-Konstanten, u. a. `Aufgenommen`, `Verarbeitet`, `Abgebrochen` | Statusmaschine für Inbox. |
| `ScmOutgoingAction.cs` | `Id`, `EventId`, `AttemptId`, `Purpose`, `RequestJson`, `Status` (Default `"Pending"`), `RemoteId`, `Attempts`, `NextAttemptUtc`, `ErrorCode`, `Error`; Index `{EventId, Status}` | **Outbox-Muster** für ausgehende Aktionen – wiederverwendbar als Vorlage/Träger für die protokollierten Orchestrierungsaktionen an der kontrollierten Schnittstelle. |
| `ScmContentSnapshot.cs` / `ScmObservationCheckpoint.cs` | Keys `ContentKey` / `SourceKey` | Watermark-/Snapshot-Dedup des Pull-Wegs; relevant für Moduswechsel (Verarbeitungsstand des klassischen Modus, Abschnitt 4.4 der Anforderung). |
| `ScmTaskLease.cs` | PK `WorkItemId` | Instanzübergreifende Aufgabenleases – Muster für „höchstens eine Orchestrierungs-Session pro Projekt". |
| `LogEntry.cs` | `Id`, `WorkItemId` (FK, Cascade), `Type` (`LogEntryType`-Enum), `Content`, `AgentName`, `Timestamp`, Navigationen `TestResults`, `DiffResult` | Protokoll ist heute strikt **aufgabenbezogen** (`WorkItemId` non-nullable). Für Orchestrierungs-Audit ohne Aufgabe ist das nicht direkt nutzbar. |
| `NotificationDispatchLog.cs` | `Id`, `EventId`, `WorkItemId`, `UserId`, `Channel`, `Mode`, `Decision`, `Reason`, `CreatedAt` | **Bestehender Audit-Präzedenzfall**: Entscheidung + Begründung + Zeitpunkt persistent protokolliert (Auditlog für Benachrichtigungsentscheidungen). Direktes Vorbild für das geforderte Orchestrierungs-Audit. Dazu `NotificationAuditService.cs` in `Application/Services`. |
| `PluginConfiguration.cs` | u. a. `PluginCategory` (Enum-as-string) | Plugin-spezifische Einstellungen (s. `PluginSettingsService`, `PluginDefaultSettingsService`). |
| `WorkItem.cs` | u. a. `PausedUntilUtc` (Zeile 103), `Purpose` (max 100), `Kind` (`WorkItemKind`, Spaltenname `"Auftragsart"`), `RunStatus`, `RecoveryVersion` (Concurrency-Token), `LastCliStartUtc`, `LastHeartbeatUtc` | Aufgaben-Pause existiert bereits (`PausedUntilUtc`) – die geforderte **projektbezogene** Pause ist davon zu unterscheiden und existiert am `Project` noch nicht. |

### 1.3 Einstellungs-Schlüssel (`AppSettingService`, `src/Softwareschmiede/Application/Services/AppSettingService.cs`)

Bestehende Schlüsselkonvention (`const string`-Schlüssel + typsichere Get/Set-Methoden, `GetSettingAsync`/`GetIntSettingAsync`/`GetBoolSettingAsync`/`SetSettingAsync`, Zeilen 178–233). Relevante vorhandene Schlüssel:

- `scm.monitoring.enabled` (Z. 43) – globaler Monitoring-Schalter
- `scm.monitoring.accountmode` (Z. 118) – **Kontomodus** (Benutzerkonto/separates Konto)
- `scm.observation.mode` (Z. 121) – **Beobachtungsweg** (Inbox/Pull vs. GitHub-App), Enum `ScmObservationMode`
- `scm.trigger.keyword`, `scm.delay.keyword` (Z. 55/58) – Trigger-/Verzögerungs-Keywords des klassischen Modus
- `scm.prompt.append.general/.issue/.issuecomment/.pr/.prcomment` (Z. 61–73) – Prompt-Anhänge
- `scm.issueaufbereitung.*` (Z. 46–52), `scm.backmerge.*` (Z. 106–115), `scm.taskcompletion.*` (Z. 76–82)
- `ki.plugin.default` (Z. 31) – Default-KI-Plugin; Muster für die Orchestrierungs-Plugin-Auswahl

Der **Verarbeitungsmodus** (klassisch/smart) existiert noch nicht – wäre nach Konvention z. B. `scm.processing.mode`. Die drei Begriffe der Anforderung (Beobachtungsweg/Kontomodus/Verarbeitungsmodus) sind im Code bereits teilweise getrennt modelliert (`ScmObservationModeService` prüft `ScmObservationMode.GitHubApp` + Serverbestätigung, `IsInboxPullReplacedAsync`, `src/Softwareschmiede/Application/Services/ScmObservationModeService.cs`).

---

## 2. Interne Schnittstellen und Kommunikationsinfrastruktur

### 2.1 MCP-Nutzung: Ist-Stand

- **Kein MCP-Server und kein MCP-Client im Repo.** Keine MCP-NuGet-Pakete (`ModelContextProtocol*`) in irgendeinem `.csproj`; keine MCP-Referenzen in den Plugin-Codes (`grep -i mcp` über `plugins/**` ergebnislos).
- Einzige MCP-Berührung: das ACP-Protokoll (Agent Client Protocol) kennt in `src/Softwareschmiede/Infrastructure/Acp/Protocol/AcpProtocolDtos.cs` die Records `AcpSessionNewRequest(string Cwd, object[] McpServers)` (Z. 46) und `AcpSessionLoadRequest(...)` (Z. 49) – d. h. das ACP-Protokoll erlaubt die Übergabe von MCP-Servern an CLI-Sessions, das Feld wird aber aktuell nur als leeres/generisches `object[]` durchgereicht und **nicht** mit konkreten Servern befüllt (keine weiteren `McpServers`-Verwendungen außerhalb der DTOs). **Wichtiger Hebel für #549**: ACP-fähige CLIs könnten den neuen internen MCP-Server über genau dieses Feld angebunden bekommen.

### 2.2 JSON-RPC-Infrastruktur (ACP) – wiederverwendbar

- `src/Softwareschmiede/Infrastructure/Acp/AcpJsonRpcConnection.cs` – eigene JSON-RPC-Verbindung über stdio zum CLI-Prozess.
- `AcpSession.cs`, `AcpSessionService.cs`, `IAcpSession.cs`, `AcpSessionEvent.cs`, `AcpTranscriptRecorder.cs` (Transkript-Aufzeichnung!) sowie `Protocol/AcpProtocol.cs` + `AcpProtocolDtos.cs`.
- `src/Softwareschmiede.AcpTestServer/` – eigenständiges Testserver-Projekt (`Program.cs`), das einen ACP-Agenten simuliert; `src/Softwareschmiede.Tests/Helpers/FakeAcpAgent.cs` als Test-Fake.
- `ScmAcpPromptSessionAdapter` (`src/Softwareschmiede/Application/Services/ScmAcpPromptSessionAdapter.cs`): adaptert ACP-Sessions auf `IScmPromptSessionAdapter` – u. a. `WaitForInputReadyAsync`, `CheckExchangeAccessAsync` (Z. 138), `ConfirmReady`, `WritePromptAsync` (Z. 252). Beleg: die sessionbezogene Prompt-Zustellung an eine langlebige KI-Session ist bereits implementiert.
- ACP-Session-Restart/-Fortsetzung: Plugins implementieren `SupportsSessionContinuation()` und `GetAcpSessionSpecAsync(...)` (z. B. `DevinPlugin`, vgl. unten) – Grundlage für den geforderten Session-Lebenszyklus (Laden der alten SessionId, Neustart mit Initialprompt).

### 2.3 Lokales, credentialfreies Austauschprotokoll (bestehende „interne Schnittstelle")

`src/Softwareschmiede/Application/Services/ScmEventExchangeProtocol.cs` + `ScmEventExchangeService.cs`:

- Dateibasiertes Protokoll, `ProtocolVersion = 1`, Verzeichnis pro Zustellversuch mit `request.json` (unveränderlicher Auftrag), `error.json` (Rückkanal), `attachments/`.
- Records: `ScmExchangeRequest` (EventId, AttemptId, CliRunId, WorkItemId [Wire-Name `"aufgabeId"`], Body, EventKind, Repository, OriginUrl), `ScmExchangeAttempt` (inkl. `RestrictedWriteSids` – NT-SID-basierter Schreibnachweis), `ScmExchangeAccepted`, `ScmExchangeAction` (Kind, Body, Reaction, Head/Base/Title), `ScmExchangeComplete` (ActionIds, NoRemoteAction, Report, PullRequestNumber, Attachments).
- Strikte Deserialisierung (`JsonUnmappedMemberHandling.Disallow`), nur das Attachments-Feld tolerant (`ScmExchangeAttachmentsConverter`).
- `ScmEventExchangeService` pollt alle 2 s (`PeriodicBackgroundService`-Basisklasse) offene Zustellungen und ruft `ScmEventOrchestrator.DispatchAsync`.
- **Bewertung für #549**: Das ist exakt das „lokale, credentialfreie Informationsaustauschprotokoll", das die Anforderung als Ist-Zustand nennt und das durch den internen MCP-Server ersetzt/ergänzt werden soll („statt ein individuelles Austauschprotokoll weiter auszubauen"). Die Korrelations- und Nachweisideen (AttemptId, CliRunId, signierte Verzeichnisse, Fehler-Rückkanal) sind fachlich wertvoll und sollten in das MCP-Design einfließen.

### 2.4 HTTP-Server-Infrastruktur im Repo

- **`server/Softwareschmiede.StatusServer/`** – eigenständiger ASP.NET-Core-Server (nicht Teil der Desktop-App): SignalR-Hub `/relay`, JSON-Endpunkte, Webhook-Empfang `POST /api/github-apps/{id}/webhook` mit HMAC-`X-Hub-Signature-256`-Validierung (`GitHubWebhookSignatureValidator.cs`), versionierter Work-Order-Pull-Endpunkt `/api/scm/work-orders/v1` mit Relay-Token-Authentifizierung (SHA-256-Hashspeicherung, Widerruf).
  - `GitHub/GitHubWebhookEventTransformer.cs` – **serverseitige Ereignisfilterung** (Z. 61–63): aktuell nur `("issues","opened")`, `("issue_comment","created")`, `("pull_request","opened")` → bestätigt die Issue-Vorgabe, dass nur diese drei Kombinationen freigegeben sind. **Der erweiterte Ereignisumfang von #549 muss primär hier (serverseitig) freigeschaltet/normalisiert werden, nicht in der App.**
  - `Scm/ScmWorkOrderStore.cs`, `ScmWorkOrder.cs`, `ScmWorkOrderStatus.cs`, Retention-Backgroundservice.
- App-seitiger Pull: `ScmWorkOrderPullClient`/`ScmWorkOrderPullService` und `ScmWorkOrderEventIngestionService` (`src/Softwareschmiede/Application/Services/`): letzterer löst lokale Zuständigkeit über Repository-Alias (`ScmRepositoryAliasKey.CanonicalOrRaw`) und Plugin-Matching (`ScmPluginMatcher`) auf und übergibt an `ScmEventStore.AcceptPushedObservationAsync` (Aufnahme **ohne** Pull-Checkpoint/Watermark – die inhaltliche Dedup läuft über `EventKey`/ContentKey der Beobachtung). Das ist der bestehende Eingangspfad, an dem die smarte Orchestrierung ansetzen würde.
- **Einschränkung**: Der StatusServer ist ein separat gehosteter Dienst – als Vorbild für einen **lokalen, nicht öffentlichen** MCP-Server in der App nur bedingt geeignet (kein ASP.NET-Core-Host in der WPF-App; die App nutzt lediglich `Microsoft.AspNetCore.SignalR.Client` als Client).

### 2.5 SCM-Ereigniskern (Verarbeitungspipeline, `Application/Services/`)

- `ScmEventStore` – atomare Inbox-Aufnahme (`AcceptBatchAsync`, `AcceptPushedObservationAsync`), deterministische Aktions-IDs (`ActionId(eventId, purpose)` per SHA256), Retry mit Jitter (`RetryAt`, max. 30 min), Diagnose-Konstanten (`AmbiguousAssignmentDiagnostic`, `UnassignedDiagnostic`, …).
- `ScmEventOrchestrator` – Dispatch (`DispatchAsync(Guid id, …)`).
- `ScmEventValidationService` – **bereits vorhandene Absender-/Vertrauensprüfung** (relevant für §2.5 der Anforderung): `TrustedAutomationLogins = ["github-actions[bot]", "app/github-actions"]` (Z. 37), Owner-Identitätsvergleich über numerische IDs **und** Logins (`SameIdentity`, Z. 70–79), Ablehnungsgründe wie `"Zuweisender nicht bestimmbar"`, `"Textversion stammt nicht vom Repository-Owner"`. Erweiterbar, aber heute an Trigger-Keyword-Logik des klassischen Modus gekoppelt.
- `ScmEventTaskResolver`, `ScmEventExecutionLimitService`, `ScmStartSlotReservationPool` (instanzweite Startslot-Reservierung – Nebenläufigkeitsmuster), `ScmStartCheckService`/`ScmStartCheckTrigger`, Monitoring-Hintergrunddienste (`ScmEventMonitoringService`, `ScmBackmergeMonitoringService`, `ScmIssuePreparationMonitoringService`, `ScmTaskCompletionMonitoringService`, alle `PeriodicBackgroundService`-basiert), `ScmEventChangeNotifier`, `ScmEventStartupGate`.
- `ScmEventOutbox` – Ausführung ausgehender Aktionen aus `ScmOutgoingActions`.

### 2.6 Aktionen am laufenden System (manuell heute möglich, §2.4 der Anforderung)

- `AiExecutionService` (`src/Softwareschmiede/Application/Services/AiExecutionService.cs`): `StartCliAsync` (Z. 189), `StartTerminalSessionAsync` (Z. 287), `StopCliAsync(Guid workItemId, …)` (Z. 811); implementiert `ICliExecutionLimitSource`, `IRunningAutomationStatusSource`.
- `WorkItemService`/`DevelopmentProcessService` – Aufgabenstart/-beenden, fachliche Prüfungen und Statusübergänge, über die laut Anforderung auch die Orchestrierung ausführen muss.
- `PromptScheduleDispatchService`/`ScheduledPromptStore` – geplante Prompts (max. einer pro Aufgabe, Unique-Index auf `ScheduledPrompt.WorkItemId`).
- Diese Services sind die natürlichen Ausführungspunkte hinter den künftigen MCP-Werkzeugen.

### 2.7 CLI-Plugin-Konfigurationen (`plugins/`)

| Plugin | Datei | Besonderheiten |
|---|---|---|
| `Softwareschmiede.Plugin.Devin` | `DevinPlugin.cs` (~308 Z.) | `TerminalCapabilities`: RequiresPty + SupportsPty + **SupportsAcp**; Setting-Groups „Ausfuehrung" (ExecutablePath), „CLI-Konfiguration" (`CommandLineParameters`, Typ `CommandLineParameters`; im ACP-Modus werden nur acp-kompatible Optionen übernommen: `--model`, `--agent-type`, `--refusal-fallback`, `--process-model`, `--cloud`), „Session" (`SessionMode`: `Konsole`/`ACP`, Default Konsole). `SupportsSessionContinuation() => true`. `GetAcpSessionSpecAsync` startet `devin acp` als Unterprozess. ConPTY-Submit-Sonderlogik (PromptSubmitDelay/Repeat). |
| `Softwareschmiede.Plugin.ClaudeCli` | `ClaudeCliPlugin.cs` | gleiche Basis (`CliAiPluginBase` in `Softwareschmiede.Infrastructure.Plugins`-Namespace); keine MCP-Optionen erkennbar. |
| `Softwareschmiede.Plugin.Codex` | `CodexPlugin.cs` | analog; keine MCP-Optionen erkennbar. |
| `Softwareschmiede.Plugin.GitHubCopilot`, `KiSimulator` | je eigene Datei | KiSimulator ist der Test-/Simulationsplugin. |

Gemeinsamkeiten: `PluginName`, `ProviderFilePrefix`, `PluginPrefix` (z. B. `"Softwareschmiede.Devin"`), `PluginType.DevelopmentAutomation`, `PluginSymbol`, Einstellungsfelder über `PluginSettingGroup`/`PluginSettingField` mit Typen (`Text`, `Enum`, `CommandLineParameters`) – **das deklarative Einstellungsmodell ist direkt wiederverwendbar** für eine Orchestrierungs-Plugin-Konfiguration. Verwaltung über `PluginSettingsService`, `PluginDefaultSettingsService`, `PluginSelectionService`, `PluginActivationService` + `PluginConfiguration`-Entity. **Keine der drei CLIs erhält heute MCP-Server-Konfigurationen durch die App** – die Anbindung müsste entweder über ACP-`McpServers` (session/new bzw. session/load) oder CLI-spezifische Kommandozeilenparameter erfolgen; beides ist im Plugin-Modell grundsätzlich abbildbar.

---

## 3. Audit- und Log-Möglichkeiten für eine kontrollierte Orchestrierungsschnittstelle

Wiederverwendbare Bausteine:

1. **`NotificationDispatchLog` + `NotificationAuditService`** – vollständiges Audit-Entity-Beispiel (Entscheidung, Reason, EventId-Korrelation, CreatedAt) inkl. UI-seitiger Auswertung.
2. **`ScmOutgoingAction`-Outbox** – persistente Aktionsdatensätze mit Status, Attempts, ErrorCode/Error und deterministischer Idempotenz-ID (`ScmEventStore.ActionId(eventId, purpose)`) – exakt das benötigte Idempotenz-/Nachvollziehbarkeitsmuster für „angefordert/gestartet/abgeschlossen".
3. **`LogEntry`/`LogService`** – aufgabenbezogenes Protokoll mit Typen (`LogEntryType`), heute nicht projektbezogen nutzbar (non-nullable `WorkItemId`).
4. **`CliOutputLogWriter`/`CliOutputLineAccumulator`** – CLI-Ausgabeprotokollierung.
5. **`AcpTranscriptRecorder`** – zeichnet ACP-Sessions als Transkript auf (Grundlage für „Orchestrierungs-Session beim Projekt einsehbar").
6. Serilog-Infrastruktur in der App (`logs/softwareschmiede-*.log`) – technisches Log, kein fachliches Audit.
7. Korrelations-IDs sind etabliert: `EventId`, `AttemptId`, `DeliveryAttemptId`, `CliRunId`, `ReadyConfirmedRunId`.

**Lücke**: Kein projektbezogenes Audit-Entity; kein Mechanismus für das geforderte Bestätigungs-Flag (Warnung/Konflikt + explizite Bestätigung) – muss neu entworfen werden, kann sich aber an `ScmIncomingEvent.ForceRequestedUtc` (Einmal-Freischaltung, die genau einmal konsumiert wird) orientieren – ein sehr ähnliches, bereits bewährtes Muster.

---

## 4. Testinfrastruktur

### 4.1 Projekte und Lanes

- **`src/Softwareschmiede.Tests/`** (xUnit, WPF-fähig): Unit- + E2E-Tests. Aufbau: `Application/Services/` (~70 Testklassen spiegeln die Services), `Domain/`, `Infrastructure/`, `App/`, `E2E/` (58 Dateien), `Helpers/`, `ServiceIntegration/`.
- **`src/Softwareschmiede.IntegrationTests/`**: SQLite-/Dateisystem-nahe Integrationstests, u. a. die große SCM-Suite: `ScmEventDispatchTests*.cs` (18 Dateien: AgentActions, Attachments, Cancel, Delay, Devin, Force, HostRetry, IssueBodyUpdate, IssuePreparation, Limit, Ordering, PromptAppendix, Reconcile, ResponseErrors, Stability, Startcheck), `ScmEventMonitoringServiceTests_*.cs` (8 Dateien), `ScmEventPersistenceTests.cs`, `ScmEventCliExchangeAccessTests*.cs` (inkl. RestrictedProcess/PendingProbe – NT-SID-Zugriffsnachweis wird getestet!), `ScmResolutionBudgetTests.cs`, Migrationstests in `Infrastructure/`.
- **`server/Softwareschmiede.StatusServer.Tests/`** – Server-seitige Tests.
- Stabile Lane: `dotnet test src/Softwareschmiede.Tests/... --filter "Category!=OsInterface"`; OS-Interface/E2E separat; in Agent-Sandbox `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` setzen (CLAUDE.md).

### 4.2 Testdatenbanken und Fakes (`src/Softwareschmiede.Tests/Helpers/`)

- **`TestDbContextFactory`**: `Create()` (EF InMemory, eindeutige DB pro Test) und `CreateSqlite(connectionString, params IInterceptor[])` (echte SQLite, Interceptoren für Fehlerinjektion; Schemaanlage dem Aufrufer überlassen → Locking-Szenarien testbar).
- **`ScmTestServices`** (Namespace `Softwareschmiede.TestSupport`): registriert den **kompletten echten SCM-Dienststapel** auf echter SQLite-Datei (`AddDbContext ... UseSqlite($"Data Source={databasePath};Pooling=False")`) – nur Grenzen werden gemockt: `IPluginManager`, `IGitPlugin`, `IWorkingDirectoryResolver`, `ITerminalSessionFactory`, `TimeProvider`. Enthält u. a. `ScmEventStore`, `ScmEventOutbox`, `ScmEventOrchestrator`, alle Monitoring-Services, `ScmWorkOrderEventIngestionService`, `FakeGitHubAppAdminService` als `IGitHubAppAdminService`, eigenen `ScmStartSlotReservationPool` pro Fixture (Isolierung paralleler Tests). **Direkt wiederverwendbar für Orchestrierungs-Integrationstests.**
- **`ScmDispatchFixture`** – Fixture für Dispatch-Tests.
- Weitere Fakes: `FakeAcpAgent` (simulierter ACP-Agent für Session-Tests), `FakeGitHubAppAdminService`, `FakeGitHubEventApi`, `InMemoryCredentialStore`, `TestTimeProvider`, `RoutingHttpHandler`/`StaticHttpHandler`/`DelegateHandler` (HTTP-Mocking), `AiPluginMockExtensions`/`GitPluginMockExtensions` (Moq-Erweiterungen), `TempDirectory`/`TestTempDirectoryFixture`, `TestAiExecutionServiceFactory`, `TestTerminalSessionFactory`/`TestPseudoConsoleSessionFactory`.
- Test-Relevanz der SCM-Einstellungen belegt durch `AppSettingServiceTests_ScmMonitoring.cs`, `..._AccountMode.cs`, `..._Automation.cs` u. a. – Muster für Tests des neuen Modus-Schalters.
- `ScmAcpPromptSessionAdapterTests` + `AiExecutionServiceAcpTests` – ACP-Session-Verhalten bereits testabgedeckt.

### 4.3 E2E

- `E2E/WpfTestBase.cs` – FlaUI-Basis (App-Start, `WaitForElement`); konsolidierte Testszenarien lt. CLAUDE.md-Vorgabe; `E2E_ScmEvents.cs` und `E2E_ScmRegressionSimulator.cs` sind die SCM-E2E-Pfade; `E2E_AcpSessionMode.cs` deckt den ACP-Modus ab; `AppStartupLogInspector` wertet App-Logs zur Fehlerdiagnose aus.

---

## 5. Abhängigkeiten und Lizenzprüfung

- **Keine zentrale Paketverwaltung**: kein `Directory.Packages.props` im Repo – Versionen stehen **inline in jedem `.csproj`** (`<PackageReference ... Version="11.0.0"/>`). Hauptprojekt `Softwareschmiede`: EF Core Sqlite/Design 11.0.0, SQLitePCLRaw 3.53.3, Microsoft.Extensions.* 11.0.0, SignalR.Client 11.0.0; App zusätzlich Serilog 4.4.0 + Sinks; `net11.0` überall.
- `NuGet.config` fügt nur eine lokale Quelle `external/msTools.Updater` hinzu.
- **Lizenzprüfung ist manuell/dokumentarisch**: `THIRD_PARTY_LICENSES.md` listet alle ausgelieferten (transitiven) Pakete mit SPDX-Kennung, ermittelt per `dotnet list package --include-transitive` + manueller SPDX-Ergänzung (Stand 2026-11-23). Automatisierte CI-Lizenzprüfung existiert **nicht**; stattdessen jährliches Compliance-Review als GitHub-Issue (`.github/workflows/review-compliance.yml`, enthält „Drittanbieter-Lizenzen") und wöchentliche NuGet-Review-Issues (`review-nuget-packages.yml`). **Konsequenz für #549**: Ein MCP-Server-Paket (z. B. `ModelContextProtocol`-NuGet) müsste inline in den csproj-Dateien ergänzt und in `THIRD_PARTY_LICENSES.md` manuell nachgetragen werden. Aus der .NET-11-Shared-Framework-Situation folgt: ein in-process gehosteter HTTP/SSE- oder stdio-MCP-Server in der WPF-App brächte neue Abhängigkeiten (ASP.NET-Core-Server-Teile sind in der WPF-App derzeit nicht vorhanden).
- Format-Gate: `dotnet format Softwareschmiede.slnx --verify-no-changes` (pre-push-Hook + PR-CI); CS1591 (deutsche XML-Docs) ist `WarningsAsErrors` im Hauptprojekt.

---

## 6. Zusammenfassung der wichtigsten Befunde und Einschränkungen

1. **Persistenz-Fundament ist stark**: Inbox (`ScmIncomingEvent` mit Sequence/Lease/Retry/Unique-EventKey), Outbox (`ScmOutgoingAction`), Checkpoints und Leases decken Dedup-, Nebenläufigkeits- und Wiederherstellungsanforderungen des Issues weitgehend ab – aber alles ist **auftragsbezogen** (`WorkItemId`), während die Orchestrierung **projektbezogen** arbeitet. `Project` benötigt neue Felder (SessionId, projektbezogener Orchestrierungs-Prompt, projektbezogene Pause); die Repository-Eindeutigkeit (ein Repo = ein Projekt) ist derzeit **nicht** technisch erzwungen.
2. **Einstellungsinfrastruktur** (`AppSetting` Key-Value + `AppSettingService`-Konventionen) ist direkt für den globalen Modus-Schalter nutzbar; die Begriffsdimensionen Beobachtungsweg (`scm.observation.mode`) und Kontomodus (`scm.monitoring.accountmode`) existieren bereits getrennt. Achtung: `AppSetting.Value` ist auf 2000 Zeichen begrenzt – für längere globale Orchestrierungs-Prompts ggf. ungeeignet.
3. **MCP existiert im Repo nicht** – kein Server, kein Client, kein NuGet-Paket. Der einzige Anknüpfungspunkt ist das ACP-Protokollfeld `McpServers` in `session/new`/`session/load` (`AcpProtocolDtos.cs` Z. 46/49), über das ACP-fähige CLIs (Devin sicher, Claude/Codex prüfen) einen internen MCP-Server erhalten könnten. JSON-RPC-Basisinfrastruktur (`AcpJsonRpcConnection`) und ein ACP-Testserver/Fake sind vorhanden und wiederverwendbar.
4. **ASP.NET-Core-Server-Know-how existiert nur im separaten StatusServer** (Webhook-HMAC, Token-Authentifizierung mit SHA-256-Hash + Widerruf, versionierte Pull-API) – wertvolle Muster für Transport/Auth des internen MCP-Servers; die serverseitige Ereignisfilterung auf `issues.opened`/`issue_comment.created`/`pull_request.opened` in `GitHubWebhookEventTransformer.cs` (Z. 61–63) muss für den erweiterten Ereignisumfang zwingend serverseitig erweitert werden.
5. **Audit**: `NotificationDispatchLog` ist der bestehende Audit-Präzedenzfall; `ScmEventStore.ActionId` liefert deterministische Idempotenz-IDs; `ScmIncomingEvent.ForceRequestedUtc` ist ein bewährtes Einmal-Bestätigungsmuster, das dem geforderten Bestätigungs-Flag konzeptionell entspricht. Ein projektbezogenes Audit-Entity für die Orchestrierungsschnittstelle muss neu entworfen werden.
6. **Session-Infrastruktur**: ACP-Sessions mit Start/Continuation/Transkript/Adapter (`ScmAcpPromptSessionAdapter`, `AcpTranscriptRecorder`, `SupportsSessionContinuation`) sind die vorhandene Basis für langlebige Orchestrierungs-Sessions inkl. Wiederanlauf nach Anwendungsneustart.
7. **Tests**: Mit `ScmTestServices`/`ScmDispatchFixture` existiert ein vollständiger Integrationstest-Stapel auf echter SQLite mit gemockten Grenzen – ideal für Orchestrierungs-Inbox-/Dispatch-Tests; `FakeAcpAgent` erlaubt Session-Tests ohne echte CLIs. Migrationstests sind etabliert (`IntegrationTests/Infrastructure`).
8. **NuGet/Lizenzen**: keine zentrale Paketverwaltung (inline-Versionen), Lizenzpflege manuell in `THIRD_PARTY_LICENSES.md`; neue MCP-Abhängigkeiten erfordern manuelle Lizenznachtragung und erweitern den Publish-Footprint der WPF-App (derzeit kein ASP.NET-Core-Server-Host in der App).
