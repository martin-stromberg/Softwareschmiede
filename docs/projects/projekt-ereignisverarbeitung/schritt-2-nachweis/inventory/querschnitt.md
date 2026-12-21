# Querschnittsliste: alle Verwendungsstellen der betroffenen Muster

## Fanout / Consumer-Arten
- `GitHub/GitHubWebhookIngestionService.cs:103-110` — Fanout zum Ereigniszeitpunkt
- `GitHub/GitHubWorkOrderReconciliationService.cs:67,102-110` — Fanout zum Scanzeitpunkt + Scanfenster-Baseline Z. 71-73
- `Scm/ScmWorkOrderStore.cs:205-217` — `ListEnabledConsumerKindsAsync` (einzige Quelle der aktiven Arten)
- `Scm/ScmWorkOrderStore.cs:47-58,90-105` — consumer-spezifische Dedupe-/Versionsschlüssel
- `Endpoints/ScmWorkOrderEndpoints.cs:169-194` — fail-closed Consumer-Deklaration (unverändert zu erhalten, AK9)

## Token-Verwaltung
- `Endpoints/AdminEndpoints.cs:211-248` — PostToken (Silent-Default)
- `Endpoints/AdminEndpoints.cs:506-524` — RenderTokensAsync
- `Pages/AdminPagesComposer.cs:95+` — RenderTokenList + AppendTokenCreateForm
- `Security/RelayTokenService.cs` — Create/Revoke/List/Find (kein Update-Pfad)
- `Security/RelayTokenValidator.cs` — authoritative Consumer-Art beim Zugriff
- `Data/RelayToken.cs` — Entität

## Endverluste
- `Scm/ScmWorkOrderStore.cs:510-524` — CleanupRetainedAsync (löscht Completed+Failed nach 30d)
- `Scm/ScmWorkOrderRetentionBackgroundService.cs` — 12h-Takt
- `Endpoints/GitHubWebhookEndpoints.cs:74-86` — 401-Signaturpfad (Zählung hier einbauen, Verhalten sonst unverändert)
- `Data/GitHubAppConnection.cs` — Zähler-Felder kommen hierhin
- `GitHub/GitHubAppConnectionService.cs` — Record-Methoden für Zähler

## Update/Infrastruktur
- `Update/StatusServerUpdateService.cs` — CheckAndDownloadAsync/StartInstallAsync (wiederverwendet vom MCP-Tool)
- `Endpoints/AdminEndpoints.cs:394-441` — browserbasierte Update-Trigger (Vorbild für Semantik)
- `Endpoints/GitHubAppAdminEndpoints.cs:19-34` — Bearer-Relay-Token-Filter (Muster für MCP-Absicherung)
- `Program.cs` — DI-Registrierungen, Endpunkt-Mapping, DatabaseInitializer
- `Data/StatusServerDatabaseInitializer.cs` — setzt Bereitstellungs-Watermark einmalig

## Migrationen
- `Migrations/` — neue additive Migration (Tabelle ScmConsumerKindWatermarks, Spalten GitHubAppConnection.RejectedWebhook*)
- `server/Softwareschmiede.StatusServer.Tests/ScmConsumerSequencesMigrationTests.cs` — Muster für Migrationstests
