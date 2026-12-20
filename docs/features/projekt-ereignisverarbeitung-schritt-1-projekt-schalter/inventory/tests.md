# Tests — Bestandsaufnahme

## Test-Ausgangszustand vor der Umsetzung

- Zeitpunkt (mit Zeitzone): 2026-12-21 (UTC+1, lokale Zeit)
- Branch und Commit-ID: `projekt-ereignisverarbeitung-schritt-1-projekt-schalter` @ `e662b0f2` (+ uncommittete Lifecycle-Artefakte unter `docs/`)
- Uncommittete Änderungen im getesteten Stand: keine Quellcode-Änderungen (nur Dokumentationsartefakte)
- Testumgebung: Windows, .NET SDK net11.0, xunit v3, `Parallelization(Mode = ParallelMode.None)` in `src/Softwareschmiede.Tests/AssemblyInfo.cs`
- Ermittelte Testsuiten: `src/Softwareschmiede.Tests` (stabile Lane `--filter "Category!=OsInterface"`; OS-Interface-Lane mit FlaUI-E2E separat `--filter "Category=OsInterface"`), daneben `src/Softwareschmiede.IntegrationTests` und `server/Softwareschmiede.StatusServer.Tests` (für dieses Feature nicht primär)

### Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| Basislauf stabile Lane | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --logger "console;verbosity=normal"` | Repo-Wurzel | 0 | 3799 | 0 | 3 | Konsolenausgabe: „Der Testlauf war erfolgreich. Gesamtzahl Tests: 3802, Bestanden: 3799, Übersprungen: 3, Gesamtzeit: 6,99 min" |

### Nachgewiesene bestehende Testfehler

Keine. Der Basislauf endete mit 0 Fehlgeschlagenen (3802 gesamt, 3799 bestanden, 3 übersprungen). Die 3 Übersprungenen sind plattformbedingt bedingte Tests (`SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged`, `SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged`, `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException` — jeweils Nicht-Windows-Szenarien, laut Ausgabe bedingt übersprungen).

### Testlücken und Ausführungsprobleme

- Die 14 ConPTY-E2E-Tests werden in dieser Sandbox grundsätzlich über `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` übersprungen (bekannte, in CLAUDE.md dokumentierte Umgebungsbeschränkung, kein Codebefund).
- Die FlaUI-E2E-Lane (`Category=OsInterface`) ist nicht Teil des Basislaufs; sie wird für dieses Feature gesondert mit dem konsolidierten Orchestrierungs-E2E-Test ausgeführt.

## Testklassen (feature-relevant)

### `SmartOrchestrationIngestionServiceTests`
Datei: `src/Softwareschmiede.Tests/Application/Services/SmartOrchestrationIngestionServiceTests.cs`

- `IngestAsync_ShouldCompleteDurably_ForAuthorizedSender` — durable Aufnahme = Transport-Endmeldung
- `IngestAsync_ShouldKeepStreamWatermarkMonotonic` — Watermark-Monotonie
- `IngestAsync_ShouldCompleteIdempotently_ForDuplicates` — idempotente Duplikate
- `IngestAsync_ShouldCompleteIdempotently_WhenOnlyRetentionMarkerRemains` — Retention-Marke
- `IngestAsync_ShouldRejectAndAudit_UnauthorizedSender` — Policy-Verwerfung mit Audit (Präzedenzfall)
- `IngestAsync_ShouldAccept_AllowlistedAutomationBots` — Allowlist
- `IngestAsync_ShouldRelease_WhenRepositoryLocallyUnknown` — NotApplicable
- `IngestAsync_ShouldFailWithConflictDiagnosis_WhenRepositoryAssignmentAmbiguous` — Mehrfachzuordnung
- `IngestAsync_ShouldFail_WhenRepositoryResolutionThrows` — Auflösungsfehler
- `IngestAsync_ShouldFail_WhenNormalizedEventMissing` — Vertragsverletzung

**Betroffenheit:** Das Fixture seedet `Project` ohne Orchestrierungsfelder (`new() { Id = ..., Name = "p" }`, Zeile 30). Bei einem neuen `bool`-Feld mit CLR-Default `false` und sicherem Default „deaktiviert" müssen alle bestehenden Tests dieser Klasse das Flag explizit aktivieren (Opt-in), sonst schlagen sie fehl. **Diese Anpassung ist zwingend Teil der Umsetzung.**

### `SmartWorkOrderPullServiceTests`
Datei: `src/Softwareschmiede.Tests/Application/Services/ScmSmartWorkOrderPullServiceTests.cs`

- Ende-zu-Ende-Pull gegen HTTP-Serverdouble: Transport-Endmeldungen, Consumer-Art, Benachrichtigung des Session-Managers. Das Fixture seedet ebenfalls `Project` ohne Flag (Zeile 37) und ein aktives `GitRepository` — **dieselbe Opt-in-Anpassung ist erforderlich.**

### `End2EndTest` (FlaUI, `Category=OsInterface`)
Dateien: `src/Softwareschmiede.Tests/E2E/MainTest.cs` (Klassenanker `[OsInterface]`, `[Collection("E2E")]`), `src/Softwareschmiede.Tests/E2E/E2E_ProjectOrchestration.cs`

- `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` — konsolidierte Abnahme des Orchestrierungsbereichs in einer einzigen App-Instanz: modusabhängige Sichtbarkeit, Session-Verlauf, Zwischenprompt, Projektprompt inkl. 64-KiB-Ablehnung, Pause mit Bündelung, Audit-Filter, mehrere `CaptureEvidence`-Screenshots mit `AssertWithinWindow`-Geometrie. **Das Schalter-Szenario gehört thematisch in diese konsolidierte Methode bzw. eine sie ergänzende Orchestrierungs-E2E-Methode — keine neue Einzelmethode pro Aspekt.**
- Hilfsmethoden: `SeedOrchestrationFixtureAsync` (seedet Prompt, Smart-Modus-Setting, initiales Ereignis, Audit-Einträge), `AppendPendingEventAsync`, `WaitForEventCompletedAsync`, `CaptureEvidence`, `AssertWithinWindow`, `CreateAndOpenProject`, `RestartAppPreservingDatabase`, `OpenTestDbContext`, `UpsertSettingInContext`.

## Hilfsmethoden

### `WpfTestBase` (`src/Softwareschmiede.Tests/E2E/WpfTestBase.cs`)
- `LaunchApp`, `WaitOnRealMainwindow`, `NavigateToProjects`, `CreateAndOpenProject`, `OpenProject`, `ClickButton`, `WaitForElement`, `WaitForTextValue`, `ReadElementText`, `ReadListText`, `WaitForListTextAsync`, `CaptureEvidence`, `AssertWithinWindow`, `OpenTestDbContext` — Start der echten App mit isolierter Testdatenbank, FlaUI-UIA3-Treiber.
