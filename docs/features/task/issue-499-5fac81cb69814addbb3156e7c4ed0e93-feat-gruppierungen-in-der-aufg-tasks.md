# Tasks: Gruppierungen in der Aufgabenliste auf- und zuklappbar (Issue #499)

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Konfiguration | `AppSettingService`: Konstanten `ActiveWorkItemsGroupCollapseKey` (`aktiveaufgaben.gruppen.zugeklappt`) und `ActiveWorkItemsGroupCollapseDashboardKey` (`aktiveaufgaben.gruppen.zugeklappt.dashboard`) ergänzen | Offen | — |
| 2 | Logik | `WorkItemListLayout`: Fallback-Konstanten `WithoutRepositoryKey`/`NotExecutedKey` und Ableitungsmethoden `RepositoryGroupKey`/`AiGroupKey`/`KindGroupKey` hinzufügen | Offen | — |
| 3 | Datenmodell | `ActiveWorkItemPanelItem`: init-Properties `RepositoryGroupKey`, `AiGroupKey`, `KindGroupKey` ergänzen | Offen | — |
| 4 | Logik | `MainWindowViewModel.MapActiveWorkItemPanelItem`: die drei Gruppenschlüssel-Felder aus `GitRepositoryId`/`AiPluginPrefix`/`Kind` befüllen | Offen | — |
| 5 | Logik | `WorkItemGroupCollapseState` anlegen (Schlüsselmenge je `WorkItemListMode`, `IsCollapsed`/`SetCollapsed`/`Snapshot`) | Offen | — |
| 6 | Logik | `WorkItemGroupCollapseService` anlegen (Singleton, `IServiceScopeFactory`, JSON-(De-)Serialisierung, Tolerant-Parsing, `Load*/Save*MenuStateAsync`/`DashboardStateAsync`) | Offen | — |
| 7 | Logik | `WorkItemGroupCollapseBinding` anlegen (`ForMenu`/`ForDashboard`, `IsCollapsed`/`SetCollapsed`, `Changed`-Event, `LoadSavedStateAsync` mit `_changed`-Race-Guard, Dispatcher, kein Write-Back) | Offen | — |
| 8 | Konfiguration | `App.xaml.cs`: `services.AddSingleton<WorkItemGroupCollapseService>()` registrieren | Offen | — |
| 9 | Datenmodell | `MainWindowOptionalServices`: Record-Parameter `WorkItemGroupCollapseService` ergänzen und Fabrik in `App.xaml.cs` erweitern | Offen | — |
| 10 | Logik | `MainWindowViewModel`: `_groupCollapseBinding` (`ForMenu`), Property `WorkItemGroupCollapse`, `LoadSavedWorkItemGroupCollapseAsync` im Ctor per `SafeFireAndForget` starten | Offen | — |
| 11 | Logik | `DashboardViewModel`: optionalen Ctor-Parameter `WorkItemGroupCollapseService`, `_groupCollapseBinding` (`ForDashboard`), Property `WorkItemGroupCollapse`, Ladestart in `Initialize` | Offen | — |
| 12 | UI | `ActiveTasksListControl.xaml`: `GroupStyle.ContainerTemplate` mit `Expander` (Anker `WorkItemsGroupToggle:{Name}`, `Loaded`/`Expanded`/`Collapsed`-Handler), Kopfzeile (Name + `(ItemCount)`) und `ItemsPresenter` einbauen; `HeaderTemplate` ersetzen; `ContainerStyle`-Anker `WorkItemsGroup:{Name}` erhalten | Offen | — |
| 13 | UI | `ActiveTasksListControl.xaml.cs`: DP `GroupCollapseState` mit `Changed`-Abonnement, `OnGroupExpanderLoaded`, `OnGroupExpanderToggled`, `ResolveGroupKey`, `ApplyCollapseState` implementieren | Offen | — |
| 14 | UI | `MainWindow.xaml` und `DashboardView.xaml`: `GroupCollapseState="{Binding WorkItemGroupCollapse}"` an beiden `ActiveTasksListControl`-Instanzen binden | Offen | — |
| 15 | Validierung | Tolerant-Parsing-Verhalten absichern (fehlend/ungültiges JSON → leerer Zustand; `GroupCollapseState`-`null` → aufgeklappt; leere Gruppen → kein Zustandszugriff) | Offen | — |
| 16 | Tests | `WorkItemGroupCollapseServiceTests` (ServiceIntegration) anlegen: Roundtrips je Ansicht, fehlende/ungültige Werte, Schlüsseltrennung, Modus-Trennung | Offen | — |
| 17 | Tests | `WorkItemGroupCollapseBindingTests` anlegen: Default aufgeklappt, Persist nur bei Änderung, Restore ohne Write-Back, Race-Guard | Offen | — |
| 18 | Tests | `MainWindowViewModelTests`/`WorkItemsListsViewTests`: Mapping- und Ableitungs-Assertions für die `*GroupKey`-Felder ergänzen | Offen | — |
| 19 | E2E-Tests | `BaseWindowView`: `SetWorkItemsGroupCollapsed`/`GetWorkItemsGroupCollapseState` (ExpandCollapsePattern auf `WorkItemsGroup:{name}`); Wrapper in `MenuView`/`DashboardView` | Offen | — |
| 20 | E2E-Tests | `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` erweitern: Zuklappen Seitenleiste → Kacheln verborgen/Kopf sichtbar → Moduswechsel/Rückkehr → Dashboard getrennt → DB-Asserts beider Schlüssel → Neustart-Wiederherstellung → Wiederaufklappen + `CaptureEvidence`-Screenshots | Offen | — |
| 21 | E2E-Tests | Reale E2E-Abnahme: voller Build, Lauf der OsInterface-Lane (`SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, synchron) + Sichtprüfung der `CaptureEvidence`-Screenshots; reguläre Lane `Category!=OsInterface` | Offen | — |
| 22 | Dokumentation | `docs/help/aufgaben/`: `business-rules.md` (Auf-/Zuklapp-Verhalten, Default, Persistenzdimensionen, Zähleranzeige), `beschreibung.md`, `ablauf-technisch.md` (Zustandsmodell, Re-Apply, UIA-Anker), `datenmodell.md` (neue Schlüssel + JSON-Format) aktualisieren | Offen | — |
