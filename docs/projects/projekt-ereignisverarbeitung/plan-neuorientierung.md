# Projektplan Neuorientierung: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Stand: 2026-12-26, Branch `projekt-ereignisverarbeitung`
Eingaben: `requirement.md` Abschnitt 11 (Neuorientierung, verbindlich), `inventory/neuorientierung.md` (Übernahme-/Neubau-Atlas), `project-plan.md` (alter Plan — historisches Dokument, Wissensquelle), `steps.md` (Schrittstand 1–20)
Verhältnis zum alten Plan: Dieser Plan **ersetzt** den alten `project-plan.md` als Steuerungsdokument. Der alte Plan bleibt unangetastet als historisches Dokument und Wissensquelle erhalten; seine Schritte 1–17 sind real erbrachte Arbeit und gehen als Übernahmegut in diesen Plan ein.

---

## 1. Ausgangslage und Ziel

Das Projektziel ist unverändert (requirement.md Abschnitt 1): zuverlässige Ereignisverarbeitung von der Status-Anwendung bis zur automatisierten Aufgabenumsetzung, End-to-End-Nachweis am Sample-Calculator. Geändert ist der verbindliche Architektur- und Verfahrensweg (Abschnitt 11):

- Der technische Orchestrierungsablauf wird als **eigenständige kopflose Windows-Anwendung** neu gebaut — kein Bestandteil der WPF-App. Kopflos ist ausschließlich die **Entwicklungsphase**; der Endzustand ist die vollständige UI-Einbettung (Schichten i/j).
- Die Status-Anwendung bleibt unverändert auf dem Linux-Server — sie wird nicht neu erfunden.
- Funktionstestgrün ist **kein** Gate-Kriterium mehr. Jede Schicht wird erst betreten, wenn die darunterliegende **im realen Betrieb über Kalenderzeit bewiesen** ist (Betriebsgatter).
- Die klassischen Automatismen werden nicht geheilt und nicht gepflegt (#602 bewusst akzeptiert); sie fallen am Ende komplett weg.
- Simulation läuft über **produktive GitHub-Nutzdaten**, abgespielt über eine lokale IIS-Instanz der Status-Anwendung — reale Ereigniswirklichkeit statt handgeschriebener Fixtures.

Begründende Ausfallsmuster (11.1), denen jede Schicht von Tag eins begegnen muss: stiller Funktionsverlust ohne Meldung (36h-Token-Blackout, #602), unerkannte Turn-Stalls (#603), fail-closed-Neustart-Endlosschleife (#604), Selbst-Hosting-Fragilität.

---

## 2. Vorgehensentscheidungen

### V1. Eigener unabhängiger Speicher für die neue Anwendung

Die neue Anwendung nutzt in der Kopflos-Phase einen **eigenen Speicher** und teilt die EF-Datenbank (`softwareschmiede.db`) **nicht** mit der WPF-App. Begründung: In der Kopflos-Phase ist die WPF-Orchestrierung ohnehin deaktiviert/verwaist (die smarte Orchestrierung der alten Welt wird eingefroren, siehe Abschnitt 8) — der in der Bestandsaufnahme (Abschnitt 6 dort) beschriebene Mitnutzer-Konflikt (UI-Lesepfade auf Orchestrierungstabellen, UI-seitiges Prompt-Enqueue, geteilte `WorkItems`/`Projects`) entsteht erst wieder bei der Integration. Bis dahin zählt Unabhängigkeit mehr: eigener Prozess, eigene Datenhoheit, kein Mehrprozess-SQLite-Risiko, keine Kapselungsannahmen eines fremden DI-Lebenszyklus. Die Kopplung an `Projects`/`GitRepositories`/`WorkItems` wird in der Kopflos-Phase durch eine **eigene, schlanke Projektkonfiguration** der neuen Anwendung ersetzt (Repository-Identität, Per-Projekt-Schalter, Plugin-Wahl) — bewusste Redundanz als Integrationsvorbehalt, nicht als Verlust. **Die Frage der Zusammenführung/Migration (eigener Speicher weiterführen, in die EF-DB integrieren, oder Schnittstellen-Duplikation auflösen) ist eine ausdrückliche Entscheidung der Schicht (i)** — sie wird nicht vorab beantwortet, aber als verbindlicher Entscheidungspunkt des Integrationsgatters dokumentiert.

### V2. Gleiches Monorepo, eigene Solution-Sparte, maximale Wiederverwendung

Die neue Anwendung entsteht im selben Repository (Nutzer-Vorgabe) als eigene, eigenständige Projektsparte (eigene Projekte/eigener Solution-Bereich, kein Eingriff in die WPF-App). Die als „direkt übernehmbar" eingestuften Bausteine — allen voran die **ACP-Client-Seite** (`AcpSession`/`AcpSessionService`/Permission-Policy, der sauberste Baustein des Bestands), der Pull-Client mit Fehlerklassifizierung, EventStore/Watermarks/Dedupe/Batching, Skill-Brücke — werden als Bibliotheksreferenzen genutzt, wo nötig entkoppelt (CredentialStore-, AppSettings-, EF-Scope- und App-Lebenszyklus-Bezüge lösen). Der mutierende MCP-Werkzeugapparat wird **neu gebaut** — mit übertragenen Vertragsmustern (Vertragsform, Idempotenz über stabile requestIds, Confirmation-Fluss, Fehlercodes), weil die heutigen Implementierungen unlösbar im klassischen WorkItem-/DevelopmentProcess-/Plugin-Lebenszyklus verwoben sind (#587-Blindheitsmuster).

### V3. Überwachung ist Tag-eins-Baustein, keine nachträgliche Härtung

Totalebenen-/Herzschlag-Überwachung der Ingestion (kein „nichts kommt mehr an" ohne Meldung), Turn-Liveness (#603), Restart-Backoff mit Budgetierung und Eskalation sowie die Isolationserkenntnisse aus #604 sind **Bestandteile der ersten Schichten**, nicht späterer Schritte. Jede Ebene der Kette erhält von Anfang an einen „zuletzt gesund"-Zeitstempel, den der Agent selbst abrufen kann (AK-18). Die laufenden Ermittlungen aus Schritt 19 des alten Plans (#604-Ursachenanalyse, PATH-Verschmutzung, Neustart-Schleife) werden als Wissen übernommen — ihr Erkenntnisstand fließt in die Schichten (a) und (b) ein, unabhängig davon, ob der alte Pfad weiterläuft.

### V4. Der unversionierte Skill wird ins Repository geholt

Der Skill `~/.agents/skills/softwareschmiede-scm-events` — das fachlich zentrale Vermögenswert (Event-Behandlungsregeln, Zustandsmaschine aus Schritt 11) — existiert heute nur als nicht versionierte Benutzerdatei. Das ist ein untragbares Risiko für ein Projekt, dessen Betriebsnachweise auf Rekonstruierbarkeit angewiesen sind. Verbindlich: Der Skill wird **im Repository versioniert abgelegt**; die Ablage im Benutzerverzeichnis bleibt die operative Hoheit des Nutzers (FA-4/FA-9 unverändert), aber die Repo-Fassung ist die Referenz für Entwicklung, Simulation und Wiederanlauf-Nachweise. Ein Abgleich-/Aktualisierungsweg (Repo-Fassung ↔ Benutzerverzeichnis) wird im Vorlauf-Schritt 0 festgelegt. Inhaltliche Änderungen am Skill bleiben Nutzerhoheit; die Versionierung macht sie nachvollziehbar.

### V5. Höchstens ein Entwicklungsschritt gleichzeitig in der Implementierung

Prozesslearning aus der alten Welt: parallele Implementierungsschritte erzeugten Desktop-Testkonkurrenz und Fragmentierung. Verbindlich: **Nie mehr als ein Schritt in Implementierung.** Parallel erlaubt und erwünscht ist nur: Betriebsnachweise laufen lassen (Kalenderzeit der Gatter), während *vorbereitende, nicht implementierende* Arbeit erfolgt (Dokumentation, Nutzdaten-Export, Skill-Pflege, Entwurfsvorarbeit des nächsten Schritts ohne Code) — sowie der Aufbau der Überwachungsinfrastruktur als integraler Teil des jeweils aktiven Schritts selbst. Die Gatter selbst sind strikt sequenziell: Ein Gatter kann erst beantragt werden, wenn das vorherige erfüllt ist.

### V6. Verifikationsstrategie der neuen Welt

Drei Ebenen, alle agentseitig zugänglich: (1) **Lokale Integrationstests** begleiten alle Schichten (Nutzer-Vorgabe 11.3) — mit dem erweiterten simulierten Devin und der lokalen IIS-Status-Anwendung. (2) **Betriebsnachweise mit Kalenderzeit** — Dauerbetrieb, dokumentiert im Verifikationsregister (Abschnitt 9). (3) **Provozierte-Ausfall-Nachweise** — absichtlich herbeigeführte Stalls/Abbrüche/Neustarts mit protokolliertem Verlauf (AK-19). Wo der Agent nicht an Logs kommt, wird eine Status-Abrufschnittstelle implementiert — Selbstverifikation ist Teil jeder Schicht, keine Zusatzaufgabe (11.3, AK-18). Die alte Welt kannte nur minutenschnelle Funktionstests; die Langzeit-Laufinfrastruktur ist Neubau und früher Bestandteil (Schritt 0/Schicht a).

---

## 3. Entwicklungsschritte (Schichtplan gemäß Nutzervorgabe a–j, mit Vorlauf)

**Annahme zur Kennzeichnung:** Die Kalenderzeit-Dauern der Gatter sind **Annahmen** (Vorschlag: 72 h für die frühen Schichten a–c, abgestuft danach: 48 h für d–g, weil die tragenden Ebenen dann bereits betriebsbewiesen sind; Schicht h erneut 72 h, weil dort erstmalig reale Aufgabenbearbeitung läuft). Sie sind mit dem Nutzer festzulegen, bevor das jeweilige Gatter beantragt wird (requirement.md 11.7.4).

### Schritt 0 (Vorlauf): Fundamente — Skill-Versionierung, Simulationsgrundlage, Langzeit-Nachweisinfrastruktur

**Ziel:** Die organisatorischen und technischen Voraussetzungen existieren, ohne die keine Schicht beweisbar ist — bevor irgendeine Schicht implementiert wird.

**Inhalt (grob):**

1. **Skill-Versionierung:** Der Skill wird ins Repository überführt (V4); der Abgleichweg Repo-Fassung ↔ Benutzerverzeichnis ist festgelegt und dokumentiert.
2. **Nutzdaten-Export/Replikationsweg:** Ein wiederholbarer Weg, die produktiv auf dem Linux-Server eingegangenen GitHub-Webhook-Nutzdaten (Rohbelege) auf den Entwicklungsrechner zu bringen und in die **lokale IIS-Instanz** der Status-Anwendung einzuspielen, ist entschieden, aufgebaut und an einer ersten Teilmenge nachgewiesen. Das ist ein eigener früher Schritt, weil alle späteren Simulations- und Vollständigkeitsnachweise davon abhängen — und weil unklar ist, welcher Weg (Export der SQLite-Rohbelege, serverseitige Exportschnittstelle,Webhook-Replay) der richtige ist; die Entscheidung ist Lifecycle-Inhalt dieses Schritts.
3. **Lokale IIS-Instanz der Status-Anwendung** läuft auf dem Entwicklungsrechner und nimmt die Nutzdaten entgegen; die Pull-Schnittstelle ist lokal erreichbar.
4. **Langzeit-/Dauerlauf-Nachweisinfrastruktur:** Der Apparat, mit dem Betriebsnachweise über Kalenderzeit geführt und durable aufgezeichnet werden (Logs, „zuletzt gesund"-Zeitstempel je Ebene, Status-Abrufschnittstelle der neuen Anwendung in Grundform), existiert — er ist selbst der erste Gegenstand der Tag-eins-Überwachung.
5. **Projektgerüst:** Die neue Anwendung ist als eigenständige Projektsparte im Monorepo angelegt (V2), startbar/stoppbar/neu baubar durch den Agenten ohne Berührung der WPF-App und ohne Selbst-Hosting-Risiko.

**Abhängigkeiten:** keine.

**Betriebsgatter (Eintritt in Schicht a):** Die lokale IIS-Status-Anwendung ist mit einem ersten realen Nutzdatenbestand befüllt und agentseitig abrufbar; der Nutzdatenweg ist dokumentiert und wiederholbar; der Skill liegt versioniert im Repo; das Projektgerüst startet und meldet seinen eigenen Gesundheitszustand über die Status-Schnittstelle. — Kalenderzeit entfällt hier (Vorbereitungsschritt), Vollständigkeit und Wiederholbarkeit des Nutzdatenwegs sind die Eintrittskriterien.

---

### Schicht (a) — Schritt 1: Zuverlässiger Ereignis-Abruf über Zeit

**Ziel:** Die neue Anwendung ruft die Ereignisse aus der Status-Anwendung zuverlässig und vollständig über reale Kalenderzeit ab — ohne manuellen Eingriff, ohne lautlosen Verlust (AK-16/AK-17).

**Inhalt (grob):** Pull-Hintergrunddienst der neuen Anwendung auf Basis des übernommenen Pull-Clients mit Fehlerklassifizierung (permanent/transient, keine Endlosschleife bei permanenter Ablehnung); eigene Smart-Token-/Consumer-Registrierung am produktiven Server (Klärung 3 der Bestandsaufnahme); durable Annahme der abgerufenen Aufträge in den eigenen Speicher mit Dedupe und lückenloser Sequenz; **Totalebenen-Überwachung von Tag eins**: Pull-Herzschlag und „zuletzt Ereignis eingegangen"-Zeitstempel mit konkreter, handlungsleitender Meldung bei Stillstand (Negativbeleg 36h-Blackout); wiederholbarer Vollständigkeitsabgleich gegen die GitHub-Wahrheit (nicht einmaliger Nachweis); Startfehler-Budgetierung mit exponentiellem Backoff und Obergrenze statt Neustart-Schleife (#604-Muster, auf Prozessebene der neuen Anwendung).

**Abhängigkeiten:** Schritt 0.

**Betriebsgatter (Eintritt in Schicht b):**

1. **Kalenderzeit-Dauerbetrieb (Annahme: 72 h):** ununterbrochener Abruf gegen die lokale IIS-Instanz mit eingespielten Produktiv-Nutzdaten **und** parallel gegen den produktiven Server (nur lesend, Sample-Calculator-Scope) ohne manuellen Eingriff.
2. **Vollständigkeitsabgleich:** Die angekommenen Ereignisse sind gegen die GitHub-Wahrheit abgeglichen — kein Ereignis fehlt, keines falsch zugeordnet; Abgleich dokumentiert und wiederholbar.
3. **Provozierte Ausfälle nachgewiesen:** Prozessabbruch der neuen Anwendung, Neustart der lokalen Status-Anwendung, Netzwerkunterbrechung — jeweils mit selbstständiger Rückkehr in funktionierenden Betrieb oder konkreter Meldung, ohne Endlosschleife, ohne stillen Verlust; Verläufe protokolliert.
4. **Selbstverifikation:** Der Agent kann alle drei Nachweise selbst per Logs/Status-Schnittstelle führen (AK-18).

---

### Schicht (b) — Schritt 2: Orchestrierungs-Session-Start — zuerst simuliert, dann echt

**Ziel:** Eine projektbezogene Orchestrierungs-Session startet nachweislich zuverlässig — zunächst mit simuliertem Devin, in zweiter Ausbaustufe mit echtem Devin (AK-20).

**Inhalt (grob):** Session-Startpfad der neuen Anwendung auf Basis der übernommenen Isolations-/Layout-Bausteine (isolierte Session-Roots, ACL-Härtung, Environment-Whitelist, native Executable-Auflösung mit fail-closed-Shim-Ablehnung) — entkoppelt vom App-CredentialStore; **Isolationsprüfung vor jedem Start** mit den #604-Erkenntnissen (PATH-Verschmutzung als reeller Fehlervektor); Startfehler-Budgetierung mit Backoff und dauerhaftem, sichtbarem Fehlerzustand als Zustand erster Klasse statt Neustart-Endlosschleife; Erweiterung des simulierten Devin (AcpTestServer-Basis) um **Stall-/Liveness-Szenarien** (nicht-quittierende Turns, hängende Permission-Requests, stille Prozess-Tode) und um ein Mindestmaß orchestriererseitigen Verhaltens — beides fehlt heute und ist für AK-19/AK-20 zwingend; Umschaltung simuliert→echt als bewusster, dokumentierter zweiter Nachweis.

**Abhängigkeiten:** Schicht (a) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht c):**

1. Session-Start-Zuverlässigkeit im Dauerbetrieb (Annahme: 72 h mit simuliertem Devin; die echte-Devin-Ausbaustufe mindestens über eine kürzere, mit dem Nutzer vereinbarte Spanne) — Starts und Fehlstarts gezählt, Fehlstartgründe sichtbar.
2. **Provozierte Ausfälle:** provozierter Turn-Stall des simulierten Devin mit definierter Behandlung (Abbruch/Neuaufbau/Uncertainty-Marker), provozierter Isolationsbruch mit sichtbarem Endzustand statt Schleife, Prozessabbruch der Session mit Wiederbelebung.
3. Vollständigkeitsabgleich auf Startebene: jede durable Session-Absicht im Speicher hat einen korrespondierenden, nachweisbaren Ausgang (gestartet/verworfen/fehlgeschlagen-mit-Meldung) — keine verwaiste Absicht.

---

### Schicht (c) — Schritt 3: Ereignis-Filterung — einzeln und zusammengefasst richtig

**Ziel:** Ereignisse erreichen die Orchestrierung einzeln und zusammengefasst (Batching, FA-5) **richtig gefiltert** — projektbezogen und nach dem Per-Projekt-Schalter (FA-7) (AK-21).

**Inhalt (grob):** Übernahme von EventStore/Watermarks/Dedupe/Batching als Bibliothek in den eigenen Speicher; Per-Projekt-Schalter und Projektzuordnung (FA-3/FA-7) in der neuen Projektkonfiguration — Bestandsprojekte starten deaktiviert (sicherer Default, aus alter Welt übernommen); Filter- und Batching-Nachweis gegen die **realen Produktiv-Nutzdaten** der lokalen IIS-Instanz — genau hier zahlt die Simulationsstrategie ein: Dedupe-, Filter- und Batchverhalten wird gegen die reale Ereigniswirklichkeit geprüft, nicht gegen Fixtures.

**Abhängigkeiten:** Schicht (b) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht d):**

1. Kalenderzeit-Dauerbetrieb (Annahme: 72 h): Filter/Batching läuft auf dem realen Nutzdatenstrom der Simulation; Session bleibt über denselben Zeitraum lebendig bzw. heilt nachweislich.
2. Vollständigkeitsabgleich: jedes im Simulationsstrom enthaltene Ereignis ist entweder nachweislich zugestellt (einzeln/im Batch) oder nachweislich regelkonform verworfen (deaktiviertes Projekt, fremdes Projekt) — mit Vermerk, nicht lautlos; Batching-Reihenfolge und Sequenzlückenlosigkeit geprüft.
3. Provozierter Ausfall: Stall der Orchestrierungs-Session während anstehender Ereignisse — Ereignisse werden vorgehalten, nach Heilung sequenzgetreu und vollständig zugestellt (Uncertainty-Marker wo nötig).

---

### Schicht (d) — Schritt 4: Kommunikationsschnittstelle — Meldungen starten Aufgaben und ACP-Sessions

**Ziel:** Die Kommunikationsschnittstelle (MCP) ist implementiert und nachgewiesen: Sie startet durch Meldungen Aufgaben und beginnt ACP-Sessions (AK-22, erster Teil).

**Inhalt (grob):** **Neubau des mutierenden MCP-Werkzeugapparats** mit übertragenen Vertragsmustern (V2): Loopback-Transport mit sessionbezogenen Tokens, Idempotenz, Confirmation-Fluss, Fehlercodes aus der alten Welt als übernommenes Vertragswissen — aber ohne jede Kopplung an den klassischen WorkItem-/DevelopmentProcess-Lebenszyklus: die neue Anwendung startet ACP-Sessions selbst. Werkzeugumfang orientiert sich an den übernommenen Verträgen (Aufgaben starten, Zwischenprompts, Status, Pausierung), die Ausprägung ist Lifecycle-Inhalt.

**Abhängigkeiten:** Schicht (c) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht e):**

1. Kalenderzeit-Dauerbetrieb (Annahme: 48 h) der Schnittstelle unter simuliertem Orchestrierer-Verhalten (erweiterter AcpTestServer als MCP-tool-callende Gegenseite).
2. Vollständigkeitsabgleich: jede am Transport nachgewiesene Meldung (serverseitiger Beobachtungskanal) hat einen korrespondierenden, durable nachweisbaren Effekt (Aufgabe gestartet/ACP-Session begonnen/ablehnender Fehlercode) — Idempotenz-Nachweis bei wiederholten Aufrufen, Confirmation-Nachweis bei bestätigungspflichtigen Aktionen.
3. Provozierte Ausfälle: Abbruch mitten im Werkzeugaufruf, doppelte Zustellung derselben Meldung, Token-Widerruf während laufender Session — definierte, sichtbare Behandlung ohne stille Halbzustände.

---

### Schicht (e) — Schritt 5: Feste Prompts — generisch nach DF-1 bis DF-4

**Ziel:** Feste Prompts werden an die ACP-Sessions übergeben — generisch gemäß DF-1 bis DF-4: Systemprompts beschreiben nur die Host-Interaktion, das Ereignisverhalten kommt ausschließlich aus dem Nutzerregelwerk/Skill (AK-22, zweiter Teil).

**Inhalt (grob):** Übernahme des Prompt-Composer als Bibliothek mit inhaltlicher Neujustierung (die dokumentierte DF-1-Abweichung — Verhaltenspolitik im fest verdrahteten Systemprompt — wird beseitigt); Skill-Brücke übernommen (unverändert direkt nutzbar), jetzt gegen die **versionierte Repo-Fassung** des Skills gespiegelt; Verankerung des Ergänzungsprompts über den Initialprompt hinaus (Erkenntnis der alten Welt: einmalige User-Turn-Nachricht verliert Steuerungswirkung); blockierender Zustand bei fehlendem Regelwerk (DF-4).

**Abhängigkeiten:** Schicht (d) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht f):**

1. Kalenderzeit-Dauerbetrieb (Annahme: 48 h); Transportnachweis der Prompts über den Beobachtungskanal des simulierten Devin (welche Prompts den Transport tatsächlich erreichten).
2. Vollständigkeits-/Kohärenzabgleich: Skill-Snapshot-Kohärenz pro Session-Start nachgewiesen; DF-Konformität dokumentiert (kein Ereignisverhalten im Systemprompt — Negativnachweis).
3. Provozierter Ausfall: Skill-Versionwechsel im Benutzerverzeichnis/Repo während laufender Sessions — definiertes Spiegelungs-/Aktualisierungsverhalten ohne korrupte Homes (Backup-Rollback-Muster der alten Welt).

---

### Schicht (f) — Schritt 6: ACP-Ausgaben — verarbeitet und abgesichert

**Ziel:** Die Ausgaben der ACP-Sessions sind implementiert und abgesichert (AK-22, dritter Teil).

**Inhalt (grob):** Übernahme der ACP-Client-Seite als Bibliothek (direkt, sauberster Baustein) inklusive Permission-Auto-Response für unbeaufsichtigte Sessions (#598-Erkenntnis); durable Transkript-/Ausgabeaufzeichnung als Datenquelle erster Klasse (Schritt-13-Konzept der alten Welt: konsolidiert persistieren statt rohe Tokenfragmente); **Turn-Liveness als Normalfall** (#603): Fortschrittsbeobachtung je Turn — nicht nur Timeout — mit definierter Stall-Behandlung (Abbruch, Session-Neuaufbau, Redelivery mit Uncertainty-Marker) und Eskalationspfad.

**Abhängigkeiten:** Schicht (e) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht g):**

1. Kalenderzeit-Dauerbetrieb (Annahme: 48 h) mit dem stallfähigen simulierten Devin — der Simulator erzeugt in diesem Zeitraum wiederholt Stall-/Liveness-Szenarien im Dauerlauf, nicht nur als Einzelprobe.
2. Vollständigkeitsabgleich: jede begonnene Turn-Absicht hat einen durable nachweisbaren Ausgang; jede Stall-Behandlung ist protokolliert und führt zu definiertem neuem Zustand, nie zu stillem Warten.
3. Provozierte Ausfälle: nicht-quittierender Turn (Wiederbelebung nachweislich automatisch), Session-Prozess-Tod mitten im Turn, Permission-Verhungern — jeweils mit automatischer Heilung oder konkreter Meldung.

---

### Schicht (g) — Schritt 7: Orchestrierer-Anbindung

**Ziel:** Der Orchestrierer ist angebunden — die projektbezogene Orchestrierungs-Session steuert über die Kommunikationsschnittstelle Aufgaben und Sessions gegen reale Ereignisse (AK-22, vierter Teil).

**Inhalt (grob):** Zusammenschalten der betriebsbewiesenen Einzelschichten zum geschlossenen Kreis: Ereignis → Filter/Batch → Orchestrierer-Prompt → Werkzeugaufruf → Aufgaben-/Session-Start — zunächst weiter im Simulationsverbund (lokale IIS-Nutzdaten, teils simulierter, teils echter Devin); Zustandsmaschine und Rekonstruktionspflicht beim Wiederanlauf wirken über den versionierten Skill (Schritt-11-Konzept); Wiederanlauf-Rekonstruktion wird gegen provozierte Neustarts des gesamten Verbunds nachgewiesen.

**Abhängigkeiten:** Schicht (f) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht h):**

1. Kalenderzeit-Dauerbetrieb (Annahme: 48 h) des geschlossenen Kreises gegen den realen Nutzdatenstrom der lokalen Simulation.
2. Vollständigkeitsabgleich End-to-end innerhalb der Simulation: jedes zugestellte Ereignis hat einen nachweisbaren orchestriererseitigen Verarbeitungsausgang; Rekonstruktion nach Komplettneustart rekonstruiert denselben Zustand (kein Zustandsverlust, keine Doppelverarbeitung).
3. Provozierte Ausfälle: Neustart der gesamten neuen Anwendung mitten in aktiver Verarbeitung; Orchestrierer-Turn-Stall bei anstehenden Aufgaben; Ausfall der ACP-Worker-Session bei laufendem Auftrag.

---

### Schicht (h) — Schritt 8: Agentseitiges eigenständiges Arbeiten

**Ziel:** Der Agent legt Issues an, kommentiert, weist zu — vollständig eigenständig; jede Aktion per Log/Statusschnittstelle nachprüfbar (AK-23). Aufgaben werden **real automatisch verarbeitet** — End-to-End am Sample-Calculator wie in FA-6/AK-6, jetzt über die kopflose Anwendung.

**Inhalt (grob):** GitHub-Schreibwirkung der Orchestrierung (Vertragsmuster aus Schritt 9b der alten Welt übernommen) mit Delegations-/Bestätigungsdisziplin; echter Devin, echtes Sample-Calculator-Repository, echter produktiver Ereignisstrom (nun nicht mehr nur lesend); der End-to-End-Nachweis FA-6 wird über die neue Anwendung geführt: Beispielaufgabe automatisiert umgesetzt bis zum Pull Request mit Pre-Release.

**Abhängigkeiten:** Schicht (g) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht i) — zugleich AK-24:**

1. Kalenderzeit-Dauerbetrieb (Annahme: 72 h) im realen, produktiven Sample-Calculator-Betrieb.
2. **Reale automatische Verarbeitung nachgewiesen:** mindestens eine Beispielaufgabe vollständig automatisiert über die Kette Webhook → Status-Anwendung → neue Anwendung → Orchestrierung → Worker umgesetzt, in einem Pull Request mit Pre-Release geendet (FA-6/AK-6) — ergänzt um agentseitige Issue-Anlage/Kommentierung/Zuweisung, jeweils per Log nachprüfbar (AK-23).
3. Vollständigkeitsabgleich gegen die GitHub-Wahrheit über den gesamten Zeitraum: kein Ereignis des verarbeiteten Repositories fehlt oder ist falsch zugeordnet; jede GitHub-Schreibaktion ist einem durable nachweisbaren Orchestrierungsentscheid zugeordnet.
4. Provozierter Ausfall im realen Betrieb: Abbruch mitten in einer realen Aufgabenbearbeitung mit nachgewiesener Wiederaufnahme/Uncertainty-Behandlung.

---

### Schicht (i) — Schritt 9: Überführung in die Softwareschmiede

**Ziel:** Die bewiesene Anwendung wird in die Softwareschmiede überführt — die Form (eigene Bibliothek o. ä.) wird jetzt entschieden (AK-24 als Eintrittsgatter bereits erfüllt).

**Inhalt (grob):** **Verbindlicher Entscheidungspunkt Persistenz/Integration (V1):** Zusammenführung oder Migration des eigenen Speichers mit der EF-Datenhaltung der Softwareschmiede; Auflösung der bewussten Redundanz der Projektkonfiguration (Projekte/Repositories/WorkItems sind fachlich geteilte Größen); Entscheidung über Prozessform (eigenständiger Prozess mit UI-Anbindung, Bibliothek in der App, oder Hybrid) — begründet mit den nun vorliegenden Betriebserfahrungen. Integrationsarchitektur für die Lesepfade der UI (Transkript, Warteschlangen, Audit) und die UI-seitige Prompt-Einspeisung, die in der Kopflos-Phase bewusst entbehrlich waren. Das Schicksal der alten WPF-Orchestrierung (Entfernung der verwaisten klassischen Automatismen und der alten Orchestrierungs-Implementierung) wird hier entschieden und vollzogen.

**Abhängigkeiten:** Schicht (h) mit erfülltem Gatter (AK-24: reale automatische Verarbeitung erbracht).

**Betriebsgatter (Eintritt in Schicht j):**

1. Die Integrationsform ist entschieden, umgesetzt und im vereinigten Betrieb nachgewiesen: die Softwareschmiede verarbeitet Aufgaben real automatisch über den überführten Pfad — Dauerbetrieb über eine mit dem Nutzer vereinbarte Spanne (Annahme: 72 h) im produktiven Einsatz.
2. Vollständigkeitsabgleich und provozierte Ausfälle in der integrierten Form wiederholt (gleiche Kriterien wie Schicht h, jetzt gegen die Integration).
3. Kein Datenverlust/Keine Doppelverarbeitung durch die Migration selbst — Migrationsnachweis dokumentiert und wiederholbar.

---

### Schicht (j) — Schritt 10: UI zuletzt — „weil ich dann ins Spiel komme"

**Ziel:** Vollständige Einbettung in die Benutzeroberfläche. Die Integrationsanforderungen FA-8 (Stitch-Redesign) und FA-10 bis FA-17 (Chat-Modell, Projektchat, einheitliche Aufgabenliste, Warteschlangen, Audit im Menü) werden umgesetzt — mit Abnahme durch den Endanwender (AK-25).

**Inhalt (grob):** Die in den Schritten 13–17 der alten Welt entstandenen Oberflächen und Konzepte (Projektchat als aggregierter Gesprächsstrom, chatartige Warteschlangen, Aufgabenlisten-Einheitlichkeit, menüaufgerufene Audit-Einsicht, Adapter-/Datenquellen-Abstraktion statt zweiter Chat-Implementierung) sind **Integrationsgut** — sie werden auf die überführte Architektur ausgerichtet, nicht neu erfunden, aber auch nicht ungeprüft übernommen (ihre Datenquellen ändern sich mit Schicht i). Stitch-Redesign der verbleibenden Oberflächen (FA-8); Mehr-Sessions-Fähigkeit mit Zweckbeschreibung (Ergänzung 2026-12-22) wird in dieser Schicht eingeordnet; Endanwender-Abnahme verbindlich — Agenten-Abnahme ersetzt sie nicht (Prozesslearning).

**Abhängigkeiten:** Schicht (i) mit erfülltem Gatter (AK-25).

**Betriebsgatter (Projektabschluss):**

1. Endanwender-Abnahme der Oberflächen an der nutzbaren UI; AK-9 bis AK-15 und AK-7 (Stitch) erfüllt.
2. Die Kette läuft im vereinigten Produktivbetrieb über die vereinbarte Kalenderzeit; die klassischen Automatismen sind endgültig entfernt, #602 damit obsolet statt akzeptiert.
3. Alle Verifikationsregister-Einträge des Projekts sind vollständig und unabhängig prüfbar.

---

## 4. Übernahmeplan (aus der Bestandsaufnahme — ehrlich, ohne Schönfärberei)

| Baustein | Übernahmeform | Ehrliche Anmerkung |
|---|---|---|
| Status-Server (Webhook/Queue/Lease/Reconciliation/Backfill) | **direkt, unverändert weiterbetrieben** | Bleibt auf dem Linux-Server; Fanout-/Vollständigkeit im Dauerbetrieb bislang unbewiesen; keine Totalebenen-Überwachung vorhanden — deshalb Gegenstand der Schicht-(a)-Gatter. |
| `ScmWorkOrderPullClient` + Fehlerklassifizierung + Pull-Probe | **direkt** | Reiner HTTP-Client; Token-/Consumer-Registrierung für die neue Instanz muss geklärt werden. |
| Pull-Hintergrunddienst (`ScmSmartWorkOrderPullService`) | **entkoppeln** | AppSettings-/CredentialStore-/PeriodicBackgroundService-Bezüge lösen; Fehlersichtbarkeit in eigene Status-Schnittstelle. |
| `ProjectOrchestrationEventStore`/Watermarks/Dedupe/Batching | **als Bibliothek direkt** | Nahezu reine Fachlogik; wandert in den eigenen Speicher (V1) — Migration der Altdaten entfällt in der Kopflos-Phase bewusst. |
| `ProjectOrchestrationSessionManager`/`Host`/Registry | **entkoppeln** | Wertvollster, am härtesten erkämpfter Bestand — aber EF-Scope-Sharing und App-Lebenszyklus lösen; Recovery-Pfade historisch fehleranfällig; Turn-Liveness (#603) ungeheilt, wird in Schicht f neu verankert. |
| `OrchestrationMcpServer` (Loopback/Token/Idempotenz/Confirmation) | **entkoppeln** | Transport direkt nutzbar; DB-Kopplung über Scopes lösen. |
| `OrchestrationMcpToolService`-Werkzeuge | **Neubau mit Wissenstransfer** | Heute tief im klassischen WorkItem-/Plugin-Lebenszyklus verwoben (#587-Muster). Übertragen werden nur: Vertragsform, Idempotenzmuster, Confirmation-Fluss, Fehlercodes. |
| ACP-Client (`AcpSession`/`AcpJsonRpcConnection`/Permission-Policy) | **als Bibliothek direkt** | Sauberster Baustein des Bestands — keinerlei UI-/EF-Verklebung. |
| Devin-Backend/LayoutFactory/Isolation/NativeResolver | **entkoppeln** | Einziger harter App-Bezug ist der CredentialStore; #604 ungeheilt — Restart-Budgetierung und Isolationsprüfung werden neu verankert (Schicht b). |
| `OrchestrationSkillBridge` | **direkt** | Reine Dateilogik; neu: Spiegelung gegen versionierte Repo-Fassung (V4). |
| `OrchestrationPromptComposer`/Prompt-Vermögenswerte | **als Bibliothek, inhaltlich neu justiert** | Verhaltenspolitik im Systemprompt widerspricht DF-1 — wird in Schicht e beseitigt. |
| EF-SQLite-Datenhaltung | **nicht übernommen in der Kopflos-Phase** | Eigener Speicher (V1); Zusammenführung ist Entscheidung der Schicht i. |
| `AcpTestServer` (simulierter Devin) | **direkt + Erweiterung** | Erweiterung um Stall-/Liveness-Szenarien und orchestriererseitiges MCP-Verhalten ist zwingender Inhalt der Schicht b — genau diese Szenarien fehlen heute. |
| `RecordingOrchestrationAgentBackend` + MCP-Zugangsnaht | **direkt, aus WPF-E2E-Kopplung gelöst** | Testtreiber für Schichten b–d. |
| StatusServer-Testhost (`StatusWebApplicationFactory`) | **direkt** | Für Integrationstests; ergänzt um die lokale IIS-Produktivinstanz der Simulation. |
| Orchestrierungs-UI der Schritte 13–17 (Chat/Warteschlangen/Audit) | **Integrationsgut für Schicht j** | Nicht Teil der Kopflos-Phase; Datenquellen ändern sich in Schicht i — Ausrichtung statt ungeprüfter Übernahme. |
| Klassischer Pfad (ScmEventOrchestrator, ConPTY, Prompt-Anhänge) | **nicht übernommen** | Fällt weg (11.5.1); #602 bewusst akzeptiert bis zur endgültigen Entfernung in Schicht i. |
| Skill `softwareschmiede-scm-events` | **versioniert ins Repo überführt** (Schritt 0) | Heute unversionierte Benutzerdatei — größtes Einzelrisiko der Wissensbasis. |

## 5. Parallelisierungs- und Sequenzierungslogik

**Streng sequenziell (Gatter!):** Die Schichten a→h in ihrer vorgegebenen Reihenfolge — keine Schicht wird implementiert, bevor das Gatter der vorherigen erfüllt ist. Die Gatter sind keine Formalie: Ein nicht erfülltes Gatter (Kalenderzeit abgelaufen mit Unterbrechung, Vollständigkeitslücke, provozierter Ausfall nicht geheilt) führt in die Schichtdiagnose, nicht in die nächste Schicht.

**Maximal ein Implementierungsschritt gleichzeitig** (V5). Nie zwei Schichten parallel im Bau.

**Parallel erlaubt und ausdrücklich erwünscht (Nutzung der Gatter-Kalenderzeit statt Totwarten):**

- Die **laufenden Betriebsnachweise** selbst — sie sind der Zweck der Kalenderzeit.
- **Nicht-implementierende Vorarbeit** des nächsten Schritts: Anforderungskonkretisierung, Gate-Vereinbarung mit dem Nutzer (Zeitdauern!), Entwurfsdokumentation, Lifecycle-Vorbereitung — ohne Produktivcode der nächsten Schicht.
- **Verbesserung der Simulations- und Nachweisinfrastruktur** selbst (Nutzdatenbestand erweitern, Verifikationsregister pflegen, Skill-Abgleich), soweit sie den laufenden Betriebsnachweis nicht verfälscht — jede Änderung an einer unter Nachweis stehenden Komponente **unterbricht** deren Kalenderzeit-Nachweis und startet ihn neu; das ist der Preis und wird ehrlich verrechnet.
- Pflege des Risikoregisters und Aufarbeitung der #604/#603-Erkenntnisse aus Schritt 19/20 der alten Welt.

**Explizit nicht erlaubt:** Implementierung einer späteren Schicht „schon mal" parallel, weil die Kalenderzeit läuft — das ist genau die Fragmentierungsfalle der alten Welt.

## 6. Simulationsstrategie

**Grundprinzip (Vorgabe):** Produktive GitHub-Nutzdaten über lokale IIS-Instanz. Konkret:

1. **Nutzdatenweg (Schritt 0):** Die auf dem Linux-Server eingegangenen echten Webhook-Rohbelege werden exportiert/repliziert und in die lokale IIS-Instanz der Status-Anwendung eingespielt. Der Weg (Export der serverseitigen SQLite-Rohbelege vs. dedizierte Exportschnittstelle vs. Webhook-Replay) ist eigener früher Entscheidungsgegenstand; Kriterien: Vollständigkeit (kein Ereignis verloren im Export), Wiederholbarkeit, Nachvollziehbarkeit der Herkunft je Nutzdatensatz.
2. **Zwei Betriebsmodi je Schicht, klar getrennt:** (a) **Simulationsbetrieb** — lokale IIS-Instanz mit Produktiv-Nutzdaten, simulierter oder echter Devin; hier laufen die provozierten Ausfälle und die Filter-/Batching-Nachweise gefahrlos. (b) **Produktiv-Lesebetrieb** — parallel zieht die neue Anwendung (ab Schicht a) denselben Strom lesend vom produktiven Server (Sample-Calculator-Scope), was die Kalenderzeit-Dauerbetriebe mit echter Ereigniswirklichkeit speist. Schreibwirkung gegen Produktiv gibt es erst ab Schicht h.
3. **Simulierter Devin (AcpTestServer-Basis):** Erweiterung um (a) Turn-Stall-Szenarien (Turn beginnt, quittiert nie — der #603-Normalfall), (b) hängende Permission-Requests, (c) stillen Prozess-Tod, (d) MCP-tool-callendes Orchestrierer-Verhalten für die Schichten d/g. Der Stall-Modus muss im Dauerlauf wiederholt zufällig/gesteuert auftreten können, nicht nur als Einzelprobe — sonst ist der AK-19-Nachweis eine Inszenierung.
4. **Umschaltung simuliert→echt** erfolgt je Schicht als eigener, dokumentierter Nachweis (Schicht b zuerst), nie implizit.

## 7. Risikoregister

| Risiko | Bekannter Beleg | Gegenmaßnahme je Schicht |
|---|---|---|
| Stiller Totalverlust einer Ebene (36h-Blackout, #602-Muster) | Ingestion/Pull/Turn tot ohne Meldung | Ab Schicht a: Totalebenen-Herzschläge je Kettenglied mit „zuletzt gesund"-Zeitstempel, agentseitig abrufbar; Stillstand erzeugt konkrete handlungsleitende Meldung. Gatter jeder Schicht enthält den Nachweis, dass kein Glied unbeobachtet ist. |
| Turn-Stalls (#603, zwei dokumentierte Fälle) | Reale Devin-CLI erzeugt nicht-quittierende Turns; 10-min-Kappe allein heilt nicht | Ab Schicht b im Simulator reproduzierbar; ab Schicht f Turn-Liveness als Normalfall (Fortschrittsbeobachtung, Stall-Behandlung mit Neuaufbau/Uncertainty-Marker, Eskalation). Gatter f verlangt wiederholte Stall-Heilung im Dauerlauf. |
| Isolationsbruch + Neustart-Endlosschleife (#604, ungeheilt) | PATH-Verschmutzung; fail-closed erzeugt Loop | Schicht b: Isolationsprüfung vor jedem Start, Startfehler-Budget mit exponentiellem Backoff und Obergrenze, dauerhafter Fehlerzustand als sichtbarer Zustand erster Klasse. Provozierter Isolationsbruch ist Gatter-Nachweis. Übernahme der Schritt-19-Ermittlungsergebnisse (laufende Untersuchung der alten Welt) als Wissensinput. |
| Fanout-/Vollständigkeitslücke (#586-Zusatz) | Backfill nur einmalig deployment-verifiziert | Schicht a: wiederholbarer Vollständigkeitsabgleich gegen GitHub-Wahrheit als Dauerbetriebseinrichtung, nicht Einmalnachweis. |
| **Skill unversioniert** | Zentrales Vermögenswert nur als Benutzerdatei | Schritt 0: Repo-Versionierung mit Abgleichweg (V4). Bis dahin blockiert: kein Schichtbeginn. |
| **Kalenderzeit-Risiko** | Gatter kosten echte Zeit (Wochensum über das Projekt) | Gegenmaßnahme: Parallelarbeit nur wie in Abschnitt 5 erlaubt (nicht-implementierende Vorarbeit, Infrastrukturpflege, Entwurf); Kalenderzeit ist bewusst gewollte Betriebsbewährung, nicht Leerlauf — jede Unterbrechung des Nachweises ist selbst ein Befund, der in die Diagnose geht. Verrechnungsregel: Änderung an nachweisstehender Komponente startet deren Kalenderzeit neu — das zwingt zu Änderungsdisziplin, die ihrerseits Betriebsqualität erzeugt. Annahme-Kennzeichnung der Dauern; frühzeitige Vereinbarung mit dem Nutzer, bevor das erste Gatter läuft. |
| Plugin-/Devin-externe Bewegung | ACP-Verhalten/Skill-Konventionen sind externe Ziele | Simulationsbetrieb puffert; Plugin-Wechsel bleibt bewusste Konfigurationsentscheidung des Nutzers (kein Code-Fallback, alte Entscheidung übernommen). |
| Selbst-Hosting-/Desktop-Fragilität | Begründender Ausfall 11.1.5 | Strukturell gelöst durch die Kopflos-Architektur; zusätzlich verbindlich: der Agent beendet niemals Softwareschmiede.App.exe-Prozesse; die neue Anwendung hat keinerlei Prozessabhängigkeit zur WPF-App. |
| Mehrprozess-/Migrationsrisiko bei Integration | SQLite-Kapselungsannahmen, geteilte WorkItems | Bewusst in Schicht i verlagert (V1) — nicht vergessen: als verbindlicher Entscheidungspunkt dokumentiert; Migrationsnachweis ist Gatter-Bestandteil. |

## 8. Abgrenzung zur alten Welt

**Schritte 18–20 des alten Plans:**

- **Schritt 18 (Endanwender-Abnahme der Chat-Oberfläche): entfällt als eigenständiger Schritt.** Die Abnahme wird erst in Schicht j relevant, wenn die UI nach der Integration gebaut/ausgerichtet wird — eine Abnahme der alten Oberflächen vor der Neuorientierung hätte ohnehin Integrationsgut bewertet, das sich in Schicht i ändert.
- **Schritt 19 (#604-Isolationsbruch, „In Arbeit"): wird eingefroren als Implementierungsschritt, überführt als Wissen.** Die laufenden Ermittlungen werden zuende dokumentiert (Ursachenanalyse ist im Repo kaum dokumentiert), aber die Heilung erfolgt nicht mehr im alten Pfad — sie ist Tag-eins-Anforderung der Schicht b der neuen Welt (Isolationsprüfung, Restart-Budgetierung).
- **Schritt 20 (#603-Turn-Liveness, offen): entfällt als Schritt des alten Plans, überführt als Tag-eins-Anforderung** der Schichten b/f der neuen Welt (Fortschrittsbeobachtung, Stall-Behandlung, Eskalation) — dort ist sie ohnehin verbindlicher als je im alten Plan.

**Laufender Live-Test der WPF-Orchestrierung (Schritt 9, Issue #3):** wird **nicht mehr als kritischer Nachweis** weiterverfolgt, aber **nicht abgebrochen** — er läuft als Evidenzquelle weiter: Jeder dort auftretende Ausfall (Turn-Stalls, Wiederbelebungsverhalten) ist realer Beobachtungsinput für die Schichten b–h der neuen Welt. Eine Doppelverarbeitungsgefahr besteht nicht, solange die neue Anwendung bis Schicht h nur lesend am produktiven Strom hängt; vor Schicht h wird die alte WPF-Orchestrierung deaktiviert, um die reale Verarbeitung nicht zu konkurrieren — Zeitpunkt als Gate-Vorbereitung der Schicht h festlegen.

**UI-Schritte 13–17 (Projektchat, Warteschlangen, Audit-Menü, Aufgabenliste):** vollständig **Integrationsgut für Schicht j**. Ihre Fachkonzepte (aggregierter Gesprächsstrom, chatartige Warteschlangen, Adapter-Architektur, Endanwender-Abnahme-Disziplin) sind bestätigtes Wissen; ihre Implementierung wird in Schicht j auf die überführte Architektur ausgerichtet. Bis dahin wird an ihnen nichts weitergebaut (Nicht-Ziel 11.5.2: keine UI vor Integrationsreife). Die resx-Nacharbeit von Schritt 10 wird nur für überlebende Oberflächen fortgeführt, Timeline-spezifische Restarbeit eingestellt.

**Schritte 1–12, 9b der alten Welt:** real erbracht und abgenommen — sie sind das Übernahmegut der Tabelle in Abschnitt 4. Ihre Nachweise bleiben als Dokumentation gültig, werden aber in der neuen Welt nicht als Betriebsnachweise anerkannt: Die Betriebsgatter der neuen Schichten werden vollständig neu und eigenständig erbracht.

## 9. Verifikationsregister-Konzept

Damit Betriebsnachweise unabhängig prüfbar sind (nicht nur agentenbehauptet), gilt verbindlich:

1. **Durable Aufzeichnung je Nachweis:** Jeder Betriebsnachweis (Kalenderzeit-Lauf, Vollständigkeitsabgleich, provozierter Ausfall) wird als Register-Eintrag im Repository dokumentiert — mit Zeitraum, Konfiguration (Version, Simulations-/Produktivmodus, Nutzdatenbestand), Ergebnis, Abweichungen und den konkreten Belegquellen (Logpfade/Zeiträume, Status-Schnittstellen-Auszüge, Zählstände).
2. **Maschinell entstehende Belege, nicht nachträglich erzählte:** Die neue Anwendung führt von Schicht a an ein **Betriebstagebuch** (durable, append-only): Herzschläge je Ebene, Ereigniseingänge, Stall-Erkennungen, Wiederbelebungen, Fehlerzustände. Register-Einträge zitieren dieses Tagebuch — ein Nachweis ohne Tagebuchbeleg gilt nicht.
3. **Unabhängige Prüfbarkeit:** Jeder Register-Eintrag benennt, wie ein Dritter (oder der Nutzer) den Nachweis selbst nachprüfen kann — welche Abfrage gegen die Status-Schnittstelle, welcher Logabschnitt, welcher GitHub-Abgleich. Die GitHub-Wahrheit (tatsächliche Issue-/PR-/Kommentar-Historie) ist die externe, unbestechliche Referenz des Vollständigkeitsabgleichs.
4. **Provozierte Ausfälle sind Protokolle, nicht Behauptungen:** Jeder provozierte Ausfall dokumentiert Auslösung (wie provoziert), erwartetes Verhalten, tatsächlichen Verlauf mit Zeitmarken, Endzustand — inklusive der Fälle, in denen die Heilung **nicht** wie erwartet lief (das sind die wertvollsten Einträge).
5. **Fortschreibung:** Das Register lebt im Projektverzeichnis (`docs/projects/projekt-ereignisverarbeitung/`), ein Registerabschnitt je Schicht; es wird mit jedem Gatter-Antrag vorgelegt und ist Bestandteil der Gate-Entscheidung des Nutzers.

---

## 10. Übersichtstabelle

| Schritt | Inhalt | Abhängigkeit | Gatter-Kern |
|---|---|---|---|
| 0 (Vorlauf) | Skill-Versionierung, Nutzdaten-Exportweg, lokale IIS-Status-Instanz, Langzeit-Nachweisinfrastruktur, Projektgerüst | keine | Nutzdatenweg wiederholbar nachgewiesen; Skill im Repo; Gerüst meldet Gesundheit selbst |
| 1 / Schicht (a) | Zuverlässiger Ereignis-Abruf über Zeit, Totalebenen-Überwachung | 0 | 72 h Dauerbetrieb (Annahme); Vollständigkeit vs. GitHub-Wahrheit; provozierte Ausfälle geheilt |
| 2 / Schicht (b) | Orchestrierungs-Session-Start, simuliert dann echt; Isolation + Restart-Budget | 1 | 72 h Start-Zuverlässigkeit; provozierter Stall/Isolationsbruch ohne Endlosschleife |
| 3 / Schicht (c) | Ereignis-Filterung, Per-Projekt-Schalter, Batching gegen reale Nutzdaten | 2 | 72 h; jedes Ereignis zugestellt oder regelkonform verworfen mit Vermerk; Stall-Vorhaltung sequenzgetreu nachgeliefert |
| 4 / Schicht (d) | Kommunikationsschnittstelle (MCP-Neubau mit Vertrags-Wissenstransfer) | 3 | 48 h; jede Meldung mit durablem Effekt; Idempotenz/Confirmation nachgewiesen; Abbruch-Halbzustände ausgeschlossen |
| 5 / Schicht (e) | Feste Prompts generisch (DF-1–4), Skill-Brücke gegen Repo-Fassung | 4 | 48 h; Transportnachweis der Prompts; Skill-Kohärenz; Skill-Wechsel ohne korruptes Home |
| 6 / Schicht (f) | ACP-Ausgaben verarbeitet/abgesichert, Turn-Liveness als Normalfall | 5 | 48 h mit wiederholten Stall-Szenarien im Dauerlauf; jede Turn-Absicht mit Ausgang; automatische Stall-Heilung |
| 7 / Schicht (g) | Orchestrierer-Anbindung, geschlossener Kreis in Simulation | 6 | 48 h geschlossener Kreis; Rekonstruktion nach Komplettneustart ohne Verlust/Doppelung |
| 8 / Schicht (h) | Agentseitiges eigenständiges Arbeiten, realer End-to-End am Sample-Calculator | 7 | 72 h realer Betrieb; Aufgabe automatisch bis PR mit Pre-Release (AK-6/AK-23/AK-24); Vollständigkeit real; Ausfall mitten in realer Arbeit geheilt |
| 9 / Schicht (i) | Überführung in die Softwareschmiede — Persistenz-/Integrationsentscheidung, Entfernung der alten Welt | 8 | 72 h vereinigter Betrieb; Gatter h in integrierter Form wiederholt; Migration ohne Verlust/Doppelung |
| 10 / Schicht (j) | UI zuletzt: FA-8, FA-10–17, Stitch, Mehr-Sessions — mit Endanwender | 9 | Endanwender-Abnahme; AK-9–15/AK-7; Produktivbetrieb; klassische Automatismen endgültig entfernt |
