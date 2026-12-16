# Interfaces — Bestandsaufnahme

## `IOrchestrationAcpPlugin`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationModels.cs` (Zeilen 47–59)

| Methode/Property | Parameter | Rückgabewert | Zweck |
|------------------|-----------|--------------|-------|
| `PluginId` | — | `string` | Stabile technische Plugin-ID |
| `RequiredAgentVersion` | — | `string` | **Exakt zertifizierte Agentenversion; unbekannte Versionen gelten fail-closed als nicht orchestrierungsfähig** — versionsfestes Modell, das laut Anforderung plugin-spezifisch erweitert werden muss |
| `CreateLaunchSpec` | `OrchestrationLaunchRequest request` | `OrchestrationLaunchSpec` | Erzeugt die plugin-spezifische isolierte Startbeschreibung |

Einzige produktive Implementierung: `CopilotOrchestrationPlugin`. Kein Auth-/MCP-Injektions- oder Recovery-spezifischer Vertragsteil — `authenticate`, Session-Modi und MCP-Injektion sind im Interface nicht vorgesehen.

## `IOrchestrationAgentBackend`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/IOrchestrationAgentBackend.cs` (Zeilen 49–54)

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `StartAsync` | `OrchestrationAgentProcessLaunch launch`, `CancellationToken ct` | `Task<IOrchestrationAgentSession>` | Startet neuen isolierten Agentenprozess samt interner MCP-Anbindung; erzeugt den sessionbezogenen MCP-Zugang (Token) selbständig |

Implementierungen: `CopilotOrchestrationAgentBackend` (produktiv), `RecordingOrchestrationAgentBackend` (nur E2E-Testmodus), `FakeOrchestrationAgentBackend` (Tests). DI registriert aktuell genau eine Instanz fest (siehe logic.md/App.xaml.cs).

## `IOrchestrationAgentSession`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/IOrchestrationAgentBackend.cs` (Zeilen 22–46)

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `SessionId` | — | `string?` | Aktuelle ACP-SessionId; `null` vor dem ersten `session/new` |
| `StartNewSessionAsync` | `ct` | `Task<string>` | `session/new`; liefert SessionId |
| `LoadSessionAsync` | `string sessionId`, `ct` | `Task` | `session/load`; wirft `OrchestrationSessionLoadException` bei nicht ladbarer Session (definierter Neuaufbau-Pfad) |
| `SendPromptAndWaitTurnEndAsync` | `string prompt`, `ct` | `Task` | Sendet Prompt, kehrt erst mit quittiertem Prompt-Frame am Turn-Ende zurück |
| `DrainUpdates` | — | `IReadOnlyList<OrchestratedAcpUpdateObservation>` | Destruktiv lesende Entnahme der beobachteten Updates |
| `IAsyncDisposable` | — | — | Kontrolliertes Prozessende |

Zugehörig: `OrchestrationSessionLoadException` (Zeilen 59–66) — einheitliches Signal für „kontrollierter Neuaufbau" (fachlich veraltet, beschädigt, CLI-Update, COPILOT_HOME-Wechsel).

## `IOrchestrationPluginCertificationService`
Datei: `src/Softwareschmiede/Application/Services/OrchestrationPluginCertificationService.cs` (Zeilen 30–38)

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `GetCertifiedPlugins` | — | `IReadOnlyList<OrchestrationPluginOption>` | Zertifizierter Plugin-Katalog dieser Version — aktuell einelementig (nur Copilot) |
| `ValidateAsync` | `string? pluginId`, `ct` | `Task<OrchestrationPluginCertificationResult>` | Fail-closed-Prüfung, ob die installierte Plugin-Version der Zertifizierung entspricht |

## `IOrchestrationMcpServer`
Datei: `src/Softwareschmiede/Application/Services/IOrchestrationMcpServer.cs` (ab Zeile 13)

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `EndpointUrl` | — | `string` | Loopback-MCP-Endpunkt |
| `StartSessionAsync` | `Guid projectId`, `string sessionId`, `ct` | `Task<OrchestrationMcpSessionAccess>` | Erzeugt kryptografisch zufälliges Bearer-Token, an Projekt+Session gebunden |
| `EndSessionAsync` | `Guid projectId`, `string sessionId`, `ct` | `Task` | Widerruft alle aktiven Tokens der Session sofort |
| `OpenDeliveryBatch` / `CloseDeliveryBatch` / `GetCurrentDeliveryBatch` | Session/Batch-Ids | — | Serverseitiger Aktionskontext (Batch-Korrelation) |

Pluginneutral; keine plugin-spezifischen Anteile.

## `IAcpSessionFactory` / `IAcpSession` (normaler Aufgabenpfad)
Dateien: `src/Softwareschmiede/Infrastructure/Acp/AcpSessionService.cs` (Zeilen 18–43), `src/Softwareschmiede/Infrastructure/Acp/IAcpSession.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `StartAsync` (2 Überladungen) | `Guid workItemId`, `AcpSessionSpec spec`, optional `string? previousSessionId`, `AcpTranscriptRecorder?`, `healthCheck`, `ct` | `Task<AcpSessionStartResult>` | Startet ACP-Session inkl. `initialize`, bedingtem `authenticate` und `session/new` bzw. `session/load` bei deklarierter Capability |

Wichtig: `authenticate` wird hier ausschließlich mit `methodId` aufgerufen (`AcpAuthenticateRequest(string MethodId)`, siehe `AcpProtocolDtos.cs` Zeile 43) — **kein `_meta`/`meta.api_key`-Mechanismus implementiert**. Der normale Pfad wartet bis zu 5 Minuten auf *interaktiven* Abschluss der Anmeldung — für eine unbeaufsichtigte Orchestrierung nicht tragfähig.
