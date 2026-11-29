# Logik

## `ActiveTasksListControl`

Datei: `src/Softwareschmiede.App/Controls/ActiveTasksListControl.xaml.cs` — `sealed partial class : UserControl`

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `ItemsSourceProperty` / `ItemsSource` | `public` (DP) | Anzuzeigende Aufgaben (`IEnumerable`); Änderung triggert `OnItemsSourceChanged` → `CreateView` |
| `NavigateCommandProperty` / `NavigateCommand` | `public` (DP) | Kachel-Navigations-Command |
| `ListModeProperty` / `ListMode` | `public` (DP) | `WorkItemListMode` (Default `Date`); Änderung triggert `OnListModeChanged` → `WorkItemListLayout.Configure` |
| `_view` | `private ListCollectionView?` | Instanz-eigene Collection-View — verhindert, dass Gruppierung zwischen Seitenleisten- und Dashboard-Instanz über die Default-View leakt (Kommentar Z. 37–39) |
| `OnItemsSourceChanged` / `OnListModeChanged` | `private static` | DP-Callbacks |
| `CreateView` | `private` | Erzeugt `ListCollectionView` bei `IList`, konfiguriert Sortierung/Gruppierung, weist die View direkt `WorkItemsItemsControl.ItemsSource` zu |
| `OpenTodosButtonClick` | `private` | Setzt `e.Handled = true` — verhindert, dass der `Click` des verschachtelten To-do-Buttons die Kachel-Navigation auslöst (bleibt laut Anforderung unverändert) |

Abonnierte Events: keine (DP-Callbacks). Publizierte Events: keine.

## `MainWindowViewModel` (betroffene Teile)

Datei: `src/Softwareschmiede.App/ViewModels/MainWindowViewModel.cs`

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `IsNavigationExpanded` | `public bool` (Z. 72) | Auf-/Zuklapp-Zustand der Seitenleiste; `SetProperty`-notifizierend. Steuert heute Breite (240/48) und Sichtbarkeit der Nav-Texte, Modus-Umschalter und Fußzeilen-Elemente |
| `IsDashboardVisible` | `public bool` (Z. 117) | `CurrentView is DashboardViewModel`; wird im `CurrentView`-Setter via `OnPropertyChanged` gemeldet — steuert allein die Sichtbarkeit der Sektion „Aktive Aufgaben" und des Listen-`ScrollViewer` |
| `ToggleNavigationCommand` | `public` (Z. 268) | `RelayCommand(() => IsNavigationExpanded = !IsNavigationExpanded)` |
| `ActiveWorkItemsList` | `public ObservableCollection<ActiveWorkItemPanelItem>` (Z. 104) | Gemeinsame Quellliste für beide Einbettungen |
| `WorkItemListMode` | `public` (Z. 110) | Modus-Property über `WorkItemListModeBinding.ForMenu` (persistiert via `WorkItemListModeService`) |
| `NavigateToWorkItemCommand` | `public` (Z. 269) | `RelayCommand<Guid>` → `NavigateToWorkItem` |
| `CreatePanelItem`-Methode (anonyme Mapping-Stelle) | `private` (Z. ~469–533) | Mappt `WorkItem` → `ActiveWorkItemPanelItem`; befüllt u. a. `KindSymbol = WorkItemListLayout.KindSymbol(kind)`, `KindLabel = kindSymbol is null ? string.Empty : kindGroupName`, `OpenTodoCount`, `ShowOpenTodosCommand` (`AsyncRelayCommand` → `OpenOpenTodosDialogAsync`) |
| `OpenOpenTodosDialogAsync` | `private` (Z. 535) | Lädt `OpenTodosDialogViewModel` und ruft `IDialogService.ShowOpenTodosDialogAsync` |
| `ResolvePlugin` | `private` (Z. ~545+) | Löst Plugin-Prefix → (Name, Symbol-Glyph) via `IPluginManager`; Fallback `IPlugin.FallbackSymbol` |

Abonnierte Events (Z. 273–278): `RunningCountChanged`, `ScmNotifier.Changed`, `RunDataChangedNotifier.RunDataChanged`, `UpdateFlow.PropertyChanged`, `_modeBinding.ValueChanged` — lösen `RefreshActiveWorkItemsInBackground`/`OnPropertyChanged` aus; Kachelinhalte werden dadurch periodisch (`DispatcherTimer`, `UpdateIntervalSeconds`) und ereignisgetrieben neu aufgebaut.

## `WorkItemListLayout`

Datei: `src/Softwareschmiede.App/ViewModels/WorkItemListLayout.cs` — `public static class`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `KindGroupName(WorkItemKind)` | `public static string` | Deutscher Anzeigename: `Manual→"Manuell"`, `Instruction→"Anweisung"`, `IssuePreparation→"Issue-Aufbereitung"`, `PullRequest→"Pull Request"`, `Alert→"Alert"`, sonst `WithoutKind` („Ohne Auftragsart") |
| `KindSymbol(WorkItemKind)` | `public static string?` | Glyph: `Manual→"✋"`, `Instruction→"📣"`, `IssuePreparation→"🔍"`, `PullRequest→"🔀"`, `Alert→"⚠"`, sonst `null` |
| `CreateSortDescriptors(WorkItemListMode)` | `public static` | Sortierdeskriptoren je Modus (Fallback-Flag → Gruppenname → `Priority` → `SortTimestamp` desc → `Title`/`Id` Tie-Breaker; `Kind`-Modus führt mit `KindSortOrder`) |
| `CreateGroupDescriptor(WorkItemListMode)` | `public static` | `PropertyGroupDescription` auf `RepositoryGroupName`/`AiGroupName`/`KindGroupName`; `null` im `Date`-Modus |
| `Configure(ListCollectionView, WorkItemListMode)` | `public static void` | Wendet Gruppierungs- und Sortierdeskriptoren auf die View an — aufgerufen aus `ActiveTasksListControl.CreateView`/`OnListModeChanged` |

Konstanten: `NotExecuted`, `WithoutRepository`, `WithoutKind`.

## `AppConverters` — `src/Softwareschmiede.App/Converters/AppConverters.cs`

Relevante `IValueConverter` (alle `sealed`, `ConvertBack` meist `NotSupportedException` oder trivial):

| Converter | Zeilen | Verhalten |
|-----------|--------|-----------|
| `BoolToWidthConverter` | 42–57 | `true → ExpandedWidth` (Default 240.0), `false → CollapsedWidth` (Default 48.0); `ConvertBack`: `double > CollapsedWidth` |
| `BoolToVisibilityConverter` | 29–38 | `true → Visible`, sonst `Collapsed` |
| `InverseBoolToVisibilityConverter` | 74–83 | `false → Visible`, sonst `Collapsed` — aktuelle Sichtbarkeitsquelle des Listen-`ScrollViewer` und der Sektion „Aktive Aufgaben" |
| `InverseBoolConverter` | 61–70 | Bool-Invertierung |
| `NullOrEmptyToVisibilityConverter` | 87–100 | `null`/Leerstring → `Collapsed`, sonst `Visible` — Sichtbarkeitsquelle des Badge-`Border` (an `KindLabel`) sowie der SCM-/KI-Plugin-Symbole |
| `EnumToBoolConverter` | 14–25 | Enum-Vergleich für RadioButton-Bindungen (`WorkItemListMode`) |
| `AiExecutionStatusConverter` / `AiExecutionStatusSymbolConverter` | 154–206 | Volltext- bzw. Glyph-Status (`⏸`/`⏳`/`▶`/`✓`) über `AiExecutionStatusAdapter.Classify` (`WorkItem` oder `ActiveWorkItemPanelItem` → `AiExecutionStatusData` → `AiExecutionStatusClassification.Classify`) |

**Nicht vorhanden:** kein `IMultiValueConverter` im Projekt — die kombinierte Sichtbarkeitsbedingung `!IsDashboardVisible && IsNavigationExpanded` ist mit den vorhandenen Einzelwert-Convertern nicht abbildbar (nur per `MultiBinding` + neuem Converter oder verschachteltem Container lösbar — Entscheidung offen, siehe requirement.md).
