# Update-sensitive Produktivlogik und Paketintegrationen

Dieses Dokument beschreibt die Produktivpfade, die bei einem Paketupdate am ehesten Verhaltensänderungen zeigen können. Es enthält bewusst keine Update-Empfehlung und keine Quellcodeänderung.

## Kurzüberblick der besonders sensiblen Paketflächen

| Paketgruppe | Produktive Nutzung | Sensitivität |
|---|---|---|
| `msTools.Updater` `0.11.0-rc.8` | vollständige Self-Update-Orchestrierung des StatusServers | sehr hoch: Optionsmodell, Zustandsautomatik, Quellen, Installationsskripte, Locking und Hintergrunddienste kommen aus der Prerelease-Bibliothek |
| eigener Desktop-Updater (kein NuGet-Paket) | Update-Prüfung, Download, SHA-256-Verifikation, PowerShell-Dateiaustausch der WPF-App | sehr hoch für Updates der Plattform-/HTTP-/JSON-APIs, aber unabhängig von `msTools.Updater` |
| `Microsoft.EntityFrameworkCore.Sqlite` + `Microsoft.EntityFrameworkCore.Design` | zwei produktive SQLite-DbContexts, Startmigrationen, 54 bzw. 11 Migrationen | hoch: Schema-Historie, SQL-Übersetzung, Konverter, gefilterte Indizes und Migrationsverhalten |
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | Identity-Basisschema und Benutzerverwaltung des StatusServers | hoch: Sicherheit, Authentifizierung, Schema und bestehende Patchdrift `11.0.1` gegenüber EF `11.0.0` |
| `Microsoft.AspNetCore.SignalR.Client` | ausgehender Remote-Status-Relay-Client der Desktop-App; Testclient in StatusServer-Tests | mittel bis hoch: Reconnect-Verhalten, Invoke-Serialisierung, TestServer-Verdrahtung |
| `Microsoft.Extensions.*` | Generic Host, DI, Options, Logging, HttpClientFactory, MemoryCache, TimeProvider | mittel: breite Querschnittsnutzung, meist indirekt und konsistent auf `11.0.0` |
| Serilog (`Serilog.Extensions.Hosting`, Sinks) | produktives Console-/File-Logging der WPF-App | mittel: v. a. `Serilog.Sinks.File 7.0.0 → 8.0.0` wäre ein Major-Update mit potenziellen Verhaltens-/Konfigurationsänderungen |
| `SQLitePCLRaw.lib.e_sqlite3` | native SQLite-Bibliothek unter EF/SQLite | mittel: native ABI-/Plattformdetails, direkt als Native-Asset referenziert |
| Testpakete (`xunit.v3`, `Microsoft.NET.Test.Sdk`, `Moq`, `FluentAssertions`, `FlaUI`, `coverlet`) | Testinfrastruktur, UI-E2E, Coverage | beeinflussen nicht direkt Produktivverhalten, aber jedes Update-Gate und die Nachweisführung |

## 1. StatusServer-Self-Update über `msTools.Updater`

### Registrierung und Startreihenfolge

`server/Softwareschmiede.StatusServer/Program.cs` bindet das Paket sehr früh ein:

- Zeile 6 importiert `msTools.Updater`, Zeile 17 das servereigene Adapternamespace.
- Zeilen 55-66: `builder.UseAutoUpdate(cfg => cfg.SetInitialConfiguration(updateOptions, databasePath, builder.Environment.ContentRootPath))`.
- Zeilen 68-81: benannter HttpClient `StatusServerUpdate`, `StatusServerUpdateSourceFactory`, `UpdateStatusMapper`, scoped `StatusServerUpdateService`.
- Zeilen 222-223: Datenbankmigration/Initialisierung vor Start.
- Zeile 248: `ApplyPersistedUpdateSettingsAsync()` vor `app.Run()`, damit die Hintergrunddienste der Bibliothek bereits mit persistierten Admin-Werten starten.

Die Startreihenfolge ist damit: Datenbankpfad auflösen → Bibliothek initial konfigurieren → Datenbank migrieren → persistierte Update-Einstellungen lesen und auf laufzeitveränderbare `AutoUpdateOptions` anwenden → Quelle neu bauen → Webanwendung starten.

### Initiale Bibliothekskonfiguration

`server/Softwareschmiede.StatusServer/Update/AutoUpdateApplicationExtensions.cs` konfiguriert in `SetInitialConfiguration`:

- Bindung der Bibliotheksoptionen aus der Konfigurationssektion `Update` (`cfg.BindConfiguration`).
- systemd-Transient-Unit `SoftwareschmiedeStatusServerUpdate`.
- Download-/Arbeitsverzeichnis aus `StatusServerUpdateOptions.WorkingDirectory` (`updates` als Default).
- tägliche Quellprüfung im konfigurierten Zeitfenster; Standard ist 20:00 bis 06:00 und wird wegen Über-Mitternacht-Verhalten als separate Tagesranges abgebildet.
- `PreserveFile("appsettings*.json")` und `PreserveFile("data/*")`; zusätzlich werden nicht unter `data/*` liegende SQLite-Dateien samt `-wal`/`-shm`/`-journal`-Seitendateien geschützt.
- Quelle: `UseGithubSource(..., "statusserver-update.json")` oder `UseLocalFolderSource(...)` für Tests/Offline-Betrieb.

Diese Preserve- und Zeitfensterregeln sind Bibliotheksvertrag. Ein Update von `msTools.Updater` muss insbesondere prüfen, ob Mustersemantik, Zeitfensterbehandlung und systemd-Unit-Verhalten unverändert sind.

### Laufzeitoptionen und Admin-Persistenz

`server/Softwareschmiede.StatusServer/Update/StatusServerAutoUpdateOptionsMapper.cs` bildet Admin-Werte wie folgt ab:

- `Mode != Off` → `AutoUpdateOptions.Enabled`
- `Channel == ReleaseCandidate` → `AllowPrereleaseUpdates`
- `Mode == CheckAndInstall` → `EnableAutomaticDownload`, `EnableAutomaticInstallation` und `ScheduledInstallTime`
- Prüfintervall: 24 × 60 Minuten

Die persistierten Werte liegen in `ServerSettings` und werden über `StatusServerUpdateSettingsCodec` als `stable`/`prerelease`, `off`/`check`/`install` und kulturinvariantes `HH:mm` abgebildet. Details stehen in [models.md](models.md).

### Update-Quelle

`server/Softwareschmiede.StatusServer/Update/StatusServerUpdateSourceFactory.cs` erzeugt die konkrete Quelle:

- `AutoUpdateLocalFolderSource` bei `SourceType=LocalFolder`.
- sonst `AutoUpdateGithubSource` mit Repository `martin-stromberg/Softwareschmiede`, Manifest `statusserver-update.json` und `includePrereleases` nach Admin-Kanal.
- Der HttpClient kommt aus `IHttpClientFactory` und kann das optionale `GitHub:Token` als Bearer-Token tragen. Das ist der Grund für den direkten Konstruktor der Bibliotheksquelle statt nur `UseGithubSource`.
- Bei Kanal-/Einstellungsänderungen wird `AutoUpdateOptions.Source` ersetzt; eine vorherige `AutoUpdateGithubSource` wird disposed.

Wichtige Schema-Nuance: Die GitHub-Quelle parst nach den Testkommentaren das produktive `assets`/`assetUrl`-Manifestformat der Release-CI. Die lokale Testquelle `AutoUpdateLocalFolderSource` erwartet dagegen ein `packages`/`fileName`/`uri`-Format; der URI wird lokal ignoriert und `fileName` im Quellverzeichnis aufgelöst (`server/Softwareschmiede.StatusServer.Tests/TestSupport/TempUpdateSource.cs` Zeilen 46-52). Manifeständerungen müssen daher immer gegen die konkret eingebundene Bibliotheksversion und beide Quelltypen geprüft werden.

### Admin-Oberfläche und manuelle Aktionen

`server/Softwareschmiede.StatusServer/Update/StatusServerUpdateService.cs` ist die zentrale Adapterlaufzeit:

- `GetStatusAsync` liest den Bibliotheksstatus über `IAutoUpdateOrchestrator` und mappt ihn auf das UI-DTO.
- `ApplySettingsAsync` mutiert den prozessweiten `AutoUpdateOptions`-Singleton und ersetzt die Quelle unter einem statischen Semaphor.
- `CheckAndDownloadAsync` führt manuelle Prüfung plus Download aus; dafür wird `Enabled` temporär auf `true` gesetzt, auch wenn die Automation aus ist.
- `StartInstallAsync` lädt ein nur gefundenes Paket bei bestätigter Downtime nach und ruft `InstallAsync(confirmDowntime: true, force: false)`.
- `ResetLockAsync` löscht nur einen vorhandenen und von `IAutoUpdatePackageStore.IsLockStale` als verwaist bewerteten Lock und korrigiert danach den persistierten Status.

Die Admin-Endpunkte in `server/Softwareschmiede.StatusServer/Endpoints/AdminEndpoints.cs` sind:

- `POST /admin/settings/update` — Kanal/Modus/Installationszeit validieren, speichern und sofort anwenden (Zeilen 348-391).
- `POST /admin/settings/update/check` — manuelle Prüfung/Download; nur `AutoUpdateOutcome.Failed` wird als Fehler gemeldet (Zeilen 394-402).
- `POST /admin/settings/update/install` — erfordert Checkbox `confirmDowntime`; nur `AutoUpdateResultCode.InstallationStarted` führt zur statischen Neustartseite ohne Redirect (Zeilen 404-440).
- `POST /admin/settings/update/lock-reset` — verwaisten Lock zurücksetzen (Zeilen 443-451).

Die UI in `server/Softwareschmiede.StatusServer/Pages/AdminPagesComposer.cs` zeigt installierte/verfügbare Version, letzte Prüfung, Lock-Status, Logpfad, letzten Fehler und bei verwaistem Lock einen Reset. Der Update-State wird direkt als `msTools.Updater.AutoUpdateState` interpretiert (Zeilen 531-553).

### Bibliotheksrisiko durch Prerelease und TFM

`msTools.Updater` liegt nur als lokale Datei `external/msTools.Updater/msTools.Updater.0.11.0-rc.8.nupkg` vor. Die Paketmetadaten targetieren `net10.0`, während der Server `net11.0` targetiert. Die Abhängigkeiten der Bibliothek sind `Microsoft.Extensions.* 10.0.7` und `System.Management 10.0.11`. `dotnet list package --outdated` kann keine neuere Version in den konfigurierten Quellen finden. Jede Änderung an `Microsoft.Extensions.*` oder .NET-Laufzeit kann daher auch die Kompatibilität dieses lokalen net10.0-Prerelease berühren.

## 2. Desktop-Self-Update der WPF-App

Der Desktop-Updater ist eigenentwickelt und verwendet **nicht** `msTools.Updater`.

### Beteiligte Produktivkomponenten

- `src/Softwareschmiede/Application/Services/Updates/ApplicationVersionProvider.cs` — liest `version.json` aus dem Installationsverzeichnis, validiert strikt SemVer über `UpdateVersionComparer` und liefert `InstalledVersionInfo`.
- `src/Softwareschmiede/Infrastructure/Services/Updates/GitHubReleaseClient.cs` — fragt `https://api.github.com/repos/martin-stromberg/Softwareschmiede/releases?per_page=100` paginiert ab, filtert Drafts, SemVer-invalides und kanalfremde Releases, sucht `release.zip` und `update.json`, validiert HTTPS- und GitHub-Host-URLs und erzeugt Download-Fallbackrouten über GitHub-Asset-API-URLs.
- `src/Softwareschmiede/Application/Services/Updates/UpdateService.cs` — serialisiert Prüfungen über ein Gate, vergleicht installierte und Kandidatenversion strikt nach SemVer-Präzedenz, erzwingt Kanalvertrag defensiv und orchestriert Prepare/Start/Shutdown.
- `src/Softwareschmiede/Infrastructure/Services/Updates/UpdatePackageService.cs` — lädt primär per Browser-URL, bei HTTP 5xx einmalig per API-Fallback, verifiziert SHA-256 aus `update.json`, entpackt, verlangt `Softwareschmiede.exe` und `version.json` im Paketroot und erzeugt das Update-Skript.
- `src/Softwareschmiede/Infrastructure/Services/Updates/UpdateScriptService.cs` — schreibt `updates/update.ps1`, sucht PowerShell (`powershell.exe`, dann `pwsh`), startet das Skript ggf. elevated. Das Skript wartet bis zu 15 Sekunden auf den App-Prozess, beendet ihn danach force, kopiert alle extrahierten Dateien über das Zielverzeichnis und startet die Anwendung neu.
- `src/Softwareschmiede/Application/Services/Updates/CliUpdateSafetyService.cs` — prüft aktive CLI-Aufgaben. Bekannt limitierte KI-Plugins gelten nicht als Risiko; aktive Heartbeats nach `WorkItemRunActivity.IsActive` erfordern eine Benutzerbestätigung.
- `src/Softwareschmiede.App/ViewModels/MainWindowUpdateFlow.cs` — koordiniert Startautomatik, manuelle Prüfung und Installation. Der Ablauf ist generationengeschützt: geänderte Update-Einstellungen verwerfen laufende Versuche; vor Download und unmittelbar vor Updater-Start werden die gespeicherten Werte erneut gelesen.

### Einstellungs- und Kanalverhalten

- `updates.mode` steuert Aus / nur prüfen / beim Programmstart prüfen und installieren.
- `updates.pfad` wählt exklusiv `Produktivversionen` (stabile Releases) oder `Vorabversionen` (RCs).
- Der Resolver bildet unbekannte/fehlende Werte auf Produktivversionen ab; der Tag der installierten Version wird anhand `-rc` klassifiziert.
- Ein Kanalwechsel invalidiert ein bereits angezeigtes Update-Angebot; ein Kanal-Konflikt zur installierten Version blockiert das Update nicht, erzeugt aber einen Hinweis.

### Besondere Update-Risiken

- Die Desktop-App tauscht ihr eigenes Programmverzeichnis aus. Pfadvalidierung in `UpdatePackageService` beschränkt Update-Artefakte auf das Basisverzeichnis.
- Das PowerShell-Skript beendet die Anwendung nach Timeout force. Es ist deshalb besonders kritisch, dass Tests und Paketupdates keine zusätzlichen Start- oder Shutdown-Verzögerungen einführen.
- Das ZIP wird erst nach SHA-256-Manifestprüfung entpackt; fehlt das Manifest, bricht die Vorbereitung ab.
- Die GitHub-Pagination akzeptiert nur HTTPS-Links auf `api.github.com` unter dem Repository-Releases-Pfad oder der numerischen `/repositories/{id}/releases`-Form.
- Der Dateiaustausch ist nicht transaktional. EF-/SQLite-Paketänderungen können zusätzlich die Dateien `*.db`, `*-wal`, `*-shm` und den Zeitpunkt offener Verbindungen beeinflussen.

## 3. EF-Core-/SQLite-Produktivpfade

### Desktop-App

- `SoftwareschmiedeDbContext` ist der zentrale Produktivkontext der WPF-App.
- Der Start führt Migrationen aus, bevor Prompttemplates, Canonical-Address-Backfill, Scheduled Prompts und Orchestrierungswiederherstellung laufen.
- Die Anwendung nutzt EF nicht nur als CRUD-Schicht, sondern als durable Queue/Event-Sourcing-Grundlage für SCM und Orchestrierung. Unique-Indizes, Konfliktverhalten, SQL-Übersetzung, Concurrency-Tokens und Transaktionen sind fachlich relevant.
- Das SQLite-spezifische Zeitmodell persistiert `DateTimeOffset` als Unix-ms und nutzt deutsche Legacy-Tabellen-/Spalten-/Enum-Werte. Details stehen in [models.md](models.md).

### StatusServer

- `StatusServerDbContext` erbt vom Identity-Kontext und verwaltet zusätzlich Relay-Tokens, ServerSettings, GitHub-App-/Webhook-/Issue-/Statistikbestände und SCM-Workorders.
- Der Server führt beim Start `MigrateAsync` aus und legt danach Identity-Rollen an.
- Update-Einstellungen für `msTools.Updater` liegen ebenfalls in dieser SQLite-Datenbank; die Update-Automatisierung ist daher von derselben Persistenz abhängig, die der Update-Dateiaustausch schützen muss.

## 4. SignalR-/ASP.NET-Integrationen

`src/Softwareschmiede/Application/Services/RemoteStatusRelayClient.cs` kapselt `Microsoft.AspNetCore.SignalR.Client.HubConnection`:

- `HubConnectionBuilder().WithUrl(hubUrl, AccessTokenProvider=token).WithAutomaticReconnect().Build()`
- Events `Closed`, `Reconnecting`, `Reconnected` werden an die eigene Abstraktion durchgereicht.
- Hub-Aufrufe: `RegisterInstance` und `PushSnapshot`.
- `ConfigureOptions` ist ein Test-Hook für `TestServer`/Transportkonfiguration.

Die Serverseite registriert in `Program.cs` `AddSignalR`; die StatusContracts liegen in einem paketlosen gemeinsamen Projekt. Ein SignalR-Client-Update kann Verhalten bei Reconnect, Serialisierung der Records, Transportauswahl und Testserver-Interoperabilität beeinflussen.

## 5. Logging- und Microsoft-Extensions-Integrationen

`src/Softwareschmiede.App/App.xaml.cs` erzeugt den Generic Host mit `.UseSerilog()` und registriert eine große Menge scoped/singleton/hosted Services. Die wichtigsten Paketberührungspunkte:

- `Microsoft.Extensions.Hosting` steuert Host-Lebenszyklus und Hosted Services.
- `Microsoft.Extensions.DependencyInjection` trägt das komplette Scope-/Lifetime-Modell.
- `Microsoft.Extensions.Logging` + Serilog-Integration liefern produktive Diagnose.
- `Microsoft.Extensions.Caching.Memory` wird per `services.AddMemoryCache()` registriert.
- `Microsoft.Extensions.Options` bindet Update-, Directory-, Terminal- und SCM-Optionen.

`src/Softwareschmiede.App/AppLoggingConfiguration.cs` konfiguriert Serilog konkret:

- globales Minimum-Level `Information`.
- Override `Microsoft.EntityFrameworkCore.Database.Command` auf `Warning`, optional auf `Information` bei `SOFTWARESCHMIEDE_EF_CORE_COMMAND_LOGGING=1`.
- Console-Sink.
- File-Sink `logs/softwareschmiede-.log`, tägliche Rollierung, 100 MiB Dateilimit, `rollOnFileSizeLimit=true`, Retention 14 Dateien.

Gerade `Serilog.Sinks.File 7.0.0 → 8.0.0` ist ein Major-Update und muss wegen Rollierungs-/Retention-Semantik gesondert bewertet werden.

## 6. Test- und Update-Nachweispfade

Die produktiven Update-Pfade sind stark testgestützt. Für spätere Paketupdates relevante Testfamilien:

- Desktop-Update-Service und Versionsvergleich: `src/Softwareschmiede.Tests/Application/Services/Updates/`
- Desktop-Update-E2E-Hilfen: `src/Softwareschmiede.App/Services/Testing/Update*` plus Tests unter `src/Softwareschmiede.Tests/App/ViewModels/MainWindowViewModelUpdate*`
- Update-Einstellungen in EF: `src/Softwareschmiede.Tests/Application/Services/AppSettingServiceTests_UpdateSettings.cs`
- StatusServer-Update-Orchestrierung: `server/Softwareschmiede.StatusServer.Tests/Update/`
- StatusServer-Admin-Endpunkte: `server/Softwareschmiede.StatusServer.Tests/Auth/AdminUpdateSettingsTests.cs`
- Remote-Status/SignalR: Integration- und StatusServer-Testprojekte mit `Microsoft.AspNetCore.Mvc.Testing` und SignalR-Client.

Die konkrete Testinventarliste und der gemessene Ausgangszustand stehen in [tests.md](tests.md).
