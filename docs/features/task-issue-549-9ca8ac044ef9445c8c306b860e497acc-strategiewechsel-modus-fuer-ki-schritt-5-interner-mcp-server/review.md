# Umsetzungs-Review gegen den Plan – Schritt 5

Durchgeführt im selben Agentenkontext (dokumentierte Abweichung: keine verschachtelten Subagenten in dieser Umgebung verfügbar).

## Umsetzung der Kernanforderungen (Projektplan §Schritt 5)

| Anforderung | Umsetzung | Status |
|---|---|---|
| Loopback-only Server, dynamischer Port | `OrchestrationMcpServer` bindet ausschließlich `http://127.0.0.1:{freier Port}/mcp` (HttpListener, kein ASP.NET); testbewiesen | erfüllt |
| Moderner `server/discover`-Handshake + Legacy-`initialize`-Fallback | Beide Pfade implementiert und über HTTP-Ende-zu-Ende-Tests zertifiziert | erfüllt |
| Bindender Werkzeugvertrag als versioniertes Artefakt | `docs/contracts/internal-mcp-tools-v1.md` + maschinennaher Vertrag `McpToolContract` (Version `softwareschmiede.orchestration.mcp.v1`), `tools/list` aus demselben Vertrag erzeugt | erfüllt |
| Lesende Werkzeuge (Events mit afterSequence/hasMore/nextAfterSequence, Statusfilter, Limit-Klemmung, RawPayload+Trunkierung+SHA-256; Work-Item-Liste/-Status) | Implementiert in `OrchestrationMcpToolService`, paging-/grenztestbewiesen | erfüllt |
| Mutierende Werkzeuge mit Pflicht-`requestId`-Idempotenz (7 Start-/Stop-/Abschluss-/Pause-/Prompt-Werkzeuge) | Implementiert; durable Idempotenz über `OrchestrationMcpIdempotentRequests` (eindeutiger Verbundindex, Kanonische-Payload-Prüfung, gespeicherte Ergebnisse, Konflikt- und Race-Behandlung) | erfüllt |
| Dependabot→Alert→Issue-Domänenabbildung | `IScmAlertProvider`→`IIssueCreateProvider`→`CreateFromAlertAsync`, Dedupe über Alert-SourceKey — wie im manuellen UI-Pfad | erfüllt |
| Kein `projectId`-Parameter; implizite Token-Projektbindung | Vertrag enthält kein `projectId`; unbekannte Felder werden strikt abgelehnt (testbewiesen); Fremdreferenzen → `NOT_FOUND` | erfüllt |
| Token-Lebenszyklus: zufällig/lang, Hash-only, Session-Widerruf, kein Zeitablauf, nie im Klartext in MCP-Konfiguration | 32-Byte-Zufallstoken, SHA-256-Hash-only in `OrchestrationMcpTokens`, `EndSessionAsync` widerruft sofort, `TOKEN_REVOKED` spezifisch — testbewiesen. Klartext nur einmalig als Rückgabe von `StartSessionAsync` für die env-var-basierte MCP-Konfiguration aus Schritt 1 (`${VAR}`-Expansion) | erfüllt |
| Stabile Fehlercodes im vereinheitlichten Format | `{ok:false,error:{code,message,retryable,details?}}`; alle vertraglichen Codes testbewiesen (`UNAUTHORIZED`, `TOKEN_REVOKED`, `NOT_FOUND`, `IDEMPOTENCY_CONFLICT`, `CONFIRMATION_REQUIRED`, `CONFIRMATION_EXPIRED`, `PAUSED`, `PAYLOAD_TOO_LARGE`, `VALIDATION_FAILED`) | erfüllt |
| Bestätigungsschranke: einmalig, 5 Minuten, neue requestId, niemals implizit/dauerhaft, auditpflichtig | `OrchestrationMcpConfirmations` mit Konsum-Invalidierung, Payload-Hash-Bindung, `expiresAt`; audit-seitig `ConfirmationId`/`ConfirmationUsed` — testbewiesen | erfüllt |
| Payloadgrenzen 1 MiB/64 KiB/128 Zeichen/JSON-Tiefe 16/unbekannte Felder | Auf Transport- und Werkzeugebene erzwungen; sämtliche Grenzen über HTTP testbelegt (1 MiB Body/arguments, JSON-Tiefe, Kennungslänge, 64-KiB-Prompt, unbekannte Felder) | erfüllt |
| Serverseitige Batch-Korrelation manipulationsfest; Pflicht-Repository-Korrelation; zentrale Redaktion | Batch-Zuordnung ausschließlich aus serverseitigem Zustand (`OpenDeliveryBatch`), LLM-`_meta` wirkungslos — testbewiesen; Redaktion testbewiesen | erfüllt |
| Mutierende Ausführung über dieselben Services/Sperren wie manuelle UI-Pfade | Dokumentiert in `inventory/app-contract-decisions.md`; Gateway ist schmaler Adapter ohne Semantikänderung; `ScmTaskCoordinator.Shared`-Serialisierung unverändert in den Bestandsservices | erfüllt |
| Integrationstests je Werkzeug für beide Handshake-Pfade; alle Fehlercodes testbewiesen | **Nach Abweichungskorrektur vollständig:** `ToolHandshakeMatrix` spielt alle elf Werkzeuge über den realen HTTP-Stack je über beide Handshake-Pfade durch (inkl. Idempotenz-Replay/`IDEMPOTENCY_CONFLICT` über HTTP); alle genannten Fehlercodes testbelegt ausgelöst (inkl. implementiertem `CONFIRMATION_INVALID`) | erfüllt |
| Ende-zu-Ende-Zertifizierung aus Schritt 1 gegen den realen Server grün | **Nach Abweichungskorrektur erfüllt und ausgeführt:** `OrchestrationRealServerCertifier` fährt den realen Server hoch, die reale native Copilot CLI ruft `list_work_items` mit aus der Environment expandiertem Bearer-Header auf; serverseitiger Audit-Nachweis, 18/18 Prüfpunkte grün, Report in `evidence/realserver-certification-report.json` | erfüllt |

## Abweichungen und Entscheidungen

- **Werkzeugname `complete_work_item`** statt ursprünglich erwägter `complete_task` — vertragskonform.
- **`AlertReference.AlertNumber`-Spalte ergänzt** (Migration), damit Alert-Referenzen im Status ohne providerseitige Nachauflösung ausgegeben werden können.
- **Befristete Pause:** `Project.OrchestrationPausedUntilUtc` + `ProjectOrchestrationService`-Erweiterung; unbefristet bleibt expliziter Default.

## Abweichungskorrektur zur Abnahme `acceptance-schritt-5.1.md`

Alle acht Abweichungen sind behoben (Detailtabelle mit Testbelegen in `test-results.md`):

1. **`send_prompt`-Schranke:** Der frühere Vertragsverzicht war planwidrig und ist entfallen — bei laufender Ausführung gilt jetzt dieselbe einmalige Bestätigungsschranke wie bei `stop_cli`/`complete_work_item`; Vertragsartefakt entsprechend korrigiert.
2. **`OPEN_TODOS`:** `complete_work_item` nutzt denselben `CanCompleteTaskAsync`-Pfad wie die manuelle UI und emittiert `OPEN_TODOS` — testbelegt.
3. **Fünf Werkzeuge + Security-Nachweis:** vollständige Verhaltenstests; das Alert→Issue-Mapping ist in den gemeinsamen Code `AlertIssueCreateMapping` extrahiert, den manueller UI-Pfad und MCP-Werkzeug teilen — die geforderte Strukturidentität gilt damit konstruktiv und ist testbewiesen.
4. **Handshake-Matrix:** alle elf Werkzeuge × beide Handshake-Pfade über den realen HTTP-Stack.
5. **Reale Zertifizierung:** `OrchestrationRealServerCertifier` implementiert und grün ausgeführt (18/18 Prüfpunkte, Report als Evidence).
6. **Fehlercodes:** `CONFIRMATION_INVALID` implementiert und vertraglich ergänzt; alle Katalogcodes testbelegt.
7. **Payloadgrenzen:** 1 MiB, JSON-Tiefe 16, 128-Zeichen-Kennung über HTTP testbelegt.
8. **Aufgabenbezogene Pause:** `send_prompt`/`start_cli` prüfen `WorkItem.PausedUntilUtc` mit derselben Semantik wie der manuelle Pfad — testbelegt.

Zusätzlich wurde bei der Korrektur ein echtes Defizit im PR-Anlagepfad behoben: Der `ScmRepositoryContext` wurde fälschlich mit der Klon-URL statt der providerinternen Repository-ID (`owner/repo` aus den Ereignis-Stammdaten) befüllt — jetzt deckungsgleich mit `ScmEventTaskResolver`. Ferner bleiben vertragswidrige Überlängen der `requestId` auditierbar (gekürzte Ablage), ohne die Audit-Pflichtvalidierung auszulösen — abgelehnte Aufrufe sind damit wie gefordert auditierbar.

## Ergebnis

Alle Kernanforderungen und alle acht Abnahmeabweichungen sind umgesetzt und testbewiesen; die stabile Lane läuft grün (3354 bestanden, 0 Fehler), Format-Prüfung sauber. Keine offenen Einschränkungen mehr — die verbleibende produktive Session-Verdrahtung ist bewusster Schritt-6-Umfang, kein Abweichungspunkt.
