# Interfaces

## `IDialogService`

Datei: `src/Softwareschmiede.App/Services/IDialogService.cs`

Nur indirekt betroffen: steht in der Aufrufkette des `OpenTodos`-Buttons (`ShowOpenTodosCommand` → `MainWindowViewModel.OpenOpenTodosDialogAsync` → `IDialogService.ShowOpenTodosDialogAsync` → `WpfDialogService` → `OpenTodosDialog`). Die Anforderung ändert an Dialog und Kette nichts.

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `ShowOpenTodosDialogAsync` | `OpenTodosDialogViewModel viewModel`, `CancellationToken ct = default` | `Task` | Zeigt die offenen To-Dos einer Aufgabe read-only an (implementiert in `WpfDialogService` Z. 95–103 via `new OpenTodosDialog(viewModel)`) |

## Hinweis zu Convertern

Im Projekt existiert **kein** `IMultiValueConverter`; alle Converter in `AppConverters.cs` implementieren `IValueConverter` (Einzelwert). Die einzige `MultiBinding`-Stelle (`WorkItemCard`-`HelpText` in `ActiveTasksListControl.xaml` Z. 85–90) nutzt nur `StringFormat` ohne Converter. Für die geplante kombinierte Sichtbarkeitsbedingung des Listen-`ScrollViewer` (`!IsDashboardVisible && IsNavigationExpanded`) wäre ein neuer `IMultiValueConverter` oder eine verschachtelte Container-Lösung nötig (Annahme in `requirement.md` — Entscheidung offen).
