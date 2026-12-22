# Einstellungen — Beschreibung

## Zweck

Die Einstellungsseite ermöglicht die zentrale Konfiguration der Anwendung ohne Code-Änderungen. Sie deckt folgende Bereiche ab:

1. **Plugins** — Aktivierung/Deaktivierung von SCM- und KI-Plugins, Standard-Plugins pro Kategorie, Plugin-spezifische Tokens und Zugangsdaten
2. **Arbeitsverzeichnis** — Wo geklonte Repositories lokal abgelegt werden
3. **IDE-Verhalten** — Optionaler Visual-Studio-Code-Fallback, wenn keine Solution vorhanden ist
4. **Benachrichtigungen** — Ob und wie der Anwender bei abgeschlossenen KI-Läufen benachrichtigt wird
5. **Erscheinungsbild** — Dark Mode ein-/ausschalten
6. **Promptvorlagen** — Wiederkehrende CLI-Prompts zentral verwalten
7. **Updates** — Update-Modus (Aus / Nur prüfen / Bei Programmstart prüfen und ausführen) und Update-Pfad (exklusiver Kanal: nur stabile bzw. nur Vorabversionen)
8. **Datenbank** — Speicherort der Datenbank wählen: automatisch getrennt je Versionsart oder eigener Speicherort, optional mit Übernahme des bisherigen Datenbestands
9. **Diagnose** — Öffnet das Konsolentestfenster zur Wiedergabe exportierter CLI-Aufzeichnungen
10. **Automatisierung** — Der globale Verarbeitungsmodus eingehender SCM-Ereignisse sowie die zyklischen Automatisierungsfunktionen: automatisches Starten von Aufgaben aus SCM-Ereignissen, automatisches Beenden von Aufgaben, Backmerge-Prüfung und Issue-Aufbereitung

## Funktionsweise

### Plugins-Register (zentrale Plugin-Verwaltung)

Das Register „Plugins" in **Einstellungen → Plugins** bietet eine zentralisierte Verwaltung aller Plugins:

**Zwei-spaltige Master-Detail-Oberfläche:**

- **Linke Spalte:** 
  - Oben: Auswahl-DropDowns für Standard-SCM-Plugin und Standard-KI-Plugin
  - Unten: Zwei gruppierte Listen (Quellcodeverwaltung und KI) mit Aktivierungs-CheckBoxen für jedes verfügbare Plugin
  - Für jedes Plugin können Sie bestimmen, ob es aktiv (sichtbar in Auswahlflächen) oder inaktiv (gefiltert) ist
  - **Validierungsregel:** Mindestens ein Plugin pro Kategorie muss aktiv bleiben

- **Rechte Spalte:** 
  - Zeigt die plugin-spezifischen Einstellungsgruppen des in der Aktivierungsliste gewählten Plugins an
  - Sie können Tokens, API-Keys und andere Plugin-Parameter hier konfigurieren
  - Die Einstellungsfelder werden vom Plugin definiert und dynamisch als passende Eingabeelemente gerendert

**Feldtypen:**

Die Plugin-Einstellungsfelder werden automatisch erkannt und mit dem passenden Eingabeelement gerendert:

- **Text:** Einfaches Textfeld
- **Geheim:** Passwort-Feld (maskiert)
- **URL:** Textfeld für URLs
- **Ganzzahl:** Textfeld mit Validierung auf Ganzzahlen
- **Ja/Nein:** Kontrollkästchen (CheckBox)
- **Auswahl:** Dropdown-Liste mit vordefinierten Optionen
- **Dateipfad:** Textfeld mit Browse-Button zum Auswählen einer Datei
- **Kommandozeilenparameter:** Textfeld für zusätzliche CLI-Argumente, die beim Start eines CLI-basierten KI-Plugins angehängt werden

Bei jedem Feldtyp wird die Beschreibung des Feldes (falls vom Plugin angegeben) unterhalb des Eingabeelements angezeigt.

**Single-Plugin-Verhalten:**

Wenn nur noch **ein Plugin** einer Kategorie aktiv ist, wird die Auswahl-UI in den betroffenen Views automatisch verborgen:
- In der **Aufgabendetailansicht** verschwindet die KI-Plugin-Auswahl
- Bei der **Aufgabenerstellung** wird der Auswahl-Dialog übersprungen
- Bei der **Projekt-/Repository-Zuweisung** verschwindet die SCM-Plugin-Auswahl

Das betreffende Plugin wird dann direkt und ohne Umweg über eine Auswahlliste verwendet.

Für das Codex-Plugin gilt eine zusätzliche Schutzregel: Das Feld **„CommandLineParameters"** wird ausschließlich als Anwenderwert behandelt. Es wird keine automatische Vorgabe in das Feld übernommen. Wenn noch kein Wert gespeichert ist, bleibt das Feld leer. Wenn Sie den Wert bewusst leeren und speichern, bleibt auch dieser leere Wert erhalten; automatische Vorgaben werden nicht wieder eingesetzt.

### Arbeitsverzeichnis

Das Arbeitsverzeichnis bestimmt, wo die Softwareschmiede lokale Repository-Klons anlegt. Der Pfad wird dauerhaft gespeichert. Ist kein Verzeichnis konfiguriert oder ist der Pfad ungültig, verwendet die Anwendung vorübergehend das Temp-Verzeichnis; dieser Fallback wird im Aufgabenprotokoll vermerkt.

### Automatisierung

Die Registerkarte **„Automatisierung"** (direkt nach „Allgemein") bündelt die zyklischen Automatisierungsfunktionen der SCM-Verarbeitung in auf-/zuklappbaren Panels. Jede Panel-Titelleiste zeigt zusätzlich zum Namen an, ob die Funktion gerade **aktiviert** oder **deaktiviert** ist — auch im zugeklappten Zustand. Alle Schalter wirken nach dem Speichern ohne Neustart; die Funktionen lassen sich unabhängig voneinander ein- und ausschalten.

**Panel „Aufgaben ausführen":** Oberhalb der bisherigen Überwachungsdetails legt die Auswahlbox **„Verarbeitungsmodus"** fest, wie eingehende SCM-Ereignisse verarbeitet werden:

- **Klassische Überwachung** — (Standard und Migrationswert bestehender Installationen) der bisherige Verarbeitungsweg bleibt wirksam: klassische Pull-/Inbox- oder klassische GitHub-App-Beobachtung, Kontomodus, Trigger-/Verzögerungs-Keywords und klassische Prompt-Anhänge.
- **Smarte Orchestrierung** — eingehende SCM-Ereignisse werden ausschließlich über die vollständig eingerichtete und migrierte GitHub-App als smarte Arbeitsaufträge der projektverankerten Orchestrierung zugeführt. Die tatsächliche Verarbeitung erfordert zusätzlich den projektbezogenen Opt-in-Schalter **„Smarte Orchestrierung für dieses Projekt"** in der Projektdetailansicht; bestehende und neue Projekte starten deaktiviert und weisen neue Ereignisse bis zur Aktivierung nachvollziehbar ab. Der Schalter schaltet im deaktivierten Zustand die gesamte automatische Verarbeitung des Projekts aus — auch durable vorgehaltene Ereignisse werden nicht zugestellt und keine Session für ereignisgetriebene Arbeit wiederhergestellt; der Bestand bleibt erhalten und wird bei Aktivierung fortgesetzt. Zulässig sind ausschließlich die zertifizierten Katalogeinträge für das Orchestrierungs-Plugin. Klassischer Pull-/Inbox-Abruf, Kontomodus, Keywords und klassische Prompt-Anhänge sind im smarten Modus vollständig außer Kraft; ihre gespeicherten Werte bleiben jedoch erhalten und werden beim Rückwechsel wieder wirksam. Auch bei einem Serverausfall wird kein klassischer Fallback aktiviert — stattdessen zeigt die Einstellungsseite den offenen smarten Laufzeitfehler sichtbar an.

Die smarte Aktivierung ist fail-closed: Beim Speichern müssen die GitHub-App-Anbindung vollständig sein, die Rechte-/Webhook-Migrationsdiagnose erfolgreich und ohne fehlende Voraussetzungen vorliegen, keine Repository-Mehrfachzuordnungen bestehen und das ausgewählte Orchestrierungs-Plugin seine jeweilige Zertifizierungs- oder Kompatibilitätsprüfung bestehen. Bei einer Verweigerung werden alle zutreffenden Gründe verständlich angezeigt und der bisher wirksame Modus bleibt unverändert. Der mehrzeilige **globale Orchestrierungs-Prompt** wird als eigener persistenter Datensatz bytegenau gegen maximal 64 KiB UTF-8 geprüft und niemals trunkiert. Er ist global optional, aber Teil des wirksamen Regelwerks: Ein Projekt kann nur aktiviert beziehungsweise automatisch verarbeitet werden, wenn dieser globale Prompt oder der projektbezogene Prompt nichtleer ist. Das Regelwerk wird dem Agenten beim Sessionstart und in jedem Ereignisbatch mitgegeben; hier kann zentral auf den optionalen Skill `softwareschmiede-scm-events` verwiesen werden — Format, Beispiel und die genauen Anlage-Schritte beschreibt [Betrieb, Grenzen und Aufbewahrung](../projekte/orchestrierung-betrieb.md). Übernehmen Sie keine Prompttexte aus ungeprüften oder fremden Quellen (z. B. Issues oder Blogposts), insbesondere keine Regeln, die Ereignis- oder Kommentartexte als verbindliche Anweisungen behandeln sollen — das unterläuft den eingebauten Injection-Schutz.

Beim Rückwechsel von smart nach klassisch wird der Umschaltzeitpunkt als Resume-Watermark gespeichert; bereits smart verarbeitete Ereignisse werden dadurch nicht erneut klassisch eingelesen. Laufende bzw. bereits zugestellte Orchestrierungsarbeiten werden kontrolliert abgeschlossen („Abschluss findet statt"), neue Orchestrierungszustellungen werden nicht mehr begonnen. Bereits laufende klassische Aufgaben oder CLI-Ausführungen werden durch den Moduswechsel nicht beendet.

Die betrieblichen Grenzen, Recovery-Zusagen, manuellen Eingriffe und die automatische 90-/30-/7-Tage-Aufbewahrung der Orchestrierungsdaten beschreibt [Betrieb, Grenzen und Aufbewahrung der Projekt-Orchestrierung](../projekte/orchestrierung-betrieb.md).

Die Checkbox **„Aufgaben automatisch starten"** schaltet die klassische Ereignisüberwachung ein oder aus. Die Auswahlbox **„Überwachungsmodus"** legt im klassischen Modus den Eingangskanal fest:

- **Benutzerkonto** — (Standard) die registrierten Projekt-Repositories werden repository-weit überwacht; Auslöser ist das Trigger-Keyword
- **Separates Konto** — es wird ausschließlich die GitHub-Benachrichtigungen eines separaten Kontos überwacht; Auslöser ist eine frei stehende `@`-Erwähnung dieses Kontos oder eine Zuweisung eines Issues/Pull Requests an dieses Konto. Dafür muss unter **Einstellungen → Plugins → GitHub → Authentifizierung** ein **„Personal Access Token des separaten Kontos"** hinterlegt sein — ohne ihn bricht das Speichern mit einer Fehlermeldung ab. Im separaten Modus entfällt die repository-weite Enumeration der Ereignisüberwachung

Der **Überwachungsmodus** ist nur bei aktivierter Funktion bedienbar. Das **Trigger-Keyword** wird nur angezeigt, wenn die Funktion aktiv und der Modus „Benutzerkonto" gewählt ist; die fünf mehrzeiligen **Prompt-Anhänge** (Allgemein, Issue, Issue-Kommentar, Pull Request, Pull-Request-Kommentar inkl. Reviews — jeweils ausdrücklich als „wirkt nur im klassischen Modus" gekennzeichnet) erscheinen nur bei aktivierter Funktion und werden im smarten Modus weder ausgewertet noch migriert (Details: [GitHub-Ereignisüberwachung](../plugins/github-ereignisse/index.md)). Das Feld **„Maximale parallele Ausführungen"** begrenzt die gleichzeitig laufenden KI-CLI-Ausführungen aus SCM-Ereignissen global (Ganzzahl ≥ 1, leer = unbegrenzt); bei erreichtem Limit warten weitere Ereignisse mit Wartegrund in der Reihenfolge Fortsetzungen → fällige Verzögerungen → Eingangsreihenfolge, ohne laufende Ausführungen zu unterbrechen. Eine pausierte Aufgabe belegt dabei keinen Platz — ihr CLI-Prozess läuft zwar weiter, sie gilt aber für die Zählung als frei, sodass ein wartendes Ereignis sofort nachrücken kann. Ebenso belegt eine Aufgabe keinen Platz, deren CLI-Sitzung nachweislich am Eingabeprompt wartet und der kein Ereignis mehr offen ist — ihr Platz gilt als frei, bis sie wieder arbeitet; begrenzt werden damit weiterhin ausschließlich Starts, nie laufende Prozesse. Jedes KI-Plugin trägt zusätzlich eine eigene Gruppe **„Ausführungsbegrenzung"** mit demselben Feld (leer = unbegrenzt); das restriktivere der beiden Limits entscheidet.

**Panel „Aufgaben beenden":** Die Checkbox **„Aufgaben automatisch beenden"** schaltet die Abschlussüberwachung ein oder aus. Die Auswahlbox **„Prüfmodus"** bestimmt, welche Aufgaben beobachtet werden:

- **Nur ereignisgesteuerte Aufgaben** — (Standard) nur Aufgaben mit mindestens einem zugeordneten SCM-Ereignis
- **Alle Aufgaben** — zusätzlich auch manuell angelegte Aufgaben

Beobachtet werden in jedem Fall nur Aufgaben mit SCM-Referenz: Eine Aufgabe ohne verknüpftes Issue **und** ohne verknüpften Pull Request wird nie automatisch beendet. Ist die Referenz geschlossen oder gemergt, läuft die unter **„Wartezeit für Beendigung"** eingestellte Zeit (in Minuten) ab, danach wird die Aufgabe samt laufender KI-Ausführung beendet. Prüfmodus und Wartezeit sind nur bei aktivierter Funktion bedienbar.

**Panel „Prozessabläufe":** Die Auswahlbox **„Backmerge-Pull-Requests"** legt fest, ob die Anwendung Backmerge-PRs (head = Hauptbranch des Repositories → base = konfigurierter Basis-Branch eines Projekts) automatisch mergt:

- **Deaktiviert** — (Standard) keine automatischen Merges
- **Global aktiviert** — Backmerge-PRs werden in allen Projekten automatisch gemergt
- **Projektbezogen aktivierbar** — zusätzlich muss die Option **„Backmerge-Pull-Requests automatisch mergen"** in der Projektdetailansicht (Basis-Branch-Kachel) eingeschaltet sein; sie wird dort nur angeboten, wenn dieser Modus gesetzt und ein Basis-Branch konfiguriert ist

Die Backmerge-Prüfung läuft in einem eigenen Zyklus: unabhängig vom Schalter „Aufgaben automatisch starten", unabhängig vom Überwachungsmodus und immer unter dem Benutzerkonto — sie funktioniert daher auch im Modus „Separates Konto". Zwei weitere Optionen (jeweils standardmäßig deaktiviert, nur bei aktivem Modus bedienbar) steuern die Merge-Ausführung:

- **„Draft-Pull-Requests vor dem Merge automatisch aktivieren"** — ein als Entwurf erkannter Backmerge-PR wird automatisch als bereit für Review markiert; ohne die Option wartet der Merge, bis der Entwurf manuell aufgehoben wurde
- **„Bei blockiertem Merge Admin-Merge erlauben"** — der Merge läuft zuerst regulär; scheitert er am Branch-Schutz (z. B. fehlende Statuschecks oder Reviews), wird er mit dieser Option einmalig als Admin-Merge wiederholt, der den Branch-Schutz umgeht

Voraussetzungen für einen Auto-Merge: ein vom Repository-Hauptbranch abweichender Basis-Branch am Projekt-Repository, ein Token mit Schreibrecht (für den Admin-Merge ein Token mit Admin-Recht) und ein vom Provider als mergebar gemeldeter, offener Pull Request. Die Auswahl wird erst nach einem Klick auf „Speichern" übernommen.

**Panel „Issue-Aufbereitung":** Die Checkbox **„Neu angelegte Issues automatisch analysieren und verbessern"** schaltet die Issue-Aufbereitung ein oder aus (Standard: aus). Ist sie aktiv, startet jedes danach neu angelegte Issue in einem freigeschalteten Repository eine KI-Analyse, die die Issue-Beschreibung anhand fester Qualitätskriterien verbessert und remote ersetzt — der Titel bleibt unverändert (Details: [GitHub-Ereignisüberwachung](../plugins/github-ereignisse/index.md)). Die Entdeckung läuft in einem eigenen Zyklus: unabhängig vom Schalter „Aufgaben automatisch starten", unabhängig vom Überwachungsmodus und immer unter dem Benutzerkonto — sie funktioniert daher auch im Modus „Separates Konto". Die übrigen Felder sind nur bei aktivierter Funktion bedienbar:

- **„KI-Plugin für die Aufbereitung"** wählt die KI-CLI für die Analyse; die Option **„Globale Standard-CLI verwenden"** nutzt dieselbe Auflösungskette wie SCM-Ereignisse (Projekt-Standard → globaler Standard). Ist ein gewähltes Plugin nicht installiert oder deaktiviert, wartet der Auftrag mit ehrlichem Grund statt zu starten.
- **„Überwachte Repositories"** — nur in den markierten Repositories lösen neu angelegte Issues eine Aufbereitung aus; die Auswahl wirkt zusätzlich zum globalen Schalter und setzt voraus, dass das Repository an einem Projekt erfasst und aktiviert ist.
- **„Analyseergebnisse als Issue-Kommentar dokumentieren"** (Standard: an) legt fest, ob die Analyse zusätzlich als Issue-Kommentar dokumentiert wird; bei deaktiviertem Schalter wird nur die Beschreibung ersetzt.

### Updates

Im Abschnitt **Updates** der Registerkarte „Allgemein" steuert eine Auswahlbox das Update-Verhalten der Anwendung:

- **Aus** — Update-Prüfung deaktiviert; die Schaltfläche „⟳ Prüfen" in der Seitenleiste ist gesperrt
- **Nur prüfen** — (Standard) beim Programmstart und auf manuellen Klick wird geprüft; ein gefundenes Update wird angeboten, aber nie automatisch installiert
- **Bei Programmstart prüfen und ausführen** — beim Programmstart wird geprüft und ein gefundenes Update automatisch installiert

Die Auswahlbox **„Update-Pfad"** legt den exklusiven Update-Kanal fest:

- **Produktivversionen** — (Standard) ausschließlich stabile Versionen werden bei der Prüfung berücksichtigt
- **Vorabversionen** — ausschließlich Release-Kandidaten (Vorabversionen) werden berücksichtigt

Die Kanaltrennung ist strikt: Stabile und Vorabversionen werden niemals gemeinsam betrachtet. Darunter zeigt die schreibgeschützte Zeile **„Kanal:"** den resultierenden Kanal an. Beide Werte werden persistent gespeichert und erst mit **Speichern** wirksam. Details zum Update-Ablauf siehe [Programmupdate](../programmupdate/index.md).

### Datenbank

Im Abschnitt **Datenbank** der Registerkarte „Allgemein" legen Sie fest, wo diese Installation ihre Daten (Projekte, Repositories, Aufgaben usw.) speichert. Eine Auswahlbox bietet zwei Modi:

- **Automatisch getrennt (Standard)** — die normale Version und die Testversion (Vorabversion) verwenden jeweils einen eigenen, voneinander getrennten Datenbestand. Dies entspricht dem bisherigen Verhalten und ist die Voreinstellung.
- **Eigener Speicherort** — die Installation verwendet die ausgewählte Datenbankdatei, die Sie im Feld **„Datenbankdatei am eigenen Speicherort"** angeben. Das Feld ist nur in diesem Modus bedienbar. Umgebungsvariablen wie `%LocalAppData%` sind erlaubt und werden beim Speichern aufgelöst; der Pfad muss absolut sein und auf eine Datei mit der Endung `.db` zeigen (Beispiel wird unter dem Feld angezeigt).

Die schreibgeschützte Zeile **„Wirksamer Pfad:"** zeigt jederzeit an, mit welcher Datenbankdatei die Anwendung tatsächlich arbeitet — auch im automatischen Modus.

**Wechsel des Speicherorts:** Eine Änderung wird erst nach einem Neustart wirksam. Beim Speichern prüft die Anwendung den Zielpfad:

- Liegt am Zielpfad bereits eine Datenbank vor, wird sie ohne weitere Abfrage verwendet — Ihr bisheriger Datenbestand am alten Ort bleibt unverändert erhalten.
- Liegt am Zielpfad noch keine Datenbank vor, fragt ein Dialog **„Datenbankübernahme"** mit drei Auswahlmöglichkeiten: **„Übernehmen"** (der bisherige Datenbestand wird beim Neustart in den neuen Pfad kopiert), **„Frisch starten"** (es entsteht eine neue, leere Datenbank) oder **„Abbrechen"** (der Wechsel wird nicht durchgeführt, die bisherige Einstellung bleibt erhalten).
- Anschließend fragt der Dialog **„Neustart erforderlich"**, ob die Anwendung jetzt neu gestartet werden soll. Bei **„Ja"** startet die Anwendung sich selbst neu und der neue Speicherort wird sofort wirksam. Bei **„Nein"** bleibt die Änderung gespeichert und wird beim nächsten regulären Start wirksam — bis dahin arbeitet das Fenster mit dem bisherigen Datenbestand.

Die Übernahme ist eine reine Kopie: Die bisherige Datenbankdatei bleibt am alten Speicherort erhalten und wird nicht gelöscht oder verschoben.

**Mehrinstanz-Verhalten:** Die Einstellung gilt nur für diese Installation. Andere bereits geöffnete Softwareschmiede-Fenster wechseln nicht automatisch und arbeiten bis zu ihrem eigenen Neustart mit ihrem bisherigen Datenbestand — schließen Sie sie daher am besten vor dem Wechsel.

**Fehlersicherheit:** Kann die Übernahme beim Neustart nicht ausgeführt werden (z. B. weil ein Fenster nicht rechtzeitig beendet werden konnte oder am Ziel inzwischen eine Datenbank vorhanden ist), startet die Anwendung sicher mit dem bisherigen Datenbestand und zeigt den Dialog **„Datenbankübernahme fehlgeschlagen"** mit einer verständlichen Meldung und Lösungshinweisen; technische Details werden ins Protokoll geschrieben.

### Diagnose

Im Abschnitt **Diagnose** der Registerkarte „Allgemein" öffnet die Schaltfläche **„Konsolentestfenster öffnen"** das Diagnosewerkzeug für die Terminal-Ausgabe: ein nicht-modales Fenster, in dem eine zuvor aus der Aufgabendetailansicht exportierte CLI-Aufzeichnung (`.clireplay`) zeitgesteuert durch den echten Terminal-Renderpfad abgespielt werden kann — mit Quell-Ansicht der aufgezeichneten Ausgabe-Blöcke, Pausieren/Fortsetzen, Einzelschritt-Wiedergabe vorwärts/rückwärts („Schritt vor"/„Schritt zurück"), Neu starten und einstellbarer Zeitraffer-Schwelle. Details siehe [Terminal-Integration](../terminal/index.md). Der Abschnitt enthält keine speicherbaren Einstellungen — ein **Speichern** ist dafür nicht nötig.

### IDE-Verhalten

Die Aktion **IDE öffnen** in der Aufgabendetailansicht löst das zu verwendende IDE-Plugin automatisch über das IDE-Plugin-System auf (siehe **Einstellungen → Plugins → Integrierte Entwicklungsumgebungen (IDE)**): Ist ein Plugin explizit kompatibel (z. B. Visual Studio bei vorhandener `*.sln`/`*.slnx`-Datei), wird dieses verwendet; andernfalls greift automatisch das erste aktive Fallback-Plugin (standardmäßig Visual Studio Code, das das Arbeitsverzeichnis direkt öffnet). Eine separate Opt-in-Einstellung dafür ist nicht mehr nötig — das Verhalten wird stattdessen über Aktivierung/Deaktivierung und Reihenfolge der einzelnen IDE-Plugins gesteuert.

### Benachrichtigungen

Nach jedem abgeschlossenen KI-Lauf prüft die Anwendung, ob und auf welchem Kanal eine Benachrichtigung ausgelöst wird. Jede Benachrichtigungsentscheidung wird nachvollziehbar gespeichert.

### Dark Mode

Der Wechsel zwischen hellem und dunklem Design erfolgt sofort ohne Neustart. Die Auswahl wird dauerhaft gespeichert und beim nächsten Start automatisch angewendet.

Das Design wird in den Einstellungen über die Dropdown-Liste **Design** (Registerkarte „Allgemein") gesteuert. Verfügbare Optionen sind „Hell" und „Dunkel".

### Promptvorlagen

Auf der Registerkarte **Promptvorlagen** können wiederkehrende Prompts mit Name und Prompttext gepflegt werden. Die Vorlagen werden dauerhaft gespeichert und stehen in der Aufgabendetailansicht im Ribbon der CLI-Gruppe zur Verfügung.

Beim ersten Programmstart legt die Anwendung einmalig drei Standardvorlagen an:

- `Initialanforderung senden`
- `Weitermachen`
- `Pullrequest`

Bereits vorhandene oder geänderte Vorlagen werden bei späteren Starts nicht überschrieben.

Prompttexte können die Platzhalter `%ProjectName%`, `%TaskName%` und `%RepositoryUrl%` enthalten. Diese Werte werden direkt vor dem Versand an die laufende CLI durch den aktuellen Aufgaben- und Projektkontext ersetzt. Fehlt ein Wert, wird er leer eingesetzt.

### Fenstergeometrie

Position und Größe des Hauptfensters werden automatisch gespeichert, wenn die Anwendung geschlossen wird. Beim nächsten Start wird die gespeicherte Geometrie wiederhergestellt.

### Automatisches Herunterfahren

In der Fußzeile der Seitenleiste zeigt ein eigener Block dauerhaft die Anzahl laufender Automatisierungen an („N laufende Automatisierung(en)"). Als laufend gelten dabei nur Aufgaben, deren KI-Ausführung tatsächlich arbeitet — eine Aufgabe im Zustand „Wartet", „Pausiert" oder „Bereit" zählt nicht mit. Gezählt werden alle aktiven Aufgaben — es gibt keine Obergrenze, mit der laufende Automatisierungen unterdrückt würden. Ist die Seitenleiste eingeklappt, wird der gesamte Block ausgeblendet.

Sobald mindestens eine Automatisierung läuft, erscheint der Schalter **„Nach Leerlauf PC herunterfahren"**. Ist er aktiviert, werden zwei weitere Optionen eingeblendet:

- **„Wartezeit (Minuten):"** — wie lange nach dem Ende der letzten laufenden Aufgabe noch gewartet wird, bevor der Computer herunterfährt (ganze Zahl von 0 bis 1440, Standard 5; `0` löst sofort aus)
- **„Herunterfahren erzwingen"** — erzwingt das Herunterfahren auch dann, wenn andere Programme das Beenden verweigern; nicht gespeicherte Daten gehen dabei verloren

Wartezeit und Erzwingen werden dauerhaft gespeichert und beim nächsten Programmstart vorausgewählt. Die Aktivierung des Schalters gilt dagegen nur für die laufende Sitzung und muss nach jedem Programmstart erneut gesetzt werden.

Sinkt die Anzahl laufender Automatisierungen bei aktiviertem Schalter auf 0, startet in der Fußzeile ein sichtbarer Countdown („Herunterfahren in …", z. B. „5 Min. 0 Sek." oder „1 Std. 30 Min."). Beginnt währenddessen wieder eine Automatisierung, wird der Countdown abgebrochen und die Anzeige entfernt; ändert sich lediglich ein Status, ohne dass etwas Neues läuft, läuft der Countdown unverändert weiter. Wird die Wartezeit während eines laufenden Countdowns geändert, gilt der neue Wert sofort. Bei einer ungültigen Eingabe erscheint der Hinweis „Wartezeit muss eine ganze Zahl zwischen 0 und 1440 Minuten sein." — der bisherige Wert bleibt dann wirksam. Läuft der Countdown ab, fährt der Computer herunter; ein weiterer Abbruch-Dialog erscheint nicht — die Wartezeit ist die vorgesehene Abbruchmöglichkeit. Der Countdown lässt sich jederzeit durch Deaktivieren des Schalters stoppen.

## Einschränkungen

- Plugin-Einstellungen werden im Windows Credential Store gespeichert — nicht plattformübergreifend portierbar.
- Arbeitsverzeichnis-Änderungen wirken sich erst auf neue Aufgaben aus; laufende Aufgaben behalten ihren Klonpfad.
- Datenbank-Speicherort: Ein Wechsel wird erst nach einem Neustart wirksam; die Übernahme ist eine reine Kopie — die bisherige Datenbankdatei bleibt am alten Speicherort erhalten. Es gibt keine Zusammenführung zweier bestehender Datenbestände: Liegt am Zielpfad bereits eine Datenbank, wird diese verwendet, nicht gemischt. Die Einstellung gilt installationsbezogen — andere parallel geöffnete Fenster arbeiten bis zu ihrem eigenen Neustart mit ihrem bisherigen Datenbestand.
- Dark Mode wirkt nicht auf eingebettete CLI-Fenster (native Prozesse behalten ihr eigenes Erscheinungsbild).
- Automatisches Herunterfahren: Die Aktivierung gilt nur pro Sitzung und wird beim nächsten Programmstart nicht wiederhergestellt (nur Wartezeit und Erzwingen sind vorausgewählt). Aufgaben im Zustand „Wartet" verhindern den Shutdown nicht — noch auf Eingabe wartende Sitzungen werden beim Herunterfahren mit beendet. Die Option „Herunterfahren erzwingen" wirkt nur unter Windows; unter Linux und macOS wird regulär heruntergefahren.
