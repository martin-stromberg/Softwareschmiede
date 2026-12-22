# Testergebnisse — Schritt 4: Verarbeitungskontinuität des Orchestrierungs-Hosts

## Vollständige stabile Lane (verbindlicher Nachweis)

Befehl (synchron, mit vollem Build zuvor, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`):

```
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis des finalen Laufs: **Bestanden — 3859 erfolgreich, 0 Fehler, 3 übersprungen, gesamt 3862, Dauer 6 min 28 s.**

Die 3 Übersprungenen sind die plattformbedingt nicht zutreffenden Shutdown-Kommandotests
(Linux/macOS auf Windows) — keine fachliche Auslassung.

Voller Build zuvor: `dotnet build Softwareschmiede.slnx` — **0 Fehler, 0 Warnungen**.
Format-Gate: `dotnet format Softwareschmiede.slnx --verify-no-changes` — **sauber (Exit 0)**.

## Neue Tests dieses Schritts (alle in der stabilen Lane enthalten und grün)

- `SqliteHardeningTests` (AK1, Szenario 4): busy_timeout wartet die Schreibkonkurrenz nachweislich
  ab (positiv: gehärteter Konkurrent erfolgreich nach > 1,5 s Wartezeit; Negativkontrolle:
  ungehärteter Konkurrent scheitert mit SQLITE_BUSY), `PRAGMA journal_mode` ist `wal`.
- `ProjectOrchestrationHostContinuityTests` (7 Tests):
  - `TurnTimeout_ShouldEndHangingTurn_AndRebuildSessionWithUncertaintyMarker` (AK3, der
    19-Minuten-Schaden als reproduzierter Testfall: nicht-kooperativer Turn-Hänger, kontrollierte
    Beendigung nach der injizierten Frist, Wiederzustellung mit Unsicherheitsmarker, keine
    unbegrenzte Blockade der Folgezustellungen).
  - `TurnTimeout_ShouldNotDisturb_HealthyTurnsWithinTheDeadline` (AK3-Gegenprobe).
  - `ErrorCleanupFailure_ShouldNotKillHostLoop_ControlledRestartStillHappens` (AK2,
    Catch-Block-Escape über den injizierten Cleanup-Fehler-Hook).
  - `Watchdog_ShouldProcessDurableWork_WithoutAnyExternalEvent` (AK4-Kern, Szenario 1).
  - `Watchdog_ShouldAbortTurnBlockedHost_AndReviveProcessing` (AK4-Backstop gegen
    turn-blockierte Hosts).
  - `Watchdog_ShouldEscalateSustainedFailure_AsActionableUserMessage_AndClearAfterRecovery`
    (AK5: projektnamentliche verwertbare Meldung, Löschung nach Gesundung).
  - `Watchdog_ShouldNotWakeDisabledProjects_NorEscalateThem` (Schalter-Vorrang/Regression
    Schritt 1 unter Watchdog-Bedienung).

## Angepasste Bestandstests (behaviorale Zäsur durch AK3 — dokumentiert und begründet)

Drei Pluginwechsel-Tests simulierten den „nicht nachweisbar beendbaren" Host bislang über einen
nicht-kooperativ hängenden Turn. Genau diese Blockade beseitigt AK3 produktiv (die Schleife
verlässt den Turn abbruchseitig über `WaitAsync` — der Teardown hängt nicht mehr am Turn). Der
verbleibende ehrliche Nicht-Ende-Nachweis ist ein Teardown, dessen Prozessentsorgung nicht
endet. Die Tests wurden auf den dafür vom Vorgänger bereits vorbereiteten Mechanismus
(`FakeOrchestrationAgentBackend.DisposeCompletionBarriersByProjectId`) umgestellt; die
State-Machine-Assertionen (Fehlschlag, Rollback, Quarantäne, Reaper, kein Parallel-Host) sind
unverändert und wieder grün:

- `SessionManager_PluginSwitch_SuppressedIngestWithoutHost_ResumedUnderOldSelectionAfterFailure`
- `SessionManager_PluginSwitch_RollbackResumesTerminatedOldHost`
- `SessionManager_PluginSwitch_UnresolvedHost_IsNotRehostedUntilLateProvenEnd`
  (zusätzlich kooperativ in-flight gehaltener Batch, damit die durable Rückstellung nach dem
  spät nachgewiesenen Ende echte Arbeit wieder anstößt)

Fokussierter Lauf der gesamten `ProjectOrchestrationPluginSwitchTests`: **13/13 grün (18 s).**

## Regressionen/Flakiness-Protokoll (ehrlich)

Ein Zwischenlauf der vollen Lane (mit identischem Produktivcode wie der grüne Finallauf) zeigte
zwei Einzelfehler, die sich isoliert nicht reproduzieren ließen und im Finallauf nicht erneut
auftraten:

- `DevinControlledCompletionTests...DrainsInflight...` (60-s-Warte auf realen Prozessstart im
  voll parallel laufenden Regressionslauf überschritten; der Test selbst dokumentiert diese
  Lastabhängigkeit im Kommentar). Isoliert erneut ausgeführt: **grün in 3 s** (echter
  Prozessstart, Drain, Tokenwiderruf). Kein Codezusammenhang — Produktivcode war in beiden
  Läufen identisch.
- `TerminalControlTests.OnPreviewKeyDown_MouseanchorThenShiftRight...` (leere Zwischenablage in
  der Sandbox — bekanntes umgebungsabhängiges Verhalten). Isoliert erneut ausgeführt: **grün**.

## Reale End-to-End-Abnahme

Wie im Plan festgelegt: Die Orchestrierungs-Abnahme erfolgt projektseitig extern in der
produktiven Testinstallation (etabliertes Nachweisniveau der Schritte 1–3); lokal führen die
vollautomatisierten Harness-Tests mit echtem MCP-Loopback den Nachweis. Die einzige
UI-Auswirkung ist eine zusätzliche Diagnosezeile im bestehenden Einstellungsbereich (gleicher
Mechanismus wie die Quarantäne-Zeile) — kein neuer Benutzerfluss, kein neuer Dialog; die
Anzeige ist über die RuntimeStatus-Snapshot-Tests und die Eskalations-/Löschungslogik der
Harness-Tests abgedeckt.
