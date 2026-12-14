# Anforderung: Stabile Aktivitätssortierung der Aufgabenliste im Datums-Modus

Quelle: Projektplan Issue #560, Schritt 4 (`docs/projects/task/issue-560-ea42971b45b640808698af9d9df5dad0-korrekturen-stabile-aktivitaet/project-plan.md`, Zeilen 211–231). Die Vorgehensentscheidungen/Scope-Ausschlüsse des geprüften Projektplans gelten als verbindlich bestätigt.

## Funktionale Anforderungen

1. Im flachen Datums-Modus der aktiven Aufgabenliste ist der Aktivitätszeitstempel erstes Sortierkriterium. Exakte Ordnung: `SortTimestamp` absteigend, `Priority` aufsteigend, `Title` aufsteigend, `Id` aufsteigend. Priorität wirkt nur innerhalb gleicher bzw. auf Persistenzgenauigkeit (1 ms) gleicher Zeitstempel.
2. `SortTimestamp` wird aus `LastActivityUtc` gebildet — `LastCliStartUtc` ist nicht mehr semantische Sortierquelle (bleibt technischer Diagnosewert). Dasselbe gilt für die Datenquelle `WorkItemService.GetActiveWorkItemsAsync`. Fallback: `LastActivityUtc ?? CreatedAt`, konsistent zum Migrations-Backfill.
3. Reine Statuswechsel läuft/wartet, Antwortausgaben und das Ende eines CLI-Prozesses verändern die zeitliche Position nicht. Zwei parallel arbeitende Aufgaben ändern ihre Reihenfolge nur bei neuem fachlichem Prompt. Bei gleichem Zeitstempel deterministisch stabil.
4. Gruppierte Modi (Repository/KI/Kind) bleiben unverändert.
5. XML-Kommentare, Hilfetexte und Tooltips (insbesondere `WorkItemListLayout.CreateSortDescriptors`, `ActiveWorkItemPanelItem.SortTimestamp`, `WorkItemService`) beschreiben „Datum" eindeutig als letzte fachliche Chat-Aktivität. Pflichtbestandteil: Als Aktivität zählen ausschließlich anwendungsvermittelte Prompt-Übergaben; direkte Tastatur-/Paste-Eingaben im Konsolen-Terminal zählen nicht.

## Akzeptanzkriterien

1. Im Datums-Modus ist der Aktivitätszeitstempel das erste Sortierkriterium; Priorität erst das zweite.
2. Kein Springen allein durch Statuswechsel „läuft"/„wartet auf Eingabe".
3. Nach CLI-Prozessende bleibt die zeitliche Position erhalten; kein Fallback-Sprung auf das Erstellungsdatum.
4. Reihenfolgenänderung parallel arbeitender Aufgaben nur bei neuem fachlichem Prompt — nicht durch Antwortausgaben.
5. Bei gleichem Aktivitätszeitstempel deterministisch stabil (`Priority` → `Title` → `Id`).

## Testarten (verbindlich aus dem Projektplan)

- Unit-Test der Sortdeskriptoren „Zeitstempel vor Priorität im Datums-Modus" (Anpassung `WorkItemsListsViewTests`; layoutbezogene Assertions in `MainWindowViewModelTests` anpassen).
- Unit-/Integrationstest der Datenquellen-Sortierung und des Mapping (`SortTimestamp` aus `LastActivityUtc`).
- Konsolidierter E2E in `E2E_WorkItemsListModes` für sichtbare Reihenfolge und Statuswechsel-Stabilität — keine neuen Einzeltestmethoden pro Teilaspekt.
- Screenshot-Nachweis der sichtbaren Reihenfolge.
