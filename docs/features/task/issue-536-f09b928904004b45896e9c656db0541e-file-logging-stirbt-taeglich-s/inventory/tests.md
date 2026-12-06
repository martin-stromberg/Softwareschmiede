# Bestandsaufnahme: Tests und Test-Ausgangszustand

## Test-Ausgangszustand vor der Umsetzung

- Zeitpunkt (mit Zeitzone): 2026-12-06, Läufe zwischen ca. 22:40 und 23:20 +0100
- Branch und Commit-ID: `task/issue-536-f09b928904004b45896e9c656db0541e-file-logging-stirbt-taeglich-s`, Commit `bead948d1b5f1cb9c3c800573060adaf65138287` (2026-12-01 21:08:35 +0100)
- Uncommittete Änderungen im getesteten Stand: keine Änderungen an Produktivcode oder Tests; einzige uncommittete Dateien sind die untracked Artefakte dieses Feature-Verzeichnisses (`docs/features/task/issue-536-.../` mit `requirement.md`, `todo.md` und den Bestandsaufnahme-Dateien). Der getestete Code entspricht damit exakt dem Commit-Stand.
- Testumgebung und Runtime-/SDK-Versionen: Windows, .NET SDK 11.0.100, Ziel-Frameworks `net11.0` bzw. `net11.0-windows10.0.17763.0`; Agent-Sandbox ohne interaktive Desktop-Session, daher `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` gesetzt (projektdokumentiertes Vorgehen für automatisierte Läufe aus dieser Sandbox, siehe `CLAUDE.md`).
- Ermittelte Testsuiten und Quellen der Testbefehle: Die Testbefehle stammen aus `CLAUDE.md` (stabile reguläre Lane `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`, OS-Interface-Lane separat) und aus `.github/workflows/pr-staging-ci.yml` (Zeilen 129–137, 228–232): drei Suiten — `Softwareschmiede.Tests`, `Softwareschmiede.IntegrationTests`, `Softwareschmiede.StatusServer.Tests` — jeweils getrennt nach `Category!=OsInterface` (regulär) und `Category=OsInterface` (E2E/OS-abhängig).
- Vor dem Testlauf wurde ein vollständiger Build ausgeführt: `dotnet build Softwareschmiede.slnx` — erfolgreich, 0 Warnungen, 0 Fehler (Dauer ca. 22 s).

### Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| 1 — reguläre Unit-Tests | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` | Repo-Wurzel | 1 | 2979 | 1 | 3 | [inventory-regular.trx](test-results/inventory-regular.trx) |
| 2 — Wiederholungslauf Einzeltest | `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~PseudoConsoleSessionTests.RebuildBufferFromReplay_SetsBufferstateReStore"` | Repo-Wurzel | 0 | 1 | 0 | 0 | Konsolenausgabe (unten zitiert) |
| 3 — reguläre Integrationstests | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj --filter "Category!=OsInterface"` | Repo-Wurzel | 0 | 445 | 0 | 0 | [inventory-integration.trx](test-results/inventory-integration.trx) |
| 4 — StatusServer-Tests | `dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` | Repo-Wurzel | 0 | 184 | 0 | 0 | [inventory-statusserver.trx](test-results/inventory-statusserver.trx) |

### Nachgewiesene bestehende Testfehler

| Test-ID inkl. Testfall | Suite / Dateipfad | Fehlerbild / Fehlermeldung | Lauf und Nachweis |
|-----------------------|------------------|---------------------------|-------------------|
| `Softwareschmiede.Tests.Infrastructure.Terminal.PseudoConsoleSessionTests.RebuildBufferFromReplay_SetsBufferstateReStore` | `src/Softwareschmiede.Tests/Infrastructure/Terminal/PseudoConsoleSessionTests.cs` (Zeile 327) | `Expected bufferChanged.Wait(TimeSpan.FromSeconds(5), ...) to be True, but found False.` — zeitsensitiver Wait auf `BufferChanged`-Event läuft im Volllauf in ein 5-s-Timeout | Lauf 1, [inventory-regular.trx](test-results/inventory-regular.trx) |

Einordnung: Derselbe Test ist in Lauf 2 (isoliert, ohne Parallel-Last) in 34 ms **bestanden** — das Fehlerbild ist damit als bereits vorhandener, last-/zeitabhängig instabiler Fehler („flaky") nachgewiesen, nicht als konsistentes Produktivproblem. Der Wiederholungslauf verdeckt den Fehlschlag aus Lauf 1 nicht; beide sind hier separat dokumentiert.

Konsolenausgabe Lauf 2 (Auszug): `Bestanden! : Fehler: 0, erfolgreich: 1, übersprungen: 0, gesamt: 1, Dauer: 34 ms - Softwareschmiede.Tests.dll (net11.0)`

### Testlücken und Ausführungsprobleme

- **OS-Interface-Lane nicht ausgeführt** (`--filter "Category=OsInterface"` für `Softwareschmiede.Tests` und `Softwareschmiede.IntegrationTests`): Diese Lane umfasst die FlaUI-/ConPTY-E2E-Tests, die je einen realen App-Prozess mit sichtbarem Fenster starten; die Laufzeit liegt deutlich im zweistelligen Minutenbereich und die Tests sind in dieser Sandbox umgebungsabhängig eingeschränkt (vgl. `CLAUDE.md`: ConPTY-Tests schlagen hier strukturell fehl, daher `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`; WPF-E2E benötigt eine interaktive Desktop-Session). Über den Ausgangszustand dieser Tests wird hier **keine** Aussage getroffen. Die Anforderung betrifft keine UI-Oberfläche; für sie relevante Logging-Tests (`AppStartupLogInspectorTests`, kategorisiert als `OsInterface` wegen Dateisystem-Zugriff auf temporäre Verzeichnisse) sind dadurch im Ausgangslauf nicht ausgeführt worden — siehe unten.
- **Übersprungene Tests in Lauf 1 (3):** `SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged`, `SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged` und `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException` — allesamt plattformbedingte Skips (Nicht-Windows-Szenarien auf einem Windows-Host), keine Fehler.
- Keine Build-, Setup- oder Infrastrukturfehler aufgetreten; der Vollbuild vor den Läufen war sauber (0 Warnungen, 0 Fehler).
- **Keine Tests für das Rollierungs-/Größenlimit-Verhalten vorhanden:** Es existiert weder ein automatisierter noch ein dokumentierter manueller Test, der das Verhalten des File-Sinks am Größenlimit (`fileSizeLimitBytes`/`rollOnFileSizeLimit`) oder die Retention prüft. Ebenso existiert kein Test zur EF-Core-Log-Level-Filterung.

## Testklassen (logging-bezogen)

### `AppTests` — `src/Softwareschmiede.Tests/App/AppTests.cs`

Unit-Tests der globalen Exception-Handler von `Softwareschmiede.App.App`; nutzen einen eigenen `CollectingSink` (In-Memory-`ILogEventSink`) und ersetzen temporär `Log.Logger` per Reflection-Aufruf der privaten Handler. **Keine Kategorie-Markierung** — laufen in der regulären Lane.

- `DispatcherUnhandledException_Handler_LogsAndHandlesException` — Handler loggt Exception auf `Error` und setzt `e.Handled = true`
- `UnhandledException_Handler_Logs` — Handler loggt Exception auf `Error`
- `UnobservedTaskException_Handler_LogsAndSetsObserved` — Handler loggt Exception und ruft `e.SetObserved()` auf

Hinweis: Diese Tests prüfen nur die Handler-Verdrahtung, nicht die File-Sink-Konfiguration. Die Serilog-Konfiguration in `App.OnStartup` selbst (File-Sink-Parameter, Minimum-Level, Overrides) wird von **keinem** Test geprüft.

### `AppStartupLogInspectorTests` — `src/Softwareschmiede.Tests/E2E/AppStartupLogInspectorTests.cs`

Unit-Tests der E2E-Hilfsklasse gegen synthetische Logdateien in einem temporären Verzeichnis; mit `[OsInterface]` markiert (Dateisystemzugriff), laufen daher **nicht** in der regulären Lane und wurden im Ausgangslauf nicht ausgeführt.

- `CheckAppStartupException_DetectsMainWindowError` — Fehlerzeilen-Extraktion bei `[ERR]` im Serilog-Standardformat (`yyyy-MM-dd HH:mm:ss.fff zzz [LVL] Message`)
- `CheckAppStartupException_WithoutError_ReturnsNull` — kein `[ERR]`/`[FTL]` → `null`
- `GetNewEntries_ReadsOnlyContentAfterOffset` — Offset-Logik liest nur neu angehängte Zeilen
- `GetNewEntries_NoDirectory_ReturnsEmpty` — fehlendes Verzeichnis → leerer String
- `GetNewEntries_SelectsNewestFile` — bei mehreren `softwareschmiede-*.log`-Dateien wird die zuletzt geänderte gewählt
- `GetNewEntries_AtLogRollover_ReadsNewFileFromStart` — bei Log-Rollover (neue Datei) wird ab Dateianfang gelesen statt den alten Offset anzuwenden
- `GetNewEntries_WithoutRollover_AppliesOffsetStillAn` — ohne Rollover gilt weiterhin der Offset

Relevanz für die Anforderung: Diese Hilfsklasse kennt das aktuelle Rollierungs-Namensschema (`softwareschmiede-*.log`, eine Datei pro Tag). Größenbedingte Rollierung erzeugt in `Serilog.Sinks.File` 7.x sequenznummerierte Dateien (z. B. `softwareschmiede-20261206_001.log`) — das Suchmuster `softwareschmiede-*.log` würde sie weiterhin erfassen, die „neueste Datei"-Logik über `LastWriteTimeUtc` ist schematisch unabhängig vom Namensschema.

## Hilfsmethoden

### `AppStartupLogInspector` — `src/Softwareschmiede.Tests/E2E/AppStartupLogInspector.cs`

- `Snapshot(logDirectory)` — merkt sich Pfad und Byte-Länge der neuesten Logdatei vor dem App-Start
- `GetNewEntries(logDirectory, snapshot)` — liest seit dem Snapshot angehängten Inhalt (mit `FileShare.ReadWrite`, da Serilog die Datei offen hält); erkennt Rollover anhand abweichendem Dateipfad
- `CheckAppStartupException(logContent)` — filtert `[ERR]`/`[FTL]`-Zeilen als Startup-Diagnose
- `LogSnapshot` (Record-Struct) — Snapshot-Datenhalter (FilePath, Offset)

### `WpfTestBase` — `src/Softwareschmiede.Tests/E2E/WpfTestBase.cs`

- Verwendet `AppStartupLogInspector` in der E2E-Infrastruktur: `_appLogSnapshot = AppStartupLogInspector.Snapshot(_appLogDirectory)` (Zeile 263), `CheckAppStartupException()` (Zeilen 288, 1110–1111) — Startup-Fehler der getesteten App-Instanz werden aus deren realer Logdatei gelesen und in Testfehlermeldungen eingebettet.

### Weitere logging-nahe Testinfrastruktur (nicht dateibasiert)

- `RecordingProcessStarter` / `RecordingSystemShutdownService` (`src/Softwareschmiede.App/Services/Testing/`) — schreiben im Update-E2E-Testmodus eigene Diagnosedateien neben der Test-Datenbank; unabhängig vom Serilog-File-Sink.
- `LogServiceTests` (`src/Softwareschmiede.Tests/Application/Services/LogServiceTests.cs` und `src/Softwareschmiede.IntegrationTests/Services/LogServiceTests.cs`) — testen den fachlichen Protokoll-Service (Datenbank-`LogEntry`), nicht das Datei-Logging; für die Anforderung nicht relevant.
