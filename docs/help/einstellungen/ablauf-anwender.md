← [Zurück zur Übersicht](index.md)

# Einstellungen — Ablauf für Anwender

## Einstellungen öffnen

1. Klicken Sie im Hauptmenü auf **Einstellungen** oder nutzen Sie den Zugang über die Menüleiste
2. Das Einstellungsfenster öffnet sich mit mehreren Registerkarten

## Allgemein (Registerkarte)

### Design ändern

1. Öffnen Sie die Registerkarte **Allgemein**
2. Wählen Sie unter **Design** eine Option:
   - **Hell** — heller Modus mit hellen Hintergründen
   - **Dunkel** — dunkler Modus mit dunklen Hintergründen
3. Die Änderung wird sofort sichtbar
4. Klicken Sie **Speichern**, um die Einstellung zu persisieren

### Arbeitsverzeichnis einstellen

1. Öffnen Sie die Registerkarte **Allgemein**
2. Geben Sie unter **Arbeitsverzeichnis** einen lokalen Pfad ein, z. B. `C:\Projekte`
3. Dieses Verzeichnis wird verwendet, um geklonte Repositories zu speichern
4. Klicken Sie **Speichern**

> **Hinweis:** Änderungen am Arbeitsverzeichnis wirken sich nur auf neue Aufgaben aus. Bereits gestartete Aufgaben behalten ihren ursprünglichen Klonpfad.

### Update-Verhalten einstellen

1. Öffnen Sie die Registerkarte **Allgemein**
2. Wählen Sie im Abschnitt **Updates** in der Auswahlbox einen Modus:
   - **Aus** — keine Update-Prüfung
   - **Nur prüfen** — prüfen und Update anbieten (Standard)
   - **Bei Programmstart prüfen und ausführen** — beim Programmstart prüfen und ein gefundenes Update automatisch installieren
3. Wählen Sie in der Auswahlbox **„Update-Pfad"** den Update-Kanal:
   - **Produktivversionen** — nur stabile Versionen (Standard)
   - **Vorabversionen** — nur Release-Kandidaten/Vorabversionen; die Anzeige **„Kanal:"** darunter zeigt den resultierenden Kanal
4. Klicken Sie **Speichern**

> **Hinweis:** Werden die Update-Einstellungen geändert, während ein Update angeboten wird oder ein Update-Vorgang läuft, wird das Angebot zurückgenommen bzw. der Vorgang abgebrochen. Details zum Update-Ablauf finden Sie in der [Programmupdate-Dokumentation](../programmupdate/index.md).

### Datenbank-Speicherort ändern

1. Öffnen Sie die Registerkarte **Allgemein**
2. Wählen Sie im Abschnitt **Datenbank** in der Auswahlbox einen Modus:
   - **Automatisch getrennt (Standard)** — normale Version und Testversion verwenden jeweils einen eigenen Datenbestand
   - **Eigener Speicherort** — die Installation verwendet die von Ihnen angegebene Datenbankdatei
3. Bei **Eigener Speicherort** geben Sie im Feld **„Datenbankdatei am eigenen Speicherort"** den Pfad zur Datenbankdatei ein, z. B. `%LocalAppData%\Softwareschmiede\softwareschmiede.db` — Umgebungsvariablen werden beim Speichern aufgelöst. Der Pfad muss absolut sein und auf eine `.db`-Datei zeigen
4. Prüfen Sie bei Bedarf die schreibgeschützte Zeile **„Wirksamer Pfad:"** — sie zeigt, mit welcher Datenbankdatei die Anwendung aktuell arbeitet
5. Klicken Sie **Speichern**
6. Liegt am Zielpfad noch keine Datenbank vor, erscheint der Dialog **„Datenbankübernahme"**:
   - **Übernehmen** — der bisherige Datenbestand wird beim Neustart in den neuen Pfad kopiert
   - **Frisch starten** — es entsteht eine neue, leere Datenbank
   - **Abbrechen** — der Wechsel wird nicht durchgeführt; die bisherige Einstellung bleibt erhalten
7. Bestätigen Sie im Dialog **„Neustart erforderlich"** mit **Ja** für einen sofortigen Neustart oder mit **Nein**, um später selbst neu zu starten — in beiden Fällen ist die Änderung gespeichert und wird erst nach einem Neustart wirksam

> **Hinweis:** Liegt am Zielpfad bereits eine Datenbank vor, wird diese ohne Abfrage verwendet — es erfolgt keine Kopie und keine Zusammenführung der Datenbestände. Die bisherige Datenbankdatei am alten Speicherort wird nie gelöscht oder verschoben. Schließen Sie andere geöffnete Softwareschmiede-Fenster vor dem Wechsel — sie arbeiten bis zu ihrem eigenen Neustart mit ihrem bisherigen Datenbestand.

### Konsolentestfenster öffnen (Diagnose)

1. Öffnen Sie die Registerkarte **Allgemein**
2. Klicken Sie im Abschnitt **Diagnose** auf **Konsolentestfenster öffnen**
3. Das Fenster „Konsolentest" öffnet sich als eigenes Fenster — die Anwendung bleibt parallel bedienbar
4. Laden Sie darin eine zuvor exportierte `.clireplay`-Aufzeichnung und spielen Sie sie zur Analyse der Terminal-Ausgabe ab

> **Hinweis:** Die Aufzeichnung exportieren Sie zuvor in der Aufgabendetailansicht über den Button **Aufzeichnung exportieren** (Ribbon-Gruppe „CLI"). Details zur Bedienung des Fensters finden Sie im [Ablauf für Anwender der Terminal-Integration](../terminal/ablauf-anwender.md).

## Automatisierung (Registerkarte)

Die Registerkarte **Automatisierung** (direkt nach **Allgemein**) bündelt den Verarbeitungsmodus und die zyklischen Automatisierungsfunktionen in auf-/zuklappbaren Panels. Jede Panel-Titelleiste zeigt den wirksamen Schaltzustand an — auch im zugeklappten Zustand. Alle Schalter wirken nach dem **Speichern** ohne Neustart.

### Verarbeitungsmodus wählen (Panel „Aufgaben ausführen")

1. Öffnen Sie die Registerkarte **Automatisierung** und klappen Sie das Panel **Aufgaben ausführen** auf
2. Wählen Sie unter **Verarbeitungsmodus** entweder:
   - **Klassische Überwachung** — der bisherige Standardweg mit repository-/postfachbezogener Überwachung und Aufgabenstarts
   - **Smarte Orchestrierung** — projektverankerte Verarbeitung durch das zertifizierte Orchestrierungs-Plugin (GitHub Copilot CLI oder Devin ACP) über die GitHub-App
3. Bei **Smarte Orchestrierung** wählen Sie das angezeigte zertifizierte Orchestrierungs-Plugin und pflegen den mehrzeiligen **globalen Orchestrierungs-Prompt** (maximal 64 KiB UTF-8). Er ist projektübergreifend optional, aber wirksam erforderlich: Ein Projekt kann nur orchestriert werden, wenn dieser globale Prompt oder sein projektbezogener Prompt nichtleer ist. Hier kann auch zentral auf den optionalen Skill `softwareschmiede-scm-events` verwiesen werden.
4. Klicken Sie **Speichern**
5. Ist eine Voraussetzung nicht erfüllt, erscheinen alle erkannten Gründe als verständliche Fehlermeldung. Der bisher wirksame Modus bleibt dann unverändert; beheben Sie die genannten Punkte (vollständige GitHub-App, erfolgreiche Rechte-/Webhook-Migration, keine Repository-Mehrfachzuordnungen, zertifizierte native Copilot CLI bzw. bestandene Devin-Kompatibilitätsprobe) und speichern Sie erneut
6. Öffnen Sie nach erfolgreicher globaler Aktivierung jedes gewünschte Projekt und wählen Sie im Block **„Smarte Orchestrierung für dieses Projekt"** die Schaltfläche **„Aktivieren"**. Ist weder global noch projektbezogen ein Regelwerk eingetragen, wird die Aktivierung mit einem konkreten, behebbaren Befund verweigert. Ohne diesen projektbezogenen Opt-in bleibt das Projekt deaktiviert: Neue Ereignisse werden nachvollziehbar abgelehnt statt verarbeitet, und auch bereits vorgehaltene Arbeit wird weder zugestellt noch über einen Neustart wiederhergestellt, bis der Schalter aktiviert wird.

> **Hinweis:** Im smarten Modus sind Kontomodus, Trigger-Keyword, klassische Prompt-Anhänge und klassischer Pull-/Inbox-Abruf außer Kraft und werden ausgeblendet. Die fünf `scm.prompt.append.*`-Felder sind im klassischen Modus ausdrücklich als „wirkt nur im klassischen Modus" gekennzeichnet; im smarten Modus werden sie weder ausgewertet noch migriert. Die gespeicherten Werte bleiben erhalten und stehen nach einem Rückwechsel wieder unverändert zur Verfügung. Ein offener smarter Laufzeitfehler wird im selben Bereich angezeigt; er erzeugt niemals einen klassischen Fallback. Beim Rückwechsel nach klassisch werden bereits zugestellte Orchestrierungsarbeiten kontrolliert abgeschlossen und smart verarbeitete Ereignisse nicht erneut klassisch verarbeitet.

#### Orchestrierungs-Plugin auswählen (Copilot oder Devin)

Die Auswahlliste des Orchestrierungs-Plugins enthält zwei zertifizierte Optionen:

- **GitHub Copilot CLI (1.0.125)** — versionsfest zertifiziert: Zulässig ist ausschließlich die native Installation in genau dieser zertifizierten Version; das Versionslabel im Eintrag zeigt die geforderte Version.
- **Devin ACP** — kompatibilitätsbasiert zertifiziert: Es gibt keine feste Versionsnummer im Eintrag. Statt einer Versionsprüfung prüft eine **Aktivierungsprobe** beim Speichern die tatsächlich installierte Devin CLI auf die verbindlichen Kompatibilitätsbedingungen.

Ein kurzer Erklärtext unter der Auswahl beschreibt das jeweils gewählte Plugin: Bei Devin weist er auf die kompatibilitätsbasierte Zertifizierung, den Berechtigungsmodus „smart", die geheimnisfreie Inventarisierung Ihrer eigenen Devin-Konfiguration und den kontrollierten Neuaufbau nach CLI-Updates hin.

#### Wartezeit bei der Devin-Kompatibilitätsprobe

Wenn Sie mit ausgewähltem Plugin **Devin ACP** in den smarten Modus speichern, läuft zunächst die Aktivierungsprobe:

1. Es erscheint ein sichtbarer **Wartezustand** mit dem Hinweis, dass die Probe bis zu **ca. 3 Minuten** dauern kann — sie führt genau **einen kontrollierten Probe-Durchlauf** des Agenten aus (ein fester Probe-Prompt mit genau einem internen Werkzeugaufruf).
2. In dieser Zeit sind **Speichern** und der **Pluginwechsel gesperrt**.
3. Über die Schaltfläche **Probe abbrechen** können Sie die Probe kontrolliert beenden: Es wird dann **nichts gespeichert** — weder Modus noch Plugin-Auswahl noch andere Einstellungen ändern sich. Beim nächsten Speichern startet eine frische Probe.
4. War die Probe bereits kurz vorher erfolgreich, wird das Ergebnis kurzzeitig wiederverwendet und das Speichern geht ohne erneuten Probe-Durchlauf sofort weiter; ein fehlgeschlagener Versuch wird nur sehr kurz gespeichert, damit Sie nach einer Korrektur zügig erneut prüfen können.

> **Hinweis:** Die Probe prüft die tatsächliche Installation. Voraussetzung ist eine lokal installierte, nativ ausführbare Devin CLI mit eingerichteter Anmeldung (`devin auth login`) — siehe [Devin-Plugin: Installation](../plugins/devin-plugin/installation.md).

#### Verständliche Gate-Gründe bei Verweigerung

Wird die smarte Aktivierung verweigert, nennt die Fehlermeldung die erkannten Gründe in verständlicher Form, z. B.:

- die GitHub-App ist nicht vollständig eingerichtet oder die Rechte-/Webhook-Migration steht noch aus,
- mindestens ein Repository ist mehreren Projekten zugeordnet,
- bei Copilot: die native `copilot.exe` fehlt, ist ein Shim oder weicht von der zertifizierten Version ab,
- bei Devin: die Aktivierungsprobe ist fail-closed fehlgeschlagen — die Meldung nennt den führenden Prüfpunkt, etwa eine nicht auffindbare native Devin-Installation, fehlende oder ungültige Anmeldedaten, eine Namenskollision Ihrer eigenen MCP-Konfiguration mit dem internen Softwareschmiede-Namensraum oder einen Probe-Durchlauf ohne den erwarteten nicht-interaktiven Vertragswerkzeug-Aufruf,
- die **Abholfähigkeit der Arbeitsaufträge ist nicht nachgewiesen**: Beim Speichern führt die Anwendung einen Probe-Abruf der Pending-Schnittstelle des Status-Servers mit der deklarierten Consumer-Art der smarten Orchestrierung durch. Lehnt der Server diesen Abruf dauerhaft ab — typischerweise weil das hinterlegte Relay-Token nicht für die Consumer-Art „Smarte Orchestrierung" registriert ist oder widerrufen wurde — oder ist er vorübergehend nicht erreichbar, wird die Aktivierung verweigert. Die Meldung nennt die konkrete serverseitige Ursache und die Handlungsanleitung (siehe nächster Abschnitt). Es gibt kein „erfolgreich aktiviert" ohne nachgewiesene Abholfähigkeit.

In jedem Fall bleibt der bisher wirksame Modus und die bisher wirksame Plugin-Auswahl unverändert — es entsteht niemals ein halb umgeschalteter Zustand.

#### Relay-Token für die smarte Orchestrierung registrieren

Der smarte Modus holt Arbeitsaufträge mit derselben Remote-Status-Verbindung ab, mit der die Instanz auch ihren Status-Snapshot an die Remote-Übersicht sendet. Voraussetzung ist, dass das hinterlegte Relay-Token auf dem Status-Server für die Consumer-Art **„Smarte Orchestrierung"** registriert ist:

1. Öffnen Sie die **Server-Administration** des Status-Servers (Bereich Token-Verwaltung).
2. Stellen Sie entweder die Consumer-Art des bestehenden Tokens auf **„Smarte Orchestrierung"** um — sie gilt sofort und der Token-Wert selbst ändert sich nicht — oder erstellen Sie einen neuen Token dieser Art und hinterlegen den neuen Wert in den Einstellungen der Remote-Übersicht.
3. Der Snapshot-Versand an die Remote-Übersicht funktioniert mit beiden Token-Arten unverändert weiter; betroffen von der Consumer-Art ist ausschließlich der Abruf von Arbeitsaufträgen.

> **Hinweis:** Ein Token bedient immer genau eine Pull-Art. Wenn Sie später in den klassischen Modus zurückwechseln, muss die Consumer-Art des Tokens entsprechend wieder auf „Klassisch" stehen — andernfalls meldet der klassische Abruf dieselbe ehrliche Diagnose.

#### Laufzeitdiagnose des smarten Abrufs

Während der smarte Modus aktiv ist, meldet der Laufzeitstatus Störungen des Auftragsabrufs ehrlich und unterscheidbar:

- **Dauerhafte Ablehnung:** Lehnt der Server den Abruf dauerhaft ab (Consumer-Art-Konflikt, ungültiges oder widerrufenes Token), zeigt der Status die konkrete serverseitige Ursache und die Handlungsanleitung — die Meldung bleibt stehen, bis die Ursache behoben ist. Weitere Abrufe erfolgen dann **nicht im Minutentakt**, sondern in zunehmenden Abständen (2, 4, 8, 16, 32, höchstens 60 Minuten), damit eine funktionslose Konfiguration den Server nicht belastet. Dasselbe gilt, wenn die Abruf-Schnittstelle auf dem Server nicht gefunden wird (falsche Server-URL oder veralteter Server) oder der Server eine nicht unterstützte Protokollversion verwendet — beides heilt nicht durch Wiederholung. Korrigieren Sie das Token oder die Server-URL in den Einstellungen oder schalten Sie den Modus aus und wieder ein, endet die Wartezeit sofort und der nächste Versuch beginnt beim nächsten Minutentakt; nach einer rein serverseitigen Korrektur heilt die Diagnose spätestens nach Ablauf der aktuellen Wartezeit von selbst — ein Neustart ist nie erforderlich.
- **Vorübergehende Unerreichbarkeit:** Bei Netzwerkstörungen oder vorübergehenden Serverfehlern meldet der Status ehrlich „nicht erreichbar" und versucht es weiter im Minutentakt; sobald ein Abruf wieder gelingt, verschwindet der Fehlerzustand sichtbar.

In keinem Fall entsteht ein stiller oder automatischer Rückfall in die klassische Verarbeitung — der smarte Modus bleibt der deklarierte Zustand, bis Sie ihn selbst umstellen.

#### Nicht zugeordnete Ereignisse

Die Statuszeile **„Nicht zugeordnete Ereignisse"** bedeutet: Für mindestens ein eingegangenes SCM-Ereignis konnte kein Projekt gefunden werden, dem das betroffene Repository eindeutig zugeordnet ist. **Diese Ereignisse werden nicht verarbeitet** — es entsteht weder eine Aufgabe noch eine KI-Ausführung. Die Zeile ist also kein reiner Hinweis, sondern ein handlungsbedürftiger Zustand.

Typische Ursachen und die jeweilige Behebung:

- **Das Repository ist keinem Projekt zugeordnet:** Öffnen Sie das Projekt, zu dem das Repository gehört, und ordnen Sie das Repository dort im Abschnitt **„Repository"** zu. (Bei mehreren Installationen: auf der Installation, die das Projekt verwaltet.)
- **Das passende SCM-Plugin ist nicht aktiviert:** Die Meldung nennt das Plugin mit seinem Anzeigenamen. Aktivieren und richten Sie es unter **Einstellungen → Plugins** ein.
- **Mehrfachzuordnung (Konflikt):** Das Repository ist mehreren Projekten zugeordnet. Entfernen Sie die Zuordnung in allen bis auf ein Projekt — die Meldung beschreibt diesen Fall konkret.
- **Veraltete Repository-Adresse:** Nach einer Umbenennung oder Übertragung des Repositories beim Anbieter kann die hinterlegte Adresse nicht mehr passen. Prüfen Sie in der Projektverwaltung die Repository-Adresse und ordnen Sie das Repository gegebenenfalls erneut zu.

**Gesundung:** Nach der Behebung wird das Ereignis automatisch erneut zugestellt und die Meldung verschwindet von selbst — ohne Neustart und ohne manuelles Quittieren. Rechnen Sie dabei je nach bisheriger Versuchszahl mit einigen Minuten bis zu einer halben Stunde: Der Server bremst erneute Zustellversuche nach vorangegangenen Freigaben zunehmend aus, damit keine Instanz die Versuche in schneller Folge verbraucht. Eine Meldung, die in diesem Zeitraum nach Ihrer Korrektur stehen bleibt, ist also noch kein Sonderfall, sondern der normale Verzögerungsverlauf. War die maximale Versuchszahl des Auftrags auf dem Server allerdings bereits erreicht (terminaler Fehlerzustand), erfolgt keine automatische erneute Zustellung mehr: Dann muss der Auftrag zusätzlich in der **Server-Administration** (Fehlersicht der Ereignisse, Aktion **„Erneut freigeben"**) freigegeben werden. Meldungen, die auch nach Ablauf dieser Wartezeit dauerhaft stehen bleiben, sind daher fast immer ein Zeichen für diesen zweiten, serverseitigen Schritt.

#### Pluginwechsel im laufenden Betrieb

Wenn Sie im smarten Modus das Orchestrierungs-Plugin wechseln (z. B. von Copilot auf Devin) oder zwischen den Modi umschalten, läuft der Wechsel kontrolliert ab:

1. Laufende Orchestrierungs-Sitzungen des bisherigen Plugins werden zuerst **kontrolliert beendet** — ein laufender Prompt-Turn wird abgebrochen, nicht quittierte Arbeiten bleiben dauerhaft vorgehalten und werden mit einem Hinweis auf mögliche Teilbearbeitung erneut zugestellt.
2. Erst wenn alle alten Sitzungen beendet sind, wird die neue Auswahl wirksam; betroffene Projekte werden danach automatisch wieder angestoßen — ein neues Ereignis oder ein Neustart ist dafür nicht erforderlich.
3. Gelingt die kontrollierte Beendigung nicht vollständig, wird der Wechsel **abgebrochen**: Die bisherige Plugin-Auswahl bleibt wirksam, und die unter dem alten Plugin beendeten Projekte werden wieder angestoßen.
4. Während des Wechsels eintreffende Ereignisse gehen nicht verloren — sie werden nach dem Wechsel gebündelt nachgeliefert.

### Ereignisüberwachung einstellen (Panel „Aufgaben ausführen")

1. Öffnen Sie die Registerkarte **Automatisierung** und klappen Sie das Panel **Aufgaben ausführen** auf
2. Schalten Sie **Aufgaben automatisch starten** ein, damit die Anwendung GitHub-Issues und Pull Requests auf Anfragen überwacht
3. Wählen Sie im **Überwachungsmodus** den Eingangskanal:
   - **Benutzerkonto** — (Standard) die Projekt-Repositories werden repository-weit überwacht; Auslöser ist das **Trigger-Keyword** (Standard `$Softwareschmiede`), das nur in diesem Modus sichtbar ist
   - **Separates Konto** — es werden ausschließlich die GitHub-Benachrichtigungen eines separaten Kontos überwacht; Auslöser ist eine frei stehende `@`-Erwähnung dieses Kontos oder eine Zuweisung eines Issues/Pull Requests an dieses Konto. Dafür muss unter **Plugins → GitHub → Authentifizierung** ein **Personal Access Token des separaten Kontos** hinterlegt sein, sonst bricht das Speichern mit einer Fehlermeldung ab
4. Pflegen Sie bei Bedarf die mehrzeiligen **Prompt-Anhänge** (Allgemein, Issue, Issue-Kommentar, Pull Request, Pull-Request-Kommentar) — Texte, die bei der Zustellung an den Prompt angehängt werden; sie sind nur bei aktivierter Funktion sichtbar
5. Tragen Sie bei Bedarf unter **Maximale parallele Ausführungen** eine Ganzzahl ≥ 1 ein — so viele KI-CLI-Ausführungen aus SCM-Ereignissen dürfen höchstens gleichzeitig laufen; ein leeres Feld bedeutet unbegrenzt. Ist das Limit erreicht, warten weitere Ereignisse mit Wartegrund, bis ein Platz frei wird (Reihenfolge: Fortsetzungen vor fälligen Verzögerungen vor Eingangsreihenfolge); laufende Ausführungen werden nie unterbrochen — frei wird ein Platz auch, wenn eine laufende Aufgabe pausiert wird oder ihre CLI-Sitzung nachweislich am Eingabeprompt wartet und kein Ereignis mehr offen ist
6. Klicken Sie **Speichern**

> **Hinweis:** Der Überwachungsmodus ist nur bei aktivierter Funktion bedienbar. Details zum Verhalten finden Sie in der [GitHub-Ereignisüberwachung](../plugins/github-ereignisse/index.md).

### Abschlussüberwachung einstellen (Panel „Aufgaben beenden")

1. Öffnen Sie das Panel **Aufgaben beenden**
2. Schalten Sie **Aufgaben automatisch beenden** ein
3. Wählen Sie im **Prüfmodus**, welche Aufgaben beobachtet werden:
   - **Nur ereignisgesteuerte Aufgaben** — (Standard) nur Aufgaben mit mindestens einem SCM-Ereignis
   - **Alle Aufgaben** — zusätzlich auch manuell angelegte Aufgaben
4. Stellen Sie die **Wartezeit für Beendigung** in Minuten ein — so lange wartet die Anwendung nach dem erkannten Schließen/Mergen der Referenz, bevor die Aufgabe samt laufender KI-Ausführung beendet wird
5. Klicken Sie **Speichern**

> **Hinweis:** Beobachtet werden nur Aufgaben mit SCM-Referenz — eine Aufgabe ohne verknüpftes Issue und ohne verknüpften Pull Request wird nie automatisch beendet. Prüfmodus und Wartezeit sind nur bei aktivierter Funktion bedienbar.

### Backmerge einstellen (Panel „Prozessabläufe")

1. Öffnen Sie das Panel **Prozessabläufe**
2. Wählen Sie unter **Backmerge-Pull-Requests** den Modus:
   - **Deaktiviert** — (Standard) keine automatischen Merges
   - **Global aktiviert** — Backmerge-PRs werden in allen Projekten automatisch gemergt
   - **Projektbezogen aktivierbar** — zusätzlich muss die Option **„Backmerge-Pull-Requests automatisch mergen"** in der Basis-Branch-Kachel der Projektdetailansicht eingeschaltet sein
3. Aktivieren Sie bei Bedarf **„Draft-Pull-Requests vor dem Merge automatisch aktivieren"** (als Entwurf markierte Backmerge-PRs werden automatisch als bereit für Review markiert) und/oder **„Bei blockiertem Merge Admin-Merge erlauben"** (ein am Branch-Schutz gescheiterter regulärer Merge wird einmalig als Admin-Merge wiederholt)
4. Klicken Sie **Speichern**

> **Hinweis:** Die Backmerge-Prüfung läuft in einem eigenen Zyklus — unabhängig vom Schalter „Aufgaben automatisch starten" und immer unter dem Benutzerkonto, also auch im Überwachungsmodus „Separates Konto". Die beiden Merge-Optionen sind nur bedienbar, wenn der Backmerge-Modus nicht auf „Deaktiviert" steht.

## Plugins (Registerkarte) — IDE-Plugins

### IDE-Plugin aktivieren, deaktivieren oder priorisieren

1. Öffnen Sie die Registerkarte **Plugins**
2. Wählen Sie in der Liste **Integrierte Entwicklungsumgebungen (IDE)** ein Plugin aus (z. B. Visual Studio Code)
3. Aktivieren oder deaktivieren Sie es im Inhaltsbereich rechts über die Checkbox **Plugin aktiviert**
4. Passen Sie bei Bedarf die Auswahl-Priorität über die Pfeile **↑**/**↓** neben dem Plugin-Eintrag an
5. Klicken Sie **Speichern**

> **Hinweis:** Mindestens ein IDE-Plugin muss aktiv bleiben. Beim Klick auf **IDE öffnen** in der Aufgabendetailansicht wird automatisch das erste explizit kompatible Plugin verwendet (z. B. Visual Studio bei vorhandener `*.sln`-Datei); ist keines explizit kompatibel, öffnet automatisch das erste aktive Fallback-Plugin (standardmäßig Visual Studio Code) das Arbeitsverzeichnis — eine separate Opt-in-Einstellung dafür ist nicht mehr nötig.

## Plugins (Registerkarte) — SCM- und KI-Plugins

### Standard-Plugin auswählen und Plugin-Einstellungen pflegen

1. Öffnen Sie die Registerkarte **Plugins**
2. Wählen Sie links oben in den Dropdown-Feldern **Standard SCM-Plugin** bzw. **Standard KI-Plugin** das gewünschte Plugin (z. B. GitHub bzw. Claude)
3. Wählen Sie in den gruppierten Listen darunter das Plugin aus, dessen Einstellungen Sie bearbeiten möchten — die Felder des gewählten Plugins erscheinen im Inhaltsbereich rechts
4. Füllen Sie die angezeigten Felder aus — typischerweise ein **Authentifizierungs-Token** oder **API-Schlüssel** (bei Geheim-Feldern wird die Eingabe maskiert)
5. Klicken Sie **Speichern**

> **Hinweis:** Alle mit einem roten Sternchen (*) gekennzeichneten Felder sind Pflichtfelder und müssen ausgefüllt werden, bevor Sie speichern können. Über die Checkboxen in den Plugin-Listen aktivieren oder deaktivieren Sie einzelne Plugins — mindestens ein Plugin pro Kategorie muss aktiv bleiben. Die Einstellungswerte eines Plugins bleiben gespeichert, wenn Sie zu einem anderen Plugin wechseln.

### SCM-Authentifizierung einrichten (Beispiel GitHub)

1. Wählen Sie in der Liste **Quellcodeverwaltung** das Plugin **GitHub**
2. Kopieren Sie den Token von der Website des Anbieters (GitHub → Settings → Developer settings → Personal access tokens)
3. Fügen Sie den Token in das Feld **Personal Access Token** ein — die Eingabe wird maskiert
4. Füllen Sie weitere notwendige Felder aus (z. B. den **Personal Access Token des separaten Kontos**, wenn Sie den Überwachungsmodus „Separates Konto" verwenden möchten)
5. Klicken Sie **Speichern**

### KI-API-Schlüssel konfigurieren

1. Wählen Sie in der Liste **KI** das gewünschte KI-Plugin
2. Das erste Feld ist üblicherweise der **API-Schlüssel** oder **Authentifizierungs-Token**
3. Beschaffen Sie sich den Token:
   - Besuchen Sie die Website des KI-Anbieters (z. B. Anthropic, OpenAI)
   - Navigieren Sie zu Einstellungen → API-Schlüssel
   - Erstellen Sie einen neuen Schlüssel, falls noch nicht vorhanden
4. Kopieren Sie den Schlüssel (er wird oft nur einmal angezeigt!)
5. Fügen Sie ihn in das Geheim-Feld ein
6. Füllen Sie ggf. weitere Felder aus (z. B. Modell-Auswahl, Temperatur, Max. Tokens)
7. Klicken Sie **Speichern**

> **Hinweis:** Speichern Sie den API-Schlüssel an einem sicheren Ort. Die Anwendung speichert ihn verschlüsselt im Windows Credential Store, Sie können ihn aber nicht später abrufen.

### Parallele Ausführungen eines KI-Plugins begrenzen

1. Wählen Sie in der Liste **KI** das gewünschte KI-Plugin
2. Tragen Sie in der Gruppe **Ausführungsbegrenzung** im Feld **Maximale parallele Ausführungen** eine Ganzzahl ≥ 1 ein — leer bedeutet unbegrenzt (Platzhalter „unbegrenzt")
3. Klicken Sie **Speichern**

> **Hinweis:** Das Plugin-Limit gilt zusätzlich zum globalen Limit unter **Automatisierung → Aufgaben ausführen**; bei erreichtem Limit wartet das Ereignis mit Wartegrund, laufende Ausführungen werden nicht unterbrochen.

### Codex-CLI-Parameter konfigurieren

1. Wählen Sie in der Liste **KI** das Plugin **Codex CLI**
2. Tragen Sie im Feld **CommandLineParameters** nur die zusätzlichen Argumente ein, die Sie beim Start der Codex CLI verwenden möchten, z. B. `--model gpt-5`
3. Lassen Sie das Feld leer, wenn die Codex CLI ohne zusätzliche Argumente gestartet werden soll
4. Klicken Sie **Speichern**

Der gespeicherte Wert wird beim nächsten Öffnen unverändert angezeigt. Ein leer gespeichertes Feld bleibt leer; die Anwendung ergänzt für Codex keine automatischen Standardparameter.

## Promptvorlagen (Registerkarte)

### Promptvorlage anlegen

1. Öffnen Sie die Registerkarte **Promptvorlagen**
2. Klicken Sie auf **Hinzufügen**
3. Geben Sie einen **Namen** und den **Prompttext** ein
4. Klicken Sie **Speichern**

### Promptvorlage bearbeiten oder löschen

1. Öffnen Sie die Registerkarte **Promptvorlagen**
2. Ändern Sie Name oder Prompttext direkt in der Liste
3. Klicken Sie **Löschen**, wenn eine Vorlage entfernt werden soll
4. Klicken Sie **Speichern**, um die Änderungen dauerhaft zu übernehmen

### Platzhalter verwenden

Prompttexte können Platzhalter enthalten:

| Platzhalter | Bedeutung |
|-------------|-----------|
| `%ProjectName%` | Name des aktuellen Projekts |
| `%TaskName%` | Name der aktuellen Aufgabe |
| `%RepositoryUrl%` | URL des zugewiesenen Repositories |

Die Platzhalter werden erst beim Versand aus der Aufgabendetailansicht ersetzt.

## Speichern und Verwerfen

### Alle Einstellungen speichern

1. Nachdem Sie alle notwendigen Änderungen vorgenommen haben, klicken Sie in der Symbolleiste auf **Speichern**
2. Eine grüne Erfolgsmeldung bestätigt, dass die Einstellungen gespeichert wurden
3. Die Einstellungen werden persistent gespeichert und beim nächsten Start automatisch geladen

### Nicht gespeicherte Änderungen verwerfen

1. Klicken Sie auf die Schaltfläche **Verwerfen** in der Symbolleiste
2. Alle nicht gespeicherten Änderungen werden zurückgesetzt und die zuletzt gespeicherten Werte werden wiederhergestellt

## Automatisches Herunterfahren (Seitenleiste)

Der Auto-Shutdown wird nicht über die Einstellungsseite, sondern direkt in der Fußzeile der Seitenleiste gesteuert. Voraussetzung: Die Seitenleiste ist ausgeklappt — bei eingeklappter Navigation ist der Block ausgeblendet.

### Herunterfahren nach Leerlauf aktivieren

1. Starten Sie mindestens eine Aufgabe mit KI-Ausführung — in der Fußzeile erscheint die Anzeige „N laufende Automatisierung(en)" und darunter der Schalter **„Nach Leerlauf PC herunterfahren"**
2. Aktivieren Sie den Schalter — es werden zwei weitere Optionen eingeblendet:
   - **„Wartezeit (Minuten):"** — Verzögerung nach dem Ende der letzten laufenden Aufgabe (Standard: 5)
   - **„Herunterfahren erzwingen"** — Computer fährt auch herunter, wenn andere Programme das Beenden verweigern
3. Sobald keine Automatisierung mehr läuft, zeigt die Fußzeile den Countdown „Herunterfahren in …" an
4. Nach Ablauf fährt der Computer herunter

> **Hinweis:** Beginnt während des Countdowns wieder eine Aufgabe, stoppt der Countdown automatisch. Sie können ihn jederzeit durch Deaktivieren des Schalters abbrechen. Die Aktivierung gilt nur bis zum nächsten Programmstart — Wartezeit und „Herunterfahren erzwingen" bleiben dagegen gespeichert. Aufgaben im Zustand „Wartet" zählen nicht als laufend und verhindern das Herunterfahren nicht.

### Ungültige Wartezeit

**Symptom:** Unter dem Wartezeit-Feld erscheint der rote Hinweis „Wartezeit muss eine ganze Zahl zwischen 0 und 1440 Minuten sein."

**Lösung:**
1. Geben Sie eine ganze Zahl zwischen 0 und 1440 ein (0 = sofort herunterfahren)
2. Solange der Hinweis angezeigt wird, gilt der zuletzt gültige Wert weiter

## Fehlerbehebung

### Datenbankübernahme fehlgeschlagen

**Symptom:** Beim Programmstart erscheint der Dialog **„Datenbankübernahme fehlgeschlagen"** mit dem Hinweis, dass die Übernahme der bisherigen Datenbank in den neuen Speicherort nicht ausgeführt werden konnte.

**Ursache:** Die Anwendung konnte die Kopie beim Neustart nicht abschließen — etwa weil ein vorheriges Fenster nicht rechtzeitig beendet werden konnte oder am Zielspeicherort inzwischen bereits eine Datenbank vorhanden ist. Ihre Daten gehen dabei nicht verloren: Die Anwendung arbeitet sicher mit dem bisherigen Datenbestand weiter.

**Lösung:**
1. Schließen Sie alle Softwareschmiede-Fenster und starten Sie die Anwendung erneut
2. Bleibt der Fehler bestehen, öffnen Sie die Einstellungen und prüfen Sie im Abschnitt **Datenbank** den gewählten Speicherort — wählen Sie bei Bedarf einen anderen Speicherort
3. Technische Details zur Ursache finden sich im Protokoll der Anwendung

### Datenbankpfad wird beim Speichern abgelehnt

**Symptom:** Beim Speichern erscheint eine Fehlermeldung wie „Der Datenbankpfad muss ein absoluter Pfad sein", „Der Datenbankpfad muss auf eine Datei mit der Endung „.db" zeigen" oder „Das Zielverzeichnis … kann nicht erzeugt oder beschrieben werden".

**Lösung:**
1. Geben Sie einen vollständigen, absoluten Pfad zu einer Datei mit der Endung `.db` ein, z. B. `%LocalAppData%\Softwareschmiede\softwareschmiede.db` — Umgebungsvariablen sind erlaubt und müssen auf dem System definiert sein
2. Prüfen Sie, ob das Zielverzeichnis erzeugt und beschrieben werden kann (Schreibberechtigung, erreichbarer Netzpfad)
3. Korrigieren Sie die Eingabe und speichern Sie erneut — die bisherige Datenbankpfad-Einstellung bleibt bis zum erfolgreichen Speichern unverändert

### Validierungsfehler beim Speichern

**Symptom:** Beim Klick auf „Speichern" erscheint eine Fehlermeldung wie „Pflichtfeld darf nicht leer sein" oder „Feld muss eine gültige Ganzzahl sein".

**Lösung:**
1. Lesen Sie die Fehlermeldung sorgfältig — sie teilt mit, welches Feld problematisch ist
2. Überprüfen Sie:
   - Alle mit roten Sternchen (*) gekennzeichneten Felder sind gefüllt
   - Zahlenfelder enthalten tatsächlich nur Ziffern
   - URLs vollständige Adressen sind (z. B. https://...)
3. Füllen Sie das Feld korrekt aus und versuchen Sie erneut zu speichern

### Einstellungen werden nach dem Neustart nicht beibehalten

**Symptom:** Sie speichern die Einstellungen, aber beim Öffnen des Fensters später sind sie wieder auf alte Werte zurückgesetzt.

**Lösung:**
1. Stellen Sie sicher, dass Sie tatsächlich **Speichern** geklickt haben — achten Sie auf die grüne Erfolgsmeldung
2. Falls Sie auf **Verwerfen** geklickt haben, werden die Änderungen nicht gespeichert
3. Öffnen Sie die Einstellungen erneut und wiederholen Sie die Änderung mit explizitem Speichern

### Plugin-Einstellungen werden nicht angezeigt

**Symptom:** Sie wählen ein Plugin aus, aber es erscheinen keine Einstellungsfelder.

**Lösung:**
1. Das Plugin hat möglicherweise keine zusätzlichen Einstellungen — das ist zulässig
2. Überprüfen Sie in der Dokumentation des Plugins, ob es konfigurierbar ist
3. Stellen Sie sicher, dass das Plugin korrekt installiert ist
4. Laden Sie die Anwendung neu und versuchen Sie es erneut
