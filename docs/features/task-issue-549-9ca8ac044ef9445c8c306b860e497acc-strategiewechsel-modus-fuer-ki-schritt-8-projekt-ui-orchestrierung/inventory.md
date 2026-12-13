# Bestandsaufnahme – Schritt 8 Projekt-UI Orchestrierung

## Verbindliche Projektvorgaben

- `project-plan.md`, Schritt 8: UI für Session-Verlauf/Status, asynchrone Zwischenprompts mit Turn-Sequenzierung, projektbezogener Prompt mit 64-KiB-Validierung und Zurücksetzen, manuelle Pause, filterbare Audit-Einsicht, klassischer Modus ohne Bereich, konsolidierte FlaUI-E2E mit Sichtprüfung.
- `inventory/app-contract-decisions.md`: MCP-Aktionen müssen dieselben Servicepfade/Sperren wie die UI nutzen; Prompts maximal 64 KiB und niemals trunkieren; Audit ist projekt-/repositorykorreliert und batchbezogen; keine technischen Zugangsdaten in Darstellung/Protokollen; keine Cross-Session-Kanäle und keine eigene Langzeitkomprimierung.

## Bereits vorhandene Produktionsgrundlagen (Schritte 1–7)

- `ProjectOrchestrationSessionManager` startet je Projekt höchstens einen Host, stellt Sessions nach App-Neustart wieder her und steuert kontrollierten Abschluss.
- `ProjectOrchestrationSessionHost` serialisiert alle Prompt-Zustellungen bereits streng über `SendPromptAndWaitTurnEndAsync`; laufende Turns werden nicht unterbrochen. Er prüft projektbezogene Pause vor neuen Ereignisbatches und bildet nach Pausenende Batches aus durable vorgehaltenen Ereignissen.
- `ProjectOrchestrationService` besitzt bereits persistierte SessionId, projektbezogenen Prompt (64 KiB validiert) und Pause inklusive unbefristeter/befristeter Semantik.
- `OrchestrationPromptComposer` trägt den verbindlichen Hinweis „keine unmittelbare Benutzerinteraktion“ im Systemprompt und berücksichtigt globalen/projektbezogenen Prompt im Initialprompt.
- `ProjectOrchestrationAuditService` und `OrchestrationMcpToolService` schreiben/lesen projektbezogene Audit-Einträge mit Repository-Korrelation, BatchId, Bestätigungsinformation, Ergebnis und Fehlercode. Parameter sind serverseitig redigiert.
- `ProjectOrchestrationEventStore` hält Ereignisse durable vor, bildet Batches (maximal 32 Ereignisse/1 MiB) und führt Verarbeitungsstatus.
- `OrchestratedAcpSession` beobachtet bereits ACP-`session/update`-Benachrichtigungen inklusive Replay-Markierung; diese Information ist derzeit nur intern/testbar und wird nicht dauerhaft als projektbezogener Verlauf gespeichert.
- `AcpSessionViewModel`/`AcpSessionControl` zeigen den heutigen aufgabenbezogenen Chat-Verlauf; sie sind an aufgabenbezogene `IAcpSession`-Instanzen gekoppelt und nicht direkt für die projektbezogene langlebige Orchestrierung wiederverwendbar. Ihre Darstellungs- und Chunk-Merging-Konventionen sind jedoch fachliche Referenz.
- `ProjectDetailViewModel`/`ProjectDetailView.xaml` bilden die vorhandene WPF-Projektdetailseite. Sie besitzt bereits Lade-, Fehler- und Ribbon-Konventionen, aber noch keinen Orchestrierungsbereich.
- FlaUI-Infrastruktur: `WpfTestBase` unterstützt kontrollierte App-Starts, DB-Seeding über `OpenTestDbContext`, geometrische Assertions (`AssertWithinWindow`) und Nachweis-Screenshots über `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR`.

## Fehlende Grundlagen / Lücken

1. Es existiert keine durable projektbezogene Transkript-/Verlaufstabelle. Agentenupdates gehen nach Prozessende verloren; Batch-/Benutzerprompts sind nicht als chronologische Sitzungshistorie darstellbar.
2. Es existiert keine durable Benutzer-Zwischenprompt-Warteschlange und keine Host-Verarbeitung dafür. Der Host verarbeitet aktuell ausschließlich Ereignisbatches und Initialprompts.
3. Der Host/Manager exponiert keinen UI-tauglichen aktuellen Sitzungsstatus (aktiv, abschließend, fehlerhaft, wartend/pausiert, offener Dauerfehler).
4. Die Projekt-UI lädt weder Modus noch Orchestrierungsdaten und bietet keine Eingaben für Zwischenprompt, Projektprompt, Pause oder Auditfilter.
5. Für echte FlaUI-Nachweise fehlt eine kontrollierte Test-Agentenverdrahtung in der gestarteten App, mit der der Empfang eines Zwischenprompts prozessübergreifend belegt werden kann, ohne die produktive Copilot-Isolation zu gefährden.

## Architektur- und Sicherheitsfolgerungen

- Der Zwischenprompt darf nicht direkt aus dem UI-Thread in die Agentensession geschrieben werden: Er wird durable in der Reihenfolge seiner Annahme gespeichert und ausschließlich vom jeweiligen Projekt-Host sequenziert nach dem aktuell laufenden Turn zugestellt.
- Pause blockiert auch die Zustellung neuer Zwischenprompts, weil sie neue Orchestrierungsschritte unterbindet; die Einträge bleiben durable vorgehalten.
- Agentenupdates aus `session/load`-Replay werden nicht erneut als Verlauf persistiert. Die durable Transkripttabelle ist ab Einführung führend; dadurch werden Replay-Duplikate vermieden.
- Rohe ACP-Updates werden nicht ungefiltert angezeigt. Die UI speichert/zeigt eine kuratierte, geheimnisfreie Darstellung von Agentenmeldungen, Gedanken, Plänen und Werkzeugzusammenfassungen; keine Tokens, Authorization-Header, Pfade mit Zugangsdaten oder technischen MCP-Geheimnisse.
- Der Audit-Filter erfolgt ausschließlich über bereits redigierte Persistenzfelder (Ergebnis, Werkzeug, Repository, Batch, Freitext). Rohpayloads oder Zugangsdaten werden nicht geladen.

## Testbarkeit

- Unit-/Hosttests können den durable Zwischenprompt-Fluss mit `FakeOrchestrationAgentBackend` prüfen: Annahme, 64-KiB-Ablehnung, Turn-Sequenzierung, Pausenverhalten, Bündelung nach Pausenende und Transkriptpersistenz.
- Für FlaUI wird ein ausschließlich im Testmodus aktivierbarer Aufzeichnungs-Agent benötigt, der Prompts in eine testseitige Datei schreibt und synthetische Agentenupdates liefert. Produktiv bleibt die Copilot-Verdrahtung unverändert.
- DB-Schemaänderungen erfordern Integrationsmigrationstests oder zumindest Bestandstests der Migrationstestlane.

## Querschnittsliste

Projektweit relevante Muster: WPF-Projekt-ViewModel, EF-Core-SQLite-Migrationen, Hintergrundhost/DI-Scopes, FlaUI-Testmodus, Audit-Redaction, Prompt-Größenvalidierung. Diese werden repoweit über die genannten bestehenden Implementierungen gespiegelt; keine projektweite Konvention wird geändert.
