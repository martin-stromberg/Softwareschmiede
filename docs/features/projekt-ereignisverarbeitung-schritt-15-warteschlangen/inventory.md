# Bestandsaufnahme: Chatartige Warteschlangen für Zwischenprompts und Ereignisse

Die Bestandsaufnahme betrachtet die durable Zwischenprompt-FIFO, den Orchestrierungs-Ereignisspeicher, die kuratierte Ereignisdarstellung sowie den Projektchat/die Projektdetailansicht auf dem Stand nach den Schritten 13 und 14.

## Zusammenfassung

- `ProjectOrchestrationUserPromptService` nimmt Zwischenprompts bereits ausschließlich durable in `ProjectOrchestrationUserPrompts` auf und besitzt mit `ListAsync` eine FIFO-geordnete Leseabfrage. Eine Löschoperation existiert nicht.
- `ProjectOrchestrationUserPrompt` besitzt bereits die Zustände `Pending`, `Processing`, `Completed` und `Failed` sowie Versuchszähler, Start-/Endzeit und geheimnisfreie Zustelldiagnose. Der Host stellt nicht quittierte Zustellungen faktisch wieder als `Pending` mit `DeliveryError` zurück; `Failed` wird im aktuellen Hostfluss nicht verwendet.
- Der sequenzierte Host wählt den ältesten `Pending`-Prompt, markiert ihn vor dem Senden als `Processing` und setzt ihn erst nach quittiertem Turn-Ende auf `Completed`. Dadurch ist eine Pending-only-Löschung ohne Schemaänderung möglich; der Wettlauf ist über die atomische Statusbedingung ehrlich unterscheidbar.
- `ProjectOrchestrationEvent` und `ProjectOrchestrationEventStore` führen lokale Sequenz, Status (`Pending`, `Delivered`, `Processing`, `Completed`), Batch-ID und Payloads. Es existiert bereits `ListAfterSequenceAsync`, aber keine spezialisierte UI-Abfrage, die nur den aktuell sichtbaren Warteschlangenbestand (`Pending`/aktueller Batch) liefert.
- `ProjectOrchestrationEventTranscriptCurator.Curate` ist die seit Schritt 13 vorhandene kuratierte geheimnisfreie Ereigniszeile und darf für die Warteschlange wiederverwendet werden.
- `ProjectOrchestrationInsight` enthält bereits `IsTurnInProgress`; `ProjectDetailViewModel` nutzt ihn für die grobe Arbeitsanzeige des Projektchats. Das ist direkt relevant für die Schritt-9-Beobachtung unsichtbarer Turn-Stalls.
- Der Projektchat aus Schritt 14 rendert die durable Transkriptquelle über `AcpSessionControl`; die Eingabe liegt innerhalb dieses Controls. Darunter existiert bereits ein typisierter Zwischenprompt-Verlauf, aber noch nicht als kombinierter chatartiger Warteschlangenbereich oberhalb des Eingabefelds, ohne Ereignisse und ohne Löschfunktion.
- Die Projektdetailansicht verwendet DynamicResource-Brushes und das Stitch-Containersystem. `AcpSessionControl` liefert die Aufgaben-Chat-Referenz für einfache, links symbolisierte bzw. kompakte Einträge.

## Details

- [Datenmodell und Zustände](inventory/models.md)
- [Logik und Abläufe](inventory/logic.md)
- [UI und Lokalisierung](inventory/ui.md)
- [Tests](inventory/tests.md)
