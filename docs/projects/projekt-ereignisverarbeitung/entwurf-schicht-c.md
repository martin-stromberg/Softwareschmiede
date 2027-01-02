# Entwurf Schicht (c): Ereignis-Filterung — einzeln und zusammengefasst richtig

> **Status: Entwurf zur Nutzer-Review** · 2027-01-02 · Voraussetzung erfüllt: Schicht-(b)-Gatter abgenommen (zeittafel-schicht-b.md, Gatter-Schließung 02.01.)
> Anforderungen: AK-21, FA-3 (Projektzuordnung), FA-5 (zusammengefasste Meldung = Orchestrierer-Batching), FA-7 (Per-Projekt-Schalter)

## 1. Anforderungskonkretisierung

Die kopflose Anwendung wird um die dritte fachliche Ebene erweitert: **Ereignisse erreichen die Orchestrierung einzeln und zusammengefasst richtig gefiltert — projektbezogen, nach Per-Projekt-Schalter.** Die in Schicht (a) durable eingehenden und in (b) ungenutzten realen Ereignisse bekommen erstmals einen fachlichen Verarbeitungspfad: Zuordnung zum Projekt, Schalter-Auswertung, verlustfreie Vorhaltung, Batch-Bildung, Zustellung an die Orchestrierungs-Session.

### 1.1 Bausteine

**C1 — EF-Core-Umstellung des Speicherbestands (Verfassung V.4, jetzt fällig).** Die nächste Schema-Erweiterung ist diese Schicht — also wird der Roh-SQL-Bestand (`IngestionStore`, alle Schicht-(b)-Tabellen) jetzt auf EF-Core mit SQLite umgestellt, wie in V1 von Tag eins gefordert. Die registrierte V1-Abweichung (rohes SQL) wird hier getilgt statt weitergetragen. Bestandsdaten werden migriert: Die Betriebsnachweise des (a)/(b)-Gatters (session_intents, liveness, work_orders) bleiben über die Umstellung erhalten und abfragbar — ein Datenverlust bei der Migration wäre selbst ein lautloser Verlust.

**C2 — Übernahme der vier Kernmechanismen als Quelltext-Bibliothek** (Muster wie B2, Portabilitätsgebot V1, keine Projektreferenz auf die WPF-Welt):

1. **`ProjectOrchestrationEvent`** — projektbezogener durabler Ereignisspeicher mit lokaler monotoner **lückenloser** Zustellsequenz je Projekt (ab 1), serverseitiger Transportsequenz als reinem Herkunftsfeld, Batch-Lifecycle und Zustell-Zeitpunkten. Die Lückenlosigkeit je Projekt ist die verbindliche Ordnungs- und Fortschrittsmarke — Sequenzlückenlosigkeit ist Gatter-Kriterium.
2. **`ProjectOrchestrationStreamWatermark`** — durable monotone Verarbeitungsmarke je logischem Strom (Provider-Installations-Key, Host, Repository-Identität).
3. **`ProjectOrchestrationProcessedEventMarker`** — minimale, **inhaltsfreie** Verarbeitungsmarke: keine Titel, Texte, Payloads, Logins. Überlebt die fachliche Retention der payloadtragenden Zeile und verhindert Doppelverarbeitung auch nach langen Rückständen und Reconciliation.
4. **Batch-Bildung** als ausschließlich transaktionaler Pfad mit den verbindlichen Budgets der Bestandswelt: maximal **32 Ereignisse** je Batch, maximal **1 MiB** normalisiertes JSON je Batch; zeitlich begrenztes Sammelfenster als Entscheidung des Zustell-Hosts (`PendingBatchingSnapshot` als nicht-mutierende Vorab-Sicht).

**C3 — Projektkonfiguration (neu, schlank).** Eigene Projektkonfiguration gemäß V1: Repository-Identität (Host + Owner/Repo als normierter Schlüssel), **Per-Projekt-Schalter** `smarteOrchestrierungAktiv` (FA-7), Plugin-Wahl (Vorgriff auf spätere Schichten, jetzt nur als Datenfeld). **Bestandsprojekte starten deaktiviert** — die Aktivierung ist eine bewusste, dokumentierte Betriebshandlung, niemals ein Nebeneffekt der Ersteinrichtung. Für den Gatter-Nachweis wird gezielt das Projekt aktiviert, dessen realer Datenstrom die Last trägt (die Softwareschmiede selbst — sie erzeugt die durable bereits einlaufenden Ereignisse).

**C4 — Projektzuordnung (FA-3).** Jedes durable aufgenommene Ereignis wird anhand der Repository-Identität im Work-Order-Payload einem konfigurierten Projekt zugeordnet. Drei Ausgänge, alle nachweisbar: (a) zugeordnet und Schalter aktiv → Verarbeitungspfad; (b) zugeordnet, aber Schalter deaktiviert → **regelkonform verworfen mit Vermerk**; (c) keine Konfiguration für diese Repository-Identität → regelkonform verworfen mit Vermerk. „Verworfen" ist ein durabler, zählbarer Endzustand mit Grund — kein stiller Drop (Vollständigkeitsabgleich: zugestellt *oder* verworfen-mit-Vermerk, tertium non datur).

**C5 — Filterung und Batch-Entscheidung.** Der Zustell-Host entscheidet je Projekt und Sammelfenster: Liegt genau ein Ereignis vor, wird es einzeln zugestellt; liegen mehrere vor, werden sie zusammengefasst in einem Batch zugestellt (FA-5 — ausschließlich Orchestrierer-Batching, keine UI-Sicht). Die Fenster-Semantik wird aus der Bestandswelt übernommen; Fensterdauer und Batch-Budgets sind Konfiguration mit dokumentierten Defaultwerten.

**C6 — Zustellung an die Session mit Empfangsquittung (Nutzerentscheidung 02.01.).** In dieser Schicht erhalten die laufenden Orchestrierungs-Sessions erstmals echte Nutzdaten — als **schlichtes Transport-Envelope** (normalisierte Ereignisdaten, Sequenznummern, Projektbezug), noch ohne die festen generischen Prompts (die sind Schicht e) und ohne fachliche Bearbeitungsanforderung. Das Envelope trägt ausdrücklich keine Arbeitsanweisung, aber eine **Empfangsaufforderung in festem Format**: Die Session soll jede Zustellung mit deren Sequenznummer(n) quittieren. Damit ist die Zustellung von beiden Seiten belegt — senderseitig (Batch-Lifecycle) und empfängerseitig (Quittung im Turn-Verhalten des Agenten). Fehlende oder falsche Quittungen sind ein eigener, klassifizierter Befund — sie machen Transportlücken sichtbar, die reine Sender-Belegung verbergen würde. Nachweisgegenstand bleibt der Transport: richtige Zuordnung, richtige Filterung, richtige Zusammenfassung, richtige Reihenfolge — nicht die inhaltliche Antwort des Agenten.

**C7 — Vorhaltung bei Session-Nichtverfügbarkeit.** Steht keine lebende Session für das Projekt bereit (Stall, Neustart, noch nicht gestartet), werden zustellungsreife Ereignisse durable vorgehalten — niemals verworfen, niemals vereinfacht zugestellt. Nach Heilung/Verfügbarkeit erfolgt die Nachlieferung **sequenzgetreu und vollständig** in der lokalen Projektsequenz; wo die Lücke durch externe Eingriffe nicht mehr sicher schließbar ist, trägt die Nachlieferung einen Uncertainty-Marker statt falscher Sicherheit. Genau dieser Fall ist die provozierte Gatter-Ausfallprobe.

**C8 — Abgleich mit dem bestehenden Pull-/Ingestion-Pfad.** Die Schicht-(a)-Kette (Work-Order-Pull, durable Aufnahme, Completion-Quittierung) bleibt unverändert die Transportquelle. Neu ist der Konsum aus dem eigenen Speicher: Die Filter-/Zustellebene liest durable aufgenommene Orders, führt sie der Projektzuordnung zu und schreibt die projektbezogenen Ereignisse. Die serverseitige Transportsequenz bleibt reines Herkunftsfeld; die verbindliche Ordnung ist ab hier die lokale Projektsequenz. Watermark und Dedupe-Marker verhindern Mehrfachverarbeitung über Wiederanläufe, Reconciliation und Retention hinweg.

### 1.2 Explizit nicht Teil dieser Schicht

Feste generische Prompts und Prompt-Composition (Schicht e), MCP-Kommunikationsschnittstelle und Mehr-Session-Orchestrierung (Schicht d), ACP-Ausgabeverarbeitung (Schicht f), fachliche Aufgabenbearbeitung der Ereignisse (Issue-Aufbereitung, Umsetzung — Schichten g/h). Die Sessions erhalten Nutzdaten, haben aber weiterhin **keine Arbeitsanweisung** — der Nachweis ist Transportkorrektheit.

## 2. Datenmodell und Portabilität (verbindlicher Migrationsvermerk nach L6)

| Entität | Integrationsrelevant (Schicht i) | Übersetzung in die EF-Welt |
|---|---|---|
| projects (Konfiguration) | Repository-Identität, Schalterstand, Plugin-Wahl | direkt — entspricht der Ziel-Projektverwaltung |
| orchestration_events | Projektbezug, LocalSequence, ServerSequence (Herkunft), Batch-Lifecycle, Zustell-Zeitpunkte | direkt mappbar — Entity-Modell aus der Bestandswelt übernommen |
| stream_watermarks | Stromschlüssel, monotone Marke | direkt |
| processed_event_markers | inhaltsfreie Dedupe-Marken | direkt |
| verworfene Ereignisse | Grund, Zeitpunkt, Herkunftssequenz | als Verwerfungs-Vermerk — integrationsrelevant für Vollständigkeitsnachweise |
| Schicht-(b)-Bestand (session_intents u. a.) | unverändert integrationsrelevant | EF-Core-Umstellung in dieser Schicht (C1) |

## 3. Gate-Vereinbarung (Entwurf — Nutzerkalibrierung vorbehalten)

**Dauer:** 72 h Dauerbetrieb auf dem realen Nutzdatenstrom (die Filter-/Zustellebene ist eine neue Datenfluss-Hauptkette — Verfassung V.3).

**Last (verbindlich):** Der reale Produktiv-Nutzdatenstrom der lokalen Server-Instanz (die ohnehin einlaufenden GitHub-Ereignisse der Softwareschmiede — aktuell ~5–10 Ereignisse/Tag durch die Projektaktivität selbst). Zusätzlich zulässig und erwünscht: gezielte Test-Ereignisse durch Projektaktivität (Kommentare, Issues auf dem aktivierten Repository) zum Treiben von Batch-Situationen — ein reiner 72-h-Prozess ohne dokumentierte Batch-Bildung gilt nicht als nachgewiesen.

**Gatter-Kriterien:**
1. **Vollständigkeitsabgleich:** jedes durable eingegangene Ereignis des Zeitraums ist entweder nachweislich zugestellt (einzeln/im Batch, mit Batch-Sequenznachweis **und Empfangsquittung der Session**) oder nachweislich regelkonform verworfen mit Vermerk — tertium non datur. Batching-Reihenfolge und Sequenzlückenlosigkeit je Projekt geprüft. Quittungsausfälle werden gezählt und klassifiziert
2. **Filterkorrektheit:** kein Ereignis eines deaktivierten oder nicht konfigurierten Projekts erreicht eine Session — Negativnachweis über den Zeitraum
3. **Provozierte Ausfälle:** (i) Session-Stall bei anstehenden Ereignissen → Vorhaltung, nach Heilung sequenzgetreue vollständige Nachlieferung (Uncertainty-Marker wo nötig); (ii) Orchestrierer-Neustart mit anstehenden unzugestellten Ereignissen → Wiederanlauf ohne Verlust und ohne Doppelzustellung (Dedupe-Nachweis); (iii) Retention-Lauf über vorgehaltene Ereignisse → Marker-gesicherte Nicht-Wiederholung
4. **Session-Verfügbarkeit:** jeder Stall/Tod der Session wird innerhalb der definierten Erkennungsfrist erkannt und Heilung innerhalb der Heilungsfrist abgeschlossen (Fristen aus Schicht b übernommen: Erkennung ≤ 10 min, Heilungsbeginn ≤ 15 min), per Betriebstagebuch belegt
5. Kanarien und Pull-Pfad der Schichten (a)/(b) laufen unverändert weiter — Regression der Eingangskette ist ein Gatter-Fehler

## 4. Schnittstellen zu bestehenden Schichten

- **Zu (a):** unveränderte Transportquelle; Konsum beginnt am durable aufgenommenen Bestand, nicht am Pull-Draht
- **Zu (b):** die Session-Verwaltung liefert lebende Sessions als Zustellziel; Stall/Neustart-Ereignisse steuern die Vorhaltung (C7). Die Zweckdimension der Session-Absichten ordnet Zustellungen dem richtigen Sessionzweck zu
- **Zu (i), vorweggenommen:** die EF-Core-Umstellung tilgt die registrierte V1-Abweichung — danach ist der gesamte Speicher EF-Core und die Entity-Modelle entsprechen der Bestandswelt

## 6. Nutzerentscheidungen zur Review (02.01.)

1. **Empfangsquittung: ja.** Umgesetzt in C6 und Gatter-Kriterium 1 (siehe oben).
2. **Projekt-Erstkonfiguration:** Softwareschmiede aktiviert, Sample-Calculator deaktiviert. Der Schalter-Negativnachweis braucht kein extra deaktiviertes Projekt — da alle nicht konfigurierten/aktivierten Repositories per Default deaktiviert sind, ist jeder reale Ereignisstrom eines nicht aktivierten Repositories automatisch Gegenstand des Negativnachweises (Nutzerhinweis 02.01., wörtlich sinngemäß: „alle anderen sind per default bereits deaktiviert").
3. **Sammelfenster-Dauer: Bestandswert übernommen** — `DefaultEventBatchCollectionWindow = 2 s` (ProjectOrchestrationSessionHost). Konsequenz für den Gatter: Batch-Situationen entstehen bei nahezu gleichzeitigem Eintreffen (Rückstand-Abarbeitung nach Server-Pausen, mehrere GitHub-Ereignisse in dichtem Abstand, gezielte Test-Salven).
