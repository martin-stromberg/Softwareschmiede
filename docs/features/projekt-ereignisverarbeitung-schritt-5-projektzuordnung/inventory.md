# Bestandsaufnahme — Schritt 5: Projektzuordnung, Plugin-Auflösung, NotApplicable-Loop

Stand: 2026-12-22, Branch `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`.

Diese Bestandsaufnahme ergänzt die Projekt-Bestandsaufnahme unter `docs/projects/projekt-ereignisverarbeitung/inventory.md`; sie erhebt nur den für Schritt 5 relevanten Ist-Zustand erneut am aktuellen Branch. Detaildokumente:

- [Plugin-Auflösung und orchestrierte Starts](inventory/plugin-resolution.md)
- [NotApplicable-Loop, Server-State-Machine und Anwendersichtbarkeit](inventory/notapplicable-visibility.md)

## Kernbefunde in Kurzform

1. Der aktivierungs- und projektbewusste Resolver existiert bereits: `PluginSelectionService.ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync` (`src/Softwareschmiede/Application/Services/PluginSelectionService.cs:137`). Er implementiert exakt die geforderte Kette inklusive Aktivierung und bennent ignorierte Zuordnungen über `AiPluginResolution.IgnoredPluginPrefixes` (`PluginSelectionService.cs:425`).
2. Das smarte Ausführungs-Gateway nutzt diesen Resolver nicht: `OrchestrationExecutionGateway.StartOrRestartAsync` (`src/Softwareschmiede/Application/Services/IOrchestrationExecutionGateway.cs:54`) reicht `workItem.AiPluginPrefix` ohne Strict-Flag an `StartProcessAndCliAsync` bzw. `RestartCliAsync` weiter.
3. Der nicht-strikte Startpfad wählt über `ResolveDevelopmentAutomationPluginAsync` (`PluginSelectionService.cs:73`) projekt- und aktivierungsblind; die Copilot-Sondersortierung steht in `GetAiFallbackSortKey` (`PluginSelectionService.cs:410`).
4. Alle vier orchestrierten Startwerkzeuge laufen in `OrchestrationMcpToolService` über denselben Gateway-Aufruf: die drei Erzeugungspfade enden in `StartCreatedWorkItemAsync` (`OrchestrationMcpToolService.cs:764`), `start_cli` ruft direkt `TryStartExecutionAsync` (`OrchestrationMcpToolService.cs:808`). Eine Korrektur im Gateway plus Fehlerunterscheidung im MCP-Service deckt daher alle geforderten Werkzeuge sowie Erststart/Neustart ab.
5. `TryStartExecutionAsync` (`OrchestrationMcpToolService.cs:1015`) fängt jede `InvalidOperationException` und unterscheidet nicht zwischen „läuft bereits“, transientem Startfehler und Plugin-Konfiguration. Das ist die konkrete Maskierungsstelle für AK3.
6. `SmartOrchestrationIngestionService` löst Repositories kanonisch/providergeprüft auf. Kein Kandidat führt zu `SmartIngestionOutcome.NotApplicable` (`SmartOrchestrationIngestionService.cs:98-103`); Mehrfachzuordnung führt bereits zu `Failed` mit handlungsleitender Konfliktdiagnose (`SmartOrchestrationIngestionService.cs:105-117`).
7. `ScmSmartWorkOrderPullService` gibt `NotApplicable` per `claims/release` sofort wieder frei (`ScmSmartWorkOrderPullService.cs:335-359`). Serverseitig setzt `ScmWorkOrderStore.ReleaseAsync` nur zurück auf `Pending` — ausdrücklich ohne Versuchszählung (`server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:422-446`). Daraus entsteht der unbegrenzte Loop.
8. Die Server-State-Machine besitzt bereits eine endliche, sichtbare Fehlerendstrecke: `RecordFailureAsync` zählt Versuche und markiert nach `MaxAttempts = 8` terminal `Failed` (`ScmWorkOrderStore.cs:455-505`); endgültig fehlgeschlagene Aufträge werden seit Schritt 2 nicht mehr retentiongelöscht und sind in der Server-Administration sichtbar/requeuebar (`ScmWorkOrderStore.cs:507-609`).
9. Das Schritt-4-Sichtbarkeitsmuster ist vorhanden: `SmartOrchestrationRuntimeStatus` führt unabhängige, live aktualisierte Diagnosekategorien (`src/Softwareschmiede/Application/Services/SmartOrchestrationRuntimeStatus.cs`); die Einstellungen rendern sie als Laufzeitdiagnosezeilen (`src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs:601-638`).
10. Es sind keine neuen persistierten Client-Felder erforderlich, wenn die Sichtbarkeit dem vorhandenen Laufzeitstatus-Muster folgt und die Server-Endlichkeit über die vorhandene Attempt-/Failed-State-Machine erfolgt. Damit entfallen Backup- und EnumCoverage-Auslöser, sofern keine Vertrags-Enums erweitert werden.

## Wichtige Konsistenzbedingungen aus den gemergten Schritten 1–4

- Schritt 1: projektbezogener Smart-Schalter ist ein downstream deterministischer Filter; deaktivierte Projekte werden nicht durable aufgenommen, aber transportseitig als Completed abgeschlossen und im Audit vermerkt (`SmartOrchestrationIngestionService.cs:170-199`). Das ist der Konsistenzmaßstab für „kein Endlos-Retry bei deterministischer Ablehnung“.
- Schritt 2: Work-Orders sind reine Transportaufträge; endgültig fehlgeschlagene Aufträge bleiben sichtbar und administratorisch requeue-/dismissbar.
- Schritt 3: der smarte Pull ist fail-closed an das dedizierte Smart-Token und die Consumer-Art gebunden; kein klassischer Fallback.
- Schritt 4: durable Ereignisse werden nach Aufnahme vom Watchdog weiterverarbeitet; die Transportmeldung ist davon entkoppelt. Der Schritt-5-Eingriff darf diese Trennung nicht verwässern.
