# Aufgaben & KI-Entwicklungsprozess — Ablauf für Anwender

## Voraussetzungen

- Ein Projekt mit mindestens einem aktiven Git-Repository ist vorhanden.
- Ein KI-Plugin (z.B. Claude CLI) und ein SCM-Plugin (z.B. GitHub) sind konfiguriert.
- Die Softwareschmiede läuft als WPF-Desktopanwendung unter Windows 11.

## Schritt-für-Schritt-Anleitung

### 0. Schneller Zugriff auf aktive Aufgaben über die Seitenleiste

In der linken Navigationsseitenleiste findest du eine Sektion „Aktive Aufgaben", die alle derzeit aktiven Aufgaben (Status: Gestartet oder Wartend) ohne Mengenlimit anzeigt — es kann also keine Aufgabe durch eine Obergrenze aus der Liste verschwinden. Bei eingeklappter Seitenleiste (schmale Leiste nur mit Symbolen) ist die Aufgabenliste ausgeblendet. Jede Aufgabe wird als kompakte, gerahmte Kachel mit drei Zeilen dargestellt: Titel, Repository-Name (bei Aufgaben ohne Repository der Projektname) und eine Symbolzeile. Am Zeilenanfang steht bei bekannter Auftragsart ein Badge mit dem Auftragsart-Symbol — `✋` Manuell, `📣` Anweisung, `🔀` Pull Request, `⚠` Alert, `🔍` Issue-Aufbereitung; Aufgaben ohne bestimmbare Auftragsart zeigen kein Badge. Dahinter folgen SCM-Symbol, KI-Symbol, Statussymbol und To-do-Button; reicht die Zeilenbreite nicht aus, bricht der To-do-Button in eine zweite Zeile um, statt abgeschnitten zu werden. Fahre mit der Maus über ein Element, um den Klartext als Tooltip zu sehen (z. B. „Auftragsart: Manuell", „SCM: GitHub", „KI: Claude CLI"). Das Statussymbol zeigt den aktuellen KI-Ausführungsstatus:

- `⏸` — Die Aufgabe ist pausiert (der Tooltip zeigt den Countdown „⏸ Pausiert (noch hh:mm:ss)"); die Kachel ist abgeblendet
- `⏳` — Ein zeitgesteuerter Prompt ist geplant
- `▶` — Die KI arbeitet gerade an der Aufgabe
- `⏸` — Die laufende CLI wartet auf Eingabe oder die Aufgabe hat ein Rate-Limit erreicht
- `✓` — Keine aktive Ausführung erkannt

Zusätzlich zeigt jede aktive Aufgabe ein anklickbares Todo-Label, z. B. `0 Todos`, `1 Todo` oder `3 Todos`. Die Zahl umfasst nur noch offene Todos der jeweiligen Aufgabe; bereits erledigte Todos werden nicht mitgezählt. Ein Klick auf das Todo-Label öffnet den Dialog **Offene Todos** für genau diese Aufgabe — ohne die Aufgabe selbst zu öffnen.

Im Dialog siehst du die offenen Todos mit Beschreibung und Erstellungsdatum. Der Dialog ist rein lesend: Du kannst dort keine Todos erstellen, abhaken, bearbeiten oder löschen. Wenn keine offenen Todos vorhanden sind, bleibt das Label trotzdem sichtbar und der Dialog zeigt den Leerzustand `Keine offenen Todos.`.

**Darstellung umschalten:** Direkt unter der Überschrift „Aktive Aufgaben" findest du vier Umschalt-Buttons — **Datum**, **Repository**, **KI** und **Art**. **Datum** zeigt die flache Liste nach letzter fachlicher Chat-Aktivität sortiert — gemeint ist der Zeitpunkt des zuletzt über die Anwendung an die Agentensitzung übergebenen Prompts (direkte Eingaben im Konsolen-Terminal zählen nicht; Aufgaben ohne bisherige Aktivität stehen nach ihrem Erstellungszeitpunkt); **Repository** gruppiert die Kacheln alphabetisch nach Repository (Aufgaben ohne Repository landen in der Gruppe „Ohne Repository"); **KI** gruppiert nach der aktiven bzw. zuletzt verwendeten KI (ohne bekannte KI: „Nicht ausgeführt"); **Art** gruppiert nach der Auftragsart in fester Reihenfolge (ohne bestimmbare Art: „Ohne Auftragsart"). Deine Auswahl wird gespeichert und beim nächsten Programmstart wiederhergestellt — das Dashboard hat seine eigene, unabhängige Einstellung.

**Gruppen auf-/zuklappen:** In den Modi **Repository**, **KI** und **Art** kannst du jede Gruppe einzeln über den Auf-/Zuklapp-Schalter im Gruppenkopf ein- und ausklappen. Der Kopf zeigt immer den Gruppennamen und in Klammern die Anzahl der enthaltenen Aufgaben, z. B. „Ohne Repository (3)" — so erkennst du auch bei zugeklappter Gruppe, wenn neue Aufgaben dazukommen. Deine Einstellung wird je Gruppe und Modus gespeichert: Sie bleibt beim Wechsel der Darstellung, beim Aktualisieren der Liste und nach einem Neustart erhalten, wobei sich Seitenleiste und Dashboard ihre Einstellung jeweils getrennt merken. Im Modus **Datum** gibt es keine Gruppenköpfe.

**Aufgabe öffnen:** Klicke einfach auf die Kachel, um direkt zur Aufgabendetailansicht zu navigieren. Die Seitenleisten-Sektion wird verborgen wenn du das Dashboard aufrufst — dort siehst du stattdessen die vollständige, scrollbare Liste mit denselben Modus-Buttons neben der Überschrift.

> **Hinweis:** In den gruppierten Ansichten ist die Reihenfolge priorisiert: In jeder Gruppe stehen zuerst Aufgaben mit laufender KI-Ausführung, dann Aufgaben mit noch zu klärenden SCM-Ereignissen, dann der Rest — innerhalb einer Stufe jeweils nach letzter fachlicher Chat-Aktivität. Im flachen Modus **Datum** zählt dagegen allein die Aktivitätszeit: Eine Aufgabe bleibt stabil an ihrer Position, egal ob ihr Status zwischen „läuft" und „wartet" wechselt oder ihr CLI-Prozess endet — erst ein neuer fachlicher Prompt rückt sie wieder nach vorn. Nur bei exakt gleichem Aktivitätszeitpunkt entscheidet die Prioritätsstufe. Änderungen an gespeicherten Laufdaten werden zeitnah übernommen; zusätzlich wird die Liste regelmäßig aktualisiert.

### 0. Navigation zwischen Projekt und Aufgabe

Die Aufgabendetailansicht ist vollständig vom Projekt getrennt dargestellt:

**Aufgabe öffnen:**
1. Öffne ein Projekt über die Projektliste.
2. In der Projektdetailansicht siehst du die Aufgabenliste.
3. Doppelklick auf eine Aufgabe öffnet die Aufgabendetailansicht als vollständige View.
4. Die Projektdetailansicht wird ausgeblendet.

**Zurück zur Projektansicht:**
1. Klicke im Ribbon der Aufgabendetailansicht (Gruppe „Navigation") auf **Zurück**.
2. Du kehst zur Projektdetailansicht zurück.
3. Alle deine Änderungen an der Aufgabe bleiben erhalten.

> **Hinweis:** Die Navigation erfolgt fensterumfassend — du siehst entweder die Projektdetailansicht oder die Aufgabendetailansicht, nicht beide gleichzeitig.

### 1. Neue Aufgabe anlegen

Navigiere über die Seitenleiste zu **Projekte**, öffne das gewünschte Projekt. Im Ribbon der Projektdetailansicht (Gruppe „Aufgaben") klickst du auf **Neue Aufgabe**:

1. Die Aufgabendetailansicht öffnet sich sofort in der **Info-Ansicht** mit bearbeitbaren Stammdaten.
2. Gib einen **Titel** ein (Pflichtfeld).
3. Optional: Füge eine **Anforderungsbeschreibung** hinzu.
4. Klicke im Ribbon (Gruppe „Aufgabe") auf **Speichern**.

Die Aufgabe wird in der Datenbank gespeichert, bleibt aber im Status **Neu**.
Die Titelleiste des Fensters zeigt nach dem Laden den Namen der geöffneten Aufgabe.

> **Hinweis:** Der Titel ist erforderlich, um speichern zu können. Der „Speichern"-Button ist ausgegraut, wenn das Feld leer ist.

Nach dem Speichern bleibt die Aufgabendetailansicht geöffnet. Du kannst die Aufgabe direkt weiterbearbeiten oder mit **Zurück** zur Projektdetailansicht navigieren. Die neue Aufgabe erscheint sofort in der Aufgabenliste.

### 2. Aufgabe bearbeiten (optional)

Befindest du dich im Status **Neu** oder **Gestartet**, kannst du die **Info-Ansicht** öffnen und Titel oder Anforderungsbeschreibung ändern. Klicke auf **Speichern** im Ribbon, um die Änderungen zu übernehmen.

### 2a. Issue aus der Aufgabe anlegen (optional)

Wenn der Aufgabe noch kein Issue zugeordnet ist und der Repository-Provider die Issue-Anlage unterstützt, erscheint im Ribbon die Gruppe **Issue** mit dem Button **Issue anlegen**:

1. Öffne die **Info-Ansicht** der Aufgabe und klicke auf **Issue anlegen**.
2. Prüfe oder bearbeite den vorausgefüllten **Titel** und die **Beschreibung**. Die Anforderungsbeschreibung der Aufgabe wird als Ausgangstext übernommen; ein leerer Text ist zulässig.
3. Falls Templates verfügbar sind, wähle ein **Template** aus. Die Beschreibung enthält danach den Template-Inhalt, eine Trennlinie und `Originalanforderung:` mit der ursprünglichen Anforderungsbeschreibung. Der zusammengesetzte Text kann vollständig geändert werden.
4. Optional: Wähle im Dialog einen der verfügbaren KI-Provider (Codex, Claude, Devin oder GitHub Copilot) und klicke auf **Ausfüllen**, um das ausgewählte Template anhand der Originalanforderung ausfüllen zu lassen. Prüfe und bearbeite das Ergebnis vor dem Absenden.
5. Optional: Aktiviere **Aufgabenbeschreibung nach Issue-Anlage aktualisieren**, wenn die Aufgabenbeschreibung nach erfolgreicher Issue-Erstellung durch den Issue-Text ersetzt werden soll.
6. Klicke auf **Anlegen**. Mit **Abbrechen** wird der Dialog ohne Provider- oder Speichervorgang geschlossen.

Nach erfolgreicher Anlage wird die Issue-Referenz in der Aufgabe angezeigt; die Anlage eines weiteren Issues ist für diese Aufgabe nicht mehr verfügbar. Die Aufgabenbeschreibung wird nur geändert, wenn die Option aktiviert war und die Issue-Anlage erfolgreich abgeschlossen wurde. Wenn der Provider keine Templates unterstützt oder keine Templates findet, kannst du direkt ohne Template fortfahren. Fehler werden im Dialog angezeigt und die bisherigen Eingaben bleiben zur Korrektur erhalten.

### 2b. Aufgabe aus GitHub-Code-Scanning-Alert erstellen

Wenn ein Projekt ein GitHub-Repository verwendet, zeigt die Projektdetailansicht unter **Offene Anforderungen** neben offenen GitHub-Issues auch offene GitHub-Code-Scanning-Alerts an. Alerts sind als **GitHub Code Scanning Alert** gekennzeichnet und zeigen, soweit von GitHub geliefert, Severity, Regel und betroffene Datei.

1. Öffne das Projekt mit dem zugeordneten GitHub-Repository.
2. Prüfe in **Offene Anforderungen** die Einträge vom Typ **GitHub Code Scanning Alert**.
3. Wähle den Alert aus und bestätige die Erstellung.
4. Die Anwendung legt automatisch ein neues GitHub-Issue mit den Alert-Informationen an.
5. Danach wird daraus eine lokale Aufgabe erstellt und mit dem neu angelegten GitHub-Issue verknüpft.

Nach erfolgreicher Erstellung verschwindet derselbe Alert aus der Liste der offenen Anforderungen. Das ursprüngliche GitHub-Code-Scanning-Alert wird in GitHub nicht automatisch geschlossen oder verändert.

### 2c. Aufgabe aus offenem Pull Request erstellen

Wenn das ausgewählte Repository offene Pull Requests liefert, erscheinen diese in der Projektdetailansicht unter **Offene Anforderungen** neben Issues und Alerts. Pull Requests sind als **Pull Request** gekennzeichnet und zeigen Provider sowie Quell- und Zielbranch.

1. Öffne das Projekt und wähle das gewünschte Repository aus.
2. Prüfe in **Offene Anforderungen** die Einträge vom Typ **Pull Request**.
3. Wähle den Pull Request aus und bestätige die Erstellung.
4. Die Anwendung legt eine neue lokale Aufgabe an und speichert den Pull Request als Review-Quelle.

Pull Requests, die bereits einer Aufgabe zugeordnet sind, werden nicht erneut vorgeschlagen. Beim Start einer solchen Review-Aufgabe wird kein neuer `task/`-Branch angelegt; stattdessen checkt die Anwendung den Quellbranch des Pull Requests aus, damit der Code-Review direkt auf dieser Grundlage erfolgen kann.

### 3. Aufgabe starten oder KI-Ausführung erneut starten

Im Status **Neu**, klicke im Ribbon (Gruppe „Aufgabe") auf **Starten**:

- Während der Repository-Vorbereitung zeigt die Fußzeile `Bereit Repository vor...`.
- Die Anwendung klont das Repository in das konfigurierte Arbeitsverzeichnis.
- Bei normalen Aufgaben wird ein `task/`-Branch angelegt. Bei Aufgaben aus einem Pull Request wird stattdessen der PR-Quellbranch ausgecheckt.
- Eine lokale `issue.md`-Datei wird automatisch erstellt, die die Aufgabebeschreibung enthält (Titel, ID, Branch-Name, Erstellungsdatum, Anforderung).
- Die `.gitignore`-Datei wird automatisch angepasst, um `issue.md` von der Versionskontrolle auszuschließen.
- Der Status wechselt auf **Gestartet**.
- Die **CLI-Ansicht** wird angezeigt.

Hat eine Aufgabe bereits einen lokalen Klon und wurde nur die KI-Ausführung beendet, bleibt der Gesamtstatus der Aufgabe **Gestartet** oder **Wartend**. In diesem Fall startet **Starten** die KI-CLI im vorhandenen Arbeitsverzeichnis erneut, ohne das Repository neu zu klonen oder die Aufgabe endgültig abzuschließen.

> **Hinweis:** Das Arbeitsverzeichnis muss in den Einstellungen konfiguriert sein.
> 
> Die `issue.md`-Datei ist eine lokale Datei und wird nicht committet. Sie dient als Referenzmaterial für die KI und den Entwickler während der Aufgabenbearbeitung.
>
> Aufgaben, die aus einem Git-Plugin ohne Issue-Bezug erstellt wurden, können ebenfalls gestartet werden. In diesem Fall wird der Aufgabenbranch ohne Issue-Nummer angelegt.
>
> Aufgaben, die aus einem GitHub-Code-Scanning-Alert erstellt wurden, besitzen eine normale GitHub-Issue-Referenz. Der Aufgabenbranch enthält deshalb die Nummer des automatisch angelegten GitHub-Issues.

### 4. CLI starten

In der CLI-Ansicht (Status **Gestartet** oder höher):

1. Im Dropdown (Gruppe „CLI") das gewünschte **KI-Plugin** auswählen (z.B. „Claude CLI").
2. Optional: **CLI-Parameter** eingeben.
3. Klicke auf **CLI starten**.

Das CLI-Fenster erscheint eingebettet in die Aufgabenansicht. Die Aufgabe bleibt im Status **Gestartet** oder **Wartend**, während die laufende CLI über den Laufstatus und den Namen in der Fußzeile erkennbar ist. Die KI ist nun interaktiv bedienbar.

### 5. Zwischen Info-, CLI-, Diff- und PR-Ansicht wechseln

In der Aufgabendetailansicht befindet sich oberhalb des Inhalts eine Ansichtsleiste:

- **Info:** Zeigt Aufgabenstammdaten, Beschreibung, optionale Issue-Referenz und Protokollinformationen. Diese Ansicht ist auch bei gestarteten, wartenden und beendeten Aufgaben erreichbar.
- **CLI:** Zeigt das Terminalfenster des KI-Tools. Die Ansicht ist verfügbar, solange die Aufgabe im Status **Gestartet** oder **Wartend** ist und die Ausführung läuft oder beendet wurde. Nach Beendigung der Ausführung kannst du die letzte Ausgabe noch anschauen und die CLI manuell neu starten.
- **Diff:** Zeigt die Änderungen nach Abschluss der Aufgabe, wenn eine Diff-Ansicht verfügbar ist.
- **PR:** Zeigt die aus der Aufgabe heraus erstellten Pull Requests sowie die zugeordneten GitHub Actions.

Du kannst während einer laufenden CLI-Ausführung zur Info- oder PR-Ansicht wechseln, ohne den CLI-Prozess zu unterbrechen. Während eine CLI läuft, zeigt die Fußzeile den Namen der aktiven CLI. Nach Stop, Fehler oder Ende wird dieser Name entfernt.

### 6. Mit der KI arbeiten

Das eingebettete CLI-Fenster verhält sich wie ein natives Terminalfenster. Prompts können direkt eingegeben werden. Das Protokoll der Sitzung wird laufend in der Aufgabe gespeichert und ist über die Info-Ansicht einsehbar.

Im Ribbon der Aufgabendetailansicht steht in der Gruppe **CLI** zusätzlich die Auswahl **Promptvorlage** zur Verfügung. Wenn eine CLI läuft, können Sie dort eine in den Einstellungen gepflegte Vorlage auswählen. Die Anwendung ersetzt vor dem Versand die Platzhalter `%ProjectName%`, `%TaskName%` und `%RepositoryUrl%` und sendet den fertigen Prompt sofort mit Zeilenende an die laufende CLI.

> **Hinweis:** Die Auswahl sendet sofort. Falls dem Projekt kein Repository zugewiesen ist, wird `%RepositoryUrl%` durch einen leeren Wert ersetzt.

### 6a. Zeitgesteuerter Prompt-Versand (optional)

Statt einen Prompt sofort zu versenden, kannst du ihn auch für eine später Uhrzeit planen:

1. Im Ribbon (Gruppe „CLI") findest du zwei Eingabefelder: **Zielzeit** (Stunde und Minute).
2. Gib die Zielzeit ein, zu der der Prompt versendet werden soll (z.B. 16 und 30 für 16:30 Uhr).
3. Wähle eine Promptvorlage aus dem Dropdown **Promptvorlage**.
4. Klicke auf **Zeitgesteuert senden** (⏰-Button).
5. Der Status „Prompt in Wartestellung" mit der Zielzeit (z.B. „16:30") wird angezeigt — darunter steht der Button **Wartestellung aufheben**, mit dem du den Plan jederzeit abbrechen kannst.
6. Die Eingabefelder werden geleert, die Vorlagenauswahl wird zurückgesetzt.
7. Bei Erreichen der Zielzeit wird der Prompt automatisch an die CLI versendet; die Status-Anzeige verschwindet.

> **Hinweis:** Die eingegebene Uhrzeit wird als lokale Zeit deines Computers am heutigen Tag interpretiert. Liegt die Zielzeit in der Vergangenheit, wird der Prompt sofort versendet.
>
> Der Plan bleibt gespeichert, auch wenn du die Detailansicht verlässt, die CLI stoppst oder die Anwendung neu startest — er wird dir beim nächsten Öffnen der Aufgabe wieder angezeigt. Läuft die CLI zum Zielzeitpunkt nicht, steht in der Statusanzeige „Prompt wartet auf CLI-Start"; der Prompt wird zugestellt, sobald die CLI der Aufgabe das nächste Mal startet (die CLI wird dafür nicht automatisch gestartet). Diese Zustellung findest du danach als Systemmeldung im Aufgabenprotokoll.
>
> Wenn du einen neuen Prompt zur gleichen oder anderen Uhrzeit planst, wird der vorherige Plan ersetzt.

### 6b. CLI-Rohausgabe oder -Aufzeichnung exportieren

Wenn du die bisherige Ausgabe der CLI als Datei sichern möchtest:

1. Öffne die Aufgabendetailansicht einer Aufgabe mit vorhandener CLI-Ausgabe.
2. Klicke in der Ribbon-Gruppe **CLI** auf **Rohausgabe exportieren**.
3. Gib im Speichern-Dialog einen Dateinamen mit der Endung `.raw` an und bestätige.
4. Die Anwendung speichert die bisherigen CLI-Ausgabezeilen der Aufgabe in der gewählten Datei.

> **Hinweis:** Wenn du den Dialog abbrichst, wird keine Datei angelegt. Bereits gespeicherte andere Protokolleinträge werden nicht mit exportiert.

Für die Fehleranalyse an der Terminal-Darstellung kannst du stattdessen die byte-exakte Aufzeichnung exportieren:

1. Klicke in der Ribbon-Gruppe **CLI** auf **Aufzeichnung exportieren**.
2. Gib im Speichern-Dialog einen Dateinamen mit der Endung `.clireplay` an und bestätige.
3. Die Anwendung speichert die während der CLI-Ausführung automatisch mitgeschriebene Aufzeichnung inklusive ihrer Zeitstempel.

> **Hinweis:** Die Datei lässt sich im Konsolentestfenster (Einstellungen → Allgemein → Diagnose → **Konsolentestfenster öffnen**) Schritt für Schritt wieder abspielen — siehe [Terminal-Integration](../terminal/ablauf-anwender.md). Erscheint die Meldung „Für diese Aufgabe liegt noch keine Aufzeichnung vor", wurde für die Aufgabe noch keine CLI-Ausführung mitgeschnitten.

### 6c. Aufgabe pausieren (optional)

Du kannst eine reguläre Aufgabe (Status **Neu**, **Gestartet** oder **Wartend**) bis zu einem bestimmten Zeitpunkt pausieren — etwa um ein ausgeschöpftes Session-Limit des KI-Plugins abzuwarten:

1. Klicke im Ribbon (Gruppe „Aufgabe") auf **Pause einstellen**.
2. Im Dialog **Pause einstellen** sind Datum und Uhrzeit bereits mit der nächsten vollen Minute vorbelegt. Passe die Werte bei Bedarf an.
3. Klicke auf **Übernehmen**. Der gewählte Zeitpunkt muss in der Zukunft liegen; sonst zeigt der Dialog einen Hinweis und lässt keine Bestätigung zu.
4. Die Aufgabe gilt nun als pausiert: Die Kachel in der Seitenleiste zeigt das Symbol `⏸` und ist abgeblendet — der Countdown „⏸ Pausiert (noch …)" steht im Tooltip des Statussymbols; im Ribbon erscheint „⏸ Pausiert bis …". Während der Pause sind **Starten**, **CLI neu starten**, die Wiederherstellung und das Senden oder Planen von Prompts gesperrt.

> **Hinweis:** Ein laufender CLI-Prozess wird durch die Pause nicht gestoppt — die Pause wirkt nur auf neue Aktionen.

**Pause vorzeitig aufheben:** Öffne **Pause einstellen** erneut — der Dialog zeigt die aktuell gesetzte Pause an — und klicke auf **Pause aufheben**. Ohne Aufheben endet die Pause automatisch zum eingestellten Zeitpunkt; eine automatische Wiederaufnahme findet nicht statt.

### 7. KI-Ausführung beenden

Beendet sich das CLI-Programm selbst, aktualisiert die Ansicht automatisch. Alternativ kannst du im Ribbon (Gruppe „CLI") auf **Stoppen** klicken (graceful shutdown: 5 s Wartezeit, dann Kill).

Das Beenden der KI-Ausführung ist nicht dasselbe wie das Beenden der Aufgabe. Der lokale Klon bleibt erhalten, der Gesamtstatus der Aufgabe bleibt bestehen. **Die CLI-Ansicht bleibt auch nach Beendigung noch sichtbar**, sodass du die letzte Ausgabe anschauen und die CLI über **Starten** neu starten kannst, ohne die Aufgabe fachlich zu beenden. Ein erneuter Lauf erfolgt nur über **Starten** im Ribbon.

> **Hinweis:** Lässt sich der CLI-Prozess nicht beenden, zeigt die Detailansicht die Meldung „Der CLI-Prozess konnte nicht beendet werden und läuft weiter. Bitte erneut versuchen." — Fußzeile und Kachel zeigen weiterhin den laufenden Zustand, und du kannst **Stoppen** erneut auslösen.

### 8. Aufgabe abschließen

Im Status **Gestartet** oder **Wartend**, klicke im Ribbon (Gruppe „Aufgabe") auf **Beenden**. Erst diese Aktion schließt die Aufgabe endgültig ab: Der Gesamtstatus wechselt auf **Beendet**, das lokale Arbeitsverzeichnis wird bereinigt und die **Diff-Ansicht** zeigt die Änderungen im Repository. Die **Info-Ansicht** bleibt weiterhin auswählbar.

### 9. Pull Request erstellen

Wenn die Aufgabe einen Branch hat und ein verknüpftes Git-Repository mit Pull-Request-Unterstützung vorhanden ist, erscheint im Ribbon die Gruppe **Pull Request**. Klicke dort auf **PR erstellen**, um aus dem Aufgabenbranch einen Pull Request zu erstellen. Die Anwendung erstellt die PR-Beschreibung aus den Commits des Aufgabenbranches und pusht den Branch vorher automatisch zum Remote. Bei Aufgaben mit verknüpfter Issue-Nummer ergänzt sie den Pull-Request-Body automatisch um `Closes #<Issue>`. Enthält der Branch keine Commits gegenüber dem Zielbranch, kann GitHub keinen Pull Request erstellen.

Nach erfolgreicher Erstellung speichert die Anwendung die Pull-Request-Referenz an der Aufgabe. Öffne die Ansicht **PR**, um folgende Informationen zu sehen:

- Pull-Request-Nummer, Titel und Direktlink
- Aktueller PR-Status und Merge-Status
- Monitoring-Phase und Zeitpunkt der letzten Statusprüfung
- Zugeordnete GitHub Actions mit Status und Ergebnis
- Fehler oder Blockierungsgrund, falls GitHub den Statusabruf oder Abschluss nicht erlaubt

Wenn im GitHub-Plugin der automatische PR-Abschluss aktiviert ist, wartet die Anwendung auf erfolgreiche zugeordnete Actions und führt danach die konfigurierte Abschlussstrategie aus. Je nach Einstellung wird der Pull Request direkt gemergt, Auto-Merge aktiviert oder nur genehmigt. Nach einem echten Merge werden zuordenbare Post-Merge-Actions weiter angezeigt.

### 10. Aufgabe löschen

Im Status **Neu** oder **Gestartet** (nicht **Beendet** oder **Archiviert**), klicke im Ribbon (Gruppe „Aufgabe") auf **Löschen**:

1. Ein Bestätigungsdialog fragt: „Aufgabe '{Titel}' wirklich löschen? Diese Aktion kann nicht rückgängig gemacht werden."
2. Bestätige mit **Löschen** oder breche mit **Abbrechen** ab.
3. Bei Bestätigung wird die Aufgabe gelöscht und du wirst zur Projektdetailansicht zurücknavigiert.

## Ergebnis

Die Aufgabe ist mit Status **Beendet** abgelegt. Alle Protokolleinträge bleiben erhalten.

### 8a. To-Do-Liste zur Aufgabengliederung verwenden (optional)

Die **Todos-Ansicht** ermöglicht es, Aufgaben in kleinere Arbeitsschritte zu unterteilen und deren Fortschritt zu verfolgen:

1. Öffne die Aufgabendetailansicht und navigiere zum Tab **Todos**.
2. Gib einen To-Do-Text ein und klicke **Hinzufügen** oder drücke Enter.
3. Der neue To-Do wird der Liste hinzugefügt.

**To-Do abhaken (erledigt markieren):**
- Klicke die **Checkbox** neben dem To-Do-Text, um es als erledigt zu markieren.
- Das erledigte To-Do wird durchgestrichen und grauer dargestellt.
- Klicke erneut auf die Checkbox, um die Erledigierung zu entfernen.

**To-Do löschen:**
- Klicke den **Delete-Button** neben dem To-Do, um es zu löschen.
- Das To-Do wird sofort aus der Liste entfernt.

**Ribbon-Badge (Offene To-Dos-Anzeige):**
- Im Ribbon-Menü (Gruppe „Aufgabe") wird angezeigt, wie viele To-Dos noch offen sind (z. B. „⚠ 3 offen").
- Das Badge wird verborgen wenn alle To-Dos erledigt sind.

> **Hinweis:** Die To-Do-Liste dient der Aufgabengliederung. Sie können nur Aufgaben abschließen (Status: `Completed`), wenn alle To-Dos erledigt sind. Ein Versuch, die Aufgabe zu beenden, zeigt die Fehlermeldung: „Diese Aufgabe kann nicht beendet werden, solange noch X offene To-Do(s) vorhanden sind."

## Sonderfälle

- **Rate-Limit / Session-Limit der KI-CLI:** Gibt das CLI einen Rate-Limit-Marker mit Zeitpunkt aus, wird dies im Protokoll der auslösenden Aufgabe festgehalten. Zusätzlich werden alle gerade laufenden regulären Aufgaben, die dasselbe KI-Plugin verwenden, automatisch bis zum gemeldeten Zeitpunkt pausiert (`⏸`-Symbol mit Countdown im Tooltip in der Seitenleiste). Laufende Ausführungen bleiben dabei unangetastet. Nach Ablauf des Limits kannst du die Aufgaben über **Starten** wieder aufnehmen.
- **Aufgabe wiederherstellen:** Erscheint auf dem Dashboard das Banner „X Aufgabe(n) benötigen Wiederherstellung", kann durch Klick auf **Wiederherstellen** der Status zurückgesetzt werden. Voraussetzung: kein aktiver CLI-Prozess, Heartbeat älter als 5 Minuten und keine aktive Pause — pausierte Aufgaben werden nicht als Wiederherstellungskandidaten angeboten.
- **Aufgabe mit offenen To-Dos beenden:** Wenn noch To-Dos vorhanden sind, wird das Beenden blockiert. Alle To-Dos müssen erledigt sein, bevor die Aufgabe auf „Beendet" gesetzt werden kann.

## Barrierefreiheit

Die Seitenleiste kann mit dem Hamburger-Button (☰) ein- und ausgeklappt werden. Navigationselemente sind per Tastatur erreichbar. Das eingebettete CLI-Fenster verhält sich wie eine native Windows-Anwendung.
