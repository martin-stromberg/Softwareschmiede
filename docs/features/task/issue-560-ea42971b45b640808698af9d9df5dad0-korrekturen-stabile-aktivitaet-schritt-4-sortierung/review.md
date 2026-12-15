# Plan-Review: Stabile Aktivitätssortierung im Datums-Modus

**Status: Vollständig umgesetzt**

Hinweis: Review im selben Agentenlauf (keine Unteragenten-Infrastruktur verfügbar); die Prüfung erfolgte gegen die Plan-Schritte und den verbindlichen Projektplan-Abschnitt.

| Planelement | Umgesetzt | Nachweis |
|-------------|-----------|----------|
| 1. Sortdeskriptoren Datums-Modus: SortTimestamp desc → Priority asc → Title asc → Id asc | ja | `WorkItemListLayout.CreateSortDescriptors`, Default-Zweig; XML-Kommentar mit enger Aktivitätsgrenze |
| 2. Mapping `SortTimestamp = LastActivityUtc ?? CreatedAt` | ja | `MainWindowViewModel` Z. 545 |
| 3. Property-Doku `ActiveWorkItemPanelItem.SortTimestamp` | ja | inkl. Konsolen-Ausnahme, Prozessende-Stabilität, LastCliStartUtc-Diagnosehinweis |
| 4. Datenquelle `GetActiveWorkItemsAsync` auf `LastActivityUtc ?? CreatedAt` | ja | `WorkItemService` Z. 1244 + XML-Doku; zusätzlich veralteter „Sortierstabilität"-Kommentar zu LastCliStartUtc in `EnsureActiveRunAsync` korrigiert |
| 5. Tooltips MainWindow/Dashboard | ja | beide XAML-Tooltips beschreiben fachliche Chat-Aktivität inkl. Konsolen-Ausnahme |
| 6. Unit-Tests (Deskriptoren, Mapping beide Zweige, Datenquelle InMemory + SQLite, Tie-Break) | ja | alle genannten Testdateien angepasst, 170/170 + 1/1 grün |
| 7. Konsolidierter E2E ohne neue Einzelmethoden: sichtbare Ordnung, Statuswechsel-/Prozessende-Stabilität, Prompt-Sprung, Screenshots | ja | `E2E_WorkItemsListModes` erweitert (Screenshots 08/09 neu) |
| 8. Doku/README/Release Notes | ja | `docs/help/aufgaben/*`, `README.md`, `docs/RELEASE_NOTES.md` |

## Offene Aufgaben

Keine.
