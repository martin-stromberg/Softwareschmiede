# Bestandsaufnahme: Sortierung der aktiven Aufgabenliste

## Ausgangslage (vor Schritt 4)

- `WorkItemListLayout.CreateSortDescriptors` (`src/Softwareschmiede.App/ViewModels/WorkItemListLayout.cs`): Im flachen Datums-Modus führte `Priority` aufsteigend vor `SortTimestamp` absteigend; Tie-Breaker `Title`, `Id`. Gruppierte Modi (Repository/KI/Kind): Gruppenschlüssel, dann `Priority`, dann `SortTimestamp` — bleiben laut Anforderung unverändert.
- `ActiveWorkItemPanelItem.SortTimestamp` (`src/Softwareschmiede.App/ViewModels/ActiveWorkItemPanelItem.cs`): dokumentiert als „letzte Ausführung bzw. Erstellung".
- Mapping in `MainWindowViewModel` (Z. 545): `SortTimestamp = workItem.LastCliStartUtc ?? workItem.CreatedAt`.
- Datenquelle `WorkItemService.GetActiveWorkItemsAsync` (`src/Softwareschmiede/Application/Services/WorkItemService.cs`, Z. 1236–1247): `OrderByDescending(a => a.LastCliStartUtc ?? a.CreatedAt).ThenBy(Title).ThenBy(Id)`.
- `WorkItem.LastActivityUtc` existiert seit Schritt 3 inkl. Migration/Backfill (`LastCliStartUtc ?? CreatedAt`) und wird nur bei bestätigter anwendungsvermittelter Prompt-Übergabe atomar monoton fortgeschrieben. Entity-Kommentar dokumentiert bereits: Tastatur-/Paste-Eingaben in Konsolen-Terminals zählen nicht.
- Tooltips der Modus-RadioButtons in `MainWindow.xaml` (Z. 140) und `DashboardView.xaml` (Z. 78): „Flache Liste, sortiert nach letzter Ausführung" — impliziert falsch den CLI-Startzeitpunkt.
- `LastCliStartUtc` kann in Laufende-/Reset-Pfaden weiter technisch verändert/zurückgesetzt werden — darf die Sortierung nicht mehr beeinflussen.

## Bestehende Tests

- `WorkItemsListsViewTests`: assertiert alte Reihenfolge (Priority vor SortTimestamp im Datums-Modus).
- `MainWindowViewModelTests.RefreshActiveWorkItemsAsync_ShouldMapSortTimestamp`: assertiert Mapping auf `LastCliStartUtc ?? CreatedAt`.
- `WorkItemServiceTests` (Unit + Integration SQLite): assertieren `LastCliStartUtc`-Sortierung.
- `E2E_WorkItemsListModes` (konsolidierter FlaUI-E2E): assertiert Prioritätsstaffel als führend in der flachen Liste; seedet 21 laufende + 2 bereite Aufgaben, eine klärungsbedürftige, eine Repo-Aufgabe.

## Betroffene Bereiche

`WorkItemListLayout`, `ActiveWorkItemPanelItem`, `MainWindowViewModel` (Mapping), `WorkItemService` (Datenquelle), Tooltips in `MainWindow.xaml`/`DashboardView.xaml`, Hilfedoku `docs/help/`, Tests wie oben.
