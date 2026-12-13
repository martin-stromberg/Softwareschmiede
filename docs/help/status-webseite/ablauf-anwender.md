← [Zurück zur Übersicht](index.md)

# Status-Webseite — Ablauf für Anwender

## Voraussetzungen

- Die Adresse des Status-Servers ist bekannt (vom Betreiber).
- Für Anmeldungen nach der Ersteinrichtung: ein Benutzerkonto mit Benutzername
  und Passwort, das die Administration angelegt hat.

## Schritt-für-Schritt-Anleitung

### 1. Ersteinrichtung (einmalig, nur beim allerersten Aufruf)

1. Öffne die Adresse der Status-Webseite im Browser. Solange noch kein
   Benutzerkonto existiert, erscheint automatisch die Seite **Ersteinrichtung**.
2. Vergib einen **Benutzernamen** — erlaubt sind die Zeichen a–z, A–Z, 0–9
   sowie `-._@+` (keine Umlaute, keine Leerzeichen).
3. Vergib ein **Passwort** (mindestens 8 Zeichen) und wiederhole es im Feld
   **Passwort wiederholen**.
4. Klicke **Administratorkonto anlegen**. Du bist sofort angemeldet und landest
   auf der Status-Übersicht.

> **Hinweis:** Das so angelegte Konto erhält die Stufe **Administration** und
> ist der einzige Weg, ein erstes Konto zu erzeugen. Danach ist die
> Registrierung dauerhaft geschlossen — die Ersteinrichtung erscheint nie
> wieder.

### 2. Anmelden

1. Öffne die Adresse der Status-Webseite. Ohne bestehende Anmeldung erscheint
   die Seite **Anmeldung**.
2. Gib **Benutzername** und **Passwort** ein und klicke **Anmelden**.
3. Bei Erfolg öffnet sich die Status-Übersicht.

> **Hinweis:** Nach drei falschen Versuchen ist das Konto eine Stunde gesperrt.
> Entweder abwarten oder die Administration bitten, die Sperrung zurückzusetzen.

### 3. Eigenes Passwort ändern

1. Klicke in der Navigationszeile auf **Profil**.
2. Gib unter **Passwort ändern** das **Aktuelle Passwort** sowie zweimal das
   **Neue Passwort** (mindestens 8 Zeichen) ein.
3. Klicke **Passwort ändern** — die Bestätigung „Das Passwort wurde geändert."
   erscheint; die Anmeldung bleibt bestehen.

### 4. Farbschema einstellen

1. Klicke in der Navigationszeile auf **Profil**.
2. Wähle in der Karte **Farbschema** eine der drei Optionskarten:
   **Automatisch** (folgt der Hell-/Dunkel-Einstellung des Geräts,
   voreingestellt), **Hell** oder **Dunkel** — die aktive Karte ist markiert.
3. Klicke **Schema speichern** — die Bestätigung „Die Anzeigeeinstellung
   wurde gespeichert." erscheint; alle Seiten erscheinen ab dem nächsten
   Aufruf im gewählten Schema.

> **Hinweis:** Die Einstellung gilt nur für das eigene Konto und bleibt über
> Abmeldungen und Server-Neustarts erhalten. Die Status-Übersicht lädt sich
> ohnehin regelmäßig selbst neu — dort wirkt der Wechsel spätestens mit dem
> nächsten automatischen Refresh. Nicht angemeldete Seiten (z. B. die
> Anmeldung selbst) folgen immer der Systemeinstellung.

### 5. Benutzer verwalten (Stufe Administration)

1. Klicke in der Navigationszeile auf **Administration → Benutzer**.
2. **Anlegen:** Unten im Abschnitt **Benutzer anlegen** Benutzername, Passwort
   und Berechtigungsstufe wählen und **Benutzer anlegen** klicken. Die
   Zugangsdaten dem Benutzer mitteilen.
3. **Stufe ändern:** In der Zeile des Benutzers **Zu Überwacher herabstufen**
   bzw. **Zu Administration befördern** klicken.
4. **Deaktivieren / Aktivieren:** **Deaktivieren** sperrt das Konto sofort
   (bestehende Anmeldungen enden), **Aktivieren** gibt es wieder frei.
5. **Sperrung zurücksetzen:** Nur bei gesperrten Konten verfügbar — hebt die
   einstündige Sperre sofort auf.
6. **Löschen:** Auf **Löschen** klicken — es erscheint eine Bestätigungsseite
   mit dem Profil des Kontos; erst **Endgültig löschen** entfernt es
   unwiderruflich, **Abbrechen** führt zurück. Ist das Konto noch aktiv,
   bietet die Seite alternativ **Stattdessen deaktivieren** an — das Konto
   bleibt dann erhalten und kann später reaktiviert werden.

> **Hinweis:** Beim letzten aktiven Administrator sind Deaktivieren, Löschen
> und Herabstufen abgeblockt — das Konto ist mit „letzter Admin" markiert.

### 6. Relay-Token für eine App-Instanz anlegen (Stufe Administration)

1. Klicke in der Navigationszeile auf **Administration → Tokens**.
2. Gib im Abschnitt **Token anlegen** eine **Bezeichnung** ein (z. B. den Namen
   der App-Instanz), wähle als **Consumer-Art** für die bestehende App
   **Klassische Überwachung** und klicke **Token anlegen**. Die Art
   **Smarte Orchestrierung** ist für eine Instanz im produktiven smarten
   Verarbeitungsmodus vorgesehen und erzeugt einen serverseitig getrennten
   SCM-Auftragsstrom.
3. Der Klartext des Tokens wird **genau jetzt einmalig** in einem gelben Block
   angezeigt — sofort kopieren und in der App unter
   **Einstellungen → Automatisierung → Remote-Übersicht → Relay-Token**
   hinterlegen.

> **Hinweis:** Nach dem Verlassen der Seite ist der Klartext nicht mehr
> abrufbar. Ein Refresh zeigt stattdessen den Hinweis, dass die Anzeige bereits
> erfolgt ist.

### 7. Relay-Token widerrufen (Stufe Administration)

1. Klicke auf **Administration → Tokens** und in der Zeile des Tokens auf
   **Widerrufen**.
2. Die Bestätigungsseite zeigt die Metadaten des Tokens und die Folgen
   (verbundene Instanzen werden mit HTTP 401 abgewiesen). Setze den Haken im
   **Bestätigungsfeld** und klicke **Token unwiderruflich widerrufen** —
   oder **Abbrechen**. Ohne Haken erscheint eine Fehlermeldung und das Token
   bleibt gültig.
3. Das Token bleibt als „widerrufen" in der Liste sichtbar; App-Instanzen, die
   es weiterhin senden, werden abgelehnt.

### 8. Sitzungsdauer einstellen (Stufe Administration)

1. Klicke auf **Administration → Einstellungen**.
2. Trage unter **Sitzungsdauer** die Dauer der Anmeldesession in Minuten ein
   (erlaubt: 5–43200) und klicke **Speichern**.
3. Der neue Wert gilt ab der nächsten Ausstellung bzw. Verlängerung der
   Anmeldung — laufende Sitzungen werden bei ihrer nächsten Erneuerung
   angepasst.

### 9. Server-Updates verwalten (Stufe Administration)

Der Status-Server kann sich aus den GitHub-Releases selbst aktualisieren.

1. Klicke auf **Administration → Einstellungen** und scrolle zur Sektion
   **Updates**.
2. Die **Status-Übersicht** zeigt die installierte Version, den aktuellen
   Zustand als Status-Pill, die verfügbare Version, die letzte Prüfung, den
   letzten Fehler, die Installationssperre und den Pfad des
   Update-Protokolls.
3. Stelle unter **Kanal und Automatisierung** den **Release-Kanal** ein
   („Stable — nur endgültige Releases" oder „Pre-Release — inkl.
   Vorabversionen") und die **Automatisierung**: „Aus" (nur manuelle
   Aktionen), „Nur prüfen" (Updates melden, nichts installieren) oder
   „Prüfen und installieren" (täglich zur angegebenen Uhrzeit installieren).
4. Bei „Prüfen und installieren" trage zusätzlich die
   **Installationsuhrzeit** ein (voreingestellt 03:00).
5. Klicke **Update-Einstellungen speichern** — die Werte gelten sofort und
   bleiben über Server-Neustarts erhalten.
6. **Manuelle Prüfung:** „Jetzt nach Update suchen" prüft die Quelle und
   lädt ein gefundenes Paket samt Integritätsprüfung — die Status-Übersicht
   zeigt danach Zustand und verfügbare Version.
7. **Manuelle Installation:** Setze den Haken bei **Downtime bestätigen**
   und klicke **Update jetzt installieren**. Es erscheint die Seite
   „Update wird installiert" — nach typischerweise unter einer Minute ist
   der Server unter der gewohnten Adresse wieder erreichbar; eine erneute
   Anmeldung kann nötig sein.

> **Hinweis:** Die manuellen Aktionen laufen auch bei Automatisierung „Aus".
> Ist die Installationssperre verwaist, erscheint eine Warnkarte mit der
> Schaltfläche **Update-Sperre zurücksetzen**, mit der sich ein
> abgebrochener Installationsversuch bereinigen lässt.

> **Hinweis:** Steht bei „Installierte Version" der Wert „unbekannt",
> stammt das Server-Paket aus einem Release ohne `release-metadata.json` —
> die Update-Prüfung bleibt dann wirkungslos; einmal ein aktuelles Paket
> installieren (siehe [Fehlerbehebung](troubleshooting.md)).

### 10. Repository-Statistik aufrufen und aktualisieren

Die Issue-Statistik eines GitHub-Repositories erreichst du über einen
Statistik-Link im Repository-Kontext — es gibt keinen eigenen
Hauptnavigations-Eintrag:

1. Öffne die Status-Übersicht. Im **GitHub**-Bereich eines Repositories
   findest du den Link **Issue-Statistik**; im Abschnitt
   **Repository-Statistiken** weiter unten sind alle bekannten Repositories
   mit einem eigenen Statistik-Link gelistet. In der Aufgaben-Tabelle und im
   SCM-Ereignis-Feed erscheinen außerdem kleine **Statistik**-Links, soweit
   das betreffende Repository dort eindeutig erkannt ist.
2. Folge dem Link. Die Adresse enthält die numerische GitHub-Repository-Id
   (z. B. `/repositories/123456789/statistics`) und bleibt auch dann gültig,
   wenn das Repository auf GitHub umbenannt wird.
3. **Erste Befüllung:** Liegt noch kein Datenstand vor, startet der Server
   die Synchronisation im Hintergrund. Die Seite zeigt den Fortschritt
   (Schritt, verarbeitete Seiten und Issues, übersprungene Pull Requests)
   und lädt sich selbst regelmäßig neu — du musst nichts weiter tun und
   kannst die Seite auch zwischendurch verlassen; die Befüllung läuft auf
   dem Server weiter. Bei großen Repositories kann die erste Befüllung
   entsprechend dauern.
4. Nach Abschluss zeigt dieselbe Seite die fünf **Kennzahlen** (offene
   Issues, geschlossene Issues, durchschnittliche Bearbeitungszeit, Median
   der Bearbeitungszeit, Backlog-Trend) sowie die beiden Diagramme
   **Aufgabenentwicklung** (neue/geschlossene Issues und Backlog der
   letzten zwölf Monate; der laufende Monat ist als unvollständig
   gekennzeichnet) und **Altersstruktur offener Issues** (vier Altersklassen).
   Pull Requests werden in allen Werten nicht mitgezählt.
5. **Trend lesen:** Der Backlog-Trend vergleicht den heutigen Backlog mit
   dem Stand vor 30 Tagen und ist farblich **und** als Text unterscheidbar:
   „▲ Wachsend" (rot), „▼ Schrumpfend" (grün) oder „■ Stabil" (orange).
   Kleinere Schwankungen unterhalb der angezeigten Schwelle gelten als
   stabil. Liegen erst 7 bis 29 Tage Historie vor, ist die verkürzte
   Historie ausdrücklich gekennzeichnet; darunter steht statt eines Trends
   ein Hinweis.
6. **Datenstand prüfen:** Über den Kennzahlen steht der Zeitpunkt der letzten
   erfolgreichen Aktualisierung und der Stand der zugrunde liegenden
   Issue-Daten; die verwendete Zeitzone (lokale Serverzeit) ist auf der Seite
   genannt. Ein Hinweis meldet veraltete oder unvollständige Daten.
7. **Manuell aktualisieren:** Klicke **Jetzt aktualisieren**, um die Daten
   unabhängig vom automatischen Stundenrhythmus zu erneuern — die Seite
   wird neu geladen und zeigt anschließend Fortschritt oder Ergebnis. Läuft
   bereits eine Aktualisierung oder ist sie wegen einer GitHub-Drosselung
   vorübergehend gesperrt, ist die Schaltfläche deaktiviert und nennt den
   Grund bzw. den frühestmöglichen Zeitpunkt; ein erneuter Versuch vor
   diesem Zeitpunkt ist nicht möglich.
8. **Fehlerzustände einordnen:** Schlägt ein Versuch fehl, bleibt der letzte
   erfolgreiche Datenstand sichtbar und die Seite nennt den Fehlerzeitpunkt.
   Vorübergehende Fehler (Netzwerk, GitHub-Störung, Drosselung) wiederholt
   der Server automatisch — „Sie müssen nichts weiter veranlassen". Erst
   eine endgültig fehlgeschlagene Aktualisierung erfordert einen manuellen
   neuen Versuch über **Jetzt aktualisieren**.

> **Hinweis:** Der Backlog-Verlauf ist eine Näherung — **Wiedereröffnungen**
> können nicht exakt abgebildet werden. Ein Issue, das zwischenzeitlich
> geschlossen und später wiedereröffnet wurde, zählt in der Rückschau so,
> als wäre es seit seiner Erstellung durchgehend offen gewesen. Die Seite
> weist selbst auf diese Einschränkung hin.

> **Hinweis:** Ein erneuter Seitenaufruf innerhalb von etwa einer Stunde
> löst keine neue GitHub-Abfrage aus — die Statistik wird nur dann im
> Hintergrund aktualisiert, wenn der vorhandene Datenstand fehlt oder
> veraltet ist. Negative Backlog-Werte oder Sprünge direkt nach der
> Erstbefüllung zeigen an, dass historische Daten noch nicht vollständig
> synchronisiert sind; sie korrigieren sich mit den nächsten
> Aktualisierungen.

### 11. Abmelden

Klicke in der Kopfzeile rechts auf **Abmelden** — die Anmeldung endet und die
Anmeldeseite erscheint.

## Ergebnis

Nach der Anmeldung steht die Status-Übersicht (und die maschinelle Ansicht)
zur Verfügung — Inhalt abhängig von der Berechtigungsstufe: Überwacher lesen,
Administratoren verwalten zusätzlich Benutzer, Tokens, die Sitzungsdauer und
die Server-Updates. Alle Zustände bleiben über Server-Neustarts hinweg
erhalten.

## Barrierefreiheit

Die Seiten sind vollständig tastaturbedienbare HTML-Formulare ohne JavaScript:
Beschriftete Eingabefelder, Pflichtfeld- und Längenprüfung direkt im Browser,
Links und Schaltflächen sind per Tab erreichbar. Über die Einstellung
**Farbschema** im Profil lässt sich die Seite dauerhaft dunkel darstellen —
die Auswahlliste ist ebenfalls beschriftet und tastaturbedienbar.
