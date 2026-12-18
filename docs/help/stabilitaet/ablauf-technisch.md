← [Zurück zur Übersicht](index.md)

# Stabilität & Fehlerbehandlung — Technischer Ablauf

## Übersicht

Der Ablauf beschreibt, wie Fehler an den unterschiedlichen Ausfallstellen der Anwendung erkannt, protokolliert und — soweit möglich — folgenlos für den weiteren Betrieb behandelt werden: beim Anwendungsstart, bei Fire-and-Forget-Aufrufen, beim periodischen Heartbeat, beim Beenden eines CLI-Prozesses und beim Aufbau bzw. Betrieb der ConPTY-Streams.

## Ablauf

### 1. Registrierung der globalen Exception-Handler beim Start

Beteiligte Komponenten:
- `App.OnStartup(StartupEventArgs)` — registriert alle drei Handler, bevor `StartupAsync` aufgerufen wird
- `Application.DispatcherUnhandledException` — Ereignis für unbehandelte Exceptions im WPF-UI-Thread
- `AppDomain.CurrentDomain.UnhandledException` — Ereignis für unbehandelte Exceptions auf allen anderen Threads
- `TaskScheduler.UnobservedTaskException` — Ereignis für Task-Exceptions, die nie abgefragt wurden

Ablauf:
1. `App.OnStartup` initialisiert zuerst den Serilog-Logger (`Log.Logger`) über die zentrale Fabrik `AppLoggingConfiguration` (täglich rollierender File-Sink mit Größenlimit 100 MiB, sequenznummerierter Rollierung am Limit und höchstens 14 aufbewahrten Dateien; enger `MinimumLevel`-Override der EF-Core-Kategorie `Microsoft.EntityFrameworkCore.Database.Command` auf `Warning`, temporär auf `Information` schaltbar per Umgebungsvariable `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING=1`).
2. Direkt danach werden die drei Handler registriert:
   - `DispatcherUnhandledException += OnDispatcherUnhandledException;`
   - `AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;`
   - `TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;`
3. Erst danach wird `await StartupAsync(e)` aufgerufen (Host-Aufbau, DI, Datenbankmigration, `MainWindow.Show()`).
4. `StartupAsync` selbst ist zusätzlich in ein try-catch eingebettet: Schlägt der Start insgesamt fehl, wird `Log.Logger.Fatal(...)` protokolliert, dem Anwender eine `MessageBox` mit der Fehlermeldung angezeigt und die Anwendung kontrolliert mit `Shutdown(1)` beendet.
5. Innerhalb von `StartupAsync` sind zwei Teilschritte zusätzlich einzeln try-catch-geschützt, damit ein Fehler dort **nicht** zum Shutdown der gesamten Anwendung führt:
   - `_host.Services.GetRequiredService<CliProcessManager>()` — bei Fehler läuft die Anwendung ohne CLI-Funktionalität weiter.
   - `mainWindow.Show()` — bei Fehler wird nur geloggt, kein Shutdown.

### 2. Verhalten der drei globalen Handler

- `OnDispatcherUnhandledException(sender, e)`: Loggt `e.Exception` als `LogError("Unbehandelte Exception im UI-Thread.")` und setzt anschließend `e.Handled = true` — die Anwendung läuft weiter.
- `OnAppDomainUnhandledException(sender, e)`: Loggt `e.ExceptionObject as Exception` als `LogError("Unbehandelte Exception außerhalb des UI-Threads.")`. Da `AppDomain.UnhandledException` den Prozessabbruch nicht verhindern kann, dient dieser Handler nur der letzten Diagnose vor dem Absturz.
- `OnUnobservedTaskException(sender, e)`: Loggt `e.Exception` als `LogError("Unbeobachtete Task-Exception.")` und ruft `e.SetObserved()` auf, damit der Finalizer-Thread die Exception nicht erneut wirft.

### 3. Fire-and-Forget-Aufruf mit `SafeFireAndForget`

Beteiligte Komponenten:
- `AsyncTaskExtensions.SafeFireAndForget(this Task task, ILogger logger, string operationName)`

Ablauf:
1. Eine Codestelle löst einen asynchronen Aufruf aus, dessen Ergebnis nicht abgewartet werden soll (z. B. `CliProcessManager.StartHeartbeat`, `AiExecutionService.PersistFailureAsync`, die `CurrentView`-/`ProjectId`-/`WorkItemId`-Setter der ViewModels, `ProjectDetailView.IssueDoubleClick`). `PseudoConsoleSession.ReadLoopAsync` bildet eine Ausnahme: Sie fängt alle Exceptions bereits intern ab und läuft als eigenständiger, ab Konstruktion gestarteter Hintergrund-Task (`_readLoopTask`), unabhängig vom UI-Lebenszyklus.
2. Statt `_ = task;` wird `task.SafeFireAndForget(_logger, "Bezeichnung")` aufgerufen.
3. `SafeFireAndForget` registriert `task.ContinueWith(...)` auf `TaskScheduler.Default` (läuft also nicht zwingend auf dem UI-Thread):
   - Ist der Task fehlgeschlagen (`t.IsFaulted`): `logger.LogError(t.Exception, "Unexpecteder Fehler in {OperationName}", operationName)`.
   - Ist der Task abgebrochen (`t.IsCanceled`): `logger.LogInformation("Operation {OperationName} wurde abgebrochen", operationName)`.
   - Bei Erfolg: keine Aktion.
4. Die aufrufende Methode kehrt sofort zurück; die Exception wird niemals zum Aufrufer propagiert.

### 4. Heartbeat-Update mit Concurrency-Schutz pro Aufgabe

Beteiligte Komponenten:
- `CliProcessManager.StartHeartbeat(Guid workItemId)` / `StopHeartbeat(Guid workItemId)`
- `CliProcessManager._updateSemaphores` — `ConcurrentDictionary<Guid, SemaphoreSlim>`, ein Semaphore je Aufgabe statt eines einzigen klassenweiten Semaphores
- `CliProcessManager.UpdateAsync(Guid workItemId)`
- `CliProcessManager._lifecycleLock` / `_disposed` — Blattsperre und Abschaltsignal aller Timer-/Subscription-Anlagepfade

Ablauf:
1. `StartHeartbeat(workItemId)` läuft unter `_lifecycleLock`: Bei gesetztem `_disposed` kehrt es sofort zurück; sonst ersetzt `StartHeartbeatCore` einen etwaigen Alt-Timer — es legt `_updateSemaphores[workItemId] = new SemaphoreSlim(1, 1)` an und startet danach einen `Timer` mit 30-Sekunden-Intervall. Eine zweite, konditionalisierte Anlage existiert in `EnsureRunDataAsync` (nur wenn noch kein Timer läuft — siehe Abschnitt 4a).
2. Jeder Timer-Tick ruft `UpdateAsync(workItemId).SafeFireAndForget(_logger, "CliProcessManager.UpdateAsync")` auf.
3. `UpdateAsync`:
   - Ermittelt das zur Aufgabe gehörende Semaphore; ist es nicht mehr vorhanden (Heartbeat zwischenzeitlich gestoppt), kehrt die Methode sofort zurück.
   - `await semaphore.WaitAsync()` serialisiert überlappende Ticks **derselben** Aufgabe. Heartbeats anderer Aufgaben sind davon unberührt, da jede Aufgabe ihr eigenes Semaphore besitzt.
   - Im try-Block: Prüft, ob der Prozess noch läuft (`AiExecutionService.IsRunning`); wenn nicht, wird der Heartbeat gestoppt. Sonst wird der In-Memory-`LastHeartbeat` des Handles aktualisiert und die Laufdaten über `EnsureRunDataAsync` → `WorkItemService.EnsureActiveRunAsync` sichergestellt (heilt zugleich fehlende `ActiveRunId`-Werte — siehe Abschnitt 4a).
   - Bei Exception: `LogWarning`, kein Rethrow — der nächste Tick versucht es erneut.
   - Im finally-Block: `semaphore.Release()`, abgesichert gegen `ObjectDisposedException` (falls das Semaphore innerhalb desselben Aufrufs durch `StopHeartbeat` bereits disposed wurde).
4. `StopHeartbeat(workItemId)` entfernt unter `_lifecycleLock` sowohl den Timer als auch das Semaphore aus den jeweiligen Dictionaries und disposed beide.

### 4a. Laufdaten-Selbstheilung und periodischer Abgleich

Damit die persistierten Laufdaten (`ActiveRunId`, `LastHeartbeatUtc`, `RunStatus`, `ExecutionStatus`) eines laufenden CLI-Prozesses auch dann (wieder)hergestellt werden, wenn das `Started`-Ereignis nie feuerte (Session-Wiederverwendung) oder ein Persistenzschritt scheiterte, existiert im `CliProcessManager` ein zentraler Selbstheilungspunkt mit vier Auslösern — davon einer unabhängig von jeglicher Event-Zustellung (Issue #342).

Beteiligte Komponenten:
- `CliProcessManager.EnsureRunDataAsync(Guid workItemId)` — zentraler Selbstheilungspunkt
- `CliProcessManager._abgleichTimer` / `AbgleichTickAsync` / `ReconcileTickAsync` — periodischer Abgleich im 30-s-Rhythmus (`ReconcileInterval` = `HeartbeatInterval`)
- `CliProcessManager._reconcileRunning` — `Interlocked`-Überlappungswächter des Abgleichs
- `CliProcessManager._lifecycleLock` / `_disposed` — atomare, dispose-sichere Anlage von Heartbeat-Timern und `RuntimeStatusChanged`-Subscriptions aus allen parallelen Auslösepfaden
- `AiExecutionService.GetRunningWorkItemIds` — IDs aller Aufgaben mit laufendem Handle (`!HasExited`, Exception-tolerant)
- `AiExecutionService.CliRunActive` / `NotifyRunActive` — Signal „laufender Prozess ohne Started-Ereignis" (Wiederverwendungspfade)
- `WorkItemService.RunGates` — statische `ConcurrentDictionary<Guid, SemaphoreSlim>`; serialisiert prozessweit alle Laufdaten-Mutationen einer Aufgabe (`StartAsync`, `CompleteAsync`, `ResetStartAsync`, `SetActiveRunAsync/EndActiveRunAsync/EnsureActiveRunAsync`)
- `WorkItemService.EnsureActiveRunAsync` — idempotente Persistenzoperation; `runningGuard` und `runStatusProvider` werden erst innerhalb der gehaltenen Sperre ausgewertet
- `CliRuntimeStatusExtensions.ToWorkItemRunStatus` — zentrales Mapping `CliRuntimeStatus` → `WorkItemRunStatus?`

Ablauf:
1. **Auslöser:** `OnCliRunActive` (Signal auf Wiederverwendungspfaden), `OnRuntimeStatusChanged` (Session wechselt zu `Running`/`WaitingForInput`), `UpdateAsync` (Heartbeat-Tick) und `ReconcileTickAsync` rufen jeweils `EnsureRunDataAsync(workItemId)` auf.
2. `EnsureRunDataAsync`:
   - `IsRunning` `false` → Rückkehr ohne Aktion (verwaiste Zustände werden nie wieder aktiv geschrieben).
   - Unter `_lifecycleLock`: `_disposed` → Rückkehr; sonst `StartHeartbeatCore` nur, wenn noch kein Timer läuft (der Takt wird nicht zurückgesetzt).
   - `SubscribeRuntimeStatus` — unter `_lifecycleLock` atomar und idempotent (dieselbe Session → keine Doppel-Registrierung; Alt-Registrierung wird vorab bereinigt).
   - `ExecuteWithWorkItemServiceAsync` → `EnsureActiveRunAsync` mit `runningGuard` (`IsRunning`) und `runStatusProvider` (Live-Substatus der Session) — TOCTOU-/Stale-Write-Schutz durch Auswertung innerhalb der `RunGates`-Sperre.
3. `AbgleichTickAsync` (Timer-Callback, fire-and-forget): `Interlocked.Exchange(ref _reconcileRunning, 1)` — läuft noch ein vorheriger Durchlauf, wird der Tick übersprungen statt sich aufzustauen; danach `ReconcileTickAsync`: `GetRunningWorkItemIds()` iterieren und pro Aufgabe `EnsureRunDataAsync` aufrufen. Fehler je Aufgabe werden isoliert geloggt (`LogWarning`) und brechen den Durchlauf nicht ab.
4. `Dispose()` räumt `_abgleichTimer` ab, meldet beide Events ab und setzt unter `_lifecycleLock` `_disposed = true`, **bevor** die Dictionaries geleert werden — ein in-flight Abgleich-/Heartbeat-Tick oder ein knapp vor der Event-Abmeldung eintreffender Aufruf kann danach keine Timer oder Subscriptions mehr anlegen (Dispose-Race).

### 5. Geschützte Prozessende-Behandlung (klassischer Start und Terminal-Session)

Beteiligte Komponenten:
- `AiExecutionService.HandleExitedCoreAsync(Guid workItemId, CliProcessHandle handle, int? exitCode, string logContext, Func<Task>? vorAufraeumenAsync)` — gemeinsame Implementierung für beide Start-Varianten
- `AiExecutionService.StartCliAsync` (klassischer Pipe-Start) — registriert `process.Exited += (_, _) => HandleProcessExitedAsync(workItemId, process, handle, "Standard");` (Exit-Code via `TryGetExitCode`)
- `AiExecutionService.StartTerminalSessionAsync` — registriert `session.Exited += (_, e) => HandleSessionEndedAsync(workItemId, handle, e.ExitCode, "Terminal")` und `session.Failed += (_, e) => HandleSessionFailedAsync(workItemId, handle, e)`; die Session erkennt das Prozessende selbst (`Process.Exited` bzw. Ende des Output-Streams) und ermittelt den Exit-Code PID-wiederverwendungs-sicher über `GetExitCodeProcess` auf dem nativen Prozess-Handle (ConPTY) bzw. `Process.ExitCode` (Pipe)

Ablauf:
1. Der Prozess endet; der klassische Pfad löst `process.Exited` aus, die Terminal-Session ihr `Exited`-Event (bzw. `Failed` bei einem fatalen Laufzeitfehler — wird wie ein Exit ohne Code behandelt → Status `Fehler`).
2. `HandleExitedCoreAsync` wird ausgeführt — der **gesamte** Methodenkörper liegt in einem try-catch.
3. `_handles.TryRemove(workItemId, out _)` entfernt das Handle atomar; gibt `TryRemove` `false` zurück (Handle bereits anderweitig entfernt), kehrt die Methode sofort zurück — jede Aktion wird so nur genau einmal ausgeführt. Wurde zwischenzeitlich ein **neuer** Prozess für dieselbe Aufgabe gestartet (entfernter Handle ≠ übergebener Handle), wird der neue Handle wieder eingetragen und das alte Exit-Event ignoriert.
4. Das optionale `vorAufraeumenAsync`-Callback wird ausgeführt (beim Terminal-Pfad: `DisposeSessionResourcesAsync` — kurzer `DrainOutputAsync`, dann `Session.Dispose()`, was bei parallelem Dispose eine `ObjectDisposedException` werfen kann, danach `OutputSink.CompleteAsync(...)` mit Timeout).
5. Das Ereignis wird mit Exit-Code geloggt, `RaiseRunningCountChanged()` wird aufgerufen.
6. Je nach Zustand wird der Status bestimmt: `Stopped` (absichtlich beendet oder ExitCode 0/null), `Fehler` (ExitCode ≠ 0 und nicht absichtlich beendet). Bei `Fehler` wird zusätzlich `PersistFailureAsync(...).SafeFireAndForget(...)` aufgerufen.
7. `CliProcessStatusChanged?.Invoke(workItemId, status)` benachrichtigt alle Abonnenten (u. a. `CliProcessManager.OnCliProcessStatusChanged`, `TaskDetailViewModel.OnCliProcessStatusChanged`).
8. Tritt in einem der obigen Schritte eine Exception auf, wird sie im äußeren catch-Block als `LogError` protokolliert; der Handler beendet sich normal, ohne die Exception weiterzuwerfen.

Da `CliProcessStatusChanged` ein Multicast-Delegate mit mehreren Abonnenten ist, sind zusätzlich die einzelnen Abonnenten selbst geschützt: `CliProcessManager.OnCliProcessStatusChanged` und `TaskDetailViewModel.OnCliProcessStatusChanged` kapseln ihren jeweiligen Verarbeitungscode in try-catch, damit ein Fehler bei einem Abonnenten die Benachrichtigung der übrigen Abonnenten nicht verhindert.

### 6. Ressourcenfreigabe beim Aufbau der ConPTY-Session

Beteiligte Komponenten (liegen seit der Einführung der Session-Factory in den Launchern, nicht mehr im `AiExecutionService`):
- `Win32PseudoConsoleProcessLauncher.Start(Guid workItemId, TerminalSessionStartSpec spec, ITerminalOutputSink? outputSink)` — startet die normalisierte Spec direkt über die ConPTY-API (keine `cmd.exe`-Hülle mehr)
- `Win32PseudoConsoleProcessLauncher.CreatePseudoConsoleSession(Guid workItemId, PseudoConsole pseudoConsole, Process process, IntPtr nativeProcessHandle, ITerminalOutputSink? outputSink)` — erstellt die Ein-/Ausgabe-`FileStream`s und die `PseudoConsoleSession`
- `SimulatedPseudoConsoleProcessLauncher.Start` — analoges Aufräumen auf dem Pipe-Backend (`process.Kill()` + `Dispose` bei fehlgeschlagener Session-Erzeugung)

Ablauf (`Win32PseudoConsoleProcessLauncher.CreatePseudoConsoleSession`):
1. `inputStream` und `outputStream` werden zunächst `null` initialisiert.
2. Im try-Block werden beide `FileStream`-Instanzen aus den ConPTY-Pipe-Handles erstellt und anschließend die `PseudoConsoleSession` daraus zusammengesetzt (mit `PseudoConsoleSessionContext` inkl. nativem Prozess-Handle und `TerminalSessionOptions`).
3. Schlägt einer der Schritte fehl (Exception zwischen Erstellung der Streams und erfolgreichem Zusammenbau der Session), werden im catch-Block `inputStream?.Dispose()` und `outputStream?.Dispose()` aufgerufen, die Exception wird als `LogError` protokolliert und erneut geworfen (`throw;`), damit der Aufrufer (`Start`) den Fehlerfall behandeln kann.

`Win32PseudoConsoleProcessLauncher.Start` selbst räumt bei einem fehlgeschlagenen Prozessstart ebenfalls auf: Schlägt `PseudoConsoleProcessStarter.Start` fehl, wird `pseudoConsole.Dispose()` aufgerufen; schlägt die Ermittlung des `Process`-Objekts über `Process.GetProcessById` fehl, werden sowohl das native Prozess-Handle (`PseudoConsoleNativeMethods.CloseHandle`) als auch die PseudoConsole geschlossen; schlägt die Session-Erzeugung fehl, wird der bereits laufende Kindprozess zusätzlich per `process.Kill(entireProcessTree: true)` beendet — es bleibt kein verwaister Prozess ohne zugehörige Sitzung zurück. Das native Prozess-Handle geht im Erfolgsfall in die Ownership der Session und wird erst in `PseudoConsoleSession.Dispose()` geschlossen.

### 7. Überwachter Terminal-Lesevorgang (parallele CLI-Ausführungen)

Dieser Schritt betrifft `PseudoConsoleSession` und ist im Detail in der [Terminal-Integration-Dokumentation](../terminal/ablauf-technisch.md) beschrieben. Zusammengefasst:

- Die Leseschleife (`ReadLoopAsync`) läuft in `PseudoConsoleSession` selbst, gestartet im Konstruktor und in `_readLoopTask` gespeichert — unabhängig davon, ob ein `TerminalControl` gebunden ist. Dadurch laufen mehrere CLI-Prozesse parallel weiter, auch wenn ihre Aufgabenseite nicht angezeigt wird (Issue-86).
- `ReadLoopAsync` fängt neben `OperationCanceledException` zusätzlich generische `Exception`en ab, protokolliert sie (`LogError`/`LogWarning`) und beendet die Leseschleife geordnet, statt die Exception unbehandelt zu lassen.
- `PseudoConsoleSession.Dispose()` beendet die Leseschleife nach folgendem Verfahren:
  1. `_readCts.Cancel()` wird aufgerufen, um den CancellationToken zu setzen
  2. `OutputStream.Dispose()` wird aufgerufen — dies ist **kritisch**, da ein blockierter nativer Read (in `ReadLoopAsync`) sonst nur auf den CancellationToken warten würde. Durch das Schließen des Streams endet der Read sofort mit einem I/O-Fehler.
  3. Bewusst **kein** synchrones `_readLoopTask.Wait(...)`: `Dispose()` kann aus dem `Process.Exited`-Handler auf einem ThreadPool-Thread aufgerufen werden — ein Wait würde unter ThreadPool-Druck genau die Threads blockieren, die zum Fortsetzen der eigenen Leseschleife gebraucht werden. Stattdessen läuft die Schleife asynchron aus; eine `ContinueWith`-Continuation räumt `_readCts` nach dem tatsächlichen Ende auf.
  4. Danach werden `InputStream`, `_runtimeStatusTimer`, `PseudoConsole`, das native Prozess-Handle (`CloseHandle`, nur ConPTY-Pfad) und `Process` disposed
  5. Dies stellt sicher, dass keine verwaisten Leseschleifen zurückbleiben und alle Ressourcen korrekt freigegeben werden.
- `TerminalControl` ist reiner Renderer: Es abonniert `PseudoConsoleSession.BufferChanged` und ruft bei jedem Ereignis `Dispatcher.InvokeAsync(InvalidateVisual)` auf, besitzt aber keine eigene Leseschleife mehr.

## Diagramm

```mermaid
flowchart TD
    START[App.OnStartup] --> REG[Globale Handler registrieren:\nDispatcherUnhandledException,\nAppDomain.UnhandledException,\nTaskScheduler.UnobservedTaskException]
    REG --> STARTUP[StartupAsync]
    STARTUP --> CLIMGR{CliProcessManager\nInitialisierung ok?}
    CLIMGR -- Nein --> LOGCLI[LogError, weiter ohne CLI-Funktion]
    CLIMGR -- Ja --> DBMIG[Datenbankmigration]
    LOGCLI --> DBMIG
    DBMIG --> SHOW{MainWindow.Show ok?}
    SHOW -- Nein --> LOGSHOW[LogError, kein Shutdown]
    SHOW -- Ja --> RUNNING[Anwendung läuft]
    LOGSHOW --> RUNNING

    RUNNING --> EXC{Wo tritt eine\nExeption auf?}
    EXC -- UI-Thread --> UIH[OnDispatcherUnhandledException\nLogError, e.Handled = true]
    EXC -- Hintergrund-Thread --> BGH[OnAppDomainUnhandledException\nLogError, Prozess evtl. beendet]
    EXC -- Fire-and-Forget-Task --> FFH[SafeFireAndForget.ContinueWith\nLogError/LogInformation]
    EXC -- Unbeobachteter Task --> UTH[OnUnobservedTaskException\nLogError, e.SetObserved]
    EXC -- Prozessende-Handler --> PEH[HandleExitedCoreAsync\ntry-catch um gesamten Body]

    UIH --> RUNNING
    FFH --> RUNNING
    UTH --> RUNNING
    PEH --> RUNNING
    BGH --> ENDE[Prozess wird meist trotzdem beendet\n– nur Diagnose möglich]
```

## Fehlerbehandlung

| Situation | Verhalten |
|-----------|-----------|
| Unbehandelte Exception im UI-Thread | `DispatcherUnhandledException`-Handler loggt und setzt `e.Handled = true`; Anwendung läuft weiter. |
| Unbehandelte Exception auf Hintergrund-Thread | `AppDomain.UnhandledException`-Handler loggt; Prozessende meist nicht verhinderbar. |
| Unbeobachtete Task-Exception | `UnobservedTaskException`-Handler loggt und ruft `SetObserved()` auf. |
| Fire-and-Forget-Task wirft Exception | `SafeFireAndForget` loggt als `LogError`, keine Propagierung. |
| Fire-and-Forget-Task wird abgebrochen | `SafeFireAndForget` loggt als `LogInformation`. |
| `GetRequiredService<CliProcessManager>()` schlägt beim Start fehl | Geloggt; Anwendung startet ohne CLI-Funktionalität. |
| `mainWindow.Show()` schlägt fehl | Geloggt; kein Shutdown der Anwendung. |
| Fehler im Prozessende-Handler (z. B. `ObjectDisposedException` bei `PseudoConsoleSession.Dispose`) | `HandleExitedCoreAsync` fängt sie ab, loggt, Handler beendet normal. |
| Fehler bei einem Abonnenten von `CliProcessStatusChanged` | Try-catch im jeweiligen Abonnenten (`CliProcessManager`, `TaskDetailViewModel`) verhindert Abbruch der Multicast-Kette. |
| Fehler beim Erstellen der ConPTY-Streams | `CreatePseudoConsoleSession` disposed bereits erstellte Streams, loggt und wirft weiter. |
| Überlappende Heartbeat-Ticks derselben Aufgabe | Pro-Aufgabe-`SemaphoreSlim` serialisiert; andere Aufgaben bleiben unbeeinflusst. |
| Abgleich-Durchlauf dauert länger als das Timer-Intervall | `AbgleichTickAsync` überspringt überlappende Ticks per `Interlocked`-Guard `_reconcileRunning` — kein Aufstauen der Durchläufe. |
| Timer-/Subscription-Anlage parallel aus Event-, Heartbeat- und Abgleichpfaden | `_lifecycleLock` serialisiert alle mutierenden Zugriffe auf `_heartbeatTimers`/`_updateSemaphores`/`_runtimeStatusSubscriptions` — keine verwaisten Doppel-Anlagen oder nicht abmeldbare Subscriptions. |
| `CliProcessManager.Dispose` während in-flight Tick/Event-Aufruf | `_disposed` (unter `_lifecycleLock` gesetzt und geprüft) verhindert nachträgliche Timer-/Subscription-Anlage — kein dauerhaft tickender Leichnam. |
| Sicherstellen-/Setzen-Save konkurriert mit Beenden-Save | `WorkItemService.RunGates` serialisiert alle Laufdaten-Mutationen pro Aufgabe prozessweit; `runningGuard` (erneute `IsRunning`-Prüfung in der Sperre) lässt die Sicherstellung verstummen, wenn der Prozess bereits endete — kein Phantom-Lauf. |
| Veralteter Live-Substatus als letzter Schreiber | `runStatusProvider` wird erst innerhalb der `RunGates`-Sperre ausgewertet — geschrieben wird der frischeste Session-Stand, kein Stale-Write. |
| Persistenzfehler in `ExecuteWithWorkItemServiceAsync` | Wird geloggt und geschluckt — heilt aber strukturell: Der nächste Heartbeat-Tick, `RuntimeStatusChanged`-Wechsel oder der 30-s-Abgleich wiederholt `EnsureRunDataAsync` automatisch. |
