# Testergebnisse — Schritt 3: Persistente Aktivitätserfassung

**Status: Alle ausgeführten Lanes erfolgreich**

Hinweis: Kein delegierbarer Unteragent verfügbar; die Läufe wurden vom ausführenden Agenten synchron ausgeführt und ausgewertet. Alle `dotnet test`-Aufrufe erfolgten mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, wie für diese Sandbox vorgeschrieben.

## Builds und statische Prüfungen

| Prüfung | Befehl | Ergebnis |
|---|---|---|
| Vollständiger Build vor den Testläufen | `dotnet build Softwareschmiede.slnx` | **Erfolgreich, 0 Warnungen, 0 Fehler** |
| Formatprüfung | `dotnet format Softwareschmiede.slnx --verify-no-changes` | **Exit 0, keine Abweichungen** |
| Whitespace-/Diff-Prüfung | `git diff --check` | zunächst ein überzähliger Leerzeilenrest am Dateiende von `TaskDetailViewModelTests.cs`; behoben, anschließend gemeinsam mit der Formatprüfung sauber |

## Vollständige Testlanes

| Lane | Befehl | Ergebnis |
|---|---|---|
| Stabile reguläre Lane | `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` | **3519 erfolgreich, 0 Fehler, 3 plattformbedingte Skips, gesamt 3522**, Dauer 4 min 36 s |
| Integrationstests gesamt | `dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj` | **484 erfolgreich, 0 Fehler, 0 Skips**, Dauer 1 min 12 s |
| Gezielter Aktivitäts-/Semantikbatch nach den letzten Testergänzungen | Filter über `OrchestrationMcpToolServiceTests.SendPrompt_`, `ScmEventForceTests.Force_BusySession` und `TaskDetailViewModelTests.SelectPromptTemplateCommand_Acp` | **11/11 erfolgreich, 0 Fehler** |

Die drei Skips der regulären Lane sind die bereits bekannten plattformbezogenen Tests (`Open_OnNotWindows_ThrowsPlatformNotSupportedException` sowie zwei Linux/macOS-spezifische Shutdown-Auflösungen) und stehen nicht in Bezug zur Änderung.

## Neue bzw. erweiterte Testnachweise

### Persistenz und Migration

- `WorkItemLastActivityMigrationTests.MigrateAsync_AddWorkItemLastActivityUtc_BackfillsExistingRowsWithoutDataLoss` — Altstand wird bis zur Vorgängermigration angefahren, repräsentative Aufgaben werden per Roh-SQL eingefügt, danach prüft der Test `LastActivityUtc = LastCliStartUtc` und den Fallback `CreatedAt` sowie unveränderte Bestandsdaten.
- `WorkItemLastActivityMigrationTests.MigrateAsync_AddWorkItemLastActivityUtc_CanRollbackAdditiveColumn` — gezielter Downgrade entfernt nur die additive Spalte.
- `WorkItemLastActivityPersistenceTests.TryAdvanceLastActivityUtc_LateOlderWriter_DoesNotMoveValueBackwards` — älterer Nachzügler verliert gegen den neueren Wert; Sub-ms-Eingabe wird auf Unix-ms normiert.
- `WorkItemLastActivityPersistenceTests.TryAdvanceLastActivityUtc_ConcurrentWriters_KeepsAtomicMaximum` — zwölf konkurrierende unabhängige DbContext-Schreiber konvergieren auf dem Maximum; ein späterer älterer Schreiber bleibt ohne Wirkung.
- `WorkItemLastActivityPersistenceTests.RunLifecycleAndHeartbeat_DoNotResetOrAdvanceLastActivityUtc` — Laufstart, Heartbeat-/Laufstatuspflege und Laufende verändern den historischen Wert nicht.
- `WorkItemLastActivityPersistenceTests.WorkItemActivityRecorder_ConfirmedHandover_PersistsUnixMillisecondTimestampBestEffort` — produktiver Recorder mit frischem DI-Scope, ms-Normierung und best-effort Verhalten bei unbekannter Aufgabe.

### Manuelle ACP-UI und Promptvorlagen

- `AcpSessionViewModelTests.SendPrompt_ClearsInputAtHandoverNotAtTurnEnd` — bestätigte Übergabe zeichnet genau einmal auf, auch wenn der Turn später fehlschlägt.
- `AcpSessionViewModelTests.SendPrompt_PendingActivityRecording_DoesNotDelayInputClearing` — die sichtbare Übergabebestätigung/Feldleerung wartet nicht auf die Persistenz.
- `AcpSessionViewModelTests.SendPrompt_FailedHandover_PreservesInput` — fehlgeschlagener Handover ohne Aktivität.
- `AcpSessionViewModelTests.SendPrompt_SynchronousRejection_PreservesInput` — synchrone Busy-Ablehnung ohne Aktivität.
- `AcpSessionViewModelTests.SessionUpdates_DoNotRecordActivity` — empfangene Agenten-/Streaming-/Protokollereignisse ohne Aktivitätsaufrufpfad.
- `TaskDetailViewModelTests.SelectPromptTemplateCommand_AcpConfirmedHandover_RecordsActivity` — Promptvorlage nach bestätigter Übergabe positiv.
- `TaskDetailViewModelTests.SelectPromptTemplateCommand_AcpBusyRejection_DoesNotRecordActivityOrReportSent` — Busy ohne Aktivität und ohne Versandmeldung.
- `TaskDetailViewModelTests.DirectConsoleWriteInput_DoesNotRecordActivity` — reale `WriteInputAsync`-Konsoleneingabe ohne Aktivitätsaufrufpfad.

### Zeitsteuerung

- `PromptScheduleDispatchServiceTests.SendPrompt_SuccessAtHandover_TurnFailureDoesNotReschedule` — bestätigte Übergabe löst `PromptSent` sofort aus, schließt den Plan ab, zeichnet einmal Aktivität auf und ein späterer Turn-Fehler führt zu keiner Redelivery.
- `PromptScheduleDispatchServiceTests.SendPrompt_BusyRejection_KeepsPlanWithoutPromptSentOrActivity` — Busy ohne `PromptSent`/Aktivität, Plan bleibt erhalten und wird nach neuer Session bestätigt zugestellt.
- `PromptScheduleDispatchServiceTests.Senderror_KeepsPlanAndWaitsOnSession` — fehlgeschlagene Übergabe ohne Aktivität, Plan bleibt zur Nachzustellung erhalten; spätere erfolgreiche Übergabe zeichnet genau einmal auf.

### SCM generischer Pfad, ACP-Proben und Issue-Aufbereitung

- `ScmEventOrchestratorTests.SettingsDefaultCli_StartsTaskAndDelivers` — erfolgreiche generische SCM-Zustellung persistiert zeitnah `LastActivityUtc` an derselben Aufgabe.
- `ScmEventOrchestratorTests.Dispatch_FailedHandover_MarksDeliveryUncertainWithoutActivity` — Transportfehler ⇒ `ZustellungUngewiss`, keine Aktivität.
- `ScmEventDispatchAcpTests.Dispatch_AcpProfile_ProbeGates_ThenDeliversPromptThroughAcpSession` — Dateitool-/Kanalprobe erzeugt selbst nach asynchronem Abschluss keine Aktivität; erst der eigentliche Ereignis-Prompt zeichnet auf.
- `ScmEventDispatchAcpTests.Dispatch_AcpRealSessionPromptError_AfterAcceptanceTimeout_MarksProcessingUnclear` — bestätigte Übergabe bleibt trotz späterer protokollseitiger Ablehnung zunächst zugestellt/aktivitätswirksam; die bestehende fachliche Annahmeüberwachung markiert später ehrlich unklar statt automatisch erneut zu senden.
- `ScmEventForceTests.Force_BusySession_StillWaits_ThenDeliversRegularly` — Busy-Wartezustand ohne neue Aktivität; erst die reguläre spätere Zustellung zeichnet auf.
- `ScmEventDispatchTests_IssuePreparation.Dispatch_Preparation_DeliversAnalysisPromptAndAppliesResult` — initialer Issue-Aufbereitungs-Analyse-Prompt persistiert Aktivität.
- `ScmEventDispatchTests_IssuePreparation.Dispatch_Preparation_FailedHandover_MarksDeliveryUncertainWithoutActivity` — Aufbereitungs-Negativpfad mit `ZustellungUngewiss` und ohne Aktivität.

### Orchestrierung/MCP

- `OrchestrationExecutionGatewayTests.SendPromptAsync_ConfirmedHandover_RecordsActivityWithoutWaitingForTurn` — `true` und genau eine Aktivität bereits bei Handover, ohne Turn-Ende.
- `OrchestrationExecutionGatewayTests.SendPromptAsync_TurnFailureAfterConfirmedHandover_StillRecordsActivity` — späterer Turn-Fehler bleibt erfolgreiche Zustellung.
- `OrchestrationExecutionGatewayTests.SendPromptAsync_FailedHandover_ReturnsFalseWithoutActivity` — asynchroner Transportfehler ohne Aktivität.
- `OrchestrationExecutionGatewayTests.SendPromptAsync_SynchronousBusyRejection_ReturnsFalseWithoutActivity` — vertragsseitige Busy-Ablehnung ohne Aktivität.
- `OrchestrationExecutionGatewayTests.SendPromptAsync_WithoutSession_ReturnsFalseWithoutActivity` — fehlende Session ohne Aktivität.
- `OrchestrationMcpToolServiceTests.SendPrompt_ConfirmedSuccessfulGatewayHandover_RecordsActivityOnce` — reale MCP-Naht mit produktivem Gateway: Confirmation-Challenge zunächst ohne Aktivität, bestätigte Ausführung danach `state=delivered` und genau eine Aktivität.
- `OrchestrationMcpToolServiceTests.SendPrompt_NotRunningOrPaused_DoesNotRecordActivity` — `NOT_RUNNING` und aufgabenbezogene Pause erreichen keine Aktivität.
- `OrchestrationMcpToolServiceTests.SendPrompt_FailedOrBusyGatewayHandover_ReturnsErrorWithoutActivity` — Gateway-`false` bei Transportfehler/Busy bleibt retrybarer `INTERNAL_ERROR`, nicht `delivered`, ohne Aktivität.

## Reale End-to-End-Abnahme

**Nicht erforderlich bzw. nicht durchführbar als eigenständiger Benutzerfluss:** Der verbindliche Projektplan schließt für Schritt 3 ausdrücklich UI-Änderungen und einen E2E-Nachweis aus. Der neue Wert ist in diesem Schritt noch nicht sichtbar oder Sortiergrundlage; er wird erst in Schritt 4 benutzt. Es wurden daher keine Abnahme-Screenshots erzeugt. Der fachliche End-to-End-Nachweis liegt auf Prozess-/Persistenzebene vor: echte SQLite-Datenbank und Migrationen in den Integrationstests sowie die reale MCP→Gateway→Session→Recorder-Naht in den Unit-Tests.

Die OS-Interface-Lane (`Category=OsInterface` mit FlaUI/ConPTY/Clipboard) wurde nicht angezogen, weil der Plan keinen E2E-Nachweis verlangt, keine OS-nahe Funktion geändert wurde und kein neuer oder angepasster OS-Interface-Test Bestandteil dieser Umsetzung ist.

## Fehlgeschlagene Tests

Keine.
