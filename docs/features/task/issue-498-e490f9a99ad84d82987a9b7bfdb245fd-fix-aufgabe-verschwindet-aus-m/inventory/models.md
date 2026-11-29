# Datenmodell — Bestandsaufnahme

Betroffene Datenmodellklassen der Anforderung „Aktive-Aufgaben-Liste unbegrenzt mit Priorisierung".
Nur dokumentiert, was im Code existiert.

## `WorkItem`

Datei: `src/Softwareschmiede/Domain/Entities/WorkItem.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `Guid` | Primärschlüssel der Aufgabe (Zeile 11). |
| `ProjectId` | `Guid` | Fremdschlüssel zum Projekt (14). |
| `GitRepositoryId` | `Guid?` | Fremdschlüssel zum Git-Repository, optional (17). |
| `Title` | `string` | Anzeigetitel; Tie-Breaker der Listen-Sortierung (20). |
| `RequirementDescription` | `string?` | Aufgabenbeschreibung (23). |
| `Status` | `WorkItemStatus` | Lebenszyklusstatus; Filterkriterium der aktiven Menge (`Started`/`Waiting`) (26). |
| `ExecutionStatus` | `WorkItemExecutionStatus` | Persistierter Lebenszyklusstatus der KI-Ausführung; fließt in `AiExecutionStatusClassification.Classify` ein (29). |
| `BranchName` | `string?` | Branch der Aufgabe (32). |
| `LocalClonePath` | `string?` | Lokaler Klonpfad; entscheidet im `ScmEventOrchestrator` zwischen `StartProcessAndCliAsync` und `RestartCliAsync` (35). |
| `BaseBranchName` | `string?` | Basisbranch (38). |
| `AiPluginPrefix` | `string?` | Gespeicherter KI-Plugin-Prefix; Fallback der KI-Gruppierung (62). |
| `CreatedAt` | `DateTimeOffset` | Erstellungszeitpunkt; Fallback des `SortTimestamp` (65). |
| `CompletedAt` | `DateTimeOffset?` | Abschlusszeitpunkt (68). |
| `ActiveRunId` | `string?` | Aktive Lauf-ID; Eingabe von `WorkItemRunActivity.IsActive` (71). |
| `LastHeartbeatUtc` | `DateTimeOffset?` | Letzter Heartbeat der aktiven Ausführung (74). |
| `LastCliStartUtc` | `DateTimeOffset?` | Letzter echter CLI-Prozessstart; primärer Sortierschlüssel der aktiven Liste (77). |
| `RunStatus` | `WorkItemRunStatus?` | Persistierter Laufzeit-Substatus (`WaitingForInput`/`Running`) (86). |
| `RecoveryVersion` | `int` | Recovery-Zähler (89). |
| `SuggestedPrompt` / `SuggestedExecuteAfterUtc` | `string?` / `DateTimeOffset?` | Vorgeschlagener Prompt und Startzeitpunkt (92/95). |
| `PausedUntilUtc` | `DateTimeOffset?` | Pausenende; Eingabe der `Paused`-Klassifikation und `IsPaused`-Ableitung (103). |
| `ScmCompletionDetectedUtc` / `ScmCompletionReference` | `DateTimeOffset?` / `string?` | Erkannte SCM-Abschlussmeldung (111/115). |
| `Purpose` | `string?` | Routing-Kennzeichnung (z. B. Issue-Aufbereitung); getrennt von `Kind` (120). |
| `Kind` | `WorkItemKind` | Fachliche Auftragsart; Gruppierungs- und Badge-Quelle (126). |
| `Project` | `Project` | Navigation; wird von `GetActiveWorkItemsAsync` eager geladen (129). |
| `GitRepository` | `GitRepository?` | Navigation; wird eager geladen (132). |
| `IssueReference` | `IssueReference?` | Navigation (135). |
| `PullRequests` | `List<PullRequestReference>` | Navigation (141). |
| `LogEntries` / `DiffResults` / `Todos` | `List<…>` | Weitere Navigationen (144–150). |

## `ScmIncomingEvent`

Datei: `src/Softwareschmiede/Domain/Entities/ScmIncomingEvent.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Sequence` | `long` | Eingangsreihenfolge des Ereignisses (7). |
| `Id` | `Guid` | Ereignis-Id (10). |
| `EventKey` | `string` | Deduplikationsschlüssel (13). |
| `WorkItemId` | `Guid` | Zugeordnete Aufgabe — Schlüssel für eine etwaige Klärungsbedarf-Abfrage je Aufgabe (16). |
| `ObservationJson` | `string` | Serialisierte Beobachtung; via `ScmEventStore.Observation` lesbar (19). |
| `Status` | `string` | Statusliteral aus `ScmIncomingEventStatus` (kein Enum); Default `Aufgenommen` (22). |
| `Reason` | `string?` | Warte-/Klärungsgrund, UI-sichtbar (25). |
| `ReceivedUtc` | `long` | Eingangszeitpunkt (Unix-ms) (28). |
| `Attempts` | `int` | Versuchszähler (31). |
| `NextAttemptUtc` | `long?` | Nächster Versuch (Unix-ms); `long.MaxValue` = Hard-Stop (34). |
| `ErrorCode` | `string?` | Fehlercode (37). |
| `LeaseOwner` / `LeaseUntilUtc` | `string?` / `long?` | Aufgaben-Lease (40/43). |
| `DeliveryAttemptId` | `Guid?` | Id des laufenden/letzten Zustellversuchs (46). |
| `CliRunId` | `string?` | Run-Id des zustellenden Laufs; Referenz der Session-Korrelation im `ScmEventOrchestrator` (49). |
| `ExchangePath` | `string?` | Pfad des Antwortkanals (52). |
| `ExchangeRestrictedWriteSidsJson` | `string?` | Beschränkte Schreib-SIDs des Kanals (55). |
| `DeliveredUtc` | `long?` | Zustellzeitpunkt; Startpunkt des `AcceptanceTimeout` (58). |
| `AcceptedUtc` | `long?` | Annahmezeitpunkt; Startpunkt des `CompletionTimeout` (61). |
| `ReadyConfirmedRunId` | `string?` | Zuletzt bestätigte Run-Id (64). |
| `Purpose` | `string?` | Zweck-Kennzeichnung; `null` = reguläres externes Ereignis, intern z. B. `"IssueAufbereitung"` (67–69). |

## `ActiveWorkItemPanelItem`

Datei: `src/Softwareschmiede.App/ViewModels/ActiveWorkItemPanelItem.cs`

UI-Daten einer Aufgaben-Kachel; Basisklasse `ViewModelBase`. Alle sortier-/gruppierbaren Eigenschaften sind bisher `init`-Properties — es existiert **noch keine** Eigenschaft für „klärungsbedürftig" oder einen Prioritätsrang.

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `Guid` | Aufgaben-Id (12). |
| `Title` | `string` | Titel; Sortier-Tie-Breaker (15). |
| `RepositoryName` | `string` | Anzeigename des Repositorys (Fallback: Projektname) (18). |
| `ScmPluginName` / `ScmPluginSymbol` | `string?` | SCM-Plugin-Anzeige (21/24). |
| `AiPluginName` / `AiPluginSymbol` | `string?` | KI-Plugin-Anzeige (27/30). |
| `RepositoryGroupName` | `string` | Gruppenname im Repository-Modus (33). |
| `RepositoryGroupIsFallback` | `bool` | Fallback-Gruppe sortiert ans Ende (36). |
| `AiGroupName` | `string` | Gruppenname im KI-Modus (39). |
| `AiGroupIsFallback` | `bool` | Fallback-Gruppe sortiert ans Ende (42). |
| `Kind` | `WorkItemKind` | Auftragsart (45). |
| `KindGroupName` | `string` | Gruppenname im Auftragsart-Modus (48). |
| `KindSortOrder` | `int` | Sortierschlüssel; `Unspecified` → `int.MaxValue` (51). |
| `KindLabel` / `KindSymbol` | `string` / `string?` | Kachel-Badge der Auftragsart (54/57). |
| `SortTimestamp` | `DateTimeOffset` | `LastCliStartUtc ?? CreatedAt`; primäres Zeitkriterium aller Modi (60). |
| `RunStatus` | `WorkItemRunStatus?` | Persistierter Lauf-Substatus (63). |
| `LiveRunStatus` | `WorkItemRunStatus?` | Live-Substatus aus `IRunningAutomationStatusSource` (66). |
| `Status` | `WorkItemStatus` | Aufgabenstatus (69). |
| `ExecutionStatus` | `WorkItemExecutionStatus` | Persistierter Ausführungsstatus (72). |
| `ActiveRunId` | `string?` | Aktive Lauf-ID (75). |
| `LastHeartbeatUtc` | `DateTimeOffset?` | Letzter Heartbeat (78). |
| `LastCliStartUtc` | `DateTimeOffset?` | Letzter CLI-Start (81). |
| `PausedUntilUtc` | `DateTimeOffset?` | Pausenende (84). |
| `IsPaused` | `bool` | Abgeleitet: `PausedUntilUtc > UtcNow` (87). |
| `HasScheduledPrompt` | `bool` | Zeitgesteuerter Prompt in Wartestellung (90). |
| `OpenTodoCount` / `OpenTodoLabelText` | `int` / `string` | To-do-Badge (93/96). |
| `ShowOpenTodosCommand` | `ICommand?` | To-do-Dialog (99). |
| `IsActive` | `bool` (settable) | Ob die Aufgabe im Inhaltsbereich angezeigt wird; einziges `INotifyPropertyChanged`-fähiges Feld (102–106). |

## `AiExecutionStatusData`

Datei: `src/Softwareschmiede/Application/Services/AiExecutionStatusData.cs`

Record-Parameterbündel der `AiExecutionStatusClassification`.

| Parameter | Typ | Beschreibung / Zweck |
|-----------|-----|----------------------|
| `Status` | `WorkItemStatus` | Aufgabenstatus. |
| `ExecutionStatus` | `WorkItemExecutionStatus` | Persistierter Ausführungsstatus. |
| `ActiveRunId` | `string?` | Aktive Lauf-ID. |
| `LastHeartbeatUtc` | `DateTimeOffset?` | Letzter Heartbeat. |
| `RunStatus` | `WorkItemRunStatus?` | Persistierter Lauf-Substatus. |
| `LiveRunStatus` | `WorkItemRunStatus?` | Live-Substatus (`null` = kein gehandelter Prozess). |
| `HasScheduledPrompt` | `bool` | Prompt-Wartestellung. |
| `PausedUntilUtc` | `DateTimeOffset?` | Pausenende. |

Statische Fabrik `FromWorkItem(WorkItem, liveRunStatus, hasScheduledPrompt)` (Zeilen 33–45) mappt die Entität auf das Record — gemeinsame Fabrik aller Klassifikations-Aufrufstellen (`RunningAutomationsCount`, `StatusSnapshotProjector`, `CliUpdateSafetyService`-Kontext).

## `ScmEventQueueItem`

Datei: `src\Softwareschmiede.App\ViewModels\ScmEventQueueViewModel.cs` (Zeilen 379–411, `sealed record`)

Anzeigesnapshot eines SCM-Ereignisses in der Queue-Ansicht; Positionsparameter: `Id, TaskId, TaskTitle, Repository, Reference, Kind, Received, Status, StatusText, Body, Origin, Reason, CliRunId, AttemptId, IsBlocked, HasOpenActions`.

| Abgeleitete Eigenschaft | Typ | Beschreibung / Zweck |
|-------------------------|-----|----------------------|
| `IsProcessed` | `bool` | `Status == Verarbeitet` (384). |
| `IsFinal` | `bool` | `Verarbeitet` oder `Abgebrochen` (386). |
| `CanRetryProcessed` | `bool` | `IsProcessed && HasOpenActions` (389). |
| `CanCancel` | `bool` | `!IsFinal` (391). |
| `CanResend` | `bool` | `AttemptId is not null && Status is ZustellungUngewiss or VerarbeitungUngeklärt` — definiert implizit die Menge „manuell klärbar" (393). |
| `CanConfirmReady` | `bool` | `!IsBlocked && AttemptId is null && CliRunId is not null && ScmCliWaitReason.IsConfirmable(Reason)` (395). |
| `From(item, task, hasOpenActions)` | `ScmEventQueueItem` | Fabrik; `IsBlocked` = Aufgabe `null`/`Completed`/`Archived`/pausiert (397–410). |
