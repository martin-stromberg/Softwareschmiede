# Tasks: ACP-Session-Modus für KI-CLIs (Einstieg: Devin, per Plugin umschaltbar)

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Vertrag | `SupportsAcp = 4` in `TerminalProviderCapabilities` ergänzen | Offen | — |
| 2 | Vertrag | Enum `CliSessionMode` (`Konsole`/`Acp`) in `Softwareschmiede.Plugin.Contracts` anlegen (Parse-Default `Konsole`) | Offen | — |
| 3 | Vertrag | Record `AcpSessionSpec` in `Softwareschmiede.Plugin.Contracts/Domain/ValueObjects` anlegen | Offen | — |
| 4 | Vertrag | `IAiPlugin.GetAcpSessionSpecAsync` + `CliAiPluginBase`-Default (`null`) bzw. `BuildAcpSessionSpec`-Helfer ergänzen | Offen | — |
| 5 | Session-Abstraktion | `CliRuntimeStatus`/`CliRuntimeStatusChangedEventArgs` aus `PseudoConsoleSession.cs` in eigene Dateien verschieben | Offen | — |
| 6 | Session-Abstraktion | Interface `ICliSession` anlegen und `ITerminalSession : ICliSession` erben lassen (gemeinsame Member umziehen) | Offen | — |
| 7 | Session-Abstraktion | `IScmPromptSessionAdapter.Session` auf `ICliSession` umtypisieren; `ScmPromptSessionAdapter` intern auf `ITerminalSession` casten | Offen | — |
| 8 | Session-Abstraktion | `CliProcessHandle.Session` → `ICliSession?`, `CliProcessHandle.ScmPromptSession` → `IScmPromptSessionAdapter?` umtypisieren | Offen | — |
| 9 | ACP-Infrastruktur | `AcpJsonRpcConnection` implementieren (NDJSON-Framing, Request-Korrelation, eingehender Dispatch, stderr-Nebenkanal) | Offen | — |
| 10 | ACP-Infrastruktur | `AcpProtocol`-DTOs anlegen (`initialize`, `authenticate`, `session/new`, `session/load`, `session/prompt`, `session/update`, `session/request_permission`, `session/cancel`, Outcome) | Offen | — |
| 11 | ACP-Infrastruktur | `AcpSessionEvent`/`AcpPendingInteraction`-Modelle anlegen | Offen | — |
| 12 | ACP-Infrastruktur | `AcpTranscriptRecorder` + `AcpTranscriptRecording`/`AcpTranscriptEntry` implementieren (budgetierter Mitschnitt, `GetRecording`, `Complete`) | Offen | — |
| 13 | ACP-Infrastruktur | Interface `IAcpSession` anlegen (EventLog, `SendPromptAsync`, `CancelTurnAsync`, `RespondToInteractionAsync`, `PendingInteraction`, Events) | Offen | — |
| 14 | ACP-Infrastruktur | `AcpSession` implementieren (Handshake-Ergebnis, Update-Mapping, Statusabbildung, Exit/Failed, EventLog) | Offen | — |
| 15 | ACP-Infrastruktur | `IAcpSessionFactory` + `AcpSessionService` implementieren (Executable-Auflösung via `TerminalExecutableResolver`, Prozessstart stdio, `initialize`, bedingtes `authenticate` bei nicht-leerem `authMethods`, `session/new`/`session/load` capability-/ID-bedingt, `[Acp-Diagnose]`-Fehlerfälle, `AcpSessionStartResult`) | Offen | — |
| 16 | Plugin | `DevinPlugin.TerminalCapabilities` um `SupportsAcp` erweitern | Offen | — |
| 17 | Plugin | `DevinPlugin.GetSettingGroups()` um `SessionMode`-Enum-Feld (`Konsole`/`ACP`, Default `Konsole`) erweitern | Offen | — |
| 18 | Plugin | `DevinPlugin.GetAcpSessionSpecAsync` implementieren (`devin acp` + `CommandLineParameters`) | Offen | — |
| 19 | SCM | `ScmAcpPromptSessionAdapter` implementieren (`ReadyStatus` aus Protokollzustand, `WritePromptAsync`→`session/prompt`, `CheckExchangeAccessAsync` via Dateiprobe, `CliRecognition` aus `agentInfo` gegen Devin-Range) | Offen | — |
| 20 | Application | `AiExecutionService`: `WithScmAgentEnvironmentAsync`-Überladung für `AcpSessionSpec` | Offen | — |
| 21 | Application | `AiExecutionService`: Modusauflösung (`PluginSettingsService` → `CliSessionMode`, `SupportsAcp`-Prüfung) + ACP-Startverzweigung in `StartTerminalSessionAsync` | Offen | — |
| 22 | Application | `AiExecutionService`: `GetCliSession`/`GetAcpSession` neu; `GetTerminalSession` auf Konsolen-Filter umstellen; `GetLiveRunStatus` auf `GetCliSession` | Offen | — |
| 23 | Application | `AiExecutionService`: `_acpTranscripts`-Registry + `GetAcpTranscript` | Offen | — |
| 24 | Application | `PromptScheduleDispatchService.SendPromptAsync` auf `GetCliSession` umstellen | Offen | — |
| 25 | Application | `DevelopmentProcessService`-Revival-Prüfung auf `ICliSession`-Member verifizieren/anpassen | Offen | — |
| 26 | DI | `IAcpSessionFactory` → `AcpSessionService` und `ICliAcpTranscriptExportService` → `CliAcpTranscriptExportService` in DI registrieren | Offen | — |
| 27 | UI | `AcpSessionEntry`-Modelle + `AcpSessionViewModel` (EventLog-Hydration, Live-Bindung, Pending-Interaktion, Prompt-Eingabe, Respond-Command) anlegen | Offen | — |
| 28 | UI | `AcpSessionControl` anlegen (Entry-Liste mit Templates je Typ, Permission-Karte mit Optionsbuttons, Eingabezeile) | Offen | — |
| 29 | UI | `TaskDetailViewModel`: `AcpSessionStarted`-Event, `IsAcpSessionActive`/`CurrentAcpSession`, `AttachCliStatusSession` auf `ICliSession`, `SelectPromptTemplateAsync` über `ICliSession`, `CliStatusText`-PTY-Hinweis nur bei `ITerminalSession` | Offen | — |
| 30 | UI | `TaskDetailView.xaml(.cs)`: `AcpSessionControl` einbinden, modusabhängige Sichtbarkeit, `AutomationProperties` für E2E, `AcpSessionStarted`-Abonnement | Offen | — |
| 31 | UI | `CliAcpTranscriptExportService` + `ICliAcpTranscriptExportService` (`.acptranscript`-JSONL-Export, `HasRecording`) implementieren und Export-Command in `TaskDetailViewModel` anbinden; `.raw`/`.clireplay`-Export-Buttons im ACP-Modus ausblenden/deaktivieren (und `.acptranscript` im Konsolen-Modus umgekehrt) | Offen | — |
| 32 | Testinfrastruktur | `FakeAcpAgent` (in-process Stream-Double mit skriptbaren Szenarien) in Test-Support anlegen | Offen | — |
| 33 | Testinfrastruktur | Projekt `Softwareschmiede.AcpTestServer` anlegen (standalone NDJSON-ACP-Server, Szenarien per Args/Env), in `Softwareschmiede.slnx` aufnehmen | Offen | — |
| 34 | Testinfrastruktur | `AiPluginMockExtensions.SetupAcpSpec` + `ScmDispatchFixture`-ACP-Profil ergänzen | Offen | — |
| 35 | Tests | `AcpJsonRpcConnectionTests` (Framing, Korrelation, Dispatch, Fehler) | Offen | — |
| 36 | Tests | `AcpSessionServiceTests` (Startpfad, Resolver-/Handshake-Fehler, `[Acp-Diagnose]`, `session/load`- vs. `session/new`-Verzweigung bei Capability+Session-ID, bedingter `authenticate`-Pfad bei `authMethods`) | Offen | — |
| 37 | Tests | `AcpSessionTests` (Update-Mapping, Permission-Lebenszyklus, `cancelled`-Response auf offene `request_permission` bei Session-Ende, Cancel, Statusabbildung, EventLog-Reattach) | Offen | — |
| 38 | Tests | `ScmAcpPromptSessionAdapterTests` (Bereitschaft, Prompt-Gate, Exchange-Probe, Erkennung) | Offen | — |
| 39 | Tests | `DevinPluginTests`-Erweiterung (SessionMode-Feld, `SupportsAcp`, ACP-Spec-Mapping) + `CliAiPluginBaseTests` (Default `null`) | Offen | — |
| 40 | Tests | `AiExecutionServiceTests`-Erweiterung (Modusauflösung, ACP-Verzweigung, Fehlersichtbarkeit, Transcript-Registry) | Offen | — |
| 41 | Tests | `PluginSettingsServiceIntegrationTests`-Erweiterung (SessionMode-Roundtrip) | Offen | — |
| 42 | Tests | `AcpSessionViewModelTests` (Entries, Pending-Interaktion, Reattach-Hydration, SendPrompt) | Offen | — |
| 43 | Tests | `AcpTranscriptRecorderTests` + `CliAcpTranscriptExportServiceTests` | Offen | — |
| 44 | Tests | `TaskDetailViewModelTests`-Erweiterung (`AcpSessionStarted`, `CliStatusText` im ACP-Modus) | Offen | — |
| 45 | Tests | `ScmEventDispatchTests`-ACP-Profil (Prompt-Zustellung + Exchange-Probe über ACP-Adapter) | Offen | — |
| 46 | Tests | Kompilierbedingte Anpassungen bestehender Tests (`ScmPromptSessionAdapter*`, `ScmDispatchFixture`, `AiExecutionServiceTests`, `TaskDetailViewModelTestFactory`, `TaskDetailViewModelTests_ScheduledPrompt`/`PromptScheduleDispatchService`-Aufrufer, `ScmE2ERuntimeControl`-Casts, manuelle `IAiPlugin`-Fakes) | Offen | — |
| 47 | E2E-Tests | `E2E_AcpSessionMode` konsolidierter FlaUI-Test (Modus-Wechsel → ACP-Start gegen Testserver → strukturierte Darstellung → Prompt über Eingabezeile senden → Permission-Beantwortung → UI-Neuanbindung weg/zurück mit vollständigem Verlauf → Transkript-Export, inkl. geometrischer Assertion; `.raw`/`.clireplay` im ACP-Modus nicht sichtbar) | Offen | — |
| 48 | E2E-Tests | ACP-Startfehler-E2E-Szenario (sichtbarer Fehler, Konsole-Fallback nutzbar) in `E2E_AcpSessionMode` integrieren/zweite Methode | Offen | — |
| 49 | Verifikation | Full Build `dotnet build Softwareschmiede.slnx` + alle Test-Lanes synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` + `dotnet format --verify-no-changes` | Offen | — |
