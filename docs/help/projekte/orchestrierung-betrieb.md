← [Zurück zur Übersicht](index.md)

# Betrieb, Grenzen und Aufbewahrung der Projekt-Orchestrierung

Diese Seite ergänzt die [Orchestrierungs-Kachel](orchestrierung-ui.md) um den kontrollierten Lebenszyklus, die verbindlichen Ressourcen- und Schnittstellengrenzen, manuelle Eingriffe und die automatische Datenaufbewahrung. Sie betrifft ausschließlich den Verarbeitungsmodus **Smarte Orchestrierung**; der klassische Verarbeitungsweg bleibt davon unberührt.

## Kontrollierter Lebenszyklus

1. **Globale Aktivierung:** Der smarte Modus wird nur aktiviert, wenn die GitHub-App vollständig eingerichtet und migriert ist, alle Repository-Zuordnungen eindeutig sind, das ausgewählte Orchestrierungs-Plugin seine jeweilige Zertifizierungs- oder Kompatibilitätsprüfung besteht **und die Abholfähigkeit der Ereignisse nachgewiesen ist**: Ein seitenefektfreier Probe-Abruf der Pending-Schnittstelle des Status-Servers mit der Consumer-Art „Smarte Orchestrierung“ muss gelingen. Voraussetzung dafür ist das dedizierte **Token für die smarte Orchestrierung** (Zwei-Token-Modell), das in der Administration des Status-Servers mit der Consumer-Art „Smarte Orchestrierung“ erzeugt oder auf diese Art umgestellt und im Abschnitt „Remote-Übersicht“ der Einstellungen hinterlegt wird — ohne dieses Token wird die Aktivierung ehrlich mit Einrichtungsanleitung verweigert, ebenso bei dauerhafter serverseitiger Ablehnung (ungültiges, widerrufenes oder falsch registriertes Token) oder derzeitiger Unerreichbarkeit; ein stiller Fallback auf das Relay-Token existiert nicht. Push und klassischer Abruf verwenden weiterhin das Relay-Token, sodass beide Verarbeitungsmodi jederzeit verlustfrei wechselbar bleiben. Bei Verweigerung bleibt der bisherige Modus wirksam.
2. **Projektbezogener Opt-in:** Jedes Projekt besitzt zusätzlich den Schalter „Smarte Orchestrierung für dieses Projekt" mit sicherem Default **deaktiviert**. Bestandsprojekte und neu angelegte Projekte müssen einzeln bewusst aktiviert werden; auch im global aktivierten Smart-Modus wird ein deaktiviertes Projekt nicht orchestriert — weder über neue noch über bereits vorgehaltene Ereignisse.
3. **Aufnahme oder nachvollziehbare Ablehnung:** Bei aktiviertem Projekt wird ein neues Ereignis durable aufgenommen. Bei deaktiviertem Projekt wird es nicht aufgenommen, sondern im projektbezogenen Audit als vollständig geprüfte Ablehnung ausgewiesen; der Transportauftrag endet kontrolliert ohne Endlos-Wiederholung, ohne Session-Benachrichtigung und ohne Aufgabenstart.
4. **Start je Projekt:** Das erste durable aufgenommene Ereignis startet höchstens eine Orchestrierungs-Session je Projekt. Weitere Ereignisse werden zunächst im projektbezogenen Speicher vorgehalten.
5. **Zustellung:** Ereignisse werden streng in lokaler Sequenzreihenfolge als Batch zugestellt. „Zugestellt" gilt erst nach dem quittierten Ende des Prompt-Turns; vorher geht keine Bestätigung an den Status-Server.
6. **Recovery:** Nach einem Anwendungsneustart lädt die Anwendung die persistierte Session über `session/load`. Ist sie nicht ladbar, wird kontrolliert eine neue Session mit ausdrücklichem Wiederherstellungs-Prompt aufgebaut. Nicht quittiert zugestellte Ereignisse werden mit Unsicherheits-/Recovery-Hinweis erneut zugestellt; niemals zugestellte Ereignisse bleiben unverändert vorgehalten.
7. **Fehler ohne Datenverlust:** Serverausfälle, ein fehlendes, widerrufenes oder falsch registriertes Smart-Orchestrierungs-Token, ein entferntes oder nicht mehr zertifizierungsfähiges Orchestrierungs-Plugin sowie Kommunikationsfehler des Agenten erzeugen einen sichtbaren Fehlerzustand bzw. Wiederholungen. Dauerhafte serverseitige Ablehnungen des Abrufs werden mit konkreter Ursache und Handlungsanleitung gemeldet und nur noch in eskalierten Abständen (2 bis höchstens 60 Minuten) erneut geprüft statt im Minutentakt; eine fehlende Smart-Token-Hinterlegung wird als eigener, behebbarer Konfigurationszustand benannt. Sie aktivieren niemals den klassischen Verarbeitungsweg und löschen keine vorgehaltenen Ereignisse.
8. **Pause und Schalter:** Eine projektbezogene Pause hält neue Batch- und Zwischenprompt-Zustellungen bereits aufgenommener Arbeit an; vorgehaltene Ereignisse und wartende Zwischenprompts bleiben durable erhalten. Der Schalter „Smarte Orchestrierung für dieses Projekt" geht weiter: Er schaltet die automatische Verarbeitung des Projekts vollständig aus — neue Ereignisse werden bereits bei der Aufnahme endgültig abgelehnt und nicht nachgeholt (nachvollziehbar im Audit), durable vorgehaltene Ereignisse werden weder gebündelt noch zugestellt, und es wird für ereignisgetriebene Arbeit weder ein Host noch eine Session erzeugt oder über Rescan/Anwendungsneustart wiederhergestellt. Bereits vorgehaltene Arbeit wird dabei nicht verworfen: Sie bleibt durable erhalten und wird bei erneuter Aktivierung ohne Neustart sequenzgetreu fortgesetzt. Laufende Turns werden niemals hart abgebrochen; Benutzer-Zwischenprompts bleiben als ausdrückliche Anwenderaktionen zustellbar — konsistent auch über Rescan, Pluginwechsel-Merkliste und Anwendungsneustart hinweg. Diese Zwischenprompt-Ausnahme ist deterministisch auf Zwischenprompt-Arbeit begrenzt: Eine bei deaktiviertem Projekt nur dafür gestartete Session erhält eine eingeschränkte Initialprompt-Variante ohne Ereignisbewertungs- und Ereignisrekonstruktions-Anweisungen, und das Vertragswerkzeug `list_project_events` verweigert bei deaktiviertem Projekt mit `ORCHESTRATION_DISABLED` ohne jede Ereignisdaten-Exposition (je Aufruf frisch aus der Datenbank geprüft, bei Reaktivierung sofort wieder offen) — eine solche Session kann durable vorgehaltene Ereignisse also weder angewiesen noch eigeninitiiert unquittiert verarbeiten.
9. **Rückwechsel nach klassisch:** Der klassische Modus und der Resume-Watermark werden zuerst dauerhaft gespeichert. Danach werden bereits laufende bzw. rückgestellte Orchestrierungsarbeiten kontrolliert abgeschlossen. Neue, noch nie zugestellte Pending-Ereignisse werden im Abschluss nicht mehr gestartet und werden durch den Watermark nicht erneut klassisch verarbeitet.
10. **Turn-Überwachung:** Jeder Agenten-Turn unterliegt einer verbindlichen Frist von 10 Minuten ohne quittiertes Turn-Ende. Überschreitet ein Turn die Frist (z. B. ein hängender Agentenprozess bei weiter laufender Sitzung), wird der Turn kontrolliert beendet und die Session neu aufgebaut; die nicht quittierten Ereignisse des Batchs werden mit dem verbindlichen Unsicherheits-/Recovery-Hinweis erneut zugestellt. Ein hängender Turn blockiert die Folgeverarbeitung damit niemals unbegrenzt; gesunde Turns innerhalb der Frist bleiben vollständig ungestört.
11. **Härtung der Fehlerbehandlung:** Die Verarbeitungsschleife übersteht Fehler in ihrer eigenen Fehlerbehandlung (z. B. einen lock-konkurrenzierter Datenbankzugriff beim Aufräumen oder Protokollieren) — auch ein solcher Ausfall führt nicht zum stillen Host-Tod, sondern zum angekündigten kontrollierten Neustart mit durablem Batch-Zustand.
12. **Watchdog und Eskalation:** Ein periodischer Watchdog (Takt 60 Sekunden) belebt verstorbene oder nie gestartete Hosts wieder, sobald durable vorgehaltene Arbeit existiert — ohne dass ein neues externes Ereignis nötig ist. Erkennt der Watchdog zusätzlich einen turn-blockierten Host (kein Turn-Fortschritt über die harte Kappe von 20 Minuten), bricht er die Blockade kontrolliert ab und startet die Verarbeitung neu; die betroffenen Ereignisse werden mit Unsicherheits-/Recovery-Hinweis erneut zugestellt. Bleibt die Wiederbelebung eines Projekts dauerhaft erfolglos (mehrere aufeinanderfolgende erfolglose Wiederbelebungsversuche, u. a. weil der Agentenprozess nicht startet oder das Plugin fehlt), meldet die Anwendung das als verwertbare, das Projekt namentlich benennende Anwender-Meldung im sichtbaren Laufzeitstatus — transiente Einzelfehler erzeugen noch keine Eskalation, und die Meldung wird nach erfolgreicher Gesundung wieder gelöscht. Deaktivierte Projekte weckt der Watchdog niemals: bewusst ruhender Bestand gilt nicht als Fehlverarbeitung und eskaliert nicht.

## Manuelle Eingriffe und Verantwortlichkeiten

Die Orchestrierung darf Aufgaben über die kontrollierte MCP-Schnittstelle starten, pausieren, fortführen, beenden und abschließen. Dieselben koordinierten Services stehen auch der Oberfläche zur Verfügung. Daher bleiben folgende manuelle Eingriffe möglich:

- eine Aufgabe in der Aufgabenansicht pausieren oder deren Pause aufheben,
- eine laufende Aufgabe kontrolliert beenden,
- eine Aufgabe manuell abschließen,
- eine Aufgabe löschen,
- einen Repository-Konflikt in der Projektdetailansicht auflösen,
- die smarte Orchestrierung eines Projekts in der Orchestrierungs-Kachel aktivieren oder deaktivieren,
- eine projektbezogene Pause in der Orchestrierungs-Kachel starten oder beenden,
- einen Zwischenprompt an die laufende Orchestrierungs-Session senden.

Gegenseitige Sperrungen werden eindeutig gemeldet: Offene Todos oder laufende Ausführungen blockieren den Abschluss, mutierende Orchestrierungsaufrufe einer pausierten Aufgabe werden mit `PAUSED` abgelehnt, und sicherheitsrelevante Eingriffe benötigen eine einmalige, zeitlich begrenzte Bestätigung. Die Orchestrierung umgeht diese Regeln nicht.

## Verbindliche Grenzen

| Bereich | Grenze/Verhalten |
|---|---|
| Projektbezogener Schalter | sicherer Default deaktiviert; schaltet zusätzlich zum globalen Smart-Modus die gesamte automatische Projekt-Orchestrierung aus (Aufnahme endgültig ohne Nachholung, Batch-Zustellung, Hoststart, Rescan, Neustart-Wiederherstellung), sofort ohne Neustart; vorgehaltener Bestand wird bei Aktivierung fortgesetzt; Benutzer-Zwischenprompts bleiben zustellbar |
| Globaler und projektbezogener Orchestrierungs-Prompt | höchstens 64 KiB UTF-8; Überschreitung wird verständlich abgelehnt, niemals trunkiert |
| Zwischenprompt an eine Session | höchstens 64 KiB UTF-8, nicht leer |
| Rohpayload je Orchestrierungsereignis | durable höchstens 256 KiB UTF-8; bei Trunkierung bleiben Flag und SHA-256 der vollständigen Originalpayload erhalten |
| Ereignisbatch | höchstens 32 Ereignisse und höchstens 1 MiB summierte normalisierte Payloads |
| MCP-Werkzeugargumente und -ergebnisse | höchstens 1 MiB; JSON-Tiefe höchstens 16 |
| MCP-`requestId` | höchstens 128 Zeichen; mutierende Wiederholung mit derselben Kennung ist idempotent, eine abweichende Payload ist ein Idempotenzkonflikt |
| `list_project_events` und `list_work_items` | standardmäßig 50 Einträge, begrenzt auf 1–100 mit Paging bzw. `includeCompleted`; `list_project_events` verweigert zusätzlich bei deaktiviertem Projektschalter mit `ORCHESTRATION_DISABLED` |
| Bestätigungen | einmalig verwendbar und nach 5 Minuten abgelaufen |
| Turn-Frist | 10 Minuten ohne quittiertes Turn-Ende; danach kontrollierter Turn-Abbruch mit Session-Neuaufbau und Unsicherheits-/Recovery-Hinweis bei der Wiederzustellung |
| Watchdog | Takt 60 Sekunden; harte Kappe für turn-blockierte Hosts 20 Minuten ohne Turn-Fortschritt; Wiederbelebung nur für aktivierte, nicht pausierte Projekte mit durablem Bestand |
| SQLite-Verarbeitungsspeicher | WAL-Modus und verbindliches Busy-Timeout je Verbindung, sodass konkurrierende lokale Schreibzugriffe die Sperre abwarten statt mit `database is locked` zu scheitern |

## Automatische Aufbewahrung und Löschung

Die Anwendung führt einen periodischen Orchestrierungs-Retention-Dienst aus. Er startet verzögert nach dem Anwendungsstart, läuft anschließend regelmäßig und protokolliert nur technische Kennungen und Zähler.

| Datenbestand | Aufbewahrung | Was bleibt erhalten? |
|---|---:|---|
| Projektbezogene Audit-Einträge | 90 Tage nach Aufzeichnung | keine Verlängerung durch spätere Läufe |
| Abgeschlossene projektbezogene Orchestrierungsereignisse inklusive Rohpayload | 30 Tage nach Abschluss | ein inhaltsfreier Verarbeitungsmarker mit Projekt-, EventKey-, Delivery-ID-, Serversequenz- und Aufnahmezeitpunkt bleibt als Wiederholungsschutz erhalten |
| Verwaiste Session-Verzeichnisse (`COPILOT_HOME`, Cache und Arbeitsverzeichnis) | 7 Tage nach letzter Änderung | aktive Hosts und Verzeichnisse eines Projekts mit persistierter `OrchestrationSessionId` werden niemals gelöscht |

Zusätzlich versucht der Session-Host nach einem kontrollierten Abschluss, das nicht mehr benötigte Session-Verzeichnis sofort zu entfernen. Der periodische Dienst ist die robuste Nachräumung für Abstürze oder nicht löschbare Dateien. Inhalte der isolierten Session-Verzeichnisse werden nicht in Anwendungslogs oder Transkripte übernommen.

Auf dem Status-Server werden Endstatus-Arbeitsaufträge weiterhin 30 Tage nach Endzeitpunkt gelöscht. Serverseitige GitHub-Rohpayloads werden nach 30 Tagen nicht mehr vollständig aufbewahrt: Der Löschdienst entfernt nur den Payload-Inhalt; Delivery-ID, technische Metadaten, SHA-256 und Trunkierungsflag bleiben als Deduplizierungs- und Nachweisdaten erhalten.

## Nicht-Ziele und Sicherheitsgrenzen

- Es gibt keinen zusätzlichen Session-zu-Session-Kanal außerhalb der kontrollierten MCP-Schnittstelle.
- Die Orchestrierung besitzt keinen eigenen Dateisystem-, Terminal-, Netzwerk- oder SCM-Schreibzugriff. Sie nutzt ausschließlich die internen Vertragswerkzeuge.
- Der klassische Verarbeitungsweg ist kein Fallback des smarten Modus.
- Die Anwendung besitzt keine eigene Langzeitkomprimierung oder KI-Zusammenfassung als Ersatz für den ACP-Sessionkontext; Kontextkontinuität beruht auf `session/load` bzw. kontrolliertem Neuaufbau.
- Laufende klassische CLI-Ausführungen werden durch einen Moduswechsel nicht beendet.
- `check_run` und `check_suite` erzeugen in Version 1 keine normalisierten Orchestrierungsereignisse.
