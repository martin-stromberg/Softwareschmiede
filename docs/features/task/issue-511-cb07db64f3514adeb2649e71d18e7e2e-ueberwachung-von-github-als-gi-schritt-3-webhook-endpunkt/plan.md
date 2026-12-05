# Umsetzungsplan – Schritt 3: Öffentlich erreichbarer Webhook-Endpunkt mit HMAC-Signaturvalidierung

## Verbindliche Eingabe

Die Kundenanforderung ist Abschnitt `### Schritt 3: Öffentlich erreichbarer Webhook-Endpunkt mit HMAC-Signaturvalidierung` des Projektplans und wird unverändert umgesetzt. Schritt 5 wird nur als Kontext berücksichtigt, nicht implementiert.

## Umsetzungsentscheidungen

1. **Webhook-Adresse je Anbindung:** Öffentlicher `POST /api/github-apps/{connectionId:guid}/webhook`. Die serverseitige Anbindungs-GUID aus Schritt 1 wählt eindeutig das zugehörige Webhook Secret. Dadurch funktionieren mehrere Apps mit unterschiedlichen Secrets ohne heuristische Payload-Zuordnung. Die Adresse ist bewusst nicht cookie- oder relay-token-authentifiziert; Authentizität entsteht ausschließlich durch die GitHub-HMAC-Signatur.
2. **Rohe Payload lesen und prüfen:** Der Endpunkt liest den Request-Body als Bytes (Limit 32 MiB als Schutz gegen öffentliche Speicher-DoS; GitHubs dokumentiertes Payload-Limit liegt darunter), berechnet `HMACSHA256` mit UTF-8 des gespeicherten Webhook Secrets und vergleicht den erwarteten Digest zeitkonstant mit dem Hex-Wert aus `X-Hub-Signature-256` (`sha256=...`). Fehlende/malformed/falsche Signatur → `401`, keine Speicherung, keine Verarbeitungswirkung.
3. **Pflichtheader:** `X-GitHub-Delivery` und `X-GitHub-Event` sind erforderlich. Fehlen sie oder sind sie zu lang/leer → `400`, keine Speicherung. Das sind ungültige Zustellungen, keine serverseitigen Speicherfehler.
4. **Dauerhafte Entgegennahme:** Neue Tabelle `GitHubWebhookDeliveries` in der StatusServer-SQLite-Datenbank mit Id, ConnectionId, DeliveryId (eindeutig), EventType, RawPayload, PayloadSha256, ReceivedUtc. Sie ist der minimale, SCM-nahe aber noch nicht transformierte durable Eingangsbeleg. Schritt 5 kann daran nahtlos ansetzen: Aus der gültigen, deduplizierten Zustellung entsteht dort der SCM-neutrale Arbeitsauftrag; die hier gespeicherte RawPayload ist optionaler Diagnose-/Transformationsinput.
5. **Idempotenz:** Vor dem Insert wird auf die DeliveryId geprüft; zusätzlich erzwingt ein Unique-Index die Deduplizierung bei parallelen Zustellungen. SQLite-Unique-Verletzungen auf dieser Kennung werden als Duplikat behandelt. Duplikate erhalten ebenfalls zügig `202`, werden aber nicht erneut eingefügt und erzeugen keine zweite Verarbeitungswirkung.
6. **Antwortsemantik:** Erfolgreich validierte und durable gespeicherte Zustellungen → `202 Accepted` mit knapper JSON-Diagnose (`status: accepted/duplicate`, keine Payload, kein Secret). Unbekannte Anbindung → `404`; unvollständige Anbindung ohne lesbares Secret → `503`; Payload zu groß → `413`; Datenbank-/Speicherfehler → `500`, damit GitHub erneut zustellt. Keine Ausnahme-Details oder Payloads in öffentlichen Antworten.
7. **Reverse Proxy/PathBase:** Der Endpunkt wird wie alle Minimal-API-Endpunkte nach `UsePathBase` gemappt und dadurch automatisch auch unter einem konfigurierten URL-Unterpfad erreicht; ein HTTP-Test mit `PathBase` beweist das.
8. **Diagnose:** Der Server protokolliert Annahme/Duplikat/Verwerfung mit Anbindungs-Id, Delivery-Id, Event-Typ und Payload-Größe, niemals Payload oder Secret. Zusätzlich ist die Annahme über die Datenbankzeile diagnostisch nachweisbar.

## Geplante Codeänderungen

- `server/Softwareschmiede.StatusServer/Data/GitHubWebhookDelivery.cs` (neu)
- `server/Softwareschmiede.StatusServer/Data/StatusServerDbContext.cs` (DbSet und Mapping)
- neue EF-Core-Migration für `GitHubWebhookDeliveries`
- `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookSignatureValidator.cs` (neu)
- `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookIngestionService.cs` (neu)
- `server/Softwareschmiede.StatusServer/Endpoints/GitHubWebhookEndpoints.cs` (neu)
- `server/Softwareschmiede.StatusServer/Program.cs` (Service- und Endpoint-Registrierung)
- Server-Tests unter `server/Softwareschmiede.StatusServer.Tests/GitHub/`
- Dokumentation in `server/README.md`, `docs/help/status-webseite/`, `docs/RELEASE_NOTES.md`

## Geplante Tests

Konsolidierte HTTP-/Integrationstests mit echter SQLite-Migration und `WebApplicationFactory`:

1. gültige Signatur wird ohne Cookie/Relay-Token mit 202 angenommen, exakt einmal durable gespeichert und Payload-Bytes/Hash stimmen;
2. fehlende, malformed und falsche Signatur wird mit 401 verworfen und erzeugt keine Zeile;
3. Mehrfachzustellung derselben `X-GitHub-Delivery` bleibt genau eine Zeile und wird als Duplikat quittiert;
4. zwei Anbindungen mit verschiedenen Secrets: Secret A gilt nicht für Endpunkt B und umgekehrt; je Endpunkt wird das korrekte Secret verwendet;
5. fehlende Pflichtheader → 400 ohne Speicherung; unbekannte Anbindung → 404;
6. PathBase-Anfrage `/unterpfad/api/github-apps/{id}/webhook` wird korrekt geroutet;
7. erzwungener Speicherfehler am Endpunkt → 5xx und keine erfolgreiche Annahme;
8. Neustartpersistenz der angenommenen Zustellungen, damit Schritt 5 auf durable Daten aufsetzen kann.

## Offene Punkte

Keine.
