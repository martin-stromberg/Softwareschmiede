# UI / XAML-Struktur

## `ActiveTasksListControl` — `src/Softwareschmiede.App/Controls/ActiveTasksListControl.xaml`

Geteiltes Control für die aktiven Aufgaben; wird in Seitenleiste (`ActiveWorkItemsListMenu`) und Dashboard (`ActiveWorkItemsListDashboard`) mit demselben `WorkItemsTileContentTemplate` eingebettet.

### `WorkItemsTileContentTemplate` (Z. 6–93)

Äußeres `StackPanel` (vertikal) mit drei Zeilen:

| Zeile | Element | Bindung / UIA-Anker |
|-------|---------|---------------------|
| Titel (Z. 8–12) | `TextBlock` | `Title`, FontSize 13, SemiBold, `TextTrimming="CharacterEllipsis"` |
| Repository (Z. 13–17) | `TextBlock` | `RepositoryName`, FontSize 11, `TextTrimming` |
| Symbol-/Buttonzeile (Z. 18–80) | **`StackPanel Orientation="Horizontal"`** | `Margin="0,6,0,0"` — kein Umbruch, Clipping am Kachelrand |

Inhalt der Symbol-/Buttonzeile in Deklarationsreihenfolge:

| Element | Zeilen | Bindung | UIA-Anker |
|---------|--------|---------|-----------|
| Auftragsart-Badge `Border` | 19–40 | `ToolTip`/`AutomationProperties.HelpText` = `"Auftragsart: {KindLabel}"`; **`Visibility` = `KindLabel` via `NullOrEmptyToVisibilityConverter`** | `AutomationId = "ActiveWorkItemKind_{Title}"` (der `Border` erzeugt **keinen** `AutomationPeer` — per UIA unsichtbar, siehe Kommentar Z. 81–83) |
| └ `TextBlock` (Symbol) | 29–34 | `KindSymbol` | `AutomationId = "ActiveWorkItemKindSymbol_{Title}"` |
| └ `TextBlock` (Klartext) | 35–38 | `KindLabel`, FontSize 10 | **`AutomationId = "ActiveWorkItemKindLabel_{Title}"`** (entfällt laut Anforderung) |
| `TextBlock` SCM-Plugin | 41–48 | `ScmPluginSymbol`; `ToolTip`/`HelpText` = `"SCM: {ScmPluginName}"`; `Visibility` = `ScmPluginSymbol` via `NullOrEmptyToVisibilityConverter` | `AutomationId = "ActiveWorkItemScmPlugin_{Title}"` |
| `TextBlock` KI-Plugin | 49–56 | `AiPluginSymbol`; `ToolTip`/`HelpText` = `"KI: {AiPluginName}"`; `Visibility` = `AiPluginSymbol` via `NullOrEmptyToVisibilityConverter` | `AutomationId = "ActiveWorkItemAiPlugin_{Title}"` |
| `TextBlock` Status-Glyph | 57–65 | `{Binding ., Converter=AiExecutionStatusSymbolConverter}`; `ToolTip`/`HelpText` = `AiExecutionStatusConverter`; `behaviors:StatusTransitionAnimation.Status` | `AutomationId = "ActiveWorkItemStatusGlyph_{Title}"`, `Name = "WorkItemStatus:{Title}"` |
| `Button` „N Todos" | 66–79 | `Content` = `OpenTodoLabelText`, `Command` = `ShowOpenTodosCommand`, `Click="OpenTodosButtonClick"`, `MinWidth="64"`, `HorizontalAlignment="Left"`, `Padding="8,2"`, `Cursor="Hand"` | `Name = "OpenTodos:{Title}"`, `HelpText` = `OpenTodoLabelText` |
| UIA-Marker `TextBlock` | 84–91 | `MultiBinding` `IsActive`/`IsPaused` → `HelpText` `"Active:{0};Paused:{1}"` (Pausiert-Marker, da der Kachel-`Border` per UIA unsichtbar ist) | `Name = "WorkItemCard:{Title}"` |

### `WorkItemsTileTemplate` (Z. 95–146)

Vollflächig klickbarer `Button` (`Name = "WorkItemNavigate:{Title}"`, `Command` = `NavigateCommand` des UserControls, `CommandParameter` = `Id`) mit `ControlTemplate`: `TileBorder` (`Name = "WorkItem:{Title}"`, `Padding="10"`, `CornerRadius="8"`). `DataTrigger` auf `IsActive` (Accent-Rahmen) und `IsPaused` (`Opacity="0.55"`); Hover/Pressed-Trigger am `ControlTemplate`.

### `WorkItemsItemsControl` (Z. 149–174)

`ItemsControl` mit `ItemTemplate` = `WorkItemsTileTemplate`; `ItemsSource` wird nicht gebunden, sondern im Code-Behind zugewiesen (`CreateView`). `GroupStyle.ContainerStyle` setzt `AutomationProperties.Name = "WorkItemsGroup:{Name}"` auf `GroupItem` (E2E-Anker liegt bewusst auf dem `GroupItem`, weil `GroupItemAutomationPeer` Header-Inhalte nicht exponiert — Kommentar Z. 153–156).

## `MainWindow` — `src/Softwareschmiede.App/Views/MainWindow.xaml`

| Element | Zeilen | Relevante Bindungen |
|---------|--------|---------------------|
| Seitenleisten-`Border` | 41–46 | `Width = IsNavigationExpanded` via `BoolToWidthConverter` (240 px / 48 px), `MinWidth="48"` |
| Hamburger-Button „☰" | 56–63 | `Command = ToggleNavigationCommand` |
| Navigations-Buttons (Dashboard/Projekte/SCM-Ereignisse/Einstellungen) | 66–119 | Icon-`TextBlock` immer sichtbar; Text-`TextBlock` jeweils `Visibility = IsNavigationExpanded` via `BoolToVisibilityConverter` |
| Sektion „Aktive Aufgaben" (`StackPanel`) | 128–164 | `Visibility = IsDashboardVisible` via `InverseBoolToVisibilityConverter`; Überschrift „Aktive Aufgaben" (Z. 129–132) hat **keine** eigene `IsNavigationExpanded`-Bindung (im 48-px-Zustand sichtbar/beschnitten); die Modus-Umschalter-Zeile (Z. 133–163) ist zusätzlich an `IsNavigationExpanded` via `BoolToVisibilityConverter` gekoppelt |
| Modus-RadioButtons | 136–162 | `GroupName="WorkItemMode"`, `IsChecked = WorkItemListMode` via `EnumToBoolConverter` (`Date`/`Repository`/`Ai`/`Kind`), `Name = "WorkItemsMode:{…}"` |
| **Listen-`ScrollViewer`** | 167–175 | `VerticalScrollBarVisibility="Auto"`, `HorizontalScrollBarVisibility="Disabled"`; **`Visibility` aktuell nur `IsDashboardVisible` via `InverseBoolToVisibilityConverter`** — enthält `ActiveTasksListControl` mit `ItemsSource = ActiveWorkItemsList`, `NavigateCommand = NavigateToWorkItemCommand`, `ListMode = WorkItemListMode`, `AutomationId = "ActiveWorkItemsListMenu"` |
| Fußzeile (Auto-Shutdown, Version, Update) | 177–290 | Sichtbarkeiten je Element an `IsNavigationExpanded` bzw. Fach-Flags |

## `DashboardView` — `src/Softwareschmiede.App/Views/DashboardView.xaml`

- Eigene Modus-RadioButtons `DashboardWorkItemsMode:{Date|Repository|AI|Kind}` (Z. 74–97, `GroupName="DashboardWorkItemMode"`).
- `ScrollViewer` (Z. 100–107) mit `ActiveTasksListControl`, `AutomationId = "ActiveWorkItemsListDashboard"` — identisches Template wie die Seitenleiste, aber unbegrenzte Breite (Inhaltsbereich).

## Converter-Ressourcen — `src/Softwareschmiede.App/App.xaml` (Z. 13–26)

Registriert u. a. `BoolToVisibilityConverter`, `BoolToWidthConverter`, `InverseBoolToVisibilityConverter`, `InverseBoolConverter`, `NullOrEmptyToVisibilityConverter`, `EnumToBoolConverter`, `AiExecutionStatusConverter`, `AiExecutionStatusSymbolConverter`. **Kein `IMultiValueConverter` registriert**; die einzige `MultiBinding`-Verwendung ist der `WorkItemCard`-HelpText mit reinem `StringFormat` (ohne Converter).

## `WrapPanel`-Präzedenzfälle im Projekt

`Views/ConsoleTestDialog.xaml` Z. 24–104 (Kommentar: „WrapPanel statt StackPanel: die Leiste übersteigt die Standard-Fensterbreite"), `Views/ProjectListView.xaml` Z. 44, `Views/ScmEventQueueView.xaml` Z. 114–125.
