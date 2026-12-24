# Übersetzte Kundenanforderung – Schritt 8 Projekt-UI Orchestrierung

## Ausgangslage

Entwicklungsschritt 8 des Projekts „Strategiewechsel – Verarbeitungsmodus für KI-Orchestrierung" baut auf den abgeschlossenen und gemergten Schritten 6 und 7 auf. Der produktive Orchestrierungshost, der durable projektbezogene Ereignisspeicher, MCP-Audit, projektbezogener Prompt und projektbezogene Pause sind bereits fachlich vorhanden; dem Anwender fehlt jedoch die projektbezogene Sicht- und Steuerungsmöglichkeit.

## Fachliches Ziel

Im smarten Verarbeitungsmodus kann der Anwender am Projekt die Orchestrierung vergleichbar der heutigen Chat-Ansicht bei Aufgaben nachvollziehen und kontrolliert eingreifen. Im klassischen Modus wird dieser Bereich nicht angeboten.

## Verbindliche Funktionen

1. **Session-Einsicht:** Chronologischer Verlauf der Orchestrierungs-Session und aktueller Status (aktiv, abschließend, fehlerhaft inklusive nicht behandelter offener Fehler, pausiert/wartend). Der Verlauf enthält insbesondere zugestellte Ereignisbatches, Benutzer-Zwischenprompts, Agentenmeldungen/Werkzeugnutzung und Fehler-/Lebenszyklusereignisse.
2. **Zwischendurch-Prompts:** Der Anwender kann der laufenden Orchestrierung asynchron einen Prompt senden. Die Zustellung erfolgt sequenziert durch den Orchestrierungshost, ohne einen laufenden Turn unbestimmt zu unterbrechen. Der Systemprompt-Hinweis, dass keine unmittelbare interaktive Benutzerantwort existiert, bleibt wirksam. Zwischenprompts sind auf höchstens 64 KiB UTF-8 begrenzt; Überschreitung wird verständlich abgelehnt und nicht trunkiert.
3. **Projektbezogener Orchestrierungs-Prompt:** Anzeige, Pflege, Validierung und Zurücksetzen am Projekt. Leer bedeutet „kein zusätzlicher Prompt“. Dieselbe 64-KiB-Ablehnungsregel gilt.
4. **Projektbezogene Pause:** Manuell setzen und aufheben. Die Pause verhindert neue Orchestrierungsschritte, zerstört keine laufenden Aufgaben und nutzt das bereits verbindliche Vorhalte-/Bündelungsverhalten.
5. **Audit-Einsicht:** Chronologische, filterbare Liste projektbezogener Audit-Einträge für Aktionen, Ablehnungen, Bestätigungen und Session-Lebenszyklus mit Projekt-/Repository-Korrelation sowie Batch-Kontext. Technische Zugangsdaten werden nicht angezeigt.

## Akzeptanzszenarien

- **S1 Modusabhängigkeit:** Bei klassischem Modus erscheint kein Orchestrierungsbereich am Projekt; bei smartem Modus erscheint er mit Verlauf und Status. FlaUI + Screenshot.
- **S2 Zwischenprompt:** Ein im Projekt eingegebener Zwischenprompt wird durable angenommen, erscheint im Verlauf, wird nach Abschluss eines etwaig laufenden Turns an die Test-Orchestrierungssession zugestellt und ist im Test-Agenten nachweisbar. Ein Prompt über 64 KiB wird mit verständlicher Meldung abgelehnt. FlaUI + Screenshot; Sequenzierung zusätzlich testbelegt.
- **S3 Projektprompt und Pause:** Der projektbezogene Prompt kann gespeichert, validiert und zurückgesetzt werden und wird in den Initialprompt wirksam einbezogen. Die Pause kann manuell gesetzt/aufgehoben werden; währenddessen werden keine neuen Orchestrierungsschritte ausgeführt, laufende Aufgaben bleiben unberührt, und vorgehaltene Ereignisse werden nach dem Ende gebündelt zugestellt. FlaUI + Screenshot sowie Service-/Host-Test.
- **S4 Audit:** Die Audit-Ansicht zeigt Aktionen, Ablehnungen und Bestätigungen chronologisch und filterbar mit Repository-Bezug und Batch-Kontext, ohne Token oder technische Zugangsdaten. FlaUI + Screenshot.

## Scope-Klärung

### Verarbeitungseinheit

Projektbezogene Orchestrierungs-Session und ihre durable Darstellung/Steuerung in der WPF-Projektdetailansicht.

### Auslösende Ereignisse

Projekt öffnen/aktualisieren; Anwender sendet Zwischenprompt; Anwender speichert oder setzt Projektprompt zurück; Anwender schaltet Pause; Orchestrierungshost erzeugt Lebenszyklus-, Batch- und Agentenereignisse; MCP-Werkzeugaufrufe erzeugen Audit.

### Erwartete Wirkung

Die Projekt-UI bildet Zustand und Verlauf nachvollziehbar ab, nimmt Eingaben validiert entgegen und stößt ausschließlich die kontrollierte, sequenzierte Host-Zustellung an.

### Umgang mit noch nicht vorhandenen Objekten

Ohne laufende Host-Session werden Zwischenprompts durable vorgehalten und die Session bei Bedarf kontrolliert gestartet. Ohne Session-/Audit-/Verlaufseinträge zeigt die UI einen leeren, erklärten Zustand. Im klassischen Modus werden keine Orchestrierungsaktionen angeboten.

### Scope-Ausschlüsse

Keine.

## Offene Punkte

Keine.
