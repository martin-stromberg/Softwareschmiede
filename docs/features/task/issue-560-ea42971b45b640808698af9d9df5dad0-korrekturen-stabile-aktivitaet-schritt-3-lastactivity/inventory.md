# Bestandsaufnahme — Schritt 3: Persistente Aktivitätserfassung

## Zusammenfassung
Der aus Schritt 2 bzw. dem Staging-Merge stammende Übergabevertrag ist bereits in allen relevanten technischen Prompt-Pfaden vorhanden. Zeitsteuerung, SCM und Orchestrierung verwenden bereits `Handover` statt Turn-Ende als Zustellgrenze. Der persistente Fachwert, die EF-Migration/Backfill-Logik, die zentrale monotone Aktivitätsaufzeichnung und deren Verdrahtung in den fachlichen Aufrufschichten fehlen noch.

## Detaildokumente
- [Persistenz und Übergabevertrag](inventory/persistenz-und-uebergabe.md)
- [Prompt-Aufrufschichten](inventory/aufrufschichten.md)

## Bestehende Tests
- `AcpSessionViewModelTests` decken sofortige Leerung, fehlgeschlagene Übergabe und Busy-Verhalten des manuellen ACP-Pfads ab.
- `PromptScheduleDispatchServiceTests` decken bereits Übergabe/Turn-Trennung und spätere Turn-Fehler der Zeitsteuerung ab.
- SCM-Adapter- und Dispatch-Tests existieren für Kanalproben, Bereitschaft und Zustellstatus.
- `OrchestrationMcpToolServiceTests` nutzt ein austauschbares `IOrchestrationExecutionGateway`.
- Integrationstests besitzen mit `MigrationTestSql` und gezieltem `MigrateAsync(<Migration>)` ein erprobtes Upgrade-Muster.

## Fehlende Nachweise
- Migration und Backfill für `LastActivityUtc`.
- Atomare Maximum-Aktualisierung bei konkurrierenden/verspäteten Schreibern.
- Positive und negative Aktivitätsaufzeichnung je fachlicher Aufrufschicht, inklusive Busy-Negativtests.
- Expliziter Nachweis, dass `WriteInputAsync`, Proben, Antworten/Heartbeats und Prozessende keine Aktivität auslösen.
