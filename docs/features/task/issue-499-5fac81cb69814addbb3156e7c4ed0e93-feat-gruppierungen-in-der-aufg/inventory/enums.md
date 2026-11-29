# Enums

## `WorkItemListMode`
Datei: `src/Softwareschmiede.App/ViewModels/WorkItemListMode.cs`

Anzeigemodus der aktiven Aufgabenliste (Seitenleiste und Dashboard). Persistiert wird der Enum-Name — mit Altbestands-Mapping in `WorkItemListModeService` (`Ai`↔`"Ki"`, `Date`↔`"Datum"`).

| Wert | Bedeutung |
|------|-----------|
| `Date` | Flache Liste, sortiert nach Prioritätsstaffel + letzter Ausführung (bisheriges Verhalten); **keine** Gruppierung (`CreateGroupDescriptor` → `null`). |
| `Repository` | Gruppiert nach `RepositoryGroupName` (Repository-Name, Fallback `Ohne Repository`). |
| `Ai` | Gruppiert nach `AiGroupName` (aufgelöster KI-Plugin-Name oder roher Prefix, Fallback `Nicht ausgeführt`). |
| `Kind` | Gruppiert nach `KindGroupName` (deutscher `WorkItemKind`-Anzeigename, Fallback `Ohne Auftragsart`). |

## `ActiveWorkItemPriority`
Datei: `src/Softwareschmiede.App/ViewModels/ActiveWorkItemPriority.cs`

Prioritätsstaffel der Kachelsortierung — die aufsteigende Enum-Reihenfolge ist die fachliche Staffel (gilt innerhalb jeder Gruppe bzw. führend im flachen Modus).

| Wert | Bedeutung |
|------|-----------|
| `Running = 0` | Aufgabe mit aktuell laufender CLI-Ausführung (`AiExecutionState.Running`). |
| `NeedsClarification = 1` | Aufgabe mit ungeklärten SCM-Ereignissen. |
| `Other = 2` | Übrige aktive Aufgaben (Default). |

## `WorkItemKind`
Datei: `src/Softwareschmiede/Domain/Enums/WorkItemKind.cs`

Fachliche Auftragsart — Gruppierungskriterium des Modus `Kind` (über `KindGroupName`/`KindSortOrder`) und Badge-Quelle. `KindSortOrder` nutzt den Enum-Wert direkt (`Unspecified` → `int.MaxValue`, sortiert ans Ende).

| Wert | Bedeutung | `KindGroupName` | `KindSymbol` |
|------|-----------|-----------------|--------------|
| `Unspecified = 0` | Nicht bestimmt — Fallback-Gruppe | „Ohne Auftragsart" | `null` (kein Badge) |
| `Manual = 1` | Manuell angelegte Aufgabe | „Manuell" | `✋` |
| `Instruction = 2` | Aus SCM-Trigger-Ereignis angelegt | „Anweisung" | `📣` |
| `PullRequest = 3` | Aus Pull-Request-Ereignis angelegt | „Pull Request" | `🔀` |
| `Alert = 4` | Aus SCM-Alert angelegt | „Alert" | `⚠` |
| `IssuePreparation = 5` | Automatische Issue-Aufbereitung | „Issue-Aufbereitung" | `🔍` |

**Hinweis zur Dokumentationsdiskrepanz:** `docs/help/aufgaben/business-rules.md` (Zeile 437) nennt die `KindSortOrder`-Reihenfolge `Manual`, `Instruction`, `PullRequest`, `Alert`, `IssuePreparation`; der tatsächliche Code sortiert nach dem Enum-Wert (`Manual=1` < `Instruction=2` < `PullRequest=3` < `Alert=4` < `IssuePreparation=5`) — deckt sich mit der dokumentierten Reihenfolge.
