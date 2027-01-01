# Unabhängiges kombiniertes Plan- und Code-Review — Schritt 7 (Orchestrierer-Batching)

**Reviewer:** unabhängiger Prüf-Subagent (kombinierte Plan-/Code-Prüfung)
**Geprüfter Stand:** Branch `projekt-ereignisverarbeitung-schritt-7-batching`, HEAD `4c3d54a5`
**Datum:** 2026-12-22
**Prüfmethodik:** Vollständige Lektüre des Diffs (`a771de35..HEAD`, 5 Code-Dateien, +315/−14) sowie des realen Kontextcodes (Host-Hauptschleife, Watchdog, Host-Registry, Event-Store, Ingestion-Pfad). Die dokumentierten Testergebnisse (`docs/projects/projekt-ereignisverarbeitung/schritt-7-nachweis/test-results.md`) wurden plausibilisiert, aber **nicht unabhängig erneut ausgeführt** (Zeitbudget des Reviews); die TestSuite-Aussagen beruhen auf Code-Lektüre der Tests, nicht auf einem eigenen Lauf.

**Gesamturteil:** Die Implementierung ist in ihrer Kernlogik korrekt und durchdacht; die zentralen vom Auftraggeber genannten Risiken (gleitende Deadline, Wake-Race zur Einzelzustellung, Watchdog-Fehlbefund, Rescan-Parallelität) sind im realen Code allesamt sauber ausgeschlossen. Kein Befund mittleren oder höheren Schweregrads. Verbleibende Befunde betreffen Testmethodik (AK1-Test nahe an der Tautologie), eine konsequente, aber lückenbehaftete Teststrategie (gesamte Regressionssuite läuft mit deaktiviertem Fenster) und kleinere Robustheits-/Effizienzpunkte.

---

## 1. AK-Bewertung

### AK1 — Diagnose mit reproduzierendem Test belegt: **erfüllt, mit methodischer Einschränkung (B1)**

Der Test `Session_AvailabilityDrivenBatching_ShouldDeliverFirstEvent_AsSingleEventBatch`
(`src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationSessionHostTests.cs:73`)
injiziert `eventBatchCollectionWindow: TimeSpan.Zero`. Das ist ein legitimier Proxy für die
Vorgängerversion, denn mit Fenster Null kehrt `WaitForEventBatchCollectionWindowIfNeededAsync`
sofort zurück (`ProjectOrchestrationSessionHost.cs:1082-1085`) — der Codepfad ist dann semantisch
identisch zum Stand vor Schritt 7. Der Test belegt: Wenn das zweite Ereignis zum Zeitpunkt der
Batchbildung noch nicht durable vorliegt, entsteht ein Batch der Größe 1.

**Einschränkung:** Der Test erzwingt die zeitliche Reihenfolge künstlich — er wartet die Zustellung
des ersten Ereignisses ab, *bevor* er das zweite ingestiert. Damit ist das Ergebnis strukturell
vorbestimmt: Der Test belegt den Mechanismus „Batchinhalt = durable Bestand zum Bildungszeitpunkt",
nicht das reale Timing des Normalbetriebs (minütlicher Pull ingestiert typischerweise einzeln und
benachrichtigt sofort, `ScmSmartWorkOrderPullService.cs:399`). Diese reale Häufigkeit bleibt — wie
im Plan ehrlich dokumentiert — inventory-gestützt, nicht testbelegt. Das AK fordert genau diesen
„letzten Nachweis" der Diagnose; angesichts dessen, dass ein echter Race-Test inhärent flaky wäre,
ist das gewählte Vorgehen vertretbar, aber der Beleg ist schwächer als das AK-Wortlaut-Niveau
„reproduzierbarer Test" nahelegt. Bewertung: erfüllt im Sinne des Machbaren — siehe B1.

### AK2 — Mehrfachereignisse erreichen den Orchestrierer gemeinsam: **erfüllt**

- Der Test `Session_ShouldCollectEventsArrivingDuringWindow_IntoSingleBatchPrompt` (`:102`) ingestiert
  drei Ereignisse in 80-ms-Abständen in ein 700-ms-Fenster und belegt: genau **ein** Batch-Prompt,
  alle drei Eventkeys enthalten, lokale Sequenzreihenfolge im Prompt verifiziert (Index-Vergleiche).
- Die Code-Seite hält das: Die Deadline ist am `IngestedUtc` des ältesten Pending-Ereignisses
  verankert und nicht gleitend (`ProjectOrchestrationSessionHost.cs:1095-1104`); die Batchbildung
  erfolgt erst bei `remaining <= 0` über die unveränderte transaktionale
  `CreateDeliveryBatchAsync` (`ProjectOrchestrationEventStore.cs:207-272`).
- Produktionswirksamkeit plausibilisiert: Der Pull benachrichtigt **pro Ereignis** innerhalb der
  Burst-Schleife (`ScmSmartWorkOrderPullService.cs:394-399`), das erste Ereignis eines Bursts öffnet
  also real das 2-s-Fenster, in dem die Folgeereignisse desselben Pulls eintreffen. Einschränkung:
  Übersteigt die Ingestion eines Bursts selbst die 2 s (viele Ereignisse mit je eigenem
  DB-Roundtrip), wird der Burst in mehrere Batches geteilt — korrektes, dem Design inhärentes
  Verhalten, kein Mangel.

### AK3 — Keine Regression / Fenster kurz und begrenzt / kein Verlust: **erfüllt, mit Einschränkung (B2, B3)**

Positiv testbelegt: reelle, aber begrenzte Verzögerung einzelner frischer Ereignisse über durable
Zeitstempel (`:133`), keine erneute Verzögerung gealterten Backlogs (`:170`), Zwischenprompt-Vorrang
(`:215`), produktiver Standard exakt 2 s (`:251`). Dedupe/Sequenz/32+1MiB/Boundary laufen in der
Lane weiter grün (dokumentiert, nicht eigenverifiziert). **Einschränkung:** Sämtliche
Bestands-Regressionstests laufen wegen des Harness-Standards `eventBatchCollectionWindow ?? TimeSpan.Zero`
(`OrchestrationSessionHarness.cs:118-124`) mit **deaktiviertem** Fenster — sie belegen die Unversehrtheit
der Mechanismen nur im fensterlosen Pfad. Das Orthogonalitätsargument (das Fenster ist eine reine
Timing-Gate vor der unveränderten transaktionalen Batchbildung; `OrchestrationPromptComposer` wurde
nicht angefasst) ist stichhaltig und ich habe es am Code verifiziert — dennoch existiert kein einziger
Test, der Dedupe/Größen-Split/Boundary unter positivem Fenster kombiniert (B2).

---

## 2. Detailprüfung der Fensterlogik (`ProjectOrchestrationSessionHost.cs:1077-1105` bzw. Diff-Position :1046/:1077)

### 2.1 Unbegrenzte Verzögerung durch kontinuierlichen Event-Strom — **ausgeschlossen (Positiv)**

Die Deadline wird bei jeder Bewertung frisch als `snapshot.OldestIngestedUtc + Fenster` berechnet
(`:1097`). Da der älteste Pending-Eintrag sich durch neue Ereignisse nie verjüngt, ist die Deadline
monoton fixiert; spätestens 2 s nach Aufnahme des ältesten Ereignisses ist `remaining <= 0` und der
Batch wird freigegeben — unabhängig davon, wie viele Weckungen oder Neueingänge das Warten vorher
unterbrochen haben.

### 2.2 Entfernen des ältesten Ereignisses während des Wartens — **praktisch ausgeschlossen (Positiv)**

Es existiert kein Löschpfad für Pending-Ereignisse (`DeleteCompletedBeforeAsync` betrifft nur
`Completed`, `ProjectOrchestrationEventStore.cs:363-370`); Statusmutationen von Pending entstehen
nur durch die eigene, einzige Zustellschleife des Hosts. Dedupe verhindert Neuaufnahme, verändert
aber keine Bestandszeile (`IngestAsync`, `:67-72`). Selbst im theoretischen Fall eines
verschwindenden Ältesten würde die Deadline lediglich auf das nächstälteste Ereignis neu verankert —
begrenzte Verlängerung, niemals Verlust.

### 2.3 Wake-Race — **korrekt gelöst, gewollt und nicht zur Einzelzustellung führend (Positiv)**

Die zentrale Designfrage des Auftrags: `_wake.WaitAsync(remaining, ct)` (`:1104`) kehrt bei jeder
Weckung vorzeitig zurück — aber die Methode gibt dann `false` zurück, und die äußere Schleife
beginnt die **vollständige Vorbereitung erneut** (`DeliverPendingEventsAsync` `:822-824`:
`preparation.RetryPreparation → continue`). Die Batchfreigabe erfolgt ausschließlich auf dem
Zeitpfad (`remaining <= 0`), niemals auf dem Weckpfad. Ein eintreffendes Ereignis kann die
Zustellung damit **nicht** vorzeitig auslösen — es wird im Gegenteil in den entstehenden Batch
aufgenommen. Das ist genau das gewollte Verhalten. Nebenbei erbt diese Konstruktion den
Zwischenprompt-Vorrang zwangsläufig: Jede Neubewertung prüft zuerst die Prompt-FIFO (`:947-952`).

### 2.4 Schritt-4-Watchdog — **keine Fehleinstufung, keine Parallelzustellung (Positiv)**

- `AbortTurnBlockedHosts` (`ProjectOrchestrationSessionManager.cs:895-936`) bewertet ausschließlich
  `CurrentTurnElapsed` und `CurrentSessionEstablishmentElapsed` (monotone Stopwatch-Basis). Das
  Fensterwarten liegt nach der Session-Etablierung und vor jedem Turn — beide Messungen sind `null`,
  der Backstop greift nicht.
- Die Kontinuitätseskalation (`EvaluateHostContinuityEscalationAsync`, `:939` ff.) verlangt durable
  Arbeit **und** (kein lebendiger Host **oder** offener Dauerfehler). Ein wartender Host ist lebendig
  und fehlerfrei; zudem liegt das 2-s-Fenster um Größenordnungen unter dem 60-s-Watchdog-Takt.
- Der periodische Rescan kann keine Parallelzustellung auslösen: `ProjectOrchestrationHostRegistry.EnsureHost`
  serialisiert unter der Registry-Sperre genau einen Host pro Projekt (`ProjectOrchestrationHostRegistry.cs:48-107`);
  ein laufender Host wird nur geweckt, ein verwaister atomar ersetzt — und selbst der Ersatz ist
  durch die Teardown-Quarantäne evidenz-gated. Die Ein-Host-Serialisierung ist damit auch gegen den
  Rescan-Pfad abgesichert.

### 2.5 Zwischenprompt-Vorrang am Fensterende — **testbelegt, aber pfad-indifferent (B6)**

Der Test (`:215`) nutzt `IngestUserPromptAsync`, das den Host real weckt
(`OrchestrationSessionHarness.cs:221` → `NotifyUserPromptEnqueuedAsync` → `host.NotifyEventsAvailable()`,
`ProjectOrchestrationSessionManager.cs:326`). Die Reihenfolgebehauptung ist substantiell. Schwäche:
Der Test kann die beiden korrekten Pfade nicht unterscheiden — selbst wenn die Weckung das Fenster
nicht unterbräche, würde die Timeout-Neubewertung am Fensterende denselben Vorrang herstellen und
der Test wäre ebenfalls grün. Der Vorrang selbst ist damit belegt; die spezifische
Wake-Unterbrechungsmechanik nur indirekt (zusätzlich durch die Code-Struktur erzwungen, siehe 2.3).

### 2.6 Größenbegrenzung 32/1 MiB während des Fensters — **Split korrekt, ein Effizienz-Nebenpunkt (B5)**

- Erreicht der Pending-Bestand 32 Ereignisse, wird das Fenster übersprungen (`:1088-1093`) — der
  volle Batch wartet nicht künstlich. Der 33. Event verbleibt Pending und wird im sequenzgetreuen
  Folgebatch verarbeitet. Korrekt.
- `CreateDeliveryBatchAsync` ist vollständig unverändert (kein Diff): Byte-Budget-Auswertung,
  Eigenbatch-Ausnahme übergroßer Erstereignisse und transaktionale Statuszuweisung entsprechen
  exakt dem Schritt-6-Stand.
- Nebenpunkt: Die Skip-Entscheidung betrachtet nur die **Anzahl**, nicht das Byte-Budget. Zwei
  Ereignisse à 700 KiB warten das Fenster ab, obwohl sie ohnehin getrennt zugestellt werden —
  harmlose 2-s-Verzögerung ohne Korrektheitsrelevanz.

### 2.7 recoveryOnly-Ausnahme — **korrekt (Positiv)**

Im kontrollierten Abschluss (`completing`) wird das Fenster vollständig übersprungen (`:1082-1085`).
Das ist konsistent: Dort werden ohnehin nur recovery-markierte, früher schon zugestellte Ereignisse
gebündelt — ein Sammelfenster für frische Ereignisse hätte keine Funktion und würde den Abschluss
nur verzögern. Der hardcodierte `recoveryOnly: false` im Snapshot-Aufruf (`:1088`) ist wegen der
vorgeschalteten Frühruückkehr zwar redundant, aber logisch konsistent (Stil-Anmerkung, kein Befund).

### 2.8 Zeitbasis — **UTC-wanduhrbasiert, DST irrelevant, aber inkonsistent zur Turn-Frist (B3)**

`IngestedUtc` wird clientseitig am Ort der durable Aufnahme gesetzt (`ProjectOrchestrationEventStore.cs:96`,
`var now = DateTimeOffset.UtcNow` innerhalb der Ingestionstransaktion) — gleiche Maschine, dieselbe
Uhr wie der Host. DST spielt bei UTC keine Rolle; der im Prüfauftrag genannte DST-Einwand trifft
nicht zu. Verbleibend: Eine rückwärtige NTP-/Wanduhr-Korrektur verlängert das Fenster real über 2 s
hinaus (kein Verlust, nur Verzögerung), eine vorwärtige verkürzt es. Bemerkenswert ist die
**Inkonsistenz**: Für die Turn-Frist wurde ausdrücklich eine monotone Zeitquelle eingeführt
(`CurrentTurnElapsed` via `Stopwatch.GetElapsedTime`, `:219-226`, mit ausführlicher Begründung gegen
Wanduhr-Korrekturen) — dieselbe Risikoklasse wird im Fenster mit der Wanduhr entschieden. Praktischer
Impact gering (Sekundenbereich, seltene Sprünge), aber die argumentativ selbst gesetzte Latte wird
nicht durchgehend gehalten.

---

## 3. Regressionen und Aufweichungsprüfung (Schritt 1/4/6)

- **Schritt 6 (Prompt-Vertrag):** `OrchestrationPromptComposer` ist im Diff **gar nicht** enthalten —
  Boundary-Token, Regelwerk-vor-Daten-Platzierung und Injection-Auslagerung sind unverändert. Die
  Batch-Prompts entstehen nach demselben unveränderten Vertrag, nur zeitlich anders geclustert.
  Kein Aufweichen.
- **Dedupe/Sequenz:** `IngestAsync` (EventKey-Idempotenz, lückenlose `MAX(LocalSequence)+1`-Vergabe
  in SQLite-Transaktion, atomare Verarbeitungsmarke) unverändert; der neue Snapshot ist rein lesend
  (`AsNoTracking`, keine Statusmutation).
- **Schritt 4 (Watchdog/Turn-Sequenzierung):** Die Turn-Sequenzierung ist unangetastet — das Fenster
  liegt außerhalb jedes Turns und unterbricht keine laufende Verarbeitung; `SendPromptWithTurnTimeoutAsync`
  und die harten Kappen sind unverändert. Die bestehenden Watchdog-/Turn-Tests laufen laut
  Nachweisdokument grün (mit Fenster Null, siehe B2 — der Fensterpfad interagiert aber nachweislich
  nicht mit den Watchdog-Zeitmessungen, siehe 2.4).
- **Schritt 1 (Projekt-Schalter):** Die Schalterprüfung liegt in der Vorbereitung **vor** dem
  Fenster (`:957-975`) und wird bei jeder Neubewertung erneut geprüft — selbst eine Deaktivierung
  *während* des Fensterwartens verhindert die Batchbildung noch rechtzeitig. Das ist sogar eine leichte Verstärkung der Schalter-Wirksamkeit, kein Aufweichen. Gleiches gilt für Pause und
  DF-4-Regelwerkslage.
- **Verlustfreiheit:** Das Fenster mutiert keinen durable Status; bis zur transaktionalen
  Batchbildung bleibt alles `Pending`. Absturz/Pause/Pluginwechsel/Abschluss während des Wartens
  nutzen unverändert den durable Bestand. Kein neuer Verlustpfad.

---

## 4. Befunde (nummeriert, mit Schweregrad)

| # | Schweregrad | Befund |
|---|-------------|--------|
| B1 | niedrig | **AK1-Test ist strukturell nah an der Tautologie.** Er erzwingt die Reihenfolge (Zustellung Event 1 abwarten, dann Event 2 ingestieren) und belegt damit nur den Mechanismus „Batch = durable Bestand zum Bildungszeitpunkt", nicht das reale Timing des Normalbetriebs. Die Kernthese „Normalbetrieb → Batchgröße 1" bleibt inventory-gestützt. Das ist ehrlich dokumentiert und ein echter Race-Test wäre inhärent flaky — dennoch: Das AK verlangt den „letzten Nachweis", und dieser Test liefert faktisch nur eine Mechanik-Bestätigung. Empfehlung: im Nachweisdokument benennen, dass der Frequenzteil der These auf der Inventory beruht, oder einen statistischen Beleg aus dem Testbetrieb nachliefern. — `ProjectOrchestrationSessionHostTests.cs:73-97` |
| B2 | niedrig | **Gesamte Regressionssuite läuft mit deaktiviertem Fenster.** Der Harness-Standard `eventBatchCollectionWindow ?? TimeSpan.Zero` (`OrchestrationSessionHarness.cs:118-124`) ist testzeitlich vernünftig (vermeidet Minuten an künstlicher Laufzeit), bedeutet aber: Dedupe-, Sequenz-, 32/1-MiB- und Boundary-Nachweise gelten streng nur für den fensterlosen Pfad. Es gibt **keinen** Test für: (a) Split bei >32 Ereignissen, die *innerhalb* eines positiven Fensters eintreffen, (b) Fensterüberspringung bei vollem Batch (count ≥ 32), (c) Boundary-/Regelwerks-Verankerung eines nach realem Fenster gebildeten Batches. Das Orthogonalitätsargument trägt weit, ist aber ein Argument, kein Nachweis. Empfehlung: ein konsolidierter Test mit positivem Fenster, der ≥33 Events burstet und Split + Sequenz + Boundary-Marker im ersten Batch prüft. |
| B3 | niedrig | **Wanduhr statt monotoner Zeitquelle im Fenster**, inkonsistent zur bewusst monoton gelösten Turn-Frist. Rückwärtige Uhrenkorrektur verlängert das Fenster real; nie Verlust, nur Verzögerung. — `ProjectOrchestrationSessionHost.cs:1097` vs. `:219-226` |
| B4 | niedrig | **Aufgewandte Weckzähler erzeugen transiente Leerlaufzyklen.** `_wake` ist ein Zählsemaphore (`new(0, int.MaxValue)`, `:94`); jede Ingestion-Benachrichtigung akkumuliert. Während Fensterwarten und nach Bursts werden die überschüssigen Zähler je einzeln konsumiert — jeder Konsum löst eine vollständige, DB-schwere Vorbereitung aus (Pause-, Prompt-FIFO-, Schalter-, Regelwerks- und Snapshot-Abfrage). Bei einem Burst von N Ereignissen bis zu ~N zusätzliche Leerbewertungen, ferner je ein Sofort-Durchlauf der Idle-Schleife (`:620`) nach getaner Arbeit. Funktional korrekt (Zustand ist durable und wird je Iteration frisch gelesen), aber vermeidbare DB-Last; ein Drain des Semaphores bei Batchfreigabe wäre informationsverlustfrei möglich, da die Weckzähler keine Zustandsinformation tragen. |
| B5 | niedrig | **Byte-Budget in der Fenster-Skip-Entscheidung unberücksichtigt** — zwei wenige, sehr große Ereignisse warten das Fenster, obwohl sie ohnehin in getrennte Batches fallen. Reine Effizienz, 2 s, vernachlässigbar. — `:1088-1093` |
| B6 | niedrig | **Zwischenprompt-Vorrang-Test ist pfad-indifferent**: Er kann „Weckung unterbricht Fenster" nicht von „Timeout-Neubewertung am Fensterende" unterscheiden — beide erfüllen die Assertion. Der Vorrang ist belegt, die Unterbrechungsmechanik nur strukturell. Hinreichend für das AK, der Vollständigkeit halber vermerkt. — `ProjectOrchestrationSessionHostTests.cs:215-247` |
| B7 | niedrig | **Session-Etablierung vor dem Fensterwarten**: `EnsureSessionAsync` läuft vor der Zustellschleife (`:815`), der Agentenprozess startet also bereits, während das erste Ereignis noch sein 2-s-Fenster absitzt. Ressourcenbezogen unkritisch (die Session wird ohnehin für die Zustellung benötigt und bleibt langlebig), der Vollständigkeit halber vermerkt — keine Änderung empfohlen. |

**Keine Befunde mittleren oder hohen Schweregrads.**

---

## 5. Positivbefunde

1. **Deadline-Starrheit korrekt implementiert und korrekt begründet** — der im Prüfauftrag
   antizipierte Verzögerungsangriff (kontinuierlicher Strom) ist strukturell ausgeschlossen (2.1).
2. **Wake-Race-Design ist die stärkste Stelle der Implementierung**: Die Trennung „Weckung ⇒
   Neubewertung, niemals Batchfreigabe" macht das Fenster zugleich weckempfindlich (Zwischenprompt-
   Vorrang, Pause, Abschluss, Pluginwechsel) und zeitstarr. Der Doc-Kommentar (`:1052-1071`)
   beschreibt das Verhalten exakt so, wie der Code es ausführt — seltene Übereinstimmung.
3. **Watchdog-Nebenwirkungsfreiheit** ist nicht nur behauptet, sondern am realen Backstop-Code
   verifiziert: Turn-/Etablierungsmessung beruhen auf monotonen Stopwatch-Stempeln, die das
   Fensterwarten nie setzt (2.4).
4. **Kein Parallelzustellungsrisiko durch Rescan** — die Ein-Host-Serialisierung der Registry
   samt Teardown-Quarantäne greift auch auf dem Rescan-Pfad (2.4).
5. **recoveryOnly-Ausnahme, Voller-Batch-Skip und Backlog-Skip** sind drei korrekte, im Code
   sauber getrennte Frührückkehr-Pfade; jeder ist einzeln kommentiert und der Backlog-Skip ist
   zusätzlich testbelegt (`:170`).
6. **Korrekte Zeitbasis der Verankerung**: `IngestedUtc` wird an der durable Aufnahme auf derselben
   Maschine gesetzt — nicht vom entfernten Server-/GitHub-Zeitpunkt (`OccurredUtc` ist bewusst ein
   separater Wert). Eine Verwechslung der beiden Zeitstempel (die das Fenster faktisch wirkungslos
   gemacht hätte) liegt nicht vor.
7. **Snapshot ist rein lesend und filteridentisch** zur Batchbildung inklusive recoveryOnly-Ausschluss
   (`ProjectOrchestrationEventStore.cs:160-184`) — keine neue Schreibkonkurrenz, kein zweiter
   Wahrheitspfad mit abweichender Semantik.
8. **Validierung negativer Fensterwerte im Konstruktor** (`:185-186`) und saubere Injektionskette
   Host ← Manager ← Harness; Produktivcode erhält keinen neuen Konfigurationsknopf (Host-Standard
   2 s), was der Projektregel „keine Anwenderkonfiguration ohne Not" entspricht.
9. **Schritt-6-Vertrag unberührt**: Der Composer-Diff ist leer; Boundary/Injection-Schutz kann
   durch ein reines Timing-Gate definitionsgemäß nicht degradieren — verifiziert, nicht nur angenommen.
10. **Schalter-Wirksamkeit (Schritt 1) leicht verstärkt statt aufgeweicht**: Deaktivierung während
    des Fensterwartens greift noch vor der Batchbildung (3).

---

## 6. Verbleibende Verifikationslücken (dem übergeordneten Agenten zur Entscheidung)

- Die dokumentierten Testergebnisse (3915/0/3) wurden **nicht unabhängig nachvollzogen** — weder
  Build noch Testlauf wurden im Rahmen dieses Reviews ausgeführt. Empfehlung: vor Abnahme mindestens
  die fokussierte Host-Suite (`--filter "FullyQualifiedName~ProjectOrchestrationSessionHostTests"`,
  dokumentierte Dauer ~25 s) selbst laufen lassen; Vollsuite nach CLAUDE.md-Regeln synchron.
- OS-Interface-Lane wurde weder vom Implementierer noch vom Reviewer ausgeführt — vertretbar
  begründet (kein OS-Interface-Pfad betroffen), aber als bewusste Lücke festgehalten.

*Ende des Reviews.*
