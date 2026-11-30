# Tasks: SCM-Ereignis manuell in die Verarbeitung erzwingen (Issue #471)

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Datenmodell | `ForceRequestedUtc` (`long?`) auf `ScmIncomingEvent` hinzufügen | Offen | — |
| 2 | Datenmodell | EF-Migration `AddScmEventForceRequested` erzeugen (`ScmIncomingEvents.ForceRequestedUtc`, nullable `INTEGER`) inkl. Snapshot-Aktualisierung | Offen | — |
| 3 | Logik | Konsum-Block in `ScmEventOrchestrator.DispatchCoreAsync` einbauen: `ForceRequestedUtc` lesen/nullen + `LogEntryType.SystemMessage`-Protokolleintrag mit überstimmtem `Reason` (nach `Abgebrochen`-Check, vor `Purpose`-Routing) | Offen | — |
| 4 | Logik | `forced`-Guards in `DispatchCoreAsync`: Vorgänger-`Sequence`-Prüfung, `BlockReason` (beide Stellen), `CheckAndReserveStartSlotAsync` (Start ohne Reservierung), `TryGetPendingStabilityDeadlineUtc`, defensive `NextAttemptUtc`-Absicherung | Offen | — |
| 5 | Logik | `DispatchPreparationAsync` um Parameter `forced` erweitern und Guards auf `NextAttemptUtc`, `BlockReason` (beide Stellen), Startplatz-Reservierung, Stabilisierungsfrist setzen (Schalter/Lebendprüfungen unverändert) | Offen | — |
| 6 | Logik | Pausen-Rückstufung aus `CancelAsync` in private Hilfsmethode extrahieren (verhaltensneutral) | Offen | — |
| 7 | Logik | `ForceFromQueueAsync(eventId, select, ct)` nach `OpenFromQueueAsync`-Vorbild implementieren: Sperre+Lease, Vorprüfung ohne `BlockReason`, `select`-Callback, Mutation (`ForceRequestedUtc`, `NextAttemptUtc = null`, Status-Rücksetzung `Verzögert`/Klärungsstati ohne Versuch → `Aufgenommen`, Direktiven-Pausen-Rückstufung), `DispatchCoreAsync` mit `existingOwner` | Offen | — |
| 8 | UI | `CanForce`-Ctor-Parameter auf `ScmEventQueueItem` ergänzen und in `From` berechnen (`!IsFinal && DeliveryAttemptId is null && !(task entfernt/beendet/archiviert)`) | Offen | — |
| 9 | UI | `select`-Callback aus `OpenAsync` in geteilte private Methode extrahieren (lebende Sitzung → Bestätigung, sonst Plugin-Auswahl + Projekt-Standard) | Offen | — |
| 10 | UI | `ForceCommand` + `ForceAsync` im `ScmEventQueueViewModel`: `ConfirmDialog` mit überstimmtem `Reason`, Aufruf `ForceFromQueueAsync` | Offen | — |
| 11 | UI | Button „Jetzt verarbeiten…" (`ScmEventForce`, `CanForce`-Visibility, Tooltip) in `ScmEventQueueView.xaml` einfügen | Offen | — |
| 12 | Tests | Orchestrator-Unit-Tests für Force-Pfad: Hard-Stop, Vorgänger, Pause, Limit, Stabilisierung, `Verzögert`-Rückstufung, Verbrauch-Einmaligkeit, Protokolleintrag | Offen | — |
| 13 | Tests | Orchestrator-Unit-Tests für nicht überstimmbare Gates: `UndeliverableReason`, `CanWrite`/`AlreadyReactedRejection`, TrustPrompt/`IsBusy`/Kanalprobe, „andere CLI", Aufbereitungs-Schalter | Offen | — |
| 14 | Tests | `ScmEventQueueViewModelTests`: `CanForce`-Matrix, Dialog-Abbruch ohne Wirkung, bestätigter Aufruf | Offen | — |
| 15 | Tests | Neue Datei `ScmEventDispatchTests_Force.cs` (IntegrationTests): Limit-/Vorgänger-Umgehung, Flag-Überdauerung bis Konsum via Poll | Offen | — |
| 16 | E2E-Tests | Force-Schritte (Happy Path, Dialog-Abbruch, `CanForce`-Sichtbarkeit) in `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` integrieren | Offen | — |
| 17 | Verifikation | Voller Build `dotnet build Softwareschmiede.slnx` + reguläre Test-Lanes (`Softwareschmiede.Tests` `Category!=OsInterface`, `Softwareschmiede.IntegrationTests`, `Softwareschmiede.StatusServer.Tests`) synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` | Offen | — |
