# Nutzerinterview — Schritt 8: Event-Behandlungs-Skill

Interviewführung: Projektagent (Devin) mit dem Nutzer, 2026-12-22. Dokumentiert wortnah mit Destillat; die Inhalte sind Nutzerhoheit.

## Runde 1: Grundmodell je Event-Art

### 1.1 Issue-Neuanlage (issueOpened)
Nutzer: „Lass uns erst einmal die Anweisungen nehmen, die wir heute haben. Im Laufe der Zeit ergeben sich dann eventuell Feinheiten."
→ Destillat: Aufbereitung wie im klassischen Workflow (Qualitätsprüfung, optimierte Beschreibung ersetzt Body, Analyse-Kommentar mit Schwächen/offenen Fragen/Alternativen/Risiken/Zielkonflikten). Iterative Verfeinerung später.

### 1.2 Issue-Zuweisung (issueAssigned)
Nutzer: „Sobald ein Issue dem Account softwarewerkstatt zugewiesen wird, gilt dies als Anweisung, die Aufgabe zu bearbeiten."
Verbindlicher Ablauf (Nutzerwortlaut, übernommen):
- Keine Eile, Qualität vor Schnelligkeit
- Erster Schritt vor jeder anderen Aktion: passenden Skill aufrufen (lifecycle für einzelne Aufgaben, project für mehrteilige Pakete), SKILL.md vollständig lesen und dem Ablauf folgen
- Ohne Skill nur Änderungen ohne Verhaltensänderung; im Zweifel Skill aufrufen; Nichtverwendung im Ergebnisbericht begründen
- UI-Änderung: Task erst abgeschlossen mit (a) E2E-Abnahme-Screenshots, (b) einzelner Sichtprüfung jedes Bildes, (c) Nachweisen in attachmentsPath; nicht laufende E2E-Lane = Blocker-Meldung, kein Verzicht
- PRs gegen staging (nie main/master, außer Ereignisbeschreibung verlangt es); PR-Checks mit --fail-fast überwachen; Entwicklungsaufgaben enden in PR mit Closing-Tag
- Ergebnisbericht: Skill, PR-Nummer, Screenshot-Nachweise, Blocker; Anwender-Interaktion nur über Kommentare am Ereignisursprung
- „Die Issue-Beschreibung ist die Anweisung und bietet den Kontext für die Bearbeitung der Aufgabe."

### 1.3 Umsetzung und PR
- Titel-/Beschreibungsform nicht explizit vorgegeben; Closes-Tags vorgeschrieben
- Projektskill: Draft-PR während der Projektschritte empfohlen (Checks laufen früh); mit Projektabschluss reviewbereit
- **Admin-Merge gegen staging vorgeschrieben — aber erst NACH einem separaten PR-Review mit eigener KI-Session** (Verbindung zur Mehr-Sessions-Anforderung!)
- Merge gegen main NIEMALS automatisiert
- Nutzer-Unsicherheit dokumentiert: „Ich bin mir noch nicht sicher, unter welchen Umständen es sinnvoller ist, wenn ich merge — aber wir versuchen mal die automatisierte Entwicklung."
- Nach Merge gegen staging: Pre-Release entsteht → lokale Installation auf Entwicklungsmaschine installieren/aktualisieren (möglichst mit Update-Mechanismen der Anwendung) → Real-Testlauf mit dieser Instanz. Projektspezifische Anweisungen dazu ggf. später nach ersten Durchläufen.

### 1.4 Issue-Schließung (issueClosed)
- Aufgabe schließen, falls keine Einwände
- Orchestrierte KI-Sessions sollen mindestens geschlossen werden
- **Benutzergestartete Sessions verhindern das Schließen der Aufgabe**

## Offene Nachfragen aus Runde 1 (für spätere Runden/Klärung)
- (erledigt in Runde 2/3 zu prüfen) Eskalationsweg bei Blockern: Kommentar am Ereignisursprung ist benannt — reicht das als Eskalation an den Nutzer?
- Der separate PR-Review mit eigener KI-Session setzt die Mehr-Sessions-Fähigkeit voraus (noch nicht implementiert — ergänzende Anforderung). Skill kann das Zielbild beschreiben, muss aber die Übergangsweise benennen (bis dahin: Review durch denselben Agenten? Oder Merge vorerst manuell?) — Runde 3 klären.

## Runde 2: Kommentare, PR-Reviews, Sonderfälle

### 2.1 Issue-Kommentare
- Nur Kommentare von **Kollaborateuren und Ownern** werden akzeptiert
- Orchestrator entscheidet kontextabhängig, was sich ergibt: weitere Implementierung, Planung oder was der Kontext hergibt
- Antwort nicht zwingend — kann auch aus einem Commit bestehen
- **Reaktions-Icons sinnvoll einsetzen** (Haken, Augen, andere)
- Antworten nicht ausschweifend

### 2.2 PR-Kommentare und Review-Sessions
- Auch in PRs nur Owner-/Kollaborateur-Kommentare akzeptiert; gleiche kontextabhängige Entscheidung
- **Die Review-Session entsteht durch die Anlage eines PR** — kann durch Kommentare ergänzt werden
- **Zwei Phasen je Aufgabe:** (1) Planung und Implementierung, (2) der PR(-Review) — in getrennten KI-Sessions; Korrekturen gehören wieder zur Implementierung
- Orchestrator darf weitere Sessions starten, wenn er es für angebracht hält — muss dabei auf Systemressourcen achten

### 2.3 Security-Ereignisse
- Im Prinzip wie Issues behandeln (Anreicherung → Issue → Aufgabe, heute schon möglich)
- **Vorrangig bearbeiten** — aber Grundregel: **immer nur eine Aufgabe gleichzeitig**; Bearbeiten endet mit dem Pre-Release
- Ausnahme: äußerst dringende Sicherheitslecks, die nicht warten können → ausnahmsweise zweite Aufgabe erlaubt

### 2.4 Workflow-Fehler
- Fehlgeschlagene Checks im PR sollen verarbeitet werden — Orchestrator gibt der zuständigen Session die Anweisung zur Korrektur

### 2.5 Sonderfälle/Schleifen
- Orchestrator muss **selbst ausgelöste Ereignisse erkennen** und verwerfen — oder, falls vorgesehen, als Startpunkt der Fortsetzung nutzen (z. B. PR-Anlage → Review-Session)
- Wiedereröffnen einer Aufgabe kann sinnvoll sein und ist erlaubt; Orchestrator entscheidet kontextabhängig
- Nicht jede Verarbeitung braucht eine sichtbare Reaktion/Antwort in der Quelle

## Runde 3: Eskalation, Bündelung, Übergangsfrage, Form

### 3.1 Eskalation an den Nutzer
- Eskalation bei technischen Blockern — wenn der Prozess nicht weitergeht und keine Lösung gefunden wird
- Kommunikation stets über Kommentare am Ereignisursprung

### 3.2 Gebündelte Ereignisse
- Umfang der Reaktion im Ermessen des Orchestrierers
- Neuanlage+Kommentar+Zuweisung in kurzer Folge = in der Regel direkte Umsetzungsanweisung; Analyse der Issue-Beschreibung ergibt sich dann während der Bearbeitung mit project-/lifecycle-Workflow (kein separater Aufbereitungs-Durchlauf in dem Fall)
- Ereignisse verschiedener Projekte kann es konzeptionell nicht geben (jedes Repository = eigener Orchestrierer); nur Ereignisse eines gemeinsamen Repositorys werden zusammengefasst
- **Ereignisverwaltung durch den Orchestrierer: Tabellendatei vorgeben**, in der Ereignisse mit Status erfasst werden; regelmäßiges Aufräumen für beendete Aufgaben

### 3.3 Übergangsfrage Mehr-Sessions
- Skill beschreibt das **Zielbild**; noch nicht implementierte Möglichkeiten sollen entsprechend benannt und als fehlendes Feature ausgewiesen werden

### 3.4 Sprache/Ton
- Deutsch, direkte Ansprache („Du …")

### 3.5 Granularität
- Knappe Beschreibungen, kurze prägnante Regelauflistungen, sinnvoll gruppiert und strukturiert

## Interview-Ende
Alle thematischen Runden abgeschlossen. Nächster Schritt: Skill-Entwurf durch den Projektagenten auf Basis dieses Interviews, dann Nutzerabnahme.

## Abnahme-Iteration 1 (Nutzeranmerkung)
Nutzer: Rahmenauftrag ergänzen — Orchestrierer ist verantwortlich für die automatisierte Weiterentwicklung der Anwendungen des Repositorys. Selbstzuweisung sobald keine offenen Fragen mehr (außer gegenteilige Anweisung kommentiert). Happy-Path: alle Issues enden zeitnah in einem Pre-Release ohne Eingreifen von Ownern/Kollaborateuren. Qualitätskontrolle mit dem Pre-Release ist eine wichtige Aufgabe.
→ Eingearbeitet als neuer Abschnitt „Rahmenauftrag" (nach der Einleitung, vor der Ereignisverwaltung).

## Protokoll-Nachtrag (nach Abnahmebefunden B1/B2)

**Offenlegung der Agenten-Ableitung:** Der Skill-Satz „Solange offene Fragen bestehen, arbeitest du an ihrer Klärung (Analyse, Rückfragen per Kommentar) statt zu warten" ist eine abgeleitete Regel ohne direkten Interview-Wortlaut. Sie wurde dem Nutzer bei der Vorstellung der Abnahme-Iteration 1 explizit transparent gemacht („eine redaktionelle Ergänzung, die ich transparent mache … streng genommen nicht dein Wortlaut. Sag, falls du das anders willst") und vom Nutzer nicht beanstandet; die anschließende Gesamtabnahme deckt sie ausdrücklich mit ab.

**Übergangsfrage Merge (aus Runde-1-Protokoll, offener Punkt):** Die konkrete Übergangsweise wurde nicht separat befragt, sondern im Skill-Entwurf konkretisiert (ohne Mehr-Sessions-Fähigkeit kein automatisierter Merge; stattdessen Kommentar-Bitte um manuellen Abschluss) und dem Nutzer bei der Entwurfsvorstellung ausdrücklich erläutert („Sag gern, wenn du die Übergangsweise anders willst"). Die Nutzerantwort war die Rahmenauftrag-Anmerkung ohne Beanstandung dieser Regel, gefolgt von der Gesamtabnahme. Damit gilt die Übergangsweise als durch den Nutzer bestätigt.
