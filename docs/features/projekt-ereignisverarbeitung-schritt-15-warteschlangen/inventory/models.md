# Datenmodell und Zustände

## `ProjectOrchestrationUserPrompt`

Datei: `src/Softwareschmiede/Domain/Entities/ProjectOrchestrationUserPrompt.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `Guid` | Eindeutige Prompt-Aufnahme; wird bereits als `userprompt:{id}`-Korrelation für idempotente Nutzerkarten verwendet. |
| `ProjectId` | `Guid` | Zugehöriges Projekt. |
| `PromptText` | `string` | Vollständiger, niemals trunkierter Eingabetext. |
| `CreatedUtc` | `DateTimeOffset` | FIFO-Ordnungskriterium. |
| `Status` | `ProjectOrchestrationUserPromptStatus` | `Pending`, `Processing`, `Completed`, `Failed`. |
| `AttemptCount` | `int` | Anzahl begonnener Zustellversuche; Grundlage für Wiederzustellungskennzeichnung. |
| `StartedUtc` | `DateTimeOffset?` | Beginn des aktuellen/letzten Versuchs. |
| `CompletedUtc` | `DateTimeOffset?` | Ende des letzten Versuchs. |
| `DeliveryError` | `string?` | Letzte geheimnisfreie Zustelldiagnose. |
| `SessionId` | `string?` | Host-Session des letzten Versuchs. |

## `ProjectOrchestrationUserPromptStatus`

Datei: `src/Softwareschmiede/Domain/Enums/ProjectOrchestrationUserPromptStatus.cs`

| Wert | Bedeutung |
|------|-----------|
| `Pending` | Durable vorgehalten und noch nicht zugestellt. |
| `Processing` | Zustellung läuft im sequenzierten Host. |
| `Completed` | Prompt-Frame wurde am Turn-Ende quittiert. |
| `Failed` | Endgültig fehlerhaft (im aktuellen Hostfluss nicht verwendet; nicht quittierte Versuche werden stattdessen als `Pending` mit Fehler erneut vorgehalten). |

## `ProjectOrchestrationEvent`

Datei: `src/Softwareschmiede/Domain/Entities/ProjectOrchestrationEvent.cs`

Relevante Eigenschaften: `Id`, `ProjectId`, `LocalSequence`, `EventKey`, `EventType`, `Kind`, `NormalizedPayload`, `RawPayload`, `OccurredUtc`, `IngestedUtc`, `Status`, `BatchId`, `DeliveredUtc`, `CompletedUtc`, `ProcessingError`. `NormalizedPayload` und `RawPayload` dürfen nicht direkt in der UI erscheinen.

## `ProjectOrchestrationEventStatus`

Datei: `src/Softwareschmiede/Domain/Enums/ProjectOrchestrationEventStatus.cs`

| Wert | Bedeutung |
|------|-----------|
| `Pending` | Durable vorgehalten, noch nicht zugestellt. |
| `Delivered` | In einem Batch zugestellt (transportseitiger Zwischenzustand). |
| `Processing` | In Verarbeitung durch die Orchestrierungs-Session. |
| `Completed` | Verarbeitung abgeschlossen. |
