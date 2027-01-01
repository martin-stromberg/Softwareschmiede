# Test-Verifikation Schritt 5 (unabhängig, selbst gemessen)

Verifiziert auf Branch `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`, HEAD `e4916c00ada1a23f88c94e28c62a83fdc495e822`. Alle Werte wurden vom Verifizierer selbst gemessen, nicht übernommen.

## 1. Arbeitsstand

- `git status --short`: **leer/sauber** (keine Ausgabe).
- `git rev-parse HEAD`: `e4916c00ada1a23f88c94e28c62a83fdc495e822` — **exakt wie behauptet**.

## 2. Voller Build

`dotnet build Softwareschmiede.slnx` (synchron):

```
Der Buildvorgang wurde erfolgreich ausgeführt.
    0 Warnung(en)
    0 Fehler
```

**Ergebnis: 0 Warnungen, 0 Fehler** — Behauptung bestätigt.

## 3. Client-Lane (selbst ausgeführt)

```
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Synchron/foreground ausgeführt (kein `--no-build`). Originalausgabe:

```
Bestanden!   : Fehler:     0, erfolgreich:  3873, übersprungen:     3, gesamt:  3876, Dauer: 7 m 8 s - Softwareschmiede.Tests.dll (net11.0)
```

**Ergebnis: 3873 erfolgreich / 0 Fehler / 3 übersprungen / 3876 gesamt** — Behauptung exakt bestätigt.

## 4. Server-Lane (selbst ausgeführt)

```
dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj
```

Originalausgabe:

```
Bestanden!   : Fehler:     0, erfolgreich:   609, übersprungen:     4, gesamt:   613, Dauer: 20 s - Softwareschmiede.StatusServer.Tests.dll (net11.0)
```

**Ergebnis: 609 erfolgreich / 0 Fehler / 4 übersprungen / 613 gesamt** — Behauptung exakt bestätigt.

## 5. Format-Gate

`dotnet format Softwareschmiede.slnx --verify-no-changes` — **Exit-Code 0** (zweimal gemessen; zweite Messung mit sauberer Exit-Code-Erfassung ohne Pipe-Verfälschung, Ausgabe leer = keine Formatierungsabweichungen). Behauptung „Format sauber" bestätigt.

## 6. Stichproben: neue Schritt-5-Tests mit Passed-Nachweis

Die neuen Testmethoden wurden aus dem Diff von Commit `e4916c00` identifiziert und anschließend gezielt gefiltert erneut ausgeführt (`--logger "console;verbosity=detailed"`). Originalnachweiszeilen (`Bestanden` = Passed):

### Plugin-Auflösung-Kette (fail-closed, Aufgaben-Plugin → Projekt-Default)

```
Bestanden Softwareschmiede.Tests.Application.Services.OrchestrationExecutionGatewayTests.StartOrRestartAsync_DisabledTaskPlugin_UsesEnabledProjectDefault [31 ms]
Bestanden Softwareschmiede.Tests.Application.Services.OrchestrationExecutionGatewayTests.StartOrRestartAsync_NoEnabledPlugin_ThrowsBeforeProcessStart [9 ms]
```

### PLUGIN_CONFIGURATION-Fehler statt ALREADY_ACTIVE

```
Bestanden Softwareschmiede.Tests.Application.Services.OrchestrationMcpToolServiceTests.StartCli_PluginConfigurationFailure_ReturnsDistinctError [7 ms]
Bestanden Softwareschmiede.Tests.Application.Services.OrchestrationMcpToolServiceTests.StartIssueTask_PluginConfigurationFailure_ReturnsDistinctError [3 ms]
```

### Release-Zählung / MaxAttempts-Terminierung (serverseitig)

```
Bestanden Softwareschmiede.StatusServer.Tests.ScmWorkOrderStoreTests.ReleaseIsOwnerBoundRetriesFinitelyAndTerminatesVisibly [1 s]
```
(gefilterter Lauf: `Gesamtzahl Tests: 1, Bestanden: 1`)

### Zuordnungs-Sichtbarkeit (ereignisscharf, wird nach Zuordnung entfernt)

```
Bestanden Softwareschmiede.Tests.Application.Services.SmartOrchestrationIngestionServiceTests.IngestAsync_ShouldClearAssignmentProblem_AfterSuccessfulUniqueAssignment [404 ms]
Bestanden Softwareschmiede.Tests.Application.Services.SmartOrchestrationRuntimeStatusTests.AssignmentProblems_AreEventScopedVisibleAndClearIndividually [2 ms]
```

Der gefilterte Client-Stichprobenlauf insgesamt: `Gesamtzahl Tests: 62, Bestanden: 62` — alle gefilterten Klassen vollständig grün, kein einziger Fehlschlag.

## 7. Lizenz-Prüfung

Siehe `license-check.md` im selben Verzeichnis. Kurzfassung: Schritt-5-Commit `e4916c00` führt **keine** neuen Paket-Abhängigkeiten ein. Im kumulierten Branch-Diff (Schritte 1–5) neu ist nur `ModelContextProtocol.AspNetCore` 2.5.0 (aus Schritt 2, Commit `9e215fdf`), Lizenz **Apache-2.0** (auf nuget.org verifiziert) — unbedenklich.

## 8. Self-Hosting

Kein `Softwareschmiede.App.exe`-Prozess wurde beendet oder angefasst.

## Gesamturteil

Alle behaupteten Zahlen (Client 3873/0/3/3876, Server 609/0/4/613, Build 0/0, Format sauber) wurden **unabhängig nachgemessen und exakt bestätigt**. Alle sieben neuen Schritt-5-Tests sind namentlich mit Passed-Nachweis belegt.
