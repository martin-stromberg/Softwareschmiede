# Zeittafel Schicht (b) — Gatter-Betrieb und Rückrufe

Stand: **2026-12-31 19:50 lokal** (UTC+1). Diese Datei ist die verbindliche Zeitplanung
für das laufende Gatter. **Jede neue Session liest sie zuerst** und prüft, welche
Zeilen fällig oder überfällig sind. Der Nutzer stößt Sessions zu den Rückruf-Zeiten an —
oder jederzeit, wenn er selbst etwas sieht.

## Legende

- **Rückruf** = der Nutzer startet eine Session mit „weiter am Projekt Ereignisverarbeitung,
  lies die Zeittafel"
- **autonom** = die Maschine tut es ohne uns; wir prüfen nur das Ergebnis
- Alle Zeiten lokal (UTC+1), Datum jeweils wie angegeben

## Zeitplan

| Zeitpunkt | Aktion | Typ | Nachweis/Artefakt |
|---|---|---|---|
| 31.12. ~20:00 | Erster vollständiger regularer Lebenszyklus beendet (Zyklus 1–3 bereits `beendet` in SQLite belegt) | autonom, erledigt | `session_intents` |
| 31.12. abends | Stall-Injektion-Zyklen laufen in der 2h-Rotation; Stall-Erkennung ≤8 min + Neustart müssen im Tagebuch erscheinen | autonom | diary `stall erkannt` |
| **31.12. 22:00** | **Rückruf 1**: Zwischenstand prüfen — Stall-Nachweise im Tagebuch? PR #605 CI-Stand? Ggf. CI-Failures diagnostizieren | Rückruf | Tagebuch + gh |
| 01.01. morgens | PR #605 sollte gemerged sein (staging-CI + eventuelle Reviews) — falls nicht: Ursache angehen | Rückruf-fällig spätestens hier | gh |
| **01.01. 10:00** | **Rückruf 2**: PR-Merge treiben (staging → main Promotion), Release-Build beobachten (~30-45 min). Sobald Release-Asset `statusserver-update.json` existiert: **MCP `trigger_update` mit `install=true`, `confirmDowntime=true`** aufrufen (Token liegt in `%LOCALAPPDATA%\Softwareschmiede.Orchestrator\secrets\statusserver-admin-maschinentoken.txt`; Pfad bereits mit `install=false` verprobt) | Rückruf | gh releases + MCP |
| 01.01. nach Release | 503-Injektion scharf schalten: `POST /api/admin/fault-injection/scm-503?durationMinutes=30` mit Admin-Maschinentoken → Pull muss `server` klassifizieren → DELETE heilt → Rückkehr belegen. Danach: **Auflage aus Schicht (a) vollständig erfüllt** (authentifizierung + server beide provoziert) | Rückruf-Folge | probe-log + diary |
| **01.01. 18:00** | **Rückruf 3**: Gatter-Zwischenbilanz — wie viele volle Lebenszyklen? Waisen? Stalls erkannt und korrekt behandelt? Backoff-Budgets sichtbar? | Rückruf | SQLite + diary |
| 02.01. | Real-Devin-Stufe vorbereiten: `DevinNativeExecutableResolver`/`DevinOrchestrationLayoutFactory` in den Orchestrator übernehmen, CredentialStore-Abhängigkeit durch schmale Konfiguration ersetzen, ersten echten Devin-Lebenszyklus manuell beaufsichtigt starten | Rückruf-Arbeitssession | entwurf-schicht-b.md B2/B7 |
| **02.01. 12:00** | **Rückruf 4**: Real-Devin-Vorbereitung treiben | Rückruf | |
| 03.01. ~11:00 | Ende 72h-Simulationsfenster (Start faktisch 31.12. ~11:00 mit erstem Lebenszyklus). Gatter-Auswertung simuliert: ≥30 volle Lebenszyklen? 0 verwaiste Absichten? Stalls ≤10 min erkannt? | Rückruf-Auswertung | abnahme-Artefakt |
| 03.01. ff. | 48h-Echt-Devin-Fenster: ≥3 echte Lebenszyklen beaufsichtigen | Rückruf täglich | |
| ~05.01. | **Gatter-Abnahme Schicht (b)**: Maschinenbericht + unabhängige Auswertung wie bei Schicht (a) | Rückruf | `abnahme-gatter-schicht-b.md` |

## Bekannte Defekte und Beobachtungen (Stand 31.12. 19:50)

1. **Zykluszähler prozessflüchtig**: Der Generator zählt `_zyklusZaehler` im Prozess —
   nach jedem Redeploy beginnt die Injektions-Rotation von vorn. Folge: Stall/Handshake-/
   Auth-Injektionen rotieren nicht wie geplant über das Gatter. **Zu beheben: Zähler durable
   im `service_state` persistieren.** Priorität hoch, kleine Änderung.
2. Waisen durch Redeploys sind erwartetes Verhalten und korrekt korreliert — keine Defekte.
3. Zyklen 1–3 regulär abgeschlossen (`beendet: lebenszyklus regulär abgeschlossen`) —
   der Kern-Nachweis des Idle-Lebenszyklus steht bereits.

## Offene Schicht-(b)-Bausteine außerhalb der Zeittafel

- DevinNativeExecutableResolver/DevinOrchestrationLayoutFactory-Übernahme (B2 Rest)
- Echtes Devin: erste beaufsichtigte Lebenszyklen (B7)
- Gatter-Bericht-Erweiterung der Maschine um Session-Statistik (N4 aus dem Entwurf)
- Defekt 1 oben (durable Zykluszählung)

## Offene Nutzerentscheidungen

1. **EF-Core-Umstellung — ENTSCHIEDEN 2026-12-31:** Option (a), Umstellung bei nächster
   Schema-Erweiterung. Konsequenz für jede Session: Die nächste fällige Schema-Änderung
   am Orchestrator-Speicher ist zugleich die EF-Core-Migration des Bestands — kein neues
   handgeschriebenes SQL mehr.

## Regeln für jede Session

0. **Zuerst `zielverfassung.md` lesen** — vor dieser Zeittafel, vor jedem Plan. Die Verfassung ist die verbindliche Spitze; bei Konflikt gewinnt sie.
1. Diese Datei zuerst lesen; fällige/überfällige Zeilen sofort abarbeiten.
2. Nach jeder Aktion die Zeile als erledigt markieren (Häkchen + Beleg-Link/Zeit).
3. Neue fällige Zeitpunkte werden beim Auftreten sofort hier ergänzt — die Zeittafel
   ist das einzige Gedächtnis über Session-Grenzen hinweg.
4. Der Nutzer muss nie gefragt werden „ob weitergemacht werden soll" — die Tabelle
   sagt, was fällig ist.

## Nachtrag Rückruf 1 (31.12., 22:00 lokal) — Befunde

1. **Stall-Defekt gefunden und behoben (commit 22677d3d):** Der erste Stall-Zyklus (15:38 UTC) zeigte einen echten Defekt statt eines Nachweises — Ping-Timeout-OCE umging die Stall-Erkennung (Catch-Filter) und zerriss den Tick; belegt durch fünf tick-Brüche im 3min20s-Raster. Fix deployed (PID 53864). **Echte Verifikation: Zyklus 3 heute Nacht ~23:10 UTC** — Erwartung: stall erkannt ≤ ~10 min nach Stall-Beginn, Ausgang fehlgeschlagen: stall, kein tick-Bruch.
2. **PR #605 blockiert durch Review-Pflicht:** Alle Checks grün, aber Branch-Schutz verlangt REVIEW_REQUIRED — der Nutzer muss approven (oder admin-merge freigeben). Danach: Promotion staging→main, Release, MCP-Update, 503-Probe.
3. **Zähler-Manipulation registriert:** zykluszaehler wurde manuell auf 2 gesetzt, erwischte den laufenden Zyklus aber nicht mehr — Zyklus 2 läuft als happy, Zyklus 3 um ~23:10 UTC wird stall.
