# Testergebnisse — Schritt 5: Projektzuordnung

Ausgeführt am: 2026-01-05  
Branch: `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`

## Gesamtergebnis

**Status: bestanden.** Voller Build fehlerfrei, stabile Client-Testlane vollständig grün, Server-Testlane vollständig grün, Format-Verify sauber. Alle Akzeptanzkriterien dieses Schritts sind lokal verifizierbar; eine externe Verifikation ist nicht Bestandteil der Schritt-AKs.

## Build

```text
dotnet build Softwareschmiede.slnx --no-restore
```

Ergebnis: **erfolgreich**, 0 Warnungen, 0 Fehler.

## Stabile Client-Testlane

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis: **bestanden** — 3873 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, 3876 gesamt, Dauer 7 min 5 s. Die drei Überspringungen sind plattformbedingte, bereits bekannte Skips ohne Bezug zu diesem Schritt. `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ist der für diese Sandbox vorgeschriebene Schalter.

Zusätzlich wurden die fokussierten neuen/geänderten Client-Tests vorab isoliert ausgeführt: **24 erfolgreich, 0 fehlgeschlagen**.

## Server-Testlane

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj
```

Ergebnis: **bestanden** — 609 erfolgreich, 0 fehlgeschlagen, 4 übersprungen, 613 gesamt, Dauer 20 s. Die Überspringungen sind die bewusst umgebungsabhängigen Live-GitHub-Protokolltests ohne Bezug zu diesem Schritt.

Zusätzlich wurden die fokussierten Pull-/Store-Tests vorab isoliert ausgeführt: **22 erfolgreich, 0 fehlgeschlagen**.

## Format-Gate

```text
dotnet format Softwareschmiede.slnx --verify-no-changes
```

Ergebnis: **sauber** (Exit-Code 0, keine Abweichungen).

## Abdeckung der Akzeptanzkriterien

| AK | Nachweis | Ergebnis |
|----|----------|----------|
| **AK1** Projekt-Default schlägt globale/Fallback-Präferenz; deaktivierte Plugins werden nicht gewählt | `OrchestrationExecutionGatewayTests.StartOrRestartAsync_DisabledTaskPlugin_UsesEnabledProjectDefault`; bestehende Kette zusätzlich durch `PluginSelectionServiceTests.ResolveEnabledPlugin_*` | bestanden |
| **AK2** Einheitliches Verhalten aller orchestrierten Startwerkzeuge sowie Erststart/Neustart im Klon | Zentrale Auflösung in `OrchestrationExecutionGateway.StartOrRestartAsync`; produktive `StrictOrchestratedWorkItemStarter`-Aufrufe beider `DevelopmentProcessService`-Pfade mit `strictPluginSelection: true`; gemeinsame MCP-Startbehandlung in `TryStartExecutionAsync` | bestanden |
| **AK3** Kein Endlos-Loop; endliche Behandlung mit anwendersichtbarem Vermerk | `ScmWorkOrderStoreTests.ReleaseIsOwnerBoundRetriesFinitelyAndTerminatesVisibly` belegt Zählung, sofortige Wiederabholbarkeit zwischen den Versuchen, terminalen `Failed`-Zustand nach 8 und keine erneute Zustellung; Endpunkttests der Pull-API laufen vollständig grün | bestanden |
| **AK3/AK5** Anwendersichtbarkeit nicht zugeordneter Ereignisse | `SmartOrchestrationIngestionServiceTests.IngestAsync_ShouldRelease_WhenRepositoryLocallyUnknown` prüft zusätzlich den Runtime-Vermerk; `SmartOrchestrationRuntimeStatusTests.AssignmentProblems_AreEventScopedVisibleAndClearIndividually` prüft Zählung, Anzeige und ereignisscharfes Löschen | bestanden |
| **AK5** Konfliktdiagnose bleibt handlungsleitend und Regressionsschutz besteht | `IngestAsync_ShouldFailWithConflictDiagnosis_WhenRepositoryAssignmentAmbiguous` weiterhin `Failed` statt `NotApplicable`, mit Mehrfachzuordnungsdiagnose und Runtime-Sichtbarkeit | bestanden |
| **AK3/AK5** Heilung nach erfolgreicher Zuordnung | `IngestAsync_ShouldClearAssignmentProblem_AfterSuccessfulUniqueAssignment` | bestanden |
| **Plugin-Fehler ohne Plugin** | `StartOrRestartAsync_NoEnabledPlugin_ThrowsBeforeProcessStart` belegt fail-closed ohne Prozessstart; `OrchestrationMcpToolServiceTests.StartCli_PluginConfigurationFailure_ReturnsDistinctError` belegt `PLUGIN_CONFIGURATION`, `retryable=false`, Fallback-Ketten-Detail und ignorierte Präfixe statt `ALREADY_ACTIVE` | bestanden |

## E2E/UI

Es wurde bewusst kein neuer FlaUI-Benutzerfluss geschaffen. Die neue Zuordnungsdiagnose erscheint als zusätzliche Zeile im bereits bestehenden Smart-Orchestrierungs-Laufzeitstatus der Einstellungen; Aufbau und Live-Aktualisierung sind durch die bestehenden Runtime-/ViewModel-Pfade abgedeckt. Die OS-Interface-Lane wurde für diesen Schritt nicht separat ausgeführt; die verbindliche stabile Lane ist vollständig grün.

## Umgebungshinweise

- Kein `Softwareschmiede.App.exe`-Prozess wurde beendet oder angefasst.
- Es entstanden keine Datenbankmigrationen, keine neuen persistierten Felder und keine Enum-Erweiterungen; Backup- und EnumCoverage-Querschnitte sind daher nicht betroffen.
