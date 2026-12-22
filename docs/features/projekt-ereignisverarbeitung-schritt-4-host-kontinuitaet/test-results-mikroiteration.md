# Testergebnisse Mikro-Iteration — Schritt 4 (Host-Kontinuität)

Diese Datei dokumentiert den Verifikationslauf der abschließenden Mikro-Iteration über den
Re-Review-Befunden (`re-review-code-plan.md` N1–N5, `re-review-usability.md`). Die früheren
Stände bleiben in `test-results-verification.md`, `test-results-re-verification.md` und
`test-results-nachbesserung.md` dokumentiert.

## 1. Voller Build (synchron)

Befehl: `dotnet build Softwareschmiede.slnx` (kein `--no-build`, kein Teil-Build)

Ergebnis: **0 Warnungen, 0 Fehler**. Alle Projekte kompiliert, inkl. `Softwareschmiede.App`
und `Softwareschmiede.Tests`. Kein MSB3027-Sperrfehler; kein `Softwareschmiede.App.exe`-Prozess
wurde je angefasst oder beendet.

## 2. Stabile Lane (vollständig abgewartet)

Befehl: `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --logger "trx;LogFileName=schritt4-final-lane-2.trx"` (kein `--no-build`)

Konsolen-Ergebniszeile (wortwörtlich):

```
Bestanden!   : Fehler:     0, erfolgreich:  3867, übersprungen:     3, gesamt:  3870, Dauer: 7 m 8 s - Softwareschmiede.Tests.dll (net11.0)
```

TRX: `src/Softwareschmiede.Tests/TestResults/schritt4-final-lane-2.trx`

| Kennzahl | Nachbesserung | Mikro-Iteration |
|---|---|---|
| Passed | 3864 | 3867 |
| Failed | 0 | 0 |
| Skipped | 3 | 3 |
| Total | 3867 | 3870 |

Die drei zusätzlichen Tests gegenüber der Nachbesserungs-Iteration:

1. `WatchdogAbortCycle_PermanentHang_ShouldEscalate_AndClearAfterRealRecovery`
   (`ProjectOrchestrationHostContinuityTests`) — N2: der permanente hang→abort→revive-Zyklus
   (strukturell hängender Turn bei versagendem in-band-Timeout) eskaliert nachweislich als
   Anwender-Meldung und wird erst nach echter quittierter Verarbeitung gelöscht.
2. `WatchdogAbortDuringBackendStart_ShouldCleanupLateMaterialization_AndBlockReplacementUntilProven`
   (`ProjectOrchestrationHostContinuityTests`) — N1: Watchdog-Abbruch während eines
   nicht-kooperativen backend-start; kein Ersatzstart vor nachgewiesener Nachräumung (kein
   vakuum-artiger Prozessnachweis), die verspätet materialisierte Session wird entsorgt,
   Fortsetzung danach kontrolliert.
3. `StartSession_AfterRevocationOfSameSession_IsRefused` (`OrchestrationMcpServerTests`) —
   N1: die verspätete Erstregistrierung eines bereits widerrufenen Sessionzugangs wird
   fail-closed abgelehnt; frische Schlüssel bleiben zulässig.

Ehrlicher Zwischenstand des ersten Lane-Laufs dieser Iteration (vor der Testkorrektur):
3865 grün, **2 fehlgeschlagen** — `DevinBackend_StartNewAndDispose_...` und
`DevinBackend_ModeDeviationAfterLoad_...`. Ursache war keine Produktionsregression, sondern
ein Testartefakt: Beide Tests starteten den „Neustart" mit demselben `OrchestrationAgentProcessLaunch`
und damit demselben Sessionzugang-Schlüssel wie den Erststart. Die Produktion vergibt je
Sessionstart eine frische Guid (`ProjectOrchestrationSessionHost.EnsureSessionAsync`), sodass
ein widerrufener Schlüssel niemals legitimerweise erneut registriert wird — genau diese
Invariante erzwingt die neue durable Widerrufs-Wirkung. Die Tests wurden produktionsgetreu
auf frische Schlüssel für den Zweitstart umgestellt; die wiederholte Gesamt Lane ist
vollständig grün (siehe oben).

Die 3 Skips sind unverändert die plattformbedingten Nicht-Windows-Tests.

## 3. Format-Gate

Befehl: `dotnet format Softwareschmiede.slnx --verify-no-changes`

Ergebnis: **Exit-Code 0** — keine Formatierungsabweichungen.

## 4. Bewusst verbleibende Residuen (ehrlich dokumentiert, nicht erzwungen)

- **N3 (niedrig):** Scheitert der hostinterne Beendigungs-Endpfad selbst mit einem anderen
  Fehler als der Shutdown-OperationCanceledException, bleibt das Projekt bis zum
  Anwendungsneustart retry-los fail-closed gesperrt (der Quarantäne-Reaper behandelt nur
  Pluginwechsel-Ausgänge). Nicht erzwungen: Der Pfad ist extrem schmal (erfordert einen
  Defekt im bereits vollständig gekapselten Teardown selbst), die Richtung ist fail-closed
  korrekt, und die Eskalationsmeldung bleibt wortwörtlich wahr — der periodische Rescan
  *versucht* weiterhin automatisch die Wiederbelebung, die Registry verweigert sie nur.
- **N4 (niedrig, Hinweis):** `_teardownOperationGate.WaitAsync()` ohne eigenes Abbruchtoken —
  durch die Shutdown-Gesamtbudgets des Managers (15 s/Host, 30 s total) begrenzt; kein
  unbegrenztes Hängen. Bewusst unverändert.
- **N5 (niedrig, Hinweis):** mitgenommen — `_consecutiveFailures` wird jetzt durchgehend über
  `Interlocked`/`Volatile` mutiert und gelesen; der Watchdog-Thread kann keine Inkremente
  mehr verlieren.
- **Usability N3 (Beobachtung ohne Mangel):** Die Eskalationsmeldung verschwindet nach einem
  Pausieren erst beim nächsten 60-Sekunden-Takt — fachlich korrekt und vom Erstreview als
  akzeptabel eingestuft; unverändert.
- **Doku-Rest (niedrig):** Die technische Plugin-Vertiefungsseite
  `docs/help/plugins/copilot-acp-orchestrierung.md` bleibt bewusst technisch („durable",
  MCP-Kennungen) — sie richtet sich erkennbar an technische Leser; die zentrale
  Anwenderhilfe ist vollständig übersetzt.
