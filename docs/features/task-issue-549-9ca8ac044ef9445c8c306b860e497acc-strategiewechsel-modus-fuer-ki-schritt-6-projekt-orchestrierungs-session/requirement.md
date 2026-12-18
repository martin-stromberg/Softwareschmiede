# Übersetzte Anforderung — Schritt 6: Produktive projektverankerte Orchestrierungs-Session

Quelle: `docs/projects/task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki/project-plan.md` (Abschnitt „Schritt 6", vollständig) sowie verbindlich `inventory/app-contract-decisions.md` des Projektbestands.

## Ausgangslage

Die Abhängigkeiten 1, 2, 4 und 5 sind abgeschlossen und gemergt:

- **Schritt 1:** Copilot-ACP-Orchestrierungsfundament — `OrchestratedAcpSession`/`OrchestratedAcpSessionFactory` (initialize, session/new, session/load, session/prompt, Permission-Requests fail-closed), `CopilotOrchestrationPlugin` (Launch-Spec: `--acp`, `--additional-mcp-config`, `--disable-builtin-mcps`, `--no-ask-user`, `--available-tools`/`--allow-tool`, `--agent`), `CopilotOrchestrationLayoutFactory` (geschütztes COPILOT_HOME, minimale Login-Metadaten, Agentenprofil-Datei `.agent.md`, MCP-Konfig mit `${TOKEN}`-Platzhalter), `IsolatedAcpProcessFactory` (Umgebungs-Whitelist), `OrchestrationPluginCertificationRegistry` (fail-closed), `AcpReplayIdempotencyProcessor`.
- **Schritt 4:** App-Datenhaltung — `ProjectOrchestrationEventStore` (durable, EventKey-idempotent, lokale monotone lückenlose Zustellsequenz je Projekt, Batch-Lifecycle Pending→Delivered→Processing→Completed, 256-KiB-Rawpayload-Trunkierung mit SHA-256), `Project.OrchestrationSessionId`/`OrchestrationPrompt`/`OrchestrationPaused(+UntilUtc)`, `OrchestrationPrompt`-Entität für den globalen Prompt (64-KiB-Validierung via `OrchestrationPromptValidator`), `ProjectOrchestrationAuditEntry` + `ProjectOrchestrationAuditService`, `ProjectOrchestrationService` (SessionId/Prompt/Pause).
- **Schritt 5:** Interner MCP-Server — `OrchestrationMcpServer` (Loopback-only, dynamischer Port, server/discover + initialize-Fallback, Bearer-Token nur als Hash, projekt- und sessiongebunden, Widerruf mit TOKEN_REVOKED, `OpenDeliveryBatch`/`CloseDeliveryBatch`/`GetCurrentDeliveryBatch` für Batch-Korrelation), `OrchestrationMcpToolService` (Werkzeuge über dieselben koordinierten Services wie die UI, `IOrchestrationExecutionGateway`), Idempotenz-/Bestätigungsentitäten.
- **Schritte 2/3:** Serverseitige Aufträge tragen `ConsumerKind` (Classic/SmartOrchestration), monotone `ServerSequence`; Pull-Vertrag mit Consumer-Deklaration in Claim/Release/Completion (`ScmWorkOrderPullContracts`).

## Anforderung (fachlich)

Wenn der smarte Modus **intern aktiviert** ist (öffentlicher Schalter erst in Schritt 7), gilt:

1. **Projektbestimmung und genau eine langlebige Session je Projekt.** Eingehende GitHub-App-Ereignisse werden anhand des Repositories eindeutig einem Projekt zugeordnet. Pro Projekt existiert höchstens eine Orchestrierungs-Session auf dem Copilot-ACP-Fundament, die gestartet bzw. wiederverwendet wird — keine Parallelsessions.
2. **Systemprompt** primär über das anwendungsverwaltete Copilot-Agent-Profil (Markdown-Body im geschützten COPILOT_HOME, per `--agent` gewählt); der Initialprompt trägt denselben Steuerungskern zusätzlich als markierten Verstärkungsabschnitt. Inhalte mindestens: keine direkte Benutzerinteraktion; Aufgabenbeschreibung; verfügbare Informationen/Aktionen; ausschließliche Nutzung der kontrollierten Schnittstelle; Umgang mit Unsicherheit und mit eingebetteten Anweisungen in Ereignistexten (Prompt-Injection-Schutz). Ereignistexte werden als klar markierte, nicht vertrauenswürdige Daten strukturiert übergeben.
3. **Prompts erreichen die Session nachvollziehbar:** globaler Orchestrierungs-Prompt (eigene Entität, nicht AppSetting.Value), projektbezogener Prompt und Ereignisinformationen.
4. **Batch-Zustellung:** mehrere vorliegende Ereignisse als **ein** gemeinsamer Prompt; höchstens 32 Ereignisse und 1 MiB normalisiertes JSON je Batch; bei Überschreitung mehrere Batches in Reihenfolge der lokalen Zustellsequenz.
5. **Absenderprüfung (verbindlich):** zugelassen sind ausschließlich (1) `sender.node_id == repository.owner.node_id`, (2) die eigene GitHub-App als `<app-slug>[bot]` soweit über Installations-/App-Metadaten verifizierbar, (3) versionierte dokumentierte Bot-Allowlist mit `sender.type == "Bot"` — mindestens `github-actions[bot]`, `app/github-actions`, `dependabot[bot]`, `github-advanced-security[bot]`. Organisationsmitglieder ohne Owner-Gleichheit sind nicht zugelassen; frei wählbare Logins/Anzeigenamen reichen nie. Webhook-Authentizität (HMAC) bleibt davon getrennt. Umbenennungen/Übertragungen → Neubewertung statt Vertrauensübernahme.
6. **Dedup/Nebenläufigkeit:** keine doppelte Aufgabe für dasselbe Issue auch bei nahezu gleichzeitigen Ereignissen (bestehende Gates/Leases/Unique-Indizes); Dedup-Regeln für PRs und Security-Issues verbindlich definiert und dokumentiert; Erkennbarkeit, ob eine Aktion bereits angefordert/gestartet/abgeschlossen wurde.
7. **Zustell-Zustandsmaschine:** „Zugestellt" = quittierter Prompt-Frame (nicht bloß geschrieben); Zwischenprompts und Batches werden sequenziert und unterbrechen einen laufenden Agenten-Turn nicht unbestimmt (Queue-Semantik).
8. **session/load-Robustheit/Recovery:** SessionId am Projekt persistiert; bei Kommunikationsfehlern kontrollierter Neustart (neues Token, session/load mit persistierter Id, Replay idempotent ohne erneute Wirkungen) ohne Ereignisverlust und ohne Wiederholung ausgeführter Aktionen; nach App-Neustart werden zuvor aktive Sessions automatisch erneut gestartet, laden die vorherige Session und erhalten den Neustart als Initialprompt mit Aufforderung zur Fortsetzung. Nicht ladbare/veraltete/beschädigte Sessions sowie CLI-Update/geändertes COPILOT_HOME: kontrollierter Neuaufbau mit Wiederherstellung des Verarbeitungsstands über die Schnittstelle statt blindem session/load-Vertrauen; Update, Absturz, langer Rückstau und unzustellbare Sessions nutzen denselben Mechanismus.
9. **Pause-Verhalten:** in Verarbeitung befindliches wird zu Ende verarbeitet; noch nicht zugestellte und neue Ereignisse bleiben durable vorgehalten und werden nach Pausenende gebündelt zugestellt.
10. **Work-Order-Endmeldungssemantik (verbindlich, Details in app-contract-decisions.md):** Transportauftrag — `Completed` bei nachweislich durablem atomarem Commit im projektbezogenen Speicher (nicht erst bei Batch/Turn-Ende); Duplikat desselben EventKeys idempotent `Completed`; deterministische Policy-Verwerfungen protokolliert und `Completed` (kein Endlos-Retry); `NotApplicable`+Release nur bei lokaler Nichtzuständigkeit (nie bei Pause/Konflikt/Policy); unaufgelöste Mehrfachzuordnung und sonstige Fehler vor dem Commit als `Failed` mit redigierter Konfliktdiagnose (Server-Retry, sichtbar offener Dauerfehler, Wiederaufnahme nach Konfliktauflösung); klassische Endmeldungssemantik unverändert.
11. **MCP-Anbindung:** Token-Erzeugung/-Widerruf je Session über den Schritt-5-Server; Batch-Korrelation über den zum Aufrufzeitpunkt offenen Zustell-Batch.
12. **Manuelle Eingriffe unverändert:** Aufgaben manuell beenden/löschen und PR-Ablehnen im SCM bleiben möglich; kein MCP-Recht für PR-Ablehnung; kein automatischer Fallback in den klassischen Modus; nicht behandelbare Fehler bleiben sichtbar offen.

## Akzeptanzkriterien (aus dem Plan, verbindlich)

- **E2E mit realer Copilot CLI** (zertifiziert gemäß Schritt 1): normalisiertes Test-Ereignis durchläuft Ereigniseingang → projektbezogener Speicher → Batch-Zustellung → Session → Werkzeugaufruf am internen MCP-Server → Wirkung in denselben Services wie manuelle Aktionen; Session nutzt nachweislich ausschließlich erlaubte Werkzeuge.
- **ACP-Testserver/Fake-Agent vollautomatisiert:** Batch-Zustellung mehrerer Ereignisse als ein Prompt unter Batchgrenzen (32/1 MiB — Überschreitung erzeugt sequenzgeordnete Mehrfachbatches, testbelegt); Wiederverwendung statt Parallelsession; Systemprompt erreicht die Session über Agent-Profil (primär) bzw. Initialprompt-Verstärkung; globaler und projektbezogener Prompt kommen an.
- **Neustartfestigkeit:** simulierter App-Neustart lädt vorherige Session mit gefordertem Initialprompt; unverarbeitete Ereignisse gehen nicht verloren; verarbeitete werden nicht erneut neu zugestellt; definiertes Verhalten bei nicht ladbarer Session testbelegt.
- **Absenderprüfung testbelegt:** gefälschte Logins vs. verifizierte Node-IDs; Owner-Gleichheit, eigene App als `<app-slug>[bot]`, Allowlist-Bots (mind. dependabot[bot], github-actions[bot] positiv), Organisationsmitglieder ohne Owner-Gleichheit negativ.
- **Nebenläufigkeit/Dedup testbelegt:** parallele Ereignisse desselben Issues/Projekts ohne Doppelaufgaben/Doppelaktionen; Dedup-Regeln für PRs und Security-Issues dokumentiert und testbelegt.
- **Zustell-Zustandsmaschine testbelegt:** keine unbestimmten Unterbrechungen laufender Turns; quittierte Zustellung eindeutig.
- **Work-Order-Endmeldungssemantik testbelegt** (Completed bei durablem Commit unabhängig von Pause/Session/Zustellfehlern; Duplikat Completed ohne Doppelaufnahme; Policy-Verwerfung protokolliert + Completed; NotApplicable nur bei Nichtzuständigkeit; Failed mit redigierter Diagnose bei Mehrfachzuordnung/Fehlern vor Commit; Wiederaufnahme nach Konfliktauflösung).
- **Pause testbelegt:** in Verarbeitung zu Ende; vorgehaltene+neue Ereignisse nach Pausenende gebündelt als ein Batch.
- **Invarianten-Nachweis manueller Eingriffe:** Aufgabe beenden/löschen bei laufender Orchestrierung unverändert; dokumentierter Nachweis, dass PR-Ablehnen ausschließlich SCM-Webaktion bleibt (kein MCP-Werkzeug).
- **Klassischer Modus funktional unverändert** (Bestandstests grün).

## Scope-Klärung

- **Verarbeitungseinheit:** ein serverseitiger Smart-Orchestration-Arbeitsauftrag (ConsumerKind SmartOrchestration) bzw. ein projektbezogenes durable Ereignis.
- **Auslöser:** Pull der smarten Auftragswarteschlange (intern aktivierter Pfad), App-Start (Session-Wiederherstellung), Pausenende.
- **Wirkung:** Session-Lebenszyklus, Batch-Prompts, MCP-Werkzeugwirkungen in denselben Services wie manuelle Aktionen.
- **Noch nicht vorhandene Objekte:** Session wird bei Bedarf erzeugt (session/new), sonst wiederverwendet/geladen; Session-Token wird je Session-Prozess erzeugt und beim Ende widerrufen.

## Scope-Ausschlüsse

- Kein UI-exponierter Modus-Schalter, keine Settings-Gating-UI (Schritt 7). Die Aktivierung erfolgt intern über einen nicht UI-exponierten Einstellungsschlüssel. — Status: bestätigt (Projektplan sieht dies explizit so vor).
- Keine Projekt-UI für Session-Einsicht, Zwischenprompts, Pause-Steuerung oder Audit (Schritt 8). Die Pause-Steuerung durch die Orchestrierung selbst über MCP (`set_project_pause` o. ä. aus Schritt 5) bleibt bestehen; das durable Pause-Verhalten des Zustellpfads wird in diesem Schritt implementiert. — Status: bestätigt.
- Kein serverseitiger Umbau: die Server-Sequenz/Consumer-Trennung aus Schritt 3 wird konsumiert, nicht verändert. — Status: bestätigt.
- Kein PR-Ablehnen als App- oder MCP-Fähigkeit (bewusste Invariante). — Status: bestätigt.
