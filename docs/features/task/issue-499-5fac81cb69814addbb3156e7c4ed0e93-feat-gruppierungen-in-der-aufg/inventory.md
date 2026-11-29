# Bestandsaufnahme: Gruppierungen in der Aufgabenliste auf- und zuklappbar (Issue #499)

Analysiert wurde der Bereich der aktiven Aufgabenliste (`ActiveTasksListControl` in der Seitenleiste des `MainWindow` und im `DashboardView`) mit Blick auf die Anforderung, einzelne Gruppen in den gruppierten Anzeigemodi `Repository`, `Ai` und `Kind` auf-/zuklappbar zu machen und den Zustand je Ansicht und Modus zu persistieren.

## Zusammenfassung

- **UI-Einstiegspunkt:** `ActiveTasksListControl` ist ein `UserControl` mit einem `ItemsControl`, dessen `GroupStyle` aktuell nur aus `ContainerStyle` (E2E-Anker `WorkItemsGroup:{Name}` am `GroupItem`) und einem schlichten `HeaderTemplate` (ein `TextBlock` mit `{Binding Name}`) besteht. Es gibt weder einen Auf-/Zuklapp-Schalter noch einen `Expander`/`ToggleButton` — die fehlen vollständig.
- **View-Aufbau:** `CreateView` erzeugt bei jeder `ItemsSource`-Änderung eine neue instanzeigene `ListCollectionView`; `OnListModeChanged` ruft `WorkItemListLayout.Configure` auf, das `GroupDescriptions`/`SortDescriptions` je Moduswechsel leert und neu setzt. Ein an View-/`CollectionViewGroup`-/`GroupItem`-Instanzen gehaltener Zustand würde bei jedem 5-s-Refresh (`RefreshActiveWorkItemsAsync` → `ReplaceAll`) und jedem Moduswechsel verloren gehen — ein instanz- bzw. ansichtseigener Zustandsspeicher existiert noch nicht.
- **Persistenzmuster vorhanden:** `WorkItemListModeService` (Singleton, `IServiceScopeFactory`, `AppSettingService`-Schlüssel `aktiveaufgaben.listenmodus`/`aktiveaufgaben.listenmodus.dashboard`) + `WorkItemListModeBinding` (`ForMenu`/`ForDashboard`, `SafeFireAndForget`-Schreibzugriff, Race-Guard `_changed`, Wiederherstellung ohne Write-Back) bilden das exakt wiederzuverwendende Muster; ein Pendant für Gruppenzustände existiert noch nicht. Ebenso fehlen `AppSetting`-Schlüssel unter `aktiveaufgaben.*` für Gruppenzustände.
- **Gruppenidentifikation:** Als Gruppenschlüssel dienen heute ausschließlich lokalisierte Anzeigestrings (`RepositoryGroupName`, `AiGroupName`, `KindGroupName` inkl. der Fallback-Namen `Ohne Repository`, `Nicht ausgeführt`, `Ohne Auftragsart` aus `WorkItemListLayout`). Stabile Schlüssel (`WorkItem.GitRepositoryId`, `WorkItem.AiPluginPrefix`, `WorkItem.Kind`) existieren im Domain-Modell, werden aber nicht auf `ActiveWorkItemPanelItem` abgebildet — `MapActiveWorkItemPanelItem` setzt nur die Anzeigenamen.
- **UIA-Befund (im XAML dokumentiert):** `AutomationProperties` im `HeaderTemplate` tauchen nicht im UIA-Baum auf — ein automatisierbarer Schalter muss über `GroupStyle.ContainerTemplate` bzw. ein Element mit eigenem AutomationPeer realisiert werden; die E2E-Helfer (`GetWorkItemsGroupsNames`, `WaitForWorkItemsGroup` in `BaseWindowView`, dazu `MenuView`/`DashboardView`) existieren bereits.
- **Test-Ausgangszustand:** Alle fünf ausgeführten Testläufe sind fehlerfrei (0 Fehlschläge): stabile Lane `Softwareschmiede.Tests` 2896 erfolgreich / 3 übersprungen (plattformbedingt), `Softwareschmiede.IntegrationTests` 438/0, `StatusServer.Tests` 184/0, OsInterface-Lane `Softwareschmiede.Tests` 71 erfolgreich / 5 übersprungen (ConPTY-Sandbox-Skip), `IntegrationTests`-OsInterface 19/0. Der feature-relevante E2E-Sammeltest `General_RepositoryAndWorkItems_E2E` (enthält `WorkItemsList_CompactTileSymbolAndModeswitch_E2E`) ist **bestanden**. Details und Nachweise: [Tests](inventory/tests.md), Reports unter `inventory/test-results/`.

## Details

- [Datenmodell](inventory/models.md)
- [Logik](inventory/logic.md)
- [Enums](inventory/enums.md)
- [Interfaces](inventory/interfaces.md)
- [Tests](inventory/tests.md)
