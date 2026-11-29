# Bestandsaufnahme: „N Todos"-Button in der Aufgabenkachel wird bei schmaler Seitenleiste beschnitten

Analysiert wurde der bestehende Code für die Aufgabenkachel (`WorkItemsTileContentTemplate`/`WorkItemsTileTemplate` des `ActiveTasksListControl`, Einbettung in Seitenleiste `MainWindow.xaml` und `DashboardView.xaml`), die Sichtbarkeit des Listen-`ScrollViewer`, das `ActiveWorkItemPanelItem`-Datenmodell sowie die betroffenen FlaUI-E2E-Tests und Screenshot-Konventionen — bezogen auf `requirement.md` (GitHub-Issue #516).

## Zusammenfassung

- Die Symbol-/Buttonzeile der Kachel ist heute ein **horizontales `StackPanel`** (`ActiveTasksListControl.xaml` Z. 18); es gibt kein Umbruchverhalten — bei ~210 px nutzbarer Kachelbreite wird der rechte Rand (der `OpenTodos`-Button ist das letzte Element) geclippt. `WrapPanel` wird im Projekt bereits an drei anderen Stellen verwendet (`ConsoleTestDialog.xaml`, `ProjectListView.xaml`, `ScmEventQueueView.xaml`).
- Das Auftragsart-Badge zeigt aktuell **Symbol + Klartext** (`ActiveWorkItemKindSymbol_{Title}` + `ActiveWorkItemKindLabel_{Title}`); die Badge-Sichtbarkeit hängt an `KindLabel` (`null`/leer → `Collapsed`). `KindSymbol` ist bei `WorkItemKind.Unspecified`/unbekannt `null`, `KindLabel` dann leer — beide Ausblende-Bedingungen sind äquivalent.
- Der Listen-`ScrollViewer` der Seitenleiste hängt aktuell **nur** an `!IsDashboardVisible` (`MainWindow.xaml` Z. 170); `IsNavigationExpanded` steuert dort heute nur Breite (240/48 px via `BoolToWidthConverter`) und die Sichtbarkeit der Modus-Umschalter bzw. Fußzeilen-Elemente. Ein `IMultiValueConverter` für die Kombinationsbedingung existiert nicht — alle vorhandenen Converter sind `IValueConverter`.
- Die UIA-Anker `OpenTodos:{Title}`, `ActiveWorkItemKindSymbol_{Title}`, `ActiveWorkItemScmPlugin_{Title}`, `ActiveWorkItemAiPlugin_{Title}`, `ActiveWorkItemStatusGlyph_{Title}`/`WorkItemStatus:{Title}`, `WorkItemCard:{Title}`, `WorkItemNavigate:{Title}` und `WorkItemsGroup:{Name}` existieren und werden in E2E-Tests genutzt. `ActiveWorkItemKindLabel_{Title}` wird an drei Stellen referenziert (`MenuView.GetActiveTaskKindLabel`, `E2E_WorkItemsListModes.cs` Z. 144/146, `E2E_ScmEvents.cs` Z. 934/936). Es existiert `EnsureNavigationExpanded()`, aber **kein** `EnsureNavigationCollapsed()`-Gegenstück.
- Screenshot-Konvention: `WpfTestBase.CaptureEvidence(element, fileName)` schreibt PNG-Nachweise nur bei gesetzter `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR`, sonst No-Op; im betroffenen Test bereits 4× genutzt.

**Test-Ausgangszustand:** Build sauber (0 Warnungen/0 Fehler). Reguläre Lane: 2899 Tests — 2895 bestanden, **1 nachgewiesener Fehlschlag** (`PseudoConsoleSessionTests.ReadLoopAsync_ReportsOutputChunksAnSink_AndUpdatesBufferStill`, Timing-Wait — fachlich nicht im Scope der Anforderung), 3 plattformbedingt übersprungen. Integration-Tests 438/438 und StatusServer-Tests 184/184 bestanden. Die beiden direkt betroffenen E2E-Tests (`General_RepositoryAndWorkItems_E2E`, `ScmEvents_NewIssueWithTriggerComment_CreatesSingleTask_E2E`) **bestehen beide** im Ausgangszustand. Nicht ausgeführt: die übrigen ~50 OsInterface-/E2E-Tests der vollen Lane. Details und Nachweise: [Tests](inventory/tests.md).

## Details

- [UI / XAML-Struktur](inventory/ui.md) — `ActiveTasksListControl.xaml`, `MainWindow.xaml`, `DashboardView.xaml`, Converter-Ressourcen
- [Datenmodell](inventory/models.md) — `ActiveWorkItemPanelItem`
- [Logik](inventory/logic.md) — `ActiveTasksListControl`, `MainWindowViewModel` (betroffene Teile), `WorkItemListLayout`, `AppConverters`
- [Enums](inventory/enums.md) — `WorkItemKind`, `WorkItemListMode`, `ActiveWorkItemPriority`
- [Interfaces](inventory/interfaces.md) — `IDialogService` (Open-Todos-Dialog-Kette)
- [Tests](inventory/tests.md) — Test-Ausgangszustand, betroffene Testklassen und Hilfsmethoden
