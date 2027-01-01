# Plan-Review

## Ergebnis

**Status:** Vollständig umgesetzt

## Umgesetzte Planelemente

- [x] `RemoteStatusUrlParser` leitet aus der konfigurierten Remote-Status-URL die versionierte Pull-API-Basis `/api/scm/work-orders/v1/` ab; Reverse-Proxy-Unterpfade und `ws(s)`-Eingaben bleiben korrekt erhalten (`RemoteStatusUrlParser.cs`, Zeilen 83–110).
- [x] Der dünne `ScmWorkOrderPullClient` nutzt ausschließlich die geteilten Verträge und Bearer-Relay-Token. Er bildet Pending, Claim/Renewal, Release und Completion ab und liest 409-Antworten der fachlichen Lease-Endpunkte als Vertragsantwort statt als Ausnahme (`ScmWorkOrderPullClient.cs`).
- [x] `ScmEventStore.AcceptPushedObservationAsync` nimmt einzelne generische Beobachtungen über denselben Snapshot-, Dedup-, Validierungs-, Direktiven- und Inbox-Kern wie `AcceptBatchAsync` auf, ohne Pull-Checkpoint oder Watermark zu verändern (`ScmEventStore.cs`, Zeilen 72–101 und gemeinsamer Kern ab Zeile 103).
- [x] `ScmWorkOrderEventIngestionService` bestimmt Provider-Plugin und lokale aktive Repositories über Prefix und kanonischem `owner/name`-Alias, löst die lokale Repository-Sicht auf, prüft Host und stabile Repository-Node-ID, rebasiert Viewer/Konto/Schreibrecht ohne EventKey-Änderung und nutzt bei gültigem Trigger den vorhandenen `ScmEventTaskResolver` (`ScmWorkOrderEventIngestionService.cs`, Zeilen 49–148).
- [x] Nicht lokale oder identitätswidrige Aufträge liefern `NotApplicable`; der Hintergrunddienst gibt ihre Server-Lease unmittelbar wieder frei (`ScmWorkOrderPullService.cs`, Zeilen 208–224).
- [x] `ScmWorkOrderPullService` läuft als zusätzlicher `PeriodicBackgroundService` im vorhandenen 60-Sekunden-`ScmEventOptions.PollInterval`, nur bei aktivierter SCM-Überwachung und vollständiger Remote-Status-Verbindung. Er verwendet die persistente Instanz-ID und ausschließlich flüchtige In-Memory-Claims (`ScmWorkOrderPullService.cs`, Zeilen 18–80; DI in `App.xaml.cs`, Zeilen 301 und 400–404).
- [x] Pro Zyklus werden zuerst gehaltene Aufträge nachgeführt: ohne terminalen Kernstatus wird die 180-Sekunden-Lease über denselben Claim-Endpunkt verlängert; `Verarbeitet` wird `Completed`; `Abgebrochen`, `VerarbeitungUngeklärt`, `ZustellungUngewiss`, Hard-Stop-Warten und Aufnahme-/Zuordnungsfehler werden `Failed` mit Diagnose (`ScmWorkOrderPullService.cs`, Zeilen 83–154).
- [x] Anschließend werden bis zu zehn Pending-Aufträge gelesen, einzeln atomar geclaimt und in den Kern überführt. Verlorene Claims werden ohne Fehlerbehandlung übersprungen; bereits vergebene oder nicht mehr vorhandene Aufträge erzeugen keine lokale Parallelverarbeitung (`ScmWorkOrderPullService.cs`, Zeilen 156–238).
- [x] Neu aufgenommene Ereignisse werden unmittelbar dem vorhandenen `ScmEventOrchestrator` angeboten; es entsteht keine zweite Verarbeitungswarteschlange (`ScmWorkOrderPullService.cs`, Zeilen 59–64).
- [x] Tests gemäß Plan sind vorhanden: URL-Ableitung, HTTP-Vertrag und 409-Parsing, Store-Push-Eingang/Dedup/Checkpointfreiheit, Ingestion-Rebasierung und Repository-Identität, Resolver-/Trigger-Verhalten, Multi-Instanz-/Lease-/Completion-Pfade des Hintergrunddienstes.
- [x] Dokumentation unter `docs/help/`, README, Release Notes und `changes.log` wurde auf den clientseitigen Ist-Stand aktualisiert (siehe `documentation.md`).

## Bewusste Präzisierung gegenüber der Planformulierung

Der Plan beschrieb Aufträge ohne erzeugtes Kernereignis pauschal als „bereits dedupliziert bzw. validierungsseitig nicht auslösend“ und damit `Completed`. Bei der Implementierung wurde dieser Fall fachlich getrennt:

- Eine **deterministisch triggerlose/validierungsseitig verworfene** Beobachtung ist eine erfolgreiche Filterentscheidung und wird weiterhin `Completed` gemeldet.
- Ein **auslösender** Auftrag, dessen Aufgabe nicht aufgelöst oder angelegt werden kann (`Unassigned`/`Ambiguous`), ist dagegen keine erfolgreiche Verarbeitung. Der Pull-Eingangsweg würde eine unaufgelöste Identität später erneut prüfen; ein serverseitig sofort als `Completed` gemeldeter Auftrag ginge dagegen verloren. Daher meldet die Ingestion diese Fälle als `Failed` mit providerneutraler Diagnose. Der Server entscheidet anschließend über Retry bzw. endgültigen Fehlerstatus.

Diese Präzisierung verstärkt die Anforderung „bei Fehlschlag `Failed`“ und verhindert stille Auftragsverluste, ohne eine zweite Verarbeitungspipeline einzuführen.

## Weitere implementierte Härtungen

- Die Repository-Übernahme prüft neben dem kanonischen Alias auch Host und stabile Repository-Node-ID. Dadurch kann ein wiederverwendeter `owner/name` nach Löschung/Neuanlage eines Repositorys kein fremdes Ereignis übernehmen.
- Bereits im Kern bekannte EventKeys werden vor erneuter Provider-/Referenzauflösung dedupliziert. Eine spätere Providerstörung kann einen bereits erfolgreich aufgenommenen Auftrag daher nicht nachträglich falsch als `Failed` melden.
- 404 eines serverseitig nicht mehr geführten Auftrags verwirft nur den flüchtigen Nachführzustand; andere Instanzen bzw. die Server-Retention bleiben führend.

## Offene Aufgaben

Keine. Schritt 8 (Reconciliation/Startabgleich) und Schritt 9 (Koexistenz/Modusauswahl) bleiben ausdrücklich außerhalb dieses Schritts.
