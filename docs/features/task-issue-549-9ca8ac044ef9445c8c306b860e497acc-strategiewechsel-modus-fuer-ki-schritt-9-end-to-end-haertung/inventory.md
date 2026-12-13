# Bestandsaufnahme — Schritt 9

## Verbindliche Quellen

- Projektplan: `docs/projects/task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki/project-plan.md`, Schritt 9 Zeilen 248–265.
- Vertragsentscheidungen: `docs/projects/task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki/inventory/app-contract-decisions.md`.
- Abnahmen: `acceptance-schritt-1…8*.md`; kritisch sind die Retention-Wechselwirkung aus Schritt 7 und der ausstehende FlaUI-Laufnachweis aus Schritt 8.

## Relevanter Ist-Zustand

### App/Orchestrierung

- `src/Softwareschmiede/Application/Services/ProjectOrchestrationEventStore.cs` enthält durable Aufnahme, 256-KiB-Rohpayload-Trunkierung, lokale Sequenz, Batchgrenzen (32/1 MiB), Batch-Recovery und bereits `DeleteCompletedBeforeAsync` (Zeilen 317–329), aber keine automatische Verwendung.
- `ProjectOrchestrationStreamWatermark` dokumentiert die höchste durable smart verarbeitete Serversequenz je Strom, ist aber allein nicht ausreichend als exakter Neuverarbeitungsschutz, weil Policiy-Verwerfungen und Auflösungsfehler bewusst Lücken erzeugen können.
- `ScmWorkOrderEventIngestionService.cs` Zeilen 101–129 schützt den klassischen Eingang aktuell nur über exakte EventKey-/DeliveryId-Zeilen in `ProjectOrchestrationEvents`. Physische Retention dieser Zeilen würde diesen Schutz ohne Zusatzmaßnahme aushebeln.
- `SmartOrchestrationIngestionService.cs` nimmt authorized Events durable auf und aktualisiert die Stream-Watermark. Policy-Verwerfungen werden auditkundig, aber nicht als Events gespeichert.
- `ProjectOrchestrationSessionHost.cs` lädt ausschließlich die am eigenen Projekt persistierte SessionId (`EnsureSessionAsync`, Zeilen 450–571), baut bei nicht ladbarer Session kontrolliert neu auf, hält unquittierte/unbeendete Ereignisse und Zwischenprompts durable vor und nutzt denselben Mechanismus für Neustart, CLI-Update, beschädigtes `COPILOT_HOME` und unzustellbare Sessions. Kontrolliertes Session-Ende verwirft die SessionId, löscht aber bisher nicht das Sessiondateiverzeichnis.
- `ProjectOrchestrationSessionManager.cs` nutzt `%LOCALAPPDATA%/Softwareschmiede/orchestration-sessions/{projectId:N}` als Sessionwurzel; keine Retention verwaister Verzeichnisse.
- `ProjectOrchestrationAuditEntry` besitzt `TimestampUtc`; keine automatische 90-Tage-Löschung.
- Transcript-/Zwischenprompt-Tabellen wachsen weiter; sie sind nicht eine der vier explizit verbindlichen Retention-Arten. Eine produktive Löschung wäre scope-relevant und wird nicht eigenmächtig erweitert; die Abnahmematrix dokumentiert diese Grenze transparent.

### StatusServer

- `GitHubWebhookDelivery` enthält `RawPayload`, `PayloadSha256`, `RawPayloadTruncated`, `ReceivedUtc`; keine automatische Löschung nach 30 Tagen.
- `ScmWorkOrderStore.TerminalRetention` ist bereits 30 Tage; `ScmWorkOrderRetentionBackgroundService` ist in `Program.cs` registriert und entfernt terminale Transportaufträge. Das ist nicht die verlangte Webhook-Rohpayload-Retention, aber eine vorhandene ergänzende Wachstumsbegrenzung.
- Consumer-Trennung und monotone Sequenzen sind in `ScmWorkOrderPullEndpointTests_ConsumerSeparation` belegt.

### Tests/Recovery/Mischstand

- `ProjectOrchestrationSessionHostTests` decken Batchgrenzen, Neustart mit `session/load`, Redelivery unbeendeter Ereignisse, kontrollierten Neuaufbau, Drain, Pause, Turn-Nichtunterbrechung und unquittierte Zustellung ab.
- `ScmSmartWorkOrderPullServiceTests` decken sofortige Transportendmeldung nach durablem Commit, Policy-Abschluss, Konflikt, NotApplicable und Server-Nichterreichbarkeit ohne klassischen Fallback ab.
- `ScmEventWireCompatibilityTests` belegen additive Wire-Kompatibilität alter/neuer Beobachtungsformen.
- `ScmWorkOrderArchitectureTests` und Servertests belegen Vertrags-/Consumer-Trennung.
- Bekannte pre-existing Flakes: `TerminalControlTests` und `BusyDuringPromptTurn` wurden in Schritt 6/7 erwähnt; sie werden hier nur bestandsaufgenommen.

## Leerstellen für Schritt 9

1. Automatische App-Retention für Audit und abgeschlossene Orchestrierungsereignisse fehlt.
2. Der exakte Neuverarbeitungsschutz ist nicht retentionfest, weil physische Löschung die bisherige Beweisgrundlage entfernt.
3. Serverseitige Webhook-Rohpayload-Retention fehlt.
4. `COPILOT_HOME`-Sessiondaten werden weder beim kontrollierten Ende noch nach Verwaistsein automatisch entfernt.
5. Eine zentrale, explizite Härtungs-/Abnahmematrix fehlt.
6. FlaUI-E2E-Laufnachweis aus Schritt 8 ist umgebungsabhängig offen.

## Technische Entscheidung für retentionfesten Neuverarbeitungsschutz

Beim durable Ingest wird zusätzlich eine minimale, personen-/inhaltsfreie Verarbeitungsmarke (`EventKey`, `DeliveryId`, Server-/Streamkorrelation, Abschluss-/Aufnahmezeit) durable geführt. Die inhalts- und payloadtragenden Ereigniszeilen werden nach 30 Tagen physikalisch gelöscht; die Marke bleibt als Dedup-/Nichtwiederholungsindex erhalten. Sie enthält keine Payloads, Titel, Texte, Logins oder Repositoryinhalte und ist daher keine Kopie der fachlichen Ereignisdaten. Ohne diese Minimalmarke wären die gleichzeitigen Anforderungen „physische Retention“ und „keine erneute Verarbeitung nach langem Serverrückstau/Reconciliation“ nicht erfüllbar.
