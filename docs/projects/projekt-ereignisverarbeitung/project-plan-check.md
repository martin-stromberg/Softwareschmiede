# Projektplan-Prüfung: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Geprüfter Plan: `project-plan.md` (Stand 2026-12-21, überarbeitete Fassung mit 8 Schritten, Kette 1 → 2 → 3 → {4,5} → 6 → 7 → 8)
Prüfung: zweite, vollständige Prüfrunde nach umfassender Planüberarbeitung (kein Delta-Check)
Prüfdatum: 2026-12-21, Branch `projekt-ereignisverarbeitung`

## Ergebnis

**Status:** Projektplan vollständig

## Abgleich Anforderung ↔ Entwicklungsschritte

| Anforderung | Abdeckung im Plan | Bewertung |
|---|---|---|
| FA-1 (Eingang/Zwischenspeicherung Status-Server) | Schritt 2 (Fanout-Nachrüstung mit Backfill-Horizont, Token-Verwaltung ohne Fail-Closed-Falle, Sichtbarkeit dauerhafter Fehlerzustände inkl. 4xx am Eingang, AK1–AK5) | vollständig |
| FA-2 (Zuverlässiger Abruf WPF) | Schritt 3 (Probe-Abruf in der Aktivierungszertifizierung, Fehlerklassifizierung transient/permanent, eskalierte statt endlosser Wiederholung, AK1–AK3) | vollständig |
| FA-3 (Korrekte Projektzuordnung) | Schritt 5 (Projektzuordnung mit anwenderseitiger Sichtbarkeit, Konfliktdiagnose-Regressionsschutz, AK5), extern abgesichert durch Schritt 8 AK5 („richtiger Projektbezug") | vollständig |
| FA-4 (Generische Anweisung mit Skill-Verweis) | Schritt 6 (generischer Systemprompt, Verankerung des Ergänzungsprompts, Orchestrierer-Skill-Brücke, dokumentierte Ablagekonvention, AK1–AK3, AK7); kein appseitiges Skill-Authoring gemäß Klarstellung | vollständig |
| FA-5 (Zusammengefasste Meldung) | Schritt 7 (Orchestrierer-Batching, reproduzierende Diagnose, Lückenschluss Sammelfenster/Vorhalt, AK1–AK3); keine Anwendersicht — konform mit der Nutzerklarstellung | vollständig |
| FA-6 (End-to-End-Nachweis Sample-Calculator) | Schritt 8 (staging-Branch, minimaler Pre-Release-Workflow, GitHub-App-Anbindung, Nachweisführung über die gesamte Kette, AK1–AK6) | vollständig |
| FA-7 (Per-Projekt-Schalter) | Schritt 1 (persistierter projektbezogener Filter an der Ingestion, AK1–AK3); Positionierung als erster Schritt vor allen externen Verifikationen | vollständig |
| DF-1/DF-2 (generischer Systemprompt, nur Host-Interaktion) | Schritt 6 erstens + AK1 (testabgesichert) | vollständig |
| DF-3 (Ereignisverhalten nur im anwendereigenen Prompt/Skill) | Schritt 6 zweitens/drittens + AK2/AK3 | vollständig |
| DF-4 (ohne Regelwerk keine Bearbeitung) | Schritt 6 viertens + AK4 (blockierender Aktivierungszustand) | vollständig |

Akzeptanzkriterien der Anforderung:

| AK der Anforderung | Getragen durch | Bewertung |
|---|---|---|
| AK-1 (kein stiller Verlust im Server) | Schritt 2 AK1/AK2/AK5, ergänzt durch Schritt 8 AK4 | getragen |
| AK-2 (zuverlässiger Abruf) | Schritt 3 AK1–AK3, AK6 | getragen |
| AK-3 (richtige Projektzuordnung) | Schritt 5 AK5 (Sichtbarkeit/Regressionsschutz) + Schritt 8 AK5 (externer Nachweis des Projektbezugs) | getragen (Hinweis 1) |
| AK-4 (generische Anweisung, in der Praxis befolgt) | Schritt 6 AK1/AK2/AK7 (lokaler Praxistest) + Schritt 8 AK3 (extern, gesteuert allein durch Ergänzungsprompt/Skill) | getragen |
| AK-5 (zusammengefasste Meldung) | Schritt 7 AK2 + Schritt 8 AK5 | getragen |
| AK-6 (End-to-End, PR mit Pre-Release) | Schritt 8 AK1–AK6 inkl. lokalem Probedurchlauf (AK6) vor der externen Nachweisführung | getragen |

**Nicht-Ziele:** Keine Verletzung festgestellt. UI/UX-Umbau ist ausdrücklich ausgenommen (die Kennzeichnung der Prompt-Anhänge ist zu Recht als angeforderte Ausnahme vermerkt); appseitiges Skill-Authoring und die Worker-Skill-Brücke sind explizit als Nicht-Ziele benannt und in Schritt 6 AK6 sogar negativ abgesichert; kein automatischer Plugin-Fallback (Nutzerentscheidung); SignalR-Reconnect-Flut ausgespart, aber als Nebenrisiko der Nachweisführung benannt; kein Bezug zur Neubeginn-Vision #583 als Vorleistung.

## Abhängigkeitsprüfung

- Kette 1 → 2 → 3 → {4, 5} → 6 → 7 → 8; alle Abhängigkeitsverweise zeigen ausschließlich auf frühere Schritte, keine Zyklen.
- Schritt 1 ohne Abhängigkeiten — konsistent mit seiner Vorlauf-Funktion.
- Schritt 8 hängt direkt von 6 und 7; die Schritte 1–5 sind transitiv über 6 (→ 3, 4, 5 → 2 → 1) abgedeckt — die im Plan angegebene Transitivität stimmt.
- Die parallele Anordnung von 4 und 5 ist in sich stimmig: beide bauen auf der ehrlich gemeldeten Abrufkette (3) auf, kein gegenseitiger fachlicher Bezug, der eine Reihenfolge erzwänge.
- Schritt 7 hängt nur von 6 — vertretbar, da die Batch-Prompts das verankerte Regelwerk tragen müssen (Begründung in Vorgehensentscheidung 9 nachvollziehbar).
- Jede Schrittbeschreibung ist eigenständig verständlich: Ist-Zustand mit Code-Fundstellen, Zielzustand, Ergebnisblöcke und Kriterien sind je Schritt vollständig enthalten; Verweise auf Inventory/plan-review.md sind ergänzende Belege, keine Verständnisvoraussetzung.

## Verifizierbarkeitsprüfung

- Jedes Muss-Akzeptanzkriterium aller acht Schritte trägt eine Verifikationsangabe (`[lokal verifizierbar]` und/oder `[externe Verifikation — …]` mit konkreter Orts-/Zugangsangabe). Kein Kriterium ohne Nachweisangabe gefunden.
- Frühester externer Verifikationsschritt ist konkret benannt: Schritt 2 AK9 (Deployment auf `mstromberg.ddns.net` mit Fanout-Nachrüstungs-Probe, ausdrücklich „nur Ereignisse ab Watermark", unter Verweis auf den bereits vorhandenen Schalter aus Schritt 1).
- Externe Verifikationen mit Verarbeitungswirkung sind abgesichert: Schritt 3 AK6 verweist explizit auf den Schalter; Schritt 8 Teil A verlangt die Schalter-Konfiguration (nur Sample-Calculator freigegeben) vor der Nachweisführung.
- Lokale Vorverifikation für den großen externen Nachweis vorhanden: Schritt 8 AK6 (lokaler Probedurchlauf der gesamten Kette vor der externen Nachweisführung).
- Mischformen sind sauber deklariert: Schritt 6 AK3/AK7 kombinieren lokale Nachweise (Brücken-Mechanik, Prompt-Zusammensetzung) mit konkret benannten externen Ergänzungsverifikationen (reale Agenten-CLI, Testinstallation mit dem echten Skill des Nutzers) — keine Eskalationslücke.

## Kreuzverhör-Behandlungsprüfung

Die Tabelle „Behandlung der Kreuzverhör-Befunde" wurde gegen die tatsächlichen Schritt-Inhalte geprüft — die behaupteten Behandlungen sind jeweils real im Plantext verankert, nicht nur in der Tabelle behauptet:

| Befund | Prüfung der Behandlung |
|---|---|
| K1 (Schalter zu spät) | **Behandelt.** Schalter ist eigener Schritt 1 ohne Abhängigkeiten; alle früheren externen Verifikationspunkte des alten Plans liegen jetzt hinter ihm: Schritt 2 hängt von 1 ab, Schritt 2 AK9 und Schritt 3 AK6 verweisen ausdrücklich auf den Schalter. Die falsche Tatsachenbehauptung ist in Vorgehensentscheidung 1 korrigiert. Der Schalter ist damit vor allen externen Verifikationen mit Verarbeitungswirkung positioniert (Hinweis 2). |
| K2 (kein Backfill-Horizont) | **Behandelt.** Der Cutoff ist als verbindliches Akzeptanzkriterium verankert: Schritt 2 AK2 (Start-Watermark, niemals `RepositoryLinkedUtc`, keine Massenanlage — lokaler Test mit historischem Datenbestand) plus AK3 (dokumentierte Entscheidung zu den verwaisten Erprobungsereignissen). Nutzerentscheidung in Vorgehensentscheidung 2 und Offene-Punkte-Nr. 10 konsistent. |
| M1 (Deployment/Migration/Rollback) | **Behandelt.** Schritt 2 vierter Ergebnisblock + AK6/AK7/AK9: bedarfsausgelöster Update-Trigger (MCP-Endpunkt, Übergangsweg direkter Server-Zugang im Nutzerwortlaut), Abwärtskompatibilität/Backup-Restore-Nachweis zeitlich *vor* dem ersten produktiven Deployment verankert, Schutz der klassischen Nutzung. |
| M2 (falsche Teildiagnose Ergänzungsprompt) | **Behandelt.** Schritt 6 zweitens korrigiert die Diagnose explizit mit Code-Fundstelle (`ProjectOrchestrationSessionHost.cs:913-918`): kein Verlust bei Wiederaufnahme, echter Gap ist die Verankerung; Lösungshebel entsprechend auf Systemprompt/AGENTS.md/Batch-Prompts ausgerichtet. |
| M3 (Turn-Hänger) | **Behandelt.** Turn-Timeout ist explizit gefordert: eigener Ergebnisblock in Schritt 4 plus AK3 (definierte Frist, definierte Behandlung, 19-Minuten-Schaden als reproduzierter Testfall) und AK4 (Watchdog erkennt auch turn-blockierte Hosts). |
| M4 (Endverluste/NotApplicable-Loop) | **Behandelt.** Serverseitige Endverluste: Schritt 2 AK5 (Sichtbarkeit über die 30-Tage-Löschung hinaus). NotApplicable-Loop: Schritt 5 AK4 (endliche, nachvollziehbare Behandlung mit anwendersichtbarem Vermerk); Konsistenz mit der Schalter-Behandlung aus Schritt 1 wird in beiden Schritten hergestellt. |
| M5 (Worker-Skill-Brücke) | **Behandelt.** Entfallen per Nutzerentscheidung; Schritt 6 auf die Orchestrierer-Brücke verschlankt; Nicht-Ziel ergänzt; AK6 sichert das Fehlen negativ ab. |
| M6 (Devin-ACP-Kontingenz) | **Behandelt.** Vorgehensentscheidung 8: Protokoll-Erstbefund als durch #585 gefixt dokumentiert, Kontingenz als bewusste Konfigurationsentscheidung des Nutzers ohne Code-Fallback; Protokoll-Bypass als Beobachtungspunkt der externen Verifikation benannt, begründet kein Kriterium (Nutzerhoheit über das Regelwerk) — nachvollziehbar. |
| Nebenpunkt Koexistenz klassisch/smart | **Behandelt** durch Schritt 3 AK5 (gleichzeitiger Push+Pull-Nachweis, lokal und extern). |
| Nebenpunkt Webhook-Eingang 4xx | **Behandelt** durch Schritt 2 AK5, mit technisch begründetem Vorbehalt (Hinweis 3). |
| Nebenpunkt SignalR-Lograuschen | **Behandelt** als benanntes Nebenrisiko in Schritt 8 inkl. Kompensationsansatz, ohne Scope-Ausweitung. |
| Nebenpunkt Batching klein/zusammenlegen | **Behandelt** — Verschlankung umgesetzt (3 Kriterien), Zusammenlegung erwogen und begründet verworfen (Vorgehensentscheidung 9). |

Die vier offenen Fragen des Kreuzverhörs (Abschnitt 8.3) sind alle durch dokumentierte Nutzerentscheidungen in den Offenen-Punkten 9–12 beantwortet und in die Schritte überführt. **Offene Punkte des Plans: keine verbleibend** — der Abschnitt „Offene Punkte" deklariert den vollständig geklärten Stand und weist jede Entscheidung einem Umsetzungsschritt zu; Stichprobe bestätigt die Zuordnungen.

## Fehlende oder unvollständige Punkte

Keine. Anzahl gefundener Lücken: **0**.

## Hinweise (optional)

1. **AK-3 der Anforderung (positive Zuordnungskorrektheit)** wird nur indirekt getragen: Schritt 5 setzt die bestehende technische Zuordnung als bestätigt korrekt voraus und fordert Sichtbarkeit plus Regressionsschutz; der positive Nachweis des richtigen Projektbezugs erfolgt erst extern in Schritt 8 AK5. Das ist angesichts des verifizierten Ist-Standes vertretbar, aber der Nachweis der Zuordnungskorrektheit selbst ist nirgends ein eigenes lokales Kriterium. Keine Lücke im Sinne der Prüfregeln, da Gesamtabdeckung über Schritt 8 gegeben ist.
2. **Schritt 3 AK6 (externe Aktivierungs-Verifikation)** erfolgt zu einem Zeitpunkt, zu dem der Plugin-Resolver (#587) noch nicht repariert ist (Schritt 5). Der Plan trägt dem stillschweigend dadurch Rechnung, dass zu diesem Zeitpunkt voraussichtlich kein Projekt freigegeben ist (sicherer Default in Schritt 1 AK2, explizite Freigabe erst in Schritt 8 Teil A). Diese implizite Annahme ist plausibel, steht aber nicht als ausdrückliche Bedingung im Schritt-3-Text; eine versehentliche frühe Freigabe eines Testprojekts vor Schritt 5 würde mit dem noch defekten Resolver verarbeitet. Das Restrisiko betrifft ausschließlich freiwillig freigegebene Testprojekte — produktive Repositories sind durch den Schalter geschützt.
3. **4xx-Sichtbarkeit am Webhook-Eingang** (Schritt 2 AK5) ist mit dem Vorbehalt „soweit ohne Eingriff in den anonymen Eingangspfad vertretbar" formuliert — ein weiches Kriterium, dessen Erfüllungsgrad erst im Lifecycle konkret wird. Da der Vorbehalt technisch begründet und die Behandlung dem Kreuzverhör-Nebenpunkt entspricht, ist dies als akzeptable Richtungsvorgabe, nicht als Lücke bewertet.
4. **Schritt 1 AK2** lässt den Ausgangszustand des Schalters für Bestandsprojekte offen („zu entscheiden", Vorschlag: deaktiviert). Das ist eine bewusst in den Lifecycle verlagerte Detailentscheidung mit sicherheitsrelevanter Tragweite — der vorgeschlagene Default ist der sichere, die Offenheit selbst ist dokumentiert und damit keine versteckte Lücke.

---

## Delta-Verifikation nach Schärfung (2026-12-21)

Geprüft: die 5 gemeldeten Kriterien-Schärfungen im aktualisierten `project-plan.md` sowie Referenzintegrität nach der AK-Umnummerierung in Schritt 2.

### Umsetzung der 5 Schärfungen

| # | Schärfung | Befund |
|---|---|---|
| 1 | Update-Trigger zwingend statt „bzw."-Alternative | **Korrekt umgesetzt.** Schritt 2 AK6 (Z. 117): „zwingender Bestandteil dieses Schritts, keine Option"; direkter Server-Zugang nur als Übergang mit pending-verification-Registrierung; Nutzerwortlaut korrekt einbezogen. Umnummerierung in den Kriterien selbst sauber durchgeführt: AK8 = Migration/Rollback (alt AK7), AK9 = Server-Tests grün (alt AK8), AK10 = externe Verifikation (alt AK9) — Inhalte jeweils unverändert korrekt zugeordnet. |
| 2 | Neues AK7: Trigger-Authentifizierung + Bedrohungsbetrachtung | **Korrekt umgesetzt.** Z. 118: Anbindung an bestehende Admin-Auth (oder gleichwertig), dokumentierte Bedrohungsbetrachtung, explizites Nicht-Erfüllen bei offenem Trigger, lokale Verifikation per Server-Tests. Inhaltlich sinnvolle Ergänzung, keine neue Lücke. |
| 3 | Schalter-Default auf Planebene festgelegt | **Korrekt umgesetzt.** Schritt 1 Beschreibung (Z. 83) legt „Bestandsprojekte starten deaktiviert" als Projektleiter-Festlegung mit Opt-in-Logik verbindlich fest; AK2 (Z. 88) entsprechend konkretisiert inkl. Neuanlagen. Der frühere Hinweis 4 dieses Berichts ist damit aufgelöst. |
| 4 | Textunehrlichkeiten korrigiert | **Korrekt umgesetzt.** (a) Schritt 2 „Erstens" (Z. 102) beschreibt nun ehrlich: Nachrüstung nur für nach der Erstregistrierung verpasste Ereignisse; Ereignisse vor Erstregistrierung sind ein ausdrücklich entschiedener, akzeptierter Verlust — konsistent mit AK1/AK2 und der Nutzerentscheidung. (b) Vorgehensentscheidung 9, Bullet zu Schritt 4/5 (Z. 67): ausdrücklich „untereinander unabhängig (parallel durchführbar); die Nummerierung spiegelt keine zwingende Reihenfolge" — konsistent mit der Kette {4,5} in Übersichtstabelle und Abhängigkeitsangaben. |
| 5 | AK5-Weichmacher ersetzt | **Korrekt umgesetzt.** Schritt 2 AK5 (Z. 116): konkrete Zählung und Anzeige abgelehnter Webhook-Zustellungen je Anbindung in der Server-Administration, Eingangspfad unverändert, Fehlerzustand ohne Log-Lektüre auffindbar — kein „soweit vertretbar"-Vorbehalt mehr. Der frühere Hinweis 3 dieses Berichts ist damit aufgelöst. |
| — | M1-Zeile der Behandlungstabelle angepasst | Inhaltlich angepasst (zwingender Trigger, Auth-Anbindung, pending-verification) — aber mit Verweisfehlern, siehe unten. |

### Referenzintegrität nach Umnummerierung

Die Umnummerierung hat **zwei Verweisfehler** in der Kreuzverhör-Behandlungstabelle erzeugt (alle übrigen AK-Verweise im Plan — K2/M3/M4-Zeilen, Schritt-interne Verweise — sind korrekt; es existieren keine weiteren AK-Nummernverweise im Plan):

1. **K1-Zeile (Z. 286):** „Schritt 2 AK9" soll die frühe externe Deployment-Verifikation benennen — die steht nach der Umnummerierung unter **AK10**. AK9 ist jetzt „Bestehende Server-Tests laufen grün", also genau kein externer Verifikationspunkt mit Verarbeitungswirkung. Der Verweis zeigt auf das falsche Kriterium.
2. **M1-Zeile (Z. 288):** Die Nummernliste „AK6/AK7/AK9" ist teilweise falsch bzw. unvollständig. AK6 (Trigger existiert) und AK7 (neu: Trigger-Absicherung) passen; AK9 verweist jetzt jedoch auf die grünen Server-Tests — kein M1-Inhalt. Gleichzeitig fehlen **AK8** (Migration/Rollback vor Deployment — Herzstück von M1, textuell in derselben Zeile zwar benannt) und **AK10** (externe Deployment-Verifikation). Korrekt wäre die Liste AK6/AK7/AK8/AK10.

**Bewertung:** Beide Fehler sind rein redaktionelle Nummernverweise in der Nachweis-Tabelle. Die tabellarisch beschriebenen Behandlungen sind textuell jeweils vollständig und richtig; die operativen Planinhalte (Schritte, Kriterien, Abhängigkeiten) sind unberührt und in sich korrekt — AK10 verweist selbst ausdrücklich auf den Schalter aus Schritt 1, die K1-Schutzarchitektur hängt also nicht am fehlerhaften Tabellenverweis. Es entsteht keine inhaltliche Lücke in Abdeckung, Verifizierbarkeit oder Kreuzverhör-Behandlung. Die Fehler sollten gleichwohl korrigiert werden, da die Tabelle ein gefordertes Nachvollziehbarkeits-Artefakt ist.

### Neue Lücken durch die Schärfungen

Keine. Die Verschärfung von AK6/AK7 (zwingender, authentifizierter Trigger) erhöht den Implementierungsumfang von Schritt 2 moderat, ändert aber weder Abhängigkeiten noch Verifizierbarkeitsstruktur; beide Kriterien sind lokal verifizierbar mit externer Ergänzung. Der festgelegte Schalter-Default schließt eine frühere Offenheit, statt eine neue zu schaffen. Die ehrlichere Nachrüstungs-Beschreibung ist mit den unveränderten Kriterien konsistent.

### Ergebnis der Delta-Verifikation

**Status:** Projektplan vollständig

(mit zwei dokumentierten redaktionellen Verweisfehlern in der Behandlungstabelle — K1-Zeile: AK9 statt AK10; M1-Zeile: AK9 unzutreffend, AK8/AK10 fehlen —, die den Status nicht berühren, aber zeitnah korrigiert werden sollten)

---

## Delta-Verifikation Schritt 9 / FA-8 (2026-12-21)

Geprüft: der neue Schritt 9 (Modernisierter Redesign der Orchestrierungs-Oberflächen via Google Stitch) gegen FA-8 der aktualisierten Anforderung sowie die Konsistenz des Gesamplans nach der Ergänzung.

### 1. FA-8-Abdeckung durch Schritt 9

**Vollständig.** Alle Elemente von FA-8 sind abgedeckt:

- „UIs von Stitch nochmal modern gestalten lassen und mit einfacher UX": Phase 1 (Entwurf mit Google Stitch/MCP, designsystem-konsistent, deutsche Texte, Dark-/Light-Prüfung) + Phase 2 (Umsetzung in WPF/XAML auf vorhandene Projekt-Token) — Ziel „konsistente, verständliche Anordnung" in der Beschreibung und AK3 verankert.
- „als neuer Projektschritt": Schritt 9 ist ein eigenständiger Schritt am Ende der Kette — exakt wie vom Nutzer präzisiert.
- „entscheide selbst, wann umzusetzen": Die Positionierung ist als dokumentierte Projektleiter-Festlegung mit dreifach begründeter Sequenzierungslogik umgesetzt (Vorgehensentscheidung 9, neuer Bullet Z. 71; Offene Punkte Nr. 13) — alle UI-relevanten Elemente erst nach den funktionalen Schritten final, FlaUI-E2E-Nachweis in Schritt 8 läuft nicht auf beweglichem UI-Ziel, UI/UX zweitrangig gegenüber Funktionszuverlässigkeit. Nachvollziehbar und konsistent.
- Randbedingung „keine erfundenen Extras": verbindlich in der Beschreibung (Z. 271) und als testbares AK1 („nachweislich nur existierende oder im Plan vorgesehene Features/Daten") verankert.
- Nutzerkritik-Motivation („einfach nur eingefügt, UX nicht in Ordnung") ist als Ausgangspunkt benannt; der generelle UI/UX-Umbau der übrigen Anwendung bleibt explizit Nicht-Ziel — konform mit der präzisierten Nicht-Ziel-Fassung in requirement.md Abschnitt 8.

### 2. Lifecycle-Tauglichkeit von Schritt 9

**Gegeben.** Die Beschreibung ist eigenständig verständlich: zwei Phasen mit explizitem Gate, benannte Ziel-Oberflächen als Recherche-Grundlage, verbindliche Randbedingungen, Projektregeln (resx de/en, Themes, Guard-Tests, FlaUI) ausdrücklich in Geltung. Alle sechs Akzeptanzkriterien tragen Verifikationsangaben. Die Nutzerabnahme des Entwurfs ist als externe Verifikation registriert (AK1/AK2) und als harter Gate-Punkt vor Phase 2 formuliert; ergänzend ist die externe Sichtprüfung der umgesetzten Oberflächen in AK3 benannt — ein rein lokaler UX-Nachweis wird nicht behauptet, die nicht lokal nachweisbare Kernqualität (subjektive UX-Einfachheit) ist korrekt der externen Nutzerabnahme zugewiesen. Abhängigkeit „8 (transitiv alle)" verweist nur rückwärts, zyklenfrei.

### 3. Konsistenz von Kette und Tabelle

**Gegeben, keine Referenzfehler gefunden:**

- Übersichtstabelle um Zeile 9 ergänzt, Abhängigkeitskette auf **1 → 2 → 3 → {4,5} → 6 → 7 → 8 → 9** aktualisiert (Z. 304/306) — konsistent mit der Schritt-9-Abhängigkeitsangabe.
- Schritt-8-Bullet in der Reihenfolge-Logik präzisiert („zwingend letzter *funktionaler* Schritt", Z. 70) — kein Widerspruch zur neuen Endposition von Schritt 9.
- Nicht-Ziel-Formulierung im Plan (Z. 20) korrekt präzisiert: Redesign der Orchestrierungs-Oberflächen als Ausnahme benannt, genereller Umbau bleibt ausgenommen — deckungsgleich mit der requirement.md-Präzisierung.
- Offene Punkte um Nr. 13 mit Nutzerwortlaut, Randbedingung und Projektleiter-Festlegung inkl. Begründung erweitert — dokumentiert und dem Umsetzungsschritt zugeordnet.
- **Nebenbefund:** Die zwei in der vorigen Delta-Verifikation beanstandeten Verweisfehler sind inzwischen korrigiert — die K1-Zeile verweist jetzt korrekt auf „Schritt 2 AK10", die M1-Zeile korrekt auf „AK6/AK7/AK8/AK10". Die Behandlungstabelle ist damit referenzfehlerfrei.

### 4. Hinweise (redaktionell, nicht statusrelevant)

1. Die Eingaben-Zeile des Plankopfs (Z. 4) nennt weiterhin „FA-1 bis FA-7" — seit der FA-8-Ergänzung müsste sie „FA-1 bis FA-8" lauten. Rein redaktionell, ohne Substanzwirkung.
2. requirement.md selbst trägt zwei Folge-Inkonsistenzen der FA-8-Ergänzung: Abschnitt 7 wurde nicht um ein AK-7 (aus FA-8) erweitert und die Einleitung spricht weiter von „sechs Zielen". Das ist eine anforderungsseitige Redaktionsfrage — für den Plan nicht lückenhaft, da Schritt 9 seine Akzeptanzkriterien vollständig eigenständig trägt und die FA-8-Abdeckung nicht von der AK-Nummerierung der Anforderung abhängt.
3. Die Bereichsliste „Betroffene Bereiche/WPF-Anwendung" in der Übersicht nennt den Redesign-Schritt nicht in der Aufzählung; der Verweis erfolgt über die Nicht-Ziel-Präzisierung und die Schritt-Tabelle. Kosmetisch.

### Ergebnis der Delta-Verifikation

**Status:** Projektplan vollständig

---

## Delta-Verifikation Schritt 8 / FA-9 (2026-12-21)

Geprüft: der neue Schritt 8 (Erstellung des Event-Behandlungs-Skills im Nutzerinterview) gegen FA-9, die Umnummerierung der bisherigen Schritte 8/9 zu 9/10 im gesamten Dokument sowie die Abhängigkeitsstruktur.

### 1. FA-9-Abdeckung durch Schritt 8

**Vollständig.** Alle Elemente von FA-9 sind abgedeckt:

- **Zwingendes Nutzerinterview:** Herzstück des Schritts („Zweitens — das Nutzerinterview"), ausdrücklich nicht durch Agenten-Ableitung ersetzbar, mit konkretem Themenumfang (Verhaltensregeln je Event-Art, Sonderfälle, Kommentar-Semantik, Eskalationswege, Umgang mit gebündelten Ereignissen). AK1 verlangt das dokumentierte Interview als `[externe Verifikation — Nutzerbeteiligung zwingend]` — die nicht delegierbare Nutzeranforderung ist korrekt als externe Verifikation registriert; der Schritt deklariert sich selbst als Gate-Schritt, der nicht autonom abschließbar ist.
- **Nutzerhoheit/Abnahme:** AK3 (Nutzerabnahme des Skill-Inhalts, externe Verifikation) — Abnahme zusätzlich zum Interview, nicht nur implizit.
- **Ablage im Benutzerverzeichnis:** AK2 inkl. ehrlicher Behandlung der Nachweisproblematik (Datei liegt außerhalb des Repos — Nachweis per dokumentiertem Kopie-/Referenz-Protokoll im Lifecycle); Format SKILL.md mit Frontmatter, deutsch, DF-Trennung gewahrt.
- **Positionsvorgabe „vor dem End-to-End-Nachweis":** umgesetzt — Abhängigkeiten 6,7; Schritt 9 hängt von 8 ab; Sequenzierungsbegründung in Vorgehensentscheidung (Z. 70) nachvollziehbar (Mechanik aus 5–7 muss final sein, damit das Interview belastbar ist; Nachweis ohne Skill nicht im Zielbild führbar).
- **Klärungsbedarf „kein appseitiges Skill-Authoring" vs. Erstellung im Projekt:** sauber aufgelöst — Entscheidung 14 präzisiert explizit Entscheidung 4 (einmaliger Erstellungsprozess im Projekt ≠ Skill-Verwaltungsfeature im Produkt); die Nicht-Ziel-Formulierung (Z. 20) ist entsprechend aktualisiert.

### 2. Konsistenz der Umnummerierung

**Keine verwaisten Nummernreferenzen gefunden.** Stichproben-/Volltextprüfung aller Vorkommnisse:

- Nicht-Ziele (Z. 20): Schritt 10/Schritt 9 korrekt. Reihenfolge-Logik (Z. 70–72): alle drei Bullets korrekt umnummeriert inkl. neuer Sequenzierungsbegründung für Schritt 8. Vorgehensentscheidung 8/M6 (Z. 61): „externe Verifikation der Schritte 6 und 9" — korrekt aktualisiert (war zuvor Schritt 8=E2E). Übersichtstabelle: Zeilen 8/9/10 mit korrekten Abhängigkeiten; Kette aktualisiert auf **1 → 2 → 3 → {4,5} → 6 → 7 → 8 → 9 → 10**. Kreuzverhör-Tabelle: SignalR-Nebenpunkt verweist korrekt auf Schritt 9. Entscheidungsdokumentation: Punkte 6/13 aktualisiert (Schritt 9/Schritt 10), Punkt 14 neu und korrekt zugeordnet. Schritt-interne Verweise (z. B. „Schalter aus Schritt 1", „Skill-Brücke aus Schritt 6" in Schritt 8 AK4) unverändert korrekt.

### 3. Abhängigkeiten

**Korrekt und zyklenfrei:** Schritt 8 abhängig von 6, 7 — konsistent mit der Begründung (Mechanik aus Batching/Verankerung/Ablagekonvention muss final sein); Schritt 5 ist transitiv über 6 erreicht. Schritt 9 abhängig von 6, 7, 8 (transitiv 1–5) — die neue Abhängigkeit von 8 ist genau die geforderte Gate-Wirkung (kein E2E-Nachweis ohne Skill). Schritt 10 abhängig von 9 (transitiv alle). Alle Verweise rückwärtsgerichtet.

### 4. Hinweise (redaktionell, nicht statusrelevant)

1. **Plankopf (Z. 4):** „FA-1 bis FA-8" — müsste seit der FA-9-Ergänzung „FA-1 bis FA-9" lauten. Redaktionell.
2. **„Selbst erstellt"-Formulierungen:** Gesamtziel (Z. 12), Vorgehensentscheidung 5 (Z. 46) und Schritt 6 (Z. 198) sprechen weiterhin vom „vom Nutzer selbst erstellten Skill". Nach FA-9/Entscheidung 14 wird die Skill-Datei vom Projektagenten auf Basis des Interviews erstellt und im Benutzerverzeichnis abgelegt. Die Präzisierung ist in Entscheidung 14 ausdrücklich dokumentiert (inkl. Verweis auf Entscheidung 4), sodass ein Auflösungspfad existiert und die operative Ausführung von Schritt 6 unberührt bleibt (Skill-Erstellung ist dort ohnehin kein Inhalt); die wörtlichen Altformulierungen sind aber redaktionell unehrlich geworden und sollten angepasst werden. Ebenso ist Entscheidung 4 in der Klärungsrunde-Liste selbst nicht annotiert — der Verweis existiert nur umgekehrt (14 → 4).
3. **Anforderungsseitig (requirement.md, kein Plan-Mangel):** Abschnitt 7 enthält kein AK-8 aus FA-9 (AK-7 für FA-8 wurde ergänzt, FA-9 blieb ohne Kriterium); die Einleitungen in Z. 14 und Z. 137 sprechen weiter von „sechs Zielen"; die FA-4-Klarstellung beschreibt den Skill unverändert als „vom Nutzer selbst erstellte Datei" ohne Verweis auf die FA-9-Präzisierung. Für den Plan nicht lückenhaft, da Schritt 8 seine Akzeptanzkriterien vollständig eigenständig trägt.

### Ergebnis der Delta-Verifikation

**Status:** Projektplan vollständig
