# Plan-Review — Schritt 3: Persistente Aktivitätserfassung

**Status: Vollständig umgesetzt**

Hinweis: Diese Umgebung kann technisch keine weiteren Unteragenten starten; das Review wurde daher vom ausführenden Agenten selbst gegengeprüft (dokumentierte Abweichung gemäß Lifecycle-Hinweis). Grundlage ist der vollständige Arbeitsdiff gegen Planungscommit `e79e0029` sowie die in `test-results.md` dokumentierten Läufe.

## Prüfung der Planelemente

| Planelement | Umsetzung | Status |
|---|---|---|
| `WorkItem.LastActivityUtc` als nullable `DateTimeOffset?` mit `NullableUnixMillisConverter` | Domänenfeld und DbContext-Mapping vorhanden; Snapshot führt `LastActivityUtc` als nullable `INTEGER` | umgesetzt |
| EF-Core-Migration, nicht destruktiv, Backfill `LastCliStartUtc ?? CreatedAt` | Migration `20261214212122_AddWorkItemLastActivityUtc` ergänzt nur die Spalte, führt das dokumentierte `COALESCE("LetzterCliStartUtc", "ErstellungsDatum")`-Backfill aus und entfernt im Downgrade nur diese Spalte | umgesetzt |
| Atomare Monotonie ohne Read-Modify-Write | `WorkItemService.TryAdvanceLastActivityUtcAsync` normalisiert auf Unix-ms und nutzt genau ein bedingtes `ExecuteUpdateAsync` mit `NULL`-/Kleiner-Prüfung | umgesetzt |
| Zentraler singleton-tauglicher Recorder | `IWorkItemActivityRecorder`/`WorkItemActivityRecorder` nehmen die Zeit erst nach bestätigter Übergabe, nutzen einen frischen Scope und protokollieren Persistenzfehler best-effort, ohne bestätigte Zustellungen nachträglich in Fehler umzudeuten | umgesetzt |
| DI-Verdrahtung | Produktive Registrierung in `App.xaml.cs`; SCM-Testservices und Testfixture entsprechend nachgezogen | umgesetzt |
| Manueller ACP-UI-Pfad | `AcpSessionViewModel` zeichnet erst nach erfolgreichem `submission.Handover` auf; `TaskDetailView` übergibt Recorder und Aufgaben-ID aus dem produktiven Detail-ViewModel | umgesetzt |
| Promptvorlagen | `TaskDetailViewModel.SelectPromptTemplateAsync` zeichnet erst nach erfolgreichem `Handover` auf | umgesetzt |
| Zeitsteuerung | `PromptScheduleDispatchService` zeichnet nach erfolgreichem `Handover` auf und schließt erst danach Plan, `PromptSent` und Protokollierung ab; fehlgeschlagene Übergabe/Busy bleibt im bestehenden Wiederholungspfad | umgesetzt |
| SCM generischer Pfad und Issue-Aufbereitung | Beide `ScmEventOrchestrator`-Zustellstellen zeichnen unmittelbar nach erfolgreichem `adapter.WritePromptAsync` und vor `Zugestellt` auf | umgesetzt |
| Orchestrierung/MCP | `OrchestrationExecutionGateway.SendPromptAsync` meldet erst nach bestätigtem `Handover` `true`, zeichnet dann auf und behandelt fehlende Session, Transportfehler und synchrone Busy-Ablehnung als `false`; MCP bildet `false` weiterhin als retrybaren `INTERNAL_ERROR` statt `delivered` ab | umgesetzt |
| Ausschluss technischer Pfade | Kein Recorder-Zugriff im Session-Inneren, in SCM-Adaptern/Proben oder `WriteInputAsync`; Ausgaben, Heartbeats und Laufende haben keinen Aktivitätsaufrufpfad | umgesetzt |
| Migrationstest, Monotonie-, Schichten- und Negativtests | Neue SQLite-Integrationstests für Backfill/Rollback, ms-Persistenz, Concurrent-Maximum, Laufende-Stabilität und produktiven Recorder; Unit-/Integrationstests je Aufrufschicht inklusive Busy-/Fehler-/Proben-/`WriteInputAsync`-Negativen | umgesetzt |
| Dokumentation | Hilfe (`datenmodell.md`, `business-rules.md`), README und Release Notes beschreiben Semantik, Ausschlüsse und Backfill-Näherung; Sortierumstellung bleibt ausdrücklich Schritt 4 | umgesetzt |

## Akzeptanzkriterien 1–11

1. **Bestätigte Übergabe aktualisiert `LastActivityUtc`** — belegt für manuellen ACP-Pfad (`SendPrompt_ClearsInputAtHandoverNotAtTurnEnd`), Promptvorlage (`SelectPromptTemplateCommand_AcpConfirmedHandover_RecordsActivity`), Zeitsteuerung (`SendPrompt_SuccessAtHandover_TurnFailureDoesNotReschedule`), SCM (`SettingsDefaultCli_StartsTaskAndDelivers` und ACP-Zustellung), Issue-Aufbereitung (`Dispatch_Preparation_DeliversAnalysisPromptAndAppliesResult`) und Orchestrierung (`SendPromptAsync_ConfirmedHandover_RecordsActivityWithoutWaitingForTurn`, MCP-Ende-zu-Ende-Naht `SendPrompt_ConfirmedSuccessfulGatewayHandover_RecordsActivityOnce`).
2. **Ausgaben, Streaming, Heartbeats, Proben und Protokollinteraktionen aktualisieren nicht** — belegt durch `SessionUpdates_DoNotRecordActivity`, `RunLifecycleAndHeartbeat_DoNotResetOrAdvanceLastActivityUtc` sowie die SCM-ACP-Probe ohne Recorder-Aufruf.
3. **Kein Zurücksetzen beim Laufende** — `RunLifecycleAndHeartbeat_DoNotResetOrAdvanceLastActivityUtc` beendet den Lauf nach gesetztem Aktivitätswert und prüft unveränderte Persistenz.
4. **Kein Rückwärtslaufen bei konkurrierenden/verspäteten Schreibern** — `TryAdvanceLastActivityUtc_LateOlderWriter_DoesNotMoveValueBackwards` und `TryAdvanceLastActivityUtc_ConcurrentWriters_KeepsAtomicMaximum`.
5. **Upgrade ohne Datenverlust mit dokumentiertem Initialwert** — `MigrateAsync_AddWorkItemLastActivityUtc_BackfillsExistingRowsWithoutDataLoss` prüft beide Backfill-Fälle und Bestandsdaten; Rollback zusätzlich durch `MigrateAsync_AddWorkItemLastActivityUtc_CanRollbackAdditiveColumn`.
6. **Fehlgeschlagene technische Übergabe verändert den Wert nicht** — Negativtests in ACP-UI, Promptvorlage, Zeitsteuerung, beiden SCM-Pfaden, Gateway und MCP-Naht.
7. **Direkte Konsolen-Tastatur-/Paste-Eingaben verändern den Wert nicht** — `DirectConsoleWriteInput_DoesNotRecordActivity` ruft den realen `WriteInputAsync`-Pfad auf.
8. **Zeitsteuerung: bestätigte Übergabe + späterer Turn-Fehler ⇒ kein Redelivery; fehlgeschlagene Übergabe ⇒ Wiederholung** — `SendPrompt_SuccessAtHandover_TurnFailureDoesNotReschedule` und `Senderror_KeepsPlanAndWaitsOnSession`.
9. **SCM: bestätigte Übergabe bleibt `Zugestellt`; unbestätigte Übergabe wird `ZustellungUngewiss`** — generischer Pfad und Aufbereitungspfad sind positiv bzw. negativ abgedeckt; der ACP-Real-Session-Test belegt zusätzlich, dass ein späterer protokollseitiger Turn-Fehler den bereits gesetzten Zustellstatus nicht zurückdreht.
10. **Orchestrierung: nur bestätigt zugestellter `send_prompt` aktualisiert** — positive Gateway-/MCP-Naht sowie Negativabdeckung für fehlende Session, aufgabenbezogene Pause, Confirmation-Challenge und Gateway-`false`/Busy.
11. **Busy erzeugt weder Aktivität noch Zustell-/Delivered-Erfolg und bleibt wiederholbar** — Zeitsteuerung (`SendPrompt_BusyRejection_KeepsPlanWithoutPromptSentOrActivity`), SCM (`Force_BusySession_StillWaits_ThenDeliversRegularly`), Promptvorlage/manueller ACP-Pfad und Orchestrierung/Gateway/MCP sind negativ abgedeckt; die spätere erneute Übergabe ist in den Schichtentests erfolgreich.

## Planabweichungen

Keine fachlichen Abweichungen. Die Orchestrierungsaufzeichnung liegt im produktiven `OrchestrationExecutionGateway` statt zusätzlich im MCP-Werkzeugservice; das ist die im Plan benannte Gateway-Schicht und verhindert Doppelaufzeichnung. Die MCP-Tests nutzen für die Aktivitätsnachweise deshalb bewusst das produktive Gateway statt des bisherigen Fake-Gateways.

## Offene Aufgaben

Keine.
