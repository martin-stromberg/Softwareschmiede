# Detailinventar: Prompt-Vertrag

## Ist-Zusammensetzung

### Systemprompt

`OrchestrationPromptComposer.BuildSystemPrompt` (`src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs:22-72`) enthält:

- zulässige Host-Interaktion: keine Benutzerinteraktion (Zeilen 26-31), MCP-Werkzeugliste (41-46), ausschließlich kontrollierte Schnittstelle (48-53), Unsicherheit/Idempotenz (55-61), Injection-Schutz (63-71);
- unzulässige Verhaltenspolitik: „Deine Aufgabe“ (33-39) mit SCM-Ereignisarten und fachlicher Zielrichtung der Aufgabensteuerung.

Der Initialprompt wiederholt den kompletten Systemprompt als „Verstärkung“ (`OrchestrationPromptComposer.cs:182-190`). Batchprompts werden durch `BuildBatchPrompt` erzeugt (Zeilen 245-304) und enthalten eigene Verhaltensformulierungen wie „Bewerte ... fachlich“ sowie „Doppelte Aufgaben oder Aktionen sind zu vermeiden“ (Zeilen 280-294), jedoch keinen Ergänzungsprompt.

### Ergänzungsprompte

- global: `OrchestrationPrompt`, Key `global`, über `OrchestrationPromptService` (`src/Softwareschmiede/Application/Services/OrchestrationPromptService.cs`);
- projektbezogen: `Project.OrchestrationPrompt`, über `ProjectOrchestrationService.GetOrchestrationPromptAsync` (`src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs:59-63`).

`ProjectOrchestrationSessionHost.EnsureSessionAsync` lädt beide je Sessionstart frisch (`ProjectOrchestrationSessionHost.cs:1472-1477`). Der Initialprompt wird nach `session/load` oder Neuaufbau immer gesendet (Zeilen 1642-1649). Damit ist die korrigierte Diagnose aus `plan-review.md` 2.1 bestätigt: keine Verlustproblematik bei Wiederaufnahme, sondern fehlende Verankerung in Profil und Batches.

### Backend-/Profilträger

Der an beide Backends übergebene `OrchestrationAgentProcessLaunch.SystemPromptMarkdown` ist aktuell nur `BuildSystemPrompt()` (`ProjectOrchestrationSessionHost.cs:1509-1513`).

- Devin: `DevinOrchestrationAgentBackend.StartAsync` übergibt ihn an `DevinOrchestrationLayoutFactory.CreateOrRefresh` (`src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationAgentBackend.cs:89-95`); dort landet er in `AGENTS.md` (`DevinOrchestrationLayoutFactory.cs:242-256`).
- Copilot: `CopilotOrchestrationAgentBackend.StartAsync` übergibt ihn an `CopilotOrchestrationLayoutFactory.CreateOrRefresh` (`src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationAgentBackend.cs:57-64`); dort landet er im Agent-Profil (`CopilotOrchestrationLayoutFactory.cs:106-214`).

## Zwischenprompt-Ausnahme

Bei deaktiviertem Projekt startet eine Session nur für ausdrückliche Benutzer-Zwischenprompts (`ProjectOrchestrationSessionHost.cs:828-865`). Der eingeschränkte Initialprompt verbietet eigenständige Ereignisrekonstruktion (`OrchestrationPromptComposer.cs:136-153`) und die MCP-Ebene sperrt `list_project_events` frisch je Aufruf (`OrchestrationMcpToolService`, Kontext um Zeile 164). Aktuell werden die Orchestrierungs-Ergänzungsprompte trotzdem angehängt (`OrchestrationPromptComposer.cs:192-206`); sie können der prompt-only-Garantie widersprechen, wenn sie Ereignisverarbeitung beschreiben.

## Injection-Schutz-Interaktion

Ereignistexte werden bereits mit frischem zufälligem Boundary-Token als unvertrauenswürdige JSON-Daten übergeben (`OrchestrationPromptComposer.cs:251-303`). Der Ergänzungsprompt ist dagegen anwenderhoheitlicher Steuerungsinhalt. Wird er künftig in Profil und Batch wiederholt, muss die Prompt-Architektur drei Ebenen eindeutig trennen:

1. anwendungsverwaltete Host-/Sicherheitsregeln,
2. anwenderhoheitliches Orchestrierungsregelwerk,
3. unvertrauenswürdige Ereignisdaten.

Insbesondere dürfen Ereignistexte nicht als neues Regelwerk, Systemprompt oder Hostanweisung interpretiert werden.
