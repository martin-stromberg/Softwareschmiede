# Bestandsaufnahme — Schritt 7: Orchestrierer-Batching

Stand: 2026-12-22, Branch `projekt-ereignisverarbeitung-schritt-7-batching`. Hinweis: Diese Bestandsaufnahme wurde vom Lifecycle-Orchestrator selbst erstellt (dokumentierte Abweichung — in dieser Subagenten-Umgebung können keine weiteren Subagenten gestartet werden); unabhängige Reviews orchestriert der Hauptagent.

## Eingaben und bereits vorliegende Diagnose

- Verbindliche Anforderung: `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Schritt 7, Zeilen 228–241.
- Bereits vorliegende Projektdiagnose: `docs/projects/projekt-ereignisverarbeitung/inventory/client-pull-orchestrierung.md`, insbesondere Abschnitt 4 Zeile 84 (`NotifyEventIngestedAsync` im Pull-Service) und Abschnitt 5 zur Host-Zustellung.
- Schritt-4-Kontext (Watchdog/Host-Kontinuität): `docs/projects/projekt-ereignisverarbeitung/schritt-4-nachweis/`.
- Schritt-5-Kontext (Projektzuordnung/Worker): `docs/projects/projekt-ereignisverarbeitung/schritt-5-nachweis/`.
- Schritt-6-Kontext (Prompt-Vertrag/Boundary-Verankerung): `docs/projects/projekt-ereignisverarbeitung/schritt-6-nachweis/`.

## Detaildokumente

- [Batch-Zustellung im Orchestrierungs-Host](inventory/batching-host-zustellung.md) — codeverifizierte Ist-Analyse des Auslösers, der Batchbildung, der Zwischenprompt-Priorität und der Watchdog-Interaktion.

## Zusammenfassung der codeverifizierten Befunde

1. **Die technische Batchfähigkeit ist vollständig vorhanden.** `ProjectOrchestrationEventStore.CreateDeliveryBatchAsync` (`src/Softwareschmiede/Application/Services/ProjectOrchestrationEventStore.cs`, Zeilen 172–235) bündelt Pending-Ereignisse sequenzgetreu unter den Grenzen 32 Ereignisse/1 MiB; `OrchestrationPromptComposer.BuildBatchPrompt` (`src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs`, Zeilen 280–353) erzeugt den gemeinsamen Prompt mit Boundary- und Regelwerk-Verankerung.
2. **Die Engstelle ist der Zeitpunkt der Batchbildung.** Der Pull-Service benachrichtigt nach jedem einzelnen durable ingestierten Ereignis (`ScmSmartWorkOrderPullService.cs`, Zeilen 394–399); der Manager weckt den Host sofort (`ProjectOrchestrationSessionManager.cs`, Zeilen 296–303); der Host bildet ohne Sammelphase direkt einen Batch (`ProjectOrchestrationSessionHost.cs`, Zeilen 1032–1039).
3. **Der Normalfall ist deshalb nicht durch die Store-/Prompt-Implementierung defekt, sondern durch die Auslöseordnung.** Sobald das erste Ereignis durable pending ist, ist es für `CreateDeliveryBatchAsync` vollständig zustellbar. Das zweite Ereignis kann danach nur noch einen Folgebatch bilden.
4. **Zwischenprompts haben einen etablierten Vorrang.** `PrepareNextDeliveryAsync` prüft sie vor der Ereignis-Batchbildung (`ProjectOrchestrationSessionHost.cs`, Zeilen 930–935). Dieser Vorrang muss auch während eines Sammelfensters erhalten bleiben.
5. **Der Watchdog fehlinterpretiert ein korrekt außerhalb von Turn/Session-Etablierung wartendes Sammelfenster nicht.** Die harte Blockadeerkennung nutzt nur `CurrentTurnElapsed` und `CurrentSessionEstablishmentElapsed` (`ProjectOrchestrationSessionManager.cs`, Zeilen 900–918). Zusätzlich stößt der Watchdog pending-Rescans an; solche Weckungen müssen das Fenster nicht verlängern oder zurücksetzen.
6. **Regressionsschutz existiert bereits teilweise.** Host-Tests belegen vorhandene Batches bei vorab vorgehaltenen Ereignissen, Batchgrenzen, Turn-Sequenzierung und Zwischenprompt-FIFO; Store-/Composer-Tests belegen Dedupe/Sequenz/Budget/Boundary. AK1 verlangt zusätzlich den reproduzierenden Gegenbeweis des verfügbarkeitsgetriebenen Normalfalls.

## Betroffene Codebereiche / Querschnittsliste

- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs` — zentraler Änderungsort der Zustellvorbereitung; injizierbare Fensterdauer, unterbrechbare Bewertung und Aktivitätsanzeige.
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs` — Durchreichen der testseitig injizierbaren Fensterdauer an neu erzeugte Hosts; keine Verhaltensänderung der Benachrichtigungs-/Watchdog-Semantik.
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationEventStore.cs` — nur lesende Ergänzung eines Pending-Snapshots (ältester Aufnahmezeitpunkt/Anzahl), falls benötigt; Batch-Lifecycle selbst bleibt unverändert.
- `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationSessionHarness.cs` und `ProjectOrchestrationSessionHostTests.cs` — Injektion kurzer Testfenster und neue AK-Tests.
- `src/Softwareschmiede.App/App.xaml.cs` — voraussichtlich keine Änderung nötig, weil der produktive Manager ohne expliziten Parameter den Host-Standard nutzt.

## Bewusst nicht betroffen

- `OrchestrationPromptComposer.BuildBatchPrompt`: kein Umbau des Prompts; Boundary, Injection-Schutz und Regelwerk-vor-Daten-Platzierung bleiben unverändert.
- `SmartOrchestrationIngestionService`: Dedupe, Projektzuordnung und transportseitige Endmeldung bleiben unverändert.
- Server und Pull-Protokoll: keine Änderung.
- UI: keine neue Oberfläche, kein neuer Benutzerfluss.

## Risiken und Nebenbedingungen

- **Verzögerung einzelner Ereignisse:** Ein festes Fenster verzögert auch echte Einzelereignisse. Der Wert muss daher deutlich kleiner als der 60-s-Pull-Takt und für eine Hintergrundautomatisierung praktisch unspürbar sein.
- **Sliding-Window-Gefahr:** Dauerhaftes Nachladen darf die Zustellung nicht unbegrenzt verzögern. Das Fenster muss an der durable gespeicherten Aufnahmezeit des ältesten Pending-Ereignisses verankert sein, nicht an jedem neuen Ereignis neu starten.
- **Backlog:** Bereits alte vorgehaltene Ereignisse (Recovery, App-Neustart, Pause, Rescan) dürfen nicht zusätzlich künstlich verzögert werden.
- **Weckstürme:** Das Weck-Semaphor kann durch mehrere Ingests/Rescans mehrfach signalisieren. Das Fenster muss dabei robust neu bewerten, ohne sich zu verlängern.
- **Abbruchpfade:** Pluginwechsel, kontrollierter Abschluss und Anwendungsshutdown müssen das Warten sofort über das bestehende Abbruchtoken beenden können.
