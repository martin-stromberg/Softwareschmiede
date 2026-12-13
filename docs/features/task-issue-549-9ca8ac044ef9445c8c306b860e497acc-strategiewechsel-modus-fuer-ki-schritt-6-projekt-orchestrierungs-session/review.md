# Review – Schritt 6 (Projekt-Orchestrierungs-Session)

## Review-Ergebnis (Anforderungen)

Die verbindlichen Anforderungen aus `requirement.md` und `plan.md` werden erfüllt:

- **Genau eine langlebige Orchestrierungs-Session je Projekt:** `ProjectOrchestrationSessionManager`/
  `ProjectOrchestrationSessionHost` führen genau eine Host-Instanz je Projekt; Wake-up erfolgt
  ausschließlich intern (`NotifyEventIngestedAsync`); beide Benachrichtigungswege werden auf eine
  gemeinsame Serialisierung abgebildet. Testbelegt über Mehrfachzustellungen und Notify-Sturm.
- **Durable Aufnahme & atomare Endmeldung:** `SmartOrchestrationIngestionService` persistiert in
  einer echten Datenbanktransaktion (eindeutige Schlüssel `(Projekt, EventKey)` bzw. `BatchId` inkl.
  Conflict-Mapping auf 23505); Endmeldung Completed erfolgt erst nach durablem Commit,
  deterministische Policy-Verwerfung wird auditiert und transportseitig abgeschlossen — niemals
  Endlos-Wiederholung, niemals stille Verwerfung.
- **Batch-Disziplin:** max. 32 Ereignisse, max. 1 MiB normalisierte JSON-Nutzlast, streng in lokaler
  Sequenzreihenfolge ohne Lücken; einzelnes übergroßes Ereignis bildet einen definierten Eigenbatch
  und blockiert die Sequenz nicht. Testbelegt mit 33 Ereignissen und zwei 700-KiB-Ereignissen.
- **„Zugestellt“ erst bei quittiertem Prompt-Frame:** Erst nach erfolgreichem Turn-Ende werden
  Processing/Completed markiert; bei nicht quittierter Zustellung wird der Batch wieder auf Pending
  zurückgesetzt und später mit Recovery-Hinweis erneut zugestellt. Testbelegt.
- **Pause:** In Verarbeitung befindliche Batches werden zu Ende verarbeitet; während der Pause wird
  nichts zugestellt; vorgehaltene Ereignisse bleiben durable und werden nach dem Pausenende gebündelt.
  Testbelegt.
- **Recovery:** Persistierte SessionId wird beim Start gelesen und `session/load` versucht; bei nicht
  ladbarer Session kontrollierter Neuaufbau mit Neuaufbau-Initialprompt; nicht abgeschlossene Ereignisse
  gehen nicht verloren und erhalten den Wiederherstellungs-/Teilbarbeitungs-Hinweis. Testbelegt für
  alle drei Szenarien.
- **Idempotente Wiederzustellung:** Der Recovery-Hinweis weist auf mögliche Teilbarbeitung hin;
  die Aufgaben-Dedup ist durch die Schritt-5-Tests (`OrchestrationMcpToolServiceTests`, 33 Tests)
  belegt; ein Replay-Duplikat erzeugt keine Doppelaufgabe.
- **Absenderprüfung:** Fail-closed über verifizierbare Owner-NodeId-Gleichheit, verifizierten eigenen
  App-Bot-Login oder versionierte Bot-Allowlist; Organisationsmitglieder ohne Owner-Gleichheit
  abgelehnt; fehlende verifizierbare Metadaten → fail-closed. 17 Tests.
- **Interne Aktivierung statt UI-Schalter:** `scm.orchestration.smart.internal.enabled` +
  `scm.orchestration.smart.appbotlogin`; ohne Aktivierung vollständig inaktiv (kein Pull, keine
  Session). Testbelegt.
- **MCP:** Der produktive Pfad nutzt denselben internen MCP-Server aus Schritt 5 mit denselben
  Token-/Bindungs-/Audit-Regeln; der Agent erhält ausschließlich kontrollierte Werkzeuge (kein
  Terminal, keine Dateisystem-/Netzwerk-/Git-Werkzeuge); kein PR-Ablehnen im Vertrag.
- **Klassischer Modus unverändert:** Keine Änderungen an den klassischen Pull-/Verarbeitungspfaden;
  sämtliche Bestandstests grün; das Feature ist intern aktivierbar und standardmäßig inaktiv.

## Positiv festgestellt

- Die Verantwortlichkeiten sind klar getrennt: Ingestion (durable Aufnahme + Endmeldung),
  Pull-Dienst (Transport-Loop), Session-Host (Zustell-Lebenszyklus), Event-Store (Batch-/Sequenz-
  Disziplin), Composer (Prompt-Inhalt), Backend (ACP/Copilot-Start und -Teardown).
- Die Fehler- und Recovery-Pfade sind nicht nur implementiert, sondern mit ehrlichen Laufzeit-Fakes
  (vollständige Session-/Prompt-/Turn-Ende-Semantik) testbelegt.
- Die umgebungsgesteuerte reale Copilot-Kette ist vorhanden und wahlweise unabhängig wiederholbar.
- Keine UI-Ausweitung, keine neue Benutzerhandlung — interne Aktivierung gemäß Entscheidung 2.

## Hinweise / Risiken

- Die reale Copilot-CLI-Kette ist umgebungsgesteuert (`SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION=1`)
  und im regulären Sandbox-Lauf übersprungen. **Nachholung der Abnahme-Runde 1 (2026-12-13): Der reale
  Lauf wurde auf dieser Maschine mit der zertifizierten Copilot CLI 1.0.125 erfolgreich ausgeführt**
  — maschinell auswertbarer, tokenfreier Report: `evidence/realchain-report.json` (11/11 Prüfpunkte
  bestanden, Laufzeit der Kette ca. 19 s). Der Nachweis umfasst jetzt auch die **negative
  Werkzeugprüfung in derselben realen Kette**: `tools/list` des realen Servers exponiert exakt die
  11 Vertragswerkzeuge und sonst nichts; ein verbotenes/nicht existierendes Werkzeug (`shell_exec`)
  wird mit NOT_FOUND abgelehnt und die Ablehnung ist durable auditiert; die Agent-Profil-Allowlist
  und die MCP-Konfiguration der realen Session enthalten exakt die Vertragsmenge; die durable
  Audit-Spur enthält keinen erfolgreichen Aufruf außerhalb des Vertrags.
- Der Smart-Consumer-Pull nutzt Consumer-Art `SmartOrchestration`; erst mit der serverseitigen
  Bereitstellung der smarten Arbeitsaufträge (Stufe 1 der Issue-Strategie) entsteht der produktive
  Endnutzen.

## Review-Ergebnis (fachlich)

**Bestanden.** Alle Anforderungen von Schritt 6 sind implementiert und durch automatisierte Tests
belegt; die Grenzen des Modells (interne Aktivierung, kein Ersatz menschlicher Beurteilung) sind
eingehalten.
