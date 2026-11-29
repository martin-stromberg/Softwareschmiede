# Umsetzungsplan: „N Todos"-Button in der Aufgabenkachel wird bei schmaler Seitenleiste beschnitten

## Übersicht

Die Symbol-/Buttonzeile der Aufgabenkachel (`WorkItemsTileContentTemplate` im geteilten `ActiveTasksListControl`) wird von einem horizontalen `StackPanel` auf ein `WrapPanel` umgestellt, damit der `OpenTodos`-Button bei Platzmangel auf eine Folgezeile umbricht statt am Kachelrand geclippt zu werden. Das Auftragsart-Badge zeigt künftig nur noch das `KindSymbol` (Klartext entfällt, bleibt per Tooltip/`HelpText` lesbar), und die „Aktive Aufgaben"-Liste der Seitenleiste wird im eingeklappten 48-px-Zustand vollständig ausgeblendet. Betroffen sind ausschließlich XAML (`ActiveTasksListControl.xaml`, `MainWindow.xaml`), drei FlaUI-E2E-Teststellen sowie die Hilfedokumentation — keine Datenmodell-, ViewModel- oder Datenbankänderungen.

## Scope-Klärung

| Feld | Festlegung |
|------|------------|
| Verarbeitungseinheit | Visuelle Darstellung einer einzelnen aktiven Aufgabe als Kachel (`WorkItemsTileContentTemplate`/`WorkItemsTileTemplate`) in beiden Einbettungen des `ActiveTasksListControl` (Seitenleiste `ActiveWorkItemsListMenu`, Dashboard `ActiveWorkItemsListDashboard`) sowie der Sichtbarkeitszustand des Listen-`ScrollViewer` in der Seitenleiste. |
| Auslösende Ereignisse | Kein expliziter Nutzertrigger für das Kachel-Layout — wirksam bei Layout/Arrange (Programmstart, Aktualisierung der `ActiveWorkItemsList`, `WorkItemListMode`-Wechsel, Fensterbreite). Für die Listen-Sichtbarkeit: Umschalten der Seitenleiste über `ToggleNavigationCommand` (Hamburger-Button ☰) sowie Ansichtswechsel (`IsDashboardVisible`). |
| Erwartete Wirkung | `OpenTodos`-Button in der aufgeklappten Seitenleiste (240 px) für alle Varianten von `OpenTodoLabelText` („0 Todos", „1 Todo", „N Todos") vollständig lesbar und klickbar; bei Platzmangel Umbruch in eine zweite Zeile statt Clipping; alle Präfix-Elemente (Auftragsart-Symbol, `ScmPluginSymbol`, `AiPluginSymbol`, Status-Glyph) bleiben vollständig sichtbar. Auftragsart-Badge nur Symbol, Volltext per Tooltip. Im 48-px-Zustand ist die Aufgabenliste unsichtbar, nach dem Aufklappen wieder sichtbar. Dashboard: einzeilig bei ausreichender Breite, gleiches Umbruchverhalten bei schmalem Fenster. |
| Umgang mit fehlenden Objekten | Aufgaben ohne bestimmbare Auftragsart (`KindSymbol` = `null`, u. a. `WorkItemKind.Unspecified`/unbekannte Werte): kein Badge — die Sichtbarkeitsbindung des Badge-`Border` wandert von `KindLabel` auf `KindSymbol` (äquivalente Ausblende-Bedingung). Fehlende Plugin-Symbole (`ScmPluginSymbol`/`AiPluginSymbol` = `null`): wie bisher über `NullOrEmptyToVisibilityConverter` ausgeblendet. Aufgaben ohne offene Todos: Button „0 Todos" bleibt — kein Entfall des Elements. |

### Scope-Ausschlüsse

| # | Einschränkung / Ausschluss | Begründung | Status |
|---|----------------------------|------------|--------|
| 1 | Keine frei skalierbare Seitenleistenbreite — feste 240 px (`ExpandedWidth`) bzw. 48 px (`CollapsedWidth`) im `BoolToWidthConverter`. | Issue fordert nur das Umbruchverhalten, keine verstellbare Breite. | bestätigt (2026-11-29) |
| 2 | Kein Kürzen/Clippen von Präfix-Elementen zugunsten des Buttons und kein `TextTrimming` am Button. | Entscheidung zugunsten des Zeilenumbruchs ist im Issue bereits getroffen. | bestätigt (2026-11-29) |
| 3 | Keine Änderung am `OpenTodoLabelText`-Format, an `ShowOpenTodosCommand`/dem read-only Todos-Dialog oder an der Kachel-Navigation (`e.Handled` in `OpenTodosButtonClick` bleibt). | Rein optischer Layout-Bugfix; fachliches Verhalten unverändert. | bestätigt (2026-11-29) |
| 4 | Keine Änderung an Anzeigemodi (`WorkItemListMode`), Sortierung/Gruppierung (`WorkItemListLayout`) oder am `ActiveWorkItemPanelItem`-Datenmodell (`KindLabel` bleibt als Tooltip-Quelle befüllt). | Das Mapping bleibt gültig; `KindLabel` wird weiterhin für `ToolTip`/`HelpText` „Auftragsart: {0}" benötigt und ist per `RefreshActiveWorkItemsAsync_ShouldMapKindFieldsPerKind` abgesichert. | bestätigt (2026-11-29) |
| 5 | Keine Änderung der übrigen Darstellung der eingeklappten Seitenleiste — nur der Aufgabenlisten-`ScrollViewer` wird ausgeblendet. Die Sektionsüberschrift „Aktive Aufgaben" (`MainWindow.xaml` Z. 129–132) bleibt im 48-px-Zustand sichtbar bzw. beschnitten; Navigations-Icons etc. unverändert. | Das Issue fordert explizit nur das Ausblenden der Liste; eine zusätzliche Ausblendung der Überschrift wäre eine eigene Produktentscheidung. | bestätigt (2026-11-29) |
| 6 | Kein sichtbarer Auftragsart-Klartext mehr auf der Kachel — er ist nur noch per Tooltip/`HelpText` (am Badge-`Border`, per UIA nicht lesbar) und auf ViewModel-Ebene erreichbar. | Bewusster Informationsverlust zugunsten der Zeilenbreite, im Issue so gefordert. | bestätigt (2026-11-29) |

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|-----------------|------------|
| Symbol-/Buttonzeile der Kachel | `StackPanel Orientation="Horizontal"` → `WrapPanel` | Entscheidung bereits getroffen. `WrapPanel` bricht in Deklarationsreihenfolge um: Präfix-Elemente bleiben in Zeile 1 vollständig sichtbar, der `OpenTodos`-Button wandert als letztes Element auf die Folgezeile. `WrapPanel` ist im Projekt etabliert (`ConsoleTestDialog.xaml` Z. 24, `ProjectListView.xaml` Z. 44, `ScmEventQueueView.xaml` Z. 114 — dort mit demselben Motiv „Leiste übersteigt Fensterbreite"). |
| Sichtbarkeitskombination `!IsDashboardVisible && IsNavigationExpanded` am Listen-`ScrollViewer` | Verschachtelter Container: Der `ScrollViewer` (`MainWindow.xaml` Z. 167–175) wird in ein `Grid` eingeschlossen, dessen `Visibility` an `IsNavigationExpanded` via `BoolToVisibilityConverter` gebunden ist; der `ScrollViewer` behält seine bisherige `IsDashboardVisible`-Bindung via `InverseBoolToVisibilityConverter`. | Reines XAML, keine neue Klasse. Die UND-Semantik verschachtelter `Visibility` ist das exakt gleiche Muster, das `MainWindow.xaml` bereits eine Zeile darüber verwendet: Der Sektions-`StackPanel` (Z. 128, `!IsDashboardVisible`) enthält die Modus-Umschalterzeile (Z. 133–135, `IsNavigationExpanded`). Die Alternative (neuer `IMultiValueConverter` + `MultiBinding` + Registrierung in `App.xaml` + Unit-Tests) erzeugt neuen Code für eine Bedingung, die der Container-Ansatz ohne Zusatz abbildet. |
| Auftragsart-Badge | Nur `KindSymbol`-`TextBlock`; `KindLabel`-`TextBlock` (Z. 35–38) entfällt; `Visibility` des Badge-`Border` von `KindLabel` auf `KindSymbol` umstellen. | Entscheidung bereits getroffen. Beide Ausblende-Bedingungen sind äquivalent (`KindLabel` ist genau dann leer, wenn `KindSymbol` `null` ist — siehe `MainWindowViewModel` Mapping). `ToolTip`/`AutomationProperties.HelpText` „Auftragsart: {0}" und `AutomationId="ActiveWorkItemKind_{Title}"` bleiben laut Issue erhalten, auch wenn der `Border` keinen `AutomationPeer` erzeugt. |
| UIA-Anker für Badge-Präsenz in E2E-Tests | Verbindlich `ActiveWorkItemKindSymbol_{Title}` (der `TextBlock` im Badge); `ActiveWorkItemKindLabel_{Title}` entfällt vollständig. | Der Badge-`Border` erzeugt keinen `AutomationPeer` und ist per UIA unsichtbar (dokumentierter Kommentar in `ActiveTasksListControl.xaml` Z. 81–83 und `MenuView.GetActiveTaskKindSymbol`); die `AutomationId` am `Border` ist damit kein lesbarer Anker. Das Symbol-`TextBlock` ist der einzige UIA-sichtbare Badge-Anker. Der Klartext-Nachweis verbleibt auf ViewModel-Ebene (`MainWindowViewModelTests.RefreshActiveWorkItemsAsync_ShouldMapKindFieldsPerKind`). |
| UIA-Anker für Kachelgrenzen in geometrischen Assertions | `WorkItemNavigate:{Title}` (der vollflächige Kachel-`Button` in `WorkItemsTileTemplate`, `ActiveTasksListControl.xaml` Z. 96) — **nicht** `WorkItem:{Title}` (liegt auf `TileBorder`, einem `Border` im `ControlTemplate` Z. 107–111, der keinen `AutomationPeer` erzeugt und per UIA nicht auffindbar ist). | `WorkItemNavigate:{Title}` wird in `E2E_WorkItemsListModes.cs` (Z. 132, 218) und `MenuView.NavigateToTask` bereits zuverlässig per `ByName` gefunden. Seine `BoundingRectangle` entspricht der Kachel minus `Margin="4"` des Buttons — Enthaltensein-Assertions werden daher mit ~4-px-Toleranz gegen die Button-Bounds geführt. Der präsentationslose `WorkItemCard:{Title}`-`TextBlock` (Z. 84) ist UIA-sichtbar, deckt aber nicht die Kachelfläche ab. |
| E2E-Erweiterung | Kein neuer Testmethoden-Name: Die neuen Abnahmen werden in die bestehende konsolidierte Methode `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (aufgerufen aus `General_RepositoryAndWorkItems_E2E`) verkettet. | Repo-Konvention: FlaUI-Methoden auf das Minimum konsolidieren — jede Methode startet ein echtes App-Fenster; die betroffene Methode fährt bereits ein Fenster mit aktiven Aufgaben, To-do-Button und Sidebar-/Dashboard-Navigation. |
| Sichtbarmachung der Zielkacheln für `nicht IsOffscreen`-Assertions | Kombination aus positionsbewusster Kachelwahl und Scroll-Schritt: `titleWithRepo` wird im gruppierten Repository-Modus abgenommen (dort steht die Kachel oben, kein Scrollen nötig); `titleWithoutRepo` wird in der flachen Datum-Liste per `ScrollPattern.SetScrollPercent(ScrollPatternConstants.NoScroll, 100)` über `FindAncestorScrollViewer` in den Viewport gescrollt und per Poll auf `!IsOffscreen` abgewartet. Kein `ScrollItemPattern`, kein Verzicht auf die `IsOffscreen`-Klausel. | `titleWithRepo` liegt im Repository-Gruppiermodus in der Nicht-Fallback-Gruppe „modi-repo" ganz oben (`RepositoryGroupIsFallback` aufsteigend → Fallback-Gruppe „Ohne Repository" steht zuletzt, `WorkItemListLayout.cs` Z. 64–65) — gilt für Seitenleiste und Dashboard gleichermaßen. `titleWithoutRepo` liegt in der flachen Liste (`Priority` → `SortTimestamp` desc) an Position ~23 von 25 — unterhalb des ~3–5-Kachel-Viewports; herausgescrollte Elemente bleiben im UIA-Baum, melden aber `IsOffscreen == true` (`SettingsView.cs` Z. 558–566). `SetScrollPercent` ist der im selben Test bewährte Weg (Präzedenzfall `E2E_WorkItemsListModes.cs` Z. 219–250; `FindAncestorScrollViewer` bereits vorhanden, Z. 315–329); `ScrollItemPattern` ist am `Button`-Peer der Kachel nicht garantiert (schlichte WPF-Container implementieren es nicht). Die Alternative „Verzicht auf `IsOffscreen`" ist verworfen: BoundingBox-Enthaltensein allein ist auch offscreen erfüllt — ohne die Klausel fehlt der eigentliche Sichtbarkeitsnachweis des Akzeptanzkriteriums. |

## Programmabläufe

### Kachel-Layout mit Umbruch (beide Einbettungen)

1. `WorkItemsItemsControl` rendert je `ActiveWorkItemPanelItem` eine Kachel (`WorkItemsTileTemplate` → `TileBorder` → `WorkItemsTileContentTemplate`).
2. In der dritten Kachelzeile arrangiert das `WrapPanel` seine Kinder in Deklarationsreihenfolge: Auftragsart-Badge (`KindSymbol`), SCM-Glyph, KI-Glyph, Status-Glyph, `OpenTodos`-Button.
3. Reicht die nutzbare Kachelbreite (~210 px bei 240-px-Seitenleiste) nicht für alle Elemente in einer Zeile, bricht der `OpenTodos`-Button als letztes Element auf eine zweite Zeile um — kein Element wird geclippt oder gekürzt.
4. Bei ausreichender Breite (Dashboard-Inhaltsbereich, ggf. auch 240-px-Seitenleiste) bleibt die Zeile einzeilig — keine Layout-Regression.

Beteiligte Klassen/Komponenten: `ActiveTasksListControl` (`WorkItemsTileContentTemplate`, `WrapPanel`), `ActiveWorkItemPanelItem` (`KindSymbol`, `ScmPluginSymbol`, `AiPluginSymbol`, `OpenTodoLabelText`), `NullOrEmptyToVisibilityConverter`, `AiExecutionStatusSymbolConverter`.

### Badge-Darstellung (nur Symbol)

1. `MainWindowViewModel` mappt `WorkItem.Kind` → `KindSymbol` (Glyph oder `null`) und `KindLabel` (deutscher Anzeigename oder `string.Empty`) — unverändert.
2. Der Badge-`Border` bindet `Visibility` an `KindSymbol` via `NullOrEmptyToVisibilityConverter` (`null` → `Collapsed`).
3. Der sichtbare Badge-Inhalt ist nur der `KindSymbol`-`TextBlock`; `ToolTip` und `AutomationProperties.HelpText` am `Border` liefern weiterhin „Auftragsart: {KindLabel}".
4. Aufgaben mit `KindSymbol` = `null` (`Unspecified`/unbekannt) zeigen kein Badge — die Symbolzeile beginnt dann mit dem nächsten vorhandenen Präfix-Element.

Beteiligte Klassen/Komponenten: `ActiveTasksListControl.xaml`, `MainWindowViewModel` (Mapping), `ActiveWorkItemPanelItem`, `WorkItemListLayout.KindSymbol`, `NullOrEmptyToVisibilityConverter`.

### Ein-/Ausklappen der Seitenleiste

1. Nutzer klickt ☰ → `ToggleNavigationCommand` invertiert `IsNavigationExpanded`.
2. `BoolToWidthConverter` schaltet die Seitenleistenbreite zwischen 240 px und 48 px um (unverändert).
3. Neu: Der den `ScrollViewer` umschließende Container bindet `Visibility` an `IsNavigationExpanded` via `BoolToVisibilityConverter` — eingeklappt ist die gesamte Aufgabenliste (`ActiveWorkItemsListMenu`) `Collapsed` und damit auch für UI-Automation nicht ansprechbar; aufgeklappt erscheint sie wieder.
4. Die `IsDashboardVisible`-Bedingung am `ScrollViewer` selbst bleibt bestehen (Liste zusätzlich nur auf Nicht-Dashboard-Ansichten).

Beteiligte Klassen/Komponenten: `MainWindow.xaml`, `MainWindowViewModel` (`IsNavigationExpanded`, `IsDashboardVisible`, `ToggleNavigationCommand`), `BoolToWidthConverter`, `BoolToVisibilityConverter`, `InverseBoolToVisibilityConverter`.

## Neue Klassen

Keine.

## Änderungen an bestehenden Klassen

### `ActiveTasksListControl.xaml` (XAML-Ressourcen, `src/Softwareschmiede.App/Controls/`)

- **Geändert:** Symbol-/Buttonzeile in `WorkItemsTileContentTemplate` (Z. 18/80): `StackPanel Orientation="Horizontal"` → `WrapPanel`; `Margin="0,6,0,0"` bleibt. Kindelemente bleiben in Reihenfolge und Auszeichnung unverändert.
- **Geändert:** Auftragsart-Badge-`Border` (Z. 19–40): `Visibility` von `{Binding KindLabel, Converter={StaticResource NullOrEmptyToVisibilityConverter}}` auf `{Binding KindSymbol, Converter={StaticResource NullOrEmptyToVisibilityConverter}}`.
- **Entfernt:** `KindLabel`-`TextBlock` inkl. `AutomationId="ActiveWorkItemKindLabel_{Title}"` (Z. 35–38). `ToolTip`/`AutomationProperties.HelpText` „Auftragsart: {0}" und `AutomationId="ActiveWorkItemKind_{Title}"` am `Border` sowie `AutomationId="ActiveWorkItemKindSymbol_{Title}"` am Symbol-`TextBlock` bleiben. Der `Margin="0,0,3,0"` am Symbol-`TextBlock` (Abstand zum entfallenen Klartext) kann entfallen.
- **Entfernt (optional/kosmetisch):** `HorizontalAlignment="Left"` am `OpenTodos`-Button (Z. 72) — im `WrapPanel` wirkungslos. `MinWidth="64"`, `AutomationProperties.Name="OpenTodos:{Title}"` und `Click="OpenTodosButtonClick"` bleiben.

### `MainWindow.xaml` (`src/Softwareschmiede.App/Views/`)

- **Geändert:** Listen-`ScrollViewer` (Z. 167–175) wird in einen Container (z. B. `Grid`) mit `Grid.Row="1"` und `Visibility="{Binding IsNavigationExpanded, Converter={StaticResource BoolToVisibilityConverter}}"` eingeschlossen; der `ScrollViewer` behält `Visibility="{Binding IsDashboardVisible, Converter={StaticResource InverseBoolToVisibilityConverter}}"`. Kein neuer Converter, keine `App.xaml`-Ressourcen-Änderung.

### `ActiveTasksListControl.xaml.cs`

- **Unverändert:** `OpenTodosButtonClick` setzt weiterhin `e.Handled = true` (Klick darf keine Kachel-Navigation auslösen).

### `MainWindowViewModel` / `ActiveWorkItemPanelItem` / `WorkItemListLayout` / `AppConverters.cs`

- **Unverändert:** `KindLabel` wird weiterhin befüllt (Tooltip-Quelle); kein neuer Converter nötig (verschachtelter Container statt `IMultiValueConverter`).

### `MenuView` (`src/Softwareschmiede.Tests/E2E/Views/MenuView.cs`, E2E-Hilfsklasse)

- **Entfernt:** `GetActiveTaskKindLabel(taskTitle)` (Z. 535–539) — der XAML-Anker entfällt.
- **Neue Methoden:**
  - `EnsureNavigationCollapsed()` — Gegenstück zu `EnsureNavigationExpanded()` (Z. 387–412): klickt ☰ einmal, wenn `WorkItemsMode:Date` sichtbar ist, und wartet, bis es unsichtbar ist; `TimeoutException` bei Fehlschlag.
  - `IsActiveWorkItemsListVisible()` — prüft, ob `ActiveWorkItemsListMenu` gefunden wird und nicht `IsOffscreen` ist (für die Zuklapp-/Wiederaufklapp-Abnahme).
  - `GetOpenTodosButton(taskTitle)` — `AutomationElement` des `OpenTodos:{Title}`-Buttons (`BoundingRectangle` und `IsOffscreen` für die geometrische Assertion; der `HelpText` liefert die `OpenTodoLabelText`-Variante, XAML Z. 70, zur Label-Kontrolle); wahlweise gescoped unter `ActiveWorkItemsListMenu` oder `ActiveWorkItemsListDashboard`.
  - `GetWorkItemTile(taskTitle)` — `AutomationElement` des `WorkItemNavigate:{Title}`-Kachel-Buttons als UIA-sichtbarer Ersatz für den Kachelrahmen (Button-Bounds ≈ Kachel minus `Margin="4"`; `WorkItem:{Title}`/`TileBorder` ist per UIA nicht auffindbar — siehe Designentscheidung). Ebenfalls wahlweise unter `ActiveWorkItemsListMenu` oder `ActiveWorkItemsListDashboard` gescoped, damit derselbe Nachweis in beiden Einbettungen läuft.
  - `HasActiveTaskKindLabel(taskTitle)` — `bool`-Prüfung, dass kein `ActiveWorkItemKindLabel_{Title}`-Element mehr existiert (Nachweis „Badge nur Symbol").
  - `HasActiveTaskKindSymbol(taskTitle)` — `bool`-Prüfung per direktem `FindFirstDescendant` (ohne `WaitForElement`): `false` erwartet bei Aufgaben mit `KindSymbol` = `null` (Nachweis „kein Badge bei `WorkItemKind.Unspecified`").

### `End2EndTest` / `E2E_WorkItemsListModes.cs` (`src/Softwareschmiede.Tests/E2E/`)

- **Geändert:** Assertions in `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (Z. 141–146): `GetActiveTaskKindLabel`-Aufrufe entfallen; Symbol-Assertions (`✋`, `⚠`) bleiben, ergänzt um den Nachweis, dass `ActiveWorkItemKindLabel_{Title}` nicht existiert.
- **Geändert (Seed):** Im DB-Seed (Z. 125) werden zusätzlich zwei offene `Todo`s auf `workItemWithoutRepo` gelegt, damit `OpenTodoLabelText` dort „2 Todos" lautet — die breiteste der drei Label-Varianten („0 Todos" auf den übrigen Aufgaben, „1 Todo" auf `titleWithRepo`, „2 Todos" = N ≥ 2 auf `titleWithoutRepo`) ist damit im selben Testlauf abgedeckt.
- **Neu (privater Helfer):** `ScrollWorkItemIntoView(AutomationElement listenElement, string taskTitle)` in `E2E_WorkItemsListModes.cs` neben `FindAncestorScrollViewer` — sucht `WorkItemNavigate:{taskTitle}` unter dem übergebenen Listenelement, ermittelt den umgebenden `ScrollViewer` per `FindAncestorScrollViewer`, setzt `ScrollPattern.SetScrollPercent(ScrollPatternConstants.NoScroll, 100)` und pollt (Deadline `Medium`), bis der `OpenTodos:{taskTitle}`-Button `IsOffscreen == false` meldet (Elemente pro Iteration neu suchen, da UIA-Elemente beim Scrollen ersetzt werden können; `TimeoutException` bei Fehlschlag). `ScrollItemPattern` wird bewusst nicht verwendet (am Kachel-`Button`-Peer nicht garantiert).
- **Neu:** Geometrische Assertion `titleWithRepo` (Seitenleiste) — im gruppierten Repository-Modus direkt nach `WaitForWorkItemsGroup("modi-repo", Medium)` / `WaitForWorkItemsGroup("Ohne Repository", Medium)`: die Kachel ist das einzige Element der Nicht-Fallback-Gruppe „modi-repo" und steht oben in der Liste (`RepositoryGroupIsFallback` aufsteigend, `WorkItemListLayout.cs` Z. 64–65) — ohne Scrollen sichtbar. Geprüft: `GetOpenTodosButton(titleWithRepo).IsOffscreen == false` und dessen `BoundingRectangle` vollständig innerhalb der `WorkItemNavigate:{titleWithRepo}`-Button-Bounds (Right ≤ Tile.Right, Bottom ≤ Tile.Bottom, Toleranz ~4 px wegen `Margin="4"` des Kachel-Buttons).
- **Neu:** Geometrische Assertion `titleWithoutRepo` (Seitenleiste) — in der flachen Datum-Liste im Anschluss an die Staffel-/Zähler-Assertions: `ScrollWorkItemIntoView(listenElement, titleWithoutRepo)` bringt die an Position ~23 von 25 liegende Kachel in den Viewport; danach `OpenTodos:{titleWithoutRepo}` `!IsOffscreen` + BoundingBox-Enthaltensein wie oben, plus `HelpText`-Kontrolle „2 Todos" (breiteste `OpenTodoLabelText`-Variante).
- **Neu:** Geometrische Assertion Dashboard — an `titleWithRepo` unter `ActiveWorkItemsListDashboard`, direkt nach `dashboard.WaitForWorkItemsGroup("modi-repo", Medium)` / `("Ohne Repository", Medium)` im gruppierten Repository-Modus: dort steht die Kachel oben und ist bei ungescrolltem Ausgangszustand sichtbar. Geprüft: `GetOpenTodosButton(titleWithRepo).IsOffscreen == false` + BoundingBox-Enthaltensein (Suche gescoped unter `ActiveWorkItemsListDashboard`) sowie Einzeiligkeits-Nachweis (`OpenTodos`-Top ≈ `ActiveWorkItemStatusGlyph_{titleWithRepo}`-Top, Toleranz ~1–2 px — `ActiveWorkItemStatusGlyph` ist das einzige Symbolzeilen-Element ohne `Visibility`-Bindung und damit immer gerendert).
- **Neu:** Abnahme „kein Badge bei `Unspecified`" — `HasActiveTaskKindSymbol(runningTitles[0])` == `false` auf einer der 21 seeded Lauf-Aufgaben (alle ohne gesetztes `Kind` → `WorkItemKind.Unspecified` → `KindSymbol` = `null`).
- **Neu:** Zuklapp-/Aufklapp-Abnahme — `EnsureNavigationCollapsed()` → `IsActiveWorkItemsListVisible()` == `false`; erneutes Aufklappen → Liste sichtbar.
- **Neu:** `CaptureEvidence`-Screenshots nach dem bestehenden Nummernschema (`NN-<beschreibung>.png`), z. B. `NN-seitenleiste-zugeklappt-ohne-aufgabenliste.png` und ein Beleg der ans Listenende gescrollten Seitenleiste mit sichtbarem `OpenTodos`-Button auf `titleWithoutRepo` (vollständig bzw. umgebrochen).

### `E2E_ScmEvents.cs` (`src/Softwareschmiede.Tests/E2E/`)

- **Geändert:** Warteanker und `Assert.Single`-Zählung (Z. 934/936) von `ActiveWorkItemKindLabel_SCM Referenz 30` auf `ActiveWorkItemKindSymbol_SCM Referenz 30` umstellen. Die Aufgabe ist eine Issue-Aufbereitung → `KindSymbol` = `🔍`, der Symbol-Anker existiert zuverlässig.

### Hilfedokumentation (`docs/help/aufgaben/`)

- **`beschreibung.md` (Z. 14), `index.md` (Z. 9), `ablauf-anwender.md` (Z. 13):** „Badge aus Symbol und Klartext" → Badge zeigt nur das Symbol; Auftragsart-Klartext per Tooltip. Ggf. Umbruchverhalten der Symbolzeile sowie Ausblenden der Liste bei eingeklappter Seitenleiste ergänzen.
- **`business-rules.md` (Z. 437–438):** Sichtbarkeitsbedingung `KindLabel` → `KindSymbol`; Badge-Inhalt nur Symbol.
- **`ablauf-technisch.md` (Z. 840, 865, 904):** Symbolzeile `StackPanel` → `WrapPanel`; Entfall `ActiveWorkItemKindLabel_{Title}`; neue Sichtbarkeitskombination des Listen-`ScrollViewer` (`!IsDashboardVisible` ∧ `IsNavigationExpanded`); `KindLabel` weiterhin befüllt als Tooltip-Quelle.

## Datenbankmigrationen

Keine.

## Validierungsregeln

Keine — reine Layout-/Sichtbarkeitsänderung ohne neue oder geänderte Eingaben.

## Konfigurationsänderungen

Keine — das Verhalten ist nicht konfigurierbar; Seitenleistenbreiten bleiben über die `BoolToWidthConverter`-Standardwerte (240/48 px) fest definiert.

## Seiteneffekte und Risiken

- **Geteiltes Template:** `WorkItemsTileContentTemplate` gilt für Seitenleiste und Dashboard gleichermaßen — das `WrapPanel` ändert das Arrangement in beiden Einbettungen; Dashboard-Regression (einzeilig bei verfügbarer Breite, Button innerhalb der Kachelgrenzen) ist in der E2E-Abnahme enthalten — ein expliziter Umbruch-Nachweis bei schmalem Dashboard-Fenster entfällt bewusst (siehe Auslassung unten).
- **Kompilierbruch an drei Teststellen:** Das Entfernen des `ActiveWorkItemKindLabel_{Title}`-Ankers und von `MenuView.GetActiveTaskKindLabel` erfordert die gleichzeitige Anpassung von `E2E_WorkItemsListModes.cs` (Z. 144/146) und `E2E_ScmEvents.cs` (Z. 934/936) — kein Zwischenstand mit nur teilweise angepassten Referenzen committbar.
- **Badge-`Border` bleibt UIA-unsichtbar:** `AutomationId="ActiveWorkItemKind_{Title}"` und `HelpText` am `Border` sind formal erhalten (Issue-Forderung), per UIA aber nicht lesbar — E2E-Nachweise laufen ausschließlich über `ActiveWorkItemKindSymbol_{Title}`.
- **Sektionsüberschrift im 48-px-Zustand:** „Aktive Aufgaben" bleibt sichtbar/beschnitten (bewusster Scope-Ausschluss #5); optischer Nebeneffekt, der bei der Screenshot-Abnahme sichtbar wird.
- **Einzeilen-/Umbruchverhalten ist breitenabhängig:** Ob die Symbolzeile bei 240 px tatsächlich umbricht, hängt von den realen Glyphenbreiten ab — die E2E-Assertions prüfen daher verbindlich die vollständige Sichtbarkeit/Enthaltensein des Buttons (BoundingBox innerhalb der `WorkItemNavigate:{Title}`-Kachel-Button-Bounds und nicht `IsOffscreen`) und nicht zwingend eine zweite Zeile. Die Zielkachel `titleWithoutRepo` liegt in der flachen Datum-Liste unterhalb des ~3–5-Kachel-Viewports und wird vorab per `ScrollWorkItemIntoView` (`SetScrollPercent` auf den umgebenden `ScrollViewer`, Poll auf `!IsOffscreen`) in den sichtbaren Bereich gebracht; `titleWithRepo` wird im gruppierten Repository-Modus abgenommen, wo die Kachel oben steht.
- **Bewusste Auslassung — Umbruch im schmalen Dashboard-Fenster:** Ein explizites Umbruch-Szenario auf dem Dashboard wird nicht als E2E eingeplant: `MainWindow.MinWidth="900"` (Z. 10) lässt selbst bei minimaler Fenstergröße eine Inhaltsspalte von ~600 px übrig (900 px minus 240-px-Seitenleiste minus Ränder), in der die Symbolzeile (~200 px) stets einzeilig bleibt — der Umbruchpfad ist im unterstützten Fensterbereich auf dem Dashboard nicht auslösbar. Er ist dennoch vollständig abgedeckt: beide Einbettungen nutzen dasselbe `WorkItemsTileContentTemplate`/`WrapPanel`, und der Umbruch wird an der 240-px-Seitenleistenkachel bewiesen; der Dashboard-Test behält die Kachelgrenzen-Assertion (Button vollständig innerhalb `WorkItemNavigate`-Bounds) als Schutz gegen jede Form von Clipping.
- **Kachelrahmen-Anker `WorkItem:{Title}` UIA-unsichtbar:** Die `AutomationId` liegt auf `TileBorder` (kein `AutomationPeer`, Z. 107–111) — geometrische Enthaltensein-Assertions laufen daher verbindlich über `WorkItemNavigate:{Title}` (Kachel-`Button`, Bounds ≈ Kachel minus `Margin="4"`).
- **Formatierung:** Änderungen müssen `dotnet format Softwareschmiede.slnx --verify-no-changes` bestehen (PR-CI-/Pre-Push-Spiegel).
- **Basline-Risiko:** Bestehender, dokumentierter Einzelfehler `PseudoConsoleSessionTests.ReadLoopAsync_ReportsOutputChunksAnSink_AndUpdatesBufferStill` (Timing, fachlich außerhalb des Scopes) darf bei der Abnahme nicht als Regression gewertet werden.

## Umsetzungsreihenfolge

1. **`ActiveTasksListControl.xaml`: `WrapPanel` + Badge nur Symbol**
   - Voraussetzungen: Keine.
   - Beschreibung: `StackPanel` (Z. 18) → `WrapPanel`; Badge-`Visibility` auf `KindSymbol` umstellen; `KindLabel`-`TextBlock` entfernen; wirkungsloses `HorizontalAlignment="Left"` am `OpenTodos`-Button entfernen.

2. **`MainWindow.xaml`: Listen-`ScrollViewer` an `IsNavigationExpanded` koppeln**
   - Voraussetzungen: Keine.
   - Beschreibung: `ScrollViewer` (Z. 167–175) in einen `Grid`-Container mit `Grid.Row="1"` und `IsNavigationExpanded`-`BoolToVisibilityConverter`-Bindung einschließen; bestehende `IsDashboardVisible`-Bindung am `ScrollViewer` belassen.

3. **`MenuView`: Hilfsmethoden anpassen**
   - Voraussetzungen: Schritte 1–2 (verbleibende/ neue UIA-Anker liegen dann fest).
   - Beschreibung: `GetActiveTaskKindLabel` entfernen; `EnsureNavigationCollapsed()`, `IsActiveWorkItemsListVisible()`, Element-Helfer (`GetOpenTodosButton`, `GetWorkItemTile` — liefern das `AutomationElement` für `BoundingRectangle`/`IsOffscreen`, auf `OpenTodos:{Title}`- bzw. `WorkItemNavigate:{Title}`-Basis und wahlweise auf `ActiveWorkItemsListMenu`/`ActiveWorkItemsListDashboard` gescoped) sowie `HasActiveTaskKindLabel` und `HasActiveTaskKindSymbol` ergänzen.

4. **`E2E_WorkItemsListModes`: Seed, Assertions und neue Abnahmen in `WorkItemsList_CompactTileSymbolAndModeswitch_E2E`**
   - Voraussetzungen: Schritte 1–3.
   - Beschreibung: Seed erweitern (zwei offene `Todo`s auf `workItemWithoutRepo` → „2 Todos"-Label); `KindLabel`-Assertions ersetzen (Symbol-Assertion + Nichtexistenz des Label-Ankers); `HasActiveTaskKindSymbol(runningTitles[0])` == `false` (Unspecified-Aufgabe ohne Badge); privaten Helfer `ScrollWorkItemIntoView` ergänzen (`FindAncestorScrollViewer` + `ScrollPattern.SetScrollPercent(NoScroll, 100)` + Poll auf `!IsOffscreen` des `OpenTodos`-Buttons); geometrische Clipping-Assertions für `OpenTodos` — `titleWithRepo` im gruppierten Repository-Modus der Seitenleiste (Kachel steht oben, kein Scrollen nötig) und `titleWithoutRepo` in der flachen Datum-Liste nach Scroll-bis-Ende; auf dem Dashboard `titleWithRepo` unter `ActiveWorkItemsListDashboard` im gruppierten Modus inkl. Einzeiligkeits-Assertion (`OpenTodos`-Top ≈ `ActiveWorkItemStatusGlyph`-Top); Zuklapp-/Wiederaufklapp-Abnahme der Liste; `CaptureEvidence`-Screenshots ergänzen.

5. **`E2E_ScmEvents`: Warteanker umstellen**
   - Voraussetzungen: Schritt 1.
   - Beschreibung: Z. 934/936 auf `ActiveWorkItemKindSymbol_SCM Referenz 30` umstellen.

6. **Hilfedokumentation aktualisieren**
   - Voraussetzungen: Schritte 1–2.
   - Beschreibung: Betroffene Passagen in `docs/help/aufgaben/` (`index.md`, `beschreibung.md`, `ablauf-anwender.md`, `business-rules.md`, `ablauf-technisch.md`) an Badge-nur-Symbol, `WrapPanel` und die neue Listen-Sichtbarkeit anpassen.

7. **Build, Format-Check und Testdurchlauf**
   - Voraussetzungen: Schritte 1–6.
   - Beschreibung: `dotnet build Softwareschmiede.slnx -c Debug`; `dotnet format Softwareschmiede.slnx --verify-no-changes`; synchroner Lauf der regulären Lane (`Category!=OsInterface`) sowie der beiden betroffenen E2E-Tests (`General_RepositoryAndWorkItems_E2E`, `ScmEvents_NewIssueWithTriggerComment_CreatesSingleTask_E2E`) — jeweils mit inline gesetztem `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, niemals im Hintergrund.

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `EnsureNavigationCollapsed()` | `MenuView` | Klappt die Seitenleiste zu und wartet auf das Verschwinden von `WorkItemsMode:Date`; `TimeoutException` bei Fehlschlag. |
| `IsActiveWorkItemsListVisible()` | `MenuView` | Sichtbarkeitsabfrage für `ActiveWorkItemsListMenu` (gefunden und nicht `IsOffscreen`). |
| `GetOpenTodosButton(titel)` | `MenuView` | `AutomationElement` des `OpenTodos:{Title}`-Buttons — `BoundingRectangle`/`IsOffscreen` für die geometrische Clipping-/Einzeil-Assertion, `HelpText` = `OpenTodoLabelText`-Variante zur Label-Kontrolle; wahlweise scoped unter `ActiveWorkItemsListMenu` oder `ActiveWorkItemsListDashboard`. |
| `GetWorkItemTile(titel)` | `MenuView` | `AutomationElement` des `WorkItemNavigate:{Title}`-Kachel-Buttons (UIA-sichtbarer Kachelgrenzen-Ersatz; `BoundingRectangle`/`IsOffscreen`; wahlweise scoped unter `ActiveWorkItemsListMenu` oder `ActiveWorkItemsListDashboard`). |
| `ScrollWorkItemIntoView(listenElement, titel)` | `End2EndTest` (`E2E_WorkItemsListModes.cs`, privat) | Scrollt den über `FindAncestorScrollViewer` ermittelten Listen-`ScrollViewer` per `ScrollPattern.SetScrollPercent(NoScroll, 100)` ans Ende und pollt, bis `OpenTodos:{titel}` `!IsOffscreen` meldet — Sichtbarmachung der wegen Seed-Sortierung unterhalb des ~3–5-Kachel-Viewports liegenden Kachel `titleWithoutRepo`. |
| `HasActiveTaskKindLabel(titel)` | `MenuView` | `false`-Erwartung: Nachweis, dass `ActiveWorkItemKindLabel_{Title}` nicht mehr existiert (Badge nur Symbol). |
| `HasActiveTaskKindSymbol(titel)` | `MenuView` | `false`-Erwartung: kein `ActiveWorkItemKindSymbol_{Title}`-Element auf `Unspecified`-Aufgaben (kein Badge bei `KindSymbol` = `null`). |
| Seed-Erweiterung: zwei offene `Todo`s auf `workItemWithoutRepo` | `End2EndTest` (`E2E_WorkItemsListModes.cs`, Seed-Block Z. 125) | Erzeugt die Label-Variante „2 Todos" (N ≥ 2); zusammen mit „1 Todo" (`titleWithRepo`) und „0 Todos" (übrige Aufgaben) sind alle `OpenTodoLabelText`-Varianten im Testlauf vertreten. |
| Neue Abnahmeschritte in `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` | `End2EndTest` (`E2E_WorkItemsListModes.cs`) | Button-BoundingBox innerhalb `WorkItemNavigate:{Title}`-Kachel-Bounds und nicht `IsOffscreen`: `titleWithRepo` im gruppierten Repository-Modus der Seitenleiste (Kachel oben, kein Scrollen), `titleWithoutRepo` in der flachen Datum-Liste nach `ScrollWorkItemIntoView` (Position ~23 von 25, unterhalb des Viewports), `titleWithRepo` unter `ActiveWorkItemsListDashboard` (im gruppierten Modus oben); Einzeiligkeit auf dem Dashboard (`OpenTodos`-Top ≈ `ActiveWorkItemStatusGlyph`-Top); `HasActiveTaskKindSymbol(runningTitles[0])` == `false`; Liste unsichtbar bei 48 px und wieder sichtbar nach Aufklappen; `CaptureEvidence`-Screenshots. |

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `MenuView.GetActiveTaskKindLabel` | XAML-Anker `ActiveWorkItemKindLabel_{Title}` entfällt → Methode entfernen. |
| `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (Z. 144/146) | `GetActiveTaskKindLabel`-Assertions („Manuell"/„Alert") entfallen; Symbol-Assertions bleiben, ergänzt um `HasActiveTaskKindLabel` == `false`. |
| `ScmEvents_NewIssueWithTriggerComment_CreatesSingleTask_E2E` (Z. 934/936) | Warte-/Zählanker `ActiveWorkItemKindLabel_…` → `ActiveWorkItemKindSymbol_…`. |

`MainWindowViewModelTests` und `WorkItemsListsViewTests` bleiben unverändert gültig (`KindLabel` wird weiterhin befüllt; `KindSymbol`-Mapping unverändert).

### E2E-Tests (primärer Funktionsnachweis)

Die Anforderung ist ein reiner UI-Bugfix — der tatsächliche Benutzerfluss (sichtbares Layout, Ein-/Ausklappen) ist nur per FlaUI-E2E verifizierbar; Unit-Tests können WPF-Arrange/BoundingBox-Verhalten nicht abdecken. Alle neuen Abnahmen werden in die bestehende konsolidierte Methode `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (innerhalb `General_RepositoryAndWorkItems_E2E`, `[OsInterface]`) verkettet — keine neue Testmethode, keine Coverage-Reduktion.

| Priorität | Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium | Warum E2E nötig ist |
|-----------|----------|------------------------|-------------------------------|-------------------|
| Pflicht | `OpenTodos`-Button in 240-px-Seitenleiste vollständig sichtbar für alle Label-Varianten: BoundingBox innerhalb `WorkItemNavigate:{Title}`-Kachel-Bounds (Toleranz ~4 px wg. `Margin="4"`) und nicht `IsOffscreen` — an `titleWithRepo` (voller Präfix-Satz, „1 Todo"; abgenommen im gruppierten Repository-Modus, wo die Kachel in der Nicht-Fallback-Gruppe „modi-repo" oben steht und ohne Scrollen sichtbar ist) und `titleWithoutRepo` („2 Todos", breiteste Variante; liegt in der flachen Datum-Liste an Position ~23 von 25 → vorab `ScrollWorkItemIntoView`: `SetScrollPercent(NoScroll, 100)` auf den Listen-`ScrollViewer` + Poll auf `!IsOffscreen`; „0 Todos" liegt auf allen übrigen Kacheln vor) | `E2E_WorkItemsListModes.cs` → `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` | Kein Clipping des Buttons mehr; alle `OpenTodoLabelText`-Varianten lesbar | Nur ein echtes Fenster liefert Arrange-/BoundingBox-Ergebnisse; UIA-Anker allein beweisen keine Sichtbarkeit. |
| Pflicht | Liste bei 48 px verborgen, nach Aufklappen wieder sichtbar | `E2E_WorkItemsListModes.cs` → `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (via `EnsureNavigationCollapsed`/`IsActiveWorkItemsListVisible`) | `!IsDashboardVisible && IsNavigationExpanded`-Bedingung | Sichtbarkeitszustand einer XAML-Bindung ist nur am laufenden Fenster prüfbar. |
| Pflicht | Dashboard-Einbettung: Symbolzeile einzeilig bei verfügbarer Breite (`OpenTodos`-Top ≈ `ActiveWorkItemStatusGlyph_{Title}`-Top) und Button-BoundingBox in `WorkItemNavigate:{Title}`-Kachel-Bounds inkl. `!IsOffscreen` — an `titleWithRepo` unter `ActiveWorkItemsListDashboard`; die Kachel steht im gruppierten Repository-Modus oben und ist bei ungescrolltem Ausgangszustand sichtbar. Expliziter Umbruch-Nachweis bei schmalem Dashboard-Fenster bewusst ausgelassen (Umbruch bei `MinWidth="900"` nicht auslösbar — siehe Seiteneffekte) | `E2E_WorkItemsListModes.cs` → `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` | Keine Layout-Regression im Dashboard | Geteiltes Template — Regression nur am realen Fenster nachweisbar. |
| Pflicht | Badge zeigt nur Symbol: `ActiveWorkItemKindSymbol_{Title}` vorhanden, `ActiveWorkItemKindLabel_{Title}` nicht auffindbar | `E2E_WorkItemsListModes.cs` → `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` | Badge nur Symbol inkl. Tooltip-Quelle erhalten | UIA-Präsenz/Abwesenheit der Anker nur am realen Fenster. |
| Pflicht | Kein Badge bei `Unspecified`-Auftragsart: `HasActiveTaskKindSymbol(runningTitles[0])` == `false` auf einer der 21 seeded Lauf-Aufgaben ohne gesetztes `Kind` (`WorkItemKind.Unspecified` → `KindSymbol` = `null`) | `E2E_WorkItemsListModes.cs` → `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` | Aufgaben ohne bestimmbare Auftragsart zeigen kein Badge; Bindung `KindLabel` → `KindSymbol` | Abwesenheit eines UI-Elements im Renderergebnis ist nur am realen Fenster verifizierbar. |
| Pflicht | SCM-E2E-Warteanker funktioniert weiterhin über `ActiveWorkItemKindSymbol_…` | `E2E_ScmEvents.cs` → `ScmEvents_NewIssueWithTriggerComment_CreatesSingleTask_E2E` | Genau-ein-Aufgabeneintrag-Nachweis bleibt | Bestehender E2E muss nach Ankerwechsel grün bleiben. |
| Pflicht | Abnahme-Screenshots via `CaptureEvidence` (opt-in `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR`): aufgeklappt 240 px mit vollständigem/umgebrochenem Button; zugeklappt 48 px ohne Liste; Dashboard unverändert | `E2E_WorkItemsListModes.cs` → `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` | Sichtprüfung der Abnahme | Repo-Konvention für Screenshot-Nachweise. |

Bestehende E2E-Tests, die angepasst werden: siehe Tabelle „Betroffene bestehende Tests" (`E2E_WorkItemsListModes`, `E2E_ScmEvents`). Kein sonstiger bestehender E2E-Test betroffen — alle übrigen Anker (`OpenTodos:{Title}`, `ActiveWorkItemKindSymbol_{Title}`, `WorkItemCard:{Title}`, `WorkItemNavigate:{Title}`, `WorkItemsGroup:{Name}`, `ActiveWorkItemScmPlugin_{Title}`, `ActiveWorkItemAiPlugin_{Title}`, `WorkItemStatus:{Title}`) bleiben erhalten.

## Akzeptanzszenarien

| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
|---|----------|----------|------------------|----------|-------------------|----------|
| 1 | Happy Path: Button vollständig sichtbar (240 px) | Programmstart / Aktualisierung der `ActiveWorkItemsList` | App gestartet, Seitenleiste aufgeklappt (Default `IsNavigationExpanded = true`), aktive Aufgaben mit allen `OpenTodoLabelText`-Varianten („0 Todos", „1 Todo", „2 Todos") und Auftragsart/Plugin/Status-Symbolen | Kachel wird gerendert → `WrapPanel` arrangiert die Symbolzeile | `OpenTodos`-Button vollständig innerhalb der Kachel lesbar und klickbar; ggf. in zweiter Zeile; kein Element geclippt; Badge zeigt nur Symbol | E2E (geometrische Assertion `!IsOffscreen` + Bounds gegen `WorkItemNavigate:{Title}` an `titleWithRepo` — im gruppierten Modus oben — und `titleWithoutRepo` — nach `ScrollWorkItemIntoView`-Scroll-bis-Ende in den Viewport gebracht — + Klick öffnet Todos-Dialog ohne Kachel-Navigation) |
| 2 | Seitenleiste eingeklappt (48 px) | Klick auf ☰ (`ToggleNavigationCommand`) | Aufgeklappte Seitenleiste mit sichtbarer Aufgabenliste | `IsNavigationExpanded` → `false` → Container `Collapsed` | Aufgabenliste (`ActiveWorkItemsListMenu`) verschwindet vollständig; nach erneutem ☰-Klick wieder sichtbar | E2E (`EnsureNavigationCollapsed` + `IsActiveWorkItemsListVisible`) |
| 3 | Dashboard-Einbettung einzeilig | Navigation zum Dashboard | Aktive Aufgaben vorhanden, Inhaltsbereich breit (auch bei `MinWidth="900"` immer einzeilig-tauglich — expliziter Umbruch-Nachweis im schmalen Fenster bewusst ausgelassen, siehe Seiteneffekte) | `ActiveWorkItemsListDashboard` rendert dieselbe Kachel | Symbolzeile einzeilig (Button in derselben Zeile wie Symbole), Button in `WorkItemNavigate:{Title}`-Kachel-Bounds | E2E (Top-Koordinaten-Vergleich + BoundingBox unter `ActiveWorkItemsListDashboard`) |
| 4 | Aufgabe ohne bestimmbare Auftragsart | `Kind` = `Unspecified`/unbekannt → `KindSymbol` = `null` | Seed: die 21 `runningTitles`-Aufgaben werden ohne gesetztes `Kind` angelegt (`WorkItemKind.Unspecified` → `KindSymbol` = `null`) | Badge-`Border` → `Collapsed` | Kein Badge; restliche Symbol-/Buttonzeile unverändert sichtbar; Liste zeigt Aufgabe weiterhin | E2E: `HasActiveTaskKindSymbol(runningTitles[0])` == `false` (Anker `ActiveWorkItemKindSymbol_{Title}` nicht auffindbar) |
| 5 | Aufgabe ohne offene Todos | `OpenTodoCount` = 0 | Aufgabe in Liste | Rendering | Button „0 Todos" weiterhin vorhanden und klickbar (read-only Dialog/Leerzustand) | E2E (bestehende `ClickOpenTodosButton`-Abnahme bleibt) |

## Offene Punkte

Keine — alle zuvor offenen Punkte wurden per Anwender-Kommentar „reicht so" (Issue #516, 2026-11-29) mit dem jeweils empfohlenen Vorschlag entschieden:

| # | Offener Punkt | Entscheidung |
|---|---------------|--------------|
| 1 | Der Badge-`Border` erzeugt keinen `AutomationPeer`: `AutomationId="ActiveWorkItemKind_{Title}"` und `HelpText` am `Border` sind per UIA nicht lesbar. Genügt der formale Erhalt am `Border` (Issue-Forderung), und ist der Verlust des UIA-lesbaren Auftragsart-Klartexts akzeptiert? | Entschieden wie empfohlen: formale Anker am `Border` bleiben (Issue-Forderung erfüllt); E2E-Prüfungen laufen verbindlich über `ActiveWorkItemKindSymbol_{Title}`; der Klartext-Nachweis bleibt auf ViewModel-Ebene (`RefreshActiveWorkItemsAsync_ShouldMapKindFieldsPerKind` prüft `KindLabel` weiterhin) und visuell per Tooltip erhalten. |
| 2 | `WrapPanel` bricht bei Bedarf beliebig viele Zeilen um — ist unbegrenzter Umbruch akzeptiert, oder soll eine Obergrenze (z. B. `MaxHeight`) definiert werden? | Entschieden wie empfohlen: unbegrenzter Umbruch — eine `MaxHeight` würde bei echtem Überlauf erneut clippen (genau der zu behebende Fehler). |
| 3 | Soll im eingeklappten Zustand (48 px) zusätzlich die Sektionsüberschrift „Aktive Aufgaben" (`MainWindow.xaml` Z. 129–132) ausgeblendet werden? Sie bliebe sonst sichtbar/beschnitten. | Entschieden wie empfohlen: unverändert lassen — das Issue fordert explizit nur das Ausblenden des Listen-`ScrollViewer` (Scope-Ausschluss #5). |
