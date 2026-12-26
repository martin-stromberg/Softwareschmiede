# Projektplan: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Stand: 2026-12-25, Branch `projekt-ereignisverarbeitung` (ursprünglich überarbeitet nach dem unabhängigen Kreuzverhör `plan-review.md` und den Nutzerentscheidungen vom 2026-12-20/21; fortgeschrieben um die Chat-Orchestrierungs-Anforderungen FA-10 bis FA-17 vom 2026-12-25; nachgeplant nach dem Prüfbericht `project-plan-check.md`: AK-7-Designabdeckung der Ersatzoberflächen in Vorgehensentscheidung 17, Schritt-9-Einordnung in Vorgehensentscheidung 18, akzeptanzkriterien-scharfer Schritt-10-Restumfang)
Eingaben: `requirement.md` in der verbindlichen Fassung (FA-1 bis FA-17, DF-1 bis DF-4, Ergänzungen vom 2026-12-22 und 2026-12-25), `inventory.md` mit Detaildateien einschließlich `inventory/chat-orchestrierungs-ui.md`, Kontext-Issues #583/#584/#586/#587/#588/#598, `plan-review.md` (codeverifizierte Befunde K1/K2, M1–M6)

---

## Übersicht

**Projekttitel:** Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

**Gesamtziel:** Die Ereignisverarbeitung der Softwareschmiede — vom Eintreffen der Webhook-Ereignisse im Status-Server über deren Zwischenspeicherung und Abruf durch die WPF-Anwendung bis zur automatisierten Aufgabenumsetzung durch die smarte Orchestrierung — funktioniert zuverlässig und ohne lautlosen Verlust. Das Verhalten im Umgang mit Ereignissen ist nicht fest verdrahtet, sondern entsteht aus einem generischen Systemprompt (nur Host-Interaktionsmechanismus) plus dem anwenderseitigen Ergänzungsprompt, der auf einen in seinem Benutzerverzeichnis abgelegten Skill (Erstellung im Nutzerinterview, Schritt 8) verweist. Der End-to-End-Nachweis erfolgt an einer Beispielaufgabe im Repository „Sample-Calculator", die automatisiert umgesetzt wird und in einem Pull Request mit Pre-Release endet. Ein per-Projekt-Schalter sorgt dafür, dass bei den Tests nur dieses Repository verarbeitet wird (FA-7) — er wird als allererster Schritt umgesetzt, damit alle späteren externen Verifikationen kontrolliert ablaufen.

**Betroffene Bereiche:**

- **WPF-Anwendung** (`src/Softwareschmiede`, `src/Softwareschmiede.App`): per-Projekt-Schalter (FA-7), Pull-Dienst, Aktivierungszertifizierung, Fehlerklassifizierung und Anwender-Meldungen (FA-2), Host-Lebenszyklus/Turn-Überwachung, SQLite-Resilienz, Ingestion/Projektzuordnung (FA-3), Plugin-Auflösung (#587), Prompt-System und Skill-Brücke (FA-4), Orchestrierer-Batching (FA-5), Transkript-/Ereignis-Datenbereitstellung sowie Projektchat, Warteschlangen und menüaufgerufene Audit-Einsicht (FA-10 bis FA-17).
- **Status-Server** (`server/Softwareschmiede.StatusServer`): Webhook-Eingang, Fanout-Nachrüstung mit Backfill-Horizont, Token-/Consumer-Art-Verwaltung (FA-1), Update-/Deployment-Trigger-Infrastruktur, Sichtbarkeit dauerhafter Fehlerzustände.
- **Extern:** produktiver Status-Server (`mstromberg.ddns.net`), GitHub/Sample-Calculator-Repository, produktive Testinstallation des Nutzers (FA-6).

**Nicht-Ziele:** Genereller UI/UX-Umbau der übrigen Anwendung (UI/UX ist vorerst zweitrangig — Ausnahme: die ausdrücklich angeforderten Orchestrierungs-Oberflächen; der Timeline-Anteil des Schritts 10 wird dabei durch die Chat- und Warteschlangen-Oberflächen der Schritte 13–18 ersetzt — sowie die geforderte ehrliche *Kennzeichnung* der Prompt-Anhänge), inhaltliche Vorarbeit für die Neubeginn-Vision #583, **kein appseitiges Skill-Authoring/-Management** (der Skill wird im Nutzerinterview in Schritt 8 erstellt; die Anwendung selbst enthält keine Skill-Verwaltungsfunktion), **keine Worker-Skill-Brücke** (der Skill wirkt ausschließlich für den Orchestrierer — Nutzerentscheidung 2026-12-20/21), keine automatische Plugin-Fallback-Funktion für den Fall instabiler Devin-ACP-Nutzung (bewusste Konfigurationsentscheidung des Nutzers, siehe Vorgehensentscheidung 8), **keine Mehr-Sessions-Fähigkeit pro Aufgabe** in den Schritten 13–18 (die Anforderung vom 2026-12-22 bleibt eigener späterer Projektabschnitt; die Chat-Umstellung wird nur mehr-session-fest konzipiert) und **keine Änderung der Audit-Fachlogik/Datenerfassung** (verlagert wird nur ihre Präsentation). Die SignalR-Reconnect-Flut der Remote-Übersicht bleibt ausgespart, wird aber als Nebenrisiko der Nachweisführung benannt (siehe Schritt 9). Die Befund-Issues #586/#587 werden nur insoweit bearbeitet, als sie den Anforderungen im Weg stehen — das trifft auf ihre Kernmängel vollständig zu.

**Ausgangslage der Testinstallation (2026-12-20/21, vom Nutzer bestätigt):** Die smarte Orchestrierung ist in der Testinstallation aktuell **deaktiviert** (`scm.processing.mode = 0`). Das entschärft die akute Gefährdung, ändert aber nichts an der Schrittfolge: Schritt 3 verlangt die Aktivierung, und alle serverseitigen Änderungen ab Schritt 2 erzeugen nachrüstete Smart-Aufträge, die bei Aktivierung verarbeitungswirksam würden — der Schalter (Schritt 1) muss daher vorher existieren.

---

## Grobe Vorgehensentscheidungen

### 1. Der per-Projekt-Schalter ist der erste Schritt — Schutz vor den eigenen Verifikationen (Auflösung von K1)

Das Kreuzverhör hat nachgewiesen: Die ursprüngliche Platzierung des Schalters im vierten Schritt beruhte auf einer falschen Tatsachenbehauptung („alle Schritte, die kontrollierte Tests brauchen, liegen nach Schritt 4"). Tatsächlich verarbeiten schon das Server-Deployment mit Fanout-Nachrüstung und die externe Aktivierungs-Verifikation reale Ereignisse aller Repositories des Nutzers — mit dem dann noch defekten Plugin-Resolver (#587). Der Schalter ist technisch ein schlanker, persistierter Filter an einer existierenden, getesteten Ingestion-Stelle (`SmartOrchestrationIngestionService`), vollständig clientseitig und lokal verifizierbar, ohne Abhängigkeit von irgendeinem anderen Schritt. Er wird daher als **eigener kleiner Vorlauf-Schritt 1** vor alles andere gesetzt: Jede spätere externe Verifikation mit Verarbeitungswirkung setzt ihn voraus. Die frühere Gegenbegründung („künstlich klein") ist widerlegt — die Zuordnungslogik existiert bereits; der Schalter ist ein zusätzlicher Filter, kein Neubau.

### 2. Verbindlicher Backfill-Horizont: nur Ereignisse ab Bereitstellung (Auflösung von K2)

Nutzerentscheidung 2026-12-20/21, verbindlich: **Nachrüstungswürdig sind ausschließlich Ereignisse, die nach der Smart-Token-Registrierung bzw. nach der Bereitstellung des neuen Serverstands eingegangen sind.** Historische Ereignisse werden nicht orchestriert; die verwaisten Erprobungsereignisse vom 2026-12-20 bleiben unverarbeitet (die Erprobung ist manuell abgeschlossen — dokumentierte Entscheidung, nicht Implementierungszufall). Konkret heißt das: Die Nachrüstung erhält ein Start-Watermark je Consumer-Art (Registrierungs-/Bereitstellungszeitpunkt) und startet niemals bei `RepositoryLinkedUtc`; die Reconciliation wird gegen Massenanlage gehärtet. Ohne diesen Cutoff würde das erste Deployment die gesamte Repository-Historie als Smart-Arbeitsaufträge erzeugen (consumer-spezifische Dedupe schützt nicht, `ScmWorkOrderStore.cs:47-58`) — der worst case des Projekts.

### 3. Auf den vorhandenen Bausteinen aufbauen, nicht neu erfinden

Durable Ingestion vor Quittierung (`GitHubWebhookIngestionService.cs:70-177`), das Lease-Protokoll mit Retry-Staffel, das clientseitige Batching mit Dedupe sowie die saubere Projektzuordnung mit Konfliktdiagnose bleiben die Fundamente — durch das Kreuzverhör stichprobenverifiziert. Eine Ausnahme von „unverändert erhalten" ist allerdings erkannt und eingeplant: Das Endstatus-Verhalten des Lease-Protokolls (spurlose Löschung endgültig fehlgeschlagener Aufträge) und der `NotApplicable`-Endlos-Release-Loop verletzen die Projektregel „kein lautloser Verlust" und werden in den Schritten 2 bzw. 5 behoben (siehe Vorgehensentscheidung 6). Ebenso wird die existierende Ergänzungsprompt-Mechanik nicht ersetzt, sondern im smarten Pfad wirksam verankert.

### 4. „Zuverlässig" operationalisieren als: kein lautloser Verlust, jede dauerhafte Unterbrechung erzeugt eine verwertbare Anwender-Meldung

Unverändert die projektweite Kernregel: Jede dauerhafte Unterbrechung der Kette erzeugt entweder automatische Heilung oder eine konkrete, handlungsleitende Meldung — auf **jedem** Glied der Kette, einschließlich der vom Kreuzverhör aufgedeckten serverseitigen Endverluste (siehe Vorgehensentscheidung 6) und des hängenden Turns bei lebendem Host (siehe Schritt 4). Quantitative Latenzgarantien werden nicht gefordert.

### 5. Designfestlegung DF mit nutzerseitigem Skill — korrigierte Diagnose (M2)

Systemprompts werden generisch (nur Host-Interaktionsmechanismus); das Ereignisverhalten kommt aus dem Ergänzungsprompt des Nutzers, der auf seinen Skill im Benutzerverzeichnis verweist (Erstellung im Nutzerinterview, Schritt 8). **Korrektur der Plandiagnose nach plan-review.md 2.1:** Der Ergänzungsprompt geht bei Session-Wiederaufnahme/Neuaufbau **nicht** verloren — er wird bei jedem `EnsureSessionAsync` erneut zugestellt (`ProjectOrchestrationSessionHost.cs:913-918`). Der echte Gap ist die **Verankerung**: Er steht weder im Systemprompt noch im AGENTS.md-Profil noch in den Batch-Prompts, sondern ist nur eine einmalige User-Turn-Nachricht je Sessionstart, deren Steuerungswirkung über langlebige Sessions und viele Turns abnimmt. Der Lösungshebel von Schritt 6 zielt daher auf Verankerung (Systemprompt/AGENTS.md-Profil/Batch-Prompts), nicht auf Zustellhäufigkeit. Der Skill wirkt nur für den **Orchestrierer** (Nutzerentscheidung — Worker erhalten ihre Anweisungen als konkrete, vom Orchestrierer formulierte `send_prompt`-Aufträge und sehen nie ein Ereignis; eine Worker-Brücke wäre unbegründeter Scope). Aus DF-4 folgt unverändert: Ein fehlender/leerer Ergänzungsprompt ist ein blockierender Aktivierungszustand.

### 6. Serverseitige Endverluste und der NotApplicable-Loop werden behoben, nicht als Fundament akzeptiert (M4)

Zwei vom Kreuzverhör codeverifizierte Verlustpfade werden eingeplant:

- **Endgültig fehlgeschlagene Aufträge** (`Failed` nach `MaxAttempts = 8`, `ScmWorkOrderStore.cs:17`) werden nach 30 Tagen spurlos gelöscht (Z. 516) — ein dauerhaft ungelöster Konflikt verschwindet ungesehen. Schritt 2 verlangt: Endgültig fehlgeschlagene Aufträge bleiben sichtbar/signaliert (Richtung: nachvollziehbare Fehlersicht in der Server-Administration und/oder Signalisierung an den Client statt lautloser Löschung; Detail im Lifecycle).
- **`NotApplicable`-Endlos-Release-Loop:** Für ein Repository ohne lokales Projekt ist in der Einzelplatz-Installation niemals eine Instanz zuständig; der Auftrag wird minütlich erneut geliefert und freigegeben — unbegrenzt, ohne Sichtbarkeit. Schritt 5 verlangt ein definiertes Endverhalten (Richtungsvorgabe: nachvollziehbare, endliche Behandlung mit anwendersichtbarem Vermerk statt unbegrenztem Loop; konkrete Ausprägung — clientseitiges endgültiges Beenden mit Begründung oder serverseitiges NotApplicable-Ack — ist Lifecycle-Entscheidung).

### 7. Server-Deployment ist Teil des Plans, keine Schwarze Box (M1)

Nutzerentscheidung 2026-12-20/21: Auto-Update aus Pre-Releases ist gewünscht, aber ohne nächtliches Warten auf das Auto-Update-Prüffenster. Zielbild: ein **bedarfsausgelöster Update-Trigger über einen kleinen MCP-Endpunkt in der Server-App**, über den das Update angestoßen werden kann; übergangsweise hat der Projektagent direkten Server-Zugang. Diese Trigger-Infrastruktur ist expliziter Inhalt des Server-Schritts 2. Ebenso dort verankert: Schutz der produktiven klassischen Nutzung beim Rollout und der Nachweis abwärtskompatibler DB-Migrationen bzw. getestetes Backup/Restore **vor** dem produktiven Deployment.

### 8. Devin-ACP-Kontingenz (M6) — dokumentiert, ohne Code-Fallback

Der Protokoll-Erstbefund („Devin bekam den Start wegen eines falschen Protokolls nicht hin") ist bereits durch Issue #585 in `staging` gefixt — das ist der Ausgangspunkt des Projektbranches. Verbleibendes Risiko: Devin-ACP, das ACP-Verhalten und die Skill-Ablagekonventionen von Devin/Copilot sind externe, sich bewegende Ziele. Kontingenzfestlegung: Erweist sich Devin-ACP in der Erprobung als instabil, ist der Wechsel des Orchestrierungs-/Worker-Plugins eine **bewusste Konfigurationsentscheidung des Nutzers** (die Plugin-Auswahl ist ohnehin konfigurierbar); das Projekt baut keinen automatischen Code-Fallback. Ebenfalls dokumentiert: Der Protokoll-Bypass-Befund aus #584 (Agent schrieb selbst per `gh`) entstand durch den imperativen, fest verdrahteten klassischen Aufbereitungs-Prompt — im smarten Pfad entfällt dieser; ob das Regelwerk des Nutzers den Bypass verhindert, wird in der externen Verifikation der Schritte 6 und 9 beobachtet, ist aber kein eigenes Akzeptanzkriterium (das Regelwerk ist bewusst Hoheit des Nutzers).

### 9. Reihenfolge-Logik

- **Schritt 1 (Schalter) zuerst:** siehe Entscheidung 1 — Schutz vor den eigenen Verifikationen.
- **Schritt 2 (Server) vor Schritt 3 (Pull/Aktivierung):** Der Probe-Abruf und die ehrliche Aktivierung können ihre Aussage nur treffen, wenn die serverseitige Consumer-Art-Semantik, der Backfill-Horizont und die Token-Verwaltung stehen; der Server ist das einzige verteilte, extern zu deployende Glied und wird zuerst stabilisiert.
- **Schritt 4 (Host-Kontinuität inkl. Turn-Überwachung) und Schritt 5 (Zuordnung/Plugins/NotApplicable) nach Schritt 3:** Beides betrifft die Verarbeitung nach dem Abruf und baut auf der ehrlich gemeldeten Abrufkette auf. Sie hängen beide nur von Schritt 3 ab und sind untereinander unabhängig (parallel durchführbar); die Nummerierung spiegelt keine zwingende Reihenfolge, wohl aber die sachliche Dringlichkeit: Ein toter oder turn-blockierter Host macht jede Korrektheit der Ausführung wirkungslos, deshalb ist Schritt 4 als erster der beiden gelistet.
- **Schritt 6 (Prompt/Skill) erst nach der Pipeline-Stabilisierung:** Der Vertrag kann praktisch nur validiert werden, wenn Ereignisse zuverlässig ankommen und kontrolliert verarbeitet werden.
- **Schritt 7 (Batching) bewusst klein gehalten und nicht zusammengelegt:** Die Ursachenanalyse ist weitgehend schon durch die Bestandsaufnahme beantwortet (verfügbarkeitsgetriebene Batchbildung — im Normalbetrieb Batch der Größe 1, weil der minütliche Pull einzeln ingestiert und sofort zustellt, siehe inventory `client-pull-orchestrierung.md`). Eine Zusammenlegung mit Schritt 6 wurde erwogen und verworfen: Das Batching ist eine eigenständig testbare Zustell-Verhaltensänderung mit eigenem Regressionsschutz (Dedupe/Sequenz/Boundary), die inhaltlich nichts mit dem Prompt-Vertrag zu tun hat — als kleiner separater Schritt bleibt er sauber lifecycle-fähig und unabhängig rückführbar. Er folgt auf Schritt 6, weil die Batch-Prompts das verankerte Regelwerk tragen müssen und die praktische Wirkung erst mit dem finalen Vertrag beurteilbar ist.
- **Schritt 8 (Erstellung des Event-Behandlungs-Skills im Nutzerinterview, FA-9) vor dem End-to-End-Nachweis — Projektleiter-Festlegung zur Sequenzierung:** Erstens referenziert der produktive Ablauf des End-to-End-Nachweises den Skill über den Ergänzungsprompt — ohne den Skill ist der Nachweis nicht im Zielbild führbar (DF-3/DF-4: kein Regelwerk, keine funktionierende Bearbeitung). Zweitens ist erst nach den Schritten 5–7 die Mechanik final bekannt, die das Interview belastbar macht: wie Ereignisse gebündelt zugestellt werden (Schritt 7), welche Vertragswerkzeuge der Orchestrierer hat, wie der Ergänzungsprompt verankert ist und welche Ablagekonvention die Skill-Brücke erwartet (Schritt 6). Der Schritt steht damit am Ende der funktionalen Kette, aber zwingend vor dem Nachweis.
- **Schritt 9 (End-to-End-Nachweis inkl. Sample-Calculator-Vorbereitung) zwingend letzter *funktionaler* Schritt** — er schließt die funktionale Nachweisführung ab; nur noch der UI-Redesign-Schritt 10 folgt danach. **Ehrliche Fortschreibung 2026-12-25 (siehe Vorgehensentscheidung 18):** Schritt 9 ist kein Implementierungsschritt, sondern ein organisatorischer Nachweis-/Erprobungsschritt, der zum Planungszeitpunkt dieser Fortschreibung bereits live läuft und parallel zu den UI-Schritten 13–18 weiterläuft; die ursprüngliche „letzter funktionaler Schritt"-Logik gilt nur noch für die Implementierungsschritte 1–8 bzw. deren Abhängigkeitskette, nicht als Sperre für die Chat-Orchestrierungs-Schritte.
- **Schritt 10 (Redesign der Orchestrierungs-Oberflächen, FA-8) nach Schritt 9 — Projektleiter-Festlegung zur Sequenzierung:** Erst nach Abschluss aller funktionalen Schritte existieren alle UI-relevanten Elemente in finaler Form (per-Projekt-Schalter aus Schritt 1, Fehlersichtbarkeit aus den Schritten 2/3, Zuordnungs-/NotApplicable-Sichtbarkeit aus Schritt 5, Prompt-Vertrag-Konfiguration aus Schritt 6), sodass das Redesign alle Elemente in einem Zug abbildet statt mehrfach nachzuziehen. Zudem läuft die End-to-End-Nachweisführung in Schritt 9 (inkl. der strukturell UI-abhängigen FlaUI-E2E-Tests) dann nicht auf einem sich bewegenden UI-Ziel. Und UI/UX ist laut Nutzer zweitrangig gegenüber der Funktionszuverlässigkeit — die funktionale Kette wird nicht durch den Redesign-Schritt verzögert. Die Abhängigkeit von Schritt 9 ist damit sowohl technisch (alle UI-Elemente final) als auch eine bewusste Sequenzierungsentscheidung.

### 10. Verifikationsstrategie

Lokal verifizierbar: Unit-/Integrationstests (`src/Softwareschmiede.Tests`), server-Tests (`server/Softwareschmiede.StatusServer.Tests`), Testserver `src/Softwareschmiede.AcpTestServer`. Externe Verifikation für: produktiver Status-Server, echte GitHub-Webhooks, Sample-Calculator-Repository, Testinstallation des Nutzers. Frühester externer Verifikationsschritt: Deployment des Serverstands aus Schritt 2 mit Fanout-Nachrüstungs-Probe — jetzt mit abgesichertem Deployment-Pfad (Vorgehensentscheidung 7) und bereits existierendem Schalter (Schritt 1), der die Verarbeitung auf das kontrollierte Testziel begrenzt bzw. vollständig sperrt.

### 11. Die Transkript-Konsolidierung gehört in den Host-Persistenzpfad, nicht in eine reine Anzeigeoptimierung

Die Bestandsaufnahme vom 2026-12-25 hat die Ursache der unleserlichen Fragmentierung eindeutig im Persistenzpfad gefunden: `PersistAgentUpdatesAsync` schreibt rohe ACP-Chunks 1:1 als einzelne Transkriptzeilen. Eine nur anzeigeseitige Zusammenführung müsste ohne verlässliche Turn-/Sequenz-/Korrelationsmarken raten und würde die durable Wahrheit weiterhin fragmentiert lassen. Verbindlich ist daher: Der Host persistiert neue Orchestrierungsverläufe bereits konsolidiert und mit den nötigen Turn-/Korrelationsinformationen; die Chat-Anzeige konsumiert diese verwertbare Datenquelle. Bestandstranskripte werden **nicht destruktiv migriert**; sie bleiben als Rohbestand erhalten und werden für die Chatansicht leseseitig so kompatibel aufbereitet, dass sie niemals als einzelne Tokenfragmente sichtbar werden (Projektleiter-Festlegung als Lösung der Altdatenfrage, siehe Schritt 13).

### 12. Verbindliche Architekturentscheidung: Adapter/Datenquellen-Abstraktion statt zweiter Chat-Implementierung

`AcpSessionControl`/`AcpSessionViewModel` sind die vom Nutzer ausdrücklich gewünschte Zielvorlage und decken Rendering, Chunk-Merging, Zeitmarken, Tool-Korrelation, Berechtigungskarten und Eingabemechanik bereits ab. Sie sind jedoch hart an eine live `IAcpSession` gekoppelt, während die durable Orchestrierungs-Wahrheit in `ProjectOrchestrationTranscriptEntries` liegt. Der Plan legt deshalb verbindlich fest: **Die vorhandene Chat-Oberfläche wird über eine datenquellen-neutrale Abstraktion bzw. einen Adapter für die Orchestrierung wiederverwendet; es wird keine eigenständige zweite Chat-Implementierung für die Projektansicht gebaut.** Begründung: Eine Kopie würde Bedienung und Darstellung zwangsläufig auseinanderlaufen lassen, doppelt zu pflegende Rendering-/Eingabelogik schaffen und genau die Einheitlichkeit gefährden, die FA-10/FA-13 verlangen. Die Adapterausprägung ist Lifecycle-Detail; die fachliche Entscheidung gegen eine Parallelimplementierung ist Planvorgabe.

### 13. Warteschlangen sind Pflicht und Teil des Gesprächsmodells — mit kuratierter, geheimnisfreier Ereignisanzeige

Die Klärungsfrage „Direktzustellung oder Warteschlange" ist durch die Bestandsaufnahme entschieden: Für Orchestrierungs-Zwischenprompts ist die durable FIFO-Warteschlange **protokollbedingt Pflicht**; eine Direktzustellung in einen laufenden ACP-Turn ist ausgeschlossen. Die UI darf diese technische Wahrheit nicht verstecken: Wartende Prompts erscheinen chatartig oberhalb des Eingabefelds und sind einzeln löschbar; bei freiem Agenten wirkt die Zustellung für den Anwender quasi unmittelbar, läuft aber dennoch über dieselbe durable FIFO. Ebenso gehören vorgehaltene und gerade verarbeitete Ereignisse (`Pending`/`Processing`) als chatartige Warteschlangeneinträge in dieselbe Übersicht. Für Ereignisse ist eine kuratierte, geheimnisfreie Anzeigezeile verbindlich; die heutigen `event-batch`-Transkripte mit vollständigem technischem Host-Prompt und Boundary-Markern sind keine anzeigbaren Nutzerinformationen.

### 14. Schritt-10-Ersetzung und FA-13 realistisch einordnen

Die Timeline aus Schritt 10 wird nicht weiterentwickelt. Ersetzt werden nur ihre timeline-spezifischen Teile: die Listenbildung mit Zeitabschnitten/Datumstrennern, das ListBox-Template in der Projektansicht und die timeline-spezifischen Badge-Texte. Das Ribbon-System, die Theme-Palette, der Refresh-Mechanismus, die Synchronisationshilfe sowie die Status-/Pause-/Prompt-Editor-Kacheln überleben und werden weiterverwendet; die Schritt-10-Redesigns von `ScmEventQueueView` und `SettingsView` bleiben unberührt. FA-13 (einheitliche Aufgabenliste und unveränderte Aufgabenfunktionsweise) ist nach der Bestandsaufnahme weitgehend Ist-Zustand: Der Plan behandelt sie deshalb als **Verifikations- und Feinschliffschritt**, nicht als Neubau.

### 15. Endanwender-Abnahme ist verbindlicher Bestandteil der UI-Umstellung

Das Prozesslearning vom 2026-12-25 ist verbindlich: Eine UI-Abnahme durch Agenten ersetzt die Abnahme durch den Endanwender nicht. Die Schritte 13–17 werden deshalb lokal abgesichert, aber erst mit der konkret durchgeführten Endanwender-Abnahme in Schritt 18 als fachlich abgeschlossen betrachtet. Diese Abnahme erfolgt an der nutzbaren Oberfläche in der Installation des Nutzers, nicht an Screenshots oder Agentenbeschreibungen.

### 16. Verhältnis zur Mehr-Sessions-Anforderung vom 2026-12-22 — mehr-session-fest ohne Scope-Ausweitung

Die Schritte 13–18 implementieren **nicht** die Mehr-Sessions-Fähigkeit pro Aufgabe und verändern auch nicht die heutige `ALREADY_ACTIVE`-Dedupe. Sie dürfen aber keine Daten- oder UI-Struktur einführen, die zwingend genau eine Session je Projekt/Aufgabe annimmt: Sessionbezug bleibt in den Daten erhalten, und die Chatdarstellung kann später Zwecksessions kennzeichnen oder gruppieren, ohne erneut ersetzt werden zu müssen. Die spätere Ausprägung — eigener Gesprächsstrang je Zweck oder gemeinsamer Strom mit Kennzeichnung — bleibt Teil des späteren Mehr-Sessions-Schritts und ist hier bewusst nicht entschieden.

### 17. Geltung des Stitch-Redesigns (FA-8/AK-7) für die Ersatzoberflächen: Aufgaben-Chat ist die verbindliche Designreferenz, Stitch-System gilt für die einbettenden Oberflächen

Verbindliche Klarstellung auf Basis der Nutzerentscheidung vom 2026-12-25 („wird ersetzt durch die chatansicht die wir bei den aufgaben bereits haben + Warteschlange, deren einträge übrigens auch chatartig sein sollen"): Der Nutzer hat mit dieser Äußerung die **Designreferenz selbst benannt**. Damit gilt zweigeteilt:

- **Projektchat und chatartige Warteschlangeneinträge** folgen der **bestehenden Aufgaben-Chat-Oberfläche als verbindlicher Designvorgabe** — sie ist selbst das vom Nutzer benannte Zielbild. Ein neuer Stitch-Entwurf für den Chat selbst ist nicht vorgesehen und würde der Nutzerentscheidung widersprechen; hierfür besteht eine **begründete, nutzerentscheidungsgestützte Befreiung** vom Stitch-Entwurf im engeren Sinne. AK-7 ist für diesen Teil erfüllt durch die nachweisliche Übereinstimmung mit der Aufgaben-Chat-Designreferenz plus der Endanwender-Abnahme in Schritt 18.
- **Die umgebenden und überlebenden Orchestrierungs-Oberflächen** unterliegen weiterhin dem Stitch-basierten Redesign-System aus Schritt 10: Ribbon-/Menü-System, Theme-Palette, Status-/Pause-/Prompt-Editor-Kacheln, die Menü-Integration der Audit-Einsicht sowie neue umschließende Elemente in ihrer Einbettung (insbesondere der Warteschlangenbereich als Rahmen-/Ordnungselement oberhalb des Eingabefelds — nicht die chatartige Einzelentry-Darstellung, die der Designreferenz folgt). Für diese Elemente bleibt das Schritt-10-Redesign-System (Designsystem-Konsistenz, Theme-Token, de/en-Lokalisierung, Dark-/Light-Prüfung) maßgeblich; wo ein ersetzendes Element neu in eine bereits stitch-redesignte Umgebung eingebettet wird (Projektchat statt Timeline, Warteschlangenbereich, Audit-Menüeintrag), muss die Einbettung dem abgenommenen Stitch-Entwurf bzw. seinem Designsystem folgen — neue Stitch-Entwurfsphase dafür ist nicht erforderlich, weil das Designsystem bereits abgenommen ist, wohl aber die Konsistenzprüfung gegen es.

Damit bleibt AK-7 für **alle** Orchestrierungs-Oberflächen prüfbar abgedeckt: Der Chat folgt der bestehenden Aufgaben-Chat-Designreferenz, die ihn einbettenden/umschließenden Oberflächenelemente folgen dem Stitch-basierten Redesign-System aus Schritt 10 — beides mit Akzeptanzkriterien in den Schritten 14, 15, 16 und der Endanwender-Abnahme in Schritt 18.

### 18. Verhältnis der UI-Schritte 13–18 zum laufenden End-to-End-Schritt 9: keine Implementierungsabhängigkeit, aber verpflichtende Erkenntnis-Zufuhr

Schritt 9 ist — ehrlich eingeordnet — **kein Implementierungsschritt, sondern ein organisatorischer Nachweis-/Erprobungsschritt**: Er implementiert keinen Produktcode in der Verarbeitungskette, sondern bereitet das Sample-Calculator-Repository vor und führt die funktionale Nachweisführung an realer Beispielaufgabe durch. Zum Zeitpunkt dieser Fortschreibung läuft er bereits live (Issue #1 ist vollständig bis zum Pre-Release durchlaufen worden inkl. QC; Issue #3 als berührungsloser Test in Arbeit), obwohl `steps.md` ihn formal noch als „Offen" führt — der reale Ausführungsstand ist dem Planstatus voraus.

Verbindliche Festlegungen:

1. **Es besteht keine Implementierungsabhängigkeit der UI-Schritte 13–18 von Schritt 9.** Die Schritte 13–18 verändern Persistenzaufbereitung und Darstellung, nicht die zu nachweisende Verarbeitungssemantik von Schritt 9 (Eingang, Abruf, Zuordnung, Batching, Zustellung, Plugin-Ausführung). Eine Invalidierung der Schritt-9-Nachweise durch die Chat-Umstellung ist nicht zu erwarten; sollte die Erprobung dennoch einen Eingriff in die Verarbeitungskette erfordern, wird er als eigenständiger Befund behandelt und nicht über eine künstliche Abhängigkeit erzwungen.
2. **Die alte Sequenzierungslogik („Schritt 9 zwingend letzter funktionaler Schritt") gilt ab dieser Fortschreibung nur noch als Beschreibung der Implementierungskette 1–8**, nicht als Sperre für die Schritte 13–18. Die formale Abhängigkeit von Schritt 10 von Schritt 9 bleibt als historische Sequenzierungsentscheidung dokumentiert, ist aber durch den realen Stand (Schritt 10 bereits „In Nacharbeit", Schritt 9 live) faktisch aufgelöst — Schritt 10 bleibt im Restumfang eigenständig abnehmbar.
3. **Die laufende E2E-Erprobung von Schritt 9 liefert Erkenntnisse, die in die UI-Schritte einfließen sollen** — z. B. die beobachtete tokenweise Fragmentierung der Transkriptanzeige oder die Sichtbarkeit bzw. fehlende Sichtbarkeit von Turn-Stalls. Die Erkenntnis-Zufuhr erfolgt als **verpflichtender Input-Hinweis in den betroffenen Schritten (13, 14, 15), nicht als harte Abhängigkeit**: Der Lifecycle eines UI-Schritts muss vor seinem Abschluss prüfen und dokumentieren, welche Beobachtungen aus der laufenden Schritt-9-Erprobung für seinen Gegenstand relevant sind (Konflikte, zusätzliche Anforderungen an Lesbarkeit/Sichtbarkeit), und sie entweder einarbeiten oder begründet zurückstellen. Er darf aber nicht auf den Abschluss von Schritt 9 warten — die UI-Schritte laufen parallel.
4. Umgekehrt versorgt die fertige Chat-Oberfläche die spätere Gesamtabnahme von Schritt 9 mit Informationsinput: Die Erprobungsbeobachtung wird mit der lesbaren Darstellung deutlich einfacher, was als positiver Nebeneffekt dokumentiert ist, aber keine Abhängigkeit in die Gegenrichtung begründet.

---

## Entwicklungsschritte

### Schritt 1: Per-Projekt-Schalter für die smarte Orchestrierung (Vorlauf)

**Fachliche Beschreibung:**
Jedes Projekt/jedes Repository erhält einen Schalter zum Aktivieren/Deaktivieren der smarten Orchestrierung (FA-7). Deaktivierte Projekte werden nicht verarbeitet: Ihre Ereignisse lösen weder Orchestrierung noch Aufgabenstart aus — nachvollziehbar ausgewiesen statt lautlos verworfen. Dieser Schritt ist bewusst klein und steht an erster Stelle, damit alle späteren externen Verifikationen kontrolliert ablaufen: Bei den Tests wird ausschließlich das Sample-Calculator-Repository verarbeitet, und selbst eine vorzeitige oder versehentliche Aktivierung kann keine Aufgaben in produktiven Repositories (FinanceManager u. a.) starten. Der Schalter ist ein persistierter, projektbezogener Filter an der existierenden Ingestion-Stelle (`SmartOrchestrationIngestionService`), an der heute bereits über Zuständigkeit und Zuordnung befunden wird. Die transportseitige Behandlung abgelehnter Ereignisse folgt der Projektregel „kein lautloser Verlust" und wird im Zusammenhang mit dem NotApplicable-Endverhalten in Schritt 5 konsistent endgültig geklärt — für diesen Schritt genügt eine erkennbare, nicht endlosschleifende Behandlung mit Vermerk. **Festlegung auf Planebene (nutzerentscheidungskonforme Projektleiter-Festlegung): Bestandsprojekte starten deaktiviert** — die gesamte K1-Schutzarchitektur hängt an diesem sicheren Default, und er entspricht der Nutzerintention „so dass bei den Tests nur dieses Repo verarbeitet wird". Die Aktivierung ist ein bewusster Opt-in des Anwenders je Projekt; Neuaufnahme von Projekten folgt demselben sicheren Default.

**Akzeptanzkriterien:**

1. Die smarte Orchestrierung ist pro Projekt einzeln aktivier- und deaktivierbar; bei deaktiviertem Projekt wird kein Ereignis orchestriert und keine Aufgabe gestartet — nachvollziehbar ausgewiesen statt lautlos verworfen und ohne endlose Wiederholungsschleife. — Verifikation: `[lokal verifizierbar]`
2. Bestandsprojekte (und neu angelegte Projekte) starten mit deaktiviertem Schalter — der sichere Default ist umgesetzt und dokumentiert; die Aktivierung ist bewusster Anwender-Opt-in je Projekt; der Wechsel des Schalters wirkt ohne App-Neustart auf die Verarbeitung. — Verifikation: `[lokal verifizierbar]`
3. Der Schalter greift unabhängig vom Aktivierungszustand der globalen smarten Orchestrierung: Selbst bei aktiviertem Smart-Modus wird ein deaktiviertes Projekt niemals verarbeitet. — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** keine

**Betroffene fachliche Bereiche:** WPF-Anwendung/Orchestrierung (Ingestion, projektbezogene Einstellungen)

---

### Schritt 2: Serverseitige Ereignisbereitstellung ohne lautlosen Verlust — mit Backfill-Horizont und abgesichertem Deployment

**Fachliche Beschreibung:**
Der Status-Server verliert kein eingegangenes Ereignis mehr lautlos für eine Consumer-Art — innerhalb eines verbindlichen Horizonts. Vier Ergebnisblöcke:

**Erstens — Fanout-Nachrüstung mit Backfill-Horizont (K2):** Die Nachrüstung schließt die Lücke, dass Ereignisse für eine Consumer-Art unsichtbar bleiben, obwohl sie ihr zustehen — konkret Ereignisse, die **nach** der Erstregistrierung eines Tokens dieser Consumer-Art verpasst wurden (z. B. durch Server-Ausfall, verlorene Webhook-Zustellung oder Fanout-Lücke im Einzelfall). Ehrlich und in Übereinstimmung mit dem verbindlichen Backfill-Horizont: **Ereignisse vor der Erstregistrierung einer Consumer-Art sind dagegen ein akzeptierter, vom Nutzer ausdrücklich entschiedener Verlust** („nur Ereignisse ab Bereitstellung") — sie werden nicht nachgerüstet und können es per Definition des Horizonts auch nicht. Verbindlich gilt: Die Nachrüstung startet frühestens am Start-Watermark (Registrierungszeitpunkt des ersten Tokens dieser Consumer-Art, nicht jedoch vor dem Bereitstellungszeitpunkt des nachrüstungsfähigen Serverstands) und **niemals** bei `RepositoryLinkedUtc`; historische Ereignisse werden nicht orchestriert (Nutzerentscheidung). Die Reconciliation wird gegen Massenanlage gehärtet (gleiche Watermark-Logik, kein Zurücksetzen des Scanfensters vor den Watermark). Die verwaisten Erprobungsereignisse vom 2026-12-20 bleiben dokumentiert unverarbeitet — die Erprobung ist manuell abgeschlossen.

**Zweitens — Token-Verwaltung ohne Fail-Closed-Falle:** Eine fehlende/ungültige Consumer-Art-Angabe in der Server-Administration fällt nicht mehr still auf `Classic` zurück (`AdminEndpoints.cs:220-227`); die Wahl ist ausdrücklich und sichtbar; die Consumer-Art ist nachträglich änderbar oder die Neuanlage geführt (serverseitige #586-Mängel).

**Drittens — Sichtbarkeit dauerhafter Fehlerzustände (M4/Nebenpunkt 4xx):** Endgültig fehlgeschlagene Arbeitsaufträge (`Failed` nach 8 Versuchen) dürfen nicht mehr spurlos nach 30 Tagen verschwinden — sie bleiben für den Administrator sichtbar/signaliert (Richtungsvorgabe, Detail im Lifecycle). Ebenso werden dauerhaft fehlschlagende Webhook-Annahmen (Signatur-/Secret-Fehler, `401` am Eingang — für GitHub endgültig verlustig, da kein Retry bei 4xx) als erkennbarer Fehlerzustand in der Server-Administration sichtbar (je Anbindung gezählt/angezeigt, ohne Eingriff in den anonymen Eingangspfad) — kein Ausbau zu einem eigenen Schritt, aber kein lautloser Totalverlust am ersten Kettenglied mehr.

**Viertens — abgesichertes Deployment mit bedarfsausgelöstem Update-Trigger (M1):** Der Update-Weg zum produktiven Server wird geklärt und eingerichtet: Auto-Update-Kanal aus Pre-Releases ist gewünscht; zusätzlich wird ein **bedarfsausgelöster Update-Trigger** geschaffen — Zielbild ein kleiner MCP-Endpunkt in der Server-App, über den das Update angestoßen werden kann (übergangsweise nutzt der Projektagent direkten Server-Zugang). Vor dem ersten produktiven Deployment des neuen Stands steht der Nachweis, dass die DB-Migrationen abwärtskompatibel sind oder ein getestetes Backup/Restore existiert (Rollback auf die alte Version mit migrierter DB scheitert sonst typischerweise an der Schemaversion). Das Deployment schützt die produktive klassische Nutzung (Remote-Status, klassische Pulls) — ein fehlerhafter Serverstand darf sie nicht gefährden.

**Akzeptanzkriterien:**

1. Ein nach dem ersten Smart-Token bzw. nach Bereitstellung des neuen Serverstands eingegangenes, verpasstes Ereignis wird für die Consumer-Art `SmartOrchestration` nachgerüstet und ist abholbar. — Verifikation: `[lokal verifizierbar]` (Server-Tests)
2. **Backfill-Horizont verbindlich:** Kein Ereignis vor dem Start-Watermark (Token-Registrierung/Bereitstellung) wird nachgerüstet — insbesondere startet weder Fanout-Nachrüstung noch Reconciliation bei `RepositoryLinkedUtc`; ein Nachrüstungslauf über eine Historie mit vielen Altdaten erzeugt nachweislich keine Massenanlage. — Verifikation: `[lokal verifizierbar]` (Server-Tests mit historischem Datenbestand)
3. Die Entscheidung zu den verwaisten Erprobungsereignissen (bleiben unverarbeitet, Erprobung manuell abgeschlossen) ist im Projekt dokumentiert und das Verhalten entspricht ihr. — Verifikation: `[lokal verifizierbar]` (Dokumentations- und Verhaltensnachweis)
4. Die Token-Anlage erzwingt eine ausdrückliche, sichtbare Wahl der Consumer-Art; keine stille Classic-Annahme; der Umgang mit Bestands-Tokens (Änderbarkeit oder geführte Neuanlage) ist entschieden, umgesetzt und dokumentiert. — Verifikation: `[lokal verifizierbar]`
5. Endgültig fehlgeschlagene Aufträge bleiben über die 30-Tage-Löschung hinaus sichtbar/signaliert statt spurlos zu verschwinden. **Webhook-Annahmefehler werden konkret sichtbar (kein Vorbehalt):** Abgelehnte Zustellungen wegen ungültiger Signatur/Secret (`401` am Eingang) werden je Anbindung gezählt und in der Server-Administration als erkennbarer Fehlerzustand angezeigt (z. B. Fehlerzähler/Letzte-Fehlschlag-Anzeige in der Administrations-Ansicht der Anbindung) — der Eingangspfad selbst bleibt dabei unverändert; der Fehlerzustand ist ohne Log-Lektüre auffindbar. — Verifikation: `[lokal verifizierbar]`
6. **Der bedarfsausgelöste Update-Trigger (MCP-Endpunkt in der Server-App) existiert und ist funktionsfähig** — er ist zwingender Bestandteil dieses Schritts, keine Option. Der direkte Server-Zugang des Projektagenten ist ausdrücklich nur Übergang für die Zeit vor seiner Fertigstellung (Nutzerwortlaut: „bis dahin hast du zugriff auf den server") und wird ausschließlich als zeitweise ausstehender Verifikationsweg registriert (pending-verification) — er ersetzt den Trigger nicht; der Auto-Update-Kanal (Pre-Releases) ist geklärt und konfiguriert. — Verifikation: `[lokal verifizierbar]` (Trigger-Mechanik), ergänzend `[externe Verifikation — produktiver Server]`
7. **Der Update-Trigger-Endpunkt ist abgesichert (N1):** Er veranlasst den Codeaustausch einer internetexponierten produktiven Anwendung und darf daher nicht unauthentifiziert aufrufbar sein — Anbindung an die bestehende Admin-Authentifizierung/Autorisierung des Status-Servers (oder gleichwertig stark); eine dokumentierte Bedrohungsbetrachtung legt fest, wer den Trigger auslösen darf und wie der Aufruf abgesichert ist. Ein offener, ungeschützter Trigger ist ein Nicht-Erfüllen dieses Kriteriums. — Verifikation: `[lokal verifizierbar]` (Server-Tests der Zugriffsabsicherung + dokumentierte Bedrohungsbetrachtung)
8. **Vor dem ersten produktiven Deployment** liegt der Nachweis vor: DB-Migrationen abwärtskompatibel oder getestetes Backup/Restore; die produktive klassische Nutzung bleibt mit dem neuen Stand funktionsfähig (Rollback-/Abwärtskompatibilitätsbetrachtung dokumentiert). — Verifikation: `[lokal verifizierbar]` (Migrations-/Restore-Tests)
9. Bestehende Server-Tests (Ingestion, Lease, Consumer-Trennung, Fail-Closed) laufen unverändert grün — kein Rückschritt bei den erhaltenen Bausteinen. — Verifikation: `[lokal verifizierbar]`
10. **Frühe externe Verifikation:** Der Serverstand wird über den eingerichteten Update-Weg auf dem produktiven Status-Server bereitgestellt und dort mit einer realen Fanout-Nachrüstungs-Probe geprüft (nur Ereignisse ab Watermark!); die klassische Nutzung des Servers bleibt dabei nachweislich ungestört. — Verifikation: `[externe Verifikation — produktiver Status-Server `mstromberg.ddns.net`, Update-Berechtigung; Schalter aus Schritt 1 bereits vorhanden]`

**Abhängigkeiten:** 1

**Betroffene fachliche Bereiche:** Status-Server (Webhook-Ingestion, Fanout, Reconciliation, Token-Verwaltung, Update-/Deployment-Infrastruktur, Administrations-Sichtbarkeit)

---

### Schritt 3: Zuverlässiger Abruf und ehrliche Aktivierung der smarten Orchestrierung

**Fachliche Beschreibung:**
Die WPF-Anwendung ruft die im Status-Server vorliegenden Ereignismeldungen zuverlässig ab — und der Anwender erfährt immer wahrheitsgemäß, ob das funktioniert. Heute behandelt der Pull-Dienst jede serverseitige Ablehnung — auch die permanente fail-closed-Ablehnung wegen falsch registrierter Token-Consumer-Art — als transienten Fehler und wiederholt sie endlos im Minutentakt (`ScmSmartWorkOrderPullService.cs:234-235`); die Aktivierung prüft die End-to-End-Abholfähigkeit nirgends (Zertifizierungslücke). Am Ende dieses Schritts gilt: Die Aktivierung schließt einen realen Probe-Abruf der Pending-Schnittstelle ein — bei Fehlschlag warnt sie ausdrücklich mit konkretem, behebbarem Befund statt Erfolg zu melden. Zur Laufzeit unterscheidet die Fehlerbehandlung „Server nicht erreichbar" (transient) von „dauerhaft abgelehnt" (permanent) und meldet Letzteres mit konkreter Ursache und Handlungsanleitung. Die im Issue #586 offenen Fragen werden entschieden und umgesetzt: Token-Doppelnutzung (Remote-Status-Push vs. Orchestrierungs-Pull), Koexistenz zweier Tokens, Provisionierung sowie der Umgang mit funktionslosen Bestandsinstallationen. Zusätzlich wird der **Koexistenz-Nachweis** verlangt (Kreuzverhör-Punkt): dass klassischer Push und smarter Pull mit der gewählten Token-Lösung gleichzeitig funktionieren — genau die ursprüngliche #586-Falle. Damit sind die clientseitigen Mängel des Issues #586 behoben.

**Akzeptanzkriterien:**

1. Die Aktivierungszertifizierung prüft die Abholfähigkeit der Ereignisse End-to-End (Probe-Abruf mit deklarierter Consumer-Art); bei Ablehnung schlägt die Aktivierung fehl oder warnt explizit — niemals „erfolgreich aktiviert" bei funktional totem Pull. — Verifikation: `[lokal verifizierbar]`
2. Der Laufzeitstatus unterscheidet „Server nicht erreichbar" von „Server lehnt dauerhaft ab" und benennt im Ablehnungsfall die konkrete Ursache samt Handlungsanleitung. — Verifikation: `[lokal verifizierbar]`
3. Permanente Ablehnungen werden nicht endlos im Minutentakt wiederholt (eskalierte Behandlung); transiente Fehler werden weiterhin automatisch wiederholt. — Verifikation: `[lokal verifizierbar]`
4. Die Entscheidungen zu Token-Doppelnutzung/Koexistenz/Provisionierung und Bestandsinstallationen sind getroffen, implementiert und dokumentiert. — Verifikation: `[lokal verifizierbar]`
5. **Koexistenz-Nachweis:** Klassischer Remote-Status-Push und smarter Orchestrierungs-Pull funktionieren mit der gewählten Token-Lösung gleichzeitig — die ursprüngliche #586-Falle ist geschlossen. — Verifikation: `[lokal verifizierbar]`, ergänzend `[externe Verifikation — produktive Testinstallation und Server]`
6. **Externe Verifikation:** Aktivierung und Pull gegen den produktiven Status-Server in der Testinstallation — inklusive Nachstellung des Originalbefunds (Classic-Token) mit nun korrekter, handlungsleitender Fehlermeldung. Dabei greift der Schalter aus Schritt 1: Es werden ausschließlich freigegebene Projekte verarbeitet. — Verifikation: `[externe Verifikation — produktive Testinstallation des Nutzers und Zugang zum produktiven Status-Server]`

**Abhängigkeiten:** 2

**Betroffene fachliche Bereiche:** WPF-Anwendung (Pull-Dienst, Laufzeitstatus, Aktivierungszertifizierung), Token-Konfiguration

---

### Schritt 4: Verarbeitungskontinuität des Orchestrierungs-Hosts — inklusive Turn-Überwachung

**Fachliche Beschreibung:**
Abgerufene Ereignisse werden nicht nur durable eingespeist, sondern tatsächlich und kontinuierlich verarbeitet. Zwei Erprobungsschäden werden behoben: Erstens der stille Host-Tod — eine Ausnahme im nicht abgesicherten Cleanup-/Audit-Teil des Fehlerbehandlungsblocks kann die Host-Schleife beenden, ohne dass der angekündigte „kontrollierte Neustart" erfolgt; es gibt keinen periodischen Watchdog (`ProjectOrchestrationSessionHost.RunAsync`; `ProjectOrchestrationHostRegistry.EnsureHost` ohne Continuation), verstärkt durch die SQLite-Konfiguration ohne Lock-Resilienz (`App.xaml.cs:295`). **Zweitens der hängende Turn bei lebendem Host (M3):** Der Host hat kein Turn-Timeout — `SendPromptAndWaitTurnEndAsync` blockiert bis zum quittierten Turn-Ende; ein hängender ACP-Turn blockiert alle Folgezustellungen des Projekts unbegrenzt bei vollständig lebendem Host. Das war exakt der 19-Minuten-Erprobungsschaden und wird ausdrücklich adressiert: Turns werden überwacht, ein Turn-Timeout mit definierter Behandlung (z. B. kontrollierter Session-Neuaufbau mit Unsicherheitsmarker, Eskalation bei Wiederholung) ist Teil dieses Schritts. Am Ende gilt zudem: SQLite ist gegen Schreibkonkurrenz abgehärtet; der Fehlerbehandlungspfad selbst ist abgesichert; ein periodischer Watchdog/Rescan erkennt verstorbene **und** turn-blockierte Hosts sowie liegengebliebene durable Arbeit und stößt die Verarbeitung wieder an; dauerhaft erfolglose Wiederbelebung erzeugt eine verwertbare Anwender-Meldung.

**Akzeptanzkriterien:**

1. Die produktive SQLite-Konfiguration ist gegen Locking abgehärtet (Busy-Timeout/WAL/Retry oder gleichwertig); wiederholte endogene `database is locked`-Fehler treten in den Tests nicht mehr auf. — Verifikation: `[lokal verifizierbar]`
2. Fehler innerhalb des Fehlerbehandlungs-/Cleanup-Pfads beenden die Host-Schleife nicht lautlos; der angekündigte kontrollierte Neustart erfolgt tatsächlich oder es entsteht ein sichtbarer, eskalierter Fehlerzustand. — Verifikation: `[lokal verifizierbar]` (Test des Catch-Block-Escape)
3. **Turn-Überwachung mit Timeout:** Ein hängender ACP-Turn wird nach einer definierten Frist erkannt und mit definierter Behandlung beendet (kein unbegrenztes Blockieren aller Folgezustellungen bei lebendem Host); der 19-Minuten-Schaden ist als reproduzierter Testfall abgedeckt und behoben. — Verifikation: `[lokal verifizierbar]`
4. Ein periodischer Watchdog/Rescan belebt verstorbene und turn-blockierte Hosts und stößt liegengebliebene durable Arbeit ohne externes Ereignis wieder an; nach simuliertem Host-Absturz wird ein eingespeistes Ereignis ohne neues externes Ereignis verarbeitet. — Verifikation: `[lokal verifizierbar]`
5. Dauerhaft erfolglose Wiederbelebung erzeugt eine verwertbare Anwender-Meldung statt Schweigen. — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 3

**Betroffene fachliche Bereiche:** WPF-Anwendung/Orchestrierung (Host-Lebenszyklus, Turn-Überwachung, Recovery, SQLite-Persistenz)

---

### Schritt 5: Korrekte Projektzuordnung, deterministische Worker-Ausführung und Ende des NotApplicable-Loops

**Fachliche Beschreibung:**
Ereignismeldungen werden dem richtigen Projekt zugeordnet, die Ausführung erfolgt mit dem richtigen Werkzeug, und kein Ereignis kreist endlos ohne Zuständigkeit. Drei Ergebnisblöcke:

**Erstens — Plugin-Auflösung (Issue #587):** Orchestriert gestartete Aufgaben wählen das Entwicklungs-Plugin heute aktivierungs- und projektblind (`GetAiFallbackSortKey`, `PluginSelectionService.cs:410`). Am Ende gilt die fail-closed-Kette (Aufgaben-Plugin → Projekt-Default → globaler Default → konfigurierte Standard-CLI, jede Stufe nur wenn installiert und aktiviert) für alle orchestrierten Startwerkzeuge, strict und ohne stille Ersatzwahl; ohne ausführbares Plugin entsteht ein klar diagnostizierbarer Konfigurationsfehler statt `ALREADY_ACTIVE`-Maskierung. Der korrekte Resolver existiert bereits und wird nur im klassischen Pfad genutzt — kein Neubau.

**Zweitens — Ende des NotApplicable-Endlos-Loops (M4):** Für ein Repository ohne lokales Projekt (oder ohne zuständige Instanz) wird ein freigegebener Auftrag heute minütlich erneut geliefert und erneut freigegeben — unbegrenzt, unsichtbar, in einer Einzelplatz-Installation ohne Aussicht auf Zuständigkeit. Am Ende existiert ein definiertes Endverhalten: Solche Ereignisse werden endlich und nachvollziehbar behandelt — mit anwendersichtbarem Vermerk (Richtungsvorgabe; konkrete Ausprägung — clientseitiges endgültiges Beenden mit Begründung oder serverseitiges NotApplicable-Ack — ist Lifecycle-Entscheidung und wird mit der Schalter-Behandlung aus Schritt 1 konsistent gehalten).

**Drittens — anwenderseitige Sichtbarkeit der Zuordnung:** Die technische Zuordnung bleibt unverändert korrekt (kanonischer Alias-Vergleich, Provider-Gegenprobe, Konfliktdiagnose — Kriterium bestätigt in der Klärungsrunde); ergänzt wird die Sichtbarkeit: Ereignisse ohne passendes Projekt oder mit gescheiterter Zuordnung sind für den Anwender nachvollziehbar, statt nur transportseitig freigegeben/fehlgeschlagen zu sein.

**Akzeptanzkriterien:**

1. Eine orchestriert gestartete Aufgabe verwendet bei konfiguriertem Projekt-Default diesen, auch wenn ein anderes Plugin global oder in der Fallback-Sortierung bevorzugt wäre; ein deaktiviertes Plugin wird in keinem orchestrierten Startpfad ausgewählt. — Verifikation: `[lokal verifizierbar]` (Tests der Prioritätskette gemäß #587)
2. Alle orchestrierten Startwerkzeuge (`start_issue_task`, `start_pull_request_task`, `start_security_issue_task`, `start_cli`) sowie Erststart und Neustart im vorhandenen Klon zeigen dasselbe aktivierungs- und projektbewusste Verhalten; ignorierte konfigurierte Zuordnungen werden nachvollziehbar benannt. — Verifikation: `[lokal verifizierbar]`
3. Ohne ausführbares Plugin entsteht ein expliziter, von `ALREADY_ACTIVE` unterscheidbarer Plugin-Konfigurationsfehler — kein stiller Fallback. — Verifikation: `[lokal verifizierbar]`
4. **Kein Endlos-Loop mehr:** Ein Ereignis ohne zuständiges Projekt wird nach einer definierten, endlichen Behandlung abgeschlossen — mit anwendersichtbarem Vermerk — statt unbegrenzt erneut geliefert und freigegeben zu werden. — Verifikation: `[lokal verifizierbar]`
5. Ereignisse ohne passendes lokales Projekt bzw. mit gescheiterter Zuordnung (inkl. Mehrfachzuordnungs-Konflikt) sind für den Anwender nachvollziehbar sichtbar; die bestehende handlungsleitende Konfliktdiagnose bleibt erhalten (Regressionsschutz). — Verifikation: `[lokal verifizierbar]`

**Umsetzungsstand 2026-01-05:** Alle fünf lokal verifizierbaren Akzeptanzkriterien sind implementiert und durch die vollständigen Client-/Server-Testlanes belegt. Die Lifecycle-Entscheidung zum NotApplicable-Endverhalten wurde ohne Contract-Ausbau getroffen: Ein Release ist die Nichtzuständigkeitsmeldung, zählt als Zustellversuch und endet nach der bestehenden Maximalversuchszahl als sichtbarer, requeue-fähiger terminaler `Failed`-Zustand. Details und Nachweise: `docs/features/projekt-ereignisverarbeitung-schritt-5-projektzuordnung/`.

**Abhängigkeiten:** 3

**Betroffene fachliche Bereiche:** WPF-Anwendung/Orchestrierung (Plugin-Auflösung, Ausführungs-Gateway, Ingestion/Projektzuordnung, Anwender-Sichtbarkeit)

---

### Schritt 6: Generischer Prompt-Vertrag — verankerter Ergänzungsprompt, Orchestrierer-Skill-Brücke, ehrliche Kennzeichnung der Anhänge

**Fachliche Beschreibung:**
Die Anweisungen an die Orchestrierung werden den Designfestlegungen DF-1 bis DF-4 und den Nutzerklarstellungen gemäß umgestellt. Der Skill liegt im Benutzerverzeichnis des Nutzers (Erstellung im Nutzerinterview, Schritt 8) — die Anwendung baut **kein** appseitiges Skill-Authoring und (Nutzerentscheidung) **keine** Worker-Skill-Brücke. Fünf Teilziele:

**Erstens — generischer Systemprompt (DF-1/DF-2):** Der Orchestrierer-Systemprompt beschreibt ausschließlich die Interaktion mit der Hostanwendung (MCP-Werkzeuge, Nichtinteraktivität, Umgang mit Unsicherheit, Injection-Schutz); die heute in `OrchestrationPromptComposer.BuildSystemPrompt` enthaltene Verhaltenspolitik entfällt.

**Zweitens — Verankerung des Ergänzungsprompts (korrigierte Diagnose nach plan-review.md 2.1):** Der Ergänzungsprompt (global `OrchestrationPrompts`/Key `global`, projektbezogen `Project.OrchestrationPrompt`) wird zwar bei jedem Sessionstart/-neuaufbau/-wiederaufnahme erneut zugestellt (`ProjectOrchestrationSessionHost.cs:913-918`) — er geht **nicht** verloren. Der echte Gap: Er steht weder im Systemprompt noch im AGENTS.md-Profil noch in den Batch-Prompts und ist nur eine einmalige User-Turn-Nachricht je Sessionstart, deren Steuerungswirkung über langlebige Sessions und viele Turns abnimmt. Der Lösungshebel ist daher die **Verankerung**: Der Ergänzungsprompt — in dem der Nutzer auf seinen Skill verweist — wird so in Systemprompt/AGENTS.md-Profil und Batch-Prompts verankert, dass er über die gesamte Session einschließlich aller Batch-Verarbeitungen verlässlich wirkt.

**Drittens — Skill-Brücke für den Orchestrierer (nur Orchestrierer, M5):** Die Orchestrierer-Sessions laufen in isolierten Homes (`DevinOrchestrationLayoutFactory` → `<sessionroot>/home/AppData/Roaming/devin/`, `CopilotOrchestrationLayoutFactory` → `copilot-home/`) — ein Skill im realen Benutzerverzeichnis des Nutzers ist dort per Isolation unsichtbar. Am Ende kann die Orchestrierer-Session den benutzerverzeichnisbasierten Skill entdecken und nutzen — ob per Symlink, Kopie oder Referenz in die isolierte Umgebung, ist Detailentscheidung des Lifecycles (Randbedingung: die fail-closed-Namenskollisionsprüfung des `DevinUserToolingInventoryScanner` darf nicht ausgelöst werden; die Lösung muss für Devin- und Copilot-Layouts funktionieren). Die Anwendung erzeugt den Skill-Inhalt nicht; sie dokumentiert dem Nutzer die erwartete Ablagekonvention.

**Viertens — Regelwerk als Pflicht (DF-4):** Ein fehlender/leerer Ergänzungsprompt ist ein blockierender Aktivierungszustand — die Aktivierung wird verweigert bzw. als unvollständig mit handlungsleitendem Befund gemeldet, solange kein Regelwerk eingerichtet ist.

**Fünftens — ehrliche Kennzeichnung der `scm.prompt.append.*`-Anhänge (Nutzerentscheidung „nur kennzeichnen"):** Keine Migration; die fünf Einstellungen werden in der UI ehrlich als ausschließlich im klassischen Modus wirksam gekennzeichnet. Der klassische Pfad bleibt funktional unverändert; die Aufbereitung ist im smarten Pfad eine orchestrierte Aufgabe nach dem Regelwerk des Nutzers.

**Akzeptanzkriterien:**

1. Der Orchestrierer-Systemprompt enthält ausschließlich Host-Interaktionsmechanismus und keine Ereignis-Verhaltensanweisungen mehr (testabgesichert). — Verifikation: `[lokal verifizierbar]`
2. Der Ergänzungsprompt ist verankert — nicht nur als einmalige User-Turn-Nachricht: Er wirkt nachweislich im Systemprompt/AGENTS.md-Profil und in Batch-Prompts, über die gesamte Session inklusive aller Wiederaufnahmen und Batches. — Verifikation: `[lokal verifizierbar]` (Prompt-Zusammensetzungstests)
3. Ein im Benutzerverzeichnis des Nutzers abgelegter Skill ist für die **Orchestrierer**-Session entdeckbar/nutzbar — über die im Lifecycle gewählte Brücke, für Devin- und Copilot-Layouts gleichermaßen, ohne die Namenskollisions-Fail-closed-Prüfung auszulösen; die erwartete Ablagekonvention ist für den Nutzer dokumentiert. — Verifikation: `[lokal verifizierbar]` (Brücken-Mechanik, Layout-Tests), ergänzend `[externe Verifikation — praktische Entdeckung durch die reale Agenten-CLI mit dem echten Skill des Nutzers]`
4. Ohne eingerichteten Ergänzungsprompt ist die Aktivierung der smarten Orchestrierung blockiert bzw. meldet einen konkreten, behebbaren Befund. — Verifikation: `[lokal verifizierbar]`
5. Die fünf `scm.prompt.append.*`-Einstellungen sind in der UI unmissverständlich als „wirkt nur im klassischen Modus" gekennzeichnet. — Verifikation: `[lokal verifizierbar]`
6. Der klassische Verarbeitungsmodus bleibt funktional unverändert (Regressionsschutz); die Anwendung enthält weder appseitiges Skill-Authoring noch eine Worker-Skill-Brücke. — Verifikation: `[lokal verifizierbar]`
7. In einem lokalen Praxistest mit realem Orchestrierer (Testserver `src/Softwareschmiede.AcpTestServer` bzw. realer CLI) wird ein Ergänzungsprompt mit Skill-Verweis tatsächlich befolgt. — Verifikation: `[lokal verifizierbar]` (soweit mit lokaler CLI machbar), ergänzend `[externe Verifikation — produktive Testinstallation des Nutzers mit seinem echten Skill]`

**Abhängigkeiten:** 3, 4, 5

**Betroffene fachliche Bereiche:** Prompt-System, Orchestrierer-Session-Layouts, Aktivierung, Einstellungen, UI-Kennzeichnung

---

### Schritt 7: Orchestrierer-Batching — alle anstehenden Ereignisse erreichen den Orchestrierer gesammelt

**Fachliche Beschreibung (bewusst kleiner Schritt):**
„Zusammengefasst gemeldet" (FA-5) bedeutet ausschließlich Orchestrierer-Batching — keine Anwendersicht (Nutzerklarstellung). Das clientseitige Batching existiert bereits (bis 32 Ereignisse/1 MiB, `ProjectOrchestrationEventStore.CreateDeliveryBatchAsync`, `OrchestrationPromptComposer.BuildBatchPrompt`). Die Bestandsaufnahme hat die Ursachenanalyse bereits weitgehend beantwortet: Die Batchbildung ist **verfügbarkeits-, nicht zeitgetrieben** — der minütliche Pull ingestiert einzeln und stößt sofort die Zustellung an (`NotifyEventIngestedAsync`), sodass das erste Ereignis zugestellt wird, bevor das zweite eingetroffen ist; im Normalbetrieb ist der Batch daher ein Batch der Größe 1 (inventory `client-pull-orchestrierung.md`). Der Schritt besteht deshalb aus: (a) dieser bereits vorliegenden Diagnose mit einem reproduzierenden Test den letzten Nachweis geben, (b) die Lücke schließen — z. B. ein kurzes, begrenztes Sammelfenster oder das Zusammenfassen bereits vorgehaltener Ereignisse vor einer neuen Zustellung —, sodass Mehrfachereignisse (Neuanlage + Kommentar + Zuweisung in kurzer Folge) den Orchestrierer gemeinsam erreichen. Dedupe, Sequenztreue, Größenbegrenzung und Boundary-Schutz bleiben erhalten. Dieser Schritt bleibt bewusst klein und separat (Begründung in Vorgehensentscheidung 9).

**Akzeptanzkriterien:**

1. Die Diagnose ist mit einem reproduzierenden Test belegt: verfügbarkeitsgetriebene Batchbildung führt im Normalbetrieb zu Einzelzustellungen (Batch der Größe 1). — Verifikation: `[lokal verifizierbar]`
2. Treffen mehrere Ereignisse eines Projekts innerhalb kurzer Folge ein bzw. liegen mehrere vor, wenn eine Zustellung beginnt, werden sie dem Orchestrierer in einem gemeinsamen Batch-Prompt zugestellt. — Verifikation: `[lokal verifizierbar]`
3. Keine Regression: Dedupe, Sequenztreue, Größenbegrenzung (32/1 MiB) und Boundary-/Injection-Schutz bleiben nachweislich intakt; ein etwaiges Sammelfenster ist kurz und begrenzt — einzelne Ereignisse werden nicht nennenswert verzögert und gehen nie verloren. — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 6

**Betroffene fachliche Bereiche:** Orchestrierung (Batch-Zustellung, Host-Zustelllogik)

---

### Schritt 8: Erstellung des Event-Behandlungs-Skills im Nutzerinterview

**Fachliche Beschreibung:**
Der in FA-4 referenzierte Skill — der den Umgang mit den Events erklärt — wird in diesem Schritt tatsächlich erstellt (FA-9, Nutzerwortlaut: „und am ende brauchen wir noch die erstellung eines skills. in dem projektschritt wirst du mit mir ein interview führen müssen, um zu ermitteln, was der skill enthalten soll."). Der Skill ist Nutzerhoheit: Seine Inhalte werden **nicht** durch Agenten-Ableitung bestimmt, sondern zwingend durch ein strukturiertes Interview des Projektagenten mit dem Nutzer. **Dieser Schritt ist ein Gate-Schritt mit zwingender Nutzerbeteiligung (Interview und Abnahme) — er kann nicht autonom abgeschlossen werden.**

**Erstens — Interviewvorbereitung:** Der Projektagent bereitet das Interview auf Basis der finalen Mechanik aus den Schritten 5–7 vor: Wie werden Ereignisse gebündelt zugestellt (Batch-Verhalten), welche Vertragswerkzeuge stehen dem Orchestrierer zur Verfügung (die elf MCP-Werkzeuge), wie ist der Ergänzungsprompt verankert, was muss der Skill technisch erklären, damit der Nutzer ihn wirksam referenzieren kann. Nur auf dieser Grundlage sind die Interviewfragen belastbar.

**Zweitens — das Nutzerinterview (Herzstück):** Das strukturierte Interview ermittelt, was der Skill enthalten soll: die konkreten Verhaltensregeln je Event-Art (Issue-Neuanlage ⇒ Aufbereitung — was genau, mit welchen Qualitätsanforderungen; Issue-Zuweisung ⇒ Umsetzung mit PR — welche Merge-Regeln, welche PR-Qualität; Issue-Beendigung ⇒ Aufgabe schließen — wann und wie), die Granularität der Regeln, den Umgang mit Sonderfällen (Kommentare, PR-Reviews, Konflikte, deaktivierte Projekte), die Kommentar-Semantik (was darf der Agent kommentieren/verändern), Eskalationswege an den Nutzer sowie den Umgang mit gebündelten Ereignissen. Das Interview und seine Ergebnisse werden dokumentiert.

**Drittens — Erstellung der Skill-Datei:** Auf Basis der interviewten Inhalte wird die Skill-Datei im Benutzerverzeichnis des Nutzers erstellt — gemäß der Ablagekonvention, deren Dokumentation Schritt 6 schuldet. Format kompatibel mit den Skill-Mechanismen der Agenten-CLIs (SKILL.md mit Frontmatter), in deutscher Sprache. Der Skill erklärt ausschließlich den fachlichen Umgang mit den Events; die Host-Interaktionsmechanik bleibt Sache des generischen Systemprompts (DF-1/DF-2). Der Entwurf wird dem Nutzer zur Abnahme vorgelegt; Änderungsanmerkungen werden eingearbeitet.

**Viertens — Verdrahtungsnachweis:** Die Ergänzungsprompt-Konfiguration mit dem Verweis auf den Skill ist dokumentiert; die Konfiguration selbst ist Nutzerhandlung in der Testinstallation.

**Akzeptanzkriterien:**

1. Das Nutzerinterview wurde durchgeführt und ist dokumentiert — Inhaltsermittlung nachweislich durch den Nutzer, nicht durch Agenten-Ableitung. — Verifikation: `[externe Verifikation — Nutzerbeteiligung zwingend]`
2. Die Skill-Datei existiert im Benutzerverzeichnis des Nutzers (SKILL.md-Format mit Frontmatter, deutsch) mit interview-konformem Inhalt: Verhaltensregeln je Event-Art, Sonderfälle, gebündelte Ereignisse, Eskalationswege; keine Host-Interaktionsmechanik im Skill (DF-Trennung gewahrt). Da die Datei außerhalb des Repos liegt, wird der Nachweis im Lifecycle dokumentiert (Kopie/Referenz-Protokoll). — Verifikation: `[lokal verifizierbar]` (Format, Frontmatter, DF-Trennung, Interview-Konformität gegen das dokumentierte Interview), ergänzend `[externe Verifikation — Ablage im Benutzerverzeichnis des Nutzers]`
3. Der Nutzer hat den Skill-Inhalt abgenommen; Änderungsanmerkungen sind eingearbeitet. — Verifikation: `[externe Verifikation — Nutzerabnahme]`
4. Die Skill-Datei ist mit der Skill-Brücke aus Schritt 6 kompatibel (Ablagekonvention eingehalten, Format für die Orchestrierer-Layouts von Devin und Copilot nutzbar). — Verifikation: `[lokal verifizierbar]` (sobald Schritt 6 fertig)
5. Die Ergänzungsprompt-Konfiguration mit Verweis auf den Skill ist dokumentiert (Konfiguration selbst: Nutzerhandlung in der Testinstallation). — Verifikation: `[lokal verifizierbar]` (Dokumentation), ergänzend `[externe Verifikation — produktive Testinstallation des Nutzers]`

**Abhängigkeiten:** 6, 7

**Betroffene fachliche Bereiche:** Skills (Benutzerverzeichnis des Nutzers), Ergänzungsprompt-Konfiguration, Nutzerinterview/-abnahme

---

### Schritt 9: End-to-End-Nachweis an einer Beispielaufgabe im Sample-Calculator-Repository

**Fachliche Beschreibung:**
Der Gesamtnachweis des Projekts im vom Nutzer benannten Repository **„Sample-Calculator"**, in zwei Teilen:

**Teil A — Vorbereitung des Repositories:** Ein `staging`-Branch ist einzurichten (fehlt noch), ebenso ein minimaler Pre-Release-Workflow (Merge nach staging erzeugt/befüllt ein Pre-Release — angelehnt an den Staging-Workflow des Softwareschmiede-Repositories, aber minimal) und die GitHub-App-Anbindung des Status-Servers ist soweit nötig auf das Repository auszudehnen. Test-Issues dürfen erstellt werden. In der Testinstallation wird der Schalter (Schritt 1) so gesetzt, dass nur dieses Repository verarbeitet wird — alle übrigen Projekte bleiben nachweislich deaktiviert.

**Teil B — Nachweisführung:** Eine reale Beispielaufgabe wird vollständig automatisiert über die Kette GitHub-Webhook → Status-Server → Zwischenspeicherung → Abruf → Orchestrierungs-Host → Worker-Session umgesetzt: Issue-Neuanlage löst die Aufbereitung aus, Zuweisung die Umsetzung, der Pull Request wird nach Merge in den staging-Branch Bestandteil eines Pre-Releases, die Beendigung schließt die Aufgabe. Alle drei Event-Behandlungsweisen werden durchlaufen — gesteuert allein durch Ergänzungsprompt und Skill des Nutzers. Der Nachweis umfasst die Zuverlässigkeitsbeobachtung. **Benanntes Nebenrisiko:** Die SignalR-Reconnect-Flut der Remote-Übersicht (bis ca. 100 MB Log/Tag, Nicht-Ziel des Projekts) erzeugt Lograuschen in derselben Installation, das die Auswertung der Zuverlässigkeitsbeobachtung erschweren kann — die Nachweisführung benennt und kompensiert das (z. B. gezielte Filterung der relevanten Signale), ohne den Befund selbst zu beheben.

**Akzeptanzkriterien:**

1. Das Sample-Calculator-Repository verfügt über einen staging-Branch und einen minimalen, funktionierenden Pre-Release-Workflow; die GitHub-App-Anbindung liefert Webhooks des Repos an den Status-Server. — Verifikation: `[externe Verifikation — GitHub-Repository des Nutzers, GitHub-App-/Server-Administration]`
2. Die Beispielaufgabe wurde ohne manuellen Eingriff in die Verarbeitungskette vollständig umgesetzt; das Ergebnis ist ein gemergter Pull Request, der Bestandteil eines Pre-Releases ist. — Verifikation: `[externe Verifikation — produktiver Status-Server, echte GitHub-Webhooks, Testinstallation, Sample-Calculator-Repository]`
3. Die drei Event-Behandlungsweisen (Neuanlage ⇒ Aufbereitung, Zuweisung ⇒ Umsetzung mit PR, Beendigung ⇒ Aufgabe schließen) sind jeweils nachweisbar — gesteuert durch Ergänzungsprompt und Skill des Nutzers, nicht durch fest verdrahtete Anweisungen. — Verifikation: `[externe Verifikation — wie oben]`
4. Kein lautloser Ereignisverlust und keine unentdeckte Unterbrechung während des gesamten Nachweises; Störungen wurden mit verwertbarer Meldung behandelt oder automatisch geheilt; deaktivierte Projekte wurden nachweislich nicht verarbeitet. — Verifikation: `[externe Verifikation — wie oben]`
5. Die Aufgabe wurde mit dem projektkonfigurierten, aktivierten Plugin und dem richtigen Projektbezug umgesetzt; bei Mehrfachereignissen erreichten diese den Orchestrierer gesammelt. — Verifikation: `[externe Verifikation — wie oben]`
6. Vor der externen Nachweisführung ist die Kette lokal probehalber durchlaufen (Webhook-Simulation gegen lokalen Server-Testhost, Pull, Orchestrierung mit Testserver/CLI). — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 6, 7, 8 (transitiv 1–5)

**Betroffene fachliche Bereiche:** alle (gesamte Kette), extern: Sample-Calculator-Repository, produktiver Status-Server, GitHub, Testinstallation

---

### Schritt 10: Modernisierter Redesign der Orchestrierungs-Oberflächen (Google Stitch)

**Fachliche Beschreibung:**
Die im Zusammenhang der smarten Orchestrierung entstandenen Oberflächen der WPF-Anwendung erhalten ein modernes Redesign mit einfacher, klarer UX (FA-8, Nutzerwortlaut: „die entwickelten uis von stitch nochmal modern gestalten lassen und mit einfacher ux"). Ausgangspunkt ist die Nutzerkritik aus der Erprobung: Die neuen Funktionalitäten seien „einfach nur eingefügt worden, wo immer es gerade passte, ohne dass die UX in Ordnung ist". Ziel ist eine konsistente, verständliche Anordnung der Orchestrierungs-Funktionen — kein genereller UI/UX-Umbau der übrigen Anwendung (bleibt Nicht-Ziel). Der Schritt hat zwei Phasen mit einem expliziten Gate dazwischen:

**Phase 1 — Entwurf mit Google Stitch (MCP):** Modernes Redesign der betroffenen Ist-Oberflächen (Recherche-Grundlage im Lifecycle: `src/Softwareschmiede.App/Views` — DashboardView, ScmEventQueueView, SettingsView in den SCM-/Orchestrierungs-/Prompt-Bereichen, ProjectDetailView inkl. des Schalters aus Schritt 1, TaskDetailView/ActiveTasksListControl, ggf. MainWindow-Navigation). Verbindliche Randbedingungen: Der Entwurf darf ausschließlich Features und Daten enthalten, die existieren oder in diesem Plan vorgesehen sind (per-Projekt-Schalter aus Schritt 1, Fehlersichtbarkeit aus den Schritten 2/3, Zuordnungs-/NotApplicable-Sichtbarkeit aus Schritt 5, Prompt-Vertrag-Konfiguration aus Schritt 6) — keine erfundenen Extras, da Stitch zu plausiblen Erfindungen neigt. Designsystem-Konsistenz über alle Screens (Stitch-`designSystem`-Parameter), deutsche UI-Texte, Prüfung der Dark-/Light-Theme-Variante (die App besitzt `Themes/DarkTheme.xaml` und `LightTheme.xaml`).

**Gate — Nutzerabnahme des Entwurfs:** Vor jeder Umsetzung werden die Stitch-Entwürfe dem Nutzer vorgelegt und von ihm abgenommen. Ohne diese Abnahme beginnt Phase 2 nicht.

**Phase 2 — Umsetzung in WPF:** Überführung des abgenommenen Entwurfs in die WPF-Oberflächen. Stitch-HTML ist dabei statische Referenz, kein Template — das Design wird auf WPF/XAML und die vorhandenen Projekt-Token (Themes, Styles, Farben) abgebildet. Die Projektregeln gelten vollumfänglich: UI-Texte in resx-Ressourcen für de/en, keine hartkodierten Strings, vorhandene Themes/Styles nutzen, bestehende Guard-Tests beachten, FlaUI-E2E-Tests werden angepasst und bleiben grün.

**Aktualisierungsvermerk 2026-12-25 (FA-17), akzeptanzkriterien-scharf:** Der in diesem Schritt entworfene und gebaute **Timeline-Anteil der Projektansicht** ist durch die nachträgliche Nutzerentscheidung entfallen und wird durch die Schritte 13–18 ersetzt; er ist kein Abnahmegegenstand mehr. Die verbindliche Dreiteilung des Restumfangs lautet:

- **Vollständig entfallen (timeline-spezifisch, keine Nacharbeit mehr):** die Listenbildung mit Zeitabschnitten/Datumstrennern (`OrchestrationTranscriptDisplayItem.BuildList` und zugehörige Gruppierungs-/Trennerlogik), das Timeline-ListBox-Template in `ProjectDetailView.xaml` inklusive Schiene/Markern/Badges, die timeline-spezifischen `TranscriptKind*`-Anzeigetexte und -resx-Einträge sowie sämtliche timeline-spezifische resx-Nacharbeit aus M1–M4. Diese Arbeit wird **eingestellt, nicht fertiggestellt** — halbfertige timeline-spezifische Lokalisierung wird mit der Entfernung der Timeline in Schritt 14 gegenstandslos und ist kein Abnahmeresiduum.
- **Weiterlaufender Schritt-10-Restumfang (überlebende Oberflächen, bleibt Abnahmegegenstand dieses Schritts):** die Redesigns von `ScmEventQueueView` und `SettingsView`, das Ribbon-/Theme-/Lokalisierungsgerüst sowie die **nicht timeline-spezifischen** Status-, Pause- und Prompt-Editor-Kacheln der Projektansicht — einschließlich ihrer resx-Nacharbeit M1–M4 (de/en-Vollständigkeit, keine hartkodierten sichtbaren Texte) und der Dark-/Light-Theme-Prüfung. Diese Elemente überleben den Umbau und werden von den Schritten 14–16 wiederverwendet; ihr Designsystem bleibt das verbindliche Stitch-Redesign-System für alle einbettenden Oberflächen (siehe Vorgehensentscheidung 17).
- **Aus Schritt 10 herausgelöst und den neuen Schritten zugeordnet (kein Schritt-10-Abnahmegegenstand mehr):** alles, was die ersetzenden Oberflächen betrifft — Projektchat-Darstellung (Schritt 14), Warteschlangenbereich (Schritt 15), Audit-Menü-Integration (Schritt 16). Deren Lokalisierungs- und Theme-Anforderungen sind in den Akzeptanzkriterien der Schritte 14–16 jeweils selbst verbindlich festgelegt und gehören nicht zur Schritt-10-Nacharbeit.

Die nachfolgenden ursprünglichen Akzeptanzkriterien gelten daher **im Timeline-Anteil als außer Kraft gesetzt und im übrigen Umfang unverändert**; wo sie oberflächenübergreifend formuliert sind (AK 1–3 und 6), ist die verbindliche Lesart: Abnahmegegenstand sind ausschließlich die oben als „weiterlaufend" benannten überlebenden Oberflächen. Dieser Abschnitt bleibt als historische Planungs- und Umsetzungsgrundlage erhalten.

**Akzeptanzkriterien:**

1. Stitch-Entwürfe für die benannten Orchestrierungs-Oberflächen existieren, sind designsystem-konsistent, in deutscher Sprache und enthalten nachweislich nur existierende oder im Plan vorgesehene Features/Daten — keine erfundenen Extras. — Verifikation: `[lokal verifizierbar]` (Abgleich Entwurf gegen Plan/Anforderung), für die Abnahme `[externe Verifikation — Nutzerabnahme des Designs]`
2. **Gate eingehalten:** Der Nutzer hat die Entwürfe vor Beginn der Umsetzung gesehen und abgenommen; Änderungsanmerkungen sind eingearbeitet. — Verifikation: `[externe Verifikation — Nutzerabnahme des Designs]`
3. Die abgenommenen Entwürfe sind in den WPF-Oberflächen umgesetzt: konsistente, verständliche Anordnung der Orchestrierungs-Funktionen gemäß Entwurf; kein Feature-Umbau — die Funktionen bleiben fachlich dieselben. — Verifikation: `[lokal verifizierbar]`, ergänzend `[externe Verifikation — Sichtprüfung durch den Nutzer in seiner Installation]`
4. Projektregeln eingehalten: UI-Texte in resx-Ressourcen (de/en), keine hartkodierten Strings, vorhandene Themes/Styles genutzt, Guard-Tests grün. — Verifikation: `[lokal verifizierbar]`
5. Die FlaUI-E2E-Tests sind an die neue Oberflächenstruktur angepasst und laufen grün; der volle reguläre Testlauf bleibt grün. — Verifikation: `[lokal verifizierbar]`
6. Dark- und Light-Theme-Darstellung der neu gestalteten Oberflächen ist geprüft (Umsetzung der Theme-Variante gemäß der in der Entwurfsphase getroffenen Entscheidung). — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 9 (transitiv alle)

**Betroffene fachliche Bereiche:** WPF-App (Views, Themes, Ressourcen), Google-Stitch-Entwurf

---

### Nummerierungsvermerk zu den Schritten 9b, 11 und 12

Die projektweite Nummerierung wurde nach der ursprünglichen Fassung dieses Plans in `steps.md` um die nachträglich eingegliederten Schritte **9b** (GitHub-Schreibwerkzeuge im MCP-Vertrag), **11** (Zustandskonsistenz der Ereignisbehandlung) und **12** (Auto-Response-Pfad für Permission-Requests unbeaufsichtigter ACP-Sessions, Issue #598) fortgeschrieben. Diese Schritte besitzen eigene Lifecycle-Dokumente unter `docs/features/projekt-ereignisverarbeitung-schritt-9b-mcp-github-write`, `docs/features/projekt-ereignisverarbeitung-schritt-11-zustandskonsistenz` und `docs/features/projekt-ereignisverarbeitung-schritt-12-permission-autoresponse` und werden hier nicht rückwirkend als neue Planabschnitte dupliziert. Die folgenden neuen Entwicklungsschritte beginnen daher projektweit fortlaufend bei **Schritt 13**.

### Schritt 13: Konsolidierte Transkript- und Ereignisdatenquelle für den Projektchat

**Fachliche Beschreibung:**
Der Projektchat erhält eine verwertbare durable Datengrundlage (FA-10/FA-12), bevor die Oberfläche umgestellt wird. Heute schreibt der Host jedes rohe ACP-Chunk-Update als eigene Transkriptzeile; dadurch entstehen tokenweise Fragmente, Tool-Updates verlieren ihre Korrelation, und während eines Turns erscheint nichts im Verlauf. In diesem Schritt wird der **Host-Persistenzpfad selbst** konsolidiert: Zusammenhängende Agenten-, Denk- und sonstige Gesprächsbeiträge werden turn- und sprecherbezogen als zusammenhängende Nachrichten statt als Rohfragmente aufgezeichnet; Tool-Aufrufe und ihre Fortschreibungen bleiben über ihre Korrelation als ein zusammenhängender Vorgang nachvollziehbar. Die Aufzeichnung enthält die dafür erforderlichen Turn-/Sequenz-/Korrelationsinformationen, sodass die spätere Anzeige nicht mehr auf zeitliche Nähe raten muss. Berechtigungsentscheidungen unbeaufsichtigter Sessions aus Schritt 12 bleiben im Verlauf nachvollziehbar.

Die Persistierung erfolgt so zeitnah während eines Turns, dass die spätere Projektansicht denselben lebendigen Gesprächsfluss wie der Aufgaben-Chat zeigen kann und nicht erst am Turn-Ende sichtbar wird. Dabei bleibt die durable Recovery-Eigenschaft erhalten: App-Neustart, Session-Wiederaufnahme und Fehlerpfade erzeugen weder Duplikate noch Lücken.

Für Ereignisse wird die Anzeigequelle ebenfalls aufbereitet: Wenn ein Ereignis der Orchestrierung zugestellt wird, entsteht eine **ereignisorientierte, kuratierte Darstellung** im Gesprächsstrom — je Ereignis verständlich, z. B. Art, Quellobjekt und Zeitpunkt — statt des vollständigen technischen Batch-/Host-Prompts. Die kuratierte Zeile wird aus erlaubten, normalisierten Ereignisfeldern gebildet und enthält weder Rohpayloads noch Boundary-/Prompt-Markierungen noch Geheimnisse. Technische Zustellinformationen dürfen intern weiter nachvollziehbar bleiben, sind aber kein Bestandteil der nutzerseitigen Chat-Darstellung.

**Altdaten-Festlegung:** Bestehende fragmentierte Transkripte werden nicht destruktiv migriert und nicht nachträglich als vermeintlich eindeutige Nachrichten umgeschrieben. Für die Chatansicht werden sie leseseitig kompatibel aufbereitet: Aufeinanderfolgende Altfragmente dürfen nur dann konservativ zusammengeführt werden, wenn die Zusammengehörigkeit aus den vorhandenen Daten ausreichend sicher ist; andernfalls werden sie zu einer klar als ältere Aufzeichnung erkennbaren zusammengefassten Karte zusammengefasst. In keinem Fall erscheinen Altfragmente einzeln als tokenweise Chat-Nachrichten. Technische `event-batch`-/Host-Prompt-Alteinträge werden niemals als Chat-Text dargestellt; sie werden — soweit die verknüpften Ereignisdaten es zulassen — durch kuratierte Ereignisdarstellungen ersetzt oder andernfalls nur als neutrale ältere Ereignisaufzeichnung ohne technischen Promptinhalt kenntlich gemacht. Die Rohzeilen bleiben für Diagnose und Nachvollziehbarkeit erhalten.

Die Datenstruktur wird mehr-session-fest gehalten: Sessionbezug und Zugehörigkeit eines Eintrags bleiben erhalten, ohne dass dieser Schritt Mehr-Sessions-Fähigkeit oder eine Mehr-Sessions-Darstellung einführt.

**Verpflichtender Input-Hinweis (Vorgehensentscheidung 18):** Vor dem Abschluss dieses Schritts ist zu prüfen und zu dokumentieren, welche Beobachtungen aus der parallel laufenden Schritt-9-Erprobung für die Persistenz-/Darstellungsaufbereitung relevant sind (z. B. neu beobachtete Fragmentierungsarten, Turn-Stall-Sichtbarkeit); sie werden eingearbeitet oder begründet zurückgestellt. Dies ist ein Input-Hinweis, keine Abhängigkeit — der Schritt wartet nicht auf den Abschluss von Schritt 9.

**Akzeptanzkriterien:**

1. Ein simulierter tokenweiser ACP-Strom erzeugt im neuen Persistenzpfad zusammenhängende Gesprächseinträge statt einzelner Chunk-Zeilen; der Negativnachweis des Ausgangsbefunds gelingt — Fragmente wie „EDE_DEVIN_OR“ oder „CHESTRATOR_PROFILE“ existieren nicht als eigenständige nutzerseitige Transkripteinträge. — Verifikation: `[lokal verifizierbar]`
2. Tool-Aufrufe und ihre Updates werden über persistierte Korrelationsinformationen als zusammenhängender Vorgang dargestellt; die nötigen Turn-/Sequenz-/Korrelationsdaten sind durable verfügbar, sodass keine Minuten-/Nachbarschaftsheuristik der Aufgabenansicht auf Orchestrierungsdaten erraten muss. — Verifikation: `[lokal verifizierbar]`
3. Während eines langen Turns werden konsolidierte Beiträge bereits vor dem Turn-Ende persistent fortgeschrieben und sind spätestens im nächsten regulären Aktualisierungszyklus der Projektansicht lesbar; nach App-Neustart oder Session-Wiederaufnahme erscheint derselbe Verlauf vollständig, geordnet und ohne Duplikate. — Verifikation: `[lokal verifizierbar]`
4. Jedes der Orchestrierung zugestellte Ereignis erhält eine kuratierte, verständliche Ereignisdarstellung; Tests mit repräsentativen normalisierten Payloads weisen nach, dass weder technischer Host-Prompt noch Boundary-Marker noch Rohpayload noch Geheimnisse in dieser Anzeigezeile enthalten sind. — Verifikation: `[lokal verifizierbar]`
5. Für Altbestände ist die nicht destruktive Kompatibilitätsaufbereitung implementiert und dokumentiert: Originalzeilen bleiben erhalten, die Chat-Lesefassung zeigt niemals einzelne Tokenfragmente, kennzeichnet unsicher gruppierbare Altdaten als ältere Aufzeichnung und zeigt technische `event-batch`-/Host-Prompt-Alteinträge niemals mit ihrem Promptinhalt. — Verifikation: `[lokal verifizierbar]`
6. Batching, Dedupe, Sequenztreue, Recovery und die Nachvollziehbarkeit automatischer Berechtigungsentscheidungen aus Schritt 12 bleiben nachweislich unverändert funktionsfähig; bestehende Host- und Orchestrierungstests laufen grün. — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 7, 12

**Betroffene fachliche Bereiche:** WPF-Anwendung/Orchestrierung (Host-Persistenz, SQLite-Transkriptmodell, Ereignisaufbereitung, Recovery)

---

### Schritt 14: Projektchat in der Projektansicht — wiederverwendete Chat-Oberfläche ersetzt die Timeline

**Fachliche Beschreibung:**
Die Projektansicht zeigt den Orchestrierer-Verlauf als Gespräch (FA-10/FA-11) — mit derselben Chat-Logik, die der Anwender bereits aus den Aufgaben kennt. Verbindliche Umsetzungsentscheidung gemäß Vorgehensentscheidung 12: Die vorhandene Aufgaben-Chat-Oberfläche wird wiederverwendet und von ihrer Kopplung an eine live `IAcpSession` gelöst, indem eine datenquellen-neutrale Chat-Anbindung bzw. ein Adapter über der konsolidierten Orchestrierungs-Datenquelle aus Schritt 13 in `ProjectOrchestrationTranscriptEntries` geschaffen wird. XAML/Templates, Eintragsarten, Zeitmarken, Tool-Darstellung, Statusanzeigen und Bedienmuster werden nicht als zweite, parallel gepflegte Chat-Implementierung kopiert. Die konkrete Adapterform ist Lifecycle-Detail; die Wiederverwendung statt einer Zweitimplementierung ist Planvorgabe.

Der Projektchat zeigt Denk-, Sprach-, Tool-, Plan-, Nutzer-, System- und Fehlereinträge als zusammenhängende, verständlich beschriftete Karten — einschließlich der ereignisorientierten Einträge aus Schritt 13. Die Anzeige aktualisiert sich nahezu live mit dem vorhandenen Refresh-/Synchronisationsmechanismus, ohne Duplikate und ohne den Scroll-/Eingabekontext des Anwenders unnötig zu zerstören. Das Eingabefeld steht unterhalb der Ausgabe. Seine Absendung legt Zwischenprompts stets in der durable FIFO-Warteschlange ab; eine Direktzustellung aus der UI wird nicht eingeführt. Die eigentliche Warteschlangen-Sichtbarkeit und Löschung werden in Schritt 15 vervollständigt.

Dieser Schritt ersetzt den bereits gebauten Timeline-Anteil der Schritt-10-Projektansicht sauber und begrenzt (FA-17). Die verbindliche Artefakt-Dreiteilung für den Lifecycle-Implementierer — ohne Kontextwissen anwendbar — lautet:

- **Zu entfernen (timeline-spezifische Alt-Artefakte):** `OrchestrationTranscriptDisplayItem.BuildList` samt Zeitabschnitten/Datumstrennern und der zugehörigen Gruppierungs-/Trennerlogik; das Timeline-ListBox-Template in `ProjectDetailView.xaml` (im Bestand etwa Zeilen 321–470) inklusive Schiene/Markern/Badges; die timeline-spezifischen `TranscriptKind*`-Anzeigetexte und ihre resx-Einträge. Die timeline-spezifische resx-Nacharbeit aus dem Schritt-10-Residuum M1–M4 wird **nicht fertiggestellt, sondern eingestellt** — sie entfällt mit den entfernten Artefakten und ist kein Abnahmeresiduum (siehe den akzeptanzkriterien-scharfen Aktualisierungsvermerk in Schritt 10).
- **Zu behalten und weiterzuverwenden (überlebende Schritt-10-Bestandteile):** Ribbon-System, Theme-Palette, Refresh-Timer, `DisplayListSync`, Sessionstatus-/Pluginstatus-/Pause-/Prompt-Editor-Kacheln sowie die Redesigns von `ScmEventQueueView` und `SettingsView`. Ihre **nicht timeline-spezifische** resx-Nacharbeit M1–M4 läuft als Schritt-10-Restumfang weiter und wird durch diesen Schritt weder dupliziert noch blockiert; wo dieser Schritt neue sichtbare Texte hinzufügt, lokalisiert er sie selbst vollständig (AK 5).
- **Neu hinzuzufügen bzw. nachzuziehen:** der Projektchat auf Basis der wiederverwendeten Aufgaben-Chat-Oberfläche über der Datenquelle aus Schritt 13 sowie seine Einbettung in die verbleibende Projektansichtsstruktur an der Stelle der entfernten Timeline.

Die Audit-Einsicht bleibt in diesem Schritt zunächst funktional erhalten; ihre Verlagerung ins Menü erfolgt in Schritt 16. Eine formale Abhängigkeit vom Abschluss des alten Schritts 10 wird bewusst nicht gesetzt: Der zu ersetzende Stand ist bereits im Branch vorhanden, und die timeline-spezifische Restnacharbeit dieses Schritts entfällt durch FA-17; benötigt wird der vorhandene Codebestand, nicht die Abnahme der ersetzten Timeline.

**Designfestlegung (Vorgehensentscheidung 17):** Der Projektchat folgt der bestehenden Aufgaben-Chat-Oberfläche als verbindlicher Designvorgabe — ein neuer Stitch-Entwurf für den Chat selbst ist nicht vorgesehen (nutzerentscheidungsgestützte Befreiung). Die Einbettung des Chats in die Projektansicht (Anordnung, Abstände, umschließende Container, Zusammenspiel mit Ribbon und Kacheln) folgt dagegen dem abgenommenen Stitch-Redesign-System aus Schritt 10.

**Verpflichtender Input-Hinweis (Vorgehensentscheidung 18):** Vor dem Abschluss dieses Schritts ist zu prüfen und zu dokumentieren, welche Beobachtungen aus der parallel laufenden Schritt-9-Erprobung für die Chat-Darstellung relevant sind (insbesondere tokenweise Fragmentierung und Turn-Stall-Sichtbarkeit); sie werden eingearbeitet oder begründet zurückgestellt — ohne auf den Abschluss von Schritt 9 zu warten.

Die Umsetzung ist mehr-session-fest konzipiert: Die Chat-Anbindung setzt nicht voraus, dass es dauerhaft genau eine ununterscheidbare Orchestrierungs-Session gibt; Einträge behalten ihren Sessionbezug. Es wird aber weder Mehr-Sessions-Fähigkeit noch eine Zwecksession-Darstellung eingeführt.

**Akzeptanzkriterien:**

1. Die Projektansicht zeigt den Orchestrierer-Verlauf als aggregierten Gesprächsstrom mit Denk-, Sprach-, Tool- und weiteren relevanten Einträgen; keine nutzerseitige Chat-Karte besteht aus tokenweisen Rohfragmenten. — Verifikation: `[lokal verifizierbar]`
2. Die Projektansicht nutzt nachweislich dieselbe Chat-Rendering-/Interaktionsgrundlage wie die Aufgabenansicht über die datenquellen-neutrale Anbindung; es existiert keine kopierte Parallelimplementierung der Chat-Darstellung, und die bestehende Aufgabenansicht bleibt funktionsfähig. — Verifikation: `[lokal verifizierbar]`
3. Die timeline-spezifischen Bestandteile sind entfernt; die ausdrücklich überlebenden Schritt-10-Bestandteile (Ribbon, Theme/Refresh/Synchronisationshilfen, Status-/Pause-/Prompt-Editor-Kacheln) und die nicht betroffenen Redesign-Oberflächen bleiben nachweislich funktionsfähig. — Verifikation: `[lokal verifizierbar]`
4. Das Eingabefeld liegt unterhalb des Gesprächsstroms; Absenden erzeugt ausschließlich einen durable FIFO-Eintrag und niemals eine direkte `session/prompt`-Zustellung aus der UI; bei Fehlern bleibt der Eingabetext nachvollziehbar erhalten bzw. wird nicht lautlos verworfen. — Verifikation: `[lokal verifizierbar]`
5. Alle neuen und überlebenden sichtbaren Texte der Projektchat-Oberfläche stehen in deutschen und englischen resx-Ressourcen; Dark- und Light-Theme sind geprüft; angepasste FlaUI-/UI-Tests und der reguläre Testlauf sind grün. — Verifikation: `[lokal verifizierbar]`
6. Die Daten-/UI-Struktur trägt den Sessionbezug der Einträge und verhindert keine spätere Zwecksession-Kennzeichnung oder -Gruppierung; gleichzeitig ist nachweislich keine Mehr-Sessions-Funktionalität Teil dieses Schritts. — Verifikation: `[lokal verifizierbar]`
7. **AK-7-Teilabdeckung (Designreferenz):** Die Chat-Karten des Projektchats entsprechen nachweislich der bestehenden Aufgaben-Chat-Designreferenz (Eintragsarten, Zeitmarken, Tool-/Berechtigungsdarstellung, Bedienmuster — Abgleich dokumentiert); es existiert kein neuer Stitch-Entwurf für den Chat selbst, sondern die nutzerentscheidungsgestützte Befreiung gemäß Vorgehensentscheidung 17 ist dokumentiert. Die Einbettung des Chats in die Projektansicht (Anordnung, umschließende Container, Zusammenspiel mit Ribbon und Kacheln) ist nachweislich konsistent mit dem abgenommenen Stitch-Redesign-System aus Schritt 10. — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 13

**Betroffene fachliche Bereiche:** WPF-App (Projektansicht, Chat-Wiederverwendung, Themes/Lokalisierung), Orchestrierungs-Transkriptanzeige

---

### Schritt 15: Chatartige Warteschlangen für Zwischenprompts und vorgehaltene Ereignisse

**Fachliche Beschreibung:**
Die technisch erzwungene Vorhaltung wird für den Anwender ehrlich und chatnah sichtbar (FA-14/FA-15). Zwischenprompts werden protokollbedingt ausschließlich über die durable FIFO des `ProjectOrchestrationUserPromptService` verarbeitet; es gibt keinen Direktzustellungsweg aus der UI — auch dann nicht, wenn gerade kein Turn läuft. Bei freiem Agenten erfolgt die Zustellung durch die FIFO praktisch unmittelbar; während eines laufenden Turns bleibt der Prompt sichtbar vorgehalten.

Der Projektchat erhält deshalb oberhalb des Eingabefelds einen Warteschlangenbereich mit chatartigen Einträgen. Wartende Zwischenprompts erscheinen dort sofort nach dem Absenden in FIFO-Reihenfolge, verständlich und mit nachvollziehbarem Zustand (wartend/in Zustellung/fehlerhaft bzw. erneut anstehend). Jeder **noch wartende** Prompt ist einzeln löschbar. Das Löschen verhindert durable die spätere Zustellung; ein Prompt, dessen Zustellung bereits begonnen oder abgeschlossen ist, ist nicht mehr löschbar. Der Integritätsfall, dass zwischen Anzeige und Löschung die Zustellung beginnt, wird eindeutig behandelt statt eine scheinbar erfolgreiche Löschung vorzutäuschen.

Derselbe Warteschlangenbereich zeigt vorgehaltene und gerade verarbeitete Ereignisse aus `ProjectOrchestrationEvent` als chatartige Einträge. Dafür wird eine UI-taugliche listenorientierte Abfrage dieser Ereignisse geschaffen — der heutige reine Pending-Zähler reicht nicht aus. Der Anwender kann unterscheiden, **was aktuell verarbeitet wird** (`Processing` bzw. aktueller Batch) und **was noch ansteht** (`Pending`), jeweils in fachlich sinnvoller Reihenfolge. Die Einträge verwenden die kuratierte, geheimnisfreie Anzeigezeile aus Schritt 13 — niemals Rohpayload, technischen Batch-Prompt oder Boundary-Marker. Ereignis-Warteschlangeneinträge sind eine Sichtbarkeitsfunktion, keine neue Ereignisbearbeitung: Sie verändern weder FIFO-/Batching-Reihenfolge noch Dedupe oder Zustellung und sind nicht löschbar. Sobald ein Ereignis zugestellt ist, wird es im Gesprächsstrom als ereignisorientierter Eintrag nachvollziehbar; der Warteschlangenzustand aktualisiert sich entsprechend.

**Designfestlegung (Vorgehensentscheidung 17):** Die einzelnen Warteschlangeneinträge sind chatartig und folgen der Aufgaben-Chat-Designreferenz (nutzerentscheidungsgestützt, kein eigener Stitch-Entwurf für die Eintragsdarstellung); der umschließende Warteschlangenbereich als Rahmen-/Ordnungselement oberhalb des Eingabefelds folgt in seiner Einbettung dem abgenommenen Stitch-Redesign-System aus Schritt 10.

**Verpflichtender Input-Hinweis (Vorgehensentscheidung 18):** Vor dem Abschluss dieses Schritts ist zu prüfen und zu dokumentieren, welche Beobachtungen aus der parallel laufenden Schritt-9-Erprobung für die Warteschlangen-Sichtbarkeit relevant sind (z. B. Turn-Stall-Sichtbarkeit, erkannte Vorhaltemuster); sie werden eingearbeitet oder begründet zurückgestellt — ohne auf den Abschluss von Schritt 9 zu warten.

**Akzeptanzkriterien:**

1. Ein abgesendeter Zwischenprompt erscheint bei laufendem Turn unmittelbar als chatartiger wartender Eintrag oberhalb des Eingabefelds; die Zustellung erfolgt ausschließlich turn-sequenziert über die durable FIFO und in FIFO-Reihenfolge. — Verifikation: `[lokal verifizierbar]`
2. Jeder wartende Prompt ist einzeln löschbar; ein gelöschter Prompt wird nachweislich niemals zugestellt; Prompts im Zustellungs- oder Endzustand sind nicht löschbar; ein Zustellungs-/Lösch-Wettlauf wird eindeutig und ehrlich behandelt. — Verifikation: `[lokal verifizierbar]`
3. Wartende, in Zustellung befindliche und fehlerhaft/rückgestellte Prompts sind für den Anwender verständlich unterscheidbar, ohne technische Rohdaten lesen zu müssen; Eingabetexte gehen bei Fehlern nicht lautlos verloren. — Verifikation: `[lokal verifizierbar]`
4. Pending- und Processing-Ereignisse erscheinen als chatartige Warteschlangeneinträge; der Anwender kann an der Oberfläche ablesen, welche Ereignisse aktuell verarbeitet werden und welche noch eintreffen/anhängig sind. — Verifikation: `[lokal verifizierbar]`
5. Ereignis-Warteschlangeneinträge verwenden ausschließlich die kuratierte geheimnisfreie Anzeigezeile; Tests weisen nach, dass Rohpayloads, technische Host-Prompts, Boundary-Marker und Geheimnisse nicht sichtbar sind. — Verifikation: `[lokal verifizierbar]`
6. Alle neuen Warteschlangen-, Status- und Löschtexte sind in deutschen und englischen resx-Ressourcen lokalisiert und in Dark- sowie Light-Theme lesbar. — Verifikation: `[lokal verifizierbar]`
7. Die Warteschlangenanzeige verändert weder Batching, Dedupe, Sequenztreue noch die Zustellpriorität von Zwischenprompts vor Ereignis-Batches; konsolidierte UI-/FlaUI-Tests decken Prompt-Anzeige, Löschung und Ereignisübergänge auf möglichst wenigen App-Instanzen ab. — Verifikation: `[lokal verifizierbar]`
8. **AK-7-Teilabdeckung (Designreferenz):** Die chatartigen Warteschlangeneinträge entsprechen nachweislich der Aufgaben-Chat-Designreferenz (Abgleich dokumentiert); die Einbettung des umschließenden Warteschlangenbereichs in die Projektansicht ist nachweislich konsistent mit dem abgenommenen Stitch-Redesign-System aus Schritt 10. — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 13, 14

**Betroffene fachliche Bereiche:** WPF-App (Projektchat/Warteschlangenbereich), Orchestrierung (Zwischenprompt-FIFO, Ereignisvorhaltung)

---

### Schritt 16: Audit-Einsicht über das Menü — volle Funktion ohne Dauerpräsenz in der Projektansicht

**Fachliche Beschreibung:**
Die Audit-Einsicht bleibt vollständig erhalten, wird aber aus der dauerhaft präsenten Projektansicht entfernt und über das vorhandene Menü-/Ribbon-System aufrufbar (FA-16). Die Projektansicht besitzt bereits ein Ribbon mit vier Gruppen; ein Audit-Aufruf wird dort eingehängt, ohne neue Menü-Infrastruktur zu erfinden. Der Aufruf öffnet eine eigene Dialog- oder Ansichtsfläche mit der bestehenden filterbaren Audit-Liste. Datenquelle, Filterbarkeit, übersetzte Werkzeug-/Ergebnisnamen und die fachliche Audit-Datenerfassung bleiben unverändert; verlagert wird ausschließlich die Präsentation.

Die menüaufgerufene Audit-Einsicht zeigt weiterhin alle technisch relevanten Einträge — insbesondere Absenderprüfungs-Ablehnungen, Werkzeugausführungen und die automatischen Berechtigungsentscheidungen unbeaufsichtigter Sessions — mit denselben Filter- und Nachvollziehbarkeitsmöglichkeiten wie bisher. Nach dem Entfernen der Inline-Audit-Liste entsteht in der Projektansicht kein toter Bereich; die verbleibenden Status-, Pause- und Prompt-Editor-Kacheln bleiben verständlich angeordnet. Alle neuen bzw. überlebenden statischen Oberflächentexte werden resx-konform lokalisiert; die eingestellte Timeline-spezifische Lokalisierungsarbeit wird nicht fortgeführt.

**Designfestlegung (Vorgehensentscheidung 17):** Die Menü-Integration der Audit-Einsicht und die Audit-Dialogfläche sind einbettende/umschließende Oberflächenelemente und folgen daher dem abgenommenen Stitch-Redesign-System aus Schritt 10 — die Aufgaben-Chat-Designreferenz gilt hier nicht, da die Audit-Einsicht keine Chat-Oberfläche ist.

**Akzeptanzkriterien:**

1. Die Projektansicht enthält keine dauerhaft präsente Audit-Liste und keinen Audit-Filter mehr; der frei werdende Bereich ist UI-seitig sauber geschlossen statt als Leerraum oder abgeschnittenes Restlayout sichtbar. — Verifikation: `[lokal verifizierbar]`
2. Ein Audit-Aufruf ist im vorhandenen Menü-/Ribbon-System der Projektansicht vorhanden und öffnet die vollständige filterbare Audit-Einsicht. — Verifikation: `[lokal verifizierbar]`
3. In der menüaufgerufenen Audit-Einsicht sind die bisherigen technischen Einträge unverändert einsehbar — mindestens Absenderprüfungs-Ablehnungen, Werkzeug-/Ergebniseinträge und automatische Permission-Entscheidungen; die Audit-Datenerfassung wurde nicht verändert. — Verifikation: `[lokal verifizierbar]`
4. Die zum Umsetzungszeitpunkt vorhandenen überlebenden Projektansichts-Elemente (mindestens Status, Pause, Prompt-Editor und Projektchat; nach Schritt 15 zusätzlich der Warteschlangenbereich) bleiben nach der Entfernung funktional und verständlich angeordnet. — Verifikation: `[lokal verifizierbar]`
5. Alle neuen und überlebenden statischen Texte der Audit-Aufruf-/Dialogfläche sind in de/en-resx lokalisiert; timeline-spezifische resx-Nacharbeit ist eingestellt bzw. entfallen, und keine sichtbaren Texte der verbleibenden Oberflächen verbleiben hartkodiert. — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 14

**Betroffene fachliche Bereiche:** WPF-App (Ribbon/Menü, Projektansicht, Audit-Präsentation, Lokalisierung)

---

### Schritt 17: Einheitliche Aufgabenliste und unveränderte Aufgabenfunktionsweise — Verifikation und Feinschliff

**Fachliche Beschreibung:**
Orchestrierte Aufgaben sind technisch bereits reguläre Aufgaben und werden in den vorhandenen Listen nicht nach Herkunft gefiltert. Dieser Schritt ist deshalb ausdrücklich **kein Neubau** der Aufgabenliste, sondern der verbindliche Nachweis mit begrenztem Feinschliff (FA-13): Laufende orchestrierte Aufgaben müssen wie klassische Aufgaben gelistet, aufrufbar und bedienbar sein; die Aufgabe selbst bleibt in ihrer Funktionsweise unverändert.

Geprüft werden alle drei relevanten Perspektiven: die zentrale aktive Aufgabenliste/Seitenleiste, die projektinterne Aufgabenliste und die geöffnete Aufgabenansicht. In der geöffneten Aufgabe kann der Anwender wie gehabt eigene Eingaben absenden — mit dem bestehenden Direktzustellungsverhalten klassischer Aufgaben, Texterhalt bei Busy und unveränderten Berechtigungsinteraktionen. Orchestriererseitige `send_prompt`-Eingaben erscheinen im selben Aufgaben-Chat und sind von menschlichen Eingaben nicht in eine separate oder versteckte Technikansicht ausgelagert. Falls die Verifikation kleine Verständnis- oder Bedienlücken aufdeckt (z. B. fehlende Navigation, unklare Sprecheranzeige oder inkonsistente Statusdarstellung), werden nur diese gezielt korrigiert; eine neue Aufgabenart, eine getrennte Liste oder ein Umbau der Aufgabenansicht ist nicht Inhalt dieses Schritts.

**Akzeptanzkriterien:**

1. Eine automatisiert erzeugte orchestrierte Aufgabe erscheint in derselben zentralen aktiven Aufgabenliste und in derselben projektinternen Liste wie eine klassische Aufgabe und ist aus beiden heraus aufrufbar. — Verifikation: `[lokal verifizierbar]`
2. Die geöffnete orchestrierte Aufgabe verhält sich funktional wie eine klassische Aufgabe: Der Anwender kann eigene Prompts wie gewohnt eingeben, bestehendes Busy-/Texterhaltsverhalten und Berechtigungsinteraktionen bleiben unverändert. — Verifikation: `[lokal verifizierbar]`
3. Orchestriererseitige `send_prompt`-Eingaben erscheinen nachweislich im selben Aufgaben-Chat, ohne die Aufgabe für den Anwender unbedienbar oder funktional verändert zu machen. — Verifikation: `[lokal verifizierbar]`
4. Die bestehende `sourceKey`-Dedupe und Aufgabenanlage bleiben unverändert; es entstehen weder Duplikate noch eine separate Orchestrierungs-Aufgabenliste. — Verifikation: `[lokal verifizierbar]`
5. Das Ergebnis der Ist-Verifikation ist dokumentiert; aufgedeckte kleine Lücken sind entweder im Feinschliff behoben oder als bewusst nicht erforderlich begründet — in jedem Fall ohne Neubau der Aufgabenliste. — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 6

**Betroffene fachliche Bereiche:** WPF-App (Aufgabenlisten, Aufgabenansicht), Orchestrierung (`send_prompt`-gesteuerte Aufgaben)

---

### Schritt 18: Endanwender-Abnahme der Orchestrierungs-Chat-Oberfläche

**Fachliche Beschreibung:**
Die neue Orchestrierungs-Oberfläche gilt erst nach Abnahme durch den Endanwender als abgeschlossen (AK-15 und Prozesslearning vom 2026-12-25). Dieser Schritt ist der verbindliche externe Verifikations- und Gate-Schritt. Vor der Abnahme werden die vollständigen relevanten lokalen Prüfungen ausgeführt: vollständiger Build, reguläre Testlane sowie die OS-abhängigen/UI-E2E-Tests in der vorgesehenen getrennten Ausführung. Erst danach wird dem Nutzer eine nutzbare Installation bzw. ein nutzbarer Build bereitgestellt — keine Abnahme anhand von Screenshots, Agentenberichten oder nicht bedienbaren Entwürfen.

Die Abnahme erfolgt als konkreter, dokumentierter Walkthrough mit dem Nutzer selbst an mindestens diesen Szenarien:

1. Projektchat: zusammenhängende Denk-, Sprach-, Tool- und sonstige Einträge; keine tokenweisen Fragmente; Ereigniseinträge sind verständlich.
2. Zwischenprompts: während laufender Aktivität werden mindestens zwei Prompts abgesendet, erscheinen oberhalb des Eingabefelds, einer wird einzeln gelöscht und nicht zugestellt, der andere wird in FIFO-Reihenfolge verarbeitet.
3. Ereignis-Warteschlange: vorgehaltene und verarbeitete Ereignisse sind unterscheidbar; der Nutzer kann ablesen, was aktuell passiert und was noch kommt; keine technischen Host-Prompts oder Rohpayloads sind sichtbar.
4. Aufgaben: eine orchestrierte Aufgabe wird aus der normalen Aufgabenliste geöffnet, zeigt den gewohnten Aufgaben-Chat einschließlich orchestrierter Eingaben und bleibt durch den Nutzer bedienbar.
5. Audit: Die Audit-Einsicht ist nicht mehr präsent, über das Menü aufrufbar und enthält weiterhin die technischen Nachweise (u. a. Absenderprüfungs-Ablehnungen).
6. Allgemeine Bedienbarkeit: Dark-/Light-Darstellung und die verbleibenden Status-/Pause-/Prompt-Editor-Elemente werden stichprobenartig geprüft.

Festgestellte Mängel werden dokumentiert, in den zuständigen Schritten 13–17 behoben und der Abnahme erneut vorgelegt. Der Schritt ist erst abgeschlossen, wenn der Endanwender die Oberfläche ausdrücklich abgenommen hat.

**Akzeptanzkriterien:**

1. Vor der Nutzerabnahme sind vollständiger Build, reguläre Testlane und die relevanten OS-/UI-E2E-Tests nachweislich grün ausgeführt worden; die verwendete Build-/Versionsgrundlage ist dokumentiert. — Verifikation: `[lokal verifizierbar]`
2. Der Walkthrough wurde mit dem Endanwender an der nutzbaren Oberfläche durchgeführt und ist dokumentiert — inklusive der sechs vorgegebenen Szenarien und der jeweils beobachteten Ergebnisse. — Verifikation: `[externe Verifikation — Endanwender in seiner Installation]`
3. Der Endanwender hat die neue Projektchat-, Warteschlangen-, Aufgabenlisten- und Menü-Audit-Oberfläche ausdrücklich abgenommen; alle eingebrachten Änderungsanforderungen sind entweder umgesetzt und erneut abgenommen oder vom Endanwender ausdrücklich als nicht erforderlich zurückgestellt worden. — Verifikation: `[externe Verifikation — Endanwender-Abnahme]`
4. Die Abnahme belegt insbesondere den AK-15-Ersetzungsbefund: Die Schritt-10-Timeline ist nicht mehr sichtbar; an ihrer Stelle steht die bei Aufgaben bereits bekannte Chatansicht plus Warteschlangenbereich. — Verifikation: `[externe Verifikation — Endanwender in seiner Installation]`
5. **AK-7-Gesamtabdeckung belegt:** Die Abnahme belegt beide Teilbereiche der Designfestlegung aus Vorgehensentscheidung 17 — der Endanwender erkennt die Projektchat- und Warteschlangen-Darstellung als die bei den Aufgaben bereits bekannte Chatansicht wieder (Aufgaben-Chat-Designreferenz), und die einbettenden/umschließenden Oberflächenelemente (Ribbon, Kacheln, Warteschlangen-Rahmen, Audit-Menüintegration) stehen nachweislich im abgenommenen Stitch-Redesign-System aus Schritt 10. — Verifikation: `[externe Verifikation — Endanwender in seiner Installation]`

**Abhängigkeiten:** 14, 15, 16, 17, 19 (20 vor oder parallel — siehe Begründung in Schritt 20)

**Betroffene fachliche Bereiche:** Endanwender-Abnahme, Testinstallation des Nutzers, alle neuen Orchestrierungs-Oberflächen

---

### Schritt 19: Isolationsbruch der Orchestrierungs-Sessions schließen und Wiederanlauf heilen (Issue #604)

**Fachliche Beschreibung:**
Am 2026-12-26 wurde forensisch belegt, dass eine isolierte Orchestrierungs-Session die persistente Benutzerumgebung verändern konnte: Der Benutzer-PATH (`HKCU\Environment\Path`) enthielt das bin-Verzeichnis innerhalb der wegwerfbaren Session-Isolation (`orchestration-sessions\<id>\plugins\devin-acp\home\...\devin\cli\bin`). Dadurch fand der `DevinNativeExecutableResolver` zwei native devin.exe-Kandidaten und sperrte jeden kontrollierten Neustart fail-closed — endlos im 5-Minuten-Takt, ohne Eskalation. Die Wiederanlauf-Fähigkeit (Kernversprechen der Schritte 3/4/11) war damit in der Praxis vollständig wirkungslos.

Dieser Schritt behebt die drei in Issue #604 zerlegten Defekte:

1. **Isolationsbruch schließen:** Prozesse im Sandbox-/Isolationskontext dürfen die persistente Benutzerumgebung (insbesondere `HKCU\Environment`) nicht verändern — oder wenn die Isolation das technisch nicht verhindern kann, muss die Veränderung zumindest erkannt und rückgängig gemacht bzw. der Anwender gewarnt werden. Die Untersuchung hat zu klären, welcher Akteur (devin-CLI-Installer/Updater, Plugin-Bootstrap) den Registry-Eintrag schreibt und auf welchem Weg.
2. **Resolver-Robustheit:** Kandidaten innerhalb von `orchestration-sessions\` werden bei der host-seitigen Auflösung grundsätzlich nicht akzeptiert (fail-closed bleibt korrekt, aber die Selbst-Kopien der Isolation sind keine legitimen Host-Kandidaten). Zusätzlich ist zu prüfen, ob eine explizite Executable-Konfiguration die Mehrdeutigkeit verbindlich auflösen soll.
3. **Neustart-Schleife mit Backoff und Eskalation:** Deterministisch wiederkehrende identische Neustart-Fehler dürfen nicht endlos im 5-Minuten-Takt wiederholt werden. Es entsteht eine Backoff-Strategie mit eskalierender, für den Anwender sichtbarer Meldung (nicht nur Transkript) nach wenigen identischen Fehlversuchen — inklusive der Angabe der manuellen Abhilfe.

Zusätzlich wird die bestehende PATH-Verschmutzung der Produktivinstallation bereinigt (das vorbereitete Skript `repair-orchestration-path.ps1` ist die dokumentierte Referenz; die Bereinigung selbst ist eine manuelle Anwenderaktion, kein Automatismus des Produkts — aber das Produkt soll künftig eine solche Verschmutzung erkennen und melden können).

**Akzeptanzkriterien:**

1. Nachweis (Test oder reproduzierbare Analyse): Eine isolierte Orchestrierungs-Session kann die persistente Benutzer-PATH-Umgebung nicht (mehr) wirksam verändern, oder eine solche Veränderung wird erkannt, durable gemeldet und dem Anwender mit Abhilfeanleitung angezeigt. — Verifikation: `[lokal verifizierbar]`
2. Der `DevinNativeExecutableResolver` ignoriert Kandidaten innerhalb von `orchestration-sessions\` bei der host-seitigen Auflösung; bei exakt einem verbleibenden nativen Kandidaten startet die Orchestrierung auch bei vorhandener Session-Kopie; Tests belegen beide Richtungen (fail-closed bei echter Mehrdeutigkeit bleibt). — Verifikation: `[lokal verifizierbar]`
3. Bei deterministisch identischem wiederkehrendem Neustart-Fehler greift eine Backoff-Strategie; nach wenigen identischen Fehlversuchen erscheint eine eskalierende, in der Projektansicht sichtbare Meldung mit Abhilfehinweis; der Neustart wird nicht endlos im gleichen Takt wiederholt. — Verifikation: `[lokal verifizierbar]`
4. Die produktive PATH-Verschmutzung des Anwenders ist bereinigt und die Orchestrierung im Sample-Calculator startet wieder nachweislich (kontrollierter Neustart gelingt). — Verifikation: `[externe Verifikation — Anwender-Installation]`
5. Alle neuen Texte in de/en-resx lokalisiert. — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 4 (baut auf der Host-Kontinuität auf)

**Betroffene fachliche Bereiche:** Orchestrierung (Session-Isolation, Executable-Auflösung, Neustart-Logik), WPF-App (Fehlersichtbarkeit)

---

### Schritt 20: Turn-Lebenszeichen-Überwachung mit automatischer Wiederbelebung (Issue #603)

**Fachliche Beschreibung:**
Am 2026-12-25/-26 verstummten zwei verschiedene Orchestrierungs-Sessions (keen-equipment, coal-bell) mitten im Turn — mitten im Wort bzw. mitten in der Komposition — ohne dass der Host reagierte. Die Sessions blieben prozessseitig lebendig, produzierten aber über Stunden keinen einzigen Transkript-Eintrag mehr. Die Wiederbelebung erfolgte nur durch manuelles Schalter-Umlegen des Anwenders. Eine berührungslose Orchestrierung, die alle 30–60 Minuten einen menschlichen Schalter-Klick braucht, verfehlt das Projektziel.

Dieser Schritt schafft die Turn-Lebenszeichen-Überwachung: Der Host erkennt, wenn eine Session mitten im Turn (begonnener Turn ohne Abschluss) über eine eindeutig definierte, konfigurierbare Schwelle hinaus keinerlei Fortschritt mehr produziert (keine Stream-Events, keine Token, keine Tool-Aktivität — zu klären, welche Lebenszeichen der ACP-Stream tatsächlich liefert). Nach Erkennen wird die Session kontrolliert beendet und die Wiederbelebung mit der Schritt-11-Rekonstruktionspflicht selbsttätig ausgelöst — genau der Pfad, der beim manuellen Schalter-Umlegen bereits zweimal erfolgreich gezeigt wurde. Die Schwelle muss lang genug sein, um legitime lange Turns (große Refactorings, umfangreiche Analysen) nicht abzuwürgen; die Unterscheidung „langer legitimer Turn" vs. „toter Stream" sollte möglichst an tatsächlicher Stream-Aktivität hängen, nicht an reiner Turn-Dauer.

Die Erkennung und jede Wiederbelebung werden im Transkript und in der Projektansicht sichtbar (Anknüpfung an die Schritt-15-Beobachtung zur Stall-Sichtbarkeit). Grenzfälle sind zu behandeln: wiederholte Wiederbelebungen desselben Turns (Schleifenschutz mit Backoff, Anschluss an Schritt 19), Wiederbelebung während der Anwender gerade zuschaut, Permission-Klärungen in toten Turns.

**Akzeptanzkriterien:**

1. Ein mitten im Turn verstummter Stream wird innerhalb der definierten Schwelle als Stall erkannt — nachweislich per Test mit simuliertem Stream-Abbruch; ein langer, aber aktiver Turn (regelmäßige Stream-Events) wird nicht als Stall behandelt. — Verifikation: `[lokal verifizierbar]`
2. Nach Stall-Erkennung wird die Session kontrolliert beendet und die Wiederbelebung mit Rekonstruktion selbsttätig ausgelöst, ohne Anwenderhandlung; der Test weist nach, dass die frische Session den halbfertigen Zustand übernimmt. — Verifikation: `[lokal verifizierbar]`
3. Stall-Erkennung und Wiederbelebung sind im Projektchat/Transkript als kuratierte Einträge sichtbar; der Anwender kann vergangene Stalls von normaler Aktivität unterscheiden. — Verifikation: `[lokal verifizierbar]`
4. Schleifenschutz: Wiederholte Stalls desselben Zustands führen zu Backoff und schließlich zu einer eskalierenden Anwender-Meldung statt endloser Wiederbelebungs-Schleife. — Verifikation: `[lokal verifizierbar]`
5. Alle neuen Texte in de/en-resx lokalisiert. — Verifikation: `[lokal verifizierbar]`

**Hinweis zur Position vor Schritt 18:** Die Endanwender-Abnahme-Szenarien 2+3 verlangen laufende Orchestrierungsaktivität. Ohne Schritt 19 kann die Orchestrierung nach einem Ausfall gar nicht wieder starten — daher ist 19 verbindliche Abhängigkeit von 18. Ohne Schritt 20 kann ein Stall während der Abnahme die Vorführung zwar stören, aber der Anwender kann manuell schalten; dennoch ist die Abnahme einer Oberfläche, deren Datenquelle unbemerkt einfrieren kann, nur dann ehrlich, wenn zumindest die Erkennungsseite von Schritt 20 erkennbar ist. Die endgültige Reihenfolge (20 vor oder parallel zu 18) entscheidet der Anwender beim Start von Schritt 18.

**Abhängigkeiten:** 4, 19 (Wiederbelebung setzt funktionierenden Neustart voraus)

**Betroffene fachliche Bereiche:** Orchestrierung (Turn-Überwachung, Session-Host), WPF-App (Stall-Sichtbarkeit)

---

## Übersichtstabelle

| # | Titel | Abhängigkeiten | Betroffene Bereiche |
|---|-------|----------------|---------------------|
| 1 | Per-Projekt-Schalter für die smarte Orchestrierung (Vorlauf) | — | WPF-App (Ingestion, Projekteinstellungen) |
| 2 | Serverseitige Ereignisbereitstellung ohne lautlosen Verlust — Backfill-Horizont und abgesichertes Deployment | 1 | Status-Server (Fanout, Reconciliation, Token, Update-Trigger, Fehlersichtbarkeit) |
| 3 | Zuverlässiger Abruf und ehrliche Aktivierung der smarten Orchestrierung | 2 | WPF-App (Pull, Zertifizierung, Laufzeitstatus), Token-Konfiguration |
| 4 | Verarbeitungskontinuität des Orchestrierungs-Hosts — inklusive Turn-Überwachung | 3 | Orchestrierung (Host-Lebenszyklus, Turn-Timeout, SQLite) |
| 5 | Korrekte Projektzuordnung, deterministische Worker-Ausführung, Ende des NotApplicable-Loops | 3 | Orchestrierung (Plugin-Auflösung, Ingestion, Sichtbarkeit) |
| 6 | Generischer Prompt-Vertrag — verankerter Ergänzungsprompt, Orchestrierer-Skill-Brücke, Kennzeichnung | 3, 4, 5 | Prompt-System, Session-Layouts, Aktivierung, UI-Kennzeichnung |
| 7 | Orchestrierer-Batching — gesammelte Zustellung anstehender Ereignisse | 6 | Orchestrierung (Batch-Zustellung) |
| 8 | Erstellung des Event-Behandlungs-Skills im Nutzerinterview | 6, 7 | Skills (Benutzerverzeichnis), Ergänzungsprompt-Konfiguration, Nutzerinterview |
| 9 | End-to-End-Nachweis im Sample-Calculator-Repository | 6, 7, 8 (transitiv 1–5) | Gesamte Kette, Sample-Calculator-Repo, externe Systeme |
| 9b | GitHub-Schreibwerkzeuge und Delegations-Vertragsaufklärung im Orchestrierungs-MCP-Vertrag | 9 | Orchestrierungs-MCP-Vertrag, GitHub-Schreibaktionen |
| 10 | Modernisierter Redesign der Orchestrierungs-Oberflächen (Google Stitch) — Timeline-Anteil durch Schritte 13–18 ersetzt | 9 (transitiv alle) | WPF-App (Views, Themes, Ressourcen), Google-Stitch-Entwurf |
| 11 | Zustandskonsistenz der Ereignisbehandlung — Zustandsmaschine im Skill, Rekonstruktionspflicht beim Wiederanlauf | 9 | Skill, Wiederanlauf-Prompt, Quellzustandsrekonstruktion |
| 12 | Unbeaufsichtigte ACP-Sessions: Auto-Response-Pfad für Permission-Requests | 6 | ACP-Berechtigungen, Orchestrierung/Worker, Audit/Transkript |
| 13 | Konsolidierte Transkript- und Ereignisdatenquelle für den Projektchat | 7, 12 | Orchestrierung (Host-Persistenz, SQLite-Transkript, Ereignisaufbereitung) |
| 14 | Projektchat in der Projektansicht — wiederverwendete Chat-Oberfläche ersetzt die Timeline | 13 | WPF-App (Projektansicht, Chat-Wiederverwendung, Themes/Lokalisierung) |
| 15 | Chatartige Warteschlangen für Zwischenprompts und vorgehaltene Ereignisse | 13, 14 | WPF-App (Warteschlangen), Orchestrierung (Prompt-FIFO, Ereignisvorhaltung) |
| 16 | Audit-Einsicht über das Menü — volle Funktion ohne Dauerpräsenz | 14 | WPF-App (Ribbon/Menü, Audit-Präsentation, Lokalisierung) |
| 17 | Einheitliche Aufgabenliste und unveränderte Aufgabenfunktionsweise — Verifikation und Feinschliff | 6 | Aufgabenlisten, Aufgabenansicht, orchestrierte Aufgaben |
| 18 | Endanwender-Abnahme der Orchestrierungs-Chat-Oberfläche | 14, 15, 16, 17 | Endanwender-Abnahme, Testinstallation, alle neuen Orchestrierungs-Oberflächen |

Die Zeilen 9b, 11 und 12 synchronisieren die projektweite Nummerierung aus `steps.md`; ihre vollständigen Lifecycle-Dokumente liegen in `docs/features/` und werden hier nicht rückwirkend dupliziert.

Abhängigkeitsketten: **1 → 2 → 3 → {4, 5} → 6 → 7 → 8 → 9**; **9 → {9b, 10, 11}**; **6 → 12**. Ergänzungskette Chat-Orchestrierung: **{7, 12} → 13 → 14 → {15, 16} → 18** sowie parallel **6 → 17 → 18**. Die Nummerierung drückt keine zwingende serielle Ausführungsreihenfolge aus, soweit die Abhängigkeiten dies nicht verlangen.

**Klarstellung zu Schritt 9 (2026-12-25, Vorgehensentscheidung 18):** Schritt 9 ist kein Implementierungsschritt, sondern ein organisatorischer Nachweis-/Erprobungsschritt, der parallel zu den UI-Schritten 13–18 weiterläuft. Es besteht **keine Implementierungsabhängigkeit der Schritte 13–18 von Schritt 9** — bewusst ist Schritt 13 nur von {7, 12} abhängig, weil die Chat-Umstellung Persistenzaufbereitung und Darstellung betrifft, nicht die von Schritt 9 nachzuweisende Verarbeitungssemantik. Die Erkenntnis-Zufuhr aus der laufenden Erprobung in die UI-Schritte erfolgt als verpflichtender Input-Hinweis in den Schritten 13/14/15, nicht als harte Abhängigkeit. Die formale Abhängigkeit von Schritt 10 von Schritt 9 bleibt als historische Sequenzierungsentscheidung dokumentiert, ist aber durch den realen Ausführungsstand (Schritt 10 in Nacharbeit, Schritt 9 live) faktisch aufgelöst; Schritt 10 bleibt im verbleibenden Restumfang eigenständig abnehmbar.

### Abdeckung der Ergänzungsanforderungen vom 2026-12-25 — einschließlich des AK-7-Querbezugs zu den Ersatzoberflächen

| Anforderung / Akzeptanzkriterium | Abdeckung im Plan |
|---|---|
| FA-8 / AK-7 (Stitch-Redesign der Orchestrierungs-Oberflächen, Endanwender-Abnahme) | Schritt 10 im Restumfang der überlebenden Oberflächen (akzeptanzkriterien-scharfer Aktualisierungsvermerk); für die ersetzenden Chat-/Warteschlangen-Oberflächen zweigeteilt gemäß Vorgehensentscheidung 17: Chat- und Warteschlangeneinträge folgen der nutzerbenannten Aufgaben-Chat-Designreferenz (Schritt 14 AK 7, Schritt 15 AK 8), einbettende/umschließende Elemente folgen dem Stitch-Redesign-System aus Schritt 10 (Schritte 14/15/16); Gesamtbeleg durch die Endanwender-Abnahme in Schritt 18 AK 5 |
| FA-10 / AK-9 (aggregierter Orchestrierer-Chat in der Projektansicht) | Schritte 13 und 14 |
| FA-11 / AK-9 (Ort: Projektansicht) | Schritt 14 |
| FA-12 / AK-10 (Ereignisausgaben im Gesprächsstrom) | Schritte 13 und 14 |
| FA-13 / AK-11 (einheitliche Aufgabenliste, unveränderte Aufgabenfunktionsweise) | Schritt 17 |
| FA-14 / AK-12 (Zwischenprompt-Eingabe, sichtbare/löschbare Prompt-Warteschlange) | Schritte 14 und 15 |
| FA-15 / AK-13 (sichtbare Ereignis-Warteschlange) | Schritte 13 und 15 |
| FA-16 / AK-14 (Audit ins Menü, Funktion erhalten) | Schritt 16 |
| FA-17 / AK-15 (Timeline ersetzt; Endanwender-Abnahme) | Schritte 14 und 18 |

---

## Behandlung der Kreuzverhör-Befunde

| Befund | Behandlung im Plan |
|---|---|
| **K1** (Schalter zu spät; Schritte unterlaufen FA-7 vor seinem Bestehen) | Schalter als eigener Vorlauf-**Schritt 1** ohne Abhängigkeiten vorgezogen; alle externen Verifikationen mit Verarbeitungswirkung (Schritt 2 AK10, Schritt 3 AK6) setzen ihn voraus bzw. verweisen ausdrücklich auf ihn; Schritt 4 (alt) verlor den Schalter-Block; Begründung in Vorgehensentscheidung 1 inkl. Korrektur der falschen Tatsachenbehauptung. Zusätzlich dokumentiert: Smart-Modus in der Testinstallation derzeit deaktiviert — entschärft die Akutlage, ändert aber nichts an der Ordnung. |
| **K2** (kein Backfill-Horizont) | Nutzerentscheidung als verbindlicher Cutoff in **Schritt 2** verankert: Start-Watermark je Consumer-Art (Token-Registrierung/Bereitstellung), niemals `RepositoryLinkedUtc`; Massenanlage-Härtung der Reconciliation (AK2); dokumentierte Entscheidung zu den verwaisten Erprobungsereignissen — bleiben unverarbeitet (AK3); Vorgehensentscheidung 2. |
| **M1** (Deployment/Auto-Update/Migrations-Rollback) | **Schritt 2**, vierter Ergebnisblock + AK6/AK7/AK8/AK10: bedarfsausgelöster Update-Trigger als **zwingender** Schrittbestandteil (MCP-Endpunkt in der Server-App, authentifiziert an bestehende Admin-Auth angebunden, dokumentierte Bedrohungsbetrachtung — kein offener Trigger); direkter Server-Zugang nur als Übergang vor Fertigstellung (Nutzerwortlaut „bis dahin…"), ausschließlich als pending-verification registrierbar; Pre-Release-Kanal-Klärung, Schutz der produktiven klassischen Nutzung, Abwärtskompatibilität/Backup-Restore-Nachweis **vor** produktivem Deployment; Vorgehensentscheidung 7. |
| **M2** (falsche Teildiagnose Ergänzungsprompt) | Diagnose in **Schritt 6** korrigiert (mit Verweis auf plan-review.md 2.1): Zustellung erfolgt bei jedem Sessionstart/-neuaufbau sehr wohl (`ProjectOrchestrationSessionHost.cs:913-918`); der echte Gap ist die Verankerung (Systemprompt/AGENTS.md/Batch-Prompts), der Lösungshebel entsprechend ausgerichtet; Vorgehensentscheidung 5. Die Inventory bleibt als historisches Dokument unkorrigiert. |
| **M3** (Turn-Hänger ohne Timeout) | Expliziter Ergebnisblock und AK3 in **Schritt 4**: Turn-Überwachung mit Timeout und definierter Behandlung; der 19-Minuten-Erprobungsschaden als reproduzierter Testfall; Watchdog erkennt auch turn-blockierte (nicht nur verstorbene) Hosts. |
| **M4** (serverseitige Endverluste + NotApplicable-Loop) | Endverluste (`Failed` nach MaxAttempts + 30-Tage-Löschung): Sichtbarkeits-/Signalisierungsanforderung in **Schritt 2** (AK5). NotApplicable-Endlos-Loop: eigenes Kriterium AK4 in **Schritt 5** mit Richtungsvorgabe und Lifecycle-Detailfreiheit; Vorgehensentscheidung 6. |
| **M5** (Worker-Skill-Brücke unbegründeter Scope) | Entfallen — Nutzerentscheidung: Skill wirkt nur für den Orchestrierer; Schritt 6 entsprechend verschlankt (Brücke nur ins Orchestrierer-Layout); Nicht-Ziel ergänzt. |
| **M6** (Devin-ACP-Kontingenz) | Protokoll-Erstbefund als bereits durch #585 in staging gefixt dokumentiert; verbleibendes Risiko als Kontingenz in Vorgehensentscheidung 8: Plugin-Wechsel wäre bewusste Konfigurationsentscheidung des Nutzers, kein Code-Fallback; Protokoll-Bypass-Beobachtung in externer Verifikation benannt, aber bewusst kein Kriterium (Regelwerk ist Nutzerhoheit). |
| Nebenpunkt: Klassisch/Smart-Koexistenz | Neues AK5 in **Schritt 3**: Nachweis, dass klassischer Push und smarter Pull mit der gewählten Token-Lösung gleichzeitig funktionieren. |
| Nebenpunkt: Webhook-Eingang 4xx-Verlust (Secret/Signatur) | Als konkretes Sichtbarkeitskriterium in **Schritt 2** AK5 aufgenommen (je Anbindung gezählte/angezeigte Signatur-Fehlschläge in der Server-Administration, Eingangspfad unverändert; bewusst kein eigener Schritt). |
| Nebenpunkt: SignalR-Lograuschen | Bleibt Nicht-Ziel; als benanntes Nebenrisiko der Nachweisführung in **Schritt 9** dokumentiert (Kompensation durch gezielte Signalfilterung). |
| Nebenpunkt: Schritt-Batching klein/zusammenlegen? | Ursachenanalyse als bereits weitgehend durch die Bestandsaufnahme beantwortet vermerkt (verfügbarkeitsgetriebene Batchbildung, Batch der Größe 1); Schritt entsprechend verschlankt (3 statt 4 Kriterien). Zusammenlegung erwogen und verworfen — Begründung in Vorgehensentscheidung 9 (eigenständig testbare Zustell-Verhaltensänderung, inhaltlich unabhängig vom Prompt-Vertrag, sauber rückführbar). |

---

## Offene Punkte

**Stand 2026-12-25: alle bislang bekannten Klärungsfragen planerisch behandelt.** Die Entscheidungen der ursprünglichen Klärungsrunden bleiben dokumentiert; die drei offenen Punkte der Ergänzungsanforderung vom 2026-12-25 sind unten unter den Nummern 16–18 entschieden bzw. als verbindlicher Planvermerk eingearbeitet. Verbleibende externe Nutzerbeiträge sind keine ungeklärten Anforderungsfragen, sondern vereinbarte Verifikations-/Abnahmeschritte (insbesondere Schritt 18).

**Klärungsrunde 2026-12-20:**

1. **„Zusammengefasst gemeldet" (FA-5):** ausschließlich Orchestrierer-Batching; keine Anwendersicht in der UI. Umsetzung in Schritt 7.
2. **`scm.prompt.append.*`:** „nur kennzeichnen" — keine Migration, ehrliche UI-Kennzeichnung „nur klassischer Modus". Umsetzung in Schritt 6.
3. **Aufbereitung klassisch vs. smart:** Im smarten Pfad orchestrierte Aufgabe nach dem Regelwerk des Nutzers; keine fest verdrahtete Aufbereitungslogik; klassischer Pfad unverändert.
4. **Skill-Mechanismus:** Nutzer erstellt den Skill selbst im Benutzerverzeichnis; kein appseitiges Skill-Authoring; die Anwendung sichert Ergänzungsprompt-Wirksamkeit und Orchestrierer-Skill-Entdeckbarkeit. Umsetzung in Schritt 6.
5. **Projektzuordnung „richtig":** Kriterium bleibt die bestehende Repository-Identität; ergänzt anwenderseitige Sichtbarkeit. Umsetzung in Schritt 5.
6. **Beispielaufgabe/„Pre-Release":** Repository „Sample-Calculator"; staging-Branch und minimaler Pre-Release-Workflow einzurichten; Test-Issues erlaubt. Umsetzung in Schritt 9.
7. **„Zuverlässig":** Keine quantitativen Latenzgarantien; kein lautloser Verlust + jede dauerhafte Unterbrechung heilt automatisch oder meldet konkret und handlungsleitend.
8. **FA-7 per-Projekt-Schalter:** Projekte einzeln aktivier-/deaktivierbar; deaktivierte werden nicht verarbeitet. Umsetzung in Schritt 1. **Ergänzende Projektleiter-Festlegung auf Planebene (2026-12-21, nutzerentscheidungskonform):** Bestands- und Neuprojekte starten mit deaktiviertem Schalter; die Aktivierung ist bewusster Opt-in des Anwenders je Projekt — sicherer Default, von dem die K1-Schutzarchitektur abhängt und der der Nutzerintention („so dass bei den Tests nur dieses Repo verarbeitet wird") entspricht.

**Klärungsrunde 2026-12-20/21 (nach dem Kreuzverhör):**

9. **Server-Deployment/Update-Trigger:** Auto-Update aus Pre-Releases gewünscht, aber ohne nächtliches Warten — ein bedarfsausgelöster Update-Trigger wird geschaffen; Zielbild ein kleiner MCP-Endpunkt in der Server-App, übergangsweise direkter Server-Zugang des Projektagenten (Nutzerwortlaut: „vermutlich müsstest du das update installieren. falls nicht vorhanden, richte einen kleinen mcp-server in der app ein, mit dem das update ausgelöst werden kann, bis dahin hast du zugriff auf den server"). Umsetzung in Schritt 2.
10. **Backfill-Horizont:** Nur Ereignisse ab Bereitstellung — konkret nach Smart-Token-Registrierung bzw. Bereitstellung des neuen Serverstands; historische Ereignisse werden nicht orchestriert; die verwaisten Erprobungsereignisse bleiben unverarbeitet (Erprobung manuell abgeschlossen). Verbindlicher Cutoff in Schritt 2 inkl. Reconciliation-Härtung (Start-Watermark statt `RepositoryLinkedUtc`).
11. **Skill-Reichweite:** Nur Orchestrierer — keine Worker-Skill-Brücke (Worker erhalten ihre Anweisungen als konkrete `send_prompt`-Aufträge und sehen nie ein Ereignis). Schritt 6 entsprechend verschlankt.
12. **Bestätigter Ist-Zustand:** Die smarte Orchestrierung ist in der Testinstallation aktuell deaktiviert (`scm.processing.mode = 0`) — als Ausgangslage im Plan vermerkt.
13. **FA-8 UI-Redesign (neue Nutzeranforderung 2026-12-20):** „schau mal, dass du die entwickelten uis von stitch nochmal modern gestalten lässt und mit einfacher ux. entscheide selbst, wann dieses design entsprechend umzusetzen ist" — präzisiert: „ich dachte eher daran, dass dies ein neuer projektschritt ist". Randbedingung: Der Entwurf darf nur Features/Daten enthalten, die existieren oder im Plan vorgesehen sind — keine erfundenen Extras. Umsetzung in Schritt 10. **Projektleiter-Festlegung zur Positionierung (2026-12-21, bereits entschieden):** Schritt 10 steht nach dem End-to-End-Nachweis (Schritt 9) — Begründung in den Vorgehensentscheidungen (Reihenfolge-Logik): alle UI-relevanten Elemente erst nach den funktionalen Schritten final vorhanden; die Nachweisführung inkl. FlaUI-E2E-Tests läuft nicht auf einem sich bewegenden UI-Ziel; UI/UX zweitrangig gegenüber Funktionszuverlässigkeit. Zusätzlich festgelegt: Die Nutzerabnahme des Stitch-Entwurfs ist ein expliziter Gate-Punkt vor der Umsetzung.
14. **FA-9 Skill-Erstellung im Nutzerinterview (neue Nutzeranforderung 2026-12-20):** „und am ende brauchen wir noch die erstellung eines skills. in dem projektschritt wirst du mit mir ein interview führen müssen, um zu ermitteln, was der skill enthalten soll." — Die Inhaltsermittlung erfolgt zwingend im Interview mit dem Nutzer (nicht durch Agenten-Ableitung); der Skill ist Nutzerhoheit. Diese Entscheidung präzisiert Entscheidung 4: Die Skill-*Datei* wird im Projektschritt auf Basis des interviewten Nutzerinhalts erstellt und im Benutzerverzeichnis abgelegt — „kein appseitiges Skill-Authoring" bezieht sich weiterhin auf die Anwendung (kein Skill-Verwaltungsfeature im Produkt), nicht auf den einmaligen Erstellungsprozess im Projekt. Umsetzung in Schritt 8. **Projektleiter-Festlegung zur Positionierung:** vor dem End-to-End-Nachweis, weil der produktive Ablauf den Skill über den Ergänzungsprompt referenziert; erst nach den Schritten 5–7 ist die Mechanik final bekannt, die das Interview belastbar macht. Der Schritt ist ein Gate-Schritt mit zwingender Nutzerbeteiligung (Interview + Abnahme) — nicht autonom abschließbar.

15. **Folgetest PR-Ablehnung (Nutzerauftrag 2026-12-23):** Sobald ein Issue einmal vollständig automatisiert bis zum Pre-Release durchgelaufen ist, wird ein Fall mit PR-Ablehnung (Review mit Change-Request durch den Anwender) durchgespielt — Nachweis, ob die Kette Review-Feedback korrekt aufnimmt, iteriert und erneut vorlegt. Bewusst zurückgestellt, um den Erstnachweis nicht zu verkomplizieren.

**Ergänzungsanforderung Chat-Orchestrierung 2026-12-25:**

16. **resx-Nacharbeit M1–M4 nach dem Wegfall der Timeline (offener Punkt der Ergänzung 2026-12-25):** Entschieden entsprechend dem Vorschlag der Anforderung: Die resx-Nacharbeit wird nur für die überlebenden Oberflächen fortgeführt (u. a. Menü-/Audit-Aufruf, Status-, Pause-, Prompt-Editor-, Chat- und Warteschlangentexte); timeline-spezifische Lokalisierungsarbeit wird eingestellt, weil die Timeline durch Schritt 14 ersetzt wird. Umsetzung querschnittlich in den Schritten 14–16.
17. **Zwischenprompt-Zustellung vs. Warteschlange (offener Punkt der Ergänzung 2026-12-25):** **Geklärt.** Die durable FIFO-Warteschlange ist protokollbedingt Pflicht; es gibt keine Direktzustellung aus der UI. Deshalb ist die sichtbare, chatartige Sammlung wartender Prompts oberhalb des Eingabefelds einschließlich Einzel-Löschung verbindlich. Umsetzung in Schritt 15.
18. **Verhältnis zur Mehr-Sessions-Anforderung vom 2026-12-22 (offener Punkt der Ergänzung 2026-12-25):** Als Planvermerk entschieden: Die Chat-UI-Schritte 13–18 werden mehr-session-fest konzipiert (Sessionbezug bleibt erhalten, spätere Zwecksession-Kennzeichnung/Gruppierung wird nicht verbaut), enthalten aber nicht die Mehr-Sessions-Fähigkeit selbst und ändern nicht die heutige `ALREADY_ACTIVE`-Dedupe. Die konkrete spätere Darstellung — eigener Gesprächsstrang je Zweck oder gemeinsamer Strom mit Kennzeichnung — wird erst im späteren Mehr-Sessions-Entwicklungsschritt festgelegt.
