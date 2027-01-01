# Bestandsaufnahme: Status-Server – Ereignispipeline

Stand: 2026-12-20, Branch `projekt-ereignisverarbeitung`
Untersuchter Code: `server/Softwareschmiede.StatusServer/` und `server/Softwareschmiede.StatusServer.Tests/`
Reine Ist-Zustand-Dokumentation mit Fundstellen; keine Bewertung, keine Vorschläge.

---

## 1. Webhook-Eingang

**Endpunkt:** `POST /api/github-apps/{connectionId:guid}/webhook`, anonym erreichbar (`AllowAnonymous`).
Fundstelle: `Endpoints/GitHubWebhookEndpoints.cs:19-20` (`MapGitHubWebhookEndpoints`). Authentizität entsteht ausschließlich über die HMAC-Signatur (Kommentar `GitHubWebhookEndpoints.cs:5-7`).

**Ablauf in `HandleAsync` (`GitHubWebhookEndpoints.cs:23-168`):**

1. Anbindung (`connectionId`) muss existieren, sonst `404` (Z. 33-35).
2. Anbindung ohne lesbares Webhook-Secret → `503` (Z. 37-43, Z. 64-72).
3. Pflicht-Header `X-GitHub-Delivery` und `X-GitHub-Event` müssen genau einmal vorhanden sein und Längenlimits (je 100 Zeichen) einhalten, sonst `400` (Z. 45-51).
4. Payload-Limit 32 MiB, sonst `413` (Z. 10, 53-62).
5. **Signaturprüfung:** HMAC-SHA-256 über den rohen Body gegen `X-Hub-Signature-256` via `GitHubWebhookSignatureValidator.IsValid` (`GitHubWebhookEndpoints.cs:74-86`); bei Ungültigkeit `401 Unauthorized`. GitHub wiederholt Zustellungen mit 4xx/5xx-Antworten — eine `401`-Antwort gilt bei GitHub als endgültig fehlgeschlagene Zustellung (kein automatisierter Retry durch GitHub bei 4xx; manuelle erneute Zustellung möglich).
6. **Durable Speicherung vor Quittierung:** `IGitHubWebhookIngestionService.StoreAsync` (`GitHub/GitHubWebhookIngestionService.cs:70-177`) läuft vollständig (inkl. Transformation und Fanout in die Arbeitsaufträge) in einer SQLite-Transaktion, **bevor** der Endpunkt `202 Accepted` antwortet (Z. 88-152). Der Empfang wird also erst bestätigt, wenn der Beleg **und** die Aufträge persistent sind.
7. Bei Ausnahme in der Speicherung: `500` (Z. 158-167) — GitHub kann die Zustellung wiederholen. Kommentar in `GitHubWebhookIngestionService.cs:97-99`: „Unterstützte, aber unvollständige/nicht zugeordnete Payloads lösen hier eine Ausnahme aus, sodass der Endpunkt 5xx liefert und GitHub die Zustellung wiederholen kann."
8. Duplikate (gleiche `X-GitHub-Delivery`) werden als `duplicate` mit `202` quittiert, ohne zweite Wirkung (`GitHubWebhookIngestionService.cs:88-95, 132-148`).

**Welche Event-Typen werden angenommen/verworfen:** Der Eingangsbeleg (`GitHubWebhookDeliveries`-Zeile) wird **unabhängig vom Event-Typ immer durable gespeichert** — die Speicherung in `StoreAsync` erfolgt für jede signaturgültige Zustellung. Die Transformation in Arbeitsaufträge ist dagegen auf eine Whitelist beschränkt (`GitHub/GitHubWebhookEventTransformer.cs:124-152`, `IsSupported`):

- `issues`: Aktionen `opened`, `assigned`, `closed`, `reopened` (Z. 126-127)
- `issue_comment`: `created` (Z. 128-129)
- `pull_request`: `opened`, `assigned`, `closed`, `review_requested` (Z. 130-131)
- `pull_request_review_comment`: `created` (Z. 132-133)
- `pull_request_review`: `submitted`, nur wenn der Review-Body nicht leer ist (Z. 134-140)
- `dependabot_alert`: `created`, `reintroduced`, `auto_reopened`, `fixed`, `dismissed`, `auto_dismissed`, `withdrawn` (Z. 141-142)
- `workflow_run`: `completed` mit fehlschlagender Conclusion (`failure`, `timed_out`, `startup_failure`, `action_required`) (Z. 20-21, 143-150)

Nicht unterstützte Typen/Aktionen liefern `GitHubWebhookTransformationResult.Unsupported` und erzeugen **keinen** Arbeitsauftrag, bleiben aber als Rohbeleg gespeichert. Payloads nicht zugeordneter Installationen/Repos werfen `GitHubWebhookTransformationException` → `500` (Z. 77-82).

**Zusätzlich:** `installation`/`installation_repositories`-Events werden nach der durable Annahme best-effort durch `GitHubInstallationWebhookProcessor.ProcessAsync` verarbeitet; Fehler dort beeinflussen die Quittierung nicht (`GitHubWebhookEndpoints.cs:116-147`).

**Retry/Verlust:** Der Server selbst wiederholt nichts am Eingang — er verlässt sich auf GitHub-Wiederzustellung bei 5xx und auf den API-Abgleich (siehe Punkt 5). Bei `401`/`400`/`413` gibt es keine serverseitige Nachverarbeitung; Kommentar in `GitHubWorkOrderReconciliationService.cs:8-11`: „Der Primärweg bleibt die originalgetreue GitHub-Wiederzustellung verworfener Deliveries; dieser Dienst ist das periodische API-Korrektiv."

---

## 2. Zwischenspeicherung

**Technologie:** EF Core mit SQLite, Datenbankpfad `Data:DatabasePath` bzw. `<ContentRoot>/data/statusserver.db` (`Program.cs:60-61, 86-87`). DbContext: `Data/StatusServerDbContext.cs` (IdentityDbContext). Migrationen liegen unter `Migrations/` (u. a. `20261205120735_ScmWorkOrders`, `20261205150426_ScmWorkOrderEventVersionKeys`, `20261213031955_ScmConsumerSequences`). Beim Start wird `StatusServerDatabaseInitializer.InitializeAsync` ausgeführt (`Program.cs:222-223`).

**Tabellen der Ereignispipeline** (`StatusServerDbContext.OnModelCreating`):

- **`GitHubWebhookDeliveries`** (Z. 112-125): Rohbeleg je Zustellung — `DeliveryId` (unique Index), `EventType`, `RawPayload` (ggf. trunkiert, `GitHubWebhookPayloadLimits.TruncateForStorage`), `PayloadSha256`, `RawPayloadTruncated`, `ReceivedUtc`, FK auf Anbindung mit Cascade-Delete. Entität: `Data/GitHubWebhookDelivery.cs`.
- **`ScmWorkOrders`** (Z. 155-194): die eigentliche Queue/Outbox — eine Zeile je (Ereignis × Consumer-Art). Felder u. a. `ConsumerKind` (string-konvertiert), `EventStreamKey`, `EventJson` (serialisierte `ScmEventObservation`), `EventKey`, `EventVersionKey` (unique), `DeduplicationKey` (unique), `Status` (`Pending`/`Running`/`Completed`/`Failed`), `AttemptCount`, `NextAttemptUtc`, `LeaseOwner`, `LeaseUntilUtc`, `ServerSequence`. Entität: `Scm/ScmWorkOrder.cs`.
- **`ScmWorkOrderEventStreams`** (Z. 196-200): Sequenzzähler je logischem Stream (`StreamKey` = `(ConsumerKind, ProviderInstallationKey, Host, RepositoryId)`, gebildet in `ScmWorkOrderStore.CreateEventStreamKey`, `ScmWorkOrderStore.cs:65-80`); Vergabe atomar per SQLite-Upsert in derselben Transaktion (`AssignServerSequenceAsync`, `ScmWorkOrderStore.cs:183-197`).
- **`GitHubReconciliationCheckpoints`** (Z. 141-153): Scan-Fortschritt je (Anbindung, Installation, Repository).

**Queue/Outbox-Charakter:** Es existiert keine separate Outbox — die Webhook-Annahme und die Auftragsanlage erfolgen **in derselben SQLite-Transaktion** (`GitHubWebhookIngestionService.cs:126-175`). Idempotenz-Grenzen sind Unique-Indizes: `GitHubWebhookDeliveries.DeliveryId`, `ScmWorkOrders.DeduplicationKey`, `ScmWorkOrders.EventVersionKey` (Z. 118, 177-178).

**Server-Neustart mit unverarbeiteten Ereignissen:** `Pending`-Aufträge bleiben persistent und werden beim nächsten Pull geliefert. `Running`-Aufträge mit abgelaufener Lease (`LeaseUntilUtc <= now`) werden automatisch wieder abholbar (`ListAvailableCoreAsync`, `ScmWorkOrderStore.cs:336-338`). Es gibt keinen Recovery-Lauf beim Start und keinen eigenen serverseitigen Verarbeiter — Aufträge warten passiv auf den Client-Pull.

**Retention:**

- Webhook-Rohpayloads: 30 Tage; danach wird nur `RawPayload` geleert, der inhaltsfreie Beleg bleibt als Dedup-Schutz (`GitHub/GitHubWebhookDeliveryRetentionService.cs:14-43`, Hintergrunddienst `GitHubWebhookDeliveryRetentionBackgroundService`, registriert `Program.cs:106`).
- Arbeitsaufträge im Endstatus (`Completed`/`Failed`): 30 Tage (`ScmWorkOrderStore.TerminalRetention`, `Scm/ScmWorkOrderStore.cs:20`), Bereinigung alle 12 h nach 2 min Initialverzögerung (`Scm/ScmWorkOrderRetentionBackgroundService.cs:9-10`), entfernt die Zeilen vollständig (`CleanupRetainedAsync`, `ScmWorkOrderStore.cs:510-524`).
- `Pending`/`Running`-Aufträge unterliegen **keiner** Retention.

---

## 3. Consumer-Kind-Fanout

**Mechanik:** Beim Webhook-Eingang wird pro transformiertem Ereignis **eine eigene `ScmWorkOrders`-Zeile je aktivierter Consumer-Art** angelegt (`GitHubWebhookIngestionService.cs:103-110`):

```csharp
foreach (var consumerKind in await _workOrders.ListEnabledConsumerKindsAsync(...))
    workOrders.Add(_workOrders.CreatePendingEntity(transformation.WorkOrder with { ConsumerKind = consumerKind }));
```

**`ListEnabledConsumerKindsAsync`** (`Scm/ScmWorkOrderStore.cs:205-217`): listet die `ConsumerKind`-Werte aller **nicht widerrufenen** Relay-Tokens (`RelayTokens`, `RevokedUtc == null`), distinct. **Sonderregel:** Existiert gar kein aktives Token, wird als Kompatibilitätsfallback nur `Classic` zurückgegeben (Z. 214-215). Enum: `ScmWorkOrderConsumerKind` mit `Classic` und `SmartOrchestration` (aus `Softwareschmiede.StatusContracts`).

**Der `DeduplicationKey` ist consumer-spezifisch:** für `Classic` das Legacy-Format `{installationKey}/{eventKey}`, für andere Arten mit Präfix `consumer/{kind}/…` (`CreateDeduplicationKey`, `ScmWorkOrderStore.cs:47-58`). Ebenso `EventVersionKey` (Z. 90-105). Eine Smart-Kopie wird also nicht durch eine vorhandene Classic-Kopie blockiert — die Dedup-Grenze verhindert nur Doppelanlage **innerhalb** derselben Consumer-Art.

**Befund #586 verifiziert — Ereignisse vor Token-Registrierung verwaisten:** Der Fanout erfolgt ausschließlich **zum Ereigniszeitpunkt** über die **zu diesem Zeitpunkt** existierenden Token-Consumer-Arten. Es gibt keinen serverseitigen Mechanismus, der bei späterer Registrierung eines Tokens einer neuen Consumer-Art (z. B. erstes `SmartOrchestration`-Token) bereits eingegangene Ereignisse nachträglich in deren Stream kopiert. Konkret:

- Webhook-Pfad: `GitHubWebhookIngestionService.cs:106` iteriert nur über die damalige Liste.
- Reconciliation-Pfad: zwar ebenfalls pro Consumer-Art fächernd (`GitHubWorkOrderReconciliationService.cs:67, 102-110`), aber das Scanfenster ist **fortschreitend**: Baseline ist `LastScanUtc ?? RepositoryLinkedUtc` minus 5 Minuten Überlappung (`ScanOverlap`, Z. 15, 71-73), und bei Erfolg wird der Checkpoint auf den Scanstart fortgeschrieben (`MarkScanCompletedAsync`, Z. 128-136). Ein Ereignis, das beim ersten Scan bereits hinter dem Fenster lag, wird **nie erneut gelesen** — auch nicht nach Anlage eines Smart-Tokens. Damit ist ein Ereignis, das eintraf, bevor irgendein Token der Consumer-Art existierte, für diese Consumer-Art dauerhaft unsichtbar (verwaist), ohne Fehlermeldung.

**Classic-Fallback-Asymmetrie:** Solange überhaupt kein Token existiert, werden Classic-Aufträge angelegt (Fallback Z. 214-215); Smart-Aufträge entstehen dagegen erst ab dem ersten Smart-Token — vorherige Ereignisse gehen für Smart verloren.

---

## 4. Abruf-Endpunkte

Basis-Route `/api/scm/work-orders/v1` (`Endpoints/ScmWorkOrderEndpoints.cs:12`), alle Endpunkte Bearer-Token-geschützt (`ValidateTokenAsync` via `RelayTokenValidator`, Z. 163-167). Token auch als `access_token`-Query akzeptiert (Z. 196-204).

**Endpunkte:**

- **`GET /pending`** (Z. 24-49): Parameter `maxCount` (Default 10, max 50), `eventContractVersion`, `consumerKind`. Liefert `Pending`- und abgelaufen-`Running`-Aufträge der **tokenseitigen** Consumer-Art in `ServerSequence`-Reihenfolge (`ListAvailableCoreAsync`, `ScmWorkOrderStore.cs:324-357`). **Rein lesend — kein Claim, kein Löschen, kein Ack.** Clients ohne Vertragsfähigkeit 2 sehen nur die drei Legacy-Event-Typen (`issues.opened`, `issue_comment.created`, `pull_request.opened`; Z. 339-349).
- **`POST /{orderId}/claims`** (Z. 51-87): atomare Lease-Reservierung mit `instanceId` + `leaseDurationSeconds` (1–86400 s) via einzelnem SQL-UPDATE (`TryReserveAsync`, `ScmWorkOrderStore.cs:367-392`); Konflikt → `409 already-claimed-or-not-due`.
- **`POST /{orderId}/claims/release`** (Z. 89-120): explizite Freigabe der eigenen Lease zurück auf `Pending` ohne Versuchszählung (`ReleaseAsync`, Z. 428-446) — de-facto-Nack.
- **`POST /{orderId}/completion`** (Z. 122-160): Endmeldung `Completed` (`MarkCompletedAsync`, Z. 399-420) oder `Failed` (`RecordFailureAsync`, Z. 455-505). `Failed` erhöht `AttemptCount` und plant gestuften Retry (30 s / 2 min / 10 min / 30 min + Jitter, `RetryDelay` Z. 110-120); ab `MaxAttempts = 8` (Z. 17) Endstatus `Failed` ohne weiteren Versuch.

**Ack/Nack-Modell:** Es existiert ein explizites Lease-/Ack-Protokoll: Pull (lesen) → Claim (reservieren) → Completion (Completed/Failed) oder Release. **Das bloße Abrufen über `GET /pending` verändert nichts** — ohne Claim bleibt der Auftrag für jeden abholbar (At-least-once-Lesen, aber auch Mehrfachsichtbarkeit für parallele Clients bis zum Claim).

**Client-Absturz nach Abruf:** Ist das Ereignis **nicht** verloren — zwei Fälle:
- Absturz vor/ohne Claim: Auftrag bleibt `Pending` und wird beim nächsten Pull erneut geliefert.
- Absturz nach Claim: die Lease läuft ab (`LeaseUntilUtc`), danach wird der Auftrag in `ListAvailableCoreAsync` wieder sichtbar (`ScmWorkOrderStore.cs:338`) und von jeder Instanz übernommen (`TryReserveAsync` erlaubt Übernahme abgelaufener Leases, Z. 388).

**Fail-Closed-Prüfung der Consumer-Art:** `TryValidateConsumerDeclaration` (`ScmWorkOrderEndpoints.cs:169-194`): fehlende Client-Deklaration wird als `Classic` interpretiert; die Deklaration muss zwingend der **serverseitig am Token registrierten** Consumer-Art entsprechen, sonst `400`. Für Smart-Tokens gilt: ohne explizite `SmartOrchestration`-Deklaration wird niemals ein Smart-Auftrag sichtbar oder veränderbar (Kommentar Z. 174-177). Das ist die serverseitige Fail-Closed-Stelle aus Befund #586: ein als `Classic` registriertes Token kann den Smart-Stream nicht abrufen — der Pull scheitert mit `400` (bzw. liefert leere Classic-Ergebnisse).

**Fremd-Zugriff:** Aufträge anderer Consumer-Arten werden als `not-found` behandelt (Z. 67-69, 104-108, 137-141).

---

## 5. Reconciliation

**Existiert:** `GitHub/GitHubWorkOrderReconciliationService.cs`. Scannt die GitHub-API (`GitHubReconciliationApiClient.ListCreatedActivityAsync`): Issues (`GET /repos/{repo}/issues?state=all&since=…`, `GitHubReconciliationApiClient.cs:125`), Pull-Requests (`/pulls?state=all&sort=updated`, Z. 180), Issue-/PR-Timelines (`/issues/{n}/timeline`, Z. 248) u. a.; Kandidaten werden als webhook-äquivalente Payloads durch **denselben** `GitHubWebhookEventTransformer` abgebildet und nur bei fachlicher Abwesenheit eingestellt (`TryAddPendingIfAbsentAsync`, `GitHubWorkOrderReconciliationService.cs:91-110`, `ScmWorkOrderStore.cs:227-258`).

**Häufigkeit/Trigger:** Kein eigener Zeitplan und **kein manueller HTTP-Endpunkt** — der Dienst läuft ausschließlich im Anschluss an den periodischen Installationsabgleich in `GitHubAppInstallationSyncBackgroundService.RunSyncCycleAsync` (`GitHub/GitHubAppInstallationSyncBackgroundService.cs:82-103`), und nur für Anbindungen, deren Installationssync erfolgreich war. Rhythmus: erster Lauf 30 s nach Serverstart, danach alle 360 min (6 h), konfigurierbar über `GitHubInstallationSync` (`Enabled`, `IntervalMinutes`, `InitialDelaySeconds`; `GitHubAppInstallationSyncBackgroundService.cs:118-133`).

**Abgleichslogik:** Pro zugeordnetem Repository (Ziele aus `GitHubReconciliationCheckpointStore.ListTargetsAsync`) Scanfenster ab `LastScanUtc ?? RepositoryLinkedUtc` minus 5 min Überlappung (`ScanOverlap`, `GitHubWorkOrderReconciliationService.cs:15, 71-73`); Fehler werden pro Repository isoliert und der Checkpoint dann nicht fortgeschrieben (Z. 148-175).

**Fanout-Verhalten:** Die Reconciliation fächert ebenfalls über `ListEnabledConsumerKindsAsync` **zum Scanzeitpunkt** (Z. 67, 102-110). Da das Scanfenster fortschreitend ist (siehe Punkt 3), erzeugt sie **keine** nachträglichen Aufträge für Consumer-Arten, die zum Ereigniszeitpunkt keinen Fanout erhalten haben, sobald das Ereignis hinter dem Fenster liegt. Sie kann verpasste Ereignisse nur innerhalb des noch offenen Fensters für die **jetzt** aktiven Consumer-Arten nachholen.

---

## 6. Token-Verwaltung

**Erstellung:** `Security/RelayTokenService.cs` — `CreateAsync(label)` (Default **Classic**, Z. 35-36) bzw. `CreateAsync(label, consumerKind)` (Z. 43-69). Klartext = 32 Bytes Zufall, Base64url; persistiert wird ausschließlich der SHA-256-Hash (`HashToken`, Z. 112-113); Klartext nur einmalig im Ergebnis. Entität `Data/RelayToken.cs` mit `ConsumerKind` (string, max 40), `RevokedUtc` für Widerruf (`RevokeAsync`, Z. 84-98).

**Wahl der Consumer-Art:** Server-Admin-UI: Formular POST in `Endpoints/AdminEndpoints.cs` (Z. 214-245): Formularfeld `consumerKind`; **fehlende/ungültige Angabe wird still auf `Classic` zurückgesetzt** (Z. 220-227). Anzeige/Formular in `Pages/AdminPagesComposer.RenderTokenList` (aufgerufen `AdminEndpoints.cs:515-522`). Die Consumer-Art ist nach der Erstellung **nicht änderbar** — kein Update-Pfad in `RelayTokenService`; Änderung nur durch Widerruf + Neuanlage.

**Validierung:** `Security/RelayTokenValidator.cs` — Hash-Vergleich in Konstantzeit (`SecretComparer.FixedTimeEquals`), widerrufene Tokens abgelehnt; liefert `RelayTokenIdentity` mit der authoritative Consumer-Art (Z. 35-52). Die Client-Angabe kann die Token-Art nicht überschreiben (Fail-Closed, siehe Punkt 4).

---

## 7. Zusammenfassung/Batching (FA-5)

**Befund: Es existiert keine Form aggregierter oder zusammengefasster Meldung von Ereignissen.** Der Server behandelt jedes Ereignis einzeln:

- Fanout und Speicherung erfolgen pro Einzelereignis (`GitHubWebhookIngestionService.cs:103-110`).
- `GET /pending` liefert zwar eine Liste von bis zu 50 Aufträgen in einer Antwort, jedoch ohne jede Gruppierung, Verdichtung oder Zusammenfassung — jedes DTO enthält genau eine `ScmEventObservation` (`ScmWorkOrderEndpoints.cs:46-48, 256-283`).
- Es gibt keinerlei Digest-/Batch-/Aggregations-Mechanismus, keine zeitliche oder projektbezogene Bündelung und keine zusammenfassende Benachrichtigung im Servercode (Suche nach batch/digest/aggregat/zusammenfass in `server/Softwareschmiede.StatusServer` ergebnislos; Treffer nur in der nicht verwandten Statistik-Komponente).

---

## 8. Testabdeckung

Testprojekt `server/Softwareschmiede.StatusServer.Tests/` mit `StatusWebApplicationFactory.cs` (WebApplicationFactory-Testhost):

- **Webhook-Eingang:** `GitHub/GitHubWebhookEndpointTests.cs`, `GitHub/GitHubWebhookExtendedEndpointTests.cs`, `GitHub/GitHubWebhookWorkOrderEndpointTests.cs` (Endpunkt inkl. Signatur/Dedup/Fanout), `GitHub/GitHubInstallationWebhookEndpointTests.cs`, `GitHub/GitHubInstallationWebhookProcessorTests.cs`.
- **Transformation:** `GitHub/GitHubWebhookEventTransformerTests.cs`, `GitHub/GitHubWebhookEventTransformerExpandedTests.cs`.
- **Store/Queue:** `ScmWorkOrderStoreTests.cs` (u. a. Reserve/Release/Completion/Retry/Retention/Consumer-Streams), `ScmWorkOrderArchitectureTests.cs` (Architektur-Guard), `ScmConsumerSequencesMigrationTests.cs` (Sequenz-Migration).
- **Pull-Endpunkte:** `ScmWorkOrderPullEndpointTests_Authentication.cs`, `ScmWorkOrderPullEndpointTests_PullAndClaim.cs`, `ScmWorkOrderPullEndpointTests_Completion.cs`, `ScmWorkOrderPullEndpointTests_ConsumerSeparation.cs` (Consumer-Trennung/Fail-Closed).
- **Reconciliation:** `GitHub/GitHubWorkOrderReconciliationServiceTests.cs`.
- **Retention:** `GitHubWebhookDeliveryRetentionServiceTests.cs`.
- **Sonstiges:** `GitHub/GitHubAppInstallationSyncServiceTests.cs`, `GitHub/GitHubAppAdminApiTests.cs`, `Relay/StatusRelayRoundtripTests.cs` (SignalR-Relay), `Security/`, `Pages/`, `E2E/` (`RepositoryStatisticsFlowTests`, `StatusServerUpdateFlowTests`, `StatusServerUserFlowTests` — keine E2E-Tests der Ereignis-Kette Webhook→Pull).

**Lücken im Ist-Zustand (festgestellt, nicht bewertet):** Kein Test, der das Verwaist-Bleiben von Ereignissen vor Token-Registrierung bzw. ein Nachrüsten des Fanouts prüft; kein Test/Endpunkt für Batching (existiert nicht); keine Ende-zu-Ende-Tests der Webhook→Pull-Kette gegen den Server.

---

## 9. Konfiguration und Deployment

**Konfigurationsoberfläche:**

- `appsettings.json` / `appsettings.Development.json`; zentrale Optionsklasse `Options/StatusServerOptions.cs`. Relevante Abschnitte: `App` (StaleAfterSeconds 300), `GitHub` (Repositories, Token, CacheTtlSeconds, AutoDiscover-*), `Page` (RefreshSeconds 15), `RepositoryStatistics` (umfangreich), `Update` (Self-Update via msTools.Updater, `Program.cs:55-81`), `GitHubInstallationSync` (Enabled/IntervalMinutes=360/InitialDelaySeconds=30, Defaults im Code), `Data:DatabasePath`, `Data:SecretsDirectory`, `SecretStorage:MasterKey` (produktiv zwingend, sonst fail-fast beim Start; Dev-Fallback `master.key`-Datei, `Program.cs:89-100`), `PathBase` für Reverse-Proxy-Unterpfad-Betrieb (`Program.cs:232-244`).
- **Server-Admin-UI** (server-gerenderte Seiten, `Pages/`): Benutzerverwaltung, Relay-Token-Verwaltung inkl. Consumer-Art-Auswahl, Server-Einstellungen (`Endpoints/AdminEndpoints.cs`), GitHub-App-Anbindungen (Wizard; maschinelle Admin-API `Endpoints/GitHubAppAdminEndpoints.cs` unter `/api/admin/github-apps`, Bearer-Relay-Token, kein Query-Token, Z. 112-122).
- Persistierte Admin-Einstellungen in Tabelle `ServerSettings` (`ServerSettingsService`), u. a. Update-Kanal/Modus (`Program.cs:246-248`).
- ASP.NET Core Identity mit Lockout (3 Fehlversuche, 1 h) und Rollen `Administration`/`Ueberwacher` (`Program.cs:173-190`).

**Deployment-Hinweise im Repo:** `server/README.md` (779 Zeilen) dokumentiert u. a.: lokaler Start lauscht auf `http://localhost:5055` (launchSettings), Setup-Flow beim ersten Aufruf, Webhook-URL-Form `https://<server-host><pathbase>/api/github-apps/{anbindungs-id}/webhook` (README Z. 306-308), Secret-Ablage mit ACL-Beschränkung (Z. 280), PathBase-Betrieb hinter Reverse Proxy, Self-Update über GitHub-Releases (`Update`-Abschnitt der appsettings, `StatusServerUpdateOptions`). Kein Dockerfile und kein systemd-/Windows-Service-Unit im Repo-Verzeichnis `server/` erkennbar; Windows-Service-nahe Optionen lediglich in der Update-Konfiguration (`ServiceName`, `ExecutablePath` in appsettings `Update`).

---

## Anhang: Weitere belegte Nicht-Existenzen

- **Kein serverseitiger Verarbeiter/Konsument der Aufträge** — der Server ist reiner Transport-Puffer; Verarbeitung liegt vollständig beim abholenden Client.
- **Kein manueller Reconciliation-Trigger** (kein Endpunkt; nur der 6-h-Hintergrunddienst).
- **Keine Nachricht an Clients bei neuen Aufträgen** (kein Push/SignalR-Broadcast für SCM-Aufträge; `Relay/StatusRelayHub` dient der App-Status-Übertragung, nicht der Ereignisverteilung) — Clients müssen pollen.
- **Keine Änderungsmöglichkeit der Consumer-Art eines bestehenden Tokens.**
- **Keine Retention/Löschung für nie abgeholte `Pending`-Aufträge** — sie bleiben unbegrenzt liegen (im Gegensatz zu Endstatus-Zeilen).
