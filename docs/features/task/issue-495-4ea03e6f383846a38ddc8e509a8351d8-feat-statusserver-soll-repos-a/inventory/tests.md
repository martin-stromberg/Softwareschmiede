# Test-Bestand und Test-Ausgangszustand

## Test-Ausgangszustand vor der Umsetzung

- Zeitpunkt (mit Zeitzone): Erfassung des Ausgangszustands am 2026-12-08 ab 05:07:49 +01:00; Build- und Testläufe bis ca. 05:20 +01:00.
- Branch und Commit-ID: `task/issue-495-4ea03e6f383846a38ddc8e509a8351d8-feat-statusserver-soll-repos-a`, Commit `a0bbea7b2d91356280b6b2cc437e34b67fcd04bf`.
- Uncommittete Änderungen im getesteten Stand: keine verfolgten Dateiänderungen; das Feature-Verzeichnis war bereits als untracked vorhanden und enthielt vor dieser Bestandsaufnahme `requirement.md` und `todo.md`. Die hier dokumentierten Inventory-/Testresultat-Dateien entstanden erst während der Bestandsaufnahme und gehören nicht zum ursprünglichen Ausgangszustand.
- Testumgebung und Runtime-/SDK-Versionen: Windows/Git-Bash-MSYS (`MINGW64_NT-10.0-26300`), .NET SDK `11.0.100`, installierte relevante Runtimes `Microsoft.NETCore.App 11.0.0` und `Microsoft.WindowsDesktop.App 11.0.0`.
- Testumgebungsvariable: Alle `dotnet test`-Aufrufe erfolgten mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, wie für diese Sandbox vorgeschrieben.
- Ermittelte Testsuiten und Quellen der Testbefehle: CI-Workflows `.github/workflows/pr-staging-ci.yml` und `.github/workflows/staging-ci.yml` definieren die regulären blockierenden Lanes `src/Softwareschmiede.Tests`, `src/Softwareschmiede.IntegrationTests` und `server/Softwareschmiede.StatusServer.Tests` sowie separate, nicht blockierende OS-interface-Lanes für die beiden ersten Projekte. Die Repository-Anweisungen in `CLAUDE.md` verlangen einen vollständigen Build vor Tests und verbieten `--no-build`; deshalb wurde vorab die gesamte Solution gebaut und bei den Tests bewusst nicht `--no-build` verwendet.

## Build-Nachweis

| Lauf | Befehl | Arbeitsverzeichnis | Exit-Code | Ergebnis | Nachweis |
|------|--------|--------------------|-----------|----------|----------|
| Build Debug | `dotnet build Softwareschmiede.slnx -c Debug` | Projektwurzel | 0 | erfolgreich, 0 Warnungen, 0 Fehler, 9,98 s | [build-debug.log](test-results/build-debug.log) |

## Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| Regular `Softwareschmiede.Tests` | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj -c Debug --filter "Category!=OsInterface" --results-directory "docs/features/task/issue-495-4ea03e6f383846a38ddc8e509a8351d8-feat-statusserver-soll-repos-a/inventory/test-results/softwareschmiede-tests" --logger "trx;LogFileName=test-results.trx" --logger "console;verbosity=normal"` | Projektwurzel | 0 | 3213 | 0 | 3 | [Konsole](test-results/softwareschmiede-tests.log), [TRX](test-results/softwareschmiede-tests/test-results.trx) |
| Regular `Softwareschmiede.IntegrationTests`, Initialversuch | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj -c Debug --filter "Category!=OsInterface" --results-directory "docs/features/task/issue-495-4ea03e6f383846a38ddc8e509a8351d8-feat-statusserver-soll-repos-a/inventory/test-results/integration-tests" --logger "trx;LogFileName=test-results.trx" --logger "console;verbosity=normal"` | Projektwurzel | unbekannt | 445 | 0 | 0 | [Konsole](test-results/integration-tests.log), [TRX](test-results/integration-tests/test-results.trx) |
| Regular `Softwareschmiede.StatusServer.Tests` | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj -c Debug --results-directory "docs/features/task/issue-495-4ea03e6f383846a38ddc8e509a8351d8-feat-statusserver-soll-repos-a/inventory/test-results/statusserver-tests" --logger "trx;LogFileName=test-results.trx" --logger "console;verbosity=normal"` | Projektwurzel | 0 | 256 | 0 | 0 | [Konsole](test-results/statusserver-tests.log), [TRX](test-results/statusserver-tests/test-results.trx) |
| Regular `Softwareschmiede.IntegrationTests`, Wiederholung | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj -c Debug --filter "Category!=OsInterface" --results-directory "docs/features/task/issue-495-4ea03e6f383846a38ddc8e509a8351d8-feat-statusserver-soll-repos-a/inventory/test-results/integration-tests-rerun" --logger "trx;LogFileName=test-results.trx" --logger "console;verbosity=normal"` | Projektwurzel | 0 | 445 | 0 | 0 | [Konsole](test-results/integration-tests-rerun.log), [TRX](test-results/integration-tests-rerun/test-results.trx) |

Hinweis zum Initialversuch der IntegrationTests: Die Testsummary und das TRX zeigen 445 erfolgreiche Tests ohne Fehler. Die umgebende Bash-/`tee`-Pipeline blieb nach bereits abgeschlossenem Testprozess hängen und wurde erst danach beendet; deshalb ist der exakte Shell-Exit-Code dieses ersten Laufs nicht belegt. Der Wiederholungslauf mit identischem fachlichem Testumfang und direkter Dateiausgabe endete sauber mit Exit-Code 0. Der ursprüngliche Lauf wurde nicht überschrieben.

## Nachgewiesene bestehende Testfehler

Es wurden keine bereits vorhandenen Testfehler nachgewiesen: In allen ausgeführten regulären Läufen ist die Anzahl fehlgeschlagener Tests 0.

## Übersprungene Tests im regulären Lauf

| Test-ID inkl. Testfall | Suite / Dateipfad | Grund laut TRX/Log | Lauf und Nachweis |
|-----------------------|------------------|--------------------|-------------------|
| `Softwareschmiede.Tests.Application.Services.WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException` | `src/Softwareschmiede.Tests` | Test gilt nur für Nicht-Windows-Betriebssysteme. | Regular `Softwareschmiede.Tests`, [TRX](test-results/softwareschmiede-tests/test-results.trx) |
| `Softwareschmiede.Tests.Infrastructure.Services.SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged` | `src/Softwareschmiede.Tests` | macOS-spezifisches Mapping. | Regular `Softwareschmiede.Tests`, [TRX](test-results/softwareschmiede-tests/test-results.trx) |
| `Softwareschmiede.Tests.Infrastructure.Services.SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged` | `src/Softwareschmiede.Tests` | Linux-spezifisches Mapping. | Regular `Softwareschmiede.Tests`, [TRX](test-results/softwareschmiede-tests/test-results.trx) |

Diese drei Überspringungen sind plattformbedingt und keine nachgewiesenen Fehler.

## Testlücken und Ausführungsprobleme

- Die separaten OS-interface-Lanes `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface"` und `dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj --filter "Category=OsInterface"` wurden nicht ausgeführt. Sie sind in CI bewusst nicht blockierend und umfassen umgebungsabhängige FlaUI-/ConPTY-/Clipboard-/Prozess-Tests; die genaue Anzahl dadurch nicht ausgeführter Tests ist unbekannt. Über diese Tests kann daher keine Aussage getroffen werden.
- Die regulären Läufe wurden bewusst mit `Category!=OsInterface` ausgeführt. `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` war zusätzlich gesetzt; die drei tatsächlich übersprungenen regulären Tests sind plattformspezifische Nicht-Windows-/macOS-/Linux-Fälle und keine ConPTY-Ausfälle.
- Der erste Integrationstestlauf hatte ein Harness-/Pipe-Problem nach erfolgreicher Testsummary (siehe oben). Das ist kein Testfehler; der Wiederholungslauf belegt Exit-Code 0.
- Es existieren aktuell keine StatusServer-Tests für automatische Repository-Discovery, weil die Funktion selbst nicht existiert. Konkret ungetestet/fehlend sind damit: `/user/repos` im StatusServer, Paginierung der Discovery, Archive-/Fork-Filter, Token-fehlt-Verhalten, Merge/Deduplizierung mit expliziten Repositories, Reihenfolge, Discovery-spezifisches TTL-/ETag-/Stale-Verhalten, Obergrenzen und repository-übergreifende Discovery-Fehleranzeige in HTML/`status.json`.

## Testklassen

### `GitHubStatusServiceTests`
Datei: `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubStatusServiceTests.cs`

- `GetRepositoryStatusesAsync_Success_ReturnsAggregatedData` — erfolgreicher Abruf liefert ein Repository mit PR, Release, Issue-Anzahl, keinem Fehler und genau drei HTTP-Aufrufen (Zeilen 62–90).
- `GetRepositoryStatusesAsync_WithinTtl_UsesCache` — innerhalb der TTL werden keine zusätzlichen HTTP-Aufrufe ausgeführt (Zeilen 92–105).
- `GetRepositoryStatusesAsync_ExpiredAnd304_RevalidatesWithETag` — nach TTL-Ablauf wird `If-None-Match` gesendet und HTTP 304 nutzt den alten Payload (Zeilen 107–130).
- `GetRepositoryStatusesAsync_HttpError_ReportsErrorWithTimestamp` — HTTP 403 wird als sichtbarer Fehler mit `ErrorUtc` und unbekannter Issue-Anzahl abgebildet (Zeilen 132–146).
- `GetRepositoryStatusesAsync_InvalidRepositoryEntry_IsSkipped` — ungültige konfigurierte Repository-Einträge werden übersprungen, gültige weiter verarbeitet (Zeilen 148–160).

### `StatusPageComposerTests` (GitHub-relevante Methoden)
Datei: `server/Softwareschmiede.StatusServer.Tests/Status/StatusPageComposerTests.cs`

- `Render_OnlineInstance_ContainsAllSectionsAndNoButtons` — prüft u. a. das Vorhandensein der GitHub-Abschnitte „Offene Pull Requests“ und „Letzte Releases“ (Zeilen 85–104).
- `Render_References_RenderedAsGitHubLinks` — prüft klickbare GitHub-Links für Issues, PRs und Releases (Zeilen 161–173).
- `Render_GitHubError_ShowsErrorCard` — prüft die repository-bezogene Fehlerkarte mit Fehlertext, Zeitstempel und Reload-Link (Zeilen 223–240).
- `Render_NoInlineStyles` — nutzt den GitHub-Beispielstatus und schützt gegen Inline-Styles (Zeilen 516–528).

### `StatusRelayRoundtripTests` (Endpunkt-relevante Methoden)
Datei: `server/Softwareschmiede.StatusServer.Tests/Relay/StatusRelayRoundtripTests.cs`

- `RegisterAndPushSnapshot_InstanceAppearsOnline` — echte SignalR-Verbindung gegen den TestServer; prüft, dass Instanzdaten in `/status.json` und `/` sichtbar werden (Zeilen 67–99).
- `Disconnect_InstanceMarkedOffline` — prüft `connected:false` und `isStale:true` in `/status.json` nach einem Disconnect (Zeilen 210–240).

Diese Endpunkttests konfigurieren keine GitHub-Repositories und prüfen daher nicht den GitHub-Teil des JSON-Vertrags.

### `GitHubPluginTests` (Desktop-Referenz, nicht StatusServer)
Datei: `src/Softwareschmiede.Tests/Infrastructure/Plugins/GitHubPluginTests.cs`

- `GetAlertsAsync_ShouldReturnAlertsFromAllPaginatedPages` — belegt die vorhandene Link-Header-Paginierung des Desktop-GitHub-Plugins über zwei REST-Seiten (Zeilen 142–177).
- `GetAvailableRepositoriesAsync_MapsRemainderFields` — belegt den vorhandenen Desktop-Aufruf `user/repos?affiliation=owner&per_page=100` und das Mapping von `full_name`, `html_url`, `updated_at`/`created_at` (Zeilen 1692–1729).
- `GetAvailableRepositoriesAsync_FailureReturnsEmptyList` — belegt, dass ein API-Fehler beim Desktop-Repository-Listing aktuell eine leere Liste statt einer Exception ergibt (Zeilen 1731–1741).

## Hilfsmethoden und Testinfrastruktur

### `GitHubStatusServiceTests.FakeHandler`
Datei: `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubStatusServiceTests.cs`

- `FakeHandler(Func<HttpRequestMessage, HttpResponseMessage>)` — einfacher `HttpMessageHandler`-Fake, zählt Aufrufe in `CallCount` und delegiert jede Anfrage an eine Callback-Funktion (Zeilen 15–28).

### `GitHubStatusServiceTests`-Hilfsmethoden
Datei: `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubStatusServiceTests.cs`

- `CreateSut(HttpMessageHandler, TestTimeProvider, IEnumerable<string>?, int)` — erzeugt `StatusServerOptions` mit expliziter Repositoryliste und TTL sowie einen `HttpClient` mit GitHub-Basisadresse; Token oder Discovery-Optionen werden nicht gesetzt (Zeilen 30–49).
- `Json(string, string?)` — erzeugt eine HTTP-200-JSON-Antwort mit optionalem ETag (Zeilen 51–60).

### `TestTimeProvider`
Datei: `server/Softwareschmiede.StatusServer.Tests/TestSupport/TestTimeProvider.cs`

- `Now` — direkt setzbare Testzeit, initial 2026-01-01 12:00 UTC (Zeilen 7–8).
- `GetUtcNow()` — liefert `Now` (Zeilen 10–11).
- `Advance(TimeSpan)` — stellt die Testzeit ohne echtes Warten vor (Zeilen 13–15).

### `StatusPageComposerTests`-Hilfsmethoden
Datei: `server/Softwareschmiede.StatusServer.Tests/Status/StatusPageComposerTests.cs`

- `CreateSut(TestTimeProvider)` — erzeugt den Composer (Zeile 14).
- `UserContext(...)` — erzeugt den Navigations-/Benutzerkontext (Zeilen 16–17).
- `GitHubRepos()` — erzeugt einen erfolgreichen `GitHubRepositoryStatus` mit einem PR, einem Release und fünf offenen Issues (Zeilen 70–83).

### `StatusWebApplicationFactory`
Datei: `server/Softwareschmiede.StatusServer.Tests/StatusWebApplicationFactory.cs`

- `ConfigureWebHost(IWebHostBuilder)` — isoliert SQLite-DB und SecretStorage in Temp-Pfaden, setzt einen festen Test-Master-Key und deaktiviert Update-/GitHub-Installations-Hintergrunddienste für hermetische Tests (Zeilen 38–60).
- `DisposeAsync()` — schließt SQLite-Pools und räumt das eigene Temp-Verzeichnis best-effort auf (Zeilen 62–83).

## Geheimnisprüfung der gesicherten Nachweise

Die gespeicherten Build-/Testausgaben und TRX-Dateien wurden rekursiv auf Tokenmuster (`github_pat`, `ghp_`, Bearer-Werte) und den festen Test-Master-Key durchsucht; in den Nachweisdateien wurden keine geheimen Werte gefunden. Es wurden keine produktiven Zugangsdaten verwendet.
