# Abnahmeprüfung – Entwicklungsschritt 8

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

Keine Abweichungen festgestellt.

## Hinweise

### Prüfnachweise

- `dotnet build Softwareschmiede.slnx` — erfolgreich, 0 Warnungen, 0 Fehler (synchron, diese Prüfung).
- `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` — **256/256 bestanden, 0 Fehler** (synchron, diese Prüfung), deckt sich exakt mit dem in `test-results.md` behaupteten Stand.
- src/-Lane (3186 bestanden / 3 übersprungen) nicht erneut gefahren, aber stichprobenartig plausibilisiert: Die behaupteten Tests existieren und sind im Diff enthalten — `ScmWorkOrderPullServiceTests.RunOnceAsync_ShouldDrainAllPendingBatches_InSingleStartupReconciliation` (Zeile 174), `RunOnceAsync_AfterRestart_ShouldReclaimExpiredLease_WithoutDuplicateCoreEvent` (Zeile 200), `PeriodicBackgroundServiceTests.ExecuteAsync_ShouldRunImmediatelyAtStartup_ThenAfterPollingInterval` (Zeile 29).
- Serverseitig neu: `GitHubWorkOrderReconciliationServiceTests` mit vier aussagekräftigen Tests, darunter `ApiFailureKeepsCheckpointAndRetryRecoversMissedActivity` und `EditedApiBodyDoesNotDuplicateAlreadyDeliveredCreationEvent`.

### Urteil zur EventVersionKey-Semantik (kritischster fachlicher Punkt)

**Keine falschen Dedup-Positive, keine unterdrückten Revisionen.** Begründung:

1. `EventVersionKey = ProviderInstallationKey/ContentKey/Revision` (`ScmWorkOrderStore.cs:58-65`). Der `ContentKey` enthält die `RemoteNodeId` des jeweiligen Inhaltsobjekts (`ScmEvents.cs`) — zwei verschiedene fachliche Inhalte können daher niemals denselben Schlüssel erzeugen, gleiche Revision hin oder her.
2. In dieser Pipeline unterstützt der `GitHubWebhookEventTransformer` ausschließlich Erstellungsereignisse (`issues.opened`, `pull_request.opened`, `issue_comment.created`); `edited`-Aktionen sind auf beiden Wegen (Webhook wie API) `Unsupported`. `LastEditedAt` wird im Transformer stets mit `null` belegt, sodass `Revision == CreatedAt` gilt — der Schlüssel identifiziert damit exakt das Erstellungsereignis. Es existiert in dieser Pipeline gar kein Szenario, in dem der Kern eine „neue Revision" desselben Inhalts als eigenen Auftrag sehen müsste; folglich kann der EventVersionKey auch keine legitime Revision wegdeduplizieren. Die Konstruktion ist zudem vorwärtskompatibel: Würden Edit-Ereignisse künftig unterstützt und `LastEditedAt` befüllt, ändert sich die Revision und damit der Schlüssel.
3. Der echte Problemfall (Webhook mit Originaltext eingegangen, danach Text editiert, API-Abgleich liefert editierten Text mit unverändertem `created_at`) wird korrekt als *dasselbe* Erstellungsereignis dedupliziert — der Test `EditedApiBodyDoesNotDuplicateAlreadyDeliveredCreationEvent` beweist, dass der Auftrag des Original-Webhooks (`delivery-original`) die einzige Verarbeitungseinheit bleibt.
4. Rückrichtung ebenfalls abgedeckt: Kommt die API-Beobachtung zuerst und die GitHub-Wiederzustellung des Original-Webhooks danach, greift im Webhook-Pfad (`GitHubWebhookIngestionService.cs:164-168`) der eindeutige Index auf `EventVersionKey` als authoritative Grenze (die Vorprüfung über `ExistsByDeduplicationKeyAsync` allein würde wegen abweichendem Body-Hash nicht anschlagen — der Unique-Index fängt es, diff-erweitert um den EventVersionKey-Index).
5. Installationsbezug korrekt: Der Schlüssel enthält `github-app/{connectionId}/installation/{installationId}`, sodass überlappende Installationen derselben App weiterhin je Instanz eigene Aufträge erzeugen (Anforderung „Meldungsverteilung pro App-Instanz").

### Ausfallszenarien durchgespielt

- **(a) Server aus, GitHub verwirft die Delivery:** Primärweg intakt — die 5xx-/Nicht-Quittierungs-Semantik aus Schritt 3 ist unverändert (`test-results.md` bestätigt Inspektion); GitHub stellt erneut zu, Delivery- und Auftragsdeduplizierung machen die Wiederholung idempotent. Zusätzlich fängt der API-Abgleich den Ausfallzeitraum für alle bereits zugeordneten Repositories über den alten Checkpoint ab. Erfüllt.
- **(b) Webhook wegen unzugeordnetem Repository verworfen:** `ListTargetsAsync` (`GitHubReconciliationCheckpointStore.cs:31-63`) liest die *aktuell* zugeordneten Repositories; der erste Scan startet am Zuordnungszeitpunkt minus 5-Minuten-Überlappung, und die Redelivery löst nach dem Installationsabgleich ebenfalls nachträglich auf. Erfüllt — mit einer bewusst dokumentierten Grenze (s. u.).
- **(c) App war aus:** `PeriodicBackgroundService` läuft sofort beim Start (Test beweist es), `PullNewOrdersAsync` leert den Server-Puffer vollständig batchweise (`ScmWorkOrderPullService.cs:159-170`). Erfüllt.

### Checkpoint-Logik

- `scanStartedUtc` wird *vor* dem Scan bestimmt und erst bei null Kandidatenfehlern persistiert (`GitHubWorkOrderReconciliationService.cs:122-131`) — Aktivität während des Scans fällt in den nächsten Zyklus, keine Lücken.
- Fehler (API oder einzelne Kandidaten) lassen den Checkpoint unverändert; der nächste Zyklus wiederholt denselben Bereich, Dedup verhindert Doppelungen. Fehler eines Repositories isolieren dieses (andere werden fortgeschrieben).
- Keine Endlosschleife im engeren Sinn: Die Wiederholung erfolgt im 6-Stunden-Rhythmus des Installationsabgleichs, nicht in einer engen Schleife. Bewusste Trade-off-Beobachtung: Ein dauerhaft vergifteter Kandidat verhindert die Checkpoint-Fortschreibung unbegrenzt, wodurch das Scanfenster (und damit das API-Volumen je Lauf) mit der Zeit wächst — fachlich korrekt (nichts geht verloren), aber ein potenzieller Langzeit-Kostenpunkt.

### Batch-Leerung im Pull-Service

- Terminierung garantiert: Die Schleife endet bei leerer Seite **oder** bei fehlendem Fortschritt (`return pending.Orders.Count != 0 && madeProgress`, `ScmWorkOrderPullService.cs:257`). Fremde Repositories werden released und zählen nicht als Fortschritt — eine Seite ausschließlich fremder Aufträge beendet die Schleife; gemischte Seiten terminieren, sobald der lokale Rückstand abgearbeitet ist.
- Keine Übernahme fremder Repositories: `NotApplicable` → sofortiges `ReleaseAsync` bzw. Lease-Ablauf, keine Aufnahme in den Kern.

### Weitere verifizierte Punkte

- **Gleiche Pipeline:** `GitHubReconciliationApiClient` baut webhook-äquivalente Payloads (`action`, `repository`, `installation`, `issue`/`pull_request`/`comment`) und läuft durch denselben `GitHubWebhookEventTransformer` — kein zweites Fachmodell. PRs werden aus der Issues-API anhand des `pull_request`-Markers herausgefiltert und ausschließlich über den Pulls-Endpunkt abgebildet (`GitHubReconciliationApiClient.cs:99-104`).
- **Backfill-Migration korrekt:** `substr("EventKey", 1, length("EventKey") - 65)` streift exakt „/" + 64-stelligen SHA256-Hex-Hash und präfixiert mit `ProviderInstallationKey || '/'` — deckt sich mit dem Laufzeitformat in `CreateEventVersionKey`. Unique-Index wird erst nach dem Backfill angelegt. Randnotiz: Zeilen mit `length(EventKey) <= 65` behielten den leeren Standardwert; zwei solcher (faktisch korrupten) Zeilen würden die Migration am Unique-Index scheitern lassen — praktisch irrelevant, der Vollständigkeit halber vermerkt.
- **Scope sauber:** Keine Modusauswahl/Ablösung des Inbox-Abrufs in Produktivcode oder Diff enthalten (Schritt 9 nicht vorweggenommen); die wenigen „Modusauswahl"-Treffer beschränken sich auf die Schritt-8-Planungsdokumente.
- **Dokumentation des Reconciliation-Wegs vorhanden:** `docs/help/status-webseite/ablauf-technisch.md` beschreibt den zweigleisigen Weg (Redelivery primär, API-Korrektiv ergänzend) inklusive Checkpoint-Semantik.
- **Bewusst dokumentierte Grenze (kein Verstoß, aber benannt):** Der erste Scan beginnt am serverseitigen Erkennungszeitpunkt der Zuordnung (`ActivityBeforeRepositoryLinkIsNotRecreated` fixiert das als gewolltes Verhalten). Aktivität in einem *während des Serverausfalls neu installierten* Repository, die vor der ersten Zuordnung liegt und deren GitHub-Wiederzustellung erschöpft ist, wird nicht nachgeholt. Das ist in `review.md` explizit als verbindlich gewählte Korrektivrolle dokumentiert und steht nicht im Widerspruch zu den Akzeptanzkriterien, die den simulierten Serverausfall bei bestehenden Zuordnungen adressieren.
- **Kein Self-Hosting-Risiko eingegangen:** Kein `Softwareschmiede.App.exe`-Prozess wurde beendet; Build und Tests liefen synchron im Vordergrund.
