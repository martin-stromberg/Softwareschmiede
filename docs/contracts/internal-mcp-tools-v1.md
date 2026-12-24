# Interner MCP-Werkzeugvertrag v1

Version: `softwareschmiede.orchestration.mcp.v1`  
Status: verbindlich für Schritt 5; intern, nicht öffentlich

## Vertragsgeschichte

Der Vertrag wird ausschließlich additiv und abwärtskompatibel innerhalb der Version `softwareschmiede.orchestration.mcp.v1` weiterentwickelt — es existiert kein v2-Vertrag und keine parallele Versionspflege; neue Werkzeuge und Felder sind für Clients über `tools/list` entdeckbar.

- **Schritt 9b (additive Erweiterung):** Vier SCM-Schreibwerkzeuge (`comment_add`, `reaction_add`, `issue_body_update`, `issue_assign`), drei Ereignis-Ledger-Werkzeuge (`list_event_ledger`, `upsert_event_ledger_entry`, `delete_event_ledger_entry`), neue Fehlercodes `SCM_PROVIDER_ERROR`/`SCM_PERMISSION_DENIED`, die Bestätigungsschranke für öffentlich sichtbare SCM-Schreibvorgänge, die ausgabeseitige RawPayload-Bereinigung bei `includeRawPayload=false` (Vertragskorrektur: die Rohpayload wird nicht mehr innerhalb von `normalizedEvent` mitgeliefert) sowie die additive Erweiterung des normalisierten Ereignisvertrags um `contentNodeId`/`contentDatabaseId` zur Adressierung von Kommentarzielen. Zugleich wurden die Werkzeugbeschreibungen der drei `start_*_task`-Werkzeuge und von `send_prompt` präzisiert (Delegationsemantik: kein automatischer Initialprompt — reine Dokumentationskorrektur ohne Verhaltensänderung des Servers).

## Transport und Handshake

Der Server ist ausschließlich unter `http://127.0.0.1:{dynamischerPort}/mcp` erreichbar und akzeptiert JSON-RPC-2.0-POSTs. Er unterstützt den modernen `server/discover`-Handshake (`resultType`, `supportedVersions`, `capabilities.tools`) sowie den kontrollierten Legacy-Pfad `initialize`/`notifications/initialized`. Jeder nichtbenachrichtigende Aufruf außer einem ungültigen Transportauftrag trägt eine JSON-RPC-`id`.

Die Authentifizierung erfolgt als `Authorization: Bearer {token}`. Das Token ist implizit projekt- und sessiongebunden. Es gibt in keinem Werkzeug ein `projectId`-Argument. Unbekannte Tokens erzeugen `UNAUTHORIZED`, bekannte widerrufene Tokens `TOKEN_REVOKED`. Ein zeitlicher Tokenablauf existiert nicht.

## Gemeinsames Ergebnisformat

Fachliche Ergebnisse werden als JSON-Text im MCP-`content` und zusätzlich als `structuredContent` zurückgegeben.

Erfolg:

```json
{"ok":true}
```

Fehler:

```json
{"ok":false,"error":{"code":"VALIDATION_FAILED","message":"...","retryable":false,"details":{}}}
```

Stabile Fehlercodes: `VALIDATION_FAILED`, `UNAUTHORIZED`, `TOKEN_REVOKED`, `PROJECT_CONFLICT`, `NOT_FOUND`, `PAUSED`, `ORCHESTRATION_DISABLED`, `ORCHESTRATION_RULEBOOK_MISSING`, `ORCHESTRATION_SESSION_NOT_GOVERNED`, `NOT_RUNNING`, `ALREADY_ACTIVE`, `OPEN_TODOS`, `CONFIRMATION_REQUIRED`, `CONFIRMATION_EXPIRED`, `CONFIRMATION_INVALID`, `IDEMPOTENCY_CONFLICT`, `PAYLOAD_TOO_LARGE`, `SCM_PROVIDER_ERROR`, `SCM_PERMISSION_DENIED`, `INTERNAL_ERROR`.

`retryable` ist `true`, wenn eine spätere Wiederholung fachlich sinnvoll ist; Validierungs-, Autorisierungs-, Idempotenz- und Bestätigungsfehler sind nicht retrybar, vorübergehende interne oder Providerfehler können retrybar sein.

## Gemeinsame Grenzen und Validierung

- Tool-Request- und Response-Payload: höchstens 1 MiB.
- `promptText`: höchstens 64 KiB UTF-8.
- `requestId` und externe Korrelationskennungen: höchstens 128 Zeichen.
- JSON-Tiefe: höchstens 16.
- Unbekannte JSON-Felder in vertraglichen Toolargumenten werden mit `VALIDATION_FAILED` abgelehnt.
- Fehlende Pflichtfelder und offensichtlich falsche JSON-Typen werden mit `VALIDATION_FAILED` abgelehnt; semantische Wertebereiche entscheidet die Domain.
- Enum-/Statuswerte werden in den dokumentierten stabilen Schreibweisen zurückgegeben.

## Idempotenz

Jedes mutierende Werkzeug verlangt `requestId` (string, Pflicht, maximal 128 Zeichen). Gleiche `requestId` plus gleiche kanonische Payload liefert das gespeicherte Ergebnis ohne erneute Ausführung. Gleiche `requestId` plus abweichende Payload liefert `IDEMPOTENCY_CONFLICT`.

## Bestätigungsschranke

Bei `stop_cli`, `complete_work_item` und `send_prompt` gegen eine Aufgabe mit laufender KI-Ausführung wird die erste Anfrage nicht ausgeführt. Antwort: `CONFIRMATION_REQUIRED` mit `details.confirmationId` und `details.expiresAt`. Erst ein neuer Aufruf mit neuer `requestId`, `confirm=true` und derselben `confirmationId` führt aus. Die Kennung ist an Session, Projekt, Werkzeug, Aufgabe und fachliche Aktionspayload gebunden, gilt genau einmal und verfällt nach 5 Minuten. Ungültige, unbekannte, fremdwerkzeugige, nutzlastabweichende oder bereits verwendete Kennungen werden mit `CONFIRMATION_INVALID` abgelehnt (die Bestätigung ist einmalig und wird niemals stillschweigend verlängert — eine neue Bestätigung entsteht ausschließlich über einen erneuten Aufruf ohne `confirm`); abgelaufene Kennung: `CONFIRMATION_EXPIRED`. Da `send_prompt` nur bei laufender Ausführung zustellen kann, unterliegt faktisch jede erfolgreiche Zustellung der Schranke; ohne laufende Ausführung gilt weiterhin `NOT_RUNNING` ohne Bestätigungsfluss.

Dieselbe Schranke gilt für die öffentlich sichtbaren SCM-Schreibwerkzeuge `comment_add`, `issue_body_update` und `issue_assign` — dort bedingungslos bei jedem Erstaufruf, weil jede dieser Aktionen einen extern sichtbaren, nicht ohne weiteres widerrufbaren Schreibvorgang darstellt. Die Aufgabenbindung der Kennung entfällt bei diesen Werkzeugen (kein WorkItem-Bezug); Session-, Projekt-, Werkzeug- und Payloadbindung bleiben unverändert. `reaction_add` unterliegt der Schranke bewusst nicht: Reaktionen sind zustandsbasiert idempotent und jederzeit reversible.

## Werkzeuge

`?` markiert optionale Felder. Alle anderen sind Pflicht. Datumsangaben sind ISO-8601-UTC-Strings. IDs werden als Strings zurückgegeben.

### `list_project_events`

Argumente:

- `afterSequence?` integer, lokale monotone Zustellsequenz; nur spätere Ereignisse
- `status?` string: `pending`, `delivered`, `processing`, `completed`
- `limit?` integer, Default 50, Maximum 100; größere Werte werden auf 100 begrenzt
- `includeRawPayload?` bool, Default false

Ergebnis:

- `events[]`: je Eintrag `eventId`, `localSequence`, `serverSequence?`, `eventKey`, `eventType`, `kind`, `deliveryId?`, `occurredUtc`, `ingestedUtc`, `status`, `batchId?`, `normalizedEvent` (JSON des Mindestdatenvertrags) sowie bei `includeRawPayload=true` `rawPayload?`, `rawPayloadTruncated`, `rawPayloadSha256?`. Ohne `includeRawPayload` sind auch die innerhalb des normalisierten Ereignisses eingebetteten `rawPayload`-Felder durchgreifend entfernt — die inhaltsfreien Nachweise `rawPayloadSha256`/`rawPayloadTruncated` bleiben erhalten.
- `hasMore` bool
- `nextAfterSequence` integer

Reihenfolge ist strikt aufsteigend nach `localSequence`.

Schutzschalter: Bei deaktivierter smarter Orchestrierung des Projekts (projektbezogener Schalter) verweigert das Werkzeug mit `ORCHESTRATION_DISABLED` (retrybar) und exponiert keinerlei Ereignisdaten — der Schalter wird je Aufruf frisch gelesen, sodass die Sperre ohne Neustart greift und bei der Reaktivierung sofort wieder aufgehoben ist. Damit ist deterministisch ausgeschlossen, dass eine unter der Zwischenprompt-Ausnahme laufende Session durable vorgehaltene Ereignisse eigeninitiiert liest und fachlich verarbeitet, ohne dass sie als verarbeitet quittiert würden.

Vertragskontext-Bindung: Zusätzlich zu den projektbezogenen Sperren (`ORCHESTRATION_DISABLED`, `ORCHESTRATION_RULEBOOK_MISSING`) verweigert das Werkzeug mit `ORCHESTRATION_SESSION_NOT_GOVERNED` (retrybar), wenn die abfragende Session selbst als Zwischenprompt-Session ohne Regelwerkverankerung registriert wurde — selbst bei aktiviertem Projekt mit wirksamem Regelwerk. Eine solche Session kann die Aktivierung der smarten Orchestrierung ohne offene Ereignisarbeit unbefristet überdauern; ohne die modusgebundene Sperre läse sie historische Ereignisdaten, ohne dass das Regelwerk je in ihrem Vertragskontext existierte. Der Modus ist ein unveränderlicher Snapshot des Sessionstarts in der serverseitigen Token-Registrierung. Sobald regelwerkverankerte Ereignisarbeit ansteht, endet der Host die Zwischenprompt-Session kontrolliert und baut sie regelwerkverankert neu auf.

### `list_work_items`

Argumente: `includeCompleted?` bool (Default false), `limit?` integer (Default 50, Maximum 100).

Ergebnis: `workItems[]` mit den unter `get_work_item_status` beschriebenen Feldern.

### `get_work_item_status`

Argumente: `workItemId` string.

Ergebnisfelder mindestens: `workItemId`, `title`, `kind` (Enum-Name des Aufgabentyps, z. B. `Manual`, `Alert`, `PullRequest`), `status`, `executionStatus`, `liveRunStatus?`, `paused`, `pausedUntilUtc?`, `scheduledPrompt` (`null` oder `targetTime`, `waitingForSession`), `reference` (`type`, `repositoryNodeId?`, `issueNumber?`, `pullRequestNumber?`, `alertNumber?`, `alertSourceKey?`).

Fremde/unbekannte Aufgabe: `NOT_FOUND`.

### `start_issue_task`

Argumente: `requestId`, `repositoryNodeId`, mindestens eines von `issueNumber?`/`issueNodeId?`.

Ergebnis: `workItemId`, `created`, `deduplicated`, `started`, `status`, `executionStatus`.

**Delegationsemantik (gilt für alle drei `start_*_task`-Werkzeuge):** Der Aufruf erzeugt oder verwendet die Aufgabe und startet ihre KI-Session, übermittelt aber keinen Arbeitsauftrag. Die gestartete Worker-Session wartet ohne eigenen fachlichen Kontext — sie kennt weder das auslösende SCM-Ereignis noch das Orchestrierungsregelwerk. Die fachliche Verarbeitung beginnt ausschließlich, wenn der Orchestrierer den initialen Arbeitsauftrag als vollständigen, in sich abgeschlossenen Prompt über `send_prompt` zustellt. Es gibt keinen hostseitigen Automatismus, der Aufgaben an Ereignisse koppelt oder Initialprompts komponiert: Ob, wann und mit welchem Inhalt delegiert wird, ist allein die fachliche Entscheidung des Orchestrierers. Der initiale Arbeitsauftrag sollte die konkrete Aufgabe, den fachlichen Kontext des auslösenden Ereignisses sowie Erwartungen und Randbedingungen des Ergebnisses benennen; spätere Steuerung (Korrekturen, Fortsetzungen, ergänzende Informationen) erfolgt ebenfalls über `send_prompt`.

### `start_security_issue_task`

Argumente: `requestId`, `repositoryNodeId`, `alertNumber` integer, `alertNodeId?`.

Ergebnis wie `start_issue_task`, zusätzlich `alertNumber`, `alertNodeId?`, `alertSourceKey`, `issueNumber?`.

Der interne Pfad entspricht dem manuellen Pfad: Alert über die Providerfähigkeit anreichern, Issue über `IIssueCreateProvider` erzeugen, dann `CreateFromAlertAsync`; Duplikate werden über `AlertReference.SourceKey` wiederverwendet.

### `start_pull_request_task`

Argumente: `requestId`, `repositoryNodeId`, mindestens eines von `pullRequestNumber?`/`pullRequestNodeId?`.

Ergebnis wie `start_issue_task`.

### `start_cli`

Argumente: `requestId`, `workItemId`.

Ergebnis bei Start: `state:"started"`, `workItemId`. Bereits aktive CLI: `{ok:true,state:"alreadyActive",code:"ALREADY_ACTIVE"}`. Pausierte Aufgabe/projektpausierte Orchestrierung: Fehler `PAUSED`. Beendete/unbekannte Aufgabe: `NOT_FOUND` bzw. definierter Validierungs-/Fachfehler ohne Start.

### `stop_cli`

Argumente: `requestId`, `workItemId`, bei laufender KI zusätzlich `confirm?`, `confirmationId?` nach der Bestätigungsschranke.

Ergebnis: `state:"stopped"` bei Ausführung; nicht laufende CLI ist `{ok:true,state:"notRunning",code:"NOT_RUNNING"}` und kein harter Fehler (idempotent erfolgreich).

### `complete_work_item`

Argumente: `requestId`, `workItemId`, bei laufender KI zusätzlich `confirm?`, `confirmationId?`.

Ergebnis: `state:"completed"`. Offene To-dos blockieren mit `OPEN_TODOS`.

### `set_project_pause`

Argumente: `requestId`, `paused` bool, `pausedUntilUtc?` string oder `null`.

`paused=true` ohne bzw. mit explizit leerem Endzeitpunkt ist unbefristet und endet nur durch `paused=false`. Ein gesetzter Endzeitpunkt begrenzt die Pause; nach Ablauf gilt sie automatisch als beendet. Ergebnis: `paused`, `pausedUntilUtc?`, `effectivePaused`.

### `send_prompt`

Argumente: `requestId`, `workItemId`, `promptText`, bei laufender KI-Ausführung zusätzlich `confirm?`, `confirmationId?` nach der Bestätigungsschranke.

`send_prompt` ist das einzige Zustellungswerkzeug für fachliche Arbeitsanweisungen an eine Worker-Session — sowohl für den initialen Arbeitsauftrag nach dem Sessionstart (siehe die Delegationsemantik bei `start_issue_task`) als auch für spätere Steuerungs- oder Fortsetzungsanweisungen. Ohne einen solchen Prompt führt eine gestartete Session keine fachliche Arbeit aus.

Ergebnis bei echter Zustellung: `state:"delivered"`. `WaitingForSession`/spätere Zustellung ist nicht erfolgreich und wird als eigener Zustand bzw. `NOT_RUNNING` gemeldet. Pausierte Aufgabe (aufgabenbezogene Pause über `PausedUntilUtc`, deckungsgleich mit dem manuellen Pfad) oder pausierte Projektorchestrierung: `PAUSED`; keine laufende Ausführung: `NOT_RUNNING`; Überschreitung der Promptgrenze: `PAYLOAD_TOO_LARGE`.

## SCM-Schreibwerkzeuge

Die vier Schreibwerkzeuge wirken über den SCM-Provider des token-gebundenen Projekts nach außen und unterliegen allesamt dem dreistufigen Ereigniskontext-Gate (`ORCHESTRATION_DISABLED`, `ORCHESTRATION_RULEBOOK_MISSING`, `ORCHESTRATION_SESSION_NOT_GOVERNED` — dieselben Sperren wie `list_project_events`) sowie der Pausensteuerung (`PAUSED`). Das `repositoryNodeId`-Argument bindet das Ziel an ein aktives Repository des Projekts; mehrdeutige oder konfliktbehaftete Zuordnungen werden mit `PROJECT_CONFLICT` abgelehnt. Jede Aktion trägt eine serverseitig aus der kanonischen Nutzlast abgeleitete deterministische Aktions-ID: Der Provider gleicht vor jedem Schreiben marker- bzw. zustandsbasiert ab, sodass weder eine Wiederholung nach ungewissem Ausgang noch ein erneuter Aufruf eine doppelte sichtbare Wirkung erzeugt.

Ergebnis aller vier Werkzeuge im Erfolgsfall: `remoteId` (providerweite Kennung der Remoteaktion), `url?`, `alreadyExisted` bool (die Aktion wurde bereits vollständig vorgefunden — idempotenter Erfolg ohne erneute sichtbare Wirkung), `written` bool (Gegenteil von `alreadyExisted`).

Typisierte Providerfehler werden mit ehrlicher Wiederholbarkeit überführt: `SCM_PERMISSION_DENIED` (Authentifizierung/Berechtigung, nicht retrybar) und `SCM_PROVIDER_ERROR` (sonstige Providerfehler; retrybar bei Ratelimit/vorübergehenden Fehlern) tragen `details.failureKind` (`Authentication`/`Permission`/`RateLimit`/`Temporary`/`Permanent`), `details.outcomeUncertain` bool und optional `details.retryAfterUtc`. Bei `outcomeUncertain=true` kann die Remoteänderung trotz Fehler stattgefunden haben — die Wiederholung mit derselben `requestId` ist sicher, weil der Provider-Reconcile die bereits angewendete Aktion wiederfindet.

### `comment_add`

Argumente: `requestId`, `repositoryNodeId`, `referenceKind` (`issue` oder `pullRequest`), `number` integer, `body` string, `confirm?`, `confirmationId?` nach der Bestätigungsschranke.

Erstellt einen Kommentar an der benannten Referenz. Der Kommentartext wird mit dem providerseitigen Aktions-Marker versehen (Reconcile-Anker, nicht Teil des sichtbaren fachlichen Texts).

### `reaction_add`

Argumente: `requestId`, `repositoryNodeId`, `referenceKind` (`issue` oder `pullRequest`), `number` integer, `reaction` string (providerübergreifende Kurzform, GitHub: `+1`, `-1`, `laugh`, `confused`, `heart`, `hooray`, `rocket`, `eyes`), optional `targetKind` und `targetNodeId`. Keine Bestätigungsschranke.

Ohne `targetKind` (oder `targetKind:"description"`) gilt die Reaktion der Referenzbeschreibung. Für Inhaltsziele: `issueComment`/`reviewComment` mit `targetNodeId` = `contentNodeId` des normalisierten Ereignisses — der Server löst die numerische Provider-Kennung (`contentDatabaseId`) aus den ingestierten Ereignissen des Projekts auf; unbekannte Ziele ergeben `NOT_FOUND`. `pullRequestReview` mit `targetNodeId` = Knotenkennung des Reviews (nur bei `referenceKind:"pullRequest"`).

### `issue_body_update`

Argumente: `requestId`, `repositoryNodeId`, `issueNumber` integer, `body` string (vollständige neue Beschreibung), `confirm?`, `confirmationId?` nach der Bestätigungsschranke.

Ersetzt die Beschreibung des Issues vollständig; der Titel bleibt ausdrücklich unberührt.

### `issue_assign`

Argumente: `requestId`, `repositoryNodeId`, `issueNumber` integer, `confirm?`, `confirmationId?` nach der Bestätigungsschranke.

Weist das authentifizierte SCM-Ereigniskonto (bei separatem Konto das Softwarewerkstatt-Konto) selbst dem Issue zu. Eine bereits bestehende Zuweisung desselben Kontos ist `alreadyExisted=true`.

## Ereignis-Ledger

Das persistente, projektgebundene Ereignis-Ledger ersetzt eine agentenverwaltete Dateiablage: Die Bearbeitungsübersicht überlebt Sessionwechsel und Host-Neustarts, ist über dieselbe Projektbindung und dasselbe Ereigniskontext-Gate abgesichert wie die übrigen Ereigniswerkzeuge und wird bei `upsert`/`delete` zusätzlich pausengesteuert. Der Schlüssel `eventKey` ist der stabile Deduplizierungsschlüssel des jeweiligen Ereignisses aus `list_project_events`. Der Server prüft die fachliche Existenz des Schlüssels bewusst nicht gegen ingestierte Ereignisse — das Ledger dient auch Korrekturen an bereits retentionbereinigten Ereignissen.

### `list_event_ledger`

Argumente: `status?` string (Filter), `limit?` integer (Default 50, Maximum 100).

Ergebnis: `entries[]` mit `eventKey`, `localSequence?`, `status`, `note?`, `updatedBySessionId`, `createdUtc`, `updatedUtc`; sortiert nach `updatedUtc` absteigend.

### `upsert_event_ledger_entry`

Argumente: `requestId`, `eventKey` string (Pflicht), `status` string — serverseitig erzwungene stabile Wertemenge: `new`, `inProgress`, `completed`, `discarded`; optional `note?` string oder `null` (Vermerk, insbesondere Verwerfungsgrund), `localSequence?` integer.

Abwesende optionale Felder bleiben bei der Aktualisierung unverändert; explizites `note:null` löscht den Vermerk. Ergebnis: `eventKey`, `status`, `created` bool, `updatedUtc`.

### `delete_event_ledger_entry`

Argumente: `requestId`, `eventKey` string.

Entfernt den Eintrag. Löschen ist zustandsbasiert idempotent: Ein nicht vorhandener Eintrag ist `{ok:true, deleted:false, alreadyAbsent:true}` und kein Fehler.

## Audit und Korrelation

Jeder angeforderte, abgelehnte und ausgeführte Aufruf wird projektbezogen mit Repository-Korrelation, SessionId, serverseitig aktueller BatchId, ToolName, RequestId, redigierten Parametern, Outcome/ErrorCode und technischer CorrelationId auditiert. Korrelationsdaten in JSON-RPC-`_meta` sind ungeprüfte Hinweise und verändern die serverseitige Batch-Zuordnung nicht. Tokens und Authorization-Header werden niemals auditiert oder protokolliert.
