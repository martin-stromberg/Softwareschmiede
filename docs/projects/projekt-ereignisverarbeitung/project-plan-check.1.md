# Projektplan-Prüfung: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Stand: 2026-12-21
Geprüft: `project-plan.md` gegen `requirement.md` (FA-1 bis FA-7, DF-1 bis DF-4, AK-1 bis AK-6, Nicht-Ziele, geklärte offene Fragen), stichprobenartig verifiziert gegen `inventory/` (u. a. `prompts-plugins-worker.md`).

## Ergebnis

**Status:** Projektplan vollständig

## Abgleich Anforderung ↔ Entwicklungsschritte

| Anforderung | Abdeckung | Schritt(e) | Bewertung |
|---|---|---|---|
| FA-1 Zuverlässiger Eingang/Zwischenspeicherung im Status-Server | vollständig | Schritt 1 (Fanout-Nachrüstung, Reconciliation hinter dem Scanfenster, Token-/Consumer-Art-Verwaltung; Kriterien 1–5 inkl. Regressionsschutz der durable-Ingestion-Bausteine, Kriterium 6 frühe externe Verifikation) | Eingangsdauerhaftigkeit ist Bestand und explizit geschützt; der diagnostisch belegte Verlustpfad (Fanout-Verwaising, stiller Classic-Fallback) ist direkt adressiert. |
| FA-2 Zuverlässiger Abruf durch die WPF-Anwendung | vollständig | Schritt 2 (Probe-Abruf in der Aktivierungszertifizierung, Fehlerklassifizierung transient/permanent, eskalierte Behandlung statt Endlos-Retry, Token-Provisionierung; Kriterien 1–6) | Deckt auch die Zertifizierungslücke und den clientseitigen Teil von #586. |
| FA-3 Korrekte Projektzuordnung | vollständig | Schritt 4 (Kriterium bleibt bestehende Repository-Identität gemäß Klärung; ergänzt anwenderseitige Sichtbarkeit nicht zuordenbarer/gescheiterter Zuordnungen, Kriterien 6–7) | Entspricht exakt der Klärung 2026-12-20. |
| FA-4 Generische Anweisung mit Skill-Verweis | vollständig | Schritt 5 (generischer Systemprompt, wirksamer Ergänzungsprompt sessionübergreifend inkl. Batch-Prompts, Skill-Entdeckbarkeit für Orchestrierer- **und** Worker-Sessions in isolierten Homes, dokumentierte Ablagekonvention, kein appseitiges Authoring) + Schritt 7 (praktische Befolgung der drei Event-Behandlungsweisen, Kriterium 3) | Die drei Event-Behandlungsweisen selbst sind Nutzer-Regelwerk (DF-3); die Anwendungspflichten (a) Wirksamkeit und (b) Entdeckbarkeit aus der FA-4-Klarstellung sind beide abgedeckt. |
| FA-5 Zusammengefasste Meldung (Orchestrierer-Batching) | vollständig | Schritt 6 (Ursachenanalyse der Erprobung, Schließen der Batching-Lücken, Regressionsschutz Dedupe/Sequenz/Größe/Boundary, keine Verzögerung/kein Verlust) | Korrekt auf Orchestrierer-Batching beschränkt, keine UI-Anwendersicht — entspricht der Klarstellung. |
| FA-6 End-to-End-Nachweis Beispielaufgabe | vollständig | Schritt 7 (Teil A: staging-Branch, minimaler Pre-Release-Workflow, GitHub-App-Anbindung, per-Projekt-Schalter auf Sample-Calculator; Teil B: vollautomatische Kette bis PR mit Pre-Release) | Pre-Release-Definition der Klärung (Merge nach staging → Pre-Release) exakt übernommen. |
| FA-7 Per-Projekt-Schalter | vollständig | Schritt 4 (Kriterien 1–2: aktivier-/deaktivierbar, deaktivierte Projekte werden nicht verarbeitet und nachvollziehbar ausgewiesen, Bestandsprojekt-Default entschieden/dokumentiert, wirkt ohne App-Neustart) | Platzierungsbegründung im Plan (Vorgehensentscheidung 5) nachvollziehbar. |
| DF-1 Systemprompts ohne Ereignis-Behandlungsanweisungen | vollständig | Schritt 5 „Erstens" + Kriterium 1 (inhaltstestabgesichert) | Die fest verdrahtete Verhaltenspolitik in `BuildSystemPrompt` entfällt ausdrücklich. |
| DF-2 Systemprompts beschreiben nur Host-Interaktion | vollständig | Schritt 5 „Erstens" + Kriterium 1 (MCP-Werkzeuge, Nichtinteraktivität, Unsicherheit, Injection-Schutz als erlaubter Restumfang) | Die im Inventory dokumentierten AGENTS.md-Profilregeln (nur interne MCP-Werkzeuge, Injection-Schutz, Profilmarker) sind ihrerseits reine Host-Interaktion und damit DF-konform. |
| DF-3 Ereignisverhalten ausschließlich im Anwender-Prompt/Skill | vollständig | Schritt 5 (Ergänzungsprompt wirkt bei Start, Wiederaufnahme und Batching; klassischer Pfad bleibt unverändert; keine fest verdrahtete Aufbereitung im smarten Pfad) + Schritt 7 Kriterium 3 (Nachweis, dass das Verhalten durch Regelwerk des Nutzers gesteuert ist) | — |
| DF-4 Ohne Anwender-Regelwerk keine funktionierende Bearbeitung | vollständig | Schritt 5 „Viertens" + Kriterium 4 (blockierender Aktivierungszustand / handlungsleitender Befund bei fehlendem Ergänzungsprompt) | Konsequenz ist im Plan ausdrücklich gezogen. |
| AK-1 (aus FA-1) | vollständig getragen | Schritt 1 Kriterien 1, 2, 5, 6 | „Nachweislich ohne stillen Verlust" durch Server-Tests plus reale Fanout-Nachrüstungs-Probe auf dem produktiven Server. |
| AK-2 (aus FA-2) | vollständig getragen | Schritt 2 Kriterien 1–3, 6 | — |
| AK-3 (aus FA-3) | vollständig getragen | Schritt 4 Kriterien 6–7; praktischer Nachweis zusätzlich in Schritt 7 Kriterium 5 | — |
| AK-4 (aus FA-4 + DFs) | vollständig getragen | Schritt 5 Kriterien 1–4, 7; „wird in der Praxis befolgt" durch lokalen Praxistest (5/7) und End-to-End-Nachweis (7/3) | — |
| AK-5 (aus FA-5) | vollständig getragen | Schritt 6 Kriterien 2–4; praktischer Nachweis in Schritt 7 Kriterium 5 | — |
| AK-6 (aus FA-6) | vollständig getragen | Schritt 7 Kriterien 1–5, lokale Probeverifikation Kriterium 6 | — |

## Abhängigkeitsprüfung

- Deklarierte Kette: 1 → 2 → {3, 4} → 5 → 6 → 7; Schritt 7 zusätzlich transitiv 1–4. **Zyklenfrei**; alle Verweise zeigen ausschließlich auf frühere Schritte (Schritt 3 und 4 hängen beide nur von 2 ab und sind zueinander unabhängig — im Plan korrekt als parallel begründet).
- Die Begründungen der Reihenfolge (Vorgehensentscheidung 6) sind schlüssig: Server zuerst als einziges extern zu deployendes Glied; Probe-Abruf (Schritt 2) setzt Serversematik (Schritt 1) voraus; Prompt-Vertrag (Schritt 5) ist erst validierbar, wenn Ereignisse zuverlässig ankommen; Batching (Schritt 6) erst mit finalem Prompt-Vertrag; End-to-End (Schritt 7) zwingend zuletzt.
- FA-7-Platzierung in Schritt 4 ist zeitlich ausreichend, da alle testbedürftigen Folgeschritte (5–7) ohnehin nach 4 liegen und Schritt 5 von 4 abhängt — konsistent.
- Keine zirkulären oder vorwärtsgerichteten Abhängigkeiten gefunden.

## Verifizierbarkeitsprüfung

- Jedes einzelne Akzeptanzkriterium aller sieben Schritte trägt eine explizite Verifikationsangabe (`[lokal verifizierbar]` bzw. `[externe Verifikation — …]` mit benannter Voraussetzung). Kein Muss-Kriterium ohne Verifikationsangabe gefunden.
- **Frühe externe Verifikation vorhanden und konkret:** Schritt 1 Kriterium 6 — Deployment des Serverstands auf `mstromberg.ddns.net` mit realer Fanout-Nachrüstungs-Probe; die Schritte 2–4 verifizieren anschließend gegen diesen aktualisierten Server. Damit hängt die externe Gesamtverifikation nicht erst am Projektende.
- Externe Verifikationen sind präzise genug eskaliert: benannte Systeme (produktiver Status-Server, GitHub-App-Administration, Testinstallation des Nutzers, Sample-Calculator-Repository) und benannte Berechtigungen.
- Lokale Nachweismittel sind konkret benannt (Server-Tests in `server/Softwareschmiede.StatusServer.Tests`, Testserver `src/Softwareschmiede.AcpTestServer`, Prompt-Zusammensetzungstests analog `OrchestrationPromptComposerTests`).
- Schritt 7 Kriterium 6 verlangt zusätzlich einen lokalen Probe-Gesamtdurchlauf vor der externen Nachweisführung — senkt das Risiko späten externen Scheiterns.

## Fehlende oder unvollständige Punkte

Keine.

Im Einzelnen geprüft und für erfüllt befunden:

1. **Nicht-Ziele:** Der Plan benennt die Nicht-Ziele selbst und verletzt sie nicht — UI/UX-Umbau ist ausgenommen (die UI-*Kennzeichnung* der `scm.prompt.append.*`-Einstellungen ist ausdrücklich angeforderte Ausnahme, kein UX-Umbau); appseitiges Skill-Authoring ist explizit ausgeschlossen und in Schritt 5 Kriterium 6 sogar als Abwesenheits-Testkriterium verankert; Begleitbefunde ohne Anforderungsbezug (z. B. SignalR-Reconnect-Flut) sind bewusst und begründet ausgespart.
2. **Betroffene Bereiche/Abläufe/Konfiguration:** Alle in der Anforderung genannten Bereiche (Status-Server, WPF-Anwendung, Orchestrierung, Prompt-System, Skills) sind den Schritten zugeordnet; die drei Event-Behandlungsabläufe sind in Schritt 7 nachzuweisen; die Konfigurationsklärung „nur kennzeichnen" für die Prompt-Anhänge ist in Schritt 5 Kriterium 5 umgesetzt; die operationalisierte „Zuverlässig"-Definition (kein lautloser Verlust, Heilung oder handlungsleitende Meldung) ist als projektweite Vorgehensentscheidung verankert und in den Kriterien der Schritte 1–4 wiederkehrend konkretisiert.
3. **Offene Punkte:** Alle sieben geklärten Punkte der Anforderung plus FA-7 sind im Plan als entschieden dokumentiert und den Schritten zugeordnet. Die im Plan verbliebenen „Entscheidung im Lifecycle"-Punkte (Token-Provisionierungsweg, Bestandsprojekt-Default des Schalters, Symlink/Kopie/Referenz für die Skill-Brücke, Transportbehandlung verworfener Ereignisse) sind bewusst delegierte Implementierungsdetails mit jeweils benanntem Entscheidungsauftrag und Dokumentationspflicht in den Akzeptanzkriterien — keine unbeantworteten entscheidungsbedürftigen Nutzerfragen.
4. **Lifecycle-Tauglichkeit:** Jede Schrittbeschreibung benennt Ist-Zustand mit konkreten Fundstellen (Datei:Zeile), Zielzustand, fachliche Ergebnisse und ist ohne Plan-Kontext verständlich.

## Hinweise

1. Schritt 5 Kriterium 1 nennt testseitig explizit den Orchestrierer-Systemprompt (`BuildSystemPrompt`). Da das AGENTS.md-/Agent-Profil im isolierten Layout den Systemprompt-Body transportiert und einen eigenen fest verdrahteten Regelabschnitt enthält, sollte der Inhaltstest den **gesamten wirksamen** Prompt/Profil-Verbund prüfen — der Profilabschnitt ist nach Inventory zwar reine Host-Interaktion/Injection-Schutz (DF-konform), aber diese Annahme ist nur durch einen Test dauerhaft gesichert. Dies ist eine Präzisierung, keine Lücke: Das Kriterium fordert bereits inhaltsbasierte Absicherung.
2. Schritt 5 Kriterien 3 und 7 enthalten externe Verifikationsanteile, die vom vom Nutzer selbst erstellten echten Skill abhängen (außerhalb der Kontrolle des Projekts). Die lokalen Verifikationsanteile (Brücken-Mechanik, Layout-Tests, lokaler Praxistest) sind jedoch jeweils primär und unabhängig nachweisbar, sodass die externe Komponente keine kritische Blockade darstellt — sie ist zudem Teil des ohnehin externen End-to-End-Nachweises in Schritt 7.
3. Der Plan verzichtet begründet auf quantitative Latenzvorgaben; Schritt 6 Kriterium 4 („kurzes und begrenztes Sammelfenster") bleibt dadurch qualitativ. Da dies der Nutzerklärung exakt entspricht, ist das keine Lücke — im Lifecycle sollte die konkrete Fenstergröße jedoch festgelegt und begründet werden.
