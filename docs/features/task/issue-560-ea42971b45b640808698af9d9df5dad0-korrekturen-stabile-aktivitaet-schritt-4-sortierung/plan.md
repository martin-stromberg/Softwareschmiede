# Umsetzungsplan: Stabile Aktivitätssortierung im Datums-Modus

## Scope-Klärung

### Scope-Ausschlüsse

- Keine Änderung der gruppierten Modi (Repository/KI/Kind) — Vorgehensentscheidung 3, Status: **bestätigt** (geprüfter Projektplan).
- Keine neue Aktivitätsquelle: `LastActivityUtc`-Pflege bleibt wie in Schritt 3 geliefert — Status: **bestätigt**.

## Offene Punkte

Keine.

## Umsetzungsschritte

1. **Sortdeskriptoren** (`WorkItemListLayout.CreateSortDescriptors`): Im flachen Datums-Modus Reihenfolge auf `SortTimestamp` desc → `Priority` asc → `Title` asc → `Id` asc umstellen; gruppierte Modi unverändert. XML-Kommentar präzisieren („Datum" = letzte fachliche Chat-Aktivität, enge Aktivitätsgrenze inkl. Konsolen-Ausnahme).
2. **Mapping** (`MainWindowViewModel`): `SortTimestamp = workItem.LastActivityUtc ?? workItem.CreatedAt`.
3. **Property-Doku** (`ActiveWorkItemPanelItem.SortTimestamp`): Aktivitätssemantik + Fallback + `LastCliStartUtc` nur noch Diagnosewert.
4. **Datenquelle** (`WorkItemService.GetActiveWorkItemsAsync`): `OrderByDescending(a => a.LastActivityUtc ?? a.CreatedAt)`; XML-Kommentar entsprechend.
5. **Tooltips** (`MainWindow.xaml`, `DashboardView.xaml`): „sortiert nach letzter fachlicher Chat-Aktivität (anwendungsvermittelte Prompt-Übergabe; direkte Konsoleneingaben zählen nicht)".
6. **Unit-Tests**:
   - `WorkItemsListsViewTests`: Datums-Modus-Assertion auf neue Deskriptorreihenfolge; flacher Ordnungstest zeigt Zeitstempel-Führung (Statuswechsel löst keine Umsortierung aus); neuer Tie-Break-Test (gleicher Zeitstempel → Priority → Title → Id) im selben Testmethoden-Rahmen.
   - `MainWindowViewModelTests.RefreshActiveWorkItemsAsync_ShouldMapSortTimestamp`: beide Zweige — Fallback auf `CreatedAt` trotz vorhandenem `LastCliStartUtc`, Mapping auf `LastActivityUtc` bei gesetzter Aktivität.
   - `WorkItemServiceTests` (Unit + SQLite-Integration): Sortierung nach `LastActivityUtc` desc mit `CreatedAt`-Fallback; CLI-Startzeitpunkte bewusst widersprüchlich gesetzt (Irrelevanz-Nachweis); Heartbeat-Stabilität.
7. **E2E** (`E2E_WorkItemsListModes`, konsolidiert, keine neue Testmethode): geseedete Sekunden-Zeitlinie mit bewusst prioritätsumgekehrten Aktivitätszeitstempeln; exakte sichtbare Ordnung; Statuswechsel Started↔Waiting + Prozessende + neuer `LastCliStartUtc` ohne Ordnungsänderung; simulierter neuer Prompt (`LastActivityUtc`) lässt die betroffene Aufgabe an die Spitze springen; Screenshots.
8. **Dokumentation**: `docs/help/` Aufgabenlisten-Seite, README, Release Notes.

## Risiken

- E2E-Refresh-Zyklus (5 s) erfordert Poll-Helper statt Einmalaufnahme — mit `WaitForFlatOrder` adressiert.
- SQLite-ms-Genauigkeit: Zeitlinie sekundenweit gespreizt.
