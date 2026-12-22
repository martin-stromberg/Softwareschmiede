← [Zurück zur Übersicht](index.md)

# Status-Webseite — API

## Übersicht

Der Status-Server exponiert die HTML-Status-Seite, eine JSON-Sicht, den
SignalR-Relay-Hub für App-Instanzen, die serverseitig gerenderten
Authentifizierungs- und Verwaltungs-Endpunkte, eine schlanke maschinelle
JSON-Admin-API für GitHub-App-Anbindungen sowie die versionierte HTTP-Pull-
Abholschnittstelle für SCM-Arbeitsaufträge. Für die Benutzerverwaltung gibt es
weiterhin keine separate REST-API — diese Verwaltungsaktionen laufen über
HTML-Formulare.

## Authentifizierung

| Bereich | Mechanismus |
|---------|-------------|
| `/`, `/status.json`, `/profile`, `/logout`, `/admin/*`, `/repositories/{id}/statistics` | Identity-Anwendungs-Cookie (Policy `PageAccess` = Rollen `Administration` oder `Ueberwacher`; `/admin/*` zusätzlich Policy `AdminOnly`) |
| `/relay` (SignalR-Hub) | Relay-Token im Query-Parameter `access_token`, bei Nicht-WebSocket-Transporten als `Authorization: Bearer <token>` — geprüft gegen die Datenbank (SHA-256-Hash, nicht widerrufen) |
| `/api/admin/github-apps` | Relay-Token ausschließlich als `Authorization: Bearer <token>` — gleiche Hash-/Widerrufsprüfung; Query-Tokens werden hier nicht akzeptiert |
| `/api/scm/work-orders/v1/*` | Relay-Token als `Authorization: Bearer <token>` oder wie am Relay als `access_token`-Query — gleiche Hash-/Widerrufsprüfung, kein Identity-Cookie und kein Antiforgery |
| `POST /api/github-apps/{id}/webhook` | anonym, ausschließlich GitHub-HMAC-SHA256-Signatur `X-Hub-Signature-256` mit dem Webhook Secret dieser Anbindung |
| `/register`, `/login`, `/access-denied` | anonym |

Nicht authentifizierte Aufrufe geschützter Seiten werden auf `/login`
umgeleitet — solange kein Benutzer existiert, auf `/register`.
Authentifizierte `Ueberwacher` auf Admin-Routen erhalten 403 mit der Seite
`/access-denied`.

## Endpunkte

### `GET /`

**Beschreibung:** Server-gerenderte HTML-Status-Seite (Meta-Refresh
`Page:RefreshSeconds`), inkl. fixierter Kopfzeile mit Navigation und
Abmelden-Formular. Aufbau der Seite: Gesamtstatus-Kopfzeile mit
Status-Kennzeichen (online / teilweise veraltet / offline / „keine Daten"),
der Bereich **App-Instanzen** mit je einer Instanzkarte (Name, Kurz-ID,
Status- und Versions-Chip, letzter Kontakt, Zahl aktiver Automatisierungen —
bei getrennten bzw. veralteten Instanzen mit Warnzeile), die instanz-
übergreifende Tabelle **Aktuelle Aufgaben** (Aufgabe mit Issue-Referenz,
Status, Substatus, Art/Zweck, Instanz, Repository, PR-Referenzen, letzter
Heartbeat), der instanzübergreifende Feed **Letzte SCM-Ereignisse**
(neueste zuerst, mit Status-Kennzeichen, Ereignis-Typ, verlinkter Referenz
und Quell-Instanz) sowie je konfiguriertem Repository ein **GitHub**-Bereich
(Letzte Releases, Offene Pull Requests; bei Abruffehlern eine Fehlerkarte
mit Zeitpunkt und „Erneut prüfen"-Link). Bei aktivierter automatischer
Repository-Erkennung (`GitHub:AutoDiscover`) erscheinen zusätzlich erkannte
Repositories als eigene GitHub-Bereiche, und vor ihnen kann ein kompakter
Abschnitt **GitHub Repository-Erkennung** stehen — aber nur, wenn ein
Erkennungsfehler, veraltete Erkennungsdaten, eine Kappung durch die
konfigurierte Obergrenze oder ein leeres Erkennungsergebnis vorliegt; im
störungsfreien Normalfall bleibt die Seite ohne diesen Abschnitt. Ohne
registrierte Instanzen zeigt
der Bereich eine geführte Onboarding-Karte (Token erstellen → Token
hinterlegen → Verbindung prüfen); der Link in die Token-Verwaltung erscheint
nur für die Stufe Administration.

**Authentifizierung:** Cookie, Policy `PageAccess`.

**Rückgabe:** `text/html; charset=utf-8` — Instanz-Snapshots aus
`InstanceSnapshotCache` plus GitHub-Aggregation.

### `GET /status.json`

**Beschreibung:** Maschinelle Sicht desselben Zustands.

**Authentifizierung:** Cookie, Policy `PageAccess`.

**Rückgabe:** `application/json` — `{ generatedUtc, instances, gitHub }`.
`gitHub` bleibt immer ein Array der Repository-Stati. Nur bei aktivierter
automatischer Repository-Erkennung (`GitHub:AutoDiscover=true`) kommt das
additive Feld `gitHubDiscovery` hinzu; bei deaktivierter Erkennung wird
exakt die bisherige Form ohne dieses Feld zurückgegeben.

**`gitHubDiscovery` (nur bei aktiver Erkennung, read-only, rein informativ):**

| Feld | Typ und Null-Semantik | Bedeutung |
|------|-----------------------|-----------|
| `mode` | string, nie `null` | `user-token` (benutzerbezogenes Token, `/user/repos`) oder `public-owner` (tokenloser Fallback, `/users/{owner}/repos`) |
| `repositoryCount` | int ≥ 0 | Anzahl der zusätzlich durch die Erkennung übernommenen Repositories nach Filterung, Deduplizierung gegen die explizite Liste und Kappung; `0` bedeutet konkret kein zusätzliches Repository |
| `isTruncated` | bool | `true`, wenn wegen positiver Obergrenze verwertbare Repositories weggelassen wurden |
| `maxRepositories` | int? | Positive konfigurierte Obergrenze; `null` = unbegrenzt (Konfiguration `0`) |
| `usesStaleData` | bool | `true`, wenn mindestens eine Erkennungs-Seite wegen eines aktuellen Fehlers aus einem früheren Cache-Stand stammt |
| `fetchedUtc` | ISO-8601-UTC oder `null` | Konservativ ältester Datenstand aller verwendeten Erkennungs-Seiten; `null`, wenn noch nie eine Seite erfolgreich war |
| `error` | string? | Verständlicher deutscher Fehler-/Konfigurationstext; `null` = kein aktueller Fehler. Kann trotz verwendeter (veralteter) Daten gesetzt sein |
| `errorUtc` | ISO-8601-UTC oder `null` | Zeitpunkt des letzten Erkennungsfehlers; `null`, wenn `error` `null` ist |

### `GET /repositories/{id}/statistics`

**Beschreibung:** Server-gerenderte HTML-Statistikseite eines einzelnen
GitHub-Repositories. `{id}` ist die **numerische GitHub-Repository-Id**
(`long`-Routenconstraint), nicht `owner/name` — dadurch bleibt die Route bei
Repository-Umbenennungen stabil. Die Seite enthält die fünf Kennzahlen
(offene/geschlossene Issues, durchschnittliche und mediane Bearbeitungszeit,
Backlog-Trend), die Diagramme Aufgabenentwicklung (zwölf Monate, laufender
Monat gekennzeichnet) und Altersstruktur als inline eingebettetes SVG ohne
JavaScript, den Datenstand (letzte erfolgreiche Aktualisierung, Stand der
Issue-Daten, lokale Serverzeitzone), Hinweise auf veraltete/unvollständige
Daten, Fehler- und Retry-Zustände mit frühestmöglichem Wiederanlaufzeitpunkt
sowie während laufender Synchronisation den persistenten Fortschritt.
Die Seite erneuert sich während eines aktiven Laufs selbst (Meta-Refresh
ohne JavaScript) und bei einer Drosselungs-Pause einmalig zum frühesten
Wiederanlaufzeitpunkt; nach Abschluss oder endgültigem Fehlschlag findet
kein automatischer Refresh mehr statt. Pull Requests sind aus allen Größen
ausgeschlossen.

**Authentifizierung:** Cookie, Policy `PageAccess` (beide Stufen).
Nicht authentifizierte Aufrufe werden wie bei den übrigen Seiten auf
`/login` bzw. `/register` umgeleitet.

**Nebenwirkung (On-Demand):** Liegt kein erfolgreicher Datenstand vor oder
ist er älter als `RepositoryStatistics:FreshnessMinutes` (Default
60 Minuten), reiht der Aufruf genau einen Hintergrund-Scan ein und antwortet
sofort mit dem Fortschrittszustand — der erste Response wartet nicht auf die
GitHub-Synchronisation. Bei frischem Stand verursacht der Aufruf keinen
GitHub-Abruf.

**Fehler:** Unbekannte oder nicht erreichbare numerische Ids liefern eine
verständliche HTML-Seite mit Status **404** („Repository unbekannt") — kein
500er. Vor der 404-Entscheidung wird der Katalog einmalig best-effort
aufgefrischt; Fehler dieser Auffrischung führen nicht zu einem Fehlerstatus
der Seite.

### `POST /repositories/{id}/statistics/refresh`

**Beschreibung:** Manuelle Aktualisierung derselben Repository-Statistik aus
dem HTML-Formular **Jetzt aktualisieren**. Startet denselben fachlich
passenden Scan (typischerweise inkrementell), bleibt gegenüber laufenden
Läufen serialisiert und respektiert den persistierten
Wiederanlaufzeitpunkt nach Drosselung — vor `NextRetryUtc` wird auch durch
diesen Endpunkt kein GitHub-Request ausgelöst.

**Authentifizierung:** Cookie, Policy `PageAccess`, zusätzlich
**Antiforgery**-Validierung wie bei allen POST-Formularen; ungültige oder
abgelaufene Formulare erhalten die bestehende verständliche 400-Seite, ohne
dass etwas gestartet wird.

**Rückgabe:** Post/Redirect/Get — Redirect auf
`/repositories/{id}/statistics`, bei Ergebnis mit verständlichem
Nachrichtenschlüssel in der Query (Aktualisierung eingereiht / bereits aktiv
/ frühestens ab einem Zeitpunkt möglich). Bei unbekannter numerischer Id
antwortet der Endpunkt mit der verständlichen HTML-404 statt eines
kommentarlosen Redirects.

### Keine öffentliche Statistik-API

Es existiert bewusst **keine** maschinelle/öffentliche API für die
Statistikdaten: `GET /status.json` bleibt unverändert ohne Statistikwerte,
und es gibt weder JSON-Endpunkte noch einen Export der Kennzahlen, Diagramme
oder Zeitreihen. Die Statistik ist ausschließlich die server-gerenderte
HTML-Ansicht für angemeldete Benutzer.

### `POST /relay` (SignalR-Hub `StatusRelayHub`)

**Beschreibung:** Hub-Verbindung für App-Instanzen. Methoden:
`RegisterInstance(RegisterInstanceRequest)` → `RegisterInstanceResult`
(prüft `InstanceId` und `ProtocolVersion` gegen
`RelayProtocolVersion.Current`) und `PushSnapshot(StatusSnapshot)`.

**Authentifizierung:** Relay-Token (`access_token`-Query oder Bearer-Header),
Validierung durch `RelayTokenValidator.IsValidAsync` gegen `RelayTokens`
(Hash-Match, `RevokedUtc is null`).

**Fehler:** Ungültiges/widerrufenes Token → Verbindung wird im
`OnConnectedAsync` abgebrochen (`Context.Abort()`), Warn-Log.

### GitHub-App-Admin-API (`/api/admin/github-apps`)

**Beschreibung:** Maschinelle Verwaltung extern in GitHub registrierter
GitHub-App-Anbindungen. Gespeichert werden Name, numerische App-ID, Private Key
und Webhook Secret; die API legt oder verändert keine GitHub-App-Objekte bei
GitHub. Jede Anbindung erhält eine serverseitige GUID, sodass auch mehrere
Anbindungen mit derselben App-ID eindeutig unterscheidbar bleiben. Antworten
enthalten niemals `privateKey` oder `webhookSecret`.

**Authentifizierung:** `Authorization: Bearer <relay-token>`. Fehlende,
unbekannte oder widerrufene Tokens erhalten `401 Unauthorized` mit
`WWW-Authenticate: Bearer`.

| Methode/Pfad | Zweck | Erfolg |
|--------------|-------|--------|
| `GET /api/admin/github-apps` | Alle Anbindungen mit Metadaten und Vollständigkeitsflags listen | 200 JSON-Array |
| `POST /api/admin/github-apps` | Anbindung anlegen | 201 JSON der Anbindung |
| `GET /api/admin/github-apps/{id}` | Eine Anbindung lesen | 200 JSON oder 404 |
| `PUT /api/admin/github-apps/{id}` | Anbindung vollständig ersetzen; beide Geheimnisse müssen erneut übergeben werden | 200 JSON oder 404 |
| `DELETE /api/admin/github-apps/{id}` | Anbindung und ihre Geheimnisse entfernen | 204 oder 404 |
| `GET /api/admin/github-apps/status` | Gesamtstatus samt Einzelstatus lesen | 200 JSON |
| `GET /api/admin/github-apps/{id}/status` | Einzelstatus lesen | 200 JSON oder 404 |
| `GET /api/admin/github-apps/migration` | Migrationsdiagnose der erweiterten Ereignis-Zielkonfiguration lesen | 200 JSON mit Diagnose je Anbindung und manuellem Migrationsweg |

**JSON-Eingabe (`POST`/`PUT`):**

| Name | Typ | Pflicht | Beschreibung |
|------|-----|---------|--------------|
| `name` | string | Ja | 1–200 Zeichen |
| `appId` | number | Ja | positive numerische GitHub-App-ID |
| `privateKey` | string | Ja | PEM-kodierter RSA-Private-Key, maximal 20000 Zeichen |
| `webhookSecret` | string | Ja | 1–500 Zeichen |

**Rückgabe je Anbindung:** `id`, `name`, `appId`, `createdUtc`, `updatedUtc`,
`hasPrivateKey`, `hasWebhookSecret`, `isComplete`. Der Gesamtstatus enthält
zusätzlich `totalCount`, `completeCount`, `incompleteCount` und `isComplete`.
`hasPrivateKey`/`hasWebhookSecret` werden nur dann `true`, wenn der Eintrag im
SecretStorage vorhanden und mit dem aktuellen Master-Schlüssel integritätsgesichert
lesbar ist. Die Migrationsdiagnose fragt zusätzlich live `GET /app` bei GitHub ab,
vergleicht Berechtigungen und Webhook-Abonnements mit den serverseitig bereits
beobachteten Ereignisarten und benennt fehlende Anforderungen ohne Geheimnisse.

**Fehler:** Validierungsfehler (leere Felder, ungültige App-ID, nicht parsebarer
RSA-PEM-Key) → 400 mit ProblemDetails; unbekannte `id` → 404.

### `POST /api/github-apps/{id}/webhook`

**Beschreibung:** Öffentlicher GitHub-Webhook-Eingang einer konkreten
GitHub-App-Anbindung. Die GUID `{id}` ist die serverseitige Anbindungs-ID aus
der Admin-API; dadurch wird bei mehreren Apps eindeutig das zugehörige Webhook
Secret ausgewählt. Der Endpunkt ist auch im `PathBase`-Betrieb unter dem
konfigurierten URL-Unterpfad erreichbar und hängt nicht an der menschlichen
Cookie-Anmeldung.

**Pflichtheader:**

| Header | Bedeutung |
|--------|-----------|
| `X-Hub-Signature-256` | `sha256=`-Hexdigest des HMAC-SHA256 über den exakten rohen Request-Body |
| `X-GitHub-Delivery` | eindeutige GitHub-Zustellkennung für Idempotenz |
| `X-GitHub-Event` | GitHub-Ereignistyp (z. B. `issues`) |

**Erfolg:** `202 Accepted` mit JSON `{ "status": "accepted" }`, wenn die
Signatur gültig ist und die Zustellung dauerhaft gespeichert wurde. Bereits
bekannte Delivery-Kennungen erhalten `{ "status": "duplicate" }` ebenfalls mit
202, werden aber nicht erneut gespeichert und erzeugen keine zweite Wirkung.

**Fehler:** fehlende/malformed/falsche Signatur → 401 ohne Speicherung;
fehlende Pflichtheader → 400; unbekannte Anbindung → 404; Payload über 32 MiB
→ 413; unlesbares Webhook Secret → 503; Fehler bei der dauerhaften Speicherung
→ 500, damit GitHub erneut zustellen kann.

**Persistenz/Wirkung:** Erfolgreich validierte Eingänge werden vor der Antwort
als roher Eingangsbeleg in `GitHubWebhookDeliveries` gespeichert (Anbindung,
Delivery-Kennung, Eventtyp, auf 256 KiB gekappte Raw-Payload, SHA-256 der
ungekürzten Originalpayload, Trunkierungsflag, Empfangszeit). Bei jeder
unterstützten Kombination des erweiterten Ereignisvertrags entsteht atomar
derselben Transaktion zusätzlich ein `Pending`-Auftrag in `ScmWorkOrders`, dessen
`EventJson` eine generische `ScmEventObservation` mit eingebettetem
`ScmNormalizedEvent` enthält. Unbekannte Aktionen sowie `check_run`/`check_suite`
erzeugen bewusst nur den Rohbeleg.
Fehlende Installation↔Repository-Zuordnungen oder unvollständige unterstützte
Payloads verhindern die durable Annahme und führen zu 500/Neuzustellung.

### SCM-Arbeitsauftrags-Pull-API (`/api/scm/work-orders/v1`)

**Beschreibung:** Maschinen-zu-Maschinen-Abholschnittstelle für Softwareschmiede-
Instanzen. Die Richtung ist ausschließlich Pull durch die App; der Server muss die
App nie aktiv erreichen. Die API ist über die Pfadversion `v1` sowie das in
Antworten mitgeführte `protocolVersion` (`ScmWorkOrderPullProtocolVersion.Current`,
aktuell `1`) versioniert. Auftragsinhalte werden typisiert als generische
`ScmEventObservation` aus dem geteilten SCM-Modell übertragen — nicht als
GitHub-spezifischer Entitätstyp. Version 2 bettet normalisierte Ereignisdaten
samt gekappter Rohpayload in diese Beobachtung ein.

**Authentifizierung:** Relay-Token als `Authorization: Bearer <token>` oder
`access_token`-Query. Fehlende, unbekannte oder widerrufene Tokens erhalten
`401 Unauthorized`. Ein Identity-Cookie der Statuswebseite berechtigt nicht;
Antiforgery ist für diese JSON-Maschinenschnittstelle nicht vorgesehen.

| Methode/Pfad | Zweck | Erfolg | Konflikt/Fehler |
|--------------|-------|--------|-----------------|
| `GET /api/scm/work-orders/v1/pending?maxCount={n}&eventContractVersion={v}&consumerKind={art}` | Fällige, nicht aktiv reservierte Aufträge der tokeneigenen Consumer-Art listen; ohne `eventContractVersion=2` nur klassische Textbeobachtungen; abgelaufene Running-Leases gelten wieder als abholbar | 200 `ScmWorkOrderPendingResponse` mit `protocolVersion` und `orders`; ohne Aufträge leere Liste | 401 ohne gültiges Token; 400 bei unbekannter oder nicht zum Token passender Consumer-Deklaration; `maxCount` wird serverseitig auf 1–50 begrenzt (Default 10) |
| `POST /api/scm/work-orders/v1/{orderId}/claims` | Auftrag atomar reservieren oder die eigene Lease verlängern; die Übernahme einer abgelaufenen Lease zählt als Zustellversuch (verlorene Zustellung), die eigene gültige Verlängerung nicht | 200 `ScmWorkOrderClaimResponse` mit `claimed=true`, vollständigem Auftrag und `leaseUntilUtc` | 404 bei unbekannter oder consumer-fremder Id; 409 mit `claimed=false` und ohne Auftrag bei aktiver fremder Lease, noch nicht fälligem Retry oder bestehender Release-Sperrfrist desselben Besitzers; 400 bei ungültiger `instanceId`/Lease-Dauer oder unpassender Consumer-Deklaration |
| `POST /api/scm/work-orders/v1/{orderId}/claims/release` | Eigene Reservierung als nicht anwendbar wieder freigeben; der Release zählt als Zustellversuch, sperrt den freigebenden Besitzer gestaffelt für erneute eigene Reservierungen (andere Instanzen bleiben sofort berechtigt) und kann nach der Maximalversuchszahl terminal `Failed` enden | 200 `ScmWorkOrderReleaseResponse` mit `released=true` und resultierendem `orderStatus` | 409 bei fremder/fehlender Lease; 400 bei ungültiger `instanceId` oder unpassender Consumer-Deklaration |
| `POST /api/scm/work-orders/v1/{orderId}/completion` | Endmeldung `Completed` oder `Failed` der reservierenden Instanz übermitteln | 200 `ScmWorkOrderCompletionResponse` mit `accepted=true` und resultierendem `orderStatus` | 409 bei fremder/fehlender Lease oder nicht mehr laufendem Auftrag; 400 bei ungültiger Anfrage, bei `Failed` ohne `error` oder bei unpassender Consumer-Deklaration |

**Claim-Request:** `{ "instanceId": "instanz-id", "leaseDurationSeconds": 60, "consumerKind": "Classic" }`.
`instanceId` ist die eindeutige Instanzkennung der Softwareschmiede (1–200
Zeichen); die Lease-Dauer muss zwischen 1 und 86400 Sekunden liegen.
`consumerKind` ist eine additive Vertragserweiterung: Eine fehlende Deklaration
bedeutet aus Mischstandsgründen `Classic`; die aktuelle App sendet `Classic`
ausdrücklich. Für ein smartes Token ist `SmartOrchestration` zwingend, andernfalls
wird fail-closed mit 400 abgelehnt. Dasselbe optionale Feld tragen Release- und
Completion-Requests. Aufträge fremder Consumer-Arten werden wie nicht vorhanden
behandelt. Das clientseitige
Abrufintervall liegt im bestätigten Bereich von 30–60 Sekunden (die Softwareschmiede
verwendet ihr vorhandenes 60-Sekunden-Pollintervall) und wird serverseitig nicht erzwungen.

**Completion-Request:** `{ "instanceId": "instanz-id", "status": "Completed", "error": null, "consumerKind": "Classic" }`
bzw. `{ "instanceId": "instanz-id", "status": "Failed", "error": "Diagnose", "consumerKind": "Classic" }`.
`status` wird als JSON-String übertragen. Bei `Failed` ist `error` Pflicht; der
Server entscheidet anhand der bestehenden Retry-Staffel, ob der Auftrag erneut
`Pending` wird oder nach der Maximalversuchszahl dauerhaft `Failed` endet.

**Atomarität:** Die Reservierung und die Endstatus-/Retry-Umschaltungen laufen als
einzelne owner-gebundene SQL-Updates. Zwei parallele Claims desselben Auftrags —
auch aus unterschiedlichen Softwareschmiede-Instanzen — haben daher genau einen
Gewinner; der Verlierer erhält 409 ohne Auftragsdaten. Nach Lease-Ablauf darf eine
andere Instanz übernehmen; danach sind Rückmeldungen des früheren Besitzers
wirkungslos.

**Transportsequenz:** Jeder Auftrag enthält `serverSequence` und `consumerKind`;
die Sequenz wird zusätzlich in das eingebettete normalisierte Ereignis gespiegelt.
Sie ist je logischem Stream `(ConsumerKind, ProviderInstallationKey, Host,
RepositoryId)` durable, strikt monoton und eindeutig, kann aber Lücken haben. Sie
ist nur eine serverseitige Transport-/Moduswechsel-Marke und keine fachliche
Zustellsequenz der späteren MCP-Orchestrierung.

**Leerabruf:** Ein Poll ohne offene Aufträge ist eine einzelne begrenzte,
indexgestützte SQLite-Abfrage und erzeugt keine Hintergrundarbeit, keine
Writes und keine zusätzlichen Server-Ressourcen je Auftrag.


### `GET`/`POST /register`

**Beschreibung:** Erst-Registrierung; nur ausgeliefert/verarbeitet, solange
`UserManager.Users.Any() == false` — sonst Redirect `/`.

**Formularfelder (POST):**

| Name | Typ | Pflicht | Beschreibung |
|------|-----|---------|--------------|
| `username` | string | Ja | Benutzername (Identity-Zeichensatz) |
| `password` | string | Ja | ≥ `PasswordPolicy.MinLength` (8) |
| `confirmPassword` | string | Ja | muss `password` entsprechen |
| `__RequestVerificationToken` | string | Ja | Antiforgery-Hidden-Feld |

**Rückgabe:** Erfolg → Redirect `/` (Konto angelegt, Rolle `Administration`,
sofort angemeldet); Fehler → Seite mit deutscher Fehlermeldung.

### `GET`/`POST /login`, `POST /logout`

**Beschreibung:** Anmeldung (`PasswordSignInAsync`, `lockoutOnFailure: true`)
und Abmeldung (`SignOutAsync` → Redirect `/login`). `GET /login` leitet
bereits Angemeldete auf `/` weiter.

**Formularfelder (login):** `username`, `password`, Antiforgery-Hidden-Feld.

**Fehlerfälle:** generische Meldung bei falschen Daten; `IsLockedOut` →
Sperr-Hinweis mit Restdauer; `IsDeactivated` → „Dieses Konto ist deaktiviert."

### `GET /profile`, `POST /profile/password`, `POST /profile/theme`

**Beschreibung:** Profilseite mit Konto-Übersicht, Anzeige-Einstellung und
Passwortänderung des eigenen Kontos. `POST /profile/password` ruft
`UserManager.ChangePasswordAsync` (danach `RefreshSignInAsync`);
`POST /profile/theme` speichert die Theme-Einstellung über
`UserManager.UpdateAsync` in der `AspNetUsers`-Spalte `Theme`.

**Formularfelder (password):** `currentPassword`, `newPassword`,
`confirmPassword`, Antiforgery-Hidden-Feld. Erfolg → Redirect
`/profile?msg=password-changed`.

**Formularfelder (theme):** `theme` (`auto`/`light`/`dark`, case-insensitiv,
`Enum.IsDefined`-Prüfung auf `ThemePreference`), Antiforgery-Hidden-Feld.
Erfolg → Redirect `/profile?msg=theme-saved`; ungültige oder fehlende Werte
rendern die Profilseite direkt mit der Fehlermeldung „Unbekannte
Anzeigeeinstellung." (kein Redirect).

### `GET /access-denied`

**Beschreibung:** Verständliche 403-Seite (anonym erreichbar, rendert bei
angemeldetem Benutzer die Navigation).

### Admin-Endpunkte (Policy `AdminOnly`, alle POSTs mit Antiforgery)

| Route | Methode | Zweck |
|-------|---------|-------|
| `/admin/users` | GET | Benutzerliste + Anlege-Formular |
| `/admin/users` | POST | Benutzer anlegen (`username`, `password`, `role`) |
| `/admin/users/{id}/role` | POST | Stufe ändern (`role` ∈ `Administration`/`Ueberwacher`) |
| `/admin/users/{id}/deactivate` | POST | Konto deaktivieren |
| `/admin/users/{id}/activate` | POST | Konto aktivieren |
| `/admin/users/{id}/delete` | GET/POST | Bestätigungsseite / unwiderrufliches Löschen |
| `/admin/users/{id}/unlock` | POST | Sperrung zurücksetzen |
| `/admin/tokens` | GET | Token-Liste (`?created={guid}` liefert einmalig den Klartext) |
| `/admin/tokens` | POST | Token anlegen (`label`, 1–200 Zeichen; `consumerKind` ∈ `Classic`/`SmartOrchestration`, fehlend = `Classic`) → Redirect `?created={guid}` |
| `/admin/tokens/{id}/revoke` | GET/POST | Bestätigungsseite / Widerruf — erfordert die gesetzte Checkbox `confirmRevoke`; ohne sie wird die Bestätigungsseite mit Fehlermeldung erneut gerendert |
| `/admin/settings` | GET | Einstellungsseite (Sitzungsdauer, Update-Status/-Formular) |
| `/admin/settings/session-duration` | POST | Sitzungsdauer setzen (`minutes`, 5–43200) |
| `/admin/settings/update` | POST | Update-Einstellungen speichern (`channel` ∈ `stable`/`prerelease`, `mode` ∈ `off`/`check`/`install`, `installTime` `HH:mm` — Pflicht bei `mode=install`) |
| `/admin/settings/update/check` | POST | Update-Prüfung auslösen (Prüfung + Download eines gefundenen Pakets) |
| `/admin/settings/update/install` | POST | Installation starten — erfordert die gesetzte Checkbox `confirmDowntime`; bei Erfolg statische Seite „Update wird installiert" statt Redirect |
| `/admin/settings/update/lock-reset` | POST | Verwaiste Installations-Sperre zurücksetzen (nur wenn Lock existiert und `IsLockStale` gilt) |

**Erfolgsantworten:** Redirect auf die jeweilige GET-Seite mit
`?msg=<meldung>` (Post/Redirect/Get) — Ausnahme: Ein erfolgreich gestarteter
Update-Installationslauf antwortet mit der statischen Seite „Update wird
installiert", weil das Installationsskript den Prozess anhält und ein
Redirect-Ziel nicht mehr ausgeliefert werden könnte. Fachliche Fehlschläge
rendern die Seite direkt mit `?err`-bzw. Inline-Fehlermeldung.
