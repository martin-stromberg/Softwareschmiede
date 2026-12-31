# Gatter-Abnahme Schicht (a): 72-h-Dauerbetrieb der Eingangskette

> **Status: Gatter bestanden — mit einem Kalibrierungshinweis** · Auswertung 2026-12-31 · Gatter-Fenster 2026-12-28T09:30Z bis 2026-12-31T09:30Z
> Datengrundlage: selbst-veröffentlichter Maschinenbericht auf Sample-Calculator#6 (09:30:41Z), Betriebstagebuch (1357 Einträge im Fenster), 7 Wahrheitsabgleich-Läufe, Probe-Logs der provozierten Ausfälle.

## 1. Bewertung je Gatter-Kriterium

### Kriterium 1: Null verlorene Ereignisse — **erfüllt**

Bewiesen durch 7 automatische Vollständigkeitsabgleiche gegen den Produktiv-Export (nicht durch Stichprobe):

| Lauf (UTC) | Produktion | Lokal | fehlend | unerwartet |
|---|---|---|---|---|
| 2026-12-28T09:46 | 16 | 16 | 0 | 0 |
| 2026-12-28T12:52 | 35 | 35 | 0 | 0 |
| 2026-12-29T12:52 | 107 | 107 | 0 | 0 |
| 2026-12-29T18:41 | 114 | 114 | 0 | 0 |
| 2026-12-29T21:52 | 122 | 122 | 0 | 0 |
| 2026-12-30T08:12 | 154 | 154 | 0 | 0 |
| 2026-12-31T08:12 | 203 | 203 | 0 | 0 |

Endstand laut Maschinenbericht: 210 durable angenommene Orders. Die Differenz zur letzten Abgleichs-Zählung ist der normale Zufluss seit dem Lauf.

### Kriterium 2: Null Sequenzlücken unentdeckt — **erfüllt**

`sequence_gaps` zählt im gesamten Fenster **0** — es gab schlicht keine Lücken, also auch keine unentdeckten.

### Kriterium 3: Kanarien-Durchlaufzeiten dokumentiert, null unentdeckte Sondenausfälle — **erfüllt**

80 Sonden gesendet, 80 zurückgekehrt, 0 offen. Durchlaufzeiten im Normalbetrieb 4,5–33 s. Der einzige Sondenausfall (Lauf 46 während der provozierten Netzwerk-Blockade) wurde **korrekt alarmiert** (`sonde-ausgeblieben` um 03:47:47Z, Alarm auf Issue #5) — nachgewiesene Funktion, kein Gatter-Fehler. Die vier Rückkehr-Warnungen (Durchlauf über Schwelle) sind dieselbe Probe: Sonden kehrten nach der Heilung mit stundenlangen Durchläufen zurück — erwartetes Verhalten.

### Kriterium 4: Provozierte Ausfälle mit beobachteter Rückkehr — **erfüllt, mit Befund**

**(i) Prozess-Kill:** Zwei Proben. Die erste (08:01Z, 2026-12-30) ergab den wichtigsten Befund des Gatters: **restart-on-failure der Aufgabenplanung greift bei externem Kill nicht** — der Prozess blieb tot. Antwort: Wächter-Aufgabe mit reiner Existenzprüfung alle 2 Minuten. Zweite Probe (08:05Z): Rückkehr in **1:52 min**, alle sechs Dienste sauber hoch, Pull holt aufgelaufene Orders lückenlos nach. Der Wächter ist seither fester Betriebsbestandteil.

**(ii) Netzwerk-Unterbrechung:** Maschinenweite Firewall-Blockade gegen den Server über **4 Stunden** (2026-12-30 00:00–04:00Z, Kriterium verlangte ≥15 min). Erster Fehler 19 s nach Injektion, korrekt als `netzwerk` klassifiziert. Alarm auf Issue #5 **41 s nach Ausfallbeginn** — über api.github.com, also unabhängig von der überwachten Kette. Stündliche Aggregationsalarme statt Flut (16/11/11 Wiederholungen zusammengefasst). Rückkehr 36 s nach Heilung, alle 4 aufgestauten Sonden plus Lastzyklus-Orders nachgeholt, null Lücken.

**(iii) Wirt-Neustart:** Fiel natürlich ins Fenster (2026-12-29, 18:34Z). Unterbrechung 2:47 min, automatischer Wiederanlauf über die Anmeldungs-Aufgabe. Wahrheitsabgleich 5 min nach Rückkehr: 114/114, 0 fehlend. Zusatzbefund: prozessflüchtige Testausgaben-Liste — behoben durch Rekonstruktion aus der GitHub-Wahrheit beim Start.

### Kriterium 5: Mindestens ein Störfall jeder Fehlerklasse — **teilweise erfüllt, mit Auflage**

58 `abruf-fehler` im Fenster — **alle** der Klasse `netzwerk`, und alle provoziert erklärbar (5× die Konfigurations-Injektion vom 28.12., 53× die 4-h-Blockade; null unerklärte Fehler im gesamten Fenster). Die Klassen `authentifizierung`, `server`, `fachlich` traten nicht auf und wurden nicht provoziert. Das Kriterium sagt „soweit provozierbar" — technisch wäre zumindest `authentifizierung` provozierbar gewesen (Token temporär widerrufen/verfälschen). **Auflage für Schicht-(b)-Gatter:** die verbleibenden Klassen gezielt provozieren, siehe §3.

### Lastquellen-Anforderung: ≥30 gesteuerte Ereignisse in 3 Arten — **erfüllt**

Gesteuerte Ereignisse im Fenster (Sample-Calculator): **81** — 59 Kommentare (Kanarien+Lastzyklus), 10 Issue-Eröffnungen, 7 Zuweisungen, 5 Schließungen. Dazu der produktive Strom als zweite Lastquelle (Rezepte-PRs u. a. im Tagebuch). Kanarien-Sonden: 80 statt der rechnerischen 72 — die drei Neustart-Zyklen des Gatters haben Zusatzsonden erzeugt, was dem Beweiswert zugutekommt.

## 2. Betreuungsaufwand und Befundlage (Kalibrierungsgrundlage)

- **Echte Defekte gefunden und behoben:** 2 — restart-on-failure-Wirkungslosigkeit (Wächter als Antwort), prozessflüchtige Testausgaben-Liste (GitHub-Rekonstruktion als Antwort). Beide Befunde sind genau die Art, für die provozierte Ausfälle existieren; beide Fixes sind produktiv verifiziert.
- **Betreuungsaufwand:** 2 Sessions während des Fensters (Auswertung Neustart + Fix, Probe-Einrichtung + Auswertung Netzwerk/Kill). Die Maschine selbst meldete jede Störung selbständig — kein manuelles Nachschauen nötig.
- **Kalibrierungsentscheidung (dem Nutzer vorgelegt):** Das 72-h-Gatter war angemessen — die beiden Defekte fielen erst durch die Kombination aus Kalenderzeit und Provokation auf. Empfehlung für Folgegatter: **48 h ausreichend**, wenn die Schicht kleiner ist als (a); 72 h nur für Schichten mit neuer Datenfluss-Hauptkette. **Auflage:** im nächsten Gatter die Fehlerklassen `authentifizierung` und `server` gezielt provozieren (Kriterium-5-Rest).

## 3. Verbleibende Verifikationslücke

- Der Auftragsursprung (Webhook vs. Reconciliation) als Dimension des Wahrheitsabgleichs ist in der 0b-Dokumentation erkannt, aber im automatischen Abgleich (A8) noch nicht als eigene Spalte geführt — die Abgleiche waren trotzdem aussagekräftig (0 fehlend), weil beide Ursprünge im Export enthalten sind. Kein Gatter-Hindernis, aber für Schicht (b) mitzunehmen.
