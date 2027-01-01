# Ereigniskern und Pull-Integration – Detailbestand

## Bestehender Aufnahmeweg

`ScmEventStore.AcceptBatchAsync` schreibt Content-Snapshots, `ScmIncomingEvent`-Datensätze und den Quellen-Checkpoint in einer Transaktion. Die fachliche Aufnahme selbst ist bereits generisch: Dedup über `EventKey`/`ContentKey`, Trigger-Validierung, Verzögerungsdirektiven und Outbox-Empfangskommentare. Der Checkpoint-Anteil ist dagegen pullspezifisch und darf durch servergepufferte Push-Ereignisse nicht verändert werden, weil sonst der bestehende Watermark-Poll verfälscht würde.

## Bestehende Verarbeitung nach der Aufnahme

`ScmEventOrchestrator.DispatchDueEventsAsync` wählt fällige persistente Ereignisse, nutzt instanzübergreifende Aufgabenleases, bereitet Zustellungen vor, korreliert CLI-Antworten und führt terminale Stati (`Verarbeitet`, `Abgebrochen`, `VerarbeitungUngeklärt`, `ZustellungUngewiss`). Diese Pipeline bleibt unverändert die einzige Verarbeitungsmaschine.

## Transport und Lease

Der Server liefert Aufträge über `GET /api/scm/work-orders/v1/pending`; `POST /{orderId}/claims` ist zugleich Claim und Lease-Verlängerung; `completion` meldet `Completed` oder `Failed`; `claims/release` gibt eine unpassend gewonnene Reservierung frei. Der Client muss 409-Antworten als normalen Multi-Instanz-Verliererfall behandeln.

## Lokale Zuständigkeit

Die Pull-API ist nicht instanzspezifisch geroutet. Eine Softwareschmiede kann daher einen Auftrag für ein Repository gewinnen, das lokal gar nicht registriert ist. Dieser Fall ist kein Verarbeitungsfehler der Instanz: Die Reservierung wird freigegeben. Nur bei lokalem Repository wird die Beobachtung in den Ereigniskern aufgenommen.

## Viewer-Rebasierung

Die App muss die lokale Repository-Sicht über `IScmEventSource.GetEventRepositoryAsync` auflösen und in die Referenz der Beobachtung übernehmen. Dadurch bleibt die servererzeugte provider-/host-/repository-/versionsbasierte `EventKey`-Identität erhalten, während Viewer- und Kontofelder der bestehenden Validierung dem lokalen Benutzer-/Separatkonto entsprechen.
