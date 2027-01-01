# Aufgaben & KI-Entwicklungsprozess — Beschreibung

## Zweck

Eine Aufgabe kapselt eine Entwicklungsanforderung: Titel, Beschreibung und optional eine Issue- oder Pull-Request-Referenz aus dem Git-Provider. Die Softwareschmiede führt die Aufgabe KI-gestützt durch, indem sie das Repository klont, einen Branch anlegt oder bei Review-Aufgaben den Pull-Request-Quellbranch auscheckt, eine lokale `issue.md`-Datei mit der Aufgabenbeschreibung erstellt und den KI-Agenten mit dem Prompt startet.

## Funktionsweise

### Aktive Aufgaben im Navigationsmenü

Die WPF-Desktopanwendung zeigt alle aktiven Aufgaben (Status `Gestartet` oder `Wartend`) in der linken Navigationsseitenleiste an. Diese Funktion ermöglicht schnellen Zugriff auf laufende Arbeiten:

- **Seitenleisten-Anzeige:** Unterhalb der bestehenden Navigationseinträge (Dashboard, Projekte) wird eine Sektion „Aktive Aufgaben" angezeigt. Diese Sektion enthält alle aktiven Aufgaben ohne Mengenlimit als gerahmte Kacheln — kein Eintrag verschwindet durch Überschreiten einer Obergrenze. Bei eingeklappter Seitenleiste (schmale Leiste nur mit Symbolen) ist die Aufgabenliste ausgeblendet; sie erscheint wieder, sobald die Seitenleiste aufgeklappt wird.
- **Kompakte Kacheln:** Jede Kachel besteht aus drei Zeilen — dem Aufgabentitel, dem Repository-Namen als Untertitel (bei Aufgaben ohne Repository-Verknüpfung erscheint der Projektname) sowie einer Symbolzeile. Am Zeilenanfang steht bei bekannter Auftragsart ein Badge mit dem Auftragsart-Symbol (z. B. „✋"), dahinter das Symbol des SCM-Plugins, das Symbol des KI-Plugins, ein Statussymbol und der To-do-Button; die zugehörigen Klartexte (z. B. „Auftragsart: Manuell", „SCM: GitHub", „KI: Claude CLI") erscheinen als Tooltip. Reicht die Kachelbreite nicht für alle Elemente der Symbolzeile, bricht der To-do-Button auf eine Folgezeile um, statt beschnitten zu werden. Das Auftragsart-Badge verwendet je Art ein festes Symbol — `✋` Manuell, `📣` Anweisung, `🔀` Pull Request, `⚠` Alert, `🔍` Issue-Aufbereitung; Aufgaben ohne bestimmbare Auftragsart zeigen kein Badge. Das Statussymbol fasst den bisherigen Statustext zu einem Zeichen zusammen; der vollständige Status bleibt ebenfalls als Tooltip lesbar:
  - `⏸` — die Aufgabe ist bis zu einem Zeitpunkt pausiert; der Tooltip zeigt `⏸ Pausiert (noch hh:mm:ss)` mit laufendem Countdown (ab 24 Stunden Restzeit mit Tagesangabe, z. B. `1.02:30:00`). Eine aktive Pause überlagert alle übrigen Stati.
  - `⏳` — ein zeitgesteuerter Prompt ist geplant (Tooltip: `⏳ Prompt in Wartestellung`)
  - `▶` — die KI arbeitet gerade an der Aufgabe (Tooltip: `▶ Läuft`)
  - `⏸` — die laufende Ausführung wartet auf Eingabe oder die Aufgabe hat ein Rate-Limit erreicht (Tooltip: `⏸ Wartet`)
  - `✓` — keine aktive Ausführung erkannt (Tooltip: `✓ Bereit`)
- **Abgeblendete Kacheln:** Pausierte Aufgaben werden in der Kachel abgeschwächt (reduzierte Deckkraft) dargestellt, damit sie auf einen Blick von aktiv laufenden Aufgaben unterscheidbar sind.
- **Aktive Markierung:** Wenn im Inhaltsbereich eine Aufgabe geöffnet ist, wird genau diese Aufgabe in der Seitenleiste hervorgehoben.
- **Anzeigemodi:** Die Sektion „Aktive Aufgaben" bietet direkt unter der Überschrift vier Umschalt-Buttons — **Datum**, **Repository**, **KI** und **Art**:
  - **Datum** — flache Liste, sortiert nach letzter fachlicher Chat-Aktivität (neueste zuerst); die bisherige Standardansicht. Als Aktivität zählt ausschließlich die anwendungsvermittelte Übergabe eines Prompts an die Agentensitzung — direkte Tastatur-/Paste-Eingaben im Konsolen-Terminal, Antwortausgaben, Heartbeats und reine Statuswechsel (läuft/wartet) zählen nicht als Aktivität. Aufgaben ohne jede bisherige Aktivität fallen auf ihren Erstellungszeitpunkt zurück.
  - **Repository** — die Aufgaben werden alphabetisch nach Repository-Name gruppiert; Aufgaben ohne Repository-Verknüpfung bilden die Gruppe „Ohne Repository" am Ende. Innerhalb jeder Gruppe bleibt die Sortierung nach letzter fachlicher Chat-Aktivität erhalten.
  - **KI** — die Aufgaben werden alphabetisch nach der aktiven bzw. zuletzt verwendeten KI gruppiert; Aufgaben ohne bekannte KI bilden die Gruppe „Nicht ausgeführt" am Ende.
  - **Art** — die Aufgaben werden nach ihrer Auftragsart gruppiert (Manuell, Anweisung, Pull Request, Alert, Issue-Aufbereitung — in dieser festen Reihenfolge); Aufgaben ohne bestimmbare Auftragsart bilden die Gruppe „Ohne Auftragsart" am Ende. Die Gruppenköpfe erscheinen als Klartext ohne Symbol.
- **Prioritätsreihenfolge:** In den drei gruppierten Modi (**Repository**, **KI**, **Art**) gilt innerhalb jeder Gruppe eine dreistufige Reihenfolge: Zuerst stehen Aufgaben, deren KI-Ausführung gerade läuft (`▶ Läuft`), danach Aufgaben mit noch zu klärenden SCM-Ereignissen (z. B. ungeklärte oder ungewisse Verarbeitung — solche Aufgaben sind damit weit oben in der Liste auffindbar, ohne die Ansicht „SCM-Ereignisse" kennen zu müssen), danach alle übrigen Aufgaben. Innerhalb einer Stufe bleibt die Sortierung nach letzter fachlicher Chat-Aktivität erhalten. Im flachen Modus **Datum** dagegen führt allein der Aktivitätszeitstempel: Die Prioritätsstufe wirkt dort nur noch als Tie-Breaker, wenn zwei Aufgaben denselben Aktivitätszeitpunkt haben — ein reiner Statuswechsel (läuft/wartet) oder das Ende eines CLI-Prozesses verändert die Position einer Aufgabe daher nicht; nur ein neuer fachlicher Prompt verschiebt sie nach vorn.
- **Modus-Merken:** Der gewählte Modus wird gespeichert und beim nächsten Programmstart wiederhergestellt — Seitenleiste und Dashboard merken sich ihre Einstellung jeweils getrennt.
- **Gruppen auf-/zuklappen:** In den drei gruppierten Modi (**Repository**, **KI**, **Art**) lässt sich jede Gruppe einzeln über einen Schalter im Gruppenkopf auf- und zuklappen. Der Kopf zeigt dabei immer den Gruppennamen und in Klammern die Anzahl der enthaltenen Aufgaben (z. B. „Ohne Repository (3)") — so bleibt auch bei zugeklappter Gruppe erkennbar, wie viele Aufgaben sie enthält. Eine zugeklappte Gruppe verbirgt nur ihre Kacheln; die Aufgaben bleiben in der Liste und werden weiterhin aktualisiert. Die Einstellung wird je Gruppe und je Modus gespeichert — getrennt für Seitenleiste und Dashboard — und überlebt Moduswechsel, Listenaktualisierungen und den Neustart der Anwendung. Im flachen Modus **Datum** gibt es keine Gruppenköpfe.
- **Navigation:** Ein Klick auf die gesamte Kachel öffnet die Aufgabendetailansicht — ein separater Navigations-Button ist nicht mehr nötig. Der To-do-Button innerhalb der Kachel bleibt eigenständig klickbar, ohne die Navigation auszulösen.
- **Offene Todos:** Jede Kachel zeigt ein anklickbares Todo-Label mit der Anzahl offener Todos, z. B. `0 Todos`, `1 Todo` oder `3 Todos`. Die Anzahl berücksichtigt nur Todos ohne Erledigungsdatum. Ein Klick öffnet einen modalen read-only Dialog mit den offenen Todos der ausgewählten Aufgabe; bei `0` offenen Todos zeigt der Dialog den Leerzustand „Keine offenen Todos.".
- **Dashboard-Integration:** Die Menü-Sektion wird automatisch verborgen, wenn das Dashboard aktiv ist. Das Dashboard zeigt stattdessen die gleiche Aufgabenliste als scrollbare Liste an — einschließlich der kompakten Kacheln und der eigenen Modus-Buttons neben der Überschrift; bei mehr Einträgen als Fensterhöhe wird die Liste gescrollt.
- **Automatische Statusaktualisierung:** Der Aufgabenstatus wird ohne manuelles Neuladen aktualisiert:
  - **Sofortreaktion auf Prozess-Änderungen:** Wenn eine Aufgabe gestartet oder beendet wird, wird die Seitenleiste sofort aktualisiert.
  - **Sofortreaktion auf persistierte Laufdaten:** Wenn eine aktive Run-ID, ein Heartbeat oder ein Laufstatus wie `Running` oder `WaitingForInput` gespeichert wurde, wird die sichtbare Aufgabenliste direkt neu geladen.
  - **Periodische Überprüfung:** Alle 5 Sekunden wird der Status neu abgerufen, um Heartbeat-Ablauf (▶ Läuft → ✓ Bereit nach 5 Minuten ohne Aktivität) und andere verpasste Änderungen zu erkennen.
  - **Konsistenter Status in Kachel und Detailansicht:** Die Kachel folgt stets dem tatsächlichen Prozesszustand: Solange die KI-Ausführung nachweislich läuft, zeigt sie `▶ Läuft` bzw. `⏸ Wartet` — auch dann, wenn die gespeicherten Laufdaten kurzzeitig fehlen oder veralten (die Anwendung stellt sie selbstständig wieder her). `✓ Bereit` erscheint nur, wenn kein CLI-Prozess mehr läuft; Fußzeile der Detailansicht und Kachel können sich damit nicht widersprechen.
  - **Visuelle Übergangsanimation:** Wenn der Status einer Aufgabe sich ändert, wird ein dezenter Opacity-Fade (250 ms) auf dem Statussymbol angezeigt, um den Wechsel hervorzuheben.

### Navigation zwischen Projekt und Aufgabe

Die Aufgabendetailansicht ist eine vollständige, fensterumfassende Ansicht, nicht mehr inline in die Projektdetailansicht eingebettet:

- **Aufgabe öffnen:** Doppelklick auf eine Aufgabe in der Aufgaben-Kachel der Projektdetailansicht öffnet die Aufgabendetailansicht. Nicht beendete Aufgaben sind dort direkt sichtbar; beendete Aufgaben liegen im initial zugeklappten Register „Beendete Aufgaben". Die Projektdetailansicht wird ausgeblendet.
- **Fenstertitel:** Beim Öffnen einer Aufgabe zeigt die Titelleiste zunächst `Softwareschmiede – WorkItem` und nach dem Laden `Softwareschmiede – {Aufgabentitel}`. Beim Wechsel zurück zu Dashboard, Projekten oder Einstellungen wird der jeweilige Ansichtstitel gesetzt, damit kein alter Aufgabentitel stehen bleibt.
- **Zurück zur Projektansicht:** Der „Zurück"-Button im Ribbon navigiert zurück zur Projektdetailansicht. Alle Aufgabenänderungen bleiben erhalten.
- **Neue Aufgabe:** Klick auf „Neue Aufgabe" im Ribbon der Projektdetailansicht erstellt eine neue Aufgabe mit Status „Neu" und öffnet sofort die Aufgabendetailansicht in der Info-Ansicht mit bearbeitbaren Stammdaten.
- **Aufgabenlisten-Update:** Nach dem Speichern einer Aufgabe wird die Aufgabenliste in der Projektdetailansicht aktualisiert (nur das geänderte Element wird neu geladen, nicht die gesamte Liste).

### Automatische Aufgabendokumentierung im Repository

Beim Start einer Aufgabe (Repository-Klon) werden automatisch zwei lokale Dateien erstellt:

- **`issue.md`** — Eine Markdown-Datei mit der Aufgabenbeschreibung:
  - Aufgabentitel
  - Aufgaben-ID (eindeutige Kennung)
  - Branch-Name
  - Erstellungsdatum
  - **Optionaler Abschnitt „Verknüpftes Issue"** — erscheint nur, wenn die Aufgabe eine `IssueReference` mit gültiger Issue-Nummer (`> 0`) besitzt. Enthält die Kennung als `#<Nummer>` und den Titel des Issues.
  - Vollständige Anforderungsbeschreibung

  Beispiel für eine Aufgabe mit Issue-Referenz:

  ```markdown
  # WorkItem: Anmeldung fehlerhaft beheben

  **Aufgaben-ID:** 3fa85f64-5717-4562-b3fc-2c963f66afa6
  **Branch:** task/issue-42-3fa85f64…-anmeldung-fehlerhaft-beheben
  **Erstellt:** 2026-09-06

  ## Verknüpftes Issue

  **Kennung:** #42
  **Title:** Anmeldung fehlerhaft

  ## Anforderung

  Die Login-Seite zeigt einen Fehler beim Einloggen mit …
  ```

  Diese Datei dient dem KI-Agenten und dem Entwickler als Referenzmaterial während der Aufgabenbearbeitung.

- **`.gitignore`-Eintrag** — Die `.gitignore`-Datei wird automatisch um den Eintrag `issue.md` erweitert, um sicherzustellen, dass diese lokale, aufgabenspezifische Datei nicht in die Versionskontrolle gelangt. Falls die `.gitignore` nicht vorhanden ist, wird sie automatisch erstellt.

**Platzierung — Repository-Root oder Arbeitsverzeichnis:**

Beide Dateien werden lokal im geklonten Repository gespeichert und sind nur für diese spezifische Aufgabe relevant. Sie werden nicht in den Git-Remote-Repositories committet.

- Wenn für das Repository **kein Arbeitsverzeichnis konfiguriert** ist: Die Dateien werden im **Repository-Root** erstellt (`issue.md`, `.gitignore` im Klonverzeichnis).
- Wenn ein **Arbeitsverzeichnis konfiguriert** ist (z.B. `backend`, `frontend`): Die Dateien werden im **konfigurierten Arbeitsverzeichnis** erstellt (z.B. `<Klon>/backend/issue.md`, `<Klon>/backend/.gitignore`), damit sich Datei und ihr `.gitignore`-Eintrag im gleichen Verzeichnis befinden.

Diese Platzierungslogik ermöglicht es dem KI-Agenten und dem Entwickler, die Aufgabenbeschreibung dort zu finden, wo sie tatsächlich arbeiten — insbesondere bei Monorepos mit mehreren Arbeitsverzeichnissen.

### Lebenszyklus

Eine Aufgabe durchläuft folgende Status:

| Status | Bedeutung |
|--------|-----------|
| `New` | Angelegt, noch nicht gestartet |
| `Gestartet` | Repository geklont, Branch erstellt, CLI läuft oder sollte laufen |
| `Wartend` | CLI hat Rate-Limit erreicht; wartet auf Wiederaufnahme |
| `Completed` | Abgeschlossen (erfolgreich oder mit Fehler) |
| `Archived` | Dauerhaft archiviert |

### Aufgabendetailansicht (WPF)

Die WPF-Aufgabendetailansicht (`TaskDetailView`) nutzt eine gemeinsame Ansichtsleiste oberhalb des Inhalts. Die verfügbaren Ansichten sind explizit benannt:

#### Info-Ansicht
Zeigt die Stammdaten der Aufgabe, insbesondere Titel, Status, Beschreibung, optionale Issue-Referenz und Protokollinformationen. Bei neuen Aufgaben enthält sie die bearbeitbaren Felder für Titel und Anforderungsbeschreibung mit „Speichern"-Button im Ribbon. Die Info-Ansicht ist unabhängig vom Aufgabenstatus erreichbar, also auch bei gestarteten, wartenden und beendeten Aufgaben. CLI-Ausgaben laufender Terminal-Sitzungen werden automatisch als Protokolleinträge gespeichert und sind nach erneutem Laden der Aufgabe über das Aufgabenprotokoll nachvollziehbar.

#### CLI-Ansicht
Zeigt das Terminalfenster des KI-Tools. Das Fenster wird via Win32 `SetParent` direkt in die Ansicht eingebettet (`ProcessWindowHost`). 

Die CLI-Ansicht wird angeboten, wenn:
- Die Aufgabe im Status `Gestartet` oder `Wartend` ist UND
- Der Ausführungsstatus `Active` (CLI läuft) oder `Completed` (CLI wurde beendet) ist

Das Panel bleibt auch nach Beendigung der Ausführung sichtbar, sodass der Benutzer die letzte CLI-Ausgabe anschauen und die CLI manuell neu starten kann. Beim Plugin-Wechsel wird die neue Session im selben Panel dargestellt.

Während eine CLI läuft, zeigt die Fußzeile den Namen des aktiven KI-Plugins bzw. CLI-Plugins an. Wenn keine CLI läuft oder ein Start/Stop fehlschlägt, wird dieser Wert geleert, damit kein veralteter CLI-Name sichtbar bleibt. Der technische Laufstatus bleibt davon getrennt.

#### Diff-Ansicht
Zeigt die Änderungen im Git-Arbeitsverzeichnis nach Abschluss der Aufgabe. Bei beendeten Aufgaben wird die Diff-Ansicht bevorzugt ausgewählt, sofern sie verfügbar ist; die Info-Ansicht bleibt weiterhin auswählbar.

#### PR-Ansicht
Zeigt die Pull Requests, die aus der Aufgabe heraus erstellt oder als Review-Quelle importiert und lokal gespeichert wurden. Pro Pull Request werden Provider, Rolle, Repository, Nummer, Titel, Direktlink, PR-Status, Merge-Status, Monitoring-Phase, letzte Pruefung und ein sichtbarer Fehler- oder Blockierungsgrund angezeigt, sofern vorhanden.

Unter jedem Pull Request zeigt die Ansicht die zugeordneten GitHub-Actions-/Workflow-Runs mit Name, Status, Abschlussbewertung, Branch, Head-SHA und Run-Link. Die Anzeige unterscheidet normale Pre-Merge-Runs von Post-Merge-Runs, die nach einem Merge erneut beobachtet werden. Gibt es noch keinen Pull Request oder keine zugeordneten Actions, erscheint ein entsprechender Leerzustand.

#### Ribbon-Menü
Aktionsgruppen:
- **Navigation:** „Zurück"-Button zur Rückkehr zur Projektdetailansicht
- **Aufgabe:** Buttons für Speichern, Löschen, Starten (Status=Neu→Gestartet mit kombiniertem Klone+CLI-Start), Beenden (Status=Gestartet/Wartend→Beendet), Pause einstellen (Status ∈ {Neu, Gestartet, Wartend}), Plugin ändern (nur bei laufender CLI). Bei aktiver Pause wird neben den Buttons der Hinweis „⏸ Pausiert bis {Datum Uhrzeit}" angezeigt.
- **CLI:** „CLI stoppen" Button (nur sichtbar wenn aktiv). Lässt sich der Prozess nicht beenden, erscheint eine Fehlermeldung („Der CLI-Prozess konnte nicht beendet werden und läuft weiter. Bitte erneut versuchen."); die Anzeige bleibt dabei auf dem laufenden Zustand und der Stopp kann erneut ausgelöst werden.
- **Issue:** „Issue anlegen" wird angeboten, wenn das Repository die Anlage unterstützt und der Aufgabe noch kein Issue zugeordnet ist. „Issue zuweisen" bleibt für die Auswahl eines vorhandenen Issues verfügbar; nach erfolgreicher Anlage zeigt „Issue öffnen" die gespeicherte Referenz.
- **Pull Request:** „PR erstellen" Button, sobald Branch, verknüpftes Git-Repository und Pull-Request-Unterstützung des Git-Plugins vorhanden sind

### Pull-Request-Monitoring

Nach erfolgreicher Pull-Request-Erstellung speichert die Anwendung die PR-Referenz an der Aufgabe. Das Monitoring fragt fuer GitHub den PR-Status und die zugeordneten Workflow-Runs ab. Solange Pre-Merge-Actions laufen, bleibt der Pull Request in einer laufenden Monitoring-Phase. Erfolgreiche oder uebersprungene Runs gelten als unkritisch; fehlgeschlagene Runs, Berechtigungsprobleme oder Branch-Protection-Blockaden werden sichtbar gespeichert.

Wenn im GitHub-Plugin der automatische PR-Abschluss aktiviert ist, versucht die Anwendung den konfigurierten Abschluss erst nach erfolgreichen zugeordneten Pre-Merge-Actions. Unterstuetzt werden die Strategien `Merge`, `AutoMerge` und `ApprovalOnly`. Direkte Merges koennen mit `Merge`, `Squash` oder `Rebase` ausgefuehrt werden; geschuetzte Branches koennen optional mit administrativem Bypass versucht werden, sofern GitHub und Token dies erlauben. Nach einem echten Merge werden zuordenbare Post-Merge-Actions weiter ueberwacht.

Pull Requests, aus denen eine Aufgabe als Review-Aufgabe angelegt wurde, werden als `Review-Quelle` angezeigt. GitHub-Review-Quellen werden nur lesend aktualisiert und nicht automatisch abgeschlossen. Bitbucket-Review-Quellen werden aktuell nicht automatisch ueberwacht und erscheinen mit der neutralen Phase `Nicht automatisch ueberwacht`.

### Issue aus einer Aufgabe anlegen

Über „Issue anlegen" wird ein neues Issue im Provider des zugeordneten Repositorys vorbereitet. Der Aufgabentitel ist als Titel vorausgefüllt, die Anforderungsbeschreibung als editierbare Beschreibung. Falls der Provider Templates liefert, können diese ausgewählt werden. Der Dialog ergänzt dann den Template-Inhalt, eine Trennlinie und den Abschnitt `Originalanforderung:`; der gesamte Inhalt bleibt bearbeitbar. Optional kann die Aufgabenbeschreibung nach erfolgreicher Issue-Anlage automatisch mit dem angelegten Issue-Text aktualisiert werden.

Optional kann ein ausgewählter Template-Text mit einem im Dialog gewählten KI-Provider ausgefüllt werden. Verfügbare KI-Provider für die Issue-Ausfüllhilfe sind Codex, Claude, Devin und GitHub Copilot. Die KI-Ausfüllhilfe ist unabhängig von der normalen Issue-Anlage und kann bei fehlendem oder nicht geeignetem KI-Provider nicht verwendet werden.

Beim Absenden wird das Issue zuerst extern erstellt. Erst danach werden die Issue-Referenz und, falls im Dialog aktiviert, die aktualisierte Aufgabenbeschreibung an der Aufgabe gespeichert und die Detailansicht aktualisiert. Abbrechen, Providerfehler oder eine fehlgeschlagene lokale Zuordnung erzeugen keine erfolgreiche Zuordnung. Ist bereits ein Issue zugeordnet, wird die Anlageaktion für diese Aufgabe nicht mehr angeboten.

### Zeitgesteuerter Prompt-Versand

Die Promptvorlagen-Auswahlbox im Ribbon wird durch zwei Eingabefelder (Stunde und Minute) und einen Button „Zeitgesteuert senden" ergänzt. Diese erlauben es, einen aufgelösten Prompt bis zu einer angegebenen Uhrzeit zu planen statt ihn sofort zu versenden:

- **Eingabefelder:** Zwei `TextBox`-Felder für Stunde (0–23) und Minute (0–59). Sind beide leer, wird der Prompt über die ComboBox-Auswahl sofort versendet (bisheriges Verhalten). Sind die Felder befüllt, erfolgt kein Sofortversand.
- **Zeitgesteuert senden Button:** Nur aktiv, wenn eine Vorlage ausgewählt, die Zeitfelder valide gefüllt und die CLI läuft. Klick plant den Prompt zur angegebenen Uhrzeit.
- **Zielzeitberechnung:** Die eingegebene Uhrzeit wird als lokale Zeit des Anwenders des heutigen Tages interpretiert. Liegt die Zielzeit in der Vergangenheit/Gegenwart, wird der Prompt sofort versendet.
- **Statusanzeige:** Während der Prompt geplant ist, zeigt die Statusanzeige „Prompt in Wartestellung" mit der Zielzeit im Format `HH:mm`. Nach erfolgreichem Versand verschwindet dieser Status automatisch.
- **Wartestellung aufheben:** Unter der Statusanzeige steht der Button „Wartestellung aufheben" bereit, der den geplanten Versand jederzeit abbricht.
- **Statusanzeige in der Seitenleiste:** Solange ein Prompt für eine Aufgabe geplant ist, zeigt auch die Kachel der Aufgabe in der Seitenleisten-Sektion „Aktive Aufgaben" (siehe oben) das Symbol `⏳` anstelle des üblichen Laufzeitstatus; der Tooltip lautet „⏳ Prompt in Wartestellung".
- **Persistenz:** Der Plan wird dauerhaft gespeichert. Das Verlassen oder Schließen der Detailansicht, das Stoppen der CLI und ein Neustart der Anwendung löschen den Plan **nicht** — beim nächsten Programmstart wird er automatisch wieder scharf geschaltet, und die Wartestellungs-Anzeige erscheint beim Öffnen der Aufgabe erneut.
- **Versand ohne laufende CLI:** Läuft die CLI zum Zielzeitpunkt nicht (oder wurde die Anwendung zwischenzeitlich neu gestartet), geht der Plan in den Zustand „Prompt wartet auf CLI-Start" über. Sobald die CLI der Aufgabe das nächste Mal startet, wird der Prompt zugestellt — die CLI wird dafür nicht automatisch gestartet. Die Nachzustellung wird als Systemmeldung im Aufgabenprotokoll festgehalten; ebenso wird ein Versand protokolliert, der im Hintergrund ohne geöffnete Detailansicht erfolgt.
- **Stornierung:** Neben dem Button „Wartestellung aufheben" wird der Plan beim Abschließen oder Löschen der Aufgabe sowie durch das Planen eines neuen zeitgesteuerten Prompts (Ersetzung) aufgehoben.

### CLI-Prozess-Management

Der `AiExecutionService` läuft als Singleton. Er startet und stoppt CLI-Prozesse und gibt Statusänderungen über das `CliProcessStatusChanged`-Event weiter. Für jede Aufgabe kann nur ein CLI-Prozess gleichzeitig laufen.

### Automatisches CLI-Ausgabeprotokoll

Für jeden Terminal-Session-Start (`AiExecutionService.StartTerminalSessionAsync` — ConPTY oder diagnostizierter Pipe-Fallback) erzeugt `AiExecutionService` einen `CliOutputLogWriter`, der an die `PseudoConsoleSession` angebunden wird. Die Session meldet gelesene Output-Bytes unabhängig von der UI an diese Senke. Der Writer dekodiert UTF-8 über Chunk-Grenzen, trennt Ausgabe auf `\n`, `\r\n` und einzelne `\r` und speichert jede abgeschlossene Zeile über `LogService.AddCliOutputAsync` als `LogEntryType.CliOutput`.

Die Protokollierung hängt nicht davon ab, dass die CLI-Ansicht geöffnet ist. Persistenzfehler werden geloggt und unterbrechen den CLI-Prozess nicht. Bei sehr schneller Ausgabe ist die interne Queue begrenzt; wenn sie voll ist, wartet der Output-Reader auf freie Kapazität. Ein bekannter Abschluss-Race bei voller Queue und parallelem Cleanup ist noch als Nacharbeit offen.

### CLI-Rohausgabe exportieren

In der Aufgabendetailansicht steht in der Ribbon-Gruppe **CLI** der Button **Rohausgabe exportieren** zur Verfügung. Der Benutzer wählt darüber über einen Speichern-Dialog den Zielpfad; vorgeschlagen wird ein Dateiname nach dem Muster `cli-output-<WorkItemId>.raw`.

Der Export schreibt nur die bereits protokollierten `CliOutput`-Zeilen der Aufgabe in ihrer gespeicherten Reihenfolge in eine `.raw`-Datei. Zusätzliche Metadaten, Formatierungen oder andere Protokolltypen werden nicht ergänzt. Wird der Dialog abgebrochen, bleibt die Aufgabe unverändert.

### CLI-Aufzeichnung exportieren

Daneben steht in derselben Ribbon-Gruppe **CLI** der Button **Aufzeichnung exportieren** zur Verfügung. Er exportiert den automatisch mitgeschriebenen Rohbyte-Mitschnitt der letzten Terminal-Session der Aufgabe als `.clireplay`-Binärdatei (Vorschlagsname `cli-replay-<WorkItemId>.clireplay`) — inklusive Zeitstempel pro Ausgabe-Chunk, die der zeilenbasierte `.raw`-Export verliert.

Die Aufzeichnung läuft während jeder CLI-Ausführung automatisch mit und überlebt das Session-Ende; sie ist speicherbegrenzt (Standard 8 MB — bei Überschreitung bleibt nur der Anfang erhalten) und wird nur für die letzten 8 gestarteten Aufgaben vorgehalten. Liegt keine Aufzeichnung vor, erscheint statt des Speicherdialogs eine verständliche Meldung. Die Datei dient der Wiedergabe im Konsolentestfenster (Einstellungen → Allgemein → Diagnose); Details siehe [Terminal-Integration](../terminal/index.md).

### Aufgabe pausieren

Über den Ribbon-Button **Pause einstellen** (Gruppe „Aufgabe") lässt sich eine reguläre Aufgabe bis zu einem frei wählbaren Datum mit Uhrzeit pausieren:

- **Dialog:** Der Dialog „Pause einstellen" fragt Datum und Uhrzeit ab (Datumsauswahl plus Stunden- und Minutenfeld). Beide Felder sind mit der nächsten vollen Minute des aktuellen Zeitpunkts vorbelegt. Ist bereits eine Pause aktiv, wird diese im Dialog angezeigt („Aktuell pausiert bis …").
- **Validierung:** Der gewählte Zeitpunkt muss in der Zukunft liegen; bei ungültiger Eingabe zeigt der Dialog einen Hinweis und „Übernehmen" bleibt deaktiviert.
- **Vorzeitiges Aufheben:** Über **Pause aufheben** im selben Dialog wird eine bestehende Pause sofort beendet. Die Schaltfläche ist nur aktiv, solange eine Pause läuft.
- **Wirkung der Pause:** Solange die Pause läuft, sind **Starten**, **CLI neu starten**, die Wiederherstellung über das Recovery-Banner und das Senden/Planen von Prompts gesperrt. Ein zu diesem Zeitpunkt bereits laufender CLI-Prozess wird dagegen **nicht** unterbrochen und läuft normal weiter. Ein bereits geplanter zeitgesteuerter Prompt wird nicht verworfen, sondern auf das Pausenende verschoben. Zusätzlich belegt die pausierte Aufgabe keinen Platz in der SCM-Ausführungsbegrenzung (weder global noch pro KI-Plugin) — ein dort wartendes Ereignis kann ihren Platz sofort übernehmen; läuft die Pause bei weiterlaufendem Prozess ab, zählt die Aufgabe wieder. Unabhängig von einer Pause gilt dieselbe Freigabe für eine Aufgabe, deren CLI-Sitzung nachweislich am Eingabeprompt wartet und der kein Ereignis mehr offen ist — auch dann rückt ein wartendes Ereignis nach, bis die Aufgabe wieder arbeitet (Details: [GitHub-Ereignisüberwachung — Business Rules](../plugins/github-ereignisse/business-rules.md)).
- **Anzeige:** Die Seitenleisten-Kachel zeigt das Symbol `⏸` und ist abgeblendet; der Countdown „⏸ Pausiert (noch …)" ist im Tooltip des Symbols lesbar. Im Ribbon erscheint „⏸ Pausiert bis …".
- **Ende der Pause:** Nach Ablauf des Zeitpunkts endet die Pause von selbst — die Kachel zeigt wieder den normalen Status. Es erfolgt kein automatischer (Neu-)Start; der Anwender startet die Ausführung bei Bedarf manuell.

### Session-Limit-Erkennung und automatische Pause

Meldet die KI-CLI ein Session-Limit (Marker `[[SOFTWARESCHMIEDE_RATE_LIMIT:ISO8601]]` in der Ausgabe), wird dies im Aufgabenprotokoll als Rate-Limit-Eintrag festgehalten. Enthält der Marker einen gültigen Reset-Zeitpunkt, geschieht zusätzlich Folgendes:

- Der Reset-Zeitpunkt wird dem betroffenen KI-Plugin zugeordnet und dauerhaft gespeichert.
- Alle **gerade aktiv laufenden regulären Aufgaben**, die dasselbe KI-Plugin verwenden, werden automatisch bis zu diesem Zeitpunkt pausiert (siehe „Aufgabe pausieren") — die auslösende Aufgabe eingeschlossen. Jede pausierte Aufgabe erhält einen entsprechenden Protokolleintrag.
- Eine manuell gesetzte, später endende Pause bleibt bestehen und wird durch das Plugin-Limit nicht verkürzt.
- Liegt der gemeldete Zeitpunkt bereits in der Vergangenheit, wird das Limit zwar vermerkt, aber keine Pause ausgelöst.
- Laufende CLI-Prozesse werden nicht angehalten; die Pause wirkt erst auf nachfolgende Aktionen.

Aufgaben mit einem bekannten, noch laufenden Session-Limit blockieren außerdem ein anstehendes **Programmupdate nicht**: Sie gelten in der Update-Sicherheitsprüfung als nicht riskant, weil ihr KI-Plugin ohnehin bis zum Reset-Zeitpunkt angehalten ist.

### Recovery-Mechanismus

Der `WorkItemRecoveryService` findet beim Dashboard-Laden Aufgaben im Status `Gestartet` oder `Wartend`, deren Heartbeat älter als 5 Minuten ist und für die kein aktiver Prozess läuft. Diese werden im `RecoveryBannerControl` angezeigt. Ein Klick auf „Wiederherstellen" setzt den Status auf `Gestartet` und inkrementiert `RecoveryVersion` (optimistic concurrency). Pausierte Aufgaben gelten nicht als „festhängend" und werden nicht als Recovery-Kandidaten angeboten; eine manuelle Wiederherstellung wird während einer aktiven Pause mit einem Hinweis abgelehnt.

## Beispiele

### Klassischer Workflow

1. Aufgabe „Login-Bug beheben" im Projekt „Backend-API" anlegen.
2. In der Aufgabendetailansicht „Starten" klicken.
3. Falls kein KI-Plugin für das Projekt gespeichert: Dialog zur Plugin-Auswahl wird angezeigt (z.B. Claude CLI).
4. Optional: Checkbox „Für dieses Projekt verwenden" aktivieren, um das Plugin als Projekt-Standard zu speichern.
5. Das CLI-Fenster klont automatisch das Repository und erscheint eingebettet in der Ansicht — Aufgabe hat Status `Gestartet`.
6. KI bearbeitet den Branch; während der Laufzeit kann das Plugin via „Plugin ändern" gewechselt werden.
7. Nach Abschluss „Aufgabe abschließen" klicken.

### Zeitgesteuerter Prompt-Versand

1. Aufgabe ist gestartet, CLI läuft.
2. Im Ribbon-Feld „Zielzeit" 16 als Stunde und 30 als Minute eingeben (16:30 Uhr).
3. Eine Promptvorlage aus der ComboBox auswählen (z.B. „Fehleranalyse").
4. Button „Zeitgesteuert senden" klicken.
5. Status „Prompt in Wartestellung" erscheint mit „16:30" unter dem Button, daneben der Button „Wartestellung aufheben".
6. Die Zeitfelder werden geleert, die Vorlage wird zurückgesetzt.
7. Bei Erreichen von 16:30 Uhr wird der Prompt automatisch an die CLI versendet; die Status-Anzeige verschwindet.
8. Läuft die CLI zum Zielzeitpunkt nicht mehr, bleibt der Plan bestehen („Prompt wartet auf CLI-Start") und wird beim nächsten CLI-Start der Aufgabe zugestellt — auch nach einem App-Neustart.

### CLI-Rohausgabe exportieren

1. Öffne eine Aufgabe mit aktivem oder bereits beendigtem CLI-Verlauf.
2. Klicke in der Ribbon-Gruppe **CLI** auf **Rohausgabe exportieren**.
3. Wähle im Speichern-Dialog einen Zielpfad mit der Endung `.raw` und bestätige.
4. Die Anwendung speichert die bisherigen `CliOutput`-Zeilen der Aufgabe als Textdatei.
5. Wenn du den Dialog abbrichst, wird keine Datei erzeugt und die Ansicht bleibt unverändert.

### Aufgabe pausieren und wieder freigeben

1. Öffne die Aufgabendetailansicht einer Aufgabe im Status **Neu**, **Gestartet** oder **Wartend**.
2. Klicke im Ribbon (Gruppe „Aufgabe") auf **Pause einstellen**.
3. Im Dialog sind Datum und Uhrzeit mit der nächsten vollen Minute vorbelegt; wähle z. B. heute, 18 Uhr, und bestätige mit **Übernehmen**.
4. Die Kachel in der Seitenleiste zeigt das Symbol `⏸` und ist abgeblendet (Countdown „⏸ Pausiert (noch …)" im Tooltip); **Starten** ist gesperrt.
5. Um die Pause vorzeitig zu beenden, öffne **Pause einstellen** erneut und klicke auf **Pause aufheben**.

### To-Do-Liste für Aufgabengliederung und Fortschrittsverfolgung

Die Aufgabendetailansicht bietet eine dedizierte **Todos-Ansicht** mit einer To-Do-Liste:

- **To-Do-Verwaltung:** Benutzer können im Tab „Todos" neue To-Dos erstellen, abhaken und löschen.
- **Eingabefeld:** Ein Textfeld mit Button „Hinzufügen" ermöglicht die Eingabe neuer To-Do-Texte.
- **To-Do-Liste:** Ein ItemsControl zeigt alle To-Dos der Aufgabe mit:
  - **Checkbox:** Abhaken zum Markieren als erledigt — beim Abhaken wird das To-Do sofort in die Datenbank gespeichert und das To-Do erhält durchgestrichenen Text mit reduzierter Opazität.
  - **Text:** Der To-Do-Beschreibungstext.
  - **Löschen-Button:** Entfernt das To-Do aus der Liste und der Datenbank.
- **Validierung beim Aufgabenabschluss:** Die Aufgabe kann **nicht** beendet werden (Status: `Completed`), solange noch offene To-Dos vorhanden sind. Ein Versuch, die Aufgabe zu beenden, zeigt eine Fehlermeldung wie „Diese Aufgabe kann nicht beendet werden, solange noch X offene To-Do(s) vorhanden sind."
- **Ribbon-Badge:** Im Ribbon-Menü wird in der Aufgaben-Gruppe eine Markierung angezeigt, falls offene To-Dos vorhanden sind (z. B. „⚠ 3 offen"). Das Badge wird verborgen wenn alle To-Dos erledigt sind.
- **Aktive-Aufgaben-Label:** In der aktiven WorkItemsList der Seitenleiste und im Dashboard wird die Anzahl offener Todos pro Aufgabe direkt an der Kachel angezeigt. Das Label bleibt auch bei `0 Todos` sichtbar und öffnet einen read-only Dialog mit den offenen Todos oder dem Leerzustand.

## Einschränkungen

- Eine Pause kann nur für Aufgaben im Status `New`, `Gestartet` oder `Wartend` gesetzt werden. Beendete oder archivierte Aufgaben können nicht pausiert werden.
- Die Pause blockiert nur neu ausgelöste Aktionen (Start, CLI-Neustart, Wiederherstellung, Prompt-Versand). Ein laufender CLI-Prozess läuft auch während einer Pause weiter.
- Nach Ablauf einer Pause erfolgt keine automatische Wiederaufnahme — der Anwender startet bei Bedarf manuell neu.
- Die automatische Pause bei Session-Limit betrifft nur Aufgaben, deren Ausführung zum Erkennungszeitpunkt läuft. Eine später manuell gestartete Aufgabe mit demselben KI-Plugin wird nicht automatisch blockiert.
- Für eine Aufgabe kann immer nur ein CLI-Prozess gleichzeitig aktiv sein.
- Das CLI-Fenster-Einbetten via `SetParent` funktioniert nur auf Windows; bei Scheitern erscheint das Fenster separat.
- Die Aufgabenwiederherstellung (Recovery) steht nur zur Verfügung, wenn der letzte Heartbeat älter als 5 Minuten ist.
- Der Status `Gestartet` bedeutet: Repository geklont und CLI läuft (oder sollte laufen). Wenn die Ansicht eines Status-`Gestartet`-Tasks ohne laufende CLI geöffnet wird, wird die CLI automatisch neu gestartet.
- Zeitgesteuerter Prompt-Versand: Pro Aufgabe kann maximal ein Prompt gleichzeitig geplant sein; erneutes Planen ersetzt den vorhandenen Plan. Der Plan wird dauerhaft gespeichert und überlebt Ansichtwechsel, CLI-Stopp und App-Neustart. Ein Versand ist nur bei laufender Anwendung und laufender CLI möglich: Läuft die CLI zur Zielzeit nicht, wartet der Plan („Prompt wartet auf CLI-Start") bis zum nächsten CLI-Start — die CLI wird dafür nicht automatisch gestartet, und bei vollständig beendeter Anwendung erfolgt kein Versand. Die Zielzeit umfasst nur eine Uhrzeit des aktuellen Tages (keine Datumsauswahl).
- Das CLI-Ausgabeprotokoll speichert dekodierte Zeilen aus dem Terminal-Rohstream. ANSI- und Control-Sequenzen werden nicht bereinigt und können im Protokoll sichtbar sein.
- Der CLI-Rohausgabe-Export enthält ausschließlich gespeicherte `CliOutput`-Zeilen; andere Protokolltypen oder Zusatzinformationen werden nicht exportiert.
- Der CLI-Aufzeichnungs-Export (`.clireplay`) benötigt einen Mitschnitt der letzten Terminal-Session der Aufgabe: Ohne vorherigen CLI-Lauf (oder bei deaktiviertem Aufzeichnungs-Budget) liegt keine Aufzeichnung vor. Es werden nur die letzten 8 Aufgaben mit Mitschnitt vorgehalten — ältere sowie nicht exportierte Aufzeichnungen gehen beim Anwendungsende verloren.
