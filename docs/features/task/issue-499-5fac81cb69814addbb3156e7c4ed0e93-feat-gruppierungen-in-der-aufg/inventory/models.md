# Datenmodell

## `ActiveWorkItemPanelItem`
Datei: `src/Softwareschmiede.App/ViewModels/ActiveWorkItemPanelItem.cs`

UI-Daten einer Aufgabe in der aktiven Aufgabenliste; wird von `MainWindowViewModel.MapActiveWorkItemPanelItem` befüllt und in `ActiveWorkItemsList` (geteilt zwischen Seitenleiste und Dashboard) gehalten.

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `Guid` (init) | Eindeutige ID der Aufgabe; `CommandParameter` der Kachel-Navigation. |
| `Title` | `string` (init) | Titel; Bestandteil sämtlicher UIA-Anker (`WorkItemNavigate:{Title}` usw.). |
| `RepositoryName` | `string` (init) | `GitRepository.RepositoryName`, Fallback `Project.Name` (Kachel-Untertitel). |
| `ScmPluginName` | `string?` (init) | Aufgelöster SCM-Plugin-Anzeigename oder roher Prefix. |
| `ScmPluginSymbol` | `string?` (init) | Unicode-Glyph des SCM-Plugins. |
| `AiPluginName` | `string?` (init) | Aufgelöster KI-Plugin-Anzeigename oder roher Prefix (per `ResolvePlugin`). |
| `AiPluginSymbol` | `string?` (init) | Unicode-Glyph des KI-Plugins. |
| `RepositoryGroupName` | `string` (init) | **Gruppenname im Repository-Modus** (Repository-Name oder `WorkItemListLayout.WithoutRepository`); Gruppierungs-Property der `PropertyGroupDescription`. |
| `RepositoryGroupIsFallback` | `bool` (init) | `true` für die Fallback-Gruppe (sortiert ans Ende). |
| `AiGroupName` | `string` (init) | **Gruppenname im KI-Modus** (Plugin-Name, roher Prefix oder `WorkItemListLayout.NotExecuted`). |
| `AiGroupIsFallback` | `bool` (init) | `true` für die Fallback-Gruppe `Nicht ausgeführt`. |
| `Kind` | `WorkItemKind` (init) | Auftragsart der Aufgabe. |
| `KindGroupName` | `string` (init) | **Gruppenname im Art-Modus** (deutscher Anzeigename via `WorkItemListLayout.KindGroupName`). |
| `KindSortOrder` | `int` (get) | Enum-Wert von `Kind`; `Unspecified` → `int.MaxValue` (Fallback-Gruppe ans Ende). |
| `KindLabel` | `string` (init) | Sichtbarer Badge-Klartext (leer, wenn kein Symbol). |
| `KindSymbol` | `string?` (init) | Unicode-Glyph der Auftragsart. |
| `Priority` | `ActiveWorkItemPriority` (init) | Prioritätsrang in der Sortierung (Default `Other`). |
| `SortTimestamp` | `DateTimeOffset` (init) | Sortierzeitpunkt (`LastCliStartUtc ?? CreatedAt`). |
| `RunStatus` | `WorkItemRunStatus?` (init) | Persistierter Lauf-Substatus. |
| `LiveRunStatus` | `WorkItemRunStatus?` (init) | Live-Substatus aus `IRunningAutomationStatusSource`. |
| `Status` | `WorkItemStatus` (init) | Aktueller Aufgabenstatus. |
| `ExecutionStatus` | `WorkItemExecutionStatus` (init) | Persistierter Lebenszyklusstatus. |
| `ActiveRunId` | `string?` (init) | Aktive Lauf-ID. |
| `LastHeartbeatUtc` | `DateTimeOffset?` (init) | Letzter Heartbeat. |
| `LastCliStartUtc` | `DateTimeOffset?` (init) | Letzter echter CLI-Start. |
| `PausedUntilUtc` | `DateTimeOffset?` (init) | Pausiert-bis-Zeitpunkt. |
| `IsPaused` | `bool` (get) | `PausedUntilUtc` in der Zukunft. |
| `HasScheduledPrompt` | `bool` (init) | Zeitgesteuerter Prompt in Warteschlange. |
| `OpenTodoCount` | `int` (init) | Anzahl offener To-dos. |
| `OpenTodoLabelText` | `string` (get) | Anzeigetext für den To-do-Button. |
| `ShowOpenTodosCommand` | `ICommand?` (init) | Öffnet den To-do-Dialog. |
| `IsActive` | `bool` (get/set, `SetProperty`) | Ob die Aufgabe im Inhaltsbereich angezeigt wird (Accent-Rahmen). |

**Befund zur Anforderung:** Es existieren **keine** Felder für stabile Gruppenschlüssel (`GitRepositoryId`, `AiPluginPrefix`-Rohwert, `WorkItemKind` ist zwar als `Kind` vorhanden, dient aber dem Badge, nicht als Persistenzschlüssel). Als Gruppenidentität stehen nur die lokalisierten Anzeigenamen zur Verfügung.

## `WorkItem` (nur gruppierungs-/schlüsselrelevante Felder)
Datei: `src/Softwareschmiede/Domain/Entities/WorkItem.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `Guid` | Primärschlüssel. |
| `ProjectId` | `Guid` | Verknüpfung zum Projekt (Fallback für `RepositoryName`). |
| `GitRepositoryId` | `Guid?` | Verknüpfung zum Repository — potenzieller stabiler Gruppenschlüssel Repository-Modus. |
| `GitRepository` | `GitRepository?` (Navigation) | Liefert `RepositoryName`, `PluginType`. |
| `AiPluginPrefix` | `string?` | Gespeicherter KI-Plugin-Prefix — potenzieller stabiler Gruppenschlüssel KI-Modus (DB-Spalte `KiPluginPrefix`). |
| `Kind` | `WorkItemKind` | Auftragsart — potenzieller stabiler Gruppenschlüssel Art-Modus. |
| `Title` | `string` | Titel. |
| `CreatedAt` | `DateTimeOffset` | Erstellzeitpunkt (Teil von `SortTimestamp`). |
| `LastCliStartUtc` | `DateTimeOffset?` | Letzter CLI-Start (Teil von `SortTimestamp`). |

## `AppSetting`
Datei: `src/Softwareschmiede/Domain/Entities/AppSetting.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `Guid` | Primärschlüssel. |
| `Key` | `string` | Einstellungsschlüssel (Konvention: punktsepariert, z. B. `aktiveaufgaben.listenmodus`). |
| `Value` | `string?` | Persistierter Wert (String-Serialisierung aller Werttypen). |
| `UpdatedAt` | `DateTimeOffset` | Schreibzeitpunkt (wird in `SetSettingAsync` gesetzt). |

## `MainWindowOptionalServices`
Datei: `src/Softwareschmiede.App/ViewModels/MainWindowOptionalServices.cs`

Record, der die optionalen Abhängigkeiten des `MainWindowViewModel` bündelt (produktiv aus dem DI-Container, in Tests injizierbar). Für die Anforderung relevante Parameter:

| Parameter | Typ | Zweck |
|-----------|-----|-------|
| `DispatcherInvoke` | `Action<Action>?` | UI-Thread-Marshal (Tests: synchron). |
| `WorkItemListModeService` | `WorkItemListModeService?` | Persistenzdienst des Listenmodus — Einhängepunkt für einen etwaigen Gruppenzustands-Persistenzdienst. |
| `DialogService` | `IDialogService?` | Dialogdienst. |
| `VersionProvider` | `IApplicationVersionProvider?` | Installierte Programmversion. |
| `RunDataChangedNotifier` | `WorkItemRunDataChangedNotifier?` | Änderungsbenachrichtigung für Laufdaten. |
| `UpdateServices` | `MainWindowUpdateServices?` | Update-Ablauf. |
| `AutoShutdownOrchestrator` | `IAutoShutdownOrchestrator?` | Auto-Shutdown-Orchestrierung. |
| `AutoShutdownSettingsService` | `AutoShutdownSettingsService?` | Persistenz der Auto-Shutdown-Nebenwerte. |
| `TimeProvider` | `TimeProvider?` | Zeitgeber für Tests. |

## WPF-Laufzeittypen (Bordmittel, für den Zustandsansatz relevant)

| Typ | Relevante Member | Rolle im aktuellen Aufbau |
|-----|------------------|---------------------------|
| `ListCollectionView` | `GroupDescriptions`, `SortDescriptions`, `Groups` | Wird in `ActiveTasksListControl.CreateView` pro `ItemsSource`-Änderung neu erzeugt; `WorkItemListLayout.Configure` leert/setzt die Deskriptoren bei jedem Moduswechsel. |
| `CollectionViewGroup` | `Name`, `ItemCount`, `Items`, `IsBottomLevel` | Datenkontext des `GroupItem`/`HeaderTemplate`; `Name` ist der Gruppen-Anzeigestring (Wert der Gruppierungs-Property). Instanzen sind instabil (werden bei View-Neuaufbau neu erzeugt). |
| `GroupItem` | `AutomationProperties.Name` (via `ContainerStyle`) | Container je Gruppe; trägt den E2E-Anker `WorkItemsGroup:{Name}`; `GroupItemAutomationPeer` exponiert nur Item-Children — `AutomationProperties` im `HeaderTemplate` erscheinen nicht im UIA-Baum (dokumentierter Befund in `ActiveTasksListControl.xaml`, Zeilen 153–156). |
| `PropertyGroupDescription` | `PropertyName` | Erzeugt die Gruppierung auf `RepositoryGroupName`/`AiGroupName`/`KindGroupName`. |
