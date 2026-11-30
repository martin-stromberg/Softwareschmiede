# Datenmodell — SCM-Ereignis-Warteschlange

Betroffene Datenmodell- und Anzeigeklassen der Anforderung „SCM-Ereignis manuell in die Verarbeitung erzwingen" (Issue #471).

## `ScmIncomingEvent`
Datei: `src/Softwareschmiede/Domain/Entities/ScmIncomingEvent.cs`

Persistenter SCM-Ereignisdatensatz (Eingangsereignis der SCM-Inbox). `Status` ist ein `string` mit den Konstanten aus `ScmIncomingEventStatus`.

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Sequence` | `long` | Primärschlüssel (`ValueGeneratedOnAdd`); Eingangs- und Vorgänger-Reihenfolge (Vorgängerprüfung in `DispatchCoreAsync` vergleicht `Sequence`). |
| `Id` | `Guid` | Ereignis-ID (`Guid.NewGuid()`), eindeutiger Index. |
| `EventKey` | `string` | Dedup-Schlüssel des Ereignisses, eindeutiger Index. |
| `WorkItemId` | `Guid` | Zugehörige Aufgabe (Spalte `AufgabeId`). |
| `ObservationJson` | `string` | Serialisierte, unveränderliche `ScmEventObservation` (JsonOptions aus `ScmEventStore`). |
| `Status` | `string` | Statuskonstante aus `ScmIncomingEventStatus`, Default `Aufgenommen`. |
| `Reason` | `string?` | Benutzerlesbarer Warte-/Klärungsgrund. |
| `ReceivedUtc` | `long` | Empfangszeitpunkt (Unix-ms). |
| `Attempts` | `int` | Anzahl Zustellversuche; bestimmt `ScmEventStore.RetryAt`-Backoff. |
| `NextAttemptUtc` | `long?` | Frühester nächster Versuch (Unix-ms); `long.MaxValue` = Hard-Stop ohne automatische Wiederholung. |
| `ErrorCode` | `string?` | Letzter Fehlercode (z. B. `ScmProviderFailureKind`). |
| `LeaseOwner` | `string?` | Lease-Feld des Datensatzes (in den gelesenen Pfaden nicht verwendet; Aufgabenlease läuft über `ScmTaskLease`). |
| `LeaseUntilUtc` | `long?` | Siehe `LeaseOwner`. |
| `DeliveryAttemptId` | `Guid?` | ID des begonnenen Zustellversuchs; `null` = noch nie zugestellt (entscheidet über Reconcile- vs. Dispatch-Pfad). |
| `CliRunId` | `string?` | Run-ID der zustellenden CLI-Sitzung (`adapter.CliRunId`). |
| `ExchangePath` | `string?` | Verzeichnis des Antwortkanals des Versuchs. |
| `ExchangeRestrictedWriteSidsJson` | `string?` | Serialisierte SIDs der beschränkten Schreibidentitäten des Antwortkanals. |
| `DeliveredUtc` | `long?` | Zeitpunkt der Zustellung (Unix-ms). |
| `AcceptedUtc` | `long?` | Zeitpunkt der korrelierten Annahme (Unix-ms). |
| `ReadyConfirmedRunId` | `string?` | Persistierte Run-ID der manuellen Bereitschaftsbestätigung (`ConfirmReadyAsync` setzt sie zurück). |
| `Purpose` | `string?` | Zweck-Kennzeichnung; `null` = reguläres externes Ereignis, `"IssueAufbereitung"` = interner Aufbereitungsauftrag (Spalte `Zweck`, `MaxLength(100)`). |

EF-Konfiguration (`SoftwareschmiedeDbContext.OnModelCreating`, `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs:109-118` und `:758-762`): PK `Sequence`, Unique-Indizes auf `Id` und `EventKey`, zusammengesetzte Indizes `{WorkItemId, Sequence}` und `{Status, NextAttemptUtc}`; Spaltennamen `AufgabeId` für `WorkItemId`, `Zweck` für `Purpose`. Ein persistiertes Einmal-Flag (Anforderungsvariante b) würde eine neue EF-Migration erfordern (Migrations liegen unter `src/Softwareschmiede/Migrations/`).

## `ScmEventQueueItem`
Datei: `src/Softwareschmiede.App/ViewModels/ScmEventQueueViewModel.cs` (Zeilen 381–414)

Unveränderlicher Anzeigesnapshot (record) für die Ereignis-Queue.

| Member | Typ | Beschreibung / Zweck |
|--------|-----|----------------------|
| `Id`, `TaskId`, `TaskTitle`, `Repository`, `Reference`, `Kind`, `Received`, `Status`, `StatusText`, `Body`, `Origin`, `Reason`, `CliRunId`, `AttemptId`, `IsBlocked`, `HasOpenActions` | ctor-Parameter | Anzeige-/Identitätsdaten; `Kind` enthält `"Issue-Aufbereitung"` für `Purpose`-Ereignisse; `IsBlocked` = Aufgabe entfernt/beendet/archiviert/pausiert. |
| `IsProcessed` | `bool` | `Status == Verarbeitet`. |
| `IsFinal` | `bool` | `Status` ist `Verarbeitet` oder `Abgebrochen` (basis für `CanCancel`/`CanResend`-Art Prüfungen). |
| `CanRetryProcessed` | `bool` | `IsProcessed && HasOpenActions`. |
| `CanCancel` | `bool` | `!IsFinal`. |
| `CanResend` | `bool` | `AttemptId is not null && Status is ZustellungUngewiss or VerarbeitungUngeklärt`. |
| `CanConfirmReady` | `bool` | `!IsBlocked && AttemptId is null && CliRunId is not null && ScmCliWaitReason.IsConfirmable(Reason)`. |
| `From(item, task, hasOpenActions)` | `static` | Fabrik: baut den Snapshot aus `ScmIncomingEvent`, `WorkItem` (Grund-Überschreibung für entfernte/beendete/pausierte Aufgaben) und offenen Outbox-Aktionen. |

Es existiert **kein** `CanForce`-Flag und kein `ForceCommand` — beides ist laut Anforderung neu.

## `WorkItem` (relevante Eigenschaften)
Datei: `src/Softwareschmiede/Domain/Entities/WorkItem.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `GitRepositoryId` | `Guid?` | `null` → `UndeliverableReason` im Orchestrator. |
| `Status` | `WorkItemStatus` | `Completed`/`Archived` → `BlockReason` und `UndeliverableReason`; `New` → `SetStatusAsync(Started)` im Dispatch. |
| `ExecutionStatus` | `WorkItemExecutionStatus` | Lauf-Lebenszyklus; für `ScmDispatchPriority.PriorityClass` (Fortsetzungsklasse). |
| `PausedUntilUtc` | `DateTimeOffset?` | Aufgabenpause → `BlockReason` „Aufgabe pausiert; Start gesperrt.", Freigaberegel der Platzbelegung und Fortsetzungs-Priorisierung; wird von der Verzögerungsdirektive (`ScmEventStore.PauseForDelayAsync`) gesetzt. |
| `LocalClonePath`, `BaseBranchName`, `GitWorkspace` | `string?` / VO | Entscheidet `StartProcessAndCliAsync` (kein Clone) vs. `RestartCliAsync` (Clone vorhanden). |
| `AiPluginPrefix` | `string?` | In der Aufgabe hinterlegte CLI-Zuordnung; Auflösung über `PluginSelectionService`. |
| `Kind` | `WorkItemKind` | Aufgabenart; wird bei erfolgreicher Aufbereitungs-Zustellung auf `Instruction` gesetzt. |
| `IssueReference` | `IssueReference?` | Navigation; Aufbereitungspfad nutzt `IssueReference?.Title` für den Analyse-Prompt. |

## `ScmOutgoingAction`
Datei: `src/Softwareschmiede/Domain/Entities/ScmOutgoingAction.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `Guid` | Aktions-ID; hostgenerierte Aktionen deterministisch über `ScmEventStore.ActionId`. |
| `EventId` | `Guid` | Zugehöriges Ereignis (Index `{EventId, Status}`). |
| `AttemptId` | `Guid?` | Versuchsbindung; `"ai:"`-Aktionen versuchsgebunden, Hostaktionen (`receipt`, `waiting`, `attachments`) ohne AttemptId. |
| `Purpose` | `string` | Zweck (`"receipt"`, `"waiting"`, `"attachments"`, `"ai:" + actionId`). |
| `RequestJson` | `string` | Serialisierte `ScmResponseRequest`. |
| `Status` | `string` | `"Pending"`/`"Succeeded"`/`"Uncertain"` u. a.; `!= "Succeeded"` zählt als offen. |
| `RemoteId`, `Attempts`, `NextAttemptUtc`, `ErrorCode`, `Error` | div. | Remote-Ergebnis und Retry-Backoff der Outbox. |

## `ScmTaskLease`
Datei: `src/Softwareschmiede/Domain/Entities/ScmTaskLease.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `WorkItemId` | `Guid` | PK (Spalte `AufgabeId`) — instanzübergreifende Aufgabenlease. |
| `Owner` | `string` | Lease-Besitzer (pro Dispatch ein `Guid`-Token). |
| `ExpiresUtc` | `long` | Ablaufzeitpunkt; `ClaimTaskAsync` schreibt `now + 60 s`, `RenewLeaseAsync` verlängert alle 15 s. |

## `ScmObservationCheckpoint`
Datei: `src/Softwareschmiede/Domain/Entities/ScmObservationCheckpoint.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `SourceKey` | `string` | PK, Quellen-Checkpoint-Schlüssel. |
| `WatermarkUtc`, `Failures`, `NextAttemptUtc`, `ErrorCode`, `Diagnostic` | div. | Watermark, Backoff und Quellen-Diagnose; `RetryAsync` und `RetrySourcesCommand` setzen `NextAttemptUtc` zurück. |

## `CliExecutionOccupancy` / `CliStartSlotAdmission`
Datei: `src/Softwareschmiede/Application/Services/ScmEventExecutionLimitService.cs` (Zeilen 16–31)

| Member | Typ | Beschreibung / Zweck |
|--------|-----|----------------------|
| `CliExecutionOccupancy.Global` | `int` | Anzahl laufender, nicht freigegebener CLI-Ausführungen. |
| `CliExecutionOccupancy.ProPlugin` | `IReadOnlyDictionary<string,int>` | Belegung je KI-Plugin-Prefix; `ForPlugin(prefix)` liest case-insensitiv. |
| `CliStartSlotAdmission.WaitReason` | `string?` | Benutzerlesbarer Wartegrund bei erreichtem Limit; `null` = Platz frei. |
| `CliStartSlotAdmission.Reservation` | `IDisposable?` | Belegter Startplatz bis zur Handle-Registrierung (`using` um den CLI-Start). |

## `PluginSelectionResult`
Datei: `src/Softwareschmiede.App/Services/PluginSelectionResult.cs`

| Member | Typ | Beschreibung / Zweck |
|--------|-----|----------------------|
| `SelectedPluginPrefix` | `string?` | Gewähltes CLI-Plugin aus `ShowPluginSelectionDialogAsync`; `null` = Abbruch. |
| `SaveAsProjectDefault` | `bool` | Ob die Auswahl als Projekt-Standard gespeichert werden soll (`SaveProjectDefaultPluginPrefixAsync`). |

## `ScmEventOptions`
Datei: `src/Softwareschmiede/Application/Services/ScmEventOptions.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `PollInterval` | `TimeSpan` | Abstand der Remote-Abfragen (Default 60 s). |
| `AcceptanceTimeout` | `TimeSpan` | Frist für die korrelierte Annahme (Default 2 min), verwendet in `FlagCorrelationLossIfSessionProblem`. |
| `CompletionTimeout` | `TimeSpan` | Frist für den korrelierten Abschluss (Default 30 min). |
