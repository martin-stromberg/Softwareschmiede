# Stabilität & Fehlerbehandlung — Architektur

## Beteiligte Komponenten

| Komponente | Typ | Lage | Rolle |
|------------|-----|------|-------|
| `App` | WPF-`Application` | `Softwareschmiede.App` | Registriert die drei globalen Exception-Handler in `OnStartup`; kapselt `StartupAsync` und dessen kritische Teilschritte in try-catch |
| `AsyncTaskExtensions` | Statische Utility-Klasse | `Softwareschmiede.Application.Services` | Stellt `SafeFireAndForget(Task, ILogger, string)` bereit — zentrale Fehlerbehandlung für alle Fire-and-Forget-Aufrufe |
| `AiExecutionService` | Singleton-Service | `Softwareschmiede.Application.Services` | Verwaltet CLI-Prozesse; `HandleExitedCoreAsync` bündelt die geschützte Behandlung des Prozessendes für klassischen Start (`process.Exited` → `HandleProcessExitedAsync`) und Terminal-Session (`session.Exited`/`Failed` → `HandleSessionEndedAsync`/`HandleSessionFailedAsync`) |
| `Win32PseudoConsoleProcessLauncher` / `SimulatedPseudoConsoleProcessLauncher` | Backend-Launcher | `Softwareschmiede.Infrastructure.Terminal` | `Start`/`CreatePseudoConsoleSession` kapseln die native Ressourcen-Erstellung (ConPTY bzw. Pipes) inkl. Cleanup bei Fehlschlag |
| `CliProcessManager` | Singleton-Service | `Softwareschmiede.Application.Services` | Heartbeat-Timer pro Aufgabe mit eigenem `SemaphoreSlim`; `OnCliProcessStatusChanged` als geschützter Event-Abonnent |
| `PseudoConsoleSession` | Klasse | `Softwareschmiede.Infrastructure.Terminal` | Überwachter `ReadLoopAsync`-Task (`_readLoopTask`), läuft ab Konstruktion bis `Dispose()` unabhängig vom UI-Lebenszyklus (Issue-86), mit generischem Exception-Handling |
| `TerminalControl` | WPF `FrameworkElement` | `Softwareschmiede.App.Controls` | Reiner Renderer; abonniert `PseudoConsoleSession.BufferChanged`, besitzt keine eigene Leseschleife |
| `ProjectDetailView` | WPF Code-behind | `Softwareschmiede.App.Views` | `IssueDoubleClick` als geschützter UI-Event-Handler mit `SafeFireAndForget` |
| `MainWindowViewModel`, `ProjectDetailViewModel`, `TaskDetailViewModel` | ViewModels | `Softwareschmiede.App.ViewModels` | Fire-and-Forget-Ladevorgänge in Property-Settern (`CurrentView`, `ProjectId`, `WorkItemId`) über `SafeFireAndForget` abgesichert |
| Serilog (`Log.Logger`) | Logging-Infrastruktur | `App.xaml.cs` / `AppLoggingConfiguration` | Zentrale Senke für alle Fehlerprotokolle (Konsole + täglich rollierende Datei mit Größenlimit 100 MiB und sequenznummerierter Rollierung am Limit, höchstens 14 aufbewahrte Dateien) |

## Abhängigkeiten

Alle beschriebenen Komponenten protokollieren synchron über den bestehenden Serilog-Logger bzw. den per DI injizierten `ILogger<T>` (der intern an Serilog via `UseSerilog()` gebunden ist). Es werden keine neuen externen Abhängigkeiten eingeführt — die Fehlerbehandlung ist rein additiv auf bestehender Logging- und DI-Infrastruktur aufgebaut.

```
App.OnStartup
  ├─ registriert DispatcherUnhandledException, AppDomain.UnhandledException,
  │  TaskScheduler.UnobservedTaskException  → Log.Logger
  └─ StartupAsync
       ├─ try/catch: GetRequiredService<CliProcessManager>()  → Log.Logger
       └─ try/catch: mainWindow.Show()                        → Log.Logger

CliProcessManager / AiExecutionService / ViewModels / ProjectDetailView
  └─ Fire-and-Forget-Aufruf.SafeFireAndForget(_logger, "Bezeichnung")
       └─ ContinueWith (TaskScheduler.Default) → ILogger<T> → Serilog

PseudoConsoleSession.ReadLoopAsync
  └─ läuft ab Konstruktion bis Dispose() unabhängig vom TerminalControl-Lebenszyklus
       └─ internes try-catch (OperationCanceledException / Exception) → ILogger → Serilog

AiExecutionService.StartCliAsync (klassischer Pipe-Start)
  └─ process.Exited += (_,_) => HandleProcessExitedAsync(...) → HandleExitedCoreAsync
AiExecutionService.StartTerminalSessionAsync (Terminal-Session)
  └─ session.Exited += (_,e) => HandleSessionEndedAsync / session.Failed += (_,e) => HandleSessionFailedAsync
       → HandleExitedCoreAsync
       ├─ try/catch um gesamten Handler-Body → ILogger<AiExecutionService>
       └─ CliProcessStatusChanged?.Invoke(...)
            ├─ CliProcessManager.OnCliProcessStatusChanged (try-catch)
            └─ TaskDetailViewModel.OnCliProcessStatusChanged (try-catch)
```

## Datenfluss

Fehler entstehen an vier Arten von Quellen — UI-Thread-Exceptions, Hintergrund-Thread-Exceptions, Fire-and-Forget-Task-Exceptions und Exceptions in Event-Handlern (`Process.Exited`, `CliProcessStatusChanged`-Abonnenten). Jede Quelle wird an ihrer jeweiligen Ausfallstelle abgefangen (nicht zentral in einer einzigen Klasse) und direkt dort protokolliert. Es gibt keinen zentralen Fehler-Aggregator; die Serilog-Protokolldatei ist die einzige gemeinsame Senke, in der sich alle Fehlerarten anhand ihrer Log-Nachricht unterscheiden lassen (siehe [Fehlerbehebung](troubleshooting.md)).

## Diagramm

```mermaid
graph TD
    A[App.OnStartup] -->|registriert| B[DispatcherUnhandledException]
    A -->|registriert| C[AppDomain.UnhandledException]
    A -->|registriert| D[TaskScheduler.UnobservedTaskException]

    E[CliProcessManager] -->|SafeFireAndForget| F[AsyncTaskExtensions]
    G[AiExecutionService] -->|SafeFireAndForget| F
    H[ViewModels: MainWindow/ProjectDetail/TaskDetail] -->|SafeFireAndForget| F
    I[PseudoConsoleSession.ReadLoopAsync\nlaeuft unabhaengig vom TerminalControl] -->|internes try-catch| L
    J[ProjectDetailView.IssueDoubleClick] -->|SafeFireAndForget| F

    G -->|Process.Exited / Session.Exited/Failed| K[HandleExitedCoreAsync\ntry-catch]
    K -->|Invoke| E2[CliProcessManager.OnCliProcessStatusChanged\ntry-catch]
    K -->|Invoke| H2[TaskDetailViewModel.OnCliProcessStatusChanged\ntry-catch]

    B --> L[(Serilog Log.Logger)]
    C --> L
    D --> L
    F --> L
    K --> L
    E2 --> L
    H2 --> L

    L --> M[(logs/softwareschmiede-*.log\ntäglich + Größenrollierung, max. 14 Dateien)]
```

## Skalierung und Zuverlässigkeit

- **Heartbeat-Concurrency:** `CliProcessManager` verwendet ein `SemaphoreSlim` **pro Aufgabe** (`ConcurrentDictionary<Guid, SemaphoreSlim>`) statt eines einzigen klassenweiten Semaphores. Dadurch serialisieren sich nur überlappende Timer-Ticks derselben Aufgabe; Heartbeat-Updates mehrerer parallel laufender Aufgaben blockieren sich nicht gegenseitig, auch bei vielen gleichzeitig aktiven CLI-Prozessen.
- **Logging-Overhead:** Jede abgefangene Exception erzeugt einen Log-Eintrag. Bei sehr häufigen, sich wiederholenden Fehlern (z. B. dauerhaft fehlschlagende Heartbeat-Updates alle 30 Sekunden) kann die Logdatei entsprechend wachsen; die Rolling-File-Konfiguration (täglich rollierend, Größenlimit 100 MiB pro Datei mit sequenznummerierten Folgedateien, höchstens 14 aufbewahrte Dateien) begrenzt den Plattenplatzverbrauch hart auf ungefähr 1,4 GiB. Da die Retention einzelne Dateien statt Kalendertage zählt, kann der kalenderzeitliche Rückblick bei Lastspitzen mit mehreren Größenrollierungen pro Tag deutlich kürzer als 14 Tage ausfallen. Das Informationsrauschen der EF-Core-Kategorie `Microsoft.EntityFrameworkCore.Database.Command` ist zusätzlich standardmäßig auf `Warning` begrenzt und kann für Diagnosezwecke temporär per Umgebungsvariable `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING=1` aktiviert werden (siehe [Fehlerbehebung](troubleshooting.md)).
- **`ContinueWith` auf `TaskScheduler.Default`:** `SafeFireAndForget` plant seinen Logging-Callback auf dem Default-ThreadPool-Scheduler, nicht auf dem UI-Thread-Scheduler. Das vermeidet zusätzliche Last auf dem UI-Thread und mögliche Deadlocks, wenn viele Fire-and-Forget-Tasks gleichzeitig abgeschlossen werden.
- **Kein zentraler Fehler-Aggregator:** Da jede Ausfallstelle unabhängig geloggt wird, gibt es keinen Single Point of Failure in der Fehlerbehandlung selbst — fällt ein Handler theoretisch aus, sind die übrigen davon unabhängig.
