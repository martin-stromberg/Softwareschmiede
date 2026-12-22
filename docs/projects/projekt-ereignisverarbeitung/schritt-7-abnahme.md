# Abnahme — Entwicklungsschritt 7: Orchestrierer-Batching — alle anstehenden Ereignisse erreichen den Orchestrierer gesammelt

**Abnahmerunde:** 1 (erster Schritt ohne mittlere/höhere Befunde — daher keine Iteration vor der Abnahme; die 7 niedrigen Code-Befunde und 1 Usability-Nitpick werden hier einzeln abnahmebewertet)
**Prüfgegenstand:** Branch `projekt-ereignisverarbeitung-schritt-7-batching`, HEAD `4c3d54a50254547490d45cd6704347f2c9a85696` (verifiziert per `git rev-parse HEAD` — exakt der vorgegebene Stand)
**Prüfart:** Statische Code-Prüfung des vollständigen Diffs (`a1e09241..HEAD`) am finalen Stand, vollständige inhaltliche Lektüre aller sechs neuen Tests, stichprobenartige Gegenproben der Interaktionen mit Schritt 1/4/6 am Produktivcode (nicht nur auf Reviews gestützt), Bewertung der unabhängigen Test-Verifikation (`test-results-verification.md`: 3915/0/3/3918 eigenständig reproduziert, Exit-Code 0). Kein eigener Lane-Nachlauf — die Zahlen sind bereits unabhängig reproduziert; eine dritte Wiederholung hätte keinen Informationsgewinn.

## Gesamturteil

**Abgenommen** — mit dokumentierten Residuen, die ausdrücklich keine Abnahmeblocker sind (Abschnitt 4). Alle drei Akzeptanzkriterien sind am realen finalen Code erfüllt. Die Kernkonstruktion — feste, am durable Aufnahmezeitpunkt verankerte, nicht gleitende Deadline; Weckempfindlichkeit ohne vorzeitige Batchfreigabe — ist korrekt implementiert und in den zentralen Punkten testbelegt. Keiner der sieben niedrigen Befunde und kein Usability-Nitpick ist einzeln oder in Summe abnahmerelevant; die Begründungen stehen in Abschnitt 4.

---

## 1. Verdikte zu den Akzeptanzkriterien

### AK1 — Diagnose mit reproduzierendem Test belegt — **erfüllt**

Das AK verlangt: „verfügbarkeitsgetriebene Batchbildung führt im Normalbetrieb zu Einzelzustellungen (Batch der Größe 1)" — mit reproduzierendem Test belegt.

- Der Test `Session_AvailabilityDrivenBatching_ShouldDeliverFirstEvent_AsSingleEventBatch` (`src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationSessionHostTests.cs:73`) ist vollständig gelesen und **substanziell, kein Schein-Assert**: Er treibt die reale Kette Harness → Manager → Host → SQLite-durable Ingestion → Fake-ACP-Backend, wartet den tatsächlich im Backend sichtbaren ersten Batch-Prompt ab, bevor das zweite Ereignis überhaupt durable existiert, und behauptet dann zwei getrennte Batches mit exklusiven Inhalten (`batchPrompts[0]` enthält `ev-normalfall-eins` und **nicht** `ev-normalfall-zwei`). Die kausale Behauptung des AK — verfügbarkeitsgetriebene Auslösung erzeugt Einzelzustellungen — ist damit positiv und negativ belegt.
- Die kritische Frage, ob Fenster `TimeSpan.Zero` die Vorgängerversion legitimiert, habe ich selbst am Code geprüft: `WaitForEventBatchCollectionWindowIfNeededAsync` kehrt bei `_eventBatchCollectionWindow <= TimeSpan.Zero` sofort zurück (`ProjectOrchestrationSessionHost.cs:1082-1085`), bevor jede weitere Logik greift — der verbleibende Pfad (Zwischenprompt-FIFO → Schalter → Regelwerk → `CreateDeliveryBatchAsync`) ist die unveränderte Schritt-6-Logik. Die Simulation ist semantisch identisch zur alten Betriebsweise, nicht nur analog.
- Die von B1 benannte Grenze — der Test erzwingt die Reihenfolge deterministisch und belegt den Mechanismus, nicht die reale Häufigkeit im Produktiv-Pull — ist real, trifft aber nicht den AK-Kern: Das AK fordert den Beleg des **Kausalzusammenhangs** (verfügbarkeitsgetrieben ⇒ Einzelzustellung), und genau den liefert der Test. Der Frequenzteil der Diagnose ist inventory-gestützt (`inventory/batching-host-zustellung.md` Abschnitt 1, mit exakten Fundstellen `ScmSmartWorkOrderPullService.cs:394-399` — ich habe die Inventarbehauptung der sofortigen Einzelbenachrichtigung pro Auftrag gegen den Diff-Kontext plausibilisiert), und diese Teilung ist in Plan und Nachweisdokument ehrlich deklariert statt verwischt. Ein echter Race-Test des alten Binärs wäre inhärent nicht reproduzierbar — das AK verlangt ausdrücklich *reproduzierbar*. Das gewählte Vorgehen ist damit die einzige AK-konforme Beweisform.

### AK2 — Mehrfachereignisse in Kurzfolge erreichen den Orchestrierer gemeinsam — **erfüllt**

- Test `Session_ShouldCollectEventsArrivingDuringWindow_IntoSingleBatchPrompt` (`:102`): drei Ereignisse in 80-ms-Folge in ein 700-ms-Fenster; Assertion exakt **ein** Batch-Prompt mit allen drei Eventkeys **und** Sequenzreihenfolge per `IndexOf`-Vergleichen — substanziell, kein Schein-Assert.
- Code-Seite selbst geprüft: Die Deadline wird bei jeder Bewertung frisch als `snapshot.OldestIngestedUtc + Fenster` berechnet (`ProjectOrchestrationSessionHost.cs:1097`); da der älteste Pending-Eintrag sich durch Neueingänge nie verjüngt, ist die Deadline monoton fixiert — **nicht gleitend**, wie das AK verlangt („kurz und begrenzt"). Die Batchbildung erfolgt ausschließlich über die unveränderte transaktionale `CreateDeliveryBatchAsync` nach Ablauf.
- Produktionswirksamkeit: Der Pull benachrichtigt pro Ereignis innerhalb der Burst-Schleife (Inventar `:394-399`), das erste Ereignis eines Bursts öffnet also real das 2-s-Fenster für die Folgeereignisse desselben Pulls. Der produktive Standard ist exakt 2 s (`DefaultEventBatchCollectionWindow`, `:86`), testbelegt (`:251`).

### AK3 — Keine Regression, Fenster kurz und begrenzt, kein Verlust — **erfüllt**

- **Verzögerungsbegrenzung testbelegt in beide Richtungen:** `Session_ShouldDelaySingleFreshEvent_OnlyWithinBoundedCollectionWindow` (`:133`) belegt über durable `DeliveredUtc − IngestedUtc`-Zeitstempel (nicht fragile Prozess-Wallclock) Untergrenze ≥ 350 ms bei 450-ms-Fenster und Obergrenze < 4 s — das Fenster greift reell und ist begrenzt. `Session_ShouldNotDelayAgedPendingEvent_ForCollectionWindow` (`:170`) belegt, dass gealterter Backlog (Recovery/Pause/Neustart) **nicht** erneut verzögert wird.
- **Kein Verlustpfad neu:** Das Fenster mutiert keinen durable Status — der Snapshot `GetPendingBatchingSnapshotAsync` ist rein lesend (`AsNoTracking`, `ProjectOrchestrationEventStore.cs:160-184`, Diff selbst gelesen); bis zur transaktionalen Batchbildung bleibt alles `Pending`. Absturz, Pause oder Abschluss während des Wartens nutzen unverändert den durable Bestand.
- **Dedupe/Sequenz/Größe/Boundary:** `CreateDeliveryBatchAsync` ist im Diff **vollständig unverändert** (kein Diff-Hunk — selbst verifiziert); `OrchestrationPromptComposer` ist im Diff **gar nicht enthalten** (selbst verifiziert: leerer Diff). Boundary-/Injection-Schutz kann durch ein reines Timing-Gate vor der unveränderten Batchbildung definitionsgemäß nicht degradieren. Die bestehenden Store-/Composer-/Host-Regressionstests laufen in der unabhängig reproduzierten Lane 3915/0/3 grün. Einschränkung (B2, siehe Abschnitt 4): Die Bestandstests laufen harnessbedingt mit Fenster Null — der positive Fensterpfad ist durch die vier neuen Tests abgedeckt, die Kombination „positives Fenster × 32er-Split/Boundary" nicht explizit. Das Orthogonalitätsargument habe ich am Code selbst verifiziert und halte es für tragfähig (Abschnitt 4, B2).
- **Voller-Batch-Skip korrekt:** Bei `Count >= 32` wird das Fenster übersprungen (`:1088-1093`) — ein voller Batch wartet nicht künstlich; der 33. Event fällt sequenzgetreu in den Folgebatch.

---

## 2. Skeptische Gegenproben (stichprobenartig selbst am Code verifiziert)

### G1 — Watchdog-Interaktion (Schritt 4) — **bestanden**

- Das Fensterwarten liegt in `PrepareNextDeliveryAsync` **vor** jeder Batchbildung und damit außerhalb jedes Turns. Die Turn-Zeitmessung beruht auf monotonen Stopwatch-Stempeln (`_turnStartedTimestamp`, gesetzt ausschließlich in `:1391` beim Turn-Start; `CurrentTurnElapsed` via `Stopwatch.GetElapsedTime` `:224`, ebenso `CurrentSessionEstablishmentElapsed` `:236`) — beide sind während des Fensterwartens `null`, der harte Backstop `AbortTurnBlockedHosts` kann einen wartenden Host nicht als blockiert einstufen. Selbst gegengeprüft: Es gibt im Diff **keine** neue Schreibstelle an den Turn-Timestamps.
- Kein Parallelzustellungsrisiko: Das Fenster ist hostinterner Zustand der einen, registry-serialisierten Host-Instanz je Projekt; der Rescan kann höchstens wecken, und Weckungen erzeugen nach dem verifizierten Design nur Neubewertungen, niemals Zustellungen.

### G2 — Zwischenprompt-Vorrang (Schritt 1) — **bestanden, verstärkt statt aufgeweicht**

- Die Wake-Race-Konstruktion ist die stärkste Stelle der Implementierung, selbst nachvollzogen: `_wake.WaitAsync(remaining, ct)` (`:1104`) kehrt bei jeder Weckung vorzeitig zurück, die Methode gibt dann `false` zurück, und die äußere Schleife beginnt über `preparation.RetryPreparation → continue` (`:809-812`) die **vollständige** Vorbereitung erneut — inklusive der vorrangigen Zwischenprompt-FIFO-Prüfung (`:945-952`). Batchfreigabe erfolgt ausschließlich auf dem Zeitpfad (`remaining <= 0`), **niemals** auf dem Weckpfad. Ein eintreffendes Ereignis oder ein Zwischenprompt kann die Zustellung damit weder vorzeitig auslösen noch hinter den Batch fallen. Der Doc-Kommentar (`:1056-1071`) beschreibt exakt das implementierte Verhalten.
- Zusätzlich verstärkt: Projekt-Schalter und Regelwerkslage werden bei **jeder** Neubewertung erneut geprüft — selbst eine Deaktivierung *während* des Fensterwartens verhindert die Batchbildung noch rechtzeitig. Das ist eine leichte Verstärkung der Schritt-1-Schalterwirksamkeit.
- Testbeleg `Session_ShouldDeliverUserPromptBeforeEventBatch_WhenPromptArrivesDuringCollectionWindow` (`:215`): vergleicht die tatsächliche Backend-Prompt**reihenfolge** (Index-Vergleich), nicht nur Statuswerte — substanziell. Methodische Grenze siehe B6.

### G3 — Boundary-Platzierung und Injection-Schutz (Schritt 6) — **bestanden**

Der Composer-Diff ist leer (selbst verifiziert). Regelwerk-vor-Daten-Platzierung, frische Boundary-Paare je Batch und die untrusted-Kennzeichnung sind bitidentisch zum abgenommenen Schritt-6-Stand. Die Batch-Prompts entstehen nach demselben Vertrag, nur zeitlich anders geclustert. Der erste im Diff sichtbare Host-Test (`:60-67` des Testfiles) behauptet weiterhin `BEGIN_UNTRUSTED_EVENT_DATA`-Platzierung im Batch-Prompt — grün in der Lane.

### G4 — Verlustfreiheit unter Abbruch/Pause/Abschluss — **bestanden**

- `recoveryOnly`-Frührückkehr (`:1082-1085`): Im kontrollierten Abschluss wird das Fenster vollständig übersprungen — korrekt, denn dort werden ohnehin nur recovery-markierte Altereignisse gebündelt; ein Sammelfenster hätte keine Funktion und würde den Abschluss nur verzögern.
- Negativ-Fenster-Validierung im Konstruktor (`:185-186`) verhindert stillschweigend deaktivierte oder inverse Fenster; produktiv gibt es keinen neuen Konfigurationsknopf (Host-Standard 2 s) — entspricht der Projektregel „keine Anwenderkonfiguration ohne Not".
- Kein Busy-Loop: Das Warten blockiert bis zu `remaining` im Semaphor; die Neubewertung nach Timeout ist ein einmaliger Zusatzdurchlauf, keine Schleife (die Rückgabe von `WaitAsync` wird bewusst verworfen und immer `false` zurückgegeben — beide Pfade, Weckung und Timeout, führen zur selben korrekten Neubewertung, die am durable Zeitstempel entscheidet).

---

## 3. Testsubstanz-Stichproben und Timing-Toleranzen

Alle sechs neuen Tests wurden vollständig gelesen (nicht stichprobenhaft — der Umfang erlaubte es):

| Test | Bewertung |
|---|---|
| AK1-Diagnose (`:73`) | Substanziell, kausal erzwungene Ordnung, exklusive Inhaltsassertionen beider Batches. Methodische Grenze in B1 benannt, AK-konform. |
| AK2-Burst (`:102`) | Substanziell inklusive Sequenz-Index-Assertions. Implizit zeitabhängig (80-ms-Staffelung im 700-ms-Fenster), aber mit ~500 ms Reserve und assemblyweit deaktivierter Xunit-Parallelisierung (`AssemblyInfo.cs`) geringes Flake-Risiko. |
| AK3-Verzögerungsbegrenzung (`:133`) | **Gut designed gegen Flakes:** durable Zeitstempel statt Prozess-Wallclock, Warmup gegen Sessionaufbau-Verzerrung, großzügige Toleranzen (100 ms unter / 3,5 s über Soll). |
| AK3-Backlog (`:170`) | Echte Wall-Clock-Obergrenze (1,5 s bei 2-s-Fenster) — der kritischste Timing-Test, aber: korrekter Pfad liegt bei zehn bis wenigen hundert Millisekunden, Warmup vorhanden, sequenzielle Ausführung. Teile das Urteil der Test-Verifikation: **geringes Restrisiko, nicht flake-frei** — vertretbar. |
| Zwischenprompt (`:215`) | Substanziell (echte Prompt-Reihenfolge), geringes Timingrisiko (80 ms in 600-ms-Fenster). |
| Produktiver Standard (`:251`) | Konstantentest, korrekt — sein Zweck ist die Festnagelung der Designfestlegung gegen versehentliche Änderung, das ist legitim. |

Keine Schein-Asserts gefunden. Die unabhängige Test-Verifikation hat die Lane-Zahlen 3915/0/3/3918 eigenständig reproduziert (Exit-Code 0) und alle sechs Tests einzeln im TRX als Passed nachgewiesen.

---

## 4. Einzelbewertung der niedrigen Befunde — dokumentierbare Residuen, keine Abnahmeblocker

| # | Befund | Abnahmebewertung |
|---|---|---|
| B1 | AK1-Test erzwingt Reihenfolge künstlich (Mechanismusbeleg, kein Feldnachweis) | **Dokumentierbar, nicht blockierend.** Das AK verlangt einen *reproduzierbaren* Test des Kausalzusammenhangs — ein Feldnachweis des realen Pull-Timings wäre per definitionem nicht reproduzierbar und damit AK-inkompatibel. Der Mechanismusbeleg ist die einzige AK-konforme Beweisform; Fenster-Null-Semantikidentität zur Vorgängerversion am Code verifiziert. Der Frequenzteil ist inventory-gestützt und ehrlich so deklariert. Keine Nachschärfung erforderlich. |
| B2 | Regressionssuite läuft mit deaktiviertem Fenster (Harness-Standard `Zero`, `OrchestrationSessionHarness.cs:126`) | **Dokumentierbar, nicht blockierend.** Das Orthogonalitätsargument ist kein bloßes Argument, sondern am Code verifiziert: Der Diff von `CreateDeliveryBatchAsync` ist leer und der Composer unangetastet — das Fenster ist ein reines Timing-Gate *vor* der Batchbildung und kann in deren transaktionale Semantik (Dedupe, Sequenz, 32/1 MiB, Boundary) strukturell nicht eingreifen. Zudem existieren positive Fensterpfad-Tests mit Sequenz- und Inhaltsassertionen (AK2). Die empfohlene Ergänzung (≥33 Events im positiven Fenster, Boundary-Marker-Prüfung) wäre eine wünschenswerte Verstärkung, deckt aber einen Pfad ab, dessen Unmöglichkeit bereits strukturell begründet ist. Kein Blocker. |
| B3 | Wanduhr statt monotoner Zeit im Sammelfenster | **Dokumentierbar, nicht blockierend.** Maximale Schadwirkung: wenige Sekunden Verzögerung bei rückwärtiger NTP-Korrektur, niemals Verlust, niemals Korrektheit. Die Inkonsistenz zur monoton gelösten Turn-Frist ist real, aber die Risikoklassen sind verschieden: Die Turn-Frist ist ein sicherheitsrelevanter Backstop (Minutenbereich, Abbruchlogik), das Fenster eine Komfort-Bündelung (2 s, keine Zustandsmutation). Eine Nachrüstung auf `Stopwatch`-Basis wäre kosmetisch. |
| B4 | Aufgewandte Weckzähler erzeugen transiente Leerbewertungen nach Bursts | **Dokumentierbar, nicht blockierend.** Funktional korrekt (Zustand wird je Iteration frisch durable gelesen); die Zusatzlast sind einige DB-Leserunden nach Bursts — Größenordnung irrelevant gegenüber der ohnehin minütlichen Pull- und minutenlangen Agentenverarbeitung. Semaphore-Drain wäre eine sinnvolle spätere Optimierung, keine Korrektheitsfrage. |
| B5 | Byte-Budget im Fenster-Skip unberücksichtigt | **Dokumentierbar, nicht blockierend.** Schadwirkung exakt 2 s Verzögerung im seltenen Fall weniger sehr großer Ereignisse; keinerlei Korrektheitsrelevanz. Vernachlässigbar. |
| B6 | Zwischenprompt-Test pfad-indifferent | **Dokumentierbar, nicht blockierend.** Der **Vorrang** — das eigentliche AK-relevante Verhalten — ist testbelegt; nur die Unterbrechungsmechanik selbst ist stattdessen strukturell erzwungen (Weckpfad kann nach verifizierter Code-Lektüre niemals zur Batchfreigabe führen, `:1104` → `false` → Neubewertung). Test plus Struktur zusammen schließen die Lücke. |
| B7 | Session-Etablierung vor Fensterwarten | **Dokumentierbar, nicht blockierend.** Die Session wird für die Zustellung ohnehin benötigt und ist langlebig; der Agentenprozess startet 2 s früher als nötig. Ressourcenbezogen irrelevant — der Reviewer selbst empfiehlt ausdrücklich keine Änderung. Zutreffend. |
| Nitpick | „Batch" bei Erstgebrauch nicht erklärt (`orchestrierung-betrieb.md:13`, `orchestrierung-ui.md:10`) | **Dokumentierbar, nicht blockierend.** Die Hilfeseiten adressieren ein technisch interessiertes Publikum; der Begriff wird in der Grenztabelle (`:81`) quantifiziert. Eine einmalige Klammerglosse „(Paket mehrerer Ereignisse)" beim Erstgebrauch ist eine wünschenswerte Kleinigkeit, die jederzeit — auch in einem späteren Schritt oder nebenbei — nachgezogen werden kann. Kein Erklärungsbedarf an der Oberfläche (2 s liegen unterhalb jeder wahrnehmbaren Latenz). |

**Summenprüfung:** Alle sieben Befunde sind niedrig, betreffen ausschließlich Testmethodik-Verfeinerung, Effizienz im Sekundenbereich oder Kosmetik — **keiner** berührt Korrektheit, Verlustfreiheit, Sequenztreue oder Sicherheit. Auch in ihrer Summe ergibt sich kein abnahmerelevantes Muster: Sie konzentrieren sich nicht auf einen einzelnen schwachen Baustein, sondern verteilen sich über unabhängige Nebenaspekte einer im Kern korrekten Implementierung.

---

## 5. Doku-Ehrlichkeit — **bestanden, mit einer nicht-blockierenden Notiz**

- **Ehrlich statt beschönigend:** Die Betriebsdoku benennt die Verzögerung exakt und begründet ihren Nutzen, statt „sofortige Zustellung" zu behaupten; Querschnittsprüfung der Usability-Reviews ergab keine Stelle mit falschem Sofort-Versprechen. Die Architektur-/Betriebsdoku beschreibt das implementierte Modell deckungsgleich (fest, nicht gleitend, an durablem Aufnahmezeitpunkt verankert, Backlog-/Recovery-/Voller-Batch-Ausnahmen, Zwischenprompt-Vorrang) — ich habe die Kennzahlen gegen den Code gegengeprüft.
- **Release Notes de/en konsistent** mit korrekter Unverändertheitsaussage zu Sequenztreue, 32/1-MiB und Injection-Schutz — gegen den leeren Composer-/Store-Diff verifiziert wahr.
- **Test-Verifikation selbst ist vorbildlich ehrlich:** Sie deklariert offen, dass sie die „zweimal"-Behauptung der stabilen Lane aus `test-results.md` nicht eigenständig reproduziert hat (ein eigener Lauf statt zwei), und benennt das AK1-Urteil präzise als Mechanismusbeleg statt Feldnachweis.

### Nicht-blockierende Dokumentationsnotiz

`test-results.md` behauptet einen „zweiten vollständigen Kontrolllauf" mit denselben Zahlen. Die unabhängige Verifikation konnte nur einen eigenen Lauf durchführen und die Zahlen exakt bestätigen — die Existenz des zweiten Implementierer-Laufs bleibt eine Behauptung. Da die Zahlen selbst unabhängig reproduziert sind, ist das eine reine Protokollierungsschärfe ohne Substanzrisiko; zur vollständigen Ehrlichkeit hätte die Verifikationslücke in `test-results.md` selbst nichts verloren, sie ist aber in `test-results-verification.md` korrekt aufgearbeitet. Kein Blocker.

---

## 6. Verifikationsumfang dieser Abnahme

- HEAD selbst geprüft (`git rev-parse HEAD` = `4c3d54a5…`, exakt der Vorgabe).
- Vollständiger Diff `a1e09241..HEAD` gelesen (Host, Event-Store, Manager, Harness, Tests); leerer Composer-Diff selbst verifiziert.
- Alle sechs neuen Tests vollständig gelesen; Watchdog-/Turn-Zeitbasis, Wake-Semaphor und RetryPreparation-Schleife am Produktivcode selbst stichprobenverifiziert — nicht auf Review-Angaben gestützt.
- Kein eigener Lane-Nachlauf (unabhängige Reproduktion durch `test-results-verification.md` liegt vor und ist plausibel); keine Prozesse angefasst, insbesondere kein `Softwareschmiede.App.exe`; kein Push, Merge oder Commit im Produktivcode.
- Alle Zeilenangaben beziehen sich auf den finalen Stand `4c3d54a5`.

**Abnahmeentscheidung: Abgenommen.**
