# Projektplan: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Stand: 2026-12-21, Branch `projekt-ereignisverarbeitung` (aktualisiert nach der Klärungsrunde mit dem Nutzer vom 2026-12-20)
Eingaben: `requirement.md` in der verbindlichen Fassung (FA-1 bis FA-7, DF-1 bis DF-4, Klarstellungen vom 2026-12-20), `inventory.md` mit Detaildateien, Kontext-Issues #583/#584/#586/#587/#588

---

## Übersicht

**Projekttitel:** Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

**Gesamtziel:** Die Ereignisverarbeitung der Softwareschmiede — vom Eintreffen der Webhook-Ereignisse im Status-Server über deren Zwischenspeicherung und Abruf durch die WPF-Anwendung bis zur automatisierten Aufgabenumsetzung durch die smarte Orchestrierung — funktioniert zuverlässig und ohne lautlosen Verlust. Das Verhalten im Umgang mit Ereignissen ist nicht fest verdrahtet, sondern entsteht aus einem generischen Systemprompt (nur Host-Interaktionsmechanismus) plus dem anwenderseitigen Ergänzungsprompt, der auf einen vom Nutzer selbst in seinem Benutzerverzeichnis erstellten Skill verweist. Der End-to-End-Nachweis erfolgt an einer Beispielaufgabe im Repository „Sample-Calculator", die automatisiert umgesetzt wird und in einem Pull Request mit Pre-Release endet. Ein per-Projekt-Schalter sorgt dafür, dass bei den Tests nur dieses Repository verarbeitet wird (FA-7).

**Betroffene Bereiche:**

- **Status-Server** (`server/Softwareschmiede.StatusServer`): Webhook-Eingang, Fanout, Zwischenspeicherung, Token-/Consumer-Art-Verwaltung (FA-1).
- **WPF-Anwendung** (`src/Softwareschmiede`, `src/Softwareschmiede.App`): Pull-Dienst, Aktivierungszertifizierung, Fehlerklassifizierung und Anwender-Meldungen (FA-2).
- **Orchestrierung** (`src/Softwareschmiede`): Host-Lebenszyklus/Wiederbelebung, SQLite-Resilienz, Projektzuordnung inkl. per-Projekt-Schalter (FA-3, FA-7), Plugin-Auflösung für orchestrierte Starts (Issue #587).
- **Prompt-System / Skills** (`src/Softwareschmiede`): generischer Systemprompt, Wirksamkeit des anwenderseitigen Ergänzungsprompts im smarten Pfad, Skill-Entdeckbarkeit in den Agenten-Sessions, Kennzeichnung der `scm.prompt.append.*`-Einstellungen (FA-4).
- **Orchestrierer-Batching** (FA-5) und **End-to-End-Nachweis inkl. Sample-Calculator-Vorbereitung** (FA-6).

**Nicht-Ziele:** UI/UX-Überarbeitung der neuen Funktionalitäten (vorerst zweitrangig laut Nutzer — die geforderte ehrliche *Kennzeichnung* der Prompt-Anhänge ist davon unberührt, da sie ausdrücklich angefordert wurde), inhaltliche Vorarbeit für die Neubeginn-Vision #583, **kein appseitiges Skill-Authoring/-Management** (der Skill wird vom Nutzer selbst erstellt). Die Befund-Issues #586/#587 werden nur insoweit bearbeitet, als sie den Anforderungen im Weg stehen — das trifft auf ihre Kernmängel vollständig zu; reine Begleitbefunde ohne Anforderungsbezug (z. B. SignalR-Reconnect-Flut der Remote-Übersicht) bleiben ausgespart.

---

## Grobe Vorgehensentscheidungen

### 1. Auf den vorhandenen Bausteinen aufbauen, nicht neu erfinden

Die Bestandsaufnahme zeigt: Durable Ingestion vor Quittierung (`GitHubWebhookIngestionService.cs:70-177`), das Lease-Protokoll mit Retry-Staffel (`ScmWorkOrderEndpoints.cs`, `ScmWorkOrderStore.cs`), das clientseitige Batching mit Dedupe und App-Neustart-Festigkeit (`ProjectOrchestrationEventStore`, `OrchestrationPromptComposer.BuildBatchPrompt`) sowie die saubere Projektzuordnung mit Konfliktdiagnose (`SmartOrchestrationIngestionService.cs:83-146`) sind tragfähige Fundamente. Die Schritte 1–4 schließen gezielt die dokumentierten Lücken dieser Bausteine statt die Pipeline neu zu bauen. Ebenso wird die bereits existierende Ergänzungsprompt-Mechanik (globaler Orchestrierungs-Prompt in `OrchestrationPrompts`, projektbezogener in `Project.OrchestrationPrompt`) nicht ersetzt, sondern im smarten Pfad endlich wirksam gemacht.

### 2. „Zuverlässig" operationalisieren als: kein lautloser Verlust, jede dauerhafte Unterbrechung erzeugt eine verwertbare Anwender-Meldung

Der Kernschaden der Erprobung war nicht der einzelne Defekt, sondern dass die Orchestrierung bei „erfolgreicher Aktivierung" funktional tot war, ohne dass der Anwender davon oder von der Ursache erfuhr. Deshalb gilt projektweit: Jede dauerhafte Unterbrechung der Kette (abgelehnter Pull, verwaiste Ereignisse, toter Orchestrierungs-Host, nicht auflösbares Plugin) erzeugt entweder eine automatische Heilung oder eine konkrete, handlungsleitende Meldung an den Anwender. Quantitative Latenzgarantien werden nicht gefordert (Klärungsrunde 2026-12-20). „Lautlos weitermachen" ist in keinem Schritt ein akzeptables Ergebnis — das gilt auch für Konfiguration (daher die ehrliche Kennzeichnung der `scm.prompt.append.*`-Anhänge).

### 3. Designfestlegung DF als verbindlicher Treiber des Prompt/Skill-Schritts — mit nutzerseitigem Skill

Systemprompts werden generisch: Sie beschreiben ausschließlich den Host-Interaktionsmechanismus (MCP-Werkzeuge, Nichtinteraktivität, Injection-Schutz); die heute in `OrchestrationPromptComposer.BuildSystemPrompt` enthaltene Verhaltenspolitik entfällt. Das gesamte Ereignisverhalten kommt aus dem vom Anwender eingerichteten Ergänzungsprompt (die existierende Mechanik in den Einstellungen), der auf einen Skill verweist, **den der Nutzer selbst in seinem Benutzerverzeichnis erstellt** (Klarstellung 2026-12-20). Die Anwendung baut ausdrücklich **kein** eigenes Skill-Authoring auf; ihre Aufgabe ist ausschließlich sicherzustellen, dass (a) der Ergänzungsprompt im smarten Pfad tatsächlich wirkt und (b) die Agenten-Sessions den benutzerverzeichnisbasierten Skill entdecken können — die Bestandsaufnahme zeigt, dass die isolierten Homes (`DevinOrchestrationLayoutFactory`, `CopilotOrchestrationLayoutFactory`) sonst genau das aussperren würden. Aus DF-4 folgt zwingend: **Ein leeres/fehlendes Anwender-Regelwerk ist ein blockierender Aktivierungszustand** — die Aktivierung der smarten Orchestrierung wird verweigert (bzw. meldet einen behebbaren Befund), solange kein Ergänzungsprompt eingerichtet ist, weil das System ohne Regelwerk per Design nicht sinnvoll arbeiten kann.

### 4. Die Befund-Issues #586/#587 sind Anforderungsinput der entsprechenden Schritte, keine Parallelspuren

- **#586** zerfällt in einen serverseitigen Teil (Fanout-Verwaising, stiller Classic-Fallback in der Token-Verwaltung — `GitHubWebhookIngestionService.cs:103-110`, `AdminEndpoints.cs:220-227`) und einen clientseitigen Teil (Zertifizierungslücke, irreführende Fehlermeldung, fehlende Fehlerklassifizierung im Pull). Der serverseitige Teil ist Anforderungsinput von Schritt 1, der clientseitige von Schritt 2. Die im Issue offenen Fragen (Token-Doppelnutzung, Koexistenz, Provisionierung) werden in Schritt 2 entschieden.
- **#587** (aktivierungs- und projektblinde Plugin-Auflösung im orchestrierten Startpfad, `PluginSelectionService.cs:410`/`GetAiFallbackSortKey`) ist Anforderungsinput von Schritt 4: Eine „richtige" Umsetzung der Ereignisse (FA-3) setzt voraus, dass die Aufgabe mit dem konfigurierten, aktivierten Plugin ausgeführt wird.

### 5. FA-7 (per-Projekt-Schalter) wird in Schritt 4 integriert — Begründung

Der per-Projekt-Schalter ist fachlich ein Verarbeitungsausschluss auf Projektebene: Er entscheidet an derselben Stelle der Ingestion/Verarbeitung, an der heute bereits über Zuständigkeit (`NotApplicable`), Konflikt (`Failed`) und Projektzuordnung befunden wird (`SmartOrchestrationIngestionService`). Er gehört damit in denselben Auslieferungszusammenhang wie die korrekte Projektzuordnung und die deterministische Ausführung (Schritt 4) — nicht in die Pull-/Aktivierungs-Themen der Schritte 1/2, die projektunabhängig sind. Die Platzierung in Schritt 4 reicht zeitlich aus, weil alle Schritte, die kontrollierte Tests brauchen (5, 6, 7), ohnehin nach Schritt 4 liegen — die Abhängigkeitskette ändert sich nicht. Ein separater früherer Schritt wäre künstlich klein und ohne die Zuordnungslogik nicht testbar.

### 6. Reihenfolge-Logik

Die gewählte Ordnung folgt der Pipeline-Logik — erst Zuverlässigkeit (FA-1/FA-2/FA-3/FA-7), dann der Prompt/Skill-Vertrag (FA-4), dann das Orchestrierer-Batching (FA-5), dann der End-to-End-Nachweis (FA-6):

- **Schritt 1 vor Schritt 2:** Der clientseitige Probe-Abruf und die ehrliche Aktivierung (FA-2) können ihre Aussage („Pull funktioniert End-to-End") nur dann verlässlich treffen, wenn die serverseitige Consumer-Art-Semantik und die Fanout-Nachrüstung stehen. Zudem ist der Server das einzige verteilte, extern zu deployende Glied der Kette — er wird zuerst stabilisiert, damit alle späteren externen Verifikationen auf dem finalen Serverstand laufen.
- **Schritt 3 (Verarbeitungskontinuität) und Schritt 4 (korrekte Ausführung inkl. Projektschalter) nach Schritt 2:** Beides betrifft die clientseitige Verarbeitung nach dem Abruf; sie bauen auf einer funktionierenden, ehrlich gemeldeten Abrufkette auf. Sie sind voneinander weitgehend unabhängig, werden aber in dieser Reihenfolge geplant, weil ein toter Host (Schritt 3) jede Korrektheit der Ausführung (Schritt 4) wirkungslos macht.
- **Schritt 5 (Prompt/Skill-Vertrag) erst nach der Pipeline-Stabilisierung:** Der Vertrag kann in der Praxis nur dann validiert werden, wenn Ereignisse tatsächlich und zuverlässig beim Orchestrierer ankommen. Umgekehrt hängt kein Pipeline-Schritt vom Prompt-Vertrag ab.
- **Schritt 6 (Orchestrierer-Batching) nach Schritt 5:** Ob das Batching in der Praxis funktioniert, zeigt sich erst mit dem finalen Prompt-Vertrag (Batch-Prompts müssen das Regelwerk wirksam tragen).
- **Schritt 7 (End-to-End-Nachweis inkl. Sample-Calculator-Vorbereitung) zwingend letzter Schritt:** Er weist die gesamte Kette nach und setzt alle vorherigen Schritte voraus; der per-Projekt-Schalter aus Schritt 4 begrenzt dabei die Verarbeitung auf das Sample-Calculator-Repository.

### 7. Verifikationsstrategie

Alles, was lokal prüfbar ist (Unit-/Integrationstests in `src/Softwareschmiede.Tests`, server-Tests in `server/Softwareschmiede.StatusServer.Tests`, Testserver `src/Softwareschmiede.AcpTestServer`), wird lokal verifiziert. Externe Verifikation ist nötig für: den produktiven Status-Server (`mstromberg.ddns.net`), echte GitHub-Webhooks, das Sample-Calculator-Repository und die produktive Testinstallation des Nutzers. Der frühestmögliche konkrete externe Verifikationsschritt ist das **Deployment des Serverstands aus Schritt 1 auf dem produktiven Server mit einer Fanout-Nachrüstungs-Probe** (siehe Schritt 1); die Schritte 2–4 sehen jeweils eine externe Verifikation gegen diesen aktualisierten Server vor, sobald sie gemergt sind.

---

## Entwicklungsschritte

### Schritt 1: Serverseitige Ereignisbereitstellung ohne lautlosen Verlust

**Fachliche Beschreibung:**
Der Status-Server verliert kein eingegangenes Ereignis mehr lautlos für eine Consumer-Art. Heute verwaisen Ereignisse, die eintreffen, bevor ein Token der Consumer-Art `SmartOrchestration` existiert, dauerhaft und ohne jede Meldung (Fanout nur zum Ereigniszeitpunkt, `GitHubWebhookIngestionService.cs:103-110`; auch die Reconciliation kann es wegen des fortschreitenden Scanfensters nicht heilen, `GitHubWorkOrderReconciliationService.cs:71-73`). Am Ende dieses Schritts gilt: Ereignisse, die vor der erstmaligen Registrierung eines Smart-Tokens eingegangen sind, werden bei dieser Registrierung (bzw. spätestens beim nächsten Reconciliation-Lauf) nachträglich in den Smart-Stream eingestellt und sind damit abholbar — die Zwischenspeicherung verliert nichts, was für eine später aktivierte Verarbeitungsart relevant ist. Zusätzlich wird die Fail-Closed-Falle der Token-Verwaltung entschärft: Eine fehlende oder ungültige Consumer-Art-Angabe in der Server-Administration fällt nicht mehr still auf `Classic` zurück (`AdminEndpoints.cs:220-227`), sondern ist eine ausdrückliche, für den Administrator sichtbare Entscheidung; die Consumer-Art eines Tokens ist entweder nachträglich änderbar oder die Neuanlage mit korrekter Art ist geführt und eindeutig. Damit sind die serverseitigen Mängel des Befund-Issues #586 behoben. Die bestehenden Stärken — durable Annahme vor Quittierung, Lease-Protokoll, Dedupe — bleiben unverändert erhalten.

**Akzeptanzkriterien:**

1. Ein vor der ersten Smart-Token-Registrierung eingegangenes, unterstütztes Ereignis ist nach der Registrierung im Smart-Stream als Arbeitsauftrag vorhanden und über `GET /pending` abholbar. — Verifikation: `[lokal verifizierbar]` (Server-Tests, `server/Softwareschmiede.StatusServer.Tests`)
2. Die Reconciliation stellt verpasste Ereignisse auch für Consumer-Arten nach, die zum ursprünglichen Ereigniszeitpunkt nicht existierten (kein permanentes Verwaisen mehr hinter dem Scanfenster). — Verifikation: `[lokal verifizierbar]` (Server-Tests)
3. Die Token-Anlage in der Server-Administration erzwingt eine ausdrückliche, sichtbare Wahl der Consumer-Art; keine stille Classic-Annahme mehr. — Verifikation: `[lokal verifizierbar]` (Server-Tests der Admin-Endpunkte/Seiten)
4. Für Bestands-Tokens ist der Umgang entschieden und umgesetzt (Änderbarkeit der Consumer-Art oder geführte Neuanlage); die gewählte Lösung ist dokumentiert. — Verifikation: `[lokal verifizierbar]`
5. Bestehende Server-Tests (Ingestion, Lease, Consumer-Trennung, Fail-Closed) laufen unverändert grün — kein Rückschritt bei den erhaltenen Bausteinen. — Verifikation: `[lokal verifizierbar]`
6. **Frühe externe Verifikation:** Der Serverstand wird auf dem produktiven Status-Server (`mstromberg.ddns.net`) bereitgestellt und dort mit einer realen Fanout-Nachrüstungs-Probe geprüft (Smart-Token anlegen, zuvor eingegangenes Ereignis erscheint im Smart-Stream). — Verifikation: `[externe Verifikation — Deployment-Zugang zum produktiven Status-Server und Berechtigung zur Token-/Server-Administration]`

**Abhängigkeiten:** keine

**Betroffene fachliche Bereiche:** Status-Server (Webhook-Ingestion, Fanout, Reconciliation, Token-/Consumer-Art-Verwaltung)

---

### Schritt 2: Zuverlässiger Abruf und ehrliche Aktivierung der smarten Orchestrierung

**Fachliche Beschreibung:**
Die WPF-Anwendung ruft die im Status-Server vorliegenden Ereignismeldungen zuverlässig ab — und der Anwender erfährt immer wahrheitsgemäß, ob das funktioniert. Heute behandelt der Pull-Dienst jede serverseitige Ablehnung — auch die permanente fail-closed-Ablehnung wegen falsch registrierter Token-Consumer-Art — als transienten Fehler und wiederholt sie endlos im Minutentakt, mit generischem Statustext und ohne Handlungsanleitung (`ScmSmartWorkOrderPullService.cs:234-235`, `IsTransientCommunicationError`). Und die Aktivierung meldet Erfolg, obwohl sie die tatsächliche End-to-End-Abholfähigkeit der Ereignisse nirgends prüft (Zertifizierungslücke, verifiziert in der Bestandsaufnahme). Am Ende dieses Schritts gilt: Die Aktivierung der smarten Orchestrierung schließt einen realen Probe-Abruf der Pending-Schnittstelle ein — schlägt er fehl, schlägt die Aktivierung fehl oder warnt ausdrücklich mit konkretem, behebbarem Befund. Zur Laufzeit unterscheidet die Fehlerbehandlung „Server nicht erreichbar" (transient, weiterhin automatischer Retry) von „dauerhaft abgelehnt" (permanent, z. B. Consumer-Art-Konflikt) und meldet Letzteres dem Anwender mit konkreter Ursache und Handlungsanleitung statt mit Endlosschleife. Die im Issue #586 offenen Fragen werden in diesem Schritt entschieden und umgesetzt: Token-Doppelnutzung (Remote-Status-Push vs. Orchestrierungs-Pull), Koexistenz zweier Tokens, Provisionierung des Smart-Tokens (manuell in der Server-Administration oder automatisiert durch die Anwendung) sowie der Umgang mit bereits aktivierten, funktionslosen Bestandsinstallationen. Damit sind die clientseitigen Mängel des Issues #586 behoben.

**Akzeptanzkriterien:**

1. Die Aktivierungszertifizierung prüft die Abholfähigkeit der Ereignisse End-to-End (Probe-Abruf der Pending-Schnittstelle mit deklarierter Consumer-Art); bei Ablehnung schlägt die Aktivierung fehl oder warnt explizit — niemals „erfolgreich aktiviert" bei funktional totem Pull. — Verifikation: `[lokal verifizierbar]` (Tests gegen lokalen Testserver; Erweiterung der Aktivierungs-/Zertifizierungstests)
2. Der Laufzeitstatus unterscheidet „Server nicht erreichbar" von „Server lehnt dauerhaft ab" und benennt im Ablehnungsfall die konkrete Ursache (z. B. Token falsch registriert) samt Handlungsanleitung für den Anwender. — Verifikation: `[lokal verifizierbar]`
3. Permanente Ablehnungen werden nicht endlos im Minutentakt wiederholt: Es gibt eine erkennbare, eskalierte Behandlung (z. B. Backoff plus dauerhafter, sichtbarer Fehlerzustand), während transiente Fehler weiterhin automatisch wiederholt werden. — Verifikation: `[lokal verifizierbar]`
4. Die Entscheidungen zu Token-Doppelnutzung/Koexistenz/Provisionierung sind getroffen, implementiert und dokumentiert; der gewählte Weg erfordert für den Anwender kein ungeführtes serverseitiges Handeln ohne Anleitung. — Verifikation: `[lokal verifizierbar]`, ggf. ergänzend `[externe Verifikation — Server-Administration auf dem produktiven Server, falls Token provisioniert werden muss]`
5. Für Bestandsinstallationen ist entschieden und umgesetzt, ob eine einmalige Diagnose/Heilungsanleitung angeboten wird. — Verifikation: `[lokal verifizierbar]`
6. **Externe Verifikation:** Aktivierung und Pull gegen den produktiven Status-Server in der Testinstallation des Nutzers — inklusive der Nachstellung des Originalbefunds (Classic-Token) mit nun korrekter, handlungsleitender Fehlermeldung. — Verifikation: `[externe Verifikation — produktive Testinstallation des Nutzers und Zugang zum produktiven Status-Server]`

**Abhängigkeiten:** 1

**Betroffene fachliche Bereiche:** WPF-Anwendung (Pull-Dienst, Laufzeitstatus, Aktivierungszertifizierung), Status-Server-Administration (nur soweit für Token-Provisionierung nötig)

---

### Schritt 3: Verarbeitungskontinuität des Orchestrierungs-Hosts

**Fachliche Beschreibung:**
Abgerufene Ereignisse werden nicht nur durable eingespeist, sondern auch tatsächlich und kontinuierlich verarbeitet — ein abgestürzter oder still verstorbener Orchestrierungs-Host wird automatisch wiederbelebt, statt auf ein zufälliges neues externes Ereignis zu warten. Heute kann eine Ausnahme im nicht abgesicherten Cleanup-/Audit-Teil des Fehlerbehandlungsblocks die gesamte Host-Schleife beenden, ohne dass der angekündigte „kontrollierte Neustart" je erfolgt; der Fehler ist nirgends sichtbar, und es gibt keinen periodischen Watchdog (`ProjectOrchestrationSessionHost.RunAsync`, catch/finally; `ProjectOrchestrationHostRegistry.EnsureHost` ohne Continuation). Verstärkt wird das durch die produktive SQLite-Konfiguration ohne Lock-Resilienz (`App.xaml.cs:295`: kein `busy_timeout`, kein WAL, kein Retry), die `database is locked`-Fehler erst wahrscheinlich macht. Am Ende dieses Schritts gilt: Die SQLite-Persistenz ist gegen Schreibkonkurrenz abgehärtet; die Fehlerbehandlung des Hosts ist so abgesichert, dass auch Fehler im Fehlerbehandlungspfad selbst den Host nicht lautlos töten; und ein periodischer Watchdog/Rescan erkennt verstorbene Hosts sowie liegengebliebene durable Arbeit und stößt die Verarbeitung wieder an — ohne dass ein neues externes Ereignis nötig ist. Bleibt die Wiederbelebung dauerhaft erfolglos, wird der Anwender mit verwertbarer Meldung informiert (Projektregel „kein lautloser Verlust").

**Akzeptanzkriterien:**

1. Die produktive SQLite-Konfiguration der Anwendung ist gegen Locking abgehärtet (Busy-Timeout/WAL/Retry oder gleichwertig); wiederholte endogene `database is locked`-Fehler treten in den Tests nicht mehr auf. — Verifikation: `[lokal verifizierbar]`
2. Fehler innerhalb des Fehlerbehandlungs-/Cleanup-Pfads des Orchestrierungs-Hosts beenden die Host-Schleife nicht lautlos; der angekündigte kontrollierte Neustart erfolgt tatsächlich oder es entsteht ein sichtbarer, eskalierter Fehlerzustand. — Verifikation: `[lokal verifizierbar]` (neuer Test für den bisher ungetesteten Catch-Block-Escape)
3. Ein periodischer Watchdog/Rescan belebt verstorbene Hosts und stößt liegengebliebene durable Arbeit (Pending/Delivered/Processing) ohne externes Ereignis wieder an. — Verifikation: `[lokal verifizierbar]`
4. Nach simuliertem Host-Absturz wird ein bereits eingespeistes Ereignis ohne jedes neue externe Ereignis innerhalb einer für den Anwender nachvollziehbaren Frist verarbeitet; App-Neustart-Verhalten (Restore/Rescan) bleibt unverändert korrekt. — Verifikation: `[lokal verifizierbar]`
5. Dauerhaft erfolglose Wiederbelebung erzeugt eine verwertbare Anwender-Meldung statt Schweigen. — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 2

**Betroffene fachliche Bereiche:** WPF-Anwendung/Orchestrierung (Host-Lebenszyklus, Recovery, SQLite-Persistenz)

---

### Schritt 4: Korrekte Projektzuordnung, per-Projekt-Schalter und deterministische Worker-Ausführung

**Fachliche Beschreibung:**
Ereignismeldungen werden nicht nur technisch dem richtigen Projekt zugeordnet — die Verarbeitung ist projektweise steuerbar und die Ausführung erfolgt mit dem richtigen Werkzeug. Drei zusammengehörende fachliche Ergebnisse:

**Erstens der per-Projekt-Schalter (FA-7, neue Anforderung):** Jedes Projekt/jedes Repository erhält einen Schalter zum Aktivieren/Deaktivieren der smarten Orchestrierung. Deaktivierte Projekte werden nicht verarbeitet: Ihre Ereignisse lösen weder Orchestrierung noch Aufgabenstart aus. Der Schalter ermöglicht kontrollierte Tests — bei der Erprobung und im End-to-End-Nachweis wird ausschließlich das Sample-Calculator-Repository verarbeitet, ohne dass andere Repositories des Nutzers ungewollt Aufgaben starten. Die Behandlung abgelehnter Ereignisse folgt der Projektregel „kein lautloser Verlust": Sie werden nicht als verarbeitbar vorgetäuscht, sondern für den Anwender nachvollziehbar als nicht verarbeitet ausgewiesen (die transportseitige Behandlung — z. B. policy-konforme Verwerfung mit erkennbarem Vermerk statt Endlos-Retry — ist Implementierungsdetail des Lifecycles). Für Bestandsprojekte ist der sinnvolle Ausgangszustand zu entscheiden und zu dokumentieren (Vorschlag: deaktiviert als sicherer Default bei der Einführung, damit keine ungewollte Verarbeitung einsetzt — Entscheidung im Lifecycle).

**Zweitens die Plugin-Auflösung (Issue #587):** Orchestriert gestartete Aufgaben wählen das Entwicklungs-Plugin heute aktivierungs- und projektblind — ein deaktiviertes Copilot-Plugin kann gewinnen, obwohl für das Projekt Devin als Standard konfiguriert ist (`GetAiFallbackSortKey`, `PluginSelectionService.cs:410`); der korrekte Resolver `ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync` existiert, wird aber nur im klassischen Pfad genutzt. Am Ende gilt die in #587 geforderte fail-closed-Kette (Aufgaben-Plugin → Projekt-Default → globaler Default → konfigurierte Standard-CLI, jede Stufe nur wenn installiert und aktiviert) für alle orchestrierten Startwerkzeuge, strict und ohne stille Ersatzwahl; findet sich kein ausführbares Plugin, entsteht ein klar diagnostizierbarer Konfigurationsfehler statt einer Maskierung als `ALREADY_ACTIVE`.

**Drittens die End-to-End-Erfahrung der Projektzuordnung:** Die technische Zuordnung ist bereits sauber implementiert (kanonischer Alias-Vergleich, Konfliktdiagnose) — das Kriterium bleibt die bestehende Repository-Identität (Klärungsrunde 2026-12-20). Was fehlt, ist die anwenderseitige Sichtbarkeit: Ereignisse, für die kein passendes Projekt existiert oder deren Zuordnung scheitert, dürfen nicht lautlos aus dem Blick verschwinden, sondern müssen für den Anwender nachvollziehbar sein.

**Akzeptanzkriterien:**

1. Die smarte Orchestrierung ist pro Projekt einzeln aktivier- und deaktivierbar; bei deaktiviertem Projekt wird kein Ereignis orchestriert und keine Aufgabe gestartet — nachvollziehbar ausgewiesen statt lautlos verworfen. — Verifikation: `[lokal verifizierbar]`
2. Der Ausgangszustand des Schalters für Bestandsprojekte ist entschieden, umgesetzt und dokumentiert; der Wechsel des Schalters wirkt ohne App-Neustart auf die Verarbeitung. — Verifikation: `[lokal verifizierbar]`
3. Eine orchestriert gestartete Aufgabe verwendet bei konfiguriertem Projekt-Default diesen, auch wenn ein anderes Plugin global oder in der Fallback-Sortierung bevorzugt wäre; ein deaktiviertes Plugin wird in keinem orchestrierten Startpfad ausgewählt. — Verifikation: `[lokal verifizierbar]` (Tests der Prioritätskette gemäß #587)
4. Alle orchestrierten Startwerkzeuge (`start_issue_task`, `start_pull_request_task`, `start_security_issue_task`, `start_cli`) sowie Erststart und Neustart im vorhandenen Klon zeigen dasselbe aktivierungs- und projektbewusste Verhalten; ignorierte (deaktivierte/nicht installierte) konfigurierte Zuordnungen werden nachvollziehbar benannt. — Verifikation: `[lokal verifizierbar]`
5. Wird kein ausführbares Plugin gefunden, entsteht ein expliziter, von `ALREADY_ACTIVE` unterscheidbarer Plugin-Konfigurationsfehler im MCP-Ergebnis und im Orchestrierungsprotokoll — kein stiller Fallback. — Verifikation: `[lokal verifizierbar]`
6. Ereignisse ohne passendes lokales Projekt bzw. mit gescheiterter Zuordnung sind für den Anwender nachvollziehbar sichtbar (statt nur serverseitig freigegeben/fehlgeschlagen zu sein). — Verifikation: `[lokal verifizierbar]`
7. Mehrfachzuordnung/Konflikt erzeugt weiterhin die bestehende, handlungsleitende Konfliktdiagnose und keinen stillen Verlust (Regressionsschutz des bestehenden Verhaltens). — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 2

**Betroffene fachliche Bereiche:** WPF-Anwendung/Orchestrierung (per-Projekt-Schalter, Ingestion/Projektzuordnung, Plugin-Auflösung, Ausführungs-Gateway, Anwender-Sichtbarkeit)

---

### Schritt 5: Generischer Prompt-Vertrag — wirksamer Ergänzungsprompt, Skill-Entdeckbarkeit, ehrliche Kennzeichnung der Anhänge

**Fachliche Beschreibung:**
Die Anweisungen an Orchestrierung und Worker werden den Designfestlegungen DF-1 bis DF-4 und der Nutzerklarstellung vom 2026-12-20 gemäß umgestellt. **Wichtig:** Der Skill wird vom Nutzer selbst in seinem Benutzerverzeichnis erstellt — die Anwendung baut ausdrücklich **kein** appseitiges Skill-Authoring. Ihre Aufgaben sind drei Sicherstellungen plus eine Reduktion:

**Erstens — generischer Systemprompt (DF-1/DF-2):** Der Orchestrierer-Systemprompt beschreibt am Ende ausschließlich die Interaktion mit der Hostanwendung (MCP-Werkzeuge, Nichtinteraktivität, Umgang mit Unsicherheit, Injection-Schutz); die heute enthaltene Verhaltenspolitik („Du bewertest SCM-Ereignisse… Aufgaben anlegen und starten…" in `OrchestrationPromptComposer.BuildSystemPrompt`) entfällt. Das gesamte Ereignisverhalten stammt aus dem anwenderseitigen Ergänzungsprompt.

**Zweitens — der konfigurierte Ergänzungsprompt wirkt im smarten Pfad tatsächlich:** Die bereits existierende Ergänzungsprompt-Mechanik (globaler Orchestrierungs-Prompt `OrchestrationPrompts`/Key `global`, projektbezogen `Project.OrchestrationPrompt`) ist im smarten Orchestrierungspfad heute faktisch wirkungslos bzw. brüchig: Sie landet nur im Initialprompt (`ProjectOrchestrationSessionHost.cs:916`), nicht im Systemprompt/AGENTS.md-Profil und nicht in den Batch-Prompts; bei Session-Wiederaufnahme und Batching verliert sie ihre Wirkung. Am Ende dieses Schritts ist der Ergänzungsprompt — in dem der Nutzer auf seinen Skill verweist — verlässlich und sessionübergreifend wirksam: beim Sessionstart, bei Wiederaufnahmen/Neuaufbauten und in jeder Batch-Verarbeitung.

**Drittens — Skill-Entdeckbarkeit in den Agenten-Sessions:** Die Bestandsaufnahme zeigt, dass Orchestrierer- und Worker-Sessions in isolierten Homes laufen (`DevinOrchestrationLayoutFactory` schreibt unter `<sessionroot>/home/AppData/Roaming/devin/`, `CopilotOrchestrationLayoutFactory` unter `copilot-home/`) — ein Skill im realen Benutzerverzeichnis des Nutzers ist dort per Isolation unsichtbar. Am Ende dieses Schritts können sowohl Orchestrierer- als auch Worker-Sessions den vom Nutzer in seinem Benutzerverzeichnis abgelegten Skill entdecken und nutzen — ob per Symlink, Kopie oder Referenz in die isolierten Umgebungen, ist eine Detailentscheidung des Lifecycles (Randbedingung: die fail-closed-Namenskollisionsprüfung des `DevinUserToolingInventoryScanner` darf nicht ausgelöst werden; die Lösung muss pluginübergreifend für Devin- und Copilot-Layouts funktionieren). Die Anwendung erzeugt den Skill-Inhalt nicht; sie stellt lediglich die Brücke her und dokumentiert dem Nutzer die erwartete Ablagekonvention (wo im Benutzerverzeichnis der Skill liegen muss, damit die Brücke greift).

**Viertens — Regelwerk als Pflicht (DF-4):** Ein fehlender/leerer Ergänzungsprompt ist ein blockierender Aktivierungszustand — die Aktivierung der smarten Orchestrierung wird verweigert bzw. als unvollständig mit handlungsleitendem Befund gemeldet, solange der Anwender kein Regelwerk eingerichtet hat.

**Fünftens — ehrliche Kennzeichnung der `scm.prompt.append.*`-Anhänge (Nutzerentscheidung „nur kennzeichnen"):** Keine Migration der Inhalte. Die fünf Einstellungen werden in der UI ehrlich als ausschließlich im klassischen Modus wirksam gekennzeichnet, sodass der Anwender im smarten Modus nie wieder stillschweigend wirkungslose Konfiguration pflegt. Der klassische Pfad (`ScmEventOrchestrator`, `ScmIssuePreparationPrompt`, `ScmPromptAppendix`) bleibt für den klassischen Modus funktional unverändert; die Aufbereitung ist im smarten Pfad eine orchestrierte Aufgabe nach dem Regelwerk des Nutzers (der Skill/die Regeln des Nutzers beschreiben sie — nicht die Anwendung).

**Akzeptanzkriterien:**

1. Der Orchestrierer-Systemprompt enthält ausschließlich Host-Interaktionsmechanismus und keine Ereignis-Verhaltensanweisungen mehr; dies ist durch Tests gegen den Prompt-Inhalt abgesichert. — Verifikation: `[lokal verifizierbar]`
2. Der konfigurierte Ergänzungsprompt (global und/oder projektbezogen) wirkt nachweislich im smarten Pfad: bei Sessionstart, bei Session-Wiederaufnahme/-Neuaufbau und in Batch-Prompts — nicht mehr nur im Initialprompt. — Verifikation: `[lokal verifizierbar]` (Prompt-Zusammensetzungstests, analog `OrchestrationPromptComposerTests`)
3. Ein im Benutzerverzeichnis des Nutzers abgelegter Skill ist für Orchestrierer- und Worker-Sessions entdeckbar/nutzbar — über die im Lifecycle gewählte Brücke (Symlink/Kopie/Referenz), für Devin- und Copilot-Layouts gleichermaßen, ohne die Namenskollisions-Fail-closed-Prüfung auszulösen; die erwartete Ablagekonvention ist für den Nutzer dokumentiert. — Verifikation: `[lokal verifizierbar]` (Brücken-Mechanik, Layout-Tests), ergänzend `[externe Verifikation — praktische Entdeckung durch die reale Agenten-CLI mit dem echten Skill des Nutzers in dessen Testinstallation]`
4. Ohne eingerichteten Ergänzungsprompt ist die Aktivierung der smarten Orchestrierung blockiert bzw. meldet einen konkreten, behebbaren Befund — das System versucht nicht, ohne Regelwerk zu arbeiten. — Verifikation: `[lokal verifizierbar]`
5. Die fünf `scm.prompt.append.*`-Einstellungen sind in der UI unmissverständlich als „wirkt nur im klassischen Modus" gekennzeichnet; im smarten Modus entsteht kein stiller Konfigurations-Wirkungsverlust. — Verifikation: `[lokal verifizierbar]`
6. Der klassische Verarbeitungsmodus bleibt funktional unverändert (Regressionsschutz); die Anwendung enthält keine appseitige Skill-Authoring-Funktion. — Verifikation: `[lokal verifizierbar]`
7. In einem lokalen Praxistest mit realem Orchestrierer (Testserver `src/Softwareschmiede.AcpTestServer` bzw. realer CLI) wird ein Ergänzungsprompt mit Skill-Verweis tatsächlich befolgt. — Verifikation: `[lokal verifizierbar]` (soweit mit lokaler CLI machbar), ergänzend `[externe Verifikation — produktive Testinstallation des Nutzers mit seinen realen Plugins/Devin und seinem echten Skill]`

**Abhängigkeiten:** 2, 3, 4

**Betroffene fachliche Bereiche:** Prompt-System, Skill-Entdeckbarkeit in isolierten Session-Layouts, Orchestrierung, Einstellungen/Aktivierung, UI-Kennzeichnung

---

### Schritt 6: Orchestrierer-Batching — alle anstehenden Ereignisse erreichen den Orchestrierer gesammelt

**Fachliche Beschreibung:**
„Zusammengefasst gemeldet" (FA-5) bedeutet nach der Nutzerklarstellung ausschließlich **Orchestrierer-Batching**: Alle anstehenden Ereignisse erreichen den Orchestrierer gesammelt in einer Meldung statt einzeln — eine zusätzliche Anwendersicht in der UI ist ausdrücklich nicht gefordert. Das clientseitige Batching existiert bereits (bis zu 32 Ereignisse/1 MiB sequenzgetreu in einem gemeinsamen, boundary-geschützten Batch-Prompt, `ProjectOrchestrationEventStore.CreateDeliveryBatchAsync`, `OrchestrationPromptComposer.BuildBatchPrompt`) — dieser Schritt ist daher primär ein Prüf- und Vollständigkeits-Schritt, kein Neubau: Erstens ist zu verifizieren, dass das Batching unter realen Bedingungen tatsächlich alle anstehenden Ereignisse gesammelt zustellt (inklusive der Aufarbeitung, warum es in der Erprobung nicht sichtbar funktioniert hat — Kandidaten: ereignisgetaktete Einzelzustellung, weil jedes Ereignis einzeln ingestiert und sofort zugestellt wird, bevor Folgeereignisse eintreffen; Turn-Sequenzierung; unterbrochene Hosts). Zweitens sind die gefundenen Lücken zu schließen — z. B. ein kurzes Sammelfenster oder das Zusammenfassen bereits vorgehaltener Ereignisse, bevor eine neue Zustellung beginnt —, sodass der Orchestrierer Mehrfachereignisse (z. B. Neuanlage + Kommentar + Zuweisung desselben Issues in kurzer Folge) gemeinsam und fachlich zusammenhängend bewerten kann. Dedupe, Sequenztreue und Boundary-Schutz des bestehenden Mechanismus bleiben erhalten.

**Akzeptanzkriterien:**

1. Die Ursachenanalyse aus der Erprobung ist dokumentiert: Warum erreichten mehrere kurz aufeinanderfolgende Ereignisse den Orchestrierer nicht sichtbar gesammelt? — Verifikation: `[lokal verifizierbar]` (Analyse + reproduzierender Test)
2. Treffen mehrere Ereignisse eines Projekts ein, bevor die Zustellung beginnt bzw. während ein Turn läuft, werden sie dem Orchestrierer in einem gemeinsamen Batch-Prompt zugestellt statt in getakteten Einzelprompts. — Verifikation: `[lokal verifizierbar]`
3. Keine Regression des bestehenden Batchings: Dedupe, Sequenztreue, Größenbegrenzung (32 Ereignisse/1 MiB) und Boundary-/Injection-Schutz des Batch-Prompts bleiben nachweislich intakt. — Verifikation: `[lokal verifizierbar]`
4. Die Zusammenfassung erzeugt keinen Ereignisverlust und keine nennenswerte Verzögerung einzelner Ereignisse: Ereignisse, die nicht in einen Batch eingehen, werden einzeln zugestellt; ein etwaiges Sammelfenster ist kurz und begrenzt. — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 5

**Betroffene fachliche Bereiche:** Orchestrierung (Batch-Zustellung, Host-Zustelllogik)

---

### Schritt 7: End-to-End-Nachweis an einer Beispielaufgabe im Sample-Calculator-Repository

**Fachliche Beschreibung:**
Der Gesamtnachweis des Projekts im vom Nutzer benannten Repository **„Sample-Calculator"** (Taschenrechner, neu erstellt). Der Schritt umfasst ausdrücklich zwei Teile:

**Teil A — Vorbereitung des Repositories:** Das Sample-Calculator-Repository wird für den Staging-Workflow mit Pre-Release gerüstet: Ein `staging`-Branch ist einzurichten (fehlt noch), ein minimaler Pre-Release-Workflow ist einzurichten (Merge nach staging erzeugt/befüllt ein Pre-Release — geprägt vom Staging-Workflow des Softwareschmiede-Repositories, aber minimal), und die GitHub-App-Anbindung des Status-Servers ist soweit nötig auf das Repository auszudehnen (Installation/Repository-Zuordnung, damit Webhooks des Repos verarbeitet werden). Test-Issues dürfen nach Belieben erstellt werden (Nutzerklarstellung 2026-12-20). In der Testinstallation wird der per-Projekt-Schalter (Schritt 4) so gesetzt, dass nur dieses Repository verarbeitet wird.

**Teil B — Nachweisführung:** Eine reale Beispielaufgabe wird vollständig automatisiert über die Kette GitHub-Webhook → Status-Server → Zwischenspeicherung → Abruf durch die WPF-Anwendung → Orchestrierungs-Host → Worker-Session umgesetzt: Das Ereignis „Issue-Neuanlage" löst die Aufbereitung aus, die Zuweisung löst die Umsetzung aus, der erstellte Pull Request wird nach Merge in den staging-Branch Bestandteil eines Pre-Releases; die anschließende Beendigung des Issues schließt die Aufgabe in der Anwendung. Alle drei Event-Behandlungsweisen aus FA-4 werden dabei in der Praxis durchlaufen — gesteuert allein durch das Regelwerk des Nutzers (Ergänzungsprompt + sein Skill). Der Nachweis umfasst die Zuverlässigkeitsbeobachtung: kein lautloser Ereignisverlust, korrekte Projektzuordnung, gesammelte Orchestrierer-Meldung bei Mehrfachereignissen, korrektes Worker-Plugin, keine Verarbeitung deaktivierter Projekte.

**Akzeptanzkriterien:**

1. Das Sample-Calculator-Repository verfügt über einen staging-Branch und einen minimalen, funktionierenden Pre-Release-Workflow (Merge nach staging → Pre-Release); die GitHub-App-Anbindung liefert Webhooks des Repos an den Status-Server. — Verifikation: `[externe Verifikation — GitHub-Repository des Nutzers, GitHub-App-/Server-Administration]`
2. Die Beispielaufgabe wurde ohne manuellen Eingriff in die Verarbeitungskette (allein durch Anlage/Zuweisung/Schließung des Issues auf GitHub) vollständig umgesetzt; das Ergebnis ist ein gemergter Pull Request, der Bestandteil eines Pre-Releases ist. — Verifikation: `[externe Verifikation — produktiver Status-Server, echte GitHub-Webhooks, produktive Testinstallation des Nutzers, Sample-Calculator-Repository]`
3. Die drei Event-Behandlungsweisen (Neuanlage ⇒ Aufbereitung, Zuweisung ⇒ Umsetzung mit PR, Beendigung ⇒ Aufgabe schließen) sind im Ablauf jeweils nachweisbar (Logs/Orchestrierungsprotokoll/GitHub-Historie) — gesteuert durch Ergänzungsprompt und Skill des Nutzers, nicht durch fest verdrahtete Anweisungen. — Verifikation: `[externe Verifikation — wie oben]`
4. Während des gesamten Nachweises trat kein lautloser Ereignisverlust und keine unentdeckte Unterbrechung auf; aufgetretene Störungen wurden jeweils mit verwertbarer Meldung behandelt oder automatisch geheilt; deaktivierte Projekte wurden nachweislich nicht verarbeitet. — Verifikation: `[externe Verifikation — wie oben]`
5. Die Aufgabe wurde mit dem projektkonfigurierten, aktivierten Plugin und dem richtigen Projektbezug umgesetzt; bei Mehrfachereignissen erreichten diese den Orchestrierer gesammelt. — Verifikation: `[externe Verifikation — wie oben]`
6. Vor der externen Nachweisführung ist die komplette Kette lokal soweit möglich probehalber durchlaufen (Webhook-Simulation gegen lokalen Server-Testhost, Pull, Orchestrierung mit Testserver/CLI). — Verifikation: `[lokal verifizierbar]`

**Abhängigkeiten:** 5, 6 (implizit auch 1–4, transitiv)

**Betroffene fachliche Bereiche:** alle (gesamte Kette), extern: Sample-Calculator-Repository, produktiver Status-Server, GitHub, Testinstallation

---

## Übersichtstabelle

| # | Titel | Abhängigkeiten | Betroffene Bereiche |
|---|-------|----------------|---------------------|
| 1 | Serverseitige Ereignisbereitstellung ohne lautlosen Verlust | — | Status-Server (Fanout, Reconciliation, Token-Verwaltung) |
| 2 | Zuverlässiger Abruf und ehrliche Aktivierung der smarten Orchestrierung | 1 | WPF-App (Pull, Zertifizierung, Laufzeitstatus), Token-Provisionierung |
| 3 | Verarbeitungskontinuität des Orchestrierungs-Hosts | 2 | Orchestrierung (Host-Lebenszyklus, Recovery, SQLite) |
| 4 | Korrekte Projektzuordnung, per-Projekt-Schalter und deterministische Worker-Ausführung | 2 | Orchestrierung (Projektschalter, Ingestion, Plugin-Auflösung, Sichtbarkeit) |
| 5 | Generischer Prompt-Vertrag — wirksamer Ergänzungsprompt, Skill-Entdeckbarkeit, ehrliche Kennzeichnung | 2, 3, 4 | Prompt-System, Session-Layouts, Aktivierung, UI-Kennzeichnung |
| 6 | Orchestrierer-Batching — gesammelte Zustellung anstehender Ereignisse | 5 | Orchestrierung (Batch-Zustellung) |
| 7 | End-to-End-Nachweis im Sample-Calculator-Repository | 5, 6 (transitiv 1–4) | Gesamte Kette, Sample-Calculator-Repo, externe Systeme |

Abhängigkeitskette: **1 → 2 → {3, 4} → 5 → 6 → 7** (3 und 4 sind parallel zueinander, beide nach 2).

---

## Offene Punkte

**Stand 2026-12-20: alle geklärt.** Die Klärungsrunde mit dem Nutzer ist abgeschlossen; die getroffenen Entscheidungen sind hiermit dokumentiert und oben in den Schritten verankert:

1. **„Zusammengefasst gemeldet" (FA-5) — entschieden 2026-12-20:** Gemeint ist ausschließlich das Orchestrierer-Batching — alle anstehenden Ereignisse erreichen den Orchestrierer gesammelt. Keine zusätzliche Anwendersicht in der UI. Umsetzung in Schritt 6 (reduziert auf Prüfung/Vervollständigung des vorhandenen Batchings inkl. Ursachenanalyse der Erprobung).
2. **`scm.prompt.append.*` — entschieden 2026-12-20 („nur kennzeichnen"):** Keine Migration der Inhalte; die fünf Einstellungen werden in der UI ehrlich als ausschließlich im klassischen Modus wirksam gekennzeichnet. Umsetzung in Schritt 5 (Kriterium 5).
3. **Aufbereitung klassisch vs. smart — entschieden durch DF-3/Systematik, bestätigt in der Klärungsrunde:** Im smarten Pfad ist die Aufbereitung eine orchestrierte Aufgabe nach dem Regelwerk des Nutzers; die Anwendung liefert keine fest verdrahtete Aufbereitungslogik im smarten Pfad. Der klassische Pfad bleibt für den klassischen Modus unverändert. (Der Protokoll-Bypass-Befund aus #584 entfällt im smarten Pfad mit der fest verdrahteten imperativen Vorlage; die Brücke zum Skill muss den verbindlichen Austauschweg nicht unterlaufen.)
4. **Skill-Mechanismus — entschieden 2026-12-20, anders als ursprünglich vorgeschlagen:** Der Nutzer erstellt den Skill selbst in seinem Benutzerverzeichnis; die Anwendung baut **kein** appseitiges Skill-Authoring. Ihre Pflichten: (a) der konfigurierte Ergänzungsprompt (mit dem Skill-Verweis) wird im smarten Pfad tatsächlich wirksam — die existierende Ergänzungsprompt-Mechanik wird nicht ersetzt, sondern wirksam gemacht; (b) Orchestrierer- und Worker-Sessions können den benutzerverzeichnisbasierten Skill entdecken/nutzen — die isolierten Homes dürfen ihn nicht aussperren (Symlink/Kopie/Referenz als Detailentscheidung im Lifecycle). Umsetzung in Schritt 5.
5. **Projektzuordnung „richtig" — entschieden 2026-12-20 (nicht widersprochen):** Kriterium bleibt die bestehende Repository-Identität (kanonischer Alias); ergänzt wird die anwenderseitige Sichtbarkeit nicht zuordenbarer/gescheiterter Zuordnungen. Umsetzung in Schritt 4.
6. **Beispielaufgabe/„Pre-Release" — entschieden 2026-12-20:** Beispiel-Repository ist der neue „Sample-Calculator" (Taschenrechner) des Nutzers; ein staging-Branch fehlt dort noch und ist ebenso einzurichten wie ein minimaler Pre-Release-Workflow (Merge nach staging → Pre-Release); Test-Issues dürfen erstellt werden. Umsetzung in Schritt 7 (Teil A ausdrücklich einschließlich Repo-Vorbereitung und GitHub-App-Anbindung).
7. **„Zuverlässig"/Fehlermeldungen — entschieden 2026-12-20 (nicht widersprochen):** Keine quantitativen Latenzgarantien; operationalisiert als kein lautloser Ereignisverlust + jede dauerhafte Unterbrechung heilt automatisch oder meldet konkret und handlungsleitend; verwertbare Fehlermeldungen sind integraler Teil der Anforderung.
8. **NEU: FA-7 per-Projekt-Schalter — Nutzeranforderung 2026-12-20:** Projekte/Repositories erhalten einen Schalter zum Aktivieren/Deaktivieren der smarten Orchestrierung; deaktivierte Projekte werden nicht verarbeitet. Zugeordnet zu Schritt 4 (Begründung in Abschnitt „Grobe Vorgehensentscheidungen", Punkt 5).
