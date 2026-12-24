# Review – Schritt 8

## Reviewumfang

Geprüft wurden die serverseitige Reconciliation (`GitHubWorkOrderReconciliationService`, `GitHubReconciliationApiClient`, `GitHubReconciliationCheckpointStore`), die Persistenz/Migrationen, die Auftrags-Deduplizierung, die Integration in den Installationsabgleich sowie der clientseitige Start-/Periodik-Pull. Schwerpunkte: Korrektheit der Wiederholungssemantik, Doppelverarbeitung, Fehlerisolation, Geheimnis- und Tokenbehandlung, Paginierung, Zeit-/Checkpoint-Logik und Rückwärtskompatibilität bestehender Datenbanken.

## Befunde und Auflösung

1. **Doppeltes Einstellen bei nachträglich bearbeitetem Text** — behoben. Der body-sensitive `DeduplicationKey` allein hätte eine API-Beobachtung desselben Erstellungsereignisses nach Textbearbeitung als neuen Auftrag akzeptiert. `ScmWorkOrder` erhielt deshalb den eindeutigen body-unabhängigen `EventVersionKey`; `TryAddPendingIfAbsentAsync` prüft beide Grenzen und behandelt Unique-Verletzungen bei gleichzeitigen Läufen als erfolgreiche Idempotenz. Die Migration füllt den Schlüssel für bestehende Aufträge aus `ProviderInstallationKey` und `EventKey` nach.
2. **Pull Requests in der Issues-API** — geprüft/behoben im Implementierungsstand. Die Issues-API listet Pull Requests ebenfalls; sie werden im Reconciliation-Client anhand des `pull_request`-Markers verworfen und ausschließlich über den Pulls-Endpunkt als `pull_request.opened` abgebildet. Dadurch entsteht keine Doppelabbildung als Issue und Pull Request.
3. **Checkpoint erst nach vollständigem Scan** — korrekt umgesetzt. `scanStartedUtc` wird vor dem API-Lauf bestimmt, aber erst bei null Kandidatenfehlern persistiert. API-, Transformations- oder Speicherfehler lassen denselben Zeitbereich im nächsten Zyklus erneut prüfen.
4. **Client-Puffer nur zehn Aufträge je Minute** — behoben. Der Pull-Dienst wiederholt die Pending-Abfrage innerhalb desselben Start-/Periodiklaufs, bis keine Seite oder kein Fortschritt mehr vorliegt. Erfolgreiche Claims sind durch ihre Lease nicht erneut sichtbar; Seiten mit ausschließlich fremden Repositories terminieren die Schleife.
5. **Primärweg nicht verwässert** — bestätigt. Der API-Weg erzeugt webhook-äquivalente Payloads und ruft denselben `GitHubWebhookEventTransformer`; es wurde keine zweite Fachpipeline eingeführt. Die 5xx-/GitHub-Redelivery-Semantik bleibt unverändert und ist dokumentiert.
6. **Geheimnisse** — keine neuen Klartextpersistenzen. Der Reconciliation-Client bezieht Installations-Token über den vorhandenen `GitHubAppAuthService`; Tokens werden nur als Bearer-Header verwendet und nicht in Aufträge, Checkpoints oder Logs geschrieben.

## Verbleibende bewusste Grenzen

- Der API-Weg sieht nur den aktuellen Remote-Text. Bei vorheriger Lieferung und späterer Bearbeitung verhindert der `EventVersionKey` die Doppelverarbeitung; bei vollständig verpasstem Originaltext kann die API keine historische Textversion rekonstruieren. Das ist die verbindlich gewählte ergänzende Korrektivrolle; die originalgetreue GitHub-Wiederzustellung bleibt primär.
- Der erste Scan beginnt am serverseitigen Erkennungszeitpunkt der Repository-Zuordnung. Ältere Historie wird bewusst nicht vollständig abgerufen.
- Ein produktiver End-to-End-Lauf gegen die echte GitHub-API war ohne Kunden-App-Installation nicht Teil der Sandbox-Nachweise; die HTTP-API- und Transformationstests verwenden einen kontrollierten Fake-Handler mit realistischen paginierten Antworten.

**Reviewergebnis:** keine offenen blockierenden Befunde.
