# Tasks: SCM-Austausch — Rückkanal für Parse-/Schemafehler an CLI-Antwortdateien

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Datenmodell | Record `ScmExchangeFileError` (File, Kind, Error, Path?, LineNumber?, BytePositionInLine?) in `ScmEventExchangeProtocol.cs` anlegen | Offen | — |
| 2 | Datenmodell | Record `ScmExchangeErrorReport` (Korrelationsfelder, `Errors`, `Round`, `Instruction`) als Wire-Typ für `error.json` anlegen | Offen | — |
| 3 | Datenmodell | `ScmExchangeMessages` um `FileErrors` (`IReadOnlyList<ScmExchangeFileError>`) erweitern | Offen | — |
| 4 | Datenmodell | `ScmExchangeAttempt` um abgeleitete Eigenschaft `ErrorPath` (`error.json`) erweitern | Offen | — |
| 5 | Datenmodell | `ScmIncomingEvent` um `ExchangeCorrectionCount` (int) und `ExchangeErrorJson` (string?) erweitern | Offen | — |
| 6 | Datenbank | EF-Migration `AddScmEventResponseCorrection` erzeugen (Spalten `ExchangeCorrectionCount`, `ExchangeErrorJson` auf `ScmIncomingEvents`) | Offen | — |
| 7 | Konfiguration | `ScmEventOptions.MaxResponseCorrectionRounds` (int, Default 3) hinzufügen | Offen | — |
| 8 | Logik | `ScmEventExchangeProtocol.ReadAsync` auf je-Datei-Fehlerisolierung umbauen (`JsonException`→`parse`, `IOException`→`schema`; kanalweite Fehler bleiben `Diagnostic`) | Offen | — |
| 9 | Logik | `ScmEventExchangeProtocol.WriteResponseErrorAsync` implementieren (`ValidateAttemptAsync` + `Correlate`, `.tmp` + `File.Move`, `EnsureSafePath`, überschreibend) | Offen | — |
| 10 | Logik | `ScmEventExchangeProtocol.ClearResponseErrorAsync` implementieren (best-effort Löschen von `error.json`) | Offen | — |
| 11 | Logik | `ScmEventOrchestrator.ReportResponseErrorsAsync` implementieren (Signaturvergleich `ExchangeErrorJson`, Zähler/Limit, `Reason`, Erschöpfung→`VerarbeitungUngeklärt`) | Offen | — |
| 12 | Logik | `ReportResponseErrorsAsync` in `ReconcileAttemptAsync` nach `ReadAsync` einbauen | Offen | — |
| 13 | Logik | `ReportResponseErrorsAsync` in `ReconcilePreparationAttemptAsync` nach `ReadAsync` einbauen | Offen | — |
| 14 | Logik | Zähler-/Signatur-Reset (`ExchangeCorrectionCount`, `ExchangeErrorJson`) an beiden `ZustellungVorbereitet`-Zuweisungen und in `ResendAsync` einbauen | Offen | — |
| 15 | Logik | `BuildPrompt`: `instruction` um Rückkanal-Dokumentation ergänzen; `errorPath`- und `errorSchema`-Envelope-Felder hinzufügen | Offen | — |
| 16 | Tests | `Read_RejectsInvalidCorrelationAndUnknownRemoteTargets` auf `FileErrors`-Semantik umstellen | Offen | — |
| 17 | Tests | `Complete_*`-Theorien (`RequiresReasonForNoAction`, `SelfExecutedRemoteActions_RequireReport`, `ReportedPullRequestNumber_IsValidated`) auf `FileErrors`-Assertions umstellen | Offen | — |
| 18 | Tests | Neue Protokolltests: `Read_InvalidAcceptedJson_ReportsParseFileError`, `Read_SchemaViolation_ReportsSchemaFileError`, `Read_InvalidActionFile_KeepsValidMessages` | Offen | — |
| 19 | Tests | Neue Protokolltests: `Read_TooManyActions_RemainsChannelDiagnostic`, `Error_WritesAndOverwritesAtomically`, `Error_ClearedAfterCleanRead`, `Prompt_DocumentsErrorChannel` | Offen | — |
| 20 | Tests | `ErrorReport_WireShape_IsStable` in `ScmEventWireCompatibilityTests` hinzufügen | Offen | — |
| 21 | Tests | `Dispatch_EmptyCompletionWithoutReportOrReason_StaysUnresolved` auf neues Verhalten (error.json + offen) umstellen | Offen | — |
| 22 | E2E-Tests | `ScmEventDispatchTests_ResponseErrors` anlegen: `Reconcile_InvalidComplete_WritesErrorFile_ThenCorrectedCompletes` | Offen | — |
| 23 | E2E-Tests | `Reconcile_InvalidAccepted_WaitsForCorrection` und `Reconcile_InvalidAction_ReportsError_NotAResult` schreiben | Offen | — |
| 24 | E2E-Tests | `Reconcile_RepeatedSameError_CountsOnce_ExhaustionEndsUnresolved` schreiben (Dedup + Limit + terminaler Reason) | Offen | — |
| 25 | E2E-Tests | `ReconcilePreparation_InvalidComplete_WaitsForCorrection` und `Reconcile_CorrectionKeepsAttempt_IntegrityStaysTerminal` schreiben | Offen | — |
| 26 | Verifikation | Vollbuild + `dotnet test` (beide stabilen Lanes, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`) + `dotnet format --verify-no-changes` | Offen | — |
| 27 | Dokumentation | `docs/help/plugins/github-ereignisse/business-rules.md`, `ereignisablaeufe.md`, `troubleshooting.md` um Fehler-Rückkanal ergänzen | Offen | — |
