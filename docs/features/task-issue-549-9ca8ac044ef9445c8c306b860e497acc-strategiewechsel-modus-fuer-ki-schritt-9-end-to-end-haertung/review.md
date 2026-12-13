# Plan-Review — Schritt 9: End-to-End-Härtung

Stand: 2026-12-13

## Prüfumfang

Geprüft wurden `requirement.md`, `inventory.md`, `plan.md`, `plan-check.md`, die implementierten Produktiv- und Teständerungen sowie die konsolidierte Matrix `docs/projects/task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki/haertungs-und-abnahmematrix-schritt-9.md`.

Hinweis zur Ausführungsform: Diese Umgebung erlaubte dem Lifecycle-Agenten keine frischen Subagenten. Das Review wurde daher im selben Agenten, aber erst nach abgeschlossener Implementierung und erneutem Lesen der Artefakte/Codepfade durchgeführt; diese Einschränkung ist bereits in `plan-check.md` dokumentiert.

## Abgleich mit dem verbindlichen Plan

| Planpunkt | Ergebnis |
|---|---|
| App-Retention mit Audit 90 Tage, abgeschlossenen Ereignissen 30 Tage und verwaisten Sessiondaten 7 Tage | Erfüllt durch `OrchestrationRetentionService` (`src/Softwareschmiede/Application/Services/OrchestrationRetentionService.cs`) und Registrierung als Hosted Service in `src/Softwareschmiede.App/App.xaml.cs`. |
| Retentionfester Neuverarbeitungsschutz | Erfüllt durch `ProjectOrchestrationProcessedEventMarker`, atomare Marker-Aufnahme in `ProjectOrchestrationEventStore.IngestAsync`, Migration mit Backfill sowie klassische/smarte Dedup-Prüfungen. |
| Kontrolliertes Session-Ende räumt `COPILOT_HOME` best effort sofort, periodische Retention robust nach | Erfüllt. Während des Reviews wurde die Reihenfolge gehärtet: Das Verzeichnis wird erst entfernt, nachdem der kontrollierte Abschluss durable abgeschlossen ist (`ProjectOrchestrationSessionHost.cs`). |
| Serverseitige Webhook-Rohpayload-Retention | Erfüllt als Scrubben des Payload-Inhalts nach 30 Tagen unter Erhalt der inhaltsfreien Delivery-Zeile für Dedup/Wiederholungsschutz. Der Plan wurde an diese vertragskonforme Präzisierung angepasst, weil die Anforderung ausdrücklich nur die Rohpayloads befristet und der Deduplizierungsschutz nicht verloren gehen darf. |
| Recovery-/Mischstandsmatrix | Erfüllt; die Matrix ordnet die Szenarien konkreten Test-/Abnahmenachweisen der Schritte 1–9 zu und trifft keine eigene Abnahmeentscheidung. |
| Nicht-Ziel- und manuelle Regression | Erfüllt durch `OrchestrationNonGoalArchitectureTests` und `WorkItemServiceTests.ManualCompleteAndDelete_RemainAvailable_WhenSmartProcessingModeIsSelected` plus Verweis auf die vorhandenen MCP-/Abnahmetests. |
| Dokumentation/README/Release Notes/changes.log | Hilfe, README, Server-README, Release Notes und `changes.log` sind aktualisiert. |
| Vollständige Verifikation inklusive Integrationstests, StatusServer-Tests, Format und FlaUI-Bedingung | Abgeschlossen und in `test-results.md` mit exakten Zahlen dokumentiert: stabile Lane 3446/0/3, Integrationstests 474/0/0, StatusServer-Tests 292/0/0, Format sauber, konsolidierter FlaUI-E2E 1/1 grün mit sichtgeprüften Screenshots. |

## Festgestellte und bereits korrigierte Plan-/Architekturabweichungen

1. **SCM-neutrale Schicht war zunächst providerabhängig.** Die erste Umsetzung ließ `ScmWorkOrderRetentionBackgroundService` die GitHub-Rohpayload-Retention aufrufen. Der vorhandene Architekturtest `CentralScmWorkOrderManagementHasNoGitHubDependency` hat diese Verletzung korrekt gefunden. Korrektur: eigener `GitHubWebhookDeliveryRetentionBackgroundService` im GitHub-Namespace; der SCM-neutrale Dienst ist wieder providerfrei.
2. **Sofortiges Löschen des Sessionverzeichnisses war nicht ausreichend an den durable Commit gekoppelt.** Bei einem Fehler beim persistenten Abschluss des kontrollierten Übergangs hätte eine noch referenzierte SessionId auf ein bereits gelöschtes `COPILOT_HOME` zeigen können. Korrektur: `CompleteControlledCompletionAsync` meldet den durable abgeschlossenen Zustand; nur dann wird `DeleteSessionRootAfterControlledCompletion` ausgeführt.
3. **Event-Löschung läuft jetzt mengenbasiert.** `DeleteCompletedBeforeAsync` verwendet `ExecuteDeleteAsync`, statt große Payload-Zeilen erst vollständig in den Speicher zu laden. Das passt besser zum Härtungsziel bei langem Datenbestand.
4. **Sessiondaten-Retention ist kategorisch fehlerisoliert.** Persistenz-/Dateisystemfehler der Verzeichnisprüfung führen jetzt zu einem protokollierten Aussetzen dieser Kategorie statt die übrigen Retention-Pfade oder den nächsten Lauf zu beeinträchtigen.

## Bewertung

Der Plan wird durch die Implementierung inhaltlich abgedeckt. Es gibt keine bewusste Scope-Erweiterung: keine neue Endanwenderfunktion, kein PR-Ablehnen, kein klassischer Fallback und kein Eingriff in die bekannten pre-existing flaky Tests außerhalb der Orchestrierung.

**Status:** Plan-Review bestanden. Die zuvor offene Bedingung ist erfüllt: Die finalen Verifikationsläufe sind vollständig in `test-results.md` dokumentiert; die unabhängige Gesamtabnahme bleibt dennoch ausdrücklich dem Prüfer vorbehalten.
