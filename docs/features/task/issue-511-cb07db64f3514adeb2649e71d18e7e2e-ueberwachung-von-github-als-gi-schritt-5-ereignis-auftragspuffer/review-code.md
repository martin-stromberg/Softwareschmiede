# Code-Review

## Ergebnis

**Status:** Keine offenen Befunde

## Befunde

Keine offenen Befunde.

Während der eigenen Codeprüfung wurden zwei Punkte vor Abschluss der Iteration unmittelbar korrigiert und anschließend durch Build/Tests verifiziert:

- die Maximallänge von `DeduplicationKey` wurde von 700 auf 800 erhöht, damit selbst die theoretische Kombination aus maximal 200 Zeichen `ProviderInstallationKey`, Trennzeichen und maximal 500 Zeichen `EventKey` schemaverträglich bleibt;
- die atomaren SQL-Operationen übergeben die Auftrags-GUID jetzt als typisierten `Guid`-Parameter statt als manuell formatierte Zeichenfolge, sodass die SQLite-Guid-Speicherung nicht von einer handkodierten Groß-/Kleinschreibung abhängt.

## Geprüfte Dateien

Basisbranch: `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi`. Geprüft wurden die produktiven und testseitigen Änderungen des Schritts:

- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStatus.cs`
- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrder.cs`
- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderInput.cs`
- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs`
- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderRetentionBackgroundService.cs`
- `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookEventTransformer.cs`
- `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookTransformationResult.cs`
- `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookIngestionService.cs`
- `server/Softwareschmiede.StatusServer/Data/StatusServerDbContext.cs`
- `server/Softwareschmiede.StatusServer/Migrations/20261205120735_ScmWorkOrders.cs`
- `server/Softwareschmiede.StatusServer/Migrations/20261205120735_ScmWorkOrders.Designer.cs`
- `server/Softwareschmiede.StatusServer/Migrations/StatusServerDbContextModelSnapshot.cs`
- `server/Softwareschmiede.StatusServer/Program.cs`
- `server/Softwareschmiede.StatusServer/Softwareschmiede.StatusServer.csproj`
- `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubWebhookEventTransformerTests.cs`
- `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubWebhookWorkOrderEndpointTests.cs`
- `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubWebhookEndpointTests.cs`
- `server/Softwareschmiede.StatusServer.Tests/ScmWorkOrderStoreTests.cs`
- `server/Softwareschmiede.StatusServer.Tests/ScmWorkOrderArchitectureTests.cs`
- `server/Softwareschmiede.StatusServer.Tests/TestSupport/MutableTimeProvider.cs`

## Prüfschwerpunkte und Ergebnisnotizen

- Die Trennschicht ist sauber: `Softwareschmiede.StatusServer.Scm` enthält keine GitHub-Typen oder Provider-Namen; GitHub-Wissen liegt in `GitHubWebhookEventTransformer` und dem Eingangsservice. Der Architekturtest sichert das ab.
- Der Server lädt keine GitHub-Ressourcen nach. Die Transformation nutzt ausschließlich Payload und bereits persistierte Installation↔Repository-Zuordnung, wie verbindlich gefordert.
- `ContentKey`/`EventKey` werden nicht neu erfunden, sondern aus einer echten `ScmEventObservation` des bestehenden Vertragsmodells abgeleitet. Die Tests berechnen die Schlüssel unabhängig nach den Pull-Regeln.
- Die Annahme ist atomar: Rohbeleg und Auftrag werden in derselben EF-Transaktion geschrieben; Transformations-/Mappingfehler erfolgen vor der durable Annahme und führen damit nachvollziehbar zu 5xx/Neuzustellung.
- Idempotenz besitzt zwei getrennte authoritative Grenzen: den eindeutigen Delivery-Index für exakt dieselbe GitHub-Zustellung und den eindeutigen installationsbezogenen `DeduplicationKey` für dieselbe fachliche Inhaltsversion.
- Die Reservierung ist als einzelnes SQL-UPDATE formuliert und vermeidet Read-modify-write-Rennen; der Concurrent-Test mit acht parallelen Bewerbern bestätigt genau einen Gewinner.
- Retry-Staffel, Jitter-Grenzen, permanente Failure nach MaxAttempts und Diagnosekürzung sind direkt an der persistenten Datenbankwirkung getestet.
- Diagnosen und Logs enthalten keine Secrets; der Webhook-Endpunkt protokolliert weiterhin keine Payload-Inhalte.
- Die Viewer-/CanWrite-Platzhalter sind bewusst konservativ und dokumentiert. Sie sind nicht Teil von `ContentKey`/`EventKey` und stellen keine Berechtigungsentscheidung dar.
- `dotnet format Softwareschmiede.slnx --verify-no-changes` meldete keine Abweichung.

## Nicht als Befund gewertete Begrenzungen

- `Host` ist wie in der bisherigen StatusServer-GitHub-Anbindung auf `github.com` festgelegt; GitHub-Enterprise-Server war kein Scope dieses Schritts.
- Die Abhol- und Statusrückmelde-Endpunkte fehlen absichtlich; sie sind verbindlich Schritt 6. Die vorhandenen Store-Operationen sind nur die vorbereitete atomare Kernsemantik.
