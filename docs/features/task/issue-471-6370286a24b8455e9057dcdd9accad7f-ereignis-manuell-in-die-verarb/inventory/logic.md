# Logik — SCM-Ereignis-Warteschlange und Dispatch-Pfad

Betroffene Logikklassen der Anforderung „SCM-Ereignis manuell in die Verarbeitung erzwingen" (Issue #471). Methodenliste auf die für die Anforderung relevante Oberfläche begrenzt; alle Namen im Original.

## `ScmEventOrchestrator`
Datei: `src/Softwareschmiede/Application/Services/ScmEventOrchestrator.cs` (1227 Zeilen, `sealed`, primary-constructor DI: `db`, `store`, `outbox`, `plugins`, `selection`, `development`, `tasks`, `cli`, `exchange`, `notifier`, `scopes`, `time`, `options`, `settings`, `pullRequestReferences`, `log`, `executionLimits`, `logger`, optional `startCheckTrigger`)

Statische Member: `DeliveryStabilityPeriod` = 10 s (Zeile 28), `AssigneePromptPrefix` (Zeile 33), `RemovedTaskUndeliverableReason` (Zeile 1128).

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `DispatchDueEventsAsync(ct)` | `public` | Batch-Dispatch aller fälligen, nicht finalen Ereignisse in `ScmDispatchPriority`-Reihenfolge; je Ereignis neuer Scope + `DispatchAsync`. Aufgerufen von `ScmEventMonitoringService.RunOnceAsync` und `ScmStartCheckService.RunOnceAsync`. |
| `DispatchAsync(eventId, explicitPluginPrefix, ct)` | `public` | Einstieg je Ereignis: lädt `WorkItemId`, ruft `DispatchCoreAsync` unter `ScmTaskCoordinator.Shared.RunAsync`. Wird auch vom Queue-Befehl „Status prüfen" genutzt. |
| `OpenFromQueueAsync(eventId, select, ct)` | `public` | „Öffnen"-Aktion: Lease + Sperre, lädt Ereignis, prüft `DeliveryAttemptId`/`UndeliverableReason`/`BlockReason`, aktiviert `New`-Aufgaben, ruft `select`-Callback (CLI-Auswahl der UI), setzt `NextAttemptUtc = null` und dispatcht mit explizitem Prefix. |
| `DispatchCoreAsync(eventId, taskId, explicitPluginPrefix, ct, existingOwner)` | `private` | Generischer Zustellpfad mit allen Gates (Details unten). |
| `ActivateForOpenAsync(eventId, ct)` | `public` | Aktiviert ausschließlich neue, unpausierte Aufgaben beim Öffnen. |
| `RetryAsync(eventId, ct)` | `public` | „Erneut prüfen": `MutateAndDispatchAsync` — setzt `NextAttemptUtc`/`ErrorCode` zurück, hebt `VerarbeitungUngeklärt`/`ZustellungUngewiss` ohne Versuch auf `Aufgenommen`, resettet Outbox- und Checkpoint-Backoff. **Umgeht keinen der Zulassungs-Gates** — alle Bedingungen gelten weiter. |
| `ConfirmReadyAsync(eventId, displayedRunId, ct)` | `public` | „Eingabebereitschaft bestätigen": bindet an die live angezeigte `CliRunId` via `session.ConfirmReady`, setzt `NextAttemptUtc`/`ReadyConfirmedRunId` zurück. |
| `ResendAsync(eventId, displayedAttemptId, ct)` → `Task<bool>` | `public` | „Neu senden": nur bei `DeliveryAttemptId == displayedAttemptId` und Status `ZustellungUngewiss`/`VerarbeitungUngeklärt`; setzt Versuchsfelder zurück auf `Aufgenommen`, `DeliveryAttemptId = null`. |
| `CancelAsync(eventId, ct)` → `Task<bool>` | `public` | Endgültiger Abbruch via `ExecuteUpdateAsync` (auch ohne Lease wirksam); stuft Verzögerungs-Pause der Aufgabe zurück; `notifier.Notify()` + `startCheckTrigger.RequestStartCheck()`. |
| `MutateAndDispatchAsync(eventId, mutation, ct)` | `private` | Gemeinsamer Rahmen von `RetryAsync`/`ConfirmReadyAsync`/`ResendAsync`: Aufgabensperre → `ClaimTaskAsync` → Mutation → `DispatchCoreAsync` → Lease-Freigabe + `Notify`. |
| `PromptBody(observation)` | `private static` | Auftragstext; stellt `AssigneePromptPrefix` bei Assign-Auslösern voran. |
| `ReconcileAttemptAsync(item, observation, responder, ct)` | `private` | Abgleich eines begonnenen Versuchs über den Exchange-Kanal (accepted/actions/complete, Attachments, Kollisionsschutz). |
| `DispatchPreparationAsync(item, explicitPluginPrefix, ct)` | `private` | Dedizierter Pfad für `Purpose == ScmIssuePreparationService.Purpose` („IssueAufbereitung"); gespiegelter Gate-Aufbau ohne Vorgängerprüfung und ohne Host-Kommentare, plus Aufbereitungs-Schalter-Prüfung. |
| `ReconcilePreparationAttemptAsync(...)` | `private` | Abgleich des Aufbereitungsversuchs (issueBodyUpdate/comment, Kommentar-Schalter, Abschlusskriterien). |
| `LogPreparationErrorAsync(item, reason, ct)` | `private` | Protokolleintrag „Issue-Aufbereitung fehlgeschlagen" (dedupliziert nach Reason). |
| `TryGetPendingStabilityDeadlineUtc(adapter, out nextAttemptUtc)` | `private` | Liefert `true` + nächsten Versuchszeitpunkt, solange `ReadySinceUtc` jünger als `DeliveryStabilityPeriod` ist. |
| `LinkReportedPullRequestAsync(...)` | `private` | Verknüpft im Abschluss gemeldete PRs mit der Aufgabe (dedupliziert). |
| `IsCancelledAsync(eventId, ct)` | `private` | Liest den persistierten Status getrennt vom getrackten Datensatz (Abbruch-Prüfpunkte). |
| `BlockReason(task)` | `private` | `"Aufgabe beendet/archiviert; Start gesperrt."` bei `Completed`/`Archived`, `"Aufgabe pausiert; Start gesperrt."` bei `PausedUntilUtc.IsCurrentlyPaused`. |
| `UndeliverableReason(task)` | `private static` | Strukturelle Unzustellbarkeit: beendet/archiviert oder `GitRepositoryId == null`. |
| `MarkUndeliverableAsync(item, reason, ct)` | `private` | Setzt Status `VerarbeitungUngeklärt`, `Reason`, `NextAttemptUtc = long.MaxValue` — ohne Remote-Kommentar. |
| `WaitAsync(item, reason, ct)` | `private` | Setzt Status `Wartend` + `Reason`. |
| `WaitWithCommentAsync(item, observation, responder, reason, ct)` | `private` | `WaitAsync` + Host-Outbox-Kommentar `waiting` (deterministische `ActionId`). |
| `EnsureHostActionAsync(item, purpose, request, ct)` | `private` | `outbox.EnsureAsync` mit `ScmActionIdCollisionException`-Abfang → `VerarbeitungUngeklärt`. |
| `RenewLeaseAsync(taskId, owner, cancellation)` | `private` | 15-s-Lease-Verlängerung über separaten Scope; bricht den laufenden Versuch ab, wenn die Lease verloren geht. |
| `FlagCorrelationLossIfSessionProblem(item, runId, now)` | `private` | Markiert `VerarbeitungUngeklärt` bei verlorener Sitzungskorrelation (fehlende/tote/fremde Sitzung, ggf. Timeout). |

### Gate-Reihenfolge in `DispatchCoreAsync` (generischer Pfad, Zeilen 133–396)
1. Abbruch-Check (`Abgebrochen` → return, Z. 146); Purpose-Routing → `DispatchPreparationAsync` (Z. 149–153).
2. Plugin-Auflösung (`IScmEventSource`/`IScmEventResponder` vorhanden, Z. 155–160).
3. Hostaktionen nachholen: `receipt`-Reaktion + alle nicht-`"ai:"`-Aktionen (Z. 162–174); `Verarbeitet` → return.
4. Terminal klärbare Stati ohne Versuch (`VerarbeitungUngeklärt`/`ZustellungUngewiss` ohne `DeliveryAttemptId`) → return (Z. 178–179).
5. `DeliveryAttemptId` vorhanden → `ReconcileAttemptAsync` (Kollisions-/IO-Abfang → `VerarbeitungUngeklärt`), return (Z. 180–196).
6. **`NextAttemptUtc`-Fälligkeit** inkl. `long.MaxValue`-Hard-Stop → return (Z. 199).
7. **Vorgängerprüfung**: früheres Ereignis derselben Aufgabe mit Status ∉ `ScmIncomingEventStatus.NonBlocking` → `WaitWithCommentAsync` (Z. 200–204).
8. Aufgabe laden; **fehlende Aufgabe** → `MarkUndeliverableAsync` (Z. 205–206); **`UndeliverableReason`** → `MarkUndeliverableAsync` (Z. 207); **`BlockReason`** (beendet/archiviert/pausiert) → `WaitWithCommentAsync` (Z. 208–209).
9. **Zustell-Validierungen**: `GetEventRepositoryAsync` + `RepositoryId`/`CanWrite`-Prüfung (Z. 212–216); `ScmEventValidationService.GetRejection`-Gegenprüfung inkl. `AlreadyReactedRejection` (Z. 219–232).
10. `New`-Aufgabe → `Started`; Sitzungsprüfung: abweichendes Plugin bei explizitem Prefix → Wartegrund „Inzwischen läuft eine andere CLI" (Z. 235–237); Terminal-Session ohne geprüften Startvertrag → Wartegrund (Z. 238–239).
11. Kein lebender Adapter → Plugin-Auflösung (`ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync` bzw. explizites Prefix; Wartegründe bei fehlender/kaputter Zuordnung, Z. 240–261); **`CheckAndReserveStartSlotAsync`** — Zulassungsgate mit Reservierung (Z. 268–286); CLI-Start via `StartProcessAndCliAsync`/`RestartCliAsync`.
12. Adapter lebt → `Reload` der Aufgabe, erneut `UndeliverableReason`/`BlockReason` (Z. 292–295), `New` → `Started` (Z. 296).
13. **Bereitschaftsblocken**: `WaitForInputReadyAsync` ≠ `Ready` → Wartegrund (TrustPrompt/IsBusy/Erkennung, Z. 300–314); `IsBusy` → Wartegrund (Z. 315); **Stabilisierungsfrist** `TryGetPendingStabilityDeadlineUtc` → `NextAttemptUtc`-Verschiebung + Wartegrund (Z. 318–324); **`CheckExchangeAccessAsync`** ≠ `Supported` → Wartegrund (Z. 325–327).
14. Zustellung: `exchange.PrepareAsync`, Lebendprüfung des Adapters, `IsCancelledAsync`, Status `ZustellungVorbereitet` + Versuchsfelder, `WritePromptAsync` mit Abbruchprüfpunkten → `Zugestellt` bzw. `ZustellungUngewiss` bei unbestätigtem Schreiben (Z. 328–366).
15. Fehlerbehandlung: `ScmProviderException` → Backoff (`RetryAt`) bzw. `long.MaxValue` bei Authentication/Permission (Z. 369–375); `InvalidOperationException`/`IOException`/`UnauthorizedAccessException` → `NextAttemptUtc = long.MaxValue` + `WaitWithCommentAsync` (Z. 376–381).
16. `finally`: Lease-Freigabe (wenn nicht `existingOwner`), `RequestStartCheck` bei End-/Klärungsstati, `notifier.Notify()` (Z. 383–395).

`DispatchPreparationAsync` (Z. 659–886) enthält dieselben Gates **ohne** Vorgängerprüfung und **zusätzlich** die Schalter `settings.GetScmIssuePreparationEnabledAsync` (Z. 703) und `task.GitRepository.IssuePreparationEnabled` (Z. 705) sowie `ReadIssueAsync`-Lebendprüfungen (Z. 712, 814); `WaitAsync` ohne Host-Kommentar.

## `ScmEventStore`
Datei: `src/Softwareschmiede/Application/Services/ScmEventStore.cs` (242 Zeilen, `sealed`, scoped)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `AcceptBatchAsync(workItemId, sourceKey, batch, unassigned, triggerKeyword, delayKeyword, unassignedRejection, ct)` | `public` | Atomare Inbox-Aufnahme inkl. Snapshot-/Checkpoint-Pflege, `ScmEventValidationService.GetRejection`, Verzögerungsdirektive (`ScmDelayDirective.Parse` → Status `Verzögert` + `PauseForDelayAsync`), `EnqueueDelayComment`; `startCheckTrigger.RequestStartCheck()` bei gesetzter Pause. |
| `EnqueueDelayComment(item, observation, body)` | `private` | Wartehinweis-Outbox-Aktion für verzögerte/verworfene Direktiven. |
| `PauseForDelayAsync(workItemId, untilUtc, ct)` | `private` | Setzt `WorkItem.PausedUntilUtc` (nie verkürzend) + SystemMessage-Protokolleintrag. |
| `ClaimTaskAsync(taskId, owner, ct)` | `public` | Atomares `INSERT ... ON CONFLICT DO UPDATE` auf `ScmTaskLeases` (60 s). |
| `RenewTaskAsync(taskId, owner, ct)` | `public` | `ExecuteUpdate` der eigenen Lease (+60 s). |
| `ReleaseTaskAsync(taskId, owner, ct)` | `public` | `ExecuteDelete` der eigenen Lease. |
| `GetWorkItemIdsNeedingClarificationAsync(workItemIds, ct)` | `public` | Aufgaben mit `NeedsManualClarification`-Status oder `Wartend` + `NextAttemptUtc == long.MaxValue`. |
| `Observation(item)`, `ActionId(eventId, purpose)`, `RetryAt(failures, now, retryAfter)`, `JsonOptions` | `public static` | Deserialisierung der Observation, deterministische Aktions-IDs (SHA-256), Backoff-Leiter (30 s → 120 s → 600 s → 1800 s + Jitter). |

## `ScmEventExecutionLimitService`
Datei: `src/Softwareschmiede/Application/Services/ScmEventExecutionLimitService.cs` (249 Zeilen, `sealed`, scoped; nutzt Singleton `ScmStartSlotReservationPool`)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `CheckAndReserveStartSlotAsync(pluginPrefix, ct)` → `CliStartSlotAdmission` | `public` | **Das in der Anforderung zu überstimmende Parallel-Limit-Gate**: atomare Limit-Prüfung + Platzbelegung unter `reservationPool.AdmissionGate`; liefert `WaitReason` oder `Reservation`. Aufrufstellen: `DispatchCoreAsync` Z. 268, `DispatchPreparationAsync` Z. 758. |
| `GetStartBlockReasonAsync(pluginPrefix, ct)` → `string?` | `public` | Reine Prüfung ohne Reservierung. |
| `GetStartBlockReason(pluginPrefix, globalLimit, pluginLimit, occupancy)` | `internal static` | Auswertung: globales Limit vor Plugin-Limit, benutzerlesbare Wartegründe. |
| `GetLimitsAsync(pluginPrefix, ct)` | `private` | Liest `GlobalLimitKey` (`"scm.execution.maxparallel"`) + `PluginLimitKey(prefix)` (`"plugins.maxparallel."`) über `AppSettingService`. |
| `EffectiveOccupancyAsync(ct)` | `private` | Handle-Belegung + aktive Reservierungen (verfallene werden entfernt). |
| `GetOccupancyAsync(ct)` | `private` | Zählt laufende Handles; Freigaberegeln: pausierte Aufgaben und lebende Promptsitzungen am `Ready`-Prompt ohne platzbedürftiges Ereignis (Status ∈ `ScmIncomingEventStatus.StartSlotFreeing`). |

Konstanten: `GlobalLimitKey`, `PluginLimitKeyPrefix`, `ReservationLifetime` = 5 min.

## `ScmStartSlotReservationPool`
Datei: `src/Softwareschmiede/Application/Services/ScmStartSlotReservationPool.cs` (DI-Singleton)

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `AdmissionGate` | `internal` | `SemaphoreSlim(1,1)` für atomare Check+Claim-Operationen. |
| `Reserve(pluginPrefix, validUntilUtcMs)` | `internal` | Legt eine `StartSlotReservation` an (prozessweit sichtbar). |
| `ActiveReservations(nowUtcMs)` | `internal` | Listet nicht verfallene Reservierungen. |
| `StartSlotReservation` (`Id`, `PluginPrefix`, `ValidUntilUtcMs`, `Dispose`) | `internal sealed` | `IDisposable`-Reservierung; `Dispose` gibt den Platz frei. |

## `ScmTaskCoordinator`
Datei: `src/Softwareschmiede/Application/Services/ScmTaskCoordinator.cs` (29 Zeilen)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Shared` | `public static` | Prozessweite Instanz (Semaphore je Aufgaben-ID + `AsyncLocal`-Reentranz). |
| `RunAsync<T>(taskId, operation, ct)` | `public` | Serialisiert Operationen je Aufgabe; verschachtelte Aufrufe derselben Aufgabe laufen reentrant (z. B. `MutateAndDispatchAsync` → `DispatchCoreAsync`, `adapter.CheckExchangeAccessAsync`, `WritePromptAsync`). |
| `RunAsync(taskId, operation, ct)` | `public` | Overload ohne Rückgabewert. |

## `ScmDispatchPriority`
Datei: `src/Softwareschmiede/Application/Services/ScmDispatchPriority.cs` (66 Zeilen, `static`)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `PriorityClass(item, task)` | `public static` | Klasse 1 Fortsetzung (pausiert/Lauf beendet, Aufgabe aktiv), 2 `Verzögert`, 3 übrige. |
| `OrderForDispatch(items, workItemStates)` | `public static` | Sortierung Klasse → Zielzeit (Klasse 2) → `Purpose`-Vortritt → `Sequence`. |
| `EventSelection`, `WorkItemState` | `public sealed record` | Auswahl-/Zustandsprojektionen für `DispatchDueEventsAsync`. |

## `ScmEventMonitoringService`
Datei: `src/Softwareschmiede/Application/Services/ScmEventMonitoringService.cs` (`PeriodicBackgroundService`)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `RunOnceAsync(ct)` | `public override` | Poll-Zyklus: **prüft `GetScmMonitoringEnabledAsync` — bei `false` sofortiger Abbruch** (Z. 50–54); danach Referenzauflösung, `AcceptBatchAsync` und `DispatchDueEventsAsync` (Z. 310). |

## `ScmEventExchangeService`
Datei: `src/Softwareschmiede/Application/Services/ScmEventExchangeService.cs` (`PeriodicBackgroundService`, 2-s-Intervall)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `RunOnceAsync(ct)` | `public override` | Kanalabgleich aller Ereignisse mit `DeliveryAttemptId` außerhalb finaler Stati via `DispatchAsync`; **respektiert denselben `scm.monitoring.enabled`-Schalter** (Z. 22). Kommentar: „Explizite Benutzeraktionen in der Ereignisübersicht bleiben davon unberührt." |

## `ScmStartCheckService` / `ScmStartCheckTrigger`
Datei: `src/Softwareschmiede/Application/Services/ScmStartCheckService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `ScmStartCheckTrigger.RequestStartCheck()` | `public` | Feuert `Requested` (non-blocking). Aufrufer u. a. `ScmEventOrchestrator` (Endstatus, `CancelAsync`), `ScmEventStore` (Pausen-Setzpfad). |
| `ScmStartCheckService.RunOnceAsync(ct)` | `public` | **Prüft `GetScmMonitoringEnabledAsync`** (Z. 105) und ruft `DispatchDueEventsAsync`. |
| `ExecuteAsync` | `protected override` | Signal-Sammelschleife (250 ms `DefaultCollectionPeriod`), Auslöser: `trigger.Requested` + sinkende `IRunningAutomationStatusSource.RunningCountChanged`. |

## `ScmEventValidationService`
Datei: `src/Softwareschmiede/Application/Services/ScmEventValidationService.cs` (`sealed`, rein statisch)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GetRejection(observation, triggerKeyword)` → `string?` | `public static` | **Zustell-Validierung (laut Anforderung NICHT überstimmbar)**: Trigger/Keyword, `AlreadyReactedRejection` (instanzübergreifende Duplikaterkennung), Owner-/Akteursidentität, eigene-Antwort-Marker; Assign-Auslöser über `GetAssignRejection` (Zuweisender-Kreis, leere Beschreibung). |
| `NormalizeTriggerKeyword(triggerKeyword)` | `public static` | Fallback auf `DefaultTriggerKeyword` (`"$Softwareschmiede"`). |

Konstanten: `DefaultTriggerKeyword`, `NoMentionRejection`, `AlreadyReactedRejection`, `AssignEmptyDescriptionRejection`, `AssignerUnknownRejection`, `AssignerNotAllowedRejection`.

## `ScmCliWaitReason`
Datei: `src/Softwareschmiede/Application/Services/ScmCliWaitReason.cs` (`static`)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `IsConfirmable(reason)` | `public static` | `true` für Wartegründe mit `ConfirmableMarker`-Suffix → steuert `CanConfirmReady`. |
| `Describe(recognition)` | `public static` | Ursachenehrlicher Grundtext je `ScmCliRecognitionState`. |

## `ScmPromptSessionAdapter` / `IScmPromptSessionAdapter`
Datei: `src/Softwareschmiede/Application/Services/ScmPromptSessionAdapter.cs` (`sealed`, 413 Zeilen)

Zusätzlich zum Interface-Vertrag (siehe [interfaces.md](interfaces.md)):

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `CheckExchangeAccessCoreAsync(exchangePath, sessionName, ct)` | `private` | Kanalprüfung: Lebendigkeit, unveränderte CLI-Konfiguration, Pfad-Sicherheit (`EnsureSafePath`), Erkennungszustand, **Dateitool-Kanalprobe** für echte CLIs (`PrepareAccessProbeAsync`/`ReadAccessProbeAsync`, max. 3 Sendungen, 60-s-Wiederholung). |
| `MarkInputStarted()` | `public` | Verwirft automatische/manuelle Bereitschaft bei jeder Eingabe (`Busy`). |
| `ConfirmReady(runId)` | `public` | Manuelle Ein-Eingabe-Bestätigung; `false` bei `Unknown`-Erkennung, `Busy` oder `TrustPrompt`. |
| `RecognizeStartup(text)` | `private` | Monotone CLI-/Versionserkennung über `ScmCliPromptProfile`. |

`CheckExchangeAccessAsync` und `WritePromptAsync` laufen beide unter `ScmTaskCoordinator.Shared` (Zeilen 171, 291).

## `PluginSelectionService`
Datei: `src/Softwareschmiede/Application/Services/PluginSelectionService.cs` (`sealed`, scoped)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GetAvailableAiPluginPrefixesAsync(ct)` | `public` | Liste installierter, aktivierter KI-Plugins (CLI-Auswahldialog). |
| `ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync(taskPrefix, projectId, ct)` → `AiPluginResolution` | `public` | Aufgaben-Prefix → Projekt-Default → Global-Default → `ki.plugin.default`, liefert `PluginPrefix` + `IgnoredPluginPrefixes`. |
| `ResolveDevelopmentAutomationPluginStrictAsync(pluginPrefix, ct)` | `public` | Strikte Auflösung eines konkreten Prefix (Dispatch-Startpfad). |
| `SaveProjectDefaultPluginPrefixAsync(projectId, pluginType, pluginPrefix, ct)` | `public` | Speichert Projekt-Standard (Queue-Auswahl). |

## `AiExecutionService` (relevante Methoden)
Datei: `src/Softwareschmiede/Application/Services/AiExecutionService.cs` (`sealed`, Singleton; implementiert `ICliExecutionLimitSource`, `IRunningAutomationStatusSource`)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GetScmPromptSession(workItemId)` → `IScmPromptSessionAdapter?` | `public` | Registrierte SCM-Promptsitzung der Aufgabe (Z. 497). |
| `GetTerminalSession(workItemId)` → `ITerminalSession?` | `public` | Terminal-Session (Erkennung „Sitzung ohne geprüften Startvertrag", Z. 489). |
| `GetRunningWorkItemIds()` | `public` | Aufgaben-IDs laufender CLI-Handles (Belegungszählung, Z. 141). |

## `WorkItemService` (relevante Methoden)
Datei: `src/Softwareschmiede/Application/Services/WorkItemService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `SetStatusAsync(id, newStatus, ct)` | `public` | Fachlicher Statuswechsel (`New` → `Started` im Dispatch, Z. 960). |
| `SetPauseAsync(workItemId, pausedUntilUtc, ct)` | `public` | Pausen-Semantik (nur startbare Stati, nie verkürzend, Z. 882); Auslöser von `RequestStartCheck`. |

## `DevelopmentProcessService` (relevante Methoden)
Datei: `src/Softwareschmiede/Application/Services/DevelopmentProcessService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `StartProcessAndCliAsync(workItemId, repositoryUrl, baseBranchName, aiPluginPrefix, ct, strictPluginSelection, optionalParameters)` | `public` | Klon + Prozess-/CLI-Start, wenn `LocalClonePath` leer (Z. 126). |
| `RestartCliAsync(workItemId, aiPluginPrefix, optionalParameters, ct, strictPluginSelection)` | `public` | CLI-Neustart auf vorhandenem Klon (Z. 237). |

## `ScmEventOutbox`
Datei: `src/Softwareschmiede/Application/Services/ScmEventOutbox.cs` (`sealed`, scoped)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `EnsureAsync(item, purpose, request, ct)` | `public` | Idempotente Outbox-Anlage; `ScmActionIdCollisionException` bei ID-Kollision (Konsistenzschutz). |
| `ExecuteAsync(action, responder, ct)` | `public` | Remote-Ausführung mit Status/Backoff-Pflege. |

## `ScmEventExchangeProtocol`
Datei: `src/Softwareschmiede/Application/Services/ScmEventExchangeProtocol.cs` (`sealed`, Singleton)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `PrepareAsync(request, workingDirectory, ct, restrictedWriteSids, promptSuffix)` → `ScmExchangeAttempt` | `public` | Legt Versuchsverzeichnis + `request.json` + `screenshots/` mit privater ACL an (Z. 276). |
| `ReadAsync(attempt, ct)` → `ScmExchangeMessages` | `public` | Liest accepted/actions/complete/diagnostic des Versuchs (Z. 335). |
| `WriteResultAsync(attempt, result, ct)` | `public` | Schreibt Aktionsergebnisse zurück (Z. 536). |
| `CollectAttachmentsAsync(attempt, complete, ct)` | `public` | Sammelt Screenshot-Nachweise (Z. 386). |
| `EnsureSafePath`, `BuildAccessProbePrompt`, `PrepareAccessProbeAsync`, `ReadAccessProbeAsync` | `public`/`internal` | Pfad-/Kanalproben-Sicherheit. |

Konstanten: `DirectoryName = ".softwareschmiede-scm-exchange"`, `MaximumMessageBytes`, `ScreenshotsDirectoryName`, Attachment-Limits.

## `ScmDelayDirective`
Datei: `src/Softwareschmiede/Application/Services/ScmDelayDirective.cs` (`static`)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Parse(body, keyword, now)` → `Result` | `public static` | Wertet Verzögerungsdirektiven aus (`ResultKind.None`/`Deferred`/`Invalid`, Zielzeitpunkt, Grund); wird bei der Inbox-Aufnahme in `ScmEventStore.AcceptBatchAsync` angewendet (Status `Verzögert`, `NextAttemptUtc`, Aufgabenpause). |

## `ScmIssuePreparationService`
Datei: `src/Softwareschmiede/Application/Services/ScmIssuePreparationService.cs`

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `Purpose` = `"IssueAufbereitung"` | `public const` | Zweck-Markierung; routet in `DispatchCoreAsync` auf `DispatchPreparationAsync`, in `ScmEventQueueItem.From` auf Anzeigeart „Issue-Aufbereitung". |

## `ScmEventQueueViewModel`
Datei: `src/Softwareschmiede.App/ViewModels/ScmEventQueueViewModel.cs` (`sealed`, 414 Zeilen)

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `RefreshCommand` | `public` | Lädt Bestand + Diagnosen neu. |
| `RetrySourcesCommand` | `public` | Checkpoint-Backoff-Reset; bei deaktivierter Überwachung Hinweis statt Monitoring-Durchlauf; läuft Backmerge- und Aufbereitungs-Zyklus immer. |
| `OpenEventCommand` | `public` | „Öffnen / CLI auswählen" — `allowed`: `SelectedEvent is { IsFinal: false, IsBlocked: false, AttemptId: null }`; ruft `OpenAsync` → `OpenFromQueueAsync` mit `select`-Callback (Bestätigungsdialog bei lebender Sitzung, sonst `GetAvailableAiPluginPrefixesAsync` + `ShowPluginSelectionDialogAsync` + Projekt-Standard-Speicherung). |
| `RetryCommand` | `public` | „Erneut prüfen" → `service.RetryAsync`; `allowed`: `{ IsFinal: false }` oder `{ CanRetryProcessed: true }`. |
| `CheckStatusCommand` | `public` | „Status erneut prüfen" → `DispatchAsync`; `allowed`: `{ IsFinal: false, AttemptId: not null }`. |
| `ConfirmReadyCommand` | `public` | → `ConfirmReadyAsync(item.Id, item.CliRunId!, ct)`; `allowed`: `{ CanConfirmReady: true }`. |
| `ResendCommand` | `public` | „Neu senden…" mit `ConfirmDialog`-Warnung → `ResendAsync(item.Id, attempt, ct)`; `allowed`: `{ CanResend: true, IsBlocked: false }`. |
| `CancelCommand` | `public` | „Abbrechen…" mit `ConfirmDialog` → `CancelAsync`; `allowed`: `{ IsFinal: false }`. |
| `NavigateToTaskCommand`, `NavigateToSettingsCommand`, `BackCommand` | `public` | Navigation. |
| `RefreshAsync(ct)` | `public` | Liest Ereignisse nach Filter (`Wartend`-Filter = alle nicht finalen), Aufgaben, offene Outbox-Aktionen, Checkpoints und baut `ScmEventQueueItem`-Snapshots + `Diagnostics`/`MonitoringNotice`. |
| `Command(action, allowed)` | `private` | Fabrik für `AsyncRelayCommand` mit `IsBusy`-Sperre, Fehler→`Message`, Abschluss-`RefreshAsync`. |
| `WithEventAsync(action, ct)` | `private` | Scope + Orchestrator-Aufruf + Ergebnisrückmeldung über `Message`. |
| `OpenAsync`, `ResendAsync`, `CancelAsync` | `private` | Implementierungen der Dialog-Aktionen. |
| `ActionLabel`, `ActionReference`, `NextCheck`, `ActionRecoveryHint` | `private static` | Diagnose-/Hinweistexte. |
| `OnChanged`, `RefreshInBackground`, `Dispose` | `private`/`public` | `_notifier.Changed`-Abonnement → Hintergrund-Refresh. |

Abonnierte Events: `ScmEventChangeNotifier.Changed`. **Kein** `ForceCommand` vorhanden.

## `ScmEventQueueView` (XAML + Code-Behind)
Dateien: `src/Softwareschmiede.App/Views/ScmEventQueueView.xaml`, `ScmEventQueueView.xaml.cs`

Vorhandene Schaltflächen (mit `AutomationProperties.AutomationId`): `ScmEventOpen` („Öffnen / CLI auswählen"), `ScmEventRetry` („Erneut prüfen"), `ScmEventConfirmReady` („Eingabebereitschaft bestätigen", `CanConfirmReady`-Visibility), `ScmEventCheckStatus` („Status erneut prüfen", `CanResend`-Visibility), `ScmEventResend` („Neu senden…", `CanResend`-Visibility), `ScmEventCancel` („Abbrechen…", `CanCancel`-Visibility). Ereignisliste `ScmEventList` (DataGrid), Enter-Taste → `OpenEventCommand`, Doppelklick (`OnDoubleClick`) → `OpenEventCommand`. Filter `ScmEventFilter` (`Wartend`/`Verarbeitet`/`Abgebrochen`/`Alle`). Kein Force-Button vorhanden. Navigation aus `MainWindow.xaml` über `ScmEventQueueNavigation` (Z. 95).

## `IDialogService` / `WpfDialogService` / `PluginSelectionDialogService`
Dateien: `src/Softwareschmiede.App/Services/IDialogService.cs`, `WpfDialogService.cs`, `PluginSelectionDialogService.cs`

`ConfirmDialog(message, title)` (bool) und `ShowPluginSelectionDialogAsync(availablePlugins, currentSelection, ct)` (`PluginSelectionResult`) — die von der Anforderung wiederverwendeten Dialog-Mechanismen.

## `AppSettingService` (relevante Schlüssel)
Datei: `src/Softwareschmiede/Application/Services/AppSettingService.cs`

`ScmMonitoringEnabledKey = "scm.monitoring.enabled"` (Z. 43), `GetScmMonitoringEnabledAsync` (Default `true`, Z. 241). Weitere im Kontext genutzte Getter: `GetScmTriggerKeywordAsync`, `GetScmDelayKeywordAsync`, `GetScmPromptAppendicesAsync`, `GetScmIssuePreparationEnabledAsync`, `GetScmIssuePreparationCommentEnabledAsync`, `GetScmIssuePreparationPluginPrefixAsync`, `GetSettingsAsync(keys, ct)`.

## `LogService`
Datei: `src/Softwareschmiede/Application/Services/LogService.cs`

`AddEntryAsync(workItemId, type, content, ..., ct)` (Z. 37) — Protokolleintragstyp `LogEntryType.SystemMessage`/`GitAction`; im Dispatch für Limit-/Auflösungs-Wartegründe und Aufbereitungsmeldungen genutzt (dedupliziert über `item.Reason`-Vergleich).

## `SoftwareschmiedeDbContext` (relevante Konfiguration)
Datei: `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs`

`DbSet<ScmIncomingEvent>` (Z. 94), `DbSet<ScmOutgoingAction>` (Z. 100), `DbSet<ScmTaskLease>` (Z. 102), `DbSet<ScmObservationCheckpoint>` (Z. 98), `DbSet<ScmContentSnapshot>` (Z. 96); Entity-Konfiguration Z. 109–126 + Spalten-Mapping Z. 758–764. EF-Migrationen unter `src/Softwareschmiede/Migrations/` (u. a. `20261011045239_AddScmEventInbox.cs`).
