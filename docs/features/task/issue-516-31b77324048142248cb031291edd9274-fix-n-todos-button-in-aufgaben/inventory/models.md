# Datenmodell

## `ActiveWorkItemPanelItem`

Datei: `src/Softwareschmiede.App/ViewModels/ActiveWorkItemPanelItem.cs`

UI-Daten einer Aufgabe in der aktiven Aufgabenliste (`sealed class`, `ViewModelBase`). Wird in `MainWindowViewModel.CreatePanelItem` (intern `RefreshActiveWorkItemsAsync`) befüllt; alle `init`-Properties außer `IsActive` (`SetProperty`).

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `Guid` | Eindeutige ID der Aufgabe (auch `CommandParameter` der Kachel-Navigation) |
| `Title` | `string` | Titel; Bestandteil aller `…_{Title}`-UIA-Anker |
| `RepositoryName` | `string` | Repository-Name, Fallback Projektname |
| `ScmPluginName` | `string?` | Anzeigename des SCM-Plugins (Tooltip-Quelle `SCM: {0}`) |
| `ScmPluginSymbol` | `string?` | Unicode-Glyph des SCM-Plugins; `null` → Element `Collapsed` via `NullOrEmptyToVisibilityConverter` |
| `AiPluginName` | `string?` | Anzeigename des KI-Plugins (Tooltip-Quelle `KI: {0}`) |
| `AiPluginSymbol` | `string?` | Unicode-Glyph des KI-Plugins; `null` → `Collapsed` |
| `RepositoryGroupName` | `string` | Gruppenname im Repository-Modus (Fallback `WorkItemListLayout.WithoutRepository`) |
| `RepositoryGroupIsFallback` | `bool` | Fallback-Gruppe sortiert ans Ende |
| `AiGroupName` | `string` | Gruppenname im KI-Modus (Fallback `WorkItemListLayout.NotExecuted`) |
| `AiGroupIsFallback` | `bool` | Fallback-Gruppe sortiert ans Ende |
| `Kind` | `WorkItemKind` | Auftragsart der Aufgabe |
| `KindGroupName` | `string` | Deutscher Anzeigename der Auftragsart (Gruppenname im Art-Modus; Quelle für `KindLabel`) |
| `KindSortOrder` | `int` | `int.MaxValue` bei `Unspecified` (sortiert ans Ende), sonst Enum-Wert |
| `KindLabel` | `string` | Sichtbare Typ-Markierung der Kachel — `string.Empty` wenn `KindSymbol` `null` ist (`Unspecified`/unbekannt); **aktuell** zugleich Badge-Text und Badge-Sichtbarkeitsquelle sowie `ToolTip`-/`HelpText`-Quelle (`"Auftragsart: {0}"`) |
| `KindSymbol` | `string?` | Unicode-Glyph der Auftragsart aus `WorkItemListLayout.KindSymbol`; `null` bei `Unspecified`/unbekannt → kein Badge |
| `Priority` | `ActiveWorkItemPriority` | Sortierrang (Default `Other`) |
| `SortTimestamp` | `DateTimeOffset` | `LastCliStartUtc ?? CreatedAt` |
| `RunStatus` | `WorkItemRunStatus?` | Laufzeit-Substatus |
| `LiveRunStatus` | `WorkItemRunStatus?` | Live-Substatus aus `IRunningAutomationStatusSource` |
| `Status` | `WorkItemStatus` | Aktueller Aufgabenstatus |
| `ExecutionStatus` | `WorkItemExecutionStatus` | Persistierter Lebenszyklusstatus |
| `ActiveRunId` | `string?` | Aktive Lauf-ID |
| `LastHeartbeatUtc` | `DateTimeOffset?` | Letzter Heartbeat |
| `LastCliStartUtc` | `DateTimeOffset?` | Letzter echter CLI-Start |
| `PausedUntilUtc` | `DateTimeOffset?` | Pausiert bis (Zukunft → `IsPaused`) |
| `IsPaused` | `bool` | Abgeleitet: `PausedUntilUtc > UtcNow` |
| `HasScheduledPrompt` | `bool` | Zeitgesteuerter Prompt in Warteschlange |
| `OpenTodoCount` | `int` | Anzahl offener To-Dos |
| `OpenTodoLabelText` | `string` | Abgeleitet: `"1 Todo"` bei 1, sonst `$"{OpenTodoCount} Todos"` — Inhalt des `OpenTodos`-Buttons; **unverändert durch die Anforderung** |
| `ShowOpenTodosCommand` | `ICommand?` | Öffnet den read-only Todos-Dialog (`AsyncRelayCommand` → `OpenOpenTodosDialogAsync` → `IDialogService.ShowOpenTodosDialogAsync`) |
| `IsActive` | `bool` | `SetProperty`-notifizierend; steuert Accent-Rahmen der Kachel |

## `WorkItem` (Quellentity, indirekt)

Datei: `src/Softwareschmiede.Domain/Entities/WorkItem.cs` (nicht geändert)

`WorkItem.Kind` (`WorkItemKind`) ist die Quelle für `Kind`/`KindSymbol`/`KindLabel`/`KindGroupName`; die übrigen Felder (`Status`, `ExecutionStatus`, `ActiveRunId`, `LastHeartbeatUtc`, `LastCliStartUtc`, `PausedUntilUtc`, `RunStatus`, `AiPluginPrefix`, `GitRepository`) werden im Mapping durchgereicht.
