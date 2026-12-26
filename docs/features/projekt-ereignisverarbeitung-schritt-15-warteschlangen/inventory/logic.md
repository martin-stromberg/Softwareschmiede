# Logik und Abläufe

## `ProjectOrchestrationUserPromptService`

Datei: `src/Softwareschmiede/Application/Services/ProjectOrchestrationUserPromptService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `EnqueueAsync` | public | Validiert leere/übergroße Eingaben, Modus, Projekt, Quarantäne und Sessionlage; speichert durable als `Pending`; weckt danach den Host über `NotifyUserPromptEnqueuedAsync`. |
| `ListAsync` | public | Listet alle durable Zwischenprompts eines Projekts älteste zuerst (`CreatedUtc`, `Id`), standardmäßig höchstens 100. |

Es existiert keine `Delete`- oder `Cancel`-Methode.

## `ProjectOrchestrationSessionHost`

Datei: `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `PrepareNextDeliveryAsync` | private | Prüft Pause/Regelwerk/Projektschalter; Benutzer-Zwischenprompts haben vor neuen Ereignis-Batches Vorrang. |
| `TryDeliverNextUserPromptAsync` | private | Liest ältesten `Pending`-Prompt, setzt vor dem Senden `Processing`, schreibt die Nutzerkarte idempotent, sendet turn-sequenziert und setzt nach Quittierung `Completed`; bei nicht quittiertem Versuch Rückstellung als `Pending` mit `DeliveryError`. |
| `DeliverBatchAsync` | private | Sendet einen zuvor durable gebildeten Ereignisbatch, schreibt kuratierte Ereignis-Transkriptzeilen und markiert den Batch nach Quittierung verarbeitet/abgeschlossen. |

Relevante bestehende Garantie: Die Zustellung ist turn-sequenziert; ein während eines Ereignis-Turns eingehender Prompt unterbricht den Turn nicht.

## `ProjectOrchestrationEventStore`

Datei: `src/Softwareschmiede/Application/Services/ProjectOrchestrationEventStore.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `IngestAsync` | public | Durable idempotente Aufnahme mit lokaler lückenloser Sequenz und Verarbeitungsmarke. |
| `ListAfterSequenceAsync` | public | Listet Ereignisse eines Projekts nach lokaler Sequenz, optional hinter einer Marke; filtert nicht auf Warteschlangenstatus. |
| `GetPendingBatchingSnapshotAsync` | public | Liest Anzahl und ältesten Aufnahmezeitpunkt zustellbarer Pending-Ereignisse für das Sammelfenster. |
| `CreateDeliveryBatchAsync` / `CreateDeliveryBatchWithCollectionWindowAsync` | public | Transaktionale sequenzgetreue Batchbildung mit Statusübergang `Pending` → `Delivered`. |
| `ResetUnfinishedToPendingAsync` / `ResetBatchToPendingAsync` / `MarkBatchProcessingAsync` / `CompleteBatchAsync` | public | Batch-Lifecycle und Recovery. |

## `ProjectOrchestrationEventTranscriptCurator`

Datei: `src/Softwareschmiede/Application/Services/ProjectOrchest
