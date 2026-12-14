# Detail: Testinfrastruktur und betroffene Testbestände

## `FakeAcpAgent` (`src/Softwareschmiede.Tests/Helpers/FakeAcpAgent.cs`)

In-Memory-Duplexstream + echter `AcpJsonRpcConnection`-Stack auf Agentenseite. Fähigkeiten:

- `HoldPromptOpen` — hält die `session/prompt`-Antwort offen, bis `session/cancel` eingeht oder `CompletePrompt` aufgerufen wird: ideal für In-flight-Szenarien auf echtem JSON-RPC-Pfad.
- `Methods` — empfangene RPC-Methoden in Reihenfolge: damit ist „kein zweiter `session/prompt`-Request" auf Transportebene assertierbar.
- `RequestPermission`/`PermissionRequestCount`, `ScriptedPromptUpdates`, `StopReason`, `LastPrompt`.

## `ReplayableFakeAcpSession` (`AcpSessionViewModelTests.cs` Z. 301–360)

Private minimale `IAcpSession`-Implementierung mit skriptierbarem Eventlog, `FireUpdate`, `SetRuntimeStatus`. `SendPromptAsync`/`WritePromptAsync` sind No-op-`Task.CompletedTask`. Für die neuen ViewModel-Tests muss sie um steuerbare Übergabe-/Turn-Ergebnisse und einen Busy-Zustand erweitert werden.

## `Softwareschmiede.AcpTestServer` (`src/Softwareschmiede.AcpTestServer/Program.cs`)

Eigenständiger Prozess, NDJSON-JSON-RPC streng sequenziell in einer Leseschleife. Bei `ACP_TEST_BUSY:`-Prompts (Z. 291–292) verzögert er die Abarbeitung um 2,5 s. Szenario `happy`/`permission` löst Berechtigungsanfragen aus. Umgebungsvariablen-gesteuert (`ACP_TEST_SCENARIO`, `ACP_TEST_MODES` u. a.). **Es gibt keine serverseitige Beobachtbarkeit der empfangenen `session/prompt`-Requests** — für den Busy-Nachweis „der Testserver sieht keinen zweiten Request" ist eine Erweiterung nötig (naheliegend: Env-Variable `ACP_TEST_PROMPT_LOG` mit Pfad einer Logdatei, in die jeder eingehende `session/prompt`-Request eine Zeile schreibt).

Hinweis zur Sequenzialität: Ein zweiter Request würde vom Server erst nach dem ersten Turn gelesen — der Prompt-Log-Nachweis muss deshalb nach Turn-Abschluss plus kurzer Settle-Zeit auswerten.

## Integrationstests gegen den echten Testserver

`AcpSessionServiceTests` (`src/Softwareschmiede.Tests/Infrastructure/Acp/AcpSessionServiceTests.cs`) starten den echten Testserver-Prozess über `AcpSessionService.StartAsync` mit `AcpSessionSpec` inkl. `extraEnvironment`; mit `[OsInterfaceFact]` markiert (Kategorie `OsInterface` — eigene Lane!). `AcpTranscriptRecorder` zeichnet alle Frames clientseitig auf.

## Bestehende ACP-Session-Tests

`AcpSessionTests.cs` (13× `SendPromptAsync`), `AcpSessionTests_UserEcho.cs` (4×), `AcpSessionTests_SessionUpdateVariants.cs` (3×) — nutzen `FakeAcpAgent` und awaiten den vollen Turn; bei Vertragsänderung mechanische Migration nötig (`….TurnCompletion` o. ä.).

## Weitere betroffene Testbestände (Signatur-Ripple)

- `PseudoConsoleSessionTests_WritePromptAsync.cs` (11 Aufrufstellen) — awaitet heute die Task-Rückgabe.
- `PromptScheduleDispatchServiceTests.cs` (11 Stellen), `ScmDispatchFixture.cs` (Moq-Setups auf `ICliSession.WritePromptAsync`, Z. 167/219), `AiExecutionServiceAcpTests.cs` (3 Stellen + `IAcpSessionFactory`), `OrchestrationMcpToolServiceTests.cs` (Fake-Gateway `SendPromptAsync` Z. 66 — Gateway-Interface bleibt `Task<bool>`, aber Semantik ändert sich), `TaskDetailViewModelTests.cs`, `ScmAcpPromptSessionAdapterTests.cs`, Orchestrationstests unter `Infrastructure/Orchestration/`.
- `SimulatedPseudoConsoleProcessLauncherTests.cs`, `TerminalReplaySessionTests.cs` (je 1–2 Stellen).

## E2E

`E2E_AcpSessionMode` (`src/Softwareschmiede.Tests/E2E/E2E_AcpSessionMode.cs`, 313 Z., konsolidiert): registriert den Testserver als Devin-Executable, Aufgabe im ACP-Modus, strukturierte Updates, Permission, Reattach-Hydratisierung, Transkript-Export, Theme-Screenshots (`CaptureEvidence`). Enthält bereits eine `ACP_TEST_BUSY:`-Strecke per Strg+Enter inkl. `WaitForAcpWorkingIndicator`. `TaskDetailView` (`src/Softwareschmiede.Tests/E2E/Views/TaskDetailView.cs`) bietet `SendAcpPrompt`, `SendAcpPromptWithCtrlEnter`, `SendAcpPromptDirect`, `WaitForAcpEntryText`, `AnswerAcpPermission` u. a. E2E-Testregeln: konsolidierte Methoden, kein Hintergrund-`dotnet test`, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` inline.

## Stabile Testlane

`dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`; OsInterface-Lane separat. Vor jedem Testlauf vollständiger Build. Formatcheck: `dotnet format Softwareschmiede.slnx --verify-no-changes`.
