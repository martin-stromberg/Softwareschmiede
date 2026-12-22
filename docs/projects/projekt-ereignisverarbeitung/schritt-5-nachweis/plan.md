# Implementierungsplan — Schritt 5: Projektzuordnung

Datum: 2026-01-05  
Quelle: `requirement.md`, `inventory.md`, Detailinventar in `inventory/`

## Architekturentscheidungen

### A. Fail-closed-Pluginauflösung

1. Die Auflösung erfolgt zentral in `OrchestrationExecutionGateway.StartOrRestartAsync`.
2. Verwendet wird ausschließlich der bereits vorhandene, testgedeckte Resolver `ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync` in der Kette Aufgaben-Plugin → Projekt-Default → globaler Default → Standard-CLI. Deaktivierte/nicht installierte Plugins werden übersprungen und ihre Präfixe in `IgnoredPluginPrefixes` ausgewiesen.
3. Kein zulässiges Plugin: keine Prozessaktion. Das Gateway wirft eine fachliche `PluginConfigurationException` mit deutscher, geheimnisfreier Diagnose.
4. Die eigentliche Prozessausführung wird hinter einer kleinen Ausführungsnaht (`IOrchestratedWorkItemStarter`) gekapselt. Die Produktionsimplementierung ruft die vorhandenen `DevelopmentProcessService`-Pfade mit `strictPluginSelection: true`; dadurch ist auch der Start im vorhandenen Klon doppelt fail-closed.
5. `OrchestrationMcpToolService` unterscheidet `PluginConfigurationException` von generischen `InvalidOperationException`s. Betroffene Startwerkzeuge (`start_issue_task`, `start_pull_request_task`, `start_security_issue_task`, `start_cli`) liefern den strukturierten MCP-Fehlercode `PLUGIN_CONFIGURATION` (`retryable=false`) mit `configuredFallbackChain=true` und den ignorierten Präfixen. `ALREADY_ACTIVE` bleibt dem Zustand „bereits aktiv" vorbehalten.
6. Kein Copilot-Sonderweg, keine Kopie der Auswahllogik.

### B. Endliches NotApplicable-Verhalten

Produktentscheidung auf Basis der Konsistenzanalyse unten: **kein Contract-Ausbau**. Ein Lease-Release ist im derzeitigen System faktisch die Nichtzuständigkeitsmeldung (`NotApplicable`). Der Server zählt jedes Release als Zustellversuch:

- Der Auftrag bleibt zunächst `Pending`, ist sofort wieder abholbar (andere Instanzen erhalten ohne künstliche Verzögerung eine Chance) und erhält eine generische Diagnose.
- Nach `MaxAttempts` (8) wird er terminal `Failed` mit `FailedUtc`, ohne `NextAttemptUtc`; er bleibt wie alle terminal fehlgeschlagenen Aufträge 30 Tage in der Administration sichtbar und kann über `RequeueFailedAsync` nach Konfiguration eines Projekts erneut angestoßen werden.
- Der Pull-Vertrag, die Completion-Kinds und die Datenbank bleiben unverändert; damit gibt es keine Migration, keine Contract-Version und keine Backup-Auswirkung.

Begründung: Ein zusätzliches `NotApplicable`-Completion-Kind würde einen dritten Endzustand einführen, den die Server-State-Machine Pending/Running/Completed/Failed nicht kennt. Damit müssten Administration, Retention, Requeue/Dismiss und Client-Statusmodell parallel erweitert werden. Die vorhandene `Failed`-Semantik bedeutet bereits „endgültig nicht erfolgreich verarbeitet" und ist ausdrücklich als sichtbarer, requeue-fähiger Fehlerzustand konzipiert. Die generische Diagnose macht die Ursache verständlich, ohne das verteilte Modell zu verkomplizieren.

Alternativen (bewusst verworfen):

1. **Clientseitiges endgültiges Beenden ohne Serverquittung**: verletzt die serverseitige Lease-/Retry-State-Machine, führt nach Lease-Ablauf wieder zu Pending und ist daher nicht endlich.
2. **Completion-Kind `NotApplicable`**: fachlich präziser, aber inkonsistent zur vorhandenen Zustandsmaschine und mit deutlich größerer Contract-/Administrations-/Migrationssemantik; für Schritt 5 unverhältnismäßig.
3. **Unendliches Releasing mit lokalem Hinweis**: erfüllt „endliches Endverhalten" nicht.

### C. Anwendersichtbarkeit

1. `SmartOrchestrationRuntimeStatus` erhält einen eigenen, zusätzlichen Zuordnungsbereich (kein Ersatz des Zyklus-/Eskalationsbereichs): Anzahl, seit wann, kompakte Diagnosezeilen.
2. `SmartOrchestrationIngestionService` meldet nicht zuordenbare oder konfliktbehaftete Ereignisse ereignisscharf:
   - kein lokales aktives Projekt,
   - Projekt vorhanden, aber Provider-Plugin fehlt/deaktiviert,
   - unbekannter Provider,
   - Mehrfachzuordnung/Repository-Konflikt.
3. Erfolgreiche eindeutige Zuordnung löscht den Eintrag für denselben Ereignisschlüssel. Der bestehende Regressionsschutz, dass Mehrfachzuordnungen nicht automatisch ausgeführt werden, bleibt unverändert.
4. Die Einstellungen zeigen den Bereich im vorhandenen Smart-Orchestrierungs-Laufzeitstatus an; kein neuer Dialog, kein neuer Benachrichtigungsmechanismus.

## Umsetzungsschritte

1. Ausführungsnaht und Plugin-Auflösung im Gateway; DI-Registrierung.
2. `PluginConfigurationException`; MCP-Startpfade liefern `PLUGIN_CONFIGURATION` mit Details.
3. Regressionstests: Gateway/MCP für kein Plugin, deaktivierte Kette, Fallback-Kette, `start_cli` als `ok=false`-MCP-Fehler statt falsch-positivem Erfolg.
4. Server: `ReleaseAsync` zählt Versuche und terminiert nach 8; Store- und Endpunkttests anpassen/ergänzen.
5. Runtimestatus, Ingestion-Meldungen, Einstellungstext und Tests.
6. Doku: Server-API/Projektdokumentation, Projektplan-Schritt-5-Status, Release Notes/Feature-Doku soweit vorhanden.

## Querschnittsprüfung

- **Migrationen/Backup**: keine neue persistierte Client- oder Serverspalte → keine Migration, keine Backup-Erweiterung, kein Enum-Mitglied.
- **Threading/Sperren**: Runtimestatus nutzt wie bisher interne Sperre/Snapshot; keine UI-Thread-Zugriffe aus Hintergrunddiensten. Servernutzung bleibt EF-basiert und owner-gebunden atomar.
- **Geheimnisse/Redaktion**: nur Plugin-Präfixe, Repository-/Referenzbezeichner und generische Diagnosen; keine Tokens oder Promptinhalte.
- **Race-Begrenzung**: MCP-Pluginfehler ändern nichts an Lease- oder Idempotenzsemantik. Nicht eindeutig zugeordnete SCM-Providerauflösungen werden nicht „erstbeste" gestartet.
- **Teststrategie**: keine neuen FlaUI-Szenarien; Sichtbarkeit über ViewModel/Runtimestatus-Tests und bestehende Einstellungstext-Tests absichern, um die teure UI-Lane nicht zu vergrößern.
- **Kompatibilität**: keine Contract-Änderung; ältere Clients releasen weiterhin, neue Serverlogik macht dies endlich. Neue Clients benötigen keine Serverversion.

## Explizit nicht im Umfang

- Keine Heuristik, die bei mehreren passenden SCM-Plugins eines auswählt.
- Kein automatisches Umschreiben gültiger, aktivierter Bestands-Task-Plugins. Aktivierte Aufgaben-Plugins bleiben bewusst autoritativ; deaktivierte/nicht installierte werden über die Fallbackkette geheilt.
- Kein Merge, Push, Review oder Branchwechsel.
