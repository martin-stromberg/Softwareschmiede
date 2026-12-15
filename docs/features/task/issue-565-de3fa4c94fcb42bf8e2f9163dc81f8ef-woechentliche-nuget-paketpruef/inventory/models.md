# Modell-, EF-Core- und Persistenzinventar

Dieses Dokument erfasst die modell- und persistenzseitigen Abhängigkeiten, die bei NuGet-Updates von `Microsoft.EntityFrameworkCore.*`, `Microsoft.AspNetCore.Identity.EntityFrameworkCore`, `Microsoft.Extensions.*` und `msTools.Updater` relevant sind. Es ist eine Bestandsaufnahme ohne Produktivänderung.

## Verwendete EF-Core-Pakete

| Bereich | Paket | aktuelle Version | Zweck im Stand |
|---|---|---:|---|
| Desktop/Core | `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.0` | SQLite-Provider der Anwendungsdatenbank (`SoftwareschmiedeDbContext`) |
| Desktop/Core | `Microsoft.EntityFrameworkCore.Design` | `11.0.0` | Design-Time-/Migrationsunterstützung, `PrivateAssets=all` |
| Desktop-Tests | `Microsoft.EntityFrameworkCore.InMemory` | `11.0.0` | InMemory-Provider in `Softwareschmiede.Tests` |
| StatusServer | `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.0` | SQLite-Provider der Serverdatenbank (`StatusServerDbContext`) |
| StatusServer | `Microsoft.EntityFrameworkCore.Design` | `11.0.0` | Design-Time-/Migrationsunterstützung, `PrivateAssets=all` |
| StatusServer | `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | `11.0.1` | Identity-Tabellen und `IdentityDbContext` |
| Integrationstests | `Microsoft.EntityFrameworkCore.Sqlite` | `11.0.0` | sqlite-basierte Server-/Integrationspfade |

Die Versionspatchdrift ist fachlich relevant: Das EF-/ASP.NET-Paketset ist nicht durchgehend auf einer Patchlinie. `Microsoft.AspNetCore.Identity.EntityFrameworkCore` steht bereits auf `11.0.1`, die direkt referenzierten EF-Core-Pakete auf `11.0.0`.

## Desktop-Anwendung: `SoftwareschmiedeDbContext`

Datei: `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs`

### Registrierung und Migration

- Die WPF-App registriert den Kontext in `src/Softwareschmiede.App/App.xaml.cs` mit `UseSqlite($"Data Source={dbPath}")` (Zeilen 270-272).
- Beim Start führt die App `await db.Database.MigrateAsync()` aus (Zeilen 102-105). Danach laufen bewusst erst Prompttemplate-Initialisierung, der idempotente Canonical-Address-Backfill und das Re-Arming persistierter zeitgesteuerter Prompts.
- Im Testmodus kann `UpdateSettingsReadFailureInterceptor` zusätzlich als EF-Interceptor registriert werden (Zeilen 272-274). Der Interceptor gehört zu den Update-E2E-Hilfen und attackiert gezielt die Update-Einstellungs-Leseabfrage.

### Schema und Datenbestand

Der Kontext enthält 32 `DbSet`-Properties. Gruppiert:

- Projekt-/Aufgabenkern: `Projects`, `GitRepositories`, `RepositoryStartConfigurations`, `RepositoryInitializationConfigurations`, `WorkItems`, `IssueReferences`, `AlertReferences`, `PullRequestReferences`, `PullRequestWorkflowRuns`, `Todos`, `ScheduledPrompts`.
- Verlauf/Protokoll/Diff: `LogEntries`, `TestResults`, `DiffResults`, `DiffBlocks`, `DiffLines`, `DiffCaches`.
- Konfiguration und Benachrichtigungen: `PluginConfigurations`, `AppSettings`, `PromptTemplates`, `NotificationSettings`, `NotificationAudioFiles`, `NotificationDispatchLogs`.
- SCM-Puffer: `ScmIncomingEvents`, `ScmContentSnapshots`, `ScmObservationCheckpoints`, `ScmOutgoingActions`, `ScmTaskLeases`.
- Orchestrierung: `OrchestrationPrompts`, `ProjectOrchestrationEvents`, `ProjectOrchestrationStreamWatermarks`, `ProjectOrchestrationProcessedEventMarkers`, `ProjectOrchestrationAuditEntries`, `ProjectOrchestrationTranscriptEntries`, `ProjectOrchestrationUserPrompts`, `OrchestrationMcpTokens`, `OrchestrationMcpIdempotentRequests`, `OrchestrationMcpConfirmations`.

### EF-Verhaltensmuster mit Update-Risiko

- `DateTimeOffset` wird konsequent über eigene `ValueConverter` als Unix-Millisekunden (`long`) persistiert; nullable Varianten entsprechend (Zeilen 13-19). SQLite-Sortierung hängt an dieser Konvention.
- Viele Enums werden per `HasConversion<string>()` persistiert. Zusätzlich pint `PinLegacySchemaNames` zahlreiche Tabellen-, Spalten- und Enum-Werte auf historische deutsche Bezeichner (Zeilen 878-1079), damit CLR-Umbenennungen keine Schema-/Datenmigration erzwingen. Beispiele: Tabelle `Projekte`, `Aufgaben`, `IssueReferenzen`, Spalten wie `AufgabeId`, Enum-Werte wie `Aktiv`, `Gestartet`, `KiAntwort`, `Ton`.
- `WorkItem.RecoveryVersion` ist als Concurrency-Token konfiguriert (Zeilen 260-262).
- Mehrere eindeutige und gefilterte Indizes sind fachlich bedeutsam, insbesondere `UX_GitRepositories_CanonicalAddress` (Zeilen 199-202), `IssueReference.SourceKey`, `AlertReference.SourceKey`, Pull-Request-Kombinationsindex `Provider/RepositoryId/PullRequestNumber` und Orchestrierungs-Dedup-/Sequenzindizes.
- `HasFilter("[CanonicalAddress] IS NOT NULL AND [UniquenessConflict] = 0")` und `HasFilter("[Rolle] = 'ReviewSource'")` sind SQLite-/Provider-spezifische SQL-Fragmente. EF- oder SQLite-Provider-Updates können hier Übersetzung, Migrationsscripting oder Verhaltensdetails berühren.
- Kaskaden sind bewusst unterschiedlich gesetzt: viele `Cascade`-Beziehungen, aber z. B. `WorkItem.GitRepository` und `DiffResult.GitRepository` mit `SetNull`.
- `TimeSpan` für `TestResult.Duration` wird über Ticks persistiert (Zeilen 418-421).

### Migrationen

`src/Softwareschmiede/Migrations` enthält 54 reguläre Migrationsdateien. Die jüngsten Migrationsnamen im Stand sind:

1. `20261122125707_AddWorkItemKind`
2. `20261130043455_AddScmEventForceRequested`
3. `20261201043847_AddScmEventResponseCorrection`
4. `20261212085726_RestoreTerminalBackmergeCheckpoints`
5. `20261212122134_AddWorkItemAcpSessionId`
6. `20261213053406_AddOrchestrationDataFoundations`
7. `20261213072145_AddOrchestrationMcpServer`
8. `20261213114509_AddScmProcessingMode`
9. `20261213141534_AddProjectOrchestrationUiState`
10. `20261213154732_AddOrchestrationRetentionMarkers`

## Desktop-Update-Einstellungen in `AppSettings`

Dateien:

- `src/Softwareschmiede/Application/Services/AppSettingService.cs`
- `src/Softwareschmiede/Application/Services/Updates/UpdateModels.cs`
- `src/Softwareschmiede/Application/Services/Updates/UpdatePathChannelResolver.cs`

Persistenzschlüssel in der Desktop-Datenbank:

| Schlüssel | Wertformat | Default bei fehlendem/ungültigem Wert |
|---|---|---|
| `updates.mode` | `UpdateMode` als Zahl (`0`=Off, `1`=CheckOnly, `2`=CheckAndRunAtStartup) | `CheckOnly` |
| `updates.pfad` | `Produktivversionen` oder `Vorabversionen` | `Produktivversionen` |

`GetUpdateSettingsAsync` liest beide Werte gemeinsam mit dem EF-Abfragetag `UpdateSettings.Read` (AppSettingService Zeilen 734-755). `SetUpdateSettingsAsync` validiert Enum- und Pfadwert und schreibt beide Schlüssel in einem Speichervorgang (Zeilen 765-805).

Kanalregeln des Desktop-Updates:

- `UpdatePathChannelResolver.ResolveChannel` bildet `Vorabversionen` auf `UpdateChannel.ReleaseCandidate` ab; alle anderen Werte auf `Stable` (Zeilen 26-29).
- `NormalizePath` normalisiert fehlende/unbekannte Werte auf `Produktivversionen` (Zeilen 37-40).
- `ResolveChannelForTagName` klassifiziert installierte Versionen anhand des `-rc`-Infixes; fehlende/leere Tags gelten konservativ als ReleaseCandidate (Zeilen 60-67). Dieselbe Regel wird laut Kommentar vom `DatabasePathResolver` wiederverwendet, wodurch der Update-Tag auch die Wahl der Datenbank beeinflussen kann.

## StatusServer: `StatusServerDbContext`

Datei: `server/Softwareschmiede.StatusServer/Data/StatusServerDbContext.cs`

### Registrierung und Migration

- `Program.cs` löst `Data:DatabasePath` vor der Update-Konfiguration auf; Default ist `<ContentRoot>/data/statusserver.db` (Zeilen 60-61).
- Der Kontext wird mit `UseSqlite($"Data Source={databasePath}")` registriert (Zeilen 86-87).
- `StatusServerDatabaseInitializer.InitializeAsync` führt beim Start `db.Database.MigrateAsync()` aus und stellt danach die Identity-Rollen `Administration` und `Ueberwacher` idempotent sicher (`server/Softwareschmiede.StatusServer/Data/StatusServerDatabaseInitializer.cs` Zeilen 20-35).

### Schema und Datenbestand

Der Kontext erbt von `IdentityDbContext<ApplicationUser, IdentityRole, string>` und verwaltet zusätzlich 17 eigene `DbSet`-Properties:

- Sicherheit/Einstellungen: `RelayTokens`, `ServerSettings`, `GitHubAppConnections`.
- GitHub-Eingänge und Installationen: `GitHubWebhookDeliveries`, `GitHubAppInstallations`, `GitHubAppInstallationRepositories`, `GitHubReconciliationCheckpoints`.
- SCM-Arbeitspuffer: `ScmWorkOrders`, `ScmWorkOrderEventStreams`.
- GitHub-Katalog/Issues: `GitHubRepositoryCatalogEntries`, `GitHubRepositoryIssues`, `GitHubRepositoryIssueEvents`.
- Statistik: `GitHubRepositoryStatisticsSyncStates`, `GitHubRepositoryStatisticsSnapshots`, `GitHubRepositoryStatisticsMonthlyPoints`, `GitHubRepositoryStatisticsBacklogPoints`.

### EF-Verhaltensmuster mit Update-Risiko

- Wie in der Desktop-DB werden `DateTimeOffset`-Werte als Unix-ms (`long`) gespeichert (Zeilen 15-21).
- Identity wird durch die Basisklasse eingebunden; zusätzlich wird `ApplicationUser.LockoutEnd` auf den Nullable-Unix-ms-Konverter gelegt (Zeilen 79-82).
- `RelayToken.TokenHash` hat einen Unique-Index; `ConsumerKind` wird als String persistiert (Zeilen 84-94).
- `ServerSetting` nutzt `Key` als Primärschlüssel und `Value` mit MaxLength 500 (Zeilen 96-101).
- `ScmWorkOrder` enthält viele string-konvertierte Enums und eine Reihe eindeutiger/abfragerelevanter Indizes: `DeduplicationKey`, `EventVersionKey`, `(EventStreamKey, ServerSequence)`, `(ConsumerKind, Status, NextAttemptUtc)` sowie Lease-/Completion-Indizes (Zeilen 155-194).
- Mehrere GitHub-Statistik-Enums (`Status`, `ScanKind`, `CredentialKind`, `TrendState`) werden als Strings persistiert (Zeilen 267-307).
- Zahlreiche CASCADE-Beziehungen hängen an `GitHubAppConnection` bzw. `GitHubRepositoryCatalogEntry`; ein Provider-/Migrationsverhalten an Cascades oder Sequenzen ist daher update-sensitiv.

### Migrationen

`server/Softwareschmiede.StatusServer/Migrations` enthält 11 reguläre Migrationsdateien. Die jüngsten Migrationsnamen im Stand sind:

1. `20261128095408_UserTheme`
2. `20261205075817_GitHubAppConnections`
3. `20261205102027_GitHubWebhookDeliveries`
4. `20261205105730_GitHubAppInstallations`
5. `20261205120735_ScmWorkOrders`
6. `20261205145807_GitHubReconciliationCheckpoints`
7. `20261205150426_ScmWorkOrderEventVersionKeys`
8. `20261211080133_RepositoryIssueStatistics`
9. `20261213003351_GitHubWebhookPayloadTruncation`
10. `20261213031955_ScmConsumerSequences`

## StatusServer-Update-Einstellungen in `ServerSettings`

Dateien:

- `server/Softwareschmiede.StatusServer/Security/ServerSettingsService.cs`
- `server/Softwareschmiede.StatusServer/Update/StatusServerUpdateSettings.cs`
- `server/Softwareschmiede.StatusServer/Update/StatusServerUpdateSettingsCodec.cs`

Persistenzschlüssel in der StatusServer-Datenbank:

| Schlüssel | Wertformat | Default bei fehlendem/ungültigem Wert |
|---|---|---|
| `UpdateChannel` | `stable` oder `prerelease` | `stable` / `StatusServerUpdateChannel.Stable` |
| `UpdateAutomationMode` | `off`, `check` oder `install` | `off` / `StatusServerAutomationMode.Off` |
| `UpdateInstallTime` | kulturinvariantes `HH:mm` | `03:00` |

Der Codec ist die zentrale Mapping-Stelle für Formularwerte, Persistenz und gerenderte Optionen. Bei neuen Enum-Membern müssten `TryParse*` und `Format*` dort gemeinsam gepflegt werden.

`GetUpdateSettingsAsync` liest alle drei Werte in einer Abfrage und fällt je Feld separat auf Defaults zurück (ServerSettingsService Zeilen 115-135). `SetUpdateSettingsAsync` schreibt alle drei Schlüssel als Upsert unter dem prozessweiten Schreiblock (Zeilen 142-167).

## `msTools.Updater`-Modellgrenzen

Die StatusServer-eigenen Update-Modelle sind bewusst dünne Adapter um die Bibliothek:

- `StatusServerUpdateOptions` (Host-Konfiguration): RepositoryOwner/RepositoryName, `statusserver-update.json`, `updates`, `Github`/`LocalFolder`, Prüfzeitfenster.
- `StatusServerUpdateSettings` (Admin-/DB-Einstellungen): Kanal, Modus, optionale Installationszeit.
- `StatusServerUpdateStatus` (UI-DTO): installierte/verfügbare Version, `msTools.Updater.AutoUpdateState`, letzte Prüfung, letzter Fehler, Lock-Status, Logpfad.
- `UpdateStatusMapper` kombiniert `IInstalledVersionProvider`, `IAutoUpdatePackageStore.IsLockStale` und `AutoUpdateStatusSnapshot` zu diesem DTO.

Damit hängen die konkreten Zustände (`AutoUpdateState`), Ergebnis-Codes (`AutoUpdateOutcome`, `AutoUpdateResultCode`), Orchestrierung (`IAutoUpdateOrchestrator`), Quelltypen (`AutoUpdateGithubSource`, `AutoUpdateLocalFolderSource`), Optionsfelder und Hintergrunddienste unmittelbar an der lokalen Prerelease-Bibliothek `msTools.Updater 0.11.0-rc.8`.
