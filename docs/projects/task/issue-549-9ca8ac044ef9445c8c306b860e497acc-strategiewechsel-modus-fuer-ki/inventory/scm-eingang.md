# Bestandsaufnahme: SCM-Ereigniseingang und GitHub-App/Server (Issue #549)

Untersuchungsgegenstand: ausschließlich der Ist-Stand des Ereigniseingangs (klassischer Pull-/Inbox-Weg und GitHub-App-/Work-Order-Weg) sowie die serverseitige GitHub-App-Verarbeitung. Alle Angaben belegen den Stand auf dem Branch `task/issue-549-...`. Keine Quellcodeänderungen.

## 1. Überblick über die zwei heutigen Eingangswege

### 1.1 Klassischer Weg (Inbox/Pull, `ScmObservationMode.InboxPull`)

`ScmEventMonitoringService` (`src/Softwareschmiede/Application/Services/ScmEventMonitoringService.cs`, 422 Zeilen) ist ein `PeriodicBackgroundService` mit dem Poll-Intervall aus `ScmEventOptions` (`src/Softwareschmiede/Application/Services/ScmEventOptions.cs`). Ablauf in `RunOnceAsync` (Zeile 42–322):

1. **Gates** (Zeilen 44–58): `ScmEventStartupGate`, dann Laufzeit-Schalter `GetScmMonitoringEnabledAsync` (Einstellung `scm.monitoring.enabled`), Trigger-Keyword (`scm.trigger.keyword`), Verzögerungs-Keyword (`scm.delay.keyword`), Kontomodus (`scm.monitoring.accountmode`, Enum `ScmAccountMode` in `src/Softwareschmiede.Plugin.Contracts/Domain/Enums/ScmAccountMode.cs`: `UserAccount`/`SeparateAccount`), Issue-Aufbereitung (`scm.issueaufbereitung.enabled`). Einstellungs-Schlüssel zentral in `AppSettingService` (`src/Softwareschmiede/Application/Services/AppSettingService.cs`, Zeilen 43–121).
2. **Modusprüfung pro Plugin** (Zeilen 84–93): `ScmObservationModeService.IsInboxPullReplacedAsync` (`src/Softwareschmiede/Application/Services/ScmObservationModeService.cs`) — nur für Präfix `Softwareschmiede.GitHub` und nur wenn `scm.observation.mode` = `GitHubApp` **und** die Einrichtung serverseitig als vollständig bestätigt ist, ruht der gesamte Inbox-/Pull-Abruf. Fallback-Verhalten ist konservativ (im Zweifel Pull aktiv).
3. **Referenzauflösung**: verknüpfte Referenzen aus Aufgaben (`WorkItem.IssueReference`, `WorkItem.PullRequests`) plus repository-weite Enumeration (`IScmEventSource.EnumerateReferencesAsync`) oder — im Modus `SeparateAccount` — die Notifications-Inbox des Plugins (`IScmNotificationSource`, Reasons `mention`/`assign`, `ScmNotification` in `ScmEvents.cs` Zeilen 102–113). Alias-Gruppierung über `ScmRepositoryAliasKey.CanonicalOrRaw`; Auflösungs-Checkpoints in `ScmObservationCheckpoints`.
4. **Lesen der Quellen** je Referenz und ContentKind über `source.ReadEventsAsync` (Zeilen 199–227): Issues lesen `Description` + `IssueComment`; Pull Requests zusätzlich `ReviewComment` + `PullRequestReview` (Zeilen 199–201).
5. **Aufgabenzuordnung** zweistufig regulär/zweck-markiert über `ScmEventTaskResolver.ResolveAsync` (Zeilen 256–267).
6. **Issue-Aufbereitung** (nur Enumerationskanal, nicht Inbox): `ScmIssuePreparationService.DetectAndEnqueueAsync` (Zeilen 272–278).
7. **Aufnahme**: `ScmEventStore.AcceptBatchAsync` (Zeilen 279–284).
8. **Zustellung**: `ScmEventOrchestrator.DispatchDueEventsAsync` am Ende des Zyklus (Zeile 321) plus ereignisgesteuert über `ScmStartCheckService`.

### 1.2 GitHub-App-Weg (Work-Order-Pull vom Status-Server)

Serverseitig (siehe Abschnitt 3) werden Webhooks in `ScmWorkOrders` gepuffert. Lokal holt `ScmWorkOrderPullService` (`src/Softwareschmiede/Application/Services/ScmWorkOrderPullService.cs`, 262 Zeilen) sie ab:

- `RunOnceAsync` (Zeilen 44–65): gleicher `ScmMonitoringEnabled`-Gates wie klassisch; Verbindungskontext aus `RemoteStatus*` Einstellungen + Relay-Token aus `ICredentialStore` (Zeilen 67–81). **Wichtig:** Der Dienst läuft unabhängig vom `ScmObservationMode` — er erfordert nur aktivierte Remote-Status-Anbindung und Monitoring-Schalter.
- **Lease-Modell** (Zeilen 28–39): `MaxPendingOrders = 10`, `LeaseDurationSeconds = 180`, flüchtiger In-Memory-`_tracked`-Zustand (kein persistenter Claim — nach Absturz übernimmt der Server-Lease-Ablauf).
- `PullNewOrdersAsync`/`PullNewOrderBatchAsync` (Zeilen 157–258): pending → claim → `ScmWorkOrderEventIngestionService.IngestAsync` → bei `NotApplicable` Release, sonst Nachführung bis Endmeldung (`DetermineOutcomeAsync`, Zeilen 125–155) mit `Completed`/`Failed`.
- Abschluss jeder Runde: wieder `ScmEventOrchestrator.DispatchDueEventsAsync` (Zeile 64) — **beide Eingangswege münden in denselben generischen Ereigniskern und denselben Orchestrator**.

`ScmWorkOrderPullClient` (`src/Softwareschmiede/Application/Services/ScmWorkOrderPullClient.cs`, 123 Zeilen) implementiert die HTTP-Clientseite des versionierten Pull-Vertrags (`src/Softwareschmiede.StatusContracts/ScmWorkOrderPullContracts.cs`, `ScmWorkOrderPullProtocolVersion.Current = 1`).

### 1.3 Aufnahme im generischen Kern

`ScmWorkOrderEventIngestionService` (`src/Softwareschmiede/Application/Services/ScmWorkOrderEventIngestionService.cs`, 150 Zeilen), `IngestAsync` (Zeilen 47–149):

- Ordnet den Auftrag einem lokalen, aktiven `GitRepository` über Plugin-Präfix und kanonischen Alias zu; **mehrere lokale Repositories desselben Providers/Remote sind zulässig** (`candidates`, Zeilen 65–71 — `candidates[0]` wird gewählt). Es gibt **keine technische Eindeutigkeit** Repository↔Projekt: `GitRepository` (`src/Softwareschmiede/Domain/Entities/GitRepository.cs`) trägt nur `ProjectId` als gewöhnliches Feld; im `SoftwareschmiedeDbContext` existiert kein Unique-Index auf `RepositoryUrl` (geprüft an der Entity-Konfiguration).
- **EventKey-Dedup vor jeder weiteren Verarbeitung** (Zeilen 82–87): bereits im Kern bekannte EventKeys sind abgeschlossene Dedup-Entscheidungen.
- **Repository-Rebasierung** (Zeilen 93–122): Viewer-/Konto-/Owner-Identität wird durch die lokale Auflösung ersetzt; invariant bleibt der EventKey (abgesichert durch InvalidOperationException bei Veränderung, Zeile 121).
- **Gleiche Trigger-Validierung wie klassisch**: `ScmEventValidationService.GetRejection(rebased, triggerKeyword)` (Zeile 127); nur auslösende Beobachtungen werden einer Aufgabe zugeordnet (`taskResolver.ResolveAsync`). Ein auslösender Auftrag ohne zuordenbare Aufgabe wird als `Failed` zurückgemeldet statt verworfen (Zeilen 134–143).
- Übergabe an `eventStore.AcceptPushedObservationAsync` (Zeilen 146–148) — ohne Quellen-Checkpoint/Watermark.

`ScmEventStore` (`src/Softwareschmiede/Application/Services/ScmEventStore.cs`, 322 Zeilen):

- `AcceptBatchAsync` (Pull, mit Checkpoint) und `AcceptPushedObservationAsync` (Push, ohne Checkpoint) laufen beide in `AcceptBatchCoreAsync` (Zeilen 138–241): atomare Transaktion, Snapshot-Führung je `ContentKey` (`ScmContentSnapshots`), Validierung je Beobachtung (`GetRejection`, Zeile 171), Dedup über eindeutigen `EventKey`-Index auf `ScmIncomingEvents` (Koexistenz-Rennlauf Push/Pull gelöst über SQLite-Unique-Violation, Zeilen 100–122: „zuerst gewinnt").
- Verzögerungsdirektive (`ScmDelayDirective.Parse`) wird bereits bei Aufnahme ausgewertet: Status `Verzögert`, Empfangskommentar über Outbox, Aufgabenpause (`PauseForDelayAsync`, Zeilen 195–211, 262–278).
- Aufgabenleases: `ClaimTaskAsync`/`RenewTaskAsync`/`ReleaseTaskAsync` (Zeilen 281–294, Tabelle `ScmTaskLeases`, 60-Sekunden-Leases) — instanzübergreifende Nebenläufigkeitskontrolle.

## 2. Verarbeitungskern: Orchestrator und Zustellung

`ScmEventOrchestrator` (`src/Softwareschmiede/Application/Services/ScmEventOrchestrator.cs`, 1399 Zeilen):

- `DispatchDueEventsAsync` (Zeilen 45–77): priorisierte Auswahl (`ScmDispatchPriority`: Fortsetzungen → fällige Verzögerungen → Eingangsreihenfolge), 100er-Batches, je Ereignis `DispatchAsync` in eigenem Scope.
- `DispatchAsync` (Zeilen 80–85) serialisiert je Aufgabe über `ScmTaskCoordinator.Shared` (prozessinternes Gate).
- `DispatchCoreAsync` (ab Zeile 194): Aufgabenlease, Force-Konsum („Jetzt verarbeiten", `ForceRequestedUtc`, Zeilen 211–219), Sonderpfad `Purpose == ScmIssuePreparationService.Purpose` (Zeilen 222–226), Empfangs-Reaktion „eyes" als Hostaktion bei Kommentaren (Zeilen 235–242), Outbox-Nachholung, Reconcile begonnener Versuche (`ReconcileAttemptAsync`), Vorgänger-Blockade (Zeile 273: frühere Ereignisse derselben Aufgabe müssen abgeschlossen sein), Revalidation gegen Owner-/Reaktionsregeln (Zeilen 285–305), CLI-Start/-Wiederverwendung über `AiExecutionService.GetScmPromptSession`, Plugin-Auflösung, Ausführungslimits (`ScmEventExecutionLimitService.CheckAndReserveStartSlotAsync`), Eingabebereitschafts- und Stabilisierungsprüfung (10 s, Zeile 28).
- Zustellung erfolgt über das credentialfreie Austauschprotokoll `ScmEventExchangeProtocol` (`src/Softwareschmiede/Application/Services/ScmEventExchangeProtocol.cs`): `ScmExchangeRequest` (EventId, AttemptId, CliRunId, WorkItemId, Body, EventKind, Repository, OriginUrl; `ProtocolVersion = 1`), `request.json`/`error.json`/Attachments im versuchsgebundenen Verzeichnis, korrelierte Annahme (`ScmExchangeAccepted`) und Abschluss. Das ist das im Issue erwähnte „bereits existierende lokale, credentialfreie Informationsaustauschprotokoll".
- Manuelle Eingriffe: `OpenFromQueueAsync`, `ForceFromQueueAsync` (Zeilen 121–192) mit Auswahl-Callbacks aus der UI.
- Antworten laufen über `ScmEventOutbox`/`ScmOutgoingActions` an `IScmEventResponder` (`ReconcileResponseAsync`/`ExecuteResponseAsync`; Response-Arten `Comment`, `Reaction`, `PullRequest`, `IssueBodyUpdate` — `ScmResponseKind` in `ScmEvents.cs` Zeile 77).

**Ereignisdatensatz**: `ScmIncomingEvent` (`src/Softwareschmiede/Domain/Entities/ScmIncomingEvent.cs`) mit Statusmaschine `ScmIncomingEventStatus` (`Aufgenommen`, `Verzögert`, `Wartend`, `ZustellungVorbereitet`, `Zugestellt`, `ZustellungUngewiss`, `InBearbeitung`, `VerarbeitungUngeklärt`, `Verarbeitet`, `Abgebrochen`; Freigabelisten `NonBlocking`/`StartSlotFreeing`/`NeedsManualClarification`). `Purpose` (Zeile ~91) kennzeichnet interne Ereignisse, die die Trigger-Validierung umgehen. `ObservationJson` enthält die vollständige serialisierte `ScmEventObservation` — **inklusive Originaltext (Rohdaten)**, Autor-/Editor-Identitäten, URLs.

## 3. Serverseite (StatusServer)

### 3.1 Webhook-Eingang

`GitHubWebhookEndpoints` (`server/Softwareschmiede.StatusServer/Endpoints/GitHubWebhookEndpoints.cs`):

- `POST /api/github-apps/{connectionId}/webhook`, `AllowAnonymous` — Authentizität ausschließlich über HMAC-SHA256-Signatur (`X-Hub-Signature-256`) gegen das anbindungsspezifische Webhook-Secret (`GitHubWebhookSignatureValidator.IsValid`, Zeilen 74–86). Ungültige Signatur → 401, fehlende/ungültige Header → 400, Payload-Limit 32 MiB (Zeile 10).
- Header `X-GitHub-Delivery` und `X-GitHub-Event` Pflicht, Längenbegrenzung.
- `GitHubWebhookIngestionService.StoreAsync` (`server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookIngestionService.cs`): **durable Rohablage** jeder Zustellung in `GitHubWebhookDeliveries` (DeliveryId unique = Idempotenz-Grenze, inkl. Rennlaufauflösung Zeilen 117–133), SHA-256 des Payloads. Die Transformation erfolgt **vor** der durable Annahme — unterstützte, aber fehlerhafte Payloads werfen und führen zu 5xx, damit GitHub erneut zustellt (Kommentar Zeilen 91–93). Der Work-Order wird in derselben Transaktion eingestellt; Dedup über `DeduplicationKey`/`EventVersionKey` Unique-Indizes (Zeilen 135–150).
- `GitHubInstallationWebhookProcessor` behandelt nur `installation`/`installation_repositories` (verwaltet Installations↔Repository-Zuordnung, kein fachlicher Ereigniseingang).

### 3.2 Transformer — der zentrale Engpass des Ereignisumfangs

`GitHubWebhookEventTransformer` (`server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookEventTransformer.cs`), `TransformAsync` (Zeilen 41–167):

- **Freigabe hartkodiert** im Switch (Zeilen 59–65): ausschließlich `(issues, opened)`, `(issue_comment, created)`, `(pull_request, opened)`. Alles andere → `GitHubWebhookTransformationResult.Unsupported` — wird durable als Rohbeleg gespeichert, aber **niemals** als Work-Order angelegt.
- **Wichtige Nebenbedingung**: Die Rohpayloads nicht unterstützter Ereignisse liegen bereits durable vor — eine spätere Erweiterung des Umfangs kann theoretisch auf sie zurückgreifen (kein automatischer Mechanismus vorhanden).
- Zuordnung gegen `GitHubAppInstallationStore` (Installation+Repository müssen der Anbindung zugeordnet sein, FullName-Abgleich, Zeilen 79–84).
- Erzeugt `ScmEventObservation` direkt aus dem Payload (kein Nachladen bei GitHub — Kommentar Zeilen 9–12): `issues`/`pull_request` → `ContentKind.Description`, `issue_comment` → `ContentKind.IssueComment` mit Referenzkind Issue/PullRequest je nach `pull_request`-Schlüssel im Issue-Objekt. `LastEditedAt`/`Editor*` werden nicht gesetzt (immer null). `ViewerLogin` = `"github-app"`, `ViewerId` = Installations-Id, `CanWrite: false`, `Account: UserAccount` (Zeilen 125–136). `EventType`-Kennzeichen = `"{eventType}.{action}"` (Zeile 161).
- **Erweiterungspunkt für die 13 geforderten Ereignistypen**: genau dieser Switch plus die Abbildungslogik. Für Schließ-/Zuweisungs-/Reviewer-/Security-/Actions-Ereignisse fehlen heute sowohl die Freigabe als auch passende `ScmContentKind`-/`ScmReferenceKind`-Ausprägungen — das generische Modell kennt nur `Description`/`IssueComment`/`ReviewComment`/`PullRequestReview` als Textbeobachtungen. Zustandsereignisse ohne Text (closed, assigned, reopened, workflow fehlgeschlagen) sind im aktuellen Modell **nicht abbildbar**.

### 3.3 Work-Order-Puffer und Pull-Endpunkte

`ScmWorkOrderStore` (`server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs`):

- Entität `ScmWorkOrder` (`server/Softwareschmiede.StatusServer/Scm/ScmWorkOrder.cs`): trägt u. a. `EventType` (z. B. `issues.opened`), `ReferenceKind`/`ReferenceNumber`/`ReferenceNodeId`, `EventJson` (vollständige generische Beobachtung), `EventKey`, `EventVersionKey` (ohne Body-Hash — Reconciliation-Grenze), `DeduplicationKey` = `ProviderInstallationKey + "/" + EventKey` (Zeilen 44–49).
- Status `Pending`/`Running`/`Completed`/`Failed` (`ScmWorkOrderStatus`), Lease-Modell mit atomaren SQL-UPDATEs (`TryReserveAsync`, `MarkCompletedAsync`, `ReleaseAsync`, `RecordFailureAsync` — Retry-Staffel 30 s/2 min/10 min/30 min, `MaxAttempts = 8`, `TerminalRetention = 30 Tage`).
- `ScmWorkOrderEndpoints` (`server/Softwareschmiede.StatusServer/Endpoints/ScmWorkOrderEndpoints.cs`): `GET /api/scm/work-orders/v1/pending`, `POST .../{id}/claims`, `.../claims/release`, `.../completion` — autorisiert über `RelayTokenValidator` (Relay-Token der Instanz), keine Repository-/Instanzzuordnung der Aufträge: **jede Instanz mit gültigem Relay-Token sieht alle offenen Aufträge**; die Zuständigkeitsprüfung (Repository lokal registriert?) erfolgt ausschließlich clientseitig in `ScmWorkOrderEventIngestionService` (`NotApplicable` → Release).
- `GitHubWorkOrderReconciliationService` (`server/Softwareschmiede.StatusServer/GitHub/GitHubWorkOrderReconciliationService.cs`): periodisches API-Korrektiv, das GitHub-Aktivität als webhook-äquivalente Payloads **durch denselben Transformer** abbildet und `TryAddPendingIfAbsentAsync` nutzt — jede Erweiterung des Transformers gilt automatisch auch hier. Checkpoints je Repository (`GitHubReconciliationCheckpointStore`), Scanfenster-Überlappung 5 min.

## 4. EventKinds/ContentKinds: technischer Stand vs. geforderte 13 Ereignistypen

Technisch unterstützte Ausprägungen (`ScmEvents.cs`):

- `ScmReferenceKind`: `Issue`, `PullRequest` (Zeile 10) — kein Security-Advisory-/Vulnerability-Referenztyp, kein Actions-/Workflow-Referenztyp.
- `ScmContentKind`: `Description`, `IssueComment`, `ReviewComment`, `PullRequestReview` (Zeile 13) — reine Textbeobachtungen; es existiert **kein** ContentKind für Zustandsübergänge.
- `ScmEventTrigger` (Zeilen 44–45): serialisierte Auslöseherkunft, heute nur `Reason = "assign"` (Assignee-Zuweisung auf das überwachte Konto, nicht generell) bzw. `null` für Texttrigger. Der Trigger-Mechanismus wäre prinzipiell erweiterbar (Reason/ActorId/ActorLogin/EventNodeId/OccurredAt).

Bewertung der 13 geforderten Ereignistypen (requirement.md Abschnitt 2.3):

| Gefordert | Heute im App-Weg | Heute klassisch | Lücke |
|---|---|---|---|
| Issue erstellt | ✅ `issues.opened` | ✅ Enumeration/Beschreibung | — |
| Issue-Kommentar | ✅ `issue_comment.created` | ✅ | — |
| PR erstellt | ✅ `pull_request.opened` | ✅ | — |
| PR-Kommentar (Issue-Kommentar am PR) | ✅ (Referenzkind PR abgeleitet) | ✅ | Review-Kommentare/Reviews kommen im App-Weg **nicht** an (kein `pull_request_review`/`pull_request_review_comment`-Webhook im Transformer) |
| Issue-Assignee | ❌ | eingeschränkt: nur Zuweisung **an das überwachte Konto** via Inbox/Assign-Trigger, kein generelles Ereignis | neu |
| PR-Assignee | ❌ | dto. | neu |
| PR-Reviewer-Zuweisung | ❌ | ❌ (`review_requested` wird in der Inbox sogar verworfen — siehe Filter Zeilen 390–391 des Monitoring-Service, nur `mention`/`assign` relevant) | neu |
| Issue geschlossen | ❌ | ❌ (kein Ereignis; höchstens indirekt über Enumeration nicht mehr offen) | neu |
| PR geschlossen (mit/ohne Merge) | ❌ | ❌ | neu — Merge-Flag müsste aus `pull_request.closed`-Payload (`merged`) kommen |
| Issue wiedereröffnet | ❌ | ❌ | neu |
| Security-Vulnerability erstellt | ❌ | ❌ — keinerlei Vulnerability-Modell im gesamten Repo (Grep nach `vulnerab`/`dependabot`/`check_run`/`workflow_run` ohne Produktivtreffer) | komplett neu, inkl. Referenztyp |
| Security-Vulnerability geschlossen | ❌ | ❌ | komplett neu |
| Action fehlgeschlagen | ❌ | ❌ — Workflow-Runs existieren nur als Nicht-Ereignis-API unter Benutzerkonto (siehe Hinweis in `ScmAccountMode`) | komplett neu |

## 5. Sicherheits-/Absenderprüfung und Trigger-Keyword-Logik

`ScmEventValidationService` (`src/Softwareschmiede/Application/Services/ScmEventValidationService.cs`, 143 Zeilen) — zentrale, statische Prüfung `GetRejection` (Zeilen 51–83), die **in beiden Eingangswegen identisch** bei Aufnahme und erneut bei Zustellung (Revalidation) wirkt:

- **Texttrigger-Pfad**: Keyword frei stehend (nicht zitiert; `HasFreeStandingTrigger`, Zeilen 118–130) im Benutzerkonto-Modus, Default `$Softwareschmiede` (Zeile 11); im SeparatesKonto-Modus frei stehende Erwähnung `@<ViewerLogin>`. Danach: Kontoreaktions-Dedup (`AlreadyReactedRejection` nur bei Kommentar-Arten), Owner-Prüfung (`Angemeldeter Benutzer ist nicht Repository-Owner`), Bearbeiter-Prüfung — **Identitätsvergleich über Provider-Node-IDs primär, Login nur fallback** (`SameIdentity`, Zeilen 132–136): Autor bzw. bei Edit Editor muss Repository-Owner oder vertrauenswürdiges Automatisierungskonto sein (`TrustedAutomationLogins`: `github-actions[bot]`, `app/github-actions`, Zeile 37). Eigene-Antwort-Abwehr über Marker `<!-- softwareschmiede:` (Zeile 80).
- **Assign-Trigger-Pfad** (`GetAssignRejection`, Zeilen 97–115): Beschreibung nicht leer, Zuweisender bestimmbar und im erlaubten Kreis (Owner, überwachtes Konto, Trusted-Automation); Fallback auf Texttrigger bei scheiternder Zuweisungsprüfung.
- Verzögerungs-Keyword separat (`scm.delay.keyword`, `ScmDelayDirective`).

**Bewertung für Issue #549 Abschnitt 2.5**: Der geforderte Absenderkreis (Repository-Owner, GitHub-App, andere GitHub-Automatisierungskonten) entspricht konzeptionell dem heutigen Owner-/Trusted-Automation-Kreis, ist aber **an die Keyword-/Erwähnungspflicht gekoppelt** und auf Textversionen zugeschnitten (Autor/Editor der beobachteten Textversion, nicht der Auslöser des Zustandsereignisses). Die GitHub-App selbst als Absender ist heute nicht explizit legitimiert — App-Weg-Beobachtungen tragen `ViewerLogin = "github-app"` als *lesende* Identität, der Autor bleibt der echte Nutzer. Für Zustandsereignisse braucht es eine neue, ereignisbasierte Absenderprüfung (`sender` des Webhooks), die es heute im generischen Modell nicht gibt (`ScmEventTrigger` böte mit ActorId/ActorLogin den passenden Träger, wird serverseitig aber gar nicht befüllt — der Transformer setzt kein `Trigger`).

**Verifizierbarkeit**: Im App-Weg ist die Authentizitätskette HMAC-Signatur (Server) + Installation↔Repository-Zuordnung + Node-IDs. Die Node-ID-basierte Identitätsprüfung ist verifizierbar im Sinne des Issues; Login-Fallback ist es nur schwächer.

## 6. Nebenläufigkeit, Dedup, Pause — vorhandene Bausteine

- **EventKey** (`ScmEventObservation.EventKey`, `ScmEvents.cs` Zeile 70): stabiler, inhalts- und versionsbewusster Schlüssel; Unique-Index `ScmIncomingEvents.EventKey`; serverseitig zusätzlich `DeduplicationKey`/`EventVersionKey`. Push/Pull-Koexistenz bereits gelöst („zuerst gewinnt").
- **Aufgaben-Dedup**: `ScmEventTaskResolver` mit `ScmTaskCoordinator`-Gate je Issue-Referenz (`IssueGateKey`, SHA-256 über kanonischem Source-Key), Unique-Index auf PR-Referenzschlüssel bei der Anlage, zweistufige regulär/zweck-markiert-Auswertung, `Ambiguous`/`Unassigned` als unterscheidbare Diagnosen.
- **Nebenläufigkeit je Aufgabe**: `ScmTaskCoordinator.Shared` (prozessintern) + `ScmTaskLeases` (instanzübergreifend, 60 s) + Aufgabenlease im Orchestrator; Vorgänger-Ereignis-Blockade (Sequenzordnung je Aufgabe).
- **Pausen**: `WorkItem.PausedUntilUtc` — heute automatisch über Verzögerungsdirektive gesetzt (`ScmEventStore.PauseForDelayAsync`) und manuell über `WorkItemService.SetPauseAsync`; **keine projektbezogene Pause** vorhanden (nur aufgabenbezogen).
- **Ausführungslimits**: `ScmEventExecutionLimitService` (atomare Startplatz-Reservierung, globale/Plugin-Limits).
- **Ausführungsstatus-Erkennung**: `AiExecutionService`/`IScmPromptSessionAdapter` mit `IsBusy`/`IsAlive`/Eingabebereitschaft — relevante Vorarbeit für die Sicherheitsschranke „bei laufender KI-Ausführung" (Abschnitt 2.7).

## 7. Repository↔Projekt-Zuordnung

- `GitRepository.ProjectId` ist einfaches Feld; mehrere `GitRepository`-Datensätze (auch projektübergreifend) können auf dasselbe Remote zeigen — der Alias-Gruppierungsmechanismus im Monitoring-Service ist ausdrücklich darauf ausgelegt, **alle** beteiligten lokalen Repositories zu sammeln (`localRepositories`-Dictionary, Zeilen 96/131–135). Auch die Work-Order-Ingestion nimmt eine Kandidatenliste (`candidates`). Die vom Issue geforderte technische Eindeutigkeit existiert **nicht** und wäre an zentraler Stelle (Anlage/Import von `GitRepository`) neu durchzusetzen — die Auflösungslogik selbst muss davon nicht geändert werden, da sie mit einer einelementigen Kandidatenliste weiterhin funktioniert.

## 8. Verzweigung klassisch/smart — sauberste Einsatzpunkte

Die Architektur hat einen natürlichen, bereits zweifach befahrenen Aufnahmepunkt: **alle Ereignisse durchlaufen `ScmEventStore.AcceptBatchCoreAsync`** bzw. im Push-Weg `ScmWorkOrderEventIngestionService.IngestAsync` → `AcceptPushedObservationAsync`. Die Verarbeitung danach (Trigger-Validierung, Aufgabenauflösung/-anlage, Orchestrator-Dispatch an aufgabenbezogene CLI-Sessions) ist die „klassische" Fachverarbeitung.

**Empfohlener Verzweigungspunkt (ohne Änderung der klassischen Verarbeitung):**

1. **Primär: `ScmWorkOrderEventIngestionService.IngestAsync`** — unmittelbar nach der EventKey-Dedup (Zeilen 82–87) und der Repository-Zuordnung/Rebasierung (bis Zeile 122), aber **vor** `GetRejection`/Aufgabenauflösung (ab Zeile 127). Begründung:
   - Der smarte Modus ist per Vorgabe ausschließlich GitHub-App = ausschließlich dieser Eingangsweg; der klassische Pull-/Inbox-Weg (`ScmEventMonitoringService` → `AcceptBatchAsync`) bliebe völlig unberührt.
   - Zum Verzweigungszeitpunkt liegt die normalisierte, rebasierte Beobachtung mit kanonischem EventKey und eindeutiger Repository-/Projekt-Kandidatenliste vor — genau die Daten, die die Orchestrierungs-Session benötigt (Rohdaten stehen in `ObservationJson`/der Beobachtung selbst).
   - Die Work-Order-Endmeldungslogik (`DetermineOutcomeAsync` im Pull-Service) ist an die klassische `ScmIncomingEvent`-Statusmaschine gekoppelt; für den smarten Modus ist hier eine eigene Abschlussdefinition nötig (z. B. „an Orchestrierung zugestellt"). Das ist eine bewusste Neukonstruktion, keine Änderung am Klassischen.
   - Trigger-/Keyword-Validierung und Owner-Prüfung im Sinne des klassischen Auslösers entfallen im smarten Modus (die KI bewertet); die **Absenderprüfung** (Abschnitt 2.5) muss dagegen **vor** der Übergabe an die Orchestrierung neu implementiert werden — sie kann die Identitätsvergleichs-Bausteine (`SameIdentity`-Muster, Node-IDs, Trusted-Automation-Liste) wiederverwenden, aber nicht `GetRejection` selbst (Keyword-Kopplung, Textversionsfokus).
2. **Alternativ/ergänzend: nach der Aufnahme im Kern** — Ereignisse auch im smarten Modus als `ScmIncomingEvent` persistieren (Audit, „Ereignisse über Schnittstelle abrufbar", Wiederzustellung nach Neustart) und die Verzweigung vor `ScmEventOrchestrator.DispatchAsync` ziehen. Vorteil: Die durable Ereignisablage inkl. Dedup und Reihenfolge (Sequence) ist bereits gelöst und deckt Anforderungen aus 4.3 (kein Verlust unverarbeiteter Ereignisse) und 2.8 (Korrelation) ab. Nachteil/Risiko: Die klassische Statusmaschine ist stark aufgabenbezogen (`WorkItemId` ist Pflichtfeld) — für den smarten Modus, in dem es bei Eingang noch keine Aufgabe geben muss, passt das Schema schlecht; ein eigener Ereignisspeicher oder ein nullbarer/projektbezogener Bezug wäre nötig.
3. **Nicht geeignet**: Verzweigung im `GitHubWebhookEventTransformer` oder Server — der Server ist providerneutraler Transport-Puffer und kennt den Verarbeitungsmodus der Instanzen nicht (zudem konkurrierende Instanzen).

**Weitere modusrelevante Trennstellen, die heute existieren:**

- `ScmObservationMode`/`scm.observation.mode` ist der **Beobachtungsweg**-Schalter (InboxPull vs. GitHubApp) — begrifflich exakt die im Issue genannte zu unterscheidende Dimension. Der neue **Verarbeitungsmodus**-Schalter ist eine zusätzliche, davon unabhängige Einstellung. Achtung: Heute ruht bei bestätigtem GitHub-App-Modus der Pull-Abruf; im smarten Modus muss zusätzlich sichergestellt sein, dass die Aufnahme nicht mehr klassisch weiterverarbeitet (derzeit würden die Work-Order-Ereignisse klassisch in Aufgaben münden).
- `ScmWorkOrderPullService` ist modeagnostisch aktiv — der Modus-Schalter gehört in die Ingestion, nicht in den Transport.
- Batch-Zustellung (Abschnitt 4.2 des Issue: mehrere Ereignisse als ein Prompt) hat heute **kein** Gegenstück — klassisch wird jedes Ereignis einzeln und sequentiell je Aufgabe zugestellt (Vorgänger-Blockade). Für die Orchestrierung müsste eine eigene Sammel-/Zustelllogik entstehen; der Eingang selbst (einzelne Aufträge) ist davon unberührt.

## 9. Wiederverwendbare Bausteine (Zusammenfassung)

- `ScmEventObservation`/`ScmEventReference`/`ScmEventTrigger` als normalisiertes, serialisierbares Ereignismodell inkl. Rohdaten (`ObservationJson`), EventKey/ContentKey-Identität (erweiterungsbedürftig für zustandsbasierte Ereignisse und neue Referenztypen).
- `ScmRepositoryAliasKey.CanonicalOrRaw` + `ScmPluginMatcher` für lokale Repository-Zuordnung (bereits im Push-Weg eingesetzt).
- `ScmTaskCoordinator`-Gates, `ScmTaskLeases`, EventKey-Unique-Dedup — Nebenläufigkeits- und Dedup-Grundgerüst.
- `ScmEventValidationService.SameIdentity`-Muster und `TrustedAutomationLogins` als Vorbild der Absenderprüfung.
- `ScmEventExchangeProtocol` (lokales credentialfreies Protokoll) als Referenz/Erfahrungsträger; der Issue entscheidet aber bereits einen internen MCP-Server als neuen Weg.
- Serverseitig: `GitHubWebhookEventTransformer` + `GitHubWorkOrderReconciliationService` als einzige zu erweiternde Stelle für den Ereignisumfang (Webhook- und API-Korrektiv-Weg gleichzeitig); `ScmWorkOrderStore` ist ereignisagnostisch generisch (`EventType` ist freies Textfeld — neue Typen erfordern keine Schemaänderung, solange sie in eine `ScmEventObservation` abbildbar sind).
- Durable Rohpayloads in `GitHubWebhookDeliveries` ermöglichen nachträgliche Auswertung bisher verworfener Ereignistypen.
- `AiExecutionService`/`IScmPromptSessionAdapter` (Session-Lebenszyklus, IsBusy/Eingabebereitschaft) und `DevelopmentProcessService` (CLI-Start/-Neustart) als Basis für Orchestrierungs-Sessions und die Sicherheitsschranke.

## 10. Einschränkungen dieser Bestandsaufnahme

- `ScmEventOrchestrator` wurde nicht vollständig gelesen (1399 Zeilen); die Abschnitte Dispatch/Zustellung sind bis ca. Zeile 400 belegt, der Reconcile-/Abschlusspfad (`ReconcileAttemptAsync`, Exchange-Abgleich, `DispatchPreparationAsync`) nur über die Schnittstellensignatur und Testnamen erschlossen.
- `ScmEventOutbox`, `ScmEventExchangeService` und die UI-Schicht (`ScmEventQueueViewModel`) wurden nicht im Detail untersucht.
- BitBucket-/LocalDirectory-Plugins wurden nicht geprüft; der GitHub-App-Weg ist ohnehin GitHub-exklusiv, und der smarte Modus ist per Vorgabe auf die GitHub-App beschränkt.
- Ob der Status-Server mehrere Softwareschmiede-Instanzen desselben Nutzers unterscheiden kann (Instanzzuordnung der Work-Orders), wurde nur soweit belegt: Die Pull-Schnittstelle filtert serverseitig nicht nach Instanz/Repository — die Zuständigkeit entscheidet allein der Client.
