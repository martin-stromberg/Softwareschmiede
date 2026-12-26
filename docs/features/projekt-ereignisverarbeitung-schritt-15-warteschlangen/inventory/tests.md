# Tests

## Bestehende Testklassen

### `UserPromptEnqueueTests`

Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/UserPromptEnqueueTests.cs`

Prüft Größen- und Ablehnungsregeln der durable Zwischenprompt-Aufnahme mit echter SQLite-Testdatenbank. Keine Löschtests vorhanden.

### `ProjectOrchestrationSessionHostTests`

Datei: `src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationSessionHostTests.cs`

Prüft u. a. turn-sequenzierte Zwischenprompt-Zustellung, erneute Vorhaltung mit Fehler, FIFO und durable quittierte Zustellung über das Orchestrierungs-Harness.

### `ProjectOrchestrationEventStoreTests`

Datei: `src/Softwareschmiede.Tests/Application/Services/ProjectOrchestrationEventStoreTests.cs`

Prüft Ingest, Dedupe, Sequenz, Batchgrenzen, Batch-Lifecycle und Recovery. Keine UI-spezifische Listenabfrage vorhanden.

### `ProjectOrchestrationEventTranscriptCuratorTests`

Datei: `src/Softwareschmiede.Tests/Application/Services/ProjectOrchestrationEventTranscriptCuratorTests.cs`

Prüft die kuratierte Anzeigezeile inklusive fehlender/beschädigter Felder und das Nichtdurchscheinen verbotener Rohdaten.

### `ProjectOrchestrationChatViewModelTests`

Datei: `src/Softwareschmiede.Tests/App/ViewModels/ProjectOrchestrationChatViewModelTests.cs`

Prüft durable Chatdarstellung, FIFO-Aufnahme, Erhalt des Eingabetexts bei Fehlern und ehrliches Verfügbarkeitsmodell ohne Live-Interaktion.

### `End2EndTest.ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E`

Datei: `src/Softwareschmiede.Tests/E2E/E2E_ProjectOrchestration.cs`

Eine bereits konsolidierte reale FlaUI-App-Instanz deckt Sichtbarkeit, Projektchat, Zwischenprompt, Größenvalidierung, Pause, Batchzustellung und Audit ab. Sie nutzt Screenshots als Abnahmeartefakte und ist der natürliche Ort für die erweiterte Warteschlangen-Sichtprüfung ohne zusätzliche App-Instanz.

## Hilfsmethoden

- `OrchestrationSessionHarness` stellt echte SQLite-DB, Manager, Plugin-Stubs und Event-/Prompt-Hilfen bereit.
- `AppendPendingEventAsync` seedet realistische normalisierte Ereignisdaten für die E2E-Abnahme.
- `WaitForListTextAsync`/`ReadListText` lesen zusammengesetzte sichtbare Listeneinträge in FlaUI.
