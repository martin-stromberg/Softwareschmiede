# Enums

## `WorkItemKind`

Datei: `src/Softwareschmiede/Domain/Enums/WorkItemKind.cs`

Fachliche Auftragsart einer Aufgabe — steuert die Typ-Markierung (Badge) und die Art-Gruppierung.

| Wert | Bedeutung | `KindSymbol` | `KindGroupName`/`KindLabel` |
|------|-----------|--------------|------------------------------|
| `Unspecified = 0` | Nicht bestimmt — Bestandsdaten | `null` (kein Badge) | `"Ohne Auftragsart"` / `string.Empty` |
| `Manual = 1` | Manuell angelegt | `✋` | `"Manuell"` |
| `Instruction = 2` | Aus SCM-Trigger-Ereignis (auch Zieltyp der Issue-Aufbereitung) | `📣` | `"Anweisung"` |
| `PullRequest = 3` | Aus Pull-Request-Ereignis | `🔀` | `"Pull Request"` |
| `Alert = 4` | Aus SCM-Alert | `⚠` | `"Alert"` |
| `IssuePreparation = 5` | Automatische Issue-Aufbereitung | `🔍` | `"Issue-Aufbereitung"` |

Unbekannte Werte (z. B. `(WorkItemKind)999`) liefern `KindSymbol = null` → kein Badge (abgedeckt durch `WorkItemsListsViewTests.KindSymbol_ShouldReturnNull_ForUnspecifiedAndUndefined`).

## `WorkItemListMode`

Datei: `src/Softwareschmiede.App/ViewModels/WorkItemListMode.cs`

| Wert | Bedeutung |
|------|-----------|
| `Date` | Flache Liste, sortiert nach letzter Ausführung (Default) |
| `Repository` | Gruppiert nach Repository-Name |
| `Ai` | Gruppiert nach aktiver/zuletzt verwendeter KI |
| `Kind` | Gruppiert nach Auftragsart |

## `ActiveWorkItemPriority`

Datei: `src/Softwareschmiede.App/ViewModels/ActiveWorkItemPriority.cs` (Referenz, unverändert)

Sortierstaffel der Kacheln (`Running` → `NeedsClarification` → `Other`); relevant, weil `Priority` in allen `CreateSortDescriptors`-Varianten als Sortierkriterium dient — durch die Anforderung nicht berührt.
