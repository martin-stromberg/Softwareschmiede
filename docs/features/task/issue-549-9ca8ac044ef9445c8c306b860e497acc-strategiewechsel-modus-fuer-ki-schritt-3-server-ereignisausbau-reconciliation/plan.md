# Umsetzungsplan – Schritt 3

## Akzeptanzszenarien und Vorgehen

1. **Vertrag und Persistenz erweitern**
   - Shared contracts um `ScmWorkOrderConsumerKind`, `ServerSequence` und Consumer-Felder in Pull-/Claim-/Release-/Completion-Vertrag erweitern (additiv, am Ende, alte JSON-Clients kompatibel).
   - `ScmWorkOrder` um `ConsumerKind`, `EventStreamKey`, `ServerSequence` erweitern; neue Tabelle `ScmWorkOrderEventStreams`.
   - `RelayToken` um `ConsumerKind` erweitern. EF-Migration per `dotnet ef` erzeugen, Backfill bestehender klassischer Tokens und bestehender Work-Order-Sequenzen zerstörungsfrei prüfen.

2. **Sequenzvergabe und Pull-Ausspielung**
   - Atomare SQLite-Sequenzvergabe je logischem Stream in `ScmWorkOrderStore` implementieren.
   - Webhook-Ingestion und Reconciliation verwenden dieselbe Vergabe innerhalb der jeweiligen Transaktion.
   - Pull-DTOs liefern Sequenz/Consumer-Art und schreiben die Sequenz auch in das eingebettete normalisierte Ereignis.
   - Tests: strikte Monotonie/Eindeutigkeit, Neustartfestigkeit über neuen DbContext derselben Datei-Datenbank, Unabhängigkeit von `CreatedUtc`/Dedup.

3. **Consumer-/Token-Trennung**
   - Token-Service/Validator liefern die Token-Consumer-Art; Admin-HTML erlaubt die Auswahl und zeigt sie an.
   - Pull-Endpunkte validieren Deklaration und Token-Art; fehlende Deklaration = klassisch, unbekannte Werte und Token-Mismatch HTTP 400.
   - Store-Abfragen und Owner-Operationen werden consumerbezogen; fremde Aufträge erscheinen als nicht vorhanden.
   - Auftragserzeugung je aktiver Consumer-Token-Art (Fallback klassisch bei keinem Token); Dedup/EventVersionKey für smarte Aufträge consumer-namespacen, klassisch unverändert.
   - App-Pull-Client deklariert `Classic` ausdrücklich; alte App ohne Deklaration wird serverseitig getestet.
   - Tests: disjunkte Pending-Mengen, Cross-Claim/Release/Completion unmöglich, fail-closed bei fehlender/alter Deklaration, Mischstand alte App.

4. **Reconciliation ausbauen**
   - API-Client um Issues-/PR-Zustandsereignisse über die jeweilige Issue-Timeline `/issues/{number}/timeline`, PR-Review-Kommentare, PR-Reviews, Dependabot-Alerts und Workflow-Runs erweitern.
   - Payloads webhook-äquivalent rekonstruieren und durch denselben Transformer laufen lassen; Zeitfelder von Zustandsereignissen auf Ereigniszeit normieren.
   - Pagination vollständig bzw. dokumentiert begrenzt abbrechen; Rate-Limits als Scanfehler ohne Checkpoint-Fortschritt behandeln.
   - Tests je Ressourcenart inklusive spät geschlossenem Alert und spät fehlgeschlagenem Workflow-Run, Dedup gegen bereits verarbeitete Webhook-Aufträge, Pagination und Rate-Limit.
   - Ressourcenartsemantik in der Doku verbindlich beschreiben.

5. **Qualität und Dokumentation**
   - Keine neuen Pakete; Lizenzprüfung dokumentiert „keine neuen Abhängigkeiten“.
   - StatusServer-Testlane, stabile App-Testlane (`Category!=OsInterface`) und IntegrationTests vollständig foreground mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ausführen; vorher vollständiger Build.
   - `dotnet format Softwareschmiede.slnx --verify-no-changes` sauber.
   - Hilfe/Server-README/Changes/Release-Notes aktualisieren.

## Offene Punkte

Keine.

## Scope-Ausschlüsse

Keine.
