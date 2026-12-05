# Umsetzungsplan – Abholung der Arbeitsaufträge und Integration in den Ereigniskern

## Zielumfang

1. `RemoteStatusUrlParser` um die Ableitung der versionierten Work-Order-API-Basis `/api/scm/work-orders/v1/` aus der konfigurierten Remote-Status-URL erweitern.
2. Einen dünnen `ScmWorkOrderPullClient` in der App einführen. Er nutzt ausschließlich die geteilten Verträge, Bearer-Relay-Token und behandelt 409-Antworten von Claim/Release/Completion als vertragsgemäße Konkurrenz-/Owner-Ergebnisse statt als Transportfehler.
3. `ScmEventStore` um einen expliziten Push-Eingang für einzelne generische Beobachtungen erweitern. Dieser Eingang verwendet dieselbe Snapshot-, Dedup-, Validierungs-, Direktiven- und Inbox-Logik wie `AcceptBatchAsync`, verändert aber keinen Pull-Checkpoint/Watermark.
4. Einen scoped `ScmWorkOrderEventIngestionService` einführen:
   - Provider-Plugin und lokale aktive Repositories über Prefix und kanonischem `owner/name`-Alias bestimmen;
   - bei lokalem Repository die Repository-Sicht über `IScmEventSource.GetEventRepositoryAsync` auflösen und die Beobachtung darauf rebasieren, ohne `EventKey`-relevante Felder zu verändern;
   - bei nicht lokalem Repository `NotApplicable` liefern, damit der Hintergrunddienst die Server-Lease freigibt;
   - bei gültigem Trigger die kanonische `ScmEventTaskResolver`-Auflösung/Anlage nutzen;
   - die Beobachtung über den neuen Store-Push-Eingang aufnehmen und die lokale `ScmIncomingEvent`-Id liefern, falls ein Ereignis entstanden ist.
5. Einen zusätzlichen `ScmWorkOrderPullService` als `PeriodicBackgroundService` im bisherigen 60-Sekunden-Intervall registrieren. Er läuft nur bei aktivierter SCM-Überwachung und vollständiger Remote-Status-Verbindung, nutzt die persistente Instanz-ID und hält ausschließlich flüchtige Claim-Zustände im Speicher. Bei App-Absturz verfällt die Server-Lease automatisch; keine persistente Shadow-Pipeline entsteht.
6. Pro Zyklus zuerst gehaltene Aufträge nachführen: Lease verlängern, bei terminalem Kernstatus `Verarbeitet` `Completed` melden, bei `Abgebrochen`/`VerarbeitungUngeklärt`/`ZustellungUngewiss` sowie Ingestionsfehlern `Failed` mit Diagnose melden. Aufträge ohne erzeugtes Kernereignis (bereits deduplizierte bzw. validierungsseitig nicht auslösende Beobachtung) gelten als erfolgreich in den Kern überführt und werden `Completed` gemeldet. 409/verlorene Owner-Ergebnisse entfernen den flüchtigen Zustand ohne weitere Aktion.
7. Anschließend Pending-Aufträge abrufen, einzeln atomar claimen und verarbeiten. Nicht lokale Aufträge werden über Release sofort wieder freigegeben. Bereits vergebene Aufträge werden ohne Fehlerbehandlung übersprungen.
8. Tests:
   - URL-Ableitung und HTTP-Vertrag inklusive Pfade, Bearer-Token und 409-Vertragsparsing;
   - Store-Push-Eingang erzeugt dasselbe Kernereignis wie ein Pull-Batch, dedupliziert und schreibt keinen Checkpoint;
   - Ingestion rebasiert Viewerdaten, nutzt den Resolver und nimmt ein gültiges generisches Ereignis auf;
   - nicht triggernde Beobachtungen erzeugen kein Ereignis, aber auch keinen Parallelweg;
   - nicht lokale Repositories werden als `NotApplicable` erkannt;
   - Hintergrunddienst/Multi-Instanz-Logik behandelt verlorene Claims, Completion und Failure nachvollziehbar (soweit ohne Server-E2E isoliert testbar).
9. Dokumentation der technischen Status-Webseiten-/SCM-Integration sowie README/Release Notes aktualisieren. Keine UI-Dokumentation und keine acceptance-Datei.

## Offene Punkte

Keine. Nutzervorbehaltene spätere Themen bleiben ausdrücklich Schritt 8 (Reconciliation/Startabgleich) und Schritt 9 (Koexistenz/Modusauswahl) und werden hier nicht implementiert.

## Explizit ausgenommen

- Keine parallele Verarbeitungspipeline und keine GitHub-spezifischen Payloads in der App.
- Keine Modusumschaltung und keine Ablösung/Deaktivierung des Inbox-Abrufs.
- Keine serverseitige Reconciliation oder neue Server-API.
- Keine Spiegelung feiner app-interner Zustände; nur die grobe Endabbildung `Completed`/`Failed`.
