← [Zurück zur Übersicht](index.md)

# Orchestrierung in der Projektdetailansicht

## Beschreibung

Ist der globale Verarbeitungsmodus **Smarte Orchestrierung** aktiv (siehe [Einstellungen](../einstellungen/beschreibung.md)), zeigt die Projektdetailansicht jedes Projekts eine eigene Kachel **„🤖 Orchestrierung"**. Sie ist die Einsichts- und Steuerungsstelle der projektverankerten Orchestrierungs-Session und umfasst von oben nach unten:

- **Statuszeile:** Sessionzustand (z. B. „Aktiv", „Pausiert", „Abschluss findet statt", fehlerhaft mit Diagnose) sowie die laufende Session-Kennung. Darunter eine Aktivitätszeile mit der aktuellen Tätigkeit des Session-Hosts („Wartet auf Ereignisse", „Verarbeitet Zwischenprompt", „Verarbeitet Orchestrierungsbatch", „Pausiert", „Fehlerhaft — …") inklusive Zählerständen (vorgehaltene Ereignisse, wartende Zwischenprompts, Ereignisse in Verarbeitung).
- **Session-Verlauf (chronologisch):** Das persistente Transcript der Orchestrierungs-Session — System-Einordnungen, zugestellte Ereignisbatches, Zwischenprompts des Anwenders, Textausgaben des Orchestrierungsagenten und Fehler — in zeitlicher Reihenfolge, neustartfest.
- **Zwischenprompt an die laufende Session:** Freitextfeld (max. 64 KiB UTF-8, Bytezähler in Echtzeit) zum Einreihen eines Zwischenprompts in die laufende Session. Zwischenprompts werden durable gespeichert und streng in FIFO-Reihenfolge zugestellt — sie gehen auch bei Neustart oder vorübergehendem Fehler nicht verloren.
- **Zwischenprompt-Verlauf und FIFO-Zustände:** Liste aller Zwischenprompts mit Zustellzustand (wartend/in Zustellung/zugestellt/fehlgeschlagen) und Versuchszähler.
- **Projektbezogener Orchestrierungs-Prompt:** Optionaler zusätzlicher Prompt nur für dieses Projekt (max. 64 KiB UTF-8). „Prompt speichern" validiert bytegenau und speichert durable; „Zurücksetzen" stellt den zuletzt gespeicherten Wert wieder her. Änderungen wirken beim nächsten Sessionstart. Leer bedeutet: kein zusätzlicher Prompt.
- **Projektbezogene Pause:** Hält die Zustellung neuer Ereignisbatches und Zwischenprompts an die Session an, ohne vorgehaltene Ereignisse zu verlieren. Das Beenden der Pause setzt die Zustellung an derselben Stelle fort. Die Pause ist projektbezogen und wirkt zusätzlich zu einer etwaigen globalen Abschluss- oder Fehlerlage.
- **Audit-Einsicht:** Projektbezogene Aufzeichnung der Werkzeugaufrufe des Orchestrierungsagenten über die kontrollierte Schnittstelle — mit normalisierter Repository-Korrelation, Session- und Batch-Bezug, Werkzeugname, Ergebnis und Zeitstempel. Über ein Freitextfilter (Repository-Adresse, Werkzeugname, Ergebnis, Fehlercode, Batch-/Korrelations-ID) und die Ergebnisauswahl (alle/erfolgreich/abgelehnt/fehlgeschlagen) lässt sich die Liste einschränken; „Audit filtern" lädt die gefilterte Ansicht.

Die Schaltfläche **„Aktualisieren"** im Kachelkopf lädt Status, Verlauf, Zwischenprompts und Audit neu.

## Ablauf für Anwender

1. Projekt in der Projektübersicht öffnen — bei aktivem smarten Modus erscheint die Orchestrierungs-Kachel unterhalb der Projekt-Kachel.
2. Sobald das erste Ereignis für das Projekt eintrifft, startet die Anwendung die Orchestrierungs-Session selbständig; Status und Session-Kennung werden sichtbar.
3. Einen Zwischenprompt in das Freitextfeld eingeben und **„Zwischenprompt senden"** wählen. Der Eintrag erscheint zunächst als wartend im Verlauf und wechselt nach quittiertem Turn-Ende auf „zugestellt"; die Antwort des Agenten erscheint im Session-Verlauf.
4. Den projektbezogenen Prompt pflegen: Text eintragen, **„Prompt speichern"** — der Bytezähler zeigt die Belegung der 64-KiB-Grenze; Überschreitungen werden mit verständlicher Meldung abgelehnt statt trunkiert.
5. **„Pause starten"** hält die Verarbeitung an (Status „Pausiert"); **„Pause beenden"** nimmt sie wieder auf. Bereits vorgehaltene Ereignisse und wartende Zwischenprompts bleiben erhalten.
6. Die Audit-Einsicht bei Bedarf über Ergebnisauswahl und Freitext eingrenzen und mit **„Audit filtern"** aktualisieren.

## Technischer Ablauf

- Die Kachel ist ausschließlich im Verarbeitungsmodus `SmartOrchestration` sichtbar; im klassischen Modus wird sie nicht gerendert (Sichtbarkeit wird aus dem persistenten Modus gelesen, nicht aus einem UI-Zwischenstand).
- Lesezugriffe laufen über `ProjectOrchestrationInsightService` (Transcript, Zwischenprompts, Audit mit Ergebnis- und Freitextfilter) und `ProjectOrchestrationSessionManager.GetRuntimeSnapshot` (live Aktivität, Fehler und Verschleißzähler des in-Prozess-Session-Hosts).
- **Zwischenprompts:** `ProjectOrchestrationUserPromptService` validiert (64 KiB UTF-8, nicht leer) und speichert durable mit Zustand `Pending`; `NotifyUserPromptEnqueuedAsync` weckt den laufenden Host ohne Neustart. Der Session-Host stellt nach jedem quittierten Turn-Ende zuerst den ältesten wartenden Zwischenprompt zu (FIFO, `Pending`→`Processing`→`Completed`); ein Zustellfehler setzt den Eintrag mit DeliveryError und erhöhtem Versuchszähler zurück auf `Pending` — keine stille Verwerfung, keine Neuordnung. Nach einem Neustart werden verwaiste `Processing`-Einträge wieder auf `Pending` zurückgesetzt (Redelivery über den Versuchszähler, mögliche Teilbarbeitung wird nicht verdeckt). Bei kontrolliertem Abschluss (Moduswechsel) werden neue Zwischenprompts abgelehnt.
- **Transcript:** Der Host persistiert nach jedem quittierten Turn die Agenten-Updates sowie System-/Fehler-/Batch-Einordnungen in `ProjectOrchestrationTranscriptEntries` — der Verlauf überlebt Anwendungsneustarts.
- **Projektbezogener Prompt:** Wird auf der Projektentität (`OrchestrationPrompt`) gespeichert und vom `OrchestrationPromptComposer` beim nächsten Sessionstart in den System-/Initial-Prompt eingebettet.
- **Pause:** `OrchestrationPaused` am Projekt hält die Zustellung neuer Batches und Zwischenprompts an; das Beenden weckt den vorhandenen Host über `NotifyExistingHost` ohne Session-Neuaufbau.
- **Audit:** Gefilterte Abfrage über `ProjectOrchestrationInsightService` auf dem projektbezogenen Audit-Schema; das Freitextfilter durchsucht kanonische Repository-Adresse, Werkzeugname, Ergebnis, Fehlercode, Batch- und Korrelations-ID.
- **Aufbewahrung:** Audit-Einträge älter als 90 Tage und abgeschlossene Ereignisse inklusive Rohpayload älter als 30 Tage entfernt `OrchestrationRetentionService` periodisch. Für gelöschte Ereignisse bleibt ein inhaltsfreier Verarbeitungsmarker mit EventKey/Delivery-ID als Wiederholungsschutz erhalten. Einzelheiten und COPILOT_HOME-Retention beschreibt [Betrieb, Grenzen und Aufbewahrung](orchestrierung-betrieb.md).

## Business Rules

- Zwischenprompts und projektbezogener Prompt sind auf 64 KiB UTF-8 bytegenau begrenzt; Überschreitungen werden verständlich abgelehnt, niemals trunkiert. Leere Zwischenprompts werden abgelehnt; ein leerer projektbezogener Prompt ist zulässig und bedeutet „kein zusätzlicher Prompt".
- Zwischenprompt-Zustellung ist strikt FIFO je Projekt; kein Zwischenprompt geht verloren oder wird still verworfen — Fehler sind am Eintrag sichtbar.
- Die Pause verwirft keine Daten: vorgehaltene Ereignisse und wartende Zwischenprompts bleiben durable erhalten.
- Die Kachel bietet keine interaktive Konversation: Zwischenprompts sind einseitige durable Nachrichten an den nicht-interaktiven Orchestrierungsagenten; Antworten erscheinen ausschließlich im Session-Verlauf.
- Die Kachel ist kein Fallback in den klassischen Verarbeitungsweg und existiert nur im smarten Modus.
- Von der Orchestrierung gestartete oder veränderte Aufgaben bleiben in der normalen Aufgabenansicht manuell steuerbar: Pausieren/Fortsetzen, kontrolliertes Beenden, manueller Abschluss und Löschen verwenden dieselben koordinierten Services wie die MCP-Werkzeuge. Konflikte (offene Todos, laufende Ausführung, Pause) werden verständlich gemeldet statt umgangen.

## Datenmodell (Auszug)

| Entität | Relevante Felder |
|---|---|
| `Projects` | `OrchestrationSessionId`, `OrchestrationPrompt`, `OrchestrationPaused` |
| `ProjectOrchestrationUserPrompts` | FIFO-Zustand (`Pending`/`Processing`/`Completed`/`Failed`), `AttemptCount`, `DeliveryError`, Zeitstempel |
| `ProjectOrchestrationTranscriptEntries` | `EntryType` (`system`/`event-batch`/`user`/`agent`/`error`), sequentieller Verlauf je Projekt |
| `ProjectOrchestrationAuditEntries` | Werkzeugname, Ergebnis, Fehlercode, Batch-/Korrelations-ID, kanonische Repository-Adresse, redigierte Parameter |
| `ProjectOrchestrationProcessedEventMarkers` | inhaltsfreie Retention-Marker (`ProjectId`, `EventKey`, `DeliveryId`, `ServerSequence`, `IngestedUtc`) nach physischer Löschung abgeschlossener Payload-Datensätze |

Details zum Audit- und Ereignisschema: [Repository-Eindeutigkeit und Orchestrierungs-Datenhaltung](repository-eindeutigkeit.md) sowie [Datenmodell](datenmodell.md).
