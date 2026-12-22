# Verifikation der finalen Iteration Schritt 5 (Re-Review-Nachbesserung)

Datum: 2026-01-11 (Zeitpunkt der Verifikation)
Branch: `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`
Basis-HEAD vor der Iteration: `1c49dd3a843a6a1cf9870d75bc3bd1deafa77dba`
Gegenstand: Umsetzung der Re-Review-Befunde aus `re-review-code-plan.md` (N1, N4) und
`re-review-usability.md` (N1–N4). Alle Angaben selbst synchron ausgeführt und gemessen.

## 1. Voller Build (synchron, vor allen Tests)

`dotnet build Softwareschmiede.slnx` (kein `--no-build`):

```
    0 Warnung(en)
    0 Fehler
```

Build: **0 Fehler / 0 Warnungen**.

## 2. Server-Lane (selbst synchron ausgeführt)

```
dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj
```

Ergebnis-Zeile (wörtlich aus der Konsolenausgabe):

```
Bestanden!   : Fehler:     0, erfolgreich:   617, übersprungen:     4, gesamt:   621, Dauer: 21 s - Softwareschmiede.StatusServer.Tests.dll (net11.0)
```

**617 bestanden / 0 fehlgeschlagen / 4 übersprungen / 621 gesamt** (Voriteration: 614/618;
+3 neue Tests: `RoundRobinOfWrongInstancesCannotBurnBudgetAndCompetentInstanceCanClaimAnytime`,
`RoundRobinRemainsFiniteWithTimeProgressionAndEscalatesPerOwner`, `RequeueFailedResetsOwnerBackoffs`).

Darunter läuft auch der additive-sichere Migrations-Guard
`ScmBackfillWatermarksMigrationTests.MigrationPreservesConnectionsAndAddsitiveColumnsOnly`
(verbietet `DROP TABLE`/`DROP COLUMN`/`DROP INDEX` im Migrationspfad) — bestanden.

## 3. Client-Lane (selbst synchron ausgeführt, kein `--no-build`)

```
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis-Zeile (wörtlich):

```
Bestanden!   : Fehler:     0, erfolgreich:  3882, übersprungen:     3, gesamt:  3885, Dauer: 7 m 4 s - Softwareschmiede.Tests.dll (net11.0)
```

**3882 bestanden / 0 fehlgeschlagen / 3 übersprungen / 3885 gesamt**.

Zwischenbefund der Iteration (ehrlich dokumentiert): Ein erster vollständiger Lauf zeigte
11 Fehler — 10× `PullRequestMonitoringServiceTests` und 1× `TaskDetailViewModelTests`
(jeweils `No service for type 'PluginActivationService' has been registered`): Die
Test-Harnesses dieser beiden Klassen bauen eigene DI-Container ohne die bisher nicht
benötigte Registrierung. Produktiv registriert war der Dienst bereits (`App.xaml.cs:391`).
Behoben durch die fehlenden Harness-Registrierungen; danach Volllauf vollständig grün.

## 4. Format-Gate

```
dotnet format Softwareschmiede.slnx --verify-no-changes
```

Exit-Code 0 ohne Ausgabe — **sauber**.

## 5. Migration

Name: **`20261222032312_ScmWorkOrderReleaseFairness`** — rein additiv: einziges
`CREATE TABLE ScmWorkOrderReleaseBackoffs` (Verbundschlüssel `WorkOrderId`/`Owner`,
`ReleaseCount`, `BackoffUntilUtc`, FK mit Cascade). Erzeugt per
`dotnet ef migrations add ScmWorkOrderReleaseFairness -p server/Softwareschmiede.StatusServer`.

Rollout-Sicherheit: Die Vorgänger-Migration `20261222020457_ScmWorkOrderReleaseFairness`
(mit den Einzelbesitzer-Spalten `LastReleaseOwner`/`ReleaseBackoffUntilUtc`) existierte nur
auf diesem unveröffentlichten Branch und wurde durch die Neuerstellung ersetzt — die
Spalten werden jetzt gar nicht erst erzeugt, statt sie per destruktivem `DROP COLUMN`
(EF/SQLite: Tabellen-Neuaufbau) wieder zu entfernen. Produktiv (1.86.0-rc.1) enthält
keine der beiden Varianten; die Migrationskette bleibt damit durchgehend additiv, was der
bestehende Migrations-Guard-Test auch erzwingt. Entwicklerdatenbanken, die die
Branch-Zwischenvariante bereits angewendet hatten, behalten allenfalls zwei ungenutzte
orphan-Spalten ohne jede Funktion — EF ignoriert überschüssige physische Spalten.

## 6. Fachliche Nachweise der Iteration (Testanker)

- **N1 Round-Robin:** `ScmWorkOrderStoreTests.RoundRobinOfWrongInstancesCannotBurnBudgetAndCompetentInstanceCanClaimAnytime`
  — zwei falsche Instanzen löschen ihre Sperrfristen nicht mehr gegenseitig; ohne
  Zeitverlauf stoppt der Versuchsverbrauch nach je einer Freigabe, die zuständige
  Instanz holt jederzeit ungedämpft ab und schließt ab.
- **N1 Endlichkeit:** `RoundRobinRemainsFiniteWithTimeProgressionAndEscalatesPerOwner`
  — Budget von exakt 8 Zustellungen bleibt garantiert endlich; Eskalation akkumuliert
  je Besitzer (`ReleaseCount`-Summe = 8 über zwei Instanzen).
- **N1 Requeue-Reset:** `RequeueFailedResetsOwnerBackoffs`.
- **N4 Classic-Aktivierung:** `IngestAsync_ShouldReleaseWithActivationDiagnosis_WhenProviderPluginDeactivated`
  u. a. in `SmartOrchestrationIngestionServiceTests`/`ScmWorkOrderEventIngestionServiceTests` laufen grün.
