# Tasks: Sofortiges Leeren der Prompt-Eingabe bei erfolgreicher Übergabe (Issue #560, Schritt 2)

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Vertrag | `CliPromptSubmission` Value Object anlegen (`Handover`/`TurnCompletion`) | Offen | — |
| 2 | Vertrag | `ICliSession.WritePromptAsync` auf `CliPromptSubmission`-Rückgabe umstellen inkl. XML-Doku | Offen | — |
| 3 | Vertrag | `IAcpSession.SendPromptAsync` umstellen + `IsTurnInFlight`-Property ergänzen | Offen | — |
| 4 | ACP-Infrastruktur | `AcpJsonRpcConnection`: Schreib-/Antwortphase trennen (`BeginRequestAsync`) | Offen | — |
| 5 | ACP-Infrastruktur | `AcpSession`: atomare Busy-Ablehnung, interne Turn-Pipeline (`RunPromptTurnAsync`), `IsTurnInFlight` | Offen | — |
| 6 | Konsolenpfad | `PseudoConsoleSession.WritePromptAsync` migrieren (Handover == TurnCompletion) | Offen | — |
| 7 | Konsolenpfad | `TerminalReplaySession.WritePromptAsync` migrieren | Offen | — |
| 8 | Konsolenpfad | `ScmCoordinatedTerminalSession.WritePromptAsync` migrieren (koordinierte Handover-Task) | Offen | — |
| 9 | Konsolenpfad | `ScmE2ETerminalSessionFactory`-Hülle migrieren | Offen | — |
| 10 | UI | `AcpSessionViewModel`: Leerung bei bestätigter Übergabe, Busy-Vorprüfung mit Rückmeldung, Text-Erhalt bei Fehlschlag, eingriffslose Turn-Beobachtung | Offen | — |
| 11 | Promptvorlage | `TaskDetailViewModel.SelectPromptTemplateAsync` auf `Handover` umstellen | Offen | — |
| 12 | Zeitsteuerung | `PromptScheduleDispatchService.SendPromptAsync` auf `Handover` umstellen | Offen | — |
| 13 | SCM-Adapter | `ScmAcpPromptSessionAdapter` + `ScmPromptSessionAdapter` verhaltensgleich auf `TurnCompletion` migrieren | Offen | — |
| 14 | Orchestrierung | `OrchestrationExecutionGateway.SendPromptAsync` auf bestätigte Übergabe umstellen; `delivered`-Semantik in `OrchestrationMcpToolService` präzisieren | Offen | — |
| 15 | Testserver | `ACP_TEST_PROMPT_LOG`-Beobachtbarkeit im `Softwareschmiede.AcpTestServer` ergänzen | Offen | — |
| 16 | Tests | Bestehende Tests/Fakes/Mocks auf neuen Vertrag migrieren | Offen | — |
| 17 | Tests | ViewModel-Unit-Tests: sofortige Leerung, Editierbarkeit, Fehlerwiederherstellung, Turn-Fehler ohne Rückwirkung, Busy-Verhinderung (2 Pfade) | Offen | — |
| 18 | Tests | Integrations-/Sessiontests: Übergabe vor Turn-Ende, Busy-Ablehnung vor Transport, ct-Abbruch nach Übergabe, Testserver-Prompt-Log-Nachweis | Offen | — |
| 19 | Tests | Orchestrierungs-`delivered`-Semantik + Zeitsteuerungs-Semantik absichern | Offen | — |
| 20 | E2E | `E2E_AcpSessionMode` erweitern: Leerung während Busy-Turn, Folgeprompt formulierbar, Verhinderung mit Rückmeldung, Screenshots | Offen | — |
| 21 | Abnahme | Voller Build, stabile Lane, OsInterface-Lane, Format-Check, reale E2E-Abnahme + Sichtprüfung | Offen | — |
