# Teil B — Zwischenstand 1: Erste reale Kette (2026-12-22)

## Zeitlinie (aus Beobachtungsprotokoll, UTC)

| Zeit | Ereignis |
|---|---|
| 15:02:37 | Issue #1 angelegt → Webhook |
| 15:03:29 | Ingest lokal (**52,5 s** Webhook→Ingest) |
| 15:03:31 | Orchestrierer-Session `like-snipe` gestartet (devin-acp) |
| 15:04:16 | Aufgabe angelegt (Branch-Basis staging, ACP-Session `enshrined-plum`) |
| 15:04:19 | `start_issue_task` Success — Orchestrierer hat selbständig die Aufgabe gestartet |
| 15:04:46 | Ereignis `Completed` — Issue→Completed gesamt **2:09 min** |

**Funktionsnachweise erbracht:** komplette Kette Webhook→Server→Fanout→Pull→Host→MCP→Aufgabe; Skill-Brücke (Skill wurde invoked — AK7-Verhaltensnachweis erstmals real); Idempotenz bei Duplikat-Zustellung (Orchestrierer erkannte das Duplikat begründet und verzichtete auf Doppelaktion); Negativprobe lebt (3× `ingestion_project_disabled` rejected für andere Projekte im selben Zeitraum).

## ZENTRALER BEFUND: GitHub-Schreiblücke des Orchestrierers (nachweis-blockierend für Teile des Skills)

Der Orchestrierer erkannte die Aufbereitungspflicht, konnte sie aber nicht ausführen: **Die MCP-Vertragsfläche hat keinerlei GitHub-Schreibwerkzeuge** — kein Kommentar, kein Body-Edit, keine Zuweisung, keine Reaktion. Betroffene Skill-Regeln: Aufbereitung (Neuanlage), Selbstzuweisung (Rahmenauftrag), Reaktions-Icons, Kommentardisziplin, **Eskalation an den Nutzer bei technischen Blockern**. Der Orchestrierer rationalisierte transparent und regelkonform („Analyse erfolgt im Lifecycle der Aufgabenbearbeitung") — kein Modellungehorsam, sondern Kapazitätslücke.

**Nebenbefund:** Die geforderte Tabellendatei `orchestration-events.md` kollidiert mit dem Host-Vertrag (keine Dateiaktionen) — der Orchestrierer hat den Konflikt selbst erkannt und korrekt aufgelöst (Host-Vertrag geht vor). Klärungsbedarf: entweder Dateizugriff im Session-Workspace erlauben oder Skill-Regel anpassen.

**Robustheitsbefund:** `list_project_events` mit `includeRawPayload=false` bettet RawPayload trotzdem ein → abgeschnittene Ausgaben; der Orchestrierer musste mit afterSequence-Trickserei arbeiten.

**NUTZERENTSCHEIDUNG 2026-12-22: MCP-Vertrag erweitern** — neue auditierte, bestätigungsgeschützte GitHub-Schreibwerkzeuge (comment/react/assign/edit_body), projektgebunden, als softwarewerkstatt-Account. Wird als neuer Entwicklungsschritt eingeplant.

## Weitere Beobachtungen

- Workersession läuft (Heartbeat frisch, LaufStatus WartetAufEingabe — ACP-Zwischenzustand, beobachten)
- `IssueAufbereitungAktiv=0` am Repo-Datensatz — klassisches Flag, im Smart-Modus ohne Funktion, aber erklärungsbedürftig für die Aufbereitungserwartung
- Transkript-Fragmentierung erschwert die Auswertung (bekannt, UI-Schritt 10)

---

## Nachtrag 2026-12-22 (abends): Diagnose Initialprompt-Bruchstelle + Nutzerentscheidungen

### Beobachtungsbefund Workersession Issue #1

Die ACP-Session des Workers (`enshrined-plum`) war seit dem Start um 15:04 UTC komplett untaetig:
keine neue Datei im Klon, keine GitHub-Aktivitaet, CPU praktisch null, `LastActivityUtc=NULL` in der DB.
Keine interaktive Nachfrage vorhanden — der Agent hatte schlicht nie etwas zu tun bekommen.

### Diagnose-Ergebnis (unabhaengiger Diagnose-Agent)

Die Workersession hat **nie einen Prompt erhalten** — nicht wegen eines Transportfehlers
(ACP-Handshake inkl. session/new war nachweislich erfolgreich, sonst waere der Prozess nach dem
15s-Handshake-Timeout gekillt worden), sondern weil **niemand den initialen Arbeitsauftrag komponiert**:
`start_issue_task` startet nur Prozess+Handshake. Initialprompts kamen historisch ausschliesslich
aus der klassischen SCM-Ingestion (Assignment/Trigger-Keyword) — eine implizite Quersubvention,
die bei orchestrierten Projekten ohne klassische Trigger reisst. Sample-Calculator Issue #1 erzeugte
kein klassisches ScmIncomingEvent (kein Assignment, kein Keyword) → keine Ereigniszeile → kein Prompt.
Der Orchestrierer haette `send_prompt` selbst aufrufen muessen, wurde aber weder durch Vertrag noch
Skill darauf hingewiesen; die Werkzeugbeschreibung versprach sogar irrefuehrend „stoesst ihre
Verarbeitung an". Er schloss regelkonform: „no further action is needed".
Die periodischen `sse stream error` in den devin-Logs: Rauschen externer MCP-Server (finance/stitch),
nicht ursaechlich — die Softwareschmiede-ACP-Verbindung ist reines NDJSON-stdio.
Teilweise Gegenbefund zur Altsessions-These: 49 von 50 wartenden Devin-Instruction-Aufgaben haben
gesetztes LastActivityUtc — sie erhielten initial Prompts und warten (formal) normal auf Folgeereignisse.

### Nutzerentscheidungen (2026-12-22 abends)

1. **Initialprompt-Zustellung**: Der Orchestrierer muss die Steuerung letztlich selbst veranlassen —
   nicht an einzelne Events gekoppelt, kein Host-Automatismus. Ihm muss stattdessen erklaert werden,
   dass KI-Sessions ueber die Schnittstelle gesteuert werden koennen und er dadurch
   Aufgabenausfuehrungen delegieren kann. Umgesetzt als Scope-Erweiterung von Schritt 9b
   (Werkzeugbeschreibungen korrigiert, Systemprompt erklaert Delegation, Skill ergaenzt).
2. **Live-Lauf**: KEIN manueller Anstoss (keine manuelle Zuweisung von Issue #1). Die Kette bleibt
   blockiert, bis der Fix installiert ist — dann authentischer Vollautomatik-Nachweis mit frischem Issue.
3. E2E-Test `ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E`: pre-existing/umgebungsbedingt
   dokumentiert; in der finalen sauberen 9b-Lane gruen — fruehere Rotlaeufe entstanden unter den in
   CLAUDE.md beschriebenen Sandbox-Korruptionsbedingungen.

### Stand der Nachweisfuehrung

| Teilstrecke | Status |
|---|---|
| Webhook → Server → Pull → Ingest | nachgewiesen (52 s) |
| Orchestrierer-Session, Skill-Bruecke, MCP-Nutzung | nachgewiesen, inkl. Idempotenz + Negativprobe |
| Orchestrierer → Aufgabenanlage/Start | technisch nachgewiesen; Skill-Abweichung durch Werkzeugluecke (→ 9b, umgesetzt) |
| Aufgabenstart → Agent arbeitet | gebrochen — Root Cause diagnostiziert, Fix in 9b implementiert, Installation ausstehend |
| Implementierung → PR → Pre-Release | blockiert dahinter; Nachweis nach Installation des neuen Stands mit frischem Issue |

---

## Nachtrag 2 — 2026-12-22 spaet: Erster authentischer Lauf mit rc.19 (Teilnachweis)

### Installation und Wiederanlauf

Installation auf rc.19 durch Anwender (21:08). Orchestrierungs-Session fortgesetzt mit neuem
Vertrag (18 Werkzeuge) — Wiederanlauf-Prompt verlangte Fortsetzung ohne Wiederholung.
Die Collaborator-Einladung fuer softwarewerkstatt am Sample-Calculator (seit 20.12. pending!)
wurde durch den Anwender angenommen — Betriebsvoraussetzung, die im Bootstrap gefehlt hatte.

### Nachgewiesen

- **Delegation funktioniert vollstaendig**: start_cli + send_prompt mit Bestaetigungsrundtrip;
  der Arbeitsauftrag war mustergueltig (vollstaendiger Issue-Kontext, lifecycle-Pflicht,
  PR gegen staging, Closes #1, kein Selbst-Merge, Blocker-Anweisung). Worker lief erstmals
  echt (LastActivityUtc gesetzt, LaufStatus Laeuft).
- **Worker-Lane mustergueltig**: requirement → inventory → plan → plan-check → Planungscommit
  → Implementierung (.NET/C#, net10.0, begruendete Technologie-Wahl, Drei-Schichten-Architektur).
- **Ledger**: Idempotenz-Behandlung korrekt (v1/v2-Retry nach IDEMPOTENCY_CONFLICT).
- **Bestaetigungsschranke**: CONFIRMATION_REQUIRED-Rundtrip wie entworfen.

### Befunde dieses Laufs

1. **Kontaminierter Alt-Zustand bestimmt das Verhalten**: Der Sprung in die Umsetzung war vor
   dem Fix bereits vollzogen; die fortgesetzte Session konnte die Sequenz nicht rueckwaerts
   korrigieren. Nutzerkritik zu Recht — aber kein Modell-/Vertragsversagen des neuen Stands.
2. **Reevaluierungs-Luecke in Reinform**: Nach der Permission-Bereinigung (~20:20) kein einziger
   Retry der Schreibaktionen — nichts weckt den Orchestrierer. Schaerft die bereits registrierte
   Ping-Ereignis-Anforderung. (Die gemergte Schritt-11-Zustandskonsistenz adressiert genau das,
   greift aber erst in neuen Sessions.)
3. **Schema-Friktion**: 6 VALIDATION_FAILED-Iterationen beim Raten der Parameternamen —
   als Issue #595 registriert.
4. **Worker-Qualitaetsbefunde** (Pruefsteine fuer die System-Review-Gates): Solution heisst
   Softwareschmiede.sln im Taschenrechner-Repo, Class1.cs-Template-Rest, .gitignore fehlte im
   Planungscommit.
5. **Transkript-Stream**: Fragmente versetzt/verzahnt — Datenqualitaetsbefund fuer Schritt 10.
6. **Ingestion-Rauschen**: ~alle 10min rejected-Eintrag deaktivierter Projekte — Audit-Noise.

### Offene Nachweispunkte

PR-Begleitung/Zwei-Phasen-Bearbeitung, erfolgreiche GitHub-Schreibwirkungen, CI-Umgang,
Pre-Release — Beobachtung laeuft (Phase 3).

### Korrigierte Nachweisstrategie (Anwenderentscheidung 2026-12-22 spaet)

ENTFAELLT die Idee, Issue #1 zu verwerfen und stattdessen ein frisches Issue #2 als Nachweisobjekt
zu nutzen. Der Anwender entschied: Issue #1 soll zu Ende orchestriert werden — der kontaminierte
Zustand ist der reale Pruefstein fuer die Fortsetzungsfaehigkeit halbfertiger Aufgaben, also genau
fuer die Schritt-11-Zustandskonsistenz unter echten Bedingungen. Ablauf der weiteren Nachweisfuehrung:

1. Abwarten, ob der Worker den PR gegen staging erstellt (mit Closes #1)
2. Pruefen, ob die PR-Pruefung/Review-Phase greift (Zwei-Phasen-Bearbeitung) und der Merge gegen staging erfolgt
3. Nach Installation des naechsten Releases (Schritte 10+11) und Wiederanlauf der Orchestrierungs-Session:
   Erwartung ist Zustandsrekonstruktion mit erkannter Inkonsistenz (in Umsetzung ohne Aufbereitung/
   Uebernahme) und Rekonsiliation — verspaetete Aufbereitung, Selbstzuweisung, transparente Dokumentation
4. Ein frisches Issue #2 kann danach zusaetzlich den sauberen Pfad von Anfang an beweisen
   (z. B. die geplante Division-durch-null-Behandlung, E3)

### Nachtrag 3 — CI-Beobachtungen PR #596 und Permission-Verhungern (2026-12-22/23)

1. **Kulturblinde Testsuite (behoben, `2cd95b0b`):** Die erste echte Lokalisierung (Schritt 10) enttarnte hartkodiert-deutsche Erwartungen; CI-Runner (en-US) erhielten englische Satelliten. Fix: Testassembly pinned de-DE + `SOFTWARESCHMIEDE_TEST_CULTURE`-Override. Unter erzwungenen CI-Bedingungen reproduziert (11 Fehler), gepinnt volle Lane 3943 grün.
2. **Timing-Flake `RunningHost_ShouldPauseEventDelivery_WhenDisabled_...`:** In CI-Runde 2 rot, in Runde 1 mit identischem Produktionscode grün (zwischen den Runden änderte sich ausschließlich der Kultur-Pinning). Inhärente Zeitabhängigkeit (asynchrone Ereigniszustellung im Rennen mit der Deaktivierung). Als Flake dokumentiert; strukturelle Entschärfung ist ein eigener Vorgang, kein Blocker für #596.
3. **Permission-Verhungern headless Sessions (Issue #598, zentraler Systembefund):** Worker `rogue-mollusk` verhungerte 21:54Z an `exit_plan_mode`-Permission (`ForceAsk`, kein Abonnent außerhalb der UI). Erklärt den Altbestand der `WartetAufEingabe`-Sessions: klassischer Betrieb funktionierte nur durch persönliches Durchklicken des Anwenders. Manuell entblockt (bypass) — Session lief sofort weiter. Fix ist Designfrage (Permission-Mode beim Worker-Start, Auto-Response-Pfad, Beobachtbarkeit).
