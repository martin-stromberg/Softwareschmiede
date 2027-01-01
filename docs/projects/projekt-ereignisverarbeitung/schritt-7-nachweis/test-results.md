# Testergebnisse — Schritt 7: Orchestrierer-Batching

Ausgeführt am: 2026-12-22  
Branch: `projekt-ereignisverarbeitung-schritt-7-batching`  
Implementierungscommit: `218ea462` (`feat: schritt 7 fest begrenztes ereignis-sammelfenster`)  
Planungscommit: `a71b8227` (`plan: schritt 7 orchestrierer-batching`)

## Ergebnis

**Status: Lokal bestanden.** Voller Solution-Build fehlerfrei (0 Warnungen, 0 Fehler), fokussierte Host-Suite grün (23/23), stabile Client-Testlane vollständig grün (**3915 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, 3918 gesamt**) und Format-Verify sauber. Kein Push und kein Merge wurden ausgeführt.

## Produktive Designfestlegung

Der produktive Standard ist ein **festes, nicht gleitendes Sammelfenster von 2 Sekunden** (`ProjectOrchestrationSessionHost.DefaultEventBatchCollectionWindow`, `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:86`). Die Deadline wird am durable gespeicherten `IngestedUtc` des ältesten zustellbaren Pending-Ereignisses verankert; später eintreffende Ereignisse starten das Fenster nicht erneut.

Begründung:

- Der Pull-Takt beträgt 60 Sekunden; zwei Sekunden sind nur ca. 3,3 % dieses Takts und für die asynchrone Hintergrundautomatisierung nicht nennenswert spürbar.
- Der Wert ist groß genug, mehrere unmittelbar aufeinanderfolgende clientseitige Aufnahmeschritte eines Pull-Bursts einzusammeln.
- Das Fenster ist fest statt gleitend: Selbst ein anhaltender Ereignisstrom verzögert die erste Zustellung nicht über die Deadline hinaus; Folgeereignisse werden in späteren sequenzgetreuen Batches verarbeitet.
- Kontrollierter Abschluss/Recovery, ein bereits voller Batch und gealterter Backlog werden nicht zusätzlich verzögert.
- Es gibt keine neue Anwenderkonfiguration; die Injektion dient ausschließlich deterministischen Tests über Host/Manager/Harness.

## Build

```text
dotnet build Softwareschmiede.slnx
```

Ergebnis: **erfolgreich**, 0 Warnungen, 0 Fehler. Der Build wurde unmittelbar vor den Testläufen vollständig ausgeführt; es wurde nicht mit `--no-build` getestet.

## Fokussierte Orchestrierungs-Host-Suite

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface&FullyQualifiedName~ProjectOrchestrationSessionHostTests"
```

Ergebnis: **bestanden** — 23 erfolgreich, 0 fehlgeschlagen, 0 übersprungen, Dauer 25 s.

Die Suite enthält die neuen Schritt-7-Tests:

| Test | Nachweis |
|------|----------|
| `Session_AvailabilityDrivenBatching_ShouldDeliverFirstEvent_AsSingleEventBatch` (`ProjectOrchestrationSessionHostTests.cs:73`) | AK1-Diagnose: Mit kontrolliert injiziertem Fenster `Zero` wird das erste Ereignis bereits als Batch der Größe 1 zugestellt, bevor das zweite durable vorliegt; das zweite bildet einen getrennten Folgebatch. |
| `Session_ShouldCollectEventsArrivingDuringWindow_IntoSingleBatchPrompt` (`:102`) | AK2: Drei innerhalb des positiven Kurzfensters nacheinander aufgenommene Ereignisse erreichen den Orchestrierer in genau einem gemeinsamen Batch-Prompt in lokaler Sequenzreihenfolge. |
| `Session_ShouldDelaySingleFreshEvent_OnlyWithinBoundedCollectionWindow` (`:133`) | AK3: Ein einzelnes frisches Ereignis wird reell, aber nur innerhalb des kleinen injizierten Fensters zurückgehalten; der Nachweis nutzt durable `IngestedUtc`/`DeliveredUtc`-Zeitstempel statt fragiler Prozess-Wallclock allein. |
| `Session_ShouldNotDelayAgedPendingEvent_ForCollectionWindow` (`:170`) | AK3: Bereits gealterte vorgehaltene Arbeit (Backlog/Recovery/Pause/Neustart) wartet nicht erneut auf ein frisches Sammelfenster. |
| `Session_ShouldDeliverUserPromptBeforeEventBatch_WhenPromptArrivesDuringCollectionWindow` (`:215`) | Leitplanke 2: Ein während des Fensters eingehender Benutzer-Zwischenprompt wird vor dem Ereignisbatch zugestellt. |
| `DefaultEventBatchCollectionWindow_ShouldBeTwoSeconds` (`:251`) | Produktive Festlegung: Der Standard beträgt exakt zwei Sekunden. |

## Stabile Testlane (Client)

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis: **bestanden** — **3915 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, 3918 gesamt, Dauer 7 min 23 s**. Ein zweiter vollständiger Kontrolllauf nach unverändertem Codebestand bestätigte das Ergebnis mit denselben Zahlen (**3915/0/3/3918**, Dauer 7 min 14 s).

Die drei Übersprungenen sind die bereits bekannten plattformbedingten Skips ohne Schritt-7-Bezug (zwei Linux/macOS-Shutdown-Auflösungen sowie Nicht-Windows-Verzeichnisöffnung). `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ist der ausschließlich für diese Agentensandbox vorgeschriebene Schalter.

Die Lane schließt die bestehenden Regressionen mit ein:

- Dedupe und strikte, lückenlose lokale Sequenz: u. a. `Ingest_DeduplicatesSameEventKey_WithoutGap`, `LocalSequence_IsStrictlyMonotonicAndGapless_PerProject_AcrossRestarts` in `ProjectOrchestrationEventStoreTests`.
- 32-Ereignis-/1-MiB-Grenzen und Eigenbatch-Verhalten: u. a. `CreateDeliveryBatch_EnforcesMaximumOf32Events` sowie `Session_ShouldRespectBatchLimits_InSequenceOrder` (`ProjectOrchestrationSessionHostTests.cs:259`).
- Boundary-/Injection-Schutz und Regelwerk-vor-Daten-Platzierung: u. a. `BatchPrompt_ShouldUseFreshBoundaryTokenPerBatch` und `BatchPrompt_ShouldEmbedInjectionAttempts_OnlyAsData` in `OrchestrationPromptComposerTests`.
- Bereits vorgehaltene Mehrfachereignisse: `Session_ShouldDeliverMultipleEvents_AsSingleBatchPrompt` bleibt unverändert grün.
- Recovery, Pause, kontrollierter Abschluss, Turn-Sequenzierung und Session-Neuaufbau laufen unverändert in der Host-Suite mit.

## Format

```text
dotnet format Softwareschmiede.slnx --verify-no-changes
```

Ergebnis: **sauber** (Exit-Code 0, keine Abweichungen).

## Technischer Nachweis der Leitplanken

1. **Zwischenprompt-Vorrang:** Das Warten ist kein blindes `Task.Delay`. `WaitForEventBatchCollectionWindowIfNeededAsync` wartet weck- und abbruchempfindlich auf `_wake`; jede Rückkehr — durch Weckung oder Zeitablauf — führt zunächst zu einer erneuten vollständigen Bewertung. Erst diese Bewertung gibt die Batchbildung frei. Dadurch kann auch ein unmittelbar am Fensterende eingereihtes Benutzerprompt nicht hinter den Batch fallen (`ProjectOrchestrationSessionHost.cs:1046` und `:1077`).
2. **Nicht gleitend:** Die Deadline wird bei jeder Bewertung erneut vom durable `IngestedUtc` des ältesten Pending-Ereignisses abgeleitet. Es gibt keinen Neustart der Deadline bei späteren Ereignissen.
3. **Kein falscher Watchdog-Befund:** Das Warten beginnt nach der Session-Etablierung und vor dem Agenten-Turn. Es setzt weder die Turn- noch die Session-Etablierungs-Zeitmessung; der Watchdog bewertet weiterhin nur echte Turn-/Etablierungsdauern. Die positive Fensterdauer liegt zudem im Sekundenbereich weit unter den Minutenfristen.
4. **Kein Verlustpfad:** Das Fenster verändert keinen durable Status. Ereignisse bleiben bis zur transaktionalen Batchbildung `Pending`; Abbruch, Pause, Pluginwechsel, Neustart oder kontrollierter Abschluss nutzen unverändert den durable Bestand.
5. **Batch-Sicherheitsvertrag unverändert:** Die neue Snapshot-Abfrage (`ProjectOrchestrationEventStore.cs:162`) ist rein lesend. `CreateDeliveryBatchAsync` bleibt die einzige zustandsverändernde Batchbildung mit 32/1-MiB- und Sequenzregeln; `OrchestrationPromptComposer.BuildBatchPrompt` wurde nicht verändert.

## E2E/UI und reale externe Abnahme

Keine UI-/FlaUI-E2E-Neuabnahme erforderlich: Der Schritt erzeugt keinen neuen Benutzerfluss, keine Oberflächenänderung und keine externe Schnittstellenänderung. Das Nachweisniveau der Host-Integrationstests ist hier belastbar, weil sie echte SQLite-Persistenz, den echten Loopback-MCP-Server und die ACP-ehrliche Prompt-/Turn-Quittierung des Fake-Backends nutzen. Eine zusätzliche reale CLI-Abnahme ist nicht erforderlich, weil weder Backend-Start, Pluginvertrag noch Prompt-Layout geändert wurden; die reale CLI erhält lediglich später einen bereits intern korrekt gebildeten Batch-Prompt.

Die OS-Interface-Lane wurde nicht ausgeführt; sie ist in dieser Sandbox nicht Teil der stabilen Lane und der Schritt betrifft keinen OS-Interface-Pfad.

## Abhängigkeiten / Lizenzprüfung

Es wurden **keine neuen Pakete, Laufzeitabhängigkeiten oder externen Bibliotheken** hinzugefügt. Eine erneute Lizenzprüfung ist deshalb nicht erforderlich.

## Umgebungshinweise

- Kein `Softwareschmiede.App.exe`-Prozess wurde beendet oder angefasst.
- Kein Push und kein Merge wurden ausgeführt.
- Der produktive Aufruf des Session-Managers bleibt ohne expliziten Fensterwert; damit gilt der Host-Standard von zwei Sekunden. Das Test-Harness injiziert standardmäßig `TimeSpan.Zero`, damit die große Bestandssuite nicht künstlich um zwei Sekunden je Zustellung verlängert wird; die Schritt-7-Tests injizieren positive Kurzfenster ausdrücklich.
