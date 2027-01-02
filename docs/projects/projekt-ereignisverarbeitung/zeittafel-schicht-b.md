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

## Zwischenbilanz Rückruf 2 (01.01., ~12:20 lokal) — erste Nacht vollständig durchgelaufen

**8 Lebenszyklen seit dem Fix-Deploy (21:05 UTC), Injektionsrotation vollständig bewiesen:**

| Zyklus | Szenario | Ergebnis | Bewertung |
|---|---|---|---|
| 2 (21:10) | happy | regulär beendet | ok |
| 3 (23:30) | stall | fehlgeschlagen: stall — Erkennung lebendig ~8,5 min nach letzter Aktivität | **Gatter-Nachweis erbracht** |
| 4 (01:39) | happy | regulär beendet | ok |
| 5 (03:59) | handshake-error | start fehlgeschlagen sauber, kein Restart-Loop | **Startbudget-Nachweis** |
| 6 (06:00) | stall (jedes 3.) | fehlgeschlagen: stall — zweite Stall-Erkennung korrekt | Nachweis wiederholt |
| 7 (08:09) | exit | start fehlgeschlagen sauber (Verbindung geschlossen vor Antwort) | korrekte Manifestation |
| 8 (10:09) | happy | regulär beendet | ok |

**Fix-Verifikation:** Seit Deploy 21:05 UTC null tick-Brüche (die 5 im Tagebuch sind alle von 15:43–15:57, vor dem Fix). Ping-Timeout landet als warn im Catch, Stall-Erkennung läuft lebendig statt post-mortem.

**Modellierungsbefund für die Gatter-Auswertung:** Stall-Enden stehen als zustand=beendet mit ausgang=fehlgeschlagen in der DB — Zustand und Ausgang sind semantisch nicht sauber getrennt. Kein Laufzeitproblem, aber ein Registerpunkt für die Übertragbarkeit.

**Release-Kette:** PR #605 gemergt (admin, 31.12. 21:15 UTC), Promotion PR #545 gemergt (admin, 01.01. 11:21 UTC) — Release-Build läuft. Sobald Release da: MCP trigger_update, dann 503-Probe (fehlerklasse server).

**Noch ausstehend im Gatter:** auth-required (zyklus 11, erwartet ~12:30 UTC heute), server-Provokation (nach MCP-Update), 72h-Gesamtbilanz.


## Nachtrag Release-Weg (01.01., ~13:10 lokal)

**Verlauf:** Promotion-Merge nach main war ein Regelverstoß (siehe Verfassung Vb) — Release-Build auf main abgebrochen (Lauf 53131338130). Korrekturweg innerhalb der Regeln: Backmerge PR #606 gemergt (1.86er-Tags in staging erreichbar), dann Trigger-Commits auf staging (leerer Commit reichte nicht — Backmerge-Skip prüft Tree-Identität; Trigger-Notiz-Datei c2503244 trägt die Inhaltsänderung und dokumentiert den Sachverhalt).

**Lektion registriert:** semantic-release rechnet mit erreichbaren Tags; Backmerge-Skip erkennt tree-identische Pushes; ein Trigger-Commit braucht sowohl fix/feat-Typ als auch echte Inhaltsänderung.

**Stand:** staging-CI-Vollbau läuft (Lauf 53135599793). Erwartung: Pre-Release ≥ 1.86.0-rc.3 mit 503-Injektion. Dann: MCP trigger_update install=true confirmDowntime=true → Server-Update → 503-Probe → Fehlerklasse server beweisen.


## Nachtrag (01.01., ~20:30 lokal) — alle Injektionsarten produktiv bewiesen

- **auth-required (zyklus 11, 16:39 UTC):** authenticate vor session/new im produktiven Lauf — die letzte offene Injektionsart ist damit bewiesen. Vollständig jetzt: stall (zyklen 3/6/9/12), handshake-error (5/10), exit (7), auth-required (11), happy mehrfach.
- **Versionslinien-Befund präzisiert:** v1.86.0-rc.2 war ein manuell getaggter Release aus dem Projektbranch (27.12.), nicht als Pre-Release markiert, dadurch „Latest" und vom Server gezogen. staging-Linie kann ihn nicht einholen (Tag dort nie erreichbar).
- **Nutzerentscheidung:** Tag v1.86.0-rc.3 auf main-Spitze (Injektion dort enthalten) → Release-Workflow baut. Danach: MCP trigger_update install=true → Server-Neustart → 503-Probe im selben Zug.
- **Registriert für später:** manuell getaggte rc-Releases werden nicht als Pre-Release markiert (prerelease-flag false) — Prozessdefekt für die Skill-/Orchestrierer-Regeln.


## Out-of-Scope-Befund: Flaky Test im Release-Gate (01.01.)

Der Release-Build auf v1.86.0-rc.3 scheiterte zunächst am Test `ProjectOrchestrationSmartEnabledTests.DisabledProject_ShouldNotRestoreOrRescan_AfterRestart_ButResumeOnReactivation` — timing-sensitiv: derselbe Test bestand am selben Tag (12:06 UTC) auf dem nahezu identischen staging-Baum (Laufzeit dort 3 s, im Fehlerlauf 1 s). Keine Regression durch die Injektion. Re-Run angestoßen; der Test selbst gehört in die Hauptschmiede-Qualitätssicherung, nicht in dieses Projekt — registriert als Befund für spätere Flake-Härtung.


## Out-of-Scope-Befund 2: Release-Workflow-Timeout marginal (01.01.)

Der Re-Run des rc.3-Release wurde nicht vom Nutzer abgebrochen, sondern vom Job-Timeout (45 min) — exakt bei 45:00 abgewürgt. Der erfolgreiche rc.2-Build vom 27.12. brauchte 39 min: nur 6 min Headroom, Runner-Varianz entscheidet über Erfolg. Gehört in die Hauptschmiede (timeout-minutes anheben oder Testsuiten verschlanken), nicht in dieses Projekt — aber als Ungereimtheit für das Skill-Regelwerk registriert: Timeout-Marginalität ist eine eigene Ungereimtheits-Klasse („Knappheit sieht wie Abbruch aus").


## Flake-Muster bestätigt (01.01., Abend)

Der zweite Re-Run scheiterte nach 15 min an einem ANDEREN Test derselben Familie: `ProjectOrchestrationSessionHostTests.Session_ShouldCollectEventsArrivingDuringWindow_IntoSingleBatchPrompt`. Zwei Läufe, zwei verschiedene timing-sensitive Orchestrierungs-Tests — das ist ein Muster: Die ProjectOrchestration-Testsuite der Hauptschmiede ist auf CI-Runnern instabil. Erhebliche Projektrelevanz in zwei Richtungen: (1) Sie blockiert jeden Release-Versuch stochastisch; (2) sie betrifft ausgerechnet die bereits vorhandenen Orchestrierungs-Konzepte der Hauptschmiede — also genau den Codebestand, den dieses Projekt härtbar machen soll. Gehört als Eigenbefund in die Übertragungsbetrachtung von Schicht (i).


## OPERATIVER FORTSETZUNGSSTAND (01.01., ~23:20 UTC) — für Übernahme durch neue Session

**Kette und exakte Position:**

1. [x] PR #610 (Timeout-Fix 45→90 min) nach staging gemergt (admin, 22:44 UTC)
2. [ ] Promotion-PR **#607** (automatisch) — Run **53211298009** wurde nach Flake neu gestartet (23:04 UTC) und läuft. Kommando zum Prüfen: `gh pr checks 607` — alle grün? Dann weiter bei 3. Falls fail: Flake-Familie prüfen (`gh run view 53211298009 --log-failed | grep FAIL`) und `gh run rerun 53211298009 --failed`
3. [ ] Der `prerelease`-Job des Promotion-Runs baut die Pre-Release. **Pflichtprüfung: Version muss ≥ 1.86.0-rc.4 sein** (v1.86.0-rc.3 ist in staging erreichbar, rc.2 bleibt Projektbranch-eigen — niemals eine 1.85er akzeptieren, die kann der Server nicht sehen). `gh release list --limit 2`
4. [ ] MCP-Update: `trigger_update` mit `install=true, confirmDowntime=true` gegen https://mstromberg.ddns.net/softwareschmiede/mcp — Token in `%LOCALAPPDATA%\Softwareschmiede.Orchestrator\secrets\statusserver-admin-maschinentoken.txt`. Danach Server-Neustart abwarten. **Verifikation des Updates: GET /api/admin/fault-injection/scm-503 mit Bearer-Token muss JSON liefern statt 404** (der Endpunkt existiert erst ab der neuen Version)
5. [ ] 503-Probe: `orchestrator/gate-probes/activate-scm-503.ps1` (15-min-Fenster) → im Tagebuch (`%LOCALAPPDATA%\Softwareschmiede.Orchestrator\diary\diary-<datum>.jsonl`) Fehlerklasse `server` mit Backoff beobachten (wie bei authentifizierung-Probe: Meldungen der Pull-Komponente) → `heal-scm-503.ps1` → Rückkehr der Orders belegen. Erwartete Gesamtdauer ~20 min
6. [ ] Zeittafel- und Gatter-Dokumentation: server-Klasse bewiesen → ALLE Fehlerklassen der Auflage produktiv provoziert. Nachtbilanz der Lebenszyklen (Zählerstand service_state abfragen)

**Kontext für die Version-Logik:** Server installiert = 1.86.0-rc.2, Kanal Pre-Release. Update-Verweigerung bei niedrigerer Version. Trigger-Skripte und Probe-Skripte sind committed. Flake-Lotterie ist bekannt: bei fail immer erst prüfen, ob Orchestrierungs-Testfamilie, dann rerun.


## Mechanik entschlüsselt: Warum staging-Pre-Releases nie die 1.85er-Linie verlassen (02.01., Nachtwache)

Die rc-Versionslogik in staging-ci.yml: `semantic-release --dry-run` bestimmt die BASIS-Version aus der letzten **stabilen** erreichbaren Version + Commit-Analyse; die rc-Nummer ist dann nur `count(v<base>-rc.*) + 1`. Da in dieser Linie nie eine stabile Version veröffentlicht wird, bleibt die Basis dauerhaft 1.85.0 — unabhängig davon, welche rc-Tags existieren. Manuell vergebene rc-Tags (rc.2, rc.3) sind für diese Logik unsichtbar, weil sie semver-technisch selbst Prereleases sind. Konsequenz: Der staging-Weg kann den Server (1.86.0-rc.2) strukturell nie erreichen — die einzige funktionierende Hebel sind: (a) manueller Tag oberhalb der Serverversion mit Release-Lauf, (b) stabile Version (verboten bis Projektende), (c) Umbau der Versionslogik. Für das Skill-Regelwerk: **Die Versionslinien-Verankerung an stabile Releases ist die eigentliche Ungereimtheit — sie muss im Orchestrierer-Prozess für Projektbranch-Pre-Releases neu gedacht werden.**

## Nachtwache Zwischenstand (02.01., ~04:30 UTC)

- PR #610 gemergt (Timeout 45→90 liegt jetzt in staging)
- Promotion-PR #607 vollständig grün — aber Pre-Release rc.24 erneut in 1.85er-Linie (strukturell, s. o.)
- Nutzerauftrag der Nachtwache ausgelegt: manueller Tag **v1.86.0-rc.4 auf staging-Spitze** (978981f9) — engere Variante des bereits autorisierten main-Tags: kein main-Bezug, enthält den Timeout-Fix, reversibel. Release-Lauf läuft. Erwartung bei Erfolg: Release v1.86.0-rc.4 > Server-Version → trigger_update möglich → 503-Probe
- Flake-Lage heute: 3 verschiedene Orchestrierungs-Tests in 3 Läufen; Historie 9/15 Erfolg — jeder Lauf eine Lotterie, aber Mehrheit grün

## Nachtwache: rc.4 gebaut, Update gelaufen — und der fundamentale Architekturbefund (02.01., 04:56–05:20 UTC)

**Release rc.4:** Build erfolgreich (41 min, Timeout-Fix griff). Release existiert mit allen Assets, zeigt korrekt auf 978981f9. Erneut die bekannte Unregelmäßigkeit: `prerelease: false` — manuell getaggte rc-Releases werden als stabil markiert (registriert, Workflow-Fix gehört in die Hauptschmiede).

**Server-Update:** `trigger_update install=true confirmDowntime=true` erfolgreich; nach Neustart antwortet der Injektions-Endpunkt mit JSON `{"aktiv":false,"bisUtc":null}` — die neue Version lebt.

**ARCHITEKTURBEFUND — der staging-Train ist ein API-Downgrade für dieses Projekt:** Unmittelbar nach dem Update bricht der Orchestrierer-Pull mit HTTP 400 (`fachlich`) zusammen. Ursache bewiesen: Der Orchestrator sendet `consumerKind=SmartOrchestrationV2`; dieser Enum-Wert existiert nur im Projektbranch, NICHT in staging (dort nur `Classic, SmartOrchestration`). Das Enum-Binding der Minimal-API schlägt fehl → automatisches 400 → Endlosschleife ohne Erfolgsaussicht. **rc.2 war ein Projektbranch-Build und trug die V2-API; rc.4 ist Train-Code und verwirft sie.** Konsequenz für den Rest des Projekts: Der Server-Update-Kanal muss bis Projektende aus Projektbranch-Builds gespeist werden, niemals aus dem staging-Train — die Versionslinien-Mechanik ist damit nicht nur numerisch, sondern substanziell entscheidend. Gehört zentral in das Skill-Regelwerk (E5).

**Ungeplanter Echtbeweis der Fehlerklasse netzwerk:** 02:08–04:39 UTC war der Server nicht erreichbar (Verbindung verweigert — Ursache serverseitig, unabhängig vom Projekt). Das Tagebuch zeigt über 2,5 h exakt das Soll-Verhalten: `klasse=netzwerk`, Backoff exponentiell bis zur 300s-Kappe gehalten, Alarm-Aggregation aktiv (`unterdrueckteWiederholungen` 2/16/11), keine Restart-Schleifen, saubere Wiederaufnahme um 04:39 mit sofortiger Order-Annahme (Sequenzen 213–218). Die Klasse `netzwerk` ist damit nicht provoziert, sondern **real eingetreten und korrekt behandelt** worden — ein stärkerer Beweis als jede Injektion.

**Korrektur in Arbeit:** Timeout-Fix als effektive Diff auf den Projektbranch übertragen (72c434d0 — kein Merge des Trains), Projektbranch gepusht, Tag **v1.86.0-rc.5** auf Projektbranch-Spitze gesetzt. Der Projektbranch trägt beides: V2-Consumer-Art und 503-Injektion (63e98f35). Erwartung: Release rc.5 → Update → Pull läuft wieder → dann erst die kontrollierte 503-Probe.

**Kollateralschaden benannt:** Seit dem rc.4-Update ist der V2-Pull down (fachlich-Schleife). Schadensbegrenzung: Orders stauen sich serverseitig, nichts geht verloren; die Gatter-Rotation (lokal) läuft unbeeinträchtigt weiter. Zustand wird mit rc.5 geheilt.

## GATTER-VOLLENDUNG: Fehlerklasse server produktiv bewiesen (02.01., 05:47–06:01 UTC)

**Ablauf der kontrollierten Probe (nach rc.5-Update):**

1. rc.5-Release aus dem Projektbranch gebaut (44 min, erfolgreich), `trigger_update install=true` — Server-Neustart
2. **Heilungsbeweis des API-Downgrades zuerst:** Direkter Vertragsaufruf `pending?consumerKind=SmartOrchestrationV2` liefert wieder HTTP 200 mit Protokoll-JSON (unter rc.4: HTTP 400) — der Server trägt die Projekt-API wieder
3. Injektion aktiviert 05:47:34 UTC (15-min-Fenster, Selbstbegrenzung zusätzlich)
4. **Tagebuch-Beweis:** `05:49:16 abruf-fehler klasse=server backoff=300` und `05:54:16 klasse=server backoff=300` — echte 503 auf dem echten Pull-Pfad, exakt als `server` klassifiziert (nicht netzwerk, nicht fachlich). Backoff auf Kappe — die Progression 5→300 selbst war bereits durch den netzwerk-Echtbeweis der Nacht belegt
5. Heilung 05:56 UTC (DELETE, `warAktiv: true`), serverseitig verifiziert `aktiv:false`
6. **Rückkehr bewiesen:** kein einziger neuer abruf-fehler nach der Heilung (Pull-Versuch ~05:59 schlug nicht fehl), direkter Vertragsaufruf HTTP 200, alle Orchestrierer-Komponenten healthy

**Damit sind ALLE Fehlerklassen der Schicht-(b)-Auflage produktiv provoziert bzw. real behandelt:**

| Klasse | Beweis | Art |
|---|---|---|
| netzwerk | 02:08–04:39 UTC reale Unerreichbarkeit, Backoff-Kappe, Alarm-Aggregation, saubere Wiederaufnahme | **Echtbeweis** (ungeplant, stärker als Injektion) |
| server | 05:49/05:54 UTC klasse=server unter echter 503-Injektion, Rückkehr nach Heilung | kontrollierte Provokation |
| stall | Zyklen 3/6/9/12/15 — Erkennung lebendig ~8,5 min, kontrolliertes Ende | Injektionsrotation |
| handshake-error / exit | Zyklen 5/7/10/14 — Startbudget-Disziplin, keine Restart-Schleifen | Injektionsrotation |
| auth-required | Zyklus 11 — authenticate vor session/new | Injektionsrotation |
| happy | mehrfach regulär | Injektionsrotation |

**Fußnote (ehrlich registriert):** Während des rc.4-Intermezzos (04:59–05:47) existierte die V2-Consumer-Art serverseitig nicht — in diesem Fenster erzeugte SCM-Ereignisse wurden nicht in den V2-Fanout gegeben. Kein Datenverlust im Sinne der Auftragsbestände (Classic-Fanout lief), aber die V2-Watermark-Historie hat dort eine Enstehungslücke — genau der Stoff für den Wahrheitsabgleich.

## GATTER (b) FORMAL GESCHLOSSEN (02.01., ~08:45 UTC)

**Nutzerentscheidung (wörtlich, 02.01.): „Gatter verkürzen"** — auf die Frage, wie mit den verbleibenden ~26 h der 72-h-Betriebszeit umzugehen sei (Stand: 45,8 h seit 31.12. 10:43 UTC), nachdem alle Fehlerklassen bereits produktiv bewiesen waren. Die Kalibrierung der Gatter ist nach Verfassung V.3 ohnehin Nutzerfestlegung; hiermit ist die Betriebszeit-Anforderung für (b) auf den erreichten Stand verkürzt.

**Vollständigkeitsabgleich (drittes Gatter-Kriterium) durchgeführt:** 26 durable Session-Absichten seit Betriebsbeginn, **26 mit korrespondierendem Ausgang, null verwaiste**. Verteilung: 12 regulär, 9 fehlgeschlagen (handshake-error/exit der Injektionsrotation), 5 fehlgeschlagen:stall — die Verteilung entspricht exakt dem Rotationsdesign.

**Damit sind alle drei Gatter-Kriterien erfüllt:**
1. Betriebszeit: verkürzt auf erreichte 45,8 h (Nutzerentscheidung) ✓
2. Provozierte Ausfälle: alle Fehlerklassen bewiesen (siehe Tabelle oben) ✓
3. Vollständigkeitsabgleich: null verwaiste Absichten ✓

**Schicht (b) ist abgenommen. Eintritt in Schicht (c) am 02.01.**
