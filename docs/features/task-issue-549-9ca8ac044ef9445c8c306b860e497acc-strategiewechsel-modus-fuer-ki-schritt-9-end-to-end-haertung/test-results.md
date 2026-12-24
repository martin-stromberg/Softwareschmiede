# Test Results — Schritt 9: End-to-End-Härtung

Stand: 2026-12-13, finaler Arbeitsstand vor dem Implementierungscommit.

## Ausführungsumgebung und Grundregeln

- Alle Testbefehle wurden synchron gestartet und bis zum Exit-Code abgewartet; kein Testlauf wurde bewusst in den Hintergrund gelegt.
- Für die Sandbox war bei allen App-Testläufen `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` gesetzt. Dadurch werden nur die bekannten, hier nicht isolierbaren ConPTY-E2E-Pfade sauber übersprungen; die regulären Unit-/Integrationsnachweise und der konsolidierte FlaUI-Orchestrierungstest laufen weiterhin real.
- Die Windows-Desktopsitzung war bei der finalen Ausführung eingabefähig. Der frühere Schritt-8-Umgebungsblocker des FlaUI-Tests besteht damit für diesen Lauf nicht mehr.
- Vor den Testläufen wurde die vollständige Lösung gebaut; `--no-build` wurde nicht verwendet.

## Build und statische Prüfung

| Prüfung | Ergebnis |
|---|---|
| `dotnet build Softwareschmiede.slnx` | **0 Fehler**, Build erfolgreich; 20 Warnungen |
| `dotnet format Softwareschmiede.slnx --verify-no-changes` | **sauber**, Exit 0 |
| `git diff --check` und `git diff --cached --check` | **sauber**, Exit 0 |

Die 20 Build-Warnungen sind die bereits bekannten NuGet-Sicherheitswarnungen der vorhandenen Identity-Pakete (`NU1902`/`NU1903`) sowie bestehende Compiler-/XML-Dokumentationswarnungen in Orchestrierungs-/SCM-Code aus früheren Schritten. Schritt 9 fügt keine neue Paketabhängigkeit hinzu; Details stehen in `license-check.md`.

## Testläufe des finalen Arbeitsstands

| Lane/Befehl | Ergebnis |
|---|---|
| Fokussierte Schritt-9-Tests: `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~OrchestrationRetentionServiceTests\|FullyQualifiedName~OrchestrationRetentionMigrationTests\|FullyQualifiedName~OrchestrationNonGoalArchitectureTests\|FullyQualifiedName~WorkItemServiceTests.ManualCompleteAndDelete_RemainAvailable_WhenSmartProcessingModeIsSelected"` | **7 bestanden, 0 fehlgeschlagen, 0 übersprungen** (3 s) |
| Stabile Lane: `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` | **3446 bestanden, 0 fehlgeschlagen, 3 übersprungen, gesamt 3449** (4 min 23 s) |
| Integrationstests: `dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj` | **474 bestanden, 0 fehlgeschlagen, 0 übersprungen** (1 min 15 s) |
| StatusServer-Tests: `dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` | **292 bestanden, 0 fehlgeschlagen, 0 übersprungen** (10 s) |
| Konsolidierter FlaUI-E2E: `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E"` mit Screenshot-Verzeichnis | **1 bestanden, 0 fehlgeschlagen, 0 übersprungen** (17 s) |

Die drei Übersprungenen der stabilen Lane sind die plattformbedingten Skipps `SystemShutdownServiceTests.ResolveShutdownCommand_Linux_RemainsUnchanged`, `SystemShutdownServiceTests.ResolveShutdownCommand_MacOS_RemainsUnchanged` und `WorkingDirectoryOpenServiceTests.Open_OnNotWindows_ThrowsPlatformNotSupportedException`. Sie sind keine Orchestrierungsfehler.

## Aufklärung des zwischenzeitlichen Stable-Lane-Fehlers

Der im früheren Arbeitsstand beobachtete Fehler **3444 bestanden / 1 fehlgeschlagen / 3 übersprungen** betraf konkret `SmartOrchestrationIngestionServiceTests.IngestAsync_ShouldKeepStreamWatermarkMonotonic` (`Expected watermark.LastServerSequence to be 7L, but found 5L`).

Ursache war kein zufälliger Timingfehler und keine Produktiv-Regression: Der Test erzeugte drei fachlich unterschiedliche Ereignisse mit derselben `DeliveryId` (`delivery-1`). Das ist im realen Vertrag keine zulässige Kombination — eine GitHub-Delivery-Kennung identifiziert genau eine Zustellung. Der neue retentionfeste Markerabgleich behandelte die späteren Aufträge daher korrekt als bereits verarbeitete Transportzustellung und die Sequenzmarke blieb erwartungsgemäß bei 5. Die Testdaten wurden auf eindeutige Delivery-IDs (`delivery-seq-5`, `delivery-seq-4`, `delivery-seq-7`) korrigiert.

Nachweise danach:

- dieselbe vollständige stabile Lane final **3446/0/3** grün,
- der konkrete Test zusätzlich dreimal hintereinander fokussiert ausgeführt: jeweils **1 bestanden, 0 fehlgeschlagen** (2 s je Lauf).

Damit ist der frühere Einzelfehler identifiziert, erklärt, korrigiert und nicht als ungeprüfte Flakiness gewertet.

## FlaUI-Nachweis und Sichtprüfung

Der konsolidierte Test `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` lief in der aktuellen eingabefähigen Windows-Sitzung real grün. Vor dem Lauf war `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR` auf das Schritt-9-Evidence-Verzeichnis gesetzt; die sieben Screenshots liegen unter:

`docs/features/task-issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-9-end-to-end-haertung/evidence/`

| Datei | Sichtgeprüfter Sollzustand |
|---|---|
| `orch-01-hidden-classic.png` | klassischer Modus ohne Orchestrierungs-Kachel |
| `orch-02-session-history.png` | aktive Kachel mit Sessionstatus und chronologischem Verlauf |
| `orch-03-intermediate-prompt.png` | Zwischenprompt-Eingabe/-Verlauf im aktiven Zustand |
| `orch-04-project-prompt.png` | projektbezogener Prompt und FIFO-Verlauf sichtbar |
| `orch-05-paused.png` | Status `Pausiert`, keine Datenverlustanzeige |
| `orch-06-resumed-batch.png` | nach Fortsetzen wieder aktiver Zustand mit nachgezogenem Batch |
| `orch-07-audit-filter.png` | Audit-Einsicht mit befülltem Freitextfilter `audit-tool-alpha` und Filteraktion |

Die Screenshots wurden als Kontaktblatt und der Audit-Ausschnitt zusätzlich einzeln sichtgeprüft. Die erwarteten Zustände sind erkennbar; es gibt keine Fehlerbanner oder leeren/gebrochenen UI-Bereich. Die kleinen Farbreste am äußersten linken Bildrand sind das bereits aus Schritt 8 bekannte Capture-Artefakt überlagernder Fremdfenster und liegen nicht im zentralen Orchestrierungsbereich.

Ein erster Filterversuch mit dem unnötig engen Namespace-Präfix `FullyQualifiedName~E2E_ProjectOrchestration.ProjectDetail...` traf keinen Test und wurde nicht als Testergebnis gewertet. Der oben dokumentierte Lauf verwendet den korrekten Methodenfilter und zählt.

## Abdeckung der Schritt-9-Nachweisgruppen

- **Retention:** `OrchestrationRetentionServiceTests` decken Audit-Retention (90 Tage), completed-event/Rohpayload-Retention (30 Tage, ausschließlich terminal abgeschlossene Datensätze) und verwaiste Session-Verzeichnisse (7 Tage inklusive Schutz aktiver/persistiert referenzierter Sessions) ab. `GitHubWebhookDeliveryRetentionServiceTests` deckt serverseitiges Payload-Scrubbing nach 30 Tagen unter Erhalt von Delivery-ID, Metadaten, SHA-256 und Trunkierungsflag ab.
- **Bestandsmigration:** `OrchestrationRetentionMigrationTests.Migration_BackfillsRetentionSafeMarkers_ForExistingDurableEvents` migriert eine echte SQLite-Datenbank zuerst auf den Stand vor der Retention-Migration, seedet eine durable Alt-Ereigniszeile und prüft nach dem Weitermigrieren die inhaltsfreie Backfill-Marke samt Feldgleichheit.
- **Retentionfester Neuverarbeitungsschutz:** Atomare Marker-Schreibung in `ProjectOrchestrationEventStoreTests.IngestAndRetention_KeepProcessedEventMarkerWithoutPayload`, klassischer Schutz in `ScmWorkOrderEventIngestionServiceTests.IngestAsync_ShouldNotReprocess_WhenOnlyRetentionSafeSmartMarkerRemains` und smarter idempotenter Abschluss in `SmartOrchestrationIngestionServiceTests.IngestAsync_ShouldCompleteIdempotently_WhenOnlyRetentionMarkerRemains`.
- **Nicht-Ziele:** `OrchestrationNonGoalArchitectureTests` verhindern Session-zu-Session-/Fremdsession-Oberflächen und anwendungseigene Langzeitkomprimierung architektonisch.
- **Manuelle Eingriffe:** `WorkItemServiceTests.ManualCompleteAndDelete_RemainAvailable_WhenSmartProcessingModeIsSelected` belegt manuellen Abschluss und Löschung im smarten Modus; Pausen-/Stopp-/Bestätigungs- und Konfliktverhalten sind zusätzlich der Matrix zugeordnet.
- **Recovery, Mischstände, Grenzen und manuelle Regressionen:** Die vollständige konsolidierte Zuordnung steht in `docs/projects/task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki/haertungs-und-abnahmematrix-schritt-9.md`. Diese Matrix verweist auf die konkreten bestehenden und neuen Tests statt sie hier ungenau zu duplizieren.

## Bekannte, nicht scope-erweiternd behandelte Punkte

- Die bekannten pre-existing flaky Tests außerhalb der Orchestrierung (`TerminalControlTests`, `BusyDuringPromptTurn`) wurden gemäß Scope-Ausschluss nicht verändert. In der finalen stabilen Lane trat kein Fehler auf.
- Die NU1902/NU1903-Identity-Warnungen bleiben bestehen; sie sind keine Lizenzbefunde und keine Schritt-9-Regression.
- Die MCP-/ACP-Zertifizierung gegen die reale Copilot CLI wurde in Schritt 1 bereits vollständig nachgewiesen; Schritt 9 wiederholt keinen externen Copilot-Zertifizierungslauf, sondern prüft die durable Härtung und Gesamtregression.

## Ergebnis

Alle für Schritt 9 ausgeführten Lanes sind im finalen Arbeitsstand grün, der FlaUI-Nachweis ist real erfolgt, Format- und Diff-Prüfung sind sauber. Diese Datei ist ein Ausführungsnachweis, keine unabhängige Abnahmeentscheidung.
