# Detail: Datenmodell, DbContext und Migrationsmechanismus

## `WorkItem` — vollständiges Feldinventar zeitbezogener/laufbezogener Daten

`src/Softwareschmiede/Domain/Entities/WorkItem.cs` (156 Zeilen):

| Feld | Zeile | Typ | Bemerkung |
|---|---|---|---|
| `Id` | 11 | `Guid` | |
| `Status` | 26 | `WorkItemStatus` | als string persistiert |
| `ExecutionStatus` | 29 | `WorkItemExecutionStatus` | persistierter KI-Ausführungsstatus |
| `CreatedAt` | 65 | `DateTimeOffset` | Unix-Millis-Konverter |
| `CompletedAt` | 68 | `DateTimeOffset?` | Unix-Millis-Konverter |
| `ActiveRunId` | 71 | `string?` | flüchtiger Laufzustand |
| `LastHeartbeatUtc` | 74 | `DateTimeOffset?` | wird bei Laufende genullt |
| `LastCliStartUtc` | 77 | `DateTimeOffset?` | „Zeitstempel des letzten echten CLI-Prozessstarts"; wird bei Laufende/Start/Complete/Reset genullt — heutige (unzureichende) Sortierquelle |
| `RunStatus` | 86 | `WorkItemRunStatus?` | nur während aktivem Lauf |
| `RecoveryVersion` | 89 | `int` | Concurrency-Token für Recovery |
| `SuggestedPrompt` / `SuggestedExecuteAfterUtc` | 92/95 | | zeitgesteuerte Prompts |
| `PausedUntilUtc` | 103 | `DateTimeOffset?` | |
| `AcpSessionId` | 120 | `string?` | für `session/load`-Fortsetzung |
| `Kind` / `Purpose` | 131/125 | | Auftragsart / Zweck-Isolation |

**Es existiert kein `LastActivityUtc`** — repo-weite Suche ohne Treffer.

## EF-Core-Persistenzkonvention

`src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs`:

- Z. 13–19: statische Konverter `UnixMillisConverter` (`DateTimeOffset` ↔ `long` Unix-ms) und Nullable-Variante. Begründung im Kommentar: SQLite `ORDER BY` funktioniert nur mit long.
- `WorkItems`-Mapping Z. ~240–260 (Zeitstempel-Konvertierungen konkret Z. 245–251): `Status`/`ExecutionStatus`/`RunStatus` als string; alle Zeitstempel mit den Millisekunden-Konvertern. (Durch die Orchestrierungs-Entities aus Issue #549 ist der DbContext seit `89a46732` um ~290 Zeilen gewachsen; das `WorkItem`-Mapping selbst ist fachlich unverändert, nur weiter unten.)
- Weitere Entities (ScmIncomingEvent, PullRequestReference, ScheduledPromptStore-Tabellen, die neuen Projekt-Orchestrierungs-/OrchestrationMcp-Tabellen u. a.) folgen demselben Muster.

Konsequenz für `LastActivityUtc`: nullable `DateTimeOffset?` mit `NullableUnixMillisConverter`, Persistenzgenauigkeit 1 ms.

## Migrationsmechanismus

- Speicherort: `src/Softwareschmiede/Migrations/`. Konvention: `yyyyMMddHHmmss_<Name>.cs` + `.Designer.cs` + zentraler `SoftwareschmiedeDbContextModelSnapshot.cs`. Der Snapshot wird ausschließlich von `dotnet ef` aktualisiert (Handänderungen an Migrationsklassen sind im Projekt ausdrücklich tabu — die Klassennamen bilden die `__EFMigrationsHistory`-Ids; mechanische Referenzupdates waren nur im Umbenennungsprojekt als deklarierte Ausnahme erlaubt).
- Design-Time-Factory: `SoftwareschmiedeDbContextDesignTimeFactory.cs` (`UseSqlite("Data Source=softwareschmiede-design.db")`) — `dotnet ef` funktioniert ohne Umgebungsvariablen.
- Belegtes Aufrufmuster (aus `docs/features/task/issue-410-…/plan.md`): `dotnet ef migrations add <Name> -p src/Softwareschmiede`. Installiertes dotnet-ef laut Inventar des Issue-410-Projekts: 10.0.10; `Microsoft.EntityFrameworkCore.Design` 11.0.0 ist mit `PrivateAssets=all` referenziert.
- `20261120194435_SchemaStabilityCheck` ist eine absichtlich leere Migration (Schema-Synchronitätsnachweis) — zeigt das etablierte Muster „Migration erzeugen und Leere prüfen".
- Neueste Migration (Stand `d7a09505`): `20261213154732_AddOrchestrationRetentionMarkers`. Die seit `89a46732` hinzugekommenen Migrationen in Reihenfolge: `20261213053406_AddOrchestrationDataFoundations`, `20261213072145_AddOrchestrationMcpServer`, `20261213114509_AddScmProcessingMode`, `20261213141534_AddProjectOrchestrationUiState`, `20261213154732_AddOrchestrationRetentionMarkers` — alle betreffen die neue Projekt-Orchestrierung (neue Tabellen bzw. `Project`-/SCM-Felder wie `OrchestrationPausedUntilUtc` auf `Project`), **keine** Änderung an `WorkItem`-Zeitstempelfeldern. `20261212122134_AddWorkItemAcpSessionId` (hängt `AcpSessionId` an `WorkItem`) bleibt die letzte `WorkItem`-Migration und damit der unmittelbar vergleichbare Präzedenzfall für das neue Feld.
- Relevante jüngere Datenmigrationen mit Backfill-Charakter: `20261201043847_AddScmEventResponseCorrection`, `20261130043455_AddScmEventForceRequested`, `RestoreTerminalBackmergeCheckpoints` (2026-12-12).

## Migrationstests / Upgrade-Sicherheit

`src/Softwareschmiede.IntegrationTests/Infrastructure/`:

- `DatabaseFixture.cs` — erstellt eine echte SQLite-Testdatenbank und migriert vollständig (`MigrateAsync()`).
- `MigrationTestSql.cs` — „Roh-SQL-Hilfen für Migrationstests, die unabhängig vom aktuellen EF-Modell arbeiten" — der Schlüsselbaustein für Backfill-/Upgrade-Tests: Altstand per SQL aufbauen, dann migrieren, dann prüfen.
- `WorkdirMigrationTests.cs` — Muster: `await db.Context.Database.MigrateAsync(<VorgängerMigrationName>)` stellt gezielt den Altstand her, danach `MigrateAsync(<ZielMigration>)`; so wird exakt der Migrationsschritt isoliert getestet.
- `RemoveAutonomWorkItemModelsMigrationTests.cs` — Beleg für einen destruktionsnahen Migrationstest (Tabellenentfernung) mit Datenprüfung.
- `RestoreTerminalBackmergeCheckpointsMigrationTests.cs` — Beleg für eine datenrekonstruierende Migration.
- `ProjectOrchestrationDataMigrationTests.cs` und `OrchestrationMcpServerMigrationTests.cs` — seit `d7a09505` vorhandene, aktuelle Belege desselben Musters für die Orchestrierungsmigrationen.
- `SqliteBusyTimeoutInterceptor.cs` — Parallelitätsinfrastruktur der Integrationstests.

Damit ist der im Requirement geforderte „Migrationstest bzw. Upgrade-Test gegen eine Bestandsdatenbank" mit vorhandenen, erprobten Mitteln realisierbar: Altstand (Vorgänger-Migration) anfahren, repräsentative `WorkItem`-Zeilen mit `LastCliStartUtc`/`CreatedAt` per Roh-SQL einfügen, neue Migration ausführen, Backfill-Werte prüfen.

## Relevante Service-Schreibpfade auf `WorkItem` (für Monotonie/Serialisierung)

`src/Softwareschmiede/Application/Services/WorkItemService.cs`:

- `RunGates` — `ConcurrentDictionary<Guid, SemaphoreSlim>` (deklariert Z. 33); nahezu alle Laufzeit-Schreibvorgänge (`StartAsync`, `CompleteAsync`, `ResetStartAsync`, `SetActiveRunAsync`, `EndActiveRunAsync`, `EnsureActiveRunAsync`) laufen innerhalb dieser pro-Aufgabe-Sperre. Zusätzlich werden `runningGuard`/`runStatusProvider` erst **innerhalb** der Sperre ausgewertet (TOCTOU-/Stale-Write-Schutz, in XML-Kommentaren ausführlich begründet, Issue 342).
- `SetActiveRunAsync` (Z. 1034+): setzt `LastCliStartUtc = now` (Z. 1060) bei jedem echten CLI-Prozessstart.
- `EndActiveRunAsync` (Z. 1079+): nullt `ActiveRunId`, `LastHeartbeatUtc`, `LastCliStartUtc` (Z. 1090), `RunStatus`; setzt `ExecutionStatus = Completed`.
- `EnsureActiveRunAsync` (Z. 1135+): `LastCliStartUtc ??= now` (Z. 1169) — Kommentar „Ein bekannter echter `LastCliStartUtc`-Wert bleibt erhalten (Sortierstabilität der Aufgabenliste)" — hier wurde bereits einmal gegen Sortierinstabilität gearbeitet.
- `GetActiveWorkItemsAsync` (Z. 1209–1220): `AsNoTracking`, `Include(Project/GitRepository)`, Filter `IsActiveOrWaitingPredicate`, Sortierung `OrderByDescending(a => a.LastCliStartUtc ?? a.CreatedAt).ThenBy(Title).ThenBy(Id)` — unbegrenzte gemeinsame Quelle für Anzeige und Zählung.
- (Alle Zeilenangaben ab Z. 552 sind seit `89a46732` um 1 verschoben, weil im Alert-Mapping die Zeile `AlertNumber = alert.AlertNumber` ergänzt wurde — einzige Änderung an dieser Datei im Fast-forward.)
- `WorkItemRecoveryService` (`src/Softwareschmiede/Application/Services/WorkItemRecoveryService.cs`) nutzt `RecoveryVersion` für Recovery-relevante konkurrierende Schreibvorgänge — vorhandenes Concurrency-Token-Muster.

## `ActiveWorkItemPriority` und Live-Statusquelle

- `MainWindowViewModel.MapActiveWorkItemPanelItem` (Z. 492–558) bestimmt die Prioritätsstaffel aus `AiExecutionStatusClassification.Classify(...)` (`Running` wenn laufend) bzw. Klärungsbedarf aus `_scmEventStore.GetWorkItemIdsNeedingClarificationAsync`.
- `LiveRunStatus` kommt aus `IRunningAutomationStatusSource.GetLiveRunStatus` (flüchtig, nicht persistiert) — ein reiner Statuswechsel Running ↔ Waiting verändert `Priority` und damit heute die Position im Datums-Modus (erstes Sortkriterium).
