# Testergebnisse — Schritt 5: Projektzuordnung (nach Review-Nachbesserung)

Ausgeführt am: 2026-01-05 (Erstimplementierung) bzw. nach der Review-Iteration final verifiziert.
Branch: `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`

## Gesamtergebnis

**Status: bestanden.** Voller Build fehlerfrei, stabile Client-Testlane vollständig grün, Server-Testlane vollständig grün, Format-Verify sauber. Alle Akzeptanzkriterien dieses Schritts sind lokal verifizierbar; eine externe Verifikation ist nicht Bestandteil der Schritt-AKs.

Diese Nachweisdokumentation beschreibt den Stand **nach** der Nachbesserung der Befunde aus `review.md`, `review-code.md` und `review-usability.md`. Gegenüber der Erstimplementierung (HEAD `e4916c00`) haben sich die Server-Zähl-/Fairnesssemantik, die SCM-Plugin-Auflösung, die MCP-Fehlerklassifikation, die Zuordnungsdiagnose und die Dokumentation geändert; es existiert jetzt eine Server-Migration (`ScmWorkOrderReleaseFairness`).

## Build

```text
dotnet build Softwareschmiede.slnx
```

Ergebnis: **erfolgreich**, 0 Warnungen, 0 Fehler (vollständiger Projektgraph inklusive App, Server und beider Testprojekte; der Build ist Bestandteil jeder `dotnet test`-Ausführung unten und lief dort fehlerfrei durch).

## Stabile Client-Testlane

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis (finaler Quellstand): **bestanden** — 3882 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, 3885 gesamt, Dauer ca. 7 min. Die drei Überspringungen sind plattformbedingte, bereits bekannte Skips ohne Bezug zu diesem Schritt. `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ist der für diese Sandbox vorgeschriebene Schalter.

## Server-Testlane

```text
dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj
```

Ergebnis (finaler Quellstand): **bestanden** — 614 erfolgreich, 0 fehlgeschlagen, 4 übersprungen, 618 gesamt, Dauer 21 s. Die Überspringungen sind die bewusst umgebungsabhängigen Live-GitHub-Protokolltests ohne Bezug zu diesem Schritt.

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
| **AK3** `PLUGIN_CONFIGURATION` statt `ALREADY_ACTIVE`-Maskierung | `OrchestrationMcpToolServiceTests.StartCli_PluginConfigurationFailure_ReturnsDistinctError`, `StartIssueTask_PluginConfigurationFailure_ReturnsDistinctError` sowie die nachgebesserten `StartPullRequestTask_PluginConfigurationFailure_ReturnsDistinctError` und `StartSecurityIssueTask_PluginConfigurationFailure_ReturnsDistinctError` — damit sind alle vier Startwerkzeuge vertragstestgesichert. Die Strict-Nachprüfung wirft typisiert (`PluginConfigurationException`); generische `InvalidOperationException` wird nur noch bei nachgewiesener laufender Ausführung als `ALREADY_ACTIVE` gemeldet, sonst als ehrlicher `START_FAILED` | bestanden |
| **AK4** Kein Endlos-Loop; endliche, faire und crash-sichere Behandlung | `ScmWorkOrderStoreTests.ReleaseIsOwnerBoundRetriesFinitelyAndTerminatesVisibly` (Zählung, Eigenbedämpfung des releasenden Owners, terminaler `Failed`-Zustand, keine erneute Zustellung), `LeaseTakeoverCountsLostDeliveriesAndTerminatesCrashLoop` (verlorene Zustellungen nach Lease-Ablauf zählen; nach insgesamt acht Zustellungen wird die Übernahme terminal verweigert statt eine neunte zuzustellen), `ReleaseCountingAppliesEquallyToClassicAndSmartOrders` (consumerübergreifend gleiche Endlichkeit bei strikter Bestandstrennung) sowie die HTTP-Kette in `ScmWorkOrderPullEndpointTests_ReleaseLifecycle` (Release bis zum terminalen Zustand über HTTP, anschließender Admin-Requeue mit wiederhergestellter Zustellung, Dämpfung desselben Owners über HTTP) | bestanden |
| **AK5** Anwendersichtbarkeit nicht zugeordneter Ereignisse inklusive Provider-Plugin-Aktivierung | `SmartOrchestrationIngestionServiceTests.IngestAsync_ShouldRelease_WhenRepositoryLocallyUnknown` (Runtime-Vermerk), deaktivierte Provider-Plugins werden nicht mehr verwendet, sondern mit Anzeigenamen und Aktivierungsanleitung gemeldet (`plugins.enabled.<prefix>=false`-Gegenprobe); `SmartOrchestrationRuntimeStatusTests` belegen Zählung, Anzeige, ereignisscharfes Löschen und die harte Begrenzung/Verdrängung des Problemspeichers | bestanden |
| **AK5** Konfliktdiagnose bleibt handlungsleitend und Regressionsschutz besteht | `IngestAsync_ShouldFailWithConflictDiagnosis_WhenRepositoryAssignmentAmbiguous` weiterhin `Failed` statt `NotApplicable`, mit Mehrfachzuordnungsdiagnose und Runtime-Sichtbarkeit | bestanden |
| **AK5** Heilung nach erfolgreicher Zuordnung | `IngestAsync_ShouldClearAssignmentProblem_AfterSuccessfulUniqueAssignment`; zusätzlich verweisen Meldungen und Anwenderhilfe nach terminalem serverseitigem Fehlerzustand verbindlich auf den erforderlichen Admin-Requeue | bestanden |
| **Plugin-Fehler ohne Plugin** | `StartOrRestartAsync_NoEnabledPlugin_ThrowsBeforeProcessStart` belegt fail-closed ohne Prozessstart; `PLUGIN_CONFIGURATION` trägt `retryable=false` und die ignorierten Präfixe | bestanden |

## Nachgebesserte Review-Befunde (Auswahl der Nachweise)

- **Release-Fairness (kritisch):** Der releasende Owner wird gestaffelt (30 s → 2 min → 10 min → 30 min, mit Jitter, gedeckelt auf 1 h) für die erneute eigene Reservierung gesperrt; andere Instanzen bleiben ohne Zusatzverzögerung sofort berechtigt (`ReleaseIsOwnerBoundRetriesFinitelyAndTerminatesVisibly`, `ReleaseDampening_SameOwnerCannotImmediatelyReclaim_OverHttp`).
- **Crash-Endlichkeit (mittel):** Lease-Übernahmen nach Ablauf zählen die zuvor verlorene Zustellung genau einmal; gültige eigene Verlängerungen und die erste Pending-Reservierung zählen nicht (`LeaseTakeoverCountsLostDeliveriesAndTerminatesCrashLoop`).
- **`NextAttemptUtc`-Endzustandskonsistenz (minor):** Terminal über Release oder Lease-Verlust ist `NextAttemptUtc` ausdrücklich `NULL` wie im Failure-Pfad.
- **Deaktivierte SCM-Plugins (hoch):** Ingestion und MCP-Repositoryauflösung verwenden `PluginActivationService.GetEnabledSourceCodeManagementPluginsAsync`; deaktivierte Plugins werden mit Anzeigenamen und realer Aktion („aktivieren/einrichten") gemeldet statt weiterverwendet.
- **v1-Vertrag (wichtig):** Das Übertragungsformat bleibt kompatibel; die Vertragskommentare beschreiben die reale Zähl-/Dämpfungssemantik, und die Release-Antwort trägt das additive, für Altclients ignorable Feld `orderStatus`.

## E2E/UI

Es wurde bewusst kein neuer FlaUI-Benutzerfluss geschaffen. Die Zuordnungsdiagnose erscheint als zusätzliche Zeile im bereits bestehenden Smart-Orchestrierungs-Laufzeitstatus der Einstellungen; Aufbau und Live-Aktualisierung sind durch die bestehenden Runtime-/ViewModel-Pfade abgedeckt. Die OS-Interface-Lane wurde für diesen Schritt nicht separat ausgeführt; die verbindliche stabile Lane ist vollständig grün.

## Umgebungshinweise

- Kein `Softwareschmiede.App.exe`-Prozess wurde beendet oder angefasst.
- Es entsteht genau eine Server-Migration (`20261222020457_ScmWorkOrderReleaseFairness`) mit den beiden operativen Spalten `LastReleaseOwner` und `ReleaseBackoffUntilUtc` auf `ScmWorkOrders`; die EF-Konfiguration begrenzt die Owner-Länge und nutzt denselben Unix-ms-Konverter wie die übrigen Zeitfelder. Clientseitig entstehen keine neuen persistierten Felder und keine Enum-Erweiterungen; Backup- und EnumCoverage-Querschnitte sind nicht betroffen.
- Bekannte, dokumentierte Restbegrenzungen: Die Release-Dämpfung gilt exakt pro Owner-String, weil der Server keine Instanzregistrierung kennt; mehrere verschiedene falsch zuständige Instanzen können das Versuchsbudget weiterhin gemeinsam verbrauchen (in `docs/help/status-webseite/ablauf-technisch.md` dokumentiert). Der Zuordnungs-Problemspeicher der App ist flüchtig und auf 50 Einträge begrenzt; nach einem App-Neustart bei bereits terminalem serverseitigem Auftrag entsteht die App-Meldung nicht erneut — der terminale Zustand bleibt in der Server-Administration sichtbar und requeue-fähig.
