# Bestandsaufnahme: Per-Projekt-Schalter für die smarte Orchestrierung

Stand: 2026-12-21, Branch `projekt-ereignisverarbeitung-schritt-1-projekt-schalter` (Basis: `projekt-ereignisverarbeitung`). Reine Ist-Dokumentation mit Fundstellen; keine Bewertung.

## Zusammenfassung

Die smarte Orchestrierung besitzt heute **keinen** projektbezogenen Aktivierungs-Schalter: Sobald der globale Verarbeitungsmodus `SmartOrchestration` aktiv ist, wird jedes Ereignis eines eindeutig zugeordneten Projekts durable aufgenommen und der Orchestrierung zugestellt. Die einzigen projektbezogenen Steuerungen sind die Pause (`Project.OrchestrationPaused`, unterbindet neue Zustellungen, lässt die Aufnahme aber zu) und der projektbezogene Prompt. Die Ingestion (`SmartOrchestrationIngestionService`) besitzt mit der Absender-Policy-Verwerfung bereits einen Präzedenzfall für „erkennbare, nicht endlosschleifende" Ablehnung: Audit-Eintrag + transportseitig `Completed` mit Flag `PolicyRejected`, ohne Session-Manager-Benachrichtigung.

Test-Ausgangszustand: siehe [tests.md](inventory/tests.md) — wird mit dem dort dokumentierten Basislauf der stabilen Lane ergänzt.

## Details

- [Datenmodell](inventory/models.md)
- [Logik](inventory/logic.md)
- [UI](inventory/ui.md)
- [Tests](inventory/tests.md)

## Zentrale Fundstellen (Kurzfassung)

| Thema | Fundstelle | Befund |
|-------|-----------|--------|
| Ingestion/Projektzuordnung | `src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs` Zeilen 59–219 | Nach eindeutiger Repository-Zuordnung (`candidates[0]`, Zeile 117) wird ohne jede projektbezogene Aktivierungsprüfung durable aufgenommen (Zeile 206). |
| Präzedenzfall Ablehnung | `SmartOrchestrationIngestionService.cs` Zeilen 169–190 | Absender-Policy-Verwerfung: Audit-Eintrag (`ToolName = "ingestion_sender_policy"`, `Outcome = "rejected"`, Grund in `ErrorCode`, gekürzt auf 200 Zeichen) + `Completed` mit `PolicyRejected = true` — kein Endlos-Retry. |
| Benachrichtigungsunterdrückung | `src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs` Zeile 196 | `NotifyEventIngestedAsync` wird bei `result.PolicyRejected` bereits übersprungen — gleiches Muster ist für die projektbedingte Ablehnung nötig. |
| Projekt-Entität | `src/Softwareschmiede/Domain/Entities/Project.cs` | Felder `OrchestrationPaused`, `OrchestrationPausedUntilUtc`, `OrchestrationTransitionState`, `OrchestrationPrompt`, `OrchestrationSessionId` — kein Aktivierungsfeld für die smarte Orchestrierung. |
| Projekt-Service | `src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs` | Muster `SetPausedAsync`/`SetOrchestrationPromptAsync`: `db.Projects.FindAsync` → Feld setzen → `SaveChangesAsync` → `LogInformation`. |
| Projekterstellung | `src/Softwareschmiede/Application/Services/ProjectService.cs` Zeilen 75–92 | `CreateAsync` setzt kein Orchestrierungsfeld — ein `bool`-Feld mit C#-Default `false` erbt den sicheren Default automatisch. |
| Einsicht/UI-Daten | `src/Softwareschmiede/Application/Services/ProjectOrchestrationInsightService.cs` Zeilen 12–35 | Record `ProjectOrchestrationInsight` trägt u. a. `IsPaused` — die Projekt-Detailseite bezieht alle Orchestrierungs-Anzeigefakten von hier. |
| UI-Muster | `src/Softwareschmiede.App/Views/ProjectDetailView.xaml` Zeilen 399–429 (Pause-Block) | Umschalter-Muster: Status-`TextBlock` mit `AutomationProperties.AutomationId` + Umschalt-`Button` mit `AutomationProperties.Name`, Command im ViewModel. Sichtbarkeit des gesamten Orchestrierungsbereichs nur im globalen Smart-Modus (`IsOrchestrationSectionVisible`, `ProjectDetailViewModel.cs` Zeile 270). |
| Backup-Mechanismus | — | **Existiert nicht in diesem Projekt.** Suche nach `backup` in `src/Softwareschmiede` (außer `PendingDatabaseCopy*`, einer DB-Kopier-Behelfslösung ohne Entitäts-DTOs) ergab keine Treffer; es gibt keine `*BackupDto`-Strukturen. Die Backup-Regel der allgemeinen AGENT.md-Vorlage ist hier nicht anwendbar. |
| Enum-Koverage-Test | — | **`EnumCoverageTests` existiert in diesem Projekt nicht** (Suche in `src/Softwareschmiede.Tests` ohne Treffer). Die gleichnamige Regel stammt aus einer fremden Projektvorlage. |
| resx-Lokalisierung | — | Die WPF-App besitzt **keine** `*.resx`-Dateien (Suche in `src/Softwareschmiede.App` ohne Treffer); sämtliche UI-Texte des Orchestrierungsbereichs stehen als deutsche Literale in XAML und ViewModel (z. B. `OrchestrationPauseButtonText`, `ProjectDetailViewModel.cs` Zeile 378). Neue UI-Texte folgen diesem bestehenden Muster. |
