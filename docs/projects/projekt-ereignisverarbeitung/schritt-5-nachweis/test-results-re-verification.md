# Re-Verifikation Schritt 5 (Review-Nachbesserung) — unabhängiger Test-Verifizierer

Datum: 2026-01-11 (Zeitpunkt der Verifikation)
Branch: `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`
Verifizierter HEAD: `1c49dd3a843a6a1cf9870d75bc3bd1deafa77dba` (`1c49dd3a` fix: review-nachbesserung projektzuordnung)

Vorgehen: Alles selbst synchron ausgeführt und gemessen, keine Angaben übernommen.

## 1. Git-Zustand

- `git rev-parse HEAD` → `1c49dd3a843a6a1cf9870d75bc3bd1deafa77dba` — exakt der behauptete Commit.
- `git status --porcelain` → leer, Arbeitsbaum sauber.

## 2. Voller Build (synchron, vor allen Tests)

`dotnet build Softwareschmiede.slnx` (kein `--no-build`):

```
Der Buildvorgang wurde erfolgreich ausgeführt.
    0 Warnung(en)
    0 Fehler
Verstrichene Zeit 00:00:27.02
```

Build: **0 Fehler / 0 Warnungen** — Behauptung bestätigt.

## 3. Client-Lane (selbst synchron ausgeführt, kein `--no-build`)

```
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis-Zeile (wörtlich aus der Konsolenausgabe):

```
Bestanden!   : Fehler:     0, erfolgreich:  3882, übersprungen:     3, gesamt:  3885, Dauer: 7 m 8 s - Softwareschmiede.Tests.dll (net11.0)
```

**3882 bestanden / 0 fehlgeschlagen / 3 übersprungen / 3885 gesamt** — Behauptung exakt bestätigt.

## 4. Server-Lane (selbst synchron ausgeführt)

```
dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj
```

Ergebnis-Zeile (wörtlich):

```
Bestanden!   : Fehler:     0, erfolgreich:   614, übersprungen:     4, gesamt:   618, Dauer: 25 s - Softwareschmiede.StatusServer.Tests.dll (net11.0)
```

**614 bestanden / 0 fehlgeschlagen / 4 übersprungen / 618 gesamt** — Behauptung exakt bestätigt.

## 5. Format-Gate

```
dotnet format Softwareschmiede.slnx --verify-no-changes
```

Exit-Code: **0** — keine Formatierungsabweichungen. Behauptung bestätigt.

## 6. Neue Iterations-Tests — gezielt als Passed nachgewiesen

Die Testnamen wurden aus dem Diff `HEAD~1..HEAD` ermittelt (nicht aus der Behauptung). Da die Vollläufe nur aggregierte Zähler ausgeben, wurden die neuen Tests zusätzlich gefiltert einzeln ausgeführt.

### Server-Lane (Diff-Neuzugänge)

Filter: `ReleaseIsOwnerBoundRetriesFinitelyAndTerminatesVisibly` | `NonTerminalReleaseDoesNotOverwriteConcreteFailureDiagnosis` | `LeaseTakeoverCountsLostDeliveriesAndTerminatesCrashLoop` | `ReleaseCountingAppliesEquallyToClassicAndSmartOrders` | `ScmWorkOrderPullEndpointTests_ReleaseLifecycle` (enthält die zwei `[Fact]`-Methoden `Releases_TerminateAfterMaxAttempts_AndRequeueRestoresDelivery` und `ReleaseDampening_SameOwnerCannotImmediatelyReclaim_OverHttp` — Owner-Backoff über HTTP).

Ergebnis:

```
Bestanden!   : Fehler:     0, erfolgreich:     6, übersprungen:     0, gesamt:     6, Dauer: 2 s
```

**6/6 bestanden** = 4 Store-Tests + 2 Endpoint-Lifecycle-Tests. Die Owner-Backoff-Logik (`ReleaseBackoffUntilUtc`, Eigenbedämpfung) ist in `ReleaseIsOwnerBoundRetriesFinitelyAndTerminatesVisibly`, `ReleaseCountingAppliesEquallyToClassicAndSmartOrders` und `ReleaseDampening_SameOwnerCannotImmediatelyReclaim_OverHttp` direkt abgesichert und bestanden.

### Client-Lane (Diff-Neuzugänge)

Filter auf alle neun aus dem Diff ermittelten neuen Testmethoden:

- `StartPullRequestTask_PluginConfigurationFailure_ReturnsDistinctError`
- `StartSecurityIssueTask_PluginConfigurationFailure_ReturnsDistinctError`
- `StartCli_InvalidOperationWhileActuallyRunning_ReturnsAlreadyActive`
- `StartCli_NonPluginInvalidOperation_ReturnsStartFailedNotAlreadyActive`
- `StartCli_StrictRevalidationFailure_ReturnsPluginConfigurationNotAlreadyActive`
- `AssignmentProblems_AreBoundedAndEvictOldest`
- `IngestAsync_ShouldReleaseWithActivationDiagnosis_WhenProviderPluginDeactivated`
- `IngestAsync_ShouldReleaseWithMissingPluginDiagnosis_WhenProviderPluginAbsent`
- `IngestAsync_ShouldUseEnabledPlugin_WhenProviderPluginActivated`

Ergebnis:

```
Bestanden!   : Fehler:     0, erfolgreich:     9, übersprungen:     0, gesamt:     9, Dauer: 5 s
```

**9/9 bestanden.**

## 7. Prozess-Sicherheit

Es wurde zu keinem Zeitpunkt ein `Softwareschmiede.App.exe`-Prozess beendet; es traten auch keine MSB3026/MSB3027-Dateisperren auf.

## Gesamtfazit

| Behauptung | Gemessen | Status |
|---|---|---|
| Client 3882/0/3/3885 | 3882/0/3/3885 | exakt bestätigt |
| Server 614/0/4/618 | 614/0/4/618 | exakt bestätigt |
| Build 0/0 | 0 Warnungen / 0 Fehler | bestätigt |
| Format sauber | Exit-Code 0 | bestätigt |
| Neue Iterations-Tests bestanden | Server 6/6, Client 9/9 gezielt als Passed nachgewiesen | bestätigt |

Alle Behauptungen der Iteration sind unabhängig verifiziert und zutreffend.
