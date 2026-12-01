# Bestandsaufnahme: Logik

## `ScmEventExchangeProtocol`
Datei: `src/Softwareschmiede/Application/Services/ScmEventExchangeProtocol.cs` (Singleton, `App.xaml.cs:233` / `ScmTestServices.cs:46`)

DB-unabhängiger Dateitransport des SCM-Antwortkanals. Konstanten: `DirectoryName = ".softwareschmiede-scm-exchange"`, `MaximumMessageBytes = 1 MiB`, `ScreenshotsDirectoryName = "screenshots"`, Attachments-Limits (10 MiB/Datei, 16 Dateien, 32 Deklarationen, 1000/100/1024 Zeichen). Instanzzustand: `_lastReads` (`ConcurrentDictionary<string,string>` — SHA-256 je Datei für die Stabilitätsprüfung), `PreparationLock` (statischer `SemaphoreSlim`), `Json` (`JsonSerializerDefaults.Web`, `UnmappedMemberHandling = Disallow`, `MaxDepth = 16`).

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `PrepareAsync` | public | Git-Ausschluss, Run-/Versuchsverzeichnis mit `actions/`/`results/`/`screenshots/` privat anlegen, `request.json` atomar publizieren; wirft bei belegtem Versuch. Aufgerufen von `ScmEventOrchestrator` (Zustellpfad). |
| `ReadAsync` | public | Zentraler Kanalread (Zeile 335–380): `ValidateAttemptAsync`, dann `accepted.json`, alle `actions/*.json` (≤128, GUID-Dateiname, `Correlate`, `ActionId` = Dateiname, `ValidateAction`), dann `complete.json` (Korrelation + Mengenregeln). **Gesamter Read liegt in einem try/catch über `IOException`/`UnauthorizedAccessException`/`JsonException`/`ArgumentException` → `ScmExchangeMessages(null, [], null, ex.Message)` — einzelner `Diagnostic`-String, keine Datei-/Fehlerart-/Positionsunterscheidung.** Aufgerufen von `ReconcileAttemptAsync` und `ReconcilePreparationAttemptAsync`. |
| `WriteResultAsync` | public | `results/{actionId}.json` atomar schreiben (`ValidateAttemptAsync` + `Correlate`, `.tmp` + `File.Move`, `EnsureSafePath`); identisches Ergebnis wird wiederverwendet, Fehler-Ergebnis überschreibbar, Erfolg unveränderlich. **Referenzmechanismus für den neuen Fehler-Rückkanal.** Aufgerufen von beiden Abgleichspfaden. |
| `CollectAttachmentsAsync` | public | Nachweis-Bilder deklariert + aus `screenshots/` einsammeln; niemals abschlusskippend, alle Restfälle in `Skipped`. |
| `BuildPrompt` | public static | Einzeiliger JSON-Prompt: `instruction` (Ablauf: requestPath lesen → accepted.json → actions/*.json, auf results warten → complete.json mit report/noRemoteAction/pullRequestNumber/attachments), `request`, `requestPath`, `attachmentsPath`, `acceptedSchema`, `actionSchema`, `completeSchema`, optional `promptSuffix`. **Kein Hinweis auf einen Fehler-Rückkanal.** |
| `PrepareAccessProbeAsync` / `ReadAccessProbeAsync` / `BuildAccessProbePrompt` | public | Separater Dateitool-Probe-Kanal (`challenge.json`/`proof.json`), kein SCM-Ereignis. |
| `ReadStableAsync<T>` | private | Zwei-Lese-Stabilitätsprüfung je Datei: nur bei zwei identischen SHA-256-Beobachtungen wird deserialisiert; erst dann wirft `JsonException` bzw. „Leere JSON-Nachricht" (`IOException`). Fehlende Datei → `null` + Hash-Verwerfung. |
| `Correlate` | private static | `IOException` bei `ProtocolVersion != 1` oder abweichenden `eventId`/`attemptId`/`cliRunId`. |
| `ValidateAction` | private static | `IOException` bei unbekannter/unvollständiger `Kind` (`comment`, `reaction` mit Emoji-Whitelist, `pullRequest` mit `SafeBranch`, `issueBodyUpdate`). |
| `ValidateAttemptAsync` / `ValidateRequest` | private static | Request-Integrität + Kanalpfad-Prüfung + `request.json`-Bitgleichheit; `IOException`/`ArgumentException` bei Verletzung. **Host-Integrität — vom Rückkanal-Scope ausgeschlossen.** |
| `ReadBoundedAsync` / `WriteNewAsync` | private static | Größenlimit-Lesen (≤1 MiB, In-flight-Änderungsprüfung) / exklusives Anlegen. |
| `EnsureSafePath` / `CreatePrivateDirectory` / `VerifyPrivateDirectory` / `PrepareRunDirectoryAsync` / `EnsureGitExcludedAsync` / `GitAsync` | private/public static | Symlink-/Reparse-Verbot, private ACLs + `RestrictedWriteSids`, `.channel-v1`-Ownership-Marker, `info/exclude`-Regel. **Kanal-Sicherheitsgrenzen — vom Rückkanal-Scope ausgeschlossen.** |
| Attachments-Helfer (`TryCollectAttachmentAsync`, `AttachmentContentType`, `HasImageSignature`, `SanitizeAttachmentName`, `SanitizeSkippedPath`) | private static | Bildsignatur, Größen-/Namenslimits, Sanitizing. |

Publizierte/abonnierte Events: keine (reine Datei-API).

## `ScmExchangeAttachmentsConverter`
Datei: `src/Softwareschmiede/Application/Services/ScmEventExchangeProtocol.cs` (Zeile 74–139, `internal sealed`)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Read` | public override | Fehlertolerantes Lesen des `attachments`-Feldes: strukturell falsche Werte werden zu nicht verwertbaren Deklarationen statt `JsonException` — Ausnahme zur strikten Kanal-Serialisierung. |
| `Write` | public override | Gegenstück-Serialisierung. |
| `ReadEntry` | private static | Einzeleintrag: nur `path`/`caption` als Strings, alles andere übersprungen. |

## `ScmEventOrchestrator`
Datei: `src/Softwareschmiede/Application/Services/ScmEventOrchestrator.cs` (Scoped, `App.xaml.cs:236`)

Gemeinsamer Dispatch für Polling und Queue-Bedienung. Konstanten: `DeliveryStabilityPeriod = 10 s`, `AssigneePromptPrefix`.

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `DispatchDueEventsAsync` | public | Fälligkeitsscan + `ScmDispatchPriority`-Ordnung; ruft `DispatchAsync` je Ereignis in eigenem Scope. Aufgerufen vom `ScmEventMonitoringService`-Poll und `ScmStartCheckService`. |
| `DispatchAsync` | public | Einstieg je `eventId` unter `ScmTaskCoordinator`-Aufgabensperre → `DispatchCoreAsync`. Zusätzlich aufgerufen von `ScmEventExchangeService.RunOnceAsync` (2-s-Takt für begonnene Versuche). |
| `DispatchCoreAsync` | private | Zustell-/Abgleichspfad: Lease, Cancel-Check, Purpose-Verzweigung (`DispatchPreparationAsync`), Hostaktionen nachholen, dann **bei `DeliveryAttemptId != null` → `ReconcileAttemptAsync`** mit catch für `ScmActionIdCollisionException` und `IOException`/`UnauthorizedAccessException`/`JsonException` → `VerarbeitungUngeklärt`; sonst Zustellung (Session, Bereitschaft, Stabilisierungsfrist, `CheckExchangeAccessAsync`, `PrepareAsync`, `WritePromptAsync`). |
| `ReconcileAttemptAsync` | private (Zeile 610–718) | **Haupt-Abgleich:** rekonstruiert `ScmExchangeAttempt` aus `ExchangePath`/`CliRunId`/`ExchangeRestrictedWriteSidsJson` + `PromptBody(observation)`; `exchange.ReadAsync`. **`messages.Diagnostic != null` → sofort `VerarbeitungUngeklärt` mit `Reason = messages.Diagnostic` (Zeile 622–626).** Danach: `Accepted` → `AcceptedUtc`, `InBearbeitung`; je `action` → Outbox `ai:{actionId}` + `ExecuteAsync` + `WriteResultAsync` (Kollision/Outbox-Fehlschlag → `VerarbeitungUngeklärt`); `Complete` + Mengenprüfung → `Verarbeitet` + `CollectAttachmentsAsync` + `attachments`-Hostaktion; `PullRequestNumber` → `LinkReportedPullRequestAsync`; `ZustellungVorbereitet` → `ZustellungUngewiss`; `FlagCorrelationLossIfSessionProblem`; `SaveChangesAsync`. |
| `ReconcilePreparationAttemptAsync` | private (Zeile 994–1153) | Aufbereitungs-Abgleich (`Purpose = IssueAufbereitung`): gleiche Attempt-Rekonstruktion mit `ScmIssuePreparationPrompt.Build`; **`messages.Diagnostic != null` → `VerarbeitungUngeklärt` mit `Reason` (Zeile 1009–1013).** Aktionen nur `issueBodyUpdate`/`comment` (Kommentar-Schalter hostseitig; andere Kinds → `VerarbeitungUngeklärt` + Fehler-`WriteResultAsync`); Abschlusskriterium ≥1 `IssueBodyUpdate` (+ Kommentar bei aktivem Schalter); `noRemoteAction` → `Verarbeitet`; Zwischenzeitlich geschlossenes Issue → Fehler-Results + `Verarbeitet`. |
| `DispatchPreparationAsync` | private | Zustellpfad der Aufbereitung (Spiegel von `DispatchCoreAsync` mit eigenem Prompt, Schaltern und Issue-Leseprüfungen); catch-Blöcke analog. |
| `FlagCorrelationLossIfSessionProblem` | private | `Zugestellt`/`InBearbeitung` + fehlende/tote/fremde Sitzung → `VerarbeitungUngeklärt`; `AcceptanceTimeout`/`CompletionTimeout` nur als Hinweistext. |
| `LinkReportedPullRequestAsync` | private | `pullRequestNumber`-Verknüpfung via `PullRequestReferenceService`, dedupliziert. |
| `EnsureHostActionAsync` | private | Hostaktionen (`receipt`, `waiting`, `attachments`) über `outbox.EnsureAsync`; `ScmActionIdCollisionException` → `VerarbeitungUngeklärt`. |
| `WaitAsync` / `WaitWithCommentAsync` / `MarkUndeliverableAsync` | private | `Wartend` (+ optionaler `waiting`-Kommentar) bzw. `VerarbeitungUngeklärt` mit `NextAttemptUtc = long.MaxValue`. |
| `MutateAndDispatchAsync` / `RunInTaskLeaseAsync` | private | Lease-Gerüst für Queue-/Bedienaktionen. |
| `OpenFromQueueAsync` / `ForceFromQueueAsync` / `RetryAsync` / `ConfirmReadyAsync` / `ResendAsync` / `CancelAsync` / `ActivateForOpenAsync` | public | Bedienaktionen der Ereignis-Queue — alle enden im selben `DispatchCoreAsync`/`Reconcile`-Pfad; `ResendAsync` setzt `DeliveryAttemptId`/`ExchangePath` zurück (neuer Versuch verbraucht `Attempts`). |
| `PromptBody` / `BackstepDelayPauseAsync` / `IsCancelledAsync` / `BlockReason` / `UndeliverableReason` / `RemovedTaskUndeliverableReason` / `QueueClaimConflict` / `RenewLeaseAsync` / `TryGetPendingStabilityDeadlineUtc` / `LogPreparationErrorAsync` | private | Hilfslogik: Auftragstext-Rekonstruktion (assign-Präfix, bitgleich zu request.json), Verzögerungs-Rückstufung, Abbruch-Check, Zustell-Gates, Lease-Renewal, Stabilisierungsfrist, dedupliziertes Aufbereitungs-Fehlerlog. |

Abonnierte Events: keine. Publizierte Events: `ScmEventChangeNotifier.Notify()` (Persistenzänderungen), `ScmStartCheckTrigger.RequestStartCheck()` (terminal erreichter Status → Platzfreigabe).

## `ScmEventExchangeService`
Datei: `src/Softwareschmiede/Application/Services/ScmEventExchangeService.cs` (BackgroundService, 2-s-Takt)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `RunOnceAsync` | public override | Nach `ScmEventStartupGate` + Monitoring-Schalter: alle `ScmIncomingEvents` mit `DeliveryAttemptId != null` und Status ≠ `Verarbeitet`/`Abgebrochen` → `ScmEventOrchestrator.DispatchAsync` je Ereignis. **Der zyklische Abgleichspfad, über den eine korrigierte Ablage automatisch wieder aufgenommen wird.** |

## `ScmEventOutbox` / `ScmActionIdCollisionException`
Datei: `src/Softwareschmiede/Application/Services/ScmEventOutbox.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `EnsureAsync` | public | Outbox-Aktion persistieren; deterministische Host-IDs und `ai:`-Aktionen (AttemptId-gebunden); Kollision (anderes Event/Zweck/Inhalt) → `ScmActionIdCollisionException` → `VerarbeitungUngeklärt` (unverändert bleibender Pfad). |
| `ExecuteAsync` | public | Reconcile-before-write gegen `IScmEventResponder`; Status `Sending`/`Succeeded`/`Uncertain`/`Failed`, `NextAttemptUtc`-Backoff. |

## Verwandte, nicht änderungsbedürftige Bestandteile

- `ScmEventStore` (`src/Softwareschmiede/Application/Services/ScmEventStore.cs`): `Observation(item)` (Beobachtung rekonstruieren), `ActionId(eventId, purpose)` (deterministische Host-IDs), `RetryAt`, `JsonOptions` — wird vom Orchestrator genutzt, bleibt unberührt.
- `ScmPromptAppendix.Resolve` (in `ScmPromptAppendix.cs`): Prompt-Anhangsauflösung bei Zustellung.
- `ScmIssuePreparationPrompt.Build` (`ScmIssuePreparationPrompt.cs`): Aufbereitungs-Promptbody (bitgleiche Rekonstruktion im Abgleich).
