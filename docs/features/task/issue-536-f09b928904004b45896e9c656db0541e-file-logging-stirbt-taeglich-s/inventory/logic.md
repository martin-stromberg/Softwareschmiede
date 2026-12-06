# Bestandsaufnahme: Logik / Konfiguration des Datei-Loggings

## `App` (Serilog-Konfiguration in `OnStartup`)

Datei: `src/Softwareschmiede.App/App.xaml.cs`

Die zentrale und einzige Serilog-Konfiguration der WPF-Anwendung steht in `App.OnStartup` (Zeilen 42–52):

```csharp
var logDirectory = Path.Combine(AppContext.BaseDirectory, "logs");
Directory.CreateDirectory(logDirectory);

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console()
    .WriteTo.File(
        Path.Combine(logDirectory, "softwareschmiede-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 14)
    .CreateLogger();
```

Istzustand der relevanten Parameter:

| Aspekt | Istzustand | Zeile |
|--------|-----------|-------|
| Log-Verzeichnis | `AppContext.BaseDirectory\logs`, wird beim Start per `Directory.CreateDirectory` angelegt | 42–43 |
| Globales Minimum-Level | `Information` | 46 |
| Konsolen-Sink | `WriteTo.Console()` ohne weitere Parameter | 47 |
| File-Sink-Pfad | `logs\softwareschmiede-.log` (Datum wird vom Rolling-Intervall angehängt: `softwareschmiede-YYYYMMDD.log`) | 49 |
| `rollingInterval` | `RollingInterval.Day` | 50 |
| `retainedFileCountLimit` | `14` | 51 |
| `fileSizeLimitBytes` | **nicht gesetzt** — es gilt der Serilog-Default des File-Sinks (1 GiB) | — |
| `rollOnFileSizeLimit` | **nicht gesetzt** — Default ist `false`; bei Erreichen des Größenlimits werden keine weiteren Events in die Datei geschrieben (stiller Logstopp) | — |
| `MinimumLevel.Override` | **keiner vorhanden** — weder für `Microsoft.EntityFrameworkCore.Database.Command` noch für andere Namespaces | — |
| Enrichment / Output-Template | nicht konfiguriert; es gilt das Standard-Template des File-Sinks (`{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}`) | — |

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `OnStartup(StartupEventArgs)` | protected override | Erzeugt `logs`-Verzeichnis, initialisiert `Log.Logger` (s. o.), registriert drei globale Exception-Handler, ruft `StartupAsync` |
| `StartupAsync(StartupEventArgs)` | private | Baut den Generic Host mit `Host.CreateDefaultBuilder().UseSerilog().ConfigureServices(ConfigureServices)` (Zeile 76–79); führt `db.Database.MigrateAsync()` aus (Zeile 97); startet `MainWindow` |
| `OnExit(ExitEventArgs)` | protected override | Stoppt den Host, ruft `Log.CloseAndFlush()` (Zeile 174) |
| `OnDispatcherUnhandledException` / `OnAppDomainUnhandledException` / `OnUnobservedTaskException` | private static | Loggen Exceptions über `Log.Logger` |
| `ConfigureServices(HostBuilderContext, IServiceCollection)` | private static | Registriert u. a. `AddDbContext<SoftwareschmiedeDbContext>` mit `UseSqlite` (Zeilen 194–199); keine EF-Core-Logging-Konfiguration (kein `EnableSensitiveDataLogging`, kein `LogTo`, keine Filterregeln) |

Abonnierte Events: `DispatcherUnhandledException`, `AppDomain.CurrentDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException` (alle auf `Log.Logger` schreibend).
Publizierte Events: keine.

## Logging-Integration von EF Core / Microsoft.Extensions.Logging

- `UseSerilog()` am Host (Zeile 77) bindet `Microsoft.Extensions.Logging` an den statischen `Log.Logger`; sämtliche `ILogger<T>`-Meldungen — inklusive der EF-Core-Kategorien wie `Microsoft.EntityFrameworkCore.Database.Command` — laufen ohne weitere Filterung in denselben File-Sink.
- Da kein `MinimumLevel.Override` existiert, werden EF-Core-`Executed DbCommand`-Meldungen auf `Information`-Level vollständig in die Logdatei geschrieben.
- `AddDbContext<SoftwareschmiedeDbContext>` (Zeilen 194–199) konfiguriert nur `UseSqlite($"Data Source={dbPath}")` und optional einen `UpdateSettingsReadFailureInterceptor` im Update-E2E-Testmodus; keine Logging-Optionen.

## `SoftwareschmiedeDbContext`

Datei: `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs`

- Enthält keine Logging-Konfiguration (kein `LogTo`, kein `UseLoggerFactory`, kein `EnableSensitiveDataLogging`); das Logging erfolgt ausschließlich über die DI-/Host-Integration.
- `LogService` (`src/Softwareschmiede/Application/Services/LogService.cs`) ist der fachliche Protokoll-Service (persistiert `LogEntry`-Entities in der SQLite-Datenbank) und **nicht** Teil des Datei-Loggings — erzeugt aber als EF-Core-Nutzer selbst `Information`-SQL-Logs. Er ist in dieser Bestandsaufnahme nur als Quelle des Logaufkommens relevant, nicht als Änderungsziel.

## Konfigurationsdateien

- Das Projekt `Softwareschmiede.App` enthält **keine** `appsettings.json`/`appsettings.*.json` (kein Treffer im Projektverzeichnis). `Host.CreateDefaultBuilder` liest daher keine Logging-Konfiguration aus einer Datei; die gesamte Serilog-Konfiguration ist hartcodiert in `App.xaml.cs`. Konfiguriert werden per `services.Configure<...>` lediglich fachliche Options (`DirectoryStructureOptions`, `TerminalSessionOptions`, `ScmEvents`) — nichts davon betrifft Logging.
- Die einzigen `appsettings*.json` des Repos gehören zum unabhängigen ASP.NET-Projekt `server/Softwareschmiede.StatusServer` und sind für das Datei-Logging der WPF-App nicht relevant.

## Eingesetzte Paketversionen

Quellen: `src/Softwareschmiede.App/Softwareschmiede.App.csproj` (Zeilen 53–61) und aufgelöste Versionen aus `src/Softwareschmiede.App/obj/project.assets.json`.

| Paket | Deklarierte Version | Aufgelöste Version |
|-------|--------------------|--------------------|
| `Serilog` (Core, transitiv) | — | 4.4.0 |
| `Serilog.Sinks.File` | 7.0.0 | 7.0.0 |
| `Serilog.Sinks.Console` | 6.1.1 | 6.1.1 |
| `Serilog.Extensions.Hosting` | 11.0.0 | 11.0.0 |
| `Microsoft.EntityFrameworkCore` / `.Sqlite` | 11.0.0 | 11.0.0 |
| `Microsoft.Extensions.Logging` | 11.0.0 | 11.0.0 |
| `Microsoft.Extensions.Hosting` | 11.0.0 | 11.0.0 |

Hinweis: In `Serilog.Sinks.File` ab Version 6.x ist das Rollierungsverhalten überarbeitet worden (größenbedingte Rollierung erzeugt sequenznummerierte Dateien, z. B. `softwareschmiede-20251201_001.log`); das genaue Zusammenspiel von `retainedFileCountLimit` mit mehreren größenbedingten Rollierungen pro Tag in der eingesetzten Version 7.0.0 ist im Repo nicht dokumentiert und entspricht einer der offenen Fragen der Anforderung.

## Verwendungsstellen von `Log.Logger` außerhalb der App-Konfiguration

Sämtliche produktiven Logaufrufe laufen über injizierte `ILogger<T>` (Microsoft.Extensions.Logging) oder in `App.xaml.cs` direkt über `Log.Logger`. Es gibt **keine** zweite `LoggerConfiguration` im Produktivcode (Repo-weite Suche nach `LoggerConfiguration`/`WriteTo.`/`MinimumLevel` — Treffer nur in `App.xaml.cs` und in Testcode).

## Dokumentationsstellen zum Logging (Istzustand)

| Datei | Inhalt bezüglich Logging |
|-------|--------------------------|
| `README.md` (Zeile 17) | „Logging: Serilog (Konsole + Rolling File)" |
| `docs/help/stabilitaet/architektur.md` (Zeilen 16, 20, 32, 36, 51, 71, 79, 85) | beschreibt `Log.Logger` als zentrale Senke, „tägliche Rolling-Datei, 14 Tage Aufbewahrung"; Abschnitt „Logging-Overhead" verweist darauf, dass die Rolling-File-Konfiguration den Plattenplatz begrenzt |
| `docs/help/stabilitaet/ablauf-technisch.md` (Zeile 20) | beschreibt die Initialisierung von `Log.Logger` als ersten Startschritt |
| `docs/help/stabilitaet/beschreibung.md` (Zeile 35) | „die einzige Diagnosequelle ist die Serilog-Protokolldatei" |
| `docs/help/stabilitaet/troubleshooting.md` (Zeilen 9–14) | beschreibt Auffinden der Logdateien: `logs`-Verzeichnis im Installationsverzeichnis, `softwareschmiede-YYYYMMDD.log`, „täglich rollierend, 14 Tage Aufbewahrung", Suche nach `[ERR]`/`[WRN]` |
| `.github/copilot-instructions.md` (Zeile 166) | allgemeiner Hinweis auf strukturierte Logs mit Serilog-Enrichment (nicht in der App-Konfiguration umgesetzt) |

Eine Dokumentation, wie EF-Core-Command-Logging für Diagnosezwecke aktiviert/verändert werden kann, existiert **nicht** — es gibt auch keinerlei dokumentierten oder konfigurierbaren Mechanismus dazu, da keine Overrides existieren.
