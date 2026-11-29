# Umsetzungsplan: Gruppierungen in der Aufgabenliste auf- und zuklappbar (Issue #499)

## Übersicht

Die aktive Aufgabenliste (`ActiveTasksListControl`, eingesetzt in der Seitenleiste des `MainWindow` und im `DashboardView`) erhält in den drei gruppierten Modi `Repository`, `Ai` und `Kind` individuell auf-/zuklappbare Gruppen: Jeder `GroupItem`-Container wird über `GroupStyle.ContainerTemplate` als `Expander` mit sichtbarem Gruppenkopf (Gruppenname + Elementanzahl) gerendert. Der Zugeklappt-Zustand wird je Ansicht (Seitenleiste/Dashboard) und je Gruppierungsmodus über das bestehende `AppSettingService`-Persistenzmuster (`WorkItemListModeService`/`WorkItemListModeBinding`) abgelegt, außerhalb der instabilen `ListCollectionView`-/`CollectionViewGroup`-/`GroupItem`-Instanzen vorgehalten und bei jedem View-Neuaufbau sowie nach App-Start erneut angewendet. Der flache Modus `Datum` bleibt unverändert; Default ist „alle Gruppen aufgeklappt".

## Scope-Klärung

Verbindliche fachliche Abgrenzung vor der Umsetzung — übernommen bzw. konkretisiert aus dem Abschnitt `Fachlicher Scope` der `requirement.md`:

| Feld | Festlegung |
|------|------------|
| Verarbeitungseinheit | Eine Gruppe der aktiven Aufgabenliste in einem gruppierten `WorkItemListMode`, fachlich identifiziert durch das Tripel (Ansicht: Seitenleiste/Dashboard, Gruppierungsmodus: `Repository`/`Ai`/`Kind`, **stabiler** Gruppenschlüssel: `repo:{GitRepositoryId}`/`repo:none`, `ai:{AiPluginPrefix}`/`ai:none`, `kind:{WorkItemKind-Name}` — siehe Designentscheidungen). Nicht zum Scope: flache `Datum`-Liste, Modus-Umschalter selbst, Kandidatenmenge der `ActiveWorkItemsList`. |
| Auslösende Ereignisse | (1) Nutzerklick auf den Auf-/Zuklapp-Schalter eines Gruppenkopfes (`Expander` im `GroupItem`-Template); (2) Moduswechsel über die bestehenden `RadioButton`s (`WorkItemsMode:*`/`DashboardWorkItemsMode:*`) — beim Wiedereintritt gilt der zuletzt persistierte Zustand je Gruppe; (3) `ItemsSource`-Änderung/Refresh (`RefreshActiveWorkItemsAsync`, 5-s-Timer) → Neuaufbau der `ListCollectionView`, Zustand wird über den `Loaded`-Zeitpunkt der neu realisierten `Expander` erneut angewendet; (4) App-Start → Wiederherstellung der persistierten Zustände (Dispatcher-gemarshallt, ohne Write-Back). |
| Erwartete Wirkung | Eine zugeklappte Gruppe zeigt nur noch ihren Gruppenkopf (Gruppenname + Elementanzahl in Klammern bleiben sichtbar), ihre Kacheln sind verborgen; eine aufgeklappte Gruppe verhält sich wie bisher. Der Zustand überlebt Moduswechsel, View-Neuaufbau und App-Neustart — getrennt für Seitenleiste und Dashboard. |
| Umgang mit fehlenden Objekten | Gruppe ohne gespeicherten Zustand → aufgeklappt (Default, bisheriges Verhalten). Persistierter Zustand zu einer aktuell nicht existierenden Gruppe → **mitführen** (kein Cleanup — die Gruppenmenge ist klein, und eine wieder auftauchende Gruppe, z. B. nach neuem Aufgabeneingang in einem Repository, erhält die ursprüngliche Nutzerentscheidung zurück). Fehlende/ungültige Persistenzwerte (kein Eintrag, ungültiges JSON) → alle Gruppen aufgeklappt. `WorkItemGroupCollapseBinding` ohne injizierten Service (`null`) → Funktion arbeitet in-memory, nichts wird persistiert (Tests/Debug). |
| Auswahl-/Identifikationsanforderung | Der Nutzer wählt die Gruppe direkt über ihren sichtbaren Gruppenkopf aus (Chevron/`Expander`-Header, Klartext-Gruppenname) — keine Kennungseingabe. Die fachliche Gruppenidentität für die Persistenz ist der stabile Schlüssel (Designentscheidung unten), nicht der lokalisierte Anzeigename. |

### Scope-Ausschlüsse

| # | Einschränkung / Ausschluss | Begründung | Status |
|---|----------------------------|------------|--------|
| 1 | Kein „alle Gruppen auf-/zuklappen"-Sammelschalter | Im Issue nicht gefordert; bei wenigen Gruppen (typisch 2–5) geringer Mehrwert, zusätzlicher UI-Platz in der schmalen Leiste. | bestätigt |
| 2 | Keine Einstellungs-UI / kein manueller „Zustände zurücksetzen"-Weg | Der Zustand entsteht ausschließlich durch direkte Bedienung der Gruppenköpfe — analog zur Modus-Persistenz, die ebenfalls keinen eigenen Einstellungsdialog hat. | bestätigt |
| 3 | Kein automatisches Bereinigen verwaister Persistenzeinträge | Gespeicherte Schlüssel nicht mehr existierender Gruppen werden mitgeführt (siehe „Umgang mit fehlenden Objekten"): Gruppenmenge ist klein und Wiederauftauchen ist der Normalfall (neue Aufgaben in einem Repository, neuer Lauf reaktiviert KI-Gruppe). | bestätigt |
| 4 | Zuklappen ändert nichts an der Kandidatenmenge | `GetActiveWorkItemsService.GetActiveWorkItemsAsync` liefert weiterhin die unbegrenzte gemeinsame Quelle für Anzeige und `RunningAutomationsCount`; Zuklappen ist rein visuell. Das im Issue referenzierte 20er-Limit existiert nicht mehr (Kappung seit #498 aufgehoben) — der diesbezügliche Abgrenzungssatz des Issues ist obsolet. | bestätigt |

> **Bestätigungsweg (SCM-Lauf, 2026-11-29):** Alle vier Ausschlüsse wurden dem Anwender vollständig per Issue-Kommentar auf #499 vorgelegt (siehe Kommentar „Bearbeitung gestartet — Planung abgeschlossen"). Da in diesem automatisierten Lauf keine synchrone Antwort möglich ist und die Ausschlüsse den im Issue selbst vorgeschlagenen Festlegungen bzw. dessen Abgrenzung entsprechen, gelten sie als mit dem Issue-Vorschlag bestätigt; der Anwender kann bis zum PR-Merge widersprechen.

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|------------------|------------|
| Auf-/Zuklapp-Schalter | `Expander` im `GroupStyle.ContainerTemplate` des `ItemsControl.GroupStyle` (Header = Chevron + Gruppenname + `(ItemCount)`, Content = `ItemsPresenter`). | WPF hat hierfür eingebaute Unterstützung: `GroupItem.OnApplyTemplate` findet automatisch den `Expander` im Template (`Helper.FindTemplatedDescendant<Expander>`) und `GroupItemAutomationPeer` delegiert das `ExpandCollapse`-Pattern an dessen Peer und exponiert ihn als UIA-Kind (verifiziert im WPF-Quellcode, dotnet/wpf `GroupItem.cs`/`GroupItemAutomationPeer.cs`). Damit wird der **bestehende** Anker `WorkItemsGroup:{Name}` am `GroupItem` direkt per FlaUI-`ExpandCollapsePattern` schaltbar — der dokumentierte UIA-Befund (HeaderTemplate-Inhalte unsichtbar) greift nicht, weil der Anker am `GroupItem` selbst bleibt. Zusätzlich erhält der `Expander` `AutomationProperties.Name="{Binding Name, StringFormat=WorkItemsGroupToggle:{0}}"` als eigenen Anker (der Expander-Peer wird als Kind des `GroupItem`-Peers exponiert). |
| Persistenzschlüssel der Gruppen | **Stabile Schlüssel** statt Anzeigenamen: `RepositoryGroupKey` = `repo:{GitRepositoryId:D}` bzw. Konstante `repo:none` (Fallback `Ohne Repository`); `AiGroupKey` = `ai:{AiPluginPrefix}` (roher DB-Prefix, nicht der aufgelöste Plugin-Name) bzw. `ai:none` (Fallback `Nicht ausgeführt`); `KindGroupKey` = `kind:{WorkItemKind}-Enum-Name` (`Unspecified` deckt die Fallback-Gruppe `Ohne Auftragsart` bereits ab). Abgeleitet in statischen `WorkItemListLayout`-Methoden, als neue Felder auf `ActiveWorkItemPanelItem` gemappt. | Anzeigenamen brechen bei Repository-Umbenennung oder Label-Änderungen und hinterlassen verwaiste Einträge; `GitRepositoryId`, `AiPluginPrefix` und `WorkItemKind` sind im Domain-Modell vorhanden und umbenennungssicher. Gruppierung/Sortierung selbst bleibt auf den Anzeige-Properties (`PropertyGroupDescription` unverändert) — der Schlüssel dient nur der Zustandsauflösung im Control (Auflösung `CollectionViewGroup` → erstes Item → `*GroupKey` des aktiven Modus). |
| Ort des Laufzeitzustands | Je Ansicht ein `WorkItemGroupCollapseBinding` (neues Bindeobjekt nach dem exakten Muster von `WorkItemListModeBinding`: Delegat-Injektion, `ForMenu`/`ForDashboard`-Fabriken, `SafeFireAndForget`-Schreiben, Race-Guard `_changed`, Wiederherstellung ohne Write-Back, optionaler Dispatcher). Die ViewModels (`MainWindowViewModel`, `DashboardViewModel`) halten je eine Instanz und exponieren sie als Property `WorkItemGroupCollapse`; das `ActiveTasksListControl` erhält sie über eine neue Dependency Property `GroupCollapseState`. | `CollectionViewGroup`-/`GroupItem`-/`Expander`-Instanzen sind instabil (Neuaufbau bei jedem Refresh und Moduswechsel). Ein VM-seitiger Zustandsspeicher folgt dem etablierten Projekt-Pattern für ansichtsgetrennte Persistenz, bleibt ohne UI testbar und hält Seitenleiste und Dashboard sauber getrennt (eigene Persistenzschlüssel, eigene `_view`s). |
| Persistenzdienst | Neuer Singleton `WorkItemGroupCollapseService` mit `IServiceScopeFactory` (eigene DI-Scopes je Zugriff, Muster `WorkItemListModeService`/`DarkModeService` — vermeidet `DbContext`-Konflikte mit dem 5-s-Refresh). | Direkte Wiederverwendung des bewährten Musters; der `AppSettingService` ist scoped und darf nicht dem Refresh-DbContext in die Quere kommen. |
| Serialisierungsformat | Ein `AppSetting`-Sammelwert **je Ansicht** (nicht je Gruppe, nicht je Modus): `aktiveaufgaben.gruppen.zugeklappt` (Seitenleiste) und `aktiveaufgaben.gruppen.zugeklappt.dashboard` (Dashboard); Wert = JSON-Objekt `{ "<WorkItemListMode-Name>": [ "<Gruppenschlüssel>", … ] }` (z. B. `{"Repository":["repo:none"],"Kind":["kind:Alert"]}`). | Zwei Schlüssel gesamt statt einer Schlüsselflut; ein Lese-/Schreibzugriff pro Ansicht; die Modus-Dimensionierung liegt im Wert. Bei Entscheidung „verwaiste Zustände mitführen" ist kein Cleanup-Mechanismus nötig, der pro-Gruppe-Schlüssel rechtfertigen würde. Neue Schlüssel ohne Altbestand → Enum-Namen direkt (`Ai`, nicht `Ki`). |
| Elementanzahl im Gruppenkopf | Der Kopf zeigt dauerhaft `{Gruppenname} ({ItemCount})` an (`CollectionViewGroup.ItemCount` in der Template-Bindung). | Beantwortet die offene Frage 3 der Anforderung positiv: Neu eintreffende Aufgaben einer zugeklappten Gruppe bleiben am Kopf als Zahl erkennbar; kostet nur eine zusätzliche TextBlock-Bindung und gilt in beiden Zuständen (auf-/zugeklappt) gleichermaßen. |
| Geltungsbereich Dashboard | Die Funktion gilt in **beiden** Ansichten mit getrennter Persistenz (eigene Bindung + eigener Schlüssel), identisch zur Modus-Persistenz. | `ActiveTasksListControl` ist in beiden Ansichten dasselbe Control — die Funktion entsteht ohnehin für beide; eine künstliche Beschränkung auf die Seitenleiste würde eine zusätzliche Ansichts-Unterscheidung am Control erfordern. Annahme der Anforderung wird damit zur Festlegung. |
| Eingeklappte Seitenleiste (48-px-Navigation) | Kein gesondertes Verhalten: Gruppenköpfe bleiben sichtbar und schaltbar (die Liste selbst ist dort bereits sichtbar; nur die Modus-Umschalter sind an `IsNavigationExpanded` gebunden). | Die Anforderung verlangt keine Sonderbehandlung; ein Ausblenden der Köpfe entfernte dem Nutzer die einzige Rückmeldung über Gruppenzugehörigkeit. |
| Re-Apply-Mechanismus | Initialanwendung über den `Loaded`-Event des `Expander` im Template (beim Materialisieren jeder `GroupItem`-Instanz: `IsExpanded` aus dem Zustandsspeicher setzen); verspätete Wiederherstellung/Zustandsänderungen über das `Changed`-Event der Bindung → `ApplyCollapseState` iteriert `_view.Groups` → `ItemContainerGenerator.ContainerFromItem` → `Expander` im VisualTree → `IsExpanded` setzen. | Reine XAML-Bindung der `IsExpanded`-Property an den Zustand wäre wegen der instabilen `GroupItem`-Instanzen und der Namens→Schlüssel-Auflösung fragil; die Event-Route (`Loaded`/`Expanded`/`Collapsed` im Template auf Code-Behind-Handler) ist deterministisch, braucht keinen Converter und deckt alle Re-Apply-Punkte ab. Schreibzugriffe erfolgen nur bei effektiver Änderung — das Programm-setzen in `Loaded` feuert zwar `Collapsed`/`Expanded`, ist aber idempotent (gleicher Zustand → kein Persistenzaufruf). |

## Programmabläufe

### Nutzer klappt eine Gruppe zu/auf

1. Nutzer klickt den `Expander`-Header (Chevron/Kopfzeile) einer Gruppe im gruppierten Modus.
2. `Expander` ändert `IsExpanded`; das `Collapsed`-/`Expanded`-Event löst den Handler `OnGroupExpanderToggled` im `ActiveTasksListControl` aus.
3. Der Handler liest `e.OriginalSource`-/`DataContext`-`CollectionViewGroup` des `Expander`, löst den stabilen Gruppenschlüssel über `ResolveGroupKey(group)` auf (erstes Element der Gruppe → `RepositoryGroupKey`/`AiGroupKey`/`KindGroupKey` je nach `ListMode`).
4. `GroupCollapseState.SetCollapsed(ListMode, key, collapsed)` aktualisiert den in-memory-Zustand der Bindung; bei effektiver Änderung: `Changed`-Event + Serialisierung + `SafeFireAndForget`-Schreiben über den injizierten `WorkItemGroupCollapseService` (Menü- oder Dashboard-Schlüssel).
5. Sichtbare Wirkung: `Expander` blendet den `ItemsPresenter` ein/aus — nur der Gruppenkopf mit Name + `(n)` bleibt bei zugeklappt sichtbar.

Beteiligte Klassen/Komponenten: `ActiveTasksListControl`, `WorkItemGroupCollapseBinding`, `WorkItemGroupCollapseService`, `WorkItemListLayout` (Schlüsselableitung), `CollectionViewGroup`, `Expander`, `AsyncTaskExtensions.SafeFireAndForget`.

### Zustandsanwendung beim Materialisieren von Gruppen (Refresh / Moduswechsel / Erstanzeige)

1. `CreateView` (`ItemsSource`-Änderung, u. a. `ReplaceAll` durch den 5-s-`RefreshActiveWorkItemsAsync`) erzeugt eine neue `ListCollectionView`; `WorkItemListLayout.Configure` setzt die Deskriptoren — oder `OnListModeChanged` rekonfiguriert die bestehende View beim Moduswechsel.
2. Das `ItemsControl` realisiert neue `GroupItem`-Container; im `ContainerTemplate` entsteht je Gruppe ein `Expander`.
3. `OnApplyTemplate` des `GroupItem` findet den `Expander` automatisch (WPF-eingebaut) — UIA-seitig wird der `GroupItemAutomationPeer` zum `ExpandCollapse`-Provider.
4. Der `Loaded`-Handler `OnGroupExpanderLoaded` des `Expander` setzt `IsExpanded = !GroupCollapseState.IsCollapsed(ListMode, ResolveGroupKey(group))` — Gruppen ohne gespeicherten Zustand bleiben aufgeklappt.
5. Im flachen Modus `Datum` existieren keine `GroupItem`s — kein Zustand wird angewendet oder verändert.

Beteiligte Klassen/Komponenten: `ActiveTasksListControl` (`CreateView`, `OnListModeChanged`, `OnGroupExpanderLoaded`), `WorkItemListLayout.Configure`, `ListCollectionView`, `GroupItem`, `Expander`, `WorkItemGroupCollapseBinding`.

### Verspätete Wiederherstellung / externe Zustandsänderung

1. `WorkItemGroupCollapseBinding.LoadSavedStateAsync` (aus dem ViewModel-Ctor bzw. `DashboardViewModel.Initialize` per `SafeFireAndForget` angestoßen) lädt den Sammelwert über den Service im eigenen DI-Scope.
2. Race-Guard: `_changed` wird vor und nach dem `await` geprüft — hat der Nutzer zwischenzeitlich eine Gruppe umgeschaltet, wird die Wiederherstellung verworfen (kein Überschreiben, kein Write-Back).
3. Das Ergebnis wird per `_dispatch` auf den UI-Thread gemarshallt (`DispatcherInvokeFactory`-Muster wie beim Modus), der Zustandsspeicher gefüllt und `Changed` ausgelöst.
4. Das `ActiveTasksListControl` hat sich in `OnGroupCollapseStateChanged` (DP-Callback) auf `Changed` abonniert und ruft `ApplyCollapseState()` auf: Iteration über `_view.Groups` → `ItemContainerGenerator.ContainerFromItem(group)` → `Expander` im VisualTree des `GroupItem` suchen → `IsExpanded` setzen.

Beteiligte Klassen/Komponenten: `WorkItemGroupCollapseBinding`, `WorkItemGroupCollapseService`, `DispatcherInvokeFactory`, `ActiveTasksListControl` (`OnGroupCollapseStateChanged`, `ApplyCollapseState`), `ItemContainerGenerator`.

### Persistenzschreiben und -lesen (Service)

1. `SetCollapsed` löst bei effektiver Änderung die Serialisierung des gesamten Ansichtszustands aus: JSON-Objekt Modus → Array der zugeklappten Schlüssel.
2. `WorkItemGroupCollapseService.SaveMenuStateAsync`/`SaveDashboardStateAsync` öffnet einen eigenen DI-Scope, holt den `AppSettingService` und schreibt `SetSettingAsync(key, json)`; Fehler gehen in `SafeFireAndForget`-Logging, nicht in die UI.
3. `LoadMenuStateAsync`/`LoadDashboardStateAsync` liest den Sammelwert tolerant: fehlender Eintrag oder ungültiges JSON → leerer Zustand (alles aufgeklappt); unbekannte Modus-Einträge werden beim Laden ignoriert.

Beteiligte Klassen/Komponenten: `WorkItemGroupCollapseService`, `AppSettingService` (`GetSettingAsync`/`SetSettingAsync`), `IServiceScopeFactory`, `AsyncTaskExtensions.SafeFireAndForget`.

## Neue Klassen

| Klasse | Typ | Zweck |
|--------|-----|-------|
| `WorkItemGroupCollapseState` | Datenmodellklasse (`src/Softwareschmiede.App/Services/` oder `ViewModels/`) | Hält die zugeklappten Gruppenschlüssel je `WorkItemListMode` (intern `Dictionary<WorkItemListMode, HashSet<string>>`); Methoden `IsCollapsed(mode, key)`, `SetCollapsed(mode, key, collapsed)` (liefert Änderungs-Flag), `Snapshot()` für die Serialisierung. |
| `WorkItemGroupCollapseService` | Klasse (Singleton, `src/Softwareschmiede.App/Services/`) | Persistiert `WorkItemGroupCollapseState` je Ansicht über `AppSettingService` in eigenen DI-Scopes: `LoadMenuStateAsync`, `LoadDashboardStateAsync`, `SaveMenuStateAsync`, `SaveDashboardStateAsync`; JSON-(De-)Serialisierung mit Tolerant-Parsing (Default leer). |
| `WorkItemGroupCollapseBinding` | Klasse (`src/Softwareschmiede.App/Services/`) | Ansichtsgebundener Zustandshalter nach `WorkItemListModeBinding`-Muster: `ForMenu(service, logger, dispatch?)`/`ForDashboard(service, logger)`-Fabriken, `IsCollapsed`, `SetCollapsed` (persistiert bei Änderung, feuert `Changed`), `LoadSavedStateAsync` (Race-Guard `_changed` vor/nach `await`, Dispatcher, ohne Write-Back). |

## Änderungen an bestehenden Klassen

### `ActiveTasksListControl` (`UserControl`, XAML + Code-Behind)

- **Neue Dependency Property:** `GroupCollapseState` (`WorkItemGroupCollapseBinding?`, Default `null`) — Callback `OnGroupCollapseStateChanged` abonniert/entfernt `binding.Changed` → `ApplyCollapseState()`. Gebunden in `MainWindow.xaml` und `DashboardView.xaml` an die jeweilige `WorkItemGroupCollapse`-Property des ViewModels.
- **XAML (`ItemsControl.GroupStyle`):** `GroupStyle.ContainerStyle` mit `AutomationProperties.Name="WorkItemsGroup:{0}"` bleibt unverändert erhalten. Neu: `GroupStyle.ContainerTemplate` — `ControlTemplate TargetType="GroupItem"` mit `Expander` (`AutomationProperties.Name="{Binding Name, StringFormat=WorkItemsGroupToggle:{0}}"`, `IsExpanded="True"`, `Loaded="OnGroupExpanderLoaded"`, `Expanded`/`Collapsed="OnGroupExpanderToggled"`); `Expander.Header` = horizontale Kopfzeile mit `TextBlock` `{Binding Name}` + `TextBlock` `{Binding ItemCount, StringFormat=({0})}` (bisheriges Styling des Kopf-`TextBlock` übernehmen); `Expander` Content = `ItemsPresenter`. Das bisherige `GroupStyle.HeaderTemplate` wird durch die inline-Kopfzeile ersetzt/entfernt (es wird ohne `ContentPresenter` im Template nicht mehr ausgewertet).
- **Neue Methoden:** `OnGroupExpanderLoaded` — initialisiert `IsExpanded` des realisierten `Expander` aus `GroupCollapseState`; `OnGroupExpanderToggled` — löst Gruppenschlüssel auf und ruft `SetCollapsed`; `ResolveGroupKey(CollectionViewGroup)` — wählt je nach `ListMode` das `*GroupKey`-Feld des ersten `ActiveWorkItemPanelItem` der Gruppe; `ApplyCollapseState()` — setzt `IsExpanded` aller realisierten Gruppen-`Expander` (via `ItemContainerGenerator.ContainerFromItem` + VisualTree-Suche).
- **Geänderte Methoden:** keine Signaturänderungen; `OnGroupCollapseStateChanged` (neuer DP-Callback) ergänzt die bestehenden Callbacks.

### `WorkItemListLayout` (statische Hilfsklasse)

- **Neue Konstanten:** `WithoutRepositoryKey = "repo:none"`, `NotExecutedKey = "ai:none"` (Fallback-Schlüssel; `Kind` nutzt den Enum-Namen, kein separates Sentinel nötig).
- **Neue Methoden:** `RepositoryGroupKey(Guid? gitRepositoryId)` → `repo:{guid:D}` oder `WithoutRepositoryKey`; `AiGroupKey(string? aiPluginPrefix)` → `ai:{prefix}` oder `NotExecutedKey`; `KindGroupKey(WorkItemKind kind)` → `kind:{enumName}` (inkl. `Unspecified`).
- **Geänderte Methoden:** `Configure`, `CreateGroupDescriptor`, `CreateSortDescriptors` bleiben unverändert (Gruppierung weiterhin auf den Anzeige-Properties).

### `ActiveWorkItemPanelItem` (ViewModel-Datenklasse)

- **Neue Eigenschaften:** `RepositoryGroupKey` (`string`, init), `AiGroupKey` (`string`, init), `KindGroupKey` (`string`, init) — stabile Persistenzschlüssel der drei Gruppenmodi.

### `MainWindowViewModel` (ViewModel)

- **Neue Member:** `_groupCollapseBinding` (`WorkItemGroupCollapseBinding`, `ForMenu(optionalServices?.WorkItemGroupCollapseService, logger, _dispatcherInvoke)`); Property `WorkItemGroupCollapse` (public, Bindungsquelle für `GroupCollapseState` am Control); Methode `LoadSavedWorkItemGroupCollapseAsync(ct)` — wird wie `LoadSavedWorkItemsListModeAsync` im Konstruktor per `SafeFireAndForget` angestoßen.
- **Geänderte Methoden:** `MapActiveWorkItemPanelItem` — befüllt zusätzlich `RepositoryGroupKey` (`WorkItemListLayout.RepositoryGroupKey(workItem.GitRepositoryId)`), `AiGroupKey` (`WorkItemListLayout.AiGroupKey(workItem.AiPluginPrefix)`), `KindGroupKey` (`WorkItemListLayout.KindGroupKey(workItem.Kind)`).

### `DashboardViewModel` (ViewModel)

- **Neue Member:** `_groupCollapseBinding` (`ForDashboard`); Property `WorkItemGroupCollapse`; `LoadSavedWorkItemGroupCollapseAsync` — angestoßen in `Initialize` (analog `LoadSavedWorkItemsListModeAsync`).
- **Geänderte Signatur:** Konstruktor erhält optionalen Parameter `WorkItemGroupCollapseService? workItemGroupCollapseService = null` (ans Ende, wie `workItemsListModeService`).

### `MainWindowOptionalServices` (Record)

- **Neuer Parameter:** `WorkItemGroupCollapseService? WorkItemGroupCollapseService = null` — Einhängepunkt des Persistenzdienstes für `MainWindowViewModel` (Fabrik in `App.xaml.cs` um `sp.GetService<WorkItemGroupCollapseService>()` erweitern).

### `AppSettingService` (Scoped-Service)

- **Neue Konstanten:** `ActiveWorkItemsGroupCollapseKey = "aktiveaufgaben.gruppen.zugeklappt"`, `ActiveWorkItemsGroupCollapseDashboardKey = "aktiveaufgaben.gruppen.zugeklappt.dashboard"` (Konvention `aktiveaufgaben.*`, `.dashboard`-Suffix wie bei den Modus-Schlüsseln).

### `App` (`App.xaml.cs`, DI-Registrierung)

- **Neue Registrierung:** `services.AddSingleton<WorkItemGroupCollapseService>()` (neben `WorkItemListModeService`, Zeile ~344).
- **Geänderte Fabrik:** `MainWindowOptionalServices`-Fabrik (Zeilen ~374–382) um `WorkItemGroupCollapseService = sp.GetService<WorkItemGroupCollapseService>()` erweitern.

### `MainWindow.xaml` / `DashboardView.xaml` (Views)

- **Geänderte Bindungen:** `ActiveTasksListControl` erhält `GroupCollapseState="{Binding WorkItemGroupCollapse}"` (Seitenleiste Zeilen ~171–174 bzw. Dashboard Zeilen ~103–106).

## Datenbankmigrationen

Keine. Persistiert wird ausschließlich in der bestehenden `AppSettings`-Tabelle (Key-Value über `AppSettingService`); neue Schlüssel entstehen zur Laufzeit per Upsert.

## Validierungsregeln

| Feld / Objekt | Regel | Fehlerfall |
|---------------|-------|------------|
| Persistenzwert `aktiveaufgaben.gruppen.zugeklappt[.dashboard]` | Tolerant-Parsing: fehlender Wert, leerer String, ungültiges JSON, unbekannte Modus-Namen oder nicht-string-Array-Elemente → jeweils als leerer Zustand (alle Gruppen aufgeklappt) bzw. Eintrag ignoriert behandelt. | Ungültiger Altbestand darf nie zu Exception oder leerer Liste führen — Default ist immer „aufgeklappt". |
| Gruppenschlüssel-Auflösung | `CollectionViewGroup` ohne Elemente oder ohne auflösbares `*GroupKey` → Zustandszugriff wird übersprungen (kein Persistenzaufruf). | Leere/transiente Gruppe beim Umbau der View löst keinen Fehler aus. |
| `GroupCollapseState` = `null` (Control ohne injizierte Bindung) | Zustandsabfragen liefern „aufgeklappt"; Toggle-Events werden ignoriert. | Control bleibt in Design-Time-/Testkontexten ohne Service funktionsfähig. |

## Konfigurationsänderungen

| Eintrag | Typ | Standardwert | Zweck |
|---------|-----|--------------|-------|
| `aktiveaufgaben.gruppen.zugeklappt` (`AppSettingService.ActiveWorkItemsGroupCollapseKey`) | `AppSetting`-Schlüssel (String, JSON) | nicht vorhanden → alle Gruppen aufgeklappt | Zugeklappte Gruppenschlüssel je `WorkItemListMode` der Seitenleiste |
| `aktiveaufgaben.gruppen.zugeklappt.dashboard` (`AppSettingService.ActiveWorkItemsGroupCollapseDashboardKey`) | `AppSetting`-Schlüssel (String, JSON) | nicht vorhanden → alle Gruppen aufgeklappt | dto. für das Dashboard |

Keine `appsettings`-Einträge, kein Einstellungs-UI.

## Seiteneffekte und Risiken

- **`GroupStyle`-Umbau:** `GroupStyle.ContainerTemplate` ersetzt das Standard-Layout des `GroupItem` — der Kopf muss vollständig im Template nachgebaut werden (Name + ItemCount); das `HeaderTemplate` entfällt. Risiko: visuelle Regression des Kopfbereichs — abgefedert durch `CaptureEvidence`-Screenshots im E2E-Test und die bestehenden Gruppenheader-Assertions (`WaitForWorkItemsGroup`).
- **5-s-View-Neuaufbau:** Jeder `ReplaceAll`-Refresh zerstört `GroupItem`s — neue `Expander` starten kurz aufgeklappt und werden per `Loaded` korrigiert; theoretisch minimales Aufblitzen bei zugeklappten Gruppen. Akzeptabel (ein Frame), da die Alternative (Zustand an View-Instanzen) durch die instabilen Instanzen ohnehin scheitert.
- **Programmatisches `IsExpanded`-Setzen feuert `Collapsed`/`Expanded`:** Der Toggle-Handler wird auch bei `Loaded`-Korrektur und `ApplyCollapseState` aufgerufen — `SetCollapsed` muss effektive Änderungen erkennen und nur dann persistieren (kein Persistenz-Sturm beim Refresh).
- **UIA-Baum:** Der `Expander` wird automatisch von `GroupItem.OnApplyTemplate` erkannt und als `ExpandCollapse`-Provider exponiert; `GetChildrenCore` hängt ihn zusätzlich als Kind an — beide Anker (`WorkItemsGroup:{Name}` mit Pattern, `WorkItemsGroupToggle:{Name}` als Element) sind per FlaUI auffindbar. Kein Risiko für die bestehenden `WorkItemsGroup:*`-Assertionen.
- **Bestehender E2E-Sammeltest:** `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` wird erweitert — die bisherigen Assertions bleiben unverändert gültig (Gruppen sind default aufgeklappt), die Erweiterung muss am Ende alle Zustände wieder aufklappen, damit Folgeschritte unverändert laufen.
- **`MainWindowOptionalServices`-Record:** Neuer Parameter mit Default `null` — rückwärtskompatibel für alle Test-Konstruktionen.
- **Persistenzschlüssel-Robustheit:** `AiPluginPrefix` ändert sich bei Plugin-Wechsel der Aufgabe — gewollt: die Gruppe ist dann fachlich eine andere. `GitRepositoryId` überlebt Repository-Umbenennungen — gewollt.

## Umsetzungsreihenfolge

1. **`AppSettingService`-Schlüsselkonstanten**
   - Voraussetzungen: keine.
   - Beschreibung: `ActiveWorkItemsGroupCollapseKey`/`ActiveWorkItemsGroupCollapseDashboardKey` ergänzen.

2. **`WorkItemListLayout`-Gruppenschlüssel + `ActiveWorkItemPanelItem`-Felder + Mapping**
   - Voraussetzungen: keine (reine Ableitungslogik aus vorhandenen `WorkItem`-Feldern `GitRepositoryId`, `AiPluginPrefix`, `Kind`).
   - Beschreibung: `RepositoryGroupKey`/`AiGroupKey`/`KindGroupKey`-Ableitungsmethoden und Fallback-Konstanten in `WorkItemListLayout`; drei neue init-Properties auf `ActiveWorkItemPanelItem`; `MapActiveWorkItemPanelItem` befüllt sie.

3. **`WorkItemGroupCollapseState` + `WorkItemGroupCollapseService`**
   - Voraussetzungen: Schritt 1 (Schlüsselkonstanten).
   - Beschreibung: Zustandsklasse und Singleton-Persistenzdienst mit Scope-basiertem `AppSettingService`-Zugriff, JSON-Serialisierung und Tolerant-Parsing.

4. **`WorkItemGroupCollapseBinding`**
   - Voraussetzungen: Schritt 3.
   - Beschreibung: Bindeobjekt mit `ForMenu`/`ForDashboard`, `IsCollapsed`/`SetCollapsed`, `Changed`-Event, `LoadSavedStateAsync` (Race-Guard, Dispatcher, kein Write-Back).

5. **ViewModel-Verdrahtung**
   - Voraussetzungen: Schritte 3–4.
   - Beschreibung: `MainWindowOptionalServices`-Parameter, `MainWindowViewModel`/`DashboardViewModel` Binding-Erzeugung + `WorkItemGroupCollapse`-Property + Ladestart (Ctor bzw. `Initialize`), `App.xaml.cs`-Registrierung + Fabrik-Erweiterung.

6. **XAML/`GroupStyle`-Umbau + Code-Behind**
   - Voraussetzungen: Schritte 2 (Schlüsselfelder) und 5 (`GroupCollapseState`-Bindungsquelle).
   - Beschreibung: `ContainerTemplate` mit `Expander` + Kopfzeile (Name + `(n)`) + `ItemsPresenter`; DP `GroupCollapseState`; Handler `OnGroupExpanderLoaded`/`OnGroupExpanderToggled`; `ResolveGroupKey`; `ApplyCollapseState`; `GroupCollapseState`-Bindung in `MainWindow.xaml`/`DashboardView.xaml`.

7. **Unit-/Integrationstests**
   - Voraussetzungen: Schritte 2–6 (Logik muss existieren).
   - Beschreibung: `WorkItemGroupCollapseServiceTests` (ServiceIntegration), `WorkItemGroupCollapseBindingTests`, Mapping-Assertions in `MainWindowViewModelTests`; voller Build vor Testlauf; `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` bei `dotnet test`.

8. **Konsolidierter FlaUI-E2E-Test + E2E-Helfer**
   - Voraussetzungen: Schritt 6 (UIA-schaltbarer `Expander`), vorhandene Helfer `GetWorkItemsGroupsNames`/`WaitForWorkItemsGroup`/`GetWorkItemTitlesInGroupOrder`/`RestartAppPreservingDatabase`/`OpenTestDbContext`.
   - Beschreibung: `BaseWindowView.SetWorkItemsGroupCollapsed`/`GetWorkItemsGroupCollapseState` (+ Wrapper in `MenuView`/`DashboardView`); Erweiterung von `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` um den kompletten Zuklapp-Fluss inkl. DB-Asserts und Neustart-Nachweis; `CaptureEvidence`-Screenshots an den Zustandswechseln. Optional ein temporärer fokussierter Runner für die Iteration — anschließend entfernen, kanonisch bleibt der bestehende Sammellauf `General_RepositoryAndWorkItems_E2E`.

9. **Reale End-to-End-Abnahme inkl. Sichtprüfung**
   - Voraussetzungen: Schritte 6–8.
   - Beschreibung: Vollständiger Build, Lauf des konsolidierten E2E-Tests (`--filter "Category=OsInterface"`, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, synchron — nie im Hintergrund), anschließende Sichtprüfung der `CaptureEvidence`-Screenshots (Kopf mit Name+Zahl, zugeklappt nur Kopf, Chevron-Zustand) sowie die reguläre Testlane (`Category!=OsInterface`). Keine `Softwareschmiede.App.exe`-Prozesse beenden.

10. **Dokumentation `docs/help/aufgaben/`**
    - Voraussetzungen: Schritt 9 (verifiziertes Verhalten).
    - Beschreibung: `business-rules.md` („Anzeigemodus und Gruppierung": Auf-/Zuklapp-Verhalten, Default, Persistenzdimensionen, Zähleranzeige, Umgang verwaister Zustände), `beschreibung.md`, `ablauf-technisch.md` (Zustandsmodell, Re-Apply-Punkte, UIA-Anker), `datenmodell.md` (neue `AppSetting`-Schlüssel + JSON-Format).

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `SaveAndLoad_MenuState_RoundtripOverDisconnectedScopes` | `WorkItemGroupCollapseServiceTests` (`src/Softwareschmiede.Tests/ServiceIntegration/`, Factory-Muster `WorkItemsListsModeServiceTestFactory`) | Schreiben + Lesen des Menü-Zustands über getrennte DI-Scopes (Neustart-Semantik). |
| `SaveAndLoad_DashboardState_RoundtripOverDisconnectedScopes` | dto. | dto. für den Dashboard-Schlüssel. |
| `Load_State_ReturnsEmpty_WhenMissing` / `…_WhenInvalidJson` | dto. | Fehlender/ungültiger Wert → leerer Zustand (alles aufgeklappt). |
| `KeyIndependent_MenuAndDashboardInfluenceSelfNot` | dto. | Schlüsseltrennung der beiden Ansichten. |
| `Load_State_KeepsModesIndependent` | dto. | Zugeklappte Gruppen des Modus `Repository` beeinflussen `Ai`/`Kind` nicht. |
| `IsCollapsed_ShouldDefaultToFalse_ForAnyKey` | `WorkItemGroupCollapseBindingTests` (`src/Softwareschmiede.Tests/App/`) | Default aufgeklappt ohne gespeicherten Zustand. |
| `SetCollapsed_ShouldPersistAndRaiseChanged_OnEffectiveChange` / `…_ShouldNotPersist_OnNoChange` | dto. | Persistenz nur bei effektiver Änderung; `Changed`-Event; kein Write beim `Loaded`-Reapply. |
| `LoadSavedState_ShouldRestore_WithoutWriteBack` / `…_ShouldNotOverwrite_UserChange` | dto. | Wiederherstellung ohne Persistenzaufruf; Race-Guard `_changed`. |
| `RefreshActiveWorkItemsAsync_ShouldMapGroupKeys` | `MainWindowViewModelTests` (Erweiterung) | `RepositoryGroupKey` aus `GitRepositoryId`/`repo:none`, `AiGroupKey` aus `AiPluginPrefix`/`ai:none`, `KindGroupKey` aus `WorkItemKind`. |
| `WorkItemListLayout_GroupKeyDerivations` (Theory) | `WorkItemsListsViewTests` (Erweiterung) | Ableitungstabellen inkl. Fallback-Sentinels. |

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (`src/Softwareschmiede.Tests/E2E/E2E_WorkItemsListModes.cs`) | Wird um den Zuklapp-Fluss erweitert (siehe unten); bestehende Assertions bleiben unverändert (Default aufgeklappt). |

Keine weiteren bestehenden Tests betroffen — die Änderungen sind additiv (neue Properties mit Defaults, neuer Record-Parameter mit `null`-Default).

### E2E-Tests (primärer Funktionsnachweis)

| Priorität | Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium | Warum E2E nötig ist |
|-----------|----------|------------------------|-------------------------------|-------------------|
| Pflicht | Zuklappen in der Seitenleiste (Modus `Repository`): Gruppe `Ohne Repository` per `ExpandCollapsePattern.Collapse()` auf `WorkItemsGroup:Ohne Repository` → Gruppenkopf bleibt (`GetWorkItemsGroupsNames` enthält den Namen), Kacheln der Gruppe verschwinden (`GetWorkItemTitlesInGroupOrder` → leer / `WaitUntilGone` für deren `WorkItemNavigate:*`), `modi-repo`-Gruppe bleibt aufgeklappt; `ExpandCollapseState == Collapsed`; `CaptureEvidence` zugeklappt. | `End2EndTest.WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (Erweiterung, `E2E_WorkItemsListModes.cs`) | Zuklappen verbirgt Kacheln, Kopf bleibt sichtbar | Benutzerfluss nur per UI erreichbar; UIA-Anker muss real funktionieren. |
| Pflicht | Zustand über Moduswechsel + View-Neuaufbau: Modus `AI` → `Repository` zurück → `Ohne Repository` weiterhin zugeklappt; zusätzlich ein `RefreshActiveWorkItemsAsync`-Zyklus (Timer bzw. erzwungen) → Zustand bleibt. | dto. | Persistenz je Modus; Re-Apply bei `CreateView`-Neuaufbau | View-Neuaufbau ist der Kern-Risikopunkt (instabile `GroupItem`s). |
| Pflicht | Ansichtstrennung Dashboard: Im Dashboard (Modus `Repository`) Gruppe `modi-repo` zuklappen → nur Dashboard betroffen; DB-Assert beider `AppSetting`-Schlüssel (`aktiveaufgaben.gruppen.zugeklappt` enthält `repo:none` unter `Repository`; `…dashboard` enthält `repo:{GitRepositoryId}`). | dto. | Getrennte Persistenz Seitenleiste/Dashboard; stabile Schlüssel im Wert | Nachweis der Schlüsseltrennung + Serialisierungsformat nur über DB-Zugriff nachweisbar. |
| Pflicht | Wiederherstellung nach App-Neustart: `RestartAppPreservingDatabase` → `Ohne Repository` in der Seitenleiste und `modi-repo` im Dashboard weiterhin zugeklappt (`ExpandCollapseState`), andere Gruppen aufgeklappt. | dto. | Persistenz überlebt Neustart | Nur im realen App-Lifecycle prüfbar. |
| Pflicht | Wiederaufklappen: Beide Gruppen expandieren → Kacheln zurück; persistierte Werte aktualisiert (leere Arrays) — Zustand am Szenarioende sauber für Folgeschritte. | dto. | Aufklappen als Umkehrung; kein verklebter Zustand | Vollständiger Fluss zu → auf. |

Eingebettet in den **bestehenden** konsolidierten Lauf `General_RepositoryAndWorkItems_E2E` (keine neue Testmethode, kein zusätzlicher App-Start — Projektkonvention: minimale FlaUI-Methodenanzahl bei voller Abdeckung). Die nötigen Daten (zwei Repository-Gruppen, Mehrgruppen-Setup, Neustart) existieren dort bereits. Neue Helfer: `BaseWindowView.SetWorkItemsGroupCollapsed(listsAutomationId, name, collapsed)` (Find `WorkItemsGroup:{name}` → `Patterns.ExpandCollapse.Pattern.Expand()/Collapse()` → auf `ExpandCollapseState` pollen) und `GetWorkItemsGroupCollapseState(...)`; Wrapper in `MenuView`/`DashboardView` (Listen-AutomationId gekapselt).

Welche bestehenden E2E-Tests müssen angepasst werden?

Keine — außer der oben beschriebenen Erweiterung desselben Szenarios bleiben alle E2E-Tests unverändert (Default-Verhalten aufgeklappt entspricht dem bisherigen Zustand).

## Akzeptanzszenarien

| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
|---|----------|----------|------------------|----------|-------------------|----------|
| 1 | Happy Path: Gruppe zuklappen, Zustand überlebt Moduswechsel, Refresh und Neustart | Nutzerklick auf den `Expander`-Kopf der Gruppe `Ohne Repository` in der Seitenleiste (Modus `Repository`) | App läuft, Modus `Repository`, keinerlei `aktiveaufgaben.gruppen.zugeklappt*`-Einträge in der DB (Erstnutzung) | Klick auf Kopf → `OnGroupExpanderToggled` → `SetCollapsed` → JSON-Schreiben; Moduswechsel `AI` → zurück `Repository`; 5-s-Refresh-Zyklus; App-Neustart | Kacheln der Gruppe verborgen, Kopf „Ohne Repository (24)" sichtbar; Zustand nach Rückkehr, Refresh und Neustart unverändert zugeklappt; Dashboard unberührt | Konsolidierter E2E-Test + `CaptureEvidence`-Screenshot + Sichtprüfung |
| 2 | Erstnutzung ohne Persistenzobjekte | App-Start ohne jede `gruppen.zugeklappt`-Einträge | Kein `AppSetting`-Eintrag vorhanden; `GroupCollapseState` geladen als leer | Start → `LoadSavedStateAsync` (leer) → `ApplyCollapseState` no-op | Alle Gruppen aufgeklappt (bisheriges Verhalten); kein `AppSetting`-Schreibzugriff beim Start | E2E (implizit durch Szenario-Setup) + `LoadSavedState_ShouldRestore_WithoutWriteBack` |
| 3 | Ansichtstrennung: Dashboard-Kollaps berührt Seitenleiste nicht | Nutzer klappt `modi-repo` im Dashboard zu | Seitenleiste hat `Ohne Repository` zugeklappt, Dashboard noch unverändert | Dashboard-Klick → `…dashboard`-Schlüssel geschrieben | Dashboard-Kacheln der Gruppe verborgen; Seitenleiste zeigt `modi-repo` weiterhin aufgeklappt; zwei getrennte `AppSetting`-Einträge | E2E + `KeyIndependent_MenuAndDashboardInfluenceSelfNot` |
| 4 | Fehlendes Objekt: Gruppe verschwindet und kehrt zurück | Letzte Aufgabe einer zugeklappten Gruppe wird erledigt/verschwindet; später kommt eine neue Aufgabe derselben Gruppe dazu | Gruppe zugeklappt persistiert, Gruppe temporär nicht in der Liste | Refresh entfernt Gruppe (kein `GroupItem` — kein Zustandszugriff); späterer Refresh mit neuer Aufgabe → `OnGroupExpanderLoaded` findet persistierten Schlüssel | Wiederkehrende Gruppe ist sofort wieder zugeklappt (Nutzerintention bleibt); Schlüssel wurde nie bereinigt | Unit-/Binding-Test (Zustand bleibt unabhängig vom Vorhandensein der Gruppe); manuelle Verifikation optional |
| 5 | Ungültiger Persistenzbestand | Manuell korrumpierter `aktiveaufgaben.gruppen.zugeklappt`-Wert in der DB | `AppSetting` enthält Nicht-JSON | `LoadSavedStateAsync` → Tolerant-Parsing → leerer Zustand | Alle Gruppen aufgeklappt, kein Fehler, kein Write-Back | `Load_State_ReturnsEmpty_WhenInvalidJson` |

## Offene Punkte

Keine. Alle offenen Fragen der Anforderung wurden entschieden (siehe Scope-Klärung und Designentscheidungen): Persistenzschlüssel = stabile Schlüssel; verwaiste Zustände = mitführen; Elementanzahl = im Kopf anzeigen; Dashboard = beide Ansichten, getrennt persistiert; UIA = `Expander` im `ContainerTemplate` mit `ExpandCollapse`-Delegation durch `GroupItemAutomationPeer` (WPF-eingebaut, quellcodeverifiziert); 20er-Prämisse = obsolet; Format = JSON-Sammelwert je Ansicht; eingeklappte Seitenleiste = keine Sonderbehandlung.
