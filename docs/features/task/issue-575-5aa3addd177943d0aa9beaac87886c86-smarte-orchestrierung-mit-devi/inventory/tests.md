# Tests — Bestandsaufnahme und Test-Ausgangszustand

## Test-Ausgangszustand vor der Umsetzung

- Zeitpunkt (mit Zeitzone): 2026-12-16, Läufe zwischen ca. 07:10 und 08:40 UTC (UTC+1 lokale Zeit)
- Branch und Commit-ID: `task/issue-575-5aa3addd177943d0aa9beaac87886c86-smarte-orchestrierung-mit-devi`, Commit `efc41c1fe96eb59c22054d6f7e3859ae58931846` (2026-12-15 12:07:50 +0100)
- Uncommittete Änderungen im getesteten Stand: ausschließlich das neue, nicht eingecheckte Verzeichnis `docs/features/task/issue-575-…/` (Dokumentationsartefakte dieser Bestandsaufnahme); **keine Änderungen an Produktiv- oder Testcode**
- Testumgebung und Runtime-/SDK-Versionen: Windows, .NET SDK `11.0.101`, Zielframework `net11.0`; `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` gesetzt (sandboxbedingte ConPTY-Einschränkung laut Projektregeln)
- Ermittelte Testsuiten und Quellen der Testbefehle: `.github/workflows/pr-staging-ci.yml` (Zeilen 121–137, 223–232) definiert drei Suiten — `Softwareschmiede.Tests`, `Softwareschmiede.IntegrationTests`, `Softwareschmiede.StatusServer.Tests` — jeweils getrennt nach `Category!=OsInterface` (stabil) und `Category=OsInterface` (E2E/umgebungssensitiv). Die Projektdoku (CLAUDE.md) benennt die stabile reguläre Lane als `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`.
- Vorab wurde ein vollständiger Build ausgeführt: `dotnet build Softwareschmiede.slnx` — erfolgreich, 0 Warnungen, 0 Fehler (27,4 s).

### Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| 1 (Unit-Tests, stabil) | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --logger "trx;LogFileName=inventory-baseline-tests.trx"` | Repo-Wurzel | 0 | 3531 | 0 | 3 | [TRX](test-results/inventory-baseline-tests.trx) |
| 2 (Integrationstests, stabil) | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj --filter "Category!=OsInterface" --logger "trx;LogFileName=inventory-baseline-integration.trx"` | Repo-Wurzel | 0 | 465 | 0 | 0 | [TRX](test-results/inventory-baseline-integration.trx), [Log](test-results/baseline-integrationtests.log) |
| 3 (StatusServer-Tests) | `dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj --logger "trx;LogFileName=inventory-baseline-statusserver.trx"` | Repo-Wurzel | 0 | 576 | 0 | 4 | [TRX](test-results/inventory-baseline-statusserver.trx), [Log](test-results/baseline-statusserver.log) |

Dauer Lauf 3: 20 s (`Softwareschmiede.StatusServer.Tests.dll (net11.0)`), Gesamt 580 Tests. Die 4 Übersprungenen sind Live-GitHub-Protokolltests (`GitHubDiscoveryLiveProtocolTests.*`), die eine externe GitHub-Verbindung/Token erfordern und umgebungsbedingt nicht ausgeführt werden.

Dauer Lauf 2: 1 m 36 s (`Softwareschmiede.IntegrationTests.dll (net11.0)`), Gesamt 465 Tests.

Dauer Lauf 1: 4 m 53 s (`Softwareschmiede.Tests.dll (net11.0)`), Gesamt 3534 Tests. Hinweis zum Nachweis: Die Konsolenausgabe von Lauf 1 wurde nicht als separate Datei gesichert (fehlgeschlagener `tee` wegen anfangs fehlendem Zielverzeichnis); der maschinenlesbare TRX-Report ist vollständig vorhanden und enthält alle 3534 Ergebnisse. Exit-Code 0 und Zählerstand stammen aus der Konsolenausgabe des Laufs.

### Nachgewiesene bestehende Testfehler

**Keine.** In Lauf 1 (3534 Tests der stabilen Lane), Lauf 2 (465 Integrationstests) und Lauf 3 (580 StatusServer-Tests) ist kein einziger Test fehlgeschlagen. Damit gilt: Jeder nach der Umsetzung in diesen Lanes neu fehlschlagende Test ist als neu einzustufen, sofern er nicht zu den unten dokumentierten nicht ausgeführten Bereichen gehört.

### Testlücken und Ausführungsprobleme

- **3 übersprungene Tests in Lauf 1** (`NotExecuted`), alle plattformbedingt und feature-irrelevant: `SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged`, `SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged`, `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException` — sie sind für Nicht-Windows-Plattformen geschrieben.
- **`Category=OsInterface`-Tests wurden bewusst nicht ausgeführt** (E2E/FlaUI/ConPTY/Clipboard/reale Prozessstarts — umgebungssensitive Lane, läuft in dieser Sandbox nach Projektdoku nicht zuverlässig; die reguläre Lane ist ohnehin die Referenz). Über deren Ausgangszustand wird keine Aussage getroffen. Laut TRX sind die 14 ConPTY-E2E-Tests dieser Kategorie zugeordnet und damit bereits durch den Filter ausgeschlossen; die zusätzlich gesetzte Variable `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ist hier doppelt absichernd.
- **`Softwareschmiede.StatusServer.Tests` (Lauf 3)**: serverseitige Testsuite ohne Bezug zur Orchestrierung; ergänzend ausgeführt, Ergebnis in der Tabelle oben.

## Testklassen (orchestrierungs-/devin-relevant)

### `CopilotOrchestrationInfrastructureTests` (19 Facts/Theories)
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/CopilotOrchestrationInfrastructureTests.cs` — Launchspec-Aufbau, Isolations-Flags, Umgebungs-Whitelist, LayoutFactory (ACL, Repo-Fernheit, Login-Metadaten-Kopie), Token-Nichtpersistenz, Registry-Fail-closed-Verhalten inkl. versionsfestem Gleichstand (Z. 353).

### `CopilotOrchestrationCertificationTests` (3 Facts)
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/CopilotOrchestrationCertificationTests.cs` — Auswertung realer Zertifizierungsreports; u. a. `report.AgentVersion == CopilotOrchestrationPlugin.CertifiedVersion` (Z. 57). Reale Zertifizierungsläufe sind versions-/installationsabhängig.

### `OrchestrationMcpServerTests` (11 Facts)
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationMcpServerTests.cs` — Loopback-Binding, Bearer-Durchsetzung, Token-Hash-Persistenz, Widerruf, Batch-Korrelation, Tool-Aufrufe.

### `OrchestrationEndToEndMcpChainTests` (1 Test)
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationEndToEndMcpChainTests.cs` — End-to-End-Kette mit Fake-Backend: Ereignis → Batch → Prompt → MCP-Wirkung.

### `ProjectOrchestrationSessionHostTests` (13 Facts)
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationSessionHostTests.cs` — Sequenzierung, Pause, Recovery/Neuaufbau, Userprompts, kontrollierter Abschluss über `OrchestrationSessionHarness` + `FakeOrchestrationAgentBackend`.

### `UserPromptEnqueueTests` (5 Facts)
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/UserPromptEnqueueTests.cs` — Zwischenprompt-Enqueue-Regeln.

### `OrchestrationNonGoalArchitectureTests` (3 Facts)
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationNonGoalArchitectureTests.cs` — Architektur-Nichtziele (z. B. keine verbotenen Abhängigkeiten).

### `RealCopilotOrchestrationChainTests` (1 Test)
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/RealCopilotOrchestrationChainTests.cs` — realer Copilot-End-to-End-Nachweis gegen echten MCP-Server; erfordert native Copilot-Installation exakt in Version 1.0.125 (Z. 410–414) — installationsabhängig.

### `DevinPluginTests`
Datei: `src/Softwareschmiede.Tests/Infrastructure/Plugins/DevinPluginTests.cs` — Plugin-Metadaten, Executable-Auflösung (`Softwareschmiede.Devin.ExecutablePath`), ACP-kompatible Parameterfilterung, `RequestedSessionModeId`-Ableitung aus `--permission-mode`, Submit-Timing-Konstanten, keine Credential-Argumente.

### `ScmCliAccessEvaluatorTests_DevinAcp`
Datei: `src/Softwareschmiede.Tests/Application/Services/ScmCliAccessEvaluatorTests_DevinAcp.cs` — Devin-ACP-Zugriffsauswertung (`.devin/config.json`-Auflösung, Berechtigungsregeln).

### `AcpSessionServiceTests` (+ `AcpSessionTests*` — normaler Aufgabenpfad)
Dateien: `src/Softwareschmiede.Tests/Infrastructure/Acp/` — Handshake, authenticate-Pfad, session/load-Fallback, `session/set_mode`.

### `ScmProcessingModeServiceTests` / `SettingsViewModelTests` (Auswahl) / `ScmSmartWorkOrderPullServiceTests` / `OrchestrationRetentionServiceTests`
Dateien: `src/Softwareschmiede.Tests/Application/Services/`, `src/Softwareschmiede.Tests/App/ViewModels/` — Gating, Moduswechsel, Kataloganzeige, Pull-Pfad, Retention.

### `E2E_SettingsProcessingModeTests` (OsInterface-Kategorie, nicht ausgeführt)
Datei: `src/Softwareschmiede.Tests/E2E/E2E_SettingsProcessingModeTests.cs` — WPF-E2E des Modus-/Plugin-Dialogs; setzt `ScmOrchestrationPluginKey` auf den Default (Z. 81) und nutzt das `RecordingOrchestrationAgentBackend`.

## Hilfsmethoden

### `OrchestrationSessionHarness`
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationSessionHarness.cs` — SQLite-InMemory-/Temp-DB, echter Loopback-`OrchestrationMcpServer`, `FakeOrchestrationAgentBackend`, Manager mit verkürztem Leerlaufintervall; erzeugt Projekt + Repository.

### `FakeOrchestrationAgentBackend`
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/FakeOrchestrationAgentBackend.cs` — prozessloses Backend mit `PersistedStore` für session/load-Verhalten, steuerbare Prompt-Antworten und Fehlerinjektion.

### `OrchestrationMcpTestServer`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationMcpTestServer.cs` — Probe-MCP-Server der Zertifizierung (`probe_tool`/`forbidden_tool`, modern discover + Legacy-Fallback, Simulationsoptionen).

### `Softwareschmiede.AcpTestServer` (Projekt)
Datei: `src/Softwareschmiede.AcpTestServer/` — eigenständiges Testserver-Projekt für ACP-Tests des normalen Aufgabenpfads.
