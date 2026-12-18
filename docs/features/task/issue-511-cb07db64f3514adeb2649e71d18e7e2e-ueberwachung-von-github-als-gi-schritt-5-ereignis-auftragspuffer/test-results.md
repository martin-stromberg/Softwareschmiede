# Test-Ergebnisse

## Ergebnis

**Status:** Keine Fehler

## Fehlgeschlagene Tests

Keine.

## E2E-Abdeckung

| Szenario | Test / Testklasse | Ergebnis |
|----------|-------------------|----------|
| Happy Path: valider signierter `issues.opened`-POST erzeugt genau einen `Pending`-Auftrag mit deserialisierbarer generischer Beobachtung und unabhängig geprüftem Pull-konsistentem `EventKey` | `GitHubWebhookWorkOrderEndpointTests.IssueOpenedWebhookCreatesPendingWorkOrderWithPullCompatibleEventKey` | Bestanden |
| `issue_comment.created` auf Pull Request erzeugt `PullRequest` + `IssueComment`; `pull_request.opened` erzeugt `PullRequest` + `Description`; neue Delivery desselben fachlichen Inhalts erzeugt keinen zweiten Auftrag | `GitHubWebhookWorkOrderEndpointTests.PullRequestCommentAndPullRequestOpenedCreateCorrectOrdersAndBusinessDeduplicate` | Bestanden |
| Nicht unterstützte Aktion wird nach durable Rohablage ohne Auftrag quittiert; fehlende Installation↔Repository-Zuordnung erzeugt weder Rohbeleg noch Auftrag und liefert 500 | `GitHubWebhookWorkOrderEndpointTests.UnsupportedActionsAreStoredRawOnlyAndMissingMappingFailsBeforeDurableAcceptance` | Bestanden |
| Auftrag und Rohbeleg überstehen einen Server-Neustart auf derselben SQLite-Datenbank ohne je verbundene Softwareschmiede-Instanz | `GitHubWebhookEndpointTests.Webhook_AcceptedDeliveriesSurviveServerRestart` | Bestanden |
| Gleiche fachliche Inhaltsidentität über zwei Anbindungen bleibt wegen `ProviderInstallationKey` getrennt | `GitHubWebhookEndpointTests.Webhook_UsesCorrectSecretForEachConfiguredAppConnection` | Bestanden |
| Reservierung ist owner-gebunden, erneuerbar, nach Lease-Ablauf übernehmbar und bei acht parallelen Bewerbern genau einmal erfolgreich | `ScmWorkOrderStoreTests.TryReserveIsOwnerBoundRenewableAndExpiring`, `ScmWorkOrderStoreTests.ConcurrentReservationsHaveExactlyOneWinner` | Bestanden |
| Retry-Staffel 30 s/2 min/10 min/30 min plus begrenztem Jitter, permanente Failure nach acht Versuchen und Diagnosekürzung | `ScmWorkOrderStoreTests.RecordFailureRetriesWithScheduleThenPermanentlyFailsWithDiagnosis` | Bestanden |
| Endstatus-Aufträge werden erst nach 30 Tagen entfernt; offene Aufträge bleiben unberührt | `ScmWorkOrderStoreTests.CleanupRetainedRemovesOnlyTerminalOrdersOlderThanThirtyDays` | Bestanden |
| SCM-neutrale zentrale Auftragsverwaltung enthält keine GitHub-Abhängigkeit | `ScmWorkOrderArchitectureTests.CentralScmWorkOrderManagementHasNoGitHubDependency` | Bestanden |

## Reale End-to-End-Abnahme

Die primäre Abnahme erfolgte als realer HTTP-/SQLite-E2E-Test über `WebApplicationFactory<Program>`: Der externe Auslöser wurde als signierter HTTP-POST mit `X-GitHub-Delivery`, `X-GitHub-Event` und korrekter `X-Hub-Signature-256` an den real gemappten Endpunkt gesendet; der Server schrieb in eine reale SQLite-Datei. Die Wirkung wurde anschließend über einen neuen EF-Core-Kontext bzw. im Neustarttest über eine zweite Serverinstanz auf derselben Datenbankdatei gelesen. Das ist der tatsächliche öffentliche Auslöser mit realer Persistenz und ohne Mock der Transformation oder Datenbank.

| Szenario | Durchgeführt über | Ergebnis |
|----------|-------------------|----------|
| Signierter `issues.opened`-POST → 202 → eine `ScmWorkOrders`-Zeile `Pending` mit vollständigem `ScmEventObservation`-JSON und erwartetem `EventKey` | `HttpClient` gegen `WebApplicationFactory`, reale SQLite-Datei | Bestanden |
| Signierte `issue_comment.created`- und `pull_request.opened`-POSTs → korrekte Referenz-/ContentKinds; zweite Delivery desselben Inhalts → zusätzlicher Rohbeleg, aber kein zweiter Auftrag | `HttpClient` gegen `WebApplicationFactory`, reale SQLite-Datei | Bestanden |
| Signierter POST nach Annahme, Serverinstanz beenden, zweite Serverinstanz mit derselben SQLite-Datei starten → Rohbeleg und Auftrag weiterhin vollständig lesbar | zwei reale `WebApplicationFactory`-Serverinstanzen mit gemeinsamem Datenbankpfad | Bestanden |
| Unterstützter POST ohne Mapping → HTTP 500, weder Rohbeleg noch Auftrag; spätere GitHub-Neuzustellung bleibt möglich | `HttpClient` gegen `WebApplicationFactory`, reale SQLite-Datei | Bestanden |

## Sichtprüfung der Abnahme-Screenshots

**Status:** Nicht erforderlich

Begründung: Der Schritt enthält keine UI-Änderungen und keine UI-Szenarien; es wurden keine Screenshots erzeugt.

## Zusammenfassung

- Gesamtlösung Build (`dotnet build Softwareschmiede.slnx --configuration Debug`): 0 Fehler, 0 Warnungen
- Formatprüfung: `dotnet format Softwareschmiede.slnx --verify-no-changes` — bestanden ohne Abweichung
- StatusServer-Test-Suite: Gesamt 237
- Bestanden: 237
- Fehlgeschlagen: 0
- Übersprungen: 0
- Davon neue Testmethoden für diesen Schritt: 13 (4 Transformer-, 3 neue HTTP-WorkOrder-, 5 Store-, 1 Architekturtest); zusätzlich wurden bestehende Webhook-Endpunkttests um Auftrags-/Persistenz-/Instanz Assertions erweitert
- Ausführung: `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj --configuration Debug --collect:"XPlat Code Coverage" --logger "console;verbosity=normal"`
- Coverage-Datei: `server/Softwareschmiede.StatusServer.Tests/TestResults/ed9f143a-97f6-463b-b49d-49504b2c4258/coverage.cobertura.xml`

## Testabdeckung

**Abdeckung:** 94,71 % Zeilenabdeckung und 75,3 % Branch-Abdeckung im Paket `Softwareschmiede.StatusServer` (Cobertura). Die niedrigen Gesamtwerte der zusätzlich instrumentierten App-/Vertragsassemblies sind hier nicht maßgeblich, weil dieser Lauf gezielt die StatusServer-Suite ausführt.

| Datei / Bereich | Abdeckung / Einordnung |
|-----------------|------------------------|
| `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrder.cs` | 100 % Zeilen |
| `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderInput.cs` | 100 % Zeilen |
| `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs` | Methoden überwiegend 95–100 % Zeilen; Reservierung/Failure/Retention direkt getestet |
| `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderRetentionBackgroundService.cs` | öffentliche Ausführung abgedeckt; Fehler-/Abbruchzweige der zyklischen Schleife nur teilweise |
| `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookEventTransformer.cs` | Haupttransformationsweg 96 % Zeilen im Async-Zustand; Hilfs-/Fehlerzweige teilweise |
| `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookIngestionService.cs` | zentraler StoreAsync-Pfad ca. 71 % Zeilen mit 71 % Branch; einschließlich Dedup, Mappingfehler, unsupported Events und Neustartpfad |
| `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookTransformationResult.cs` | 100 % Zeilen |

## Fehlende Tests

Keine Datei des Schritts mit 0 % Zeilenabdeckung und keine neue produktive Quelldatei ohne korrespondierende fachliche Tests gefunden. Nicht vollständig abgedeckt sind vor allem seltene Infrastruktur-Rennen (gleichzeitige Unique-Index-Verlierer bei Delivery/Auftrag) sowie Fehlerzweige des periodischen Retention-Hintergrunddienstes; die fachlich verbindlichen Pfade sind durch Unit- und HTTP-/SQLite-E2E-Tests nachgewiesen.
