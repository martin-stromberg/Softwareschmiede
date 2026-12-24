# Testergebnisse – Schritt 8

Ausführungsdatum: 2026-12-05, jeweils synchron und nach vollständigem Build.

## Gesamtnachweise

| Nachweis | Ergebnis |
|---|---|
| `dotnet build Softwareschmiede.slnx -v:minimal` | erfolgreich, 0 Warnungen, 0 Fehler |
| `dotnet format Softwareschmiede.slnx --verify-no-changes` | erfolgreich, keine Formatänderungen |
| `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` | bestanden: 3186, übersprungen: 3, Fehler: 0, Gesamt: 3189 |
| `dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` | bestanden: 256, übersprungen: 0, Fehler: 0, Gesamt: 256 |

Die drei übersprungenen Tests sind die bekannten, über `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` in dieser Sandbox sauber ausgeblendeten OS-/ConPTY-abhängigen Fälle; sie sind keine neuen Schritt-8-Befunde.

## Neue und erweiterte Tests

### Server (`GitHubWorkOrderReconciliationServiceTests`, 4 Tests)

- Erstellungsaktivität wird paginiert über `issues`, `pulls` und `issues/comments` gelesen; Pull Requests aus der Issues-API werden nicht doppelt als Issue behandelt.
- Fehlende Aufträge entstehen über denselben Transformer als installationsbezogene `ScmWorkOrder`; der Checkpoint wird nach einem vollständigen Scan fortgeschrieben.
- Ein wiederholter Scan erzeugt keine Duplikate; derselbe Erstellungsgegenstand mit nachträglich bearbeitetem Body wird über den `EventVersionKey` unterdrückt.
- API-/Kandidatenfehler setzen den Checkpoint nicht fort; andere Repositories bleiben isoliert verarbeitbar.

### Client

- `PeriodicBackgroundServiceTests.ExecuteAsync_ShouldRunImmediatelyAtStartup_ThenAfterPollingInterval` beweist, dass der erste Lauf vor dem ersten Intervall-Delay erfolgt.
- `ScmWorkOrderPullServiceTests.RunOnceAsync_AfterRestart_ShouldReclaimExpiredLease_WithoutDuplicateCoreEvent` beweist die Lease-Übernahme nach Restart sowie die EventKey-Deduplizierung ohne zweites Kernereignis.
- `ScmWorkOrderPullServiceTests.RunOnceAsync_ShouldDrainAllPendingBatches_InSingleStartupReconciliation` beweist mit zwölf gepufferten Aufträgen die vollständige batchweise Übernahme in einem Startabgleich (jeder Auftrag genau ein Claim; mehrere Pending-Seiten bis zur Leerseite).

## Manuell/inspektiv abgesichert

- Migrationen auf neue Datenbanken laufen in den StatusServer-Integrationstests vollständig durch.
- Die EventVersionKey-Migration enthält eine Backfill-SQL für bestehende Aufträge und legt den Unique-Index erst nach der Normalisierung an.
- Der primäre GitHub-Redelivery-Weg wurde gegen die bestehende Webhook-Ingestion-Semantik geprüft: 5xx vor durable Verarbeitung, keine Änderung an der Quittierung.
