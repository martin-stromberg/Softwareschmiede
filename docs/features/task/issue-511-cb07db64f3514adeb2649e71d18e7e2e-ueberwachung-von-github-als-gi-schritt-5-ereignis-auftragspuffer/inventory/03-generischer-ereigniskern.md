# 3. Generischer Ereigniskern – Ist-Stand

**Ja, der im Requirement genannte „generische Ereigniskern" existiert** und ist die
zentrale SCM-Verarbeitungspipeline der Desktop-App. Er ist provider-neutral angelegt
(GitHub und BitBucket nutzen denselben Weg).

## Bestandteile

### Persistente Entitäten (`src/Softwareschmiede/Domain/Entities/`)

| Entität | Zweck |
|---------|-------|
| `ScmIncomingEvent.cs` | Persistentes Eingangsereignis: `EventKey` (Dedup), `WorkItemId`, `ObservationJson` (unveränderlicher Ursprung), `Status`, `ReceivedUtc`, Retry-Felder (`Attempts`, `NextAttemptUtc`, `ErrorCode`), Lease-Felder (`LeaseOwner`, `LeaseUntilUtc`), Zustellungskorrelation (`DeliveryAttemptId`, `CliRunId`, `DeliveredUtc`, `AcceptedUtc`), Antwortkanal-Felder (`ExchangePath`, `ExchangeErrorJson`, `ExchangeCorrectionCount`), `Purpose` (z. B. interne `IssueAufbereitung`), `ForceRequestedUtc` |
| `ScmIncomingEventStatus.cs` | Verbindliche Statuskonstanten: `Aufgenommen`, `Verzögert`, `Wartend`, `ZustellungVorbereitet`, `Zugestellt`, `ZustellungUngewiss`, `InBearbeitung`, `VerarbeitungUngeklärt`, `Verarbeitet`, `Abgebrochen` — samt den Freigabelisten `NonBlocking`, `StartSlotFreeing`, `NeedsManualClarification`. **Deutlich feiner** als das im Issue geforderte `Pending/Running/Completed/Failed` (relevant für offene Frage 4 des Requirements) |
| `ScmContentSnapshot.cs` | Versionsstand je Inhalt (`ContentKey`/`BodyHash`/`Revision`), Dedup-Grundlage |
| `ScmObservationCheckpoint.cs` | Watermark/Fehlerzustand je Abrufquelle |
| `ScmOutgoingAction.cs` | Outbox für Remote-Antworten: deterministische `Id` (SHA-256 über `eventId:purpose`), `Purpose`, `RequestJson`, `Status` („Pending" u. a.), `RemoteId`, Retry-Felder |
| `ScmTaskLease.cs` | Aufgaben-Lease: `WorkItemId` (PK), `Owner`, `ExpiresUtc` |

DbSets in `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs` Z. 94–102.

### Generisches SCM-Wertobjektmodell (`src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs`)

Provider-neutrale Records: `ScmEventRepository` (mit `ProviderPrefix`, `Host`,
`RepositoryId`, `NumericRepositoryId`, Viewer-Identität, `ScmAccountMode`),
`ScmEventReference`, `ScmEventObservation` (inkl. `ContentKey`/`EventKey`),
`ScmEventTrigger`, `ScmEventBatch`, `ScmEventReadRequest`, `ScmNotification`,
`ScmAssignment`, Antwortseite `ScmResponseKind`/`ScmResponseRequest`/`ScmResponseResult`,
`ScmProviderException`. **Der Host verarbeitet nur dieses Modell — keine
provider-spezifischen Payloads.**

### Services (`src/Softwareschmiede/Application/Services/`)

| Service | Zeilen | Rolle |
|---------|--------|-------|
| `ScmEventStore.cs` | 242 | Atomare Inboxaufnahme (`AcceptBatchAsync`, eine Transaktion für Batch+Checkpoint), Retry-Planung (`RetryAt`), **instanzübergreifende Aufgabenleases** (`ClaimTaskAsync`/`RenewTaskAsync`/`ReleaseTaskAsync`, ca. Z. 200–215), Klärungsabfragen |
| `ScmEventOrchestrator.cs` | 1399 | Zustellung der Ereignisse an CLI-Sitzungen, lease-gebundene Queue-Aktionen (`RunInTaskLeaseAsync`, ca. Z. 87–120), Lease-Erneuerung mit Verlusterkennung (Z. 1281–1291), Dispatch unter `ScmTaskCoordinator`-Sperre |
| `ScmEventMonitoringService.cs` | 411 | Poll-Zyklus (siehe Detaildatei 02) |
| `ScmEventValidationService.cs` | 143 | Trigger-/Akteursvalidierung |
| `ScmEventOutbox.cs` | 94 | Versand der `ScmOutgoingAction` über `IScmEventResponder` mit Reconcile |
| `ScmEventExchangeService.cs` / `ScmEventExchangeProtocol.cs` | 35/867 | Dateibasierter Antwortkanal (response.json/error.json) zwischen CLI-Prozess und Host |
| `ScmEventExecutionLimitService.cs` | 249 | Ausführungsbegrenzung/Startplätze |
| `ScmEventTaskResolver.cs` | 205 | Zuordnung von Ereignissen zu Aufgaben |
| `ScmTaskCoordinator.cs` | 29 | Prozessweite Aufgabensperre (Semaphore je WorkItem, AsyncLocal-Besitz) |
| `ScmEventOptions.cs` | 34 | PollInterval 60 s, AcceptanceTimeout 2 min, CompletionTimeout 30 min, MaxResponseCorrectionRounds 3; `ScmEventChangeNotifier`, `ScmEventStartupGate` (hält Dienste bis nach der DB-Migration an) |

### Charakteristika des Kerns

- **Ereignisidentität**: `EventKey = ContentKey/Revision/BodyHash` — inhalts- und
  versionsbasiert, provider-neutral aufgebaut (`provider/host/repo/...`). Die im Issue
  geforderte „konsistente Ereignisidentifikation über beide Eingangswege" müsste sich
  an diesem Schlüssel messen.
- **Leases sind bereits instanzübergreifend**: `ClaimTaskAsync` nutzt einen
  SQLite-UPSERT mit Ablaufbedingung (`ON CONFLICT … DO UPDATE … WHERE ExpiresUtc < now
  OR Owner = owner`) — atomar auch über mehrere App-Instanzen hinweg, sofern sie
  dieselbe Datenbank nutzen.
- **Interne Ereignisse**: `Purpose`-Markierung (z. B. `IssueAufbereitung`) erzeugt eigene
  Ausführungspfade — ein vorhandenes Muster für Sonderherkünfte.
- Der Eingangsweg in den Kern ist heute ausschließlich `ScmEventStore.AcceptBatchAsync`
  mit einem **vollständig gelesenen Batch** samt Checkpoint — d. h. das Modell ist auf
  Pull/Watermark zugeschnitten, nicht auf Push-Einzelereignisse.
