# Schritt 8 — Unabhängige Abnahmeprüfung

Prüfer: unabhängiger Abnahme-Agent (nicht der Ersteller)
Datum: 2026-12-22, Branch `projekt-ereignisverarbeitung-schritt-8-event-skill`; Erstprüfung HEAD 5928f7a4, Re-Prüfung HEAD c40a0373
Geprüfte Artefakte: `interview.md`, `interview-faktenbasis.md`, `skill-entwurf/SKILL.md` (71 Zeilen, vollständig Zeile für Zeile gelesen), `ergebnis.md`, Benutzerverzeichnis-Datei `C:\Users\Martin\.agents\skills\softwareschmiede-scm-events\SKILL.md` (direkt gelesen), `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationSkillBridge.cs` (vollständig), `project-plan.md` Schritt 8.

## Urteil: **Abgenommen** (finale Re-Prüfung 2026-12-22, HEAD c40a0373)

Erstprüfung (HEAD 5928f7a4): **nicht abgenommen** wegen zweier dokumentarischer Befunde B1/B2 — die fachliche Substanz (Interview-Konformität, Format, DF-Trennung, Brücken-Kompatibilität, AK5) war bereits in der Erstprüfung vollständig erfüllt.

Re-Prüfung der Korrekturen (Commit c40a0373): **Beide Befunde sind behoben.**

- **B1 behoben:** `ergebnis.md:4` ist präzisiert — die Falschbehauptung „keine Agenten-Ableitung" ist ersetzt durch die zutreffende Darstellung (Inhaltsermittlung durch den Nutzer; genau eine abgeleitete Regel, transparent offengelegt, nicht beanstandet). Der neue Protokoll-Nachtrag in `interview.md` dokumentiert die Offenlegung konkret und wortnah (inkl. des tatsächlichen Offenlegungswortlauts und des ausdrücklichen Änderungsangebots an den Nutzer) — die interne Beleglage zu AK1 ist jetzt konsistent und widerspruchsfrei.
- **B2 behoben:** Der Protokoll-Nachtrag beantwortet die in Runde 1 als offen ausgewiesene Übergangsfrage ehrlich und ohne Beschönigung: Es wird nicht eine nie stattgefundene Nutzerantwort behauptet, sondern korrekt dokumentiert, dass die Übergangsweise im Entwurf konkretisiert, dem Nutzer explizit erläutert wurde (mit ausdrücklichem Änderungsangebot) und dass die Rahmenauftrag-Anmerkung ohne Beanstandung plus Gesamtabnahme als Bestätigung gilt. Das ist genau die geforderte ehrliche Protokollierung — die offene Frage ist geschlossen.

Damit sind alle fünf Akzeptanzkriterien erfüllt (AK1/AK3 als dokumentierte externe Verifikationen mit jetzt konsistenter Beleglage; AK2/AK4/AK5 lokal verifiziert). Die Residuen B3–B6 bleiben als dokumentierte Hinweise/Auflagen für Schritt 9 bestehen (siehe unten).

---

## Erstprüfung 2026-12-22 (HEAD 5928f7a4) — ursprüngliches Urteil: Noch nicht abgenommen

Der Skill selbst ist inhaltlich interview-konform, formatkorrekt, brückenkompatibel und vom Nutzer abgenommen — die fachliche Substanz von Schritt 8 steht. Das Urteil fiel ausschließlich wegen eines **Dokumentationsmangels an genau der Stelle, die der Gate-Schritt zum Prüfgegenstand macht**: Die schriftliche Beleglage zu AK1 war intern widersprüchlich und an zwei Stellen unvollständig (Befunde B1/B2).

## Prüfung je Akzeptanzkriterium

### AK1 — Interview durchgeführt und dokumentiert, Inhaltsermittlung nachweislich durch den Nutzer — **erfüllt** (Erstprüfung: nicht erfüllt als dokumentiert; mit dem Protokoll-Nachtrag in c40a0373 behoben — siehe Urteil oben)

Externe Verifikation, nicht selbst nachvollziehbar — Bewertung der internen Beleglage:

- `interview.md` dokumentiert drei Runden plus Abnahme-Iteration, wortnah mit Nutzerzitaten und Destillat. Die inhaltliche Abdeckung ist gut: alle im Plan geforderten Themen (Verhaltensregeln je Event-Art, Sonderfälle, Kommentar-Semantik, Eskalation, gebündelte Ereignisse, Granularität/Form) sind befragt und protokolliert.
- **Aber:** `ergebnis.md:4` behauptet ausdrücklich „Inhaltsermittlung ausschließlich durch den Nutzer, keine Agenten-Ableitung". Diese Behauptung ist **falsch**, und zwar nachweislich am Artefakt selbst: `SKILL.md:15` („Solange offene Fragen bestehen, arbeitest du an ihrer Klärung (Analyse, Rückfragen per Kommentar) statt zu warten.") hat keine Grundlage im Interview-Protokoll — der Nutzer hat nur geregelt, wann **selbst zugewiesen** wird (interview.md:92), nicht, was in der Schwebezeit der Klärung zu geschehen hat. Das ist genau der eine vom Ersteller transparent eingeräumte Ableitungsfall — er wurde dem Nutzer laut Vorgabe offengelegt und nicht beanstandet. **Diese Offenlegung ist aber nirgendwo dokumentiert**: Ein `grep` über alle Artefakte des Schritts findet den Satz ausschließlich im Skill selbst, keine Erwähnung in `interview.md` oder `ergebnis.md`. Damit steht in der Projektdokumentation eine falsche Tatsachenbehauptung („keine Agenten-Ableitung") direkt neben dem Gegenbeweis. Für einen Gate-Schritt, dessen AK1 ausdrücklich „nachweislich" verlangt und in dem die Dokumentation selbst der Prüfgegenstand ist, ist das nicht durchgehend belastbar.
- Substanzielle Schadloshaltung: Die Nutzerabnahme (AK3) erfolgte am finalen Artefakt, das den abgeleiteten Satz enthält — inhaltlich ist er also mitabgenommen. Der Mangel ist rein dokumentarisch, aber eben an der für AK1 konstitutiven Stelle.

### AK2 — Skill-Datei existiert, Format, Interview-Konformität, DF-Trennung — **erfüllt**

**Format:** Frontmatter korrekt (`name`/`description`, Zeilen 1–4), YAML-parsebar (einfache Schlüssel-Wert-Paare, keine problematischen Zeichenfolgen), `name` identisch mit dem Verzeichnisnamen `softwareschmiede-scm-events`. Deutsch, direkte Du-Ansprache — konform zu interview.md:83. Knapp gruppierte Regellisten — konform zu interview.md:86. Budgets der Brücke trivial eingehalten: 1 Datei, 7.409 Bytes, 1 Verzeichnisebene (Grenzen: 50 Dateien / 1 MiB / 8 Ebenen, OrchestrationSkillBridge.cs:36–38).

**Identität Repo ↔ Benutzerverzeichnis:** `diff` der beiden Dateien ergibt **byte-identisch**. Die Benutzerverzeichnis-Datei und alle Pfadkomponenten (`.agents`, `skills`, Skill-Verzeichnis) sind reguläre Verzeichnisse/Dateien ohne Reparse-Point-Attribut (per PowerShell-Attributes geprüft: `Directory`/`Archive`, kein `ReparsePoint`) — die Reparse-Ablehnung der Brücke (OrchestrationSkillBridge.cs:209–229) greift nicht.

**Interview-Konformität (Zeile-für-Zeile-Abgleich, Herzstück):** Jede operative Regel des Skills ist einer dokumentierten Nutzeraussage zugeordnet — im Einzelnen verifiziert:

| Skill-Regel | Interview-Fundstelle |
|---|---|
| Keine Eile, Qualität vor Schnelligkeit (Z. 8) | interview.md:14 |
| Rahmenauftrag, Selbstzuweisung, Happy-Path, Pre-Release-Qualitätskontrolle (Z. 10–16) | interview.md:92 (Abnahme-Iteration 1) |
| Tabellen-Ereignisverwaltung, Aufräumen (Z. 20–21) | interview.md:77 |
| Selbstausgelöste Ereignisse erkennen/verwerfen, PR-Ausnahme (Z. 22) | interview.md:63 |
| Keine zwingend sichtbare Reaktion (Z. 23) | interview.md:65 |
| Nur Owner-/Kollaborateur-Kommentare (Z. 27) | interview.md:42, 49 |
| Ein-Aufgabe-Regel, endet mit Pre-Release (Z. 28) | interview.md:56 |
| Security-Vorrang, Ausnahme zweite Aufgabe (Z. 29) | interview.md:56–57 |
| Weitere Sessions erlaubt, Ressourcen beachten (Z. 30) | interview.md:52 |
| Aufbereitung: Body-Ersatz, Titel unverändert, Analyse-Kommentar (Z. 34) | interview.md:9, faktenbasis §6 |
| Zuweisung = Anweisung, Beschreibung = Kontext (Z. 35) | interview.md:12, 20 |
| Bündel Neuanlage+Kommentar+Zuweisung (Z. 36) | interview.md:75 |
| Kommentare kontextabhängig, Antwort nicht zwingend, auch Commit (Z. 37) | interview.md:43–44 |
| Security wie Issue mit Vorrang (Z. 38) | interview.md:55–56 |
| Fehlgeschlagene Checks → Korrekturanweisung (Z. 39) | interview.md:60 |
| Issue-Schließung, benutzergestartete Sessions verhindern (Z. 40) | interview.md:31–33 |
| Wiedereröffnung erlaubt, kontextabhängig (Z. 41) | interview.md:64 |
| Zwei Phasen in getrennten Sessions, Korrekturen zurück (Z. 45–48) | interview.md:51 |
| Übergangsausweis fehlende Mehr-Sessions-Fähigkeit (Z. 50) | interview.md:80 |
| Skill-first lifecycle/project, SKILL.md vollständig lesen (Z. 54) | interview.md:15 |
| Ohne Skill nur verhaltensfreie Änderungen, Begründungspflicht (Z. 55) | interview.md:16 |
| UI-Nachweise (a)/(b)/(c) attachmentsPath, Blocker statt Verzicht (Z. 56) | interview.md:17 |
| staging statt main, fail-fast, Closing-Tag, Draft-PR bei Projekten (Z. 57) | interview.md:18, 23–24 |
| Admin-Merge nach separatem Review, main nie automatisiert (Z. 58) | interview.md:25–26 |
| Pre-Release-Installation/Real-Testlauf (Z. 59) | interview.md:28 |
| Ergebnisbericht-Inhalte (Z. 60) | interview.md:19 |
| Kommentar-Disziplin, Reaktions-Icons, knapp (Z. 64–66) | interview.md:19, 45–46 |
| Eskalation bei Blockern, am Ereignisursprung (Z. 70–71) | interview.md:70–71 |

**Ableitungsbefund:** Genau eine operative Regel ohne Interview-Grundlage — die „statt zu warten"-Klärungsregel (Z. 15), siehe AK1. Zwei weitere, geringfügige Konkretisierungen sind erkennbar agentenseitig, aber entweder ausdrücklich als Beispiel markiert oder geisteskonform: der Beispiel-Dateiname/`Arbeitsverzeichnis` in Z. 20 (als „z. B." gekennzeichnet — hinnehmbar) und die Präzisierung „klar erkennbarer Kommentar, der Problem und konkreten Bedarf benennt" in Z. 71 (interview.md:70–71 benennt nur Blocker + Kommentarweg; die Konkretisierung liegt aber innerhalb der interviewten Knapp/Sachlichkeits-Disziplin). Die Übergangsregel „merge nicht selbst, bitte den Nutzer per Kommentar" (Z. 50) — siehe Befund B2.

**Verfälschungs-/Lückenprüfung (Rückrichtung):** Keine Nutzeraussage wurde verfälscht. Interviewte Inhalte ohne direkte Skill-Abbildung sind nicht regelrelevant: die konzeptionelle Feststellung „Ereignisse verschiedener Projekte kann es nicht geben" (interview.md:76) ist Hintergrund, keine Verhaltensregel; der Ermessenssatz interview.md:74 ist durch die kontextabhängigen Entscheidungsregeln abgedeckt. Event-Arten ohne eigene Skill-Regel (`pullRequestClosed`, `pullRequestReviewRequested` u. a.) hat auch der Nutzer nicht spezifisch beantwortet — keine Lücke gegenüber dem Interview.

**DF-Trennung — streng geprüft:** Der Skill enthält **keine** Host-Interaktionsmechanik: keine MCP-Werkzeugnamen (`list_project_events`, `start_issue_task`, `send_prompt` o. a. kommen nicht vor), keine Bestätigungsschranken-/Token-/Boundary-Details, keine Sequenz-/Lease-Semantik. Die vom Prüfauftrag benannten Grenzfälle sind fachlich legitimiert: `lifecycle`/`project`-Skill-Aufruf (Z. 54), `attachmentsPath` (Z. 56), `staging` und `Closes`-Tags (Z. 57) stehen **sämtlich als dokumentierter Nutzerwortlaut** im Interview (interview.md:15–18, 23) — der Nutzer hat seine bestehenden Workflow-Konventionen selbst in den Skill hineindiktiert. `attachmentsPath` berührt zwar eine host-seitige Pfadkonvention, ist aber als nutzerseitige Arbeitsanweisung („wo liegen die Nachweise") fachlich legitimiert und kein Mechanismus der Ereignisverarbeitung. DF-Trennung gewahrt.

### AK3 — Nutzerabnahme — **erfüllt (als dokumentiert)**

`ergebnis.md:5` dokumentiert den Abnahme-Wortlaut „Ja, finde ich gut. passt so." **nach** Einarbeitung der Rahmenauftrag-Iteration — die Reihenfolge (erst Iteration, dann Abnahme) ist dokumentarisch konsistent zu `interview.md:91–93`. Extern nicht selbst nachvollziehbar; die interne Beleglage ist hier — anders als bei AK1 — widerspruchsfrei. Die Abnahme am finalen Artefakt deckt inhaltlich auch die abgeleiteten Formulierungen mit ab.

### AK4 — Brücken-Kompatibilität — **erfüllt**

Gegen `OrchestrationSkillBridge.cs` (Schritt 6) im Detail verifiziert:

- Kanonischer Name `softwareschmiede-scm-events` (Konstante Z. 17) = Verzeichnis- und Frontmatter-`name`. ✓
- Dateiname `SKILL.md` exakt (Konstante Z. 18); die Brücke verlangt nur die Existenz der Datei an der Quelle (Z. 62–67). ✓
- Kanonischer Quellpfad `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\` (Z. 40–45) — die Datei liegt dort physisch (geprüft, 7.409 Bytes). ✓
- Keine Reparse-Points auf irgendeiner Pfadkomponente (Z. 209–229) — per Attribut-Prüfung verifiziert. ✓
- Budgets (50 Dateien/1 MiB/8 Ebenen, Z. 36–38): 1 Datei, ~7,2 KiB, Tiefe 1 — weit innerhalb. ✓
- Die Brücke parst kein YAML — sie kopiert dateibasiert; das Frontmatter-Format ist dennoch korrekt und damit für die skill-verarbeitenden Agenten-CLIs (Devin/Copilot, denen der Spiegel ins isolierte Home gelegt wird) nutzbar: Standard-SKILL.md-Frontmatter mit den beiden Pflichtfeldern. ✓

### AK5 — Ergänzungsprompt-Konfiguration dokumentiert — **erfüllt**

`ergebnis.md:11–16` dokumentiert den empfohlenen globalen Ergänzungsprompt mit wörtlichem Verweis auf den Skill — konsistent zur Empfehlung der Faktenbasis (interview-faktenbasis.md:37) und korrekt abgegrenzt: Konfiguration selbst ist Nutzerhandlung, externe Verifikation in `ergebnis.md:20` offen ausgewiesen. Verweis auch auf projektbezogene Ergänzungsprompts für repo-spezifische Realtest-Anweisungen — konsistent zur Verankerungsmechanik (faktenbasis §4).

## Befunde

- **B1 (abnahmeblockierend, dokumentarisch) — BEHOBEN in c40a0373:** `ergebnis.md:4` behauptet „keine Agenten-Ableitung" — widerlegt durch `SKILL.md:15`, die einzige eingeräumte Ableitung. Zugleich ist die erfolgte Offenlegung dieses Satzes an den Nutzer (laut Ersteller-Vorgabe geschehen und nicht beanstandet) **nirgendwo protokolliert**. Geforderte Korrektur: In `interview.md` (oder ergebnis.md) die Ableitung samt Offenlegung und Nicht-Beanstandung dokumentieren und die Falschbehauptung in `ergebnis.md:4` präzisieren („Inhaltsermittlung durch den Nutzer; eine einzelne ergänzende Regel wurde vom Agenten vorgeschlagen, offengelegt und nicht beanstandet"). Erst dann ist AK1s „nachweislich" gegeben.
- **B2 (abnahmerelevant, dokumentarisch) — BEHOBEN in c40a0373:** Die Übergangsregel „merge nicht selbst, sondern bitte den Nutzer per Kommentar um den manuellen Abschluss" (`SKILL.md:50`) beantwortet eine Frage, die das Interview-Protokoll selbst als **offene Klärung für Runde 3** ausgewiesen hatte (interview.md:37: „bis dahin: Review durch denselben Agenten? Oder Merge vorerst manuell? — Runde 3 klären"). Runde 3 dokumentiert dazu nur das generelle Prinzip „Zielbild beschreiben, Fehlendes ausweisen" (interview.md:80) — die konkrete Wahl der manuellen Merge-Variante ist **nicht als Nutzerentscheidung protokolliert**. Inhaltlich ist die Wahl plausibel und konsistent zur dokumentierten Nutzer-Unsicherheit (interview.md:27) und durch die Gesamtabnahme gedeckt; aber das Protokoll weist eine offene Frage aus, deren Beantwortung im Protokoll fehlt. Geforderte Korrektur: Protokoll ergänzen (wie wurde die Frage in Runde 3 tatsächlich beantwortet — oder deklarieren, dass der Agent die konservative Variante gewählt und der Nutzer sie mitabgenommen hat).
- **B3 (Residuum, inhaltlich):** Unauflöster Interaktionspunkt Selbstzuweisung ↔ Ein-Aufgabe-Regel: `SKILL.md:14` verlangt Selbstzuweisung „sobald keine offenen Fragen mehr bestehen" — zeitlich unbegrenzt und ohne Rücksicht auf laufende Aufgaben. Z. 35 erklärt jede Zuweisung zur Bearbeitungsanweisung, Z. 28 erlaubt aber nur eine Bearbeitung gleichzeitig. Bei zwei klärungsfreien Issues während einer laufenden Bearbeitung entstehen damit mehrere „Anweisungen", von denen nur eine ausführbar ist; der Skill benennt weder Warteschlangen- noch Priorisierungslogik (außer Security-Vorrang) noch die Frage, ob die Selbstzuweisung verzögert werden soll. Der Orchestrierer muss das improvisieren. Nutzerabgenommen, daher kein AK-Verstoß — aber für die Betriebsbeobachtung in Schritt 9 zu hinterlegen.
- **B4 (Residuum, inhaltlich):** Konsistenz-Check Selbstzuweisung ↔ Systemsemantik: Der Orchestrierer besitzt kein dediziertes Zuweisungs-MCP-Werkzeug — die Selbstzuweisung kann nur über die GitHub-API des Agenten-CLI (`gh` als Account `softwarewerkstatt`) erfolgen. Das ist im Skill-Rahmen zulässig und sogar kohärent: Die Selbstzuweisung erzeugt ein echtes `issueAssigned`-Ereignis, das den vertraglichen Startpfad durch die Pipeline auslöst — der Orchestrierer bedient sich also des Systems statt es zu umgehen, und die Schritt-1/6-Semantik (Zuweisung an `softwarewerkstatt` = Arbeitssignal) wird nicht verletzt, sondern selbstinduziert. Zu beobachten in Schritt 9: Die selbst ausgelöste Zuweisung darf nicht von der Schleifenregel (Z. 22) verworfen werden — sie ist zwar „selbst ausgelöst", aber genau der „vorgesehene Startpunkt der Fortsetzung" im Sinne der eigenen Ausnahme. Die Formulierung trägt das gerade noch; ein falsch strenges Lesen der Verwerfungsregel könnte den Happy-Path ersticken. Kandidat für eine Präzisierung in einer späteren Skill-Iteration.
- **B5 (Residuum, Übergangszeit):** Die Review-Session ist bis zur Implementierung der Mehr-Sessions-Fähigkeit faktisch nicht ausführbar; der Skill löst das sauber über den manuellen Merge beim Nutzer. Konsequenz: In der gesamten Übergangszeit endet der Happy-Path *nicht* ohne Nutzereingriff — der formulierte Rahmenauftrag (Z. 12: „ohne dass Owner oder Kollaborateure eingreifen müssen") ist im Zielbild formuliert, in der Übergangszeit per Skill-Regel unerreichbar. Das ist ehrlich ausgewiesen und kein Widerspruch, sollte aber in der Schritt-9-Nachweisführung als erwartete Nutzerinteraktion eingeplant werden.
- **B6 (Residuum, kosmetisch):** `steps.md:14` nennt als Branch `projekt-ereignisverarbeitung-schritt-8-skill-erstellung`, tatsächlich heißt er `projekt-ereignisverarbeitung-schritt-8-event-skill`. Kein inhaltlicher Mangel.

## Residuen (bei korrigierter Dokumentation verbleibend)

- B3/B4/B5 sind nutzerabgenommene Skill-Eigenschaften — keine Fehler, aber benannte Beobachtungspunkte für den End-to-End-Nachweis in Schritt 9. Empfehlung: Sie in die Schritt-9-Vorbereitung als Prüffragen aufnehmen (Priorisierung bei Mehrfach-Zuweisung, Behandlung der selbst ausgelösten Zuweisung, manueller Merge als erwartete Interaktion).
- Die externen Verifikationen aus `ergebnis.md:18–20` (reale CLI-Entdeckbarkeit, produktive Ergänzungsprompt-Konfiguration) bleiben bestehen und sind korrekt als offen ausgewiesen — sie gehören nicht zu diesem Schritt, sind aber nicht vergessen.

## Weg zur Abnahme (Erstprüfung) — erledigt in c40a0373

Die in der Erstprüfung geforderten Korrekturen (B1: Ableitung + Offenlegung dokumentieren, Falschaussage richtigstellen; B2: Klärung der Übergangsfrage nachziehen) sind im Protokoll-Nachtrag von `interview.md` und der Präzisierung von `ergebnis.md` vollständig umgesetzt. Finales Urteil: **Abgenommen** (2026-12-22, HEAD c40a0373).
