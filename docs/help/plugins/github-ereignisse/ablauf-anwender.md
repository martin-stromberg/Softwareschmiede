← [Zurück zur Übersicht](index.md)

# GitHub-Ereignisüberwachung — Ablauf für Anwender

## Voraussetzungen

- Das GitHub-Repository ist mit einer Aufgabe verknüpft; die Aufgabe enthält eine Issue- oder Pull-Request-Referenz.
- In **Einstellungen → Plugins → GitHub → Authentifizierung** ist ein gültiger **Personal Access Token** gespeichert, der auf das Repository zugreifen darf.
- Der Text enthält das Trigger-Keyword (Standard `$Softwareschmiede`, einstellbar unter **Einstellungen → Automatisierung → Aufgaben ausführen**) und stammt vom Repository-Owner oder dem GitHub-Actions-Konto des Repositories. Bei einer bearbeiteten Textfassung muss eine dieser Identitäten auch als Bearbeiter erkennbar sein. Im Überwachungsmodus **„Separates Konto“** gilt stattdessen: Der Repository-Owner oder eine Repository-Automatisierung über das GitHub-Actions-Konto erwähnt das separate Konto frei stehend als `@Kontoname`; das Trigger-Keyword ist dann nicht erforderlich. Gleichwertig dazu löst auch eine Zuweisung des Issues oder Pull Requests an das separate Konto aus — die Referenzbeschreibung trägt dann den Auftrag; als Zuweisende gelten der Repository-Owner, das separate Konto selbst und das GitHub-Actions-Konto. Voraussetzung ist ein unter **Einstellungen → Plugins → GitHub → Authentifizierung** hinterlegter Token des separaten Kontos.
- Für den optionalen Push-Weg über GitHub-App-Webhooks ist zusätzlich die **Remote-Übersicht** vollständig eingerichtet und der StatusServer nimmt die Webhooks entgegen; die SCM-Arbeitsauftragsabholung nutzt dann automatisch dieselbe Server-URL, dasselbe Relay-Token und dieselbe Instanz-ID.
- Die SCM-Ereignisüberwachung ist aktiviert (Checkbox „Aufgaben automatisch starten" unter **Einstellungen → Automatisierung → Aufgaben ausführen**, standardmäßig an). Ist sie deaktiviert, werden weder neue Ereignisse eingelesen noch bestehende automatisch zugestellt; die manuellen Aktionen in der Übersicht bleiben nutzbar.
- Für die automatische CLI-Verarbeitung werden derzeit Codex CLI, Claude CLI oder Devin CLI nur in einer unterstützten Version (Codex `v0.114.x`, Claude Code `v2.1.x`, Devin CLI `v3000.x`) und mit einem tatsächlich geprüften Schreibzugriff verwendet. Eine erkannte Version außerhalb des Bereichs lässt sich beim wartenden Ereignis ausdrücklich bestätigen; andere ausgewählte KI-Plugins können in der Ereignisverarbeitung wartend bleiben.
- Die CLI darf erlaubte Issue-/PR-Aktionen (Kommentar, Review, Merge inkl. Admin-Merge, Commit/Push, Schließen u. a.) selbst über `gh`/git ausführen: Die Sitzung erhält beim Start dieselbe GitHub-Anmeldung wie die Anwendung (Token aus **Einstellungen → Plugins → GitHub → Authentifizierung** als Prozessumgebung). Der Aktionsumfang bleibt durch die Token-/Repository-Berechtigungen begrenzt; `gh` muss auf dem Rechner erreichbar sein.
- Optional kannst du unter **Einstellungen → Automatisierung → Aufgaben ausführen** Prompt-Anhänge pflegen: Texte, die der Anwendung bei der Zustellung je Ereignisart angehängt werden (Allgemein gilt immer, dazu kommt der Anhang für Issue, Issue-Kommentar, Pull Request oder Pull-Request-Kommentar inklusive Reviews). So erhält die CLI z. B. Hinweise auf verfügbare Skills oder Bearbeitungsregeln, ohne dass sie in jedem GitHub-Kommentar stehen müssen. Leere Felder hängen nichts an; Trigger-Keyword und gespeicherter Ereignistext bleiben unverändert.

## Beobachtungsweg wählen (GitHub-App oder bisheriger Abruf)

Unter **Einstellungen → Automatisierung → Remote-Übersicht** wählst du im Feld
**„Beobachtungsweg für GitHub-Ereignisse"**, wie GitHub-Ereignisse die Anwendung erreichen:

- **„Bisheriger Abruf"** (Voreinstellung): Die App fragt GitHub selbst regelmäßig ab — so wie bisher.
- **„GitHub-App"**: GitHub meldet neue Ereignisse sofort über die eingerichtete GitHub-App an den Status-Server; die App holt sie dort ab, statt regelmäßig abzufragen.

Wichtig: Der regelmäßige Abruf für GitHub wird erst abgeschaltet, wenn die GitHub-App auf dem Status-Server **vollständig eingerichtet** ist (Schaltfläche **„GitHub-App einrichten…"** im selben Abschnitt). Solange die Einrichtung fehlt, unvollständig ist oder der Server nicht erreichbar ist, läuft der bisherige Abruf automatisch weiter — es gehen keine Ereignisse verloren, und der Hinweistext unter der Auswahl erklärt den aktuellen Zustand. Andere Anbieter (z. B. BitBucket) werden in beiden Fällen weiterhin regelmäßig abgefragt. Ereignisse, die in der Übergangszeit über beide Wege eintreffen, bearbeitet die Anwendung automatisch nur einmal. Das Auslösen per Trigger-Keyword oder Erwähnung funktioniert in beiden Einstellungen unverändert.

Der GitHub-App-Weg kann zusätzlich erweiterte Ereignisdaten (Zuweisungen, Schließ-/Wiedereröffnungszustände, Dependabot-Alerts und Workflow-Fehlschläge) zum Transport vorbereiten. Sie verändern die beschriebene klassische Verarbeitung noch nicht: Nur die bisherigen Text-/Erstellungsereignisse erscheinen als bearbeitbare SCM-Ereignisse; erweiterte Transportdaten werden ohne Fehler wieder freigegeben. Im Abschnitt **Ereignis-Migration** der Remote-Übersicht erkennst du, ob die GitHub-App für diese spätere Erweiterung bereits vollständig konfiguriert ist.

## Schritt-für-Schritt-Anleitung

### 1. Anfrage in GitHub schreiben

Schreibe das Trigger-Keyword (Standard `$Softwareschmiede`) in die Beschreibung, einen Kommentar oder Review-Text des verknüpften Issues oder Pull Requests. Ergänze die konkrete Bitte im selben Text.

> **Hinweis:** Im selben Text kannst du mit dem Verzögerungs-Keyword (Standard `#verzögert`, einstellbar unter Einstellungen → Automatisierung → Aufgaben ausführen) eine zeitversetzte Ausführung anfordern — etwa `#verzögert 30min`, `#verzögert 4h`, `#verzögert 2t`, `#verzögert 1w` oder `#verzögert m1` für den 1. eines Monats (bereits erreichte Tage zählen für den Folgemonat), maximal 32 Tage. Das Ereignis erhält dann den Status **Verzögert**, die Aufgabe wird bis dahin pausiert und der Empfang auf GitHub kommentiert; der Wartezustand übersteht Neustarts und blockiert den Auto-Shutdown. Eine ungültige Angabe wird auf GitHub begründet zurückgewiesen und die Anfrage regulär verarbeitet.

> **Hinweis:** Im Überwachungsmodus **„Separates Konto“** wird die Anfrage stattdessen ausgelöst, indem der Repository-Owner — oder ein Repository-Workflow über das GitHub-Actions-Konto — das separate Konto frei stehend als `@Kontoname` in der Beschreibung oder einem Kommentar erwähnt. Alternativ kann dem separaten Konto das Issue oder der Pull Request direkt zugewiesen werden: Dann trägt die Beschreibung den Auftrag (eine Erwähnung ist nicht nötig, eine leere Beschreibung erzeugt aber keine Aufgabe), und eine erneute Zuweisung derselben Referenz erzeugt eine weitere Anfrage an dieselbe Aufgabe. Benachrichtigungen zu Repositories, die nicht an einem Projekt erfasst und aktiviert sind, werden verworfen — ihre Anzahl erscheint in den Integrationshinweisen der Ereignisübersicht.

> **Hinweis:** Ein Kommentar, auf den dein Konto bereits reagiert hat — etwa mit der von der Anwendung gesetzten 👀-Reaktion oder einer manuell vergebenen Reaktion —, gilt als bereits bearbeitet. Auch ein späteres Bearbeiten dieses Kommentars löst keine neue Anfrage aus; schreibe stattdessen einen neuen Kommentar.

### 2. Eingang prüfen

Öffne links **SCM-Ereignisse**. Die Liste zeigt Aufgabe, Repository, Ursprung, Art, Eingangszeit und Status. Sie enthält sowohl lokal gelesene Ereignisse als auch über den StatusServer abgeholte SCM-Arbeitsaufträge; für dich ist kein Unterschied in der Bedienung sichtbar. Mit **Aktualisieren** lässt sich die Anzeige neu laden. Wähle einen Eintrag, um den vollständigen Text, die Ursprungsadresse und einen möglichen Wartegrund zu sehen.

### 3. Wartenden Eintrag öffnen

Wähle den Eintrag und klicke **Öffnen / CLI auswählen** oder drücke Enter. Wenn eine passende laufende CLI vorhanden ist, bestätigt ein Dialog die Übergabe an diese Sitzung. Andernfalls kannst du im Auswahlfenster eine aktivierte CLI auswählen. Ein abgebrochener Auswahlvorgang lässt den Eintrag wartend.

### 4. Wartenden Eintrag jetzt verarbeiten

Soll ein wartender Eintrag nicht auf den nächsten automatischen Versuch warten, wähle ihn und klicke **Jetzt verarbeiten…**. Ein Bestätigungsdialog („SCM-Ereignis jetzt verarbeiten") nennt den überstimmten Wartegrund und fasst die Tragweite zusammen: Reihenfolge, Zeitfristen, Aufgabenpause und Ausführungslimits gelten für diesen einen Versuch nicht; inhaltliche Prüfungen und Schutzregeln bleiben wirksam. Ein Abbruch des Dialogs ändert nichts. Nach der Bestätigung wählst du — wie beim Öffnen — gegebenenfalls eine CLI aus; danach läuft der Versuch sofort. Das Ergebnis zeigt der Status des Eintrags: Entweder geht die Verarbeitung wie gewohnt weiter (**Zugestellt**, **In Bearbeitung**, **Verarbeitet**), oder der Eintrag bleibt an einer Schutzprüfung wartend — dann meldet die Übersicht ausdrücklich „Zustellung erzwungen, aber weiterhin wartend: …" mit dem verbleibenden Grund.

> **Hinweis:** Die Schaltfläche erscheint nur an Einträgen, bei denen noch kein Versandversuch begonnen hat, und nicht bei entfernten, beendeten oder archivierten Aufgaben. Eine von dir gesetzte Aufgabenpause wird nur für diesen einen Versuch überstimmt, nicht aufgehoben — alle anderen Ereignisse der Aufgabe bleiben gesperrt.

### 5. Status prüfen oder erneut senden

Bei einem unklaren Ausgang klicke zuerst **Status erneut prüfen**. **Neu senden…** startet nur nach einer zusätzlichen Bestätigung einen neuen Versuch. Der Dialog weist darauf hin, dass der vorherige Versuch bereits verarbeitet worden sein könnte. Hat sich der Versuchszustand zwischen Anzeige und Klick geändert (z. B. weil ein anderer Versuch gestartet wurde), wird der Neuversand nicht ausgeführt — du erhältst dann die Meldung „Der Neuversand wurde nicht ausgeführt — der Versuchszustand hat sich geändert. Bitte erneut prüfen." statt einer stillen Reaktion.

### 6. Ereignis abbrechen

Ist ein Eintrag nicht mehr relevant (z. B. Anfrage hinfällig oder anderweitig erledigt), wähle ihn und klicke **Abbrechen…**. Nach einer kurzen Bestätigung erhält das Ereignis den Endstatus **Abgebrochen**: Es folgen keine weiteren Zustell- oder Prüfversuche und keine weiteren GitHub-Antworten. Eine bereits zugestellte, laufende CLI-Verarbeitung wird dadurch **nicht** beendet — sie läuft regulär weiter, nur die Ereignisverfolgung endet. Der Eintrag bleibt sichtbar und ist über den Filter **Abgebrochen** oder **Alle** auffindbar. Bereits verarbeitete oder abgebrochene Einträge können nicht erneut abgebrochen werden.

## Ergebnis

Die Liste zeigt den Verarbeitungsstatus. Bei erfolgreicher Bestätigung erhalten Kommentare und veröffentlichte Pull-Request-Reviews auf GitHub 👀; für Beschreibungen wird keine Reaktion gesetzt. Wartende Einträge zeigen den Grund, soweit er bekannt ist. Gehen zu einer Aufgabe mehrere Anfragen ein, werden sie grundsätzlich in Eingangsreihenfolge verarbeitet: Ein jüngeres Ereignis wartet, solange ein früheres noch offen ist. Ein früheres Ereignis, das nur noch manuell zu klären ist („Verarbeitung ungeklärt" oder „Zustellung ungewiss"), hält die Zustellung späterer Ereignisse dagegen nicht auf — es bleibt in der Übersicht sichtbar und lässt sich weiterhin manuell klären. Über **Jetzt verarbeiten…** lässt sich ein einzelner Eintrag aus dieser Reihenfolge bewusst vorziehen — die Überstimmung gilt einmalig und nur für diesen Eintrag; danach greifen die Regeln wieder regulär. Gehört ein neu angelegtes Issue zugleich zur automatischen Issue-Aufbereitung und enthält es eine Anfrage, entsteht nur eine Aufgabe: Beide Einträge in der Ereignisliste zeigen dieselbe Aufgabe, die Analyse läuft zuerst und die Anfrage folgt in derselben Sitzung. Vor der Übergabe an eine Sitzung wartet die Anwendung außerdem kurz ab, bis die CLI ununterbrochen am Eingabeprompt steht — während dieser Stabilisierungsphase zeigt der Eintrag einen entsprechenden Wartegrund und wird anschließend automatisch zugestellt. Zeigt ein offener Eintrag den Hinweis, dass eine Antwortdatei der CLI ungültig war und über eine Fehlerdatei zurückgemeldet wurde, wartet die Verarbeitung auf die korrigierte Ablage derselben CLI — in der Regel ohne dein Zutun; der Hinweis verschwindet automatisch, sobald eine verwertbare Fassung eingeht. Erst nach wiederholt abweichend ungültigen Ablagen muss der Eintrag manuell geklärt werden. Die Ereignisverarbeitung selbst beendet die Aufgabe nicht; unabhängig davon kann die optionale **Abschlussüberwachung** (Einstellungen → Automatisierung → Aufgaben beenden) die Aufgabe später automatisch beenden, sobald ihre verknüpfte SCM-Referenz geschlossen oder gemergt ist. Ein noch offenes, sich weiterbewegendes Ereignis stellt diese Beobachtung zurück; ein bereits verarbeitetes, abgebrochenes oder nur noch manuell zu klärendes Ereignis hält sie dagegen nicht auf.

## Screenshot-Nachweise

Hat die CLI während des Laufs Nachweis-Bilder im vorgegebenen `attachmentsPath`-Verzeichnis des Antwortkanals abgelegt, veröffentlicht die Anwendung sie nach dem Abschluss als eigenen GitHub-Kommentar „Screenshot-Nachweise des abgeschlossenen Laufs.": Jedes gültige Bild erscheint eingebettet, eine vom Agenten deklarierte Unterschrift steht kursiv darunter. Dateien, die die Prüfung nicht bestehen (Format, Größe, unzulässiger Pfad u. a.), stehen im selben Kommentar als kursive Zeile „Übersprungen: `<Name>` (`<Grund>`)" — war nichts hochladbar, trägt der Kommentar die Überschrift „Die Screenshot-Nachweise des abgeschlossenen Laufs konnten nicht hochgeladen werden." und nennt ausschließlich die Übersprungen-Gründe.

Schlägt der Upload oder das Posten des Kommentars fehl, bleibt die Aktion offen und erscheint in der Ereignisübersicht unter den **Integrationshinweisen** als „Screenshot-Nachweis (`<owner/repo>` Issue/Pull Request #N): `<Fehler>`". Für einen erneuten Versuch öffne das zugehörige Ereignis über den Filter **Verarbeitet** oder **Alle** und wähle **Erneut prüfen** — das setzt den Warte-Backoff zurück und führt die Aktion erneut aus; ein bereits angekommener Nachweis-Kommentar wird über einen unsichtbaren Marker erkannt und nicht doppelt erzeugt. Abgebrochene Ereignisse wiederholen nichts. Meldet der Hinweis einen ungewissen Ausgang, ist lediglich unklar, ob der Kommentar GitHub bereits erreicht hat — prüfe ihn in diesem Fall auf GitHub; ein automatischer Neuversand erfolgt nicht.

## Barrierefreiheit

Die Ereignisliste kann mit der Tastatur bedient werden. Enter öffnet den ausgewählten Eintrag. Schaltflächen und Liste stellen Namen für unterstützende Bedienhilfen bereit.
