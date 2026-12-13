← [Zurück zur Übersicht](index.md)

# Status-Webseite — Installation und Konfiguration

## Voraussetzungen

- Self-contained Publish des `Softwareschmiede.StatusServer` (aus dem Release:
  `statusserver-linux-x64.zip` / `statusserver-win-x64.zip`) oder eine
  .NET-11-Laufzeit samt Build-Ausgabe — siehe `server/README.md` für
  systemd-Unit und nginx-Beispiel.
- Schreibrecht auf ein `data`-Verzeichnis unter dem Content-Root (wird beim
  Start automatisch angelegt).

## Installationsschritte

1. Server bereitstellen und starten — beim ersten Start wird
   `data/statusserver.db` angelegt und die Migration
   `InitialCreate` ausgeführt (`StatusServerDatabaseInitializer`); die Rollen
   `Administration` und `Ueberwacher` werden geseedet.
2. Die Adresse im Browser öffnen → Weiterleitung auf `/register`; das
   Administratorkonto anlegen.
3. Pro App-Instanz unter `/admin/tokens` ein Relay-Token erzeugen und in der
   App hinterlegen (Remote-Übersicht).
4. Hinter einem HTTPS-Reverse-Proxy `X-Forwarded-Proto` weiterreichen, damit
   das Anmelde-Cookie als Secure markiert wird (Forwarded-Headers sind
   konfiguriert, `ForwardedHeaders.All`, Trusted-Proxy-Liste geleert).

## Konfiguration

| Parameter | Typ | Standardwert | Beschreibung |
|-----------|-----|--------------|--------------|
| `Page:RefreshSeconds` | int | 15 | Meta-Refresh-Intervall der Status-Seite |
| `App:StaleAfterSeconds` | int | 300 | Veraltungsschwelle verbundener Snapshots |
| `GitHub:Repositories` | Liste | `[]` | Repos für die GitHub-Sektionen (`owner/repo`) |
| `GitHub:Token` | string? | `null` | Optionales PAT für höhere Rate-Limits (Scopes siehe Abschnitt zur Repository-Erkennung) |
| `GitHub:CacheTtlSeconds` | int | 60 | Mindestabstand zwischen GitHub-Abrufen |
| `GitHub:AutoDiscover` | bool | `false` | Opt-in-Schalter der automatischen Repository-Erkennung |
| `GitHub:AutoDiscoverAffiliation` | string | `owner` | Kommagetrennte Affiliation für `/user/repos` (`owner`, `collaborator`, `organization_member`) |
| `GitHub:AutoDiscoverVisibility` | string | `public` | `public`, `all` oder `private` |
| `GitHub:AutoDiscoverSort` | string | `full_name` | `created`, `updated`, `pushed` oder `full_name` |
| `GitHub:AutoDiscoverSortDirection` | string? | `null` | `asc`/`desc`; leer = `asc` bei `full_name`, sonst `desc` |
| `GitHub:AutoDiscoverMaxRepositories` | int | 0 | Obergrenze zusätzlich erkannter Repositories; `0` = unbegrenzt |
| `GitHub:AutoDiscoverIncludeArchived` | bool | `false` | Archivierte Repositories einbeziehen |
| `GitHub:AutoDiscoverIncludeForks` | bool | `false` | Forks einbeziehen |
| `GitHub:AutoDiscoverPublicOwner` | string? | `null` | Owner für die tokenlose öffentliche Erkennung über `/users/{owner}/repos` |
| `GitHub:ApiBaseUrl` | string | `https://api.github.com/` | Interner Test-/Diagnose-Override nur für den read-only `github-status`-Client; keine zugesicherte GitHub-Enterprise-Unterstützung |
| `RepositoryStatistics:FreshnessMinutes` | int | 60 | Frischefenster der On-Demand-Auslösung: Seitenaufrufe mit jüngerem Datenstand lösen keinen GitHub-Abruf aus |
| `RepositoryStatistics:ScanOverlapMinutes` | int | 5 | Überlappung inkrementeller Scans gegen Uhren-/Leserennen |
| `RepositoryStatistics:CatchUpMinIntervalMinutes` | int | 15 | Mindestabstand automatisch verketteter Catch-up-Läufe (API-Schutzventil) |
| `RepositoryStatistics:ClockSkewSafetySeconds` | int | 60 | Sicherheitsabstand der Scan-Obergrenze ohne verwertbaren GitHub-`Date`-Header |
| `RepositoryStatistics:FullReconciliationIntervalHours` | int | 24 | Rhythmus vollständiger Bestandsabgleiche bei anfallenden Aktualisierungen |
| `RepositoryStatistics:PageSize` | int | 100 | Seitengröße der GitHub-Issues-Abfragen |
| `RepositoryStatistics:LeaseMinutes` | int | 2 | Dauer der persistierten Worker-Lease |
| `RepositoryStatistics:WorkerPollSeconds` | int | 15 | Abfrageintervall des Hintergrund-Workers auf die SQLite-Queue |
| `RepositoryStatistics:MaxPagesPerActivation` | int | 100 | Hartes Seitenbudget je Lease-Aktivierung |
| `RepositoryStatistics:MaxActivationSeconds` | int | 90 | Hartes Zeitbudget je Lease-Aktivierung |
| `RepositoryStatistics:MaxDeletionVerificationsPerFullScan` | int | 50 | API-Budget der direkten Löschprüfung je Full-Scan |
| `RepositoryStatistics:RetryBaseSeconds` / `RepositoryStatistics:RetryMaxSeconds` | int | 60 / 3600 | Basis und Obergrenze des exponentiellen Backoffs |
| `RepositoryStatistics:MaxNoProgressFailures` | int | 8 | Fehlversuche ohne Fortschritt, ab denen ein Lauf endgültig als fehlgeschlagen gilt |
| `RepositoryStatistics:CatalogHostedServiceEnabled` | bool | `true` | Katalog-Backfill/-Scan-Hintergrunddienst (primär Testabschaltung) |
| `RepositoryStatistics:SyncWorkerEnabled` | bool | `true` | Hintergrund-Sync-Worker (primär Testabschaltung — bei `false` werden eingereihte Scans nicht ausgeführt) |
| `RepositoryStatistics:ApiBaseUrl` | string | `https://api.github.com/` | Interner Test-/Diagnose-Override der API-Basisadresse des `github-statistics`-Clients; keine zugesicherte GitHub-Enterprise-Unterstützung |
| `Data:DatabasePath` | string? | `<ContentRoot>/data/statusserver.db` | Interner Override des SQLite-Pfads (primär Test-Isolation) |
| `Data:SecretsDirectory` | string? | `<Verzeichnis der StatusServer-DB>/secrets` | Verzeichnis des verschlüsselten SecretStorage (`secrets.db`, ggf. `master.key`) |
| `SecretStorage:MasterKey` | string? | `null` | Base64-kodierter 32-Byte-AES-256-Master-Schlüssel; **produktiv zwingend erforderlich** — ohne ihn scheitert der Serverstart außerhalb der Development-Umgebung. Nur im Entwicklungsmodus wird stattdessen `master.key` erzeugt/gelesen |
| `PathBase` | string? | `null` | Optionaler URL-Unterpfad-Präfix für den Betrieb hinter einem pfadbasierten Reverse Proxy (z. B. `/softwareschmiede` statt eigener Subdomain/Domain-Root) |
| `Update:Enabled` | bool | `false` | Master-Schalter des Update-Subsystems; der persistierte Admin-Modus überschreibt ihn (manuelle Aktionen laufen unabhängig davon) |
| `Update:HostedServicesEnabled` | bool | `true` | Registriert die Bibliotheks-Hintergrunddienste (Prüf-/Installations-Scheduler) |
| `Update:SourceType` | string | `Github` | `Github` oder `LocalFolder` (Tests/Offline-Betrieb) |
| `Update:RepositoryOwner` / `Update:RepositoryName` | string | `martin-stromberg` / `Softwareschmiede` | GitHub-Repository der Release-Quelle |
| `Update:ManifestAssetName` | string | `statusserver-update.json` | Manifest-Asset im Release (separat vom Desktop-`update.json`) |
| `Update:LocalFolderPath` | string? | `null` | Verzeichnis der LocalFolder-Quelle (Manifest + Paket) |
| `Update:SourceCheckStartTime` / `Update:SourceCheckEndTime` | TimeOnly | `20:00` / `06:00` | Tägliches Prüfzeitfenster (Über-Mitternacht-Fenster wird intern je Tag in zwei Ranges aufgeteilt) |
| `Update:WorkingDirectory` | string | `updates` | Workspace relativ zum ContentRoot (Pakete, Status, Lock, Logs) |
| `Update:ServiceName` / `Update:ExecutablePath` | string? | `null` | Neustart-Ziel: Windows-Dienst-Name bzw. direkter Exe-Pfad (Linux/systemd und IIS werden automatisch erkannt) |
| `Update:HealthTimeoutSeconds` | int | `120` | Altersschwelle, ab der ein Installations-Lock als verwaist gilt |
| `Update:MaxAssetBytes` | long | `536870912` | Maximale Paketgröße |
| `Update:EnableAutomaticDownload` / `Update:EnableAutomaticInstallation` | bool | `true` / `false` | Auto-Download/-Installation — werden vom persistierten Admin-Modus überschrieben |
| `Update:StopHostAfterScriptStart` | bool | `false` | Default: Das Installationsskript steuert Stopp/Start des Servers selbst |

**Entfernte Einträge (ohne Migration/Fallback):** `Page:Username`,
`Page:Password`, `Relay:Tokens`, `Relay:DevToken` — der Seitenzugriff läuft
über die Cookie-Anmeldung, Relay-Tokens kommen aus der Datenbank. Altbestände
werden ignoriert.

## Automatische Updates

Der Server aktualisiert sich über die Bibliothek `msTools.Updater` aus den
GitHub-Releases des Repositories; das Update-Manifest ist das separate
Release-Asset `statusserver-update.json` (nicht das Desktop-`update.json` —
die Paketwahl läuft nur über Plattform + Runtime-Identifier und würde dort
mit `release.zip` kollidieren). Gefundene Pakete werden per SHA-256 gegen
das Manifest verifiziert.

- **Admin-Einstellungen:** Kanal (`stable`/`prerelease`), Automatisierungsmodus
  (`off`/`check`/`install`) und Installationsuhrzeit (`HH:mm`, Default
  `03:00`) liegen in der `ServerSettings`-Tabelle (Schlüssel `UpdateChannel`,
  `UpdateAutomationMode`, `UpdateInstallTime`) und werden bei jedem Start auf
  die Laufzeitoptionen angewendet — persistierte Werte gewinnen gegenüber
  `appsettings.json`. Änderbar nur über die Admin-UI (Seite „Einstellungen",
  Sektion „Updates").
- **Neustart je Plattform:** Die Installation läuft über ein detached
  gestartetes Skript, das den Server stoppt, das Paket einspielt und wieder
  startet — Linux/systemd als Transient-Unit
  `SoftwareschmiedeStatusServerUpdate` (Unit-Erkennung automatisch); unter
  Windows `Update:ServiceName` für den Dienstbetrieb bzw.
  `Update:ExecutablePath` für den direkten Exe-Start; unter IIS greifen
  `app_offline.htm`-Mechanik und automatische Erkennung
  (`ServiceName`/`ExecutablePath` werden dann mit Warnung überschrieben).
  Laufende `/relay`-Verbindungen brechen beim Neustart kurz ab; die
  App-Instanzen verbinden sich selbstständig neu.
- **Datenerhalt:** `appsettings*.json` und `data/*` werden beim
  Dateiaustausch gesichert und restauriert (`PreserveFile`); ein per
  `Data:DatabasePath` konfigurierter SQLite-Pfad innerhalb des
  Installationsverzeichnisses, der außerhalb der `data/*`-Abdeckung liegt,
  wird samt `-wal`/`-shm`-Seitendateien zusätzlich geschützt.
- **Workspace:** `Update:WorkingDirectory` (Default `updates/`) enthält
  `update.log` (Protokoll des Installationsskripts), `status.json`
  (persistierter Update-Status über Neustarts), `update.lock`
  (Installations-Lock) sowie die Paketverwaltung (`staging/`/`pending/`).
- **GitHub-Token:** Das optionale `GitHub:Token` wird vom Update-HttpClient
  als Bearer mitverwendet (Rate-Limit der anonymen Release-Abfragen); es ist
  kein separater Update-Token nötig.
- **Voraussetzung `release-metadata.json`:** Die installierte Version stammt
  aus dieser Datei im Installationsverzeichnis — Pakete aus Releases vor der
  Update-Pipeline-Erweiterung enthalten sie nicht. Dann meldet die
  Admin-Seite „unbekannt" und die Update-Prüfung bleibt wirkungslos; erst
  Pakete aus der aktuellen Release-Pipeline sind update-fähig.

Details stehen in `server/README.md`, Abschnitt „Automatische Updates".

## Automatische Repository-Erkennung

Mit `GitHub:AutoDiscover=true` (Opt-in) erkennt der Server die anzuzeigenden
Repositories zusätzlich zur expliziten Liste `GitHub:Repositories`
automatisch. Bei deaktivierter Erkennung (Default) ändert sich nichts an
Aufrufen, HTML oder `status.json`.

- **Modi:** Mit benutzerbezogenem Token vollständig paginiert über
  `GET /user/repos` (`mode=user-token`); ohne Token als öffentlicher Fallback
  über `GET /users/{owner}/repos` (`mode=public-owner`) — letzterer erfordert
  `GitHub:AutoDiscoverPublicOwner` und die Sichtbarkeit `public`. Ein
  gesetztes Token hat immer Vorrang; der Fallback kaschiert keine
  Token-Fehler.
- **Token-Scopes:** Für öffentliche Repositories genügt bei einem klassischen
  PAT `public_repo`; für private Repositories ist der breitere `repo`-Scope
  erforderlich. Empfohlen ist ein fine-grained PAT mit Repository-Zugriff:
  Für rein öffentliche Repositories genügt die automatisch enthaltene
  `Metadata:read`-Berechtigung; für private Repositories sind zusätzlich
  read-only `Issues`, `Pull requests` und `Contents` (für Releases)
  erforderlich. GitHub-App-Installations-Tokens (`ghs_…`) und Refresh-Tokens
  (`ghr_…`) unterstützen `/user/repos` nicht und werden ohne HTTP-Aufruf als
  Konfigurationsfehler gemeldet.
- **Sichtbarkeit:** Bei `AutoDiscoverVisibility=all` oder `private` sind
  Namen privater Repositories für alle berechtigten Status-Seiten-Nutzer
  (Rollen `Administration` und `Ueberwacher`) sichtbar. Der Default `public`
  blendet private Repositories zusätzlich serverseitig aus.
- **Zusammenführung und Reihenfolge:** Explizit konfigurierte
  `GitHub:Repositories` bleiben immer erhalten und stehen in der Anzeige
  zuerst; die erkannten Repositories folgen danach in der konfigurierten
  Sortierung. Überschneidungen werden case-insensitiv dedupliziert — ein
  bereits explizit konfiguriertes Repository erzeugt keinen zweiten Eintrag
  und zählt nicht gegen die Obergrenze.
- **Validierung:** Ungültige Werte in den `AutoDiscover*`-Schlüsseln
  (z. B. eine unbekannte Affiliation, eine negative Obergrenze oder ein
  ungültiger `AutoDiscoverPublicOwner`) führen nicht zu einem stillen
  Fallback, sondern zu einem sichtbaren Konfigurationsfehler auf der
  Status-Seite und in `status.json` — ohne dass ein GitHub-Aufruf erfolgt.
- **Kappung, Fehler und veraltete Daten:** `AutoDiscoverMaxRepositories > 0`
  begrenzt nur zusätzlich erkannte Repositories. Kappung, Discovery-Fehler
  und die Nutzung veralteter (stale) Erkennungsdaten werden auf der
  Status-Seite im Abschnitt „GitHub Repository-Erkennung" sowie in
  `status.json` unter `gitHubDiscovery` angezeigt; explizit konfigurierte
  Repositories bleiben auch bei Discovery-Fehlern sichtbar. Der tokenlose
  Fallback hat ein niedriges anonymes Rate-Limit; da jedes effektiv
  angezeigte Repository drei weitere API-Abrufe (Pull Requests, Releases,
  Issues) erzeugt, ist bei vielen erkannten Repositories die Obergrenze die
  empfohlene Betriebsbegrenzung.

## Repository-Issue-Statistiken: Zugangsdaten und Betrieb

Die Statistik-Synchronisation benötigt keine eigene Konfiguration — sie nutzt
die vorhandenen GitHub-Zugänge des Servers in fester Reihenfolge:

1. **GitHub-App-Installationen** mit bekannter Repository-Zuordnung (aus den
   verwalteten Anbindungen). Die App benötigt die Berechtigung **Issues:
   read** — die implizite `Metadata:read`-Berechtigung allein reicht nicht,
   der Server erkennt das an einer Probe und wählt dann den nächsten
   Kandidaten.
2. **`GitHub:Token` (PAT)** — für private Repositories mit demselben Scope-
   Bedarf wie bei der Repository-Erkennung (`repo` bei klassischen Tokens,
   read-only `Issues` bei fine-grained Tokens).
3. **Anonymer öffentlicher Zugriff** — genügt für öffentliche Repositories,
   unterliegt aber dem engen anonymen Rate-Limit; bei vielen oder großen
   Repositories ist ein Token bzw. eine App-Installation empfohlen.

Die Auswahl erfolgt einmalig je Scan; Tokens werden niemals in HTML, Logs
oder Fehlermeldungen ausgegeben. Erkennt der Server das Repository nur anonym
und ist es privat (oder wurden die Berechtigungen entzogen), endet die
Aktualisierung mit einem verständlichen Authentifizierungs-/Nicht-gefunden-
Fehler, der nicht automatisch wiederholt wird — nach dem Hinterlegen eines
passenden Zugangs genügt die manuelle Aktualisierung auf der Statistikseite.

Betriebshinweise:

- Die Synchronisation läuft ausschließlich bedarfsgesteuert (Seitenaufruf
  mit Frischefenster bzw. manuelle Aktualisierung); es gibt keinen
  Hintergrund-Timer, der Repositories unaufgefordert abfragt.
- Statistikdaten (Issue-Stammdaten ohne Titel/Texte, Sync-Zustand,
  vorberechnete Kennzahlen) liegen in `data/statusserver.db` und werden beim
  Update-Dateiaustausch wie die übrige Datenbank gesichert und restauriert.
  Sie wachsen mit Zahl und Größe der bekannten Repositories.
- Bei GitHub-Drosselung pausiert die Synchronisation bis zum persistierten
  Wiederanlaufzeitpunkt — das ist normal und selbstheilend, siehe
  [Fehlerbehebung](troubleshooting.md).

## Umgebungsvariablen

Alle `appsettings`-Schlüssel sind wie üblich per
`__`-Konvention übersteuerbar, z. B. `GitHub__Token`,
`Update__SourceType` oder `SecretStorage__MasterKey`. Die Sitzungsdauer ist **keine**
Konfigurationsdatei-Einstellung, sondern liegt in der Datenbank
(`ServerSettings["SessionDurationMinutes"]`, nur über die Admin-UI änderbar,
Default 480 Minuten, Bereich 5–43200) — ebenso der Update-Kanal, der
Automatisierungsmodus und die Installationsuhrzeit (`ServerSettings`-Schlüssel
`UpdateChannel`, `UpdateAutomationMode`, `UpdateInstallTime`).

## Datenablage und Recovery

- Alle regulären Zustände (Benutzer, Rollen, Sperren, Deaktivierungen,
  Token-Hashes, Einstellungen, nicht geheime GitHub-App-Metadaten und durable
  GitHub-Webhook-Eingangsbelege) liegen in
  `data/statusserver.db`. Private Keys und Webhook Secrets der GitHub-App-
  Anbindungen liegen dagegen AES-256-GCM-verschlüsselt in
  `data/secrets/secrets.db`; der Master-Schlüssel liegt produktiv zwingend
  außerhalb der Datenablage in `SecretStorage:MasterKey` (Konfiguration bzw.
  Umgebungsvariable `SecretStorage__MasterKey`) — die frühere Alternative
  `data/secrets/master.key` ist nur noch im Entwicklungsmodus zulässig und
  wird produktiv selbst dann nicht verwendet, wenn die Datei noch existiert.
  Der Schlüssel muss daher gesichert getrennt von der Datenablage verwahrt
  werden (z. B. im Secret-Store des Deployments). Das `data`-Verzeichnis gehört in Sicherung
  und Monitoring — ein Vollbackup enthält Geheimnisse nur verschlüsselt. Für
  eine wiederherstellbare GitHub-App-Konfiguration müssen `secrets.db` und der
  zugehörige Master-Schlüssel zusammen erhalten bleiben; bei Schlüsselverlust
  müssen die Geheimnisse neu erfasst werden. Der Update-Workspace `updates/`
  (`status.json`, `update.log`, Locks, Pakete) ist ablaufbezogen und muss nicht
  gesichert werden.
- **Recovery:** Es gibt bewusst keinen In-App-Recovery-Weg. Sind alle
  Administratoren ausgesperrt, das `data`-Verzeichnis löschen und den Server
  neu starten — der Setup-Lauf (`/register`) beginnt von vorn.

## Überprüfung

- `GET /` ohne Session → Redirect auf `/register` (Setup) bzw. `/login`.
- Für GitHub-App-Webhooks lautet die externe Zieladresse je Anbindung
  `/api/github-apps/{anbindungs-id}/webhook` (unter `PathBase` mit diesem
  Präfix). Der Server beantwortet nur gültig HMAC-signierte Zustellungen mit 2xx.
- Nach dem Setup: Anmeldung, Status-Seite sichtbar; Admin-Links nur bei Stufe
  `Administration`.
- `data/statusserver.db` existiert und wächst mit angelegten Benutzern/Tokens.
