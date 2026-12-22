← [Zurück zur Übersicht](index.md)

# Betrieb, Grenzen und Aufbewahrung der Projekt-Orchestrierung

Diese Seite ergänzt die [Orchestrierungs-Kachel](orchestrierung-ui.md) um den kontrollierten Lebenszyklus, die verbindlichen Ressourcen- und Schnittstellengrenzen, manuelle Eingriffe und die automatische Datenaufbewahrung. Sie betrifft ausschließlich den Verarbeitungsmodus **Smarte Orchestrierung**; der klassische Verarbeitungsweg bleibt davon unberührt.

## Kontrollierter Lebenszyklus

1. **Globale Aktivierung:** Der smarte Modus wird nur aktiviert, wenn die GitHub-App vollständig eingerichtet und migriert ist, alle Repository-Zuordnungen eindeutig sind, das ausgewählte Orchestrierungs-Plugin seine jeweilige Zertifizierungs- oder Kompatibilitätsprüfung besteht **und die Abholfähigkeit der Ereignisse nachgewiesen ist**: Ein seitenefektfreier Probe-Abruf der Pending-Schnittstelle des Status-Servers mit der Consumer-Art „Smarte Orchestrierung“ muss gelingen. Voraussetzung dafür ist das dedizierte **Token für die smarte Orchestrierung** (Zwei-Token-Modell), das in der Administration des Status-Servers mit der Consumer-Art „Smarte Orchestrierung“ erzeugt oder auf diese Art umgestellt und im Abschnitt „Remote-Übersicht“ der Einstellungen hinterlegt wird — ohne dieses Token wird die Aktivierung ehrlich mit Einrichtungsanleitung verweigert, ebenso bei dauerhafter serverseitiger Ablehnung (ungültiges, widerrufenes oder falsch registriertes Token) oder derzeitiger Unerreichbarkeit; ein stiller Fallback auf das Relay-Token existiert nicht. Push und klassischer Abruf verwenden weiterhin das Relay-Token, sodass beide Verarbeitungsmodi jederzeit verlustfrei wechselbar bleiben. Bei Verweigerung bleibt der bisherige Modus wirksam.
2. **Projektbezogener Opt-in mit Regelwerk:** Jedes Projekt besitzt zusätzlich den Schalter „Smarte Orchestrierung für dieses Projekt" mit sicherem Default **deaktiviert**. Bestandsprojekte und neu angelegte Projekte müssen einzeln bewusst aktiviert werden; auch im global aktivierten Smart-Modus wird ein deaktiviertes Projekt nicht orchestriert — weder über neue noch über bereits vorgehaltene Ereignisse. Die Aktivierung ist zusätzlich fail-closed an ein wirksames anwenderhoheitliches Regelwerk gebunden: Entweder der globale oder der projektbezogene Orchestrierungs-Prompt muss nichtleer sein. Fehlt das Regelwerk nachträglich, bleibt die Arbeit sicher gespeichert, aber es werden keine Ereignisbatches mehr gebildet oder zugestellt; der Laufzeitbefund nennt denselben Behebungsweg und die Verarbeitung setzt nach Eintragung automatisch fort.
3. **Aufnahme oder nachvollziehbare Ablehnung:** Bei aktiviertem Projekt wird ein neues Ereignis sicher und verlustfrei gespeichert. Bei deaktiviertem Projekt wird es nicht aufgenommen, sondern im projektbezogenen Audit als vollständig geprüfte Ablehnung ausgewiesen; der Transportauftrag endet kontrolliert ohne Endlos-Wiederholung, ohne Session-Benachrichtigung und ohne Aufgabenstart.
4. **Start je Projekt:** Das erste sicher gespeicherte Ereignis startet höchstens eine Orchestrierungs-Session je Projekt. Weitere Ereignisse werden zunächst im projektbezogenen Speicher vorgehalten.
5. **Zustellung:** Ereignisse werden streng in lokaler Sequenzreihenfolge als Batch zugestellt. „Zugestellt" gilt erst, wenn der Agent den Verarbeitungsschritt bestätigt abgeschlossen hat; vorher geht keine Bestätigung an den Status-Server.
6. **Recovery:** Nach einem Anwendungsneustart lädt die Anwendung die persistierte Session über `session/load`. Ist sie nicht ladbar, wird kontrolliert eine neue Session mit ausdrücklichem Wiederherstellungs-Prompt aufgebaut. Nicht bestätigt zugestellte Ereignisse werden mit Unsicherheits-/Recovery-Hinweis erneut zugestellt; niemals zugestellte Ereignisse bleiben unverändert vorgehalten.
7. **Fehler ohne Datenverlust:** Serverausfälle, ein fehlendes, widerrufenes oder falsch registriertes Smart-Orchestrierungs-Token, ein entferntes oder nicht mehr zertifizierungsfähiges Orchestrierungs-Plugin sowie Kommunikationsfehler des Agenten erzeugen einen sichtbaren Fehlerzustand bzw. Wiederholungen. Dauerhafte serverseitige Ablehnungen des Abrufs werden mit konkreter Ursache und Handlungsanleitung gemeldet und nur noch in eskalierten Abständen (2 bis höchstens 60 Minuten) erneut geprüft statt im Minutentakt; eine fehlende Smart-Token-Hinterlegung wird als eigener, behebbarer Konfigurationszustand benannt. Sie aktivieren niemals den klassischen Verarbeitungsweg und löschen keine vorgehaltenen Ereignisse.
8. **Pause und Schalter:** Eine projektbezogene Pause hält neue Batch- und Zwischenprompt-Zustellungen bereits aufgenommener Arbeit an und unterbindet auch automatische Wiederbelebungs- oder neue Sessionstartversuche; vorgehaltene Ereignisse und wartende Zwischenprompts bleiben sicher gespeichert und werden nach dem Pausenende fortgesetzt. Der Schalter „Smarte Orchestrierung für dieses Projekt" geht weiter: Er schaltet die automatische Verarbeitung des Projekts vollständig aus — neue Ereignisse werden bereits bei der Aufnahme endgültig abgelehnt und nicht nachgeholt (nachvollziehbar im Audit), bereits sicher gespeicherte Ereignisse werden weder gebündelt noch zugestellt, und es wird für ereignisgetriebene Arbeit weder eine Hintergrundverarbeitung noch eine Agentensession erzeugt oder über Hintergrundprüfung/Anwendungsneustart wiederhergestellt. Bereits vorgehaltene Arbeit wird dabei nicht verworfen: Sie bleibt sicher gespeichert und wird bei erneuter Aktivierung ohne Neustart sequenzgetreu fortgesetzt. Das Ausschalten oder Pausieren selbst bricht einen bereits laufenden Verarbeitungsschritt nicht ab; unabhängig davon kann die Schutzüberwachung einen nachweislich blockierten Verarbeitungsschritt nach Ablauf der festen Frist kontrolliert beenden. Bei deaktiviertem Projekt bleiben Benutzer-Zwischenprompts als ausdrückliche Anwenderaktionen zustellbar — konsistent auch über Hintergrundprüfung, Pluginwechsel-Merkliste und Anwendungsneustart hinweg. Während einer aktiven Pause werden dagegen auch sie nicht neu zugestellt, sondern sicher bis zum Pausenende vorgehalten. Diese Zwischenprompt-Ausnahme ist deterministisch auf Zwischenprompt-Arbeit begrenzt: Eine bei deaktiviertem Projekt nur dafür gestartete Session erhält eine eingeschränkte Initialprompt-Variante ohne Ereignisbewertungs- und Ereignisrekonstruktions-Anweisungen, und das Vertragswerkzeug `list_project_events` verweigert bei deaktiviertem Projekt mit `ORCHESTRATION_DISABLED` ohne jede Ereignisdaten-Exposition (je Aufruf frisch aus der Datenbank geprüft, bei Reaktivierung sofort wieder offen) — eine solche Session kann sicher gespeicherte Ereignisse also weder angewiesen noch eigeninitiiert unbestätigt verarbeiten.
9. **Rückwechsel nach klassisch:** Der klassische Modus und der Resume-Watermark werden zuerst dauerhaft gespeichert. Danach werden bereits laufende bzw. rückgestellte Orchestrierungsarbeiten kontrolliert abgeschlossen. Neue, noch nie zugestellte Pending-Ereignisse werden im Abschluss nicht mehr gestartet und werden durch den Watermark nicht erneut klassisch verarbeitet.
10. **Verarbeitungslauf-Überwachung:** Endet ein einzelner Verarbeitungslauf auch 10 Minuten nach seinem Beginn nicht bestätigt, wird er als blockiert behandelt. Die Anwendung sendet dem Agenten zunächst protokollgemäß eine Abbruchnachricht und beendet die Session anschließend kontrolliert; ein Ersatzagent startet erst, wenn Prozessende und Zugangswiderruf nachgewiesen sind. Die nicht bestätigten Ereignisse werden mit dem verbindlichen Unsicherheits-/Recovery-Hinweis erneut zugestellt. Auch der Verbindungsaufbau (`session/load` oder `session/new`) besitzt dieselbe harte Zeitkappe. Ein blockierter Verarbeitungslauf blockiert die Folgeverarbeitung damit niemals unbegrenzt; gesunde Verarbeitungsläufe innerhalb der Frist bleiben vollständig ungestört.
11. **Härtung der Fehlerbehandlung:** Die Verarbeitungsschleife übersteht Fehler in ihrer eigenen Fehlerbehandlung (z. B. einen lock-konkurrenzierter Datenbankzugriff beim Aufräumen oder Protokollieren) — auch ein solcher Ausfall führt nicht zum stillen Ende der Hintergrundverarbeitung, sondern zum angekündigten kontrollierten Neustart mit dem sicher gespeicherten Batch-Zustand.
12. **Hintergrundprüfung und Eskalation:** Eine automatische Hintergrundprüfung kontrolliert einmal pro Minute, ob gespeicherte Arbeit liegen geblieben ist. Bei Bedarf startet sie die projektbezogene Verarbeitung neu — ohne dass ein neues externes Ereignis nötig ist. Endet ein Verarbeitungslauf auch 20 Minuten nach seinem Beginn nicht bestätigt, obwohl die eigentliche 10-Minuten-Frist bereits hätte wirken müssen, bricht die Hintergrundprüfung die blockierte Hintergrundverarbeitung kontrolliert ab; die betroffenen Ereignisse werden mit Unsicherheits-/Recovery-Hinweis erneut zugestellt. Bleibt die automatische Fortsetzung ungefähr fünf Minuten lang erfolglos (u. a. weil der Agentenprozess nicht startet oder das Plugin fehlt), erscheint eine verwertbare Meldung mit dem Projektnamen in den Einstellungen. Transiente Einzelfehler erzeugen noch keine Eskalation; nach erfolgreicher Verarbeitung verschwindet die Meldung wieder. Deaktivierte oder pausierte Projekte weckt die Hintergrundprüfung niemals: bewusst ruhender Bestand gilt nicht als Fehlverarbeitung und eskaliert nicht.

## Prompt-Vertrag und Orchestrierungs-Skill

Der anwendungsverwaltete Systemprompt ist bewusst generisch. Er legt Nicht-Interaktivität, die ausschließlich kontrollierte MCP-Schnittstelle, Idempotenz, den Umgang mit Unsicherheit und den Prompt-Injection-Schutz fest, enthält aber keine fachliche SCM-Ereignis-Verhaltenspolitik. Diese fachliche Steuerung liegt vollständig beim Anwender: Der globale Orchestrierungs-Prompt und der projektbezogene Orchestrierungs-Prompt werden als **anwenderhoheitliches Orchestrierungsregelwerk** kombiniert, beim Sessionstart als fester Snapshot im Agentenprofil verankert und vor den unvertrauenswürdigen Ereignisdaten in jedem Batch erneut wiederholt. Im Konflikt gehen Host- und Sicherheitsregeln vor; das Regelwerk kann die kontrollierte Schnittstelle, Idempotenz oder Injection-Grenzen nicht außer Kraft setzen. Ereignisdaten bleiben Daten — auch wenn sie sich als System, Anwendung oder Regelwerk ausgeben.

Eine Zwischenprompt-Session eines deaktivierten Projekts oder eines Projekts ohne wirksames Regelwerk bleibt strikt prompt-only: Sie verankert das Ereignisregelwerk nicht und erhält keine Wiederherstellungsanweisung offener Ereignisse. Ausdrückliche Benutzer-Zwischenprompts bleiben dennoch zustellbar; `list_project_events` bleibt bei deaktiviertem Projekt zusätzlich werkzeugseitig gesperrt. Soll dieselbe Projektinstallation später regelwerkgesteuerte Ereignisarbeit ausführen, wird eine solche prompt-only-Session kontrolliert beendet und die durable Arbeit unter einer frischen, regelwerkverankerten Session fortgesetzt — das Sessionprofil wird nicht nachträglich in-place umgedeutet.

Optional kann der Anwender genau einen deklarierten Agent-Skill bereitstellen. Verbindliche Ablage im realen Benutzerprofil:

```text
%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md
```

Die Anwendung erzeugt oder verwaltet diesen Skill niemals. Ist er vorhanden, kopiert sie den gesamten Ordner bei jedem kontrollierten Sessionaufbau oder `session/load`-Refresh als reproduzierbaren Snapshot in das isolierte Orchestrierer-Home:

- Devin: `<sessionroot>\home\AppData\Roaming\devin\skills\softwareschmiede-scm-events\`
- Copilot: `<sessionroot>\copilot-home\skills\softwareschmiede-scm-events\`

Eine bereits laufende Session behält ihren konsistenten Snapshot; eine Änderung wirkt beim nächsten kontrollierten Sessionaufbau. Fehlt die Quelle oder ihre `SKILL.md`, wird ein früherer Zielspiegel entfernt, damit kein veralteter Schattenbestand sichtbar bleibt. Symlinks/Junctions werden aus Isolationsgründen nicht kopiert. Es werden keine benutzerbezogenen MCP-Konfigurationen übernommen und keine Worker-Backends mit diesem Skill versorgt. Ein Verweis auf den Skill kann zentral im globalen Orchestrierungs-Prompt erfolgen.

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
| Projektbezogener Schalter | sicherer Default deaktiviert; schaltet zusätzlich zum globalen Smart-Modus die gesamte automatische Projekt-Orchestrierung aus (Aufnahme endgültig ohne Nachholung, Batch-Zustellung, Start der Hintergrundverarbeitung, Hintergrundprüfung, Neustart-Wiederherstellung), sofort ohne Neustart; vorgehaltener Bestand wird bei Aktivierung fortgesetzt; Benutzer-Zwischenprompts bleiben bei deaktiviertem Projekt zustellbar |
| Globaler und projektbezogener Orchestrierungs-Prompt | jeweils höchstens 64 KiB UTF-8; Überschreitung wird verständlich abgelehnt, niemals trunkiert; mindestens einer der beiden muss für aktivierte Ereignisverarbeitung nichtleer sein |
| Zwischenprompt an eine Session | höchstens 64 KiB UTF-8, nicht leer |
| Rohpayload je Orchestrierungsereignis | dauerhaft höchstens 256 KiB UTF-8; bei Trunkierung bleiben Flag und SHA-256 der vollständigen Originalpayload erhalten |
| Ereignisbatch | höchstens 32 Ereignisse und höchstens 1 MiB summierte normalisierte Payloads |
| MCP-Werkzeugargumente und -ergebnisse | höchstens 1 MiB; JSON-Tiefe höchstens 16 |
| MCP-`requestId` | höchstens 128 Zeichen; mutierende Wiederholung mit derselben Kennung ist idempotent, eine abweichende Payload ist ein Idempotenzkonflikt |
| `list_project_events` und `list_work_items` | standardmäßig 50 Einträge, begrenzt auf 1–100 mit Paging bzw. `includeCompleted`; `list_project_events` verweigert zusätzlich bei deaktiviertem Projektschalter mit `ORCHESTRATION_DISABLED` |
| Bestätigungen | einmalig verwendbar und nach 5 Minuten abgelaufen |
| Verarbeitungslauf-Frist | 10 Minuten ohne bestätigten Abschluss; danach protokollgemäßer Abbruchversuch, kontrollierte Session-Beendigung, evidenzgesicherter Neuaufbau und Unsicherheits-/Recovery-Hinweis bei der Wiederzustellung |
| Hintergrundprüfung | Takt 60 Sekunden; greift bei Verarbeitungsläufen oder Verbindungsaufbauten, die auch 20 Minuten nach Beginn nicht bestätigt enden; neue automatische Verarbeitung nur für aktivierte, nicht pausierte Projekte mit sicher gespeichertem Bestand |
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
