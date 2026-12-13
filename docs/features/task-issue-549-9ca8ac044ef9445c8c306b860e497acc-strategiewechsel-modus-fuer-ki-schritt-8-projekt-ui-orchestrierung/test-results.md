# Test Results: Schritt 8 — Projekt-UI Orchestrierung

## Korrektur-Runde 1 (Abweichung aus acceptance-schritt-8.1.md)

**Abweichung:** Die 64-KiB-Ablehnung des Zwischenprompts war nicht testbelegt — kein direkter
Test von `ProjectOrchestrationUserPromptService.EnqueueAsync`, kein UI-Nachweis am
Zwischenprompt-Eingabefeld; der Harness-Kommentar „Ablehnungsregeln werden separat getestet"
war faktisch falsch.

### Behebung

1. **Neue direkte Tests** (`src/Softwareschmiede.Tests/Infrastructure/Orchestration/UserPromptEnqueueTests.cs`,
   5 Testmethoden, am echten Harness mit realem Manager/MCP-Server):
   - `EnqueueAsync_RejectsOversize_AndPersistsNothing` — 64 KiB + 1 Byte → `PromptTooLongException`
     mit verständlicher Meldung („64 KiB", „nicht gespeichert/abgeschnitten"), **kein** durable
     Datensatz (kein Trunkieren).
   - `EnqueueAsync_AcceptsExactly64KiB_WithoutTruncation` — Grenzfall exakt 64 KiB wird vollständig
     und unverkürzt durable aufgenommen (Rückgabe **und** persistierter Datensatz geprüft).
   - `EnqueueAsync_RejectsEmpty_PersistingNothing` — Leerablehnung.
   - `EnqueueAsync_RejectsInClassicMode` — Ablehnung außerhalb des smarten Modus.
   - `EnqueueAsync_RejectsWithoutAnySession` — verständliche Ablehnung ohne bestehende Session.
2. **Konsolidierter FlaUI-E2E erweitert** (`E2E_ProjectOrchestration.cs`, gleiche einzige
   Testmethode, kein zusätzlicher App-Lebenszyklus): Nach dem erfolgreichen Zwischenprompt wird
   eine 64-KiB+1-Eingabe in `IntermediatePromptInput` gesendet; die UI muss „64 KiB" verständlich
   im Hinweisfeld `OrchestrationOperationMessage` zeigen, die Datenbank darf keinen weiteren
   (trunkierten) Eintrag enthalten (Zähler bleibt 1, kein Eintrag mit dem übergroßen Text).
   Danach wird das Feld für die Folgeschritte geleert.
3. **Harness-Kommentar korrigiert** (`OrchestrationSessionHarness.IngestUserPromptAsync`):
   verweist nun konkret auf `UserPromptEnqueueTests` — die Aussage ist seit dieser Runde wahr.

### Testergebnisse

- Fokussiert: `dotnet test --filter "FullyQualifiedName~UserPromptEnqueueTests"` —
  **5 bestanden, 0 fehlgeschlagen, 0 übersprungen** (mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`).
- Stabile Lane: `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`
  (mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`) — **3436 bestanden, 0 fehlgeschlagen, 3 übersprungen
  (gesamt 3439), Dauer 4 m 34 s**.
- `dotnet format Softwareschmiede.slnx --verify-no-changes` — sauber (Exit 0).

### Einschränkung: FlaUI-Ausführung in dieser Sandbox aktuell nicht möglich

Der erweiterte konsolidierte E2E (`ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E`,
OsInterface-Lane) konnte hier **nicht ausgeführt** werden: Der Test scheitert bereits am allerersten
Schritt (Projektanlage, „New"-Button der Projektliste nicht innerhalb von 20 s auffindbar) —
**identisch auch auf dem unveränderten Baseline-Commit ohne diese Korrektur** (per `git stash`
verifiziert). Das App-Log der gestarteten Testinstanz zeigt eine sauber gestartete Anwendung
ohne Startup-Ausnahme; die Ursache ist die Fensterautomatisierung dieser Sandbox-Sitzung
(Foreground/UIA), nicht der Code. Die Erweiterung ist kompiliert und Bestandteil des Testbestands;
die Ausführung des FlaUI-Nachweises in einer interaktiven Sitzung steht noch aus.

## Ursprüngliche Implementierungsrunde (Schritt 8)

Siehe evidence/-Screenshots `orch-01` bis `orch-07` sowie die Abnahmedokumente
`acceptance-schritt-8*.md` im Projektverzeichnis; die dort dokumentierten Testergebnisse der
Implementierung (konsolidierter E2E, Host-Tests, Audit-/Session-Tests) bleiben unverändert gültig.
