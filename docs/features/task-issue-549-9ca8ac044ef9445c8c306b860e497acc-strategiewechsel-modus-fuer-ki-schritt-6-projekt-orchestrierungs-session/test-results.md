# Testergebnisse – Schritt 6 (Projekt-Orchestrierungs-Session)

## Testläufe

| Lane | Ergebnis |
|---|---|
| Vollständiger Solution-Build (`dotnet build Softwareschmiede.slnx`) vor jeder Lane | erfolgreich, 0 Fehler |
| `dotnet test src/Softwareschmiede.Tests --filter "Category!=OsInterface"` (stabile Lane, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`) | **3402 bestanden, 0 Fehler, 3 plattformbedingt übersprungen** |
| `dotnet test src/Softwareschmiede.IntegrationTests` (Persistenz-/Migrations-Lane, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`) | **474 bestanden, 0 Fehler, 0 übersprungen** |
| `dotnet format Softwareschmiede.slnx --verify-no-changes` | **bestanden (Exit 0)** — inklusive Bereinigung der xUnit1051-Hinweise in den neuen Testdateien (Test-CancellationToken wird nun durchgängig übergeben) |

Der einzige Übersprungene in den Orchestrierungstests ist der bewusst umgebungsgesteuerte reale
Copilot-Lauf (`SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION=1`, Modellverbrauch, OS-interface-Lane).

## Neue Tests dieses Schritts

### Absenderprüfung — `OrchestrationSenderPolicyTests` (17 Tests)

- Owner-Gleichheit über verifizierbare Node-IDs (User-Owner und Organisationskonto); gefälschte
  Logins bei abweichender NodeId abgelehnt; fehlende/leere NodeIds führen nicht zur Owner-Regel.
- Eigene GitHub-App als verifizierter `<app-slug>[bot]` zugelassen; ohne verifizierbare Metadaten
  fail-closed abgelehnt; gefälschter App-Bot-Login bei abweichendem Kontext abgelehnt.
- Versionierte Allowlist positiv (`github-actions[bot]`, `app/github-actions`, `dependabot[bot]`,
  `github-advanced-security[bot]`); Allowlist-Login ohne verifizierbaren Typ `Bot` (`User`,
  `Mannequin`, fehlend) abgelehnt; beliebige `[bot]`-Logins außerhalb der Allowlist abgelehnt;
  Organisationsmitglieder ohne Owner-Gleichheit abgelehnt; fehlender Sender abgelehnt.

### Smart-Ingestion — `SmartOrchestrationIngestionServiceTests` (8 Tests, SQLite)

- Durable atomare Aufnahme als Transport-Endmeldung Completed — unabhängig von Pause/Zustellung.
- Idempotente Duplikate: erneut Completed ohne Doppelaufnahme.
- Deterministische Absender-Verwerfung: niemals aufgenommen/zugestellt, Audit mit `rejected`/
  `ingestion_sender_policy`/geheimnisfreiem Grund, transportseitig Completed.
- Allowlistete Automatisierungskonten werden aufgenommen.
- NotApplicable ausschließlich bei lokaler Nichtzuständigkeit (unbekanntes Repository).
- Unaufgelöste Mehrfachzuordnung → Failed mit redigierter Konfliktdiagnose (kein stilles
  Verwerfen, kein Release).
- Auflösungsfehler vor dem Commit → Failed; fehlendes normalisiertes Ereignis → Failed
  (Server-Vertragsverletzung der smarten Consumer-Art).

### Smart-Pull — `SmartWorkOrderPullServiceTests` (5 Tests gegen HTTP-Serverdouble)

- Completed unmittelbar nach durablem Commit; Consumer-Art `SmartOrchestration` deklariert bei
  Pending/Claim/Completion.
- Policy-Verwerfung → Completed ohne Endlos-Retry.
- Mehrfachzuordnungs-Konflikt → Failed mit Konfliktdiagnose, niemals Release.
- Lokale Nichtzuständigkeit → einziges Release, keine Completion.
- Ohne interne Aktivierung vollständig inaktiv (kein einziger Pull).

### Session-Laufzeitkern — `ProjectOrchestrationSessionHostTests` (9 Tests, Fake-Agent mit ehrlicher ACP-Semantik)

- Mehrere Ereignisse als **ein gemeinsamer Batch-Prompt**; Systemprompt-Verstärkung, globaler und
  projektbezogener Prompt nachweislich im Initialprompt; untrusted-Markierung der Ereignisdaten;
  genau eine Session je Projekt.
- Verbindliche Batchgrenzen testbelegt: 33 Ereignisse → 32+1 in Sequenzreihenfolge; zwei
  700-KiB-Ereignisse teilen sich keinen Batch (1-MiB-Budget); kleinere Folgeereignisse füllen
  sequenzgetreu auf.
- Wiederverwendung statt Parallelsession über mehrere Zustellungen und Notify-Stürme.
- Simulierter App-Neustart: vorherige Session wird mit `session/load` geladen (kein `session/new`),
  Neustart-Initialprompt mit Fortsetzungsaufforderung; abgeschlossene Ereignisse werden niemals
  erneut zugestellt.
- Unverarbeitete Ereignisse gehen nicht verloren: Wiederzustellung mit Recovery-Hinweis
  (durable Wiederzustellungsmarkierung überlebt den Neustart); Abgeschlossene bleiben unberührt.
- Nicht ladbare Session → kontrollierter Neuaufbau: genau ein `session/new`, neue persistierte
  SessionId, Neuaufbau-Initialprompt mit Wiederherstellungsanweisung.
- Pause: in Verarbeitung befindlicher Batch wird zu Ende verarbeitet; während der Pause wird
  nichts zugestellt (durable vorgehalten); nach dem Pausenende gebündelt als ein Batch.
- Queue-Semantik: kein Prompt unterbricht den laufenden Turn (gezielt offengehaltener Turn);
  die nächste Zustellung erfolgt sequenziert nach dem Turn-Ende.
- Nicht quittierte Zustellung → Ereignisse wieder vorgehalten, nach Recovery erneut zugestellt
  und abgeschlossen.

### Prompt-Composer — `OrchestrationPromptComposerTests` (8 Tests)

- Systemprompt trägt alle verbindlichen Steuerungsinhalte (keine Benutzerinteraktion,
  ausschließlich kontrollierte Schnittstelle, Unsicherheit, Injection-Warnung, Idempotenz).
- Initialprompt-Varianten Erststart/Neustart/Neuaufbau mit den geforderten Inhalten.
- Frisches, nicht vorhersagbares Boundary-Token je Batch (kryptografisch zufällig, 24 Hex-Zeichen).
- Injection-Nachweis: eingebettete Anweisungen eines Ereignistexts stehen ausschließlich
  innerhalb der Datenbegrenzung und erscheinen niemals im Steuerungsabschnitt.
- Recovery-Hinweis nur bei Wiederzustellung; Mehrereignis-Batch mit Mengenangabe und Sequenzfeldern.

### Ende-zu-Ende-Kette — `OrchestrationEndToEndMcpChainTests` (1 Test, echter Loopback-HTTP-Stack)

Vollständige Kette: ingestiertes Ereignis → durable Speicher → Batch-Prompt an die Session →
(simulierter) Agent ruft über den **echten internen MCP-Server** mit dem produktiv erzeugten
sessiongebundenen Token `list_project_events` (Ereignis nachweislich sichtbar) und das mutierende
`set_project_pause` auf → die Wirkung entsteht über denselben `ProjectOrchestrationService` wie
manuelle Aktionen (Pause ist anschließend wirksam).

### Reale Copilot-CLI — `RealCopilotOrchestrationChainTests` (1 Test, umgebungsgesteuert)

Ende-zu-Ende-Nachweis mit der realen zertifizierten Copilot CLI: Ereigniseingang → durable
Speicher → Batch-Zustellung → Turn-Ende-Quittierung → mindestens ein Vertragswerkzeug-Aufruf
(durable Audit-Spur) → persistierte SessionId. Der Test ist wegen Modellverbrauch über
`SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION=1` aktivierbar und Teil der OS-interface-Lane;
im Sandbox-Lauf korrekt übersprungen (kein Modellkontingent in dieser Umgebung aktiviert).
Das zertifizierte Fundament selbst ist durch die Schritt-1/5-Nachweise (39 bzw. 18 Prüfpunkte
gegen Copilot CLI 1.0.125) belegt.

### Bereits vorhandene, für diesen Schritt zentrale Bestandstests

- `ProjectOrchestrationEventStoreTests`: verlustfreie durable Vorhaltung über Neustarts,
  Dedup, 256-KiB-Rohpayload-Trunkierung mit SHA-256, lückenlose lokale Sequenz je Projekt,
  Batch-Lifecycle.
- `OrchestrationMcpToolServiceTests` (33 Tests): Dedup ohne Doppelaufgaben
  (`StartIssueTask_CreatesStartsAndDeduplicates`, `StartPullRequestTask_CreatesAndDeduplicates`),
  Idempotenz-Replay, Batch-Korrelation, Bestätigungsschranke, Vertragsgrenzen.
- `OrchestrationMcpServerTests`/`OrchestrationMcpServerMigrationTests`: HTTP-Vertrag und Migration.
- Klassischer Modus: sämtliche Bestandstests (`ScmWorkOrderPullServiceTests` u. a.) unverändert grün.

## Invarianten-Nachweis manueller Eingriffe

- **Aufgabe beenden/löschen bei laufender Orchestrierung unverändert:** Die manuellen Pfade
  (`DevelopmentProcessService`, `WorkItemService`, UI) wurden in diesem Schritt nicht verändert
  (verifiziert über `git diff` — kein Eingriff in manuelle Geschäftsvorgänge); die MCP-Werkzeuge
  aus Schritt 5 rufen dieselben Services auf, und ihre Bestandstests bleiben grün.
- **PR-Ablehnen bleibt ausschließlich SCM-Webaktion:** Der Werkzeugvertrag
  (`McpToolContract.Tools`: `list_project_events`, `list_work_items`, `get_work_item_status`,
  `start_issue_task`, `start_security_issue_task`, `start_pull_request_task`, `start_cli`,
  `stop_cli`, `complete_work_item`, `set_project_pause`, `send_prompt`) enthält kein
  PR-Ablehnen/Schließen; die Tool-Allowlist des Agentenprofils ist exakt diese Menge, sodass
  die Orchestrierungs-Session eine solche Aktion weder anbieten noch ausführen kann.

## Iterationsnachweis

Im ersten vollständigen Lane-Lauf nach den xUnit1051-Bereinigungen schlug
`Session_ShouldRedeliverUnfinishedEvents_WithRecoveryHint_AfterRestart` unter Parallelitätsdruck fehl
(der wieder zugestellte Batch trug keinen Recovery-Hinweis). Die Ursache lag **im Test**, nicht im
Produktionscode: Die Wartebedingung „Ereignis ist Pending" war bereits unmittelbar nach der Aufnahme
trivial erfüllt, sodass der Manager je nach Scheduling vor dem ersten fehlschlagenden Zustellversuch
disposed werden konnte und der Recovery-Marker nie gesetzt wurde. Der Test synchronisiert jetzt
zuerst nachweislich auf den ersten (fehlschlagenden) Zustellversuch am Backend und erst dann auf die
Rückstellung. Vor der Korrektur reproduzierbar: 6/6 Klassenläufe fehlgeschlagen; nach der Korrektur:
8/8 Klassenläufe grün, danach die finale stabile Lane vollständig grün.

Zusätzlich traten während der Iteration in zwei der vollständigen Lane-Läufe vereinzelt
timing-sensitive **Bestandstests** außerhalb des Feature-Umfangs als Fehler auf
(`TerminalControlTests`-Auswahl-/Renderingtests sowie einmal `ScmAcpPromptSessionAdapterTests.
BusyDuringPromptTurn`, beide zuletzt vor diesem Feature geändert, unverändert in diesem Branch).
Nachweis der Unabhängigkeit vom Feature: Die `TerminalControlTests` fallen auch **isoliert** —
ohne jeden Parallelitätsdruck und ohne Feature-Code im Ausführungspfad — in 2 von 3 Läufen mit je
einem wechselnden Timing-Fehler aus; `BusyDuringPromptTurn` isoliert 3/8-mal. Alle Feature-Tests
dieses Schritts waren in jedem Lane-Lauf vollständig grün; die finale stabile Lane ist mit
3402 bestanden / 0 Fehler / 3 übersprungen dokumentiert.

## Hinweis zur ConPTY-/Sandbox-Umgebung

Alle Läufe mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` (dokumentierte Sandbox-Einschränkung,
keine Codebedingung). Die drei Übersprungenen der stabilen Lane sind plattformbedingte
Bestandstests, keine neuen Ausfälle.
