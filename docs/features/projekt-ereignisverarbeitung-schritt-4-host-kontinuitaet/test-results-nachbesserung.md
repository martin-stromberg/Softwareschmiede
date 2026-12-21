# Testergebnisse Nachbesserungs-Iteration — Schritt 4 (Host-Kontinuität)

Diese Datei dokumentiert den Verifikationslauf der Review-Nachbesserungen (zweiter Commit auf
demselben Feature-Branch). Die unabhängige Verifikation des Erststands bleibt in
`test-results-verification.md` dokumentiert.

## 1. Voller Build (synchron)

Befehl: `dotnet build Softwareschmiede.slnx` (kein `--no-build`, kein Teil-Build)

Ergebnis: **0 Warnungen, 0 Fehler**, verstrichene Zeit 8,68 s. Alle Projekte kompiliert,
inkl. `Softwareschmiede.App` und `Softwareschmiede.Tests`. Kein MSB3027-Sperrfehler.

## 2. Stabile Lane (synchron ausgeführt und vollständig abgewartet)

Befehl: `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --logger "trx;LogFileName=schritt4-nachbesserung.trx"` (kein `--no-build`)

Konsolen-Ergebniszeile (wortwörtlich):

```
Bestanden!   : Fehler:     0, erfolgreich:  3864, übersprungen:     3, gesamt:  3867, Dauer: 6 m 53 s - Softwareschmiede.Tests.dll (net11.0)
```

TRX: `src/Softwareschmiede.Tests/TestResults/schritt4-nachbesserung.trx`

| Kennzahl | Erststand (Verifikation) | Nachbesserung |
|---|---|---|
| Passed | 3859 | 3864 |
| Failed | 0 | 0 |
| Skipped | 3 | 3 |
| Total | 3862 | 3867 |

Die fünf zusätzlichen Tests gegenüber dem verifizierten Erststand sind die neuen
Nachbesserungs-Tests in `ProjectOrchestrationHostContinuityTests`:

1. `TurnTimeout_ShouldNotLaunchReplacement_BeforePriorTeardownIsProven` — evidenzgesicherter
   Ersatzstart: kein neuer Agent vor nachgewiesenem Prozessbaumende + Zugangswiderruf.
2. `TurnTimeout_InInitialPrompt_ShouldRebuildAndContinue` — dieselbe harte Frist im
   Initialprompt (vormals blinder Fleck unmittelbar vor dem ersten Verarbeitungslauf).
3. `TurnTimeout_InUserPrompt_ShouldRedeliverAndComplete` — dieselbe Frist an der
   Zwischenprompt-Zustellstelle (schließt Planlücke R6).
4. `SessionEstablishmentHang_ShouldTimeOutAndRebuild` — harte Kappe um Backend-Start,
   `session/load` und `session/new` (Residualbefund R1).
5. `PausedProject_ShouldNotStartAgentBeforeResume` — Pause wirkt vor dem ersten
   automatischen Agentenstart (Usability-Befund 1/6).

Die 3 Skips sind unverändert die plattformbedingten Nicht-Windows-Tests — keine neuen,
keine feature-relevanten Skips.

## 3. Format-Gate

Befehl: `dotnet format Softwareschmiede.slnx --verify-no-changes`

Ergebnis: **Exit-Code 0** — keine Formatierungsabweichungen.

## 4. Sonstiges

- Kein `Softwareschmiede.App.exe`-Prozess wurde beendet oder angefasst.
- Der Testlauf wurde synchron/foreground gestartet und vollständig abgewartet (die Harness
  hat den Aufruf nach einer Wartezeit technisch in einen Hintergrund-Beobachtungsmodus
  überführt; der Lauf selbst wurde nicht abgebrochen und sein Ergebnis vollständig gelesen).
  Es existieren keine Claude-Code-Build-Lock-Hooks in dieser Umgebung, das in CLAUDE.md
  beschriebene Korruptionsszenario ist hier nicht wirksam.
