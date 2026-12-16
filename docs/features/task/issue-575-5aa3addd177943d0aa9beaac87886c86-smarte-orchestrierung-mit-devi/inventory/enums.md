# Enums — Bestandsaufnahme

## `ScmProcessingMode`
Datei: `src/Softwareschmiede/Domain/Enums/ScmProcessingMode.cs`

| Wert | Bedeutung |
|------|-----------|
| `ClassicMonitoring = 0` | Klassische Überwachung mit Pull-/Inbox- oder GitHub-App-Beobachtungsweg, Keyword-/Kontomoduslogik |
| `SmartOrchestration = 1` | Smarte projektverankerte Orchestrierung über die GitHub-App und den smarten Consumer-Transport |

## `ProjectOrchestrationTransitionState`
Datei: `src/Softwareschmiede/Domain/Enums/ProjectOrchestrationTransitionState.cs`

| Wert | Bedeutung |
|------|-----------|
| `None = 0` | Kein Übergang aktiv |
| `Completing = 1` | „Abschluss findet statt": zugestellte/in Verarbeitung befindliche Ereignisse werden abgeschlossen; neue nicht mehr zugestellt |

## `ProjectOrchestrationEventStatus`
Datei: `src/Softwareschmiede/Domain/Enums/ProjectOrchestrationEventStatus.cs`

| Wert | Bedeutung |
|------|-----------|
| `Pending` | Durable vorgehalten, noch nicht zugestellt |
| `Delivered` | In einem Batch an die Orchestrierung zugestellt |
| `Processing` | In Verarbeitung durch die Orchestrierungs-Session |
| `Completed` | Verarbeitung abgeschlossen |

## `ProjectOrchestrationUserPromptStatus`
Datei: `src/Softwareschmiede/Domain/Enums/ProjectOrchestrationUserPromptStatus.cs`

| Wert | Bedeutung |
|------|-----------|
| `Pending` | Durable vorgehalten, noch nicht zugestellt |
| `Processing` | Zustellung läuft im sequenzierten Orchestrierungshost |
| `Completed` | Prompt-Frame am Turn-Ende quittiert |

## Plugin-Enum des normalen Aufgabenpfads (Kontext)

`PluginType.DevelopmentAutomation` (u. a. Devin-Plugin) und `TerminalProviderCapabilities` mit den Flags `RequiresPty`, `SupportsPty`, `SupportsAcp` — das Devin-Plugin deklariert alle drei (siehe logic.md, `DevinPlugin`).
