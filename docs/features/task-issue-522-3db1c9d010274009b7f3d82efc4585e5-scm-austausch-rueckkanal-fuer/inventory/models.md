# Bestandsaufnahme: Datenmodell

## `ScmIncomingEvent`
Datei: `src/Softwareschmiede/Domain/Entities/ScmIncomingEvent.cs`

Persistenter Ereignisdatensatz (EF Core, SQLite). Für die Anforderung relevant: Es gibt **keine** Eigenschaft, die Korrekturrunden fehlerhafter Kanal-Ablagen zählen könnte — ein solcher Zähler müsste neu angelegt werden (persistierte Eigenschaft → EF-Migration erforderlich).

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Sequence` | `long` | Eingangsreihenfolge des Ereignisprozesses. |
| `Id` | `Guid` | Ereignis-ID; `eventId` in allen Kanaldateien. |
| `EventKey` | `string` | Dedup-Schlüssel des Ereignisprozesses. |
| `WorkItemId` | `Guid` | Zugeordnete Aufgabe (Wire-Feld bleibt `aufgabeId` in request.json). |
| `ObservationJson` | `string` | Persistierte Beobachtung (`ScmEventStore.JsonOptions`); dient der bitgleichen Rekonstruktion des `ScmExchangeRequest` beim Abgleich. |
| `Status` | `string` | Statusliteral aus `ScmIncomingEventStatus` (Default `Aufgenommen`). |
| `Reason` | `string?` | Warte-/Klärungsgrund; nimmt heute die `Diagnostic`-Meldung bei `VerarbeitungUngeklärt` auf. |
| `ReceivedUtc` | `long` | Empfangszeitpunkt (Unix-ms). |
| `Attempts` | `int` | Zähler der **Zustellversuche** — wird nur bei Versuchsanlage (`PrepareAsync` im Orchestrator) erhöht, nicht pro Abgleichzyklus. |
| `NextAttemptUtc` | `long?` | Frühester nächster Versuchszeitpunkt; `long.MaxValue` = harter Stopp. |
| `ErrorCode` | `string?` | Typisierte Providerfehlerart (`ScmProviderFailureKind`). |
| `LeaseOwner` / `LeaseUntilUtc` | `string?` / `long?` | Aufgaben-Lease der parallelen Verarbeitung. |
| `DeliveryAttemptId` | `Guid?` | Aktueller `ScmExchangeAttempt`; `attemptId` in allen Kanaldateien. |
| `CliRunId` | `string?` | Lauf-ID der zustellenden CLI-Sitzung (`cliRunId` im Kanal). |
| `ExchangePath` | `string?` | Pfad des Versuchsverzeichnisses `.softwareschmiede-scm-exchange/{cliRunId}/{attemptId}/`. |
| `ExchangeRestrictedWriteSidsJson` | `string?` | Serialisierte `RestrictedWriteSids` des Kanals; beim Abgleich rekonstruiert. |
| `DeliveredUtc` / `AcceptedUtc` | `long?` | Zustell-/Annahmezeitpunkt; `AcceptedUtc` steuert `AcceptanceTimeout` vs. `CompletionTimeout` in `FlagCorrelationLossIfSessionProblem`. |
| `ReadyConfirmedRunId` | `string?` | Persistierte Ready-Bestätigung. |
| `Purpose` | `string?` | Zweckkennzeichnung; `"IssueAufbereitung"` (`ScmIssuePreparationService.Purpose`) wählt `ReconcilePreparationAttemptAsync`. |
| `ForceRequestedUtc` | `long?` | Persistierte Einmal-Freischaltung („Jetzt verarbeiten"). |

## Wire-Records des Austauschprotokolls
Datei: `src/Softwareschmiede/Application/Services/ScmEventExchangeProtocol.cs` (alle Records im selben File, Zeilen 12–165)

### `ScmExchangeRequest` (Zeile 13)
Unveränderlicher Host-Auftrag; wird als `request.json` abgelegt und bei jedem Read gegen die Rekonstruktion geprüft.

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `EventId`, `AttemptId`, `CliRunId`, `WorkItemId` | `Guid` | Korrelationsfelder (`WorkItemId` → Wire-Name `aufgabeId`). |
| `Body` | `string` | Auftragstext (untrusted). |
| `EventKind` | `string` | `ScmContentKind` bzw. Purpose-Name. |
| `Repository`, `OriginUrl` | `string` | Repo-`owner/name` und Ursprungs-URL. |
| `ProtocolVersion` | `int` | Fest `= 1`. |

### `ScmExchangeAttempt` (Zeile 24)
Rungebundener Versuch: `Request` + `DirectoryPath`; abgeleitet: `RequestPath` (`request.json`), `AttachmentsPath` (`screenshots/`), `Prompt` (`BuildPrompt`), `RestrictedWriteSids`, `PromptSuffix`.

### `ScmExchangeAccepted` (Zeile 44)
Korrelierte Annahme (`accepted.json`): `ProtocolVersion`, `EventId`, `AttemptId`, `CliRunId` — keine weiteren Felder.

### `ScmExchangeAction` (Zeile 47)
CLI-Aktion (`actions/{actionId}.json`): Korrelationsfelder + `ActionId`, `Kind` (`comment`/`reaction`/`pullRequest`/`issueBodyUpdate`), `Body`, `Reaction`, `Head`, `Base`, `Title`. Fachliche Validierung in `ValidateAction`; `ActionId` muss dem Dateinamen (GUID, Format `D`) entsprechen.

### `ScmExchangeComplete` (Zeile 63)
Abschluss (`complete.json`): Korrelationsfelder + `ActionIds` (≤128, eindeutig, keine `Guid.Empty`), `NoRemoteAction`, `Reason`, `Report`, `PullRequestNumber` (>0), `Attachments` (fehlertolerant via `ScmExchangeAttachmentsConverter`). Mengenregeln werden in `ReadAsync` geprüft.

### `ScmExchangeAttachment` (Zeile 53)
`Path` + `Caption` — deklarierte Nachweis-Datei.

### `ScmExchangeActionResult` (Zeile 142)
Hostbestätigung unter `results/{actionId}.json`: Korrelationsfelder + `ActionId`, `Success`, `RemoteId`, `Error`. Geschrieben durch `WriteResultAsync` (atomar, erfolgreiche Ergebnisse unveränderlich, Fehlerergebnisse überschreibbar). **Bisher einziger Rückkanal — benötigt zwingend eine `ActionId`.**

### `ScmExchangeMessages` (Zeile 146)
Ergebnis von `ReadAsync`: `Accepted` (`ScmExchangeAccepted?`), `Actions` (`IReadOnlyList<ScmExchangeAction>`), `Complete` (`ScmExchangeComplete?`), `Diagnostic` (`string?`). `Diagnostic` ist ein **einzelner Meldungsstring** ohne Datei-/Positionsangabe — bei jeder Kanalausnahme (`IOException`, `UnauthorizedAccessException`, `JsonException`, `ArgumentException`) werden alle anderen Felder `null`/leer und `Diagnostic` trägt `ex.Message`.

### `ScmCollectedAttachment` / `ScmAttachmentCollection` (Zeilen 150/153)
Ergebnis von `CollectAttachmentsAsync`: gesammelte Bilder (`FullPath`, `Name`, `ContentType`, `Caption`) und `Skipped`-Gründe.

### `ScmExchangeAccessProbe` (Zeile 156)
Separate Dateitool-Challenge (`challenge.json` → `proof.json`), kein SCM-Ereignis.

## `ScmEventOptions`
Datei: `src/Softwareschmiede/Application/Services/ScmEventOptions.cs`

Gebunden an Konfigurationssektion `ScmEvents` (`App.xaml.cs:223`); im selben File außerdem `ScmEventChangeNotifier` und `ScmEventStartupGate`.

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `PollInterval` | `TimeSpan` | Remoteabfrage-Abstand, Default 60 s (nicht der 2-s-Kanaltakt). |
| `AcceptanceTimeout` | `TimeSpan` | Frist für korrelierte Annahme, Default 2 min; wirkt nur zusammen mit Sitzungs-Korrelationsverlust (`FlagCorrelationLossIfSessionProblem`). |
| `CompletionTimeout` | `TimeSpan` | Frist für korrelierten Abschluss, Default 30 min; gleiche Bedingung. |

Eine Option für die Maximalzahl von Korrekturrunden existiert nicht.
