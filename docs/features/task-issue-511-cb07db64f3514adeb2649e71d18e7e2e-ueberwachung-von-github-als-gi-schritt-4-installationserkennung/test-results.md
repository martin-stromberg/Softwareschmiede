# Testergebnisse — Schritt 4: Installationserkennung

**Status: Keine Fehler**

## Ausgeführte Tests

- Befehl: `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` (synchron, nach vollständigem `dotnet build Softwareschmiede.slnx` — 0 Warnungen, 0 Fehler)
- Ergebnis: **224 erfolgreich, 0 fehlgeschlagen, 0 übersprungen** (gesamt 224, Dauer ~6 s)
- `dotnet format Softwareschmiede.slnx --verify-no-changes`: fehlerfrei

## Darin enthaltene neue Tests dieses Schritts (13)

- `GitHubAppInstallationStoreTests` (4): Roundtrip/Upsert/Entfernen, Überlappung über Installationen und Apps hinweg getrennt, vollständiger Reconcile inkl. Idempotenz, leerer API-Bestand räumt nur eigene Anbindung ab
- `GitHubInstallationWebhookProcessorTests` (3): created/deleted-Lebenslauf, added/removed inkl. verpasstem created-Webhook, defekte/unbekannte Payloads wirkungslos
- `GitHubAppInstallationSyncServiceTests` (3): Korrektur veralteter Bestände über hermetische API inkl. Token-Bezug, API-Fehler ohne Bestandsänderung, `SyncAllAsync` inkl. Überspringen unvollständiger Anbindungen
- `GitHubInstallationWebhookEndpointTests` (3): reaktiver End-to-End-Lebenslauf über den echten signierten HTTP-Endpunkt, Abrufbarkeit für nachgelagerte Schritte inkl. Server-Neustart, defekter Installations-Webhook → 202 ohne Zuordnungswirkung

## Reale End-to-End-Abnahme

- Happy Path real durchgespielt über den HTTP-Endpunkt (`GitHubInstallationWebhookEndpointTests.InstallationWebhooksUpdateMappingEndToEnd`): signierte `installation`/`installation_repositories`-Zustellungen vom Auslöser bis zur persistenten Wirkung, inklusive Ausgangszustand ohne Installation und Löschpfad — bestanden.
- Persistenz-/Wiederaufnahmeweg: `MappingIsQueryableForDownstreamProcessingAndSurvivesRestart` spielt den Server-Neustart mit zwei getrennten Host-Instanzen auf derselben Datenbank real durch — bestanden.
- Der echte GitHub-API-Abgleich gegen api.github.com ist in dieser Umgebung nicht durchführbar (keine reale GitHub App/Installation verfügbar); er ist stattdessen über die hermetisch gefälschte API auf HTTP-Ebene (gleiche Endpunkte, Auth-Header, Paginierungs- und Token-Fluss) nachgewiesen — dokumentierter Ersatz, kein „Nicht durchführbar"-Restrisiko für die Serverlogik; die verbleibende Annahme (GitHub-Antwortformat) ist defensiv programmiert und wi
