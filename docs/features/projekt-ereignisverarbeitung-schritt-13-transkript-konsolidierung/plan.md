# Umsetzungsplan

Stand: 2026-12-26. Eingaben: `requirement.md`, `inventory.md` samt Detaildokumenten.

> Technische Abweichung vom Lifecycle: keine Subagenten-Startmöglichkeit in dieser Umgebung; Planung direkt erstellt und durch ein eigenes Plan-Check-Artefakt kritisch geprüft.

## Scope-Klärung

Die verbindliche Scope-Klärung steht in `requirement.md`. Es gibt keine offenen Punkte. Die Scope-Ausschlüsse (keine finale Chat-UI, keine destruktive Altdatenmigration, keine Mehr-Sessions-Funktionalität, keine auftragsfremden Befunde #602/#603) sind durch den verbindlichen Auftrag/Projektplan bestätigt.

## Architekturentscheidungen

1. **Persistenzseitige Konsolidierung im Host:** `SendPromptWithTurnTimeoutAsync` wird der einzige Steuerpunkt für Turn-Kontext und zeitnahen Update-Pump. Die drei Aufrufer erzeugen/übergeben eine logische Turn-ID bereits für ihre unmittelbar zugehörigen Eingangszeilen.
2. **Durable Metadaten:** `ProjectOrchestrationTranscriptEntry` erhält nullable Felder `TurnId`, `Sequence`, `GroupId`, `CorrelationId`. Nullable bedeutet Legacy- bzw. nicht zutreffend; dadurch ist die Migration upgrade-sicher und nicht destruktiv.
3. **Fortschreibung statt Fragmentzeilen:** Zusammenhängende Chunks und Tool-Fortschreibungen aktualisieren eine bereits persistierte Zeile. Neue Updates entstehen nicht als eigenständige nutzerseitige Fragmente.
4. **Kuratierte Ereigniszeilen:** Der Batch-Prompt bleibt ausschließlich Agenteninput. Persistiert wird je Ereignis eine neue `event`-Zeile aus einer strikten Allowlist normalisierter Felder. Der technische Initialprompt wird ebenfalls nicht mehr wörtlich als Verlaufstext persistiert; stattdessen entsteht ein kurzer kuratierter Lifecycle-Hinweis.
5. **Zentrale Lesekompatibilität:** `ProjectOrchestrationInsightService.ListTranscriptAsync` bereitet Altzeilen nach dokumentierten Regeln auf und löst Batch-Ereignisse für kuratierte Altdarstellungen auf. Originaldaten bleiben in SQLite unverändert.
6. **Keine zweite Chatimplementierung:** Der Schritt ändert nur die zentrale Datenquelle und minimal erforderliche Typanzeige in der bestehenden Timeline. Die spätere Adapter-/Chat-UI bleibt Schritt 14+ vorbehalten.

## Arbeitspakete

### 1. Domänenmodell und EF-Migration

- Entity um `TurnId` (string, max. 64), `Sequence` (long?), `GroupId` (Guid? bzw. string je nach EF-Pragmatik), `CorrelationId` (string, max. 128) erweitern.
- EF-Konfiguration ergänzen:
  - Index `(ProjectId, Sequence)` für geordnete neue Daten
  - Index `(ProjectId, TurnId)` für turnbezogene Abfragen
  - Index `(ProjectId, CorrelationId)` nicht unique (Korrelation wiederholt sich bewusst je Vorgang/Updates)
  - Längenbegrenzungen und Konverter prüfen
- Migration ausschließlich per `dotnet ef migrations add AddOrchestrationTranscriptConsolidation -p src/Softwareschmiede` erzeugen; Up/Down auf Upgrade-Sicherheit prüfen. Keine Datenmanipulation.

### 2. Detailmapping der ACP-Updates

- `ProjectOrchestrationTranscriptMapper` um ein internes/öffentliches Detailergebnis erweitern: EntryType, Text, Korrelations-ID, Chunk-/Tool-Update-Charakter.
- Bestehende `Map`-Signatur kompatibel belassen, damit vorhandene Schritt-12-Tests weiterlaufen.
- `toolCallId`/`id` extrahieren. Bei Berechtigungsentscheidungen ebenfalls ToolCall-ID als Korrelation liefern, aber als eigenständige Notice belassen.
- Replay- und Host-Origin-Regeln unverändert lassen.

### 3. Zeitnaher konsolidierender Persistenz-Pump

- In `SendPromptWithTurnTimeoutAsync` eine Turn-ID verbindlich aktivieren und einen sequenziellen Pump starten (Zielintervall ca. 500 ms).
- Der Pump entleert Updates gebündelt und persistiert:
  - Chunks derselben Art innerhalb desselben Turns/Sessions werden in dieselbe persistente Zeile fortgeschrieben.
  - jedes andere sichtbare Update schließt die laufende Textgruppe.
  - Tool-Aufruf/Update mit derselben Korrelations-ID schreibt dieselbe persistente Werkzeugzeile fort.
  - jede neue Zeile erhält `TurnId`, monotone `Sequence`, `GroupId` und ggf. `CorrelationId`.
- Nach Turn-Ende oder Fehler wird der Pump geordnet beendet und ein finaler Drain ausgeführt. Die bisherigen redundanten Endaufrufe dürfen bestehen bleiben, müssen aber ohne neue Updates no-op sein.
- Sequenzvergabe innerhalb kurzer Schreibzyklen aus `MAX(Sequence)+1`; neue Zeilen eines Zyklus erhalten aufsteigende Werte. Vorhandene Zeilen behalten ihre erste Sequenz.
- Keine Änderung an Turn-Timeout, Watchdog, Zustellquittierung oder Batch-Lifecycle.

### 4. Kuratierte Ereignis- und Host-Eingänge

- Neuen Curator implementieren (z. B. `ProjectOrchestrationEventTranscriptCurator`):
  - deutsche verständliche Art je `Kind` mit sicherem Fallback auf `EventType`/`Kind`
  - Quellobjekt (`Issue #12`, `Pull Request #34`, Titel soweit erlaubt und kontrollbereinigt)
  - Repository, Auslöser und Zeitpunkt, soweit vorhanden
  - ausschließlich Allowlist; Body/RawPayload/Payload nie ausgeben
- `DeliverBatchAsync` persistiert vor dem Prompt je Ereignis eine `event`-Zeile mit `BatchId`, `TurnId`, `Sequence`, `CorrelationId=EventKey`; die bisherige `event-batch`-Promptzeile entfällt für neue Daten.
- Initialprompt wird nicht mehr als Volltext persistiert; stattdessen kuratierter Lifecycle-Systemhinweis über Sessionstart/Wiederaufnahme/Neuaufbau. Der Prompt selbst wird unverändert an den Agenten gesendet.
- Zwischenprompttext des Anwenders bleibt `user` und erhält Turn-/Sequenzmetadaten.

### 5. Leseseitige Altdaten-Kompatibilität

- Neue rein lesende Aufbereitungskomponente im Application Layer.
- `ListTranscriptAsync` lädt Rohzeilen plus Ereignisse der betroffenen Legacy-Batches und gibt aufbereitete Klone zurück.
- Regeln gemäß `inventory/leser-compat-ereignisse.md` implementieren:
  - alte `event-batch`-Promptinhalte nie ausgeben; auflösbar → kuratierte Ereigniszeilen; sonst neutral.
  - technische Host-/Initialprompt-Alteinträge anhand eindeutiger Marker neutralisieren.
  - Legacy-Agent/Thought-Fragmente gruppieren; unsichere Gruppen als „Ältere Aufzeichnung“ kennzeichnen; niemals einzelne Fragmente zurückgeben.
  - neue konsolidierte Einträge unverändert durchreichen.
- Sortierung/Limitierung so anpassen, dass neue Sequenz als Tiebreaker genutzt wird und die Aufbereitung das sichtbare Ende nicht unbeabsichtigt verzerrt.

### 6. Minimale vorhandene Timeline-Kompatibilität

- `event` als Typ im vorhandenen Anzeigemapping lokalisieren (`TranscriptKindEvent` Deutsch/Englisch).
- Farbauswahl in `ProjectDetailView.xaml` nur ergänzen, wenn ohne sie die neue Art nicht sichtbar/verständlich ist. Keine UI-Neugestaltung.

### 7. Tests

Neue/erweiterte Testklassen nach `test-class-structure` thematisch trennen:

1. `ProjectOrchestrationTranscriptMapperTests_DetailMapping` (oder thematisch passende neue Klasse):
   - ToolCall-ID wird extrahiert.
   - Permission-Decision behält Notice, Text und Host-/Replay-Sicherung; Korrelation wird bereitgestellt.
2. `ProjectOrchestrationEventTranscriptCuratorTests`:
   - repräsentative normierte Payloads erzeugen verständliche Zeile.
   - kein Boundary-Marker, kein Host-Prompt, keine Rohpayload, kein geheimnisartiger Token-/Authorization-Inhalt.
   - fehlende Felder erzeugen neutrale Zeile ohne Payload.
3. `ProjectOrchestrationSessionHostTests_TranscriptConsolidation` (Infrastruktur/Integration):
   - simulierter tokenweiser ACP-Strom → genau eine persistente Agentennachricht; Negativnachweis `EDE_DEVIN_OR`/`CHESTRATOR_PROFILE` als eigenständige Zeilen.
   - während verzögertem Turn ist eine wachsende konsolidierte Agentenzeile bereits vor Turn-Ende persistent.
   - Tool-Aufruf und Update erzeugen eine gemeinsame fortgeschriebene Zeile mit gleicher Korrelation.
   - TurnId/Sequence/GroupId/CorrelationId durable gefüllt und geordnet.
   - Batchzustellung persistiert kuratierte `event`-Zeilen und keinen Prompt/Boundary-Marker.
   - Neustart/Wiederaufnahme zeigt keine Duplikate; Replay-Unterdrückung bleibt.
   - Permission-Decision-Regression bleibt als Notice mit unverändertem Text sichtbar.
4. `ProjectOrchestrationTranscriptCompatibilityTests`:
   - fragmentierte Legacy-Zeilen werden in der Lesefassung zusammengeführt bzw. als ältere Aufzeichnung gruppiert; keine Einzelfragmente.
   - Legacy-`event-batch` mit auflösbarer BatchId wird durch kuratierte Ereigniszeilen ersetzt, Originaldatenbankzeilen bleiben unverändert.
   - nicht auflösbare/technische Host-Promptzeilen werden neutralisiert.
5. Bestehende Regressionstests für Batching/Dedupe/Sequenz/Recovery bleiben unverändert grün; keine Abschwächung.

### 8. Verpflichtende Testausführung

1. Vollbuild ohne `--no-build`.
2. Reguläre Lane synchron:
   `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`
3. OS-Interface-Lane synchron und separat:
   `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface"`
4. `dotnet format Softwareschmiede.slnx --verify-no-changes`.

### 9. Reale End-to-End-Abnahme

Da Persistenz betroffen ist, ist eine reale Abnahme erforderlich. Geplanter Weg: Harness-/prozessnaher Test mit echtem gefälschtem Backend reicht nicht allein; nach Möglichkeit die Anwendung oder zumindest den produktiven Session-Host-Pfad real gegen eine SQLite-Datenbank ausführen und die Akzeptanzszenarien vom simulierten ACP-Auslöser bis zum Lesen der persistenten Daten prüfen. Ist eine vollständige App-E2E-Abnahme in dieser Sandbox nicht durchführbar oder riskant (Self-Hosting-Verbot), wird dies ausdrücklich als Nutzereskalation dokumentiert, nicht selbst als Verzicht entschieden.

### 10. Dokumentation

- Hilfedokumentation zum durable aufbereiteten Orchestrierungsverlauf und Altdatenverhalten ergänzen/aktualisieren.
- README nur ändern, wenn dort relevante Transkript-/Orchestrierungsaussagen veraltet sind.
- Release Notes ergänzen.
- Projektplan-Schrittstatus nicht eigenmächtig auf „abgeschlossen“ setzen; nur wenn Abschlusskriterien vollständig erfüllt sind.

## Akzeptanzszenario-Matrix

| AK | Testnachweis | Real-/Integrationsnachweis |
|----|--------------|----------------------------|
| 1 tokenweise Konsolidierung | Host-Integrationstest mit Fragmentstrom | SQLite-Zeilen werden direkt gelesen |
| 2 Tool-Korrelation + Metadaten | Host-Integrationstest + Mappertest | durable Felder in SQLite geprüft |
| 3 zeitnah + Restart | verzögerter Turn im Fake + Manager-/Host-Neustarttest | persistierte Zwischenstände während Turn und nach Restart |
| 4 kuratierte Ereignisse | Curator-Unit-Tests + Host-Batchtest | keine verbotenen Inhalte in `Text` |
| 5 Altdaten | Kompatibilitätstests gegen SQLite/InMemory-Schema | Originalzeilen bleiben erhalten und werden nicht angezeigt |
| 6 Regressionen | bestehende Host-/Orchestrierungstests beider Lanes | exakte Zähler beider Lanes dokumentiert |

## Offene Punkte

Keine.
