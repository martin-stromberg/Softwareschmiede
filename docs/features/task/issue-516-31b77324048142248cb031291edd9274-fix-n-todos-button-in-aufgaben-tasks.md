# Tasks: „N Todos"-Button in der Aufgabenkachel wird bei schmaler Seitenleiste beschnitten

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | UI / XAML | `ActiveTasksListControl.xaml`: Symbol-/Buttonzeile in `WorkItemsTileContentTemplate` von horizontalem `StackPanel` auf `WrapPanel` umstellen | Offen | — |
| 2 | UI / XAML | `ActiveTasksListControl.xaml`: Auftragsart-Badge — `Visibility` des `Border` von `KindLabel` auf `KindSymbol` (`NullOrEmptyToVisibilityConverter`) umstellen; `KindLabel`-`TextBlock` inkl. `AutomationId="ActiveWorkItemKindLabel_{Title}"` entfernen; `ToolTip`/`HelpText` und `AutomationId`s am `Border`/Symbol-`TextBlock` erhalten | Offen | — |
| 3 | UI / XAML | `ActiveTasksListControl.xaml`: wirkungsloses `HorizontalAlignment="Left"` am `OpenTodos`-Button entfernen; überflüssigen `Margin="0,0,3,0"` am Symbol-`TextBlock` prüfen/entfernen | Offen | — |
| 4 | UI / XAML | `MainWindow.xaml`: Listen-`ScrollViewer` (Grid.Row=1) in einen Container einschließen, dessen `Visibility` an `IsNavigationExpanded` via `BoolToVisibilityConverter` gebunden ist; `IsDashboardVisible`-Bindung am `ScrollViewer` belassen | Offen | — |
| 5 | Tests (Infrastruktur) | `MenuView`: `GetActiveTaskKindLabel` entfernen | Offen | — |
| 6 | Tests (Infrastruktur) | `MenuView`: `EnsureNavigationCollapsed()` ergänzen (☰ klicken, bis `WorkItemsMode:Date` unsichtbar; `TimeoutException`) | Offen | — |
| 7 | Tests (Infrastruktur) | `MenuView`: `IsActiveWorkItemsListVisible()` sowie BoundingBox-Helfer `GetOpenTodosButtonBounds`/`GetWorkItemTileBounds` und `HasActiveTaskKindLabel` ergänzen | Offen | — |
| 8 | E2E-Tests | `E2E_WorkItemsListModes`: `GetActiveTaskKindLabel`-Assertions (Z. 144/146) ersetzen — Symbol-Assertions behalten, Nichtexistenz von `ActiveWorkItemKindLabel_{Title}` nachweisen | Offen | — |
| 9 | E2E-Tests | `E2E_WorkItemsListModes`: geometrische Assertion — `OpenTodos`-Button-BoundingBox vollständig innerhalb `WorkItem:{Title}`-Kachelrahmen und nicht `IsOffscreen` (Seitenleiste, 240 px) | Offen | — |
| 10 | E2E-Tests | `E2E_WorkItemsListModes`: Dashboard-Regression — Symbolzeile einzeilig bei ausreichender Breite (Button-Top ≈ Symbol-Top), Button in Kachelgrenzen | Offen | — |
| 11 | E2E-Tests | `E2E_WorkItemsListModes`: Zuklapp-/Wiederaufklapp-Abnahme — bei 48 px `IsActiveWorkItemsListVisible()` == `false`, nach Aufklappen `true` | Offen | — |
| 12 | E2E-Tests | `E2E_WorkItemsListModes`: `CaptureEvidence`-Screenshots ergänzen (aufgeklappt mit vollständigem/umgebrochenem Button; zugeklappt 48 px ohne Liste; Dashboard) | Offen | — |
| 13 | E2E-Tests | `E2E_ScmEvents.cs` (Z. 934/936): Warte-/Zählanker `ActiveWorkItemKindLabel_SCM Referenz 30` → `ActiveWorkItemKindSymbol_SCM Referenz 30` umstellen | Offen | — |
| 14 | Dokumentation | `docs/help/aufgaben/ablauf-anwender.md`, `beschreibung.md`, `index.md`: Badge-Beschreibung auf „nur Symbol, Klartext per Tooltip" anpassen; ggf. Listen-Ausblendung bei eingeklappter Seitenleiste ergänzen | Offen | — |
| 15 | Dokumentation | `docs/help/aufgaben/business-rules.md` und `ablauf-technisch.md`: Sichtbarkeitsbedingung `KindLabel` → `KindSymbol`, `StackPanel` → `WrapPanel`, Anker-Entfall `ActiveWorkItemKindLabel_{Title}`, neue Listen-Sichtbarkeitskombination dokumentieren | Offen | — |
| 16 | Verifikation | `dotnet build Softwareschmiede.slnx -c Debug` und `dotnet format Softwareschmiede.slnx --verify-no-changes` ausführen | Offen | — |
| 17 | Verifikation | Reguläre Lane `Category!=OsInterface` sowie gezielt `General_RepositoryAndWorkItems_E2E` und `ScmEvents_NewIssueWithTriggerComment_CreatesSingleTask_E2E` synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ausführen | Offen | — |
