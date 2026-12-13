# Vertragsentscheidungen und Service-Wiederverwendung – Schritt 5

Verbindliche Dokumentation, dass mutierende MCP-Werkzeuge dieselben bereichsbezogenen
Services und Sperren wie die manuellen UI-Pfade nutzen (Projektplan Schritt 5).

## Wiederverwendete manuelle Pfade

| Werkzeug | Wiederverwendeter Pfad | Begründung |
|---|---|---|
| `start_issue_task` | `WorkItemService.CreateFromIssueEventAsync` (kanonischer Dedup-Schlüssel via `ScmEventTaskResolver.IssueSourceKey`, identisch zur SCM-Ereignisanlage) + `DevelopmentProcessService.StartProcessAndCliAsync` über `IOrchestrationExecutionGateway` | Keine parallele Anlage-/Startlogik; Dedupe und Startserialisierung (`ScmTaskCoordinator.Shared`) greifen wie im UI-Pfad |
| `start_security_issue_task` | `IScmAlertProvider.GetAlertsAsync` → `IIssueCreateProvider.CanCreateIssueAsync`/`CreateIssueAsync` → `WorkItemService.CreateFromAlertAsync` — dieselbe Dependabot→Alert→Issue-Domänenabbildung wie `ProjectDetailViewModel` (beide Wege nutzen denselben gemeinsamen Mapping-Code `AlertIssueCreateMapping`); Dedupe über `GetByAlertSourceKeyAsync` wie im UI-Pfad | Vollständige Domänenabbildung ohne eigene Parallelimplementierung |
| `start_pull_request_task` | `WorkItemService.CreateFromPullRequestAsync` mit `ScmRepositoryContext` | Dieselben Fachprüfungen (Quell-Branch, Repository-Kontext, Duplikat) wie im UI-Pfad |
| `start_cli` | `DevelopmentProcessService.StartProcessAndCliAsync` über Gateway; der Service selbst fällt bei vorhandenem Klon kontrolliert auf `RestartCliAsync` zurück | Start-/Reaktivierungssemantik inklusive Pausen- und Abschluss-Guard unverändert |
| `stop_cli` | `AiExecutionService.StopCliAsync` über Gateway | Idempotenter Stopp wie in der UI |
| `complete_work_item` | `DevelopmentProcessService.CompleteAsync` über Gateway (inkl. offene-To-do-Fachprüfung des `WorkItemService.CompleteAsync`) | Abschlussregeln bleiben zentral |
| `set_project_pause` | `ProjectOrchestrationService.SetPausedAsync` (um befristete Pause erweitert) | Pause ist projektbezogen und zerstört keine laufende Verarbeitung |
| `send_prompt` | `AiExecutionService.GetCliSession` + `ICliSession.WritePromptAsync` über Gateway | Unmittelbare Zustellung wie im manuellen Prompt-Pfad |

## Gateway-Entscheidung

`IOrchestrationExecutionGateway` ist eine schmale Adapterfassade über die bestehenden Services
(`DevelopmentProcessService`, `AiExecutionService`, `PromptScheduleDispatchService`). Sie ändert
keine Fachsemantik, sondern macht die Ausführungsabhängigkeiten des Werkzeugdiensts testbar
(Fake im Unit-Test) und bündelt die Statusabfragen (`IsRunning`, `GetLiveRunStatus`,
`GetScheduledPromptStatus`). Die Serialisierung bleibt vollständig bei
`ScmTaskCoordinator.Shared` innerhalb der bestehenden Services.

## Weitere verbindliche Entscheidungen

1. **Bestätigungsschranke inklusive `send_prompt`:** Der Projektplan nennt „Prompt an eine
   laufende Aufgabe senden" ausdrücklich als schrankenpflichtige Aktion. Deshalb gilt die
   einmalige Bestätigungsschranke für `stop_cli`, `complete_work_item` **und** `send_prompt`
   bei laufender Ausführung (eine nicht-laufende Aufgabe — Zustellung über die prompt queue —
   bleibt schrankenfrei). Die in der Erstumsetzung dokumentierte Ausnahme war eine unzulässige
   einseitige Plankorrektur und ist mit der Abweichungskorrektur entfallen.
2. **`repositoryNodeId`-Auflösung:** `ScmEventRepository` trägt keine Node-ID; die Auflösung
   erfolgt fail-closed über numerische Repository-ID, Repository-Id direkt oder das Mapping
   NodeId↔numerische ID/FullName aus den ingestierten normalisierten Ereignissen des Projekts.
3. **Audit-Fallback-Korrelation:** Werkzeuge ohne Repository-Bezug (`set_project_pause`,
   Validierungsfehler) verwenden `project:{id}` als normalisierte Korrelationsadresse —
   das Pflichtfeld der Audit-Tabelle bleibt damit immer erfüllt.
4. **Fehlercode `NOT_RUNNING` statt `NOT_ACTIVE`:** Harmonisierung auf den vertraglich
   stabilen Code; bereits aktive CLI bei `start_cli` ist kein Fehler, sondern
   `{ok:true,state:"alreadyActive"}`.
