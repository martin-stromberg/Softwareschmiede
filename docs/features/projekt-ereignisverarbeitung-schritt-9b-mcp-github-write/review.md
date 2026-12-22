# Plan-Review

## Ergebnis

**Status:** Vollständig umgesetzt

## Dokumentierte Abweichung vom Lifecycle

Dieses Review wurde nicht durch einen frischen Unteragenten erstellt, weil diese Ausführungsinstanz technisch keine Unteragenten starten kann (siehe Hinweis in `todo.md`). Es wurde mit der Prüfperspektive des Skills `review-plan` selbst durchgeführt; jede Zeile nennt die selbst geprüfte Fundstelle.

## Umgesetzte Planelemente

- [x] Vier SCM-Schreibwerkzeuge `comment_add`, `reaction_add`, `issue_body_update`, `issue_assign` im maschinellen Vertrag — `McpToolContract.cs` Zeilen 134-153 (Fundstelle selbst gelesen)
- [x] Drei Ledger-Werkzeuge `list_event_ledger`, `upsert_event_ledger_entry`, `delete_event_ledger_entry` — `McpToolContract.cs` Zeilen 154-165
- [x] Dreistufiges Ereigniskontext-Gate plus Pausensteuerung für alle Schreib- und Ledger-Schreibwerkzeuge — `OrchestrationMcpToolService.cs` `CheckOrchestrationEventAccessAsync`, Aufrufe in `ScmWriteAsync` (Zeilen 1102-1110) und `UpsertEventLedgerEntryAsync` (Zeilen 1433-1441)
- [x] Fachliche Validierung vor der Bestätigungsschranke — `ScmWriteAsync` mit ausdrücklichem Begründungskommentar (Zeilen 1120-1124)
- [x] Bestätigungsschranke bedingungslos für `comment_add`/`issue_body_update`/`issue_assign`, nicht für `reaction_add` — `ScmWriteAsync` Zeile 1153 (`requiresConfirmation`); Aufgabenbindung entfällt (Guid.Empty, Zeile 1157 mit Kommentar)
- [x] Payloadbindung der Bestätigung über SHA-256 der kanonisierten Nutzlast ohne confirm/confirmationId/requestId — `ComputePayloadHash` (Zeilen 592-594) mit `McpJsonUtilities.Canonicalize(arguments, excludeConfirmFields: true)`; Prüfung in der Konsumierung (Zeilen 553-557)
- [x] Providerneutraler Vertrag `IScmIssueAssignmentWriter` — `src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/IScmIssueAssignmentWriter.cs`
- [x] GitHub-Selbstzuweisung zustandsbasiert idempotent mit Repository-/Viewer-Identitätswächter, CanWrite-Prüfung, PR-Ausschluss und `outcomeUncertain` bei unbestätigter Antwort — `GitHubPlugin.EventAssignments.cs` (vollständig gelesen); `GitHubPlugin.cs` implementiert die Fähigkeit
- [x] Additive Vertragsfelder `ContentNodeId`/`ContentDatabaseId` am normalisierten Ereignis — `ScmEvents.cs` Zeilen 154-155; Befüllung im `GitHubWebhookEventTransformer.cs` Zeilen 455-456 sowie Durchreichung im Exchange-Protokoll (Zeilen 702-703, 751)
- [x] Auflösung der numerischen Provider-Kennung aus ingestierten Ereignissen (kein Rohpayload-Parsing), dual-casing, Zahlen-Fallback — `ResolveContentDatabaseIdAsync`/`LoadRecentNormalizedPayloadsAsync` (Zeilen 1307-1325, 1779-1786, Begrenzung auf 200 jüngste Nutzlasten)
- [x] Deterministische serverseitige Aktions-ID `mcp-`+Nutzlast-Hash für den Provider-Reconcile — `BuildResponseRequestAsync` (Zeile 1191)
- [x] Typisierte Providerfehler mit `failureKind`/`outcomeUncertain`/`retryAfterUtc` — `ScmProviderErrorResult` (ab Zeile 1337)
- [x] RawPayload-Korrektur: ausgabeseitige rekursive Entfernung von `rawPayload` bei `includeRawPayload=false` inklusive persistierter Alt-Ereignisse — `ScrubRawPayloads` (Zeilen 1942-1963) mit Aufruf in `list_project_events` (Zeile 268)
- [x] EF-Migration rein additiv — `src/Softwareschmiede/Migrations/20261222162418_AddOrchestrationEventLedger*.cs` mit Unique-Index Projekt+EventKey; DbContext und ModelSnapshot konsistent
- [x] Ledger-Statusmenge serverseitig erzwungen (`new`/`inProgress`/`completed`/`discarded`), abwesende optionale Felder bleiben unverändert, explizites `note:null` löscht — `UpsertEventLedgerEntryAsync` (Zeilen 1443-1480); Löschen zustandsbasiert idempotent
- [x] Audit-Anzeigenamen der sieben neuen Werkzeuge — `ProjectOrchestrationAuditDisplayNames.cs`
- [x] Vertragsdoku additiv erweitert inkl. Vertragsgeschichte — `docs/contracts/internal-mcp-tools-v1.md` Zeilen 6-10 und Werkzeugsektionen
- [x] Hilfedokumentation — `docs/help/projekte/orchestrierung-betrieb.md` (Grenzen-Tabelle, SCM-Schreibwerkzeuge/Ledger, Delegation)
- [x] Skill-Anpassung Ledger + Delegation, beide Ablagen inhaltsgleich — `diff` ohne Ausgabe (SYNCED) zwischen `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md` und `docs/features/projekt-ereignisverarbeitung-schritt-8-event-skill/skill-entwurf/SKILL.md`

## Umgesetzte Planelemente der nachträglichen Scope-Erweiterung (Delegation)

- [x] Werkzeugbeschreibungen der drei `start_*_task`-Werkzeuge korrigiert (kein „Anstoßen" der Verarbeitung mehr) — `McpToolContract.cs` Zeilen 102, 106, 110; gleiche Korrektur bei allen drei Startwerkzeugen, weil der Defekt mechanismusidentisch ist
- [x] `send_prompt`-Beschreibung präzisiert (einziges Zustellungswerkzeug, Bestätigung) — `McpToolContract.cs` Zeile 130
- [x] Systemprompt-Abschnitt „KI-Sessions steuern und Aufgabenausführungen delegieren" mit Delegationspflicht, Prompt-Inhalt-Guidance, Bestätigungsrundtrip und ausdrücklichem Automatismus-Verzicht — `OrchestrationPromptComposer.cs` Zeilen 47-68; abgesichert durch `OrchestrationPromptComposerTests.SystemPrompt_ShouldExplainSessionDelegation`
- [x] Negativnachweis kein hostseitiger Automatismus: im MCP-Service existiert keine Prompt-Komposition im Startpfad (benannter Suchraum: `OrchestrationMcpToolService.cs`, Suchmuster `SendPrompt|promptText|InitialPrompt` — einzige Treffer im expliziten `send_prompt`-Dispatch, Zeilen 612/1034-1073)
- [x] Live-Lauf nicht manuell anstoßen — in `requirement.md` verbindlich verankert

## Hinweise

- Bewusste, dokumentierte Abweichung vom Planwortlaut §6: Innerhalb von `normalizedEvent` bleiben die inhaltsfreien Nachweisfelder `rawPayloadSha256`/`rawPayloadTruncated` erhalten (nur `rawPayload` selbst wird entfernt); der Plan sah „entfernt oder leergesteuert" für alle drei Felder vor. Die Akzeptanzanforderung 7 (keine Rohpayload, weder eigenständig noch eingebettet) ist erfüllt; Release Notes und Code-Kommentar dokumentieren die Beibehaltung der inhaltsfreien Nachweise ausdrücklich.
