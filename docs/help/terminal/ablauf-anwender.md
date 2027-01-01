← [Zurück zur Übersicht](index.md)

# Terminal-Integration — Ablauf für Anwender

## Voraussetzungen

- Eine Aufgabe ist im Status **Neu** oder **Gestartet** (Repository geklont, Branch angelegt).
- Ein KI-Plugin ist in den Einstellungen oder als Projekt-Standard konfiguriert.

## Schritt-für-Schritt-Anleitung

### 1. KI-Plugin auswählen (falls nicht als Standard gespeichert)

In der Aufgabendetailansicht im Ribbon-Menü das gewünschte KI-Plugin auswählen. Falls das Plugin als Projekt-Standard gespeichert ist, wird es automatisch verwendet.

### 2. CLI starten

Button **Starten** im Ribbon klicken. Die Softwareschmiede:

- Prüft vorab die Voraussetzungen (Terminal-Unterstützung des Systems, Auffindbarkeit und Erreichbarkeit des CLI-Programms).
- Startet das CLI-Programm des Plugins direkt im Aufgabenverzeichnis über die Pseudo Console API — oder über das Fallback-Backend, wenn kein Pseudo-Terminal verfügbar ist.
- Initialisiert das Terminal-Rendering mit der aktuellen Fenster-Größe.
- Wechselt den Aufgabenstatus auf **Gestartet**.

> **Hinweis:** Das Terminal wird unmittelbar angezeigt. Output erscheint in Echtzeit, während das CLI läuft.

> **Eingeschränkter Modus:** Läuft die CLI ohne echtes Pseudo-Terminal (z. B. auf einem zu alten Windows-Build oder weil das Plugin keine Terminal-Unterstützung deklariert), zeigt die Statuszeile den Hinweis **„ (eingeschränkter Modus – kein Pseudo-Terminal)"** — z. B. „Gestartet (eingeschränkter Modus – kein Pseudo-Terminal)". Die CLI läuft weiter und bleibt bedienbar, einige Funktionen (z. B. Terminal-Größenanpassung oder vollbildartige Darstellungen) können jedoch eingeschränkt sein. Details zum Grund stehen als „[Terminal-Diagnose]"-Eintrag im Aufgabenprotokoll. CLIs, die zwingend ein Pseudo-Terminal benötigen, starten in diesem Fall nicht — stattdessen erscheint eine verständliche Fehlermeldung.

### 3. Mit dem CLI arbeiten

Das Terminal im Fenster verhält sich wie ein normales Befehlsfenster mit vollständiger Farbunterstützung. Eingaben werden direkt an das laufende Programm weitergeleitet.

Unterstützte Eingaben:
- Normale Zeichen und Ziffern
- Pfeiltasten (auf/ab/links/rechts) für Zeilen-Navigation
- Funktionstasten F1–F12
- Ctrl+C zum Abbrechen
- Enter zum Ausführen
- Backspace und Delete zum Löschen
- **Ctrl+V zum Einfügen aus der Zwischenablage** — auch längerer mehrzeiliger Text wird vollständig und zeilenweise eingefügt
- **Ctrl+Shift+C zum Kopieren einer Auswahl** — markierter Terminaltext wird in die Zwischenablage kopiert

Die Ansicht passt sich automatisch bei Größenänderungen an; das Terminal wird neu dimensioniert.

> **Hinweis zur Zwischenablage-Einfügung:** Wenn Sie `Ctrl+V` drücken, wird der gesamte Text aus der Windows-Zwischenablage eingefügt. Auch lange mehrzeilige Inhalte wie Stacktraces, Pfade, Klammern, generische Typnamen und Sonderzeichen bleiben erhalten. Multi-line-Text wird automatisch normalisiert: Alle Zeilenumbrüche (`\n`, `\r\n`, `\r`) werden als `\r` (Carriage Return) eingefügt, was dem Windows-CLI-Standard entspricht.

### 3.1. Lange Ausgaben lesen

Wenn die CLI mehr Text ausgibt, als im sichtbaren Terminalbereich Platz hat, erscheint eine vertikale Scrollbar. Ältere Ausgabezeilen bleiben im Verlauf erreichbar und können per Scrollbar, Mausrad, Page Up/Page Down sowie zeilenweisem Scrollen gelesen werden.

Die CLI-Ansicht folgt neuen Ausgaben automatisch, solange Sie am Ende des Verlaufs stehen. Wenn Sie manuell nach oben scrollen, bleibt diese Leseposition stabil und wird durch neue Ausgabe nicht sofort ans Ende zurückgesetzt. Sobald Sie wieder bis ans Ende scrollen, folgt die Ansicht neuen Ausgaben wieder automatisch.

Der Verlauf umfasst bis zu 1000 Scrollback-Zeilen zusätzlich zum aktuell sichtbaren Terminalbereich. Ältere Zeilen werden verworfen, wenn diese Grenze überschritten wird. Klicks in die Terminalfläche setzen den Fokus weiterhin auf das Terminal, sodass Tastatureingaben und `Ctrl+V` auch nach dem Scrollen direkt an die CLI gehen.

> **Vollbild-Programme:** Wenn die CLI eine Vollbild-Ansicht nutzt (z. B. interaktive Auswahllisten oder Texteditoren), wird sie auf den eigenen Bildschirmbereich der CLI umgeschaltet. In diesem Modus ist der Verlauf bewusst nicht scrollbar — die Anzeige folgt dem Programm; beim Verlassen der Vollbild-Ansicht kehrt das normale Scroll-Verhalten zurück.

### 3.2. Terminaltext auswählen und kopieren

Ziehen Sie mit gedrückter linker Maustaste über den gewünschten Text, um eine Auswahl zu markieren. Mit **Shift+Pfeiltasten** lässt sich die Auswahl zellweise erweitern; **Shift+Home** und **Shift+End** erweitern sie bis zum Anfang beziehungsweise Ende der Zeile. Über **Ctrl+Shift+C** oder den Kontextmenüeintrag **Kopieren** wird die Auswahl in die Windows-Zwischenablage übernommen. Bei mehrzeiliger Auswahl bleiben Leerzeilen und Leerzeichen innerhalb des Textes erhalten; Leerzeichen am rechten Rand der Terminalzeilen werden nicht mitkopiert.

**Ctrl+C** bleibt der CLI vorbehalten und kann dort weiterhin ein laufendes Kommando abbrechen. **Ctrl+Shift+C** ohne aktive Auswahl ändert die Zwischenablage nicht und wird nicht an die CLI gesendet.

Eine Auswahl soll normale neue Ausgabe überstehen und am ausgewählten Inhalt verankert bleiben, wenn der Verlauf weiterscrollt. Der Erhalt nach Scrollback-Verschiebung ist derzeit noch Gegenstand einer offenen Korrektur; bei einer solchen Verschiebung kann die Auswahl daher verloren gehen. E2E-Nachweise für Live-Terminal und Replay sind ebenfalls noch offen.

### 4. CLI beenden

Das CLI beendet sich entweder selbst (nach Abschluss einer Sitzung) oder kann über **Beenden** im Ribbon manuell beendet werden. Nach dem Beenden bleibt der letzte Zustand sichtbar. Der Button **Starten** wird wieder aktiv.

## Ergebnis

Das CLI hat seine Arbeit verrichtet und wird beendet. Der Anwender kann anschließend mit **Aufgabe abschließen** den Status auf **Beendet** setzen oder das CLI erneut starten.

## Besonderheiten

- **Volle Farbe:** Das Terminal unterstützt ANSI 3-bit-, 8-bit- und 24-bit-Farben. Farbige CLI-Ausgaben werden korrekt dargestellt.
- **Scrollbare Ausgabe:** Lange CLI-Ausgaben sind über vertikale Scrollbar, Mausrad und Page-Scroll erreichbar.
- **Scroll-History:** Bis zu 1000 Scrollback-Zeilen bleiben im Speicher. Ältere Zeilen werden verworfen.
- **Auto-Follow:** Neue Ausgabe bleibt sichtbar, solange Sie am Ende stehen; manuelles Hochscrollen wird respektiert.
- **Tastatur-Direktweitergabe:** Tastatureingaben werden nicht gepuffert, sondern unmittelbar an den Prozess weitergeleitet.

## Parallele Ausführung mehrerer CLIs

Die Softwareschmiede unterstützt die parallele Ausführung mehrerer CLI-Prozesse:

1. **CLI startet und läuft weiter:** Das CLI läuft unabhängig davon weiter, ob Sie seine Aufgabenseite gerade anzeigen oder zu einer anderen Aufgabe navigieren.
2. **Navigation zwischen Aufgaben:** Wenn Sie während eines laufenden CLIs zu einer anderen Aufgabe wechseln, wird dessen Terminal nicht mehr angezeigt, **das CLI läuft aber im Hintergrund weiter** und produziert Ausgabe.
3. **Rückkehr zur Aufgabe:** Wenn Sie zur ursprünglichen Aufgabe zurückkehren, sehen Sie:
   - Die komplette Ausgabe-Historie seit Start (keine Lücke)
   - Den aktuellen Zustand des Terminals mit allen neuesten Ausgaben

> **Hinweis:** Dies ermöglicht Ihnen, mehrere lange laufende CLI-Prozesse parallel zu starten und zwischen ihnen zu navigieren, ohne dass eine Blockade entsteht. Jedes CLI läuft eigenständig weiter und puffert seine Ausgabe unabhängig von der UI-Anzeige.

## CLI-Aufzeichnung exportieren und im Konsolentestfenster wiedergeben

Zur Analyse von Darstellungsfehlern in der Terminal-Ausgabe zeichnet die Softwareschmiede die Ausgabe jeder CLI-Sitzung automatisch mit. Diese Aufzeichnung können Sie exportieren und im Konsolentestfenster Schritt für Schritt bzw. zeitversetzt erneut abspielen.

### 1. Aufzeichnung exportieren

1. Öffnen Sie die Aufgabendetailansicht einer Aufgabe, deren CLI bereits gelaufen ist oder läuft.
2. Klicken Sie in der Ribbon-Gruppe **CLI** auf **Aufzeichnung exportieren**.
3. Wählen Sie im Speichern-Dialog einen Zielpfad mit der Endung `.clireplay` und bestätigen Sie.

> **Hinweis:** Sehen Sie stattdessen die Meldung „Für diese Aufgabe liegt noch keine Aufzeichnung vor", wurde für diese Aufgabe noch keine CLI-Sitzung gestartet — die Aufzeichnung läuft erst während einer Ausführung automatisch mit. Der Button **Rohausgabe exportieren** daneben erzeugt weiterhin die zeilenbasierte `.raw`-Textdatei.

### 2. Konsolentestfenster öffnen

1. Öffnen Sie die **Einstellungen**.
2. Klicken Sie auf der Registerkarte **Allgemein** im Abschnitt **Diagnose** auf **Konsolentestfenster öffnen**.
3. Das Fenster „Konsolentest" öffnet sich als eigenes Fenster — die Hauptanwendung bleibt parallel bedienbar.

### 3. Aufzeichnung laden und abspielen

1. Klicken Sie im Konsolentestfenster auf **Aufzeichnung öffnen…** und wählen Sie die exportierte `.clireplay`-Datei.
2. Links erscheint die Terminal-Ausgabe, rechts die Liste aller aufgezeichneten Ausgabe-Blöcke mit Position, Zeitpunkt und Quelltext (Steuerzeichen sind sichtbar gemacht, z. B. `␛` für Escape-Sequenzen).
3. Klicken Sie auf **Abspielen** — die Aufzeichnung wird in echtem Zeittempo wiedergegeben, genau wie sie damals am Bildschirm erschien.

### 4. Wiedergabe steuern

- **Pausieren/Fortsetzen** hält die Wiedergabe an und setzt sie an derselben Stelle fort.
- **Schritt vor** wendet den nächsten Ausgabe-Block einzeln an — ohne Wartezeit, unabhängig von Zeitstempel und Zeitraffer-Schwelle.
- **Schritt zurück** stellt den Bildschirmzustand vor dem zuletzt angewendeten Block wieder her — die Anzeige wird aus den verbleibenden Blöcken exakt neu aufgebaut, sodass auch Wirkungen von Steuersequenzen (Farben, Löschungen) korrekt zurückgenommen werden.
- **Neu starten** bricht den laufenden Durchlauf ab und spielt sofort wieder von vorn. Im Schrittmodus (Position > 0 ohne laufende Wiedergabe) ist **Neu starten** ebenfalls aktiv und springt direkt zum Anfang zurück.
- **Zeitraffer-Schwelle (s)** legt fest, wie lange die Wiedergabe bei längeren Ausgabe-Pausen maximal wartet: Steht dort z. B. `1`, werden Denkpausen der CLI auf eine Sekunde verkürzt; `0` spielt so schnell wie möglich ab. Der Wert kann jederzeit geändert werden.

> **Hinweis Schrittmodus:** **Schritt vor** und **Schritt zurück** funktionieren auch ohne gestartete Wiedergabe (ab Position 0), im pausierten Zustand und nach einem beendeten Durchlauf — nur während eine Wiedergabe unpausiert läuft, sind beide Buttons deaktiviert. Nach jedem Schritt zeigt die Statuszeile die Aktion („Einzelschritt — Chunk n/y angewendet." bzw. „Schritt zurück — Chunk n/y zurückgenommen."), und in der rechten Liste bleibt die Zeile mit der „#"-Nummer des zuletzt angewendeten Blocks markiert. Ein anschließendes **Abspielen** oder **Fortsetzen** läuft ab der erreichten Schrittposition weiter; ein zurückgenommener Block wird dabei regulär erneut wiedergegeben.

> **Hinweis:** Zeigt das Fenster das Band „Aufzeichnung unvollständig", wurde das Speicher-Limit der Aufzeichnung erreicht — die Wiedergabe endet dann vor dem tatsächlichen Ende der Sitzung.

### Ergebnis

Die Terminal-Ausgabe wird exakt so wiedergegeben, wie sie ursprünglich gerendert wurde. Der gerade wiedergegebene Block ist in der rechten Liste markiert, sodass Sie für jede sichtbare Ausgabe den zugehörigen Quelltext nachvollziehen können — etwa um festzustellen, an welcher Stelle Zeichen ausgelassen oder doppelt erscheinen.

## Mit einer KI im ACP-Modus arbeiten (strukturierte Sitzungsansicht)

Wenn für das KI-Plugin der Session-Modus „ACP" eingestellt ist (derzeit möglich bei Devin), erscheint statt des Terminalfensters eine strukturierte Sitzungsansicht.

### 1. Session-Modus wählen

1. Öffnen Sie die **Einstellungen** und wechseln Sie zu **Plugins**.
2. Wählen Sie das KI-Plugin (z. B. **Devin CLI**).
3. Stellen Sie das Feld **Session-Modus** auf **ACP** und speichern Sie.

> **Hinweis:** Die Auswahl gilt erst ab dem nächsten Start der KI. Eine bereits laufende Sitzung behält ihren bisherigen Modus. „Konsole" ist die Voreinstellung und jederzeit wieder wählbar.

### 2. Aufgabe starten und Verlauf lesen

1. Starten Sie die Aufgabe wie gewohnt — der Start, die Fortsetzung und der Abschluss funktionieren genauso wie im Konsolen-Modus. Die Fortsetzung greift auch nach einem Neustart der Anwendung: Die Anwendung merkt sich die ACP-Session-Kennung pro Aufgabe und setzt die Sitzung beim Agenten automatisch fort; ist sie dort nicht mehr verfügbar, beginnt einfach eine neue Sitzung.
2. In der Aufgabenansicht sehen Sie den Verlauf als kompakte, mit Symbolen eingeleitete Zeilen: Antworten der KI mit Sprechblase (💬), ihre Denkspur mit Denkblase (💭, kursiv), Ihre eigenen Nachrichten mit eigener Sprechblase (🗨) sowie Werkzeugaufrufe als einzelne Zeile mit Werkzeugsymbol (🛠), dem ausgeführten Befehl und einem Statuszeichen — ⟳ läuft, ✓ abgeschlossen, ✗ fehlgeschlagen, ⊘ abgebrochen. Pläne erscheinen als nummerierte Schrittliste.
3. Zur zeitlichen Orientierung erscheinen dezente Zeitmarken als schmale Trennzeilen im Verlauf: höchstens eine pro Minute, jeweils vor der ersten neuen Ausgabe dieser Minute. Am Verlaufsbeginn und nach einem Datumswechsel sehen Sie Datum und Uhrzeit, danach nur die Uhrzeit. Mehrere schnelle Ausgaben innerhalb derselben Minute erzeugen keine weitere Marke; ein laufender Werkzeugaufruf bleibt eine einzige Zeile und rückt bei einer Statusmeldung ans jeweils aktuelle Ende des Verlaufs.
4. Neue Einträge erscheinen automatisch am Ende; solange Sie ganz unten lesen, folgt die Ansicht automatisch. Scrollen Sie nach oben, bleibt Ihre Leseposition erhalten. Beim erneuten Öffnen oder erneuten Anhängen einer laufenden Sitzung stehen dieselben Zeitmarken wieder an denselben Stellen — sie werden aus den ursprünglichen Ereigniszeitpunkten rekonstruiert, nicht erst beim Öffnen erfunden.
5. Die Verlaufstexte können Sie wie normalen Text markieren und kopieren — ziehen Sie dazu mit der Maus über den gewünschten Bereich oder nutzen Sie die Tastaturauswahl im Textfeld.
6. Solange die KI einen Auftrag aktiv verarbeitet, zeigt eine kleine animierte Fortschrittsanzeige mit dem Hinweis **„Agent arbeitet …"** oberhalb des Eingabefelds an, dass noch eine Verarbeitung läuft. Wartet die KI dagegen auf eine Berechtigung oder ist der Turn abgeschlossen, verschwindet die Anzeige wieder.

### 3. Berechtigungsanfragen beantworten

1. Fragt die KI nach einer Erlaubnis, erscheint unter dem Verlauf die Karte **Berechtigungsanfrage** mit den angebotenen Antwortmöglichkeiten.
2. Klicken Sie die passende Schaltfläche — die Karte schließt sich und die KI arbeitet weiter.
3. Geht beim Senden der Antwort etwas schief, bleibt die Karte geöffnet und Sie können es erneut versuchen.

> **Hinweis:** Beantworten Sie Anfragen zeitnah — die KI wartet in dieser Zeit. Endet der zugehörige Antwortschritt oder die Sitzung, werden noch offene Anfragen als veraltet verworfen.

### 4. Eigene Nachrichten senden

1. Schreiben Sie Ihre Nachricht in das Eingabefeld am unteren Rand.
2. Klicken Sie auf **Senden** oder drücken Sie **Strg+Enter**. Ihre Nachricht erscheint sofort als eigene Zeile im Verlauf. Lange oder mehrzeilige Nachrichten werden zunächst zugeklappt als einzeilige Vorschau gezeigt — über den kleinen Aufklapp-Schalter davor blenden Sie den vollständigen Text ein und wieder aus.
3. **Enter** allein fügt weiterhin einen Zeilenumbruch ein — für mehrzeilige Nachrichten ist also kein Umweg nötig.
4. Konnte die Nachricht nicht zugestellt werden, bleibt Ihr Text im Eingabefeld erhalten und eine Meldung nennt den Grund.

### 5. Sitzungsverlauf sichern (ACP-Transkript)

1. Klicken Sie in der Ribbon-Gruppe **CLI** auf **ACP-Transkript**.
2. Wählen Sie einen Zielpfad — die Datei erhält die Endung `.acptranscript`.

> **Hinweis:** Der Mitschnitt liegt nur im Arbeitsspeicher und steht ausschließlich bis zum Ende der laufenden Anwendung zur Verfügung. Sichern Sie wichtige Verläufe daher rechtzeitig — nach einem Neustart der Anwendung ist der Export nicht mehr möglich.

## Ergebnis

Sie verfolgen die Arbeit der KI als übersichtlichen Chat-Verlauf mit klar erkennbaren Werkzeugaufrufen und Plänen, beantworten Rückfragen per Klick und können den vollständigen Sitzungsverlauf als Datei archivieren.
