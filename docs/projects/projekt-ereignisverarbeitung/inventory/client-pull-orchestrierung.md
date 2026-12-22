# Bestandsaufnahme: WPF-seitige Ereignisverarbeitung (Pull, Ingestion, Orchestrierungs-Host, Projektzuordnung)

Stand: 2026-12-21, Branch `projekt-ereignisverarbeitung`. Reine Ist-Dokumentation mit Fundstellen; keine Bewertung, keine Vorschläge. Untersuchte Bereiche: `src/Softwareschmiede/` (Kernlogik), ergänzend `src/Softwareschmiede.App/App.xaml.cs` (DI-/DB-Registrierung) und `src/Softwareschmiede.Tests/` / `src/Softwareschmiede.IntegrationTests/` (Testlage).

---

## 1. Pull-Dienst: Abruf der Arbeitsaufträge vom Status-Server

**Klasse und Mechanik:**

- `src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs` — Hintergrunddienst für die Consumer-Art `ScmWorkOrderConsumerKind.SmartOrchestration`. Erbt von `PeriodicBackgroundService` mit `options.Value.PollInterval` (Zeile 27).
- **Intervall:** `ScmEventOptions.PollInterval` = **60 Sekunden** (`src/Softwareschmiede/Application/Services/ScmEventOptions.cs`, `PollInterval { get; set; } = TimeSpan.FromSeconds(60)`). Kein separater konfigurierbarer Wert für den smarten Pull; es gibt keine konfigurierbare Option in den App-Einstellungen — der Wert ist ein harter Default der Optionsklasse.
- **Aktivitätsbedingung:** `ScmSmartWorkOrderPullService.RunOnceAsync` (Zeilen 37–63): läuft nur bei `ScmProcessingMode.SmartOrchestration`; der klassische Schalter `ScmMonitoringEnabled` beeinflusst den smarten Pfad ausdrücklich nicht (Kommentar Zeilen 47–51).
- **consumerKind-Deklaration:** Bei allen vier Endpunkten wird `ScmWorkOrderConsumerKind.SmartOrchestration` explizit übergeben — `GetPendingAsync` (Zeile 96), `ClaimAsync` (Zeile 127), `ReleaseAsync` (Zeile 158), `CompleteAsync` (Zeile 181). Client-Implementierung: `ScmWorkOrderPullClient` (`src/Softwareschmiede/Application/Services/ScmWorkOrderPullClient.cs`), der consumerKind als Query-/Body-Parameter an den Server sendet (Zeile 44: `consumerKind={consumerKind}` in der pending-URL).
- **Batch-Abruf:** bis zu 10 Aufträge je pending-Abruf (`MaxPendingOrders = 10`, Zeile 31), Lease 180 s (`LeaseDurationSeconds = 180`, Zeile 32); Schleife `PullNewOrdersAsync` (Zeilen 82–87) zieht weitere Batches, solange Fortschritt erzielt wird.
- **Protokollversion:** Bei abweichender Server-Protokollversion wird der Lauf abgebrochen und ein Fehler gemeldet (Zeilen 108–116).

**Fehlerbehandlung / Retry / Backoff:**

- `IsTransientCommunicationError` (Zeilen 234–235): `HttpRequestException`, `ScmWorkOrderPullApiException`, `TaskCanceledException` gelten pauschal als „transiente Kommunikationsfehler". **Damit gilt auch eine serverseitige fail-closed-Ablehnung** (z. B. 403 wegen falscher Token-Consumer-Art — `ScmWorkOrderPullApiException` wird für jeden nicht erfolgreichen Statuscode geworfen, `ScmWorkOrderPullClient.SendAsync` Zeilen ~116–134) **als transienter Fehler**: Es gibt keine Unterscheidung zwischen „Server nicht erreichbar" und „Server lehnt den Consumer-Typ/das Token dauerhaft ab". Kein Backoff über das 60-s-Polling hinaus, keine Eskalation, keine Fehlerzählung — der Dienst wiederholt denselben abgelehnten Abruf endlos im Minutentakt.
- Kein exponentielles Backoff im Pull-Dienst; das einzige „Retry" ist das periodische Polling selbst. `PeriodicBackgroundService.ExecuteAsync` (`src/Softwareschmiede/Application/Services/PeriodicBackgroundService.cs`) fängt alle Ausnahmen je Durchlauf ab, loggt sie und wartet das Intervall.

**Anwenderverwertbarkeit der Fehlermeldung:**

- Bei Verbindungs-/Ablehnungsfehlern ruft der Dienst `SmartOrchestrationRuntimeStatus.ReportError(...)` mit einem verständlichen deutschen Statustext auf (Zeilen 102–104: „Der Status-Server für die smarte Orchestrierung ist derzeit nicht erreichbar **oder lehnt die Anfrage ab**. …"). Der Text benennt die Ablehnungsursache (Consumer-Art, Token) nicht konkret — die konkrete Server-Fehlermeldung steht nur im Log (`logger.LogWarning(ex, …)`, Zeile 101); die Exception-Message des Clients enthält zwar Statuscode-abhängige Texte und Server-Detail (`ScmWorkOrderPullClient.SendAsync`), wird aber **nicht** in den Runtime-Status übernommen — dort steht ein generischer Festtext.
- Der `SmartOrchestrationRuntimeStatus` (`src/Softwareschmiede/Application/Services/SmartOrchestrationRuntimeStatus.cs`) ist ein thread-sicherer, rein flüchtiger Statuscontainer mit `Changed`-Event; er „verändert niemals den Verarbeitungsmodus" und aktiviert keinen Fallback (Klassenkommentar). Nach erfolgreichem Abruf wird er gelöscht (`runtimeStatus.Clear()`, Zeile 120 des Pull-Service).
- **Befund-Verifikation (Pull fail-closed, Aktivierung meldet Erfolg):** Der Runtime-Status wird erst zur Laufzeit des Pull-Dienstes gesetzt. Zum Aktivierungszeitpunkt prüft nichts die tatsächliche Abholfähigkeit (s. Punkt 2). Ein dauerhaft abgelehnter Pull erzeugt zwar einen sichtbaren Laufzeitfehler (so eine UI den Status anzeigt), aber keine konkrete Ursachenangabe für den Anwender und keine Sperrung/Eskalation.

## 2. Aktivierungszertifizierung

**Aufrufpfad:** `ScmProcessingModeService.ChangeModeAsync` (`src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs`, Zeilen 271 ff.) → bei Erstaktivierung/Pluginwechsel `ValidateSmartActivationAsync` (Zeilen 93 ff.). Das Gate prüft der Reihe nach:

1. **GitHub-App-Anbindungsstatus** über `gitHubAppAdminService.GetStatusAsync` (Zeilen 103–113) — Server-Erreichbarkeit nur für die Admin-/Status-Endpunkte, nicht für den Pull-Endpunkt.
2. **Rechte-/Webhook-Migrationsdiagnose** über `GetMigrationDiagnosticsAsync` (Zeilen 115–157).
3. **Unaufgelöste Repository-Mehrfachzuordnungen** (Zeilen 159–163, DB-Count auf `UniquenessConflict`).
4. Erst wenn 1–3 ohne Verweigerung: **Plugin-Kompatibilitätsprobe** über `IOrchestrationPluginCertificationService.ValidateAsync` (Zeilen 178–197).

**Was die Plugin-Zertifizierung konkret prüft** (`src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationCertifier.cs`, analog `CopilotOrchestrationCertifier`):

- Native Executable-Auflösung und Credential-Quelle (Phase 1, Zeilen 163–169).
- Isoliertes Session-Layout/Launchspezifikation, Inventarisierung (Phase 2).
- ACP-`session/new`-Vertrag inkl. Modus `smart`, nicht-interaktive Authentifizierung (Phase 3, Zeilen 178–186; `StartInitialSessionAndValidateAsync` ab Zeile 282).
- Konfigurations-Koexistenz (Phase 4).
- Genau ein fester Probe-Modellprompt gegen einen **lokalen Kontrollserver** (`OrchestrationMcpTestServer`, Zeilen 148–154) mit serverseitig beobachtetem Vertragstoolaufruf `list_project_events` plus certifier-eigener Host-Wire-Probe `tools/list` mit Mengenvergleich (Phase 5, Zeilen 195–202). **Der MCP-Vertrag wird gegen einen in-prozess Testserver geprüft, nicht gegen den produktiven `OrchestrationMcpServer` und schon gar nicht gegen den Status-Server.**
- Kontrolliertes Prozessende, Neustart, `session/new`-Recovery-Neuaufbau, Secret-/Prozessnachweise (Phase 6, Zeilen 209–212).

**Was NICHT geprüft wird (Negativbefund, verifiziert):** Kein einziger Bezug auf Relay-Token-Consumer-Art, Pull-Endpunkt oder Status-Server-Abholfähigkeit: `grep` nach `RelayToken|RemoteStatus|GetPending|consumerKind|ConsumerKind|PullClient` in `DevinOrchestrationCertifier.cs`, `CopilotOrchestrationCertifier.cs`, `OrchestrationRealServerCertifier.cs` und `DevinOrchestrationActivationProbe.cs` ergibt **keinen Treffer**. Das Gate prüft Server-Erreichbarkeit ausschließlich indirekt über die GitHub-App-Admin-Endpunkte (`GetStatusAsync`/`GetMigrationDiagnosticsAsync`); ob der Relay-Token als `SmartOrchestration`-Consumer registriert ist und `pending?consumerKind=SmartOrchestration` erfolgreich beantwortet wird, wird **nirgendwo** im Aktivierungspfad geprüft. Damit ist der Befund „Zertifizierungslücke" (requirement.md Befund 8) im Code bestätigt: Die Aktivierung kann Erfolg melden, während der Pull von da an minutenlang/unbegrenzt fail-closed abgelehnt wird.

- Ergänzend existiert `OrchestrationRealServerCertifier` (`src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationRealServerCertifier.cs`): Ende-zu-Ende-Zertifizierung der CLI gegen den **realen in-app MCP-Server** (`OrchestrationMcpServer` auf Loopback) — auch hier keinerlei Status-Server-/Pull-Prüfung.
- Zusätzlich existiert ein Probe-Caching: `DevinOrchestrationActivationProbe` (`src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationActivationProbe.cs`) cached erfolgreiche Reports 15 Minuten, fehlgeschlagene 30 s (Zeilen 19–22).

## 3. Ingestion / Dedupe / clientseitige Persistenz

**Einspeisung:** `SmartOrchestrationIngestionService.IngestAsync` (`src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs`, Zeilen 59–219):

- Vertragsprüfung: Auftrag ohne normalisiertes Ereignis → `Failed` (Zeilen 64–72).
- Provider-/Plugin-Auflösung über `pluginManager.GetSourceCodeManagementPlugins()` + `IScmEventSource` (Zeilen 74–81).
- **Absenderprüfung** vor Aufnahme: `OrchestrationSenderPolicy.Evaluate` (Zeilen 169–190); Verwerfungen werden im Audit protokolliert und transportseitig als `Completed` (mit `PolicyRejected = true`) gemeldet — kein Endlos-Retry.
- **Durable Aufnahme** über `ProjectOrchestrationEventStore.IngestAsync` (Zeile 206), danach Stream-Watermark-Fortschreibung (`UpdateStreamWatermarkAsync`, Zeilen 225–272).

**Dedupe:**

- Primär über `EventKey`: `ProjectOrchestrationEventStore.IngestAsync` (`src/Softwareschmiede/Application/Services/ProjectOrchestrationEventStore.cs`, Zeilen 53–125) prüft in einer SQLite-Transaktion, ob `(ProjectId, EventKey)` bereits existiert → idempotente Aufnahme (`IsDuplicate = true`, Zeilen 65–71).
- Retention-feste Marke: `ProjectOrchestrationProcessedEventMarkers` — inhaltsfreie Verarbeitungsmarke, atomar mit der Erstaufnahme geschrieben (Zeilen 101–118), überlebt die 30-Tage-Retention der payloadtragenden Zeile. Die Ingestion prüft sie vorab zusätzlich über `EventKey` **oder** `DeliveryId` (`SmartOrchestrationIngestionService`, Zeilen 155–165) → idempotente `Completed`-Bestätigung ohne erneute Orchestrierungszustellung.
- Sequenzvergabe: lokale monotone, lückenlose `LocalSequence` je Projekt über `MAX(LocalSequence)+1` innerhalb der Transaktion, Unique-Index `(ProjectId, LocalSequence)` als Rückhalt (Klassenkommentar EventStore, Zeilen 37–43).

**Persistenz / App-Neustart:**

- Alle Ereignisse liegen durable in der SQLite-Tabelle `ProjectOrchestrationEvents` mit Lifecycle-Status (Pending/Delivered/Processing/Completed). Ein App-Neustart verliert nichts; `ProjectOrchestrationSessionManager.RestoreSessionsAsync` (`ProjectOrchestrationSessionManager.cs`, Zeilen 867–947) stellt Hosts für alle Projekte mit persistierter SessionId **oder** vorgehaltenen Ereignissen/User-Prompts wieder her und führt anschließend einmalig `RunPendingWorkRescanAsync` aus (Zeilen 931–946).
- Nicht quittierte Zustellungen werden beim Sessionstart über `ResetUnfinishedToPendingAsync` wieder auf Pending zurückgesetzt (mit durablem `RedeliveryUncertaintyMarker`, EventStore Zeilen 309–325; Aufruf im Host `EnsureSessionAsync`, Zeilen 880–888).

**Endmeldung an den Server:** Der Transportauftrag endet bereits bei durablem Commit bzw. deterministischer Policy-Verwerfung (`Completed`) oder bei Fehlern vor dem Commit/unaufgelöster Mehrfachzuordnung (`Failed`) — synchron in der Ingestion, nicht erst bei Batch-Zustellung oder Turn-Ende (Pull-Service Zeilen 171–194; Ingestion-Klassenkommentar Zeilen 39–47). Kann die Endmeldung nicht übertragen werden, übernimmt der Server-Lease-Ablauf; die idempotente Aufnahme verhindert Doppelverarbeitung (Pull-Service Zeilen 186–194).

## 4. Projektzuordnung (FA-3)

In `SmartOrchestrationIngestionService.IngestAsync`:

- Das Ereignis-Repository wird über `ProviderPrefix` einem SCM-Plugin zugeordnet (`SmartOrchestrationIngestionService.cs`, Zeilen 74–81); unbekannter Provider → `NotApplicable` → Release an den Server.
- Kandidaten: alle **aktiven** lokalen `GitRepositories`, deren `RepositoryUrl` kanonisch (`ScmRepositoryAliasKey.CanonicalOrRaw`) dem erwarteten Alias `Owner/Name` entspricht und die zum Plugin matchen (Zeilen 83–94).
- **Kein Kandidat** → `NotApplicable` (Freigabe, Zeilen 95–100): Das Ereignis ist für diese Instanz nicht zuständig und wird serverseitig anderweitig zustellbar.
- **Mehrfachzuordnung oder `UniquenessConflict`** → `Failed` mit verständlicher, redigierter Konfliktdiagnose inkl. Handlungsanweisung (Zeilen 105–114). Kein stilles Verwerfen; serverseitiges Retry, nach Konfliktauflösung wird die erneute Zustellung erfolgreich.
- **Verifikations-Fallback:** Die lokale Repository-Auflösung wird zusätzlich gegen den SCM-Provider gegengeprüft (`GetEventRepositoryAsync`, Zeilen 123–134): Widerspruch bei Host/RepositoryId/Alias → `NotApplicable`; Auflösungsfehler → `Failed` (Zeilen 136–144).
- **Keine Keyword-/Kontomodus-Auslöseprüfung** im smarten Pfad (Kommentar Zeilen 119–122) — anders als der klassische Pfad.
- Ergebnis der Zuordnung: `localRepository.ProjectId` bestimmt das Projekt (Zeile 146); danach Benachrichtigung des Session-Managers `NotifyEventIngestedAsync(projectId)` im Pull-Service (Zeilen 196–211).

## 5. Orchestrierungs-Host-Lebenszyklus

**Start:** `ProjectOrchestrationSessionManager` (`src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs`) verwaltet genau einen langlebigen Host je Projekt (`ProjectOrchestrationHostRegistry.EnsureHost`, `src/Softwareschmiede/Application/Services/ProjectOrchestrationHostRegistry.cs`, Zeilen 39–66: Ein-Host-pro-Projekt unter Sperre; ein verwaister Eintrag mit abgeschlossener `RunTask` wird ersetzt, Zeilen 53–58). Hosts entstehen: bei Ereignis-Ingest (`NotifyEventIngestedAsync`, Manager Zeilen 208–239), bei User-Prompt-Enqueue, nach App-Neustart (`RestoreSessionsAsync`), nach Pluginwechsel (zweistufiger Wiederanstoß, Zeilen 624–663), durch den pending-Rescan (`RunPendingWorkRescanAsync`, Zeilen 701–756).

**Sessionstart/-wiederaufnahme im Host** (`src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs`, `EnsureSessionAsync`, Zeilen 753–961):

- Backend-Auflösung je Sessionstart über die Factory (aktuelle Plugin-Auswahl, Zeile 765).
- `session/load` der persistierten SessionId nur bei exakt passender Plugin-Bindung (Zeilen 829–848); nicht ladbar (`OrchestrationSessionLoadException`) oder Plugin-Mismatch → **kontrollierter Neuaufbau** (`StartNewSessionAsync`, persistierte neue SessionId, Audit `session-rebuilt`/`session-started`, Zeilen 861–873).
- Nach Neustart/Neuaufbau: `ResetUnfinishedToPendingAsync` — nicht abgeschlossene Ereignisse werden mit Unsicherheitsmarker wieder vorgehalten (Zeilen 875–890); abgebrochene User-Prompts (`Processing`) ebenfalls auf Pending (Zeilen 897–912).
- Initialprompt mit Neustart-Flag (`BuildInitialPrompt(restart: …, rebuilt, …)`, Zeilen 916–918).

**Crash-Verhalten — tatsächliche Logik (Kernbefund):**

- Die Zustellschleife `RunAsync` (Zeilen 357–462) fängt **innerhalb** des Schleifenrumpfs alle Ausnahmen aus `DeliverPendingEventsAsync`: `_consecutiveFailures++`, Log „kontrollierter Neustart folgt", `TeardownSessionAsync()`, Audit `session-error`, Transcript-Eintrag, dann exponentielles Backoff 5 s → max. 5 min (`MinimumBackoff`/`MaximumBackoff`, Zeilen 41–42, Backoff-Berechnung Zeile 404) und `continue` — d. h. **der Neustart ist im Code als innerhalb desselben Hosts wiederholter Schleifendurchlauf angelegt** (Zeilen 388–414).
- **ABER:** Die Operationen **innerhalb des catch-Blocks selbst sind nicht abgesichert**: `TeardownSessionAsync()` (Zeile 401), `RecordLifecycleAuditAsync` (Zeile 402) und `RecordTranscriptAsync` (Zeile 403) sind Datenbank-/Prozessoperationen, die ihrerseits werfen können (z. B. `SQLite Error 5: database is locked` beim Schreiben des Audit-/Transcript-Eintrags). Eine solche Ausnahme verlässt den catch-Block und damit die gesamte `while`-Schleife — sie wird **von keiner äußeren Instanz mehr gefangen**: Das umgebende `try` besitzt nur ein `finally` (Zeilen 432–461), das `_loopEnded.TrySetResult()` setzt; die Ausnahme propagiert aus `RunAsync` in die unbeobachtete `Task.Run`-Task (`ProjectOrchestrationHostRegistry.EnsureHost`, Zeile 61 — kein Continuation-/Exception-Logging am `runTask`). **Die Host-Schleife ist damit tot, ohne dass der angekündigte „kontrollierte Neustart" je erfolgt; der Fehler ist außer im ursprünglichen Logeintrag nirgends sichtbar.** Ebenso ungeschützt: die `finally`-Block-Operationen selbst (`PerformPluginSwitchTerminationResetAsync`, `TeardownSessionAsync`, `CompleteControlledCompletionAsync`, Zeilen 433–461).
- **Es gibt keinen laufzeit-periodischen Watchdog/Rescan.** `RunPendingWorkRescanAsync` wird nur ausgelöst: einmalig nach App-Neustart (`RestoreSessionsAsync`, Zeile 935), nach Pluginwechsel-Commit/-Rollback, nach Quarantäne-Aufhebung und über den begrenzten Recovery-Requeue (`ProjectOrchestrationRecoverySupervisor.SchedulePendingWorkRecoveryRequeue`, `src/Softwareschmiede/Application/Services/ProjectOrchestrationRecoverySupervisor.cs`, Zeilen 84–124 — max. 5 Versuche à 500 ms, und nur dann, wenn ein Rescan selbst fehlgeschlagen ist). Kein Timer, keine Dauerüberwachung der Host-`RunTask`.
- Ein toter Host wird erst wieder ersetzt, wenn ein **neues externe Ereignis** (oder User-Prompt) `EnsureHost` erreicht — die Registry erkennt den verwaisten Eintrag an `RunTask.IsCompleted` und ersetzt ihn (`ProjectOrchestrationHostRegistry.cs`, Zeilen 53–58). Das bestätigt exakt den Befund aus requirement.md 10.2.4: Die Wiederbelebung ist ereignisgetriggert, nicht automatisch; die Ankündigung „kontrollierter Neustart folgt" im Log trifft nur zu, wenn die catch-internen Cleanup-/Audit-Operationen selbst fehlerfrei bleiben.
- Zusätzlicher Kontext zum Befund „Worker-ACP-Session erhielt 19+ Minuten keinen Prompt": Während ein Host lebt, werden Batches streng turn-sequenziert zugestellt — `SendPromptAndWaitTurnEndAsync` blockiert bis zum quittierten Turn-Ende; ein hängender Turn blockiert alle nachfolgenden Zustellungen desselben Projekts ohne eigene Timeout-/Abbruchlogik auf Host-Ebene (kein Turn-Timeout im Host gefunden; Abbruch nur über Pluginwechsel/Shutdown-Token).

## 6. Wartende Aufgaben beim (Neu-)Start des Orchestrierers

- **Ereignisse:** Beim Sessionstart/Neustart werden alle nicht abgeschlossenen Ereignisse des Projekts (Status `Delivered`/`Processing`) über `ProjectOrchestrationEventStore.ResetUnfinishedToPendingAsync` auf Pending zurückgesetzt, mit durablem `RedeliveryUncertaintyMarker` (EventStore Zeilen 309–325; Host Zeilen 880–888). Bereits `Completed` bleibt unberührt und wird niemals erneut zugestellt.
- **User-Zwischenprompts:** `Processing`-Prompts werden beim Neustart auf Pending zurückgesetzt mit Vermerk „Der vorherige Zustellversuch wurde durch einen Neustart unterbrochen." (Host Zeilen 897–912); `AttemptCount` steuert den Recovery-Hinweis bei erneuter Zustellung (Host Zeilen 582–594).
- **Nach App-Neustart:** `RestoreSessionsAsync` (Manager Zeilen 867–947) erstellt Hosts für alle Projekte mit SessionId oder offenem durablem Stand und stößt einmalig den vollständigen idempotenten pending-Rescan an (Zeilen 926–946). Der Rescan re-notifiziert alle Projekte mit Pending/Delivered/Processing-Ereignissen oder Pending/Processing-Prompts (`RunPendingWorkRescanAsync`, Zeilen 709–756).
- **Pause:** Neue Zustellungen werden unterbunden, durable Arbeit bleibt erhalten und wird nach Pausenende verarbeitet (Host `PrepareNextDeliveryAsync`, Zeilen 517–525; periodische Prüfung alle 15 s über `_idleWaitInterval`/`IdleWaitInterval`, Zeilen 40 und 421–430).

## 7. SQLite-Persistenz: Locking/Retry/Transaktionen

**Produktive Konfiguration:** `src/Softwareschmiede.App/App.xaml.cs` Zeile 295: `options.UseSqlite($"Data Source={dbPath}")` — **ohne** `PRAGMA busy_timeout`, **ohne** WAL-Aktivierung, **ohne** `EnableRetryOnFailure`/Execution-Strategy, ohne eigenen Retry-Interceptor. `grep` nach `PRAGMA|pragma` im Produktivcode (außer Migrations) ergibt keinen Treffer. Microsoft.Data.Sqlite verwendet ohne explizite Angabe kein Busy-Timeout — `SQLITE_BUSY` schlägt sofort fehl.

**Transaktionale Bündelung:** Vorhanden an den zentralen Stellen — `ProjectOrchestrationEventStore.IngestAsync` (Zeilen 63–121) und `CreateDeliveryBatchAsync` (Zeilen 187–232) nutzen explizite `BeginTransactionAsync`+Commit. Andere Schreibpfade (Batch-Statusupdates, Audit, Transcript, Watermark) laufen als einzelne `SaveChangesAsync` ohne übergreifende Transaktion.

**Locking-/Retry-Strategie im Produktivcode: nicht vorhanden (Negativbefund).** Kein zentraler Retry um `SaveChangesAsync`, keine Serialisierung der konkurrierenden Writer (Pull-Service-Ingestion, Host-Batch-Lifecycle, Audit-Service, Transcript-Schreiben, MCP-Tool-Service laufen nebenläufig in eigenen DI-Scopes gegen dieselbe SQLite-Datei). Der Befund „wiederholte endogene `database is locked`" ist mit dieser Konfiguration konsistent; die einzige Busy-Timeout-Behandlung existiert als **Test-Infrastruktur**: `src/Softwareschmiede.IntegrationTests/Infrastructure/SqliteBusyTimeoutInterceptor.cs` (setzt `PRAGMA busy_timeout = 2000` je Verbindung — nur in Integrationstests verdrahtet, nicht produktiv).

**Hart gekappte Einzelpfade:** Einzelne sicherheitskritische DB-Operationen besitzen eigene Timeout-Kapselungen (z. B. Tokenwiderruf `RevokeTokenWithTimeoutAsync` im Host, Startfehler-Cleanup Zeilen 929–955) — das sind Abbruchkappen, keine Retry-Strategien.

## 8. Aggregation/Batching clientseitig (FA-5)

- Ereignisse werden **gesammelt** dem Orchestrierer gemeldet: `ProjectOrchestrationEventStore.CreateDeliveryBatchAsync` bündelt bis zu **32 Ereignisse** (`MaximumBatchEvents = 32`, Zeile 145) und höchstens **1 MiB** summierter normalisierter Payloads (`MaximumBatchNormalizedPayloadUtf8Bytes`, Zeile 148) sequenzgetreu (älteste zuerst) zu einem Batch (Zeilen 179–235). Ein einzelnes übergroßes erstes Ereignis bildet als definierte Ausnahme einen Eigenbatch.
- Der Batch wird als **ein gemeinsamer Prompt** zugestellt: `OrchestrationPromptComposer.BuildBatchPrompt` (`src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs`, Zeilen 171 ff.) — bei mehreren Ereignissen ausdrücklich „{n} neue Ereignisse … Bewerte sie gemeinsam und fachlich zusammenhängend … Doppelte Aufgaben oder Aktionen sind zu vermeiden", als JSON-Array in einem frischen Boundary-Paar (Prompt-Injection-Schutz).
- Zustellung streng sequenziert: ein Batch erst nach quittiertem Turn-Ende des vorherigen; User-Zwischenprompts haben FIFO-Vorrang vor neuen Batches (Host `PrepareNextDeliveryAsync`/`DeliverBatchAsync`, Zeilen 510–543, 638–701).
- Hinweis: Die Batchbildung ist verfügbarkeits-, nicht zeitgetrieben — es gibt kein Zeitfenster, das bewusst auf das Eintreffen weiterer Ereignisse wartet; es wird gebündelt, was zum Zustellzeitpunkt durable vorgehalten ist.

## 9. Testabdeckung

**Vorhanden (Auswahl mit Fundstellen):**

- Pull: `src/Softwareschmiede.Tests/Application/Services/ScmSmartWorkOrderPullServiceTests.cs` (7 Testfälle; u. a. consumerKind-Deklaration, Lease-/Release-/Completion-Pfade — Stichprobe der Datei, keine Detailbewertung).
- Ingestion: `SmartOrchestrationIngestionServiceTests.cs` (10 Fälle: Dedupe, Mehrfachzuordnungs-Failed, NotApplicable, Policy-Verwerfung, Retention-Marker), `OrchestrationSenderPolicyTests.cs`, `SmartOrchestrationRuntimeStatusTests.cs`.
- EventStore: `ProjectOrchestrationEventStoreTests.cs` (12 Fälle: Sequenz, Batchgrenzen, Reset/Recovery-Marker).
- Host/Manager: `ProjectOrchestrationSessionHostTests.cs` (15 Fälle), `ProjectOrchestrationPluginSwitchTests.cs`, `ProjectOrchestrationPluginSwitchFailsafeTests.cs`, `ProjectOrchestrationPluginSwitchDurableResetTests.cs`, `ProjectOrchestrationDisposeBudgetTests.cs`, `ProjectOrchestrationPluginBindingTests.cs`, `UserPromptEnqueueTests.cs` (alle unter `src/Softwareschmiede.Tests/Infrastructure/Orchestration/`).
- Zertifizierung: umfangreich — `DevinOrchestrationCertificationTests.cs`, `DevinOrchestrationCertifierTests_HostWireProbeValidation.cs`, `DevinActivationProbeTests_ContractToolset.cs`, `CopilotOrchestrationCertificationTests.cs`, `RealDevinOrchestrationChainTests.cs`, `RealCopilotOrchestrationChainTests.cs` u. a.
- Aktivierungsgate: `ScmProcessingModeServiceTests.cs`, `ScmProcessingModeChangePhaseTests.cs`, `ScmProcessingModeDevinExecutableOverrideTests.cs` (`src/Softwareschmiede.Tests/Application/Services/`).

**Lücken (Negativbefunde, per grep verifiziert):**

- **Kein Test reproduziert den Catch-Block-Escape aus Punkt 5**: Es existiert kein Test, der eine Ausnahme in `TeardownSessionAsync`/`RecordLifecycleAuditAsync`/`RecordTranscriptAsync` innerhalb des Fehlerpfads der Host-Schleife injiziert und den Tod der Schleife bzw. eine automatische Wiederbelebung prüft (`grep` nach `database is locked`/`SqliteException`/`RunTask.IsCompleted` in den Host-/Manager-Tests: Treffer nur in `ProjectOrchestrationSessionHostTests.cs`/`ProjectOrchestrationPluginSwitchTests.cs` für `RunPendingWorkRescan`/`RestoreSessions`-Pfade, nicht für den Crash-durch-Cleanup-Fall).
- **Kein Test zur SQLite-Lock-Resilienz im Produktivcode**: Der `SqliteBusyTimeoutInterceptor` existiert nur als Integrationstest-Hilfsmittel; es gibt keinen Test, der konkurrierende Schreibzugriffe der produktiven Konfiguration (ohne busy_timeout) prüft, und keinen Test, der ein Retry bei `SQLITE_BUSY` verlangt.
- **Kein Test, der die End-to-End-Abholfähigkeit bei der Aktivierung verlangt** (Pull gegen Status-Server mit Smart-Consumer-Art) — die Zertifizierungstests prüfen ausschließlich Prozessmodell/MCP-Vertrag gegen Testserver.
- Kein Test für eine zeit- oder wiederholungsgetriebene Wiederbelebung toter Hosts (konsistent damit, dass der Mechanismus nicht existiert).

---

## Zusammenfassung der zentralen Belege

1. Pull fail-closed ohne Unterscheidung: jede `ScmWorkOrderPullApiException` gilt als transient (`ScmSmartWorkOrderPullService.cs` Zeilen 234–235) — Endlos-Retry im 60-s-Takt, generischer Anwendertext ohne konkrete Ursache, keine Eskalation.
2. Aktivierungszertifizierung prüft nachweislich nicht die Abholfähigkeit: kein Bezug zu Relay-Token/Consumer-Art/Pull-Endpunkt in keinem Certifier (grep-Negativbefund); MCP-Vertrag wird gegen lokalen Testserver geprüft.
3. „Kontrollierter Neustart" ist nicht garantiert: ungeschützte DB-/Cleanup-Operationen im catch-Block der Host-Schleife (`ProjectOrchestrationSessionHost.cs` Zeilen 396–414) können die Schleife tödlich verlassen; kein Watchdog, kein periodischer Rescan — Wiederbelebung nur ereignisgetriggert (`ProjectOrchestrationHostRegistry.cs` Zeilen 53–58) oder per App-Neustart.
4. SQLite produktiv ohne busy_timeout/WAL/Retry (`App.xaml.cs` Zeile 295); einzige Busy-Timeout-Behandlung ist Testcode (`SqliteBusyTimeoutInterceptor.cs`).
5. Batching ist implementiert (≤32 Ereignisse/≤1 MiB je gemeinsamem Prompt, `ProjectOrchestrationEventStore.cs` Zeilen 144–148, `OrchestrationPromptComposer.BuildBatchPrompt`).
