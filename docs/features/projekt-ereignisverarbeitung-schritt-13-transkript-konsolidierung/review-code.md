# Code-Review

Status: Befunde aus der Implementierungs-/Review-Schleife behoben; keine offenen Blocking-Befunde

Hinweis: Selbst-Review durch den ausführenden Agenten — dokumentierte Abweichung, weil keine frischen Subagenten technisch startbar sind.

## Selbst durchgeführte Prüfungen

1. **Vollständigen Diff gelesen** (`git diff` über Produktiv- und Testdateien), mit Schwerpunkt Kontrollfluss, Threading, SQLite-Transaktionen/Save-Einheiten, Fehlerpfade, Retry-Semantik und Geheimnisminimierung.
2. **Produktive `event-batch`-Schreibwege gesucht:** Treffer nur noch in lesender Kompatibilität und UI-Typmapping (`ProjectOrchestrationInsightService.cs`, `ProjectOrchestrationTranscriptCompatibility.cs`, `OrchestrationDisplayItems.cs`, `ProjectDetailView.xaml`); kein neuer persistenter technischer Batchprompt.
3. **Drain-Thread-Sicherheit verifiziert:** `OrchestratedAcpSession.DrainUpdates` arbeitet unter `_sync`; das aufzeichnende Testbackend arbeitet unter `lock (sync)`; Copilot-/Devin-Hüllen delegieren auf diese Implementierung. Der Schnittstellenvertrag verlangt die Thread-Sicherheit jetzt ausdrücklich (`IOrchestrationAgentBackend.cs:22-61`).
4. **Schema-/Migrationsnachweis:** Die Migration ist additiv/nullable. In den E2E-App-Logs wurde `Applying migration '20261225223803_AddOrchestrationTranscriptConsolidation'` wiederholt erfolgreich angewendet; die betroffenen Testdatenbanken starteten danach fehlerfrei.
5. **Paket-/Abhängigkeitsdiff:** keine `.csproj`-, `.props`- oder `.targets`-Änderung; keine neue Abhängigkeit.
6. **Format:** `dotnet format Softwareschmiede.slnx --verify-no-changes` wurde vor den letzten Teständerungen mit Exit 0 ausgeführt und wird final erneut ausgeführt.

## Bewertung der zentralen Produktivänderungen

### `ProjectOrchestrationTranscriptTurnBuffer`

- Der Puffer trennt destruktives Backend-Entnehmen von durablem Commit korrekt: Ein Drain geht zuerst in den speicherinternen Puffer; erst nach erfolgreichem `SaveChanges` entfernt `CommitWrite` genau die Snapshot-Update-Ids. Ein SQLite-Fehler erzeugt daher weder verlorene Fragmente noch doppelte Anhänge.
- Die Arbeitskopie verhindert, dass ein halb geschriebener Zustand den Wiederholversuch verfälscht. Bereits persistierte Zeilen werden über ihre Row-Id gezielt aktualisiert; neue Zeilen erhalten eine monotone Sequence.
- Streaming-Text wird nur innerhalb ununterbrochener gleichartiger Läufe konsolidiert. Nicht-textuelle Updates schließen die Gruppe fachlich ab. Der Session-Wechsel bricht die Gruppe ebenfalls — ein später hinzugefügter Schutz gegen versehentliche sessionübergreifende Textvermischung.
- Werkzeugaktualisierungen werden über die echte ToolCall-ID zusammengeführt. Es wird keine Korrelation aus Zeitnähe geraten.

### `ProjectOrchestrationSessionHost`

- Die Persistenz läuft während eines Turns asynchron in kleinen gebündelten Abständen und bleibt am Turn-Ende final verbindlich. Dadurch entstehen zeitnahe durable Teilkarten, ohne pro Token eine SQLite-Schreiboperation zu erzwingen.
- `_transcriptPersistenceGate` serialisiert alle Sequence-vergebenden Schreibpfade (`PersistTranscriptSnapshotAsync`, `RecordTranscriptAsync`, `RecordEventTranscriptsAsync`). Das ist erforderlich, weil die Sequence jeweils als MAX+1 gelesen wird und der gefilterte Unique-Index sonst eine nebenläufige Fehvergabe in einen Zustellfehler verwandeln könnte.
- Der Pump beobachtet eigene Fehler, verwirft den Puffer aber nicht; der finale Drain macht dauerhafte Persistenzfehler weiterhin an der fachlichen Quittierung sichtbar.
- Der technische Initialprompt wird weiterhin unverändert an den Agenten gesendet, aber nicht mehr als Verlaufstext persistiert. Die kuratierten Systemhinweise benennen Start, Wiederaufnahme oder kontrollierten Neuaufbau.
- Die bestehende Batch-Recovery bleibt unverändert: Erst nach erfolgreichem Turn und Persistenz werden Batches abgeschlossen; Fehler setzen sie weiterhin zurück.

### Ereignis- und Kompatibilitätslesung

- `ProjectOrchestrationEventTranscriptCurator` verwendet eine kleine Allowlist und fällt bei beschädigtem JSON nicht auf Rohpayload zurück. Das ist die sicherere Richtung: lieber eine neutrale Zeile als ein versehentlich exponierter Prompt-/Payload-Text.
- `ProjectOrchestrationTranscriptCompatibility` verändert keine Originalzeilen. Die Klone sind ausdrücklich nur Lesefassung. Alte `event-batch`-Zeilen werden nicht als technische Prompts gezeigt, selbst wenn die zugehörigen Ereignisse nicht mehr auflösbar sind.
- Die Reihenfolge der neuen Leseschicht nutzt die durable Sequence als Tiebreaker gleicher Zeitstempel; alte NULL-Sequenzen bleiben bewusst hinter der bisherigen Timestamp/Id-Ordnung und werden nicht uminterpretiert.

### UI- und Lokalisierungsänderung

- Der neue Typ `event` ist nur eine minimale Typkompatibilität der vorhandenen Timeline, keine zweite Chatimplementierung.
- Deutsche und englische Ressource sind ergänzt; die Farbgebung nutzt die vorhandene Ereignisbatch-Farbe. Dadurch bleibt der Alttyp `event-batch` kompatibel und der neue Typ visuell konsistent.

## Während der Implementierungs-/Review-Schleife gefundene und behobene Befunde

1. **Sequence-Allokationsrace:** Die drei Schreibpfade vergaben Sequence jeweils per MAX+1. Ohne gemeinsame Serialisierung hätten der In-turn-Pump und Host-Eingangszeilen bei SQLite-Lock-Konkurrenz denselben Maximalstand lesen können; der neue gefilterte Unique-Index hätte den Fehler erst beim Save sichtbar gemacht. Behoben durch `_transcriptPersistenceGate` um alle drei Pfade.
2. **Session-Grenze bei Textkonsolidierung:** Die erste Pufferfassung brach eine aktive Textzeile nur bei EntryType-Wechsel, nicht bei SessionId-Wechsel. Behoben; ein Sessionwechsel beginnt zwingend eine neue Zeile.
3. **E2E-Fixture prüfte rohe EventKeys im sichtbaren Verlauf:** Das widersprach der kuratierten Datenquelle, weil interne EventKeys als CorrelationId, nicht als Rohtext, geführt werden. Die konsolidierte UI-Abnahme nutzt jetzt eine realistische normalisierte Payload mit referenziertem Titel/Repository/Auslöser und prüft dadurch die sichtbare Kuratierung statt eines technischen Prompt-Inhalts.

## Verbleibende, bewusst akzeptierte Grenzen

- Der Pump ist zeitnah, aber nicht tokenweise synchron. Ein harter Prozessverlust unmittelbar zwischen Drain und Save kann die noch nicht entnommenen speicherinternen Backend-Benachrichtigungen nicht rekonstruieren. Das ist die im Plan dokumentierte Grenze des destruktiven Backend-Drain-Vertrags; normale Turn-Enden und kontrollierte Fehler besitzen dagegen den finalen Drain.
- Der gefilterte Unique-Index schützt neue Sequenzen datenbankseitig. Er kann historische NULL-Zeilen nicht nachträglich ordnen; das ist bewusst nicht Ziel der nicht-destruktiven Migration.
- Einzelne lange Agenten- oder Gedankennachrichten werden weiterhin als eine zusammenhängende Karte fortgeschrieben, solange das Protokoll keine explizite Nachrichtengrenze zwischen ihnen liefert. Eine künstliche Grenze aus Zeitverzögerung wurde bewusst nicht erfunden.

Offene Code-Befunde: keine.
