# Bestandsaufnahme – Schritt 4: Datenhaltungs- und Integritätsgrundlagen

Basisbranch: `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki`

## Bestehende Bausteine

| Baustein | Ort | Befund |
|---|---|---|
| Kanonisierung | `src/Softwareschmiede/Application/Services/ScmRepositoryAliasKey.cs`, `plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.Events.cs` (`NormalizeRepositoryAlias`) | Kanonische Form `https://{host}/{owner}/{name}`; Interface `IScmRepositoryAliasNormalizer` in `Softwareschmiede.Plugin.Contracts`; nur GitHub implementiert es; Roh-Fallback sonst |
| Repository-Verwaltung | `src/Softwareschmiede/Application/Services/ProjectService.cs` | `AddRepositoryAsync` (2 Überladungen) ohne Eindeutigkeitsprüfung; `RemoveRepositoryAsync`; Legacy-Plugintyp `GitHub` und Prefix `Softwareschmiede.GitHub` sind alias |
| `candidates[0]`-Willkür | `src/Softwareschmiede/Application/Services/ScmWorkOrderEventIngestionService.cs:104` | Mehrfachkandidaten werden still auf den ersten reduziert; Ergebnisvertrag kennt `ProcessingError` für Failed-Diagnose |
| Prompt-Speicherung | `PromptTemplate` (unbegrenztes `PromptText`, `UpdatedAt`), `AppSetting.Value` mit `HasMaxLength(2000)` | PromptTemplate-Muster vorhanden; AppSetting ungeeignet |
| DbContext-Konventionen | `SoftwareschmiedeDbContext` | Unix-Millis-Konverter für DateTimeOffset, Enums als Text (`HasConversion<string>()` bzw. `EnumLegacyConverter`), Legacy-Schema-Pinning deutscher Namen in `PinLegacySchemaNames` — neue Entitäten/Spalten brauchen keine deutschen Pins |
| Migrationstest-Infra | `src/Softwareschmiede.IntegrationTests/Infrastructure/` (`DatabaseFixture`, `MigrationTestSql`, `WorkdirMigrationTests`) | Tests migrieren echte SQLite-Dateien vorwärts/rückwärts, inkl. Legacy-INSERTs vor der Zielmigration |
| Startup-Migration | `src/Softwareschmiede.App/App.xaml.cs` (~Zeile 103) | `MigrateAsync`, danach `EnsureInitialPromptTemplatesAsync` — Muster für Backfill-Schritt nach der Migration |
| UI-Zuweisung | `ProjectDetailViewModel.AssignRepositoryAsync` (Dialog `RepositoryAssignDialog`), `ProjectListViewModel.CreateProjectFromRepository` | Fehler werden über `SetError(ex)` als verständliche Meldung in der Oberfläche angezeigt |
| E2E-Infra | `WpfTestBase` (`CaptureEvidence` mit `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR`, `OpenTestDbContext`, `CreateLocalSourceDirectory`), View-Wrapper unter `src/Softwareschmiede.Tests/E2E/Views` | Konsolidierte E2E-Methoden sind Projektregel |

## Sonderfälle (festgelegt)

- **Repositories ohne Projektbezug:** existieren fachlich nicht (ProjectId ist Pflicht-FK); die Eindeutigkeit gilt global über alle Projekte.
- **Archivierte Projekte:** Archivierung gibt eine Adresse nicht frei — die Eindeutigkeitsprüfung und der DB-Index berücksichtigen Repositories archivierter Projekte uneingeschränkt.
- **Historische Mehrfachzuordnungen:** werden beim Backfill als Konflikt markiert (`UniquenessConflict = true`), bleiben sichtbar/auflösbar und sind vom gefilterten Unique-Index ausgenommen; neue doppelte Zuordnungen werden dennoch immer abgelehnt (Service-Prüfung über alle Zeilen, auch konfliktmarkierte).
- **LocalDirectoryPlugin:** implementiert keinen Normalisierer — generische Fallback-Kanonisierung (Pfad-/URL-Normalisierung, Kleinschreibung).

## Verbindliche Grenzen (aus `app-contract-decisions.md`)

- Rohpayload je Ereignis ≤ 256 KiB durable; Trunkierung mit `rawPayloadTruncated=true` + SHA-256 vor Trunkierung.
- Prompts/Zwischenprompts ≤ 64 KiB UTF-8; Ablehnung statt Trunkierung.
- Idempotenz-/Korrelationskennungen ≤ 128 Zeichen.
- Migrationen nie zerstörerisch; Bestandsinstallationen bleiben funktionsfähig.

## Querschnittsliste

Alle Verwendungsstellen der Repository-Auflösung per Alias/URL: `ScmWorkOrderEventIngestionService` (einzige `candidates[0]`-Stelle), `ScmEventMonitoringService`/`ScmCheckpointSupport` (Gruppierung über `CanonicalOrRaw` — keine Eindeutigkeitsannahme, unverändert), `ProjectService.GetUnassignedRepositoriesAsync` (Importfilter — muss kanonisch statt roh-URL-vergleichend filtern).
