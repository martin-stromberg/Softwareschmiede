# Datenmodelle / Value Objects / Entities (Bestand)

## `TerminalSessionStartSpec` (record)
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/TerminalSessionStartSpec.cs`

Startbeschreibung der CLI für den interaktiven Terminal-Pfad; geliefert von `IAiPlugin.GetTerminalStartSpecAsync`, gebaut in `CliAiPluginBase.BuildTerminalStartSpec`, konsumiert von `TerminalSessionService`/`TerminalExecutableResolver`/`IPseudoConsoleProcessLauncher`.

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `FileName` | `string` | Executable-Name/-Pfad (nackter Befehl, `.cmd`/`.bat`-Shim oder absoluter Pfad). |
| `Arguments` | `string` | Startargumente. |
| `WorkingDirectory` | `string` | Arbeitsverzeichnis des CLI-Prozesses. |
| `EnvironmentVariables` | `IReadOnlyDictionary<string,string?>` | Zusätzliche Prozessumgebung (SCM-Agent-Token werden hier eingeschleust, nie geloggt). |
| `Capabilities` | `TerminalProviderCapabilities` | PTY-Fähigkeiten (Default `SupportsPty`). |
| `PromptSubmitDelay` | `TimeSpan` | Verzögerter Zwei-Batch-Submit (Devin: 200 ms — crossterm-Paste-Semantik). |
| `PromptSubmitRepeatCount` | `int` | Zusätzliche Submit-Versuche (Devin: 7). |
| `PromptSubmitRepeatInterval` | `TimeSpan` | Abstand zwischen Submit-Versuchen (Devin: 400 ms). |
| `PluginName` | `string` | Anzeigename für Diagnose/Protokoll. |
| `OptionalParameters` | `string?` | Übergebene optionale Parameter (Diagnose). |

## `PluginSettingField` (record)
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/PluginSettingField.cs`

| Positionsparameter | Typ | Beschreibung / Zweck |
|--------------------|-----|----------------------|
| `Key` | `string` | Feldschlüssel → Persistenz als `<PluginPrefix>.<Key>` im Credential Store. |
| `Label` | `string` | Anzeigename. |
| `FieldType` | `PluginSettingFieldType` | Darstellung/Datentyp (Default `Text`). |
| `Placeholder` | `string?` | Beispieltext. |
| `Description` | `string?` | Hinweistext. |
| `IsRequired` | `bool` | Pflichtfeld (Validierung in `SettingsViewModel.ValidateRequiredFieldsForSettings`). |
| `EnumOptions` | `IReadOnlyList<string>?` | Zulässige Werte für `FieldType.Enum` (ComboBox). |
| `DefaultValue` | `string?` | Standardwert ohne gespeicherten Wert. |

## `PluginSettingGroup` (record)
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/PluginSettingGroup.cs`

| Parameter | Typ | Beschreibung |
|-----------|-----|--------------|
| `GroupName` | `string` | Anzeigename der Gruppe (Devin: „Ausfuehrung", „CLI-Konfiguration"). |
| `Fields` | `IReadOnlyList<PluginSettingField>` | Felder der Gruppe. |

## `TerminalSessionStartResult` (record)
Datei: `src/Softwareschmiede/Infrastructure/Terminal/TerminalSessionStartResult.cs`

| Parameter | Typ | Beschreibung |
|-----------|-----|--------------|
| `Process` | `Process` | Gestarteter CLI-Prozess. |
| `Session` | `ITerminalSession` | Zugehörige Session. |
| `IsPseudoTerminal` | `bool` | Backend-Kennzeichnung. |

## `TerminalPreflightCheck` / `TerminalPreflightResult` (records)
Datei: `src/Softwareschmiede/Infrastructure/Terminal/TerminalSessionDiagnostics.cs`

`TerminalPreflightCheck(Name, Ok, Detail)`; `TerminalPreflightResult(Checks, PtyAvailable, BackendRecommendation)` — Vorlage für eine analoge ACP-Preflight-Diagnose (`devin acp`-Verfügbarkeit).

## `TerminalExecutableResolution` (record)
Datei: `src/Softwareschmiede/Infrastructure/Terminal/TerminalExecutableResolver.cs`

`NormalizedSpec`, `Status` (`TerminalExecutableStatus`), `ResolvedPath`, `Detail`.

## `TerminalSessionOptions`
Datei: `src/Softwareschmiede/Infrastructure/Terminal/TerminalSessionOptions.cs` (Konfigsektion `Terminal`)

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `ReplayBufferByteBudget` | `int` | `TerminalReplayBuffer`-Budget (Default 512 KB). |
| `DefaultCols` / `DefaultRows` | `int` | Initiale Terminal-Geometrie (220×50). |
| `RecordingByteBudget` (`AufzeichnungByteBudget`) | `int` | `CliOutputRecorder`-Budget (Default 8 MB; ≤0 deaktiviert). |

## `CliOutputRecording` / `CliOutputChunkRecord`
Dateien: `src/Softwareschmiede/Infrastructure/Terminal/CliOutputRecording.cs`, `CliOutputChunkRecord.cs`

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `WorkItemId` | `Guid` | Aufgabenbezug. |
| `PluginName` | `string` | Plugin-Anzeigename. |
| `StartUtc` / `EndUtc` | `DateTimeOffset` / `DateTimeOffset?` | Aufzeichnungsfenster. |
| `Cols` / `Rows` | `int` | Geometrie des Mitschnitts. |
| `IsComplete` | `bool` | `false` bei Budget-Überschreitung (intaktes Präfix). |
| `Chunks` | `IReadOnlyList<CliOutputChunkRecord>` | `(Offset, Data)`-Rohbyte-Records — PTY-spezifisch; für ACP ist ein strukturiertes Transkript vorgesehen (existiert nicht). |

## `CliProcessHandle`
Datei: `src/Softwareschmiede/Application/Services/AiExecutionService.cs` (Zeilen 870–909)

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `CliRunId` | `Guid` | Neue Identität je tatsächlichem Start. |
| `ScmPromptSession` | `ScmPromptSessionAdapter?` | SCM-Vertrag des interaktiven Starts. |
| `WorkItemId` | `Guid` | Aufgabenbezug. |
| `Process` | `Process` | Verwalteter Prozess. |
| `LastHeartbeat` | `DateTimeOffset` | Letzter Heartbeat. |
| `IntentionallyStopped` | `bool` | Absichtlicher Stopp (Statusmapping Stopped vs. Error). |
| `Session` | `ITerminalSession?` | Zugehörige Session (null bei klassischem Start). |
| `OutputSink` | `ITerminalOutputSink?` | Zu schließende Senke. |

## `PluginConfiguration` (Entity, Tabelle `PluginKonfigurationen`)
Datei: `src/Softwareschmiede/Domain/Entities/PluginConfiguration.cs`

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Id` | `Guid` | PK. |
| `PluginType` | `string` | Plugin-Typname. |
| `PluginCategory` | `PluginCategory` | Git oder KI. |
| `DisplayName` | `string` | Anzeigename. |
| `CredentialStoreKey` | `string` | Credential-Store-Schlüssel für Token/Passwort. |
| `BaseUrl` | `string?` | Basis-URL (Self-Hosted). |
| `Enabled` | `bool` | Aktiv-Flag. |

## `AppSetting` (Entity, Tabelle `AppEinstellungen`)
Datei: `src/Softwareschmiede/Domain/Entities/AppSetting.cs`

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Id` | `Guid` | PK. |
| `Key` | `string` | Maschinenlesbarer Schlüssel (z. B. `Terminal.ForcePtyUnavailable`, Plugin-Limit-Keys). |
| `Value` | `string?` | Wert (null/leer = Default). |
| `UpdatedAt` | `DateTimeOffset` | Letzte Aktualisierung. |

## SCM-Austausch-Protokoll-Records (dateibasiert, unverändert im ACP-Modus)
Datei: `src/Softwareschmiede/Application/Services/ScmEventExchangeProtocol.cs`

- `ScmExchangeRequest(EventId, AttemptId, CliRunId, WorkItemId["aufgabeId"], Body, EventKind, Repository, OriginUrl; ProtocolVersion=1)` — unveränderlicher Auftrag → `request.json`.
- `ScmExchangeAttempt(Request, DirectoryPath; RestrictedWriteSids, PromptSuffix)` — `RequestPath`, `AttachmentsPath` (`screenshots/`), `Prompt` (einzeiliger JSON-Prompt für den CLI-Start).
- `ScmExchangeAccepted` → `accepted.json`; `ScmExchangeAction` → `actions/{ActionId}.json`; Host-Resultate → `results/{ActionId}.json`.
- `ScmExchangeComplete` → `complete.json` inkl. `PullRequestNumber`, `Report`, `NoRemoteAction`, `Attachments` (`ScmExchangeAttachment(Path, Caption)`); `attachmentsPath`-Einsammlung (max. 16 Dateien/10 MiB, ≤32 Deklarationen).
- `ScmEventExchangeProtocol.DirectoryName` = `.softwareschmiede-scm-exchange` (arbeitsbereichslokal).

## `ScmCliRecognition` / `ScmExchangeAccess` / `ScmCliConfigurationFile`
Dateien: `ScmCliPromptProfile.cs`, `ScmCliAccessEvaluator.cs`

- `ScmCliRecognition(State, CliName, Version, SupportedVersionsText)` + `ChannelReason` — Erkennungsstand des Laufs (bannerbasiert; im ACP-Modus obsolet bzw. durch Handshake-Capabilities ersetzbar).
- `ScmCliPromptProfile(PluginPrefix, BannerAnchor, VersionPattern, SupportedRanges, DisplayName, SupportedVersionsText)` — Devin-Profil: Anker `Devin CLI`, Versionsregex `v\d+\.\d+\.\d+`, Range `v3000.x` (3000.0.0–3001.0.0).
- `ScmExchangeAccess(Status, Reason, WorkingDirectory, CliRunId, ConfigurationFingerprint; RestrictedWriteSids)` — Ergebnis der Kanalbewertung.
- `ScmCliConfigurationFile(Path, Content)` — beim Start erfasste CLI-Konfigdateien (Fingerprint-Grundlage).
