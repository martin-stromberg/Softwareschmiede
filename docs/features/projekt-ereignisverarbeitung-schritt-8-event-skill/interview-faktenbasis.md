# Interview-Faktenbasis — Schritt 8: Event-Behandlungs-Skill

> Kompiliert aus dem realen Code (Stand nach Merge der Schritte 1-7). Grundlage für das Nutzerinterview.

## 1. Die elf MCP-Vertragswerkzeuge

Quelle: `docs/contracts/internal-mcp-tools-v1.md` (verbindlicher Vertrag `softwareschmiede.orchestration.mcp.v1`), implementiert in `OrchestrationMcpToolService.cs` + `OrchestrationMcpServer.cs`. Server: `http://127.0.0.1:{dynPort}/mcp`, JSON-RPC 2.0, Bearer-Token projekt- und sessiongebunden.

**Lesend (3):** `list_project_events` (Ereignisse in strikt aufsteigender localSequence; Filter status/afterSequence/limit≤100), `list_work_items`, `get_work_item_status`.

**Mutierend (8)** — jedes verlangt `requestId` (Idempotenz): `start_issue_task`, `start_security_issue_task`, `start_pull_request_task`, `start_cli`, `stop_cli`, `complete_work_item` (OPEN_TODOS blockiert), `set_project_pause`, `send_prompt` (≤64 KiB).

**Bestätigungsschranke:** `stop_cli`/`complete_work_item`/`send_prompt` bei laufender KI → CONFIRMATION_REQUIRED mit confirmationId (5 Min, einmalig). Fehlercodes u. a.: `ORCHESTRATION_DISABLED`, `ORCHESTRATION_RULEBOOK_MISSING`, `ORCHESTRATION_SESSION_NOT_GOVERNED`, `ALREADY_ACTIVE`, `PAUSED`, `IDEMPOTENCY_CONFLICT`. Jeder Aufruf wird auditiert.

## 2. Event-Arten und Nutzdaten

Normalisierung serverseitig; Vertragsversion 2 (`ScmNormalizedEvent`). 13 stabile Kinds: `issueOpened, issueCommentAdded, pullRequestOpened, pullRequestCommentAdded, issueAssigned, pullRequestAssigned, pullRequestReviewRequested, issueClosed, pullRequestClosed, issueReopened, securityVulnerabilityOpened, securityVulnerabilityClosed, workflowRunFailed`.

Nutzdaten u. a.: `EventKey`, `ServerSequence`, `Kind`, `EventType` (roh z. B. issues.opened), `CommentForm`, `Merged`, `CloseReason`, `Repository` (NodeId/FullName/DefaultBranch), `Sender`, `Reference` (Number/NodeId/HtmlUrl/Title), `Body`, `OccurredAt`, Personen-Felder (`Assignee`, `RequestedReviewer`, `Actor`), Kontexte `PullRequest` (Head/Base-Ref, Draft, Merged), `SecurityAlert` (GhsaId, Severity, PackageName), `WorkflowRun` (Conclusion, HeadBranch, PR-Verknüpfungen), `RawPayload`(+Sha256, ggf. trunkiert).

## 3. Batch-Verhalten (final nach Schritt 7)

- Festes, nicht gleitendes Sammelfenster **2 s**, Deadline am ältesten Pending-Ereignis; Zwischenprompts unterbrechen nicht, sondern haben bei jeder Neubewertung Vorrang.
- Grenzen: max **32** Ereignisse und max **1 MiB** summierte Nutzdaten; sequenzgetreu (strikt aufsteigende localSequence); übergroßes Einzelereignis = Eigenbatch (kein Verklemmen).
- Batch-Prompt-Struktur: (1) erneut verankertes Regelwerk VOR den Daten, (2) Einleitung + optionaler Wiederzustellungs-Hinweis, (3) JSON-Array der Ereignisse zwischen frischem kryptografischem Boundary-Paar `BEGIN_/END_UNTRUSTED_EVENT_DATA_{hex}` je Batch.

## 4. Ergänzungsprompt-Verankerung

- Global: Datensatz `OrchestrationPrompt` Key `global` (UI: Einstellungen); projektbezogen: `Project.OrchestrationPrompt` (UI: Projektdetail). Kombination zu „Anwenderhoheitliches Orchestrierungsregelwerk" mit beiden Unterabschnitten.
- Verankert im Session-Systemprompt, im Agentenprofil UND in jedem Batch-Prompt. Mindestens einer muss gefüllt sein (DF-4), sonst blockiert. Speichern erzwingt sofortigen kontrollierten Session-Neuaufbau (Konversation verloren, Ereignisse/Zwischenprompts bleiben).
- Host-Vertrag geht im Konflikt vor; Regelwerk kann Injection-Schutz/Idempotenz/Schnittstelle nie aushebeln.

## 5. Skill-Brücke

- Kanonischer Name `softwareschmiede-scm-events`, Datei `SKILL.md`; Quelle ausschließlich `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\`. App erzeugt/ändert den Skill nie — nur Snapshot-Spiegelung ins isolierte Orchestrierer-Home (Devin + Copilot).
- Budgets fail-closed: ≤50 Dateien, ≤1 MiB gesamt, ≤8 Verzeichnisebenen. Symlinks/Junctions abgelehnt. Kohärenz-Manifest mit Retry, Fremdbestand ohne Provenienzmarker nie gelöscht. Fehlende Quelle → alter Spiegel entfernt.
- Empfehlung: im globalen Prompt zentral auf den Skill hinweisen („Beachte den Skill softwareschmiede-scm-events und folge seinen Anweisungen.").

## 6. Klassischer Aufbereitungs-/Umsetzungs-Workflow (Referenzrahmen)

- **Issue-Aufbereitung (klassisch):** fester Prompt prüft Qualitätskriterien → genau eine `issueBodyUpdate`-Aktion (optimierte Beschreibung ersetzt Body, Titel unverändert) + eine `comment`-Aktion (Analyse: Schwächen, offene Fragen, Alternativen, Risiken, Zielkonflikte); Kommentar-Anwendung per Schalter; geschlossenes Issue → keine Änderung.
- **Umsetzung (klassisch):** Eyes-Receipt auf Kommentare, Exchange-Protokoll, Antwort-Aktionen (Comment/Reaction/PullRequest/IssueBodyUpdate), Attachments bis 10 MiB/16 Dateien, Abschlussreport, PR-Erstellung via `GitOrchestrationService` (Branch pushen → PR gegen Basis, Auto-Close des Issues via Body).

## 7. Zwischenprompt-Möglichkeit

Durable FIFO-Queue in der Projektdetailansicht (≤64 KiB); asynchrone Zustellung respektiert Turn-Ende/Pause. Keine Rückfragen möglich (nichtinteraktiv). Bei deaktiviertem Projekt/fehlendem Regelwerk: eingeschränkte prompt-only-Session (keine Ereignisdaten). Relevanz für Eskalation: Nutzer kann jederzeit steuernd eingreifen; Agent soll Eskalationsbedarf knapp in Abschlussantworten vermerken.
