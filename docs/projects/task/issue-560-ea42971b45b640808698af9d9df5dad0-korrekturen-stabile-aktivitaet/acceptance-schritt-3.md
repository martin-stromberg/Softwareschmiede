# Abnahmeprüfung – Entwicklungsschritt 3

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

Keine.

## Hinweise

### Prüfumfang und Fundstellen

Geprüft gegen `git diff task/issue-560-ea42971b45b640808698af9d9df5dad0-korrekturen-stabile-aktivitaet...HEAD` (Commit `c43a0141`) sowie die vollständigen Quelldateien, nicht nur Planungsartefakte. Eigenständige Build-/Testläufe wurden gemäß Vorgabe nicht ausgeführt (parallele Lanes des Hauptagenten); die committed `test-results.md` wurde als Hinweis herangezogen, alle Aussagen aber am Code selbst verifiziert.

### Akzeptanzkriterien im Einzelnen

1. **Aktualisierung zum Übergabezeitpunkt, nicht Klick/Turn-Ende (AK 1):** Alle fünf Aufrufschichten awaiten `CliPromptSubmission.Handover` und rufen den Recorder erst danach — manueller ACP-UI-Pfad (`AcpSessionViewModel.cs:235-250`, Aufzeichnung außerhalb des Übergabe-Catchs, Leerung des Eingabefelds nicht von der Persistenz verzögert), Promptvorlage (`TaskDetailViewModel.cs:973-978`), Zeitsteuerung (`PromptScheduleDispatchService.cs:441-466`), SCM generisch und Issue-Aufbereitung (`ScmEventOrchestrator.cs:435-441` und `:936-941`), Orchestrierungs-Gateway (`IOrchestrationExecutionGateway.cs:87-109`). Der Zeitstempel wird im Recorder erst beim Aufruf per `TimeProvider` genommen (`WorkItemActivityRecorder.cs:21`). Kein Aufrufpfad am Turn-Ende; `ObserveTurnCompletionAsync` hat keinerlei Rückwirkung.
2. **Ausgaben/Proben/Protokollereignisse ausgenommen (AK 2):** Der Recorder ist eine eigene Schnittstelle ohne Aufrufpfad aus dem Session-Innern. Die SCM-Zugriffsproben (`ScmPromptSessionAdapter.cs:255`, `ScmAcpPromptSessionAdapter.cs:227`) nutzen zwar denselben technischen Kanal, laufen aber adapter-intern am Orchestrator-Recorder-Aufruf vorbei; die SCM-Korrektur-Infrastruktur arbeitet ausschließlich dateibasiert über `error.json` (`ScmEventOrchestrator.cs:1378-1405`) ohne jeden Prompt-Schreibvorgang. Negativtests: `SessionUpdates_DoNotRecordActivity`, ACP-Proben-Test mit Count 0 auch nach asynchronem Probe-Abschluss.
3. **Kein Zurücksetzen beim Laufende (AK 3):** Kein Schreibpfad außer `TryAdvanceLastActivityUtcAsync` berührt das Feld; `RunLifecycleAndHeartbeat_DoNotResetOrAdvanceLastActivityUtc` belegt Laufstart/Heartbeat/Laufende ohne Änderung.
4. **Atomare Monotonie (AK 4):** `WorkItemService.TryAdvanceLastActivityUtcAsync` (`WorkItemService.cs:1018-1044`) ist ein einzelnes bedingtes `ExecuteUpdateAsync` mit Prädikat `NULL oder persistierter Wert < neuer Wert` — kein Read-Modify-Write, datenbankatomar, prozessübergreifend sicher; Unix-ms-Normierung per `ToUnixTimeMilliseconds`/`FromUnixTimeMilliseconds` entsprechend der DbContext-Konvention. Integrationstests belegen verspätete ältere Schreiber, zwölf konkurrierende DbContexts und Sub-ms-Normierung.
5. **Migration/Backfill (AK 5):** Additive nullable Spalte, Backfill-SQL `COALESCE("LetzterCliStartUtc", "ErstellungsDatum")` mit dokumentierter Näherung im Migrationskommentar und in `business-rules.md`; Migrationstest fährt den Altstand gezielt bis zur Vorgängermigration an, prüft beide Backfill-Fälle und Datenerhalt per Roh-SQL, plus Downgrade-Test. Entspricht dem erprobten `MigrationTestSql`-Muster.
6. **Fehlgeschlagene Übergabe ohne Aktivität (AK 6):** Synchrone Vertragsablehnung und fehlerhafter Handover-Task erreichen in allen Schichten den Recorder nicht (Ausnahme- bzw. Rückgabe-`false`-Pfade liegen vor dem Recorder-Aufruf). Negativtests in jeder Schicht vorhanden.
7. **Direkte Konsoleneingaben ausgenommen (AK 7):** `WriteInputAsync`/`MarkInputActivity` besitzen keinen Recorder-Pfad (Grep-Verifikation über den gesamten Produktivcode); `DirectConsoleWriteInput_DoesNotRecordActivity` als Negativtest der fachlichen Grenze.
8. **Zeitsteuerung (AK 8):** Plan-Löschung/`PromptSent`/Protokollierung erfolgen direkt nach bestätigter Handover (`PromptScheduleDispatchService.cs:458-470`); Fehler- und Busy-Pfade geben `false` zurück und erhalten die Wiederholungslogik. Tests `SendPrompt_SuccessAtHandover_TurnFailureDoesNotReschedule`, `SendPrompt_BusyRejection_KeepsPlanWithoutPromptSentOrActivity`, `Senderror_KeepsPlanAndWaitsOnSession` decken alle drei Fälle inkl. Nachzustellung ab.
9. **SCM Zugestellt/ZustellungUngewiss (AK 9):** `Zugestellt` wird nach erfolgreichem Adapter-Rücklauf (der intern die Handover awaitet) gesetzt, Ausnahmen führen zu `ZustellungUngewiss`; Turn-Fehler nach bestätigter Übergabe ändern den Status nicht (ACP-Test `Dispatch_AcpRealSessionPromptError_AfterAcceptanceTimeout...` verifiziert Statusverbleib und Aktivität). Auf dem Issue-Aufbereitungspfad stellvertretend positiv und negativ abgesichert.
10. **Orchestrierungs-MCP (AK 10):** Gateway liefert `true` erst nach bestätigter Handover und zeichnet außerhalb des Übergabe-Catchs auf; MCP bildet `false` als retrybaren `INTERNAL_ERROR` ab, `delivered` nur bei `true`; `NOT_RUNNING`/Pause/Confirmation-Challenge erreichen den Gateway-Pfad gar nicht (`OrchestrationMcpToolService.cs:920-967`). Tests laufen über die reale Naht MCP → produktives Gateway → Session → Recorder.
11. **Busy-Ablehnung schichtübergreifend (AK 11):** Vertragsseitige synchrone Ablehnung erzeugt in keiner Schicht Aktivität oder Zustellerfolg: UI (Text bleibt erhalten, keine Aufzeichnung), Promptvorlage, Zeitsteuerung (Plan bleibt, kein `PromptSent`), Orchestrierung (kein `delivered`), SCM (kein `Zugestellt` — Busy wird überwiegend schon per Ready/Busy-Vorprüfung verhindert, `Force_BusySession_StillWaits_ThenDeliversRegularly` belegt Busy ohne neue Aktivität und spätere reguläre Zustellung).

### Entwurfsentscheidung Best-effort-Persistenz

Die interne Fehlerprotokollierung ohne Propagation (`WorkItemActivityRecorder.cs:38-48`) wurde kritisch geprüft und ist tragfähig: Im ordnungsgemäßen Datenbankzustand erfolgt die Persistenz verbindlich und atomar (synchron awaitetes `ExecuteUpdateAsync` im frischen Scope je Aufruf), Fehler werden per `LogError` sichtbar protokolliert, und die Alternative (Propagation) würde bestätigte Zustellungen nachträglich entwerten und Doppelzustellungen riskieren. Der Schnittstellenvertrag dokumentiert die Regel verbindlich für Implementierungen.

### Nicht-blockierende Restrisiken / Beobachtungen

- Die SCM-Schicht besitzt keinen eigenen Test, der die *synchrone* vertragsseitige Busy-Ablehnung (in-flight-Race trotz Vorprüfung) stimuliiert; abgedeckt ist sie faktisch durch die identische Fehlerbehandlung: Synchroner Vertrags-Reject und asynchroner Transportfehler laufen im Adapter/Orchestrator durch dieselbe Ausnahmebehandlung (`ZustellungUngewiss`, keine Aktivität), die `Dispatch_FailedHandover_MarksDeliveryUncertainWithoutActivity` auf beiden SCM-Pfaden prüft, und die Busy-Vorprüfung ist zusätzlich durch `Force_BusySession` belegt. Eine verhaltenswirksame Lücke entsteht daraus nicht.
- Der Recorder-Aufruf im `ScmEventOrchestrator` liegt lexikalisch innerhalb des `try`, dessen `catch` `ZustellungUngewiss` setzt. Das ist nur sicher, weil der Schnittstellenvertrag Nicht-Propagation zwingend vorschreibt; eine künftige vertragsbrüchige Implementierung würde den Zustellstatus verfälschen. Aktuell vertrags- und implementierungskonform.
- Der Aktivitätszeitpunkt ist der Aufrufzeitpunkt unmittelbar nach Handover-Bestätigung in dieser Anwendung (kein externer Agenten-Zeitstempel) — entspricht der Anforderung und ist dokumentiert.
- Der Backfill kann reine CLI-Starts ohne Prompt enthalten; dies ist die ausdrücklich geforderte, dokumentierte Näherung (Vorgehensentscheidung 5).
- Die committed `test-results.md` weist 3519/3522 erfolgreiche Unit-Tests (3 plattformbedingte, nicht änderungsbezogene Skips) und 484/484 erfolgreiche Integrationstests bei sauberem Build und `dotnet format`-Verify aus; die Testarchitektur (echte SQLite-Migrationen, produktive MCP-Gateway-Naht statt Fake) wurde stichprobenartig verifiziert und ist belastbar. Die unabhängige Bestätigung durch die parallel laufenden Lanes des Hauptagenten steht noch aus.

### Dokumentation der Aktivitätsgrenze

`docs/help/aufgaben/business-rules.md` (neuer Abschnitt „Persistente Aktivitätserfassung") und `datenmodell.md` beschreiben korrekt und vollständig: Aktualisierung ausschließlich anwendungsvermittelter Übergaben nach bestätigtem `Handover`, ausdrücklicher Ausschluss direkter Tastatur-/Paste-Eingaben (`WriteInputAsync`), Proben, Korrektur-Steuerinteraktionen, fehlgeschlagener/abgelehnter Übergaben und Protokollereignisse; Monotonie, Unix-ms-Genauigkeit, Backfill-Näherung inklusive ihrer Grenzen. XML-Kommentare an `WorkItem.LastActivityUtc`, `IWorkItemActivityRecorder` und `TryAdvanceLastActivityUtcAsync` sind konsistent.
