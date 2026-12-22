# Projektplan: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Stand: 2026-12-21, Branch `projekt-ereignisverarbeitung` (überarbeitet nach dem unabhängigen Kreuzverhör `plan-review.md` und den Nutzerentscheidungen vom 2026-12-20/21)
Eingaben: `requirement.md` in der verbindlichen Fassung (FA-1 bis FA-9, DF-1 bis DF-4), `inventory.md` mit Detaildateien, Kontext-Issues #583/#584/#586/#587/#588, `plan-review.md` (codeverifizierte Befunde K1/K2, M1–M6)

---

## Übersicht

**Projekttitel:** Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

**Gesamtziel:** Die Ereignisverarbeitung der Softwareschmiede — vom Eintreffen der Webhook-Ereignisse im Status-Server über deren Zwischenspeicherung und Abruf durch die WPF-Anwendung bis zur automatisierten Aufgabenumsetzung durch die smarte Orchestrierung — funktioniert zuverlässig und ohne lautlosen Verlust. Das Verhalten im Umgang mit Ereignissen ist nicht fest verdrahtet, sondern entsteht aus einem generischen Systemprompt (nur Host-Interaktionsmechanismus) plus dem anwenderseitigen Ergänzungsprompt, der auf einen in seinem Benutzerverzeichnis abgelegten Skill (Erstellung im Nutzerinterview, Schritt 8) verweist. Der End-to-End-Nachweis erfolgt an einer Beispielaufgabe im Repository „Sample-Calculator", die automatisiert umgesetzt wird und in einem Pull Request mit Pre-Release endet. Ein per-Projekt-Schalter sorgt dafür, dass bei den Tests nur dieses Repository verarbeitet wird (FA-7) — er wird als allererster Schritt umgesetzt, damit alle späteren externen Verifikationen kontrolliert ablaufen.

**Betroffene Bereiche:**

- **WPF-Anwendung** (`src/Softwareschmiede`, `src/Softwareschmiede.App`): per-Projekt-Schalter (FA-7), Pull-Dienst, Aktivierungszertifizierung, Fehlerklassifizierung und Anwender-Meldungen (FA-2), Host-Lebenszyklus/Turn-Überwachung, SQLite-Resilienz, Ingestion/Projektzuordnung (FA-3), Plugin-Auflösung (#587), Prompt-System und Skill-Brücke (FA-4), Orchestrierer-Batching (FA-5).
- **Status-Server** (`server/Softwareschmiede.StatusServer`): Webhook-Eingang, Fanout-Nachrüstung mit Backfill-Horizont, Token-/Consumer-Art-Verwaltung (FA-1), Update-/Deployment-Trigger-Infrastruktur, Sichtbarkeit dauerhafter Fehlerzustände.
- **Extern:** produktiver Status-Server (`mstromberg.ddns.net`), GitHub/Sample-Calculator-Repository, produktive Testinstallation des Nutzers (FA-6).

**Nicht-Ziele:** Genereller UI/UX-Umbau der übrigen Anwendung (UI/UX ist vorerst zweitrangig — Ausnahme: der ausdrücklich angeforderte Redesign der Orchestrierungs-Oberflächen als eigener spät positionierter Schritt 10 nach FA-8, sowie die geforderte ehrliche *Kennzeichnung* der Prompt-Anhänge), inhaltliche Vorarbeit für die Neubeginn-Vision #583, **kein appseitiges Skill-Authoring/-Management** (der Skill wird im Nutzerinterview in Schritt 8 erstellt; die Anwendung selbst enthält keine Skill-Verwaltungsfunktion), **keine Worker-Skill-Brücke** (der Skill wirkt ausschließlich für den Orchestrierer — Nutzerentscheidung 2026-12-20/21), keine automatische Plugin-Fallback-Funktion für den Fall instabiler Devin-ACP-Nutzung (bewusste Konfigurationsentscheidung des Nutzers, siehe Vorgehensentscheidung 8). Die SignalR-Reconnect-Flut der Remote-Übersicht bleibt ausgespart, wird aber als Nebenrisiko der Nachweisführung benannt (siehe Schritt 9). Die Befund-Issues #586/#587 werden nur insoweit bearbeitet, als sie den Anforderungen im Weg stehen — das trifft auf ihre Kernmängel vollständig zu.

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
- **Schritt 9 (End-to-End-Nachweis inkl. Sample-Calculator-Vorbereitung) zwingend letzter *funktionaler* Schritt** — er schließt die funktionale Nachweisführung ab; nur noch der UI-Redesign-Schritt 10 folgt danach.
- **Schritt 10 (Redesign der Orchestrierungs-Oberflächen, FA-8) nach Schritt 9 — Projektleiter-Festlegung zur Sequenzierung:** Erst nach Abschluss aller funktionalen Schritte existieren alle UI-relevanten Elemente in finaler Form (per-Projekt-Schalter aus Schritt 1, Fehlersichtbarkeit aus den Schritten 2/3, Zuordnungs-/NotApplicable-Sichtbarkeit aus Schritt 5, Prompt-Vertrag-Konfiguration aus Schritt 6), sodass das Redesign alle Elemente in einem Zug abbildet statt mehrfach nachzuziehen. Zudem läuft die End-to-End-Nachweisführung in Schritt 9 (inkl. der strukturell UI-abhängigen FlaUI-E2E-Tests) dann nicht auf einem sich bewegenden UI-Ziel. Und UI/UX ist laut Nutzer zweitrangig gegenüber der Funktionszuverlässigkeit — die funktionale Kette wird nicht durch den Redesign-Schritt verzögert. Die Abhängigkeit von Schritt 9 ist damit sowohl technisch (alle UI-Elemente final) als auch eine bewusste Sequenzierungsentscheidung.

### 10. Verifikationsstrategie

Lokal verifizierbar: Unit-/Integrationstests (`src/Softwareschmiede.Tests`), server-Tests (`server/Softwareschmiede.StatusServer.Tests`), Testserver `src/Softwareschmiede.AcpTestServer`. Externe Verifikation für: produktiver Status-Server, echte GitHub-Webhooks, Sample-Calculator-Repository, Testinstallation des Nutzers. Frühester externer Verifikationsschritt: Deployment des Serverstands aus Schritt 2 mit Fanout-Nachrüstungs-Probe — jetzt mit abgesichertem Deployment-Pfad (Vorgehensentscheidung 7) und bereits existierendem Schalter (Schritt 1), der die Verarbeitung auf das kontrollierte Testziel begrenzt bzw. vollständig sperrt.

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
| 10 | Modernisierter Redesign der Orchestrierungs-Oberflächen (Google Stitch) | 9 (transitiv alle) | WPF-App (Views, Themes, Ressourcen), Google-Stitch-Entwurf |

Abhängigkeitskette: **1 → 2 → 3 → {4, 5} → 6 → 7 → 8 → 9 → 10** (4 und 5 parallel zueinander, beide nach 3).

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

**Stand 2026-12-21: alle geklärt.** Keine unbehandelten Fragen mehr. Dokumentation der getroffenen Entscheidungen:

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

---

## Planergänzung 2026-12-22: Schritt 9b — GitHub-Schreibwerkzeuge im MCP-Vertrag

Aus dem ersten realen End-to-End-Lauf (dokumentiert in `docs/features/projekt-ereignisverarbeitung-schritt-9-end-to-end/teil-b-zwischenstand-1.md`) erwiesen: Die MCP-Vertragsfläche des Orchestrierers enthält ausschließlich host-interne Werkzeuge; die im Skill (Schritt 8) verbindlich vereinbarten Verhaltensregeln Aufbereitung per Kommentar/Body-Edit, Selbstzuweisung, Reaktions-Icons, Kommentardisziplin und Eskalation per Kommentar sind ohne GitHub-Schreibzugriff physikalisch nicht ausführbar. Nutzerentscheidung: Erweiterung des MCP-Vertrags um auditierte, bestätigungsgeschützte, projektgebundene GitHub-Schreibwerkzeuge (Kommentar, Reaktion, Issue-Body-Edit, Zuweisung) als softwarewerkstatt-Account — kein Shell-/gh-Zugriff für den Orchestrierer (Sandbox-Design bleibt). Der Schritt ist Voraussetzung für den vollständigen AK3-Nachweis von Schritt 9 (die drei Event-Behandlungsweisen inkl. Aufbereitung) und wird daher vor dem Abschluss von Schritt 9 bearbeitet. Zusätzlich zu klären: die Tabellendatei-Anforderung des Skills kollidiert mit dem Host-Vertrag (keine Dateiaktionen) — Ausgestaltung im Schritt (z. B. verwaltete Statusdatei im Session-Workspace oder Skill-Anpassung im Nutzerinterview-Nachtrag). Nebenbefund mitnehmen: `list_project_events` bettet RawPayload trotz includeRawPayload=false ein (Orchestrierer musste sich mit afterSequence behelfen).
