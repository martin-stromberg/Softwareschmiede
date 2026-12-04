# Logik — Bestandsaufnahme

## `DatabasePathResolver`
Datei: `src/Softwareschmiede/Infrastructure/Data/DatabasePathResolver.cs`

Statische, DI-freie Klasse; läuft bewusst synchron **vor** dem Host-/DI-Aufbau (XML-Doku Zeilen 7–12). Keine Logger-Abhängigkeit.

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `ResolvePath(string baseDirectory, string? testDbPathOverride)` | public static | Zentrale Pfadauflösung. Priorität heute: (1) `testDbPathOverride` (Wert von `SOFTWARESCHMIEDE_TEST_DB_PATH`) unverändert zurück, falls nicht leer; (2) produktive Version (`version.json` mit `tagName` ohne „-rc") → `%LocalAppData%\Softwareschmiede\softwareschmiede.db`; (3) RC/versionslos/kaputte `version.json` → `{baseDirectory}\softwareschmiede.db` |
| `IsProductionVersion(string baseDirectory)` | private static | Liest `version.json` synchron; bei `IOException`/`UnauthorizedAccessException`/`JsonException`/`FormatException` konservativ „nicht produktiv" (kein Crash des Starts). Klassifikation delegiert an `UpdatePathChannelResolver.ResolveChannelForTagName` — ein Tag gilt als produktiv, wenn der Kanal `UpdateChannel.Stable` ist |

Aufgerufen von: `App.ConfigureServices` (`src/Softwareschmiede.App/App.xaml.cs:182–184`). Es existiert keinerlei konfigurierbarer Modus — die Auflösung kennt nur Release-Art und Test-Override.

## `App` (Startprozess, WPF)
Datei: `src/Softwareschmiede.App/App.xaml.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `OnStartup` | protected override | Logging (Serilog nach `{BaseDirectory}\logs`), Exception-Hooks, dann `StartupAsync`; bei Startfehler `MessageBox` + `Shutdown(1)` |
| `StartupAsync` | private async | `Host.CreateDefaultBuilder().UseSerilog().ConfigureServices(ConfigureServices).Build()`, `StartAsync`, danach im Scope `db.Database.MigrateAsync()` (Zeile 98 — erzeugt/migriert die DB-Datei beim Start), `EnsureInitialPromptTemplatesAsync`, `RestoreScheduledPromptsAsync`, MainWindow-Anzeige |
| `ConfigureServices` | private static | **Synchron, vor DI-Aufbau:** Zeile 180: `Environment.GetEnvironmentVariable(UpdateE2ETestConfiguration.TestDatabaseEnvironmentVariable)` (=`SOFTWARESCHMIEDE_TEST_DB_PATH`); Zeile 182–184: `DatabasePathResolver.ResolvePath(AppContext.BaseDirectory, testDatabasePath)`; Zeile 193: `Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!)` — legt das Zielverzeichnis der DB immer an; Zeilen 195–198: `AddDbContext<SoftwareschmiedeDbContext>` mit `UseSqlite($"Data Source={dbPath}")`. Außerdem Laden der `UpdateE2ETestConfiguration` (nur aktiv, wenn Test-DB-Pfad gesetzt) |
| `OnExit` | protected override | `Host.StopAsync(10s)`, Dispose, `Log.CloseAndFlush` |

## `AppSettingService`
Datei: `src/Softwareschmiede/Application/Services/AppSettingService.cs` (748 Zeilen)

Generischer Key-Value-Einstellungsspeicher — **persistiert ausschließlich in der SQLite-Datenbank selbst** (`SoftwareschmiedeDbContext _db`, Entity `AppSetting`). Damit für die Datenbankpfad-Konfiguration wegen des Henne-Ei-Problems ungeeignet.

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GetSettingAsync(key, ct)` / `GetIntSettingAsync` / `GetBoolSettingAsync` | public | Lesen einzelner Einstellungen aus `AppSettings`-Tabelle |
| `SetSettingAsync(key, value, ct)` / `SetIntSettingAsync` / `SetBoolSettingAsync` | public | Schreiben/Anlegen von `AppSetting`-Zeilen |
| `GetUpdateSettingsAsync` / `SetUpdateSettingsAsync` | public | Typsichere Update-Einstellungen (`UpdateModeKey = "updates.mode"`, `UpdatePathKey = "updates.pfad"`); Leseabfrage mit festem EF-Tag `UpdateSettingsReadTag` für Testinterception |
| Diverse typsichere Getter/Setter (`GetScmTriggerKeywordAsync`, `GetScmBackmergeModeAsync`, …) | public | jeweils über Key-Konstanten |

Etliche Schlüsselkonstanten (Auswahl): `window.position.x/y`, `ui.designmode.name`, `ki.plugin.default`, `updates.mode`, `updates.pfad`, `repositories.workdir` (in `WorkingDirectorySettingsService`). **Kein Schlüssel für einen Datenbankpfad existiert.**

## `WorkingDirectorySettingsService`
Datei: `src/Softwareschmiede/Application/Services/WorkingDirectorySettingsService.cs`

Speichert das Repository-Arbeitsverzeichnis ebenfalls in der DB (`SoftwareschmiedeDbContext`), Key `repositories.workdir`. Kein dateibasiertes Lesen.

## `UpdatePathChannelResolver`
Datei: `src/Softwareschmiede/Application/Services/Updates/UpdatePathChannelResolver.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `ResolveChannel(string? updatePath)` | public static | Update-Pfad → exklusiver Kanal (`Vorabversionen` → RC, sonst Stable) |
| `NormalizePath(string? updatePath)` | public static | Ungültige/fehlende Werte → `Produktivversionen` |
| `IsValidPath(string? updatePath)` | public static | Prüft auf die zwei bekannten Pfade |
| `ResolveChannelForTagName(string? tagName)` | public static | Klassifiziert installierten Release-Tag: „-rc"-Infix (OrdinalIgnoreCase) → `ReleaseCandidate`; fehlende/leere Tags konservativ → `ReleaseCandidate`. **Einzige Quelle dieser Regel**, wird von `DatabasePathResolver` wiederverwendet |

Konstanten: `StableVersionsPath = "Produktivversionen"`, `PrereleaseVersionsPath = "Vorabversionen"`.

## `UpdateService` — Neustart-Vorbild
Datei: `src/Softwareschmiede/Application/Services/Updates/UpdateService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `StartPreparedUpdateAsync(preparation, ct)` | public | Zeilen 99–103: `await _scriptService.StartScriptAsync(preparation, ct)` und anschließend `_shutdownService.Shutdown()` — das einzige bestehende Muster „externer Prozess starten, dann eigene Instanz beenden". Das Update-Skript (PowerShell, `UpdateScriptService`, `src/Softwareschmiede/Infrastructure/Services/Updates/UpdateScriptService.cs`) wartet auf das Prozessende, kopiert Dateien und startet die exe neu (`Start-Process -FilePath $ExecutablePath`). Einen einfachen Selbst-Neustart ohne Update gibt es **nicht** |

Aufgerufen von: `MainWindowUpdateFlow` (`src/Softwareschmiede.App/ViewModels/MainWindowUpdateFlow.cs:327`).

## `WpfApplicationShutdownService`
Datei: `src/Softwareschmiede.App/Services/WpfApplicationShutdownService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Shutdown()` | public | `Application.Current.Dispatcher.Invoke(() => Application.Current.Shutdown())` — beendet nur, startet nichts neu |

## `RecordingApplicationShutdownService` (Testadapter)
Datei: `src/Softwareschmiede.App/Services/Testing/RecordingApplicationShutdownService.cs`

Ersetzt in der Update-E2E-Umgebung den echten Shutdown: schreibt nur `UpdateE2EEvents.ShutdownRequested` ins Protokoll und lässt die Test-App geöffnet.

## `WpfDialogService` / Dialogmechanismus
Datei: `src/Softwareschmiede.App/Services/WpfDialogService.cs` (Implementierung von `IDialogService`)

`ConfirmDialog(message, title)` ist ein einfacher **Yes/No**-`MessageBox` (`MessageBoxImage.Warning`). Es existiert kein Drei-Wege-Dialog (z. B. Kopieren/Frisch/Abbrechen) und **kein Verzeichnis-/Datei-Auswahldialog für Ordner** — es gibt `ShowOpenFileDialogAsync`/`ShowSaveFileDialogAsync` (Dateien), aber keinen Folder-Browser. `DirectoryStructureBrowserService` (`src/Softwareschmiede/Application/Services/DirectoryStructureBrowserService.cs`) ist entgegen der Vermutung in der Anforderung **kein** lokaler Verzeichniswähler, sondern lädt Verzeichnisstrukturen externer Git-Repositories über Git-Plugins (mit MemoryCache).

## `UpdateE2ETestConfiguration` / `UpdateE2ETestContext`
Dateien: `src/Softwareschmiede.App/Services/Testing/UpdateE2ETestConfiguration.cs`, `UpdateE2ETestContext.cs`

- `EnvironmentVariable = "SOFTWARESCHMIEDE_UPDATE_TEST_CONFIG"` (Pfad zur Testkonfigurations-JSON); `TestDatabaseEnvironmentVariable = "SOFTWARESCHMIEDE_TEST_DB_PATH"` (aus `TerminalSessionService.TestDatabasePathVariable`, `src/Softwareschmiede/Infrastructure/Terminal/TerminalSessionService.cs:23`).
- Aktivierung nur, wenn **beide** Variablen gesetzt sind; ungültige Konfiguration → harter Startfehler (`UpdateE2ETestConfigurationException`), niemals Fallback auf reale Update-Quellen.
- JSON-Felder: `testRoot`, `scenarioFile`, `protocolFile`, `scenarioId`, `gatesDirectory`; abgeleitet `InstallationDirectory = {TestRoot}/installed` (mit eigener `version.json` für die Release-Art-Simulation).

## Sonstige relevante Befunde

- **Keine Datenbank-Kopier-/Migrationslogik** vorhanden: Weder beim Update noch sonst wird `softwareschmiede.db` jemals kopiert oder verschoben (das Update-Skript kopiert nur Programmdateien). Einzige DB-„Migration" ist der EF-Core-Schema-Migrationslauf `db.Database.MigrateAsync()`.
- **Kein Selbst-Neustart-Mechanismus**: Es existiert kein Code, der die eigene exe erneut startet (außer indirekt über das Update-Skript).
- **Mehrinstanzfähigkeit**: kein Mutex/Single-Instance-Mechanismus in `Softwareschmiede.App` — die Anwendung ist mehrinstanzfähig (vgl. Requirement, issue-350).
- **Kaputte/fehlende `version.json`** führt bereits heute zum konservativen Fallback (versionslos → DB im Basisverzeichnis) — ein analoges Fallback-Muster für eine künftige Bootstrap-Konfiguration ist damit im Code etabliert.
