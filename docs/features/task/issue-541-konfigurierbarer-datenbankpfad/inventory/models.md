# Datenmodell — Bestandsaufnahme

## `AppSetting`
Datei: `src/Softwareschmiede/Domain/Entities/AppSetting.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `Guid` | Eindeutige ID der Einstellung |
| `Key` | `string` | Maschinenlesbarer Schlüssel, z. B. `repositories.workdir` |
| `Value` | `string?` | Optionaler Wert; null/leer bedeutet Default verwenden |
| `UpdatedAt` | `DateTimeOffset` | Zeitpunkt der letzten Aktualisierung |

Anmerkung: `AppSetting` ist die einzige generische Einstellungsentität und wird in der SQLite-Datenbank selbst gespeichert (`DbSet<AppSetting> AppSettings` in `SoftwareschmiedeDbContext`, `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs:61`). Es existiert **kein** datenbankunabhängiges/dateibasiertes Konfigurationsmodell — für die Datenbankpfad-Konfiguration ist derzeit keine Entität oder Datei vorhanden.

## `SoftwareschmiedeDbContext` (relevante Auszüge)
Datei: `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs`

Der Kontext enthält u. a. `DbSet<AppSetting> AppSettings` (Zeile 61) sowie alle fachlichen Bestände (`Projects`, `GitRepositories`, `WorkItems`, `PullRequestReferences`, `PromptTemplates` etc.), die bei einem Datenbankpfadwechsel mit der Datei mitwandern. Der Kontext selbst kennt seinen Dateipfad nicht — der Pfad wird ausschließlich in `App.xaml.cs`/`ConfigureServices` per `UseSqlite($"Data Source={dbPath}")` festgelegt.

## `version.json` (kein EF-Modell, aber zentral für die Pfadauflösung)
Datei: liegt im Anwendungs-Basisverzeichnis (`AppContext.BaseDirectory`); gelesen von `DatabasePathResolver` (privates Nested-Modell `VersionJson` mit Eigenschaft `tagName`) und `ApplicationVersionProvider` (`src/Softwareschmiede/Application/Services/Updates/ApplicationVersionProvider.cs`).

| Feld | Zweck |
|------|-------|
| `version` | Installierte Versionsnummer |
| `tagName` | Release-Tag; ein „-rc"-Infix kennzeichnet Release-Kandidaten (Klassifikation über `UpdatePathChannelResolver.ResolveChannelForTagName`) |
| `commit` | Commit-ID der Installation |
| `createdAtUtc` | Erstellungszeitpunkt |

`version.json` ist ein reines **Lese**-Artefakt des Release-/Update-Prozesses (wird beim Update mit dem Paket ersetzt) und enthält keine benutzerdefinierbaren Konfigurationswerte. Eine beim Update überlebende benutzerseitige Bootstrap-Konfiguration existiert nicht.
