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
