# Detailinventur: MCP-/Service-Schnittstellen

## Protokollverhalten des Schritt-1-Testservers

`OrchestrationMcpTestServer` akzeptiert nur `POST /mcp` auf `http://127.0.0.1:{port}` und prüft den Authorization-Header exakt als `Bearer {token}`. Für Notifications antwortet er `202 Accepted`, für unbekannte Pfade/Methoden `404`. `server/discover` liefert u. a. `resultType`, `supportedVersions`, `capabilities.tools`, Serverinfo unter `_meta` und `instructions`. Legacy-`initialize` spiegelt die angefragte Protokollversion und liefert `capabilities`/`serverInfo`. `tools/call` liefert MCP-`content` mit Text und `isError`.

Der produktive Server kann dieses Protokollverhalten übernehmen, muss aber zusätzlich JSON-RPC-Fehler sauber von fachlichen Toolfehlern trennen. Für Copilot bleibt das Toolergebnis im MCP-`content` als JSON-Text sichtbar; zusätzlich wird `structuredContent` angeboten.

## Wichtige konkrete Signaturen

- `ICliSession.WritePromptAsync(string prompt, CancellationToken ct)` ist der modusübergreifende echte Zustellpunkt.
- `AiExecutionService.IsRunning(Guid)`, `GetCliSession(Guid)`, `GetLiveRunStatus(Guid)`, `StopCliAsync(Guid)` liefern Laufzeitwahrheit.
- `DevelopmentProcessService.StartProcessAndCliAsync(...)` und `RestartCliAsync(...)` verwenden intern `ScmTaskCoordinator.Shared.RunAsync` und bestehende Fachprüfungen.
- `DevelopmentProcessService.CompleteAsync` stoppt zuerst die CLI und wirft bei offenen To-dos eine `InvalidOperationException` mit dem bestehenden `WorkItemService.OpenTodosErrorMessageFormat`.
- `WorkItemService.CreateFromIssueEventAsync` und `CreateFromAlertAsync` besitzen bereits atomare bzw. rennsichere Duplikatbehandlung.
- `ScmEventTaskResolver.IssueSourceKey` ist `internal`, aber im selben Assembly für den MCP-Executor wiederverwendbar und sollte nicht kopiert werden.

## Pausenmodelle

Aufgabenpause: `WorkItem.PausedUntilUtc`; `null` oder Vergangenheit bedeutet nicht pausiert. Bestehende Fachdienste blockieren Starts und zeitgesteuerte Prompts, aber ein direkter MCP-Promptversand muss selbst `PAUSED` zurückgeben.

Projekt-Orchestrierungspause: bisher nur `Project.OrchestrationPaused` als bool. Der Schritt-5-Vertrag verlangt optional befristete Pausen; dafür ist `OrchestrationPausedUntilUtc` erforderlich. Unbefristet wird durch `paused=true` mit leerem Endwert ausgedrückt. Das automatische Ende muss bei jedem Lesen/Prüfen wirksam werden, ohne Hintergrundannahme.

## Datenbank-/Zeitkonventionen

`SoftwareschmiedeDbContext` speichert `DateTimeOffset` als Unix-Millisekunden über zentrale Konverter. Strings, die externe Kennungen enthalten, werden mit Maximallängen versehen. Deutsche Legacy-Tabellen-/Spaltennamen sind gepint; neue interne Orchestrationsentitäten nutzen die englischen CLR-Namen wie die Schritt-4-Entitäten.

## Sicherheitsrelevante Beobachtungen

- Tokens dürfen nicht in `RedactedParameters`, Logs, Exceptions oder MCP-Antworten erscheinen.
- Der Authorization-Header gehört nicht in Auditparameter.
- Die Copilot-MCP-Konfiguration aus Schritt 1 nutzt bereits `${...}`-Referenzen statt Klartext-Token in Dateien.
- Da Tokens sessionbezogen sind, ist keine zeitliche Expiration erforderlich; Widerruf muss jedoch dauerhaft von „nie bekannt“ unterscheidbar sein (`TOKEN_REVOKED` vs. `UNAUTHORIZED`).

## Testinfrastruktur

Unit-Tests nutzen überwiegend EF InMemory oder SQLite-Testdatenbanken; Integrationstests besitzen SQLite-/Migration-Hilfen. Für diesen Schritt sind echte HTTP-Tests gegen einen dynamisch gebundenen Server möglich, ohne UI oder externe SCM-Dienste, wenn Plugin-Fähigkeiten kontrolliert gefakt werden. Die stabile Lane ist `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`; Integrations-/Migrationstests sind zusätzlich erforderlich.
