# Interfaces — Bestandsaufnahme

## `IApplicationShutdownService`
Datei: `src/Softwareschmiede/Application/Services/Updates/UpdateInterfaces.cs:76`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `Shutdown()` | — | `void` | Beendet die aktuell laufende Anwendung geordnet |

Implementierungen: `WpfApplicationShutdownService` (echt, nur Beenden — kein Neustart), `RecordingApplicationShutdownService` (E2E-Testadapter, protokolliert nur). **Kein Mitglied für Neustart vorhanden.**

## `IUpdateService` (relevante Methode als Neustart-Vorbild)
Datei: `src/Softwareschmiede/Application/Services/Updates/UpdateInterfaces.cs:23`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `StartPreparedUpdateAsync` | `UpdatePreparationResult preparation, CancellationToken ct` | `Task` | Startet das vorbereitete externe Update (Skript starten → `IApplicationShutdownService.Shutdown()`) |

## `IUpdateProcessLauncher`
Datei: `src/Softwareschmiede/Application/Services/Updates/UpdateInterfaces.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `Start` | `string fileName, IEnumerable<string> arguments, string workingDirectory, bool runElevated` | `bool` | Startet externe Update-Prozesse testbar gekapselt (`UpdateProcessLauncher` in `src/Softwareschmiede/Infrastructure/Services/Updates/UpdateScriptService.cs` via `Process.Start`) |

## `IDialogService`
Datei: `src/Softwareschmiede.App/Services/IDialogService.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `ConfirmDialog` | `string message, string title` | `bool` | Ja/Nein-Bestätigungsabfrage (MessageBox Yes/No, Warning) — einzige generische Abfrage; **keine Drei-Wege-Abfrage** |
| `RepositoryAssignDialog` | `RepositoryAssignViewModel` | `bool` | Repository-Zuweisungs-Dialog |
| `WorkingDirectoryEditDialog` | `WorkingDirectoryEditViewModel` | `bool` | Dialog zur Bearbeitung des Arbeitsverzeichnisses |
| `ShowPluginSelectionDialogAsync` | Plugins, aktuelle Auswahl, ct | `Task<PluginSelectionResult>` | Plugin-Auswahl |
| `ShowIssueSelectionDialogAsync` / `ShowIssueCreateDialogAsync` | ViewModel, ct | `Task<Issue?>` / `Task<IssueCreateDialogResult?>` | Issue-Dialoge |
| `ShowOpenTodosDialogAsync` | ViewModel, ct | `Task` | Offene To-dos read-only |
| `ShowSolutionSelectionDialogAsync` | `IReadOnlyList<string>`, ct | `Task<string?>` | Solution-Auswahl |
| `ShowWorkItemPauseDialogAsync` | ViewModel, ct | `Task<PauseWorkItemResult?>` | Pausen-Dialog |
| `ShowSaveFileDialogAsync` | title, filter, defaultFileName, initialDirectory, ct | `Task<string?>` | Datei-Speichern-Dialog |
| `ShowOpenFileDialogAsync` | title, filter, initialDirectory, ct | `Task<string?>` | Datei-Öffnen-Dialog |
| `ShowConsoleTestDialogAsync` | ViewModel, ct | `Task` | Konsolentestfenster nicht-modal |

**Kein Verzeichnis-Auswahldialog (Folder-Browser) vorhanden** — weder in `IDialogService` noch sonst im Produktivcode (kein `OpenFolderDialog`/`FolderBrowserDialog` im gesamten `src/`).
