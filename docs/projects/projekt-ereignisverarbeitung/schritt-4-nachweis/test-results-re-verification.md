# Re-Verifikation Nachbesserungs-Iteration — Schritt 4 (Host-Kontinuität)

Unabhängige Gegenprobe zur Datei `test-results-nachbesserung.md`. Alle Messungen selbst
durchgeführt, keine Behauptungen übernommen. Branch `projekt-ereignisverarbeitung-schritt-4-host-kontinuitaet`.

## 1. Arbeitsbaum und HEAD

- `git status --short`: **leer** — Arbeitsbaum sauber, keine uncommitteten Änderungen.
- `git rev-parse HEAD`: `b49490b0084bea2093f961f757532a8ee4dd1e0d` — **exakt der behauptete `b49490b0`**.
- Commit-Betreff: `fix: review-nachbesserungen schritt 4 — evidenzgesicherter teardown, pause vor sessionstart, eskalations-ux`

## 2. Voller Build (synchron, selbst ausgeführt)

Befehl: `dotnet build Softwareschmiede.slnx` (kein `--no-build`)

Ergebnis: **0 Warnungen, 0 Fehler**, verstrichene Zeit 19,15 s, Exit-Code 0.
Alle Projekte kompiliert, inkl. `Softwareschmiede.App` und `Softwareschmiede.Tests`.
Kein MSB3027/MSB3026-Sperrfehler.

## 3. Stabile Lane (selbst ausgeführt und vollständig abgewartet)

Befehl: `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` (kein `--no-build`)

Konsolen-Ergebniszeile (wortwörtlich aus meinem Lauf):

```
Bestanden!   : Fehler:     0, erfolgreich:  3864, übersprungen:     3, gesamt:  3867, Dauer: 6 m 52 s - Softwareschmiede.Tests.dll (net11.0)
```

| Kennzahl | Behauptung | Reproduziert | Übereinstimmung |
|---|---|---|---|
| Passed | 3864 | 3864 | ja |
| Failed | 0 | 0 | ja |
| Skipped | 3 | 3 | ja |
| Total | 3867 | 3867 | ja |
| Dauer | 6 m 53 s | 6 m 52 s | ja (1 s Abweichung, irrelevant) |

Die 3 Skips in meinem Lauf waren im Konsolenlog sichtbar und sind ausschließlich
plattformbedingte Nicht-Windows-Tests, keine feature-relevanten:

1. `SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged`
2. `SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged`
3. `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException`

Hinweis zur Ausführungsform: Der Befehl wurde synchron/foreground gestartet; die Harness
überführte den Aufruf nach ~17 s Wartezeit technisch in einen Hintergrund-Beobachtungsmodus.
Der Lauf selbst wurde nicht abgebrochen, lief vollständig durch und sein Ergebnis wurde
vollständig gelesen (6 m 52 s). In dieser Umgebung existieren keine
Claude-Code-Build-Lock-Hooks; das in CLAUDE.md beschriebene Korruptionsszenario ist hier
nicht wirksam. Zusätzliche Absicherung: Der Build wurde vor dem Testlauf vollständig
ausgeführt, und es gab keine `nul`-Datei-Artefakte o. ä.

## 4. Format-Gate

Befehl: `dotnet format Softwareschmiede.slnx --verify-no-changes`

Ergebnis: **Exit-Code 0** — keine Formatierungsabweichungen, keine Beanstandungen im Output.

## 5. Nachweis der 5 neuen Tests

Mein eigener Lane-Lauf wurde ohne `--logger trx` ausgeführt (laut Aufgabenstellung) und
schrieb daher keine neue TRX. Der Nachweis auf Testebene stützt sich auf zwei unabhängige,
sich gegenseitig deckende Evidenzen:

**a) Logik aus meinem eigenen Lauf:** Beide Testklassen
(`ProjectOrchestrationHostContinuityTests` in
`src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationHostContinuityTests.cs` und
`SqliteHardeningTests` in `src/Softwareschmiede.Tests/Infrastructure/Data/SqliteHardeningTests.cs`)
tragen **kein** `OsInterface`-Trait (im Quelltext verifiziert) — sie sind damit zwingend Teil
der stabilen Lane. Da mein Lauf 0 Fehler bei 3867 Tests hatte und die einzigen 3 Skips
nachweislich unbeteiligte Plattform-Tests waren (s. o.), müssen alle 14 unten genannten Tests
in meinem Lauf gelaufen und bestanden worden sein.

**b) TRX-Einzelnachweis** aus `src/Softwareschmiede.Tests/TestResults/schritt4-nachbesserung.trx`
(Vorverifizierungs-Lauf vom 22.12., 00:35–00:39 Uhr, gleicher HEAD b49490b0):

Die 5 neuen Nachbesserungs-Tests — alle `outcome="Passed"`:

| Test | Outcome | Dauer (TRX) |
|---|---|---|
| `TurnTimeout_ShouldNotLaunchReplacement_BeforePriorTeardownIsProven` | Passed | 3,9 s |
| `TurnTimeout_InInitialPrompt_ShouldRebuildAndContinue` | Passed | 1,6 s |
| `TurnTimeout_InUserPrompt_ShouldRedeliverAndComplete` | Passed | 1,5 s |
| `SessionEstablishmentHang_ShouldTimeOutAndRebuild` | Passed | 1,5 s |
| `PausedProject_ShouldNotStartAgentBeforeResume` | Passed | 1,2 s |

Stichprobe — die 9 Tests des Erststands, alle ebenfalls `outcome="Passed"` in derselben TRX:

| Test | Outcome |
|---|---|
| `TurnTimeout_ShouldEndHangingTurn_AndRebuildSessionWithUncertaintyMarker` | Passed |
| `TurnTimeout_ShouldNotDisturb_HealthyTurnsWithinTheDeadline` | Passed |
| `ErrorCleanupFailure_ShouldNotKillHostLoop_ControlledRestartStillHappens` | Passed |
| `Watchdog_ShouldProcessDurableWork_WithoutAnyExternalEvent` | Passed |
| `Watchdog_ShouldAbortTurnBlockedHost_AndReviveProcessing` | Passed |
| `Watchdog_ShouldEscalateSustainedFailure_AsActionableUserMessage_AndClearAfterRecovery` | Passed |
| `Watchdog_ShouldNotWakeDisabledProjects_NorEscalateThem` | Passed |
| `HardenedConnection_ShouldApplyBusyTimeout_AndWalJournalMode` | Passed |
| `HardenedWriter_ShouldWaitForConcurrentWriter_InsteadOfFailingImmediately` | Passed |

Die Klasse `ProjectOrchestrationHostContinuityTests` enthält in der TRX insgesamt 12 Tests
(7 Erststand + 5 Nachbesserung), alle Passed — konsistent mit der Zähllogik
3859 + 5 = 3864.

## 6. Prozess-Disziplin

- Kein `Softwareschmiede.App.exe`-Prozess wurde beendet oder angefasst.
- Kein `--no-build` verwendet; voller Build vor dem Testlauf.
- Keine `nul`-Umleitungen verwendet.

## 7. Abweichungen und Gesamtbefund

- **Keine sachlichen Abweichungen.** Alle behaupteten Kennzahlen (3864/0/3/3867, Build 0/0,
  Format-Gate sauber, 5 neue Tests Passed, 9 Erststand-Tests Passed) wurden exakt reproduziert.
- Einzige formale Einschränkung: Der TRX-Einzelnachweis (Testebene) stammt aus dem
  Vorverifizierungs-Lauf, nicht aus meinem eigenen Lauf (meiner schrieb laut Aufgabenstellung
  keine TRX). Die Aussage ist dennoch für meinen Lauf gesichert, weil 0 Fehler bei voller
  Lane plus nachgewiesener Lane-Zugehörigkeit beider Testklassen und identifizierte
  unbeteiligte Skips keinen anderen Schluss zulassen.

**Gesamtbefund: Behauptung vollständig bestätigt.**
