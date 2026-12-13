← [Zurück zur Übersicht](index.md)

# Status-Webseite — Fehlerbehebung (Betrieb)

## Anmeldung hinter HTTPS-Reverse-Proxy schlägt fehl / Cookie wird nicht gesetzt

**Symptom:** Der Login hinter einem HTTPS-Proxy kehrt sofort zur Anmeldeseite
zurück; lokal über HTTP funktioniert es.

**Ursache:** Das Anmelde-Cookie nutzt `CookieSecurePolicy.SameAsRequest`.
Kommt `X-Forwarded-Proto` nicht am Server an, erscheint die Anfrage als
`http` — der Cookie wird ohne `Secure`-Flag ausgestellt bzw. vom Browser
hinter `https` verworfen.

**Lösung:**

1. Im Reverse Proxy `X-Forwarded-Proto: $scheme` setzen (siehe nginx-Beispiel
   in `server/README.md`).
2. Der Server wertet `ForwardedHeaders.All` aus (Trusted-Proxy-Liste ist für
   Self-Hosting geleert) — der Header muss nur ankommen.

## Alle Administratoren ausgesperrt — kein Zugang mehr möglich

**Symptom:** Kein Konto mit Stufe `Administration` kann sich anmelden (alle
gesperrt, deaktiviert oder Passwort unbekannt).

**Ursache:** Es existiert bewusst kein In-App-Recovery (kein Passwort-Reset,
keine Recovery-Codes). Der Letzter-Admin-Schutz verhindert nur das *Erschaffen*
des Zustands über die UI — nicht z. B. einen Lockout aller Admins.

**Lösung:**

1. Server stoppen.
2. Das `data`-Verzeichnis unter dem Content-Root löschen (damit gehen Benutzer,
   Tokens und Einstellungen verloren; Snapshot-Daten sind ohnehin flüchtig).
3. Server starten → Migrationen laufen erneut, `/register` bietet die
   Ersteinrichtung an.
4. Administratorkonto neu anlegen, Benutzer und Relay-Tokens neu erzeugen und
   in den App-Instanzen umstellen.

## `/relay` lehnt alle Verbindungen ab

**Symptom:** App-Instanzen melden Verbindungsfehler; die Token-Liste ist leer.

**Ursache:** Ohne mindestens ein gültiges Token gibt es keine Zugangsberechtigung —
die frühere Konfigurationsliste `Relay:Tokens`/`Relay:DevToken` existiert nicht
mehr.

**Lösung:** In der Admin-UI unter **Tokens** ein Token anlegen und den
einmalig angezeigten Klartext in den App-Einstellungen (Remote-Übersicht)
hinterlegen. App-Instanzen mit widerrufenem Token neu verbinden: neues Token
anlegen → in der App umstellen → altes widerrufen.

## Token-Klartext nicht notiert

**Symptom:** Nach dem Anlegen steht nur der Hinweis „Der Klartext des Tokens
wurde bereits angezeigt oder ist nicht mehr abrufbar".

**Ursache:** Der Klartext liegt nur im In-Memory-`RelayTokenPlaintextStore`
(einmaliger `Take`, TTL 2 Minuten) und nie in der Datenbank — ein Refresh des
`?created=`-Links oder ein Server-Neustart entfernt ihn.

**Lösung:** Token widerrufen, neu anlegen, Klartext sofort übernehmen.

## Alte Konfigurationseinträge werden ignoriert

**Symptom:** `Page:Username`/`Page:Password` oder `Relay:Tokens`/`Relay:DevToken`
in `appsettings.json` haben keine Wirkung mehr.

**Ursache:** Die Schlüssel wurden mit der Benutzerverwaltung entfernt —
bewusst ohne Migrationspfad oder Fallback.

**Lösung:** Einträge entfernen; Zugriff über die Cookie-Anmeldung und
datenbankgestützte Tokens einrichten.

## GitHub-App-Status meldet unvollständige Anbindungen

**Symptom:** `GET /api/admin/github-apps/status` meldet `isComplete=false` bzw.
einzelne Anbindungen zeigen `hasPrivateKey=false` oder `hasWebhookSecret=false`.

**Ursache:** Die Anbindung wurde noch nicht vollständig erfasst, der SecretStorage
(`secrets.db`) fehlt/wurde nicht mitgesichert oder der aktuelle Master-Schlüssel
(`SecretStorage:MasterKey`; im Entwicklungsmodus alternativ `master.key`) passt
nicht mehr zu den verschlüsselten
Einträgen. Der Status prüft bewusst die integritätsgesicherte Lesbarkeit statt nur
die Existenz eines Datenbank-Eintrags.

**Lösung:**

1. Prüfen, ob das konfigurierte `Data:SecretsDirectory` und `secrets.db` vorhanden sind.
2. Sicherstellen, dass derselbe Master-Schlüssel wie beim Erfassen verwendet wird;
   bei Betrieb mit Konfigurationsschlüssel auch Umgebungsvariablen wie
   `SecretStorage__MasterKey` prüfen.
3. Ist der Master-Schlüssel verloren oder wurden die Geheimnisse nicht mitgesichert,
   sind sie nicht wiederherstellbar: Die betroffenen Anbindungen über `PUT` mit den
   originalen Private Keys/Webhook Secrets erneut vollständig erfassen oder über
   `DELETE` entfernen. Metadaten wie Name und App-ID bleiben davon unberührt.

## „Formular abgelaufen" häufig bei lang geöffneten Seiten

**Symptom:** POST-Formulare schlagen mit der 400-Seite „Formular abgelaufen"
fehl.

**Ursache:** Das Antiforgery-Token ist zeitlich gebunden; sehr alt geöffnete
Formularseiten (oder veraltete Tabs) senden ein ungültiges Token
(`EndpointSecurityExtensions.RequireAntiforgery` → `RenderFormExpired`).

**Lösung:** Seite neu laden, Formular erneut absenden. Kein Datenverlust — die
Eingaben wurden nicht übernommen.

## Sitzungsdauer-Änderung scheint nicht zu greifen

**Symptom:** Nach dem Speichern einer kürzeren Sitzungsdauer bleiben Benutzer
länger angemeldet.

**Ursache:** Der Wert gilt ab der nächsten Cookie-Ausstellung bzw. Erneuerung —
bestehende Tickets werden erst bei ihrer Sliding-Erneuerung (halbe
Ticket-Laufzeit) angepasst.

**Lösung:** Abwarten oder Benutzer ab-/neu anmelden lassen; deaktivierte
Konten verlieren die Session dagegen sofort (`ValidatePrincipal` je Request).

## „Installierte Version: unbekannt" — Update-Prüfung findet nichts

**Symptom:** Die Update-Statustabelle zeigt als installierte Version
„unbekannt"; die Prüfung meldet kein Update.

**Ursache:** Die installierte Version stammt aus `release-metadata.json` im
Installationsverzeichnis — Pakete aus Releases vor der Update-Pipeline-
Erweiterung enthalten diese Datei nicht. Ohne bekannte Ausgangsversion kann
keine neuere Version bestimmt werden.

**Lösung:**

1. Ein aktuelles StatusServer-Paket (`statusserver-win-x64.zip` /
   `statusserver-linux-x64.zip`) aus der Release-Pipeline manuell
   einspielen — das Paket enthält `release-metadata.json`.
2. Danach zeigt die Tabelle die installierte Version und die Update-
   Prüfung arbeitet regulär.

## Update-Prüfung oder Download schlägt fehl

**Symptom:** „Die Update-Prüfung ist fehlgeschlagen" bzw. „Letzter Fehler"
in der Update-Sektion.

**Ursache:** Typischerweise die Update-Quelle nicht erreichbar (Netzwerk,
GitHub-Ausfall), das GitHub-Rate-Limit anonymer API-Aufrufe erschöpft oder
die Integritätsprüfung des geladenen Pakets fehlgeschlagen.

**Lösung:**

1. Den Fehlertext in der Sektion **Updates** und im Server-Log lesen;
   das Skript-Protokoll steht unter dem angezeigten
   **Update-Protokoll**-Pfad (`updates/update.log`).
2. Bei Rate-Limit-Fehlern `GitHub:Token` konfigurieren (der Update-Client
   nutzt es als Bearer mit).
3. Der Server läuft unverändert weiter — die nächste reguläre Prüfung
   erfolgt automatisch, oder „Jetzt nach Update suchen" erneut auslösen.

## „Die Installation wurde nicht gestartet"

**Symptom:** Nach „Update jetzt installieren" erscheint die Meldung „Die
Installation wurde nicht gestartet — es liegt kein bereites Update vor oder
der Vorgang wurde übersprungen bzw. abgebrochen."

**Ursache:** Es liegt kein installationsbereites Paket vor (keine Prüfung
gelaufen, kein Update gefunden oder Download noch nicht abgeschlossen) —
oder die Downtime-Bestätigung fehlte.

**Lösung:**

1. Erst „Jetzt nach Update suchen" ausführen und warten, bis die
   Statustabelle „Bereit zur Installation" bzw. eine verfügbare Version
   zeigt.
2. Beim Installieren die Checkbox **Downtime bestätigen** setzen — ohne
   sie startet nichts.

## Verwaiste Installations-Sperre blockiert Updates

**Symptom:** Die Statustabelle zeigt bei „Installationssperre" „verwaist —
Reset möglich"; weitere Update-Aktionen laufen nicht.

**Ursache:** Ein Installationsversuch wurde abgebrochen (z. B.
Prozessabbruch) und hat `update.lock` im Workspace `updates/` liegen
lassen — der Lock blockiert alle weiteren Update-Läufe.

**Lösung:**

1. Prüfen, dass wirklich keine Installation mehr läuft.
2. In der Sektion **Updates** auf **Update-Sperre zurücksetzen** klicken —
   der Button erscheint nur bei verwaistem Lock (älter als
   `Update:HealthTimeoutSeconds`, Default 120 s) und löscht den Lock samt
   Status-Korrektur.

> **Hinweis:** Zeigt die Sperre „aktiv", läuft gerade eine Installation —
> dann nicht zurücksetzen, sondern den Lauf zu Ende bringen lassen.

## Server nach Update-Neustart nicht erreichbar

**Symptom:** Nach „Der Server startet neu" bleibt die Seite dauerhaft
unerreichbar.

**Ursache:** Das detached laufende Installationsskript konnte den Server
nicht wieder starten (z. B. fehlende Rechte, Dienst-/Unit-Konfiguration,
dauerhaft gesperrte Dateien). Der Fehlversuch hinterlässt den Marker
`update.failed`; geschützte Dateien werden aus dem Backup restauriert.

**Lösung:**

1. `updates/update.log` und `updates/status.json` im
   `Update:WorkingDirectory` auswerten — dort steht, an welchem Schritt
   (Stopp, Austausch, Start) es scheiterte.
2. Den Dienst/Prozess manuell starten (systemd-Unit, Windows-Dienst, IIS
   oder direkter Exe-Aufruf) — danach meldet die Update-Sektion den
   Fehlerzustand samt `LastError`.
3. Bei Windows-Dienstbetrieb `Update:ServiceName` bzw. bei direktem Start
   `Update:ExecutablePath` korrekt setzen; unter IIS die automatische
   Erkennung wirken lassen.

## „Die Konfiguration 'GitHub:AutoDiscover…' ist ungültig"

**Symptom:** Der Abschnitt „GitHub Repository-Erkennung" auf der Status-Seite
zeigt eine Fehlerkarte mit einem Konfigurationsfehler; in `status.json`
steht der Text unter `gitHubDiscovery.error`. Es findet kein GitHub-Aufruf
der Erkennung statt.

**Ursache:** Mindestens ein `AutoDiscover*`-Wert verletzt die
Validierungsregeln: unbekannte Affiliation (erlaubt: `owner`,
`collaborator`, `organization_member` — kommagetrennt), unbekannte
Sichtbarkeit (erlaubt: `public`, `all`, `private`), unbekanntes Sortierfeld
(erlaubt: `created`, `updated`, `pushed`, `full_name`), ungültige
Sortierrichtung (erlaubt: leer, `asc`, `desc`) oder eine negative
Obergrenze.

**Lösung:**

1. Den im Fehlertext benannten Schlüssel in `appsettings.json` bzw. der
   Umgebungsvariable (`GitHub__AutoDiscover…`) korrigieren — die erlaubten
   Werte stehen im Fehlertext.
2. Server neu starten; die Erkennung läuft beim nächsten Seitenaufruf erneut.

## „Das konfigurierte GitHub-Token ist kein benutzerbezogenes Token"

**Symptom:** Die Erkennung meldet ohne jeglichen GitHub-Aufruf, das Token
sei nicht benutzerbezogen.

**Ursache:** Das Token trägt das Präfix `ghs_` (GitHub-App-Installations-Token)
oder `ghr_` (Refresh-Token). Diese Tokenformen unterstützen den Endpunkt
`/user/repos` nicht — das ist eine GitHub-Plattformgrenze, keine
Server-Einschränkung.

**Lösung:**

1. Ein benutzerbezogenes PAT hinterlegen (klassisch mit `public_repo` bzw.
   `repo` für private Repositories, oder fine-grained mit den in
   [Installation und Konfiguration](installation.md) genannten
   Berechtigungen).
2. Alternativ den tokenlosen Betrieb nutzen: `GitHub:Token` entfernen und
   `GitHub:AutoDiscoverPublicOwner` auf den öffentlichen Owner setzen —
   dann sind allerdings nur öffentliche Repositories erkennbar.

## „Die automatische Repository-Erkennung benötigt ohne Token einen gültigen … Owner"

**Symptom:** Die Erkennung meldet einen Konfigurationsfehler zum fehlenden
oder ungültigen öffentlichen Owner.

**Ursache:** `GitHub:AutoDiscover=true` ist gesetzt, aber es existiert kein
`GitHub:Token`, und `GitHub:AutoDiscoverPublicOwner` ist leer oder verletzt
die GitHub-Login-Form (nur Buchstaben, Ziffern, Bindestrich; kein führender
oder finaler Bindestrich; maximal 39 Zeichen). Ebenso scheitert der
tokenlose Fallback, wenn `AutoDiscoverVisibility` nicht `public` ist —
der anonyme Endpunkt kann keine privaten Repositories liefern.

**Lösung:**

1. Entweder ein benutzerbezogenes `GitHub:Token` hinterlegen (empfohlen)
   oder
2. `GitHub:AutoDiscoverPublicOwner` auf den gewünschten GitHub-Owner setzen
   und `GitHub:AutoDiscoverVisibility` auf `public` belassen.

## Erkennung schlägt mit 403/429 fehl oder Daten sind dauerhaft veraltet

**Symptom:** Die Fehlerkarte nennt eine Anfragengrenze (Rate-Limit) bzw.
„Die Erkennungsdaten sind veraltet" mit altem Datenstand; in `status.json`
sind `usesStaleData` und `error` gesetzt.

**Ursache:** Bei großen Konten erzeugt die Erkennung viele API-Abrufe:
die paginierten Erkennungsaufrufe plus drei Abrufe (Pull Requests,
Releases, Issues) je effektiv angezeigtem Repository. Der TTL-/ETag-Cache
(`GitHub:CacheTtlSeconds`) begrenzt Folgeaufrufe, der erste Lauf kann das
Kontingent trotzdem aufbrauchen — im tokenlosen Fallback gilt das deutlich
niedrigere anonyme GitHub-Rate-Limit. Auch ein Token ohne ausreichende
Berechtigung (z. B. fehlender `repo`-Scope für private Repositories) führt
zu 403.

**Lösung:**

1. Ein benutzerbezogenes Token mit den passenden Scopes hinterlegen bzw.
   die Berechtigungen erweitern.
2. `GitHub:AutoDiscoverMaxRepositories` als Betriebsbegrenzung setzen —
   die Kappung wird in HTML und `status.json` (`isTruncated`) sichtbar.
3. Die Affiliation auf `owner` belassen statt
   `owner,collaborator,organization_member`, wenn Fremd- und
   Organisations-Repositories nicht benötigt werden.

## Statistik-Synchronisation pausiert dauerhaft wegen Rate-Limits

**Symptom:** Statistikseiten zeigen wiederholt „GitHub hat die Abfrage
vorübergehend gedrosselt" mit weit in der Zukunft liegendem
Wiederanlaufzeitpunkt; die `GitHubRepositoryStatisticsSyncStates`-Zeile des
Repositories steht auf `WaitingForRetry`.

**Ursache:** Anonyme GitHub-Aufrufe haben ein enges Rate-Limit. Große
Erstscans vieler Repositories (100 Issues je Seite plus Probe- und
Metadatenaufrufe) erschöpfen es schnell. Der Server hält sich strikt an den
persistierten Wiederanlaufzeitpunkt (`Retry-After`/`X-RateLimit-Reset` plus
Sicherheitsabstand) — das ist gewollt und kein Fehler.

**Lösung:**

1. Ein benutzerbezogenes `GitHub:Token` mit passenden Scopes hinterlegen
   (siehe Abschnitt zur Repository-Erkennung) oder eine GitHub-App-
   Installation mit `Issues:read` für die betroffenen Repositories — die
   Credential-Auswahl bevorzugt Installationen vor dem PAT vor anonym.
2. Keine manuellen Eingriffe in die Sync-Tabelle nötig: Nach Ablauf von
   `NextRetryUtc` setzt der Worker den Lauf automatisch fort; bereits
   synchronisierte Seiten bleiben erhalten.
3. Viele große Repositories gleichzeitig erstbefüllen vermeiden — die
   Verarbeitung ist bewusst sequenziell und budgetiert, die Erstbefüllung
   holt Catch-up-Runden automatisch nach.

## Statistik endet mit Authentifizierungs- oder Nicht-gefunden-Fehler

**Symptom:** Die Statistikseite eines Repositories meldet eine endgültig
fehlgeschlagene Aktualisierung; `LastError` kategorisiert den Fehler als
Authentifizierung bzw. „nicht gefunden".

**Ursache:** Terminal-Fehler dieser Art werden bewusst nicht automatisch
wiederholt. Typische Gründe: privates Repository ohne ausreichende
Credential; Installationstoken ohne `Issues:read` (die implizite
`Metadata:read`-Berechtigung reicht nur für die Metadaten — der Server
erkennt das an der Issues-Probe und wählt dann den nächsten Kandidaten,
findet aber keinen besseren); entzogene Berechtigungen; auf GitHub gelöschtes
oder transferiertes Repository.

**Lösung:**

1. Zugang bereitstellen: GitHub-App-Installation mit `Issues:read` auf dem
   Repository oder PAT mit `repo` (klassisch) bzw. read-only `Issues`
   (fine-grained) in `GitHub:Token`.
2. Danach auf der Statistikseite **Jetzt aktualisieren** auslösen — der
   manuelle Auslöser startet einen neuen Scan mit erneuter Credential-Wahl.
3. Ist das Repository bei GitHub endgültig entfernt, ist der Fehlerzustand
   die korrekte kontrollierte Darstellung; der letzte Datenstand bleibt
   historisch einsehbar („einmal bekannt, immer bekannt").

## Statistik wird trotz Seitenaufruf nie synchronisiert

**Symptom:** Die Statistikseite zeigt dauerhaft „wartet auf Start" bzw. den
eingereihten Zustand, ohne dass je ein Scan beginnt.

**Ursache:** Der Hintergrund-Worker ist deaktiviert
(`RepositoryStatistics:SyncWorkerEnabled=false` — eine primär für Tests
gedachte Abschaltung) oder der Serverprozess wurde zwischen Einreihung und
Aufnahme beendet; nach einem Neustart nimmt das Worker-Polling wartende
Läufe automatisch wieder auf.

**Lösung:**

1. `RepositoryStatistics:SyncWorkerEnabled` in der `appsettings.json` prüfen
   und auf `true` belassen (Default).
2. Server-Protokoll auf Fehler des
   `RepositoryStatisticsSyncBackgroundService` prüfen.
3. Server neu starten — eingereihte Läufe (`Queued`) werden über das Polling
   wieder aufgenommen, keine Daten gehen verloren.

## Neue Repositories erscheinen nicht im Abschnitt „Repository-Statistiken"

**Symptom:** Ein per Konfiguration, Installation oder Webhook erkennbares
Repository fehlt im Katalogabschnitt der Status-Übersicht und besitzt keinen
Statistik-Link.

**Ursache:** Der Katalog wird aus sechs Erkennungsquellen kumulativ befüllt.
Konfigurationseinträge werden einmalig numerisch aufgelöst — schlägt diese
Auflösung fehl (unbekanntes Repository, fehlende Berechtigung, Rate-Limit),
entsteht vorerst kein Katalogeintrag; negative Ergebnisse werden 15 Minuten
gecacht. Der Backfill-/Scan-Dienst
(`RepositoryCatalogBackgroundService`) kann per
`RepositoryStatistics:CatalogHostedServiceEnabled=false` abgeschaltet sein.

**Lösung:**

1. Schreibweise und Erreichbarkeit des Repositories prüfen; bei privaten
   Repositories Zugang wie oben bereitstellen.
2. `RepositoryStatistics:CatalogHostedServiceEnabled` auf `true` belassen.
3. Bis zu 15 Minuten abwarten (Cache negativer Auflösungen bzw. Scan-Intervall)
   und die Übersicht neu laden; alternativ die numerische Statistik-Route
   direkt aufrufen — vor der 404-Entscheidung frischt der Endpunkt den
   Katalog gezielt auf.
