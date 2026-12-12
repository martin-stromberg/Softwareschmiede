← [Zurück zur Übersicht](index.md)

# Status-Webseite — Fehlerbehebung

## „Benutzername oder Passwort ist falsch."

**Symptom:** Die Anmeldung schlägt fehl, obwohl die Zugangsdaten richtig
scheinen.

**Ursache:** Tippfehler im Benutzernamen oder Passwort — aus Sicherheitsgründen
zeigt die Seite nicht an, welches der beiden falsch war.

**Lösung:**

1. Eingaben sorgfältig wiederholen (Groß-/Kleinschreibung beachten).
2. Bei wiederholtem Fehlschlag nicht weiterprobieren — nach drei Versuchen
   wird das Konto eine Stunde gesperrt.
3. Passwort vergessen: Die Administration kann kein Passwort zurücksetzen —
   sie kann das Konto löschen und neu anlegen.

## „Das Konto ist gesperrt."

**Symptom:** Nach mehreren Fehlversuchen meldet die Anmeldung eine Sperrung.

**Ursache:** Nach drei fehlgeschlagenen Anmeldeversuchen sperrt das Konto
automatisch für eine Stunde.

**Lösung:**

1. Eine Stunde warten — die Sperrung endet automatisch.
2. Oder die Administration bitten, in der Benutzerliste auf **Sperrung
   zurücksetzen** zu klicken — dann ist die Anmeldung sofort wieder möglich.

## „Dieses Konto ist deaktiviert."

**Symptom:** Trotz richtiger Zugangsdaten erscheint die Meldung „Dieses Konto
ist deaktiviert." — oder eine bestehende Anmeldung endet plötzlich.

**Ursache:** Die Administration hat das Konto deaktiviert. Deaktivierung wirkt
sofort, auch auf bereits angemeldete Sitzungen.

**Lösung:** Die Administration bitten, das Konto auf der Seite **Benutzer**
wieder zu **aktivieren**. Danach ist die Anmeldung sofort wieder möglich.

## „Zugriff verweigert"

**Symptom:** Die Seite meldet „Zugriff verweigert — Deine Berechtigungsstufe
reicht für diesen Bereich nicht aus."

**Ursache:** Ein Verwaltungsbereich (Benutzer, Tokens, Einstellungen) wurde mit
der Stufe „Überwacher" aufgerufen — diese Stufe darf nur lesen.

**Lösung:** Zur Status-Übersicht zurückkehren. Wird Verwaltungszugriff benötigt,
die Administration bitten, die Stufe auf „Administration (Verwaltung)" zu
ändern — die neue Stufe gilt spätestens beim nächsten Seitenaufruf, ohne
erneute Anmeldung.

## „Formular abgelaufen"

**Symptom:** Beim Absenden eines Formulars erscheint die Seite „Formular
abgelaufen".

**Ursache:** Das Formular war zu lange geöffnet oder wurde aus einem veralteten
Browser-Tab abgesendet; die Eingaben wurden nicht übernommen.

**Lösung:** Die Seite neu laden und das Formular erneut absenden.

## „Der Klartext des Tokens wurde bereits angezeigt"

**Symptom:** Nach dem Anlegen eines Tokens erscheint beim erneuten Laden der
Seite nur ein Hinweis statt des Klartexts.

**Ursache:** Der Klartext eines Tokens wird aus Sicherheitsgründen genau einmal
angezeigt und nirgends gespeichert.

**Lösung:** Das Token ist angelegt und in der Liste sichtbar. Wurde der
Klartext nicht rechtzeitig kopiert, das Token **widerrufen** und ein neues
anlegen — den neuen Klartext sofort übernehmen.

## Die Seite ist kurzzeitig nicht erreichbar (Server-Update)

**Symptom:** Die Status-Webseite lädt nicht oder der Aufruf bricht ab; kurz
darauf ist sie wieder erreichbar und verlangt ggf. eine erneute Anmeldung.

**Ursache:** Die Administration oder die eingestellte Automatisierung hat
gerade ein Server-Update eingespielt — dafür wird der Server neu gestartet.
Laufende Relay-Verbindungen der App-Instanzen verbinden sich danach
selbstständig neu.

**Lösung:** Typischerweise unter einer Minute warten und die Seite neu
laden. Bleibt der Server dauerhaft unerreichbar, die Administration bzw. den
Server-Betreiber informieren (siehe
[Fehlerbehebung für Betreiber](troubleshooting.md)).

## Das Farbschema wechselt nicht wie erwartet

**Symptom:** Nach dem Speichern einer neuen Anzeige-Einstellung bleibt die
Seite zunächst im alten Farbschema — oder sie folgt weiter der
Systemeinstellung, obwohl Light bzw. Dark gewählt wurde.

**Ursache:** Das Farbschema wird beim Aufruf jeder Seite vom Server
festgelegt; eine bereits geöffnete Seite schaltet nicht im laufenden Bild
um. Steht die Einstellung auf „Automatisch", folgt die Darstellung
außerdem bewusst der Hell-/Dunkel-Einstellung des Geräts — sie ändert sich
nur, wenn sich diese Systemeinstellung ändert.

**Lösung:**

1. Die Seite einmal neu laden — ab dann gilt das gespeicherte Schema.
2. Soll die Seite unabhängig von der Geräteeinstellung hell bzw. dunkel
   bleiben, im Profil in der Karte **Farbschema** „Hell" oder „Dunkel"
   wählen statt „Automatisch".
3. Seiten ohne Anmeldung (z. B. die Anmeldung selbst) folgen immer der
   Systemeinstellung — dort gibt es keine manuelle Auswahl.

## „Die automatische Repository-Erkennung ist fehlgeschlagen"

**Symptom:** Über den GitHub-Bereichen erscheint der Abschnitt **GitHub
Repository-Erkennung** mit einer Fehlerkarte und einem Zeitpunkt.

**Ursache:** Der Server kann die Repositories des hinterlegten GitHub-Kontos
gerade nicht automatisch ermitteln — häufig eine unpassende Server-Einstellung
(z. B. ein nicht geeignetes Zugangstoken) oder eine vorübergehende
GitHub-Störung bzw. eine Anfragengrenze bei GitHub. Die ausdrücklich benannten
Repositories sind davon nicht betroffen und bleiben sichtbar.

**Lösung:**

1. Über **Erneut prüfen** die Seite aktualisieren — vorübergehende Störungen
   lösen sich oft von selbst.
2. Hinweise wie **„Die Erkennungsdaten sind veraltet"** bedeuten, dass ein
   älterer, noch verwertbarer Datenstand angezeigt wird — keine akute
   Handlungsbedarf seitens des Betrachters.
3. Bleibt die Fehlerkarte bestehen, die Administration bzw. den
   Server-Betreiber informieren — die Ursache liegt in der
   Server-Konfiguration und kann nur dort behoben werden (siehe
   [Fehlerbehebung für Betreiber](troubleshooting.md)).

## Die Statistikseite zeigt dauerhaft nur Fortschritt statt Kennzahlen

**Symptom:** Nach dem Aufruf der Statistik erscheint „Aktualisierung läuft"
oder „wartet auf Start" — auch nach wiederholtem Neuladen bleibt es beim
Fortschritt.

**Ursache:** Die erste Befüllung eines großen Repositories kann dauern und
läuft bewusst in budgetierten Etappen im Hintergrund — sie wird nach jeder
Etappe automatisch fortgesetzt, auch über einen Server-Neustart hinweg.
Solange die Zähler (verarbeitete Seiten/Issues) wachsen, ist das normal.

**Lösung:**

1. Wachsen die Zähler: einfach später erneut aufrufen — die Seite lädt sich
   während des Laufs selbst neu, es ist nichts weiter nötig.
2. Steht der Fortschritt über einen längeren Zeitraum unverändert still oder
   meldet die Seite einen Fehler mit altem Stand: die Administration bzw.
   den Server-Betreiber informieren (siehe
   [Fehlerbehebung für Betreiber](troubleshooting.md)).

## „Aktualisierung pausiert vorübergehend" / GitHub-Drosselung

**Symptom:** Die Statistikseite meldet, GitHub habe die Abfrage vorübergehend
gedrosselt, und nennt einen Zeitpunkt, ab dem ein neuer Versuch frühestens
möglich ist; die Schaltfläche **Jetzt aktualisieren** ist gesperrt.

**Ursache:** GitHub begrenzt die Anfragehäufigkeit. Der Server respektiert
den von GitHub vorgegebenen Zeitpunkt und startet vorher keinen einzigen
neuen Versuch — auch nicht über die manuelle Aktualisierung.

**Lösung:** Abwarten — die Aktualisierung wird ab dem genannten Zeitpunkt
automatisch fortgesetzt, ohne dass etwas zu veranlassen ist. Tritt die
Drosselung gehäuft auf, den Server-Betreiber informieren: Ein hinterlegtes
Zugangstoken oder eine GitHub-App-Installation hebt die engen anonymen
Grenzen deutlich an (siehe
[Fehlerbehebung für Betreiber](troubleshooting.md)).

## „Der Datenstand ist veraltet"

**Symptom:** Die Statistikseite zeigt die Kennzahlen, weist aber darauf hin,
dass der Datenstand veraltet ist und eine neue Aktualisierung empfohlen wird.

**Ursache:** Der letzte erfolgreiche Datenstand ist älter als etwa eine
Stunde. Die Aktualisierung wird zwar beim Seitenaufruf automatisch
angestoßen, läuft aber im Hintergrund — bis sie abgeschlossen ist, bleibt
der ältere, noch verwertbare Stand sichtbar.

**Lösung:** Kurz warten und die Seite neu laden — der Hinweis verschwindet
mit dem nächsten erfolgreichen Stand. Bleibt er über längere Zeit bestehen,
hängt meist eine Drosselung oder ein Fehler dahinter; die Seite nennt dann
den Grund bzw. den Wiederanlaufzeitpunkt.

## Ein privates Repository zeigt keinen Datenstand / einen dauerhaften Fehler

**Symptom:** Für ein privates Repository erscheinen keine Kennzahlen, und
die Seite meldet eine fehlgeschlagene Aktualisierung, die nicht automatisch
wiederholt wird.

**Ursache:** Dem Server fehlt ein ausreichender Zugang zum Repository — für
private Repositories reicht der anonyme Zugriff nicht. Authentifizierungs-
und Nicht-gefunden-Fehler wiederholt der Server bewusst nicht automatisch,
weil sie sich ohne einen neuen Zugang nicht von selbst lösen.

**Lösung:** Die Administration bzw. den Server-Betreiber informieren — nur
dort kann ein passendes Zugangstoken oder eine GitHub-App-Installation mit
Leserecht auf das Repository hinterlegt werden. Danach genügt ein Klick auf
**Jetzt aktualisieren**.

## Das Repository wurde umbenannt oder ist nicht erreichbar

**Symptom:** Die Statistikseite zeigt einen anderen Repository-Namen als
erwartet, oder sie meldet, dass das Repository nicht erreicht werden kann.

**Ursache:** Die Statistik ist an die numerische GitHub-Repository-Id
gebunden, nicht an den Namen — eine Umbenennung auf GitHub ändert weder die
Adresse noch die Daten; der neue Name wird nach dem nächsten erfolgreichen
Zugriff automatisch angezeigt. Wurde das Repository auf GitHub gelöscht oder
ist es für den Server nicht mehr erreichbar, bleibt der letzte Datenstand
sichtbar und die Seite meldet einen kontrollierten Fehler — die bereits
erhobenen Daten gehen dabei nicht verloren.

**Lösung:** Bei einer Umbenennung ist nichts zu tun — Lesezeichen und Links
bleiben gültig. Bei dauerhafter Nichterreichbarkeit die Administration bzw.
den Server-Betreiber informieren, falls der Fehler nicht erwartet war.

## Wann Hilfe nötig ist

- **Passwort vergessen:** Die Administration kann das Konto löschen und neu
  anlegen; ein Zurücksetzen des Passworts ist nicht möglich.
- **Konto gesperrt oder deaktiviert:** Nur die Administration kann freischalten
  bzw. aktivieren.
- **Kein Zugang mehr möglich (alle Administratoren betroffen):** Es gibt keinen
  Wiederherstellungsweg in der Anwendung — der Server-Betreiber muss die
  gespeicherten Daten verwerfen und die Ersteinrichtung neu durchlaufen (siehe
  [Fehlerbehebung für Betreiber](troubleshooting.md)).
