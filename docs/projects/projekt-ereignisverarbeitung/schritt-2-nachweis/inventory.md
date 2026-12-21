# Bestandsaufnahme: Schritt 2 — Serverseitige Ereignisbereitstellung

Stand: 2026-12-21, Branch `projekt-ereignisverarbeitung-schritt-2-server-ereignisbereitstellung`
Basis: Projektweite Bestandsaufnahme `docs/projects/projekt-ereignisverarbeitung/inventory/server-ereignispipeline.md` (gegen aktuellen Branch-Stand verifiziert, unverändert zutreffend) — hier nur die schritt-relevanten, erneut am Code geprüften Befunde.

## 1. Fanout und Watermark-relevante Ist-Stellen (verifiziert)

- Fanout zum Ereigniszeitpunkt über aktive Consumer-Arten: `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookIngestionService.cs:103-110` — iteriert `ListEnabledConsumerKindsAsync`.
- `ListEnabledConsumerKindsAsync`: `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:205-217` — distinct Consumer-Arten nicht widerrufener Tokens; Kompatibilitätsfallback `Classic` wenn gar kein Token existiert.
- Consumer-spezifische Dedupe: `ScmWorkOrderStore.cs:47-58` (`CreateDeduplicationKey`), `90-105` (`CreateEventVersionKey`) — Smart-Kopien werden nicht durch Classic-Kopien blockiert; idempotentes Nachrüsten ist über `TryAddPendingIfAbsentAsync` (`ScmWorkOrderStore.cs:227-258`) möglich.
- Reconciliation: `server/Softwareschmiede.StatusServer/GitHub/GitHubWorkOrderReconciliationService.cs:71-73` — Baseline `LastScanUtc ?? RepositoryLinkedUtc` minus 5 min Überlappung; fortschreitender Checkpoint (Z. 128-136). Fächert ebenfalls über `ListEnabledConsumerKindsAsync` zum Scanzeitpunkt (Z. 67, 102-110).
- **Es existiert keinerlei Nachrüstungsmechanismus** für Consumer-Arten, die zum Ereigniszeitpunkt keinen Fanout hatten (Verwaist-Befund #586, projektseitig dokumentiert).
- Rohbelege: `GitHubWebhookDeliveries` mit `ReceivedUtc`, `RawPayload` (30 Tage, danach payload-geleert als Dedup-Beleg, `GitHubWebhookDeliveryRetentionService.cs`). Payloads innerhalb der 30-Tage-Frist sind für eine transformationelle Nachrüstung verfügbar.
- `ServerSettings`-Tabelle + `ServerSettingsService` (`server/Softwareschmiede.StatusServer/Security/ServerSettingsService.cs`) existieren als generischer Schlüssel-Wert-Speicher — für den Bereitstellungs-W watermark wiederverwendbar.
- Tokens tragen `CreatedUtc` (`Data/RelayToken.cs`) — Registrierungszeitpunkt ist vorhanden, aber es gibt keine persistierte Erstregistrierungs-Watermark je Consumer-Art.

## 2. Token-Verwaltung (verifiziert)

- `Endpoints/AdminEndpoints.cs:220-227` (`PostToken`): fehlende Angabe → still `Classic` (Z. 221-222); ungültige Angabe → bereits Validierungsfehler (Z. 237-243, teilverbessert), ABER die Fehlerbehandlung verwendet den zuvor still korrigierten Wert inkonsistent. Die stille Classic-Annahme bei **fehlender** Angabe besteht fort.
- Formularseite: `Pages/AdminPagesComposer.RenderTokenList` — Consumer-Art-Auswahl; kein Update-Pfad für bestehende Tokens (`RelayTokenService` hat nur Create/Revoke/List/Find).
- `RelayTokenService.CreateAsync(label)` defaultet auf `Classic` (`Security/RelayTokenService.cs:35-36`) — interne API, nicht die UI.

## 3. Endverluste (verifiziert)

- Retention: `Scm/ScmWorkOrderStore.cs:510-524` (`CleanupRetainedAsync`) löscht Endstatus-Aufträge (`Completed` **und** `Failed`) nach 30 Tagen (`TerminalRetention`, Z. 20) vollständig; Hintergrunddienst `ScmWorkOrderRetentionBackgroundService.cs` alle 12 h.
- `Failed` nach `MaxAttempts = 8` (`ScmWorkOrderStore.cs:17`): Endstatus ohne weiteren Versuch — nach 30 Tagen spurlos weg.
- Webhook-Eingang `Endpoints/GitHubWebhookEndpoints.cs`: 401 bei ungültiger Signatur (Z. 74-86) — nur Logeintrag, keine Zählung/Sichtbarkeit; `GitHubAppConnection` (`Data/GitHubAppConnection.cs`) hat keine Fehlerzähler-Felder.
- Server-Admin-UI besteht aus server-gerenderten Seiten (`Pages/AdminPagesComposer.cs`): Benutzer, Tokens, Settings. Keine Fehlerzustands-/Auftragsansicht.

## 4. Update-Infrastruktur (verifiziert)

- `msTools.Updater` (NuGet 0.11.0-rc.8) ist vollständig integriert: `Program.cs:55-81`, `Update/StatusServerUpdateService.cs` mit `CheckAndDownloadAsync` und `StartInstallAsync(confirmDowntime)`.
- Admin-UI hat bereits manuelle Trigger: `POST /admin/settings/update/check` und `/install` (`AdminEndpoints.cs:394-441`) — cookie-authentifiziert, antiforgery-geschützt, für Menschen im Browser.
- Update-Einstellungen: Kanal (`StatusServerUpdateChannel`, u. a. Pre-Release-Kanal), Automatisierungsmodus, Installationsuhrzeit — persistiert in `ServerSettings`, admin-konfigurierbar (`AdminEndpoints.cs:348-392`, `Update/StatusServerUpdateSettings*.cs`).
- Maschinelle Admin-API existiert als Muster: `Endpoints/GitHubAppAdminEndpoints.cs` — Bearer-Relay-Token über `RelayTokenValidator` (`Security/RelayTokenValidator.cs`), kein Query-Token.
- **Kein MCP-Endpunkt** im Server; kein MCP-SDK irgendwo im Repo (Suche `ModelContextProtocol` in csproj/cs ergebnislos). Kein maschineller Update-Trigger — der browserbasierte Pfad ist für Agenten nicht nutzbar (Cookie+Antiforgery).

## 5. Datenbank/Migrationen (verifiziert)

- EF Core + SQLite, Migrationen unter `server/Softwareschmiede.StatusServer/Migrations/` (bisher u. a. InitialCreate, UserTheme, GitHubAppConnections, GitHubWebhookDeliveries, GitHubAppInstallations, ScmWorkOrders, ScmConsumerSequences). `StatusServerDatabaseInitializer.InitializeAsync` beim Start (`Program.cs:222-223`).
- Migrationstests existieren als Muster: `server/Softwareschmiede.StatusServer.Tests/ScmConsumerSequencesMigrationTests.cs`, `DataMigration/`.

## 6. Testinfrastruktur (verifiziert)

- `StatusWebApplicationFactory` (`server/Softwareschmiede.StatusServer.Tests/StatusWebApplicationFactory.cs`): WebApplicationFactory, Production-Environment, isolierte SQLite-DB pro Factory, Update-Subsystem hermetisch (`Update:Enabled=false`, HostedServices aus), GitHub-Installationsabgleich deaktiviert.
- Testabdeckung vorhanden für: Webhook-Eingang, Transformation, Store/Queue, Pull-Endpunkte (inkl. Consumer-Separation/Fail-Closed), Reconciliation, Retention, Admin-Token-Tests (`Auth/AdminTokenTests.cs`), Update-Flows (`E2E/StatusServerUpdateFlowTests.cs`).
- Server hat **keine** FlaUI/WPF-E2E — server-gerenderte Seiten werden über HTML-Tests (`Pages/AdminPagesComposerTests.cs`, `Auth/Admin*Tests.cs` per HttpClient) abgedeckt.

## Detaildokumente

- `inventory/querschnitt.md` — Querschnittsliste betroffener Verwendungsstellen
