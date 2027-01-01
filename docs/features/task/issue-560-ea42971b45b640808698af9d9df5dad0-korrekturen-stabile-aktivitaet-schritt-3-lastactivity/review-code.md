# Code-Review — Schritt 3: Persistente Aktivitätserfassung

**Status: Keine Befunde**

Hinweis: Kein delegierbarer Unteragent verfügbar; der Diff wurde vom ausführenden Agenten selbst gegengeprüft (dokumentierte Abweichung). Bewertet wurden Produktivcode, Migration, DI, Aufrufreihenfolgen, Fehler-/Busy-Semantik und Testarchitektur.

## Geprüfte zentrale Änderungen

### Persistenz und Migration

- `WorkItem.LastActivityUtc` ist nullable und mit dem vorhandenen `NullableUnixMillisConverter` gemappt; ModelSnapshot und Migration stimmen typseitig (`INTEGER`, nullable) überein.
- `TryAdvanceLastActivityUtcAsync` ist ein einzelnes conditional `ExecuteUpdateAsync` mit Prädikat `NULL oder persistierter Wert < neuer Wert`. Es gibt keinen Read-Modify-Write-Zyklus und keine Abhängigkeit von prozessinternen Sperren; die konkurrierenden Integrationstests belegen das atomare Maximum über unabhängige DbContexts.
- Die Normierung über `ToUnixTimeMilliseconds` + `FromUnixTimeMilliseconds` entspricht der DbContext-Unix-ms-Konvention und verhindert Sub-Millisekunden-Rundungsdrift. Der Integrationstest mit `.AddTicks(9_999)` prüft genau diese Grenze.
- Die Migration ist additiv und nicht destruktiv. Das Backfill-SQL verwendet die physischen Legacy-Spaltennamen `LetzterCliStartUtc`/`ErstellungsDatum`; der Migrationstest fährt den vorherigen Migrationsstand gezielt an und verifiziert beide Backfill-Fälle gegen Roh-SQL.
- Der Downgrade entfernt nur die neue Spalte; der Rollback-Test belegt die additive Umkehrbarkeit.

### Zentraler Recorder

- Der produktive Recorder bestimmt `timeProvider.GetUtcNow()` erst im Aufruf nach abgeschlossener Übergabe. Er erzeugt pro Aufzeichnung einen frischen Async-Scope und damit einen frischen DbContext; als Singleton ist er dadurch für UI, Hintergrunddienste und Orchestrierung gleichermaßen sicher.
- Persistenzfehler werden protokolliert und nicht propagiert. Das ist hier kein stilles Verschlucken fachlicher Fehler, sondern die aus der Zustellsemantik zwingend abgeleitete Schutzmaßnahme: Die Übergabe ist zu diesem Zeitpunkt bereits unumkehrbar erfolgt; ein nachträglicher Fehlerpfad würde Redelivery/Doppelzustellung oder falsches `ZustellungUngewiss` erzeugen.
- Der Vertragskommentar der Schnittstelle dokumentiert diese Best-effort-Regel ausdrücklich. Die Tests prüfen zusätzlich, dass eine fehlende Aufgabe den Aufruf nicht scheitern lässt.

### Aufrufschichten und Fehlersemantik

- **Manueller ACP-Pfad:** Die Aufzeichnung liegt außerhalb des Übergabe-`catch`. Dadurch bleibt der Fehlerpfad für nicht bestätigte Übergaben rein, und ein Aktivitätsproblem kann nicht als Sendefehler erscheinen. Die Leerung des Eingabefelds wird nicht durch die Persistenz verzögert; der Test mit künstlich offenem Recorder-Gate belegt das.
- **Promptvorlage:** Aufzeichnung erst nach `await submission.Handover`; synchrone Busy-Ausnahme oder asynchroner Handover-Fehler erreichen den Recorder nicht.
- **Zeitsteuerung:** Erst erfolgreiche Handover-Bestätigung, dann Recorder, dann Datensatzlöschung/`PromptSent`/Protokoll. Dadurch bleibt die alte Wiederholungslogik bei echten Übergabefehlern erhalten, während spätere Turn-Fehler keine Redelivery mehr verursachen. Die Reihenfolge ist fachlich korrekt, weil der Recorder produktiv nicht wirft; andernfalls bestünde theoretisch eine Redelivery-Gefahr — der Schnittstellenvertrag schließt genau das aus.
- **SCM:** Der Recorder wird nur um den eigentlichen Ereignis-/Analyse-Prompt im Orchestrator aufgerufen. Adapter-interne Dateitool-Proben und Korrektur-/Retry-Steuerinteraktionen besitzen keinen Recorder-Zugriff, obwohl sie denselben technischen Sessionkanal nutzen. Die Aufzeichnung erfolgt vor dem SCM-Zustellungsflag; ein sofort danach erkannter Benutzerabbruch unterdrückt nicht die historische Tatsache der erfolgten Übergabe.
- **Orchestrierung:** Das produktive Gateway wartet ausschließlich auf `Handover`, nicht auf den Turn. Alle nicht bestätigten Wege (keine Session, synchroner Busy-Reject, asynchroner Transportfehler) geben `false` zurück und erreichen den Recorder nicht. Der MCP-Service bildet `false` weiterhin als retrybaren `INTERNAL_ERROR` ab; ein `delivered` entsteht nur nach `true`.
- **Konsolenpfad:** `WriteInputAsync` wurde nicht verändert und besitzt keinen Recorder-Zugriff; der Negativtest geht über die reale Terminalsession des Detail-ViewModels.

### DI und Rückwärtskompatibilität

- Die produktive Singleton-Registrierung in `App.xaml.cs` passt zum scope-basierten Recorder-Design.
- Neue Recorder-Parameter sind an Aufrufschichten optional bzw. zentral registriert; vorhandene isolierte Unit-Testkonstruktionen bleiben kompilier- und lauffähig. Der SCM-Orchestrator erhält den Recorder als verbindliche Abhängigkeit, weil SCM in Produktion immer über den vollständigen DI-Graph läuft.
- Die MCP-Aktivitätstests nutzen absichtlich das produktive Gateway mit kontrollierter Session und nicht das bisherige Fake-Gateway. Dadurch prüfen sie die reale Naht `MCP → Gateway → Handover → Recorder` statt eine unmögliche Recorder-Eigenschaft des Fakes.

### Testarchitektur

- `FakeWorkItemActivityRecorder` ist thread-sicher genug für parallele Aufrufe und erlaubt kontrollierte Verzögerung; er bleibt Testcode und wird nicht produktiv registriert.
- Reflexion in `TestAiExecutionServiceFactory`/Gateway-Tests dient nur dem kontrollierten Eintragen einer Session in den bestehenden Ausführungsservice. Es werden keine Produktivpfade umgangen, die für die Übergabe selbst relevant wären: Der Test geht anschließend durch `GetCliSession` und den echten Gateway-Code.
- Die Integrationstests verwenden echte SQLite-Dateien, echte Migrationen und reale Service-Scopes; sie sind kein reines In-Memory-Modell.

## Bewertete Grenzen und bewusste Entscheidungen

- Der Aktivitätszeitpunkt ist der Zeitpunkt unmittelbar nach der Handover-Bestätigung in dieser Anwendung, nicht ein externer Agenten-Zeitstempel. Das folgt der Anforderung und ist mit der lokalen `TimeProvider` testbar.
- Der Backfill kann historische reine CLI-Starts enthalten. Das ist keine Implementierungsschwäche, sondern die ausdrücklich geforderte und dokumentierte Näherung für Bestandsdaten.
- Eine Persistenzaufzeichnung kann nach bestätigter Übergabe nicht mehr atomar mit dem fachlichen Agentenzustand gekoppelt werden. Der gewählte Best-effort-Ansatz vermeidet die schlimmere Alternative der Doppelzustellung; Fehler bleiben im Log sichtbar.
- Die Sortierung der Aufgabenliste bleibt unverändert auf `LastCliStartUtc`; die Umstellung ist bewusst nicht Teil dieses Schritts.

## Befunde

Keine.
