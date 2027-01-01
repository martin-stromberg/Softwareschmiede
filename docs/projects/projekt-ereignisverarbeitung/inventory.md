# Bestandsaufnahme: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Stand: 2026-12-20, Basis `origin/staging` (91731462)
Detailanalysen mit allen Fundstellen (Datei:Zeile) in `inventory/`:

- [server-ereignispipeline.md](inventory/server-ereignispipeline.md) — Status-Server: Webhook-Eingang, Persistenz, Fanout, Abruf/Lease, Reconciliation, Tokens
- [client-pull-orchestrierung.md](inventory/client-pull-orchestrierung.md) — WPF-App: Pull-Dienst, Zertifizierung, Ingestion, Projektzuordnung, Orchestrierungs-Host-Lebenszyklus, SQLite-Persistenz
- [prompts-plugins-worker.md](inventory/prompts-plugins-worker.md) — Prompt-System, Plugin-Auflösung, Worker-Ausführung, Skill-Mechanismus

## 1. Status-Server (server/Softwareschmiede.StatusServer)

**Was funktioniert (Bausteine, auf denen aufgebaut werden kann):**

- Webhook-Eingang ist **durable vor Quittierung**: `202 Accepted` erst nach committeter SQLite-Transaktion (Rohbeleg + Fanout-Aufträge atomar); Transformationsfehler → `500`, GitHub kann wiederholen.
- **Lease-Protokoll** mit `POST /claims`, `/claims/release`, `/completion`, Retry-Staffel 30 s–30 min, `MaxAttempts = 8` — Client-Absturz nach Abruf ist nicht verlustig; abgelaufene Leases werden wieder abholbar.

**Gaps gegen die Anforderungen:**

- **Fanout-Verwaising (FA-1/FA-2):** Fanout nur zum Ereigniszeitpunkt über die damals existierenden Token-Consumer-Arten (`GitHubWebhookIngestionService.cs:103-110`). Kein Nachrüst-Mechanismus; auch die Reconciliation kann es nicht heilen (fortschreitendes Scanfenster, `GitHubWorkOrderReconciliationService.cs:71-73`). Ereignisse vor dem ersten Smart-Token verwaisen dauerhaft und lautlos.
- **Fail-Closed-Falle:** Token-Consumer-Art ist serverseitig authoritative, Default `Classic`, bei ungültiger Formularangabe still zurückgesetzt (`AdminEndpoints.cs:220-227`), **nachträglich nicht änderbar**.
- **Kein Push:** Clients müssen pollen; nie abgeholte Pending-Aufträge ohne Retention.
- **Keine Aggregation (FA-5 serverseitig):** `GET /pending` liefert unverdichtete Einzel-DTOs.

## 2. WPF-App: Pull, Ingestion, Orchestrierungs-Host (src/Softwareschmiede)

**Was funktioniert:**

- **Batching/Dedupe existiert bereits clientseitig (FA-5-relevant):** bis zu 32 Ereignisse/1 MiB sequenzgetreu in einem gemeinsamen Boundary-geschützten Prompt (`ProjectOrchestrationEventStore.CreateDeliveryBatchAsync`, `OrchestrationPromptComposer.BuildBatchPrompt`); Dedupe über `EventKey` + Verarbeitungsmarker robust, Ereignisse überleben App-Neustarts durable.
- **Projektzuordnung (FA-3) sauber:** kanonischer Alias-Vergleich, Mehrfachzuordnung → `Failed` mit Konfliktdiagnose statt stillem Verlust, Provider-Gegenprobe.

**Gaps:**

- **Pull-Fehlerbehandlung blind (FA-2):** `ScmSmartWorkOrderPullService.IsTransientCommunicationError` behandelt **jede** `ScmWorkOrderPullApiException` — auch permanente serverseitige Ablehnungen — als transient: endloser 60-s-Retry, keine Eskalation, generischer Anwender-Statustext.
- **Aktivierungszertifizierung prüft End-to-End-Abholfähigkeit nicht:** MCP-Vertrag nur gegen lokalen `OrchestrationMcpTestServer`; keine Prüfung von Token-Consumer-Art/Server-Erreichbarkeit für Pull.
- **Orchestrerer-Crash ohne Wiederbelebung (mechanismusgenau erklärt):** In `ProjectOrchestrationSessionHost.RunAsync` sind die Cleanup-Operationen im catch-Block selbst nicht abgesichert — eine `database is locked`-Ausnahme dort verlässt die Schleife, `runTask` faultet unbeobachtet (keine Continuation in `ProjectOrchestrationHostRegistry.EnsureHost`). **Kein periodischer Watchdog/Rescan** — Wiederbelebung nur ereignisgetriggert oder bei App-Neustart/Pluginwechsel/Quarantäne-Aufhebung.
- **SQLite produktiv ohne Lock-Resilienz:** `App.xaml.cs:295` nacktes `UseSqlite` ohne `busy_timeout`, ohne WAL, ohne `EnableRetryOnFailure`; der einzige Busy-Timeout-Interceptor ist Integrationstest-Hilfsmittel.

## 3. Prompt-System, Plugins, Worker (src/Softwareschmiede)

**Gaps gegen die Designfestlegungen (DF-1/DF-2) und FA-4:**

- **Systemprompt enthält Verhaltenspolitik** entgegen DF-1: `OrchestrationPromptComposer.BuildSystemPrompt` enthält neben Mechanismus auch Politik („Du bewertest SCM-Ereignisse… Aufgaben anlegen und starten…").
- **Nutzer-Prompts nur im Initialprompt** (`ProjectOrchestrationSessionHost.cs:916`) — nicht im Systemprompt/AGENTS.md und **nicht in Batch-Prompts**; bei Session-Wiederaufnahme/Batching ohne Wirkung.
- **`scm.prompt.append.*` im smarten Pfad vollständig wirkungslos** (verifiziert: einzige Verwendung `ScmEventOrchestrator.cs:412`, klassischer Pfad). `send_prompt` reicht LLM-Text wörtlich durch, keine hostseitige Ergänzung, kein automatischer Worker-Initialprompt.
- **Kein Skill-Mechanismus existiert** — keine SKILL.md-Erzeugung, keine skills/-Verzeichnisse in isolierten Devin-/Copilot-Homes, keine Entität/Dienst/Einstellung. `SkillDefinitionen`-Tabelle ist toter Altbestand. **Das ist der zentrale technische Befund für FA-4.**
- **Plugin-Auflösung blind (#587 verifiziert):** Orchestrierter Startpfad nutzt `ResolveDevelopmentAutomationPluginAsync` mit expliziter Copilot-Bevorzugung (`GetAiFallbackSortKey`, `PluginSelectionService.cs:410`); der korrekte aktivierungs-/projektbewusste Resolver nur im klassischen Pfad.
- **Kein Aufbereitungskonzept im smarten Pfad:** `ScmIssuePreparationPrompt` nur klassisch; ob/wie aufbereitet wird, entscheidet allein das Orchestrierer-LLM.
- Nuance: Devin-Plugin bildet Berechtigungsmodus inzwischen protokollseitig als ACP-Session-Modus ab (`DevinPlugin.cs:230-267`); inkompatible Startflags werden verworfen (nur Log-Warnung).

## 4. Testabdeckung (bereichsübergreifend)

- Serverseitig Tests für Ingestion/Fanout/Lease vorhanden; Details in den Detaildateien.
- **Testlücken:** kein Test für den Catch-Block-Escape des Orchestrierungs-Hosts, keiner für Pull-Abholfähigkeit bei Aktivierung, kein Test für Fanout-Nachrüstung (existiert ja nicht).

## 5. Konsequenz für die Planung (ohne Vorgriff auf Detailarchitektur)

Die Anforderungen FA-1/FA-2/FA-5 sind **nicht** bei null — durable Ingestion, Lease-Protokoll und clientseitiges Batching sind vorhandene Bausteine. Die wesentlichen Lücken: Fanout-Nachrüstung bzw. verlustfreie Erstbefüllung, Fehlerklassifizierung/Eskalation im Pull, Zertifizierungs-End-to-End-Prüfung, Orchestrerer-Wiederbelebung/Watchdog, SQLite-Resilienz, und — als größter Block — der komplette Aufbau des Skill-/Prompt-Vertrags nach DF-1/DF-2 (generischer Mechanismus-Systemprompt, Anwender-Regelwerk als Pflicht, Skill-Bereitstellung für Worker) samt der Frage, welche Rolle `scm.prompt.append.*` und die klassische Aufbereitung im Zielbild haben.
