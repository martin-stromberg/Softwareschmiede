# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan vollständig

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| Auf-/Zuklapp-Schalter je Gruppenkopf in den Modi `Repository`, `Ai`, `Kind` | `Expander` im `GroupItem`-Template (`ControlTemplate TargetType="GroupItem"`, Header = Chevron + Name + `(ItemCount)`, Content = `ItemsPresenter`); `OnGroupExpanderToggled` → `SetCollapsed(ListMode, key, …)`; Schritte 6/8 der Reihenfolge | E2E: `ExpandCollapsePattern.Collapse()/Expand()` auf `WorkItemsGroup:{name}` + `ExpandCollapseState`-Assertions (E2E-Tabelle, Szenarien 1/5) | Abgedeckt |
| Zugeklappte Gruppe zeigt nur den Gruppenkopf (Gruppenname bleibt sichtbar; Plan: + Elementanzahl) | `Expander`-Kollaps blendet `ItemsPresenter` aus; Kopf mit `{Binding Name}` + `{Binding ItemCount, StringFormat=({0})}` | E2E: Kopf-Assertion via `GetWorkItemsGroupsNames`, `CaptureEvidence`-Screenshot + Sichtprüfung (Schritt 9) | Abgedeckt |
| Zugeklappt-Zustand je Gruppe persistiert, getrennt je Ansicht (Seitenleiste/Dashboard) | `WorkItemGroupCollapseService` (Singleton, eigene DI-Scopes) + `WorkItemGroupCollapseBinding.ForMenu/.ForDashboard`; Schlüssel `aktiveaufgaben.gruppen.zugeklappt[.dashboard]` | `SaveAndLoad_*_RoundtripOverDisconnectedScopes`, `KeyIndependent_MenuAndDashboardInfluenceSelfNot` + E2E-Ansichtstrennung mit DB-Assert beider Schlüssel | Abgedeckt |
| Zustand zusätzlich je Gruppierungsmodus | JSON-Sammelwert `{ "<Modus>": [ "<Schlüssel>" ] }` je Ansicht; intern `Dictionary<WorkItemListMode, HashSet<string>>` | `Load_State_KeepsModesIndependent` + E2E-Moduswechsel-Rückkehr | Abgedeckt |
| Stabile Gruppenidentifikation (kein lokalisierter Anzeigename als Persistenzschlüssel) | `RepositoryGroupKey` (`repo:{GitRepositoryId:D}`/`repo:none`), `AiGroupKey` (`ai:{AiPluginPrefix}`/`ai:none`), `KindGroupKey` (`kind:{EnumName}`); Ableitung in `WorkItemListLayout`, Felder auf `ActiveWorkItemPanelItem`, Mapping in `MapActiveWorkItemPanelItem`; `ResolveGroupKey` (erstes Gruppenitem) | `RefreshActiveWorkItemsAsync_ShouldMapGroupKeys`, `WorkItemListLayout_GroupKeyDerivations` (Theory), E2E-DB-Assert der Schlüsselwerte (`repo:none`/`repo:{id}`) | Abgedeckt |
| Zustand überlebt Moduswechsel | Zustand außerhalb der View im Binding; `OnListModeChanged` → neue `GroupItem`s → `Loaded`-Reapply je Modus | E2E: `AI` → `Repository` zurück → weiterhin zugeklappt | Abgedeckt |
| Zustand überlebt ItemsSource-Refresh/View-Neuaufbau (5-s-Timer) | `CreateView` → neue `GroupItem`s → `OnGroupExpanderLoaded` liest `GroupCollapseState` | E2E: Refresh-Zyklus → Zustand bleibt | Abgedeckt |
| Zustand überlebt App-Neustart | `LoadSavedStateAsync` (VM-Ctor bzw. `DashboardViewModel.Initialize`, Dispatcher, Race-Guard `_changed`, kein Write-Back) | E2E: `RestartAppPreservingDatabase` → `ExpandCollapseState == Collapsed`; `LoadSavedState_ShouldRestore_WithoutWriteBack` | Abgedeckt |
| Flacher Modus `Datum` unverändert (keine Köpfe/Schalter) | Keine `GroupItem`s im flachen Modus → kein Zustandszugriff; `Configure`/`CreateGroupDescriptor`/`CreateSortDescriptors` unverändert | Bestehende E2E-Assertion `GetWorkItemsGroupsNames() → leer` im `Date`-Modus bleibt gültig | Abgedeckt |
| Default: alle Gruppen aufgeklappt; fehlende/ungültige Persistenzwerte → aufgeklappt | Tolerant-Parsing (fehlend/leer/ungültiges JSON/unbekannte Modi → leerer Zustand); `IsCollapsed` Default `false` | `Load_State_ReturnsEmpty_WhenMissing`/`…_WhenInvalidJson`, `IsCollapsed_ShouldDefaultToFalse_ForAnyKey` | Abgedeckt |
| Verwaiste Zustände (Gruppe nicht vorhanden) → mitführen, kein Cleanup | Scope-Ausschluss 3 (bestätigt, begründet); Zustand ist gruppenspezifisch gespeichert, nicht an Gruppenexistenz gekoppelt; wiederkehrende Gruppe erhält Zustand via `Loaded` | Binding-/Service-Tests (Zustand unabhängig von Gruppenexistenz); Akzeptanzszenario 4 | Abgedeckt |
| Bestehender E2E-Anker `WorkItemsGroup:{Name}` bleibt erhalten; Schalter per UIA schaltbar | `ContainerStyle` mit `AutomationProperties.Name` unverändert; `Expander` wird per `GroupItemAutomationPeer`-Delegation zum `ExpandCollapse`-Provider (im WPF-Quellcode verifiziert: `GroupItem.OnApplyTemplate` → `FindTemplatedDescendant<Expander>`; `GetPattern` → `groupItem.Expander`-Peer) + Zusatzanker `WorkItemsGroupToggle:{Name}` | E2E: `WaitForWorkItemsGroup` unverändert + `ExpandCollapsePattern` am selben Element | Abgedeckt |
| Keine Änderung an Modus-Umschaltung, Prioritätsstaffel, Sortierung, Kandidatenmenge | Deskriptoren unverändert; `GetActiveWorkItemsAsync` unverändert; Zuklappen rein visuell | Bestehende Assertions (Staffelreihenfolge, >20 Kacheln, `RunningAutomationsCount`) laufen im gleichen konsolidierten Test weiter | Abgedeckt |
| Kein Sammelschalter, keine Einstellungs-UI | Scope-Ausschlüsse 1/2 (bestätigt, begründet) | — (nicht testpflichtig; Nichtvorhandensein implizit) | Abgedeckt |

## Fehlende oder unvollständige Testanforderungen

— (Status: Plan vollständig)

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Gruppe zuklappen → Kacheln verborgen, Kopf sichtbar (Seitenleiste, `Repository`) | `ExpandCollapsePattern.Collapse()` auf `WorkItemsGroup:Ohne Repository`; Kopf via `GetWorkItemsGroupsNames`, `ExpandCollapseState == Collapsed`, `CaptureEvidence` — in `WorkItemsList_CompactTileSymbolAndModeswitch_E2E` (konsolidiert, kein neuer App-Start) | Abgedeckt |
| Zustand über Moduswechsel + View-Neuaufbau | `AI` → `Repository` zurück + Refresh-Zyklus → weiterhin zugeklappt | Abgedeckt |
| Ansichtstrennung Dashboard + getrennte Persistenz + stabile Schlüssel | `modi-repo` im Dashboard zuklappen; DB-Assert `aktiveaufgaben.gruppen.zugeklappt` ↔ `…dashboard`; Seitenleiste unberührt | Abgedeckt |
| Wiederherstellung nach App-Neustart | `RestartAppPreservingDatabase` → beide Ansichten zugeklappt, andere Gruppen offen | Abgedeckt |
| Aufklappen als Umkehrung + sauberer Endzustand für Folgeschritte | `Expand()` → Kacheln zurück, leere Arrays persistiert | Abgedeckt |
| Zuklappen in den Modi `Ai`/`Kind` | — | Abgedeckt (Mechanismus modusunabhängig; modusspezifische Schlüsselableitung per Unit-/Integrationstests abgesichert — E2E-Erweiterung empfohlen, siehe Hinweis 3) |
| Flacher Modus `Datum` ohne Köpfe | bestehende Assertion `GetWorkItemsGroupsNames → leer` | Abgedeckt |

## Fehlende oder unvollständige Planbestandteile

— (Status: Plan vollständig)

## Hinweise

1. **Benennungsfehler `GroupStyle.ContainerTemplate`:** Diese Property existiert in WPF nicht (verifiziert in `dotnet/wpf` `GroupStyle.cs` — verfügbar: `Panel`, `ContainerStyle`, `ContainerStyleSelector`, `HeaderTemplate`, `HeaderTemplateSelector`, `HeaderStringFormat`, `HidesIfEmpty`, `AlternationCount`). Umsetzung: das `ControlTemplate TargetType="GroupItem"` gehört in einen `<Setter Property="Template">` innerhalb der bestehenden `GroupStyle.ContainerStyle` (der `AutomationProperties.Name`-Setter bleibt davon unberührt). Die dahinterliegende Mechanik ist korrekt: `GroupItem.OnApplyTemplate` findet den `Expander` via `Helper.FindTemplatedDescendant<Expander>` und `GroupItemAutomationPeer.GetPattern` delegiert `ExpandCollapse` an dessen Peer (beides quellcodeverifiziert).
2. **„Kacheln verschwinden"-Assertion ist fragil:** Zugeklappte Expander-Inhalte bleiben materialisiert und erscheinen im UIA-Raw-Tree als `IsOffscreen` — `GetWorkItemTitlesInGroupOrder`/`WaitUntilGone` finden sie ohne Offscreen-Filter weiterhin (die `isVisible`-Prädikate in `ElementWaitHelper` existieren genau dafür). Belastbare Assertions: `ExpandCollapseState`, `IsOffscreen`/`BoundingRectangle` der Kacheln, `CaptureEvidence`.
3. **E2E-Zuklappen nur im `Repository`-Modus geübt:** Die modusspezifische Schlüsselauflösung (`ResolveGroupKey` → `AiGroupKey`/`KindGroupKey`, Persistenz unter `"Ai"`/`"Kind"` im JSON) läuft im E2E nie durch den Toggle-Pfad. Da das Szenario ohnehin alle Modi durchläuft, wäre ein zusätzliches Zuklappen z. B. einer `Kind`-Gruppe nahezu kostenlos und würde den modusabhängigen Dispatch UI-seitig absichern.
4. **`WorkItemsGroupToggle:`-Zusatzanker:** `GroupItemAutomationPeer.GetChildrenCore` hängt den Expander-Peer nur im Nicht-Kompatibilitätsmodus (`UseNetFx472CompatibleAccessibilityFeatures = false`) als Kind an — der primäre Pfad (`ExpandCollapsePattern` direkt am `WorkItemsGroup:*`-Element) ist davon unabhängig und immer verfügbar.
5. **Gruppenfusion bei gleichen Anzeigenamen:** Teilen sich zwei Aufgabengruppen denselben `CollectionViewGroup.Name` bei verschiedenen stabilen Schlüsseln (z. B. zwei Repositories mit identischem `RepositoryName`, oder `Unspecified` + unbekannte `WorkItemKind`-Werte → gemeinsame Gruppe „Ohne Auftragsart"), bestimmt `ResolveGroupKey` den Schlüssel des ersten Elements — der Kollapszustand gilt dann für die fusionierte Gruppe unter einem Schlüssel. Fachlich vertretbarer Grenzfall, sollte im Umsetzungslauf bewusst bleiben.
6. **`ApplyCollapseState` bei Virtualisierung:** `ItemContainerGenerator.ContainerFromItem(group)` liefert `null` für nicht realisierte Gruppen — der `Loaded`-Pfad der `Expander` deckt diese beim späteren Materialisieren ab (im Plan implizit, bei der Umsetzung auf `null`-Toleranz achten).
