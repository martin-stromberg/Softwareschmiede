# Bestandsaufnahme — Schritt 6 Prompt-Vertrag

Stand: 2026-01-06, Branch `projekt-ereignisverarbeitung-schritt-6-prompt-vertrag`  
Detaildokumente:

- `inventory/prompt-vertrag.md` — Systemprompt, Initial-/Batchprompt, Zwischenprompt-Interaktion
- `inventory/skill-bruecke.md` — Devin-/Copilot-Layouts, Skill-Konventionen, Inventory-Scanner
- `inventory/aktivierung-ui.md` — Aktivierungspfade, DF-4-Lücke, klassische Prompt-Anhänge/UI

## Kernbefunde

1. **Der Systemprompt ist nicht generisch.** `OrchestrationPromptComposer.BuildSystemPrompt` (`src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs:22-72`) enthält neben den zulässigen Host-Regeln den Abschnitt „Deine Aufgabe“ (Zeilen 33-39), der SCM-Ereignisarten nennt und Aufgabenstart/CLI-Steuerung/Abschluss/Pause als Verhaltensziel beschreibt.
2. **Ergänzungsprompts werden zwar erneut zugestellt, aber nicht verankert.** `ProjectOrchestrationSessionHost.EnsureSessionAsync` lädt sie bei jedem Sessionstart (`src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:1472-1477`) und übergibt sie an `BuildInitialPrompt` (Zeilen 1642-1648). Der an das Backend übergebene Systemprompt ist dagegen ausschließlich `BuildSystemPrompt()` (Zeilen 1509-1513). `BuildBatchPrompt` (Zeile 1060) kennt die Ergänzungsprompte gar nicht.
3. **AGENTS.md-/Agent-Profil sind der eigentliche Systempromptträger.** Devin schreibt `AGENTS.md` in `DevinOrchestrationLayoutFactory.WriteAgentsProfile` (`src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationLayoutFactory.cs:242-256`); Copilot schreibt `agents/softwareschmiede-orchestrator.agent.md` in `CopilotOrchestrationLayoutFactory` (Zeilen 106-214). Beide erhalten lediglich `launch.SystemPromptMarkdown` — dort fehlt heute der Ergänzungsprompt.
4. **Prompt-only ist bereits explizit modelliert, enthält aber eine Konfliktstelle.** `BuildInitialPrompt(..., userPromptOnly: true)` verwendet eine eigene Verstärkung ohne Ereignisrekonstruktion (`OrchestrationPromptComposer.cs:74-118`, Aufruf Zeile 1647), hängt aber derzeit dennoch globale/projektbezogene Orchestrierungsprompte an (Zeilen 192-206). Das muss gegen die Schritt-1-Garantie neu bewertet werden.
5. **Skill-Brücke fehlt vollständig.** Die Devin-Factory erzeugt nur `config.json`, `AGENTS.md`, `mcp_config.json` unter `<sessionroot>/home/AppData/Roaming/devin/`; die Copilot-Factory nur `config.json`, Agent-Profil und MCP-Konfiguration unter `<sessionroot>/copilot-home/`. Es existiert kein `skills/`-Spiegel, keine Referenz und keine Nutzerdokumentation.
6. **DF-4 ist nicht erzwungen.** `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` (`src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs:154-161`) schreibt den Schalter ohne Promptprüfung. Ein bereits aktivierter Bestand ohne Ergänzungsprompt startet und verarbeitet weiter, ohne befundene Blockade.
7. **Die klassischen Anhänge sind fachlich nur im klassischen Pfad verdrahtet.** `ScmPromptAppendix.Resolve` wird ausschließlich in `ScmEventOrchestrator.cs` um Zeile 412 verwendet; die smarten Orchestrierungspfade verwenden sie nicht. Die UI blendet den Bereich im smarten Modus zwar aus (`SettingsViewModel.cs:899-900`), kennzeichnet die fünf Felder im klassischen Modus aber nicht unmittelbar und unmissverständlich mit „wirkt nur im klassischen Modus“ (`SettingsView.xaml:653-718`).

## Querschnittsliste

- Prompt-Zusammensetzung: `OrchestrationPromptComposer` (System-, Initial-, Benutzer-Zwischen-, Batchprompt)
- Session-/Hostpfad: `ProjectOrchestrationSessionHost` (Sessionstart, Initialprompt, Batchzustellung, Zwischenprompt-Ausnahme, Recovery)
- Backend-Startverträge: `OrchestrationAgentProcessLaunch.SystemPromptMarkdown`, `CopilotOrchestrationAgentBackend.StartAsync`, `DevinOrchestrationAgentBackend.StartAsync`
- Layouts: `CopilotOrchestrationLayoutFactory`, `DevinOrchestrationLayoutFactory`, `IsolatedAcpProcessFactory` (Reparse-Point-/Home-Isolation-Regeln)
- Skill-Inventur: `DevinUserToolingInventoryScanner` (fail-closed MCP-Namenskollision; Skills werden nur aggregiert gezählt)
- Aktivierung: `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync`, `ProjectOrchestrationSessionManager`, `ProjectOrchestrationSessionHost`, `ProjectOrchestrationMcpToolService` (frische Schalterprüfung)
- Klassischer Pfad: `ScmPromptAppendix`, `ScmEventOrchestrator`, `AppSettingService.GetScmPromptAppendicesAsync`
- UI: `SettingsView.xaml`/`SettingsViewModel.cs` (fünf Anhänge und globaler Orchestrierungsprompt), `ProjectDetailView.xaml`/`ProjectDetailViewModel.cs` (projektbezogener Prompt und Projektschalter)

## Persistenz, Backup, Enums

Für diese Anforderung sind keine neuen persistierten Felder oder Enum-Mitglieder vorgesehen. Die vorhandenen Felder `OrchestrationPrompts` und `Project.OrchestrationPrompt` werden wiederverwendet. Daher ist keine Backup-Erweiterung erwartet; die Negativprüfung bleibt Teil des Abschlussnachweises.
