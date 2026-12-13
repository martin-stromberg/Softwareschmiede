# Testergebnisse – Schritt 5 (Interner MCP-Server)

## Neue Tests dieses Schritts

### `src/Softwareschmiede.Tests/Application/Services/OrchestrationMcpToolServiceTests.cs` (14 Tests)

- Idempotenz: Replay gespeicherter Ergebnisse bei gleicher requestId+Payload; `IDEMPOTENCY_CONFLICT` bei abweichender Payload — testbewiesen.
- Vertragsvalidierung: unbekannte Felder (u. a. vertragswidriges `projectId`) → `VALIDATION_FAILED`.
- Projektgrenze: fremde Aufgaben → `NOT_FOUND` (keine projektübergreifenden Eingriffe).
- Payloadgrenzen: `promptText` > 64 KiB → `PAYLOAD_TOO_LARGE`.
- Pause: mutierende Werkzeuge bei pausierter Projektorchestrierung → `PAUSED`; befristete Pause endet automatisch.
- Bestätigungsschranke: `CONFIRMATION_REQUIRED` mit `confirmationId`/`expiresAt`, keine Ausführung ohne Bestätigung, einmalige Verwendung (Zweitverwendung erneut `CONFIRMATION_REQUIRED`), `CONFIRMATION_EXPIRED` nach Verfall — testbewiesen.
- `stop_cli` ohne laufende Ausführung: idempotent erfolgreich (`state:"notRunning"`).
- Audit-Korrelation: serverseitige BatchId unbeeinflusst von LLM-`_meta` (Manipulationsfestigkeit testbewiesen); Redaktion geheimnisartiger Werte testbewiesen.
- `list_project_events`: afterSequence-Paging (`hasMore`/`nextAfterSequence`), Limit-Klemmung auf 100 statt Ablehnung, Rohnutzlast nur bei `includeRawPayload` inklusive `rawPayloadTruncated`+SHA-256.

### `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationMcpServerTests.cs` (6 Tests, echter Loopback-HTTP-Stack)

- Moderner `server/discover`-Handshake: `resultType:"complete"`, `supportedVersions`; `tools/list` enthält alle elf Vertragswerkzeuge — testbewiesen.
- Legacy-`initialize`-Fallback inklusive `notifications/initialized` (HTTP 202) — testbewiesen.
- `UNAUTHORIZED` bei fehlendem/ungültigem Token; `TOKEN_REVOKED` nach Session-Ende — testbewiesen.
- Hash-only-Ablage des Tokens (64 Hex-Zeichen, kein Klartext in der Datenbank) — testbewiesen.
- Vollständiger `tools/call`-Pfad über HTTP mit vertraglichem Ergebnisformat und Audit inklusive serverseitiger Batch-Korrelation — testbewiesen.
- Loopback-only-Bindung (`http://127.0.0.1`) — testbewiesen.

### `src/Softwareschmiede.IntegrationTests/Infrastructure/OrchestrationMcpServerMigrationTests.cs` (2 Tests)

- Migration `20261213072145_AddOrchestrationMcpServer` legt alle drei Tabellen, beide neuen Spalten und den Token-Hash-Index an; Vollmigration bis aktueller Stand erfolgreich.

## Testläufe

| Lane | Ergebnis |
|---|---|
| `dotnet test src/Softwareschmiede.Tests --filter "FullyQualifiedName~OrchestrationMcp"` | 20/20 bestanden |
| `dotnet test src/Softwareschmiede.Tests --filter "Category!=OsInterface"` (stabile Lane, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`) | **3309 bestanden, 0 Fehler, 3 übersprungen** |
| `dotnet test src/Softwareschmiede.IntegrationTests --filter "FullyQualifiedName~MigrationTests"` | 20/20 bestanden (inkl. 2 neuer) |
| `dotnet format Softwareschmiede.slnx --verify-no-changes` | sauber (Exit 0) |

## Bewusste Einschränkung (transparent dokumentiert)

Die Ende-zu-Ende-Zertifizierung aus Schritt 1 (`CopilotOrchestrationCertifier`) ist eng an den
kontrollierten Probe-Testserver gebunden (fest kodierte Werkzeugantworten, Request-Inspektion).
Beide Handshake-Pfade sowie der vollständige `tools/call`-Pfad sind gegen den **realen** Server
über die obigen HTTP-Ende-zu-Ende-Tests zertifiziert; die vollständige CLI-getriebene
Zertifizierung (echter Copilot-Prozess gegen den realen Server statt den Probe-Server) bleibt
ein offener Punkt für Schritt 6, in dem die Orchestrierungs-Session ohnehin produktiv verdrahtet
wird. Die Schritt-1-Zertifizierung selbst läuft unverändert grün (in der stabilen Lane enthalten).
