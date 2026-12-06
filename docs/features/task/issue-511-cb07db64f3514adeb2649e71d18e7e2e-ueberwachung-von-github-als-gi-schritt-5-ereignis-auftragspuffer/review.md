# Plan-Review

## Ergebnis

**Status:** Vollständig umgesetzt

## Umgesetzte Planelemente

- [x] Projektverweis des StatusServers auf `Softwareschmiede.Plugin.Contracts` — vorhanden in `server/Softwareschmiede.StatusServer/Softwareschmiede.StatusServer.csproj`
- [x] SCM-neutrales Statusmodell `Pending`/`Running`/`Completed`/`Failed` — `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStatus.cs`
- [x] persistentes SCM-neutrales Auftragsmodell mit Identitäts-, Repository-, Referenz-, Lease-, Retry- und Diagnosefeldern — `ScmWorkOrder.cs`
- [x] SCM-neutrale Auftragseingabe — `ScmWorkOrderInput.cs`
- [x] DbSet, EF-Konfiguration, Unix-ms-Konverter, eindeutiger `DeduplicationKey` sowie Indizes für Installation, Status/Fälligkeit, Lease und Endzeitpunkte — `server/Softwareschmiede.StatusServer/Data/StatusServerDbContext.cs`
- [x] EF-Migration `ScmWorkOrders` inklusive aktualisiertem ModelSnapshot — `server/Softwareschmiede.StatusServer/Migrations/20261205120735_ScmWorkOrders*`
- [x] SCM-neutraler Store mit Auftragsfabrik, generischer JSON-Serialisierung, `EventKey`/Deduplizierung, atomarem `TryReserveAsync`, `MarkCompletedAsync`, `RecordFailureAsync` mit 30 s/2 min/10 min/30 min + Jitter, MaxAttempts=8 und 30-Tage-Retention — `ScmWorkOrderStore.cs`
- [x] periodischer Retention-Hintergrunddienst — `ScmWorkOrderRetentionBackgroundService.cs`, registriert in `Program.cs`
- [x] GitHub-Transformation der exakt drei freigegebenen Ereignisse ohne Nachladen von GitHub-Ressourcen — `GitHubWebhookEventTransformer.cs`
- [x] Installation↔Repository-Mappingprüfung und `ProviderInstallationKey` im Format `github-app/{connectionId:N}/installation/{installationId}` — im Transformer implementiert und getestet
- [x] Pull-konsistente `ScmEventObservation` mit Repository-Node-ID, Referenzart/nummer, ContentKind, Node-ID des Inhalts, exaktem Body, `LastEditedAt=null`, Zeitstempeln und URLs — durch unabhängig berechnete `ContentKey`/`EventKey`-Tests nachgewiesen
- [x] atomare Rohbeleg+Auftragsablage in einer EF-Transaktion sowie Fehlverhalten vor dauerhafter Annahme bei fehlendem Mapping/unvollständiger Payload — `GitHubWebhookIngestionService.cs`
- [x] Delivery-Deduplizierung und fachliche Deduplizierung über `DeduplicationKey` — implementiert und per HTTP-Test nachgewiesen
- [x] keine HTTP-Abhol- oder Rückmeldeschnittstelle — nur speicherseitige Lease-/Statusoperationen vorbereitet
- [x] keine UI- oder App-Integration — nicht vorhanden, wie geplant

## Umgesetzte Testplanelemente

- [x] Transformer-Tests für Issue, Issue-Kommentar auf Issue/PR, Pull Request, unsupported Actions und fehlendes Mapping — `GitHubWebhookEventTransformerTests`
- [x] HTTP/SQLite-Integrationstests für Auftragserzeugung, EventKey-Konsistenz, Kommentar auf PR, `pull_request.opened`, fachliche Redelivery, unsupported Actions und Mappingfehler — `GitHubWebhookWorkOrderEndpointTests`
- [x] Neustart-Persistenz des Auftrags ohne Softwareschmiede-Instanz — erweitert in `GitHubWebhookEndpointTests.Webhook_AcceptedDeliveriesSurviveServerRestart`
- [x] instanzbezogene Trennung bei gleicher fachlicher Inhaltsidentität — erweitert in `GitHubWebhookEndpointTests.Webhook_UsesCorrectSecretForEachConfiguredAppConnection`
- [x] Reservierungs-, Lease-, Concurrent-Winner-, Retry-/Failure- und Retention-Tests — `ScmWorkOrderStoreTests`
- [x] EventJson-Roundtrip der generischen Beobachtung — im HTTP-Test `IssueOpenedWebhookCreatesPendingWorkOrderWithPullCompatibleEventKey` deserialisiert und fachlich geprüft
- [x] Architekturtest der SCM-neutralen Trennschicht ohne GitHub-Abhängigkeit — `ScmWorkOrderArchitectureTests`
- [x] bestehende `GitHubWebhookEndpointTests` auf realistische Payloads und Seed-Mapping angepasst; `GitHubInstallationWebhookEndpointTests` laufen unverändert als Regression mit

## Abweichungen vom Plan ohne fachlichen Verlust

- Die geplanten Testnamen wurden teilweise zu konsolidierten, aussagekräftigen Testmethoden zusammengefasst (z. B. drei unterstützte Ereignisse über zwei statt einer HTTP-Testmethode). Die geplanten Aspekte sind vollständig abgedeckt.
- Die 30-Tage-Retention wurde wie im Plan dokumentiert für beide Transport-Endzustände (`Completed` und dauerhaft `Failed`) umgesetzt.

## Offene Aufgaben

Keine.
