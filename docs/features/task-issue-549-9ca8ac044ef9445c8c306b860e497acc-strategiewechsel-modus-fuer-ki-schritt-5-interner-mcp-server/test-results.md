# Testergebnisse – Schritt 5 (Interner MCP-Server)

Stand nach der Abweichungskorrektur zur Abnahme `acceptance-schritt-5.1.md` (alle acht Abweichungen behoben, siehe Abschnitt „Abweichungskorrekturen" unten).

## Testläufe

| Lane | Ergebnis |
|---|---|
| Vollständiger Build vor jeder Lane | erfolgreich, 0 Fehler, 0 Warnungen |
| `dotnet test src/Softwareschmiede.Tests --filter "Category!=OsInterface"` (stabile Lane, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`) | **3354 bestanden, 0 Fehler, 3 plattformbedingt übersprungen** |
| `dotnet test src/Softwareschmiede.Tests --filter "FullyQualifiedName~OrchestrationMcp"` | 65 bestanden, 0 Fehler, 1 übersprungen (der Umgebungs-Gate der realen Zertifizierung) |
| `dotnet format Softwareschmiede.slnx --verify-no-changes` | sauber (Exit 0) |

## Neue Tests dieses Schritts

### `src/Softwareschmiede.Tests/Application/Services/OrchestrationMcpToolServiceTests.cs` (Service-Ebene mit Fake-Gateway/Fake-PluginManager)

**Bestand aus der Erstumsetzung:**

- Idempotenz: Replay gespeicherter Ergebnisse bei gleicher requestId+Payload; `IDEMPOTENCY_CONFLICT` bei abweichender Payload.
- Vertragsvalidierung: unbekannte Felder (u. a. vertragswidriges `projectId`) → `VALIDATION_FAILED`.
- Projektgrenze: fremde Aufgaben → `NOT_FOUND`.
- Payloadgrenzen: `promptText` > 64 KiB → `PAYLOAD_TOO_LARGE`.
- Pause: mutierende Werkzeuge bei pausierter Projektorchestrierung → `PAUSED`; befristete Pause endet automatisch.
- Bestätigungsschranke: `CONFIRMATION_REQUIRED` mit `confirmationId`/`expiresAt`, keine Ausführung ohne Bestätigung, einmalige Verwendung, `CONFIRMATION_EXPIRED` nach Verfall.
- `stop_cli` ohne laufende Ausführung: idempotent erfolgreich (`state:"notRunning"`).
- Audit-Korrelation: serverseitige BatchId unbeeinflusst von LLM-`_meta`; Redaktion geheimnisartiger Werte.
- `list_project_events`: afterSequence-Paging, Limit-Klemmung auf 100, Rohnutzlast nur bei `includeRawPayload` mit `rawPayloadTruncated`+SHA-256.

**Neu in der Abweichungskorrektur:**

- `send_prompt` bei laufender Ausführung: `CONFIRMATION_REQUIRED` ohne Bestätigung; mit `confirm`+`confirmationId` wird zugestellt — Schranke testbewiesen.
- `start_issue_task`/`start_security_issue_task`/`start_pull_request_task`/`start_cli`/`complete_work_item`: vollständige Verhaltenstests (Anlage, Dedupe/Idempotenz-Replay, Fehlerfälle, `ALREADY_ACTIVE` bei `start_cli`).
- Security-Nachweis: aus dem normalisierten Dependabot-Ereignis entsteht über `start_security_issue_task` exakt dieselbe Aufgaben-/Issue-Struktur wie im manuellen Pfad — beide Wege nutzen denselben gemeinsamen Mapping-Code `AlertIssueCreateMapping` (der manuelle UI-Pfad wurde darauf umgestellt, Duplikat-Code entfernt); die Testfixture vergleicht Titel/Body/Alert-Referenz-Felder 1:1. Duplikatfall (bereits verknüpfter Alert) und Fehlerfälle testbewiesen.
- `complete_work_item` mit offenen To-dos → `OPEN_TODOS` testbelegt.
- `CONFIRMATION_INVALID` testbelegt für: unbekannte Kennung, bereits verwendete Kennung, Kennung eines anderen Werkzeugs, Payload-Abweichung.
- Aufgabenbezogene Pause: pausiertes WorkItem (`PausedUntilUtc`) → `PAUSED` bei `send_prompt` und `start_cli`; nach Ablauf der Frist wieder zulässig.
- Kennungsgrenze: `requestId` > 128 Zeichen → `VALIDATION_FAILED` (Audit des abgelehnten Aufrufs bleibt über gekürzte Kennung schreibbar).
- Weitere Fehlercodes testbelegt: `NOT_RUNNING` (send_prompt ohne laufende Ausführung), `PROJECT_CONFLICT` (archiviertes/inaktives Projekt), `INTERNAL_ERROR` (Gateway-Ausnahme).

### `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationMcpServerTests.cs` (echter Loopback-HTTP-Stack)

**Bestand aus der Erstumsetzung:**

- Moderner `server/discover`-Handshake, Legacy-`initialize`-Fallback inkl. `notifications/initialized` (HTTP 202).
- `UNAUTHORIZED` bei fehlendem/ungültigem Token; `TOKEN_REVOKED` nach Session-Ende; Hash-only-Ablage.
- Vollständiger `tools/call`-Pfad über HTTP; Loopback-only-Bindung.

**Neu in der Abweichungskorrektur:**

- **Handshake-Matrix je Werkzeug** (`ToolHandshakeMatrix`, MemberData-Theorie): alle **elf** Vertragswerkzeuge werden über den realen HTTP-Stack jeweils über **beide** Handshake-Pfade (modern `server/discover` und Legacy `initialize`) aufgerufen — inklusive vertraglichem Ergebnisformat und, bei den mutierenden Werkzeugen, Idempotenz-Replay und `IDEMPOTENCY_CONFLICT` über HTTP.
- Payloadgrenzen über HTTP testbelegt: Body > 1 MiB → HTTP 413/`PAYLOAD_TOO_LARGE`; `arguments` > 1 MiB → `PAYLOAD_TOO_LARGE`; JSON-Tiefe > 16 → Ablehnung; `requestId` > 128 Zeichen → `VALIDATION_FAILED` über HTTP.

### Ende-zu-Ende-Zertifizierung gegen den realen Server (Abweichung 5 — behoben)

`CopilotOrchestrationCertificationTests.RealCopilotCli_ToolCallAgainstRealOrchestrationMcpServer_Succeeds` (Category `OsInterface`, Umgebungs-Gate `SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION=1` wegen Modellverbrauch) fährt den realen `OrchestrationMcpServer` auf dem Loopback hoch, startet die **reale native Copilot CLI** mit der MCP-Konfiguration, in der der Bearer-Header ausschließlich als Environment-Referenz steht und zur Laufzeit aus der Prozessumgebung expandiert wird, und lässt das Modell `list_work_items` aufrufen. Der Nachweis ist nicht modellseitig, sondern serverseitig über die durable Audit-Spur erbracht.

**Ausgeführt und grün** (zwei Läufe, je ~12 s): **18/18 Prüfpunkte bestanden**, darunter:

- `real-server-modern-discover` / `real-server-legacy-initialize` — beide Handshake-Pfade am realen Server autorisiert
- `native-executable` — native `copilot.exe` (Version 1.0.125), kein npm-/cmd-Shim
- `mcp-token-reference` — Bearer-Wert nur in der Kindprozessumgebung, nie in der MCP-Konfigurationsdatei
- `real-server-tool-call-audited` — der reale Server führte den `tools/call` der realen CLI autorisiert aus und auditierte ihn durable
- `audit-error-format-untouched` — kein Werkzeugaufruf der Session im Fehlerzustand
- `no-permission-escalation` — 0 Berechtigungsanfragen
- `token-not-in-session-files`, `token-revoked-after-session` (TOKEN_REVOKED), `process-tree-ended`

Maschineller Report: `evidence/realserver-certification-report.json` (token-/geheimnisfrei).

### `src/Softwareschmiede.IntegrationTests/Infrastructure/OrchestrationMcpServerMigrationTests.cs` (2 Tests)

- Migration `20261213072145_AddOrchestrationMcpServer` legt alle drei Tabellen, beide neuen Spalten und den Token-Hash-Index an; Vollmigration bis aktueller Stand erfolgreich.

## Abweichungskorrekturen zur Abnahme `acceptance-schritt-5.1.md`

| # | Abweichung | Korrektur | Testbeleg |
|---|---|---|---|
| 1 | `send_prompt` ohne Bestätigungsschranke | Schranke implementiert: bei laufender Ausführung `CONFIRMATION_REQUIRED` → einmalige `confirmationId`; Vertragsartefakt und Projektplan-Anforderung deckungsgleich korrigiert (die frühere „bewusste Ausnahme" ist entfallen) | `SendPrompt_RunningExecution_RequiresSingleUseConfirmation` u. a. |
| 2 | `OPEN_TODOS` unerreichbar | `complete_work_item` prüft offene To-dos über denselben `CanCompleteTaskAsync`-Pfad wie die manuelle UI und emittiert `OPEN_TODOS` (inkl. Race-Fallback auf die Fehlermeldung des Abschlusspfads) | `CompleteWorkItem_OpenTodos_BlockedWithOpenTodos` |
| 3 | Keine Ausführungstests für 5 Werkzeuge, kein Security-Nachweis | Vollständige Verhaltenstests für alle fünf Werkzeuge; Security-Mapping in gemeinsamen Code `AlertIssueCreateMapping` extrahiert, den manueller UI-Pfad und MCP-Werkzeug teilen — Strukturidentität testbewiesen | siehe oben |
| 4 | Handshake-Matrix je Werkzeug fehlte | Alle 11 Werkzeuge × beide Handshake-Pfade über realen HTTP-Stack, inkl. Idempotenz-Replay/Konflikt über HTTP | `ToolHandshakeMatrix` |
| 5 | Keine Zertifizierung gegen realen Server | `OrchestrationRealServerCertifier` + Test; **ausgeführt und grün**, 18/18 Prüfpunkte, Report in `evidence/` | siehe oben |
| 6 | Fehlercodes nicht testbelegt; `CONFIRMATION_INVALID` fehlte | `CONFIRMATION_INVALID` implementiert (unbekannt/verwendet/falsches Werkzeug/Payload-Mismatch), im Vertragsartefakt ergänzt; `PROJECT_CONFLICT`, `NOT_RUNNING`, `ALREADY_ACTIVE`, `INTERNAL_ERROR`, `CONFIRMATION_INVALID` testbelegt | je ein Test pro Code |
| 7 | Payloadgrenzen nicht testbelegt | 1 MiB (Body + arguments), JSON-Tiefe 16, 128-Zeichen-Kennung — alles über HTTP testbelegt | 4 neue HTTP-Tests |
| 8 | Aufgabenbezogene Pause ungeprüft | `send_prompt`/`start_cli` prüfen `WorkItem.PausedUntilUtc` über dieselbe `IsCurrentlyPaused`-Semantik wie `DevelopmentProcessService.ThrowIfPaused` | 2 neue Tests |

## Klassischer Modus

Unverändert: Bestandstests laufen in der stabilen Lane vollständig grün (3354/0). Die einzige Änderung am manuellen Pfad ist die Extraktion des Alert→Issue-Mappings in gemeinsamen Code ohne Semantikänderung (Bestandstests des UI-Pfads unverändert grün).
