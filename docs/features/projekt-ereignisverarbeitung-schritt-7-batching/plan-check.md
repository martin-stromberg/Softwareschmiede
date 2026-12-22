# Plan-Kreuzverhör — Schritt 7: Orchestrierer-Batching

Geprüft: 2026-12-22 gegen `requirement.md`, `inventory.md` inkl. Detaildokument und `plan.md`.
Hinweis: Diese Prüfung wurde vom Lifecycle-Orchestrator selbst durchgeführt (dokumentierte Abweichung — keine Subagenten-Startfähigkeit in dieser Umgebung); die unabhängige Nachprüfung erfolgt durch die vom Hauptagenten orchestrierten Reviews.

**Status: Plan vollständig**

## Prüffragen und Befunde

### 1. Deckt der Plan jedes Akzeptanzkriterium ab?

- **AK1 → AP4/AS1:** Der Diagnosetest nutzt ein explizit injiziertes `TimeSpan.Zero`-Fenster und erzwingt durch das Warten auf die durable Zustellung des ersten Ereignisses die alte Auslöseordnung deterministisch. Das ist ein ehrlicher Reproduktionstest der verfügbarkeitsgetriebenen Betriebsweise, ohne dass fehlschlagender Altcode im Branch verbleiben müsste. **Gedeckt.**
- **AK2 → AP2/AP5/AS2/AS3:** Frische Kurzfolge-Ereignisse werden bis zu einer festen Deadline gesammelt; bereits vorgehaltene Ereignisse nutzen weiterhin die vorhandene Batchbildung. **Gedeckt.**
- **AK3 → AP2/AP5/AS4–AS6:** Zwischenprompt-Priorität, Begrenzung, Backlog-/Recovery-Verhalten, 32/1-MiB-Grenzen, Dedupe/Sequenz und Boundary-Vertrag sind jeweils benannten Tests zugeordnet. **Gedeckt.**

### 2. Ist die 2-Sekunden-Festlegung vertretbar?

Ja, innerhalb der Auftragsleitplanke. Der Wert ist konkret, kurz gegenüber dem 60-s-Pull-Takt, fest statt gleitend und dadurch strikt begrenzt. Er verzögert ein echtes Einzelereignis um maximal zwei Sekunden — in einer minütlich asynchronen Hintergrundverarbeitung ist das keine nennenswerte produktive Verzögerung. Die Alternative eines längeren Fensters würde die Trefferquote nur marginal erhöhen, aber die Verzögerung spürbarer machen; ein kürzeres Fenster unter einer Sekunde liefe Gefahr, bereits normale HTTP-/DB-Latenz zwischen zwei Aufnahmen nicht mehr abzudecken. Die Abwägung ist im Plan ehrlich dokumentiert; eine Eskalation ist nicht erforderlich, weil der Auftrag diese Festlegung ausdrücklich delegiert.

### 3. Kann das Fenster gleiten oder Ereignisse unbegrenzt zurückhalten?

Nein, sofern es exakt wie geplant am `IngestedUtc` des ältesten Pending-Ereignisses verankert wird. Neue Ereignisse verlängern die Deadline nicht; sie werden entweder bis zum selben Deadline-Zeitpunkt eingesammelt oder bilden einen Folgebatch. Das verhindert sowohl Sliding-Window-Verzögerung als auch Verlust: Bis zur Batchbildung ändert das Fenster keinerlei durable Status, und nach der Batchbildung gilt der bestehende quittierungsbasierte Lifecycle.

### 4. Ist die Zwischenprompt-Priorität wirklich geschützt?

Der Plan verlangt ein weckempfindliches Warten mit erneuter vollständiger Bewertung statt eines blinden `Task.Delay`. Das ist notwendig und hinreichend: `_wake` wird auch bei `NotifyUserPromptEnqueuedAsync` ausgelöst; die erneute Bewertung erreicht `TryDeliverNextUserPromptAsync` vor der Batchbildung. Auch der Zeitablauf selbst führt zunächst zu einer finalen Bewertung statt unmittelbar zur Batchbildung, damit ein unmittelbar am Fensterende durable eingereihter Zwischenprompt nicht hinter den Batch fallen kann. Der geplante Test AS4 ist der entscheidende Regressionstest. Ohne diese Implementierungsform wäre der Plan nicht erfüllt — daher ist sie als verbindlicher Punkt in AP2 festgehalten.

### 5. Watchdog-/Turn-Timeout-Interaktion

Das Warten liegt nach `EnsureSessionAsync`, aber vor `DeliverBatchAsync`; es ist weder ein Agenten-Turn noch eine Session-Etablierung. Der Watchdog prüft nur `CurrentTurnElapsed` und `CurrentSessionEstablishmentElapsed` (`ProjectOrchestrationSessionManager.cs`, Zeilen 900–918). Der Host bleibt lebendig und fehlerfrei; die Eskalationslogik für Dauerfehler betrachtet ihn daher nicht als unhealthy. Ein pending-Rescan kann das Semaphor zusätzlich wecken, führt aber nur zu einer erneuten Bewertung mit unveränderter Deadline. **Kein Konflikt.**

### 6. Backlog-, Recovery- und Abschlussverhalten

Der Plan verzichtet bei `recoveryOnly`, vollem Batch und altem Backlog auf Warten. Das ist wichtig, damit App-Neustarts, Pausenenden oder Watchdog-Rescans nicht künstlich verzögert werden. Ein altem Backlog hinzukommendes frisches Ereignis kann noch in denselben unmittelbar gebildeten Batch fallen, wenn die Batchbildung noch nicht erfolgt ist; das ist sequenz- und verlusttechnisch zulässig und verschlechtert die bestehende Semantik nicht.

### 7. Grenzen und Sicherheitsvertrag

Die Snapshot-Abfrage ist rein lesend; `CreateDeliveryBatchAsync` bleibt die einzige zustandsverändernde Stelle. Dadurch werden 32/1-MiB, Eigenbatch bei übergroßem erstem Ereignis, lokale Sequenz und Dedupe nicht dupliziert oder ausgehebelt. `BuildBatchPrompt` wird nicht verändert; die Schritt-6-Anforderung „Regelwerk vor unvertrauenswürdigen Daten“ bleibt damit strukturell erhalten und durch bestehende Tests abgesichert.

### 8. Testbedarf und Nachweisniveau

Die geplanten Tests sind lokale Integrationstests mit echter SQLite-Persistenz, echtem Loopback-MCP-Server und ACP-ehrlichem Fake-Backend. Das ist für diese interne Host-Zustelllogik ein belastbares Nachweisniveau. Eine FlaUI-/UI-E2E-Abnahme ist nicht erforderlich, weil kein Benutzerfluss entsteht; die Begründung ist im Plan explizit verankert. Die Anforderung verlangt synchronen vollständigen Build, stabile Lane und Format-Gate — alle sind benannt.

### 9. Verbleibende Risiken, die der Plan bewusst akzeptiert

- Ein Netzwerk-/Ingestionsabstand von mehr als zwei Sekunden kann weiterhin zwei getrennte Batches erzeugen. Das verletzt AK2 nicht, weil die Anforderung ein kurzes begrenztes Fenster ausdrücklich zulässt und keine unbegrenzte Vollständigkeitsgarantie über beliebig große Zeitabstände fordert.
- Die Deadline nutzt die durable `IngestedUtc`-Wanduhr. Eine extreme Systemzeitkorrektur könnte das Fenster verkürzen oder verlängern; sie erzeugt keinen Verlust und ist gegenüber der Komplexität einer zusätzlichen monotonen durable Zeitquelle hier vertretbar. Der sicherheitskritische Watchdog verwendet weiterhin monotone Zeitstempel und bleibt davon unberührt.

## Ergebnis

Der Plan deckt AK1–AK3 vollständig und prüfbar ab, wählt den geforderten konkreten Sammelfenster-Wert mit nachvollziehbarer Begründung, schützt Zwischenprompts und Watchdog-Semantik und lässt die bestehenden Sicherheitsgrenzen unverändert. Keine offenen Punkte.
