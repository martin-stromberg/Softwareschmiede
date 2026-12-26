# Übersetzte Anforderung

Anforderungstyp: Feature-Wunsch
Titel: Konsolidierte Transkript- und Ereignisdatenquelle für den Projektchat
Quelle: `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Entwicklungsschritt 13; ergänzend `inventory/chat-orchestrierungs-ui.md` und die groben Vorgehensentscheidungen 11–16/18.

## Ausgangslage

Der Orchestrierungs-Host persistiert heute jedes rohe ACP-Streaming-Chunk-Update als eigene Zeile in `ProjectOrchestrationTranscriptEntries` (`PersistAgentUpdatesAsync`). Dadurch entstehen tokenweise Fragmente, Werkzeugaufrufe und ihre Fortschreibungen verlieren ihre Korrelation, und während eines Turns erscheint kein Verlauf, weil erst am Turn-Ende persistiert wird. Ereignis-Batches werden zusätzlich als vollständiger technischer Host-Prompt inklusive Boundary-Markern aufgezeichnet.

## Gewünschte Wirkung

1. Der Host-Persistenzpfad selbst schreibt neue zusammenhängende turn- und sprecherbezogene Gesprächsnachrichten statt Rohfragmente.
2. Tool-Aufrufe und ihre Updates bleiben über durable Korrelationsinformationen als ein zusammenhängender Vorgang nachvollziehbar.
3. Jeder neue relevante Transkripteintrag enthält durable Turn-, Sequenz- und Korrelationsinformationen, soweit für seine Art erforderlich; der Sessionbezug bleibt erhalten (mehr-session-fest, ohne Mehr-Sessions-Funktionalität einzuführen).
4. Konsolidierte Beiträge werden zeitnah bereits während eines Turns persistent fortgeschrieben, ohne Batching, Dedupe, Sequenztreue, Recovery, Berechtigungsaudits oder die SQLite-Schreibdisziplin zu gefährden.
5. Jedes zugestellte Ereignis erhält eine verständliche kuratierte Ereignisdarstellung aus erlaubten normalisierten Feldern (z. B. Art, Quellobjekt, Zeitpunkt); weder technischer Batch-/Host-Prompt noch Boundary-Marker, Rohpayload oder Geheimnisse erscheinen in dieser Anzeigezeile.
6. Altdaten werden nicht destruktiv migriert. Die Lesefassung bereitet sie kompatibel auf: keine einzelnen Tokenfragmente, unsichere Gruppierungen als ältere Aufzeichnung erkennbar, technische `event-batch`-/Host-Prompt-Alteinträge niemals mit Promptinhalt; Rohzeilen bleiben erhalten.
7. Automatische Berechtigungsentscheidungen aus Schritt 12 (`host_permission_decision`) bleiben im Verlauf nachvollziehbar.

## Akzeptanzszenarien

### Happy Path: tokenweiser ACP-Strom

Ausgangszustand: Eine Orchestrierungs-Session ist aktiv; ein Batch oder Zwischenprompt startet einen Turn. Der simulierte Agent sendet mehrere `agent_message_chunk`-Fragmente (u. a. Fragmente wie `EDE_DEVIN_OR` und `CHESTRATOR_PROFILE`), Gedankenchunks sowie einen Tool-Aufruf mit späterem Update.

Wirkung: Bereits vor Turn-Ende existiert eine persistente wachsende Agentennachricht; nach Turn-Ende ist genau eine zusammenhängende Agentenbotschaft je Sprecher-/Nachrichtenzusammenhang sichtbar. Die Einzelfragmente existieren nicht als eigenständige nutzerseitige Einträge. Tool-Aufruf und Update teilen dieselbe durable Korrelation und werden als ein fortgeschriebener Vorgang dargestellt. Turn-/Sequenz-/Korrelationsfelder sind gefüllt.

### Wiederaufnahme/Recovery

Ausgangszustand: Ein Turn wurde persistiert; die Anwendung bzw. der Host wird neu gestartet und die Session wiederaufgenommen oder kontrolliert neu aufgebaut.

Wirkung: Derselbe Verlauf erscheint vollständig, geordnet und ohne Duplikate. Bereits persistierte Teile werden nicht erneut geschrieben; neue Recovery-Zustellungen erhalten eigene Turnbezüge. Event-Dedupe, Batch-Lifecycle und Permission-Decision-Nachvollziehbarkeit bleiben unverändert.

### Kuratierte Ereignisdarstellung

Ausgangszustand: Ein Batch enthält repräsentative normalisierte Ereignisse mit Titel/Referenz, Zeitpunkt, Akteur sowie einer Rohpayload mit geheimnisartigem oder mindestens nicht anzeigbarem Inhalt.

Wirkung: Je Ereignis entsteht eine verständliche Ereigniszeile aus erlaubten Feldern. Weder Host-Prompt noch Boundary-Marker noch Rohpayload noch Geheimnisartefakte sind enthalten. Der technische Prompt wird weiterhin an den Agenten gesendet, aber nicht als nutzerseitige Chatzeile persistiert.

### Altdaten-Lesefassung

Ausgangszustand: Eine bestehende Datenbank enthält fragmentierte Legacy-Zeilen und `event-batch`-Zeilen mit technischem Prompt.

Wirkung: Die Datenbankzeilen bleiben unverändert erhalten. Die Lesefassung zeigt keine einzelnen Tokenfragmente, konservativ zusammenführbare Folgen als zusammenhängende ältere Nachricht, unsichere Folgen als klar gekennzeichnete ältere Aufzeichnung und technische Promptzeilen ausschließlich neutral bzw. als kuratierte Ereignisdarstellung.

## Scope-Klärung

### Verarbeitungseinheit

Ein logischer Orchestrierungs-Turn je Projekt-Host (Initialprompt, Zwischenprompt oder Ereignisbatch) sowie die darin beobachteten ACP-Updates.

### Auslösende Ereignisse

- Session-Initialisierung, Zwischenprompt-Zustellung, Ereignisbatch-Zustellung
- während des Turns eintreffende ACP-Updates
- Turn-Ende, Fehler/Timeout und Recovery-Pfade
- Lesen des Transkripts für die Projektansicht

### Umgang mit noch nicht vorhandenen Objekten

- Neue Felder werden per EF-Migration ergänzt; bestehende Zeilen behalten `NULL` und gelten als Legacy.
- Fehlende oder unbekannte Felder in normalisierten Ereignispayloads führen zu einer neutralen, ebenfalls geheimnisfreien Darstellung statt zu Rohpayload-Ausgabe.
- Fehlende Tool-Korrelation erzeugt einen eigenständigen Werkzeugvorgang statt geratener Zusammenführung.

### Scope-Ausschlüsse

| Status | Ausschluss | Begründung |
|--------|------------|------------|
| bestätigt (durch verbindlichen Auftrag/Projektplan, 2026-12-26) | Keine Umstellung auf die endgültige Projektchat-Oberfläche und keine Warteschlangen-UI | Schritt 13 ist ausdrücklich die Datenquellenkonsolidierung vor den UI-Schritten 14 ff. |
| bestätigt (durch verbindlichen Auftrag/Projektplan, 2026-12-26) | Keine destruktive Migration oder nachträgliche Umschreibung von Altzeilen | Der Projektplan verlangt ausdrücklich nicht-destruktive leseseitige Kompatibilität. |
| bestätigt (durch verbindlichen Auftrag/Projektplan, 2026-12-26) | Keine Mehr-Sessions-Funktionalität oder -Darstellung | Nur mehr-session-feste Datenstruktur; Mehr-Sessions bleibt späterem Schritt vorbehalten. |
| bestätigt (durch verbindlichen Auftrag/Projektplan, 2026-12-26) | Auftragsfremde Befunde wie Turn-Stall #603 und klassische Kommentar-Ingestion #602 werden nicht mitumgesetzt | Ausdrückliche Auftragsbegrenzung; sie werden nur dokumentiert gemeldet. |

## Input aus der parallel laufenden Schritt-9-Erprobung (Vorgehensentscheidung 18)

Relevante Beobachtungen:

1. Tokenweise Fragmentierung der Transkriptanzeige: direkt eingearbeitet als Kernanforderung (Konsolidierung bereits im Persistenzpfad, Negativnachweis der Fragmente).
2. Sichtbarkeit langer/hängender Turns: teilweise eingearbeitet durch zeitnahe Fortschreibung persistenter Teile während des Turns; die eigentliche Turn-Stall-Problematik #603 bleibt auftragsfremd und wird nicht behoben.
3. Technische Host-/Batch-Prompts als schlecht lesbare und potenziell sensible Verlaufstexte: eingearbeitet über kuratierte Ereignisdarstellung und leseseitige Altaufbereitung.

## Nichtfunktionale Anforderungen

- EF-Core-Migration upgrade-sicher für Bestandsinstallationen; keine Datenlöschung.
- SQLite-Schreibzugriffe bleiben kurz, serialisiert und mit den bestehenden WAL/Busy-Timeout-Härtungen kompatibel.
- Keine neuen Drittanbieter-Abhängigkeiten.
- Keine Geheimnisse, Rohpayloads, Authorization-Header oder Tokenmaterialien in kuratierten Anzeigezeilen.
