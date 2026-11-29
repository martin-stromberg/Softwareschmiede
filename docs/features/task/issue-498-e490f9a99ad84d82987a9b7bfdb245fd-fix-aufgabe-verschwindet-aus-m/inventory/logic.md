# Logik — Bestandsaufnahme

Betroffene Logikklassen der Anforderung „Aktive-Aufgaben-Liste unbegrenzt mit Priorisierung"
(Kappung `.Take(20)`, Prioritätsstaffel, `VerarbeitungUngeklärt`-Korrelationsverdacht).

## `WorkItemService`

Datei: `src/Softwareschmiede/Application/Services/WorkItemService.cs`

Implementiert `IActiveWorkItemsService`. Statisches Prädikat `IsActiveOrWaitingPredicate`
(Zeilen 21–22) referenziert `WorkItemStatusExtensions.ActiveOrWaitingStatuses` als einzige
Wahrheit für „aktiv oder wartend" (SQL-`IN`-Übersetzung via `Contains`).

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GetActiveWorkItemsAsync(ct)` | public | **Kernstelle der Anforderung** (1208–1220): lädt `WorkItems` mit `Include(Project)`, `Include(GitRepository)`, filtert auf `Started`/`Waiting`, sortiert `LastCliStartUtc ?? CreatedAt` desc → `Title` → `Id`, **kappt hart mit `.Take(20)`** (1218). XML-Doku dokumentiert „(maximal 20)" (1207). |
| `GetActiveAndWaitingCountAsync` | public | Getrennte Zählung für `DashboardViewModel.LoadAsync` (aktiv/wartend je Zähler) — nicht an die `Take(20)`-Abfrage gekoppelt. |
| `CanCompleteTaskAsync(workItemId, ct)` | public | Prüft offene To-dos vor Abschluss (1226–1230). |
| `ValidateStatusTransition(current, next)` | private static | Statusübergangsmatrix (1232–1253). |

Aufgerufen von: `MainWindowViewModel.RefreshActiveWorkItemsAsync` (via `IActiveWorkItemsService`),
`RunningAutomationsCount.CountAsync`, `CliUpdateSafetyService.CheckAsync`,
DI-Registrierung `services.AddScoped<IActiveWorkItemsService>(sp => sp.GetRequiredService<WorkItemService>())`
(`src/Softwareschmiede.App/App.xaml.cs:216`).

## `RunningAutomationsCount`

Datei: `src/Softwareschmiede/Application/Services/RunningAutomationsCount.cs`

Singleton (`App.xaml.cs:349–351`), implementiert `IRunningAutomationsCount`.

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `CountAsync(ct)` | public | Öffnet DI-Scope, lädt Kandidaten über `IActiveWorkItemsService.GetActiveWorkItemsAsync` — **erbt damit die `Take(20)`-Kappung** (42–45). Klassifiziert jedes Item via `AiExecutionStatusData.FromWorkItem` + `AiExecutionStatusClassification.Classify` und zählt `AiExecutionState.Running` (47–59). Addiert die Anzahl `ScmIncomingEvents` mit Status `Verzögert` (61). |

Aufgerufen von: `AutoShutdownOrchestrator` (Zeilen 266, 327 — Entscheidungs- und Final-Recheck),
`StatusSnapshotProjector.CreateAsync` (Zeile 90).

## `CliUpdateSafetyService`

Datei: `src/Softwareschmiede/Application/Services/Updates/CliUpdateSafetyService.cs`

**Dritter Verbraucher der gekappten Liste** (im Requirement nicht explizit benannt).

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `CheckAsync(ct)` | public | Lädt `WorkItemService.GetActiveWorkItemsAsync` (Zeile 26) — erbt die `Take(20)`-Kappung; eine laufende Aufgabe jenseits Platz 20 würde bei der Update-Sicherheitsprüfung nicht als riskant erkannt. Filtert Aufgaben mit bekanntem Plugin-Session-Limit heraus und wertet den Rest via `WorkItemRunActivity.IsActive` als riskante Läufe (39–54). |

## `AutoShutdownOrchestrator`

Datei: `src/Softwareschmiede/Application/Services/AutoShutdownOrchestrator.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| Auswertungszyklus (count-Abfrage) | private | `await _count.CountAsync()` (Zeile 266): `count > 0` → Countdown disarmiert/`_shutdownTriggered` zurückgesetzt; `count == 0` + aktiviert → Countdown armiert (283–298). |
| `OnCountdownElapsedAsync` | private | Final-Recheck via `_count.CountAsync()` (Zeile 327) vor dem Shutdown. |

Durch die geerbte `Take(20)`-Kappung kann `count` fälschlich 0 sein, obwohl >20 aktive
Aufgaben mit laufender Automatisierung existieren → Auto-Shutdown-Risiko (Issue-Kern).

## `StatusSnapshotProjector`

Datei: `src/Softwareschmiede/Application/Services/StatusSnapshotProjector.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `CreateAsync(ct)` | public | Projiziert `StatusSnapshot`. WorkItems: **eigene, unbegrenzte** `ActiveOrWaitingStatuses`-Abfrage (76–83, kein `Take`). `RunningAutomationsCount` des Snapshots kommt aus `_automationsCount.CountAsync` (90) — erbt die Kappung indirekt. |
| `ProjectScmEventsAsync(db, ct)` | private | SCM-Ereignisprojektion, `MaxScmEvents = 20` (Konstante Zeile 24): jüngste 20 + blockierende Ereignisse gemerged (140–159). Eigene, von der Aufgabenkappung unabhängige Grenze. |

## `MainWindowViewModel`

Datei: `src/Softwareschmiede.App/ViewModels/MainWindowViewModel.cs`

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `ActiveWorkItemsList` | public | `ObservableCollection<ActiveWorkItemPanelItem>` der Seitenleiste; wird dem `DashboardViewModel` geteilt (103). |
| `RefreshActiveWorkItemsAsync(ct)` | public | Serialisiert via `_refreshGate` (40, 420). Lädt `IActiveWorkItemsService.GetActiveWorkItemsAsync` (425), `TodoService.GetOpenTodoCountsAsync` als Mengenabfrage-Vorbild (426), `ReplaceAll` (427). Fußzeilen-Zähler `RunningAutomationsCount` via `AiExecutionStatusAdapter.Classify(item) == AiExecutionState.Running` (428–430). |
| `MapActiveWorkItemPanelItem(workItem, openTodoCounts)` | private | Mapping auf Kachel-Item (464–517): Gruppen-/Fallback-Namen, `SortTimestamp = LastCliStartUtc ?? CreatedAt` (503), `LiveRunStatus` aus `IRunningAutomationStatusSource` (509), `HasScheduledPrompt` aus `PromptScheduleDispatchService` (513). |
| `RunningAutomationsCount` | public | Fußzeilen-Anzeige „N laufende Automatisierungen" (122–132). |
| `WorkItemListMode` | public | Anzeigemodus via `WorkItemListModeBinding` (109–113). |

Abonnierte Events: `IRunningAutomationStatusSource.RunningCountChanged`
(→ `RefreshActiveWorkItemsList`-Reload, vgl. Test `RunningCountChanged_ShouldReloadActiveWorkItemsList_WhenRaised`),
`ScmEventChangeNotifier.Changed` (über `_scmNotifier` für den Queue-Zähler `_scmWaitingCount`).

## `DashboardViewModel`

Datei: `src/Softwareschmiede.App/ViewModels/DashboardViewModel.cs`

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `ActiveWorkItemsList` | public | Gemeinsame Collection; per `Initialize` vom `MainWindowViewModel` gesetzt — dieselbe `ObservableCollection`-Instanz (71–75, 158–161). |
| `WorkItemListMode` | public | Eigener Modus via `WorkItemListModeBinding.ForDashboard` (91–95, 108). |
| `LoadAsync(ct)` | private | Lädt Projekt-/Aufgabenzähler über `GetActiveAndWaitingCountAsync` (136–138) — nicht an die `Take(20)`-Liste gekoppelt. |
| `Initialize(list, navigate)` | public | Übernimmt geteilte Liste + Navigationsdelegat (158–164). |

## `WorkItemListLayout`

Datei: `src/Softwareschmiede.App/ViewModels/WorkItemListLayout.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `CreateSortDescriptors(mode)` | public static | Sortierkriterien je Modus (56–88): Repository (`RepositoryGroupIsFallback` asc, `RepositoryGroupName` asc, `SortTimestamp` desc, `Title`, `Id`), Ai analog (`AiGroupIsFallback`, `AiGroupName`), Kind (`KindSortOrder` asc, dann Zeit/Tie-Breaker), Default/Date (`SortTimestamp` desc, `Title`, `Id`). **Kein Prioritätsrang vorhanden.** |
| `CreateGroupDescriptor(mode)` | public static | `PropertyGroupDescription` für Repository/Ai/Kind; `null` bei Date (96–103). |
| `Configure(view, mode)` | public static | Räumt `GroupDescriptions`/`SortDescriptions` und trägt beide Deskriptor-Sätze ein (108–123). |
| `KindGroupName(kind)` / `KindSymbol(kind)` | public static | Deutsche Gruppennamen / Unicode-Glyphs je `WorkItemKind` (23–46). |
| Konstanten | public | `NotExecuted` = „Nicht ausgeführt", `WithoutRepository` = „Ohne Repository", `WithoutKind` = „Ohne Auftragsart" (13–19). |

## `ActiveTasksListControl`

Datei: `src/Softwareschmiede.App/Controls/ActiveTasksListControl.xaml.cs` (+ `.xaml`)

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `ItemsSource` / `NavigateCommand` / `ListMode` | public (DP) | Dependency Properties; `ListMode`-Änderung ruft `WorkItemListLayout.Configure` auf der bestehenden View (75–82). |
| `CreateView(itemsSource)` | private | Erzeugt **instanz-eigene** `ListCollectionView` (Seitenleiste und Dashboard teilen die Collection, nicht die View) und weist sie dem `ItemsControl` zu (84–100). |
| `WorkItemsItemsControl` (XAML) | — | Plain `ItemsControl` **ohne virtualisierendes `ItemsPanel`** (Standard `StackPanel`) — bei unbegrenzter Liste werden alle Kacheln realisiert (XAML 149–174); umschlossen von einem `ScrollViewer` im `MainWindow.xaml`. |

## `AiExecutionStatusClassification`

Datei: `src/Softwareschmiede/Application/Services/AiExecutionStatusClassification.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `IsCurrentlyPaused(pausedUntilUtc, now)` | public static (Extension) | Referenzdefinition des Pausenkriteriums (21–22). |
| `Classify(status, out pauseRemaining)` | public static | Priorität der Zustände (32–82): `Paused` (39–43) → `PromptQueued` (45–48) → Live-Zweig `LiveRunStatus != null` → `Waiting`/`Running` (54–59) → `ExecutionStatus != Active` → `Ready` (61–64) → aktiver Lauf via `WorkItemRunActivity.IsActive` → `Waiting`/`Running` (66–74) → `Status == Waiting` → `Waiting` (76–79) → `Ready` (81). |

## `AiExecutionStatusAdapter`

Datei: `src/Softwareschmiede.App/Converters/AppConverters.cs` (Zeilen 123–150)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Classify(value, out pauseRemaining)` | internal static | Mappt `WorkItem` (via `FromWorkItem`, ohne Live-Daten) und `ActiveWorkItemPanelItem` (alle Felder inkl. `LiveRunStatus`/`HasScheduledPrompt`) auf `AiExecutionStatusData` und delegiert an `AiExecutionStatusClassification.Classify` (131–149). |

## `WorkItemRunActivity`

Datei: `src/Softwareschmiede/Application/Services/WorkItemRunActivity.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `IsActive(activeRunId, lastHeartbeatUtc, nowUtc)` | public static | `true`, wenn `ActiveRunId` gesetzt und `LastHeartbeatUtc` jünger als `WorkItemRecoveryService.HeartbeatTimeoutMinutes` (14–17). |

## `ScmEventOrchestrator`

Datei: `src/Softwareschmiede/Application/Services/ScmEventOrchestrator.cs` (1219 Zeilen, Primary-Constructor)

Injizierte Abhängigkeiten (15–22): `SoftwareschmiedeDbContext`, `ScmEventStore`, `ScmEventOutbox`,
`IPluginManager`, `PluginSelectionService`, `DevelopmentProcessService`, `WorkItemService tasks`,
**`AiExecutionService cli`** (konkrete Klasse), `ScmEventExchangeProtocol`, `ScmEventChangeNotifier`,
`IServiceScopeFactory`, `TimeProvider`, `IOptions<ScmEventOptions>`, `AppSettingService`,
`PullRequestReferenceService`, `LogService`, `ScmEventExecutionLimitService`,
`ILogger`, optional `ScmStartCheckTrigger`.

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `DispatchDueEventsAsync(ct)` | public | Startprüfung: batcht fällige nicht-abgeschlossene Ereignisse (`Take(100)`/Batch, 48–60), priorisiert via `ScmDispatchPriority.OrderForDispatch`, dispatacht je Ereignis in eigenem Scope (45–77). Aufgerufen vom Poll-Zyklus des `ScmEventMonitoringService` (Zeile 310) und vom `ScmStartCheckService`. |
| `DispatchAsync(eventId, explicitPluginPrefix, ct)` | public | Dispatch unter Aufgabenlease via `ScmTaskCoordinator.Shared` (80–85). |
| `OpenFromQueueAsync(eventId, select, ct)` | public | Queue-Auswahl unter Lease; `cli.GetScmPromptSession` für Sitzungs-Bestätigungsdialog (88–131). |
| `ActivateForOpenAsync(eventId, ct)` | public | Aktiviert nur neue, unpausierte Aufgaben (399–405). |
| `RetryAsync(eventId, ct)` | public | Hebt `NextAttemptUtc`/`ErrorCode`; terminal-klärbare Ereignisse ohne Versuch starten von vorn (`Aufgenommen`) (408–423). |
| `ConfirmReadyAsync(eventId, displayedRunId, ct)` | public | Bestätigt ausschließlich die angezeigte lebende Sitzung (`session.CliRunId` vs. `displayedRunId`); wirft `InvalidOperationException` bei geänderter Sitzung (426–447). |
| `ResendAsync(eventId, displayedAttemptId, ct)` | public | Expliziter Neuversand: nur bei `ZustellungUngewiss`/`VerarbeitungUngeklärt` mit passender `DeliveryAttemptId`; setzt `Aufgenommen` und leert Versuchsfelder (450–464). |
| `CancelAsync(eventId, ct)` | public | Atomarer Übergang auf `Abgebrochen`; stuft Direktiven-Pausen zurück; `notifier.Notify()` + `startCheckTrigger?.RequestStartCheck()` (470–502). |
| `DispatchCoreAsync(eventId, taskId, …)` | private | Kern-Dispatch unter Lease: Hostaktionen nachholen, terminal-klärbare Stati ohne Versuch früh zurück (176–179), `ReconcileAttemptAsync` bei `DeliveryAttemptId` (180–196), Vorgänger-Blockade via `NonBlocking` (200–204), Undeliverable-/BlockReason-Prüfung, CLI-Start mit Reservierung (262–288), Stabilisierungsfrist (318ff.). |
| `ReconcileAttemptAsync(item, observation, responder, ct)` | private | Exchange-Abgleich des laufenden Versuchs (542–659). `runId` aus `item.CliRunId` (544). **Korrelations-/Timeout-Prüfung (646–656):** bei `Zugestellt`/`InBearbeitung` gilt `timeout = AcceptedUtc is null ? AcceptanceTimeout : CompletionTimeout`, `began = AcceptedUtc ?? DeliveredUtc`; `now - began > timeout \|\| session is null \|\| !session.IsAlive \|\| session.CliRunId != runId` → `VerarbeitungUngeklärt` mit Reason „Annahme fehlt…" bzw. „Korrelierter Abschluss fehlt oder CLI-Sitzung beendet." Weitere `VerarbeitungUngeklärt`-Zuweisungen: Diagnostic (556), Aktionskollision (573–575), fehlgeschlagene Outbox-Aktion (583–585). |
| `ReconcilePreparationAttemptAsync(item, observation, …)` | private | Preparation-Variante des Abgleichs (930–1098) mit **identischer** Korrelations-/Timeout-Prüfung (1085–1095); weitere `VerarbeitungUngeklärt`-Zuweisungen für Preparation-spezifische Fehler (947, 1004, 1015, 1027, 1067, 1074). |
| `MutateAndDispatchAsync(eventId, mutation, ct)` | private | Lease-Wrapper aller Queue-Mutationen (504–531). |
| `MarkUndeliverableAsync(item, reason, ct)` | private | Setzt `VerarbeitungUngeklärt` + `NextAttemptUtc = long.MaxValue` für strukturell unzustellbare Ereignisse (1162ff., Verwendung u. a. 111/112, 206/207, 293, 701/702, 789). |
| `WaitAsync` / `WaitWithCommentAsync` | private | `Wartend`-Übergang (1170ff.). |
| `EnsureHostActionAsync` | private | Hostaktionssicherung; `ScmActionIdCollisionException` → `VerarbeitungUngeklärt` (1189ff., Zuweisung 1198). |
| `RenewLeaseAsync` | private | Lease-Verlängerung (1205ff.). |
| `BlockReason` / `UndeliverableReason` | private | Aufgaben-Gates (1139ff./1151ff.). |

Publizierte Signale: `ScmEventChangeNotifier.Notify()` am Ende jeder Lease-Sequenz,
`ScmStartCheckTrigger.RequestStartCheck()` bei terminalen/klärbaren Endstati (392–393, 499).

## `AiExecutionService` (Korrelations-relevante Ausschnitte)

Datei: `src/Softwareschmiede/Application/Services/AiExecutionService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GetScmPromptSession(workItemId)` | public | Liefert `handle.ScmPromptSession` aus der Lauf-Handle-Map (496–498) — **nur** bei verifiziertem SCM-Startvertrag gebunden; ein regulärer (Neu-)Start ohne SCM-Adapter liefert `null` → die Korrelationsprüfung des `ScmEventOrchestrator` schlägt mit `session is null` zu `VerarbeitungUngeklärt` durch, obwohl evtl. eine andere Session läuft. |
| `GetTerminalSession(workItemId)` | public | Liefert `handle.Session` (489–494) — generische Session unabhängig vom SCM-Vertrag; wird im `DispatchCoreAsync` zur Unterscheidung „Session ohne geprüften Startvertrag" genutzt (238–239). |

Implementiert zudem `ICliExecutionLimitSource` (`GetRunningWorkItemIds`, `GetScmPromptSession`).

## `ScmEventQueueViewModel`

Datei: `src/Softwareschmiede.App/ViewModels/ScmEventQueueViewModel.cs`

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `RefreshAsync(ct)` | public | Lädt `ScmIncomingEvents` filterabhängig (`Wartend`-Filter = „nicht Verarbeitet/Abgebrochen", 174–178), mappt via `ScmEventQueueItem.From`, sammelt Quellen-/Aktionsdiagnosen und Monitoring-Hinweis (163–243). |
| `Command(action, allowed)` | private | Einheitlicher Command-Wrapper: `IsBusy`-Gate, Exception → `Message` mit `ex.Message` für `InvalidOperationException`/`IOException`/`UnauthorizedAccessException`, sonst generischer Text „Die Aktion konnte nicht abgeschlossen werden. Bitte erneut prüfen." (246–266). |
| `OpenAsync` | private | `OpenFromQueueAsync` mit Sitzungs-Bestätigungsdialog/Plugin-Auswahl (268–295). |
| `ResendAsync` | private | Bestätigungsdialog („Mögliche Doppelbearbeitung") → `ScmEventOrchestrator.ResendAsync` (320–326). |
| `CancelAsync` | private | Bestätigungsdialog → `ScmEventOrchestrator.CancelAsync`; Ergebnis-Message (328–340). |
| Commands | public | `RefreshCommand`, `RetrySourcesCommand`, `OpenEventCommand`, `RetryCommand`, `CheckStatusCommand`, `ConfirmReadyCommand`, `ResendCommand`, `CancelCommand`, `NavigateToTaskCommand`, `NavigateToSettingsCommand`, `BackCommand` (46–82). |
| `Filter` / `SelectedFilter` | public | Anzeigefilter: `Wartend` (Default), `Verarbeitet`, `Abgebrochen`, `Alle` (95–109). |

Abonnierte Events: `ScmEventChangeNotifier.Changed` → `RefreshInBackground` (83, 365–366).

## `ScmEventMonitoringService`

Datei: `src/Softwareschmiede/Application/Services/ScmEventMonitoringService.cs`

PeriodicBackgroundService mit `options.Value.PollInterval` (Default 60 s, Zeile 18);
ruft `ScmEventOrchestrator.DispatchDueEventsAsync` je Scope auf (Zeile 310).

## `WorkItemListModeService` / `WorkItemListModeBinding`

Dateien: `src/Softwareschmiede.App/Services/WorkItemListModeService.cs`, `src/Softwareschmiede.App/Services/WorkItemListModeBinding.cs`

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `LoadMenuModeAsync` / `LoadDashboardModeAsync` | public | Lädt `WorkItemListMode` aus `AppSettingService.ActiveWorkItemsListModeKey` bzw. `…DashboardKey` (27–34); deutsche Altbestände („Ki"/„Datum") werden gemappt (60–66). |
| `SaveMenuModeAsync` / `SaveDashboardModeAsync` | public | Persistiert den Modus; persistierte Werte bleiben deutsche Membernamen (39–46, 79–85). |

Publizierte Events: `WorkItemListModeBinding.ValueChanged` (Benachrichtigung der ViewModels).
