← [Zurück zur Übersicht](index.md)

# Status-Webseite — Beschreibung

## Zweck

Die Status-Webseite macht den Gesamtzustand der Softwareschmiede — laufende Aufgaben,
wartende Anwenderaktionen, letzte SCM-Ereignisse sowie ergänzende GitHub-Daten —
von überall im Browser einsehbar. Damit nicht jeder Aufrufer die Daten lesen kann,
ist die Seite durch eine Anmeldung mit persönlichen Benutzerkonten geschützt.
Die Webseite verwaltet ihre Benutzer selbst: Es gibt keine freie Registrierung —
der erste Benutzer wird bei der Ersteinrichtung angelegt, alle weiteren Konten
legt die Administration an.

## Funktionsweise

### Anmeldung und Berechtigungsstufen

- Wer die Seite aufruft, ohne angemeldet zu sein, landet auf der **Anmeldung** —
  oder beim allerersten Aufruf auf der **Ersteinrichtung**, die das
  Administratorkonto anlegt.
- Jedes Konto besitzt eine **Berechtigungsstufe**:
  - **Überwacher (nur lesen)** darf die Status-Übersicht und die maschinelle
    Ansicht lesen sowie das eigene Passwort im Profil ändern.
  - **Administration (Verwaltung)** erhält zusätzlich die Verwaltungsbereiche
    **Benutzer**, **Tokens** und **Einstellungen** — gruppiert unter dem
    Eintrag **Administration** in der Navigationszeile.
- Jede Seite trägt oben eine fixierte Kopfzeile mit dem Produkt-Signet
  („Softwareschmiede Status"), der Navigation (**Status**, **Profil** sowie
  bei Bedarf **Administration**) und rechts dem Benutzer-Kontext: Benutzername,
  ein Rollen-Kennzeichen („Administration" bzw. „Überwacher") und die
  **Abmelden**-Schaltfläche. Die Administration-Gruppe erscheint nur bei der
  Stufe Administration; Administrationsseiten zeigen den Kontext zusätzlich
  als Breadcrumb über der Seitenüberschrift.
- Die Anmeldung bleibt für die eingestellte **Sitzungsdauer** bestehen und
  verlängert sich bei Nutzung automatisch. Wer sich abmeldet oder dessen Konto
  deaktiviert wird, verliert den Zugriff sofort.

### Anzeige (Farbschema)

- Die gesamte Webseite folgt dem Farbschema „Precision Operations"
  (Primärakzent Blau) und ist in einer hellen (**Light**) oder dunklen
  (**Dark**) Variante darstellbar. Jeder angemeldete Benutzer wählt im Profil
  in der Karte **Farbschema** eine von drei Optionskarten:
  - **Automatisch**: Die Seite folgt der Hell-/Dunkel-Einstellung
    des eigenen Betriebssystems bzw. Browsers — voreingestellt für alle
    Konten.
  - **Hell** / **Dunkel**: Erzwingt das gewählte Schema unabhängig von der
    Systemeinstellung.
- Die Auswahl wird dauerhaft zum eigenen Konto gespeichert, bleibt über
  Abmeldungen und Server-Neustarts erhalten und gilt auf allen Seiten der
  Web-Oberfläche ab dem nächsten Seitenaufruf.
- Ohne Anmeldung (Anmeldung, Ersteinrichtung, Hinweisseiten) folgt die
  Darstellung immer der Systemeinstellung — eine manuelle Auswahl gibt es
  nur mit Konto.

### Sperrung und Deaktivierung

- Nach **drei fehlgeschlagenen Anmeldeversuchen** ist ein Konto für **eine
  Stunde** gesperrt; die Administration kann die Sperrung vorzeitig zurücksetzen.
- Ein **deaktiviertes** Konto kann sich nicht anmelden und verliert eine
  bestehende Anmeldung sofort — das Konto bleibt aber erhalten und kann durch
  die Administration wieder aktiviert werden.
- Der **letzte aktive Administrator** ist geschützt: Er kann nicht deaktiviert,
  gelöscht oder herabgestuft werden — so bleibt immer ein Verwaltungszugang
  erhalten.

### Verwaltung (Stufe Administration)

- **Benutzer**: Kennzahlen-Zeile (registriert, aktiv, gesperrt, deaktiviert)
  und Liste aller Konten mit Stufen-Badge und Status (aktiv, gesperrt bis,
  deaktiviert, letzter Admin). Aktionen je Konto: Berechtigungsstufe ändern,
  deaktivieren/aktivieren, Sperrung zurücksetzen, löschen (mit
  Bestätigungsseite, die das Konto-Profil zeigt und alternativ das
  Deaktivieren anbietet). Darunter das Formular **Benutzer anlegen** mit
  Benutzername, Passwort und Stufen-Auswahl als Optionskarten.
- **Tokens**: Kennzahlen-Zeile (registriert, gültig, widerrufen) und Liste
  der Relay-Tokens, mit denen sich App-Instanzen am Server anmelden. Ein neu
  angelegtes Token wird **genau einmal** im Klartext angezeigt; danach ist
  es nicht mehr abrufbar. Tokens können über eine Bestätigungsseite mit
  Pflicht-Bestätigung **widerrufen** werden — widerrufene Tokens bleiben in
  der Liste sichtbar, berechtigen aber nicht mehr zum Verbindungsaufbau.
  Ohne Tokens zeigt die Seite einen geführten Leerzustand mit Erklärung
  und Anlege-Formular.
- **Einstellungen**: Die **Sitzungsdauer** der Anmeldung in Minuten
  (5–43200, voreingestellt 480) sowie die Sektion **Updates** für die
  automatische Aktualisierung des Servers.

### GitHub-Bereiche und automatische Repository-Erkennung

Für GitHub-Repositories zeigt die Status-Seite je Repository einen eigenen
**GitHub**-Bereich mit den letzten Releases, den offenen Pull Requests und
der Zahl offener Issues. Welche Repositories erscheinen, legt der
Server-Betreiber fest: entweder als ausdrücklich benannte Liste oder — wenn
die **automatische Repository-Erkennung** eingeschaltet ist — ergänzend alle
passenden Repositories des hinterlegten GitHub-Kontos, ohne dass sie einzeln
gepflegt werden müssten. Archivierte Repositories und Forks bleiben dabei
normalerweise ausgeblendet.

Die Erkennung macht sich auf der Seite nur bemerkbar, wenn etwas Beachtenswertes
vorliegt — dann erscheint über den GitHub-Bereichen der Abschnitt
**GitHub Repository-Erkennung**:

- **„Die automatische Repository-Erkennung ist fehlgeschlagen"**: Die
  Erkennung konnte nicht ausgeführt werden (z. B. eine unpassende oder
  fehlende Server-Einstellung oder ein GitHub-Zugriffsproblem). Die
  ausdrücklich benannten Repositories bleiben davon unberührt sichtbar; über
  **Erneut prüfen** lässt sich die Seite aktualisieren.
- **„Die Erkennungsdaten sind veraltet"**: Die angezeigten erkannten
  Repositories stammen aus einem älteren, noch verwertbaren Stand, weil die
  Aktualisierung gerade scheitert — inklusive Angabe des Datenstands.
- **Hinweis auf eine Begrenzung**: Der Betreiber hat die Zahl zusätzlich
  erkannter Repositories begrenzt; weitere erkannte Repositories werden nicht
  angezeigt.
- **Keine zusätzlichen Repositories gefunden**: Die Erkennung lief erfolgreich,
  fand aber nichts Neues — Filter wie die Ausblendung von Forks und Archiven
  können die Erkennungsmenge einschränken.

Im störungsfreien Normalfall bleibt die Seite ohne diesen Abschnitt — die
erkannten Repositories sind dann einfach als weitere GitHub-Bereiche sichtbar.

### Repository-Issue-Statistiken

Für jedes bekannte GitHub-Repository erhebt der Server eine **Issue-Statistik**,
die den aktuellen Zustand und die zeitliche Entwicklung dieses einen
Repositories zeigt — Arbeitsaufkommen, Durchsatz und Backlog — und damit
unerwünschte Entwicklungen früh erkennbar macht, ohne dass auf GitHub manuell
ausgewertet werden muss. Die Statistikseite ist über die **numerische
GitHub-Repository-Id** adressiert (z. B. `/repositories/123456789/statistics`);
dadurch bleibt die Adresse auch bei einer Umbenennung des Repositories stabil.

Erreichbar ist die Seite über Statistik-Links im Repository-Kontext der
Status-Übersicht: im **GitHub**-Bereich eines Repositories, im kompakten
Abschnitt **Repository-Statistiken** (der alle bekannten Repositories mit ihren
historischen Erkennungsquellen und dem Zeitpunkt der letzten Erkennung auflistet)
sowie als kleine kontextuelle Links in der Aufgaben-Tabelle und im SCM-Feed,
soweit das Repository dort eindeutig erkannt ist.

Die Seite zeigt:

- **Fünf Kennzahlen**: offene Issues, geschlossene Issues, durchschnittliche
  Bearbeitungszeit, Median der Bearbeitungszeit und den Backlog-Trend —
  jeweils ohne Pull Requests, die nachweislich nicht als Issues mitgezählt
  werden.
- **Aufgabenentwicklung**: ein kombiniertes Balken-/Liniendiagramm mit neuen
  und geschlossenen Issues sowie dem Backlog am Monatsende für den aktuellen
  und die elf vorangegangenen Monate; der laufende Monat ist als unvollständig
  gekennzeichnet.
- **Altersstruktur offener Issues** in vier Klassen: 0–7 Tage, 8–30 Tage,
  31–90 Tage und älter als 90 Tage.

Welche Repositories überhaupt eine Statistik besitzen, entscheidet ein
**kumulativer Repository-Katalog**: Ein Repository gilt als bekannt, sobald es
über mindestens eine Erkennungsquelle eindeutig erkannt wurde — die
Konfiguration des Betreibers, die automatische Repository-Erkennung,
GitHub-App-Installationen, signaturvalidierte Webhook-Ereignisse,
SCM-Ereignisse oder eindeutige GitHub-Bezüge in den App-Snapshots. Doppelt
erkannte Repositories werden über die numerische GitHub-Repository-Id
zusammengeführt; einmal bekannte Repositories bleiben bekannt, auch wenn die
erkennende Quelle später wegfällt — die Quellenangaben auf der Seite sind
deshalb als historische Angaben zu lesen.

Die Aktualisierung erfolgt **bedarfsgesteuert**: Es gibt keinen Timer, der
Repositories unaufgefordert durchsucht. Ein Seitenaufruf stößt die
Synchronisation nur an, wenn noch kein verwertbarer Datenstand vorliegt oder
der letzte Stand älter als etwa eine Stunde ist; zusätzlich gibt es die
Schaltfläche **Jetzt aktualisieren**. Die eigentliche Befüllung läuft im
Hintergrund — die Seite zeigt währenddessen einen Fortschritt und aktualisiert
sich selbst. Der **Datenstand** ist auf der Seite erkennbar: Zeitpunkt der
letzten erfolgreichen Aktualisierung, der Stand der zugrunde liegenden
Issue-Daten, ein Hinweis bei veralteten Daten sowie ein Fehlerhinweis, wenn
der letzte Versuch fehlgeschlagen ist und ein älterer Stand angezeigt wird.
Alle Alters- und Zeitangaben gelten in **lokaler Serverzeit**, deren
Zeitzone auf der Seite genannt ist.

Beide Berechtigungsstufen dürfen die Statistikseiten lesen; es gibt keine
repositoryindividuelle Freigabe — jeder angemeldete Benutzer sieht alle
bekannten Repositories.

**Wichtige fachliche Einschränkung:** Der Backlog-Verlauf ist eine Näherung.
Er wird aus den Erstellungs- und Abschlusszeitpunkten der synchronisierten
Issues berechnet; **Wiedereröffnungen** (ein geschlossenes Issue wird erneut
geöffnet) können darin nicht exakt abgebildet werden — ein Issue, das
zwischenzeitlich geschlossen und später wiedereröffnet wurde, zählt in der
Rückschau so, als wäre es seit seiner Erstellung durchgehend offen gewesen
(bis zu seiner letzten Schließung). In Repositories mit häufigen
Wiedereröffnungen kann der historische Backlog dadurch zu hoch ausfallen.
Die Seite macht diese Näherung erkennbar.

Umfang der Statistik sind ausschließlich issuebezogene Auswertungen eines
einzelnen Repositories. Es gibt bewusst **keine** Pull-Request-Statistiken,
keine repositoryübergreifenden Auswertungen, keinen Export und keine
maschinelle Statistik-API — die Seite ist eine reine HTML-Ansicht für
angemeldete Benutzer.

### GitHub-App-Anbindungen (maschinelle Admin-API)

Zusätzlich zur Status-Anzeige kann der Server die Zugangsdaten extern in GitHub
registrierter GitHub Apps zentral aufbewahren. Pro Anbindung werden Name,
App-ID, Private Key und Webhook Secret entgegengenommen; die GitHub App selbst
wird weiterhin ausschließlich in GitHub registriert und installiert — der Server
legt oder verändert dort keine Objekte. Es gibt bewusst keine Server-Webseite
für diese Konfiguration: Die schlanke JSON-Admin-API unter
`/api/admin/github-apps` ist für den späteren Einrichtungs-Wizard der
Softwareschmiede gedacht und wird mit einem Relay-Token als Bearer-Token
aufgerufen.

Private Key und Webhook Secret werden nicht in der normalen Server-Datenbank
gespeichert und nicht wieder ausgegeben. Sie liegen AES-256-GCM-verschlüsselt in
einem separaten, zugriffsgeschützten SecretStorage. Die API zeigt lediglich an,
ob die Daten vollständig und mit dem aktuellen Master-Schlüssel lesbar vorliegen.
Mehrere Anbindungen — auch mehrfach mit derselben GitHub-App-ID — bleiben über
eine serverseitig vergebene eindeutige Id unterscheidbar. Serverintern kann der
Status-Server aus diesen Daten ein GitHub-App-JWT erzeugen und damit
Installations-Zugriffstoken bei GitHub beziehen.

Signaturvalidierte Webhooks der 13 logischen GitHub-Ereignistypen transformiert
der Server in das generische SCM-Ereignismodell und puffert sie als persistente
SCM-Arbeitsaufträge. Neben den drei klassischen Erstellungs-/Kommentarereignissen
gehören dazu Zuweisungen, Reviewer-Anforderungen, Schließ-/Wiedereröffnungsereignisse,
Dependabot-Alerts und handlungsbedürftige Workflow-Run-Abschlüsse. Die Pufferung ist
installationsbezogen dedupliziert und funktioniert auch ohne verbundene
Softwareschmiede-Instanz. Rohpayloads werden auf 256 KiB gekappt durable abgelegt;
der Hash bezieht sich auf die vollständige Originalzustellung.

Die versionierte HTTP-Pull-API `/api/scm/work-orders/v1` ermöglicht es einer
Softwareschmiede-Instanz mit gültigem Relay-Token, fällige Aufträge günstig
abzufragen, einen Auftrag atomar mit befristeter Lease zu reservieren, diese
Lease zu verlängern oder wieder freizugeben und nach der Verarbeitung
`Completed` oder `Failed` samt Diagnose zurückzumelden. Übertragen werden versionierte geteilte Verträge mit dem generischen SCM-
Ereignismodell; Version 2 enthält normalisierte Ereignisdaten und die gekappte
Rohpayload, aber keine GitHub-spezifischen serverseitigen Entitäten oder Geheimnisse.
Clients ohne `eventContractVersion=2` erhalten weiterhin nur die drei klassischen
Kombinationen.

Die Softwareschmiede enthält diesen Client inzwischen als ergänzenden
Hintergrunddienst: Bei aktivierter SCM-Ereignisüberwachung und konfigurierter
Remote-Übersicht ruft sie offene Aufträge im vorhandenen 60-Sekunden-Pollintervall
ab, reserviert sie atomar mit ihrer persistenten Instanz-ID und überführt die
generische Beobachtung in denselben lokalen Ereigniskern wie Pull-/Inbox-Ereignisse.
Aufgabenzuordnung, Trigger-Validierung, Verzögerungsdirektiven, Deduplizierung,
Zustellung und Outbox bleiben dadurch unverändert die einzige Verarbeitungspipeline.
Nicht klassisch verarbeitbare erweiterte oder künftige Ereignisarten gibt die App
deterministisch als nicht zuständig frei; sie sind Transportgrundlage späterer
Orchestrierung und erzeugen keine Fehler oder falschen Aufgaben.
Nicht zu einem lokalen aktiven Repository gehörende Aufträge gibt die Instanz wieder
frei; bei einem Absturz übernimmt der Lease-Ablauf des Servers.

### Automatische Updates (Stufe Administration)

Der Status-Server kann sich selbst aus den GitHub-Releases des
Softwareschmiede-Repositories aktualisieren (Bibliothek `msTools.Updater`).
Die Sektion **Updates** auf der Seite **Einstellungen** bündelt dafür:

- **Status-Übersicht**: Installierte Version (aus der Datei
  `release-metadata.json` des Pakets), aktueller **Zustand** als Status-Pill,
  **verfügbare Version**, **letzte Prüfung**, **letzter Fehler**, die
  **Installationssperre** sowie der Pfad des **Update-Protokolls**.
- **Kanal und Automatisierung**: Der **Release-Kanal** bestimmt, ob nur
  endgültige Releases („Stable") oder auch Vorabversionen („Pre-Release")
  berücksichtigt werden. Die **Automatisierung** steht auf „Aus" (nur
  manuelle Aktionen), „Nur prüfen" (verfügbare Updates im Prüfzeitfenster
  melden, nichts laden oder installieren) oder „Prüfen und installieren"
  (zusätzlich täglich zur eingestellten **Installationsuhrzeit**
  einspielen, voreingestellt 03:00).
- **Aktionen**: „Jetzt nach Update suchen" (Prüfung plus Download mit
  Integritätsprüfung), „Update jetzt installieren" — nur mit gesetzter
  **Downtime-Bestätigung**, weil der Server während der Installation neu
  startet — und „Update-Sperre zurücksetzen" (nur sichtbar, wenn ein
  abgebrochener Installationsversuch eine verwaiste Sperre hinterlassen
  hat). Die manuellen Aktionen laufen auch bei Automatisierung „Aus".

Beim Dateiaustausch bleiben das `data`-Verzeichnis (Benutzer, Tokens,
Einstellungen) und die `appsettings*.json`-Konfiguration unberührt — sie
werden vorher gesichert und danach restauriert.

## Beispiele

- Ein Zweitrechner soll die Status-Übersicht lesen dürfen: Die Administration
  legt auf der Seite **Benutzer** ein Konto mit der Stufe „Überwacher (nur
  lesen)" an und gibt die Zugangsdaten weiter. Der neue Benutzer meldet sich an
  und sieht die Übersicht — ohne Verwaltungslinks.
- Eine neue App-Instanz soll Snapshots an den Server liefern: Die Administration
  legt unter **Tokens** ein Token mit der Bezeichnung der Instanz an, kopiert
  den einmalig angezeigten Klartext und hinterlegt ihn in der App unter
  Einstellungen → Automatisierung → Remote-Übersicht.
- Ein Benutzer hat sein Passwort dreimal falsch eingegeben: Das Konto ist eine
  Stunde gesperrt — oder die Administration klickt in der Benutzerliste auf
  **Sperrung zurücksetzen** und der Benutzer kann sich sofort wieder anmelden.
- Der Server soll nachts aktuelle Vorabversionen einspielen: Die Administration
  stellt unter **Einstellungen → Updates** den Kanal „Pre-Release" und die
  Automatisierung „Prüfen und installieren" mit der Installationsuhrzeit 03:00
  ein — Updates werden im Prüfzeitfenster gesucht, geladen und täglich um
  03:00 installiert.

## Einschränkungen

- Es gibt keinen Passwort-Reset und keine Selbstregistrierung: Bei vergessenem
  Passwort kann die Administration das Konto nur löschen und neu anlegen;
  das eigene Passwort kann jeder Benutzer im Profil ändern.
- Der letzte aktive Administrator kann nicht deaktiviert, gelöscht oder
  herabgestuft werden.
- Der Klartext eines Relay-Tokens wird nur einmal angezeigt — geht er verloren,
  muss ein neues Token angelegt und das alte widerrufen werden.
- Private Keys und Webhook Secrets von GitHub-App-Anbindungen können aus
  Sicherheitsgründen nicht wieder angezeigt werden. Für eine vollständige
  Aktualisierung müssen sie erneut eingegeben werden; bei Verlust des
  SecretStorage-Master-Schlüssels sind gespeicherte Geheimnisse nicht
  wiederherstellbar und müssen neu erfasst werden.
- Das Farbschema lässt sich nur mit Benutzerkonto wählen; nicht angemeldete
  Besucher sehen die Seiten im Schema ihrer Systemeinstellung. Ein Wechsel
  wirkt erst beim nächsten Seitenaufruf — die Seite schaltet nicht im
  laufenden Bild um.
- Sind alle Administratoren ausgesperrt, gibt es keinen Wiederherstellungsweg in
  der Anwendung; der Server-Betreiber muss die gespeicherten Daten verwerfen und
  die Ersteinrichtung neu durchlaufen (siehe
  [Fehlerbehebung](troubleshooting.md)).
- Die automatische Update-Funktion setzt ein Server-Paket voraus, das eine
  `release-metadata.json` enthält — Pakete aus Releases vor Einführung dieser
  Pipeline-Erweiterung melden die installierte Version als „unbekannt", und
  die Update-Prüfung bleibt wirkungslos, bis einmal ein aktuelles Paket
  (manuell) installiert wurde.

## Reconciliation und Startabgleich

Verworfene oder während eines Serverausfalls verpasste Deliveries werden primär
über die GitHub-Wiederzustellung nicht quittierter Zustellungen nachgeholt. Ergänzend
prüft der periodische Installationsabgleich die Erstellungs- und Zustandsaktivität
der zugeordneten Repositories über die GitHub-App-API und zieht fehlende
SCM-Arbeitsaufträge checkpoint-gestützt sowie dedupliziert nach — einschließlich
später Issue-/PR-Zustandsübergänge, Dependabot-Schließungen und erst spät
fehlschlagender Workflow-Runs.

Die Softwareschmiede startet ihren Pull-Abgleich unmittelbar beim Anwendungsstart
und wiederholt ihn anschließend alle 60 Sekunden. Jeder Lauf nimmt den sichtbaren
Server-Puffer batchweise vollständig auf; bereits bekannte Ereignisse werden über
denselben EventKey dedupliziert, ohne eine zweite lokale Pipeline aufzubauen.
