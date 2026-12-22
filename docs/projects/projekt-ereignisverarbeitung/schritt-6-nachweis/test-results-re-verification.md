# Re-Verifikation der Review-Iteration — Schritt 6: Generischer Prompt-Vertrag

Verifiziert am: 2026-12-22, ca. 08:13–08:29 Uhr
Verifizierer: unabhängiger Test-Verifizierer; alle hier genannten Build-/Test-/Formatwerte wurden in dieser Verifikation selbst gemessen.
Branch: `projekt-ereignisverarbeitung-schritt-6-prompt-vertrag`
Erwarteter HEAD: `94b41713`

## 1. Repository-Zustand

Gemessen zu Beginn der Verifikation:

```text
## projekt-ereignisverarbeitung-schritt-6-prompt-vertrag
```

- `git rev-parse HEAD`: `94b41713e4277dc86879c94fec0570b9f7b0fade` — exakt der behauptete Stand.
- `git log -1`: `fix: review-iteration schritt 6 — fail-closed-regelwerkschutz, vertragskontext-bindung, skill-bruecken-haertung`
- Eltern-Commit: `277d421262315aa640f7fe0cba1db4b1914348c5`
- Der Arbeitsbaum war **zu Beginn sauber**; die Statusausgabe enthielt außer der Branchzeile keine Einträge.

Wichtige Nebenläufigkeitsfeststellung: Während meiner Verifikation entstanden zwei unabhängige, nicht von mir erzeugte untracked Review-Dateien:

- `docs/features/projekt-ereignisverarbeitung-schritt-6-prompt-vertrag/re-review-usability.md` (Dateizeit 08:16:09)
- `docs/features/projekt-ereignisverarbeitung-schritt-6-prompt-vertrag/re-review-code-plan.md` (Dateizeit 08:24:21)

Unmittelbar vor dem Schreiben dieses Berichts war der Status daher nicht mehr leer:

```text
## projekt-ereignisverarbeitung-schritt-6-prompt-vertrag
?? docs/features/projekt-ereignisverarbeitung-schritt-6-prompt-vertrag/re-review-code-plan.md
?? docs/features/projekt-ereignisverarbeitung-schritt-6-prompt-vertrag/re-review-usability.md
```

Diese beiden Dateien wurden von mir weder erzeugt noch verändert. HEAD blieb unverändert bei `94b41713e4277dc86879c94fec0570b9f7b0fade`.

## 2. Voller Build

Ausgeführt synchron:

```text
dotnet build Softwareschmiede.slnx
```

Gemessenes Ergebnis:

```text
Der Buildvorgang wurde erfolgreich ausgeführt.
    0 Warnung(en)
    0 Fehler

Verstrichene Zeit 00:00:18.89
```

Zusätzlich selbst erfasster Prozess-Exitcode: **0**.

**Befund:** Die Behauptung „Build 0/0“ ist bestätigt.

## 3. Stabile Lane

Ausgeführt ohne `--no-build`:

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --logger "trx;LogFileName=step6-reverification.trx" --results-directory TestResults/re-verification
```

Die Testauswahl ist exakt die geforderte stabile Lane; die beiden zusätzlichen Optionen schreiben nur das TRX-Ergebnis für den Einzeltestnachweis und verändern weder Filter noch Buildverhalten.

Original-Abschlusszeile des Laufs:

```text
Bestanden!   : Fehler:     0, erfolgreich:  3905, übersprungen:     3, gesamt:  3908, Dauer: 7 m 3 s - Softwareschmiede.Tests.dll (net11.0)
```

Selbst erfasster Prozess-Exitcode: **0**.

Damit lautet das selbst gemessene Ergebnis exakt:

| erfolgreich | fehlgeschlagen | übersprungen | gesamt | Dauer |
|---:|---:|---:|---:|---:|
| 3905 | 0 | 3 | 3908 | 7 m 3 s |

Die drei Übersprungenen waren:

1. `Softwareschmiede.Tests.Application.Services.WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException`
2. `Softwareschmiede.Tests.Infrastructure.Services.SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged`
3. `Softwareschmiede.Tests.Infrastructure.Services.SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged`

Das TRX wurde zusätzlich programmgesteuert gelesen: 3908 Ergebniszeilen, davon 3905 `Passed` und 3 `NotExecuted`; keine andere Outcome-Art.

**Befund:** Die Behauptung „stabile Lane 3905/0/3/3908“ ist exakt bestätigt.

### Ausführungstransparenz

Der Lauf wurde synchron/foreground gestartet und nicht absichtlich gebackgroundet. Das Harness verschob den Output technisch nach ca. 17,6 Sekunden ohne neue Ausgaben in einen Hintergrund-Handle; der bereits laufende Testprozess selbst lief ununterbrochen weiter und wurde vollständig ausgewertet. Ich habe währenddessen keinen parallelen Build- oder Testlauf gestartet.

Nachdem die vollständige Abschlussstatistik bereits geschrieben war und `dotnet test` beendet war, blieb die Capture-Pipeline durch vererbte Handles offen; lediglich der von meiner eigenen Ausgabeumleitung stammende `tee.exe`-Prozess (PID 5148) wurde nach Testende beendet, damit die Shell den bereits vorliegenden Exitcode 0 zurückgeben konnte. Das war kein Test- oder Anwendungsprozess. **Kein `Softwareschmiede.App.exe`-Prozess wurde angefasst oder beendet.**

## 4. Format-Gate

Ausgeführt:

```text
dotnet format Softwareschmiede.slnx --verify-no-changes
```

Selbst erfasster Exitcode: **0**. Die Ausgabedatei hatte 0 Bytes; es wurden keine Formatabweichungen gemeldet.

**Befund:** Die Behauptung „Format sauber“ ist bestätigt.

## 5. Neue Iterations-Tests: exakte Namen und Passed-Nachweis

Ich habe den Diff `HEAD^..HEAD` über `src/Softwareschmiede.Tests` selbst gelesen. Darin finden sich:

- 8 netto neue Testmethoden, und
- 1 umbenannter vorhandener Test.

Das erklärt auch die Gesamtzahl-Differenz zur vorherigen Verifikation: 3900 → 3908.

Alle folgenden Methoden wurden im selbst erzeugten TRX `TestResults/re-verification/step6-reverification.trx` einzeln mit Outcome `Passed` gefunden.

### 5.1 ORCHESTRATION_RULEBOOK_MISSING

| Test | Quelle | TRX-Outcome |
|---|---|---|
| `ListProjectEvents_WithoutRulebook_ExposesNoEventData_UntilRulebookCaptured` | `src/Softwareschmiede.Tests/Application/Services/OrchestrationMcpToolServiceTests.cs:605` | **Passed** |

Präzisierung zur Aufgabenformulierung: Im Testquelltext gibt es genau **einen** Treffer für den Literalcode `ORCHESTRATION_RULEBOOK_MISSING`, nämlich die Assertion in `OrchestrationMcpToolServiceTests.cs:630`. Mehrere separate Tests mit diesem Fehlercode existieren nicht. Der eine vorhandene Test ist bestanden.

### 5.2 Vertragskontext-/Session-Fingerprint-Test

| Test | Quelle | TRX-Outcome |
|---|---|---|
| `Session_ShouldNotLoad_WhenRulebookChangedSinceSessionPersisted` | `src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationSessionHostTests.cs:257` | **Passed** |

### 5.3 Die sechs neuen Skill-Brücken-Tests

| Test | Quelle | TRX-Outcome |
|---|---|---|
| `RefreshSkillMirror_MirrorsSourceWithMarker_AndRemovesManagedMirrorWhenSourceMissing` | `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationSkillBridgeTests.cs:25` | **Passed** |
| `RefreshSkillMirror_NeverDeletesOrReplacesForeignUnmarkedContent` | `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationSkillBridgeTests.cs:45` | **Passed** |
| `RefreshSkillMirror_EnforcesFileCountBudget` | `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationSkillBridgeTests.cs:68` | **Passed** |
| `RefreshSkillMirror_RejectsNonManagedTargetShape` | `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationSkillBridgeTests.cs:88` | **Passed** |
| `RefreshSkillMirror_KeepsPreviousMirrorWhenSourceTurnsInvalid` | `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationSkillBridgeTests.cs:101` | **Passed** |
| `Certifiers_DoNotBridgeUserSkillIntoProbeHomes` | `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationSkillBridgeTests.cs:130` | **Passed** |

### 5.4 Umbenannter AK7-Test

Der Diff zeigt die Umbenennung eindeutig:

```diff
-DevinBackend_PracticalPromptContract_AnchorsRulebookBridgesSkillAndFollowsContractInstruction
+DevinBackend_PracticalPromptContract_AnchorsRulebookBridgesSkillAndTransportsContractInstruction
```

| Test | Quelle | TRX-Outcome |
|---|---|---|
| `DevinBackend_PracticalPromptContract_AnchorsRulebookBridgesSkillAndTransportsContractInstruction` | `src/Softwareschmiede.Tests/Infrastructure/Orchestration/DevinOrchestrationBackendIntegrationTests.cs:248` | **Passed** |

**Befund:** Alle genannten neuen bzw. umbenannten Iterations-Tests sind im selbst ausgeführten stabilen Lane-Lauf nachweislich `Passed`.

## 6. Zusatzprüfung F2: PullRequestMonitoringService/ScmEventStartupGate — testbedeckt?

### 6.1 Produktivcode und Produktivverdrahtung

Der Produktivfix existiert im Code:

- `src/Softwareschmiede/Application/Services/PullRequestMonitoringService.cs:16` hält `ScmEventStartupGate? _startupGate`.
- `src/Softwareschmiede/Application/Services/PullRequestMonitoringService.cs:23` nimmt das Gate als optionale Konstruktorabhängigkeit entgegen.
- `src/Softwareschmiede/Application/Services/PullRequestMonitoringService.cs:39-42` wartet in `RunOnceAsync` mit `await _startupGate.WaitAsync(ct)`, wenn das Gate vorhanden ist.
- `src/Softwareschmiede.App/App.xaml.cs:349` registriert `ScmEventStartupGate` im Produktiv-Servicecollection-Aufbau.
- `src/Softwareschmiede.App/App.xaml.cs:441-442` registriert `PullRequestMonitoringService` und dessen Hosted-Service-Auflösung.
- `src/Softwareschmiede.App/App.xaml.cs:130` ruft `ScmEventStartupGate.Ready()` erst nach `MigrateAsync` und den weiteren initialen Wiederherstellungsschritten auf.

Damit ist die Produktivverdrahtung statisch plausibel und vorhanden.

### 6.2 Testbefund

Der behauptete Produktivfix ist **nicht spezifisch testbedeckt**.

Belege:

- `git diff HEAD^ HEAD -- src/Softwareschmiede.Tests/Application/Services/PullRequestMonitoringServiceTests.cs` ist leer; die Iteration ändert diese Testdatei nicht.
- `PullRequestMonitoringServiceTests.cs` enthält keinen einzigen Treffer für `ScmEventStartupGate`.
- Der Test-Serviceprovider in `PullRequestMonitoringServiceTests.cs:380-395` registriert `PullRequestMonitoringService`, aber **kein** `ScmEventStartupGate`; die vorhandenen Tests laufen daher über den ungegateten optionalen Pfad.
- Es existiert kein Test, der nachweist, dass `PullRequestMonitoringService.RunOnceAsync` vor `ScmEventStartupGate.Ready()` keinen Scope/Datenbankzugriff beginnt bzw. erst danach pollt.
- `ScmEventStartupGate` kommt zwar in Tests anderer SCM-/Remote-Dienste vor, aber nicht in einer Kopplung an `PullRequestMonitoringService`; das ist keine Regressionabdeckung dieses konkreten Fixes.

**F2-Urteil:** Der Fix ist im Produktivcode vorhanden und statisch korrekt verdrahtet, aber der kritische neue Wartepfad ist derzeit **ohne direkten Regressionstest**. Die grüne stabile Lane beweist diese konkrete Schutzwirkung nicht, weil die vorhandenen PullRequestMonitoringService-Tests das Gate nicht injizieren.

## 7. Migration `20261222062838_AddOrchestrationSessionFingerprint`

Kurzer operativer Blick auf `src/Softwareschmiede/Migrations/20261222062838_AddOrchestrationSessionFingerprint.cs`:

- `Up` enthält genau eine Operation:
  - `migrationBuilder.AddColumn<string>` in Zeile 13,
  - Spalte `OrchestrationSessionFingerprint`,
  - Tabelle `Projekte`,
  - Typ `TEXT`,
  - `maxLength: 128`,
  - `nullable: true`.
- Es gibt in `Up` kein `Drop*`, kein `Alter*`, kein `Sql(...)` und keine Datenmigration.
- `Down` enthält erwartungsgemäß das inverse `DropColumn` in Zeile 24; das ist kein destruktiver Vorgang der Upgrade-Richtung.

**Befund:** Ja, die Upgrade-Migration ist rein additiv: genau eine nullable Spalte wird hinzugefügt.

## 8. Gesamturteil gegen die Behauptungen

| Behauptung / Prüfpunkt | Ergebnis dieser Re-Verifikation |
|---|---|
| Stabile Lane `3905/0/3/3908` | **bestätigt, exakt reproduziert** |
| Build `0/0` | **bestätigt** |
| Format sauber | **bestätigt, Exitcode 0** |
| Neue Iterations-Tests bestanden | **bestätigt** — 8 netto neue Tests plus der umbenannte AK7-Test sind alle `Passed` |
| ORCHESTRATION_RULEBOOK_MISSING-Tests | **präzisiert:** nur ein Test mit diesem Literal existiert; er ist `Passed` |
| F2-Produktivfix testbedeckt | **nein** — Produktivfix vorhanden/verdrahtet, aber kein direkter Regressionstest für die Gate-Wirkung am PullRequestMonitoringService |
| Migration additiv | **ja** — `Up` fügt nur eine nullable Spalte hinzu |

## 9. Prozess-Ehrlichkeit

- Kein `Softwareschmiede.App.exe`-Prozess wurde beendet, angefasst oder zur Lockauflösung verwendet.
- Kein `--no-build` wurde verwendet.
- Alle Zahlen stammen aus eigenen Läufen auf HEAD `94b41713e4277dc86879c94fec0570b9f7b0fade`; nichts wurde aus vorhandenen Ergebnisdokumenten übernommen.
- Das TRX-Artefakt liegt unter `TestResults/re-verification/step6-reverification.trx` und ist durch `.gitignore` als Testergebnis ignoriert.
