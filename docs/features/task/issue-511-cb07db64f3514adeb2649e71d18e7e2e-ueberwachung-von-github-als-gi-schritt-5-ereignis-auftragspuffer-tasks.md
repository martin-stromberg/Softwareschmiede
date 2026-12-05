# Tasks: Transformation in das generische SCM-Ereignismodell und persistenter SCM-Arbeitsauftrags-Puffer

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Verträge | Projektverweis des StatusServers auf `Softwareschmiede.Plugin.Contracts` ergänzen | Erledigt | Build/CSProj-Verifikation |
| 2 | Datenmodell | `ScmWorkOrderStatus` mit `Pending`/`Running`/`Completed`/`Failed` anlegen | Erledigt | Build/Modelltests |
| 3 | Datenmodell | `ScmWorkOrder`-Entität mit Identitäts-, Repository-, Referenz-, Status-, Lease-, Retry- und Diagnosefeldern anlegen | Erledigt | Store-/Endpointtests |
| 4 | Datenmodell | `ScmWorkOrderInput` als SCM-neutrale Erzeugungseingabe anlegen | Erledigt | Transformer-/Endpointtests |
| 5 | Persistenz | `ScmWorkOrders`-DbSet und EF-Konfiguration inklusive Indizes ergänzen | Erledigt | Migrations-/Endpointtests |
| 6 | Persistenz | EF-Migration `ScmWorkOrders` erzeugen | Erledigt | Neustart-/Endpointtests |
| 7 | Auftragsverwaltung | `ScmWorkOrderStore` mit Auftragsfabrik, EventKey-/Dedup-Ableitung und JSON-Serialisierung implementieren | Erledigt | Endpointtests/Dedup-Tests |
| 8 | Auftragsverwaltung | Atomare `TryReserveAsync`-Operation implementieren | Erledigt | Store-/Concurrency-Tests |
| 9 | Auftragsverwaltung | `MarkCompletedAsync` und `RecordFailureAsync` mit Retry-Staffel/MaxAttempts implementieren | Erledigt | Store-Tests Retry/Failure |
| 10 | Auftragsverwaltung | `CleanupRetainedAsync` für 30-Tage-Retention implementieren | Erledigt | Store-Retention-Test |
| 11 | Hintergrund | `ScmWorkOrderRetentionBackgroundService` implementieren und registrieren | Erledigt | Server-Neustart-/Integrationstests |
| 12 | Transformation | `GitHubWebhookEventTransformer` für die drei unterstützten Ereignisse implementieren | Erledigt | Transformer-Tests |
| 13 | Transformation | Mappingauflösung über `GitHubAppInstallationStore` inkl. installationsbezogenem `ProviderInstallationKey` implementieren | Erledigt | Endpointtests Mapping/Fehler |
| 14 | Transformation | Pull-konsistente `ScmEventObservation`-Erzeugung inkl. exakter Node-Ids, Body, Revision und URLs implementieren | Erledigt | Transformer-/Endpointtests Schlüsselvergleich |
| 15 | Eingangsweg | `GitHubWebhookIngestionService.StoreAsync` um transaktionale Rohbeleg+Auftragsablage erweitern | Erledigt | HTTP/SQLite-Endpointtests |
| 16 | Eingangsweg | fachliche Deduplizierung über `DeduplicationKey` integrieren | Erledigt | HTTP/SQLite-Dedup-Tests |
| 17 | DI | Transformer und SCM-Store in `Program.cs` registrieren | Erledigt | Build/Endpointtests |
| 18 | Tests | Transformer-Tests für Issue, Issue-Kommentar, PR und unsupported Actions schreiben | Erledigt | 4 Transformer-Tests bestanden |
| 19 | Tests | HTTP/SQLite-Integrationstests für Auftragserzeugung, Dedup, Mappingfehler und Neustart schreiben | Erledigt | HTTP/SQLite-Endpointtests bestanden |
| 20 | Tests | Store-Tests für atomare Reservierung, Retry/Failure und Retention schreiben | Erledigt | 5 Store-Tests bestanden |
| 21 | Tests | Bestehende `GitHubWebhookEndpointTests` auf realistische Payloads und Seed-Mapping anpassen | Erledigt | angepasste Endpointtests bestanden |
| 22 | Tests | Architekturtest der SCM-neutralen Trennschicht ohne GitHub-Abhängigkeit schreiben | Erledigt | Architekturtest bestanden |
| 23 | Verifikation | Vollbuild, Formatprüfung und StatusServer-Testlane synchron ausführen | Erledigt | 237/237 bestanden; Build 0 Warnungen; Formatprüfung bestanden |
