# Code-Review – Schritt 6 (Projekt-Orchestrierungs-Session)

## Ergebnis: Bestanden

Geprüft wurden die neuen und geänderten Dateien des Schritts (Diff gegen den Vorgängerstand,
Architekturregeln aus AGENTS.md/CLAUDE.md, Sicherheitsregeln des Requirements).

## Architektur und Struktur

- **Layering eingehalten:** Fachliche Aufnahme-/Policy-Logik und Batch-/Sequenzregeln liegen in
  `Application/Services` (`SmartOrchestrationIngestionService`, `OrchestrationSenderPolicy`,
  `ProjectOrchestrationEventStore`, `OrchestrationPromptComposer`, `ProjectOrchestrationSessionHost`,
  `ProjectOrchestrationSessionManager`, `ScmSmartWorkOrderPullService`); der Copilot-/ACP-Prozessstart
  liegt hinter `IOrchestrationAgentBackend` in `Infrastructure/Orchestration` — keine Infrastruktur im
  Application-Kern, keine UI-Abhängigkeit.
- **Eine neue Capability, keine UI-Ausweitung:** Die Aktivierung ist intern (`AppSettingService`,
  `scm.orchestration.smart.internal.enabled`); `CopilotOrchestrationLayoutFactory` und `App.xaml.cs`
  wurden nur für DI-/Startverdrahtung angepasst.
- **Klassischer Pfad unverändert:** `ScmWorkOrderPullClient` erhielt lediglich eine Erweiterung um
  die Consumer-Art-Deklaration; die bestehenden Aufrufe und ihre Semantik bleiben unverändert
  (Bestandstests grün).

## Sicherheitsrelevante Prüfpunkte

- **Fail-closed-Absenderprüfung:** Kein Zulassungspfad ohne verifizierbare Metadaten; die
  NodeId-Gleichheit nutzt ausschließlich serververifizierte GraphQL-NodeIds; die Allowlist ist
  versioniert und fest kodiert; leere/fehlende NodeIds ergeben nie eine Owner-Zulassung
  (`string.Equals` mit Ordinal-Vergleich, nicht-leer-Bedingungen explizit).
- **Geheimnisfreiheit:** Die Policy-Verwerfungsdiagnose enthält ausschließlich den Ablehnungsgrund;
  Audit-Metadaten enthalten keine Absender-Rohdaten über das erlaubte Maß hinaus; der Composer
  markiert Ereignisdaten durchgängig als untrusted mit frischem, nicht vorhersagbarem
  Begrenzungstoken je Batch (`RandomNumberGenerator`, 24 Hex-Zeichen) — kein konstantes Token,
  keine Wiederverwendung.
- **Injection-Begrenzung:** Der Steuerungsabschnitt des Batch-Prompts enthält keinerlei
  Ereignisdaten; die Datenbegrenzung ist unmissverständlich; testbelegt mit injiziertem
  Anweisungstext.
- **MCP-Token-Lebenszyklus:** Token werden je Session-Prozess erzeugt und beim Teardown widerrufen
  (`StopAsync` → Server-Revoke); der Agent erhält ausschließlich die vertragliche Werkzeugmenge.
- **Keine neuen Gefahrenquellen:** Kein PR-Ablehnen, kein Terminal-/Dateisystem-/Netzwerkzugriff im
  Agentenprofil; keine Änderung manueller Eingriffspfade.

## Robustheit

- **Transaktionale Aufnahme:** Rohpayload und normalisiertes Ereignis werden in einer echten
  Datenbanktransaktion geschrieben; SQLite-Unique-Conflict (23505) wird auf das deduplizierte
  Ergebnis abgebildet — keine doppelte Aufnahme bei Wiederholung/Nebenläufigkeit.
- **Batch-Lifecycle:** `ResetBatchToPendingAsync`/`ResetUnfinishedToPendingAsync` nutzen die
  BatchId als Wiederherstellungsanker; die Sequenzmarke für den Recovery-Hinweis wird durable
  vorgehalten (überlebt App-Neustarts — testbelegt).
- **Backoff statt Fehlerloop:** Zustellfehler führen zu Teardown, Audit und exponentiellem
  Backoff; kein Fallback in den klassischen Modus (bewusste Plan-Entscheidung).
- **Pausen-Disziplin:** Die Pausenprüfung erfolgt vor jeder Batchbildung, nicht mitten im Batch;
  laufende Turns werden nicht unterbrochen (Queue-Semantik testbelegt).
- **Ressourcen-Teardown:** `IAsyncDisposable`-Lebenszyklus des Backends ist implementiert; der
  MCP-Batchkontext wird im `finally` geschlossen.

## Wartbarkeit

- Öffentliche Typen und Methoden tragen deutsche XML-Dokumentation; Testinfrastruktur
  (Fake-Backend, Harness) dokumentiert ausdrücklich ihre Ehrlichkeitsgarantien und Grenzen.
- Die fake-basierten Tests verwenden bewusst keine Mock-Framework-Konfiguration für die
  Session-Semantik, sondern einen zustandsvollen ehrlichen Fake — dadurch werden die verbindlichen
  Abläufe (Turn-Ende-Quittierung, Sequenz, Recovery) tatsächlich geprüft statt nur konfiguriert.

## Befunde

- Keine kritischen Befunde.
- xUnit1051-Hinweise in den neuen Testdateien wurden bereinigt (siehe `test-results.md`,
  Format-Verify).
