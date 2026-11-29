# Logik

## `ActiveTasksListControl`
Dateien: `src/Softwareschmiede.App/Controls/ActiveTasksListControl.xaml(.cs)`

`UserControl` der aktiven Aufgabenliste; wird **zweimal instanziiert** — in der Seitenleiste (`MainWindow.xaml`, `AutomationId="ActiveWorkItemsListMenu"`) und im Dashboard (`DashboardView.xaml`, `AutomationId="ActiveWorkItemsListDashboard"`). Beide Instanzen teilen dieselbe `ActiveWorkItemsList`-Datenquelle, besitzen aber je eine eigene `ListCollectionView` (Feld `_view`) und eine eigene `ListMode`-Bindung.

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `ItemsSourceProperty` / `ItemsSource` | public DP | Anzuzeigende Aufgaben; Änderung → `OnItemsSourceChanged` → `CreateView`. |
| `NavigateCommandProperty` / `NavigateCommand` | public DP | Kachel-Navigations-Command. |
| `ListModeProperty` / `ListMode` | public DP | Anzeigemodus (`WorkItemListMode`, Default `Date`); Änderung → `OnListModeChanged` → `WorkItemListLayout.Configure`. |
| `_view` | private | Instanzeigene `ListCollectionView` — bewusst **keine** `CollectionViewSource.GetDefaultView`, damit die Gruppierung nicht zwischen den geteilten Ansichten leakt (Kommentar Zeilen 37–39). |
| `CreateView(object? itemsSource)` | private | Erzeugt bei `IList` eine **neue** `ListCollectionView`, ruft `WorkItemListLayout.Configure(_view, ListMode)` und weist sie `WorkItemsItemsControl.ItemsSource` direkt zu; sonst `_view = null` und Rohquelle. |
| `OnItemsSourceChanged` / `OnListModeChanged` | private static | DP-Callbacks. |
| `OpenTodosButtonClick` | private | `e.Handled = true` (verschachtelter Button löst keine Kachel-Navigation aus). |

**XAML-Befund (`ActiveTasksListControl.xaml`):**
- `ItemsControl.GroupStyle` besteht aus `ContainerStyle` (`AutomationProperties.Name="{Binding Name, StringFormat=WorkItemsGroup:{0}}"` am `GroupItem`) und `HeaderTemplate` (schlichter `TextBlock` `{Binding Name}`, `Margin="8,10,8,2"`). **Kein** `ContainerTemplate`, **kein** `Expander`/`ToggleButton`, kein Zustandsbinding — Gruppen sind statisch immer aufgeklappt.
- Dokumentierter UIA-Befund (Kommentar Zeilen 153–156): der `GroupItemAutomationPeer` exponiert nur Item-Children; `AutomationProperties` im `HeaderTemplate` tauchen nicht im UIA-Baum auf. Der vorhandene E2E-Anker liegt daher am `GroupItem` (`ContainerStyle`).
- Kachel-Templates `WorkItemsTileTemplate`/`WorkItemsTileContentTemplate` mit UIA-Ankern `WorkItemNavigate:{Title}`, `WorkItem:{Title}`, `WorkItemStatus:{Title}`, `OpenTodos:{Title}`, `WorkItemCard:{Title}`, `ActiveWorkItem*_{Title}`.

## `WorkItemListLayout`
Datei: `src/Softwareschmiede.App/ViewModels/WorkItemListLayout.cs`

Statische Hilfsklasse für Sort-/Gruppierungsdeskriptoren und Auftragsart-Anzeigenamen.

| Methode / Member | Sichtbarkeit | Kurzbeschreibung |
|------------------|-------------|------------------|
| `NotExecuted` | public const `string` | Fallback-Gruppenname `"Nicht ausgeführt"` (KI-Modus). |
| `WithoutRepository` | public const `string` | Fallback-Gruppenname `"Ohne Repository"` (Repository-Modus). |
| `WithoutKind` | public const `string` | Fallback-Gruppenname `"Ohne Auftragsart"` (Art-Modus). |
| `KindGroupName(WorkItemKind)` | public static | Deutscher Gruppenname je `WorkItemKind` (`Manual`→„Manuell", `Instruction`→„Anweisung", `IssuePreparation`→„Issue-Aufbereitung", `PullRequest`→„Pull Request", `Alert`→„Alert", sonst `WithoutKind`). |
| `KindSymbol(WorkItemKind)` | public static | Unicode-Glyph je Auftragsart; `null` bei `Unspecified`/unbekannt. |
| `CreateSortDescriptors(WorkItemListMode)` | public static | Sortierdeskriptoren je Modus: Gruppenmodi führen Fallback-Flag + Gruppenname (`Repository`/`Ai`) bzw. `KindSortOrder` (`Kind`), danach `Priority` asc, `SortTimestamp` desc, `Title`/`Id` asc; `Date` führt `Priority` direkt. |
| `CreateGroupDescriptor(WorkItemListMode)` | public static | `PropertyGroupDescription` auf `RepositoryGroupName`/`AiGroupName`/`KindGroupName`; `null` bei `Date`. |
| `Configure(ListCollectionView, WorkItemListMode)` | public static | **Leert** `GroupDescriptions`/`SortDescriptions` und setzt sie modusabhängig neu — aufgerufen aus `CreateView` und `OnListModeChanged`. |

## `WorkItemListModeService`
Datei: `src/Softwareschmiede.App/Services/WorkItemListModeService.cs`

Singleton (DI: `services.AddSingleton<WorkItemListModeService>()` in `App.xaml.cs` Zeile 344). Persistiert den Anzeigemodus je Ansicht über `AppSettingService` in eigenen DI-Scopes (Muster `DarkModeService` — vermeidet `DbContext`-Konflikte mit dem 5-s-Refresh).

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `WorkItemListModeService(IServiceScopeFactory, ILogger)` | public ctor | Scope-basierter Zugriff auf scoped `AppSettingService`. |
| `LoadMenuModeAsync(ct)` | public | Lädt `aktiveaufgaben.listenmodus`; tolerant (`Enum.TryParse` ignoreCase + `Enum.IsDefined`, Altbestände `"Ki"`→`Ai`, `"Datum"`→`Date`, sonst `Date`). |
| `LoadDashboardModeAsync(ct)` | public | Lädt `aktiveaufgaben.listenmodus.dashboard`, gleiche Toleranzlogik. |
| `SaveMenuModeAsync(mode, ct)` | public | Schreibt den Modus unter dem Menü-Schlüssel. |
| `SaveDashboardModeAsync(mode, ct)` | public | Schreibt unter dem Dashboard-Schlüssel. |
| `LoadModeAsync(key, ct)` | private | Gemeinsame Ladeimplementierung in eigenem Scope. |
| `SaveModeAsync(key, mode, ct)` | private | Gemeinsame Schreibimplementierung + Debug-Log. |
| `ToPersistedString(mode)` | private static | Persistierte Werte bleiben die deutschen Altbestandsnamen (`Ai`→`"Ki"`, `Date`→`"Datum"`, sonst `mode.ToString()`). |

## `WorkItemListModeBinding`
Datei: `src/Softwareschmiede.App/Services/WorkItemListModeBinding.cs`

Gemeinsame Bindungslogik für den persistierten Anzeigemodus beider ViewModels — Referenzmuster für eine etwaige Gruppenzustands-Bindung.

| Methode / Member | Sichtbarkeit | Kurzbeschreibung |
|------------------|-------------|------------------|
| `WorkItemListModeBinding(load, save, logger, logContext, dispatch?)` | public ctor | Delegat-Injektion; `null`-Delegaten deaktivieren Laden/Speichern; `dispatch` marshallt die Wiederherstellung (UI-Thread). |
| `ForMenu(modeService, logger, dispatch?)` | public static | Fabrik für die Seitenleiste (`Load/SaveMenuModeAsync`, Kontext „Aufgabenlisten-Modus"). |
| `ForDashboard(modeService, logger)` | public static | Fabrik für das Dashboard (`Load/SaveDashboardModeAsync`). |
| `ValueChanged` | public event `Action?` | Nach jeder Wertänderung und Wiederherstellung → ViewModel meldet `OnPropertyChanged`. |
| `Value` | public get/set | Setter: setzt `_changed`, feuert `ValueChanged`, persistiert per `SafeFireAndForget` (kein Write-Back beim Wiederherstellen). |
| `LoadSavedValueAsync(ct)` | public | Lädt und wendet den gespeicherten Wert an; Race-Guard `_changed` wird **vor und nach** `await` geprüft — eine Nutzerumschaltung wird nicht überschrieben; kein Write-Back. |
| `_value`, `_changed` | private | Backing-Feld + Race-Guard. |

## `MainWindowViewModel` (nur relevante Teile)
Datei: `src/Softwareschmiede.App/ViewModels/MainWindowViewModel.cs`

| Methode / Member | Sichtbarkeit | Kurzbeschreibung |
|------------------|-------------|------------------|
| `ActiveWorkItemsList` | public `ObservableCollection<ActiveWorkItemPanelItem>` | Gemeinsame Datenquelle von Seitenleiste und Dashboard (wird dem `DashboardViewModel` per `Initialize` übergeben). |
| `WorkItemListMode` | public get/set | Delegiert an `_modeBinding.Value` (`WorkItemListModeBinding.ForMenu`, ctor Zeilen 255–257). |
| `_modeBinding` | private | `WorkItemListModeBinding.ForMenu(optionalServices?.WorkItemListModeService, logger, _dispatcherInvoke)`. |
| `LoadSavedWorkItemsListModeAsync(ct)` | public | `_modeBinding.LoadSavedValueAsync`; wird im Konstruktor per `SafeFireAndForget` angestoßen (Zeilen 289–290). |
| `RefreshActiveWorkItemsAsync(ct)` | public | `_refreshGate` (SemaphoreSlim, Drop statt Queue); lädt `GetActiveWorkItemsAsync`, `GetOpenTodoCountsAsync`, `GetWorkItemIdsNeedingClarificationAsync`; `ActiveWorkItemsList.ReplaceAll(...)` → löst `ItemsSource`-Änderung → `CreateView` am Control aus; aktualisiert `RunningAutomationsCount`. |
| `MapActiveWorkItemPanelItem(workItem, openTodoCounts, clarificationNeededIds)` | private | Befüllt alle Kachel-Properties inkl. `RepositoryGroupName`/`RepositoryGroupIsFallback`, `AiGroupName`/`AiGroupIsFallback`, `Kind`, `KindGroupName`, `KindSymbol`, `KindLabel`, `Priority`, `SortTimestamp`. Keine stabilen Schlüssel-Felder. |
| `ResolvePlugin(pluginType, pluginPrefix)` | private | Prefix → `(PluginName ?? Prefix, PluginSymbol ?? IPlugin.FallbackSymbol)`; leerer Prefix → `(null, null)`. |
| `_updateTimer` (`OnUpdateTimerTick`) | private | `DispatcherTimer` mit `UpdateIntervalSeconds = 5` → `RefreshActiveWorkItemsInBackground` → ItemsSource-Refresh inkl. View-Neuaufbau. |
| `_dispatcherInvoke` | private | `DispatcherInvokeFactory.Create(optionalServices?.DispatcherInvoke)` — wird dem `WorkItemListModeBinding` für die Wiederherstellung übergeben. |
| `RunningAutomationsCount` | public | Anzahl fachlich laufender Automatisierungen (`AiExecutionState.Running`). |

Abonnierte Events: `IRunningAutomationStatusSource.RunningCountChanged` → `OnRunningCountChanged` (Refresh), `ScmEventChangeNotifier.Changed` → `OnScmChanged`, `WorkItemRunDataChangedNotifier.RunDataChanged` → Refresh, `_updateTimer.Tick`, `_modeBinding.ValueChanged` → `OnPropertyChanged(nameof(WorkItemListMode))`.

## `DashboardViewModel`
Datei: `src/Softwareschmiede.App/ViewModels/DashboardViewModel.cs`

| Methode / Member | Sichtbarkeit | Kurzbeschreibung |
|------------------|-------------|------------------|
| `ActiveWorkItemsList` | public | Wird per `Initialize` auf die gemeinsame Collection des `MainWindowViewModel` gesetzt. |
| `WorkItemListMode` | public get/set | Delegiert an `_modeBinding.Value` (`ForDashboard`, eigener `AppSetting`-Schlüssel). |
| `DashboardViewModel(..., WorkItemListModeService? workItemsListModeService = null)` | public ctor | Optionale Service-Injektion (letzter Parameter mit Default `null`). |
| `Initialize(activeWorkItemsList, navigateToWorkItemAction)` | public | Verdrahtet gemeinsame Liste + Navigation; stößt `LoadSavedWorkItemsListModeAsync` per `SafeFireAndForget` an. |
| `LoadSavedWorkItemsListModeAsync(ct)` | public | `_modeBinding.LoadSavedValueAsync`. |

## `AppSettingService` (nur relevante Teile)
Datei: `src/Softwareschmiede/Application/Services/AppSettingService.cs`

Scoped-Service (`services.AddScoped<AppSettingService>()`, `App.xaml.cs` Zeile 268) für Key-Value-Einstellungen in der `AppSettings`-Tabelle.

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `ActiveWorkItemsListModeKey = "aktiveaufgaben.listenmodus"` | public const | Menü-Modus-Schlüssel (Zeile 94). |
| `ActiveWorkItemsListModeDashboardKey = "aktiveaufgaben.listenmodus.dashboard"` | public const | Dashboard-Modus-Schlüssel (Zeile 97). |
| `GetSettingAsync(key, ct)` | public | `AsNoTracking`-Lesen; `null` bei fehlendem Wert. |
| `SetSettingAsync(key, value, ct)` | public | Upsert; `null`-Wert setzt auf `null` (löscht nicht); schreibt `UpdatedAt` + Debug-Log. |
| `GetIntSettingAsync` / `GetBoolSettingAsync` / `SetIntSettingAsync` / `SetBoolSettingAsync` | public | Typisierte Varianten (tolerant: ungültig → `null`). |

**Schlüsselkonvention:** punktseparierte deutsche Bereichsnamen (`aktiveaufgaben.*`, `window.*`, `ui.designmode.name`, `scm.*`, `updates.*`, `plugins.*`, `status.remote.*`); Ansichtsvarianten per `.dashboard`-Suffix; projektbezogene Schlüssel per Prefix-Muster (`plugins.backmerge.project.{id}`, Fabrik `BackmergeProjectKey(Guid)`).

## `App` (DI-Registrierung)
Datei: `src/Softwareschmiede.App/App.xaml.cs`

Relevante Registrierungen in `ConfigureServices`:
- `services.AddSingleton<WorkItemListModeService>()` (Zeile 344), `services.AddSingleton<DarkModeService>()` (Zeile 343) — das Singleton+`IServiceScopeFactory`-Muster, dem ein neuer Gruppenzustands-Persistenzdienst folgen würde.
- `services.AddScoped<AppSettingService>()` (Zeile 268), `services.AddScoped<IActiveWorkItemsService>(sp => sp.GetRequiredService<WorkItemService>())` (Zeile 216).
- `MainWindowOptionalServices`-Fabrik (Zeilen 374–382): `WorkItemListModeService` wird über `sp.GetService<WorkItemListModeService>()` injiziert — Einhängepunkt für einen weiteren optionalen Dienst.
- `services.AddTransient<MainWindowViewModel>()`, `services.AddTransient<DashboardViewModel>()`, `services.AddTransient<MainWindow>()`.

## `DarkModeService` (Referenzmuster)
Datei: `src/Softwareschmiede.App/Services/DarkModeService.cs`

Singleton mit `IServiceScopeFactory` + `ILogger`; `InitializeAsync`/`SetModeAsync` lösen `AppSettingService` pro Aufruf in eigenem Scope auf (Verhinderung von `DbContext`-Konflikten mit dem 5-s-Refresh der Aufgabenliste).

## Hilfsklassen

### `DispatcherInvokeFactory`
Datei: `src/Softwareschmiede.App/Services/DispatcherInvokeFactory.cs`
- `Create(Action<Action>? explizit)` — expliziter Dispatcher (Tests) oder `Application.Current.Dispatcher.Invoke`, Fallback direkte Ausführung.

### `AsyncTaskExtensions`
Datei: `src/Softwareschmiede/Application/Services/AsyncTaskExtensions.cs`
- `SafeFireAndForget(this Task, ILogger, string operationName)` — `ContinueWith` auf `TaskScheduler.Default`; faulted → `LogError`, canceled → `LogInformation`. Schreibpfad der Persistenz-Muster.

### `ObservableCollectionExtensions`
Datei: `src/Softwareschmiede.App/Extensions/ObservableCollectionExtensions.cs`
- `ReplaceAll<T>(collection, items)` — `Clear()` + `Add` je Element; Auslöser der `ItemsSource`-Kollektionsänderung und damit des View-Neuaufbaus im Control.

### `EnumToBoolConverter`
Datei: `src/Softwareschmiede.App/Converters/AppConverters.cs` (Zeile 14); Ressource `EnumToBoolConverter` in `App.xaml` Zeile 20.
- Bindet `RadioButton.IsChecked` gegen `WorkItemListMode` per `ConverterParameter` (Two-Way über `ConvertBack`).

## View-XAML (Umschalter und Listen-Einbindung)

### `MainWindow.xaml` (Seitenleiste)
- `RadioButton`s `WorkItemsMode:Date|Repository|AI|Kind` (Zeilen 136–162), `GroupName="WorkItemMode"`, `IsChecked` via `EnumToBoolConverter` an `WorkItemListMode`; Umschalter-Zeile nur bei `IsNavigationExpanded` sichtbar, Seitenleisten-Sektion nur bei `!IsDashboardVisible`.
- `ActiveTasksListControl` (Zeilen 171–174): `ItemsSource`/`NavigateCommand`/`ListMode` gebunden, `AutomationId="ActiveWorkItemsListMenu"`, innerhalb `ScrollViewer`.

### `DashboardView.xaml`
- `RadioButton`s `DashboardWorkItemsMode:Date|Repository|AI|Kind` (Zeilen 74–96), `GroupName="DashboardWorkItemMode"`, gleiche `EnumToBoolConverter`-Bindung an `DashboardViewModel.WorkItemListMode`.
- `ActiveTasksListControl` (Zeilen 103–106): `AutomationId="ActiveWorkItemsListDashboard"`, eigener `ScrollViewer`.

## Ereignisfluss (Ist-Zustand)

1. **Moduswechsel:** `RadioButton` → `EnumToBoolConverter.ConvertBack` → `WorkItemListMode`-Setter → `WorkItemListModeBinding.Value` (persistiert per `SafeFireAndForget`, feuert `ValueChanged`) → DP `ListMode` → `OnListModeChanged` → `Configure` leert/setzt Deskriptoren → `GroupItem`s werden neu aufgebaut.
2. **Refresh (5 s):** `_updateTimer.Tick` → `RefreshActiveWorkItemsAsync` → `ReplaceAll` → `ItemsSource`-Änderung → `CreateView` erzeugt **neue** `ListCollectionView` → `Configure` → `GroupItem`s neu.
3. **Start:** `MainWindowViewModel`-Ctor → `LoadSavedWorkItemsListModeAsync` (fire-and-forget, Dispatcher, ohne Write-Back); `DashboardViewModel.Initialize` analog beim ersten Dashboard-Eintritt.
4. **Zustandsverlust heute:** Jede `CollectionViewGroup`/`GroupItem`-Instanz existiert nur bis zum nächsten View-Neuaufbau; es gibt keinen ansichtseigenen Zustandsspeicher außerhalb der View.
