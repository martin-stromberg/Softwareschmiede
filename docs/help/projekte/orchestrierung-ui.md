← [Zurück zur Übersicht](index.md)

# Orchestrierung in der Projektdetailansicht

## Beschreibung

Ist der globale Verarbeitungsmodus **Smarte Orchestrierung** aktiv (siehe [Einstellungen](../einstellungen/beschreibung.md)), zeigt die Projektdetailansicht jedes Projekts eine eigene Kachel **„🤖 Orchestrierung"**. Sie ist die Einsichts- und Steuerungsstelle der projektverankerten Orchestrierungs-Session und umfasst von oben nach unten:

- **Schalter „Smarte Orchestrierung für dieses Projekt":** Projektbezogener Opt-in-Schalter für die Verarbeitung neuer Ereignisse. Er steht bei bestehenden und neu angelegten Projekten zunächst auf **deaktiviert**. Der Statustext erklärt den aktuellen Zustand; die Schaltfläche wechselt zwischen **„Aktivieren"** und **„Deaktivieren"**. Bei deaktiviertem Projekt werden neue Ereignisse nicht verarbeitet, sondern nachvollziehbar in der Audit-Einsicht ausgewiesen. Der Wechsel wirkt ohne Neustart der Anwendung.
- **Statuszeile:** Sessionzustand (z. B. „Aktiv", „Pausiert", „Abschluss findet statt", fehlerhaft mit Diagnose) sowie die laufende Session-Kennung. Darunter eine Aktivitätszeile mit der aktuellen Tätigkeit des Session-Hosts („Wartet auf Ereignisse", „Verarbeitet Zwischenprompt", „Verarbeitet Orchestrierungsbatch", „Pausiert", „Fehlerhaft — …") inklusive Zählerständen (vorgehaltene Ereignisse, wartende Zwischenprompts, Ereignisse in Verarbeitung).
- **Session-Verlauf (chronologisch):** Das persistente Transcript der Orchestrierungs-Session — System-Einordnungen, zugestellte Ereignisbatches, Zwischenprompts des Anwenders, Textausgaben des Orchestrierungsagenten und Fehler — in zeitlicher Reihenfolge, neustartfest.
- **Zwischenprompt an die laufende Session:** Freitextfeld (max. 64 KiB UTF-8, Bytezähler in Echtzeit) zum Einreihen eines Zwischenprompts in die laufende Session. Zwischenprompts werden durable gespeichert und streng in FIFO-Reihenfolge zugestellt — sie gehen auch bei Neustart oder vorübergehendem Fehler nicht verloren.
- **Zwischenprompt-Verlauf und FIFO-Zustände:** Liste aller Zwischenprompts mit Zustellzustand (wartend/in Zustellung/zugestellt/fehlgeschlagen) und Versuchszähler.
- **Projektbezogener Orchestrierungs-Prompt:** Optionaler zusätzlicher Prompt nur für dieses Projekt (max. 64 KiB UTF-8). „Prompt speichern" validiert bytegenau und speichert durable; „Zurücksetzen" stellt den zuletzt gespeicherten Wert wieder her. Änderungen wirken beim nächsten Sessionstart. Leer bedeutet: kein zusätzlicher Prompt.
- **Projektbezogene Pause:** Hält die Zustellung neuer Ereignisbatches und Zwischenprompts an die Session an, ohne vorgehaltene Ereignisse zu verlieren. Das Beenden der Pause setzt die Zustellung an derselben Stelle fort. Die Pause ist projektbezogen und wirkt zusätzlich zu einer etwaigen globalen Abschluss- oder Fehlerlage.
- **Audit-Einsicht:** Projektbezogene Aufzeichnung der Werkzeugaufrufe des Orchestrierungsagenten über die kontrollierte Schnittstelle — mit normalisierter Repository-Korrelation, Session- und Batch-Bezug, Werkzeugname, Ergebnis und Zeitstempel. Über ein Freitextfilter (Repository-Adresse, Werkzeugname, Ergebnis, Fehlercode, Batch-/Korrelations-ID) und die Ergebnisauswahl (alle/erfolgreich/abgelehnt/fehlgeschlagen) lässt sich die Liste einschränken; „Audit filtern" lädt die gefilterte Ansicht. Zusätzlich erscheinen hier nachvollziehbare Eingangsablehnungen: Bei deaktiviertem Projektschalter wird ein neues Ereignis als **„Ereignis bei deaktivierter Projekt-Orchestrierung"** mit dem Ergebnis **„abgelehnt"** ausgewiesen; der angezeigte Hinweis enthält die Handlungsanweisung, die smarte Orchestrierung in der Projektansicht zu aktivieren.

Die Schaltfläche **„Aktualisieren"** im Kachelkopf lädt Status, Verlauf, Zwischenprompts und Audit neu.

## Ablauf für Anwender

1. Projekt in der Projektübersicht öffnen — bei aktivem smarten Modus erscheint die Orchestrierungs-Kachel unterhalb der Projekt-Kachel.
2. Den Block **„Smarte Orchestrierung für dieses Projekt"** prüfen. Bei einem neuen oder bislang nicht freigegebenen Projekt steht der Statustext auf **„Deaktiviert — neue Ereignisse dieses Projekts werden nicht verarbeitet und nachvollziehbar in der Audit-Einsicht ausgewiesen."**
3. Für die Verarbeitung **„Aktivieren"** wählen. Die Erfolgsmeldung bestätigt die Aktivierung, der Statustext wechselt zu **„Aktiviert — neue Ereignisse dieses Projekts werden orchestriert."** Die Umstellung ist sofort gespeichert und benötigt keinen Neustart.
4. Sobald danach das erste neue Ereignis für das Projekt eintrifft, startet die Anwendung die Orchestrierungs-Session selbständig; Status und Session-Kennung werden sichtbar.
5. Einen Zwischenprompt in das Freitextfeld eingeben und **„Zwischenprompt senden"** wählen. Der Eintrag erscheint zunächst als wartend im Verlauf und wechselt nach quittiertem Turn-Ende auf „zugestellt"; die Antwort des Agenten erscheint im Session-Verlauf.
6. Den projektbezogenen Prompt pflegen: Text eintragen, **„Prompt speichern"** — der Bytezähler zeigt die Belegung der 64-KiB-Grenze; Überschreitungen werden mit verständlicher Meldung abgelehnt statt trunkiert.
7. **„Pause starten"** hält die Zustellung bereits aufgenommener Arbeit an (Status „Pausiert"); **„Pause beenden"** nimmt sie wieder auf. Bereits vorgehaltene Ereignisse und wartende Zwischenprompts bleiben erhalten.
8. Zum Beenden der Verarbeitung neuer Ereignisse im ersten Block **„Deaktivieren"** wählen. Die Erfolgsmeldung bestätigt, dass neue Ereignisse ab sofort nachvollziehbar abgelehnt und nicht verarbeitet werden; bereits vorgehaltene Ereignisse werden dadurch nicht verworfen.
9. Die Audit-Einsicht bei Bedarf über Ergebnisauswahl und Freitext eingrenzen und mit **„Audit filtern"** aktualisieren. Abgelehnte neue Ereignisse erscheinen dort als „Ereignis bei deaktivierter Projekt-Orchestrierung" mit dem Ergebnis „abgelehnt".

## Technischer Ablauf

- Die Kachel ist ausschließlich im Verarbeitungsmodus `SmartOrchestration` sichtbar; im klassischen Modus wird sie nicht gerendert (Sichtbarkeit wird aus dem persistenten Modus gelesen, nicht aus einem UI-Zwischenstand).
- Lesezugriffe laufen über `ProjectOrchestrationInsightService` (Schalterzustand, Transcript, Zwischenprompts, Audit mit Ergebnis- und Freitextfilter) und `ProjectOrchestrationSessionManager.GetRuntimeSnapshot` (live Aktivität, Fehler und Verschleißzähler des in-Prozess-Session-Hosts).
- **Projektbezogener Aktivierungsschalter:** `ProjectDetailViewModel.ToggleSmartOrchestrationEnabledAsync` ruft `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` und persistiert `Project.SmartOrchestrationEnabled`; Anzeige und Texte werden anschließend über `ProjectOrchestrationInsightService.GetAsync` aus der Datenbank aktualisiert. Es gibt keinen Zwischencache in der Oberfläche.
- **Ingestion-Filter:** `SmartOrchestrationIngestionService.IngestAsync` prüft den Schalter nach der eindeutigen Projektauflösung inklusive Verifikations-Fallback und nach der retention-festen Idempotenzmarke, aber vor der Absender-Policy und vor jeder durable Aufnahme. Das Flag wird pro Ereignis mit einer `AsNoTracking`-Projektion frisch aus `Projects` gelesen — deshalb wirkt ein Wechsel ohne Anwendungsneustart. Fehlt der Projekt-Datensatz, gilt fail-safe „deaktiviert".
- **Ablehnung bei deaktiviertem Projekt:** `RejectDeterministicAsync` schreibt genau einen Audit-Eintrag mit `ToolName = "ingestion_project_disabled"` und `Outcome = "rejected"`; der Fehlercode ist `project-smart-orchestration-disabled: Smarte Orchestrierung in der Projektansicht aktivieren`. Die Aufzeichnung kürzt Fehlercodes hart auf maximal 100 Zeichen; dieser konkrete Code liegt innerhalb der Grenze. Das Ergebnis ist `SmartIngestionOutcome.Completed` mit `ProjectDisabled = true`; es werden weder `ProjectOrchestrationEvent` noch Stream-Watermark geschrieben. `ScmSmartWorkOrderPullService` benachrichtigt wegen `!result.ProjectDisabled` keinen Session-Host, wodurch Transportabschluss ohne Endlos-Retry und ohne Agentenstart erfolgt.
- **Zwischenprompts:** `ProjectOrchestrationUserPromptService` validiert (64 KiB UTF-8, nicht leer) und speichert durable mit Zustand `Pending`; `NotifyUserPromptEnqueuedAsync` weckt den laufenden Host ohne Neustart. Der Session-Host stellt nach jedem quittierten Turn-Ende zuerst den ältesten wartenden Zwischenprompt zu (FIFO, `Pending`→`Processing`→`Completed`); ein Zustellfehler setzt den Eintrag mit DeliveryError und erhöhtem Versuchszähler zurück auf `Pending` — keine stille Verwerfung, keine Neuordnung. Nach einem Neustart werden verwaiste `Processing`-Einträge wieder auf `Pending` zurückgesetzt (Redelivery über den Versuchszähler, mögliche Teilbarbeitung wird nicht verdeckt). Bei kontrolliertem Abschluss (Moduswechsel) werden neue Zwischenprompts abgelehnt.
- **Transcript:** Der Host persistiert nach jedem quittierten Turn die Agenten-Updates sowie System-/Fehler-/Batch-Einordnungen in `ProjectOrchestrationTranscriptEntries` — der Verlauf überlebt Anwendungsneustarts.
- **Projektbezogener Prompt:** Wird auf der Projektentität (`OrchestrationPrompt`) gespeichert und vom `OrchestrationPromptComposer` beim nächsten Sessionstart in den System-/Initial-Prompt eingebettet.
- **Pause:** `OrchestrationPaused` am Projekt hält die Zustellung neuer Batches und Zwischenprompts an; das Beenden weckt den vorhandenen Host über `NotifyExistingHost` ohne Session-Neuaufbau.
- **Audit:** Gefilterte Abfrage über `ProjectOrchestrationInsightService` auf dem projektbezogenen Audit-Schema; das Freitextfilter durchsucht kanonische Repository-Adresse, Werkzeugname, Ergebnis, Fehlercode, Batch- und Korrelations-ID.
- **Aufbewahrung:** Audit-Einträge älter als 90 Tage und abgeschlossene Ereignisse inklusive Rohpayload älter als 30 Tage entfernt `OrchestrationRetentionService` periodisch. Für gelöschte Ereignisse bleibt ein inhaltsfreier Verarbeitungsmarker mit EventKey/Delivery-ID als Wiederholungsschutz erhalten. Einzelheiten und COPILOT_HOME-Retention beschreibt [Betrieb, Grenzen und Aufbewahrung](orchestrierung-betrieb.md).

## Business Rules

- Der projektbezogene Schalter ist ein bewusster Opt-in: Bestands- und Neuprojekte starten deaktiviert. Selbst bei global aktiviertem smarten Modus wird ein deaktiviertes Projekt niemals orchestriert.
- Der Schalter filtert nur neu eingehende Ereignisse an der Aufnahme. Bereits durable vorgehaltene Ereignisse werden nicht rückwirkend verworfen; ihre Zustellung steuert ausschließlich die projektbezogene Pause.
- Eine Ablehnung wegen deaktiviertem Projekt ist eine vollständig geprüfte Filterentscheidung: Sie wird im Audit sichtbar protokolliert, transportseitig abgeschlossen und nicht endlos wiederholt. Es entsteht weder ein durables Ereignis noch ein Aufgabenstart.
- Zwischenprompts und projektbezogener Prompt sind auf 64 KiB UTF-8 bytegenau begrenzt; Überschreitungen werden verständlich abgelehnt, niemals trunkiert. Leere Zwischenprompts werden abgelehnt; ein leerer projektbezogener Prompt ist zulässig und bedeutet „kein zusätzlicher Prompt".
- Zwischenprompt-Zustellung ist strikt FIFO je Projekt; kein Zwischenprompt geht verloren oder wird still verworfen — Fehler sind am Eintrag sichtbar.
- Die Pause verwirft keine Daten: vorgehaltene Ereignisse und wartende Zwischenprompts bleiben durable erhalten.
- Die Kachel bietet keine interaktive Konversation: Zwischenprompts sind einseitige durable Nachrichten an den nicht-interaktiven Orchestrierungsagenten; Antworten erscheinen ausschließlich im Session-Verlauf.
- Die Kachel ist kein Fallback in den klassischen Verarbeitungsweg und existiert nur im smarten Modus.
- Von der Orchestrierung gestartete oder veränderte Aufgaben bleiben in der normalen Aufgabenansicht manuell steuerbar: Pausieren/Fortsetzen, kontrolliertes Beenden, manueller Abschluss und Löschen verwenden dieselben koordinierten Services wie die MCP-Werkzeuge. Konflikte (offene Todos, laufende Ausführung, Pause) werden verständlich gemeldet statt umgangen.

## Datenmodell (Auszug)

| Entität | Relevante Felder |
|---|---|
| `Projects` | `OrchestrationSessionId`, `OrchestrationPrompt`, `OrchestrationPaused`, `SmartOrchestrationEnabled` |
| `ProjectOrchestrationUserPrompts` | FIFO-Zustand (`Pending`/`Processing`/`Completed`/`Failed`), `AttemptCount`, `DeliveryError`, Zeitstempel |
| `ProjectOrchestrationTranscriptEntries` | `EntryType` (`system`/`event-batch`/`user`/`agent`/`error`), sequentieller Verlauf je Projekt |
| `ProjectOrchestrationAuditEntries` | Werkzeugname, Ergebnis, Fehlercode, Batch-/Korrelations-ID, kanonische Repository-Adresse, redigierte Parameter |
| `ProjectOrchestrationProcessedEventMarkers` | inhaltsfreie Retention-Marker (`ProjectId`, `EventKey`, `DeliveryId`, `ServerSequence`, `IngestedUtc`) nach physischer Löschung abgeschlossener Payload-Datensätze |

Details zum Audit- und Ereignisschema: [Repository-Eindeutigkeit und Orchestrierungs-Datenhaltung](repository-eindeutigkeit.md) sowie [Datenmodell](datenmodell.md).
