# Tests

## Test-Ausgangszustand vor der Umsetzung

- Zeitpunkt (mit Zeitzone): 2026-12-19, Testlauf gestartet ca. 17:15 UTC, beendet ca. 17:22 UTC
- Branch und Commit-ID: `task/issue-581-a09d0916688a466e9831a40b85da8791-devin-aktivierungsprobe-scheit` @ `cfb885de` („Smarte Orchestrierung mit Devin (Issue #575) (#578)")
- Uncommittete Änderungen im getesteten Stand: keine Produktiv-/Testcode-Änderungen; lediglich die neuen, uncommitteten Inventory-Artefakte unter `docs/features/task/issue-581-…/` (dokumentarisch, ohne Einfluss auf den Teststand)
- Testumgebung und Runtime-/SDK-Versionen: Windows, .NET SDK 11.0.101, Ziel-Framework `net11.0-windows10.0.17763.0` (Tests), Konfiguration Debug; `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` gesetzt (sandboxbedingt, siehe CLAUDE.md)
- Ermittelte Testsuiten und Quellen der Testbefehle: CLAUDE.md benennt als stabilen regulären Lane `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`; OS-interface-Tests (E2E, ConPTY, Clipboard, reale Prozessstarts) sind separat mit `--filter "Category=OsInterface"` zu fahren. Vollbuild (`dotnet build Softwareschmiede.slnx`) lief zuvor erfolgreich durch (0 Warnungen, 0 Fehler, 28 s).

### Testläufe

| Lauf | Befehl inkl. Filter | Arbeitsverzeichnis | Exit-Code | Erfolgreich | Fehlgeschlagen | Übersprungen | Nachweis |
|------|--------------------|--------------------|-----------|-------------|----------------|--------------|----------|
| 1 | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --logger "trx;LogFileName=inventory-baseline-nonosinterface.trx"` | Repositorywurzel | 0 ( „Bestanden!") | 3756 | 0 | 3 | [TRX-Report](test-results/inventory-baseline-nonosinterface.trx), [Konsolenlog](test-results/nonosinterface-console.log) |

### Nachgewiesene bestehende Testfehler

Keine. Im Ausgangslauf des stabilen Lanes sind alle 3756 ausgeführten Tests erfolgreich; 0 Fehlschläge.

### Testlücken und Ausführungsprobleme

- **Nicht ausgeführte Suite:** Die `Category=OsInterface`-Lane (E2E-/FlaUI-, ConPTY-, Clipboard-, echte Prozessstart-Tests) wurde für diese Bestandsaufnahme nicht ausgeführt — sie ist laut CLAUDE.md bewusst separat zu fahren und umfasst umgebungssensitive Tests inkl. WPF-E2E. Über ihren Zustand wird keine Aussage getroffen. Der reale Devin-Zertifizierungslauf (`RealDevinCli_ActivationCertification_Succeeds`/`RealDevinCli_ReleaseCertification_Succeeds`) gehört zu dieser Lane und ist zusätzlich explizit aktivierbar (`SWS_RUN_REAL_DEVIN_ORCHESTRATION_CERTIFICATION=1`), damit die reguläre Suite keinen Modellverbrauch erzeugt.
- **Übersprungen im Lauf (3):** `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException` sowie zwei `SystemShutdownServiceTests.ResolveShutdownCommand_*`-Tests (plattformbedingte `SkipUnless`-Bedingungen, kein Fehler).
- **Zentrale Testlücke für die Anforderung:** Es existiert **kein** Test, der eine moderne, `tools/list`-lose CLI simuliert (`server/discover` ohne jede `tools/list`-Übertragung, Vertragsaufruf erst im Probe-Prompt-Turn per `tools/call`). Die MCP-Client-Simulation des Fake-Devin (`Softwareschmiede.AcpTestServer/Program.cs`, `McpEnsureConnectedAsync`) sendet immer `initialize` + `tools/list` und unterstützt keinen Discover-only-Modus. Ein reproduzierender Regressionstest (wie ihn die CLAUDE.md-Regel „Fehlerbericht ⇒ erst reproduzierender fehlschlagender Test" verlangt) muss daher zuerst die Simulation um einen solchen Modus erweitern. Naheliegende Ansiedlung: `DevinActivationProbeContractTests` (gleiche Harness-Infrastruktur, gleiche Prüfpunkt-Assertions), ergänzt um ein neues Behavior-Feld im ACP-Testserver.

## Testklassen

### `DevinActivationProbeContractTests`
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/DevinActivationProbeContractTests.cs` — zentrale Vertragstestklasse der Aktivierungsprobe gegen den Fake-Devin (kein `Trait`/Category ⇒ läuft im stabilen Lane)

- `DevinActivationProbe_ContractToolCallNoninteractive_PositiveContractCall_Succeeds` — Positivfall: vollständige Aktivierungsprobe besteht; prüft u. a. das Vorhandensein von `mcp-contract-toolset-conformant` im Prüfpunktkatalog. **Wichtig:** Dieser Test besteht heute nur, weil der Fake-Devin `tools/list` sendet — er testet nicht das moderne CLI-Verhalten.
- `DevinActivationProbe_ControlledProbePrompt_ExactlyOneFixedPrompt` — genau ein Prompt, zeichengenau der feste Text.
- `DevinActivationProbe_ContractToolCallNoninteractive_NoCall_FailsHard` — kein Vertragsaufruf ⇒ harter Fehlschlag.
- `DevinActivationProbe_ContractToolCallNoninteractive_DoubleCall_FailsHard` — zwei Aufrufe ⇒ Vertragsabweichung.
- `DevinActivationProbe_InitializeHandshake_MissingAgentCapabilities_FailsHard` — defekte initialize-Antwort ⇒ fail-closed.
- `DevinActivationProbe_ContractToolCallNoninteractive_PermissionRequest_FailsHard` — Permission Request im Vertragsturn ⇒ fail-closed.
- `DevinActivationProbe_ContractToolCallNoninteractive_PromptTimeout_FailsHard` — hängender Turn ⇒ `probe-step-timeout`.
- `DevinActivationProbe_TotalBudget_HardBoundFailsClosed` — Gesamtbudget-Überschreitung ⇒ `total-budget`.
- `DevinActivationProbe_Cancellation_EndsControlledWithoutResult` — externer Abbruch endet ohne Ergebnis, Probe-Root wird aufgeräumt.
- `DevinActivationProbe_Report_RedactsCredentialFromAllCheckDetails` — keine Secrets in Report-Details.
- `DevinActivationProbe_ContractToolCallNoninteractive_DivergingServerToolSet_FailsHard` — fehlendes serverseitiges Vertragswerkzeug ⇒ `mcp-contract-toolset-conformant` schlägt fehl.
- `DevinActivationProbe_ContractToolset_UnexpectedAdditionalTool_FailsHard` — zusätzliches serverseitiges Werkzeug ⇒ `mcp-contract-toolset-conformant` schlägt fehl (Detailtext enthält den Werkzeugnamen).
- `DevinActivationProbe_UserToolingInventory_PresenceWithoutCollision_PassesWithInventoryReport` / `…_NamespaceCollision_FailsClosed` — Inventar-Prüfpunkt mit/ohne Namenskollision.

### `DevinOrchestrationCertificationTests`
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/DevinOrchestrationCertificationTests.cs`

- `ActivationCertifier_FailsClosed_WhenNativeExecutableMissing` / `…_WhenCredentialSourceMissing` — frühe fail-closed-Pfade der Phase 1.
- `ActivationCertifier_ForceFailedCheck_MarksReportFailed` — fail-closed-Verhaltensprüfung.
- `ActivationProbe_DeduplicatesInFlightAndCachesSuccess`, `…_CancelledInFlightRun_IsNeverReusedForNewWaiters`, `…_PreCancelledCaller_DoesNotStartNewRun`, `…_NegativeCacheExpiresAfter30Seconds`, `…_InputKeyChange_InvalidatesCacheImmediately`, `…_StaleRunCompletion_DoesNotCacheOverNewerRunWithSameInputKey`, `…_CancelActiveProbeAndWait_*` — Cache-/Deduplizierungs-/Abbruchverhalten von `DevinOrchestrationActivationProbe`.
- `CertifierBoundedSynchronousIo_HungOperation_WaitEndsWithStepToken` — Schritt-Timeout-Semantik der synchronen IO.
- `CertificationService_Catalog_ContainsCopilotAndDevin`, `CertificationRegistry_CompatibilityBasedDevin_AcceptsAnyVersionOnlyWhenSuccessful`, `CertificationService_ValidateAsync_Devin_ProbeException_GateReasonActivationProbeError`, `…_RejectsUnknownPlugin`, `…_UsesActivationProbe` — Anbindung an den Zertifizierungsdienst inkl. der nutzerseitigen Fehlermeldungsübersetzung (u. a. „erforderlichen internen Werkzeugaufruf nicht ausgeführt").
- `RealDevinCli_ActivationCertification_Succeeds` / `RealDevinCli_ReleaseCertification_Succeeds` — reale CLI-End-to-end-Zertifizierung, `Trait("Category", "OsInterface")`, explizit aktivierbar; **nicht Teil des stabilen Lanes**.

### `OrchestrationMcpServerTests`
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationMcpServerTests.cs` — Tests des **Produktions**-MCP-Servers (nicht des Testservers)

- `ModernDiscoverHandshake_AndToolsList` — moderner `server/discover`-Handshake liefert Vertragsfähigkeiten; `tools/list` enthält alle zehn Vertragswerkzeuge.
- `LegacyInitializeHandshake_Fallback` — Legacy-initialize-Pfad.
- `MissingOrInvalidToken_Unauthorized`, `RevokedToken_TokenRevoked_AndOnlyHashStored`, `PersistedToken_…_IsNotAuthenticatedAfterHardLoss`, `ReplacementSessionAccess_*` — Token-Lebenszyklus/Auth.
- `ToolCall_OverHttp_ReturnsContractResult_AndAuditsWithServerBatchCorrelation` — Vertragstoolaufruf inkl. Audit.
- `Endpoint_LoopbackOnly` — Loopback-Bindung; weitere `[Theory]`-Tests je Handshake-Pfad/Werkzeug.

### `DevinOrchestrationInfrastructureTests`
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/DevinOrchestrationInfrastructureTests.cs`

- `DevinNativeResolver_RejectsShimAndAcceptsMzExecutable` — Shim-Ablehnung / MZ-Akzeptanz des Resolvers.
- `DevinNativeResolver_RejectsAmbiguousPathCandidates` — Mehrdeutigkeit ⇒ fail-closed.
- `DevinNativeResolver_UsesConfiguredExecutablePathBeforeEnvironmentAndPath` — dokumentiert genau die monierte Vorrangsemantik: konfigurierter Pfad vor Umgebung/PATH (hier mit gültigem vollständigem Pfad; **kein Test existiert für blanke Kommandonamen** im konfigurierten Wert).
- Diverse `IsolatedProcessFactory_*`/`DevinLayoutFactory_*`-Tests (Isolations- und Layoutvertrag).

### Weitere berührte Testklassen (Kontext, nicht Kern)

- `DevinAcpEvidenceProbeTests`, `DevinBackendTokenLifecycleTests`, `DevinControlledCompletionTests`, `DevinOrchestrationBackendIntegrationTests`, `RealDevinOrchestrationChainTests` — Backend-/Evidence-Ebene oberhalb der Zertifizierung.
- `DevinReleaseProbeForeignCanaryTests` — Foreign-Canary der Freigabeprobe (release-only).
- `CopilotOrchestrationInfrastructureTests` / `CopilotOrchestrationCertificationTests` — Copilot-Pendant; die Anforderung schließt eine Anpassung explizit aus, `CopilotOrchestrationCertifier` referenziert aber dieselben MCP-Methoden.

## Hilfsmethoden / Testinfrastruktur

### `FakeDevinCertificationHarness`
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/FakeDevinCertificationHarness.cs`

- `CreateFakeDevinExecutable(behavior)` — kopiert `Softwareschmiede.AcpTestServer.exe` als `devin.exe` und schreibt die Verhaltenssteuerdatei `acp-testserver-behavior.json` (Felder u. a. `scenario`, `mcpClient`, `contractBehavior` ∈ `call`/`no-call`/`double-call`/`permission-request`/`hang`, `foreignCanaryBehavior`, `forbiddenWriteBehavior`, `promptLog`, `omitAgentCapabilities`).
- `CreateControlledHostEnvironment(userMcpServers)` — kontrollierte Host-Credential-Datei (`credentials.toml`) und optionale benutzerbezogene `mcp_config.json`; liefert Umgebungsaccessor für die injizierbaren Provider.
- `CreateOptions(...)` — `DevinOrchestrationCertificationOptions` mit injiziertem `CredentialProvider`/`InventoryScanner`, frischem `SessionRoot`, optionalen Timeouts und `ServerToolNamesOverride`.

### `Softwareschmiede.AcpTestServer` (MCP-Client-Simulation)
Datei: `src/Softwareschmiede.AcpTestServer/Program.cs`

- `McpEnsureConnectedAsync` — sendet bei `mcpClient: true` immer `initialize` + `notifications/initialized` + `tools/list` mit `MCP-Protocol-Version: 2026-07-28`; **kein `server/discover`-Pfad vorhanden** — zentrale Stelle für den künftigen Regressionstest.
- `McpCallToolAsync` / `McpPostAsync` — autorisierte Kontaktaufnahme mit Environment-expandiertem Bearer-Token.

### `DevinRealBackendTestInfrastructure`
Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/DevinRealBackendTestInfrastructure.cs`

- Hilfsfunktionen für echte Backend-Tests, u. a. eine `server/discover`-Anfrage mit erfasstem Bearer-Token (Zeilen 81–86).
