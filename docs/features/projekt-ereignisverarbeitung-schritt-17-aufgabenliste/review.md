# Plan-Review (Schritt 17)

Prüfung des Umsetzungsstands gegen `plan.md` und `requirement.md` nach Abschluss der Implementierung.
Hinweis: In dieser Umgebung stehen keine Unteragenten zur Verfügung; die Review wurde von der
Leitinstanz mit frischem Blick auf die finalen Artefakte (nicht auf die eigenen Entwürfe) geführt.

## Abdeckung der Akzeptanzkriterien

| Kriterium | Nachweis | Status |
|-----------|----------|--------|
| 1. Orchestrierte Aufgabe in zentraler Liste UND Projektliste, aus beiden aufrufbar | `OrchestratedTaskList_McpCreationDedupeAndControl_E2E`: Seitenleisten-Eintrag `WorkItemNavigate:{title}` wird gefunden, angeklickt und die Detailansicht zeigt im Info-Panel den Titel; anschließend `OpenWorkItemsList`-Eintrag im Projekt, Doppelklick-Öffnung, erneuter Titelnachweis. Screenshots `schritt17-a-01/02/03/04`. | erfüllt |
| 2. Funktional wie klassische Aufgabe: eigene Prompts, Berechtigungen unverändert | `OrchestratedTaskAcp_McpSendPromptChatVisibilityAndEditing_E2E`: manueller Prompt `MANUAL-ACP-PROMPT-*` über denselben `SendAcpPrompt`-Bedienweg wie klassische Aufgaben, Berechtigungskarte erscheint und wird mit „Einmal erlauben" beantwortet, `ACP_TEST_DONE` quittiert die Ausführung. Screenshots `schritt17-b-02/03`. | erfüllt |
| 3. Orchestrierer-`send_prompt` im selben Aufgaben-Chat | Szenario B: `send_prompt` über echten MCP-JSON-RPC-Weg (initialize → start_cli → CONFIRMATION_REQUIRED → bestätigte Zustellung), Text `ORCH-ACP-PROMPT-*` erscheint als Benutzernachricht im selben Session-Chat (`WaitForAcpEntryText`). Szenario A zusätzlich in CLI-Modus: Zustellung `delivered` in dieselbe laufende Session. Screenshot `schritt17-b-01`. | erfüllt |
| 4. sourceKey-Dedupe unverändert, keine Duplikate, keine separate Orchestrierungsliste | Szenario A: Wiederholter `start_issue_task` mit neuer requestId meldet vertragsgemäß `ALREADY_ACTIVE` mit derselben workItemId (die Aufgabe läuft zu diesem Zeitpunkt; der `deduplicated:true`-Erfolgspfad für nicht laufende Wiederverwendung ist in `OrchestrationMcpToolServiceTests.StartIssueTask_CreatesStartsAndDeduplicates` unit-abgedeckt); DB-Nachweis genau einer IssueReference zu Issue 42; `Assert.Single` auf den Listeneintrag; kein `OrchestrationWorkItemsList`-Element existiert. Screenshot `schritt17-a-05`. | erfüllt |
| 5. Ist-Verifikation dokumentiert, kleine Lücken gezielt behoben oder begründet | `inventory.md` dokumentiert den strukturellen Ist-Zustand; L2 (keine Herkunftsmarkierung orchestrierter Prompts) ist als gewollt einheitlich begründet; L3 (fehlende testseitige MCP-Zugangsnaht) wurde als einzige Änderung test-only geschlossen. | erfüllt |

## Plan-Treue

- Der Plan sah genau eine produktive Änderung vor: die test-only MCP-Zugangsnaht im
  Aufzeichnungs-Backend (L3). Umgesetzt exakt so: `RecordingOrchestrationAgentBackend` ist nur
  aktiv, wenn `SOFTWARESCHMIEDE_TEST_ORCHESTRATION_LOG` gesetzt ist — Produktivbetrieb unberührt.
- Kein Umbau der Aufgabenliste, keine neue Aufgabenart, keine Technikliste — Scope-Ausschlüsse eingehalten.
- FlaUI-Konsolidierungsregel eingehalten: zwei konsolidierte Testmethoden statt je Aspekt eine
  (Szenario A: Erzeugung+beide Listen+Öffnen+send_prompt+Dedupe; Szenario B: ACP-Chat+Bedienung).

## Feststellungen ohne Korrekturbedarf

1. `EnsureNavigationExpanded` aus dem Standard-Repertoire erwies sich im Dashboard-Kontext als
   kontraproduktiv (der Modus-Umschalter ist dort strukturell verborgen, der Helfer klappt die
   standardmäßig offene Navigation dann zu). Im Test durch eine klickwiederholende, zustandsprüfende
   Navigation ersetzt — Testinfrastruktur-Detail, kein Produktivbefund.
2. Die Projekt-Aufgabenliste liegt bei aktiver Orchestrierung unterhalb der Orchestrierungs-Kachel
   außerhalb des Scroll-Viewports. Das ist konsistent zur bestehenden Stitch-Struktur und kein
   Schritt-17-Befund; der Test scrollt vor der Prüfung ans Ende.

## Ergebnis

Plan vollständig und scope-rein umgesetzt; keine Iteration erforderlich.
