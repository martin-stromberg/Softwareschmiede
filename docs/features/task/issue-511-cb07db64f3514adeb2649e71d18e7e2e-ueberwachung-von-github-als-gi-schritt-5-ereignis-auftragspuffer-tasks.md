# Tasks: Transformation in das generische SCM-Ereignismodell und persistenter SCM-Arbeitsauftrags-Puffer

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Verträge | Projektverweis des StatusServers auf `Softwareschmiede.Plugin.Contracts` ergänzen | Offen | — |
| 2 | Datenmodell | `ScmWorkOrderStatus` mit `Pending`/`Running`/`Completed`/`Failed` anlegen | Offen | — |
| 3 | Datenmodell | `ScmWorkOrder`-Entität mit Identitäts-, Repository-, Referenz-, Status-, Lease-, Retry- und Diagnosefeldern anlegen | Offen | — |
| 4 | Datenmodell | `ScmWorkOrderInput` als SCM-neutrale Erzeugungseingabe anlegen | Offen | — |
| 5 | Persistenz | `ScmWorkOrders`-DbSet und EF-Konfiguration inklusive Indizes ergänzen | Offen | — |
| 6 | Persistenz | EF-Migration `ScmWorkOrders` erzeugen | Offen | — |
| 7 | Auftragsverwaltung | `ScmWorkOrderStore` mit Auftragsfabrik, EventKey-/Dedup-Ableitung und JSON-Serialisierung implementieren | Offen | — |
| 8 | Auftragsverwaltung | Atomare `TryReserveAsync`-Operation implementieren | Offen | — |
| 9 | Auftragsverwaltung | `MarkCompletedAsync` und `RecordFailureAsync` mit Retry-Staffel/MaxAttempts implementieren | Offen | — |
| 10 | Auftragsverwaltung | `CleanupRetainedAsync` für 30-Tage-Retention implementieren | Offen | — |
| 11 | Hintergrund | `ScmWorkOrderRetentionBackgroundService` implementieren und registrieren | Offen | — |
| 12 | Transformation | `GitHubWebhookEventTransformer` für die drei unterstützten Ereignisse implementieren | Offen | — |
| 13 | Transformation | Mappingauflösung über `GitHubAppInstallationStore` inkl. installationsbezogenem `ProviderInstallationKey` implementieren | Offen | — |
| 14 | Transformation | Pull-konsistente `ScmEventObservation`-Erzeugung inkl. exakter Node-Ids, Body, Revision und URLs implementieren | Offen | — |
| 15 | Eingangsweg | `GitHubWebhookIngestionService.StoreAsync` um transaktionale Rohbeleg+Auftragsablage erweitern | Offen | — |
| 16 | Eingangsweg | fachliche Deduplizierung über `DeduplicationKey` integrieren | Offen | — |
| 17 | DI | Transformer und SCM-Store in `Program.cs` registrieren | Offen | — |
| 18 | Tests | Transformer-Tests für Issue, Issue-Kommentar, PR und unsupported Actions schreiben | Offen | — |
| 19 | Tests | HTTP/SQLite-Integrationstests für Auftragserzeugung, Dedup, Mappingfehler und Neustart schreiben | Offen | — |
| 20 | Tests | Store-Tests für atomare Reservierung, Retry/Failure und Retention schreiben | Offen | — |
| 21 | Tests | Bestehende `GitHubWebhookEndpointTests` auf realistische Payloads und Seed-Mapping anpassen | Offen | — |
| 22 | Tests | Architekturtest der SCM-neutralen Trennschicht ohne GitHub-Abhängigkeit schreiben | Offen | — |
| 23 | Verifikation | Vollbuild, Formatprüfung und StatusServer-Testlane synchron ausführen | Offen | — |
