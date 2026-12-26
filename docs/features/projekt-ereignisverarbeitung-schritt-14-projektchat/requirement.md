# Übersetzte Anforderung

Anforderungstyp: Feature-Wunsch
Titel: Projektchat in der Projektansicht — wiederverwendete Chat-Oberfläche ersetzt die Timeline
Quelle: `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Entwicklungsschritt 14; ergänzend die Vorgehensentscheidungen 12, 14, 17 und 18.

## Ausgangslage

Die Schritt-10-Projektansicht zeigt den durable Orchestrierungsverlauf noch als eigens gebaute Timeline mit Zeitabschnitten, Datumstrennern, Schiene, Markern und typabhängigen Badge-/Farbtemplates. Schritt 13 hat darunter bereits die verbindliche konsolidierte Datenquelle geschaffen: `ProjectOrchestrationTranscriptEntries` enthält neue Einträge turn-, sequenz-, gruppen- und korrelationsbewusst; Altdaten werden leseseitig kompatibilisiert. Parallel existiert in der Aufgabenansicht eine vom Anwender ausdrücklich als Designreferenz benannte ACP-Chat-Oberfläche. Diese ist jedoch an eine live `IAcpSession` gekoppelt und kann den durable Projektverlauf nicht ohne Adapter darstellen.

## Gewünschte Wirkung

1. Die Projektansicht zeigt den Orchestrierer-Verlauf als aggregierten Gesprächsstrom mit Denk-, Sprach-, Tool-, Plan-, Nutzer-, System-/Ereignis- und Fehlereinträgen. Keine nutzerseitige Karte besteht aus tokenweisen Rohfragmenten.
2. Projekt- und Aufgabenchat verwenden nachweislich dieselbe Rendering- und Interaktionsgrundlage. Es entsteht keine kopierte Parallelimplementierung der Chat-Darstellung; die Aufgabenansicht bleibt funktionsfähig.
3. Die timeline-spezifischen Schritt-10-Artefakte sind entfernt. Die überlebenden Schritt-10-Bestandteile — Ribbon, Themes, Refresh-/Synchronisationshilfen, Sessionstatus-/Pluginstatus-/Pause-/Prompt-Editor-Kacheln sowie die nicht betroffenen Redesign-Oberflächen — bleiben funktionsfähig.
4. Das Eingabefeld liegt unterhalb des Gesprächsstroms. Absenden erzeugt ausschließlich einen durable FIFO-Eintrag über `ProjectOrchestrationUserPromptService`; die UI führt niemals selbst eine direkte `session/prompt`-Zustellung aus. Bei Aufnahmefehlern bleibt der Eingabetext erhalten bzw. wird nicht lautlos verworfen.
5. Alle neuen und überlebenden sichtbaren Texte der Projektchat-Oberfläche stehen in deutschen und englischen resx-Ressourcen; Dark- und Light-Theme sind geprüft.
6. Die Daten-/UI-Struktur trägt den Sessionbezug weiter und verhindert keine spätere Zwecksession-Kennzeichnung oder -Gruppierung. Mehr-Sessions-Funktionalität ist ausdrücklich nicht Teil dieses Schritts.
7. Die Chat-Karten entsprechen der Aufgaben-Chat-Designreferenz in Eintragsarten, Zeitmarken, Tool-/Berechtigungsdarstellung und Bedienmuster. Für den Chat selbst wird kein neuer Stitch-Entwurf geschaffen; die Einbettung in die Projektansicht bleibt Stitch-konsistent.
8. Vor Abschluss ist dokumentiert, wie die Schritt-9-Beobachtungen zu tokenweiser Fragmentierung und Turn-Stall-Sichtbarkeit eingearbeitet oder begründet zurückgestellt wurden.

## Akzeptanzszenarien

### Happy Path: Projektchat lesen und Zwischenprompt einreihen

Ausgangszustand: Ein Projekt hat eine zustellfähige Orchestrierungs-Session und durable konsolidierte Transkripteinträge verschiedener Arten.

Wirkung: Der Projektchat zeigt die Einträge chronologisch als lesbare Karten mit Zeitmarken und Toolstatus. Das Eingabefeld liegt unterhalb des Verlaufs. Nach erfolgreichem Absenden existiert ein durable `Pending`-Zwischenprompt, das Eingabefeld wird geleert und der FIFO-Eintrag wird später ausschließlich vom Host zugestellt. Die UI ruft zu keinem Zeitpunkt direkt eine ACP-Live-Session auf.

### Aktualisierung ohne Kontextverlust

Ausgangszustand: Der Anwender hat einen Prompt-Entwurf im Eingabefeld und der Verlauf ist geöffnet; eine laufende Agenten- oder Tool-Karte wird durable fortgeschrieben bzw. ein neuer Eintrag kommt hinzu.

Wirkung: Der periodische Refresh aktualisiert den Verlauf ohne Duplikate, ohne vollständigen Neuaufbau unveränderter Präfixe und ohne den Eingabetext zu verwerfen.

### Fehlerfall FIFO-Aufnahme

Ausgangszustand: Die SQLite-Aufnahme des Zwischenprompts schlägt fehl.

Wirkung: Der formulierte Text bleibt im Eingabefeld stehen; eine verständliche Fehlermeldung ist sichtbar. Es entsteht weder eine Scheinzustellung noch ein direkter ACP-Prompt.

### Legacy-/Mehr-Session-Festigkeit

Ausgangszustand: Das Transkript enthält ältere Zeilen ohne neue Sequenzmetadaten und/oder Einträge unterschiedlicher Session-IDs.

Wirkung: Die Anzeige bleibt chronologisch und duplikatfrei; die gerenderten Einträge tragen den bekannten Sessionbezug weiter. Es wird keine Mehr-Sessions-Gruppierung oder -Bedienung eingeführt.

## Scope-Klärung

### Verarbeitungseinheit

Die sichtbare Projektansicht eines Projekts im smarten Orchestrierungsmodus sowie die Abbildung der bereits konsolidierten durable Transkriptzeilen auf denselben normalisierten ACP-Ereignisstrom, den auch der Aufgaben-Chat rendert.

### Auslösende Ereignisse

- Öffnen/Aktualisieren der Projektdetailansicht und periodischer Orchestrierungs-Refresh
- neuer oder fortgeschriebener durable Transkripteintrag
- Absenden eines Zwischenprompts über Button oder Strg+Enter
- Änderung der Zustellfähigkeit (keine Session, kontrollierter Abschluss, Quarantäne) und laufender Turn

### Umgang mit noch nicht vorhandenen Objekten

- Ohne zustellfähige Session ist die Eingabe deaktiviert; der vorhandene Verfügbarkeitshinweis bleibt sichtbar.
- Durable Legacy-Zeilen ohne neue Sequenz erhalten nur für die Renderadaption synthetische, nicht persistierte Ordnungswerte; die Datenbank wird nicht verändert.
- Einträge ohne Sessionbezug bleiben darstellbar; ein vorhandener Sessionbezug wird nicht verworfen.

### Scope-Ausschlüsse

| Status | Ausschluss | Begründung |
|--------|------------|------------|
| bestätigt (durch verbindlichen Auftrag/Projektplan, 2026-12-26) | Keine Warteschlangen-Sichtbarkeits- und Löschvollendung | Verbindlich Schritt 15; Schritt 14 legt nur Eingabe/FIFO-Grundsatz fest. |
| bestätigt (durch verbindlichen Auftrag/Projektplan, 2026-12-26) | Keine Verlagerung der Audit-Einsicht ins Menü | Verbindlich Schritt 16; die Audit-Einsicht bleibt zunächst funktional erhalten. |
| bestätigt (durch verbindlichen Auftrag/Projektplan, 2026-12-26) | Keine Mehr-Sessions-Funktionalität oder Zwecksession-Darstellung | Nur mehr-session-feste Struktur ist gefordert. |
| bestätigt (durch verbindlichen Auftrag/Projektplan, 2026-12-26) | Kein neuer Stitch-Entwurf für den Chat selbst | Vorgehensentscheidung 17: Aufgaben-Chat ist die verbindliche Designreferenz. |
| bestätigt (durch verbindlichen Auftrag/Projektplan, 2026-12-26) | Auftragsfremde Befunde #602/#603 werden nicht mitimplementiert | Ausdrückliche Auftragsbegrenzung; relevante Schritt-9-Erkenntnisse werden nur dokumentiert verarbeitet. |

## Input aus der parallel laufenden Schritt-9-Erprobung (Vorgehensentscheidung 18)

Relevante Beobachtungen und Verarbeitung:

1. **Tokenweise Fragmentierung:** Eingearbeitet. Die Anzeige konsumiert ausschließlich die durable konsolidierte Schritt-13-Datenquelle; der Adapter vergibt synthetische Rendersequenzen mit Abstand, damit eigenständige durable Karten nicht erneut streamartig verschmolzen werden. Tests enthalten den Negativnachweis.
2. **Turn-Stall-/Arbeits-Sichtbarkeit:** Teilweise eingearbeitet ohne Implementierungsabhängigkeit von Schritt 9. Der Host legt den strukturierten Fakt `IsTurnInProgress` in die Orchestrierungseinsicht; der Projektchat zeigt daraus dieselbe indeterminierte Arbeitsanzeige wie der Aufgaben-Chat. Die eigentliche Stall-Behebung/Timeout-Verbesserung #603 bleibt auftragsfremd.
3. **Technische Batch-/Host-Prompts und Geheimnisfreiheit:** Bereits in Schritt 13 kuratiert; Schritt 14 führt keine Rohdatenanzeige ein und rendert `event`-/Systemzeilen nur als Hinweise.

## Nichtfunktionale Anforderungen

- WPF/UI-Thread-Sicherheit über den vorhandenen Dispatcher-Marshaller.
- Keine neuen Drittanbieter-Abhängigkeiten.
- Keine Geheimnisse, Rohpayloads, Authorization-Header oder technischen Batchprompts in der sichtbaren Anzeige.
- Deutsche neutrale und englische Satellitenressourcen bleiben schlüsselgleich.
