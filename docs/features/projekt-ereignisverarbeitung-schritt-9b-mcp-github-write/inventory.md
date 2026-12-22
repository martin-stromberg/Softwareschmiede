# Bestandsaufnahme: GitHub-Schreibwerkzeuge im Orchestrierungs-MCP-Vertrag

Stand: Branch `projekt-ereignisverarbeitung-schritt-9b-mcp-github-write`, Basis `origin/projekt-ereignisverarbeitung` (`5c1f98ca0c5e8e904d599b61189c8444f5c770ac`).

## 1. Ausgangsbefund aus dem realen End-to-End-Lauf

Quelle: `docs/features/projekt-ereignisverarbeitung-schritt-9-end-to-end/teil-b-zwischenstand-1.md` im Branch `projekt-ereignisverarbeitung-schritt-9-end-to-end` (im Basisbranch nicht vorhanden; über `git show` geprüft).

- Die reale Kette Webhook → Server → Fanout → Pull → Host → MCP → Aufgabe funktionierte; Issue→Completed dauerte ca. 2:09 min.
- Der zentrale Befund ist keine Modell- oder Skill-Verweigerung, sondern eine Kapazitätslücke: keine MCP-GitHub-Schreibwerkzeuge für Aufbereitung, Selbstzuweisung, Reaktionen, Kommentare und Eskalation.
- Der Zwischenstand nennt ausdrücklich die Nutzerentscheidung vom 2026-12-22: „comment/react/assign/edit_body“, projektgebunden, auditiert, bestätigungsgeschützt, als `softwarewerkstatt`.
- Nebenbefunde: RawPayload-Einbettung trotz `includeRawPayload=false`; Tabellendatei kollidiert mit dem Host-Vertrag.

## 2. Bestehender interner MCP-Vertrag und Server

### Vertrag

`docs/contracts/internal-mcp-tools-v1.md`:

- Version `softwareschmiede.orchestration.mcp.v1` (Zeilen 1–4).
- Loopback-only `http://127.0.0.1:{dynPort}/mcp`, JSON-RPC 2.0, Bearer-Token implizit projekt-/sessiongebunden, kein `projectId`-Argument (Zeilen 6–10).
- Gemeinsame Grenzen: Tool-Payload 1 MiB, JSON-Tiefe 16, unbekannte Felder `VALIDATION_FAILED` (Zeilen 32–40).
- Mutierende Werkzeuge verlangen `requestId`; exakt gleiche Payload replayt gespeicherte Antwort, abweichende Payload `IDEMPOTENCY_CONFLICT` (Zeilen 42–44).
- Bestätigungen aktuell nur für `stop_cli`, `complete_work_item`, `send_prompt` bei laufender KI; 5 Minuten, einmalig, payload-/session-/projekt-/werkzeuggebunden (Zeilen 46–48).
- Elf Werkzeuge: drei lesend (`list_project_events`, `list_work_items`, `get_work_item_status`) und acht mutierend (`start_issue_task`, `start_security_issue_task`, `start_pull_request_task`, `start_cli`, `stop_cli`, `complete_work_item`, `set_project_pause`, `send_prompt`) (Zeilen 54–137).
- Audit jedes angeforderten/abgelehnten/ausgeführten Aufrufs mit Projekt-/Repository-Korrelation, Session, Batch, Tool, RequestId, redigierten Parametern, Outcome und CorrelationId; Tokens niemals (Zeilen 139–141).

### Implementierung

`src/Softwareschmiede/Infrastructure/Orchestration/Mcp/McpToolContract.cs`:

- `Version` ist zentral `softwareschmiede.orchestration.mcp.v1` (Zeilen 9–10).
- Die maschinelle Werkzeugliste steht in `Tools` (Zeilen 83–134). Der Kommentar in Zeile 83 sagt veraltet „zehn“; tatsächlich sind es elf Definitionen.
- JSON-Schema verbietet `additionalProperties` (Zeilen 24–65); Validierung in Zeilen 140–179.

`src/Softwareschmiede/Infrastructure/Orchestration/Mcp/OrchestrationMcpServer.cs`:

- Loopback-Listener mit dynamischem Port und `/mcp` (Zeilen 39–48).
- Sessiontokens werden zufällig erzeugt, nur gehasht persistiert und projektweit beim neuen Start widerrufen (Zeilen 55–105).
- Unterstützte Methoden: `server/discover`, `initialize`, `tools/list`, `tools/call` (Zeilen 234–246).
- `server/discover`/`initialize` melden `McpToolContract.Version` als Serverinfo (Zeilen 364–397).
- `tools/list` entsteht vollständig aus `McpToolContract.Tools` (Zeilen 399–413).
- Responsegröße wird nach Ausführung auf 1 MiB geprüft; Überschreitung wird zu `PAYLOAD_TOO_LARGE` (Zeilen 339–346).

`src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs` (nicht — wie im Auftragshinweis angedeutet — unter `Infrastructure/Orchestration`):

- Zentrale Ausführung und Auditaufzeichnung jedes Aufrufs in `ExecuteAsync` (Zeilen 54–132).
- Mutierende Werkzeuge laufen durch `ExecuteMutatingWithIdempotencyAsync` (Zeilen 417–485).
- Bestätigungsverbrauch und Einmaligkeit in `ConsumeConfirmationAsync` (Zeilen 520–561); Bestätigungserzeugung in `CreateConfirmationRequiredAsync` (Zeilen 563–589).
- Dispatch der acht bestehenden Mutationswerkzeuge in `InvokeMutatingAsync` (Zeilen 597–620).
- Repositoryauflösung fail-closed gegen das token-gebundene Projekt inkl. aktiven Plugins, `UniquenessConflict`, Provider-Repository-Auflösung und Node-ID-Matching in `ResolveRepositoryAsync` (Zeilen 1179–1256).

### Persistenz der Bestätigung

`src/Softwareschmiede/Domain/Entities/OrchestrationMcpConfirmation.cs`:

- `WorkItemId` ist Pflicht-`Guid` (Zeilen 17–18).
- ToolName und Payload-Hash sind getrennt gespeichert (Zeilen 20–24).
- Ablauf/Konsum sind vorhanden (Zeilen 29–33).

Konsequenz: Für SCM-Schreibaktionen ohne natürliche WorkItem-ID ist die bestehende Bestätigungssemantik zwar technisch wiederverwendbar, aber die Zielbindung ist fachlich unzureichend bzw. müsste über die Aktionspayload erfolgen. Ob zusätzlich ein explizites Ziel-/Referenzfeld durable gespeichert werden soll, ist Teil der Vertragsentscheidung. Eine Schemaänderung wäre nur dann nötig, wenn diese Zielbindung relational/modellseitig ausgewertet werden soll.

## 3. Bestehender SCM-Antwortkanal

### Plugin-Vertrag

`src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs`:

- `ScmResponseKind { Comment, Reaction, PullRequest, IssueBodyUpdate }` (Zeilen 187–191).
- `ScmResponseRequest` trägt `Reference`, deterministische `ActionId`, Body/Reaction/ContentKind/RemoteCommentId/RemoteNodeId; der `Marker` ist `<!-- softwareschmiede:action:{ActionId} -->` (Zeilen 196–210).
- `IssueBodyUpdate` ersetzt ausdrücklich nur die Beschreibung; der Titel bleibt unberührt (Zeilen 197–202).

`src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/IScmEventResponder.cs`:

- `ReconcileResponseAsync` und `ExecuteResponseAsync` sind die vorhandene providerneutrale Schreib-/Wiederfindungsfähigkeit.

### GitHub-Implementierung

`plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.EventResponses.cs`:

- Vor dem Schreiben prüft `ExecuteResponseAsync` Repository- und Viewer-Identität erneut und verlangt `CanWrite` (Zeilen 43–53).
- Es wird zuerst reconciled; eine bereits vorhandene Aktion wird nicht erneut geschrieben (Zeilen 54–55).
- Kommentar: `POST /issues/{number}/comments` (Zeilen 69–72).
- Issue-Body: `PATCH /issues/{number}` nur mit `body` (Zeilen 73–77).
- Reaktionen: REST auf Issue-/PR-/Kommentar-Reaktionsendpunkte bzw. GraphQL für PullRequestReview (Zeilen 57–63, 78 und Hilfen ab Zeile 343).
- PullRequest-Erstellung existiert bereits als weiterer `ScmResponseKind` (Zeilen 79–80), ist aber nicht automatisch Teil dieses Schritts.
- `IssueBodyUpdate` reconciled anhand des Aktionsmarkers im aktuellen Issue-Body (Zeilen 91–104).
- Validierung erzwingt Aktions-ID-Format, nicht-leeren Body, zulässige Reaktionen und Referenzart; `IssueBodyUpdate` nur für Issues (Zeilen 136–175).

Damit existieren drei der vier fachlich gewünschten Schreibprimitive bereits providerseitig: Kommentar, Reaktion, Issue-Body. Sie sind remote-idempotent über Marker/Reconcile, aber noch nicht als MCP-Werkzeuge exponiert.

### Zuweisung

- Lesend existiert `IScmAssignmentSource.GetLatestViewerAssignmentAsync` (`src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/IScmAssignmentSource.cs`).
- GitHub implementiert diese Lesefähigkeit in `GitHubPlugin.Events.cs` ab Zeile 307.
- Eine providerneutrale Schreibfähigkeit zum Zuweisen existiert nicht. `IScmAgentAccess` beschreibt stattdessen nur die Bereitstellung der SCM-Umgebung für Worker-Agenten und nennt ausdrücklich fachliche Aktionen im Arbeitsverzeichnis des Agenten; das ist für den sandboxed Orchestrierer gerade nicht zulässig.
- Eine neue minimale Pluginfähigkeit (z. B. Selbstzuweisung auf einer Issue-/PR-Referenz) oder ein GitHub-spezifischer interner Pfad ist daher erforderlich. GitHubs naheliegende REST-Operation ist das Hinzufügen von Assignees zur Issue-/PR-Nummer; eine wiederholte Selbstzuweisung ist zustandsbasiert idempotent, besitzt aber keinen Aktionsmarker wie Kommentare/Body-Updates.

## 4. GitHub-Credentials und softwarewerkstatt-Konto

`plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.cs`:

- Credential-Keys: `Softwareschmiede.GitHub.Token` und `Softwareschmiede.GitHub.AgentToken` (Zeilen 22–23).
- Einstellungen beschreiben den normalen PAT und den PAT des separaten Kontos (Zeilen 63–80).
- Beide Transports werden als `GitHubHttpApiClient` mit Tokenprovider aus dem `ICredentialStore` erzeugt (Zeilen 170–171).
- Der Token fließt nach `GitHubHttpApiClient.cs` nur in den `Authorization: Bearer`-Header; nicht in URLs, Logs oder Fehlertexte (Zeilen 8–10, 41–48).

`plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.Events.cs`:

- `ClientFor` wählt bei `ScmAccountMode.SeparateAccount` den Agent-Token-Transport und verlangt fail-closed ein vorhandenes separates Token (Zeilen 490–497).
- Dieselbe Auswahl nutzen die bestehenden Event-Response-Schreibpfade über `repository.Account` (`GitHubPlugin.EventResponses.cs`, Zeilen 20 und 47).

Konsequenz: Wenn `softwarewerkstatt` das separate Ereignis-/Agentenkonto ist, kann der MCP-Schreibpfad ohne neue Secret-Verwaltung denselben providerinternen `IScmEventResponder`/Credential-Store-Mechanismus nutzen. Der Orchestrierer bekommt das Token nicht; die App führt den HTTP-API-Aufruf selbst im Hostprozess aus.

Wichtige Einschränkung: Der klassische Worker-Pfad kann über `IScmAgentAccess` SCM-Umgebungsvariablen an Arbeitskopien-Agents geben. Das betrifft Worker, nicht den sandboxed Orchestrierer, und darf für diesen Schritt nicht erweitert oder umgewidmet werden.

## 5. RawPayload-Nebenbefund

`src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs`:

- `includeRawPayload` wird korrekt gelesen (Zeile 228).
- Die top-level-Felder `rawPayload`, `rawPayloadTruncated`, `rawPayloadSha256` werden nur bei `includeRaw=true` gesetzt (Zeilen 273–282).

Ursache des Befunds liegt tiefer:

- `ScmNormalizedEvent` hat zwingend `RawPayload`, `RawPayloadTruncated`, `RawPayloadSha256` als eigene Vertragsfelder (`src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs`, Zeilen 125–153).
- Bei der durable Aufnahme serialisiert `SmartOrchestrationIngestionService` das gesamte normalisierte Objekt inklusive dieser Felder nach `NormalizedPayload` und speichert zusätzlich `normalized.RawPayload` separat als rohes Event (`src/Softwareschmiede/Application/Services/SmartOrchestrationIngestionService.cs`, Zeilen 292–300).
- `list_project_events` parst `NormalizedPayload` unverändert als `normalizedEvent` (OrchestrationMcpToolService, Zeilen 268–271).

Damit ist `includeRawPayload=false` zwar auf der top-level-Ebene implementiert, aber faktisch wirkungslos gegen die im `normalizedEvent` eingebettete Kopie. Eine robuste Korrektur muss mindestens die MCP-Ausgabe des normalisierten JSON filtern oder den Speicher-/Vertragszuschnitt ändern; historische Datensätze enthalten die eingebettete Kopie bereits.

## 6. Adressierung von Kommentarreaktionen

Der Skill verlangt sinngemäß Eyes-/Haken-Reaktionen als Empfangsbestätigung auf Kommentare. Der klassische Antwortkanal kann das über `RemoteCommentId`/`RemoteNodeId` (`ScmResponseRequest`, Zeilen 203–206).

Der serverseitig normalisierte Smart-Event-Vertrag ist dafür derzeit unzureichend:

- Bei textuellen Ereignissen wird `ScmEventObservation.RemoteNodeId` zwar mit der Node-ID des Kommentars/Inhalts befüllt (`server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookEventTransformer.cs`, Zeilen 432–436).
- Das normalisierte Ergebnis enthält aber als `Reference` die Issue-/PR-Referenz mit deren Node-ID (`GitHubWebhookEventTransformer.cs`, Zeilen 447–455); `ScmNormalizedReference` besitzt nur Kind/Number/NodeId/HtmlUrl/TitleOrName (`ScmEvents.cs`, Zeilen 99–101).
- Die Inhalts-/Kommentar-Node-ID wird nicht als eigenes additives Feld des `ScmNormalizedEvent` transportiert.

Konsequenz: `reaction_add` kann mit dem heutigen Mindestdatenvertrag Issue-/PR-Objekte adressieren, aber Kommentare/Reviews nicht robust allein aus den strukturierten Feldern. Entweder muss der normalisierte Vertrag additiv um eine Inhalts-/Kommentar-Node-ID erweitert werden oder der erste Schritt beschränkt Reaktionen auf Issue-/PR-Objekte. Das ist eine Produkt-/Vertragsentscheidung.

## 7. Sandbox und Tabellendatei

`src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationLayoutFactory.cs`:

- Devin-smart-Profil deny-listet `read`, `edit`, `grep`, `glob`, `exec` und erlaubt nur interne MCP-Werkzeuge (Zeilen 245–254).
- Das Orchestrierungsprofil sagt ausdrücklich: lokale Datei-, Shell-, Such-, Web- und fremde/benutzerbezogene MCP-Werkzeuge sind verboten (Zeilen 259–272).

`src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationModels.cs`:

- Das `WorkingDirectory` ist ein leeres, repo-fernes Arbeitsverzeichnis (Zeilen 84–105).

Zertifizierung:

- `DevinOrchestrationCertifier.cs` prüft u. a., dass builtin-Dateizugriff deny-gelistet ist bzw. keine Datei erzeugt (Zeilen 923–933) und dass das Arbeitsverzeichnis vor dem Start leer ist (Zeilen 1052–1053).

Konsequenz: Eine echte vom Agenten selbst geschriebene `orchestration-events.md` widerspricht nicht nur dem Prompt, sondern auch der erzwungenen Devin-Tool-Denylist. Drei denkbare Lösungen mit unterschiedlichen Produkt-/Sicherheitsauswirkungen:

1. Gezielte Ausnahme für eine einzige hostverwaltete Datei im Session-Workspace — erfordert neue Datei-MCP-Werkzeuge oder Devin-Permission-Änderung und erweitert die Angriffsfläche.
2. MCP-internes Ledger-Werkzeug (`event ledger` lesen/schreiben) ohne Dateisystemzugriff — schließt die funktionale Lücke, aber erfüllt die wörtliche Skill-Formulierung „Tabellendatei“ nicht.
3. Skill-Anpassung: statt echter Datei eine host- oder MCP-verwaltete Ereignisliste akzeptieren — geringste Sandbox-Ausweitung, erfordert Änderung an der kanonischen Skill-Quelle außerhalb des Repos und Snapshot-Neuverteilung.

## 8. Gating und Sicherheitszusammenhänge

Bestehende Schutzregeln:

- `list_project_events` prüft projektbezogenen Smart-Orchestration-Schalter, wirksames Regelwerk und regelwerkverankerte Session (`OrchestrationMcpToolService.cs`, Zeilen 158–213).
- Start-/Prompt-Werkzeuge prüfen Projektpause (`CheckPauseAsync`, Zeilen 1079–1082); aufgabenbezogene Pause bei Prompt/Start (Zeilen 1084–1093).
- Mutierende Aufgabenaktionen laufen über koordinierte Services und nicht direkt gegen willkürliche Infrastruktur.

Für extern sichtbare SCM-Schreibaktionen ist noch nicht entschieden, ob dieselbe Ereignisvertragsbindung (`ORCHESTRATION_DISABLED`, `ORCHESTRATION_RULEBOOK_MISSING`, `ORCHESTRATION_SESSION_NOT_GOVERNED`) gelten soll. Sicherheitsargument dafür: Aktionen sollen nur im regelwerksgestützten Orchestrierungsmodus erfolgen. Gegenargument: Zwischenprompt-Sessions können heute legitim mutierende Hostaktionen ausführen; Eskalations-/Bestätigungskommentare könnten auch dort nötig sein. Das ist bewusst als offene Produktentscheidung aufgenommen.

## 9. Test- und Review-Ausgangslage

- `src/Softwareschmiede.Tests/Application/Services/OrchestrationMcpToolServiceTests.cs` ist eine umfangreiche bestehende Vertragstestdatei (ca. 1830 Zeilen) mit In-memory-SQLite-Harness, Fake-Pluginmanager, Fake-Execution-Gateway und Zeitkontrolle (Zeilen 24–160).
- Es existieren GitHub-Plugin-Tests, u. a. `GitHubEventSourceTests`, `GitHubAssignmentSourceTests`, `GitHubHttpApiClientTests`; damit sind Providerfakes/transportseitige Tests etabliert.
- Für externe Schnittstellen verlangt der Lifecycle zusätzlich echte Protokollaufrufe (`tools/call`) gegen Seed-/Demo-Daten. `OrchestrationMcpTestServer.cs` und der produktive Server können dafür infrastrukturelle Vorlagen liefern.
- Stabile Lane laut Repo-Regeln: voller Build, dann `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` synchron im Vordergrund.

## 10. Querschnittsliste betroffener Bereiche

- `docs/contracts/internal-mcp-tools-v1.md` bzw. ggf. neuer v2-Vertrag.
- `src/Softwareschmiede/Infrastructure/Orchestration/Mcp/McpToolContract.cs` — Werkzeugschemas/Version.
- `src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs` — Dispatch, Idempotenz/Bestätigung, Repositorybindung, Audit, RawPayload-Filterung.
- `src/Softwareschmiede.Plugin.Contracts/Domain/...` — ggf. neue Zuweisungsfähigkeit und/oder additive Inhalts-Node-ID im normalisierten Ereignis.
- `plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.EventResponses.cs` / `GitHubPlugin.Events.cs` — ggf. Assignment-Schreibfähigkeit und Reuse des Responsekanals.
- `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookEventTransformer.cs` — nur falls die Kommentar-/Inhalts-Node-ID im normalisierten Vertrag ergänzt wird.
- `src/Softwareschmiede.Tests/Application/Services/OrchestrationMcpToolServiceTests.cs` und GitHub-Plugin-Tests.
- `docs/help/`, `README.md`, `docs/RELEASE_NOTES.md` am Ende.
- Kanonischer Skill `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md` nur bei der Produktentscheidung „Skill anpassen“; die App darf diesen Skill nicht selbst erzeugen/ändern.

## 11. Auftragsfremde oder präventiv erkannte Risiken

- Kommentar in `McpToolContract.cs` Zeile 83 nennt „zehn“ Werkzeuge, obwohl elf vorhanden sind — kleine Dokumentationsinkonsistenz, im Zuge der Erweiterung unmittelbar relevant.
- Der Auftrag nennt `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationMcpToolService.cs`; tatsächlich liegt der Dienst unter `src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs`.
- Keine neuen Drittanbieter-Abhängigkeiten absehbar, wenn der vorhandene `HttpClient`-/Pluginpfad genutzt wird.
