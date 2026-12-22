# Umsetzungsplan — Schritt 7: Orchestrierer-Batching

Erstellt: 2026-12-22. Eingaben: `requirement.md`, `inventory.md` inkl. Detaildokument, Projektplan Schritt 7.

## Scope-Klärung

**Verarbeitungseinheit:** Clientseitige Orchestrierung (`src/Softwareschmiede`). Kein Server-, Protokoll- oder UI-Umbau.

**Auslösende Ereignisse und Wirkung:**

1. Ein smartes SCM-Ereignis wird durable ingestiert und der Projekt-Host wird geweckt.
2. Vor der ersten Batchbildung frischer Ereignisse wartet der Host höchstens ein kurzes, fest begrenztes Sammelfenster. Währenddessen eintreffende weitere Ereignisse desselben Projekts landen im selben anschließenden Batch.
3. Ein Benutzer-Zwischenprompt wird bei jeder erneuten Bewertung weiterhin vor jedem Ereignisbatch zugestellt und nicht vom Fenster zurückgehalten.
4. Nach Ablauf des Fensters bleibt der bisherige Batch-Lifecycle unverändert: durable Batchbildung, sequenzierte Zustellung, Quittierung am Turn-Ende, Abschluss bzw. Recovery.

**Umgang mit noch nicht vorhandenen Objekten:** Keine neuen persistenten Objekte oder Schemafelder. Das Fenster ist eine flüchtige Laufzeitverzögerung vor der bestehenden durable Batchbildung. Bei App-Neustart, Pause, Pluginwechsel oder kontrolliertem Abschluss bleiben alle Ereignisse im durable Speicher und folgen den bestehenden Wiederherstellungspfaden.

### Scope-Ausschlüsse

| Ausschluss | Begründung | Status |
|------------|-----------|--------|
| Keine neue Batching-UI und keine Anwender-Benachrichtigung | Projektplan Schritt 7 grenzt „zusammengefasst gemeldet“ ausdrücklich auf Orchestrierer-Batching ein | bestätigt durch verbindliche Auftragsvorgabe 2026-12-22 |
| Keine Änderung von Pull-Takt, Pull-Protokoll oder Server | Der clientseitige Engpass liegt im Zeitpunkt der Host-Zustellung; Schritt 7 ist bewusst klein | bestätigt durch verbindliche Auftragsvorgabe 2026-12-22 |
| Keine Verzögerung oder Repriorisierung von Zwischenprompts | Schritt 1 ist gemergt und hat Vorrang; der Schritt darf nur deren bestehende Priorität schützen | bestätigt durch verbindliche Auftragsvorgabe 2026-12-22 |
| Keine UI-/FlaUI-E2E-Neuabnahme | Keine Oberflächenänderung und kein neuer Benutzerfluss | bestätigt durch Scope der Anforderung 2026-12-22 |

## Offene Punkte

Keine.

## Produktive Designfestlegung: festes Sammelfenster von 2 Sekunden

**Entscheidung:** Der produktive Standard ist ein **festes, nicht gleitendes Sammelfenster von 2 Sekunden**, verankert am durable gespeicherten `IngestedUtc` des ältesten frischen Pending-Ereignisses des Projekts.

**Begründung:**

- Der Pull-Takt beträgt 60 Sekunden. Zwei Sekunden entsprechen nur ca. 3,3 % dieses Takts und sind für eine ohnehin asynchrone Hintergrundautomatisierung nicht nennenswert spürbar.
- Gleichzeitig ist der Wert groß genug, mehrere unmittelbar aufeinanderfolgende clientseitige Aufnahmeschritte eines typischen Pull-Bursts (Claim → Ingestion → Endmeldung → nächster Auftrag) einzusammeln; Netzschwankungen einzelner weniger Hundert Millisekunden schlagen nicht sofort durch.
- Das Fenster ist **fest statt gleitend**: Es startet nicht bei jedem neuen Ereignis erneut. Selbst ein dauerhafter Ereignisstrom verzögert die erste Zustellung deshalb niemals über zwei Sekunden hinaus; nachfolgende Ereignisse werden in sequenzgetreuen Folgebatches verarbeitet.
- Bereits ältere vorgehaltene Ereignisse (`IngestedUtc` älter als das Fenster), Recovery-Ereignisse und der kontrollierte Abschluss werden **nicht zusätzlich** verzögert. Ein Backlog aus Pause/Neustart/Watchdog wird daher sofort verarbeitet.
- Der Wert liegt weit unter allen sicherheitsrelevanten Fristen aus Schritt 4 (Turn-Timeout im Minutenbereich, Watchdog-Takt 60 s) und verändert diese Fristen nicht.

Diese Festlegung ist eine kleine, reversible Produktionsabwägung innerhalb der ausdrücklich vom Auftrag erlaubten Bandbreite „kurz und begrenzt im Sekundenbereich“. Eine Eskalation ist nicht erforderlich, weil keine neue Nutzererwartung ausgeschlossen und keine spürbare fachliche Verzögerung eingeführt wird.

## Arbeitspakete

### AP1 — Pending-Snapshot für die Fensterentscheidung

`ProjectOrchestrationEventStore` erhält eine kleine lesende Abfrage (z. B. `GetPendingBatchingSnapshotAsync`), die für ein Projekt unter denselben Bedingungen wie die Batchbildung liefert:

- Anzahl aktuell zustellbarer Pending-Ereignisse,
- `IngestedUtc` des ältesten zustellbaren Pending-Ereignisses,
- Berücksichtigung von `recoveryOnly` im kontrollierten Abschluss.

Die Abfrage verändert keinen Status und keine Sequenz. Die eigentliche Batchbildung (`CreateDeliveryBatchAsync`) bleibt unverändert die einzige zustandsverändernde Stelle.

### AP2 — Unterbrechbares, fest verankertes Sammelfenster im Host

`ProjectOrchestrationSessionHost` erhält eine injizierbare `eventBatchCollectionWindow` mit produktivem Standard von 2 Sekunden. In `PrepareNextDeliveryAsync` gilt vor `CreateDeliveryBatchAsync`:

1. Pause, Schalter, Regelwerk, Session-Vertragswechsel und insbesondere die **Zwischenprompt-Zustellung** bleiben in der bestehenden Reihenfolge vorangestellt.
2. Im kontrollierten Abschluss (`recoveryOnly`) wird nicht gewartet.
3. Liegt kein Pending-Ereignis vor, endet die Vorbereitung wie bisher ohne Batch.
4. Ist die Anzahl bereits mindestens 32 oder ist das älteste Pending-Ereignis älter als das Fenster, wird sofort gebündelt (voller/alter Backlog ohne künstliche Zusatzverzögerung).
5. Andernfalls wartet der Host höchstens bis `oldest.IngestedUtc + 2 s`. Das Warten erfolgt abbruch- und weckempfindlich über das bestehende `_wake`-Semaphor bzw. das Schleifen-Abbruchtoken — niemals als blindes vollständiges `Task.Delay`.
6. Jede Weckung führt zu einer erneuten vollständigen Bewertung von `PrepareNextDeliveryAsync`. Dadurch werden neu eingetroffene Zwischenprompts sofort wieder vorrangig behandelt. Auch das Ende des Wartens führt zunächst zu einer finalen erneuten Bewertung, damit selbst ein unmittelbar am Fensterende eingereihter Zwischenprompt nicht hinter den Batch fallen kann; erst diese Bewertung gibt die Batchbildung bei überschrittener Deadline frei. Die Deadline wird dabei **nicht** neu gesetzt, sondern weiterhin vom ältesten Pending-Ereignis durable abgeleitet; das Fenster kann nicht gleiten.
7. Nach dieser finalen Bewertung wird `CreateDeliveryBatchAsync` aufgerufen. Alle dann Pending befindlichen Ereignisse — auch die während des Fensters eingetroffenen — werden von der bestehenden Batchlogik unter 32/1-MiB- und Sequenzregeln gebündelt.
8. Während des Wartens meldet der Host eine verständliche Aktivität wie „Sammelt Ereignisse für gemeinsame Zustellung“. Es wird weder ein Turn noch eine Session-Etablierung begonnen oder künstlich als blockiert markiert; die Watchdog-Kriterien aus Schritt 4 bleiben unverändert und greifen nicht.

### AP3 — Manager-/Testinjektion ohne Produktivkonfiguration

- `ProjectOrchestrationSessionManager` erhält einen optionalen Parameter für die Fensterdauer und reicht ihn an neu erzeugte Hosts durch. Der produktive Aufruf in `App.xaml.cs` bleibt ohne expliziten Wert; damit gilt der Host-Standard von 2 Sekunden. Es entsteht keine neue Anwenderkonfiguration.
- `OrchestrationSessionHarness` erhält dieselbe optionale Injektion. Bestehende Tests können ein Null-/Zero-Fenster verwenden, damit die Suite nicht unnötig zwei Sekunden pro Zustellung verlängert wird; die neuen AK-Tests setzen gezielt kurze positive Fenster.

### AP4 — AK1-Diagnosetest

Neuer reproduzierender Test in `ProjectOrchestrationSessionHostTests`:

- Das Harness erhält ausdrücklich ein Fenster von `TimeSpan.Zero` und bildet damit kontrolliert die alte, rein verfügbarkeitsgetriebene Betriebsweise ab.
- Das erste Ereignis wird ingestiert und benachrichtigt; der Test wartet, bis es durable als zugestellt/verarbeitet erkennbar ist. Erst dann wird das zweite Ereignis ingestiert.
- Erwartung: Der erste Batch-Prompt enthält nur das erste Ereignis, das zweite erscheint in einem späteren getrennten Batch-Prompt. Damit ist der bisherige Normalbefund „Batch der Größe 1“ deterministisch und ohne Rückfall auf alten Produktivcode belegt.

### AP5 — AK2/AK3-Verhaltens- und Regressionstests

Neue bzw. erweiterte Host-Tests:

1. **Kurzfolge-Batching:** Erstes Ereignis ingestieren und benachrichtigen; innerhalb eines kurzen positiven Testfensters zweites/drittes Ereignis ingestieren. Nach dem Fenster existiert genau ein Batch-Prompt mit allen Ereignissen; die Ereignisse werden gemeinsam abgeschlossen.
2. **Fenster ist begrenzt:** Die erste Zustellung erfolgt innerhalb eines testseitig großzügig gewählten Timeout deutlich unterhalb der bestehenden Turn-/Watchdog-Fristen; zusätzlich belegt der positive Test die Wartezeit näherungsweise durch „kein Batch-Prompt vor Ablauf eines kurzen Sicherheitsabstands“ ohne harte Millisekunden-Flakiness.
3. **Zwischenprompt-Vorrang:** Ein während des Fensters eingehender Zwischenprompt wird vor dem Ereignisbatch zugestellt; der Batch folgt danach. Das ist der gezielte Regressionstest gegen ein blockierendes Sammel-`Delay`.
4. **Backlog/Recovery bleibt unverzögert:** Bereits vor der Benachrichtigung vorliegende mehrere Ereignisse werden weiterhin gemeinsam gebündelt; Recovery/kontrollierter Abschluss wird durch die bestehenden Tests weiter abgesichert.
5. **Bestehende Regressionssuiten bleiben verbindlich:** Store-Tests (Dedupe/Sequenz/32/1 MiB), Composer-Tests (Boundary/Injection/Regelwerk-vor-Daten) und Host-Tests (Turn-Sequenzierung, Recovery, Pause) müssen ohne inhaltliche Abschwächung bestehen.

### AP6 — Dokumentation und Nachweis

- Nachweisdokument unter `docs/projects/projekt-ereignisverarbeitung/schritt-7-nachweis/` mit Befund, Fensterfestlegung, Testbefehlen und echten Testzahlen.
- Hilfe-/Release-Dokumentation nur soweit bestehende Orchestrierungsdokumente das Laufzeitverhalten beschreiben; keine UI-Dokumentation, weil keine Oberfläche entsteht.
- `docs/features/projekt-ereignisverarbeitung-schritt-7-batching/todo.md` fortschreiben. Das Feature-Verzeichnis wird in diesem Teilauftrag ausdrücklich **nicht** gelöscht.

## Akzeptanzszenarien (überprüfbar)

**AS1 — AK1-Diagnose (alte verfügbarkeitsgetriebene Betriebsweise):** Mit Fenster `Zero` wird das erste Ereignis zugestellt, bevor das zweite ingestiert wird. Der erste Batch-Prompt enthält ausschließlich das erste Ereignis; das zweite bildet einen Folgebatch. Nachweis: automatisierter Host-Test.

**AS2 — Happy Path Kurzfolge (AK2):** Mehrere Ereignisse eines Projekts werden innerhalb des positiven Testfensters nacheinander durable aufgenommen. Der Orchestrierer erhält genau einen gemeinsamen Batch-Prompt, der alle EventKeys in lokaler Sequenzreihenfolge enthält. Nachweis: automatisierter Host-Test über die aufgezeichneten Prompts des Fake-ACP-Backends.

**AS3 — Bereits vorgehaltene Ereignisse (AK2):** Mehrere Ereignisse liegen vor der Host-Benachrichtigung bereits durable vor. Sie erreichen den Orchestrieren wie bisher gemeinsam in einem Batch; die neue Fensterlogik ändert diese Fähigkeit nicht. Nachweis: bestehender Test `Session_ShouldDeliverMultipleEvents_AsSingleBatchPrompt` bleibt grün.

**AS4 — Zwischenprompt-Priorität (AK3/Leitplanke):** Während das Ereignis-Sammelfenster wartet, wird ein Benutzer-Zwischenprompt durable eingereiht. Die nächste Bewertung liefert zuerst den Zwischenprompt; erst danach wird der Ereignisbatch zugestellt. Nachweis: automatisierter Host-Test.

**AS5 — Keine unbegrenzte Verzögerung (AK3):** Ein einzelnes frisches Ereignis wird spätestens nach dem festen Testfenster zugestellt, auch wenn kein zweites Ereignis eintrifft. Ein alter Backlog oder Recovery-Stand wartet nicht zusätzlich. Nachweis: Host-Test mit positivem Kurzfenster plus bestehenden Recovery-/Restart-Tests.

**AS6 — Grenzen und Sicherheitsvertrag unverändert (AK3):** Mehr als 32 Ereignisse bzw. das 1-MiB-Budget erzeugen weiterhin mehrere sequenzgetreue Batches; Boundary-Marker sind frisch und schließen die unvertrauenswürdigen Daten ein; das Regelwerk steht vor den Daten. Nachweis: bestehende Host-, Store- und Composer-Tests ohne Abschwächung.

**Wiederaufnahmewege:** App-Neustart, Pause, Pluginwechsel, kontrollierter Abschluss und Watchdog-Rescan nutzen unverändert den durable Pending-Stand. Da das Fenster vor der Batchbildung liegt und keinen Status verändert, kann es selbst keinen Verlust erzeugen; Abbruchtokens beenden es in diesen Pfaden sofort.

## Testplan

- Voller Build vor den Tests (`dotnet build Softwareschmiede.slnx`), niemals `--no-build`.
- Stabile Lane synchron und nicht im Hintergrund:
  `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`
- Fokussierte Vorabtests während der Implementierung sind erlaubt, ebenfalls synchron und mit vollem Build davor; sie ersetzen nicht die stabile Lane.
- Format-Gate: `dotnet format Softwareschmiede.slnx --verify-no-changes` muss sauber sein.
- Reale End-to-End-Abnahme: Für diesen Schritt nicht erforderlich, weil weder UI/CLI noch externe Schnittstelle noch ein neuer persistenter Benutzerfluss entsteht. Der Nachweis erfolgt über die Host-Integrationstests mit echtem Loopback-MCP-Server und ehrlicher ACP-Semantik des Fake-Backends. Diese Begründung wird in `test-results.md` dokumentiert.

## Querschnittsliste

- `ProjectOrchestrationSessionHost.PrepareNextDeliveryAsync` und sein Aufruf in `DeliverPendingEventsAsync` — zentraler Eingriffspunkt.
- `ProjectOrchestrationSessionHost`-Konstruktor und `ProjectOrchestrationSessionManager.CreateHost` — Durchreichen der Fensterdauer.
- Alle testseitigen Direktkonstruktionen des Managers — optionaler Parameter am Ende, damit vorhandene Aufrufe kompilieren.
- `ProjectOrchestrationEventStore.CreateDeliveryBatchAsync` — bleibt fachlich unverändert; neue Snapshot-Abfrage darf deren Grenzen nicht duplizieren oder aufweichen.
- `OrchestrationPromptComposer.BuildBatchPrompt` — keine Änderung; Regression über bestehende Composer-Tests.
- Watchdog/Recovery-Supervisor — keine Codeänderung erwartet; Interaktion wird über bestehende Host-Continuity-Tests mitbewacht.
