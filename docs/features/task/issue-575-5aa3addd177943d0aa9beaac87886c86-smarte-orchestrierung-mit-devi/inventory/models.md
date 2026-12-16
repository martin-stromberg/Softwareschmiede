# Datenmodell — Bestandsaufnahme

## `OrchestrationLaunchRequest`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationModels.cs`

Pluginneutrale Starteingabe einer isolierten Orchestrierungssession (Record, positional).

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `McpServerName` | `string` | Logischer Name des internen MCP-Servers |
| `McpServerUrl` | `string` | Loopback-URL des MCP-Endpunkts |
| `TokenEnvironmentVariable` | `string` | Name der Prozessumgebungsvariable mit dem Bearer-Token |
| `BearerToken` | `string` | Tatsächliches Token; wird ausschließlich in die Prozessumgebung gelegt |
| `SessionRoot` | `string` | Geschütztes Wurzelverzeichnis der Session |
| `CopilotHome` | `string` | Kontrolliertes `COPILOT_HOME` — **copilot-spezifisch benannt und verwendet** |
| `CacheHome` | `string` | Kontrolliertes `COPILOT_CACHE_HOME` — ebenfalls copilot-spezifisch |
| `WorkingDirectory` | `string` | Leeres, Repo-fernes Arbeitsverzeichnis |
| `McpConfigPath` | `string` | Sitzungsspezifische MCP-Konfigurationsdatei |
| `AgentName` | `string` | Anwendungsverwalteter Agentenname |
| `AllowedTools` | `IReadOnlyList<string>` | Ausschließlich sichtbare MCP-Werkzeugnamen ohne Serverpräfix |

Hinweis: Das Modell ist faktisch nicht vollständig pluginneutral — `CopilotHome`/`CacheHome` sind Copilot-Konzepte im angeblich neutralen Vertrag.

## `OrchestrationLaunchSpec`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationModels.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `FileName` | `string` | Native Executable |
| `Arguments` | `IReadOnlyList<string>` | Argumente als getrennte Tokens |
| `WorkingDirectory` | `string` | Arbeitsverzeichnis |
| `EnvironmentVariables` | `IReadOnlyDictionary<string, string>` | Vom Plugin deklarierte Umgebungsvariablen |
| `DeclaredEnvironmentKeys` | `IReadOnlySet<string>` (abgeleitet) | Namen der deklarierten, nicht systemischen Umgebungsschlüssel |

## `OrchestrationCertificationCheck`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationModels.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `string` | Stabile Prüfpunkt-ID |
| `Passed` | `bool` | Bestanden-Flag |
| `Detail` | `string` | Geheimnisfreie technische Begründung |

## `OrchestrationCertificationReport`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationModels.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `PluginId` | `string` | Geprüftes Plugin |
| `AgentName` | `string?` | Agentenname aus dem Handshake |
| `AgentVersion` | `string?` | Agentenversion aus dem Handshake |
| `StartedUtc` / `CompletedUtc` | `DateTimeOffset` | Zeitrahmen |
| `Checks` | `IReadOnlyList<OrchestrationCertificationCheck>` | Einzelprüfungen |
| `Succeeded` | `bool` (abgeleitet) | Nur bei ≥1 Prüfpunkt und ausschließlich bestandenen Prüfpunkten |
| `FailedChecks` | `IReadOnlyList<…>` (abgeleitet) | Fehlgeschlagene Prüfpunkte |

## `OrchestratedAcpUpdateObservation` / `AcpReplayProcessingResult`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationModels.cs`

`OrchestratedAcpUpdateObservation(string? SessionId, string Kind, JsonElement RawUpdate, bool IsReplay, DateTimeOffset TimestampUtc)` — beobachtetes Session-Update inkl. Replay-Markierung aus dem `session/load`-Antwortfenster. `AcpReplayProcessingResult(bool IsReplay, bool IsDuplicate, bool ShouldApplyEffect, string Fingerprint)` — Entscheid der Replay-Idempotenzschicht.

## `OrchestrationPluginOption`
Datei: `src/Softwareschmiede/Application/Services/OrchestrationPluginCertificationService.cs` (Zeile 12)

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `PluginId` | `string` | Stabile Plugin-ID |
| `DisplayName` | `string` | Anwenderlesbarer Name |
| `CertifiedVersion` | `string` | **Die erfolgreich zertifizierte Agentenversion — versionsfestes Modell, für Devin laut Anforderung nicht passend** |

`ToString()` liefert `DisplayName`.

## `OrchestrationPluginCertificationResult`
Datei: `src/Softwareschmiede/Application/Services/OrchestrationPluginCertificationService.cs` (Zeile 23)

`record OrchestrationPluginCertificationResult(bool IsCertified, string? Reason, string? ExecutablePath = null, string? ObservedVersion = null)`.

## `OrchestrationAgentProcessLaunch`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/IOrchestrationAgentBackend.cs`

`record OrchestrationAgentProcessLaunch(Guid ProjectId, string SystemPromptMarkdown, string SessionKey, string SessionRootPath)` — SessionKey ist der technische Token-Bindungskontext (nicht die ACP-SessionId); SessionRootPath wird bei Neustart/`session/load` wiederverwendet.

## `Project` (Orchestrierungs-relevante Eigenschaften)
Datei: `src/Softwareschmiede/Domain/Entities/Project.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `OrchestrationSessionId` | `string?` (Z. 26) | Persistierte ACP-SessionId — **ohne Bindung an das erzeugende Plugin** |
| `OrchestrationPrompt` | `string?` (Z. 30) | Projektbezogener Orchestrierungs-Steuerungsprompt |
| `OrchestrationPaused` | `bool` (Z. 34) | Projektbezogene Pause |
| `OrchestrationPausedUntilUtc` | `DateTimeOffset?` (Z. 38) | Befristung der Pause (`null` = unbefristet) |
| `OrchestrationTransitionState` | `ProjectOrchestrationTransitionState` (Z. 44) | Persistenter Übergangszustand (kontrollierter Abschluss) |

## `AcpSessionSpec` (normaler Aufgabenpfad, pluginneutrales Contract-Projekt)
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/AcpSessionSpec.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `FileName` | `string` | Executable-Name/Pfad (auch `.cmd`/`.bat`-Shim erlaubt — kein Native-Zwang) |
| `Arguments` | `string` | Startargumente (z. B. `acp` plus Parameter) |
| `WorkingDirectory` | `string` | Arbeitsverzeichnis des CLI-Prozesses |
| `EnvironmentVariables` | `IReadOnlyDictionary<string, string?>` | Zusätzliche Umgebungsvariablen |
| `PluginName` | `string` | Anzeigename des Plugins |
| `OptionalParameters` | `string?` | Übergebene optionale Parameter (Diagnose) |
| `RequestedSessionModeId` | `string?` | Nach dem Session-Setup per `session/set_mode` zu aktivierender Modus |

## `SmartOrchestrationActivationGateResult` / `ScmProcessingModeChangeResult`
Datei: `src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs`

`SmartOrchestrationActivationGateResult(bool Allowed, IReadOnlyList<string> Reasons)` mit statischem `Success`. `ScmProcessingModeChangeResult(bool Succeeded, ScmProcessingMode PreviousMode, ScmProcessingMode EffectiveMode, IReadOnlyList<string> Reasons, bool ControlledCompletionStarted)`.

## `SmartOrchestrationRuntimeSnapshot`
Datei: `src/Softwareschmiede/Application/Services/SmartOrchestrationRuntimeStatus.cs`

`record SmartOrchestrationRuntimeSnapshot(string? ErrorMessage, DateTimeOffset? SinceUtc)` mit `HasError`.

## Persistierte Einstellungsschlüssel
Datei: `src/Softwareschmiede/Application/Services/AppSettingService.cs`

| Schlüssel | Zeile | Bedeutung |
|-----------|-------|-----------|
| `ScmOrchestrationPluginKey = "scm.processing.orchestration.plugin"` | 126 | Persistierte Plugin-Auswahl (anwendungsweit) |
| `DefaultOrchestrationPluginId = "github-copilot-cli"` | 134 | Standard-Plugin-ID |
| `GetScmOrchestrationPluginIdAsync` | 455–458 | Liest Schlüssel, Fallback auf Default |
| Setter | 465 | Schreibt `pluginId.Trim()` |

## Devin-Credentials/Config des Hostsystems (gesicherte lokale Fakten, keine Repo-Artefakte)

- `devin auth status` zeigt: Anmeldung „via Devin", Credentials-Datei `C:\Users\Martin\AppData\Roaming\devin\credentials.toml`, API-Server `https://server.codeium.com`.
- Installierte Version zum Recherchezeitpunkt: `devin 3000.17.20` (`devin.exe` unter `%LOCALAPPDATA%\devin\cli\bin\devin.exe`).
- Benutzerkonfiguration `~/.devin/config.json` enthält u. a. Schlüssel `hooks`, `encoding`; daneben existieren `argv.json` (kein JSON — nicht parsebar), `extensions/`, `hooks/`, `skills/` sowie `%LOCALAPPDATA%\devin\cli` und `telemetry_state.json`.
- Benutzerseitig sind MCP-Server konfiguriert, die Devin beim ACP-Start eigenständig verbindet (Beobachtung: `stitch`, `google-vision-recipe`, `finance` — siehe tests.md/inventory-Hinweise zur Laufzeitprobe).
