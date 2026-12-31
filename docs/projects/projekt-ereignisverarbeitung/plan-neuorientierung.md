# Projektplan Neuorientierung: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Stand: 2026-12-26 (nachgeplant nach der unabhängigen Planprüfung `plan-check-neuorientierung.md` — Befunde L1–L10 vollständig eingearbeitet, zweite Prüfrunde N1–N6 nachgearbeitet: pausierende Gatter-Uhr mit Verfügbarkeitsuntergrenze, Kanarien-End-to-end-Sonden, Trunkierungsgrenze des Exportartefakts, Lastquellen-Regel für alle Gatter, K1-Kaskaden-Einordnung, Devin-Kosten als offene Nutzerfrage — und den Nutzerentscheidungen zu Consumer-Trennung, Gatter-Dauer und Dauerlauf-Umgebung vom selben Tag), Branch `projekt-ereignisverarbeitung`
Eingaben: `requirement.md` Abschnitt 11 (Neuorientierung, verbindlich), `inventory/neuorientierung.md` (Übernahme-/Neubau-Atlas), `plan-check-neuorientierung.md` (unabhängige Prüfung), `project-plan.md` (alter Plan — historisches Dokument, Wissensquelle), `steps.md` (Schrittstand 1–20)
Verhältnis zum alten Plan: Dieser Plan **ersetzt** den alten `project-plan.md` als Steuerungsdokument. Der alte Plan bleibt unangetastet als historisches Dokument und Wissensquelle erhalten; seine Schritte 1–17 sind real erbrachte Arbeit und gehen als Übernahmegut in diesen Plan ein.

---

## 1. Ausgangslage und Ziel

Das Projektziel ist unverändert (requirement.md Abschnitt 1): zuverlässige Ereignisverarbeitung von der Status-Anwendung bis zur automatisierten Aufgabenumsetzung, End-to-End-Nachweis am Sample-Calculator. Geändert ist der verbindliche Architektur- und Verfahrensweg (Abschnitt 11):

- Der technische Orchestrierungsablauf wird als **eigenständige kopflose Windows-Anwendung** neu gebaut — kein Bestandteil der WPF-App. Kopflos ist ausschließlich die **Entwicklungsphase**; der Endzustand ist die vollständige UI-Einbettung (Schichten i/j).
- Die Status-Anwendung bleibt auf dem Linux-Server — sie wird nicht neu erfunden. **Präzisierung durch Nutzerentscheidung (2026-12-26):** Sie ist „das alleinige Einfallstor für die Ereignisse" und **darf daher angepasst werden** — kleine additive Erweiterungen sind ausdrücklich erlaubt, konkret die Ergänzung einer eigenen Consumer-Art für die neue Anwendung (siehe V7). Das Nicht-Ziel bleibt in dieser Form bestehen: keine Neuerfindung, kein Umbau der Bestandsfunktion — ausschließlich additive Erweiterungen, die die bestehenden Consumer-Arten und die produktive Nutzung unberührt lassen.
- Funktionstestgrün ist **kein** Gate-Kriterium. Jede Schicht wird erst betreten, wenn die darunterliegende **im realen Betrieb über Kalenderzeit bewiesen** ist (Betriebsgatter).
- Die klassischen Automatismen werden nicht geheilt und nicht gepflegt (#602 bewusst akzeptiert); sie fallen am Ende komplett weg.
- Simulation läuft über **produktive GitHub-Nutzdaten**, abgespielt über eine lokale IIS-Instanz der Status-Anwendung.

Begründende Ausfallsmuster (11.1), denen jede Schicht von Tag eins begegnen muss: stiller Funktionsverlust ohne Meldung (36h-Token-Blackout, #602), unerkannte Turn-Stalls (#603), fail-closed-Neustart-Endlosschleife (#604), Selbst-Hosting-Fragilität.

### Transparente Gesamtdauer-Einordnung (ehrliche Projektannahme, keine Zusage)

**Nutzerentscheidung (2026-12-26, wörtlich):** „Es dauert, so lange es dauert. Wenn wir zwischendrin merken, dass die Gatter zu lang sind, können wir nachjustieren, aber erst mal wie geplant." — Die Gatter-Dauern (72/48 h) sind damit **vorläufige Festlegungen mit ausdrücklicher Nutzer-Kalibrierungsoption**, keine bloßen Agenten-Annahmen mehr.

Ehrliche Summenrechnung, damit die Erwartung transparent ist:

- **Reine Gatter-Kalenderzeit** (bei null Resets, null Implementierungszeit): a 72 h + b 72 h + c 72 h + d 48 h + e 48 h + f 48 h + g 48 h + h 72 h + i 72 h = **456 Stunden ≈ 19 Tage reine Torwartezeit** — diese Zeit existiert im Projekt in jedem Fall, sie ist der Preis des Verfahrens.
- **Realistische Zuschläge:** Implementierung je Schicht (Tage bis Wochen für die Neubau-Schichten d/g und die Integration i), Vorlauf-Schritt 0 (drei Teilwerke), Gate-Vereinbarungen und Endanwender-Abnahme mit Nutzer-Verfügbarkeit auf dem kritischen Pfad, statistisch sichere 1–2 Reset-/Diagnosezyklen bei neun nachweisstehenden Ebenen, echte-Devin-Kalenderzeit in h.
- **Ehrliche Projektion: 2,5–4 Monate** bis zum Projektabschluss in Schicht j. Das ist keine Schönfärberei und keine Ausrede, sondern die Konsequenz des vom Nutzer gewählten Verfahrens „beweisen statt hoffen" — die Alternative der alten Welt (schnell grün, dann tagelang unbemerkt tot) hat die 36-Stunden-Blackouts erzeugt.
- **Mildernder Faktor (absichtlich eingebaut, mit ehrlicher Grenze):** Gatter-Uhren **abgeschlossener** Schichten laufen weiter. Der Produktiv-Lesebetrieb der Schicht a und der Simulations-Dauerbetrieb werden nicht pro Schicht abgerissen, sondern wachsen mit — höhere Schichten erben also bereits angelaufene Betriebszeit der unteren Ebenen statt bei null zu starten, wo der jeweilige Nachweisgegenstand unverändert geblieben ist (siehe Reset-Regel V8). **Ehrliche Grenze dieser Milderung (K1-Kaskade):** Sie gilt nur für unveränderte Ebenen und K3-Pfade. Da jede höhere Ebene auf allen unteren aufbaut, resettet ein einziger K1-Fix in einer unteren Ebene während eines hohen Gatters faktisch die gesamte laufende Kette — die Vererbung rettet dann nichts. Die Patch-Bündelung mildert die Häufigkeit solcher Resets, nicht ihre Schlagweite; die 2,5–4-Monats-Projektion rechnet mit genau dieser Realität.

**Kalibrierungspunkt (verbindlich):** Nach dem **ersten abgeschlossenen Gatter (Schicht a)** wird real gemessen: Wie lange hat der Nachweis tatsächlich gedauert (inkl. Unterbrechungen/Resets)? Wie hoch war der Betreuungsaufwand? Auf dieser Messung entscheidet der Nutzer, ob die 72/48-h-Staffelung beibehalten oder justiert wird — vorher wird nichts verkürzt.

---

## 2. Vorgehensentscheidungen

### V1. Eigener unabhängiger Speicher für die neue Anwendung — mit Portabilitäts-Gebot von Tag eins

Die neue Anwendung nutzt in der Kopflos-Phase einen **eigenen Speicher** und teilt die EF-Datenbank (`softwareschmiede.db`) **nicht** mit der WPF-App. **Transparenz-Kennzeichnung:** Diese Entscheidung ist eine **Vorgehensentscheidung der Haupt-Session** und damit eine faktische Teilantwort auf die offene Frage 11.7.1, die ausdrücklich „nicht selbst beantworten" lautet — sie wurde von der Haupt-Session bewusst so getroffen, hier dokumentiert begründet und **wird dem Nutzer als Teilantwort zur Bestätigung vorgelegt**; die Bestätigung wird im Verifikationsregister dokumentiert. Die endgültige Zusammenführungsfrage (Integration/Migration) bleibt davon unberührt offen und ist Entscheidung der Schicht i.

Begründung: In der Kopflos-Phase ist die WPF-Orchestrierung ohnehin deaktiviert/verwaist — der in der Bestandsaufnahme beschriebene Mitnutzer-Konflikt (UI-Lesepfade, UI-seitiges Prompt-Enqueue, geteilte `WorkItems`/`Projects`) entsteht erst wieder bei der Integration. Bis dahin zählt Unabhängigkeit mehr: eigener Prozess, eigene Datenhoheit, kein Mehrprozess-SQLite-Risiko. Die Kopplung an `Projects`/`GitRepositories`/`WorkItems` wird durch eine eigene, schlanke Projektkonfiguration ersetzt (Repository-Identität, Per-Projekt-Schalter, Plugin-Wahl) — bewusste Redundanz als Integrationsvorbehalt.

**Portabilitäts-Gebot (verbindlich ab der ersten Schicht, Nachplanung L6):** Damit der Aufschub der Zusammenführungsfrage die Schicht-i-Migration nicht teuer bis unmöglich macht, gilt von Anfang an:

1. Der eigene Speicher nutzt **EF-Core mit SQLite** und die **übernommenen Entity-Modelle** der Orchestrierungstabellen (Events, Ledger, Watermarks, Dedupe-Marker, Transkript, UserPrompts, MCP-Tokens/Idempotenz/Confirmations) — keine abweichende Speichertechnik, keine freien Schema-Varianten ohne Grund.
2. **Jedes neue Datenmodell** (z. B. Betriebstagebuch, eigene Projektkonfiguration) dokumentiert zum Zeitpunkt seiner Einführung seine Integrations-/Migrationsfähigkeit: Welche Felder sind integrationsrelevant, welche migrationstechnisch entbehrlich, welche Übersetzung in die EF-Welt der Softwareschmiede ist vorgesehen. Diese Dokumentation ist **Reviewkriterium jeder Schicht** — ein Datenmodell ohne Migrationsvermerk gilt als nicht fertig.
3. Keine sqlite-spezifischen Sonderwege ohne dokumentierte Abstraktionsannahme — wo SQLite-Eigenheiten genutzt werden (z. B. Transaktionsverhalten), wird das im Datenmodell-Vermerk benannt.

### V1a. Übertragbarkeitsvertrag (Nachschärfung 2026-12-31, Nutzeranweisung)

V1 bleibt unverändert in Kraft. Weil sich in der Praxis gezeigt hat, dass ein Gebot ohne
Übertragungsobjekt und Prüfpraxis unterlaufen wird, gilt zusätzlich verbindlich:

**Grundsatz (Nutzerformulierung, wörtlich übernommen):** Alles, was in der kopflosen
Anwendung entsteht, ist **Vorbereitung für die Umsetzung in der Softwareschmiede**. Der
Stand-alone-Orchestrator ist Versuchsanordnung, nicht Produkt. Das Produkt ist die
Softwareschmiede, die ihre Orchestrierung irgendwann in sich trägt.

1. **Bewiesen werden Muster, nicht die Anwendung.** Jedes Gatter beweist ein
   Zuverlässigkeitskonzept (durable Zustandsmaschine, Startbudget, Liveness/Stall,
   Waisen-Erkennung, Fehlerklassen-Disziplin). Die Anwendung selbst darf
   Übergangsmerkmale tragen (Aufgabenplanung statt Dienst, Prozesskrücken) — die
   Muster nicht.
2. **Übertragungsobjekt-Register.** Jede Schicht benennt in ihrem Entwurf explizit,
   welche ihrer Artefakte in die Softwareschmiede wandern müssen (Konzept, Code,
   Schema) und welche bewusst verworfen werden. Ein Artefakt ohne Register-Eintrag
   gilt als nicht übertragbar und muss begründet verworfen sein.
3. **Keine orchestrator-spezifischen Annahmen in Kernkonzepten.** Wo ein Konzept von
   der Übergangsumgebung abhängt (Aufgabenplanung, PowerShell-Probes, Dateipfade der
   Installation), ist die Abhängigkeit an der Konzeptgrenze zu kapseln und als
   Integrationsvermerk zu dokumentieren.
4. **Schicht-(i)-Budgetierungsregel.** Der Integrationsaufwand je Artefakt wird zum
   Zeitpunkt seiner Entstehung grob veranschlagt und im Register akkumuliert — die
   Zusammenführungsentscheidung in Schicht (i) trifft man dann mit sichtbarem Preis
   statt mit einer Überraschung.

**Registrierte Abweichung (Befund vom 2026-12-31, bei der Vertragsaufstellung entdeckt):**
Der Speicher der kopflosen Anwendung (`IngestionStore` und alle Schicht-(b)-Tabellen)
nutzt rohes `Microsoft.Data.Sqlite` mit handgeschriebenem SQL statt des in V1
verbindlich geforderten EF-Core mit den übernommenen Entity-Modellen. Das ist ein
Verstoß gegen V1, der bei Einführung nicht bemerkt wurde. Konsequenz: Der Verstoß wird
nicht rückwirkend kaschiert, sondern als Integrationsposten registriert —
siehe `uebertragungsregister.md`. **Die Verschärfung gilt ab sofort:** Neue
Datenmodelle werden ab dieser Feststellung nur noch auf EF-Core-Basis bzw. mit
explizitem, begründetem Abweichungsvermerk eingeführt. Die Entscheidung, ob der
Bestand vor Schicht (i) auf EF-Core umgestellt wird oder die Übersetzung als
Integrationsaufgabe akzeptiert wird, ist eine Nutzerentscheidung und wird in der
Zeittafel als offener Punkt geführt.

### V2. Gleiches Monorepo, eigene Solution-Sparte, maximale Wiederverwendung

Die neue Anwendung entsteht im selben Repository (Nutzer-Vorgabe) als eigene, eigenständige Projektsparte. Die als „direkt übernehmbar" eingestuften Bausteine — allen voran die **ACP-Client-Seite** (`AcpSession`/`AcpSessionService`/Permission-Policy, der sauberste Baustein des Bestands), der Pull-Client mit Fehlerklassifizierung, EventStore/Watermarks/Dedupe/Batching, Skill-Brücke — werden als Bibliotheksreferenzen genutzt, wo nötig entkoppelt. Der mutierende MCP-Werkzeugapparat wird **neu gebaut** — mit übertragenen Vertragsmustern (Vertragsform, Idempotenz über stabile requestIds, Confirmation-Fluss, Fehlercodes), weil die heutigen Implementierungen unlösbar im klassischen WorkItem-/DevelopmentProcess-/Plugin-Lebenszyklus verwoben sind (#587-Blindheitsmuster).

### V3. Überwachung ist Tag-eins-Baustein, keine nachträgliche Härtung

Totalebenen-/Herzschlag-Überwachung der Ingestion, Turn-Liveness (#603), Restart-Backoff mit Budgetierung und Eskalation sowie die Isolationserkenntnisse aus #604 sind **Bestandteile der ersten Schichten**. Jede Ebene der Kette erhält von Anfang an einen „zuletzt gesund"-Zeitstempel, den der Agent selbst abrufen kann (AK-18). Die laufenden Ermittlungen aus Schritt 19 des alten Plans werden als Wissen übernommen.

### V4. Der unversionierte Skill wird ins Repository geholt — mit Richtungsregel

Der Skill `~/.agents/skills/softwareschmiede-scm-events` existiert heute nur als nicht versionierte Benutzerdatei — untragbares Risiko. Verbindlich: Der Skill wird **im Repository versioniert abgelegt**. **Richtungsregel bei Divergenz (verbindlich, Nachplanung L10):** Das Benutzerverzeichnis bleibt inhaltlich hoheitlich — **bei Konflikt gewinnt immer die Benutzerverzeichnis-Fassung**; die Repo-Fassung wird dann nachgezogen und die Übernahme committet. Die Gegenrichtung (Repo-Fassung ins Benutzerverzeichnis) erfolgt **niemals automatisch**, sondern nur nach ausdrücklicher Nutzerbestätigung — sie ist der Verteilungsweg für projektseitig vorbereitete Skill-Updates. Der Abgleich selbst (Erkennung von Divergenz) ist Teil der Schritt-0-Arbeit und wird im Betrieb regelmäßig geprüft; eine unentdeckte Divergenz würde die Rekonstruktionsnachweise der Schichten entwerten.

### V5. Höchstens ein Entwicklungsschritt gleichzeitig in der Implementierung — mit Positivliste

**Nie mehr als ein Schritt in Implementierung** (Prozesslearning: Desktop-Testkonkurrenz, Fragmentierung). Parallel erlaubt ist ausschließlich, was auf dieser **Positivliste** steht (Nachplanung L10 — bewusst keine Negativabgrenzung, damit keine Ausredenlücke entsteht):

1. Betriebsnachweise laufen lassen (die Gatter-Kalenderzeit selbst).
2. Dokumentation und Verifikationsregister-Pflege.
3. Nutzdaten-Export und -Aufbereitung (Schritt-0b-Gehalt, fortgeschrieben).
4. Skill-Pflege und Skill-Abgleich.
5. Entwurfs-**Markdown** des nächsten Schritts (Anforderungskonkretisierung, Gate-Vereinbarung mit dem Nutzer) — ausdrücklich **ohne** Code, ohne Prototyping-Branches, ohne vorbereitende Testinfrastruktur der nächsten Schicht und ohne vorbereitendes Refactoring; all das ist Implementierung und damit sequenzpflichtig.

### V6. Verifikationsstrategie der neuen Welt

Drei Ebenen, alle agentseitig zugänglich: (1) **Lokale Integrationstests** begleiten alle Schichten. (2) **Betriebsnachweise mit Kalenderzeit**, dokumentiert im Verifikationsregister (Abschnitt 9). (3) **Provozierte-Ausfall-Nachweise** (AK-19) — einschließlich **Wirt-Neustart** als eigenem Katalogeintrag (Nachplanung L7). Wo der Agent nicht an Logs kommt, wird eine Status-Abrufschnittstelle implementiert (AK-18).

### V7. Eigene Consumer-Art für die neue Anwendung — additive Server-Erweiterung (Nutzerentscheidung 2026-12-26)

**Problem (Planprüfung L1):** Der Server erzeugt eine Arbeitsauftrags-Zeile je (Ereignis × Consumer-**Art**), nicht je Token. Die alte WPF-Orchestrierung **completed** Smart-Stream-Zeilen — ein nur lesender Produktiv-Pull der neuen Anwendung am selben Stream würde diese Zeilen entweder nie sehen (completed = weg aus `/pending`) oder per Claim die alte Welt blockieren. Ein paralleler Lesebetrieb am selben Consumer-Strom ist damit **technisch unmöglich** — die ursprüngliche Plan-Formulierung „Doppelverarbeitungsgefahr besteht nicht, solange nur lesend" war falsch und ist hiermit ersetzt.

**Entscheidung (verbindlich):** Die Status-Anwendung erhält eine **additive Erweiterung um eine eigene Consumer-Art für die neue Anwendung** (Arbeitstitel `SmartOrchestrationV2`; konkrete Benennung Lifecycle-Detail). Das ist keine Neuerfindung der Status-Anwendung (Nicht-Ziel bleibt bestehen, präzisiert in Abschnitt 1), sondern eine kleine Erweiterung desselben Fanout-Mechanismus, den der Server bereits für zwei Arten beherrscht. Konsequenzen:

1. **Trennung der Welten:** Die neue Anwendung zieht einen eigenen, vollständigen Ereignisstrom — unabhängig davon, ob/wann die alte WPF-Orchestrierung ihren Smart-Stream completed. Beide Welten können parallel existieren, ohne sich gegenseitig Ereignisse wegzunehmen oder zu blockieren; die alte Welt bleibt davon vollständig unberührt (keine Migration bestehender Tokens, keine Änderung an `Classic`/`SmartOrchestration`).
2. **Technische Registrierung (Inhalt der Schritte 0/1):** Serverseitig wird die neue Consumer-Art im Fanout und in der Token-Verwaltung ergänzt; die neue Anwendung erhält ein eigenes Relay-Token dieser Art; die Consumer-Deklaration wird wie bei den Bestandsarten fail-closed geprüft. Der verbindliche **Backfill-Horizont** der alten Welt gilt auch hier: Für die neue Consumer-Art werden nur Ereignisse **ab ihrer Registrierung/Bereitstellung** nachgerüstet — niemals Historie (Massenanlage-Schutz der alten Welt bleibt Maßstab). Die lokale IIS-Simulationsinstanz erhält dieselbe Erweiterung, damit Simulation und Produktivbetrieb denselben Vertrag haben.
3. **Deployment-Disziplin:** Die Server-Erweiterung folgt denselben abgesicherten Deployment-Regeln, die die alte Welt in Schritt 2 erarbeitet hat (abwärtskompatible Migration oder getestetes Backup/Restore vor produktivem Deployment, Schutz der produktiven Nutzung) — sie ist der **einzige** serverseitige Eingriff dieses Projekts und bewusst klein gehalten.
4. **Endzustand:** Bei der Abschaltung der alten Welt (vor Schicht h, siehe Abschnitt 8) entfallen die alten Consumer-Registrierungen in der Nutzung; die neue Consumer-Art bleibt der alleinige smarte Strom. Ob die Art dann umbenannt/zusammengeführt wird, ist Integrationsdetail der Schicht i.

### V8. Reset-Regel der Gatter-Kalenderzeit — operationalisiert (Nachplanung L4, L7)

Die Reset-Regel wird verbindlich klassifiziert, damit sie weder zur Endlosschleife noch zur Ausrede wird:

**Komponenten-Grenzen:** Nachweisstehende Komponenten sind die **Ebenen der Kette**, nicht einzelne Dateien: (1) Pull-/Abrufebene, (2) durable Aufnahme/EventStore, (3) Session-Lebenszyklus/Isolation, (4) Filter/Batching/Zustellung, (5) MCP-Kommunikationsschnittstelle, (6) Prompt-/Skill-Versorgung, (7) ACP-Ausgabe-/Turn-Liveness-Verarbeitung, (8) Orchestrierungs-Kreis/Zustandsrekonstruktion, (9) GitHub-Schreibwirkung. Eine Änderung gehört zu genau einer Ebene — der Ebene, deren Verhalten sie ändert (nicht der Datei, die sie berührt).

**Änderungsklassen:**

| Klasse | Definition | Wirkung auf die Gatter-Uhr |
|---|---|---|
| **K1 — verhaltenswirksame Änderung** der nachweisstehenden Verarbeitungslogik einer Ebene (Bugfix, Verhaltensänderung, Konfiguration mit Verarbeitungswirkung) | Der Beweisgegenstand hat sich geändert — genau das soll die Regel erfassen | **Reset der Uhr dieser Ebene** und aller höheren, deren laufender Nachweis auf dieser Ebene aufbaut |
| **K2 — beobachtungsneutrale Änderung** (reine UI-/Doku-/Teständerungen, Logging-Ergänzungen ohne Verhaltenswirkung, Kommentare, Formatierung) | Kein anderes Verhalten | **Kein Reset** — aber Begründungspflicht im Verifikationsregister (warum verhaltensneutral), damit die Klassifikation nachprüfbar bleibt |
| **K3 — Änderung an einer bereits abgeschlossenen Schicht** (deren Gatter bereits erfüllt ist) | Rückwirkender Total-Reset wäre eine 72-h-Strafzeit mitten im Projekt und methodisch falsch | **Kein Rückwärts-Reset** — stattdessen erneuter Nachweis **der betroffenen Eigenschaft** innerhalb des aktuell laufenden höheren Gatters: Die höhere Schicht muss in ihrem verbleibenden Dauerbetrieb nachweisen, dass die geänderte untere Ebene ihre vertragliche Eigenschaft weiter erfüllt; Nachweis und Änderung werden im Register verbucht |
| **K4 — externe Unterbrechung ohne Verschulden der Anwendung** (Wirt-Neustart, Windows-Update-Reboot, Strom/Netz des Hosts, Nutzerinteraktion am Arbeitsplatz) | Gehört zur Realität der Laufumgebung — und die Wiederanlauf-Dauerhaftigkeit ist ohnehin Zielreife | **Kein Reset, sofern die neue Anwendung den Wiederanlauf selbstständig und vollständig beherrscht** — der Vorfall gilt dann sogar als positiver Härtungsnachweis und wird als solcher im Register verbucht (zählt zugleich als provozierter Ausfall der Kategorie Wirt-Neustart). **Reset nur, wenn** der Wiederanlauf manuellen Eingriff brauchte, Ereignisse verloren gingen oder der Stillstand unbemerkt blieb — denn dann ist genau das eingetreten, was die Gatter beweisen sollen. **Aber: Die Ausfallzeit zählt nicht als Betriebszeit** — siehe die pausierende Uhr und die Verfügbarkeitsuntergrenze unter dieser Tabelle |

**Pausierende Gatter-Uhr und Verfügbarkeitsuntergrenze (verbindlich, Nachplanung N1):** Damit K4 den Nachweis „ununterbrochener Dauerbetrieb" nicht aushöhlt, gelten zwei ergänzende Regeln:

1. **Die Gatter-Uhr pausiert während Ausfallzeiten.** Wirt-Ausfallzeiten (Neustart, Sleep, Netz des Hosts — unabhängig davon, ob der Wiederanlauf sauber war) zählen **nicht** zur Gatter-Spanne: Die Uhr hält dokumentiert an und läuft nach vollständigem Wiederanlauf weiter — eine 72-h-Gatter-Spanne bedeutet 72 Stunden **tatsächlich gelaufener Betriebszeit** der nachweisstehenden Komponente, nicht 72 Stunden Wandzeit. Das Betriebstagebuch macht das maschinell auswertbar (Herzschlag-Zeitmarken je Ebene); Pause und Wiederaufnahme der Uhr werden im Register verbucht. Hintergrund: Auch bei sauberem Wiederanlauf war die Komponente in der Ausfallzeit faktisch nicht im Beweisbetrieb — der positive Härtungsnachweis (Wiederanlauf beherrscht) und die Betriebszeit sind zwei verschiedene Dinge, und keines ersetzt das andere.
2. **Verfügbarkeitsuntergrenze je Gatter (Annahme: ≥ 95 %, Kalibrierungsoption wie die Gatter-Dauern):** Innerhalb des Wandzeit-Fensters eines Gatters muss die nachweisstehende Komponente kumulativ mindestens 95 % der Zeit aktiv im funktionierenden Betrieb gewesen sein. Liegt die Verfügbarkeit darunter, gilt das Gatter als **nicht bestanden bzw. verlängert sich** um die fehlende Betriebszeit — unabhängig davon, wie sauber die einzelnen Wiederanläufe waren. Hintergrund: Eine Maschine mit häufigen Reboots/Sleep könnte sonst ein Gatter mit kumulativ vielen Stunden Stillstand formal bestehen — genau die Art langen Stillstands, die das Projekt mit dem 36h-Blackout-Befund abschaffen will.

**Patch-Disziplin:** Fixes an unteren Ebenen werden **gebündelt** eingespielt statt einzeln getropft — ein geplanter Patchfenster-Reset ist billiger als fünf Einzelresets. Während eines laufenden Gatters werden K1-Fixes an unteren Ebenen nur bei tatsächlichem Defekt eingespielt, nie aus Kosmetik.

### V9. Mehr-Sessions-Fähigkeit als Design-Constraint ab Schicht d (Nachplanung L2)

Die Ergänzungsanforderung vom 2026-12-22 (mehrere KI-Sessions pro Aufgabe mit Zweckbeschreibung) ist **Kern-Domänenlogik, nicht UI**. Die Klarstellung der alten Welt gilt: Die `ALREADY_ACTIVE`-Ein-Session-Dedupe verliert ihre Daseinsberechtigung in der jetzigen Form. Verbindlich:

- **Schicht d:** Der Werkzeugvertrag trägt die **Zweckdimension von Anfang an** — Session-Adressierung per Zweckbeschreibung (Umsetzung, Review, „Benutzersitzung") ist Vertragsbestandteil, auch wenn die orchestriererseitige Nutzung mehrerer Sessions erst später aktiviert wird.
- **Schicht g:** Zustandsmaschine, Dedupe-Vertrag und Wiederanlauf-Rekonstruktion sind **mehr-session-fest** modelliert — Rekonstruktion muss mehrere Zwecksessions je Aufgabe wiederfinden und adressieren können.
- **Schicht h:** Datenmodell trägt die Zweckdimension im realen Betrieb.
- **Schicht j:** Hier verbleibt **ausschließlich** die UI-Sichtbarkeit der Zwecksessions.

Eine Orchestrierung, die in d–h strikt Ein-Session entwirft und in j Mehr-Sessions nachrüsten müsste, würde exakt den Fehler der alten Welt wiederholen (Kernannahmen nachträglich brechen) — das ist mit dieser Festlegung ausgeschlossen.

### V10. Dauerlauf-Umgebung: die Arbeitsmaschine — mit benannten Risiken (Nutzerentscheidung 2026-12-26)

**Entscheidung (verbindlich):** Die Dauerlauf-Nachweise laufen auf der Arbeitsmaschine des Nutzers — derselben Maschine, auf der entwickelt wird. Es gibt keine dedizierte Nachweis-Box. Das ist eine bewusste Entscheidung mit benannten Konsequenzen, keine Planlücke:

1. **Wirt-Neustarts/Sleep/Windows-Updates** sind Realität — die neue Anwendung muss **Wiederanlauf-Dauerhaftigkeit** als eigenes Betriebsszenario beherrschen: Sie startet nach Maschinen-Neustart selbstständig wieder (Autostart-Einrichtung ist Inhalt von Schritt 0c), nimmt den Betrieb an den durable gesicherten Watermarks wieder auf und verliert nichts. Das gehört ohnehin zur Zielreife einer Orchestrierungsanwendung, die unbeaufsichtigt laufen soll — die Arbeitsmaschine erzwingt diese Reife nur früher und ehrlicher als eine stille Serverbox es täte. Nach K4 (V8) setzt ein sauber beherrschter Wirt-Neustart die Uhr nicht zurück.
2. **Sleep/Hibernate muss ausgeschlossen werden** soweit steuerbar (Energieeinstellungen der Maschine während Nachweisläufen — organisatorische Vereinbarung mit dem Nutzer, Inhalt der Gate-Vorbereitung von Schicht a); unvermeidbare Sleep-Phasen sind K4-Unterbrechungen mit denselben Regeln.
3. **Entwicklungsnebenläufigkeit (Builds, E2E-Tests, Desktop-Testkonkurrenz):** Die neue Anwendung ist ein eigener Prozess ohne Compile-/Laufzeit-Kopplung an die WPF-App — Builds und Tests der Entwicklung berühren ihren Prozess nicht. Verbleibendes Risiko: Ressourcenkonkurrenz und versehentliches Beenden. Gegenmaßnahmen: Die nachweisstehende Instanz läuft aus einem **eigenen Installationsverzeichnis außerhalb des Build-Ausgabeverzeichnisses** (kein Überschreiben durch Builds — analog der Desktop-Installations-Trennung der alten Welt); der Agent beendet niemals Prozesse der nachweisstehenden Instanz; die Instanz meldet ihren Zustand über die Status-Schnittstelle, sodass ein unbeabsichtigter Tod innerhalb einer Herzschlagperiode sichtbar wird.
4. **Klassischer Parallelbetrieb/Nutzerinteraktion:** Der Nutzer arbeitet normal weiter (klassische Aufgaben manuell, WPF-App-Nutzung) — das ist ausdrücklich erlaubt und bricht keine Gatter, solange es die nachweisstehende Instanz nicht berührt; die Ereigniswirklichkeit des produktiven Stroms wird dadurch sogar reicher.

Verbleibendes Restrisiko (ehrlich benannt): Die Arbeitsmaschine bietet keine garantierte 72-h-Verfügbarkeit; K4-Unterbrechungen werden häufiger sein als auf einer dedizierten Box. Das ist der bewusst gewählte Preis — und zugleich ein realistischerer Härtungstest.

---

## 3. Entwicklungsschritte (Schichtplan gemäß Nutzervorgabe a–j, mit gegliedertem Vorlauf)

**Eskalations-/Abbruchlogik (verbindlich, Nachplanung L10):** Scheitert dasselbe Gatter **zum dritten Mal** in Folge (d. h. zwei Reset-/Diagnosezyklen ohne erreichten Nachweis), führt der nächste Schritt nicht in einen weiteren Diagnosezyklus, sondern in eine **Planrevision mit dem Nutzer** — Gatter-Dauer, Schichtumfang oder Verfahren werden dann hinterfragt, bevor weitere Kalenderzeit verbrannt wird. Diese Regel verhindert sowohl stures Wiederholen als auch stillschweigendes Aufweichen.

**Lastquellen-Regel für alle Gatter (verbindlich, Nachplanung N4):** Kalenderzeit allein beweist wenig — ein leer laufender Dauerbetrieb ist ein fast wertloser Nachweis. Deshalb gilt für **jedes** Gatter: Die Last setzt sich zusammen aus (a) dem **produktiven Ereignisstrom**, der von selbst unregelmäßig kommt, und (b) **gesteuerten Selbstläufen**: Der Agent erzeugt in definierter Kadenz selbst Ereignisse in den Test-Repositories (Issues anlegen, kommentieren, zuweisen, schließen im Sample-Calculator bzw. einem dedizierten Test-Repository), sodass das Gatter unabhängig von der zufälligen Produktivaktivität eine **Mindestereigniszahl und -vielfalt** verarbeitet. Konkret je Gatter festzulegen (Annahme als Größenordnung: mindestens mehrere Dutzend Ereignisse über das Gatter-Fenster, verteilt auf mindestens drei Ereignisarten — Issue-Anlage, Kommentar, Zuweisung); Kadenz und Mindestzahlen sind Teil der jeweiligen Gate-Vereinbarung und werden im Register mitgezählt. Wo eine Schicht noch keine Verarbeitungsebene hat (insb. Schicht b), ist die Lastquelle trotzdem definiert — siehe dort; ein Dauerbetrieb ohne benannte Lastquelle gilt als nicht nachgewiesen.

### Schritt 0 (Vorlauf, in drei Teilwerke gegliedert — Nachplanung L9): Fundamente

Der Vorlauf ist in drei heterogene Teilwerke mit eigenen Mini-Abnahmen gegliedert, weil Bündelung die Zersplitterung verdeckt statt vermeidet. Die Teilwerke sind untereinander weitgehend parallelfähig (keiner ist „Implementierung" einer Schicht im Sinne von V5) — 0c setzt 0a-Gerüst voraus, 0b ist unabhängig.

#### Schritt 0a: Skill-Versionierung und Projektgerüst

- Skill ins Repo überführt mit Richtungsregel nach V4; Abgleichmechanismus (Divergenz-Erkennung) festgelegt.
- Die neue Anwendung ist als eigenständige Projektsparte im Monorepo angelegt, startbar/stoppbar/neu baubar ohne Berührung der WPF-App.
- **Mini-Abnahme 0a:** Skill liegt versioniert vor, Richtungsregel dokumentiert; Gerüst startet und meldet eigenen Gesundheitszustand.

#### Schritt 0b: Nutzdatenweg — Export, Schutz, lokale Einspielung

- **Export/Replikationsweg entscheiden und aufbauen:** Die produktiv auf dem Linux-Server eingegangenen GitHub-Webhook-Nutzdaten werden wiederholbar auf den Entwicklungsrechner gebracht und in die lokale IIS-Instanz eingespielt. Kriterien: Vollständigkeit, Wiederholbarkeit, Herkunftsnachweis je Nutzdatensatz, keine Gefährdung des Produktivbetriebs. Der Server-Zugriffsweg (zeitweise existierender Agentenzugang) wird mit dem Nutzer geklärt.
- **Exportartefakt und Trunkierungsgrenze (verbindlich festgelegt, Nachplanung N3 — im Server-Code verifiziert):** Der Server trunkiert die durable gespeicherten **Rohpayloads** auf 256 KiB (`GitHubWebhookPayloadLimits.MaximumRawPayloadBytes = 256 * 1024`, `RawPayloadTruncated`-Flag je Beleg) — die Transformation ins generische Ereignismodell erfolgt dagegen **vor** der Trunkierung, sodass das vollinhaltliche durable Artefakt das `EventJson` der Work-Order-Zeilen ist, nicht der Rohbeleg. Verbindlich: **Primäres Exportartefakt ist das Work-Order-`EventJson`** (vollinhaltlich und ohnehin das Vertragsformat, das die neue Anwendung verarbeitet); werden ergänzend Rohpayloads exportiert, tragen sie die Trunkierungsmarkierung des Server-Flags mit. Die 256-KiB-Grenze wird im Simulationshandbuch als definierte Grenze der Simulationsgrundlage dokumentiert, und übergroße Nutzdatensätze werden als solche kenntlich exportiert. **Betroffene Ereignistypen (ehrliche Einordnung):** Reißen können die Grenze große Push-Ereignisse (viele Commits/große Diffs in einem Push), sehr lange PR-/Issue-Beschreibungen und seltene Massenereignisse — für die Filtertests bedeutet das: Push-artige und übergroße Ereignisse sind in der Simulation nur eingeschränkt inhaltsgetreu abbaubar; da die fachliche Verarbeitung des Projekts auf Issues/PRs/Kommentaren beruht und der Abgleich ereignisidentitätsbasiert (nicht inhaltstreu) arbeitet, ist das eine vertretbare, dokumentierte Grenze — aber sie darf nicht unentdeckt bleiben, weil bei Replay trunkierter Payloads inhaltsabhängige Schlüssel (EventKeys) zwischen Simulations- und Produktivwelt divergieren und Dedupe-Nachweise still verfälschen könnten.
- **Schutz der Nutzdaten (verbindlich, Nachplanung L9):** Die Rohbelege enthalten vollständige private Repo-Inhalte (Issue-/Kommentartexte, potenziell versehentlich gepostete Zugangsdaten). Verbindlich: Verarbeitung **ausschließlich lokal auf dem eigenen Rechner** des Nutzers, keine Weitergabe an Dritte/externe Dienste; definierter lokaler Ablageort mit eingeschränkten Zugriffsrechten; Löschkonzept (Bestand wird nach Projektbedarf gehalten und danach entfernt); wo einzelne Belege echte Secrets enthalten, werden diese für Simulationszwecke **redigiert** (Inhaltsgleichheit ist für Filter-/Dedupe-Nachweise nicht erforderlich — Identität und Struktur genügen).
- **Mini-Abnahme 0b:** Erster realer Nutzdatenbestand liegt vollständig in der lokalen Instanz, Weg dokumentiert und ein zweites Mal wiederholt; Schutzregeln dokumentiert und eingehalten.

#### Schritt 0c: Langzeit-Nachweisinfrastruktur und lokale IIS-Status-Anwendung

- Lokale IIS-Instanz der Status-Anwendung läuft, inklusive der additiven **Consumer-Art-Erweiterung** (V7) — dieselbe Erweiterung wird für den produktiven Server vorbereitet (Schicht-1-Inhalt).
- **Langzeit-/Dauerlauf-Nachweisinfrastruktur:** „zuletzt gesund"-Zeitstempel je Ebene, Status-Abrufschnittstelle in Grundform, **Betriebstagebuch** (append-only, durable) als maschinelle Belegquelle des Verifikationsregisters, Autostart-/Wiederanlauf-Einrichtung der neuen Anwendung auf der Arbeitsmaschine (V10).
- **Abgleichspezifikation GitHub-Wahrheit (Nachplanung L5)** — verbindlicher erster fachlicher Gegenstand, weil ohne sie das a-Gatter nicht entscheidbar ist:
  1. **Wahrheitsquelle je Ereignisart:** Für Issues/PRs/Kommentare die REST-/GraphQL-Endpunkte (Issues-, Comments-, Timeline-/Events-Endpunkte) als Referenz; der Abgleich erfolgt **ereignisidentitätsbasiert** (welche Ereignisse welcher Art in welchem Zeitfenster eingetreten sind — Anzahl und Identität), **nicht inhaltstreu** (Inhalte können nachträglich editiert sein, ohne dass das ein Verarbeitungsfehler ist).
  2. **Toleranzfenster:** Der Abgleich eines Ereignisses erfolgt frühestens nach einem definierten Zeitversatz (Vorschlag Annahme: 6–24 h, angelehnt an den serverseitigen Reconciliation-Takt), weil Webhook-Zustellung und API-Sichtbarkeit zeitversetzt sind.
  3. **Tombstone-Toleranz (ehrlich):** Editierte und nachträglich **gelöschte** Kommentare sind in der „GitHub-Wahrheit" verändert oder unsichtbar, obwohl ihr Webhook korrekt zugestellt und verarbeitet wurde. Solche Fälle sind **begründete Abweichungen, keine Fehler** — der Abgleich kann nicht mehr leisten als: kein in der Wahrheit sichtbares Ereignis fehlt in der Verarbeitung, kein verarbeitetes Ereignis ist ohne begründete Abweichung (Tombstone/Edit) zusätzlich vorhanden. Diese Grenze der Methode wird im Register ausdrücklich dokumentiert statt eine unmögliche Inhaltstiefe zu behaupten.
  4. **Verhältnis zur serverseitigen Reconciliation:** Der clientseitige Abgleich der neuen Anwendung ist **komplementär** zum serverseitigen `GitHubWorkOrderReconciliationService` — der Server gleicht Auftragsbestand gegen GitHub ab (serverseitige Wahrheit), die neue Anwendung gleicht ihre **eigene Verarbeitung** gegen GitHub ab (End-to-end-Sicht). Beide laufen unabhängig; Divergenzen zwischen beiden sind selbst ein Befund (dann stimmt die Server-Annahme oder die Client-Verarbeitung nicht).
- **Mini-Abnahme 0c:** Nachweisinfrastruktur zeichnet einen ersten 24-h-Probebetrieb des Gerüsts durable auf; Abgleichspezifikation liegt als Dokument vor; Wirt-Neustart-Probe des Gerüsts mit selbstständigem Wiederanlauf bestanden.

**Betriebsgatter (Eintritt in Schicht a):** Alle drei Mini-Abnahmen erfüllt. — Kalenderzeit entfällt hier (Vorbereitung), Vollständigkeit/Wiederholbarkeit/Schutz sind die Eintrittskriterien.

---

### Schicht (a) — Schritt 1: Zuverlässiger Ereignis-Abruf über Zeit

**Ziel:** Die neue Anwendung ruft die Ereignisse aus der Status-Anwendung zuverlässig und vollständig über reale Kalenderzeit ab (AK-16/AK-17).

**Inhalt (grob):** Pull-Hintergrunddienst auf Basis des übernommenen Pull-Clients mit Fehlerklassifizierung; **Consumer-Art-Trennung produktiv (V7):** Server-Erweiterung deployment-sicher produktiv bereitstellen, eigenes Token der neuen Consumer-Art registrieren, Backfill-Horizont ab Registrierung; durable Annahme in den eigenen Speicher mit Dedupe und lückenloser Sequenz; **Totalebenen-Überwachung von Tag eins** (Pull-Herzschlag, „zuletzt Ereignis eingegangen" mit handlungsleitender Meldung); **Kanarien-Ereignisse als End-to-end-Sonden (verbindlich, Nachplanung N2):** Der Pull-Herzschlag allein beweist nur, dass der Pull-Endpunkt antwortet — nicht, dass serverseitig Webhooks eingehen; genau dieses Glied (serverseitige Ingestion tot bei funktionierendem Pull) war der Erzeuger des 36h-Blackouts, und der Wahrheitsabgleich mit seinem 6–24-h-Toleranzfenster entdeckt einen solchen Ausfall viel zu spät. Verbindlich deshalb: Die neue Anwendung löst **selbst** in definierter Kadenz (Annahme: stündlich) ein harmloses Kanarien-Ereignis aus — ein automatisierter, als Sonde gekennzeichneter Kommentar an einem dedizierten, dauerhaft offenen Test-Issue im Sample-Calculator- oder einem Test-Repository — und misst dessen Durchlaufzeit vom Auslösen (GitHub-API) über Webhook → Server-Ingestion → V2-Strom bis zum Eintreffen im eigenen Pull. **Begründung der Selbstauslösung:** Ein externer Trigger (z. B. ein separater Dienst) würde nur die Überwachungsfrage verschieben — wer überwacht dann den Auslöser; die Selbstauslösung hält die Sonde in derselben Komponente, deren eigene Lebendigkeit ohnehin über Prozess-Herzschlag/Status-Schnittstelle überwacht wird, und misst genau das Nutzerszenario Ende-zu-Ende statt einer Komponentenbehauptung. Kein Server-Eingriff nötig — der Ingestion-Status-Endpunkt bleibt damit entbehrlich, der Server-Eingriffskatalog bei genau einer Erweiterung (V7). **Erkennbarkeit/Filterbarkeit:** Die Kanarien-Kommentare tragen ein maschinell eindeutiges Kennzeichen (festgelegtes Textmuster mit Laufnummer/Zeitmarke), werden in der eigenen Verarbeitung als Sonde verbucht und **niemals** orchestriert — sie sind von fachlichen Ereignissen unterscheidbar und werden aus diesen herausgefiltert (eigener Vermerk im Betriebstagebuch, kein Orchestrierungs-Ereignis); ihre fachliche Ungefährlichkeit liegt im dedizierten Test-Issue ohne Bearbeitungsregel. **Alarmierung:** Bleibt ein Kanarien-Ereignis über eine kurze Toleranz (Annahme: das Zwei- bis Dreifache der Kadenz, also wenige Stunden — ausdrücklich nicht 6–24 h) aus oder überschreitet die Durchlaufzeit eine definierte Schranke, erzeugt die Anwendung eine konkrete, handlungsleitende Meldung — damit ist die Ingestions-Blindheit am blackout-erzeugenden Glied geschlossen. Wiederholbarer Vollständigkeitsabgleich nach der Schritt-0c-Spezifikation; Startfehler-Budgetierung mit Backoff statt Neustart-Schleife; **Wiederanlauf-Dauerhaftigkeit** (Wirt-Neustart als beherrschtes Betriebsszenario, V10).

**Abhängigkeiten:** Schritt 0 (alle Teilwerke).

**Betriebsgatter (Eintritt in Schicht b):**

1. **Kalenderzeit-Dauerbetrieb 72 h tatsächlicher Betriebszeit** (vorläufige Festlegung, Nutzer-Kalibrierungsoption; 72 h auf der **pausierenden Uhr** mit **≥ 95 % Verfügbarkeit** im Wandzeit-Fenster, V8/N1): ununterbrochener Abruf gegen die lokale IIS-Instanz mit Produktiv-Nutzdaten **und** parallel gegen den produktiven Server über die eigene Consumer-Art (bis Schicht h ausschließlich lesend im Sinne von „keine GitHub-Schreibwirkung und keine Verarbeitungsaktion" — Claims/Completions am **eigenen** SmartOrchestrationV2-Strom sind dabei ausdrücklich erlaubt und Teil des Nachweises, sie kollidieren wegen V7 mit niemandem) — ohne manuellen Eingriff; K4-Unterbrechungen nach V8 zulässig und als Härtungsnachweise verbucht. **Lastnachweis (N4):** über das Fenster Mindestereigniszahl und -vielfalt aus produktivem Strom plus gesteuerten Selbstläufen — gemäß Lastquellen-Regel in Abschnitt 3.
2. **Vollständigkeitsabgleich** nach der operationalisierten Spezifikation (ereignisidentitätsbasiert, Toleranzfenster, Tombstone-Toleranz): kein fehlendes Ereignis, keine falsch zugeordnete Zustellung, alle Abweichungen begründet; dokumentiert und wiederholbar. **Kanarien-Nachweis (N2):** Die End-to-end-Sonden sind über das Gatter-Fenster in der vereinbarten Kadenz gelaufen, ihre Durchlaufzeiten sind im Betriebstagebuch belegt, und der Ausbleib-Alarm ist mindestens einmal provoziert nachgewiesen (z. B. durch gestoppte lokale Status-Anwendung oder blockierten Test-Webhook-Pfad — Alarm erscheint innerhalb der vereinbarten kurzen Toleranz, nicht erst nach einem Tag).
3. **Provozierte Ausfälle nachgewiesen:** Prozessabbruch, Neustart der lokalen Status-Anwendung, Netzwerkunterbrechung, **Wirt-Neustart** — jeweils selbstständige Rückkehr oder konkrete Meldung, ohne Endlosschleife, ohne stillen Verlust; Verläufe protokolliert.
4. **Selbstverifikation** per Logs/Status-Schnittstelle/Betriebstagebuch (AK-18).

---

### Schicht (b) — Schritt 2: Orchestrierungs-Session-Start — zuerst simuliert, dann echt

**Ziel:** Projektbezogene Orchestrierungs-Sessions starten nachweislich zuverlässig — zunächst mit simuliertem Devin, dann mit echtem (AK-20).

**Inhalt (grob):** Session-Startpfad auf Basis der entkoppelten Isolations-/Layout-Bausteine; **Isolationsprüfung vor jedem Start** mit den #604-Erkenntnissen; Startfehler-Budgetierung mit sichtbarem dauerhaftem Fehlerzustand statt Endlosschleife; Erweiterung des simulierten Devin (AcpTestServer-Basis) um **Stall-/Liveness-Szenarien** und Mindest-Orchestrierverhalten; **zweite, komplementäre Stall-Provokation: Fault-Injection im eigenen Stream-/Session-Layer** — die neue Anwendung kann ihren eigenen ACP-Stream absichtlich abwürgen/verzögern (Nachplanung: beide Wege nebeneinander, weil der Simulator die Gegenseite kontrolliert, die Fault-Injection dagegen die Erkennungsheuristik unter realistischeren Stream-Bedingungen prüft); Umschaltung simuliert→echt als dokumentierter zweiter Nachweis.

**Abhängigkeiten:** Schicht (a) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht c):**

1. **72 h** Session-Start-Dauerbetrieb (tatsächliche Betriebszeit, pausierende Uhr/≥ 95 %-Verfügbarkeit nach V8/N1) mit simuliertem Devin; **echte-Devin-Ausbaustufe über mindestens 48 h** (vorläufige Festlegung — bewusst keine offene „vereinbarte Spanne", damit der echte Nachweis nicht beliebig dünn wird; die Nutzer-Kalibrierungsoption gilt auch hier) — Starts/Fehlstarts gezählt, Fehlstartgründe sichtbar. **Benannte Lastquelle (Nachplanung N4):** Da die Filter-/Zustellebene erst in Schicht c entsteht, treibt in dieser Schicht ein **expliziter synthetischer Startgenerator** die Dauerlast — periodische Session-Starts/-Neustarts in definierter Kadenz, ergänzt um die seit Schicht a durable eingehenden realen Ereignisse als roher, ungefilterter Startauslöser; **Nachweisgegenstand ist dabei ausdrücklich die Idle-Haltung**: Eine gestartete Session ohne Filterebene hat in diesem Stadium keine fachliche Aufgabe — bewiesen werden Start-Zuverlässigkeit, Lebendigkeit/Liveness und sauberer Lebenszyklus (Starten, gesund Bleiben, kontrolliertes Beenden/Neuaufbau), nicht Verarbeitungskorrektheit. Mindestzahl und Kadenz der Starts sind Teil der Gate-Vereinbarung und werden im Register gezählt — ein leerer 72-h-Prozess ohne dokumentierte Start-/Lebenszyklus-Last gilt nicht als nachgewiesen.
2. **Provozierte Ausfälle:** Turn-Stall des simulierten Devin **und** Stall per Fault-Injection im eigenen Layer, jeweils mit definierter Behandlung; provozierter Isolationsbruch mit sichtbarem Endzustand statt Schleife; Prozessabbruch der Session mit Wiederbelebung.
3. Vollständigkeitsabgleich auf Startebene: jede durable Session-Absicht hat einen nachweisbaren korrespondierenden Ausgang — keine verwaiste Absicht.

---

### Schicht (c) — Schritt 3: Ereignis-Filterung — einzeln und zusammengefasst richtig

**Ziel:** Ereignisse erreichen die Orchestrierung einzeln und zusammengefasst richtig gefiltert — projektbezogen, nach Per-Projekt-Schalter (AK-21, FA-3/FA-5/FA-7).

**Inhalt (grob):** Übernahme von EventStore/Watermarks/Dedupe/Batching als Bibliothek in den eigenen Speicher (unter dem Portabilitäts-Gebot V1); Per-Projekt-Schalter und Projektzuordnung in der neuen Projektkonfiguration — Bestandsprojekte starten deaktiviert; Filter-/Batching-Nachweis gegen die realen Produktiv-Nutzdaten der lokalen IIS-Instanz.

**Abhängigkeiten:** Schicht (b) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht d):**

1. **72 h** Dauerbetrieb auf dem realen Nutzdatenstrom der Simulation; die Orchestrierungs-Session bleibt über denselben Zeitraum verfügbar — wobei „verfügbar" messbar heißt: Jeder Stall/Tod der Session wird innerhalb der definierten Erkennungsfrist erkannt und die Heilung innerhalb der definierten Heilungsfrist abgeschlossen, jeweils per Betriebstagebuch belegt (Fristen als Teil der Gate-Vereinbarung festlegen — Nachplanung der unbestimmten Formulierung „heilt nachweislich").
2. Vollständigkeitsabgleich: jedes Ereignis des Simulationsstroms ist entweder nachweislich zugestellt (einzeln/im Batch) oder nachweislich regelkonform verworfen mit Vermerk; Batching-Reihenfolge und Sequenzlückenlosigkeit geprüft.
3. Provozierter Ausfall: Session-Stall bei anstehenden Ereignissen — Vorhaltung und nach Heilung sequenzgetreue, vollständige Nachlieferung (Uncertainty-Marker wo nötig).

---

### Schicht (d) — Schritt 4: Kommunikationsschnittstelle — Meldungen starten Aufgaben und ACP-Sessions

**Ziel:** Die Kommunikationsschnittstelle (MCP) startet durch Meldungen Aufgaben und beginnt ACP-Sessions (AK-22).

**Inhalt (grob):** **Neubau des mutierenden MCP-Werkzeugapparats** mit übertragenen Vertragsmustern — ohne Kopplung an den klassischen Lebenszyklus. **Design-Constraint Mehr-Sessions (V9):** Session-Adressierung per Zweckbeschreibung ist Vertragsbestandteil von Anfang an; die Dedupe-Logik kennt die Zweckdimension statt einer globalen Ein-Session-Sperre. Werkzeugumfang orientiert an den übernommenen Verträgen.

**Abhängigkeiten:** Schicht (c) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht e):**

1. **48 h** Dauerbetrieb der Schnittstelle unter simuliertem Orchestrierer-Verhalten.
2. Vollständigkeitsabgleich: jede am Transport nachgewiesene Meldung hat einen korrespondierenden durable nachweisbaren Effekt; Idempotenz bei Wiederholung, Confirmation bei bestätigungspflichtigen Aktionen; **Zweck-Adressierbarkeit nachgewiesen** (zwei Sessions unterschiedlichen Zwecks je Aufgabe sind unterscheidbar und gezielt ansprechbar — Vertragsprobe, noch ohne produktive Mehr-Session-Orchestrierung).
3. Provozierte Ausfälle: Abbruch mitten im Werkzeugaufruf, doppelte Zustellung, Token-Widerruf in laufender Session — keine stillen Halbzustände.

---

### Schicht (e) — Schritt 5: Feste Prompts — generisch nach DF-1 bis DF-4

**Ziel:** Feste Prompts werden an die ACP-Sessions übergeben — generisch gemäß DF-1 bis DF-4 (AK-22).

**Inhalt (grob):** Prompt-Composer als Bibliothek übernommen, inhaltlich neu justiert (DF-1-Abweichung beseitigt); Skill-Brücke gegen die **versionierte Repo-Fassung** mit der V4-Richtungsregel; Verankerung des Ergänzungsprompts über den Initialprompt hinaus; blockierender Zustand bei fehlendem Regelwerk (DF-4).

**Abhängigkeiten:** Schicht (d) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht f):**

1. **48 h** Dauerbetrieb; Transportnachweis der Prompts über den Beobachtungskanal des simulierten Devin.
2. Kohärenzabgleich: Skill-Snapshot-Kohärenz je Session-Start nachgewiesen; DF-Konformität dokumentiert (Negativnachweis: kein Ereignisverhalten im Systemprompt).
3. Provozierter Ausfall: Skill-Versionwechsel während laufender Sessions — messbar definiert als: Der Wechsel wird innerhalb einer definierten Frist erkannt, neue Sessions erhalten die gespiegelte neue Fassung kohärenz (Snapshot-Nachweis), bestehende Sessions folgen einem dokumentierten, unverändert reproduzierbaren Verhalten (Weitergabe alter Fassung oder kontrollierter Neuaufbau — Festlegung Lifecycle); ein fehlgeschlagener Spiegelungslauf hinterlässt das Home im Backup-Rollback-Zustand, niemals im Halbzustand.

---

### Schicht (f) — Schritt 6: ACP-Ausgaben — verarbeitet und abgesichert

**Ziel:** Die Ausgaben der ACP-Sessions sind implementiert und abgesichert (AK-22).

**Inhalt (grob):** ACP-Client-Seite als Bibliothek (direkt) inklusive Permission-Auto-Response; durable konsolidierte Transkript-Aufzeichnung; **Turn-Liveness als Normalfall (#603):** Fortschrittsbeobachtung je Turn mit **dokumentierter Fortschritts-Signatur-Definition** (was als Fortschritt gilt — und was nicht, z. B. minimaler Token-Fluss ohne inhaltlichen Fortschritt), Stall-Behandlung (Abbruch, Neuaufbau, Redelivery mit Uncertainty-Marker), Eskalationspfad.

**Abhängigkeiten:** Schicht (e) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht g):**

1. **48 h** Dauerbetrieb mit dem stallfähigen simulierten Devin **und** Fault-Injection im eigenen Layer — Stall-Szenarien treten im Dauerlauf wiederholt auf, nicht nur als Einzelprobe.
2. Vollständigkeitsabgleich: jede Turn-Absicht hat einen durable nachweisbaren Ausgang; jede Stall-Behandlung führt zu definiertem neuem Zustand.
3. Provozierte Ausfälle: nicht-quittierender Turn (Heilung automatisch), Session-Prozess-Tod mitten im Turn, Permission-Verhungern.
4. **Ehrlichkeitsvorbehalt (Nachplanung L8, im Register zu führen):** Diese Nachweise beweisen die **Heilungsmaschinerie** — nicht zwingend die **Erkennungsgüte gegen reale Stall-Signaturen** der echten Devin-CLI. Dieses Residualrisiko wird als offenes Risiko im Verifikationsregister geführt und in Schicht h adressiert (dort: gezielt provozierter Stall an einer **echten** Session, z. B. bewusst hängen gelassene Permission-Situation — nicht nur Prozessabbruch).

---

### Schicht (g) — Schritt 7: Orchestrierer-Anbindung

**Ziel:** Der Orchestrierer ist angebunden — der geschlossene Kreis steuert Aufgaben und Sessions gegen reale Ereignisse (AK-22).

**Inhalt (grob):** Zusammenschalten der betriebsbewiesenen Schichten im Simulationsverbund; Zustandsmaschine und Rekonstruktionspflicht über den versionierten Skill; **Mehr-Sessions-Festigkeit (V9):** Rekonstruktion findet und adressiert mehrere Zwecksessions je Aufgabe; Dedupe-Vertrag mehr-session-fest. **Vorbereitung des End-to-End-Ziels:** staging-Branch im Sample-Calculator-Repository einrichten (FA-6-Klarstellung der alten Welt — trivial, aber ohne diesen Eintrag untergegangen; spätestens hier erledigt, damit Schicht h ungehindert starten kann).

**Abhängigkeiten:** Schicht (f) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht h):**

1. **48 h** geschlossener Kreis gegen den realen Nutzdatenstrom der Simulation.
2. End-to-end-Vollständigkeit in der Simulation: jedes zugestellte Ereignis hat einen nachweisbaren Verarbeitungsausgang; Rekonstruktion nach Komplettneustart ohne Verlust/Doppelung — **mehr-session-fest** (Zwecksessions werden rekonstruiert und adressierbar wiedergefunden).
3. Provozierte Ausfälle: Anwendungs-Komplettneustart mitten in aktiver Verarbeitung; Orchestrierer-Turn-Stall bei anstehenden Aufgaben; Worker-Session-Ausfall bei laufendem Auftrag.

---

### Schicht (h) — Schritt 8: Agentseitiges eigenständiges Arbeiten

**Ziel:** Der Agent legt Issues an, kommentiert, weist zu — eigenständig, per Log nachprüfbar (AK-23); Aufgaben werden **real automatisch verarbeitet** (AK-24/FA-6).

**Inhalt (grob):** GitHub-Schreibwirkung (Vertragsmuster aus Schritt 9b übernommen) mit Delegations-/Bestätigungsdisziplin; echter Devin, echtes Sample-Calculator (staging-Branch aus Schicht g), produktiver Ereignisstrom nun mit Verarbeitungswirkung; **vor Beginn: Deaktivierung der alten WPF-Orchestrierung** (Abschnitt 8), damit nicht zwei Welten dieselben realen Ereignisse verarbeiten; der FA-6-Nachweis wird über die neue Anwendung geführt.

**Abhängigkeiten:** Schicht (g) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht i) — zugleich AK-24:**

1. **72 h** realer produktiver Sample-Calculator-Betrieb.
2. Mindestens eine Beispielaufgabe vollständig automatisiert bis Pull Request mit Pre-Release; agentseitige Issue-Anlage/Kommentierung/Zuweisung per Log nachprüfbar.
3. Vollständigkeitsabgleich gegen die GitHub-Wahrheit (operationalisiert nach 0c) über den gesamten Zeitraum; jede Schreibaktion einem durable Orchestrierungsentscheid zugeordnet.
4. Provozierte Ausfälle im Realbetrieb: Abbruch mitten in realer Aufgabenbearbeitung mit Wiederaufnahme/Uncertainty-Behandlung; **gezielt provozierter Stall an einer echten Devin-Session** (Erkennungsgüte-Nachweis gegen reale Signatur — schließt den Schicht-f-Vorbehalt, soweit provozierbar; bleibt in 72 h zufällig kein weiterer natürlicher Stall aus, wird das im Register als verbleibende statistische Unschärfe vermerkt, nicht als Mangel).

---

### Schicht (i) — Schritt 9: Überführung in die Softwareschmiede

**Ziel:** Die bewiesene Anwendung wird in die Softwareschmiede überführt — die Form wird jetzt entschieden.

**Inhalt (grob):** **Verbindlicher Entscheidungspunkt Persistenz/Integration (V1):** Zusammenführung/Migration des eigenen Speichers — gestützt durch die seit Tag eins geführten Migrationsvermerke je Datenmodell (Portabilitäts-Gebot); Auflösung der redundanten Projektkonfiguration; Prozessform-Entscheidung (eigenständiger Prozess mit UI-Anbindung, Bibliothek in der App, Hybrid) mit den nun vorliegenden Betriebserfahrungen; Integrationsarchitektur für UI-Lesepfade und UI-seitige Prompt-Einspeisung; Entfernung der verwaisten klassischen Automatismen und der alten Orchestrierungs-Implementierung; Klärung der Consumer-Art-Endform (V7.4).

**Abhängigkeiten:** Schicht (h) mit erfülltem Gatter.

**Betriebsgatter (Eintritt in Schicht j):**

1. Integrationsform entschieden und umgesetzt; vereinigter Betrieb über **72 h** (vorläufige Festlegung) im produktiven Einsatz.
2. Vollständigkeitsabgleich und provozierte Ausfälle in integrierter Form wiederholt (Kriterien wie Schicht h).
3. Migrationsnachweis: kein Datenverlust, keine Doppelverarbeitung durch die Migration selbst — dokumentiert und wiederholbar.

---

### Schicht (j) — Schritt 10: UI zuletzt — „weil ich dann ins Spiel komme"

**Ziel:** Vollständige Einbettung in die Benutzeroberfläche — FA-8, FA-10 bis FA-17, mit Endanwender-Abnahme (AK-25).

**Inhalt (grob):** Die Schritt-13–17-Oberflächen der alten Welt als Integrationsgut — ausgerichtet auf die überführte Architektur, nicht ungeprüft übernommen; Stitch-Redesign (FA-8); **UI-Sichtbarkeit der Zwecksessions** (die Mehr-Sessions-Domänenlogik existiert seit Schicht d/g — hier kommt nur ihre Darstellung); Endanwender-Abnahme verbindlich.

**Abhängigkeiten:** Schicht (i) mit erfülltem Gatter.

**Betriebsgatter (Projektabschluss):**

1. Endanwender-Abnahme an der nutzbaren UI; AK-9 bis AK-15 und AK-7 erfüllt.
2. Vereinigter Produktivbetrieb über die vereinbarte Kalenderzeit; klassische Automatismen endgültig entfernt.
3. Verifikationsregister vollständig und unabhängig prüfbar.

---

## 4. Übernahmeplan (aus der Bestandsaufnahme — ehrlich, ohne Schönfärberei)

| Baustein | Übernahmeform | Ehrliche Anmerkung |
|---|---|---|
| Status-Server (Webhook/Queue/Lease/Reconciliation/Backfill) | **direkt weiterbetrieben + eine additive Erweiterung** | Bleibt auf dem Linux-Server; einziger Eingriff: neue Consumer-Art für die neue Anwendung (V7, nutzerentschieden). Fanout-/Vollständigkeit im Dauerbetrieb bislang unbewiesen; keine Totalebenen-Überwachung — deshalb Gegenstand der Schicht-(a)-Gatter. |
| `ScmWorkOrderPullClient` + Fehlerklassifizierung + Pull-Probe | **direkt** | Reiner HTTP-Client; Token-/Consumer-Registrierung der neuen Art in Schritt 1. |
| Pull-Hintergrunddienst (`ScmSmartWorkOrderPullService`) | **entkoppeln** | AppSettings-/CredentialStore-Bezüge lösen; Fehlersichtbarkeit in eigene Status-Schnittstelle. |
| `ProjectOrchestrationEventStore`/Watermarks/Dedupe/Batching | **als Bibliothek direkt** | Wandert in den eigenen Speicher unter Portabilitäts-Gebot (V1) — übernommene Entity-Modelle bleiben Maßstab. |
| `ProjectOrchestrationSessionManager`/`Host`/Registry | **entkoppeln** | Wertvollster Bestand — EF-Scope-Sharing und App-Lebenszyklus lösen; Turn-Liveness (#603) ungeheilt, wird in Schicht f neu verankert. |
| `OrchestrationMcpServer` (Loopback/Token/Idempotenz/Confirmation) | **entkoppeln** | Transport direkt nutzbar; DB-Kopplung über Scopes lösen. |
| `OrchestrationMcpToolService`-Werkzeuge | **Neubau mit Wissenstransfer** | Vertragsform/Idempotenz/Confirmation/Fehlercodes übernommen; Implementierung neu, mehr-session-fest von Anfang an (V9). |
| ACP-Client (`AcpSession`/`AcpJsonRpcConnection`/Permission-Policy) | **als Bibliothek direkt** | Sauberster Baustein des Bestands. |
| Devin-Backend/LayoutFactory/Isolation/NativeResolver | **entkoppeln** | CredentialStore ist einziger harter App-Bezug; #604 ungeheilt — Restart-Budgetierung/Isolationsprüfung neu verankert (Schicht b). |
| `OrchestrationSkillBridge` | **direkt** | Neu: Spiegelung gegen versionierte Repo-Fassung mit Richtungsregel (V4). |
| `OrchestrationPromptComposer`/Prompt-Vermögenswerte | **als Bibliothek, inhaltlich neu justiert** | DF-1-Verstoß wird in Schicht e beseitigt. |
| EF-SQLite-Datenhaltung | **nicht übernommen in der Kopflos-Phase** | Eigener Speicher (V1); Zusammenführung ist Entscheidung der Schicht i, abgesichert durch das Portabilitäts-Gebot. |
| `AcpTestServer` (simulierter Devin) | **direkt + Erweiterung** | Erweiterung um Stall-/Liveness-Szenarien und Orchestrierer-Verhalten (Schicht b); ergänzt um Fault-Injection im eigenen Stream-Layer. |
| `RecordingOrchestrationAgentBackend` + MCP-Zugangsnaht | **direkt, aus WPF-E2E-Kopplung gelöst** | Testtreiber für Schichten b–d. |
| StatusServer-Testhost (`StatusWebApplicationFactory`) | **direkt** | Ergänzt um die lokale IIS-Produktivinstanz der Simulation. |
| Orchestrierungs-UI der Schritte 13–17 | **Integrationsgut für Schicht j** | Ausrichtung statt ungeprüfter Übernahme; Datenquellen ändern sich in Schicht i. |
| Klassischer Pfad (ScmEventOrchestrator, ConPTY, Prompt-Anhänge) | **nicht übernommen** | Fällt weg; #602 akzeptiert bis zur endgültigen Entfernung in Schicht i. |
| Skill `softwareschmiede-scm-events` | **versioniert ins Repo überführt** (Schritt 0a) | Richtungsregel V4: Benutzerverzeichnis gewinnt, Gegenrichtung nur mit Nutzerbestätigung. |

## 5. Parallelisierungs- und Sequenzierungslogik

**Streng sequenziell:** Schichten a→h in vorgegebener Reihenfolge, Gatter sind strikt — ein nicht erfülltes Gatter führt in die Schichtdiagnose, nicht in die nächste Schicht; dreimaliges Scheitern desselben Gatters führt in die Planrevision (Abschnitt-3-Eskalationslogik).

**Maximal ein Implementierungsschritt gleichzeitig** (V5 mit Positivliste). Die Schritt-0-Teilwerke 0a/0b/0c sind ausdrücklich keine Schicht-Implementierung und dürfen nebeneinander vorbereitet werden.

**Kalenderzeit-Nutzung (statt Totwarten):** Die Positivliste des V5; zusätzlich laufen die **Uhren abgeschlossener Schichten weiter** — der Produktiv-Lesebetrieb der Schicht a wird nicht bei Schichtbeginn b abgerissen, sondern wächst mit, sodass höhere Gatter angelaufene Betriebszeit erben, wo der Nachweisgegenstand unverändert blieb (K3-Logik des V8). **Nicht erlaubt:** Implementierung späterer Schichten „schon mal" parallel — einschließlich Prototyping-Branches und vorbereitender Testinfrastruktur (Positivliste statt Ausrede).

## 6. Simulationsstrategie

1. **Nutzdatenweg (Schritt 0b):** Produktive Webhook-Rohbelege vom Linux-Server, wiederholbar exportiert, lokal eingespielt — unter den dokumentierten Schutzregeln (nur lokale Verarbeitung, eingeschränkte Ablage, Redaktion von Secret-haltigen Inhalten, Löschkonzept).
2. **Zwei Betriebsmodi, klar getrennt:** (a) Simulationsbetrieb (lokale IIS-Instanz, simulierter oder echter Devin) — hier laufen provozierte Ausfälle und Filter-/Batching-Nachweise gefahrlos. (b) Produktivbetrieb über die **eigene Consumer-Art** (V7) — lesend im Sinne von „ohne GitHub-Schreibwirkung" bis Schicht h; Claims/Completions am eigenen Strom sind Teil des Nachweises und dank Consumer-Trennung kollisionsfrei. Schreibwirkung erst ab Schicht h.
3. **Simulierter Devin:** AcpTestServer erweitert um Turn-Stalls, hängende Permission-Requests, stillen Prozess-Tod, MCP-tool-callendes Orchestrierer-Verhalten — wiederholt im Dauerlauf, nicht nur Einzelprobe.
4. **Fault-Injection im eigenen Stream-/Session-Layer** als zweiter, komplementärer Stall-Provokationsweg: Die neue Anwendung kann ihren eigenen ACP-Stream absichtlich abwürgen — prüft die Erkennungsheuristik unter Bedingungen, die der wohlbekannte Simulator nicht erzeugt.
5. **Ehrlichkeitsvorbehalt Erkennungsgüte (L8):** Simulator- und Fault-Injection-Nachweise beweisen die Heilungsmaschinerie; die Erkennungsgüte gegen reale Devin-Stall-Signaturen bleibt offenes Restrisiko im Register und wird in Schicht h durch gezielt provozierten Stall an einer echten Session adressiert.
6. **Umschaltung simuliert→echt** je Schicht als eigener dokumentierter Nachweis, nie implizit.

## 7. Risikoregister

| Risiko | Bekannter Beleg | Gegenmaßnahme je Schicht |
|---|---|---|
| Stiller Totalverlust einer Ebene (36h-Blackout, #602-Muster) | Ingestion/Pull/Turn tot ohne Meldung | Ab Schicht a: Totalebenen-Herzschläge je Kettenglied, handlungsleitende Meldung bei Stillstand; **Kanarien-End-to-end-Sonden** schließen die Ingestions-Blindheit am blackout-erzeugenden Glied (Pull-Endpunkt beweist nicht den Webhook-Eingang — die Sonde beprobt die ganze Kette mit kurzer Alarmtoleranz von wenigen Stunden statt einem Tag); Gatter jeder Schicht weist nach, dass kein Glied unbeobachtet ist. |
| Leer laufender Dauerbetrieb als Scheinnachweis | Kalenderzeit ohne Last beweist fast nichts | Lastquellen-Regel (Abschnitt 3): produktiver Strom plus gesteuerte Selbstläufe mit Mindestereigniszahl/-vielfalt je Gatter; Schicht b mit benanntem synthetischem Startgenerator und ausdrücklicher Idle-Haltung als Nachweisgegenstand. |
| Trunkierte Rohbelege verfälschen Simulation | Server trunkiert Rohpayloads auf 256 KiB (codeverifiziert) | Exportartefakt ist das vollinhaltliche Work-Order-`EventJson`; Trunkierung als dokumentierte Simulationsgrenze, übergroße Datensätze kenntlich (0b); ereignisidentitätsbasierter statt inhaltstreuer Abgleich macht die Grenze verträglich. |
| Turn-Stalls (#603) | Reale Devin-CLI erzeugt nicht-quittierende Turns | Ab Schicht b im Simulator reproduzierbar plus Fault-Injection; ab Schicht f Turn-Liveness als Normalfall mit dokumentierter Fortschritts-Signatur. **Restrisiko Erkennungsgüte** ehrlich im Register geführt, Adressierung in Schicht h (provozierter echter Stall). |
| Isolationsbruch + Neustart-Endlosschleife (#604) | PATH-Verschmutzung; fail-closed erzeugt Loop | Schicht b: Isolationsprüfung vor jedem Start, Startfehler-Budget mit Backoff und Obergrenze, sichtbarer dauerhafter Fehlerzustand; provozierter Isolationsbruch als Gatter-Nachweis. |
| Fanout-/Vollständigkeitslücke (#586-Zusatz) | Backfill nur einmalig verifiziert | Schicht a: wiederholbarer Abgleich nach operationalisierter Spezifikation (0c); **eigene Consumer-Art mit eigenem Backfill-Horizont** (V7). |
| **Skill unversioniert** | Zentrales Vermögenswert nur als Benutzerdatei | Schritt 0a: Repo-Versionierung mit Richtungsregel (V4); blockiert jeden Schichtbeginn bis erledigt. |
| **Gatter-Gesamtdauer** | 19 Tage reine Gatterzeit, 2,5–4 Monate Projektion | Nutzerentscheidung liegt vor („es dauert, so lange es dauert"); Transparenz in Abschnitt 1; **Kalibrierungspunkt nach dem ersten abgeschlossenen a-Gatter** mit realer Messung; Eskalationslogik (3× Scheitern → Planrevision); erbende Uhren abgeschlossener Schichten mildern die Summe. |
| **Reset-Endlosschleife** | Undefinierte Reset-Regel kann jeden höheren Nachweis fragil machen | V8 operationalisiert: K1–K4-Klassifikation, Komponenten-Grenzen, Begründungspflicht bei K2, Patch-Bündelung. |
| **Dauerlauf auf der Arbeitsmaschine** (Nutzerentscheidung) | Neustarts/Updates/Sleep/Nutzerinteraktion, klassischer Parallelbetrieb, Build-/Test-Nebenläufigkeit | V10: Wiederanlauf-Dauerhaftigkeit als eigenes Betriebsszenario (gehört ohnehin zur Zielreife); Autostart ab 0c; nachweisstehende Instanz in eigenem Installationsverzeichnis; K4-Regel: sauberer Wiederanlauf setzt nicht zurück — er ist positiver Härtungsnachweis; Energieeinstellungen organisatorisch vereinbart. |
| **Consumer-Kollision der parallelen Welten** (L1) | Eine Auftragszeile je Consumer-Art; Completion macht Ereignisse unsichtbar | **Gelöst durch V7** (eigene Consumer-Art, nutzerentschieden); kein geteilter Strom, keine wechselseitige Blockade. |
| **Nutzdaten enthalten Sensitive Inhalte** | Private Repo-Inhalte, potenziell gepostete Secrets | Schritt-0b-Schutzregeln: nur lokale Verarbeitung auf dem eigenen Rechner, keine Weitergabe, eingeschränkte Ablage, Redaktion, Löschkonzept. |
| Plugin-/Devin-externe Bewegung | ACP-Verhalten extern beweglich | Simulation puffert; Plugin-Wechsel bleibt bewusste Nutzerentscheidung (kein Code-Fallback). |
| Mehrprozess-/Migrationsrisiko bei Integration | SQLite-Kapselungsannahmen, geteilte WorkItems | In Schicht i verlagert, aber ab Tag eins durch Portabilitäts-Gebot (V1) abgesichert: EF-Core-SQLite, übernommene Entity-Modelle, Migrationsvermerk je neuem Datenmodell als Reviewkriterium. |
| Nutzer-Verfügbarkeit auf dem kritischen Pfad | Gate-Vereinbarungen, Skill-Hoheit, Endanwender-Abnahme | Frühzeitige Gate-Vereinbarung während laufender Implementierung der vorherigen Schicht (Positivliste erlaubt das); Kalibrierungspunkt macht Abhängigkeit sichtbar. |

## 8. Abgrenzung zur alten Welt

**Schritte 18–20 des alten Plans:**

- **Schritt 18 (Endanwender-Abnahme): entfällt** als eigenständiger Schritt — wird erst in Schicht j relevant.
- **Schritt 19 (#604, „In Arbeit"): eingefroren als Implementierung, überführt als Wissen.** Die Ermittlungen werden zuende dokumentiert; die Heilung erfolgt nicht mehr im alten Pfad, sondern ist Tag-eins-Anforderung der Schicht b.
- **Schritt 20 (#603, offen): entfällt als Schritt des alten Plans, überführt als Tag-eins-Anforderung** der Schichten b/f.

**Laufender Live-Test der WPF-Orchestrierung (Schritt 9, Issue #3):** läuft als **Evidenzquelle** weiter, nicht mehr als kritischer Nachweis. Durch die eigene Consumer-Art (V7) besteht **keine technische Kollision** am Ereignisstrom mehr — die alte Welt completed ihren Smart-Stream, die neue Anwendung zieht ihren eigenen V2-Strom; die ursprüngliche Annahme „nur lesend genügt" ist ersetzt durch die korrekte consumer-art-scharfe Trennung. **Verbindliche Deaktivierung der alten WPF-Orchestrierung: vor Beginn der Schicht h** (nicht früher nötig, da die neue Anwendung bis dahin keine Verarbeitungswirkung entfaltet — aber auch nicht später verhandelbar: ab h würden zwei Welten dieselben realen Ereignisse verarbeiten; die Deaktivierung ist Gate-Vorbereitung von h und wird im g-Gatter vorbereitet).

**UI-Schritte 13–17:** Integrationsgut für Schicht j; bis dahin wird nichts weitergebaut (Nicht-Ziel 11.5.2). Die resx-Nacharbeit von Schritt 10 nur für überlebende Oberflächen; Timeline-Restarbeit eingestellt.

**Schritte 1–12, 9b:** real erbrachtes Übernahmegut (Abschnitt 4). Ihre alten Nachweise werden in der neuen Welt **nicht** als Betriebsnachweise anerkannt — die Gatter werden vollständig neu erbracht.

## 9. Verifikationsregister-Konzept

1. **Durable Aufzeichnung je Nachweis:** Register-Eintrag im Repository mit Zeitraum, Konfiguration (Version, Modus, Nutzdatenbestand), Ergebnis, Abweichungen, Belegquellen.
2. **Maschinelle Belege, nicht nachträglich erzählte:** Das Betriebstagebuch (append-only, ab Schritt 0c) ist Belegquelle — ein Nachweis ohne Tagebuchbeleg gilt nicht.
3. **Unabhängige Prüfbarkeit:** Jeder Eintrag benennt den Nachprüfweg (Status-Abfrage, Logabschnitt, GitHub-Abgleich nach der 0c-Spezifikation inkl. ihrer ehrlichen Grenzen bei editierten/gelöschten Kommentaren).
4. **Provozierte Ausfälle sind Protokolle:** Auslösung, Erwartung, Verlauf mit Zeitmarken, Endzustand — inklusive der Fälle, in denen Heilung **nicht** wie erwartet lief (die wertvollsten Einträge). K4-Unterbrechungen (Wirt-Neustarts) werden ebenfalls protokolliert und als Härtungsnachweise verbucht, wenn der Wiederanlauf sauber beherrscht wurde.
5. **Reset- und Klassifikationsbuchhaltung:** Jede K1–K4-Einordnung einer Änderung/Unterbrechung wird mit Begründung registriert — die Reset-Disziplin ist selbst prüfbar.
6. **Fortschreibung:** Ein Registerabschnitt je Schicht; das Register ist Bestandteil jedes Gate-Antrags — einschließlich der Messgrößen des Kalibrierungspunkts nach dem ersten a-Gatter (tatsächliche Dauer, Unterbrechungszählung, Betreuungsaufwand).

---

## 10. Übersichtstabelle

| Schritt | Inhalt | Abhängigkeit | Gatter-Kern |
|---|---|---|---|
| 0a (Vorlauf) | Skill-Versionierung mit Richtungsregel, Projektgerüst | keine | Mini-Abnahme: Skill versioniert, Gerüst meldet Gesundheit selbst |
| 0b (Vorlauf) | Nutzdatenweg: Export, Schutzregeln, lokale Einspielung | keine | Mini-Abnahme: Weg wiederholt, Schutz dokumentiert/eingehalten |
| 0c (Vorlauf) | IIS-Instanz inkl. Consumer-Art-Erweiterung, Nachweisinfrastruktur, Abgleichspezifikation, Autostart | 0a | Mini-Abnahme: 24-h-Probebetrieb aufgezeichnet, Spezifikation vorhanden, Wirt-Neustart-Probe bestanden |
| 1 / Schicht (a) | Zuverlässiger Abruf, eigene Consumer-Art produktiv, Totalebenen-Überwachung, Wiederanlauf-Dauerhaftigkeit | 0a–c | 72 h; Vollständigkeit nach Spezifikation; provozierte Ausfälle inkl. Wirt-Neustart geheilt |
| 2 / Schicht (b) | Session-Start simuliert→echt; Isolation + Restart-Budget; Stall-Szenarien + Fault-Injection | 1 | 72 h simuliert + mind. 48 h echt; provozierter Stall/Isolationsbruch ohne Endlosschleife |
| 3 / Schicht (c) | Filterung/Per-Projekt-Schalter/Batching gegen reale Nutzdaten | 2 | 72 h; Ereignisse zugestellt oder verworfen mit Vermerk; Erkennungs-/Heilungsfristen belegt |
| 4 / Schicht (d) | MCP-Neubau, mehr-session-fester Vertrag (Zweckdimension) | 3 | 48 h; Meldung↔Effekt vollständig; Idempotenz/Confirmation; Zweck-Adressierbarkeit bewiesen |
| 5 / Schicht (e) | Feste Prompts generisch (DF-1–4), Skill-Brücke gegen Repo-Fassung | 4 | 48 h; Transportnachweis; Skill-Kohärenz; Skill-Wechsel mit Fristen und Rollback-Sicherheit |
| 6 / Schicht (f) | ACP-Ausgaben, Turn-Liveness mit Fortschritts-Signatur | 5 | 48 h mit wiederholten Stalls (Simulator + Fault-Injection); Heilung automatisch; Erkennungsgüte-Vorbehalt registriert |
| 7 / Schicht (g) | Orchestrierer-Anbindung, mehr-session-feste Rekonstruktion, staging-Branch Sample-Calculator | 6 | 48 h geschlossener Kreis; Rekonstruktion ohne Verlust/Doppelung, mehr-session-fest |
| 8 / Schicht (h) | Eigenständiges Arbeiten, realer End-to-End; vorher: alte Orchestrierung deaktiviert | 7 | 72 h Realbetrieb; Aufgabe bis PR mit Pre-Release; provozierter echter Stall; Vollständigkeit real |
| 9 / Schicht (i) | Überführung — Persistenz-/Integrationsentscheidung, Entfernung der alten Welt | 8 | 72 h vereinigter Betrieb; Gatter h integriert wiederholt; Migration ohne Verlust/Doppelung |
| 10 / Schicht (j) | UI zuletzt: FA-8, FA-10–17, Zwecksession-Darstellung — mit Endanwender | 9 | Endanwender-Abnahme; AK-9–15/AK-7; Produktivbetrieb; klassische Automatismen endgültig entfernt |

---

## Nutzerentscheidungen am Gatter-Übergang a→b (2026-12-31)

- **Gatter-Kalibrierung:** 48 h für kleinere Schichten, 72 h nur bei Schichten mit neuer Datenfluss-Hauptkette (Schicht b behält wegen der neuen Session-Kette die planmäßigen 72 h simuliert + 48 h echt). Auflage aus dem a-Gatter: im nächsten Gatter die Fehlerklassen `authentifizierung` und `server` gezielt provozieren.
- **ACU-Kostenfrage (vor Schicht g entschieden):** Der Nutzer hat eine Flatrate — die verwendeten Modelle sind unbegrenzt verfügbar, nur mit geringerer Performance. Konsequenz: ACU-Kosten sind **keine** Begrenzungsgröße bei der Ausführungsdichte; Performance-/Qualitätsaspekte der Modellwahl bleiben als einziges Kriterium. Die Ventil-/Drosselungsplanung orientiert sich damit allein an fachlicher Steuerbarkeit, nicht an Kostendeckeln.
