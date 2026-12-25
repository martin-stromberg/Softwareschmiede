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

## Ergänzende Bestandsaufnahme — einheitliche Chat-Orchestrierungs-UI, 2026-12-25

Stand: Branch `projekt-ereignisverarbeitung` (e484af57). Gegenstand: FA-10 bis FA-17 aus der nachträglichen Anforderungsergänzung. Detailanalyse mit allen Fundstellen in [inventory/chat-orchestrierungs-ui.md](inventory/chat-orchestrierungs-ui.md).

### 1. Aufgaben-Chat (klassisch) als Ziel-Vorlage — weitgehend wiederverwendbar, aber datenquellen-gekoppelt

`AcpSessionControl` (`src/Softwareschmiede.App/Controls/AcpSessionControl.xaml`) + `AcpSessionViewModel` (`src/Softwareschmiede.App/ViewModels/AcpSessionViewModel.cs`) sind exakt die von FA-10/FA-17 geforderte Oberfläche: tokenweise `agent_*_chunk`-Fragmente werden bereits heute in-memory zu **wachsenden, zusammenhängenden Karten** gemergt (`AppendEvent`, Zeilen 440-461), Tool-Calls über `ToolCallId` zu einer fortgeschriebenen Karte korreliert (Zeilen 403-437), Zeitmarken, Sprecher-Überschriften, Status-Glyphen und Berechtigungskarten inklusive. Das Eingabefeld mit Direktzustellung und Texterhalt bei Busy existiert (`SendPromptAsync`, Zeilen 221-269). **Eine Warteschlangen-Darstellung gibt es dort nicht.** Der Haken für die Übernahme in die Projektansicht: Das ViewModel ist hart an eine live `IAcpSession` (EventLog + Events) gekoppelt, während die Orchestrierungs-Session dem Host als `IOrchestrationAgentSession` mit destruktivem `DrainUpdates()` gehört und die UI-Wahrheit die SQLite-Tabelle `ProjectOrchestrationTranscriptEntries` ist — es wird ein Adapter oder eine Datenquellen-Abstraktion benötigt; XAML/Templates/TemplateSelector sind direkt übernehmbar.

### 2. Aufgabenliste — einheitliche Listung ist bereits Ist-Zustand

Orchestrierte Aufgaben sind technisch **ununterscheidbare reguläre `WorkItem`-Datensätze**: `OrchestrationMcpToolService.StartIssueTaskAsync` nutzt dieselbe `CreateFromIssueEventAsync`-Anlage mit demselben `sourceKey`-Dedupe wie der klassische Pfad; es gibt **kein Orchestriert-Flag** (`WorkItem.Purpose` ist eine Zweck-Markierung für Sonderaufgaben, keine Herkunft). Die zentrale aktive Liste (`WorkItemService.GetActiveWorkItemsAsync`, `WorkItemService.cs:1238`) filtert nicht nach Herkunft — Seitenleiste (`ActiveTasksListControl`), Projektliste und TaskDetailView gelten damit bereits einheitlich für beide Welten. Orchestriererseitige `send_prompt`-Eingaben laufen über denselben `session/prompt`-Kanal und erscheinen als `UserMessage` im Aufgaben-Chat. Offen ist höchstens eine optionale Kennzeichnung der orchestrierer-gesteuerten Aufgabe.

### 3. Schritt-10-Timeline — klar abgegrenzter Ersetzungsumfang

Timeline-spezifisch (ersetzt gemäß FA-17): `OrchestrationTranscriptDisplayItem.BuildList` samt Section-/Date-Headern in `src/Softwareschmiede.App/ViewModels/OrchestrationDisplayItems.cs`, das `OrchestrationTranscript`-ListBox-Template mit Schiene/Marker/Badges in `src/Softwareschmiede.App/Views/ProjectDetailView.xaml` (Zeilen ~321-470), die `TranscriptKind*`-Badge-Texte. Generisch wiederverwendbar (bleibt): das Ribbon-System der Projektansicht, die `Transcript*Brush`-Theme-Palette (`Themes/DarkTheme.xaml`/`LightTheme.xaml`), der 2-s-Refresh-Timer mit `LoadOrchestrationDataAsync`, `DisplayListSync`, die Sessionstatus-/Pause-/Prompt-Editor-Kacheln, das resx/LocExtension-Lokalisierungsgerüst (56 `Orch_*`-Schlüssel, mehrheitlich weiterhin relevant). Nicht betroffen: das Schritt-10-Redesign von `ScmEventQueueView`/`SettingsView`.

### 4. Zwischenprompt-Mechanik — Wunschfall Direktzustellung ist für die Orchestrierung protokollbedingt nicht erreichbar

Klassische Aufgabe: Direktzustellung ohne Warteschlange (Ist = Wunschfall von FA-14). Orchestrierung: **ausschließlich durable FIFO-Warteschlange** — `ProjectOrchestrationUserPromptService.EnqueueAsync` (niemals direkt aus der UI, Entity-Kommentar in `ProjectOrchestrationUserPrompt.cs`), Zustellung streng turn-sequenziert durch `ProjectOrchestrationSessionHost.TryDeliverNextUserPromptAsync` (`ProjectOrchestrationSessionHost.cs:1236ff`) mit quittiertem Turn-Ende, Vorrang vor Ereignis-Batches. Da ACP kein paralleles `session/prompt` im laufenden Turn zulässt (`IsTurnInFlight`, `AcpSession.cs:172`), ist die Vorhaltung während laufender Turns ein echter technischer Grund — die bedingte Warteschlangen-Pflicht von FA-14/AK-12 tritt also ein. **Fehlt heute:** jede Löschmöglichkeit wartender Prompts (kein Delete in Service/ViewModel/View), die Positionierung der Sammlung **oberhalb** des Eingabefelds (heute darunter) und der geforderte chatartige Look der Einträge.

### 5. Ereignis-Vorhaltung — Daten vollständig abfragbar, UI-Abfrage und Aufbereitung fehlen

Das Schritt-7-Batching hält Ereignisse durable mit Status/BatchId/Sequenz in `ProjectOrchestrationEvent` vor; Pending- vs. Processing-Unterscheidung („was passiert / was kommt noch") ist datenseitig abbildbar. Für die UI existiert aber nur der **Zähler** `PendingEventCount` (`ProjectOrchestrationInsightService.cs:67-68`) — keine Eintragsliste, keine kuratierte Anzeigeaufbereitung der Pending-Ereignisse. Neu zu bauen: eine listenorientierte Abfrage plus geheimnisfreie Anzeigezeile je Ereignis (die normalisierte Payload liegt bereits vor).

### 6. Session-Verlauf-Fragmentierung — Ursache gefunden, Behebung ist mehr als Anzeigelogik

Die Fragmentierung entsteht persistenzseitig: `PersistAgentUpdatesAsync` (`ProjectOrchestrationSessionHost.cs:1519-1544`) schreibt **jedes** rohe ACP-Chunk-Update als eigene Transkript-Zeile (`ProjectOrchestrationTranscriptMapper.Map` bildet `agent_message_chunk` 1:1). Zusätzlich erscheint der Verlauf erst nach Turn-Ende (kein Live-Fluss), Tool-Call-Korrelations-IDs werden im Mapper verworfen, und `event-batch`-Einträge enthalten den kompletten technischen Host-Prompt inkl. Boundary-Markern statt einer ereignisorientierten Darstellung. Für FA-10/AK-9 reicht reine Anzeige-Aggregation nicht aus bzw. ist ohne Sequenz-/Turn-Marken fehleranfällig — die Konsolidierung gehört in den Persistenzpfad des Hosts (oder zumindest eine um Turn-/Korrelationsfelder erweiterte Transkriptstruktur); für FA-12 ist eine kuratierte je-Ereignis-Darstellung aus `NormalizedPayload` neu aufzubauen.

### 7. Menü-Struktur / Audit — Verlagerung ist kleiner Umbau statt Neubau

Ein Menü im geforderten Sinne existiert bereits als eigenes Ribbon-System; die Projektansicht hat vier Ribbon-Gruppen (`ProjectDetailView.xaml:15-94`), ein „Audit"-Button ist ohne neue Infrastruktur einhängbar. Die Audit-Einsicht ist funktional vollständig vorhanden (filterbare `OrchestrationAuditList`, `ListAuditAsync` mit übersetzten Werkzeug-/Ergebnisnamen) — für FA-16/AK-14 fehlt nur die Auslagerung in einen menüaufgerufenen Dialog/eine eigene Ansicht; Datenquelle und `OrchestrationAuditDisplayItem` sind direkt weiterverwendbar.

### Konsequenz für die Planung der Ergänzungsanforderungen

Der größte vorhandene Baustein ist der Aufgaben-Chat selbst: Rendering, Chunk-Merging, Eingabemechanik und Berechtigungskarten sind fertig und müssen „nur" von der `IAcpSession`-Kopplung gelöst werden. Die zentralen Neubauten betreffen weniger die Oberfläche als die Datenbereitstellung: transkriptseitige Aggregations-/Live-Aufbereitung im Host-Persistenzpfad, eine listenfähige Pending-Ereignis-Abfrage mit kuratierter Anzeigezeile, Prompt-Löschung in der FIFO und die Audit-Auslagerung. Die einheitliche Aufgabenlistung (FA-13) ist weitgehend bereits Ist-Zustand.

## 5. Konsequenz für die Planung (ohne Vorgriff auf Detailarchitektur)

Die Anforderungen FA-1/FA-2/FA-5 sind **nicht** bei null — durable Ingestion, Lease-Protokoll und clientseitiges Batching sind vorhandene Bausteine. Die wesentlichen Lücken: Fanout-Nachrüstung bzw. verlustfreie Erstbefüllung, Fehlerklassifizierung/Eskalation im Pull, Zertifizierungs-End-to-End-Prüfung, Orchestrerer-Wiederbelebung/Watchdog, SQLite-Resilienz, und — als größter Block — der komplette Aufbau des Skill-/Prompt-Vertrags nach DF-1/DF-2 (generischer Mechanismus-Systemprompt, Anwender-Regelwerk als Pflicht, Skill-Bereitstellung für Worker) samt der Frage, welche Rolle `scm.prompt.append.*` und die klassische Aufbereitung im Zielbild haben.
