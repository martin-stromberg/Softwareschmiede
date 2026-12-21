# Ist-Stand: Test-Infrastruktur der Orchestrierung

## Harness-Muster

`OrchestrationSessionHarness` (`src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationSessionHarness.cs`):
- SQLite-Datei im Temp-Pfad + `Database.Migrate()`, echte `ServiceProvider`-Scopes,
  echter Loopback-`OrchestrationMcpServer`, `FakeOrchestrationAgentBackend` über
  `FixedOrchestrationAgentBackendFactory`.
- Manager mit verkürztem `hostIdleWaitInterval` (120 ms) für schnelle Tests;
  weitere Zeitbudgets (hostSwitchTerminationTimeout, pluginSwitchTotalBudget,
  sessionDisposeTimeout u. a.) sind über Konstruktorparameter steuerbar — **das etablierte
  Muster für testseitige Zeitverkürzung**, das auch Turn-Timeout und Watchdog-Intervall
  nutzen müssen.
- `RuntimeStatus` (echte `SmartOrchestrationRuntimeStatus`-Instanz) ist bereits ans Harness
  angeschlossen — AK5 ist ohne neue UI-Infrastruktur testbar.
- `WaitForAsync`-Hilfe für pollende Zustandsnachweise.

## Fake-Backend-Fähigkeiten

`FakeOrchestrationAgentBackend`: scriptbarer `PromptHandler` je Prompt (Exceptions simulieren
Zustellfehler; ein Handler, der erst bei Cancellation oder nie zurückkehrt, simuliert den
hängenden Turn — `FakePromptContext.CancellationToken` ist das Turn-Abbruchtoken).
Steuerbarer Prozessende-Nachweis, Dispose-Barriere, Unloadable-Sessions, Fail-New-Session.

## Bestehende Test-Suiten als Muster

- `ProjectOrchestrationSessionHostTests` — Batch/Sequenz/Neustart/Neuaufbau/Pause.
- `ProjectOrchestrationSmartEnabledTests` — Schalter-Gates (deaktivierte Projekte),
  Zwischenprompt-Ausnahme; Muster für die Watchdog-Gate-Tests.
- `ProjectOrchestrationDisposeBudgetTests`, `ProjectOrchestrationPluginSwitch*Tests` —
  Zeitbudget- und Ausnahme-Simulationsmuster (Failure-Hooks des Managers:
  `PendingWorkRescanFailureHook`, `ResumeProjectFailureHook`, `PluginSwitchPostBeginFailureHook` —
  etabliertes Muster testseitiger Fehlerinjektion, für Catch-Block-Escape-Tests analog nutzbar).

## Stabile Testlane

`dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`
mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` (Sandbox), synchron, niemals im Hintergrund,
voller Build vorher.
