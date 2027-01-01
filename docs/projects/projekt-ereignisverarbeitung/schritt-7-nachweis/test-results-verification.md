# Unabhängige Test-Verifikation — Schritt 7 Batching

**Prüfung:** unabhängig nachgemessen, ohne die vorhandene Nachweisdokumentation als gültig anzunehmen  
**Datum:** 2026-12-22  
**Branch:** `projekt-ereignisverarbeitung-schritt-7-batching`  
**HEAD:** `4c3d54a50254547490d45cd6704347f2c9a85696` (`4c3d54a5`, `docs: schritt 7 batching-nachweis und betriebsdoku`)  
**Ausgangszustand:** Zu Beginn der Verifikation war der Arbeitsbaum sauber; Branch und HEAD entsprachen exakt der Vorgabe.

## Kurzfazit

| Prüfpunkt | Unabhängiger Befund |
|---|---|
| Voller Build | **bestanden**, 0 Warnungen, 0 Fehler |
| Stabile Lane | **bestanden**: 3915 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, 3918 gesamt, Exit-Code 0 |
| Behauptung „zweimal“ | **nicht vollständig eigenständig reproduziert**: Ich habe die Lane einmal selbst vollständig gemessen; ein zweiter eigener 7-Minuten-Lauf wurde nicht ausgeführt. Der eine eigene Lauf bestätigt die Zahlen exakt, verifiziert aber nicht die Existenz zweier früherer Läufe. |
| Format-Gate | **sauber**, Exit-Code 0 |
| Sechs neue Tests | **alle Passed**, zusätzlich einzeln im TRX der fokussierten Host-Suite nachgewiesen |
| Neue Abhängigkeiten | **keine festgestellt**; siehe `license-check.md` |
| AK1-Diagnose | **echter Mechanismusbeleg im Sinne des formulierten AK1**, aber kein direkter Feldnachweis des realen Produktivtiming-Verhaltens |
| 2s-/Timing-Flake-Risiko | **geringes Restrisiko, nicht flake-frei**; die wichtigste echte Wall-Clock-Assertion ist im Kontext ausreichend toleriert |

## 1. Git-Status und HEAD

Gemessen:

```text
Branch: projekt-ereignisverarbeitung-schritt-7-batching
HEAD:   4c3d54a50254547490d45cd6704347f2c9a85696
Titel:  docs: schritt 7 batching-nachweis und betriebsdoku
```

Die Ausgangs-`git status --short --branch`-Anzeige enthielt außer der Branchzeile keine Einträge; die Verifikation startete also von einem sauberen Arbeitsbaum.

## 2. Voller Build

Ausgeführt:

```text
dotnet build Softwareschmiede.slnx
```

Gemessenes Ergebnis:

```text
Der Buildvorgang wurde erfolgreich ausgeführt.
    0 Warnung(en)
    0 Fehler

Verstrichene Zeit 00:00:08.05
```

Exit-Code: **0**. Die Behauptung „Build 0/0“ wird bestätigt.

## 3. Stabile Lane

Ausgeführt exakt ohne `--no-build` und mit dem vorgeschriebenen Sandbox-Schalter:

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Gemessenes Ergebnis:

```text
Bestanden!   : Fehler:     0, erfolgreich:  3915, übersprungen:     3, gesamt:  3918, Dauer: 7 m 9 s - Softwareschmiede.Tests.dll (net11.0)
```

Exit-Code: **0**. Die drei beobachteten Skips waren:

1. `Softwareschmiede.Tests.Infrastructure.Services.SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged`
2. `Softwareschmiede.Tests.Infrastructure.Services.SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged`
3. `Softwareschmiede.Tests.Application.Services.WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException`

Damit bestätigt der eigene Lauf die Zahlen **3915/0/3/3918** exakt. Die Zusatzbehauptung, dies sei bereits zweimal so gelaufen, wurde hier nicht durch zwei eigene Wiederholungsläufe verifiziert.

### Ausführungsmodus / ehrlicher Hinweis zur Synchronizität

Der Befehl wurde nicht absichtlich als Hintergrundlauf gestartet und nicht mit `timeout=0` oder einer bewussten Background-Option abgesetzt. Die verwendete Werkzeug-Harness stufte den outputarmen Prozess jedoch nach wenigen Sekunden automatisch in einen weiterhin überwachten Hintergrundprozess um. Ich habe denselben Prozess ohne Turn-Ende und ohne parallelen Build/Testeingriff bis zum gemessenen Exit-Code 0 weiter überwacht. Der Testlauf wurde also nicht verwaist und nicht abgebrochen; die Aussage „kein `--no-build`“ gilt vollständig.

## 4. Format-Gate

Ausgeführt:

```text
dotnet format Softwareschmiede.slnx --verify-no-changes
```

Gemessener Exit-Code: **0**. Es gab keine Ausgabe und keine gemeldeten Abweichungen. Die Behauptung „Format sauber“ wird bestätigt.

## 5. Einzelnachweis der sechs neuen Tests

Zusätzlich zur vollständigen stabilen Lane wurde die Host-Suite mit TRX-Logger erneut ohne `--no-build` ausgeführt:

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface&FullyQualifiedName~ProjectOrchestrationSessionHostTests" --logger "trx;LogFileName=schritt7-hostsuite-verification.trx"
```

Ergebnis der fokussierten Suite: **23 erfolgreich, 0 fehlgeschlagen, 0 übersprungen, 23 gesamt, Dauer 23 s, Exit-Code 0**.

Die sechs in Commit `218ea462` neu hinzugekommenen Tests wurden im TRX einzeln gefunden; alle hatten `outcome="Passed"`:

| Test | Quelle | TRX-Outcome | TRX-Gesamtdauer* |
|---|---:|---:|---:|
| `Session_AvailabilityDrivenBatching_ShouldDeliverFirstEvent_AsSingleEventBatch` | `src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationSessionHostTests.cs:73` | Passed | 0,398 s |
| `Session_ShouldCollectEventsArrivingDuringWindow_IntoSingleBatchPrompt` | `:102` | Passed | 0,974 s |
| `Session_ShouldDelaySingleFreshEvent_OnlyWithinBoundedCollectionWindow` | `:133` | Passed | 1,227 s |
| `Session_ShouldNotDelayAgedPendingEvent_ForCollectionWindow` | `:170` | Passed | 0,613 s |
| `Session_ShouldDeliverUserPromptBeforeEventBatch_WhenPromptArrivesDuringCollectionWindow` | `:215` | Passed | 0,882 s |
| `DefaultEventBatchCollectionWindow_ShouldBeTwoSeconds` | `:251` | Passed | 0,001 s |

\* Die TRX-Dauer ist die jeweilige Gesamttestdauer inklusive Aufbau/Warmup/Warten, nicht isoliert die im Test gemessene Zustelllatenz.

## 6. Inhaltliche Bewertung der sechs Tests

### 6.1 AK1-Diagnose: echter Mechanismusbeleg, aber kein Feldnachweis

`Session_AvailabilityDrivenBatching_ShouldDeliverFirstEvent_AsSingleEventBatch` (`ProjectOrchestrationSessionHostTests.cs:73`) arbeitet so:

- Das Harness erhält ausdrücklich `eventBatchCollectionWindow: TimeSpan.Zero` (`:75`).
- Das erste Ereignis wird ingestiert und der Host benachrichtigt (`:77–78`).
- Der Test wartet, bis ein Batch-Prompt mit genau diesem ersten Ereignis im Fake-ACP-Backend tatsächlich sichtbar ist (`:79–81`).
- Erst danach wird das zweite Ereignis durable ingestiert (`:83–86`).
- Am Ende werden genau zwei getrennte Batch-Prompts erwartet; der erste enthält nur Ereignis eins, der zweite nur Ereignis zwei (`:91–95`).

**Positive Bewertung:** Das ist kein Schein- oder Konstantentest. Die kausale Ordnung ist real erzwungen: Die erste Batchbildung ist nachweislich bereits erfolgt, bevor das zweite Ereignis überhaupt durable existiert. Der Test liest die tatsächlich aufgezeichneten Prompts des Backends und prüft ihren Inhalt. Dafür nutzt er das Host-Harness mit echter SQLite-Persistenz und echter sequenzierter Host-Verarbeitung. Als kontrollierte Reproduktion der alten, rein verfügbarkeitsgetriebenen Auslöseordnung ist der Test belastbar.

**Grenze des Belegs:** `TimeSpan.Zero` ist eine semantische Simulation der alten Betriebsweise in der neuen Implementierung, nicht die Ausführung des alten Produktivbinärs. Der Test erzwingt die kritische Reihenfolge außerdem deterministisch durch Warten; er misst nicht den natürlichen Race des echten Pull-Service mit Netzwerk, JSON-Normalisierung und mehreren Aufträgen. Er beweist daher:

- **ja:** Wenn die Zustellung rein verfügbarkeitsgetrieben nach dem ersten durable Ereignis startet, entsteht ein Singleton-Batch, bevor ein kurz danach folgendes Ereignis eingeschrieben ist; der Folgeevent landet zwangsläufig in einem zweiten Batch.
- **nein bzw. nur indirekt:** nicht, wie häufig oder in welchen realen Pull-Bursts dieser Race im Produktivbetrieb tatsächlich auftrat.

**Urteil:** Für das im Requirement/Plan definierte AK1/AS1 ist das ein echter und ausreichender Diagnose-Test. Er ist ein mechanischer Kausalbeleg, aber kein direkter empirischer Feldnachweis des früheren Produktivtimings. Diese Unterscheidung sollte nicht verwischt werden.

### 6.2 AK2-Bursttest: implizit zeitabhängig, aber mit vertretbarer Reserve

`Session_ShouldCollectEventsArrivingDuringWindow_IntoSingleBatchPrompt` (`:102`) nutzt ein 700-ms-Fenster und legt die drei Ereignisse mit zwei `Task.Delay(80)`-Schritten an (`:104–113`). Es gibt keine direkte Timing-Assertion; entscheidend ist das Ergebnis: genau ein Batch mit allen drei Ereignissen in Sequenzreihenfolge (`:119–125`).

Die implizite zeitliche Abhängigkeit bleibt: Wenn der Testprozess zwischen erstem und drittem Ingest um mehr als die verbleibenden grob 500 ms über das Fensterende hinaus gestoppt wird, kann der erste Batch bereits vor dem dritten Ereignis gebildet werden. Das ist theoretisch flaky. Die Reserve ist aber nicht winzig, und die Testassembly ist vollständig sequenziell konfiguriert (`src/Softwareschmiede.Tests/AssemblyInfo.cs:7`, `ParallelMode.None`); es gibt keine interne parallele Xunit-Konkurrenz in dieser Suite. Unter normaler CI-/Lokal-Last ist das Risiko daher gering, unter extremer Scheduler-/IO-Überlastung nicht null.

### 6.3 Begrenztes Einzelereignis: gut gegen Flakes designed

`Session_ShouldDelaySingleFreshEvent_OnlyWithinBoundedCollectionWindow` (`:133`) verwendet ein 450-ms-Fenster und vergleicht durable `DeliveredUtc - IngestedUtc` (`:153–162`):

- Untergrenze: mindestens 350 ms (`:159`) — 100 ms unterhalb des Sollfensters.
- Obergrenze: weniger als 4 s (`:161`) — sehr großzügig.
- Warmup verhindert, dass der einmalige Sessionaufbau die Messung dominiert (`:139–145`).

Das ist deutlich robuster als eine naive „muss fast exakt 450 ms dauern“-Assertion. Die 100-ms-Untergrenztoleranz ist gegenüber normaler Windows-Timerauflösung ausreichend; die 4-s-Obergrenze lässt erhebliche Scheduler- und DB-Latenz zu. Restrisiko bleiben Systemzeitkorrekturen oder extreme Hänge, aber das ist hier kein auffällig fragiler Timing-Test.

### 6.4 Der eigentliche 2s-Fenster-/Backlog-Test: echte Wall-Clock-Assertion, aber ausreichend toleriert

`Session_ShouldNotDelayAgedPendingEvent_ForCollectionWindow` (`:170`) ist der kritischste Timing-Test:

- Fenster: 2 Sekunden (`:172`).
- Das Ereignis wird künstlich auf `UtcNow - 10 s` gealtert (`:191–199`).
- Danach wird mit `DateTimeOffset.UtcNow` die reale Zeit bis zur Sichtbarkeit des Batch-Prompts gemessen (`:201–206`).
- Assert: `< 1500 ms` (`:207`).

**Warum das grundsätzlich flaky-anfällig ist:** Es ist eine echte Wall-Clock-Obergrenze in einem asynchronen System. Threadpool-Scheduling, SQLite-IO, Prozesslast oder eine extreme Systemzeitkorrektur können die gemessene Dauer erhöhen. Solche Tests sind nie vollständig flake-frei.

**Warum das Risiko hier dennoch gering ist:**

1. Die korrekte Implementierung soll für gealterten Backlog **gar nicht** warten. Der Erwartungspfad liegt eher bei zehn bis wenigen hundert Millisekunden als nahe 1,5 s.
2. Der Test macht vorher ein Warmup; Sessionstart/ACP-Handshake werden nicht mitgemessen (`:176–189`).
3. Die Schwelle liegt 500 ms unterhalb des zu widerlegenden vollen 2-s-Fensters und zugleich typischerweise um mehr als eine Größenordnung über dem korrekten Pfad.
4. Xunit-Parallelisierung ist assemblyweit deaktiviert (`AssemblyInfo.cs:7`). Die Suite erzeugt also nicht selbst zusätzliche parallele Last.
5. Der Polling-Abstand des Harness ist nur 40 ms (`OrchestrationSessionHarness.cs:281–300`) und erklärt keine nennenswerte zusätzliche Latenz.

**Urteil:** Die Toleranz ist in diesem Kontext ausreichend; ich stufe den Test als **geringes Rest-Flake-Risiko**, nicht als klassische Hochrisiko-Flake ein. Er ist aber nicht ideal: `Stopwatch` wäre gegenüber `DateTimeOffset.UtcNow` die bessere monotone Messquelle, und selbst damit bliebe ein rein schedulerbedingtes Restrisiko. Eine völlig zeitmessungsfreie Kausalitätsinstrumentierung wäre robuster, aber deutlich komplexer. Die jetzige Lösung ist vertretbar und nicht als fahrlässig flaky zu beanstanden.

### 6.5 Zwischenprompt während des Fensters: gute Leitplanke, geringes Timingrisiko

`Session_ShouldDeliverUserPromptBeforeEventBatch_WhenPromptArrivesDuringCollectionWindow` (`:215`) nutzt ein 600-ms-Fenster, reiht nach etwa 80 ms einen Benutzer-Zwischenprompt ein (`:217–222`) und prüft schließlich die beobachtete Prompt-Reihenfolge (`:238–244`). Das ist inhaltlich eine starke Leitplanke, weil nicht nur Statuswerte, sondern die tatsächliche Backend-Promptfolge verglichen wird.

Das Timingrisiko ist gering: Der Zwischenprompt sollte deutlich vor Ablauf des 600-ms-Fensters eingehen. Selbst wenn die 80-ms-Verzögerung stark schwankt, bleibt normalerweise erhebliche Reserve. Erst extreme Stalls von mehreren hundert Millisekunden könnten das Ergebnis gefährden.

### 6.6 Produktiver 2-s-Standard: korrekt belegt

`DefaultEventBatchCollectionWindow_ShouldBeTwoSeconds` (`:251`) prüft exakt den produktiven Konstantwert. Der Produktivcode bestätigt denselben Wert an `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:86`:

```csharp
public static readonly TimeSpan DefaultEventBatchCollectionWindow = TimeSpan.FromSeconds(2);
```

Die Implementierung verankert die Restdauer am durable `OldestIngestedUtc` (`ProjectOrchestrationSessionHost.cs:1095`) und wartet weckempfindlich mit `_wake.WaitAsync(remaining, ct)` (`:1104`). Das ist konsistent mit der dokumentierten nicht gleitenden Deadline.

## 7. Abhängigkeiten und Lizenz

Die Kurzverifikation ist in `license-check.md` dokumentiert. Ergebnis: Im Diff von Schritt 6 nach HEAD wurden keine Projekt-/Paketmanifeste geändert und keine dependency-relevanten Zeilen hinzugefügt. **Keine neue Abhängigkeit, keine neue Lizenzprüfung erforderlich.**

## 8. Prozess- und Sicherheitsrestriktionen

- Es wurde **kein** `Softwareschmiede.App.exe`-Prozess beendet, angegriffen oder zum Auflösen eines Locks manipuliert.
- Es wurde kein Push, Merge oder Commit ausgeführt.
- Es wurde kein `--no-build` verwendet.
- Die OS-Interface-Lane wurde nicht ausgeführt; sie war nicht Gegenstand dieser Verifikation.

## Gesamturteil

Die zentralen numerischen Behauptungen werden durch eigene Messung bestätigt: voller Build 0/0, stabile Lane einmal selbst gemessen mit exakt 3915/0/3/3918 und Exit-Code 0, Format-Gate Exit-Code 0, sechs neue Tests einzeln Passed, keine neuen Abhängigkeiten.

Die einzige nicht vollständig eigenständig reproduzierte Teilbehauptung ist das Wort „zweimal“ bei der stabilen Lane: Ich habe nur einen eigenen Vollauf durchgeführt. Inhaltlich ist der AK1-Test ein echter, sauber kontrollierter Mechanismusbeleg, aber kein direkter Beleg des natürlichen Produktiv-Race in situ. Die Timing-Tests sind erkennbar gegen Flakes gehärtet; insbesondere der 2-s-Backlog-Test besitzt eine echte Wall-Clock-Obergrenze, ist jedoch wegen Warmup, sequenzieller Xunit-Ausführung und großzügiger 1,5-s-Toleranz nur mit geringem Restrisiko behaftet.
