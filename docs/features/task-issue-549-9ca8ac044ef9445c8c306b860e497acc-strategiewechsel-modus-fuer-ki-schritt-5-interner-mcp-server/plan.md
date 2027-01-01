# Umsetzungsplan: Interner MCP-Server (Schritt 5)

## Scope-Klärung

**Verarbeitungseinheit:** Eine projekt- und sessiongebundene Orchestrierungs-Session der Softwareschmiede. Jede MCP-Anfrage wird implizit über ihr Bearer-Token genau einem Projekt und genau einer Session zugeordnet.

**Auslösende Ereignisse:** JSON-RPC-POSTs eines zugelassenen Orchestrierungs-Agenten an `http://127.0.0.1:{dynamischerPort}/mcp`; Session-Start/Neustart und Session-Ende der späteren produktiven Orchestrierung; Batch-Zustellungsübergänge des projektbezogenen Ereignisspeichers.

**Erwartete Wirkung:** Der Agent kann ausschließlich die vertraglich freigegebenen Lese- und Aktionswerkzeuge aufrufen. Mutierende Werkzeuge wirken über dieselben Services wie die manuellen Aktionen, sind idempotent, audit-korreliert und bei gefährlichen Eingriffen in laufende KI-Ausführungen durch Einmal-Bestätigungen abgesichert.

**Noch nicht vorhandene Objekte:** Issue-/PR-/Security-Aufgaben werden über die bestehenden Domänenpfade erzeugt, wenn keine eindeutige Aufgabe existiert; vorhandene Aufgaben werden dedupliziert wiederverwendet; mehrdeutige oder konfliktbehaftete Repository-/Aufgabenzuordnungen werden ohne Wirkung abgelehnt. Kein automatisches Löschen oder Archivieren.

**Scope-Ausschlüsse:** Keine UI-Änderung, kein produktiver Batch-Zustellungspfad, kein Session-zu-Session-Kanal, keine App-eigene Kontextkomprimierung, kein MCP-Recht zum Aufgabenlöschen oder PR-Ablehnen. Diese Ausschlüsse sind bereits verbindliche Projektentscheidungen und bedürfen keiner erneuten Anwenderfrage. Status: bestätigt (Projektplan, 2026-12-13).

## Architektur

1. **Versionierter Vertrag** `docs/contracts/internal-mcp-tools-v1.md`: vollständige Werkzeugliste, Parameter, Ergebnisse, Fehlercodes, Idempotenz, Bestätigungssemantik, Tokenmodell, Payloadgrenzen und Ereignisabruf. Der Vertrag enthält kein `projectId`-Argument.
2. **Produktiver Server** unter `src/Softwareschmiede/Infrastructure/Orchestration/Mcp/`:
   - `InternalMcpServerService` als singleton/gehosteter loopback-only HTTP-Listener auf dynamischem Port, Endpunkt `/mcp`.
   - Session-API für Schritt 6: StartSession erzeugt Token und persistiert nur dessen SHA-256-Hash; EndSession widerruft sofort; Open/CloseDeliveryBatch führt den serverseitigen aktuellen Batchkontext.
   - JSON-RPC-Dispatcher für `server/discover`, `initialize`, `notifications/initialized`, `tools/list`, `tools/call`.
3. **Durable Sicherheitsdaten** (nie Klartext-Token):
   - `OrchestrationMcpToken`: Hash, ProjectId, SessionId, CreatedUtc, RevokedUtc.
   - `OrchestrationMcpIdempotentRequest`: ProjectId, SessionId, ToolName, RequestId, CanonicalPayload, ResponseJson, CreatedUtc; Unique-Key über Session/Tool/Request.
   - `OrchestrationMcpConfirmation`: einmalige Kennung, ProjectId, SessionId, WorkItemId, ToolName, ExpiresUtc, ConsumedUtc.
   - `Project.OrchestrationPausedUntilUtc` für befristete projektbezogene Pausen.
   - EF-Core-Migration mit nicht zerstörerischen Defaults.
4. **Validation/Protokollschranke:** maximale Requestgröße 1 MiB, Response-Budget 1 MiB, JSON-Tiefe 16, unbekannte Argumentfelder ablehnen, requestId/Kennungen maximal 128 Zeichen, promptText maximal 64 KiB UTF-8. Externe Schnittstelle validiert nur Syntax/Pflichtfelder; fachliche Wertebereiche bleiben bei Domain/Services.
5. **Tool-Ausführung** in einem scoped `OrchestrationMcpToolService` pro Aufruf:
   - Read-only: Ereignisse seitenweise aus `ProjectOrchestrationEvents` in lokaler Sequenzreihenfolge; WorkItems mit Status-, Live-Run-, Pausen-, Prompt- und Referenzfeldern.
   - Start Issue/PR: Repository über Plugin-`GetEventRepositoryAsync` und exakte Node-ID auflösen, Daten mit `ReadIssueAsync`/`ReadPullRequestAsync` laden, vorhandene eindeutige Aufgabe wiederverwenden oder über dieselben Create-Pfade anlegen; danach denselben koordinierten Startpfad verwenden.
   - Security: Alert über `IScmAlertProvider` nach `alertNumber`/`alertNodeId` anreichern, bestehendes SourceKey-Duplikat wiederverwenden, sonst `IIssueCreateProvider` mit demselben Titel-/Body-Aufbau wie der manuelle Pfad nutzen und `CreateFromAlertAsync` aufrufen; danach Startpfad.
   - CLI/Prompt/Completion: `DevelopmentProcessService`, `AiExecutionService`, `ICliSession.WritePromptAsync`; niemals `WaitingForSession` als Zustellung melden.
   - `set_project_pause`: bool + optionales Enddatum auf dem Projekt; abgelaufene befristete Pause gilt bei jeder Prüfung automatisch als beendet und wird lazy aufgeräumt.
6. **Sicherheitsschranke:** vor Ausführung von `send_prompt`, `stop_cli`, `complete_work_item` bei laufender KI `CONFIRMATION_REQUIRED` mit einmaliger ID und 5-Minuten-Ablauf. Nur neue `requestId` + `confirm=true` + passender `confirmationId` konsumiert sie atomar und führt aus.
7. **Idempotenz:** kanonische JSON-Serialisierung der validierten Argumente (stabile Property-Reihenfolge). Treffer mit gleichem Hash/Inhalt gibt die gespeicherte Response zurück; abweichender Inhalt ergibt `IDEMPOTENCY_CONFLICT`. Unique-Index sichert Rennen.
8. **Audit:** jeder angeforderte/verworfene/ausgeführte Toolaufruf wird in `ProjectOrchestrationAuditEntries` geschrieben, inklusive serverseitiger aktueller Batch-ID, Repository-Korrelation, RequestId, Bestätigungsinformation, Outcome/ErrorCode und technischer CorrelationId. MCP-`_meta`/Modell-Hinweise werden ausschließlich redigiert als ungeprüfte Hinweise eingebettet und ändern keine serverseitigen IDs. Token-Redaction ist zentral.
9. **App-Integration:** Registrierung in `App.xaml.cs` als Singleton + HostedService. Der Server startet loopback-only, aber ohne gültiges Token ist keine Aktion möglich. Schritt 1 kann später gegen denselben Endpunkt zertifizieren; der bestehende Testserver bleibt für negative Zertifizierungsszenarien erhalten.

## Verbindliches Fehler-/Ergebnismodell

Erfolg `{ok:true,...}`, Fehler `{ok:false,error:{code,message,retryable,details?}}`. MCP transportiert dieses Objekt als JSON-Text und structuredContent. Transportauth lehnt mit HTTP 401 und demselben Fehlerobjekt ab. `UNAUTHORIZED` für unbekannte/fehlerhafte Tokens; `TOKEN_REVOKED` für bekannte widerrufene Tokens. Kein `TOKEN_EXPIRED`.

## Akzeptanzszenarien

### Happy Path, vollständig über echte Protokollaufrufe

Ausgangszustand: Testprojekt mit aktivem Repository, providerseitiger Repository-Node-ID, noch keine Aufgabe zum Issue; Orchestrierungssession wurde kontrolliert gestartet und besitzt ein frisches Bearer-Token; ein projektbezogenes Ereignis ist durable im Speicher und einem offenen Batch zugeordnet.

1. `server/discover` mit gültigem Token ⇒ moderne capabilities; Legacy-`initialize` + `notifications/initialized` ⇒ kontrollierter Legacy-Pfad.
2. `tools/list` ⇒ exakt die zehn Vertragswerkzeuge, keine Delete-/PR-Reject-Werkzeuge, kein `projectId`.
3. `list_project_events` ohne `afterSequence` ⇒ erstes Ereignis mit lokaler Sequenz; `includeRawPayload=true` bei trunkierter Payload ⇒ `rawPayloadTruncated=true` plus korrektem SHA-256; `hasMore/nextAfterSequence` ermöglichen lückenlosen zweiten Abruf.
4. `start_issue_task` mit gültiger Repository-Node-ID und `issueNumber` ⇒ reale Provider-Fake-Domaindaten werden gelesen, Aufgabe entsteht über denselben Create-Pfad wie die manuelle Aufgabe, Start wird koordiniert angestoßen; Antwort enthält `created=true`, `deduplicated=false`, `started=true`, Status/Ausführungsstatus.
5. Wiederholung desselben Aufrufs mit derselben `requestId` und identischer Payload ⇒ byte-/feldgleiches gespeichertes Ergebnis, keine zweite Provider-/Startausführung. Dieselbe `requestId` mit geänderter Payload ⇒ `IDEMPOTENCY_CONFLICT`.
6. `list_work_items` und `get_work_item_status` zeigen dieselbe Aufgabe mit Lebenszyklus, Ausführung, Live-Run, Pause, geplantem Prompt und Issue-Referenz.
7. `send_prompt` an laufende Ausführung ⇒ zunächst `CONFIRMATION_REQUIRED` mit `confirmationId/expiresAt`; keine Zustellung. Wiederholung mit neuer `requestId`, `confirm=true`, Kennung ⇒ echte `WritePromptAsync`-Zustellung und `delivered`. Zweitverwendung der Kennung ⇒ `CONFIRMATION_INVALID`; nach 5 Minuten ⇒ `CONFIRMATION_EXPIRED`.
8. `set_project_pause` unbefristet/befristet wirkt dokumentiert; Promptversuch an pausierter Aufgabe ⇒ `PAUSED`.
9. `stop_cli` und `complete_work_item` folgen derselben Bestätigungslogik; offene To-dos bei Completion ⇒ `OPEN_TODOS`; nicht laufende CLI bei Stop ⇒ definiertes `NOT_RUNNING`-Ergebnis.
10. Session-Ende widerruft das Token; nächster Aufruf ⇒ `TOKEN_REVOKED`; nie bekanntes Token ⇒ `UNAUTHORIZED`.
11. Audit zeigt die Aktionen mit Projekt, Repository-Korrelation, Session, serverseitiger Batch-ID und RequestId. Ein im JSON-RPC-`_meta` gefälschter Korrelationshinweis ändert diese IDs nicht. Kein Audit-/Logeintrag enthält das Token.

### Negative und Randwerte

- Fremde Repository-Node-ID oder fremde `workItemId` ⇒ `NOT_FOUND`/`UNAUTHORIZED`, keine Wirkung im anderen Projekt.
- Repository-Konflikt/Mehrfachzuordnung ⇒ `PROJECT_CONFLICT`.
- `alertNumber` ohne auffindbaren/erzeugbaren Alert bzw. fehlende Provider-Berechtigung ⇒ definierter Fehler ohne Teilaufgabe; Duplikat über `AlertReference.SourceKey` ⇒ Dedup-Erfolg.
- `limit` über 100 wird auf 100 begrenzt; unbekanntes Argumentfeld ⇒ `VALIDATION_FAILED`.
- 1 MiB + 1 Byte Toolrequest ⇒ `PAYLOAD_TOO_LARGE`; 64 KiB + 1 Byte Prompt ⇒ `PAYLOAD_TOO_LARGE`; 129 Zeichen `requestId` ⇒ `VALIDATION_FAILED`; JSON-Tiefe 17 ⇒ `VALIDATION_FAILED`.
- Klassische Bestandstests bleiben unverändert grün.

## Querschnittsliste

- `Infrastructure/Orchestration/OrchestrationMcpTestServer.cs` und Copilot-Zertifizierungstests: Handshake-Erwartungen abgleichen, kein Bruch der Schritt-1-Nachweise.
- `AiExecutionService`/ACP-Transkript/CLI-Output: zentrale Token-Redaction einhängen; keine Tokenwerte in Aufzeichnungen.
- `App.xaml.cs` DI/HostedServices: produktiven Server registrieren, scoped Executor pro Request erzeugen.
- `SoftwareschmiedeDbContext` + Migrationen + Integrationstests: neue Entities/Feld bestandssicher migrieren.
- `ProjectOrchestrationService`: befristete Pause erweitern, ohne Schritt-4-Verhalten zu brechen.
- `ProjectDetailViewModel` Security-Pfad: Titel-/Body-Erstellung als Referenz in gemeinsame interne Helferlogik überführen oder exakt spiegeln; keine doppelte divergente Fachlogik.
- `ScmEventTaskResolver`/`WorkItemService`: Dedup-SourceKeys und Create-Pfade wiederverwenden, keine Parallelsemantik.
- `docs/contracts`, Help, README, Release Notes, changes.log: interne Schnittstelle als noch nicht öffentlich aktivierte Infrastruktur dokumentieren.

## Testplan

1. **Unit-Tests** für JSON-Tiefe, Schema-/Unknown-field-Validation, Canonical-Idempotenz, Payloadgrenzen, Tokenhash/Revocation, Bestätigungszustände, Pauseninterpretation, Redaction.
2. **Integrationstests gegen real gehosteten Server** in `Softwareschmiede.Tests` oder `Softwareschmiede.IntegrationTests` mit SQLite-Testdatenbank und echten HTTP-`tools/call`-Requests: beide Handshakes, alle zehn Tools, Idempotenz, Fehlercodes, Fremdprojekt, Audit, Security-Pfad, Event-Paging/Trunkierung. Provider und CLI werden kontrolliert gefakt, die App-/Domain-Services und HTTP-Schicht sind echt.
3. **Migrationstest** für neue Schemaobjekte und Bestandsdaten.
4. **Protokollabnahme** mit Seed-/Demo-Daten und Domain-Randwerten über echte `tools/call`-Requests gemäß Lifecycle-Regel für externe Schnittstellen.
5. **Format/Build/Tests:** `dotnet format Softwareschmiede.slnx --verify-no-changes`, vollständiger Build, stabile Lane ohne OsInterface mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, zusätzlich IntegrationTests. Kein Hintergrund-`dotnet test`.
6. **UI:** Keine UI-Änderung. FlaUI/Screenshot-Nachweis nicht anwendbar; dies wird in `review-usability.md` und `test-results.md` begründet. Reale End-to-End-Abnahme erfolgt stattdessen protokollbasiert vom externen MCP-Auslöser bis zur beobachtbaren Domänenwirkung.

## Offene Punkte

Keine.

## Implementierungsreihenfolge

1. Vertragsartefakt und Persistenzmodell/Migration.
2. Token-/Session-/Batch-/Idempotenz-/Confirmation-Infrastruktur.
3. HTTP-/JSON-RPC-Server und Validierung.
4. Tool-Executor und Domain-Integration.
5. App-DI und Redaction.
6. Tests in kleinen Iterationen, dann vollständige Lane.
7. Reviews, Dokumentation, Commit.
