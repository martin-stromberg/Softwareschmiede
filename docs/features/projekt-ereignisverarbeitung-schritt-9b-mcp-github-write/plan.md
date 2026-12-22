# Umsetzungsplan: GitHub-Schreibwerkzeuge im Orchestrierungs-MCP-Vertrag (Schritt 9b)

> **Status:** implementierungsfreigegeben durch Anwenderentscheidungen vom 2026-12-22. Die acht zuvor offenen Produktfragen wurden beantwortet und sind unter „Verbindliche Anwenderentscheidungen“ verbindlich verankert.

## Scope-Klärung

**Verarbeitungseinheit:** Eine projekt- und sessiongebundene interne Orchestrierungs-Session. Jede neue Schreibaktion wird ausschließlich über das vorhandene Bearer-Token dem Projekt und der Session zugeordnet; es gibt kein frei wählbares `projectId` und keinen Shell-/CLI-Kanal.

**Auslösende Ereignisse:** JSON-RPC-`tools/call`-Aufrufe des sandboxed Orchestrierers gegen `http://127.0.0.1:{dynamischerPort}/mcp`, ausgehend von zugestellten SCM-Ereignissen oder Zwischenprompts.

**Erwartete Wirkung:** Der Orchestrierer kann fachlich vorgesehene GitHub-Sichtbarkeitsaktionen kontrolliert als `softwarewerkstatt`/separatem Ereigniskonto auslösen: Kommentar, Reaktion, Issue-Body-Ersetzung und Zuweisung — jeweils nur soweit die unten bestätigte Werkzeuggranularität dies zulässt. Zusätzlich wird die RawPayload-Exposition vertragstreu und die Ereignistabellen-Anforderung widerspruchsfrei gelöst.

**Umgang mit noch nicht vorhandenen Objekten:** SCM-Referenzen werden nicht erzeugt, sondern müssen als Issue/PR/Kommentar im token-gebundenen Projekt und beim Provider eindeutig auflösbar sein. Issue-/PR-Aufgaben werden durch diese Werkzeuge nicht implizit angelegt. Nicht vorhandene oder fremde Referenzen ergeben `NOT_FOUND`; mehrdeutige Repository-/Plugin-Zuordnungen `PROJECT_CONFLICT`.

**Scope-Ausschlüsse (Status: bestätigt, 2026-12-22):**

- Kein Pull-Request-Erstellungswerkzeug in diesem Schritt, obwohl der klassische Providerpfad `ScmResponseKind.PullRequest` bereits kennt.
- Kein Merge-, Close-, Review-Submit-, Label-, Kommentar-Edit- oder Kommentar-Delete-Werkzeug.
- Kein frei wählbarer Assignee, falls die Entscheidung auf Selbstzuweisung eingeschränkt wird.
- Kein Shell-/gh-/Dateizugriff für den Orchestrierer.
- Kein Eingriff in die produktiv laufende Testinstallation und keine Live-Fernwirkung gegen deren echtes Repository während automatisierter Tests.

## Verbindliche Anwenderentscheidungen (2026-12-22)

1. Genau vier GitHub-Schreibwerkzeuge: `comment_add`, `reaction_add`, `issue_body_update`, `issue_assign`. Kommentare/Reaktionen adressieren Issues/PRs und deren Kommentare soweit technisch im jeweiligen Werkzeug definiert; Assignment ist ausschließlich Selbstzuweisung.
2. Bestätigungsschranke immer bei `comment_add`, `issue_body_update`, `issue_assign`; `reaction_add` ohne Schranke, weil idempotent und reversibel.
3. Additive, abwärtskompatible Erweiterung des bestehenden Vertrags `softwareschmiede.orchestration.mcp.v1`; kein v2-Vertrag.
4. Der RawPayload-Defekt wird im selben Schritt korrigiert; persistierte Alt-Ereignisse mit eingebetteter Rohpayload werden ausgabeseitig gefiltert.
5. Die Ereignistabelle wird als persistentes MCP-internes Ledger geführt; der Skill wird minimal angepasst, sodass kein Datei-Zwang besteht.
6. Alle vier Sperren gelten: deaktivierter Smart-Modus, fehlendes Regelwerk, Zwischenprompt-Session und Projektpause.
7. Der normalisierte Ereignisvertrag wird additiv um Kommentar-/Inhalts-Node-ID erweitert; zur providerseitigen REST-Adressierung wird zusätzlich die numerische Inhalts-ID transportiert.
8. Assignment ist auf Issues beschränkt, keine PR-Zuweisung.

## Verbindliche Zielarchitektur

### 1. Vertrag und Versionierung

Zwei zulässige Modelle, **noch nicht entschieden**:

1. **Additive v1-Erweiterung:** Der interne Vertrag bleibt `softwareschmiede.orchestration.mcp.v1`; neue Werkzeuge und Fehlerdetails werden hinten angefügt. Vorteil: kein parallel zu pflegender Handshake und keine Client-Migration; neue Tools sind für MCP-Clients ohnehin durch `tools/list` entdeckbar. Nachteil: Die RawPayload-Korrektur verändert faktisch die Semantik eines bestehenden Felds.
2. **Neue v2-Vertragsversion:** v1 bleibt unverändert lesbar, v2 ergänzt Schreibwerkzeuge und korrigiert RawPayload. Vorteil: saubere Trennung bei Vertragskorrektur. Nachteil: Server-/Client-Versionierung, doppelte Testmatrix und potenziell unnötige Komplexität, weil der Vertrag intern und nicht öffentlich ist.

Die Dokumentation muss nach Entscheidung entweder `docs/contracts/internal-mcp-tools-v1.md` erweitern oder ein neues `internal-mcp-tools-v2.md` mit explizitem Verhältnis zu v1 einführen. `McpToolContract.Version`, `server/discover`, `initialize` und die verbindliche Werkzeugliste müssen konsistent bleiben.

### 2. Werkzeugfamilie

Ausgangspunkt der Nutzerentscheidung sind vier Werkzeuge. Die endgültigen Namen/Argumente werden erst nach Bestätigung festgelegt; empfohlene Orientierung an der im Auftrag genannten snake_case-Form:

- `comment_add`
  - Mindestens: `requestId`, `repositoryNodeId`, `referenceKind` (`issue`/`pullRequest`), `number`, `body`.
  - Optional je Entscheidung: `parentCommentNodeId`/Review-Kontext für Thread- oder Review-Kommentare.
  - Host erzeugt aus `requestId` bzw. einer stabilen Ableitung die providerinterne `ActionId`, damit Reconcile-Duplikatschutz greift.
- `reaction_add`
  - Mindestens: `requestId`, `repositoryNodeId`, `referenceKind`, `number`, `reaction`.
  - Optional je Entscheidung: `targetKind` (`subject`, `comment`, `review`) und `targetNodeId`/`commentNodeId`.
  - Erlaubte Reaktionen bleiben die GitHub-Domainwerte `+1`, `-1`, `laugh`, `confused`, `heart`, `hooray`, `rocket`, `eyes`; die Schnittstelle validiert nur Pflichtfeld/Typ, die Domain prüft den Wert.
- `issue_body_update`
  - `requestId`, `repositoryNodeId`, `issueNumber`, `body`.
  - Ersetzt ausschließlich die Beschreibung; der Titel bleibt unberührt. Nutzt `ScmResponseKind.IssueBodyUpdate`.
- `issue_assign`
  - Mindestens: `requestId`, `repositoryNodeId`, `issueNumber`.
  - Je Entscheidung entweder ausschließlich Selbstzuweisung des authentifizierten Ereigniskontos oder optionaler `assigneeLogin`.
  - Je Entscheidung Issue-only oder auch `pullRequestNumber` als eigenes Werkzeug/Referenzart.

Alle Werkzeuge verwenden das vorhandene einheitliche Ergebnisformat. Erfolg enthält mindestens einen stabilen `state`, die bestätigte Remote-ID/URL soweit der Provider sie liefert, `alreadyExisted` bzw. `deduplicated` falls aus Reconcile bekannt, sowie die Zielreferenz.

### 3. Providerintegration ohne neue Secret-Exposition

- Kommentar, Reaktion und Issue-Body nutzen die vorhandene `IScmEventResponder`-Fähigkeit des aufgelösten SCM-Plugins.
- Der MCP-Dienst erzeugt einen `ScmResponseRequest` mit hostkontrollierter Referenz (`ScmEventReference`) und einer aus `requestId` deterministisch abgeleiteten `ActionId` im zulässigen Format.
- Die Ausführung bleibt im Hostprozess; GitHub-Credentials verbleiben im `ICredentialStore` und werden ausschließlich vom bestehenden `GitHubHttpApiClient` als Bearer-Header verwendet.
- `ClientFor(ScmAccountMode.SeparateAccount)` sorgt beim `softwarewerkstatt`-Modus für den Agent-Token-Transport; es entsteht kein Token-Zugriff für den Orchestrierer.
- Für Assignment wird eine neue minimale providerneutrale Fähigkeit benötigt (z. B. `IScmAssigneeWriter`/`IScmIssueAssignmentWriter`) oder — falls bewusst GitHub-only akzeptiert wird — ein interner Capability-Pfad. Empfohlen ist eine kleine Vertragsfähigkeit in `Softwareschmiede.Plugin.Contracts`, damit die Projekt-/Providerneutralität des MCP-Servers erhalten bleibt.
- GitHub implementiert die Zuweisung prozesslos über denselben Credential-Transport. Selbstzuweisung ist zustandsbasiert idempotent; Fehler müssen typisiert in MCP-Fehlercodes überführt werden, ohne Tokens oder Header in Audit/Logs.

### 4. Bestätigungsschranke

Bestehende Infrastruktur kann einmalige, fünfminütige, payloadgebundene Bestätigungen erzeugen und konsumieren. Offen ist die fachliche Anwendung:

- **Variante A — immer:** Jeder erste Aufruf eines neuen SCM-Schreibwerkzeugs liefert `CONFIRMATION_REQUIRED`; erst `confirm=true` + `confirmationId` + neue `requestId` führt aus. Maximale Sichtbarkeitskontrolle, aber doppelte Roundtrips auch für niedrig-riskante Reaktionen.
- **Variante B — risikobasiert:** Immer bestätigt werden überschreibende/steuernde Aktionen (`issue_body_update`, `issue_assign`; ggf. Kommentare), Reaktionen dagegen nicht, weil sie niedrig-riskant und leicht reversibel sind.
- **Variante C — bestehende Semantik analog:** Bestätigung nur, wenn eine laufende KI-Ausführung betroffen ist. Für SCM-Schreibaktionen ist diese Analogie fachlich schwach, weil das Risiko nicht die lokale laufende CLI, sondern die externe Sichtbarkeit ist.

Technisch muss die Bestätigung zusätzlich eindeutig ans SCM-Ziel gebunden sein. Mindestens geschieht das bereits über den payloadbezogenen Hash. Ob `OrchestrationMcpConfirmation` ein additives Zielreferenzfeld erhält, ist eine Implementierungsfolge; `WorkItemId` ist für diese Aktionen nicht natürlich vorhanden.

### 5. Projekt-/Referenzbindung und Gating

- Repository-Auflösung verwendet `ResolveRepositoryAsync` unverändert: aktive Projekt-Repositories, kein `UniquenessConflict`, aktiviertes passendes SCM-Plugin, providerweite Node-ID, fail-closed bei Mehrdeutigkeit.
- Referenzen müssen zur aufgelösten Repository-Identität gehören; fremde Nummern sind nur im selben Repository zulässig und werden providerseitig gelesen/geprüft.
- Zu entscheiden: Schreibwerkzeuge unterliegen zusätzlich denselben drei Sperren wie `list_project_events` (`ORCHESTRATION_DISABLED`, `ORCHESTRATION_RULEBOOK_MISSING`, `ORCHESTRATION_SESSION_NOT_GOVERNED`) und/oder `PAUSED`. Der Plan implementiert erst nach Anwenderentscheidung.
- Audit entsteht weiterhin zentral in `ExecuteAsync`; sensible Argumente werden redigiert. `body` ist kein Secret, kann aber groß sein — Größen-/Redaktionsregeln müssen verhindern, dass Auditzeilen unangemessen wachsen, ohne die Nachvollziehbarkeit der Aktion zu verlieren.

### 6. RawPayload-Korrektur

Die Implementierung muss mindestens die MCP-Ausgabe korrigieren:

- Beim Serialisieren von `normalizedEvent` in `list_project_events` werden bei `includeRawPayload=false` die eingebetteten Felder `rawPayload`, `rawPayloadTruncated`, `rawPayloadSha256` aus dem JSON entfernt oder leergesteuert — unabhängig davon, ob historische gespeicherte `NormalizedPayload`-Daten sie enthalten.
- Bei `includeRawPayload=true` bleibt das dokumentierte Verhalten: Rohpayload separat/top-level mit Trunkierungsflag und SHA-256; ob sie zusätzlich innerhalb `normalizedEvent` verbleibt, ist abhängig von der Vertragsentscheidung v1/v2.
- Die Domain-/Transportstruktur `ScmNormalizedEvent` zwischen Statusserver und App wird nicht leichtfertig geändert. Falls Kommentar-Node-IDs ergänzt werden, erfolgt dies additiv.
- Tests müssen sowohl neu serialisierte als auch historisch eingebettete Payloads simulieren.

### 7. Ereignistabelle / Ledger

Noch nicht entschieden. Mögliche Umsetzungen:

1. **Hostverwaltete Einzeldatei:** Der Orchestrierer darf nicht generisch Dateien schreiben, sondern ein spezielles MCP-Werkzeug verwaltet ausschließlich `orchestration-events.md` im leeren Session-Workspace. Das erhält die wörtliche Datei-Anforderung, erfordert aber neue dateibasierte Wirkung und sorgfältige Pfad-/Größen-/Race-Absicherung.
2. **MCP-internes Ledger:** Neue read/update-Werkzeuge speichern eine strukturierte Tabelle serverseitig (Audit-/Session-gebunden) ohne Datei. Sandbox sauber, aber Skill-Text muss gelockert interpretiert oder angepasst werden.
3. **Skill-Anpassung:** Die kanonische Skill-Quelle verlangt nur noch eine verlässliche Ereignisübersicht, nicht zwingend eine Datei; der Agent kann sie gedanklich/über MCP-Ereignisstatus führen oder ein Ledger nutzen. Geringste neue Angriffsfläche, aber Änderung außerhalb des Repos und Snapshot-Aktualisierung nötig.

Vor Entscheidung wird kein Datei- oder Ledgerwerkzeug implementiert.

## Akzeptanzszenarien

### Happy Path — echte Protokollabnahme

Ausgangszustand: Testprojekt mit gefaktem GitHub-Provider, Smart-Orchestration/Regelwerk entsprechend der entschiedenen Gating-Regeln aktiviert, ein interner MCP-Sessionzugang besteht, ein normalisiertes Issue-Ereignis mit Kommentar liegt durable vor; keine echte GitHub-Fernwirkung.

1. `server/discover` und `tools/list` zeigen die entschiedene Vertragsversion und exakt die bestätigte Werkzeugmenge ohne Shell-/Dateifähigkeit.
2. Erster Aufruf eines bestätigungspflichtigen Schreibwerkzeugs ⇒ `CONFIRMATION_REQUIRED` mit `confirmationId` und `expiresAt`; der Provider wird noch nicht aufgerufen.
3. Wiederholung mit neuer `requestId`, `confirm=true` und Kennung ⇒ Provideraufruf im Konto-Modus `SeparateAccount`; Antwort enthält Remote-ID/URL bzw. bestätigten Zielzustand. Audit enthält Projekt, Session, Repository, Tool, neue RequestId, Bestätigungskonsum und Ergebnis — kein Token.
4. Dieselbe bestätigte Kennung erneut ⇒ `CONFIRMATION_INVALID`. Nach Zeitfortschritt über fünf Minuten ⇒ `CONFIRMATION_EXPIRED`.
5. Wiederholung desselben erfolgreichen Toolaufrufs mit identischer `requestId`/Payload ⇒ gespeicherte Antwort ohne zweiten Provideraufruf. Simulierter Prozessabbruch nach Remote-Erfolg, aber vor Idempotenzspeicherung ⇒ Provider-Reconcile erkennt Kommentar/Body-Aktion am Marker bzw. Selbstzuweisung am Zielzustand und erzeugt kein sichtbares Duplikat.
6. `comment_add` auf Issue und PR erzeugt den erwarteten Provider-Request mit exaktem Body und Projekt-Repository.
7. `reaction_add` erzeugt die erwartete Reaktion auf dem bestätigten Ziel. Falls Kommentarreaktionen bestätigt werden, stammt die Kommentar-/Inhalts-Node-ID aus dem erweiterten strukturierten Ereignis, nicht aus Rohpayload-Parsing.
8. `issue_body_update` ersetzt nur den Body; ein Titel-Feld wird niemals an den Provider gesendet.
9. `issue_assign` weist nur das erlaubte Konto zu. Freie Logins sind entweder gar nicht im Schema oder werden domainvalidiert.
10. Fremdes Repository/anderes Projekt ⇒ `NOT_FOUND`/`PROJECT_CONFLICT` ohne Provideraufruf.
11. `list_project_events` mit `includeRawPayload=false` enthält weder top-level noch innerhalb `normalizedEvent` eine Rohpayload; mit `true` ist die dokumentierte Hash-/Trunkierungsinformation vorhanden.
12. Die entschiedene Ledger-/Tabellenlösung wird vom Orchestrierer über erlaubte MCP-Werkzeuge genutzt; builtin-Dateizugriff bleibt nachweislich deny-gelistet (außer der Anwender wählt ausdrücklich die Einzeldatelösung — dann ist genau diese kontrollierte Wirkung protokollabgenommen und kein generischer Dateizugriff).

### Negative und Randwerte

- Unbekannte Felder, fehlende Pflichtfelder, überlange IDs oder übergroße Bodies ⇒ `VALIDATION_FAILED` bzw. `PAYLOAD_TOO_LARGE`; keine Providerwirkung.
- Unzulässige Reaktion oder falsche Referenzart ⇒ domaindefinierter Validierungsfehler, nicht strenger als der Domainvertrag.
- Repository umbenannt/Viewer-Identität geändert oder fehlende Schreibberechtigung ⇒ definierter, retryability-korrekter Fehler ohne falsches Erfolgsversprechen.
- Provider-Timeout bei Schreiboperation ⇒ kein blindes Duplikat; retrybare/fehlerhafte Antwort entsprechend `outcomeUncertain` und Reconcile-Regeln.
- Historische `NormalizedPayload` mit eingebetteter Rohpayload wird bei `includeRawPayload=false` trotzdem gefiltert.
- `limit`/Paging der bestehenden Events und alle bisherigen elf Werkzeuge bleiben unverändert.

## Testplan

1. **Unit-/Vertragstests** in `OrchestrationMcpToolServiceTests` für Schemas, neue Dispatch-Pfade, Idempotenz, Bestätigung, Repository-/Projektbegrenzung, Audit und RawPayload-Filterung.
2. **Plugin-Tests** für neue Assignment-Fähigkeit und bestehende `IScmEventResponder`-Verwendung: Account-Auswahl, Identity-/CanWrite-Prüfung, REST/GraphQL-Endpunkte, Reconcile, typisierte Fehler.
3. **Protokolltests** über echten HTTP-`tools/call` gegen den real gehosteten internen Server mit gefakten Providern: `tools/list`, sämtliche neuen Werkzeuge, Bestätigungsfluss, Idempotenz, Fehlercodes.
4. **Regression:** bestehende elf Werkzeuge und klassische SCM-Outbox bleiben grün.
5. **Build/Test-Ausführung:** zuerst voller Build ohne `--no-build`; danach synchron im Vordergrund `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`. Kein Hintergrund-`dotnet test`.
6. **Formatierung:** `dotnet format Softwareschmiede.slnx --verify-no-changes`; bei Befunden `dotnet format Softwareschmiede.slnx` und erneut prüfen.
7. **Reale End-to-End-Abnahme:** Weil produktive GitHub-Fernwirkung und die laufende Testinstallation nicht gestört werden dürfen, erfolgt sie gegen einen lokalen/Loopback-GitHub-API-Stub bzw. Demo-Provider mit echter MCP-HTTP-Kette. Ob der Anwender zusätzlich eine manuelle GitHub-Abnahme will, ist nach Implementierung zu fragen, falls sie nicht sicher automatisiert möglich ist.
8. **UI:** keine UI-Änderung erwartet; Usability-Review voraussichtlich nicht anwendbar.

## Querschnittsliste

- Vertrag: `docs/contracts/internal-mcp-tools-v1.md` und/oder neues v2-Dokument.
- Werkzeugschema: `src/Softwareschmiede/Infrastructure/Orchestration/Mcp/McpToolContract.cs`.
- Ausführung: `src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs`.
- Pluginverträge: `src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/`, `Domain/ValueObjects/ScmEvents.cs`.
- GitHub-Plugin: `plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.EventResponses.cs`, `GitHubPlugin.Events.cs`, `GitHubHttpApiClient.cs`.
- Serverseitige Normalisierung nur bei Kommentar-ID-Erweiterung: `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookEventTransformer.cs` plus Tests.
- Bestätigungspersistenz nur bei expliziter Zielbindung: `OrchestrationMcpConfirmation`, DbContext, additive EF-Migration.
- Tests: MCP-Service, MCP-Server/Protokoll, GitHub-Plugin, ggf. Statusserver-Transformer.
- Dokumentation: `docs/help/`, `README.md`, `docs/RELEASE_NOTES.md`.
- Externer Skill nur nach ausdrücklicher Entscheidung für Skill-Anpassung.

## Offene Punkte

Keine. Die acht zuvor offenen Produktentscheidungen wurden am 2026-12-22 durch den Anwender wie oben verbindlich beantwortet.

## Implementierungsreihenfolge nach Freigabe

1. Vertrag/Dokumentation und maschinelles Schema entsprechend Versionsentscheidung erweitern.
2. Providerfähigkeit für Assignment und ggf. additive Kommentar-/Inhalts-ID vorbereiten.
3. MCP-Dispatch, Zielauflösung, Bestätigungsbindung, Fehler-/Ergebnismapping und Audit implementieren.
4. RawPayload-Filterung implementieren.
5. Gewählte Ledger-/Tabellenlösung umsetzen bzw. Skill-Anpassung dokumentieren.
6. Tests in kleinen Iterationen, Protokollabnahme, vollständige stabile Lane.
7. Reviews, Dokumentation/README/Release Notes, Abschlusscommit.

## Nachträgliche Scope-Erweiterung: Delegationsaufklärung (Anwenderentscheidung 2026-12-22, nach Implementierungsbeginn)

Nach dem vollständig diagnostizierten Produktivdefekt des fehlenden initialen Arbeitsauftrag-Prompts (Sample-Calculator Issue #1, Worker-Session stundenlang ohne Auftrag, `LastActivityUtc=NULL`) wird der Schritt um reine Vertrags-/Erklärungsarbeit erweitert — ausdrücklich **kein** Host-Automatismus und **keine** Event-Kopplung:

1. **Werkzeugbeschreibungen** der drei `start_*_task`-Werkzeuge und von `send_prompt` in `McpToolContract.cs`: wahrheitsgemäße Delegationssemantik (Sessionstart ohne Arbeitsauftrag; Zustellung ausschließlich über `send_prompt`).
2. **Systemprompt** (`OrchestrationPromptComposer.BuildSystemPrompt`): neuer Abschnitt „KI-Sessions steuern und Aufgabenausführungen delegieren" — Steuerungswerkzeuge, Delegationspflicht nach dem Start, Guidance zum Prompt-Inhalt, Bestätigungsrundtrip, kein Automatismus.
3. **Skill** `softwareschmiede-scm-events`: neuer Abschnitt „Delegation von Aufgabenausführungen" plus Ledger-Verwaltung; kanonischer Entwurf und `%USERPROFILE%\.agents\skills\`-Ablage synchron.
4. **Vertragsdoku** `docs/contracts/internal-mcp-tools-v1.md`: Delegationsemantik bei `start_issue_task`/`send_prompt`, Vertragsgeschichte der additiven v1-Erweiterung.

### Akzeptanzszenario Delegation

- `tools/list` zeigt die korrigierten Beschreibungen; ein Prompt-Composer-Test belegt die verbindlichen Delegationsinhalte des Systemprompts; kein Codepfad komponiert Initialprompts beim Sessionstart automatisch (Suche nach Prompt-Komposition im Startpfad als negativer Nachweis).
- Live-Nachweis: **nicht** manuell anstoßen — authentischer Vollautomatik-Nachweis erst nach Installation mit frischem Issue (verbindliche Anwenderentscheidung, in `requirement.md` verankert).
