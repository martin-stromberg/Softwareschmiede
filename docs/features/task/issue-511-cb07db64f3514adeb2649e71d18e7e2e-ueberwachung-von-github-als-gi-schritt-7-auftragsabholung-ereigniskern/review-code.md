# Code-Review

## Ergebnis

**Status:** Keine offenen Befunde

## Geprüfte Dateien

- `src/Softwareschmiede/Application/Services/ScmWorkOrderPullClient.cs`
- `src/Softwareschmiede/Application/Services/ScmWorkOrderEventIngestionService.cs`
- `src/Softwareschmiede/Application/Services/ScmWorkOrderPullService.cs`
- `src/Softwareschmiede/Application/Services/ScmEventStore.cs`
- `src/Softwareschmiede/Application/Services/RemoteStatusUrlParser.cs`
- `src/Softwareschmiede.App/App.xaml.cs`
- `src/Softwareschmiede.Tests/Application/Services/ScmWorkOrderPullClientTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/ScmWorkOrderEventIngestionServiceTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/ScmWorkOrderPullServiceTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/ScmEventStoreTests.cs`
- `src/Softwareschmiede.Tests/Application/Services/RemoteStatusUrlParserTests.cs`
- `src/Softwareschmiede.Tests/Helpers/ScmTestServices.cs`

## Prüfschwerpunkte und Ergebnisnotizen

- **Keine Provider-Payload im Client:** Der Eingangstyp ist ausschließlich `ScmWorkOrderDto.Event` als `ScmEventObservation`. Es gibt keine GitHub-spezifischen Typen, Header oder Aktionsnamen im Verarbeitungspfad; die serverseitigen Herkunftsfelder werden nur transportiert und nicht fachlich ausgewertet.
- **Atomare Multi-Instanz-Zuständigkeit:** Die fachliche Reservierungsentscheidung liegt ausschließlich im serverseitigen atomaren Claim. Der Client wertet das Ergebnis erst danach aus; ein verlorener Claim erzeugt weder Aufgabe noch Kernereignis. Erneute Lease-Vergabe an andere Instanzen wird über 409/Owner-Ergebnisse erkannt und entfernt den flüchtigen Zustand.
- **Kein persistenter Shadow-Claim:** `_tracked` ist bewusst flüchtig. Bei App-Absturz bleibt keine lokale Verpflichtung zurück, die veraltet wäre; die Server-Lease läuft aus und macht den Auftrag wieder abholbar. Dadurch bleibt der Server die einzige instanzübergreifende Transportwahrheit.
- **Ereigniskern bleibt einzige Verarbeitungspipeline:** `AcceptPushedObservationAsync` führt in `AcceptBatchCoreAsync` dieselbe Snapshot-/Hash-/EventKey-Dedup, Trigger-Validierung, Verzögerungsdirektive, Outbox-Vorbereitung und persistente `ScmIncomingEvent`-Aufnahme aus. Lediglich Checkpoint-/Watermark-Schreiben ist parametrisiert abgeschaltet, weil ein einzelner Serverauftrag keine vollständig gelesene Quelle ist.
- **Checkpoint-Sicherheit:** Der gemeinsame Kern aktualisiert Checkpoint-Felder nur noch im Pull-Fall (`updateCheckpoint: true`). Der Push-Fall erzeugt damit weder einen falschen Watermark noch eine Quellen-Diagnose. Bestehende Pull-Aufrufe behalten ihr altes Verhalten.
- **Repository-Zuständigkeit ist ausreichend streng:** Die erste Alias-Prüfung vermeidet unnötige Remote-Auflösungen; die zweite Prüfung vergleicht Host, kanonischen Namen und stabile Node-ID des tatsächlich aufgelösten Repositorys mit dem Auftrag. Damit werden HTTPS/SSH/`owner/name`-Aliase korrekt zusammengeführt, aber wiederverwendete Namen nicht als dasselbe Repository akzeptiert.
- **EventKey-Invarianz:** Die lokale Rebasierung ersetzt nur nicht schlüsseltragende Felder (Viewer, Konto, Schreibrecht, Owner-Id). Der explizite EventKey-Vergleich verhindert, dass eine spätere Modelländerung unbemerkt Push- und Pull-Dedup auseinanderlaufen lässt.
- **Dedup vor erneuter Auflösung:** Bereits vorhandene Kernereignisse werden vor `GetEventRepositoryAsync`/`ReadIssueAsync` erkannt. Das ist nicht nur effizient, sondern verhindert falsche Failure-Meldungen bei späteren Providerstörungen für bereits aufgenommene Aufträge.
- **Zuordnung und Failure-Semantik:** Triggerlose Beobachtungen rufen den Resolver nicht auf und bleiben erfolgreiche Filterung. Auslösende Beobachtungen nutzen denselben `ScmEventTaskResolver` wie der Pull-Weg. Unassigned/Ambiguous werden nicht still als erfolgreich gemeldet, sondern mit den bestehenden Kerndiagnosen als `Failed` zurückgemeldet; die Server-Retry-Staffel bleibt dadurch wirksam.
- **Completion-Mapping:** Nur `Verarbeitet` und die nicht auslösende Verwerfung werden `Completed`. Klärungs- und Abbruchstati sowie Hard-Stop-Warten werden mit dem vorhandenen Reason/ErrorCode als `Failed` gemeldet. Solange kein Endzustand vorliegt, wird die Lease verlängert statt voreilig abzuschließen.
- **Verlorene Ownership:** Eine abgelehnte Completion entfernt den lokalen Claim-Zustand ebenfalls, weil der Server die Lease dann bereits anderweitig vergeben oder den Auftrag abgeschlossen hat. Es wird niemals versucht, fremde Ownership gewaltsam zurückzuholen.
- **Fehlerbehandlung:** Transportfehler bleiben zyklisch und werden beim nächsten Intervall erneut versucht. 404 verwirft nicht mehr existente Aufträge lokal. Abbruchtoken werden nicht als Fachfehler verschluckt.
- **Protokollversionierung:** Eine unbekannte Pending-Protokollversion stoppt die Neuabholung; bereits gehaltene Aufträge wurden zuvor dennoch nachgeführt. Das vermeidet sowohl ungeprüfte Vertragsinterpretation als auch unnötige Lease-Verluste.
- **DI-Lebenszeiten:** Der Hintergrunddienst und der HTTP-Client sind Singletons; DbContext-, Settings-, Resolver- und Ingestion-Zugriffe laufen pro Zyklus über einen Scope. Das entspricht den bestehenden Hintergrunddiensten und vermeidet captive Dependencies.
- **Testqualität:** Der Hintergrunddienst wird gegen ein zustandsbehaftetes HTTP-Serverdouble mit owner-gebundenen Claims getestet; Ingestion und Kernaufnahme laufen dabei über die echten Services und die Testdatenbank. Dadurch wird nicht nur JSON, sondern die tatsächliche Übergabe in den Ereigniskern abgenommen.

## Während des Reviews nachgezogene Befunde

- **Repository-Identität verschärft:** Ursprünglich reichte die aufgelöste `owner/name`-Entsprechung. Die Node-ID-Prüfung wurde ergänzt, damit ein gelöschtes und unter gleichem Namen neu angelegtes Repository nicht fälschlich als zuständig gilt.
- **Dedup vor Providerauflösung vorgezogen:** Ohne diese Reihenfolge hätte eine Providerstörung bei der Wiederholung eines bereits aufgenommenen Auftrags fälschlich `Failed` erzeugt.
- **Unassigned/Ambiguous nicht als Completed:** Die erste Ableitung hätte auslösende, aber nicht zuordenbare Aufträge erfolgreich abgeschlossen. Das wurde korrigiert und mit Ingestions- sowie Hintergrunddienst-Tests abgesichert.
- **404-Nachführung begrenzt:** Ein serverseitig nicht mehr vorhandener Auftrag wird nicht endlos im flüchtigen Nachführzustand gehalten.

## Nicht als Befund gewertete Begrenzungen

- Koexistenz- und Modusentscheidungen zwischen Pull/Inbox und serverseitiger Abholung bleiben ausdrücklich Schritt 9. Die gemeinsame EventKey-Dedup ist bereits vorhanden, aber keine vollständige Betriebsmodusstrategie.
- Der HTTP-Pull verwendet das feste vorhandene 60-Sekunden-Pollintervall als sein Backoff-/Retry-Raster; er baut keine zusätzliche Dauerverbindung auf und benötigt daher keinen Reconnect-Backoff wie der SignalR-Relay.
- Die endgültige Retry-/MaxAttempts-Entscheidung liegt serverseitig. Die App meldet nur grobe Endzustände und spiegelt keine feineren internen Stati.

## Ergebnis

**Freigegeben.** Formatprüfung, vollständiger Build und die Testergebnisse sind in `test-results.md` dokumentiert.
