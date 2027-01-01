# Übersetzte Anforderung: Interner MCP-Server (Schritt 5)

## Ausgangslage

GitHub-Issue #549 wird schrittweise umgesetzt. Die Schritte 1, 2 und 4 sind abgeschlossen und gemergt; dieser Branch baut darauf auf. Schritt 5 liefert die kontrollierte interne Schnittstelle, über die eine projektverankerte Orchestrierungs-KI ausschließlich die freigegebenen Aktionen der Softwareschmiede ausführen kann.

Maßgebliche Quellen sind der Projektplan `docs/projects/task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki/project-plan.md`, Abschnitt „Schritt 5“ vollständig, sowie die verbindlichen Vertragsentscheidungen in `inventory/app-contract-decisions.md` desselben Projektverzeichnisses.

## Verbindliches Ziel

Die Anwendung stellt einen internen MCP-Server bereit, der ausschließlich loopback-gebunden (`127.0.0.1`, dynamischer Port) und nicht öffentlich erreichbar ist. Er beherrscht den modernen `server/discover`-Handshake mit `supportedVersions`/`resultType` sowie den kontrollierten Legacy-Pfad `initialize`/`notifications/initialized`.

Kern ist ein versionierter, verbindlicher Werkzeugvertrag als eigenes Artefakt. Die Implementierung folgt diesem Vertrag. Projektbindung erfolgt implizit über das Bearer-Token; es gibt keinen frei wählbaren `projectId`-Parameter. Alle Repository- und Aufgabenreferenzen werden serverseitig gegen das token-gebundene Projekt geprüft. Fremde Referenzen werden mit `NOT_FOUND` oder `UNAUTHORIZED` ohne projektübergreifende Wirkung abgelehnt.

## Verbindliche Werkzeuge

### Read-only

1. `list_project_events` mit `afterSequence?`, `status?`, `limit?` (Default 50, Maximum 100 mit Begrenzung statt Ablehnung) und `includeRawPayload?` (Default false). Ergebnis: `events[]` im Mindestdatenvertrag aus Schritt 2 mit lokaler Zustellsequenz, `hasMore`, `nextAfterSequence`. Rohpayloads höchstens 256 KiB; trunkierte Payloads mit `rawPayloadTruncated=true` und SHA-256-Hash der vollständigen Originalpayload.
2. `list_work_items` mit `includeCompleted?` und `limit?`. Ergebnis je Aufgabe mindestens `workItemId`, Titel, Aufgabenart (Issue/Security/PR), Lebenszyklusstatus, Ausführungsstatus, Live-Run-Status, Pause, geplanter Prompt inklusive Zeitpunkt sowie fachliche Referenz.
3. `get_work_item_status` mit Pflicht-`workItemId`; gleiche Detailfelder. Fremde oder unbekannte Aufgabe ⇒ `NOT_FOUND`.

### Mutierend

Alle mutierenden Werkzeuge besitzen Pflicht-`requestId` als Idempotenzschlüssel:

- `start_issue_task`: `repositoryNodeId` plus mindestens eines von `issueNumber`/`issueNodeId`; Ergebnis `workItemId`, `created`, `deduplicated`, `started`, Status und Ausführungsstatus.
- `start_security_issue_task`: `repositoryNodeId`, Pflicht-`alertNumber`, optional `alertNodeId`; Ergebnis analog plus aufgelöster Alert-/Issue-Referenz. Der manuelle Security-Pfad wird vollständig abgebildet: Alert-Anreicherung, Issue-Erzeugung über den bestehenden Providerpfad, `CreateFromAlertAsync`, Berechtigungs-/Fehlerfall-/Duplikatsemantik über `AlertReference.SourceKey`; interner Pfad für nicht-plugin-erzeugte Alerts ist definiert.
- `start_pull_request_task`: `repositoryNodeId` plus mindestens eines von `pullRequestNumber`/`pullRequestNodeId`; Ergebnis analog.
- `start_cli`: bestehende, nicht pausierte, nicht beendete Aufgabe starten/wiederstarten; Ergebnis gestartet, `ALREADY_ACTIVE` oder `PAUSED`.
- `stop_cli`: CLI beenden; bei laufender KI-Ausführung Sicherheitsschranke; nicht laufende CLI ist definiertes `NOT_RUNNING`-Ergebnis, kein harter Fehler.
- `complete_work_item`: Aufgabe beenden; bei laufender KI-Ausführung Sicherheitsschranke; offene To-dos blockieren mit `OPEN_TODOS`.
- `set_project_pause`: `paused` Pflicht, optional `pausedUntilUtc`. `paused=true` ohne/mit explizit leerem Endzeitpunkt ist unbefristet und endet nur durch `paused=false`; gesetzter Endzeitpunkt begrenzt die Pause automatisch.
- `send_prompt`: `promptText` höchstens 64 KiB, bei laufender KI-Ausführung Sicherheitsschranke. Ergebnis unterscheidet echte Annahme/Zustellung (`delivered`/`accepted`) strikt von `WaitingForSession`/späterer Zustellung, `PAUSED` und `NOT_RUNNING`.

Bewusst nicht enthalten: Aufgaben löschen und PR-Ablehnen. Beide bleiben manuelle Eingriffe; PR-Ablehnen erfolgt ausschließlich in der SCM-Weboberfläche.

## Idempotenz und Ergebnisformat

Gleiche `requestId` plus gleiche kanonische Payload gibt das gespeicherte Ergebnis ohne erneute Ausführung zurück. Gleiche `requestId` plus abweichender Payload ergibt `IDEMPOTENCY_CONFLICT`. Dedup-Rennen werden wie im manuellen Pfad als idempotenter Erfolg bzw. bestehende Aufgabe behandelt.

Einheitliches Ergebnisformat: Erfolg `{ok:true, ...}`; Fehler `{ok:false, error:{code, message, retryable, details?}}`. Stabile Codes mindestens: `VALIDATION_FAILED`, `UNAUTHORIZED`, `TOKEN_REVOKED`, `PROJECT_CONFLICT`, `NOT_FOUND`, `PAUSED`, `NOT_RUNNING`, `ALREADY_ACTIVE`, `OPEN_TODOS`, `CONFIRMATION_REQUIRED`, `CONFIRMATION_EXPIRED`, `CONFIRMATION_INVALID`, `IDEMPOTENCY_CONFLICT`, `PAYLOAD_TOO_LARGE`, `INTERNAL_ERROR`. `TOKEN_EXPIRED` existiert bewusst nicht, weil es keine zeitliche Token-Zwangsfrist gibt.

## Sicherheitsschranke

Bei `send_prompt`, `complete_work_item` und `stop_cli` gegen eine Aufgabe mit laufender KI-Ausführung wird die erste Anfrage nicht ausgeführt, sondern mit `CONFIRMATION_REQUIRED`, einmaliger `confirmationId` und `expiresAt` beantwortet. Erst eine Wiederholung mit neuer `requestId`, `confirm=true` und dieser `confirmationId` führt aus. Die Bestätigung gilt genau einmal, wird bei Konsum invalidiert und verfällt nach fünf Minuten. Vergabe und Konsum werden vollständig protokolliert. Es gibt kein implizites oder dauerhaftes Bestätigungs-Flag.

## Token-Lebenszyklus und Erreichbarkeit

Das Bearer-Token ist ein kryptografisch zufälliges langes Geheimnis je Session und Projekt. Es wird nur als Hash abgelegt, nie protokolliert und vor jeder Transkript-/Audit-Ausgabe zentral maskiert. Es ist fest an genau ein Projekt und genau eine Session gebunden, wird beim Session-Ende sofort widerrufen und bei jedem kontrollierten Session-Neustart neu erzeugt. Es gibt keine Rotation und keine zusätzliche zeitliche Zwangsfrist innerhalb eines laufenden Prozesses. Die MCP-Konfigurationsdatei enthält kein Klartext-Token, sondern nur eine `${...}`-Referenz; die Übergabe erfolgt über die Environment-Whitelist aus Schritt 1.

## Audit und Batch-Korrelation

Der Server korreliert jeden Werkzeugaufruf serverseitig mit dem zum Aufrufzeitpunkt für die Session offenen Zustell-Batch. Vom Modell mitgeschickte Korrelationskennungen sind allenfalls ungeprüfte Hinweise und verändern die serverseitige Korrelation nicht. Alle angeforderten, abgelehnten und ausgeführten Aktionen sowie eingehende Ereignisse werden projektbezogen mit Pflicht-Repository-Korrelation und ohne Geheimnisse protokolliert.

## Payloadgrenzen

- Tool-Request/Response höchstens 1 MiB (`PAYLOAD_TOO_LARGE` darüber)
- Prompt-Texte höchstens 64 KiB
- Idempotenz-/Korrelationskennungen höchstens 128 Zeichen
- JSON-Tiefe höchstens 16
- unbekannte JSON-Felder bei vertraglichen Requests werden mit `VALIDATION_FAILED` abgelehnt
- spätere Batchbildung in Schritt 6: höchstens 32 Ereignisse und 1 MiB normalisiertes JSON

## Service-Verankerung und Invarianten

Die Werkzeuge rufen dieselben scoped Services wie die manuellen UI-Aktionen (`ScmTaskCoordinator`-Serialisierung, RunGates, Leases, Fachprüfungen, Statusübergänge). Es entsteht kein zusätzliches Berechtigungsniveau. Manuelle Eingriffe und der klassische Modus bleiben unverändert.

## Akzeptanzszenarien (zusammenfassend)

1. Beide Handshake-Pfade liefern die dokumentierten Fähigkeiten; `tools/list` zeigt exakt den versionierten Vertrag ohne `projectId`.
2. Für jedes Werkzeug belegen Integrationstests gegen den real gehosteten Server Erfolg-, Fehler- und Idempotenzverhalten.
3. Ungültige, widerrufene oder fremdprojektige Tokens/Referenzen werden ohne Wirkung abgelehnt.
4. Die Sicherheitsschranke ist inklusive Einmaligkeit, Verfall und Audit testbelegt.
5. Security-Aktion erzeugt aus einem Dependabot-Ereignis dieselbe Aufgaben-/Issue-Struktur wie der manuelle Pfad inklusive Duplikatsemantik.
6. Ereignisabruf ist seitenweise lückenlos und filterbar; Rohpayload-Trunkierung/Hash stimmen.
7. Audit ist batch- und repository-korreliert; manipulierte Modell-Korrelationshinweise haben keine Wirkung; keine Zugangsdaten in Audit/Logs/Transkripten.
8. Pausen- und sämtliche Payloadgrenzen sind testbelegt.
9. Der klassische Modus und bestehende Tests bleiben grün.

## Scope-Ausschlüsse

Keine zusätzlichen Ausschlüsse gegenüber dem Projektplan. Keine UI-Änderung in diesem Schritt. Kein produktiver Session-Start/Batch-Zustellungspfad — das ist Schritt 6; Schritt 5 stellt jedoch die serverseitigen Schnittstellen und den Batch-Korrelationszustand dafür bereit.
