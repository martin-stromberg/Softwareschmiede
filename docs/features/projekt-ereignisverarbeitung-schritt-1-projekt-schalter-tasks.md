# Tasks: Per-Projekt-Schalter für die smarte Orchestrierung

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Datenmodell | `Project.SmartOrchestrationEnabled` (`bool`, Default `false`) mit XML-Doku anlegen | Offen | — |
| 2 | Datenmodell | EF-Migration `AddProjectSmartOrchestrationEnabled` per `dotnet ef` erzeugen (`defaultValue: false`) | Offen | — |
| 3 | Logik | `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` ergänzen | Offen | — |
| 4 | Logik | `ProjectOrchestrationInsight`-Record und `ProjectOrchestrationInsightService`-Projektion erweitern | Offen | — |
| 5 | Logik | `SmartIngestionResult.ProjectDisabled` ergänzen | Offen | — |
| 6 | Logik | Ingestion-Filter in `SmartOrchestrationIngestionService.IngestAsync` (Audit + Completed, keine Aufnahme) | Offen | — |
| 7 | Logik | Benachrichtigungsbedingung in `ScmSmartWorkOrderPullService` um `!result.ProjectDisabled` erweitern | Offen | — |
| 8 | UI | Schalter-Block in `ProjectDetailView.xaml` (erstes Element im Orchestrierungsbereich, Pause-Muster) | Offen | — |
| 9 | UI | ViewModel-Elemente `IsSmartOrchestrationEnabled`/`SmartOrchestrationEnabledText`/`SmartOrchestrationToggleButtonText`/`ToggleSmartOrchestrationEnabledCommand` in `ProjectDetailViewModel` | Offen | — |
| 10 | Tests | Fixture-Opt-in in `SmartOrchestrationIngestionServiceTests` | Offen | — |
| 11 | Tests | Fixture-Opt-in in `ScmSmartWorkOrderPullServiceTests` | Offen | — |
| 12 | Tests | Seed-Opt-in in `E2E_ProjectOrchestration.SeedOrchestrationFixtureAsync` | Offen | — |
| 13 | Tests | `IngestAsync_ShouldRejectAndAudit_WhenProjectSmartOrchestrationDisabled` | Offen | — |
| 14 | Tests | Pull-Integrationstest: deaktiviertes Projekt → Completed-Endmeldung, keine Session-Benachrichtigung | Offen | — |
| 15 | Tests | `SetSmartOrchestrationEnabledAsync`-Persistenztest inkl. Default und Fehlerfall | Offen | — |
| 16 | E2E-Tests | Schalter-Szenario in `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` integrieren (Default-Nachweis, UI-Umschaltung, Persistenz, Geometrie, Screenshot) | Offen | — |
| 17 | Tests | `IngestAsync_ShouldFollowFlagChanges_WithoutRestart` (Neustart-Unabhängigkeit) | Offen | — |
