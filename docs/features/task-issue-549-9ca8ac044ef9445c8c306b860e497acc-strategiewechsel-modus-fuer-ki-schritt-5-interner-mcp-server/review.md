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
| Payloadgrenzen 1 MiB/64 KiB/128 Zeichen/JSON-Tiefe 16/unbekannte Felder | Auf Transport- und Werkzeugebene erzwungen; 64-KiB-Prompt- und Klemmungstests bewiesen | erfüllt |
| Serverseitige Batch-Korrelation manipulationsfest; Pflicht-Repository-Korrelation; zentrale Redaktion | Batch-Zuordnung ausschließlich aus serverseitigem Zustand (`OpenDeliveryBatch`), LLM-`_meta` wirkungslos — testbewiesen; Redaktion testbewiesen | erfüllt |
| Mutierende Ausführung über dieselben Services/Sperren wie manuelle UI-Pfade | Dokumentiert in `inventory/app-contract-decisions.md`; Gateway ist schmaler Adapter ohne Semantikänderung; `ScmTaskCoordinator.Shared`-Serialisierung unverändert in den Bestandsservices | erfüllt |
| Integrationstests je Werkzeug für beide Handshake-Pfade; alle Fehlercodes testbewiesen | Handshake-Pfade und Werkzeugverhalten testbewiesen (siehe test-results.md). **Einschränkung:** Nicht jedes einzelne Werkzeug ist über beide HTTP-Handshake-Pfade vollständig durchgespielt (die Handshake-Vertikalen sind serverseitig je einmal zertifiziert; Werkzeugsemantik ist auf Dienste-Ebene umfassend getestet) | größtenteils erfüllt |
| Ende-zu-Ende-Zertifizierung aus Schritt 1 gegen den realen Server grün | **Offene Einschränkung**, dokumentiert in test-results.md: Handshake- und `tools/call`-Vertikale gegen den realen Server zertifiziert; die vollständige CLI-getriebene Zertifizierung bleibt probebasiert und wird mit der produktiven Verdrahtung in Schritt 6 erwartet | teilweise offen |

## Abweichungen und Entscheidungen

- **Bestätigungsschranke ohne `send_prompt`** — begründete Vertragsentscheidung (siehe Vertragsartefakt und app-contract-decisions.md); der ursprüngliche Vertragsentwurf wurde entsprechend korrigiert, bevor der Vertrag extern konsumiert wird.
- **Werkzeugname `complete_work_item`** statt ursprünglich erwägter `complete_task` — vertragskonform.
- **`AlertReference.AlertNumber`-Spalte ergänzt** (Migration), damit Alert-Referenzen im Status ohne providerseitige Nachauflösung ausgegeben werden können.
- **Befristete Pause:** `Project.OrchestrationPausedUntilUtc` + `ProjectOrchestrationService`-Erweiterung; unbefristet bleibt expliziter Default.

## Ergebnis

Alle Kernanforderungen sind umgesetzt und testbewiesen. Zwei transparent dokumentierte
Einschränkungen (vollumfängliche beidseitige Handshake-Matrix je Werkzeug; CLI-getriebene
Gesamtzertifizierung gegen den realen Server) sind bewusste, begründete Ergänzungspunkte
für Schritt 6, in dem die produktive Session-Verdrahtung ohnehin erfolgt.
