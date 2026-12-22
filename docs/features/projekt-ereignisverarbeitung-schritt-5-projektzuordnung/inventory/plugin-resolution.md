# Detail-Bestandsaufnahme: Plugin-Auflösung und orchestrierte Starts

Stand: 2026-12-22.

## 1. Bereits vorhandener korrekter Resolver

`src/Softwareschmiede/Application/Services/PluginSelectionService.cs:137-211` implementiert `ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync`:

1. explizites Aufgaben-Plugin,
2. Projekt-Default (`PluginDefaultSettingsService.GetProjectDefaultPluginPrefixAsync`),
3. globaler Default (`GetDefaultPluginPrefixAsync`),
4. konfigurierte Standard-CLI (`AppSettingService.DefaultAiPluginKey`, Name oder Prefix).

Jede Stufe wird gegen `PluginActivationService.GetEnabledDevelopmentAutomationPluginsAsync` geprüft. Nicht installierte/aktivierte Zuordnungen werden ignoriert, geloggt und in `AiPluginResolution.IgnoredPluginPrefixes` zurückgegeben. Bei keiner ausführbaren Zuordnung ist `PluginPrefix == null` — es findet keine Fallback-Sortierung statt.

Die Prioritätskette und Ignoriert-Namensnennung sind bereits ausführlich testabgesichert in `src/Softwareschmiede.Tests/Application/Services/PluginSelectionServiceTests.cs:334-542` (Aufgabe vor Projekt, deaktivierte Aufgabe/Projekt-/Global-Defaults, `ki.plugin.default`, alle deaktiviert, nichts konfiguriert).

## 2. Aktueller smarter Startpfad

`src/Softwareschmiede/Application/Services/IOrchestrationExecutionGateway.cs:54-70`:

- ohne `LocalClonePath`: `DevelopmentProcessService.StartProcessAndCliAsync(..., workItem.AiPluginPrefix, ct)` — die optionalen Parameter `strictPluginSelection` und `optionalParameters` werden nicht gesetzt;
- mit `LocalClonePath`: `DevelopmentProcessService.RestartCliAsync(workItem.Id, workItem.AiPluginPrefix, null, ct)` — ebenfalls ohne Strict-Flag.

`DevelopmentProcessService.StartProcessAndCliAsync` (`src/Softwareschmiede/Application/Services/DevelopmentProcessService.cs:129-203`) und `RestartCliAsync` (`DevelopmentProcessService.cs:249-321`) besitzen bereits den Parameter `strictPluginSelection`. Im Strict-Pfad wird `ResolveDevelopmentAutomationPluginStrictAsync` verwendet; im Nicht-Strict-Pfad dagegen `ResolveDevelopmentAutomationPluginAsync`.

`PluginSelectionService.ResolveDevelopmentAutomationPluginAsync` (`PluginSelectionService.cs:73-85`) nutzt die generische `ResolvePluginAsync`-Logik (`:357-396`) ohne Aktivierungsfilter und ohne Projekt-Default. Der anbieterbezogene Copilot-Vorrang steht in `GetAiFallbackSortKey` (`:410-419`).

## 3. Verwandte klassische Referenznutzung

Die aktivierungsbewusste Resolvervariante wurde bereits für den klassischen SCM-Pfad eingeführt und ist dort mit Strict-Start kombiniert (Projektbestandsaufnahme `prompts-plugins-worker.md` sowie Issue #587, Zeilen 34-45). Das bestätigt: Der fachlich korrekte Resolver ist nicht neu zu bauen; der Gap ist seine Verwendung im smarten Gateway.

## 4. Alle betroffenen MCP-Startwerkzeuge teilen denselben Engpass

In `src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs`:

- `start_issue_task`, `start_security_issue_task` und `start_pull_request_task` enden nach Create/Dedupe in `StartCreatedWorkItemAsync` (`:764-781`);
- `StartCreatedWorkItemAsync` ruft `TryStartExecutionAsync` (`:766`);
- `start_cli` ruft nach Repository-Auflösung direkt `TryStartExecutionAsync` (`:802-816`);
- `TryStartExecutionAsync` ruft `execution.StartOrRestartAsync` (`:1015-1031`).

Damit existiert genau ein Ausführungsengpass für alle vier Werkzeuge. `StartOrRestartAsync` verzweigt intern in Erststart (`StartProcessAndCliAsync`) und Neustart im vorhandenen Klon (`RestartCliAsync`).

## 5. Fehleroberfläche heute

`TryStartExecutionAsync` (`OrchestrationMcpToolService.cs:1015-1031`) liefert nur `bool`:

- `false`, wenn `execution.IsRunning(workItem.Id)` bereits aktiv ist;
- `false` bei jeder `InvalidOperationException` aus dem Startpfad.

`StartCreatedWorkItemAsync` bildet `false` als `ALREADY_ACTIVE` ab (`:766-770`); `start_cli` meldet `state=alreadyActive`/`code=ALREADY_ACTIVE` (`:808-815`). Ein zukünftiger Plugin-Auflösungsfehler würde damit ebenfalls als `ALREADY_ACTIVE` erscheinen, obwohl keine Ausführung läuft.

`DispatchMutatingAsync` übernimmt den Fehlercode automatisch in Audit-Outcome/ErrorCode (`OrchestrationMcpToolService.cs:439-452`); ein eigener MCP-Fehlercode ist daher sofort auditierbar.

## 6. Konsequenz für den Umsetzungsplan

Die minimale fachlich vollständige Eingriffsstelle ist das produktive `OrchestrationExecutionGateway` plus eine dedizierte, nicht mit `InvalidOperationException` verwechselbare Plugin-Konfigurationsausnahme. Das Gateway kann `workItem.ProjectId` und `workItem.AiPluginPrefix` verwenden, den vorhandenen Resolver aufrufen und den aufgelösten Prefix strict weiterreichen. Der MCP-Service muss diese Ausnahme vor dem generischen `InvalidOperationException`-Fang als eigenen Fehlercode behandeln.

Manuelle interaktive Starts laufen nicht über `IOrchestrationExecutionGateway`; sie bleiben von dieser Änderung unberührt.
