# Plan-Review — Schritt 2: Serverseitige Ereignisbereitstellung

Selbstreview gegen `plan.md` (Prozessabweichung dokumentiert: keine Subagenten verfügbar, alle Reviews durch den Orchestrator selbst).

## Umsetzungsstand je Planpunkt

| Planpunkt | Status | Nachweis |
|-----------|--------|----------|
| 1. Watermark-Entität + Bereitstellungs-Watermark | ✅ | `Data/ScmConsumerKindWatermark.cs`, `Scm/ScmConsumerKindWatermarkService.cs` (DeploymentWatermarkKey, einmalig, nie überschrieben) |
| 2. Generationslogik in RelayTokenService | ✅ | `Security/RelayTokenService.cs` — `CreateAsync`/`ChangeConsumerKindAsync` rufen `EnsureGenerationAsync` im selben SaveChanges |
| 3. Bereitstellungs-Seeding beim Start | ✅ | `Program.cs` nach `InitializeAsync` |
| 4. `GitHubWebhookBackfillService` mit hartem Filter | ✅ | Scan ab effektivem Watermark, Defense-in-Depth-Zweitfilter, synthetischer Key `backfill/{deliveryId}`, Zählstatistik |
| 5. Hintergrunddienst + Trigger-Signal | ✅ | `GitHubWebhookBackfillBackgroundService` (Startlauf 60 s, 15-min-Intervall, `ScmBackfillRequestSignal`); Signal in `PostToken`/`PostTokenConsumerKind` |
| 6. Reconciliation-Härtung | ✅ | `GitHubWorkOrderReconciliationService`: Baseline-Floor `max(RepositoryLinkedUtc, BereitstellungsWatermark)` + Kandidaten-Filter je Art |
| 7. Kein stiller Classic-Rückfall | ✅ | `AdminEndpoints.PostToken`: fehlende/ungültige Art = Validierungsfehler mit Kontext-Rendering |
| 8. Nachträgliche Consumer-Art-Änderung | ✅ | GET/POST `/admin/tokens/{id}/consumer-kind` mit Pflichtbestätigung und Warnung |
| 9. Token-Listen-Aktion | ✅ | „Consumer-Art ändern" je gültigem Token |
| 10. Retention: Failed nie gelöscht | ✅ | `ScmWorkOrderStore.CleanupRetainedAsync` löscht nur `Completed` |
| 11. Ablehnungszähler-Spalten + Service | ✅ | `RejectedWebhookDeliveryCount`/`LastRejectedWebhookUtc` + `RecordWebhookRejectionAsync` |
| 12. 401-Pfad zählt best-effort | ✅ | `GitHubWebhookEndpoints` |
| 13. Admin-Ansicht `/admin/events/errors` + Navi | ✅ | `AdminPagesComposer.RenderEventErrorStates`, PageShell-Nav-Eintrag |
| 14. MCP-Paket + Registrierung | ✅ | `ModelContextProtocol.AspNetCore` 2.5.0, `AddMcpServer().WithHttpTransport(Stateless).WithTools<StatusServerUpdateTools>()`, `app.MapMcp("/mcp")` |
| 15. Bearer-Absicherung | ✅ | `UseWhen("/mcp")`-Middleware: `RelayTokenValidator`, kein Query-Token, `WWW-Authenticate: Bearer` bei 401 |
| 16. `trigger_update`-Tool | ✅ | `Update/StatusServerUpdateTools.cs` — `install`+`confirmDowntime`-Semantik, strukturiertes Ergebnis, Scope je Aufruf |

## Abweichungen/Entscheidungen

- **MCP stateless statt sessionbasiert**: entsprechend Plan; der Protokolltest verifiziert den stateless Betrieb über echte JSON-RPC-Aufrufe (Session-Header-Übernahme im Test ist für den sessionbasierten Modus harmlose Robustheit).
- **Migration einmal leer gewesen**: Der erste Scaffold-Lauf erzeugte eine leere Migration (Build lag noch nicht vor). Die leere Migration wurde verworfen und nach erfolgreichem Build neu erzeugt — Inhalt verifiziert: `CreateTable ScmConsumerKindWatermarks` + zwei additive Spalten.
- **Bestehender E2E-/Admin-Test postete ohne `consumerKind`**: Bewusste Verhaltensänderung (kein stiller Default) — Tests wurden auf die ausdrückliche Wahl umgestellt und um die Ablehnungsfälle erweitert.

## Ergebnis

Der Plan ist vollständig umgesetzt; keine offenen Planungsreste. Testmatrix T1–T9 abgedeckt (siehe `test-results.md`).
