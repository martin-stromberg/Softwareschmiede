# Interfaces (Bestand)

Alle für die ACP-Anforderung relevanten Contracts. Es existiert noch **keine** ACP-spezifische Abstraktion — der einzige Session-Vertrag ist terminalorientiert (`ITerminalSession`).

## `IPlugin`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/IPlugin.cs`

| Member | Typ | Zweck |
|--------|-----|-------|
| `PluginName` | `string` (Property) | Anzeigename (z. B. „Devin CLI"). |
| `PluginPrefix` | `string` (Property) | Präfix für Credential-Store-Schlüssel `<PluginPrefix>.<FieldKey>` (z. B. `Softwareschmiede.Devin`). |
| `GetSettingGroups()` | `IReadOnlyList<PluginSettingGroup>` | Einstellungsgruppen/-felder; Reihenfolge = Anzeigereihenfolge. |
| `PluginType` | `PluginType` (Property) | Typzuordnung im `PluginManager` (Devin = `DevelopmentAutomation`). |
| `PluginSymbol` | `string` (Default-Interface-Member) | Glyph, Default `◻` (`FallbackSymbol`); binärkompatibel erweiterbar. |

## `IAiPlugin : IPlugin`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/IAiPlugin.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `StartCliAsync` | `localRepoPath`, `parameters?`, `ct` | `Task<ProcessStartInfo>` | Klassischer Startpfad (ProcessStartInfo). |
| `GetProcessWindowTitle` | `workItemId` | `string` | Fenstertitel-Hinweis (optional). |
| `SupportsSessionContinuation` | — | `bool` | Session-Fortsetzung (`--continue` etc.). Devin: `true`. |
| `CheckHealthAsync` | `ct` | `Task<bool>` | Plugin-Verfügbarkeitsprobe (wird als Delegate an `ITerminalSessionFactory.StartAsync` übergeben). |
| `TerminalCapabilities` | — | `TerminalProviderCapabilities` | PTY-Fähigkeiten; Devin = `RequiresPty \| SupportsPty`. |
| `GetTerminalStartSpecAsync` | `localRepoPath`, `parameters?`, `ct` | `Task<TerminalSessionStartSpec>` | Startbeschreibung für den interaktiven Terminal-Pfad — der einzige interaktive Startvertrag heute. |

## `IAiCliProvider : IPlugin`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/IAiCliProvider.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `StartCliAsync` | `workingDirectory`, `sessionParameter?`, `ct` | `Task<Process>` | Älterer Provider-Vertrag (Prozess direkt); parallel zu `IAiPlugin`, im ACP-Kontext nicht im Startpfad. |
| `SupportsSessionContinuation` | — | `bool` | Fortsetzungsfähigkeit. |

## `ICredentialStore`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/ICredentialStore.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `GetCredential` | `target` | `string?` | Wert lesen (Schlüssel wie `Softwareschmiede.Devin.ExecutablePath`). |
| `SetCredential` | `target`, `value` | `void` | Wert speichern — hierüber laufen alle Plugin-Einstellungsfelder. |
| `DeleteCredential` | `target` | `void` | Eintrag löschen. |

## `ITerminalSession : IDisposable`
Datei: `src/Softwareschmiede/Infrastructure/Terminal/ITerminalSession.cs`

Terminalspezifische Session-Abstraktion (PTY- oder Pipe-Backend). Implementierungen: `PseudoConsoleSession`, `ScmCoordinatedTerminalSession` (Hülle), `TerminalReplaySession`.

| Member | Typ | Zweck |
|--------|-----|-------|
| `InputStream` / `OutputStream` | `Stream` | Roh-Streams des Prozesses. |
| `Process` | `Process` | Verwalteter Prozess. |
| `Buffer` | `TerminalBuffer` | Gerenderter Bildschirmpuffer (Leseschleife → `AnsiSequenceParser`). |
| `RuntimeStatus` | `CliRuntimeStatus` | Abgeleiteter Laufzeitstatus (I/O-Heuristik). |
| `IsPseudoTerminal` | `bool` | ConPTY vs. Pipe-Fallback. |
| `SupportsResize` | `bool` | Darf `Resize`/`Buffer.Resize` aufgerufen werden. |
| `ExitCode` | `int?` | Exit-Code nach Beendigung. |
| `Failure` | `TerminalSessionFailedEventArgs?` | Erster fataler Laufzeitfehler (vor `Failed`-Event lesbar). |
| `WriteInputAsync(bytes, ct)` | `Task` | Kodierte Eingabebytes serialisiert schreiben. |
| `WritePromptAsync(prompt, ct)` | `Task` | Prompt inkl. Submit (CR) schreiben — der heute überall genutzte Prompt-Kanal (SCM, geplante Prompts, Prompt-Templates). |
| `Resize(cols, rows)` | `bool` | Geometrie ändern (dedupliziert). |
| `MarkInputActivity` / `MarkOutputActivity` | `void` | Status-Erkennung füttern. |
| `DrainOutputAsync(timeout, ct)` | `Task<bool>` | Auf Leseschleifen-Ende warten. |
| `RebuildBufferFromReplay()` | `void` | Buffer synchron aus `TerminalReplayBuffer`-Chunks neu aufbauen (UI-Neuanbindung). |
| `OutputChunk` | `event EventHandler<TerminalOutputChunkEventArgs>` | Pro gelesenem Roh-Chunk (vor dem Parsen). |
| `Exited` | `event EventHandler<TerminalSessionExitedEventArgs>` | Prozessende mit Exit-Code. |
| `Failed` | `event EventHandler<TerminalSessionFailedEventArgs>` | Fataler Laufzeitfehler. |
| `BufferChanged` | `event EventHandler` | Nach verarbeitetem Ausgabe-Chunk. |
| `RuntimeStatusChanged` | `event EventHandler<CliRuntimeStatusChangedEventArgs>` | Bei Statuswechsel. |

## `ITerminalSessionFactory`
Datei: `src/Softwareschmiede/Infrastructure/Terminal/ITerminalSessionFactory.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `StartAsync` | `workItemId`, `spec` (`TerminalSessionStartSpec`), `outputSink` (`ITerminalOutputSink?`), `healthCheck` (`Func<CancellationToken, Task<bool>>?`), `ct` | `Task<TerminalSessionStartResult>` | Zentrale Session-Erzeugung: Auflösung → Preflight → Backend-Wahl → Launcher. Implementiert von `TerminalSessionService`; Test-Double `TestTerminalSessionFactory`. |

## `IPseudoConsoleProcessLauncher`
Datei: `src/Softwareschmiede/Infrastructure/Terminal/IPseudoConsoleProcessLauncher.cs`

| Member | Typ | Zweck |
|--------|-----|-------|
| `IsPseudoTerminal` | `bool` | PTY-Backend? |
| `Start(workItemId, spec, outputSink?)` | `TerminalSessionStartResult` | Start der bereits normalisierten Spec. Implementierungen: `Win32PseudoConsoleProcessLauncher` (ConPTY), `PseudoConsoleProcessStarter` (Pipe), `SimulatedPseudoConsoleProcessLauncher`. |

## `ITerminalOutputSink` / `ITerminalDiagnosticsSink`
Dateien: `src/Softwareschmiede/Infrastructure/Terminal/ITerminalOutputSink.cs`, `src/Softwareschmiede/Infrastructure/Terminal/ITerminalDiagnosticsSink.cs`

| Member | Typ | Zweck |
|--------|-----|-------|
| `OnOutputChunk(bytes)` | `void` | Meldet gelesenen Ausgabe-Chunk (Implementierungen: `CliOutputLogWriter`, `CliOutputRecorder`, `CompositeTerminalOutputSink`). |
| `Complete()` / `CompleteAsync(timeout, ct)` | `void` / `Task` | Senke abschließen/drainen. |
| `OnDiagnosticsChunk(bytes)` (`ITerminalDiagnosticsSink`) | `void` | Diagnose-Marker-Kanal (nur `CliOutputLogWriter` implementiert ihn; bytetreue Mitschnitte bleiben artefaktfrei). |

## `IScmPromptSessionAdapter`
Datei: `src/Softwareschmiede/Application/Services/ScmPromptSessionAdapter.cs` (Zeilen 24–62)

| Member | Typ | Zweck |
|--------|-----|-------|
| `CliRunId` | `Guid` | Identität des tatsächlichen Starts. |
| `WorkingDirectory` | `string` | Erfasstes Arbeitsverzeichnis. |
| `PluginPrefix` | `string` | Plugin des Laufs. |
| `Session` | `ITerminalSession` | **Fest auf `ITerminalSession` typisiert** — zentrale Kopplung, die ein ACP-Pendant verallgemeinern/parallel führen muss. |
| `IsAlive` / `IsBusy` | `bool` | Lebendigkeit / beschäftigter Turn. |
| `ReadyStatus` | `ScmPromptReadyStatus` | Nachgewiesene Eingabebereitschaft (Screen-/Protokoll-basiert). |
| `ReadySinceUtc` | `DateTimeOffset?` | Zeitpunkt des Ready-Übergangs (Stabilisierungsfrist im Orchestrator). |
| `ReadyStatusChanged` | `event Action<ScmPromptReadyStatus>` | Statuswechsel-Event. |
| `CliRecognition` | `ScmCliRecognition` | CLI-Erkennung (Banner/Version). |
| `WaitForInputReadyAsync(ct)` | `Task<ScmPromptReadyStatus>` | Auf echtes Promptsignal warten (nicht I/O-Ruhe). |
| `CheckExchangeAccessAsync(exchangePath, ct, sessionName?)` | `Task<ScmExchangeAccess>` | Antwortkanal-/Dateitool-Probe prüfen. |
| `ConfirmReady(runId)` | `bool` | Manuelle Bestätigung der sichtbaren Sitzung. |
| `WritePromptAsync(prompt, ct)` | `Task` | Startvertrag + Bereitschaft prüfen, dann `Session.WritePromptAsync` — **Tasten-Simulation**, im ACP-Modus durch `session/prompt` zu ersetzen. |

## `ICliRawExportService` / `ICliReplayExportService`
Dateien: `src/Softwareschmiede.App/Services/CliRawExportService.cs`, `src/Softwareschmiede.App/Services/CliReplayExportService.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `ExportCliRawAsync` | `workItemId`, `targetPath`, `ct` | `Task` | `.raw`-Export aus dem Aufgabenprotokoll (`LogEntryType.CliOutput`-Zeilen). |
| `ExportCliReplayAsync` | `workItemId`, `targetPath`, `ct` | `Task` | `.clireplay`-Export des `CliOutputRecorder`-Mitschnitts über `CliReplayRecordingStore`. |
| `HasRecording` | `workItemId` | `bool` | Vorab-Prüfung vor dem Speicherdialog. |

## `IScmAgentAccess`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/IScmAgentAccess.cs`

Vom Git-Plugin bereitgestellte Agenten-Anbindung (`GetAgentEnvironmentAsync`), die `AiExecutionService.WithScmAgentEnvironmentAsync` in `TerminalSessionStartSpec.EnvironmentVariables` einschleust (z. B. `GH_TOKEN`). Für den ACP-Startpfad ebenfalls relevant (Umgebungsvariablen des ACP-Prozesses).
