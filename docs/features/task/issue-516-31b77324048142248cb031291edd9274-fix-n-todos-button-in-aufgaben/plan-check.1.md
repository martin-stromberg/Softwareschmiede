# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan lückenhaft

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| `OpenTodos`-Button bei 240 px vollständig lesbar/klickbar; Umbruch statt Clipping (`StackPanel` → `WrapPanel`) | Schritt 1: `WrapPanel` in `WorkItemsTileContentTemplate`; Umbruch in Deklarationsreihenfolge | E2E: `OpenTodos`-BoundingBox innerhalb Kachelrahmen + nicht `IsOffscreen` + Klick öffnet Dialog | **Lücke** — der geplante Kachel-Anker `WorkItem:{Title}` für `GetWorkItemTileBounds` ist per UIA nicht auffindbar (siehe unten) |
| Alle Präfix-Elemente (Auftragsart-Symbol, SCM-/KI-Glyph, Status-Glyph) bleiben vollständig sichtbar | `WrapPanel` bricht in Deklarationsreihenfolge um — Präfix-Elemente stehen links und werden nie geclippt | Symbol-/Glyph-Präsenzassertions (`GetActiveTaskKindSymbol`, `GetActiveTaskAiPluginSymbol`, `GetActiveTaskScmPluginSymbol`, `GetActiveTaskStatusGlyph`) bleiben bestehen | Abgedeckt (kein expliziter Geometrie-Nachweis für Präfix-Elemente, aber strukturell ausgeschlossen — siehe Hinweise) |
| Auftragsart-Badge nur Symbol; Klartext entfällt, per Tooltip/`HelpText` lesbar | Schritt 1: `KindLabel`-`TextBlock` entfernen; `ToolTip`/`HelpText` „Auftragsart: {0}" bleibt | E2E: `HasActiveTaskKindLabel` == `false` + `ActiveWorkItemKindSymbol_{Title}` vorhanden; VM-Ebene via `RefreshActiveWorkItemsAsync_ShouldMapKindFieldsPerKind` | Abgedeckt |
| Liste im 48-px-Zustand ausgeblendet (`!IsDashboardVisible && IsNavigationExpanded`), nach Aufklappen wieder sichtbar | Schritt 2: `ScrollViewer` in `Grid` mit `IsNavigationExpanded`-`BoolToVisibilityConverter`; bestehende `IsDashboardVisible`-Bindung bleibt | E2E: `EnsureNavigationCollapsed()` + `IsActiveWorkItemsListVisible()` (false → true nach Aufklappen) | Abgedeckt |
| Dashboard: einzeilig bei ausreichender Breite, gleiches Umbruchverhalten bei schmalem Fenster | Geteiltes Template — `WrapPanel` gilt in beiden Einbettungen | E2E: Top-Koordinaten-Vergleich (Button-Top ≈ Symbol-Top) + Button in Kachelgrenzen | **Lücke** — dieselbe `WorkItem:{Title}`-Anker-Problematik für die Kachelgrenzen; Umbruch im schmalen Dashboard-Fenster nicht separat abgedeckt (implizit durch geteiltes Template — siehe Hinweise) |
| Aufgaben ohne bestimmbare Auftragsart (`KindSymbol` = `null`) zeigen kein Badge; Bindung wandert `KindLabel` → `KindSymbol` | Schritt 1: `Visibility` des Badge-`Border` auf `KindSymbol` umstellen (äquivalente Ausblende-Bedingung) | Szenario 4 nennt nur „E2E (Anker nicht auffindbar) **bzw. Sichtprüfung**"; im Abschnitt `Tests`/`E2E-Tests` ist kein konkreter Schritt dafür eingeplant | **Lücke** — kein konkreter Testnachweis; Seed-Daten wären vorhanden (siehe unten), aber der Plan benennt sie nicht |
| Aufgaben ohne offene Todos zeigen weiterhin „0 Todos"-Button | Unverändert (`OpenTodoLabelText`/`ShowOpenTodosCommand` unberührt) | Bestehende `ClickOpenTodosButton`-Abnahme bleibt (Z. 149–153) | Abgedeckt |
| Button für **alle** Varianten von `OpenTodoLabelText` („0 Todos", „1 Todo", „N Todos") lesbar | Unverändertes Binding `OpenTodoLabelText` | Geometrische Assertion läuft auf dem vorhandenen Seed — der enthält nur „1 Todo" (Z. 125) und „0 Todos"; ein Task mit N ≥ 2 Todos ist nicht vorgesehen | **Lücke** — die breiteste Label-Variante „N Todos" wird durch keinen Testdatensatz abgedeckt (VM-Unit-Test `…ShouldSetOpenTodoCountPerTask` prüft nur den Text, nicht das Layout) |
| Entfall `ActiveWorkItemKindLabel_{Title}` — alle Bestandsreferenzen migriert | Schritte 1, 3–5: `GetActiveTaskKindLabel` entfernen; `E2E_WorkItemsListModes` Z. 144/146 + `E2E_ScmEvents` Z. 934/936 auf Symbol-Anker umstellen | `ScmEvents_…CreatesSingleTask_E2E` muss nach Umstellung grün bleiben (Schritt 7 verifiziert beide betroffenen Tests) | Abgedeckt — verifiziert: exakt diese drei Referenzen existieren (`ActiveTasksListControl.xaml`, `E2E_ScmEvents.cs` Z. 934/936, `MenuView.cs` Z. 535) |

## Fehlende oder unvollständige Testanforderungen

- [ ] Der geplante Helfer `GetWorkItemTileBounds(titel)` soll die `BoundingRectangle` des **`WorkItem:{Title}`**-Kachelrahmens lesen (plan.md Z. 97). Dieser Anker liegt auf `TileBorder` — einem `Border` im `ControlTemplate` (`ActiveTasksListControl.xaml` Z. 107–111), der **keinen `AutomationPeer` erzeugt** (im selben File explizit dokumentiert, Z. 81–83 und Z. 120–122). `WorkItem:{Title}` ist damit per UI-Automation nicht auffindbar und die zentrale geometrische Clipping-Assertion (Akzeptanzkriterium „kein Clipping") ist wie geplant nicht implementierbar. Ersatz-Anker muss benannt werden, z. B. `WorkItemNavigate:{Title}` (der vollflächige Kachel-`Button`, BoundingRectangle ≈ Kachel inkl. Rahmen) oder `WorkItemCard:{Title}`.
- [ ] Kein konkreter Testschritt für „kein Badge bei `KindSymbol` = `null`" (Akzeptanzszenario 4): Der Nachweis ist mit „E2E … bzw. Sichtprüfung" nicht verbindlich und taucht in der `E2E-Tests`-Tabelle nicht auf. Konkretisierung wäre trivial: Die Seed-Daten des Ziel-Tests enthalten bereits 23 Aufgaben ohne gesetztes `Kind` (21 `runningTitles` + 2 `otherTitles`, Default `WorkItemKind.Unspecified` aus `WorkItem.cs` Z. 126) — der Plan sollte den Anker-Nachweis (`ActiveWorkItemKindSymbol_{Title}`/`ActiveWorkItemKind_{Title}` nicht auffindbar) auf einer dieser Aufgaben benennen.
- [ ] Keine Testdaten für die Label-Variante „N Todos" (N ≥ 2): Die Forderung „für alle Varianten von `OpenTodoLabelText`" wird am Seed nur für „0 Todos" und „1 Todo" eingelöst. Entweder im Seed ein zweites Todo ergänzen oder explizit begründen, warum `MinWidth="64"` die Varianz abdeckt.
- [ ] Dashboard-Einbettung: Der Kachelgrenzen-Nachweis leidet am selben `WorkItem:{Title}`-Anchor-Problem; das Umbruchverhalten im schmalen Dashboard-Fenster ist nur implizit (geteiltes Template) abgedeckt — akzeptabel, sollte aber als bewusste Auslassung markiert werden.

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Button vollständig sichtbar/klickbar in 240-px-Seitenleiste (BoundingBox in Kachel + `IsOffscreen` == false) | `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (erweitert, in `General_RepositoryAndWorkItems_E2E`) | **Lücke** — Kachelrahmen-Anker `WorkItem:{Title}` per UIA nicht auffindbar |
| Liste bei 48 px verborgen, nach ☰-Klick wieder sichtbar | `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` via `EnsureNavigationCollapsed`/`IsActiveWorkItemsListVisible` | Abgedeckt — `WorkItemsMode:Date` als Zustandsindikator ist tragfähig (Moduszeile hängt bereits an `IsNavigationExpanded`, MainWindow.xaml Z. 135) |
| Dashboard einzeilig bei Breite | `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (Top-Vergleich + Kachelgrenzen) | Teilweise — Top-Vergleich machbar; Kachelgrenzen-Assertion betroffen vom selben Ankerproblem |
| Badge nur Symbol | `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (`HasActiveTaskKindLabel` == false, Symbol-Anker vorhanden) | Abgedeckt |
| Kein Badge bei `Unspecified`-Auftragsart | Nur in Akzeptanzszenario 4 genannt, nicht in `Tests`-/`E2E-Tests`-Abschnitt konkretisiert | **Lücke** (Seed-Aufgaben ohne `Kind` existieren bereits) |
| „0 Todos"-Button bleibt/klickbar | Bestehende `ClickOpenTodosButton`-Abnahme | Abgedeckt |
| Warteanker `ActiveWorkItemKindSymbol_SCM Referenz 30` in `E2E_ScmEvents` | `ScmEvents_NewIssueWithTriggerComment_CreatesSingleTask_E2E` | Abgedeckt |
| Abnahme-Screenshots via `CaptureEvidence` | `NN-<beschreibung>.png`-Schema, opt-in `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR` | Abgedeckt |

## Fehlende oder unvollständige Planbestandteile

- [ ] `MenuView.GetWorkItemTileBounds`: Der benannte UIA-Anker `WorkItem:{Title}` existiert nicht im UIA-Baum (`TileBorder` = `Border` ohne `AutomationPeer`). Der Plan muss einen UIA-sichtbaren Ersatz benennen — naheliegend `WorkItemNavigate:{Title}` (Kachel-`Button`, `ActiveTasksListControl.xaml` Z. 96; wird in `E2E_WorkItemsListModes.cs` Z. 132/218 bereits erfolgreich per `ByName` gefunden) oder den `BoundingRectangle`-Vergleich gegen den `ActiveWorkItemsListMenu`-Container führen. Dieselbe Korrektur gilt für die Dashboard-Variante der Assertion.

## Hinweise

- `Scope-Klärung`, alle sechs `Scope-Ausschlüsse` (mit Begründung und Status `bestätigt`), `Akzeptanzszenarien` inkl. vollständigem Happy Path sowie `Seiteneffekte und Risiken` (u. a. Kompilierbruch an drei Teststellen, UIA-Unsichtbarkeit des Badge-`Border`, breitenabhängiges Umbruchverhalten, Baseline-Einzelfehler `PseudoConsoleSessionTests`) sind vollständig und sauber gefüllt.
- Die verschachtelte-Container-Lösung für `!IsDashboardVisible && IsNavigationExpanded` ist mit dem bestehenden Muster in `MainWindow.xaml` (Z. 128/133–135) konsistent und benötigt keinen neuen `IMultiValueConverter` — nachvollziehbar begründet.
- `EnsureNavigationCollapsed` kann `WorkItemsMode:Date` als Zustandsindikator nutzen (Moduszeile ist bereits an `IsNavigationExpanded` gebunden); `IsActiveWorkItemsListVisible` funktioniert, weil `Collapsed`-Container ihre Kindelemente vollständig aus dem UIA-Baum entfernen.
- Die Präfix-Elemente benötigen keine eigene Geometrie-Assertion: Im `WrapPanel` stehen sie in Deklarationsreihenfolge vorne und können am rechten Rand nicht geclippt werden; Präsenzassertions reichen. Könnte im Plan explizit als bewusste Auslassung dokumentiert werden.
- Nach der Ankerkorrektur sollte die Kachelgrenzen-Assertion gegen `WorkItemNavigate:{Title}` (Button-Bounds ≈ Kachel minus `Margin="4"`) mit ausreichender Toleranz formuliert werden.
