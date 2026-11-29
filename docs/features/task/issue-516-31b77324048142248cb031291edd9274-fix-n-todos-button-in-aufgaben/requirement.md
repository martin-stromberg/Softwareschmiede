# Übersetzte Anforderung: „N Todos"-Button in der Aufgabenkachel wird bei schmaler Seitenleiste beschnitten

Quelle: GitHub-Issue #516 (martin-stromberg/Softwareschmiede)

## Fachliche Zusammenfassung

Die untere Symbol-/Buttonzeile der Aufgabenkachel im geteilten `WorkItemsTileContentTemplate` des `ActiveTasksListControl` (Seitenleiste `ActiveWorkItemsListMenu`, Dashboard `ActiveWorkItemsListDashboard`) wird von einem horizontalen `StackPanel` auf ein `WrapPanel` umgestellt, damit der `OpenTodos`-Button bei Platzmangel auf eine zweite Zeile umbricht statt an der rechten Kachelkante geclippt zu werden. Das Auftragsart-Badge zeigt künftig nur noch das `KindSymbol` — der `KindLabel`-Klartext entfällt aus der Zeile und bleibt ausschließlich über `ToolTip`/`AutomationProperties.HelpText` zugänglich. Zusätzlich wird die „Aktive Aufgaben"-Liste der Seitenleiste im eingeklappten Zustand (48 px) vollständig ausgeblendet; ihre Sichtbarkeit hängt dann nicht mehr nur an `IsDashboardVisible`, sondern zusätzlich an `IsNavigationExpanded`.

## Fachlicher Scope

- **Verarbeitungseinheit:** Die visuelle Darstellung einer einzelnen aktiven Aufgabe als Kachel (`WorkItemsTileContentTemplate`/`WorkItemsTileTemplate`) in beiden Einbettungen des `ActiveTasksListControl`, sowie der Sichtbarkeitszustand des Listen-`ScrollViewer` in der Seitenleiste.
- **Auslösende Ereignisse:** Kein expliziter Nutzertrigger — das Verhalten wird bei Layout/Arrange der Kachel wirksam (Programmstart, Aktualisierung der `ActiveWorkItemsList`, Moduswechsel `WorkItemListMode`, Fensterbreite) sowie beim Umschalten der Seitenleiste über `ToggleNavigationCommand` (Hamburger-Button ☰).
- **Erwartete Wirkung:** Der `OpenTodos`-Button ist in der aufgeklappten Seitenleiste (240 px) vollständig lesbar und klickbar — für alle Varianten von `OpenTodoLabelText` („0 Todos", „1 Todo", „N Todos") und unabhängig von der Anzahl sichtbarer Präfix-Elemente. Bei Platzmangel bricht der Button in eine zweite Zeile um; alle Präfix-Elemente (Auftragsart-Symbol, `ScmPluginSymbol`, `AiPluginSymbol`, Status-Glyph) bleiben vollständig sichtbar und werden nicht gekürzt. Das Auftragsart-Badge zeigt nur noch das Symbol; der Auftragsart-Volltext bleibt per Tooltip lesbar. Im 48-px-Zustand ist die Aufgabenliste nicht sichtbar, nach dem Aufklappen erscheint sie wieder. Auf dem Dashboard bleibt die Zeile bei ausreichender Breite einzeilig (keine Layout-Regression); bei schmalem Fenster gilt dasselbe Umbruchverhalten.
- **Umgang mit fehlenden Objekten:** Aufgaben ohne bestimmbare Auftragsart (`KindSymbol` = `null`, u. a. `WorkItemKind.Unspecified`) zeigen weiterhin kein Badge — die Sichtbarkeitsbindung des Badge-`Border` wandert dafür von `KindLabel` auf `KindSymbol`. Fehlende Plugin-Symbole (`ScmPluginSymbol`/`AiPluginSymbol` = `null`) bleiben wie bisher über `NullOrEmptyToVisibilityConverter` ausgeblendet. Aufgaben ohne offene Todos zeigen weiterhin den Button „0 Todos" — kein Entfall des Elements.
- **Scope-Ausschlüsse:**
  - Keine frei skalierbare Seitenleistenbreite — sie bleibt auf 240 px (`ExpandedWidth`) bzw. 48 px (`CollapsedWidth`) im `BoolToWidthConverter` festgelegt.
  - Kein Kürzen oder Clippen von Präfix-Elementen zugunsten des Buttons und kein `TextTrimming` am Button — entschieden ist der Zeilenumbruch.
  - Keine Änderung am `OpenTodoLabelText`-Format, an `ShowOpenTodosCommand` bzw. dem read-only Todos-Dialog oder an der Kachel-Navigation (`e.Handled` in `OpenTodosButtonClick` bleibt).
  - Keine Änderung an den Anzeigemodi (`WorkItemListMode`: Datum/Repository/KI/Art), an Sortierung/Gruppierung (`WorkItemListLayout`) oder am `ActiveWorkItemPanelItem`-Datenmodell (`KindLabel` bleibt als Tooltip-Quelle befüllt).
  - Keine Änderung der übrigen Darstellung der eingeklappten Seitenleiste (Navigations-Icons etc.) — betroffen ist nur der Aufgabenlisten-`ScrollViewer`.

## Betroffene Klassen und Komponenten

- `src/Softwareschmiede.App/Controls/ActiveTasksListControl.xaml`
  - `WorkItemsTileContentTemplate`: horizontales `StackPanel` der Symbol-/Buttonzeile (Z. 18) → `WrapPanel`.
  - Auftragsart-Badge-`Border` (Z. 19–40): `Visibility`-Bindung von `KindLabel` auf `KindSymbol` umstellen; `KindLabel`-`TextBlock` inkl. `AutomationId="ActiveWorkItemKindLabel_{Title}"` (Z. 35–38) entfällt; `ToolTip`/`AutomationProperties.HelpText` im Format „Auftragsart: {0}" sowie `AutomationId="ActiveWorkItemKind_{Title}"` bleiben.
  - `OpenTodos`-Button (Z. 66–79): bleibt inkl. `MinWidth="64"` und `AutomationProperties.Name="OpenTodos:{Title}"` erhalten.
- `src/Softwareschmiede.App/Controls/ActiveTasksListControl.xaml.cs` — `OpenTodosButtonClick` (Z. 102–105) setzt weiterhin `e.Handled = true`; voraussichtlich unverändert.
- `src/Softwareschmiede.App/Views/MainWindow.xaml` — Seitenleisten-`Border` mit `BoolToWidthConverter` (Z. 41–46); Listen-`ScrollViewer` (Z. 167–175): Sichtbarkeit aktuell nur `IsDashboardVisible` via `InverseBoolToVisibilityConverter` (Z. 170) → zusätzlich an `IsNavigationExpanded` koppeln.
- `src/Softwareschmiede.App/Views/DashboardView.xaml` — Einbettung `ActiveWorkItemsListDashboard` (Z. 100–107); kein Eingriff nötig, aber Regressions-Abnahme (einzeilig bei Breite, Umbruch bei schmalem Fenster).
- `src/Softwareschmiede.App/Converters/AppConverters.cs` — `BoolToWidthConverter` (240/48, Z. 42–57), `NullOrEmptyToVisibilityConverter` (Z. 87–100); ggf. neuer `IMultiValueConverter` für die kombinierte Sichtbarkeitsbedingung `!IsDashboardVisible && IsNavigationExpanded` (Annahme — die vorhandenen Converter decken nur Einzelwerte ab).
- `src/Softwareschmiede.App/ViewModels/MainWindowViewModel.cs` — `IsNavigationExpanded` (Z. 72), `IsDashboardVisible` (Z. 117), `ToggleNavigationCommand` (Z. 268), Mapping `KindSymbol`/`KindLabel` (Z. 483–517); voraussichtlich unverändert.
- `src/Softwareschmiede.App/ViewModels/ActiveWorkItemPanelItem.cs` — `KindLabel` (Z. 54), `KindSymbol` (Z. 57), `OpenTodoLabelText` (Z. 100); voraussichtlich unverändert.
- Tests (`src/Softwareschmiede.Tests/`):
  - `E2E/Views/MenuView.cs` — `GetActiveTaskKindLabel` (Z. 535–539) entfällt bzw. wird auf einen verbleibenden Anker umgestellt; für die Zuklapp-Abnahme fehlt aktuell ein Gegenstück zu `EnsureNavigationExpanded` (Z. 387–412).
  - `E2E/E2E_WorkItemsListModes.cs` (Z. 141–146) — die `GetActiveTaskKindLabel`-Assertions auf „Manuell"/„Alert" anpassen (Klartext-Nachweis ist nach der Änderung nur noch über den Tooltip bzw. ViewModel-Ebene möglich).
  - `E2E/E2E_ScmEvents.cs` (Z. 934–936) — Warteanker `ActiveWorkItemKindLabel_SCM Referenz 30` auf einen verbleibenden Anker (voraussichtlich `ActiveWorkItemKindSymbol_{Title}`) umstellen.
  - Neuer bzw. angepasster FlaUI-E2E-Test für das Umbruchverhalten (240 px) und die Ein-/Ausklapp-Sichtbarkeit inkl. Abnahme-Screenshots.
- Dokumentation (`docs/help/aufgaben/ablauf-anwender.md`, `docs/help/aufgaben/beschreibung.md`) — beschreiben aktuell ein „Badge aus Symbol und Klartext"; im Dokumentationsschritt anzupassen.

## Implementierungsansatz

- `ActiveTasksListControl.xaml`: Das `StackPanel` mit `Orientation="Horizontal"` (Z. 18) durch ein `WrapPanel` ersetzen; die Kindelemente bleiben in Reihenfolge und Auszeichnung unverändert. Da ein `WrapPanel` in Deklarationsreihenfolge umbricht, bleiben die Präfix-Elemente zuerst sichtbar und der `OpenTodos`-Button bricht als letztes Element auf die Folgezeile um. (`HorizontalAlignment="Left"` am Button ist im `WrapPanel` wirkungslos und kann entfallen.)
- Auftragsart-Badge: `KindLabel`-`TextBlock` entfernen; `Visibility` des Badge-`Border` auf `{Binding KindSymbol, Converter={StaticResource NullOrEmptyToVisibilityConverter}}` umstellen; `ToolTip`/`AutomationProperties.HelpText` bleiben mit dem Format „Auftragsart: {0}" an `KindLabel` gebunden. Die `AutomationId`s `ActiveWorkItemKind_{Title}` (Border) und `ActiveWorkItemKindSymbol_{Title}` (TextBlock) bleiben erhalten.
- `MainWindow.xaml`: Die Sichtbarkeit des Listen-`ScrollViewer` auf die Kombination „nicht Dashboard UND Navigation aufgeklappt" umstellen — z. B. per `MultiBinding` mit neuem `IMultiValueConverter` oder über einen verschachtelten Container (konkrete Form in der Umsetzungsplanung festlegen). Der `IsDashboardVisible`-Anteil der Bedingung bleibt bestehen.
- Keine neuen Interfaces, keine Datenmodell-Änderung: `MainWindowViewModel` und `ActiveWorkItemPanelItem` bleiben unverändert; `KindLabel` wird weiterhin befüllt (Tooltip-Quelle).
- E2E/FlaUI: Die verbleibenden UIA-Anker gemäß Issue weiterverwenden (`OpenTodos:{Title}`, `ActiveWorkItemKindSymbol_{Title}`, `ActiveWorkItemKind_{Title}`, `ActiveWorkItemScmPlugin_{Title}`, `ActiveWorkItemAiPlugin_{Title}`, `ActiveWorkItemStatusGlyph_{Title}`, `WorkItemCard:{Title}`); Referenzen auf `ActiveWorkItemKindLabel_{Title}` entfernen/ersetzen. Abnahme per Sichtprüfung der Screenshots: 240 px aufgeklappt (Button vollständig, ggf. zweizeilige Symbolzeile), 48 px zugeklappt (Liste unsichtbar), Dashboard unverändert einzeilig.

## Konfiguration

Keine neue Konfiguration — das Verhalten ist nicht konfigurierbar. Die Seitenleistenbreiten bleiben über die Standardwerte des `BoolToWidthConverter` (240/48 px) fest definiert.

## Offene Fragen

1. Der Badge-`Border` erzeugt keinen `AutomationPeer` (Kommentar in `MenuView.cs` zu `GetActiveTaskKindSymbol` bzw. in `ActiveTasksListControl.xaml` Z. 81–83) und ist damit für UI-Automation unsichtbar: `AutomationId="ActiveWorkItemKind_{Title}"` und `HelpText` am `Border` sind per UIA nicht lesbar. Zu klären: Genügt der formale Erhalt des Ankers am `Border` (wie im Issue gefordert), oder sollen betroffene Tests verbindlich auf `ActiveWorkItemKindSymbol_{Title}` ausweichen? Der Auftragsart-Klartext ist dann per UIA nicht mehr verifizierbar — nur noch visuell per Tooltip oder auf ViewModel-Ebene.
2. Soll im eingeklappten Zustand (48 px) auch die Sektionsüberschrift „Aktive Aufgaben" (`MainWindow.xaml` Z. 128–132) ausgeblendet werden? Das Issue fordert explizit nur das Ausblenden des Listen-`ScrollViewer`; die Überschrift bliebe damit im 48-px-Zustand sichtbar (beschnitten).
3. Ein `WrapPanel` bricht bei Bedarf beliebig viele Zeilen um. Bei ca. 210 px nutzbarer Kachelbreite reicht realistisch eine zweite Zeile — gilt unbegrenzter Umbruch als akzeptiert oder soll eine Obergrenze (z. B. `MaxHeight`) definiert werden? (Annahme: unbegrenzter Umbruch ist akzeptiert.)
