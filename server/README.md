# Softwareschmiede StatusServer

Eigens gehostete Status-Webseite für die Remote-Übersicht (Issue 478, Benutzerverwaltung:
Issue 487). Der Server nimmt Status-Snapshots der Softwareschmiede-App-Instanzen über
einen SignalR-Hub entgegen, holt ergänzend öffentliche GitHub-Daten (Pull Requests,
Releases, offene Issues) und rendert alles als schlanke, read-only HTML-Seite. Zugang
zur Seite erhalten nur angemeldete Benutzer (Cookie-Anmeldung, ASP.NET Core
Identity + SQLite).

## Endpunkte

| Endpunkt | Zweck | Zugriff |
|----------|-------|---------|
| `GET /` | Server-gerenderte Status-Seite (HTML, Meta-Refresh `Page:RefreshSeconds`) | Anmeldung (Stufen `Administration` oder `Ueberwacher`) |
| `GET /status.json` | Maschinelle Sicht (JSON: `generatedUtc`, `instances`, `gitHub`; bei aktiver Repository-Erkennung zusätzlich `gitHubDiscovery`) | Anmeldung (beide Stufen) |
| `POST /relay` | SignalR-Hub für die App-Instanzen (`RegisterInstance`, `PushSnapshot`) | Relay-Token aus der Datenbank (`access_token`-Query oder Bearer-Header) |
| `GET`/`POST /register` | Erst-Registrierung (nur solange kein Benutzer existiert) | anonym |
| `GET`/`POST /login` | Anmeldung (3 Fehlversuche → Sperrung für 1 Stunde) | anonym |
| `POST /logout` | Abmeldung | angemeldet |
| `GET /profile`, `POST /profile/password`, `POST /profile/theme` | Eigenes Profil / Passwort ändern / Anzeige-Theme wählen | angemeldet |
| `GET /access-denied` | Hinweisseite bei fehlender Berechtigung (z. B. `Ueberwacher` auf Admin-URLs) | anonym |
| `/admin/users`, `/admin/tokens`, `/admin/settings` | Verwaltungs-UI (Benutzer, Relay-Tokens, Sitzungsdauer, Updates) | Stufe `Administration` |
| `GET /admin/events/errors` | Fehlersicht der Ereignisverarbeitung: endgültig fehlgeschlagene Arbeitsaufträge (werden niemals automatisch gelöscht) und je Anbindung gezählte Webhook-Ablehnungen (HTTP 401 am Eingang — GitHub wiederholt solche Zustellungen nicht) | Stufe `Administration` |
| `/mcp` | MCP-Endpunkt (Streamable HTTP, stateless) mit dem Tool `trigger_update` für die bedarfsausgelöste Update-Prüfung/-Installation durch Orchestrierungs-Systeme; die Installation erfordert `confirmDowntime=true`, weil sie den Server neu startet | ausschließlich das dedizierte Admin-Maschinentoken aus `McpAdmin:Token` (`Authorization: Bearer …`; **keine** Consumer-Relay-Tokens, kein Query-Token, keine Cookie-Session; ohne Konfiguration fail-closed deaktiviert) — siehe [MCP-Update-Trigger](#mcp-update-trigger-mcp) |
| `/api/admin/github-apps` | Maschinelle Verwaltung der GitHub-App-Anbindungen (CRUD + Status, JSON; keine Server-UI) | Relay-Token (`Authorization: Bearer …`) |
| `POST /api/github-apps/{id}/webhook` | Öffentlicher Empfang von GitHub-Webhooks einer konkreten Anbindung | anonym, ausschließlich HMAC-Signatur `X-Hub-Signature-256` |
| `/api/scm/work-orders/v1` | Versionierte HTTP-Pull-Abholung und Statusrückmeldung von SCM-Arbeitsaufträgen | Relay-Token (`Authorization: Bearer …` oder `access_token`-Query) |
| `GET /repositories/{id}/statistics` | HTML-Statistikseite eines GitHub-Repositories (Kennzahlen, Trend, Aufgabenentwicklung und Altersstruktur als inline SVG); `{id}` ist die numerische GitHub-Repository-Id; unbekannte Ids liefern eine verständliche HTML-404 | Anmeldung (beide Stufen) |
| `POST /repositories/{id}/statistics/refresh` | Manuelle Aktualisierung der Repository-Statistik (PRG-Redirect zurück auf die Statistikseite; überbrückt das Frischefenster, erzwingt aber keinen Full-Scan und respektiert Serialisierung sowie den persistierten Wiederanlaufzeitpunkt nach Rate-Limits/Fehlern) | Anmeldung (beide Stufen) + Antiforgery |

## Erststart (Setup)

Beim ersten Start legt der Server das Verzeichnis `data/` samt SQLite-Datenbank
(`data/statusserver.db`) an und führt die Migrationen aus. Solange noch kein Benutzer
existiert, leitet jeder Aufruf von `/` auf `/register` weiter: Der **erste registrierte
Benutzer erhält die Stufe `Administration`**; danach ist die Registrierung dauerhaft
geschlossen und weitere Benutzer legt ausschließlich die Administration über
`/admin/users` an.

### Benutzerverwaltung (Admin-UI)

- **Benutzer** (`/admin/users`): anlegen (Name, Passwort mit mindestens 8 Zeichen,
  Stufe `Administration`/`Ueberwacher`), Stufe nachträglich ändern,
  deaktivieren/aktivieren, löschen, Sperrung zurücksetzen.
  Der letzte aktive Administrator kann weder deaktiviert, gelöscht noch herabgestuft werden.
  Stufenänderungen und Deaktivierungen wirken zeitnah auch auf bestehende Sessions.
- **Relay-Tokens** (`/admin/tokens`): Token mit Label und Consumer-Art
  (`Klassische Überwachung` oder `Smarte Orchestrierung`) anlegen — der
  **Klartext wird genau einmal** angezeigt und gehört in die App-Einstellungen
  (Remote-Übersicht); gespeichert wird nur der SHA-256-Hash. Die Consumer-Art
  trennt spätere klassische und smarte SCM-Transportströme serverseitig; für die
  bestehende App ist `Klassische Überwachung` die richtige Wahl. Die Art muss bei der
  Anlage **ausdrücklich gewählt** werden — es gibt keinen stillen Standard; fehlende oder
  ungültige Angaben sind ein Validierungsfehler. Sie ist nachträglich über eine eigene
  Bestätigungsseite änderbar (mit Warnung und Pflichtbestätigung): Die Umhängung gilt
  sofort, Abrufe mit der bisherigen Art werden danach fail-closed abgelehnt, und die
  Nachrüstung verpasster Ereignisse der neuen Art beginnt frühestens am Umhängezeitpunkt —
  niemals historisch. Der Widerruf läuft über eine eigene
  Bestätigungsseite mit Pflicht-Bestätigung (Checkbox) — ohne Markierung wird
  nichts widerrufen. Widerrufene Tokens bleiben zur
  Nachvollziehbarkeit in der Liste, berechtigen aber nicht mehr zum `/relay`-Connect.
  Ohne Tokens lehnt der Hub alle Verbindungen ab.
- **Einstellungen** (`/admin/settings`): Sitzungsdauer der Anmeldesession in Minuten
  (5–43200, Default 480), gilt ab der nächsten Cookie-Ausstellung/-Erneuerung.
  Darunter die Sektion **Updates** für die automatische Aktualisierung des Servers
  (siehe [Automatische Updates](#automatische-updates)).

### Sperrung, Deaktivierung, Recovery

- Nach **3 fehlgeschlagenen Anmeldeversuchen** ist das Konto für **1 Stunde** gesperrt;
  die Administration kann die Sperrung vorzeitig zurücksetzen.
- **Deaktivierte** Konten können sich nicht anmelden und verlieren bestehende
  Sessions sofort; Aktivieren nur durch die Administration.
- **Alle Administratoren ausgesperrt?** Es gibt bewusst keinen In-App-Recovery-Weg:
  das `data`-Verzeichnis löschen und den Server neu starten — der Setup-Lauf
  (`/register`) beginnt von vorn. Snapshots im Arbeitsspeicher-Cache gehen dabei
  ohnehin verloren.

## Anzeige-Theme (Light/Dark)

Die gesamte Web-UI unterstützt ein Light- und ein Dark-Schema ohne JavaScript —
das wirksame Schema steht als `data-theme`-Attribut am `<html>`-Tag, die
Umschaltung läuft über CSS Custom Properties:

- Jeder angemeldete Benutzer wählt auf der Profilseite (`/profile`) zwischen
  **„Automatisch (System)"**, **„Light"** und **„Dark"**; die Auswahl wird pro
  Benutzer in der Datenbank persistiert (`AspNetUsers`-Spalte `Theme`, Default
  `Automatisch` für Bestandskonten) und gilt ab dem nächsten Seitenaufruf —
  es gibt kein Live-Umschalten.
- **„Automatisch"** folgt der `prefers-color-scheme`-Media-Query des Browsers
  (Fallback Light); explizit gewähltes `Light`/`Dark` gewinnt gegen die
  Systemeinstellung.
- Anonyme Seiten (Login, Registrierung, Fehlerseiten) rendern immer im
  Automatisch-Modus — ohne Konto gibt es keine manuelle Auswahl.

## Lokal starten

```bash
cd server/Softwareschmiede.StatusServer
dotnet run
# lauscht auf http://localhost:5055 (Properties/launchSettings.json)
```

Danach im Browser `http://localhost:5055` öffnen — der erste Aufruf landet im Setup
(`/register`). Ein Relay-Token für die App-Verbindung wird über `/admin/tokens`
erzeugt (kein Dev-Fallback mehr).

## Konfiguration (`appsettings.json`)

| Sektion | Schlüssel | Bedeutung |
|---------|-----------|-----------|
| `App` | `StaleAfterSeconds` | Ab wann ein verbundener Snapshot als veraltet gilt (Default 300 s) |
| `GitHub` | `Repositories` | `["owner/repo", …]` — Repos für PR-/Release-/Issue-Sektionen |
| `GitHub` | `Token` | Optionales PAT für höhere Rate-Limits (siehe Token-Scopes im Abschnitt „Automatische Repository-Erkennung") |
| `GitHub` | `CacheTtlSeconds` | Mindestabstand zwischen GitHub-Abrufen; ETag/304 wird zusätzlich genutzt |
| `GitHub` | `AutoDiscover` | Opt-in-Schalter der automatischen Repository-Erkennung (Default `false`) |
| `GitHub` | `AutoDiscoverAffiliation` | Kommagetrennte Affiliation für `/user/repos` (Default `owner`) |
| `GitHub` | `AutoDiscoverVisibility` | `public` (Default), `all` oder `private` |
| `GitHub` | `AutoDiscoverSort` | `created`, `updated`, `pushed` oder `full_name` (Default `full_name`) |
| `GitHub` | `AutoDiscoverSortDirection` | Optional `asc`/`desc`; leer = `asc` bei `full_name`, sonst `desc` |
| `GitHub` | `AutoDiscoverMaxRepositories` | Obergrenze zusätzlich erkannter Repositories; `0` (Default) = unbegrenzt |
| `GitHub` | `AutoDiscoverIncludeArchived` | Archivierte Repositories einbeziehen (Default `false`) |
| `GitHub` | `AutoDiscoverIncludeForks` | Forks einbeziehen (Default `false`) |
| `GitHub` | `AutoDiscoverPublicOwner` | Owner für die tokenlose öffentliche Erkennung über `/users/{owner}/repos` |
| `Page` | `RefreshSeconds` | Meta-Refresh-Intervall der HTML-Seite |
| `Data` | `DatabasePath` | Interner Override für den SQLite-Pfad (Default `<ContentRoot>/data/statusserver.db`); primär für Tests gedacht |
| `Data` | `SecretsDirectory` | Verzeichnis des verschlüsselten SecretStorage (Default `<Verzeichnis der StatusServer-DB>/secrets`, also regulär `<ContentRoot>/data/secrets`) |
| `SecretStorage` | `MasterKey` | Base64-kodierter 32-Byte-AES-256-Schlüssel; **produktiv zwingend erforderlich** — ohne ihn scheitert der Serverstart. Nur in der Development-Umgebung darf stattdessen `master.key` im Secrets-Verzeichnis erzeugt/gelesen werden |
| `RepositoryStatistics` | `FreshnessMinutes` | Frischefenster der On-Demand-Auslösung in Minuten (Default 60) |
| `RepositoryStatistics` | `ScanOverlapMinutes` | Überlappung inkrementeller Scans gegen Uhren-/Leserennen (Default 5) |
| `RepositoryStatistics` | `CatchUpMinIntervalMinutes` | Mindestabstand automatisch verketteter Catch-up-Läufe als API-Schutzventil (Default 15) |
| `RepositoryStatistics` | `ClockSkewSafetySeconds` | Konservativer Sicherheitsabstand der Scan-Obergrenze ohne verwertbaren GitHub-`Date`-Header (Default 60) |
| `RepositoryStatistics` | `FullReconciliationIntervalHours` | Rhythmus vollständiger Bestandsabgleiche bei anfallenden Aktualisierungen (Default 24) |
| `RepositoryStatistics` | `PageSize`, `LeaseMinutes`, `WorkerPollSeconds`, `MaxPagesPerActivation`, `MaxActivationSeconds`, `MaxDeletionVerificationsPerFullScan`, `RetryBaseSeconds`, `RetryMaxSeconds`, `MaxNoProgressFailures` | Scan-/Lease-/Backoff-Budgets der Synchronisation (Defaults siehe `appsettings.json`) |
| `RepositoryStatistics` | `CatalogHostedServiceEnabled` | Katalog-Backfill/Scan-Hintergrunddienst (Default `true`; Testabschaltung) |
| `RepositoryStatistics` | `SyncWorkerEnabled` | Hintergrund-Sync-Worker (Default `true`; Testabschaltung) |
| `RepositoryStatistics` | `ApiBaseUrl` | Interner Test-/Diagnose-Override der GitHub-API-Basisadresse des `github-statistics`-Clients; keine zugesicherte GitHub-Enterprise-Unterstützung |
| `GitHub` | `ApiBaseUrl` | Interner Test-/Diagnose-Override nur für den read-only `github-status`-Client; keine zugesicherte GitHub-Enterprise-Unterstützung |
| `McpAdmin` | `Token` | Dediziertes Admin-Maschinentoken des MCP-Update-Triggers (`/mcp`); ohne Wert ist der Trigger fail-closed deaktiviert. Empfohlene Mindestlänge 32 Zeichen, z. B. 32 Bytes Base64Url. Nicht ins Repo einchecken — per Umgebungsvariable `McpAdmin__Token` setzen. Details und Rotation siehe [MCP-Update-Trigger](#mcp-update-trigger-mcp) |
| (top-level) | `PathBase` | Optionaler URL-Unterpfad-Präfix für den Betrieb hinter einem pfadbasierten Reverse Proxy (z. B. `/status` statt eigener Subdomain/Domain-Root); Default leer = unverändertes Verhalten. Siehe Abschnitt „PathBase-Betrieb" unten. |

Die früheren Einträge `Relay:Tokens`, `Relay:DevToken`, `Page:Username` und
`Page:Password` sind **entfallen** — Relay-Tokens kommen aus der Datenbank,
der Seitenzugriff läuft über die Cookie-Anmeldung. Ein Migrationspfad existiert
nicht; alte Einträge werden ignoriert.

Das optionale `GitHub:Token` nicht ins Repo einchecken — per Umgebungsvariable
oder User-Secrets setzen, z. B. `export GitHub__Token="github_pat_..."`.

### Automatische Repository-Erkennung (`GitHub:AutoDiscover`)

Bei `AutoDiscover=true` ermittelt der Server die anzuzeigenden Repositories
zusätzlich automatisch: Mit gesetztem benutzerbezogenem Token vollständig
paginiert über `GET /user/repos`, ohne Token als öffentlicher Fallback über
`GET /users/{owner}/repos` (erfordert `AutoDiscoverPublicOwner` und die
Sichtbarkeit `public`). Explizit konfigurierte `GitHub:Repositories` bleiben
immer erhalten und stehen in der Anzeige zuerst; Überschneidungen werden
case-insensitiv dedupliziert. Bei `AutoDiscover=false` (Default) ändert sich
nichts — weder Aufrufe noch HTML- oder JSON-Ausgabe.

- **Token-Scopes:** Für öffentliche Repositories genügt bei einem klassischen
  PAT der Scope `public_repo`; für private Repositories ist der breitere
  `repo`-Scope erforderlich. Empfohlen ist ein fine-grained PAT mit
  Repository-Zugriff auf die gewünschten Repositories: Für rein öffentliche
  Repositories genügt die automatisch enthaltene `Metadata:read`-Berechtigung;
  für private Repositories sind zusätzlich read-only `Issues`,
  `Pull requests` und `Contents` (für Releases) erforderlich.
  GitHub-App-Installations-Tokens (`ghs_…`) und Refresh-Tokens (`ghr_…`)
  werden von `/user/repos` nicht unterstützt und werden als
  Konfigurationsfehler gemeldet, ohne dass ein HTTP-Aufruf erfolgt.
- **Tokenloser Fallback:** Ohne Token wird nur dann `/users/{owner}/repos`
  verwendet, wenn `AutoDiscoverPublicOwner` gültig konfiguriert ist und die
  Sichtbarkeit `public` verlangt; sonst erscheint ein sichtbarer
  Konfigurationsfehler auf der Status-Seite und in `status.json`
  (`gitHubDiscovery.error`). Der anonyme Endpunkt hat ein deutlich niedrigeres
  Rate-Limit und liefert ausschließlich öffentliche Repositories. Ein
  gesetztes Token hat immer Vorrang — der Fallback kaschiert keine
  Token-Fehler.
- **Sichtbarkeitshinweis:** Bei `AutoDiscoverVisibility=all` oder `private`
  sind die Namen privater Repositories für alle berechtigten Nutzer der
  Status-Seite (Rollen `Administration` und `Ueberwacher`) sichtbar. Der
  Default `public` blendet private Repositories zusätzlich serverseitig aus.
- **Kappung und Fehleranzeige:** `AutoDiscoverMaxRepositories > 0` begrenzt
  nur die zusätzlich erkannten Repositories; die Kappung wird in HTML und
  unter `gitHubDiscovery` (`isTruncated`, `maxRepositories`) sichtbar.
  Discovery-Fehler, veraltete (stale) Erkennungsdaten und leere Ergebnisse
  erscheinen als kompakter Abschnitt „GitHub Repository-Erkennung" auf der
  Status-Seite; explizit konfigurierte Repositories bleiben bei
  Discovery-Fehlern immer sichtbar.
- **Rate-Limit:** Jedes effektiv angezeigte Repository erzeugt drei weitere
  API-Abrufe (Pull Requests, Releases, Issues). Der TTL-/ETag-Cache begrenzt
  Folgeaufrufe; bei vielen erkannten Repositories ist
  `AutoDiscoverMaxRepositories` die empfohlene Betriebsbegrenzung.

## GitHub-App-Anbindungen (Admin-API und SecretStorage)

Der Server kann mehrere extern in GitHub registrierte GitHub Apps als Anbindungen
verwalten. Er legt oder verändert dabei **keine** App-Objekte bei GitHub; verwaltet
werden ausschließlich die lokal benötigten Anbindungsdaten Name, App-ID, Private Key
und Webhook Secret. Eine allgemeine Server-Admin-UI dafür existiert bewusst nicht —
der vorgesehene Nutzer ist der Einrichtungs-Wizard der WPF-Anwendung. Nach dem
Speichern zeigt dieser Wizard die vollständige öffentliche Webhook-URL der Anbindung
zum Kopieren an. Die laienverständliche vollständige Einrichtungsanleitung liegt unter
`docs/help/einstellungen/github-app-einrichten.md`.

Alle Endpunkte unter `/api/admin/github-apps` verwenden dasselbe maschinelle
Relay-Token-Verfahren wie `/relay`, jedoch ausschließlich als
`Authorization: Bearer <token>`; anders als beim SignalR-Relay werden Query-Tokens
hier bewusst nicht akzeptiert, damit sie nicht in URLs oder Proxy-Logs landen.
Unbekannte oder widerrufene Tokens erhalten
`401 Unauthorized`. Die API liefert niemals Private Keys oder Webhook Secrets zurück.

| Methode/Pfad | Zweck |
|--------------|-------|
| `GET /api/admin/github-apps` | Alle Anbindungen mit Metadaten und Vollständigkeitsflags listen |
| `POST /api/admin/github-apps` | Anbindung anlegen (`name`, `appId`, `privateKey`, `webhookSecret`) |
| `GET /api/admin/github-apps/{id}` | Eine Anbindung lesen (ohne Geheimnisinhalte) |
| `PUT /api/admin/github-apps/{id}` | Anbindung vollständig aktualisieren; Private Key und Webhook Secret werden ersetzt |
| `DELETE /api/admin/github-apps/{id}` | Anbindung inklusive ihrer gespeicherten Geheimnisse entfernen |
| `GET /api/admin/github-apps/status` | Gesamtstatus (`totalCount`, `completeCount`, `incompleteCount`, `isComplete`) samt Einzelstatus |
| `GET /api/admin/github-apps/{id}/status` | Einzelstatus (`hasPrivateKey`, `hasWebhookSecret`, `isComplete`; vorhandene Einträge müssen zusätzlich mit dem aktuellen Master-Schlüssel integritätsgesichert lesbar sein) |
| `GET /api/admin/github-apps/migration` | Nicht geheime Migrationsdiagnose der erweiterten Ereignis-Zielkonfiguration je Anbindung (Berechtigungen, Webhook-Abonnements, bereits beobachtete Zustellungen, fehlende Anforderungen und manueller Migrationsweg) |

Die serverseitige `id` ist eine neu vergebene GUID und damit auch dann eindeutig,
wenn dieselbe GitHub-App-ID mehrfach verwaltet wird (z. B. für mehrere Installationen
derselben App). Die App-ID ist bewusst nicht eindeutig.

### Benötigte GitHub-App-Rechte und Webhook-Ereignisse

Für die bei GitHub registrierte App genügen lesende Repository-Berechtigungen:
**Issues: Read-only**, **Pull requests: Read-only**, **Dependabot alerts: Read-only**,
**Actions: Read-only** sowie die von GitHub implizit vorgegebene
**Metadata: Read-only**. Schreib-, Organisations- oder Kontorechte sind nicht
erforderlich. Dieselben Leserechte decken die bisherigen Reconciliation-Endpunkte für
Repositories, Issues, Issue-Kommentare und Pull Requests ab. Der Bereich **Checks**
ist in dieser Ausbaustufe bewusst nicht erforderlich.

Unter **Subscribe to events** müssen **Issues**, **Issue comment**, **Pull request**,
**Pull request review**, **Pull request review comment**, **Dependabot alert** und
**Workflow run** ausgewählt werden. Fachlich ausgewertet werden die 13 logischen
Ereignistypen: Issue/PR-Erstellung, Issue-/PR-Kommentare in allen drei PR-Formen,
Issue-/PR-Zuweisung, Reviewer-Anforderung, Issue-/PR-Schließen, Issue-Wiedereröffnen,
Dependabot-Erstellung/-Wiedereröffnung, Dependabot-Schließen und handlungsbedürftige
Workflow-Run-Abschlüsse. `check_run` und `check_suite` erzeugen keine normalisierten
Ereignisse. Die Ereignisse `installation` und `installation_repositories` sendet GitHub
nach seiner Dokumentation bei jeder GitHub App automatisch; sie können nicht manuell
abonniert werden. Der Webhook sollte als Content-Type `application/json` konfiguriert
werden, damit der Server den Body als GitHub-JSON-Payload verarbeiten kann.


### Migrationsdiagnose der erweiterten GitHub-App-Ereignisse

`GET /api/admin/github-apps/migration` liefert je verwalteter Anbindung eine nicht
geheime Diagnose der Zielkonfiguration. Der Server liest dafür `GET /app` mit dem
App-JWT, wertet die registrierten Repository-Berechtigungen und abonnierten
Webhook-Namen aus und kombiniert sie mit den bereits durable in
`GitHubWebhookDeliveries` beobachteten Ereignisarten. Die Antwort benennt je
Zielereignisart fehlende Berechtigungen/Abonnements, markiert beobachtete bzw.
konfiguriert zustellfähige Ereignisse und enthält den manuellen GitHub-Migrationsweg
einschließlich der notwendigen Genehmigung neuer Berechtigungen an bestehenden
Installationen. Bei unvollständigen Anbindungen oder einem Fehler der
Metadatenanfrage bleibt die Antwort verfügbar und trägt eine ehrliche
`metadataError`-Diagnose, statt still eine migrierte Konfiguration vorzutäuschen.
Die WPF-Anwendung zeigt dieselbe Diagnose in den Einstellungen als
„Ereignis-Migration“ an.

### Schutzform der Geheimnisse

Die reguläre SQLite-Datenbank `statusserver.db` enthält nur nicht geheime Metadaten
(`GitHubAppConnections`: Id, Name, App-ID, Zeitstempel). Private Key und Webhook
Secret werden dagegen mit **AES-256-GCM** verschlüsselt in einer separaten SQLite-
Datei `secrets.db` im SecretStorage-Verzeichnis abgelegt. Dadurch tauchen sie weder
in Tabellen der regulären Datenbank noch in einer Sicherung allein dieser Datenbank
im Klartext auf; selbst die Secret-Datenbank enthält nur Nonce, Ciphertext und
Authentication-Tag.

Der Master-Schlüssel ist ein 256-Bit-Schlüssel und ist **produktiv zwingend** als
Base64-Wert über die Konfiguration bzw. Umgebungsvariable `SecretStorage__MasterKey`
bereitzustellen (niemals ins Repository einchecken). Der verbindliche Produktivweg
ist damit außerhalb der Datenablage; ohne konfigurierten Schlüssel scheitert der
Serverstart außerhalb der Development-Umgebung sofort mit einer klaren
Fehlermeldung (fail-fast). Nur im Entwicklungsmodus (`ASPNETCORE_ENVIRONMENT=Development`)
erzeugt/liest der Server beim ersten Start stattdessen eine lokale `master.key`-Datei
im SecretStorage-Verzeichnis; in allen anderen Umgebungen wird eine solche Datei —
selbst wenn sie noch vorhanden ist — nicht verwendet. Schlüssel aus Konfiguration und
`master.key` sind formatgleich (Base64-kodierter 32-Byte-Wert, gleiche AES-256-GCM-Krypto),
sodass eine Entwicklungsablage durch Übernahme des Base64-Werts in die Konfiguration
produktiv weiterlesbar bleibt. Das Verzeichnis wird beim
Start auf das aktuelle Serverkonto beschränkt (Windows: vererbungsgeschützte ACL mit
Vollzugriff nur für dieses Konto; Unix: `0700`); eine erzeugte Schlüsseldatei erhält
zusätzlich besitzerexklusive Rechte (Unix: `0600`). Beim
Standardpfad liegt es unter `data/secrets` und wird damit vom Update-Schutz für
`data/*` mit erfasst. Ein Backup des gesamten Datenverzeichnisses enthält die
Geheimnisse nur verschlüsselt; für die Wiederherstellung werden `secrets.db` und
Master-Schlüssel gemeinsam benötigt.

### GitHub-App-Authentifizierung

Serverintern erzeugt `GitHubAppAuthService` aus App-ID und Private Key ein
RS256-signiertes App-JWT (GitHub-konforme `iat`/`exp`/`iss`-Claims) und kann damit
per `POST /app/installations/{installationId}/access_tokens` ein Installations-
Zugriffstoken beziehen. Diese Tokens werden nicht persistiert und sind kein Bestandteil
der Admin-API-Antworten. Die bisherige read-only PAT-Statusaggregation unter
`GitHub:Token` bleibt davon unberührt.

### GitHub-Webhook-Empfang

Jede Anbindung besitzt einen eigenen öffentlichen Webhook-Endpunkt:

```text
POST /api/github-apps/{anbindungs-id}/webhook
```

Die `anbindungs-id` ist die serverseitige GUID aus der Admin-API bzw. der
Wizard-Anlage. Bei Betrieb unter `PathBase` lautet die extern in der GitHub App
einzutragende Adresse entsprechend
`https://<server-host><pathbase>/api/github-apps/{anbindungs-id}/webhook`.
Der Endpunkt ist bewusst anonym erreichbar und hängt nicht an der Cookie-
Anmeldung oder einem Relay-Token; Authentizität entsteht ausschließlich durch
GitHubs HMAC-SHA256-Signatur im Header `X-Hub-Signature-256` über den exakten
rohen Request-Body mit dem Webhook Secret dieser einen Anbindung.

Verhalten im Überblick:

- `202 Accepted`: Die Signatur ist gültig und die Zustellung wurde vor der
  Antwort dauerhaft in `GitHubWebhookDeliveries` gespeichert. Der JSON-Status
  ist `accepted` oder bei bereits bekannter `X-GitHub-Delivery`-Kennung
  `duplicate`; Duplikate erzeugen keine zweite Zeile oder Verarbeitungswirkung.
- `401 Unauthorized`: Signatur fehlt, ist malformed oder passt nicht zum
  anbindungsspezifischen Secret; es entsteht keinerlei Speicherung.
- `400 Bad Request`: `X-GitHub-Delivery` oder `X-GitHub-Event` fehlt bzw. ist
  ungültig; `404 Not Found` bei unbekannter Anbindungs-ID; `413` bei mehr als
  32 MiB Payload.
- `503 Service Unavailable`: Das gespeicherte Webhook Secret ist nicht lesbar.
- `500 Internal Server Error`: Die validierte Zustellung konnte nicht dauerhaft
  gespeichert werden. GitHub kann sie deshalb erneut zustellen.

Die Tabelle `GitHubWebhookDeliveries` ist der authentisch validierte Eingangsbeleg
(Anbindung, Delivery-Kennung, Eventtyp, rohe Payload, SHA-256 der vollständigen
Originalpayload, Trunkierungsflag, Empfangszeitpunkt). Die Ablage der rohen Payload
ist auf 256 KiB begrenzt; der Hash wird immer vor der Begrenzung über die vollständige
Zustellung gebildet. Bei jeder unterstützten fachlichen Kombination entsteht atomar
derselben Transaktion zusätzlich ein SCM-neutraler Arbeitsauftrag in `ScmWorkOrders`;
unbekannte Aktionen und `check_run`/`check_suite` werden nach durable Rohablage ohne
Auftrag verworfen. Der Server protokolliert Annahme, Duplikate und Verwerfungen nur
mit technischen Kennungen und Payload-Größe — niemals mit Secret oder Payload-Inhalt.
Zur Datenminimierung scrubbt der Retention-Hintergrunddienst den gespeicherten
`RawPayload`-Inhalt 30 Tage nach Empfang; die inhaltsfreie Delivery-Zeile mit
Delivery-Kennung, technischen Metadaten, SHA-256 und Trunkierungsflag bleibt als
Deduplizierungs- und Wiederholungsschutz erhalten.

### SCM-Ereignis-Transformation und Arbeitsauftrags-Puffer

Der `GitHubWebhookEventTransformer` bildet die freigegebenen Payloads auf das
generische SCM-Ereignismodell `ScmEventObservation` aus
`Softwareschmiede.Plugin.Contracts` ab und bettet zusätzlich ein versioniertes
`ScmNormalizedEvent` (`eventContractVersion=2`) ein. Er lädt keine GitHub-Ressourcen
nach: Voraussetzung ist die bereits erkannte Installation↔Repository-Zuordnung des
Payloads. Fehlt sie oder ein Pflichtfeld, wird die Zustellung nicht durable
angenommen (500/Neuzustellung). Die drei klassischen Textkombinationen behalten
exakt ihre bisherigen `ContentKey`/`EventKey`-Werte. Neue zustandsbezogene
Ereignisse verwenden `ScmContentKind.State`, die neuen Referenzarten
`SecurityAlert`/`WorkflowRun` und fachliche Ereignisschlüssel mit den verbindlichen
Diskriminatoren; bei Workflow-Runs sind Run-ID und `run_attempt` Teil des Schlüssels.

Das eingebettete Normalmodell enthält Delivery-ID, rohes `event.action`,
normalisiertes `kind`, Repository samt `default_branch` und Owner-Node-ID,
Installation, Sender mit Node-/numerischer ID, Referenz, Zeitpunkt, typspezifische
Akteure sowie PR-, Dependabot- und Workflow-Kontext. Die transportierte Rohpayload
ist auf 256 KiB gekappt und trägt Trunkierungsflag plus SHA-256 des ungekürzten
Originals. Viewer-/Berechtigungsfelder enthalten weiterhin konservative Platzhalter
der Installation (`github-app`, `CanWrite=false`); sie sind nicht Teil des
`EventKey` und werden später in der App erneut aufgelöst.

`ScmWorkOrders` ist ein SCM-neutraler Transport-Puffer und kein App-WorkItem.
Jeder Auftrag trägt die serialisierte generische Beobachtung, Repository- und
Referenzdaten, `EventKey`, `DeduplicationKey = ProviderInstallationKey + "/" +
EventKey`, den groben Status (`Pending`/`Running`/`Completed`/`Failed`), Lease-,
Retry- und Diagnosefelder. Der `ProviderInstallationKey` hat die Form
`github-app/{anbindungs-id}/installation/{installation-id}`; überlappende
Repositories mehrerer Apps/Installationen werden daher niemals zu einem Auftrag
zusammengefasst. Eine neue Delivery desselben fachlichen Inhaltsstands erzeugt
einen Rohbeleg, aber keinen zweiten Auftrag.

Der `ScmWorkOrderStore` ist bewusst frei von GitHub-Typen.
`TryReserveAsync` reserviert fällige Aufträge über einzelne atomare
SQL-UPDATEs owner- und lease-gebunden; `ListAvailableAsync` liefert fällige oder
abgelaufen reservierte Aufträge als begrenzte Lesefrage, `ReleaseAsync` gibt eine
eigene Lease wieder frei. `MarkCompletedAsync` und `RecordFailureAsync` schalten
die Endmeldung ebenfalls in einzelnen atomaren owner-gebundenen Updates um.
Der Versuchszähler `AttemptCount` zählt Zustellversuche einheitlich über alle
Verlust- und Meldungsarten: gemeldete Verarbeitungsfehler, Nichtzuständigkeits-
Freigaben sowie verlorene Zustellungen (Lease-Ablauf ohne Endmeldung, gezählt bei
der Übernahme). Fehler werden mit 30 s/2 min/10 min/30 min plus 0–3 s Jitter erneut
fällig; nach acht Zustellversuchen ist der Auftrag dauerhaft `Failed` samt gekürzter
Diagnose. Eine Nichtzuständigkeits-Freigabe lässt den Auftrag für andere Instanzen
sofort fällig, sperrt aber den freigebenden Besitzer selbst über eine individuell
persistierte, pro Besitzer eskalierende Sperrfrist (Tabelle
`ScmWorkOrderReleaseBackoffs`: je Besitzer eine Zeile mit eigenem Freigabezähler,
gleiche Staffel 30 s/2 min/10 min/30 min über den eigenen Zähler) von der erneuten
Reservierung. Weil die Menge aller freigebenden Besitzer auftragsbezogen persistent
ist, können mehrere falsche Instanzen im Round-Robin ihre Sperrfristen nicht
gegenseitig löschen: Jede falsche Instanz akkumuliert ihren eigenen Backoff, und
die zuständige Instanz — die niemals freigibt und daher nie in der Menge erscheint —
behält jederzeit eine reale, ungedämpfte Zustellchance, bevor das endliche
Versuchsbudget verbraucht ist. Der administrative Requeue (Fehlersicht) setzt neben
dem Versuchszähler auch alle Besitzer-Sperrfristen des Auftrags zurück.
Ein Hintergrunddienst entfernt **abgeschlossene** Aufträge (`Completed`) 30 Tage
nach dem Endzeitpunkt. Endgültig fehlgeschlagene Aufträge werden dagegen **niemals
automatisch gelöscht**: Sie sind ein dauerhafter Fehlerzustand, der in der
Fehlersicht `/admin/events/errors` sichtbar bleibt, bis die Ursache fachlich
geklärt ist (Projektregel „kein lautloser Verlust"). Der Puffer benötigt zu
keinem Zeitpunkt eine verbundene Softwareschmiede-Instanz.

### HTTP-Pull-Abholung der SCM-Arbeitsaufträge

Unter `/api/scm/work-orders/v1` liegt die maschinelle Abholschnittstelle für
Softwareschmiede-Instanzen. Sie verwendet dasselbe Relay-Token-Verfahren wie
`/relay` (Bearer-Header oder `access_token`-Query) und keine Identity-Cookies.
Die Verträge liegen versioniert in `src/Softwareschmiede.StatusContracts` und
tragen das generische SCM-Ereignis typisiert als `ScmEventObservation`. Version 2
bettet das normalisierte Ereignis samt gekappter Rohpayload ein; es gibt keine
GitHub-spezifischen DTOs oder Secrets in dieser API. Clients ohne den optionalen
`eventContractVersion=2`-Parameter erhalten aus Kompatibilitätsgründen nur die drei
klassischen Textkombinationen; Clients mit dieser Fähigkeit erhalten zusätzlich die
erweiterten Typen.

| Methode/Pfad | Zweck |
|--------------|-------|
| `GET /api/scm/work-orders/v1/pending?maxCount={n}&eventContractVersion={v}&consumerKind={art}` | fällige unreservierte oder abgelaufen reservierte Aufträge der tokeneigenen Consumer-Art listen (Default 10, maximal 50; Leerabruf als einzelne begrenzte Lesefrage); ohne `eventContractVersion=2` nur die drei klassischen Kombinationen |
| `POST /api/scm/work-orders/v1/{orderId}/claims` | Auftrag atomar reservieren oder eigene Lease verlängern (`instanceId`, `leaseDurationSeconds`); parallele Claims haben genau einen Gewinner, Verlierer erhalten 409 ohne Auftrag |
| `POST /api/scm/work-orders/v1/{orderId}/claims/release` | eigene Reservierung als nicht anwendbar wieder freigeben; jeder Release zählt als Zustellversuch, dämpft die erneute Reservierung durch denselben Besitzer gestaffelt (andere Instanzen bleiben sofort berechtigt) und endet nach der Maximalversuchszahl sichtbar als `Failed`; die Antwort enthält den resultierenden `orderStatus` |
| `POST /api/scm/work-orders/v1/{orderId}/completion` | `Completed` oder `Failed` owner-gebunden zurückmelden; `Failed` benötigt `error`, der Server entscheidet nach Retry-Staffel über erneute Fälligkeit oder endgültigen Fehlerstatus |

Leases laufen zeitlich ab; nach Ablauf kann eine andere Instanz desselben
Consumer-Stroms den Auftrag übernehmen. Endmeldungen eines früheren Besitzers sind
danach wirkungslos. Das empfohlene spätere Poll-Intervall der App von 30–60 Sekunden
ist clientseitig und wird von diesem Endpunkt nicht erzwungen.

Jede Auftragsantwort enthält zusätzlich `consumerKind` und `serverSequence`; die
Sequenz wird auch in das eingebettete normalisierte Ereignis gespiegelt. Sie ist
je logischem Stream `(ConsumerKind, ProviderInstallationKey, Host, RepositoryId)`
persistent, strikt monoton und eindeutig, darf aber Lücken haben. Sie ist eine
reine Transport- und spätere Moduswechsel-Marke, keine fachliche
MCP-Zustellsequenz der App. Relay-Tokens besitzen serverseitig eine authoritative
Consumer-Art. Eine fehlende `consumerKind`-Deklaration bedeutet aus
Mischstandsgründen `Classic`; ein smartes Token ohne explizite
`SmartOrchestration`-Deklaration wird deshalb fail-closed mit HTTP 400 abgelehnt.
Unbekannte oder nicht zum Token passende Deklarationen werden ebenfalls mit HTTP
400 abgelehnt. Aufträge der jeweils anderen Consumer-Art sind weder auflistbar
noch claim-/release-/completion-bar; sie erscheinen wie nicht vorhanden. Die
aktuelle klassische Softwareschmiede deklariert `Classic` ausdrücklich, ältere
Apps ohne Deklaration erhalten unverändert denselben klassischen Strom.

### Fanout-Nachrüstung und Backfill-Horizont (kein lautloser Verlust)

Eingehende Webhook-Zustellungen werden durable als Rohbeleg (`GitHubWebhookDeliveries`
mit Rohpayload, gekappt auf 256 KiB) gespeichert, bevor sie verarbeitet werden. Der
`GitHubWebhookBackfillService` rüstet daraus verpasste Fanout-Aufträge je Consumer-Art
nach — etwa wenn Ereignisse eingingen, bevor oder während kein Token dieser Art aktiv
war, oder wenn eine Verarbeitung verloren ging. Ein Hintergrunddienst läuft kurz nach
dem Serverstart, danach alle 15 Minuten sowie sofort nach Token-Anlage oder
Consumer-Art-Umhängung; die Nachrüstung ist durch die consumer-spezifische
Deduplizierung vollständig idempotent.

Der Horizont ist verbindlich nach unten begrenzt — es wird **niemals** historisch
nachgerüstet:

- **Bereitstellungs-Watermark:** Der erste Start des nachrüstungsfähigen Serverstands
  setzt den Zeitpunkt einmalig und unveränderlich (`ServerSettings`-Schlüssel
  `ScmBackfillCapableSinceUtc`).
- **Erstregistrierungs-Watermark je Consumer-Art:** Beginnt mit einer Token-Anlage
  oder -Umhängung die erste aktive Generation einer Art, wird deren Watermark auf
  diesen Zeitpunkt gesetzt; solange aktive Tokens der Art bestehen, bleibt sie stabil.
  Nach vollständigem Widerruf aller Tokens beginnt eine spätere Neuanlage eine neue
  Generation mit neuer Watermark — Ereignisse der tokenlosen Zwischenzeit sind nicht
  nachrüstungswürdig.
- **Aktivierungsmenge der Arten:** Als aktiviert gelten alle Arten mit mindestens
  einem aktiven Token. Nur wenn **überhaupt kein aktives Token** existiert, gilt als
  Kompatibilitätsfallback ausschließlich `Klassische Überwachung` als aktiviert — der
  Fallback verhindert, dass der Bestandspfad der ausgelieferten App-Generation beim
  vollständigen Token-Verlust (Rotation, versehentlicher Widerruf aller Tokens)
  lautlos Ereignisse verliert. Existiert mindestens ein aktives Token — gleich welcher
  Art —, gibt es keinen Classic-Zuschlag: Ein rein Smart-tokenisierter Betrieb ist
  damit eine reine Smart-Aktivierung. Die smarte Art kennt den Fallback ohnehin nicht —
  sie gilt nur mit aktivem Token als freigeschaltet. Entscheidung E3 in
  `docs/projects/projekt-ereignisverarbeitung/schritt-2-entscheidungen.md`.
- **Effektiver Horizont** ist das spätere der beiden Zeitpunkte. Der Filter gilt in
  der Datenbankabfrage und zusätzlich im Verarbeitungscode (Defense-in-Depth);
  insbesondere wird niemals bei `RepositoryLinkedUtc` begonnen. Payload-geleerte
  Belege im Horizont (Retention) und nicht rekonstruierbare Belege werden gezählt
  und geloggt statt lautlos übergangen.

Die periodische Reconciliation (`GitHubWorkOrderReconciliationService`) ist ebenfalls
horizontgebunden: Der Erstscan einer Anbindung beginnt frühestens am
Bereitstellungs-Watermark (nicht bei `RepositoryLinkedUtc`), und beim Fanout eines
Kandidaten gilt zusätzlich der Art-Horizont. Fortschreitende Checkpoints
(`LastScanUtc`) laufen unverändert weiter.

### Installationserkennung und Repository-Zuordnung

Der Server erkennt, auf welchen Repositories eine verwaltete GitHub App installiert
ist, und speichert diese Zuordnung dauerhaft (`GitHubAppInstallations` —
Installations-ID, Konto, Zeitstempel — und `GitHubAppInstallationRepositories` —
Repository-ID und `owner/name` je Installationszeile). Die Zuordnung hängt
ausschließlich an der Installationszeile und damit eindeutig an der Kombination aus
Anbindung und GitHub-Installations-ID: Überlappende Repositories mehrerer
Installationen (derselben oder verschiedener Apps) bleiben getrennte Datensätze.

Der Aktualisierungsweg ist zweigleisig:

- **Reaktiver Primärweg:** Eingehende `installation`- und
  `installation_repositories`-Webhooks aktualisieren die Zuordnung unmittelbar
  nach der durable Entgegennahme best-effort (`created`/`deleted` bzw.
  `added`/`removed`). Ein Verarbeitungsfehler beeinflusst die 202-Quittierung
  nicht — der Rohbeleg bleibt und der periodische Abgleich korrigiert den Bestand.
  Bei der GitHub App sind dafür die Ereignisse `installation` und
  `installation_repositories` zu abonnieren.
- **Periodisches Korrektiv:** Der Hintergrunddienst
  `GitHubAppInstallationSyncBackgroundService` listet einmal kurz nach dem
  Serverstart und danach im konfigurierten Intervall über die GitHub-App-API alle
  Installationen je vollständiger Anbindung (`GET /app/installations` mit App-JWT)
  sowie deren Repositories (`GET /installation/repositories` mit
  Installations-Zugriffstoken) und gleicht den Bestand vollständig ab: fehlende
  Installationen und Repositories werden ergänzt, entfallene entfernt. Konfiguration
  über den Abschnitt `GitHubInstallationSync` (`Enabled` standardmäßig `true`,
  `IntervalMinutes` standardmäßig 360, `InitialDelaySeconds` standardmäßig 30).

Der Abgleichskern (`GitHubAppInstallationSyncService` zusammen mit
`GitHubAppInstallationApiClient` und `GitHubAppInstallationStore`) ist bewusst
eigenständig gehalten, damit die spätere Reconciliation denselben Weg
wiederverwendet. Nach jedem erfolgreichen Installationsabgleich führt derselbe Hintergrunddienst auch die Aktivitäts-Reconciliation aus: `GitHubWorkOrderReconciliationService` liest die freigegebenen Erstellungs- und Zustandsaktivitäten der zugeordneten Repositories über die GitHub-App-API, führt webhook-äquivalente Payloads durch denselben `GitHubWebhookEventTransformer` und ergänzt fehlende SCM-Arbeitsaufträge idempotent. Das umfasst Issue-/PR-Timeline-Übergänge (`assigned`, `closed`/`merged`, Issue-`reopened`, PR-`review_requested`), Issue- und Review-Kommentare, eingereichte Reviews, Dependabot-Alert-Erstellung/-Schließung/-Wiedereröffnung sowie spät fehlschlagende Workflow-Runs. `GitHubReconciliationCheckpoints` merken je Anbindung/Installation/Repository den letzten vollständig erfolgreichen Scan; ein Rate-Limit oder ein sonstiger Fehler schreibt keinen Fortschritt, sodass derselbe Bereich mit fünfminütiger Überlappung später vollständig wiederholt wird. Der primäre Ausfallweg bleibt die GitHub-Wiederzustellung nicht quittierter Deliveries (5xx vor durable Verarbeitung), der API-Abgleich ist das zusätzliche Korrektiv.

Für nachgelagerte Verarbeitung ist die Zuordnung über den
Speicher abrufbar — installationsbezogen (`GetInstallationsAsync`/
`GetAllInstallationsAsync`) sowie repositorybezogen
(`FindMappingsByRepositoryIdAsync`/`FindMappingsByFullNameAsync`).

### Token-Einrichtung und -Rotation

1. In der Admin-UI unter **Tokens** ein Token mit sprechendem Label anlegen
   (z. B. Name der App-Instanz) und als Consumer-Art für die bestehende App
   **Klassische Überwachung** wählen; den einmalig angezeigten Klartext kopieren.
   **Smarte Orchestrierung** wird für eine Instanz im produktiven smarten
   Verarbeitungsmodus gewählt und erzeugt einen vom klassischen Strom disjunkten
   Auftragsstrom.
2. In der App unter `Einstellungen → Automatisierung → Remote-Übersicht →
   Relay-Token` hinterlegen (wird im Credential Store der App gehalten, nie im
   Klartext angezeigt).
3. Rotation: neues Token anlegen und in der App umstellen, danach das alte Token
   widerrufen. App-Instanzen, die weiterhin das widerrufene Token senden, werden
   vom Hub abgelehnt und melden den Fehler in den App-Einstellungen.

## Repository-Issue-Statistiken

Der Server erhebt auf Knopfdruck bzw. bedarfsgesteuert Issue-Statistiken je
GitHub-Repository: offene/geschlossene Zähler, durchschnittliche und mediane
Bearbeitungszeit, Backlog-Trend, die Aufgabenentwicklung der letzten zwölf Monate
(neue/geschlossene Issues und Backlog-Verlauf) sowie die Altersstruktur offener
Issues. Pull Requests werden anhand des `pull_request`-Objekts der REST-Antworten
nachweislich aus allen Statistikgrößen ausgeschlossen.

**Repository-Katalog.** Welche Repositories überhaupt eine Statistik besitzen,
entscheidet der kumulativ-historische Repository-Katalog: einmal über eine der
sechs Erkennungsquellen eindeutig bekannte Repositories bleiben dauerhaft bekannt
(„einmal bekannt, immer bekannt"). Die Erkennungsquellen sind: statische
Konfiguration, automatische Repository-Erkennung, GitHub-App-Installationen,
signaturvalidierte Webhook-Ereignisse (inklusive einmaligem Backfill historischer
Deliverys), SCM-Ereignisse mit `Host=github.com` und numerischer Repository-Id
sowie eindeutige GitHub-URLs in den App-Snapshots. Bei Umbenennungen entscheidet
ausschließlich die numerische GitHub-Repository-Id; die Statistik-Route
`/repositories/{id}/statistics` bleibt dadurch stabil. Ein entferntes oder nicht
mehr erkanntes Repository kann daher weiterhin mit Namen und letztem Datenstand
sichtbar sein — die Erkennungsquellen werden in der UI als historische Angaben
dargestellt. In Version 1 gibt es keine repositoryindividuelle ACL: alle
angemeldeten Benutzer (beide Stufen) sehen alle erkannten Repositories.

**On-Demand-Kostensemantik.** Es gibt keinen eigenständigen Timer, der
Repositories unaufgefordert durchsucht. Die Erstbefüllung und Aktualisierungen
werden durch den Seitenaufruf (bedarfsweise, mit Frischefenster) oder die
manuelle Aktualisierung ausgelöst und laufen im Hintergrund-Worker — der erste
Response der Statistikseite kommt daher regelmäßig vor Abschluss der Befüllung
und zeigt den persistenten Fortschritt (Schritt, Seitenzahl, verarbeitete Issues,
übersprungene Pull Requests, Löschprüfungszähler). Ein erneuter Seitenaufruf
innerhalb der Frische verursacht keinen zusätzlichen GitHub-Abruf. Full-Scans
(`sort=created`, ohne `since`) erfolgen als Erstscan und bei fälliger
Reconciliation; alle übrigen Aktualisierungen sind inkrementell
(`sort=updated` mit `since=Watermark−ScanOverlapMinutes`).

**Korrektheitsgarantien der Synchronisation.** Die SQLite-Sync-Tabelle ist die
einzige maßgebliche Queue; die atomare Lease serialisiert die Verarbeitung.
Scans laufen mit fester zeitlicher Obergrenze in der GitHub-Zeitdomäne
(HTTP-`Date`-Header der prüfenden Metadatenantwort), sind in Seitentransaktionen
fortschreibend persistiert und werden nach Unterbrechungen über eine binäre
Neuverankerung anhand des letzten committed Sortierschlüssels fortgesetzt.
Lokale Issue-Zeilen werden niemals allein aufgrund von Scan-Lücken gelöscht —
der einzige destruktive Pfad ist die direkte 404/410-Einzelverifikation am Ende
eines Full-Scans, begrenzt durch das Verifikationsbudget. Rate-Limits führen zu
einem persistenten Wiederanlaufzeitpunkt (`Retry-After`/`X-RateLimit-Reset` plus
Sicherheitsabstand), Netzwerk-/Serverfehler zu exponentiellem Backoff;
Authentifizierungs-/Nicht-gefunden-Fehler sind terminal. Vor dem
Wiederanlaufzeitpunkt startet weder ein automatischer noch ein manueller
Auslöser einen GitHub-Request. Lange Scans stoßen nach Abschluss automatisch
eine inkrementelle Catch-up-Runde an.

**Credential-Verhalten.** Die Credential-Auswahl erfolgt einmalig zu Scanbeginn:
zuerst GitHub-App-Installationen mit bekannter Zuordnung (sortiert nach
Connection/Installation), dann das normalisierte `GitHub:Token` (PAT), zuletzt
anonymer öffentlicher Zugriff. Ein Kandidat gilt erst als verwendbar, wenn
sowohl die Repository-Metadaten lesbar sind als auch eine leichte
Issues-Endpunkt-Probe valides 200-JSON liefert — GitHub-App-Installationen
können Metadaten über die implizite `Metadata:read`-Berechtigung ohne
`Issues:read` lesen. Während eines Scans wird die Credential-Identität nicht
gewechselt; Installationstokens werden bei drohendem Ablauf bzw. 401 innerhalb
derselben Connection/Installation erneuert. Tokens, Authorization-Header und
Response-Bodies erscheinen niemals in Exceptions, Logs oder HTML. Für private
Repositories wird eine GitHub-App-Installation mit `Issues:read` oder ein PAT
mit passendem Scope benötigt; öffentliche Repositories funktionieren auch anonym
(mit den bekannten engen Rate-Limits).

**Zeitbasis.** Alle Aggregationen, Monatsgrenzen, Altersklassen und Beschriftungen
werden in lokaler Serverzeit berechnet (`TimeZoneInfo.Local` des
Serverprozesses); Zeitzone und aktueller Offset sind auf der Statistikseite
sichtbar eingeblendet. Betreiber, die eine bestimmte Zeitzone wünschen, steuern
sie über die Zeitzonen-Einstellung des Serverprozesses (unter Linux z. B. über
die Umgebungsvariable `TZ`).

Die vertiefte Anwender- und Betreiberdokumentation (Beschreibung, Abläufe,
Datenmodell, Fehlerbehebung) liegt unter `docs/help/status-webseite/`.

## Automatische Updates

Der Server aktualisiert sich über die Bibliothek `msTools.Updater` selbst —
die Update-Quelle sind die GitHub-Releases des Repositories, das Manifest ist das
separate Release-Asset `statusserver-update.json` (nicht das Desktop-`update.json`,
weil die Paketwahl nur über Plattform + Runtime-Identifier läuft). Gefundene Pakete
werden per SHA-256 und ZIP-Integrität gegen das Manifest verifiziert, bevor sie zur
Installation bereitliegen.

### Steuerung in der Admin-UI

Unter **Einstellungen → Updates** steuert die Administration:

- **Release-Kanal**: `Stable` (nur endgültige Releases) oder `Pre-Release`
  (zusätzlich Vorabversionen).
- **Automatisierung**: `Aus` (nur manuelle Aktionen), `Nur prüfen` (verfügbare
  Updates im Zeitfenster melden) oder `Prüfen und installieren` (zusätzlich
  täglich zur angegebenen Uhrzeit installieren, Default `03:00`).
- **Aktionen** (laufen auch bei Modus `Aus`, weil explizit angefordert):
  „Jetzt nach Update suchen" (Prüfung + Download), „Update jetzt installieren"
  (erfordert die Downtime-Bestätigung — der Server wird während der Installation
  neu gestartet und liefert danach ggf. ein neues Anmelde-Cookie) und
  „Update-Sperre zurücksetzen" (nur sichtbar, wenn ein Installations-Lock als
  verwaist gilt).
- Die Statustabelle zeigt installierte Version, Zustand, verfügbare Version,
  letzte Prüfung, letzten Fehler, die Installationssperre und den Pfad des
  Update-Protokolls.

Die Einstellungen werden in der `ServerSettings`-Tabelle persistiert
(`UpdateChannel` `stable`/`prerelease`, `UpdateAutomationMode` `off`/`check`/`install`,
`UpdateInstallTime` `HH:mm`) und nach jedem Start auf die Laufzeitoptionen
angewendet — persistierte Werte gewinnen gegenüber `appsettings.json`.

### `Update`-Konfiguration (`appsettings.json`)

| Schlüssel | Default | Bedeutung |
|-----------|---------|-----------|
| `Enabled` | `false` | Master-Schalter des Subsystems; der Admin-Modus überschreibt ihn persistiert (manuelle Aktionen laufen unabhängig davon) |
| `HostedServicesEnabled` | `true` | Registriert die Hintergrunddienste (Prüf-/Installations-Scheduler) |
| `SourceType` | `Github` | `Github` oder `LocalFolder` (Tests/Offline-Betrieb) |
| `RepositoryOwner` / `RepositoryName` | `martin-stromberg` / `Softwareschmiede` | Das Release-Repository |
| `ManifestAssetName` | `statusserver-update.json` | Name des Manifest-Assets im Release |
| `LocalFolderPath` | `null` | Verzeichnis der LocalFolder-Quelle (Manifest + Paket) |
| `SourceCheckStartTime` / `SourceCheckEndTime` | `20:00` / `06:00` | Tägliches Prüfzeitfenster (Über-Mitternacht-Fenster wird intern in zwei Ranges je Tag aufgeteilt) |
| `WorkingDirectory` | `updates` | Workspace relativ zum ContentRoot (Pakete, Status, Lock, Logs) |
| `ServiceName` / `ExecutablePath` | `null` | Neustart-Ziel: Windows-Dienst-Name bzw. direkter Exe-Pfad |
| `HealthTimeoutSeconds` | `120` | Altersschwelle, ab der ein Installations-Lock als verwaist gilt |
| `MaxAssetBytes` | `536870912` | Maximale Paketgröße |
| `EnableAutomaticDownload` / `EnableAutomaticInstallation` | `true` / `false` | Auto-Download/-Installation — werden vom persistierten Admin-Modus überschrieben |
| `StopHostAfterScriptStart` | `false` | Default: das Installationsskript steuert Stopp/Start des Servers selbst |

Ein optionales `GitHub:Token` wird vom Update-Client mitverwendet (Rate-Limit);
ohne Token laufen die Release-Abfragen anonym. Das Token nicht ins Repo
einchecken (Umgebungsvariable `GitHub__Token`).

### Neustart je Plattform

Die Installation läuft über ein detached gestartetes Skript, das den Server stoppt,
das Paket einspielt und wieder startet:

- **Linux/systemd**: die laufende Unit wird automatisch erkannt; das Skript läuft
  als eigene Transient-Unit (`SoftwareschmiedeStatusServerUpdate`), damit es den
  Stopp des Elternprozesses überlebt.
- **Windows-Dienst**: `Update:ServiceName` auf den Dienstnamen setzen; ohne Dienst
  (direkter Exe-Start) greift `Update:ExecutablePath`.
- **IIS**: `app_offline.htm`-Mechanik und In-/Out-of-Process-Erkennung laufen
  automatisch; `Update:ServiceName`/`Update:ExecutablePath` werden unter IIS von
  der Erkennung mit Warnung im Log überschrieben.

Laufende `/relay`-SignalR-Verbindungen brechen beim Neustart kurz ab; die
App-Instanzen verbinden sich selbstständig neu.

### Datenerhalt, Workspace und Sperre

- **Geschützte Dateien**: `appsettings*.json` und `data/*` (SQLite-Datenbank samt
  `-wal`/`-shm`) werden beim Dateiaustausch gesichert und restauriert — Datenbestand
  und lokale Konfiguration überstehen jedes Update. Liegt ein per
  `Data:DatabasePath` konfigurierter SQLite-Pfad innerhalb des
  Installationsverzeichnisses, aber außerhalb der `data/*`-Abdeckung, wird er
  samt `-wal`/`-shm`-Seitendateien zusätzlich geschützt; ein Pfad außerhalb des
  Installationsverzeichnisses wird vom Update ohnehin nicht berührt.
- **Workspace**: unter `WorkingDirectory` (Default `updates/` im ContentRoot) liegen
  `update.log` (Protokoll des Installationsskripts), `status.json` (persistierter
  Update-Status über Neustarts), `update.lock` (Installations-Lock) sowie die
  `staging/`-/`pending/`-Unterverzeichnisse der Paketverwaltung.
- **Verwaiste Sperre**: bleibt `update.lock` nach einem Prozessabbruch liegen und
  ist älter als `HealthTimeoutSeconds`, gilt der Lock als verwaist — die Admin-UI
  blendet dann „Update-Sperre zurücksetzen" ein, das den Lock löscht und den
  persistierten Status korrigiert.
- **Voraussetzung `release-metadata.json`**: die installierte Version stammt aus
  dieser Datei im Installationsverzeichnis. Pakete aus Builds vor dieser
  Update-Funktion enthalten sie nicht — die Seite meldet dann „unbekannt" und die
  Prüfung bleibt wirkungslos; erst Pakete aus der aktuellen Release-Pipeline sind
  update-fähig.

### MCP-Update-Trigger (`/mcp`)

Der bedarfsausgelöste Trigger ergänzt die Zeitplan-Automatisierung:
Orchestrierungs-Systeme (z. B. der Projektagent) können Prüfung, Download und
Installation über das MCP-Tool `trigger_update` anstoßen, ohne auf das nächste
Prüfzeitfenster warten zu müssen.

**Zugang — ausdrücklich kein Consumer-Relay-Token:** Der Trigger steuert den
Code-Austausch und Neustart des internetexponierten Servers und ist deshalb an ein
dediziertes **Admin-Maschinentoken** gebunden, das der Betreiber in der
Server-Konfiguration hinterlegt (`McpAdmin:Token`, z. B. per Umgebungsvariable
`McpAdmin__Token`). Die Verbraucher-Tokens der App-Installationen
(`/admin/tokens`) berechtigen **nicht** zum Trigger — sie werden flächendeckend auf
Anwender-Maschinen verteilt und dürfen keine Kontrolle über den Update-Zeitpunkt
des Produktivservers erhalten. Begründung und vollständige Betrachtung:
`docs/projects/projekt-ereignisverarbeitung/schritt-2-bedrohungsbetrachtung-update-trigger.md`.

- **Fail-closed:** Ohne konfiguriertes Token lehnt `/mcp` jede Anfrage ab — der
  Trigger ist erst betrieblich vorhanden, wenn der Betreiber ihn freischaltet.
  Der Serverstart protokolliert den deaktivierten Zustand sowie Tokens unter der
  empfohlenen Mindestlänge von 32 Zeichen als Warnung.
- **Token erzeugen und rotieren:** z. B. `openssl rand -base64 32` (oder
  `[Convert]::ToBase64String` über 32 Zufallsbytes); der Klartext liegt
  ausschließlich in der Server-Konfiguration und beim berechtigten Aufrufer.
  Die Rotation ist eine Konfigurationsänderung mit Server-Neustart — die
  Consumer-Token-Verwaltung in `/admin/tokens` ist davon vollständig getrennt.
- **Aufruf:** ausschließlich `Authorization: Bearer <token>` — kein Query-Token,
  keine Cookie-Session. Das Tool `trigger_update` kennt die Parameter `install`
  und `confirmDowntime`; die Installation läuft nur mit beiden auf `true`, weil
  sie den Server neu startet.
- **Audit:** Jeder Aufruf wird mit Token-Fingerabdruck (SHA-256, 12 Hex-Zeichen,
  nicht reversibel), Parametern und Ergebnis protokolliert — der Klartext des
  Tokens erscheint niemals im Log. Auch jede 401-Ablehnung erzeugt eine
  Security-Warnung mit Grund (`fehlend`/`ungueltig`), Remote-IP soweit bekannt
  und höchstens dem Fingerabdruck des vorgelegten Tokens.
- **Rate-Limit:** Installationsauslösungen sind persistent auf höchstens 3 je
  rollierender Stunde begrenzt — persistent, weil jede Installation den Prozess
  neu startet und ein flüchtiger Zähler damit wirkungslos wäre. Der Platz wird vor
  dem Installationsanlauf reserviert; Zählung und Verzeichnung erfolgen als eine
  atomare SQL-Anweisung, sodass auch gleichzeitige Trigger-Aufrufe die Obergrenze
  nicht überschreiten. Meldet das Update-Subsystem eindeutig keinen gestarteten
  Anlauf, wird die Reservierung wieder freigegeben. Prüfung und Download sind
  nicht begrenzt. Der Grenzwert ist bewusst knapp und nicht konfigurierbar
  (Schutz gegen Neustart-Schleifen durch kompromittierte oder fehlerhafte
  Automatisierung).

**Release-Kanal:** Der Trigger installiert, was der in der Admin-UI gewählte Kanal
(`Stable`/`Pre-Release`) als neueste Version anbietet — er ist selbst
kanalagnostisch. **Projektvorgabe (projekt-ereignisverarbeitung):** Der
produktive Server soll für dieses Projekt den **Pre-Release-Kanal** nutzen —
einzustellen unter `/admin/settings` beim Deployment; Hintergrund in
`docs/projects/projekt-ereignisverarbeitung/schritt-2-entscheidungen.md` (E2).
Der Kanal ist jederzeit auf `Stable` zurückstellbar.

### Migration, Rollback und Abwärtskompatibilität

**Schema-Migrationen** des Servers sind grundsätzlich **strikt additiv** angelegt
(neue Spalten mit Defaults, neue Tabellen — keine destruktiven Operationen). Das
hat eine direkte Rollback-Konsequenz: Eine ältere Server-Version ignoriert
unbekannte Spalten und Tabellen in der SQLite-Datenbank — SQLite erzwingt keine
unbekannten Objekte und EF Core liest nur die ihm bekannten Felder. Der
Datenbestand ist damit vorwärts- und rückwärts nutzbar, solange diese
Additive-Regel gilt (sie wird je Migration testabgesichert, u. a. über
DROP-freie generierte Migrationsskripte).

**Rollback-Pfad eines Updates:**

1. Das Update-Subsystem installiert nur Pakete aus dem eigenen Release-Kanal und
   schützt beim Dateiaustausch `appsettings*.json` sowie `data/*` — der
   Datenbestand übersteht jede Installation unverändert.
2. Für den Rücksprung wird das Paket der vorherigen Version aus dem Release-Kanal
   manuell eingespielt: Server stoppen, Paketdateien der Vorversion in das
   Installationsverzeichnis entpacken (Konfiguration und `data/` dabei
   auslassen bzw. belassen), Server starten. Wegen der additiven Migrationen
   startet die ältere Version auf dem neueren Datenbestand ohne Anpassung.
3. Anschließend in der Admin-UI den persistierten Update-Status prüfen und —
   falls ein Installations-Lock liegen geblieben ist — über „Update-Sperre
   zurücksetzen" bereinigen.

Ein automatisches In-App-Rollback existiert bewusst nicht: Der Rücksprung ist ein
seltener, operativ kontrollierter Eingriff und soll nicht maschinell auslösbar
sein.

## Veröffentlichen

Der StatusServer wird mit jedem Release und Pre-Release als eigenständiges Asset
ausgeliefert — self-contained, auf der Zielmaschine ist **keine** .NET-Laufzeit
erforderlich:

- `statusserver-linux-x64.zip` — der dokumentierte systemd/nginx-Pfad (siehe unten)
- `statusserver-win-x64.zip` — optionaler Betrieb unter Windows (direkter Start,
  Windows-Dienst oder IIS über das ASP.NET Core Hosting Bundle)

Jedes Paket enthält `release-metadata.json` (Versionsquelle für die
Update-Erkennung); zusätzlich lädt die Pipeline das Server-Update-Manifest
`statusserver-update.json` als eigenes Release-Asset hoch — beides Voraussetzung
für die [automatischen Updates](#automatische-updates).

Alternativ manuell paketieren:

```bash
dotnet publish server/Softwareschmiede.StatusServer -c Release -r linux-x64 \
    --self-contained -o publish
```

## systemd-Unit (Beispiel)

```ini
# /etc/systemd/system/softwareschmiede-status.service
[Unit]
Description=Softwareschmiede StatusServer
After=network.target

[Service]
WorkingDirectory=/opt/softwareschmiede-status
ExecStart=/opt/softwareschmiede-status/Softwareschmiede.StatusServer
Environment=ASPNETCORE_URLS=http://127.0.0.1:5055
Restart=on-failure
RestartSec=5

[Install]
WantedBy=multi-user.target
```

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now softwareschmiede-status
```

Die Datenbank liegt unter `data/` im `WorkingDirectory` — Verzeichnis mit in die
Sicherung/Monitoring-Checks aufnehmen.

## nginx (Reverse Proxy mit WebSocket-Upgrade für `/relay`)

```nginx
server {
    listen 443 ssl;
    server_name status.example.org;

    location /relay {
        proxy_pass         http://127.0.0.1:5055;
        proxy_http_version 1.1;
        proxy_set_header   Upgrade $http_upgrade;
        proxy_set_header   Connection "upgrade";
        proxy_set_header   Host $host;
        proxy_set_header   X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header   X-Forwarded-Proto $scheme;
        proxy_read_timeout 3600s;   # langlebige SignalR-Verbindung
    }

    location / {
        proxy_pass         http://127.0.0.1:5055;
        proxy_set_header   Host $host;
        proxy_set_header   X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header   X-Forwarded-Proto $scheme;
    }
}
```

`X-Forwarded-Proto` ist wichtig: Der Server nutzt Forwarded-Headers, damit das
Anmelde-Cookie hinter dem HTTPS-Proxy als Secure markiert wird — ohne den Header
setzt der Server den Cookie für `http` und der Browser lehnt ihn beim Login ggf. ab.

## PathBase-Betrieb (Reverse Proxy unter einem URL-Unterpfad)

Für den Betrieb ohne eigene Subdomain — z. B. hinter einem Caddy/nginx, der
mehrere Anwendungen pfadbasiert auf derselben Domain verteilt
(`https://example.org/status/...` statt `https://status.example.org/...`) —
den Konfigurationsschlüssel `PathBase` auf den Unterpfad setzen, z. B. per
Umgebungsvariable `PathBase=/status`. Der Server berücksichtigt den Präfix
dann für Routing, Cookie-Pfad, alle server-gerenderten Links/Formular-Aktionen
und Redirects (inkl. `/relay`). Caddy-Beispiel (anstelle des nginx-Blocks oben):

```caddyfile
example.org {
    handle_path /status/* {
        reverse_proxy 127.0.0.1:5055
    }
}
```

`handle_path` entfernt den `/status`-Präfix, bevor die Anfrage an Kestrel
weitergereicht wird — der Server selbst erfährt über `PathBase` trotzdem,
unter welchem Präfix er extern erreichbar ist, und baut seine Links
entsprechend. Ohne gesetztes `PathBase` bleibt der Domain-Root-Betrieb aus dem
nginx-Beispiel oben unverändert.

## Vor dem Livegang

- Ersten Administrator über `/register` anlegen; weitere Konten in der Admin-UI.
- Pro App-Instanz ein Relay-Token in der Admin-UI erzeugen und in der App hinterlegen.
- TLS über den Reverse Proxy terminieren (`https://`/`wss://`) und
  `X-Forwarded-Proto` weiterreichen (siehe nginx-Beispiel).

## Bekannte Einschränkungen

- **Authentifizierter Unternehmensproxy**: die ausgehende `wss://`-Verbindung der
  App nutzt den Systemproxy-Default; Proxy-Authentifizierung ist nicht abgedeckt.
  In Umgebungen mit Pflicht-Proxy-Auth schlägt der Connect fehl und wird in den
  App-Einstellungen als Verbindungsfehler angezeigt.
- **Kein Checks-/Actions-Spalten-Platz in v1**: Die Seite ist bewusst rein lesend —
  weder GitHub-Check-Runs noch Aktionen (z. B. Kommentar-Anstoß) sind Teil dieses
  Schritts (Anwender-Entscheidung; Erweiterungspfad im Feature-Plan `plan.md`).
- **Kein Passwort-Reset für fremde Konten**: die Administration kann Konten nur
  anlegen, stufen, (de)aktivieren, löschen und Sperrungen zurücksetzen — bei einem
  vergessenen Passwort bleibt Löschen + Neu-Anlegen (oder die eigene Änderung im
  Profil durch den Benutzer selbst).
- Die Seite rendert bewusst serverseitig ohne JavaScript; Updates laufen über
  Meta-Refresh (`Page:RefreshSeconds`).
