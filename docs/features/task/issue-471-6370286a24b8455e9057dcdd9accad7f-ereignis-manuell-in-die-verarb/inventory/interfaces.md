# Interfaces und Contracts — SCM-Ereignis-Warteschlange

Betroffene Schnittstellen der Anforderung „SCM-Ereignis manuell in die Verarbeitung erzwingen" (Issue #471).

## `IScmPromptSessionAdapter`
Datei: `src/Softwareschmiede/Application/Services/ScmPromptSessionAdapter.cs` (Zeilen 24–62); Implementierung: `ScmPromptSessionAdapter`

Rungebundene sichere SCM-Texteingabe und Prüfung des lokalen Antwortkanals.

| Methode / Member | Parameter | Rückgabewert | Zweck |
|------------------|-----------|--------------|-------|
| `CliRunId` | — | `Guid` | Identität des tatsächlichen Prozessstarts. |
| `WorkingDirectory` | — | `string` | Beim Start erfasstes Arbeitsverzeichnis. |
| `PluginPrefix` | — | `string` | Beim Start gewähltes Plugin. |
| `Session` | — | `ITerminalSession` | Gebundene Terminalsession. |
| `IsAlive` | — | `bool` | Prozess und Session leben noch. |
| `IsBusy` | — | `bool` | Eingabe darf beschäftigten Turn nicht unterbrechen. |
| `ReadyStatus` | — | `ScmPromptReadyStatus` | Aktueller Nachweis einer KI-Eingabe. |
| `ReadySinceUtc` | — | `DateTimeOffset?` | Zeitpunkt des letzten `Ready`-Übergangs (Stabilisierungsfrist). |
| `ReadyStatusChanged` | — | `event Action<ScmPromptReadyStatus>?` | Feuert bei Bereitschaftswechsel (verdrahtet in `AiExecutionService` → `ScmStartCheckTrigger`). |
| `CliRecognition` | — | `ScmCliRecognition` | Erkannter CLI-Typ/Versionszustand. |
| `WaitForInputReadyAsync(ct)` | `CancellationToken` | `Task<ScmPromptReadyStatus>` | Wartet auf echtes Promptsignal (max. ~2 s Aufrufzyklus). |
| `CheckExchangeAccessAsync(exchangePath, ct, sessionName)` | `string`, `CancellationToken`, `string?` | `Task<ScmExchangeAccess>` | Startvertrags- und Dateitool-Kanalprobe des Antwortkanals — laut Anforderung **nicht** überstimmbare Schutzprüfung. |
| `ConfirmReady(runId)` | `Guid` | `bool` | Explizite einmalige Bestätigung des sichtbaren Laufs. |
| `WritePromptAsync(prompt, ct)` | `string`, `CancellationToken` | `Task` | Prüft Sessionidentität/Ready erneut vor genau einer Texteingabe; wirft bei Kanalverweigerung. |

## `IDialogService`
Datei: `src/Softwareschmiede.App/Services/IDialogService.cs`; Implementierung: `WpfDialogService` (delegiert an `PluginSelectionDialogService`)

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `ConfirmDialog(message, title)` | `string`, `string` | `bool` | Bestätigungsabfrage — genutzt von `ResendCommand`, `CancelCommand` und der Live-Sitzungs-Bestätigung in `OpenAsync`; Kandidat für den Force-Bestätigungsdialog. |
| `ShowPluginSelectionDialogAsync(availablePlugins, currentSelection, ct)` | `IEnumerable<string>`, `string?`, `CancellationToken` | `Task<PluginSelectionResult>` | CLI-Auswahldialog (Wiederverwendung beim Erzwingen ohne CLI-Zuordnung laut Anforderung). |

## `ICliExecutionLimitSource`
Datei: `src/Softwareschmiede/Application/Services/ICliExecutionLimitSource.cs`; Implementierung: `AiExecutionService`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `GetRunningWorkItemIds()` | — | `IReadOnlyCollection<Guid>` | Aufgaben-IDs laufender CLI-Prozess-Handles (Belegungszählung). |
| `GetScmPromptSession(workItemId)` | `Guid` | `IScmPromptSessionAdapter?` | SCM-Promptsitzung der Aufgabe (Freigaberegel `Ready`-Prompt). |

## `IRunningAutomationStatusSource`
Datei: `src/Softwareschmiede/Domain/Interfaces/IRunningAutomationStatusSource.cs`; Implementierung: `AiExecutionService`

| Methode / Member | Parameter | Rückgabewert | Zweck |
|------------------|-----------|--------------|-------|
| `RunningCountChanged` | — | `event Action<int,int>?` | Sinkende Laufzählung löst `ScmStartCheckService`-Prüfung aus. |
| `GetRunningCount()` | — | `int` | Anzahl laufender Automatisierungen. |
| `IsRunning(workItemId)` | `Guid` | `bool` | Läuft für die Aufgabe eine Automatisierung. |
| `GetLiveRunStatus(workItemId)` | `Guid` | `WorkItemRunStatus?` | Live-Lauf-Substatus. |

## `IScmEventSource`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/IScmEventSource.cs`; implementiert vom SCM-Plugin (in Tests: `Mock<IGitPlugin>.As<IScmEventSource>()`)

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `GetEventRepositoryAsync(repository, ct)` | `ScmRepositoryContext` | `Task<ScmEventRepository>` | Löst den aktuellen Repository-Stand auf; `RepositoryId`-/`CanWrite`-Prüfung im Dispatch (nicht überstimmbar). |
| `ReadEventsAsync(request, ct)` | `ScmEventReadRequest` | `Task<ScmEventBatch>` | Liest Ereignis-Batches (Poll). |
| `EnumerateReferencesAsync(repository, watermark, ct)` | `ScmEventRepository`, `DateTimeOffset?` | `Task<IReadOnlyList<ScmEventReference>>` | Repository-weite Referenz-Enumeration. |
| `ReadIssueAsync(reference, ct)` | `ScmEventReference` | `Task<Issue?>` | Issue-Stand (Aufbereitungs-Lebendprüfung). |
| `ReadPullRequestAsync(reference, ct)` | `ScmEventReference` | `Task<PullRequest?>` | PR-Stand. |

## `IScmEventResponder`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/IScmEventResponder.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `ReconcileResponseAsync(request, ct)` | `ScmResponseRequest` | `Task<ScmResponseResult?>` | Remote-Abgleich vor dem Schreiben. |
| `ExecuteResponseAsync(request, ct)` | `ScmResponseRequest` | `Task<ScmResponseResult>` | Remote-Aktion ausführen (Outbox). |

## `ScmEventChangeNotifier`
Datei: `src/Softwareschmiede/Application/Services/ScmEventOptions.cs` (Zeilen 15–21, `sealed`, Singleton)

| Member | Art | Zweck |
|--------|-----|-------|
| `Changed` | `event Action?` | Wird nach dauerhaften Änderungen publiziert; `ScmEventQueueViewModel` abonniert → Hintergrund-Refresh. |
| `Notify()` | `public void` | Publiziert eine Änderung (Dispatcher-`finally`, `CancelAsync`, `MutateAndDispatchAsync`, `AcceptBatchAsync`). |

## `ScmStartCheckTrigger`
Datei: `src/Softwareschmiede/Application/Services/ScmStartCheckService.cs` (Zeilen 20–27, `sealed`, Singleton)

| Member | Art | Zweck |
|--------|-----|-------|
| `Requested` | `event Action?` | Startprüfungs-Anforderung; `ScmStartCheckService` abonniert und koalesziert. |
| `RequestStartCheck()` | `public void` | Fordert ereignisgesteuerte Startprüfung an (non-blocking). |

## `ITerminalSession` (relevanter Ausschnitt)
Datei: `src/Softwareschmiede/Infrastructure/Terminal/` (Interface; Nutzung über `Session` des Adapters)

Vom Dispatch-Pfad genutzte Member: `WritePromptAsync`, `Process`, `Buffer`, `ExitCode`, `Failure`, Events `OutputChunk`/`BufferChanged`/`Exited`/`Failed`. Eine vorhandene Terminal-Session ohne SCM-Adapter löst den Wartegrund „Sitzung ohne geprüften Startvertrag" aus.
