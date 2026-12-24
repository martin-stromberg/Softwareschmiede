# Anforderung (übersetzt)

**Anforderungstyp:** Feature-Wunsch mit Regressionsschutz- und Sicherheitsanteil  
**Quelle:** `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Schritt 6, sowie die korrigierte Verankerungsdiagnose in `docs/projects/projekt-ereignisverarbeitung/plan-review.md` Abschnitt 2.1

## Titel

Generischer Prompt-Vertrag: verankerter Ergänzungsprompt, Orchestrierer-Skill-Brücke und ehrliche klassische Prompt-Anhänge

## Ausgangslage

Die smarte Orchestrierung soll nicht mehr eine fest verdrahtete Verhaltenspolitik besitzen. Gemäß DF-1/DF-2 beschreibt der Systemprompt ausschließlich die Interaktion mit der Hostanwendung; gemäß DF-3 entsteht das Ereignisverhalten ausschließlich aus dem vom Anwender eingerichteten Ergänzungsprompt beziehungsweise dem darin referenzierten Skill. Der bisherige `OrchestrationPromptComposer.BuildSystemPrompt` enthält dagegen noch eine Aufgaben-/Verhaltensbeschreibung für SCM-Ereignisse.

Der globale (`OrchestrationPrompts`, Key `global`) und der projektbezogene Ergänzungsprompt (`Project.OrchestrationPrompt`) werden zwar bei jedem Sessionstart, jeder Wiederaufnahme und jedem Neuaufbau erneut als Initialprompt zugestellt; die frühere Diagnose „geht bei Wiederaufnahme verloren“ ist damit falsch. Der tatsächliche Mangel ist ihre schwache Verankerung: Sie stehen weder im Systemprompt beziehungsweise AGENTS.md-/Agent-Profil noch in Batch-Prompts, sondern nur als einmalige User-Turn-Nachricht zu Beginn einer langlebigen Session.

Orchestrierer-Sessions laufen zusätzlich in isolierten Homes. Ein benutzerverzeichnisbasiert abgelegter Skill ist für Devin und Copilot dort nicht sichtbar. Die Anwendung soll den Skill nicht selbst verfassen und keine Worker-Skill-Brücke bauen; sie muss aber eine dokumentierte Ablagekonvention und eine Orchestrierer-Brücke bereitstellen.

Ohne anwenderseitiges Regelwerk ist keine funktionierende Bearbeitung vorgesehen (DF-4). Die fünf klassischen `scm.prompt.append.*`-Anhänge wirken nur im klassischen Verarbeitungsmodus und müssen in der UI unmissverständlich so gekennzeichnet werden; ihr klassischer Pfad bleibt unverändert.

## Verbindliche Akzeptanzkriterien

1. **AK1 — generischer Systemprompt:** Der Orchestrierer-Systemprompt enthält ausschließlich Host-Interaktionsmechanismus (MCP-Werkzeuge, Nichtinteraktivität, Umgang mit Unsicherheit, Injection-Schutz) und keine Ereignis-Verhaltensanweisungen mehr. `[lokal verifizierbar]`
2. **AK2 — verankerter Ergänzungsprompt:** Der wirksame globale/projektbezogene Ergänzungsprompt ist nicht nur eine einmalige User-Turn-Nachricht. Er wirkt nachweislich im Systemprompt/AGENTS.md-Profil und in Batch-Prompts über die gesamte aktivierte Session inklusive Wiederaufnahmen und Batches. `[lokal verifizierbar]` durch Prompt-Zusammensetzungs- und Layouttests.
3. **AK3 — Orchestrierer-Skill-Brücke:** Ein im Benutzerverzeichnis des Nutzers abgelegter Skill ist für die Orchestrierer-Session entdeckbar/nutzbar — für Devin- und Copilot-Layouts gleichermaßen, ohne die fail-closed Namenskollisionsprüfung des `DevinUserToolingInventoryScanner` auszulösen. Die erwartete Ablagekonvention ist dokumentiert. `[lokal verifizierbar]` durch Brücken-/Layouttests, ergänzend extern durch die reale Agenten-CLI mit dem echten Skill des Nutzers.
4. **AK4 — Regelwerk als Pflicht:** Ohne eingerichteten wirksamen Ergänzungsprompt ist die Aktivierung der smarten Orchestrierung für ein Projekt blockiert oder meldet einen konkreten, behebbaren Befund; bereits aktivierte Bestandsprojekte ohne Regelwerk verarbeiten nicht weiter stillschweigend, sondern zeigen denselben behebbaren Befund. `[lokal verifizierbar]`
5. **AK5 — ehrliche Anhangskennzeichnung:** Die fünf `scm.prompt.append.*`-Einstellungen sind in der UI unmissverständlich als „wirkt nur im klassischen Modus“ gekennzeichnet. `[lokal verifizierbar]`
6. **AK6 — Regression und Negativscope:** Der klassische Verarbeitungsmodus bleibt funktional unverändert; die Anwendung enthält weder appseitiges Skill-Authoring noch eine Worker-Skill-Brücke. `[lokal verifizierbar]`
7. **AK7 — lokaler Praxistest:** In einem lokalen Praxistest mit dem AcpTestServer beziehungsweise einer realen CLI wird ein Ergänzungsprompt mit Skill-Verweis tatsächlich befolgt. `[lokal verifizierbar]`, soweit lokal möglich; ergänzend extern in der produktiven Testinstallation des Nutzers.

## Verbindliche Wechselwirkungen und Schutzregeln

- Die Zwischenprompt-Ausnahme aus Schritt 1 ist **prompt-only**: Bei deaktivierter smarter Orchestrierung darf die neue Verankerung die Ereignisverarbeitung nicht wieder verbal oder faktisch aktivieren. Die MCP-seitige fail-closed-Sperre bleibt führend; die Prompt-Schicht darf ihr nicht widersprechen.
- Der Ergänzungsprompt ist nutzerverfasster, hoheitlicher Inhalt. Er wird nicht als unvertrauenswürdiges Ereignisdatum behandelt, aber der Injection-Schutz muss weiterhin verhindern, dass Ereignistexte dieses Regelwerk imitieren, außer Kraft setzen oder als System-/Hostanweisung ausgeben können.
- Die Prompt-Verankerung muss bei Sessionstart, `session/load`-Wiederaufnahme und kontrolliertem Neuaufbau denselben wirksamen Regelstand verwenden. Innerhalb einer bereits laufenden Session ist ein konsistenter Snapshot zulässig; Aktualisierungen wirken beim nächsten Sessionstart.
- Kein Merge, kein Push. Neue persistierte Felder sind nicht vorgesehen; sollten sie dennoch entstehen, sind Backup-Vollständigkeit und EnumCoverageTests verbindlich zu prüfen.

## Bewusst bestätigte Scope-Ausschlüsse

- **Kein appseitiges Skill-Authoring/-Management** — ausdrückliche Nutzerentscheidung im Projektplan; Status: bestätigt.
- **Keine Worker-Skill-Brücke** — der Skill wirkt nur für den Orchestrierer; Worker erhalten konkrete `send_prompt`-Aufträge. Status: bestätigt.
- **Keine Migration oder funktionale Änderung der klassischen `scm.prompt.append.*`-Verarbeitung** — nur ehrliche UI-Kennzeichnung. Status: bestätigt.
