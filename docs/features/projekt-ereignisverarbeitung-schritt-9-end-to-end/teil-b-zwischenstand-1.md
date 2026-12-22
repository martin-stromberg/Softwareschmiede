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
