# Plan-Check — Schritt 4: Installationserkennung

**Status: Plan vollständig**

## Prüfung gegen die Akzeptanzkriterien des Projektplans

| Akzeptanzkriterium | Abdeckung im Plan |
|---|---|
| Für jede konfigurierte GitHub App kann ermittelt werden, auf welchen Repositories sie installiert ist | `GitHubAppInstallationApiClient` (App-JWT → `GET /app/installations`, Installations-Token → `GET /installation/repositories`) + `GitHubAppInstallationSyncService` |
| Zuordnung persistent und pro App-Installation getrennt abrufbar | EF-Core-Tabellen `GitHubAppInstallations`/`GitHubAppInstallationRepositories` mit Unique-Index (ConnectionId, InstallationId) und (InstallationRowId, RepositoryId); Abfragen über `GitHubAppInstallationStore` |
| `installation`/`installation_repositories`-Webhooks aktualisieren zeitnah | `GitHubInstallationWebhookProcessor`, best-effort nach durable Entgegennahme im bestehenden Endpunkt (Schritt 3) |
| Periodischer Abgleich korrigiert verpasste/veraltete Zuordnungen | `GitHubAppInstallationSyncBackgroundService` mit `ReconcileAsync`-Vollabgleich, konfigurierbar |
| Überlappende Repositories mehrerer Installationen getrennt/eindeutig | Zuordnung hängt an der Installationszeile; Test `OverlappingRepositoriesStaySeparatePerInstallationAndApp` |
| Für nachgelagerte Verarbeitung abrufbar | `GetInstallationsAsync`, `GetAllInstallationsAsync`, `FindMappingsByRepositoryIdAsync`, `FindMappingsByFullNameAsync` |

## Prüfung des Testbedarfs

- Persistenzlogik: Store-Unit-Tests (Roundtrip, Überlappung, Reconcile, leerer Bestand) — vorhanden.
- Reaktiver Weg: Processor-Unit-Tests (created/deleted/added/removed/defekt) + HTTP-Integrationstests über den echten signaturvalidierten Endpunkt — vorhanden.
- Korrektiv: Sync-Service-Tests mit hermetisch gefälschter GitHub-API inkl. Token-Bezug und Fehlerpfad — vorhanden.
- Wiederverwendbarkeit für Schritt 8: Abgleichskern eigenständig (`GitHubAppInstallationSyncService`), nicht an den Hintergrunddienst gekoppelt — gegeben.
- Keine UI-Änderung: E2E/UI-Tests nicht erforderlich.

## Hinweise

- Nutzerentscheidung Schritt 1 (keine explizite Installations-ID in der Anbindung) ist respektiert: Die Zuordnung entsteht ausschließlich hier über (ConnectionId, InstallationId).
- Schritt 5 (Ereignis-Transformation) ist bewusst nicht Teil des Plans; die Abfrageschnittstellen bereiten ihn vor.
