# Bestandsaufnahme: Interner MCP-Server (Schritt 5)

## Ausgangspunkt

Die Schritte 1, 2 und 4 sind im Branch vorhanden. Besonders relevant:

- `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationMcpTestServer.cs`: loopback-gebundener JSON-RPC/MCP-Testserver aus der Schritt-1-Zertifizierung. Er zeigt die erwarteten Handshake-Antworten (`server/discover` mit `resultType`/`supportedVersions`, Legacy-`initialize`, `tools/list`, `tools/call`) und das Authorization-Verhalten, ist aber ein interner Zertifizierungsprobe-Server ohne Fachaktionen.
- `src/Softwareschmiede/Domain/Entities/ProjectOrchestrationEvent.cs` und `Application/Services/ProjectOrchestrationEventStore.cs`: durable projektbezogene Ereignisse mit lokaler monotoner `LocalSequence`, Status `Pending/Delivered/Processing/Completed`, Batch-ID, Rohpayload-Trunkierung auf 256 KiB und SHA-256 vor Trunkierung.
- `src/Softwareschmiede/Domain/Entities/ProjectOrchestrationAuditEntry.cs` und `Application/Services/ProjectOrchestrationAuditService.cs`: projektbezogenes Audit mit Pflicht-Repository-Korrelation, Session-, Batch-, Request-, Bestätigungs- und Fehlerfeldern.
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs`: projektbezogene SessionId, Prompt und bisher boolesche Pause. Ein befristetes Pausen-Ende existiert noch nicht.
- `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs`: EF-Core-SQLite-Modell. Schritt-4-Migration `20261213053406_AddOrchestrationDataFoundations` ist vorhanden.

## Bestehende manuelle Service-Pfade

Verbindlich laut Projekt-inventory `app-contract-decisions.md` und im Code bestätigt:

- Zentrale Serialisierung: `ScmTaskCoordinator.Shared` mit pro-`WorkItemId`-Sperren; Start-/Stop-/Completion-Pfade verwenden sie bereits.
- Aufgabe aus Issue: `WorkItemService.CreateFromIssueEventAsync` mit kanonischem `IssueReference.SourceKey`; Auflösung und Dedup-Muster in `ScmEventTaskResolver`.
- Aufgabe aus Pull Request: `WorkItemService.CreateFromPullRequestAsync`; Unique-/Rennenbehandlung im Resolver.
- Aufgabe aus Security-Alert: UI-Pfad `ProjectDetailViewModel.CreateWorkItemFromAlertAsync`: bestehendes Alert-Duplikat prüfen, `IIssueCreateProvider` des SCM-Plugins nutzen, Issue erzeugen, dann `WorkItemService.CreateFromAlertAsync` mit `AlertReference.SourceKey`.
- Vollstart: `DevelopmentProcessService.StartProcessAndCliAsync`; Neustart: `RestartCliAsync`; beide prüfen Pause/Endstatus und laufen koordiniert.
- CLI beenden: `AiExecutionService.StopCliAsync`, bereits idempotent/nicht laufend tolerant.
- Aufgabe beenden: `DevelopmentProcessService.CompleteAsync`, inklusive CLI-Stop, geplantem Prompt-Abbruch und offene-To-dos-Blockade über `WorkItemService.CanCompleteTaskAsync`.
- Prompt an laufende Aufgabe: gemeinsame `ICliSession.WritePromptAsync`; `PromptScheduleDispatchService` beweist den echten Versandpfad und den problematischen `WaitingForSession`-Zustand, der für MCP nicht als Erfolg gelten darf.
- Status: `WorkItemService.GetByProjectAsync/GetDetailAsync`, `AiExecutionService.GetLiveRunStatus`, `PromptScheduleDispatchService.GetScheduledPromptStatus`.

## Repository-/Projektbezug

`GitRepository` besitzt keine providerseitige Node-ID. Der Abgleich eines MCP-`repositoryNodeId` muss daher über das jeweils passende SCM-Plugin erfolgen: lokale aktive Repositories des token-gebundenen Projekts laden, per `IScmEventSource.GetEventRepositoryAsync` die providerseitige Identität auflösen und `RepositoryId` exakt vergleichen. Zusätzlich bleibt der kanonische lokale Schlüssel (`CanonicalAddress`/Alias) die Audit-Korrelation. Repositories mit `UniquenessConflict` oder nicht eindeutiger Auflösung ergeben `PROJECT_CONFLICT`; keine Treffer `NOT_FOUND`/`UNAUTHORIZED` ohne projektübergreifende Wirkung.

## Fehlende Bausteine für Schritt 5

1. Produktiver interner MCP-Server-Host in der App (statt Testserver): loopback-only, dynamischer Port, `/mcp`, JSON-RPC.
2. Session-/Tokenverwaltung: kryptografisch zufälliges Bearer-Token, nur SHA-256-Hash serverseitig, Projekt+Session-Bindung, Widerruf bei Session-Ende, keine Zeitfrist.
3. Versioniertes Werkzeugvertragsartefakt und maschinennahe Toolschemas für `tools/list`.
4. Schema- und Payloadvalidation: unbekannte Felder ablehnen, 1 MiB Toolpayload, 64 KiB Prompttext, 128 Zeichen Kennungen, JSON-Tiefe 16.
5. Idempotenzspeicher für mutierende Werkzeuge (`requestId` + kanonische Payload + gespeichertes Ergebnis).
6. Einmal-Bestätigungen mit 5-Minuten-Verfall und Konsum-Invalidate.
7. Projekt-Pause mit optionalem Endzeitpunkt; automatische Beendigung befristeter Pausen.
8. Batch-Korrelationszustand je Orchestrierungs-Session (serverseitig geführt, nicht vom Modell beeinflussbar).
9. Produktiver Tool-Executor, der die manuellen Service-Pfade nutzt und Fehler in stabile MCP-Codes übersetzt.
10. Zentrale Redaction von Zugangsdaten für Audit/Logs/Transkripte.

## Persistenzbedarf

Für Tokenhashes, Idempotenz und Einmal-Bestätigungen sind eigene durable Entitäten sinnvoll, weil deren Integrität nicht nur prozessflüchtig sein soll und Audit-/Retry-Nachweise auch über Neustarts hinweg eindeutig bleiben. Das Token selbst wird nie persistiert. Für das optionale Pausen-Ende ist ein neues Feld am Projekt erforderlich. Eine EF-Core-Migration ist daher Teil des Schritts.

## Querschnittsliste

Die Anforderung betrifft eine neue externe Schnittstelle (MCP/JSON-RPC), Persistenz und sicherheitsrelevante Konventionen. Repoweit relevante Verwendungsstellen:

- bestehender MCP-Probe-Server und Copilot-Zertifizierung in `Infrastructure/Orchestration` sowie `Tests/Infrastructure/Orchestration` — Header-/Handshake-Verhalten darf nicht regressieren;
- ACP-Transkript-Recorder und CLI-Output-Logging — Token-Redaction muss zentral vor Ausgabe wirken;
- manuelle Aufgabenaktionen in `TaskDetailViewModel`/`ProjectDetailViewModel` — fachliche Semantik bleibt referenzgebend;
- SCM-Plugin-Fähigkeiten `IScmEventSource`, `IScmAlertProvider`, `IIssueCreateProvider` — Security-/Issue-/PR-Auflösung darf keine Parallellogik mit abweichenden Wertebereichen erzeugen;
- Datenbankmigrationen und Migrationstests — neue Felder/Tabellen müssen bestandssicher sein;
- klassische SCM-Prüfpfade (`ScmEventOrchestrator`, `ScmEventMonitoringService`) — unverändert, keine smarten Fallbacks.

## UI-Bestandsaufnahme

Schritt 5 führt keine Benutzeroberfläche ein und ändert keine XAML-/ViewModel-Interaktion. FlaUI-E2E mit Screenshots ist daher nicht anwendbar; der Nachweis erfolgt über echte HTTP-/MCP-Integrationstests gegen den gehosteten Server.

## Detaildokumente

- [inventory/mcp-schnittstellen.md](inventory/mcp-schnittstellen.md)
