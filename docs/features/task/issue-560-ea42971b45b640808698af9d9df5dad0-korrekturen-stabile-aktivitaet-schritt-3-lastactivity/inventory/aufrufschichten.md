# Detailinventar: Prompt-Aufrufschichten

- Manueller ACP-UI-Pfad: `AcpSessionViewModel.SendPromptAsync` awaitet bereits `submission.Handover` und leert erst danach das Eingabefeld; eine Aktivitätsaufzeichnung fehlt. Das ViewModel kennt bisher weder Aufgaben-ID noch Persistenzdienste; die Einbettung erfolgt in `TaskDetailView.xaml.cs`.
- Promptvorlagen: `TaskDetailViewModel.SelectPromptTemplateAsync` awaitet bereits `submission.Handover`; Aktivitätsaufzeichnung fehlt. `WorkItemService` ist bereits verfügbar.
- Zeitsteuerung: `PromptScheduleDispatchService.SendPromptAsync` awaitet bereits `Handover`, löscht danach Plan, löst `PromptSent` aus und protokolliert. Die Zustellsemantik aus Schritt 3 ist damit weitgehend vorbereitet; Aktivitätsaufzeichnung fehlt.
- SCM generisch und Issue-Aufbereitung: `ScmEventOrchestrator` ruft `adapter.WritePromptAsync`; beide Adapter awaiten intern `Handover`. `Zugestellt` wird bereits nach dieser bestätigten Übergabe gesetzt, Ausnahmen führen zu `ZustellungUngewiss`. Aktivitätsaufzeichnung fehlt. Die Adapter versenden zusätzlich Zugriffsproben über denselben technischen Kanal; diese dürfen nicht erfasst werden.
- Orchestrierung: `OrchestrationExecutionGateway.SendPromptAsync` awaitet `Handover` und meldet `true` erst bei bestätigter Übergabe. `OrchestrationMcpToolService` bildet `true` auf `state=delivered`, Fehler/Busy bleiben ohne delivered. Aktivitätsaufzeichnung fehlt.
- Konsolen-Tastatur-/Paste-Eingaben laufen über `WriteInputAsync` bzw. `TerminalControl` und besitzen keinen Aktivitätsaufzeichnungspfad; diese Grenze ist einzuhalten.
