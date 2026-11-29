# Interfaces — Bestandsaufnahme

## `IActiveWorkItemsService`

Datei: `src/Softwareschmiede/Application/Services/IActiveWorkItemsService.cs`

Interface-Doku (Zeile 5): „Stellt die Datenquelle für die Seitenleisten-Anzeige aktiver
Aufgaben bereit." — erwähnt **nicht**, dass dieselbe Methode auch die fachliche
Auto-Shutdown-Zählung (`RunningAutomationsCount`) und die Update-Sicherheitsprüfung
(`CliUpdateSafetyService`) speist. Die Kappung gilt dadurch für Anzeige **und** Zählung.

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `GetActiveWorkItemsAsync` | `CancellationToken ct = default` | `Task<List<WorkItem>>` | Alle aktiven Aufgaben für die Seitenleisten-Anzeige (aktuell implizit auf 20 gekappt). |

Implementiert von: `WorkItemService` (`src/Softwareschmiede/Application/Services/WorkItemService.cs:15`).
DI: `services.AddScoped<IActiveWorkItemsService>(sp => sp.GetRequiredService<WorkItemService>())`
(`src/Softwareschmiede.App/App.xaml.cs:216`).
Test-Fakes: `FakeActiveWorkItemsService` (`RunningAutomationsCountTests.cs:253`),
`DelayingActiveWorkItemsService` (`MainWindowViewModelTests.cs:1086`),
`CountingActiveWorkItemsService` (`MainWindowViewModelTests.cs:1128`).

## `IRunningAutomationsCount`

Datei: `src/Softwareschmiede/Application/Services/IRunningAutomationsCount.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `CountAsync` | `CancellationToken ct = default` | `Task<int>` | Zählt aktive Aufgaben, deren Klassifikation `AiExecutionState.Running` ergibt (plus `Verzögert`-SCM-Ereignisse in der Implementierung). |

Implementiert von: `RunningAutomationsCount` (Singleton, `App.xaml.cs:349–351`).
Verbraucher: `AutoShutdownOrchestrator`, `StatusSnapshotProjector`.

## `IRunningAutomationStatusSource`

Datei: `src/Softwareschmiede/Domain/Interfaces/IRunningAutomationStatusSource.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `RunningCountChanged` (Event) | — | `Action<int,int>?` | Änderung der laufenden Automatisierungs-Anzahl (vorher/nachher); `MainWindowViewModel` lädt die Liste darüber neu. |
| `GetRunningCount` | — | `int` | Anzahl laufender Automatisierungen (Live-Handle-Sicht). |
| `IsRunning` | `Guid workItemId` | `bool` | Ob für eine Aufgabe aktuell eine Automatisierung läuft. |
| `GetLiveRunStatus` | `Guid workItemId` | `WorkItemRunStatus?` | Live-Substatus: `null` = kein gehandelter Prozess, `WaitingForInput` bei Eingabewartestellung, sonst `Running`. Speist `ActiveWorkItemPanelItem.LiveRunStatus` und `RunningAutomationsCount`. |

## `ICliExecutionLimitSource`

Datei: `src/Softwareschmiede/Application/Services/ICliExecutionLimitSource.cs`

Implementiert von `AiExecutionService`. Relevant, weil `GetScmPromptSession` die
Korrelationsquelle der `VerarbeitungUngeklärt`-Prüfung ist (der `ScmEventOrchestrator`
injiziert allerdings die konkrete Klasse `AiExecutionService cli`, nicht das Interface).

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `GetRunningWorkItemIds` | — | `IReadOnlyCollection<Guid>` | Aufgaben-IDs mit laufendem CLI-Prozess-Handle. |
| `GetScmPromptSession` | `Guid workItemId` | `IScmPromptSessionAdapter?` | SCM-Promptsitzung der Aufgabe oder `null` (nur bei verifiziertem Startvertrag vorhanden). |

## `IScmPromptSessionAdapter`

Datei: `src/Softwareschmiede/Application/Services/ScmPromptSessionAdapter.cs` (Interface ab Zeile 24)

Für den Korrelationsverdacht relevante Member: `IsAlive` (Sitzung lebt),
`CliRunId` (`Guid` — wird in `ReconcileAttemptAsync`/`ReconcilePreparationAttemptAsync`
gegen die persistierte `ScmIncomingEvent.CliRunId` des Versuchs verglichen),
`PluginPrefix`, `WaitForInputReadyAsync`, `ConfirmReady`, `CliRecognition`, `IsBusy`,
`ReadySinceUtc` (Stabilisierungsfrist via `TryGetPendingStabilityDeadlineUtc`).

## `ICliUpdateSafetyService`

Datei: `src/Softwareschmiede/Application/Services/Updates/UpdateInterfaces.cs` (Zeile 37;
Rückgabetyp `CliUpdateSafetyResult` in `UpdateModels.cs:169`)

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `CheckAsync` | `CancellationToken ct = default` | `Task<CliUpdateSafetyResult>` | Zählt riskante aktive CLI-Aufgaben vor einem Programmupdate — nutzt intern `WorkItemService.GetActiveWorkItemsAsync` und erbt dessen `Take(20)`-Kappung. |
