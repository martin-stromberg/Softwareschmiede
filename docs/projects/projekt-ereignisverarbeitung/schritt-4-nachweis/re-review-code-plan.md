# Unabhängiges Re-Review — Commit `b49490b0` (Iteration über `eb93d639`)

Geprüft am realen Code des Branches `projekt-ereignisverarbeitung-schritt-4-host-kontinuitaet`
(HEAD verifiziert: `b49490b0084bea2093f961f757532a8ee4dd1e0d`), Schwerpunkt skeptische
Gegenprobe der Iterationsbehauptungen gegen `review-code.md` (15 Befunde) und `review.md`
(R1–R7). Die Iterationsbehauptungen wurden nicht geglaubt, sondern jede Fundstelle erneut
gelesen; aktiv wurde nach Umgehungspfaden des Evidence-Mechanismus gesucht. Der behauptete
Testlauf (3864 grün) wurde **nicht** erneut ausgeführt (Laufzeit ~7 min); die neuen Tests
wurden inhaltlich gelesen.

---

## A. Verifikation der Erstbefunde (review-code.md)

### #1 kritisch — Ersatzstart nicht evidenz-gated / Remote-Turn endet nicht: **BEHOBEN** (mit Residual N1)

- `session/cancel`-Vorstufe vorhanden und protokollkorrekt verdrahtet:
  `SendPromptWithTurnTimeoutAsync` ruft in beiden Timeout-Verlassenswegen
  `TryCancelActiveTurnAfterTimeoutAsync` auf (`ProjectOrchestrationSessionHost.cs:1129,1139`),
  die Notification geht über `CancelActiveTurnAsync` → `OrchestratedAcpSession.CancelTurnAsync`
  (`OrchestratedAcpSession.cs:364-371`) als echte `session/cancel`-Notification mit eigenem
  2-s-Budget; ihr Fehlschlag ersetzt/verzögert den Teardown nicht.
- Der Ersatzstart ist jetzt eine harte Serienbedingung:
  `EnsureTeardownEvidenceAllowsNewSessionAsync` (`Host.cs:1277-1290`) läuft in
  `EnsureSessionAsync` (Z. 1392) **vor der Backend-Erzeugung** und wirft, solange
  `HasUnprovenTeardowns` gilt. Jeder Teardown hinterlegt die nicht-geheime Referenz in
  `_pendingTeardownReferences` (Z. 1896-1904) **bevor** die aktiven Felder genullt werden;
  Prozessende (`RefreshProcessProof`, Z. 1700-1740) und Tokenwiderruf (Z. 1785-1791) sind
  getrennte, dynamisch nachprüfbare Nachweise. Der Fehlerpfad der Schleife wertet die Evidence
  jetzt aus (Z. 552-564) und hält den Ersatzstart sichtbar zurück.
- Die Lösung **kämpft nicht gegen** die Pluginwechsel-Mechanik, sondern teilt deren
  Infrastruktur: Derselbe Referenzbestand speist `PluginSwitchTeardownEvidence`,
  `RetryTeardownEvidenceAsync` und damit den Quarantäne-Reaper
  (`ProjectOrchestrationRecoverySupervisor.cs:217-246`). Zusätzlich verweigert die Registry
  den Ersatz eines beendeten Vorgängers mit unbewiesenen Referenzen fail-closed
  (`ProjectOrchestrationHostRegistry.cs:58-66`).
- Regressionstest `TurnTimeout_ShouldNotLaunchReplacement_BeforePriorTeardownIsProven`
  (Tests Z. 242-283) ist substanziell: blockierte Dispose-Barriere, kein zweiter Launch über
  mehrere Backoffs, Fortsetzung erst nach Barriere-Freigabe. Der Fake-Prozessnachweis hängt
  echt an der Dispose-Vollendung (`FakeOrchestrationAgentBackend.cs:146`) — kein Schein-Assert.
- **Verbleibender Umgehungspfad: siehe neuer Befund N1** (verwaister `backend-start`).

### #2 kritisch — Initialprompt-Timeout umgeht Teardown-Evidence: **BEHOBEN**

- Der lokale best-effort-Cleanup mit pauschalem Verschlucken ist **vollständig entfernt**:
  Der catch in `EnsureSessionAsync` (Z. 1588-1597) ist ein reiner `throw;` mit der korrekten
  Begründung, dass `_session`/`_sessionKey` unmittelbar nach `backend-start` hinterlegt werden
  (Z. 1462-1463) und der Ausnahmepfad der äußeren Schleife denselben referenzbasierten,
  evidenzgebundenen Teardown ausführt wie jeder spätere Sessionfehler. Es gibt keinen
  schwächeren Sonderweg mehr.
- `_sessionKey` wird sogar **vor** `backend-start` abgelegt (Z. 1456), damit auch ein hart
  gekappter, verspätet registrierter Zugang widerrufen werden kann (vgl. aber N1).
- Test `TurnTimeout_InInitialPrompt_ShouldRebuildAndContinue` (Tests Z. 285-311) weist
  Neuaufbau und `session/cancel` im Initialprompt real nach.

### #3 wichtig — Watchdog-Abbruch ohne Session-Teardown: **BEHOBEN**

- Der Watchdog-Abbruch ist jetzt ein echter Lebenszyklusübergang: Im Schleifen-ende-finally
  läuft `teardown-after-watchdog-abort` über `EnsureReliableTeardownForHostEndAsync`
  (`Host.cs:628-639`); die Methode endet bewusst erst bei reliablem Nachweis oder
  Anwendungsabbruch (Z. 738-763) — solange ist die RunTask unvollendet und die Registry kann
  keinen parallelen Ersatzhost erzeugen (`Registry.cs:55-56`). Das ist die hostinterne
  Quarantäne, fail-closed in der richtigen Richtung.
- Gegenprobe „Teardown hängt selbst": Dispose ist intern auf `_sessionDisposeTimeout` gekappt
  (Z. 1911), der Widerruf auf `_tokenRevocationTimeout` (Z. 1795-1815), die Gate-Haltedauer
  auf `TeardownGateWorkBudget` plus Warte-Kappe (Z. 1742-1757, 1943-1957). Kein unbegrenztes
  Hängen in einer Einzeloperation; bei echt verklemmtem Prozess bleibt der Host dauerhaft in
  Quarantäne — sichtbar über `LastUnhandledError` und eskalierend. Dokumentierte,
  bewusste Entscheidung (inkl. ehrlicher Benennung des Neustart-Auswegs bei degradiertem
  Nachweis, Z. 1735).

### #4 wichtig / R1 — Etablierungs-Hänge unbegrenzt und watchdog-unsichtbar: **BEHOBEN**

- `RunSessionEstablishmentStepAsync` (Z. 1297-1327) kappt `backend-start`, `session-load` und
  `session/new` (Aufrufstellen Z. 1457, 1493, 1515) mit derselben harten
  `WaitAsync`-Frist plus kooperativer Kappung und normalisiert auf
  `OrchestrationSessionEstablishmentTimeoutException`. Der monotone Heartbeat
  (`CurrentSessionEstablishmentElapsed`, Stopwatch-basiert, Z. 206-213) macht die Phase
  watchdog-sichtbar (`SessionManager.cs:903,911-915`).
- Eskalation nach Kappung erreichbar: Die Ausnahme läuft in den regulären Fehlerpfad
  (`_lastUnhandledError` gesetzt, Z. 540) → zählt in `EvaluateHostContinuityEscalationAsync`.
- Verwaiste Etablierungs-Tasks sind fehlerbeobachtet, und ein verspätet materialisiertes
  Backend aus `backend-start` wird per Cleanup-Continuation entsorgt
  (`ObserveAbandonedEstablishmentStepTask`, Z. 1336-1383) — mit der in N1 beschriebenen
  Einschränkung.
- Test `SessionEstablishmentHang_ShouldTimeOutAndRebuild` substanziell (echter 90-s-Hänger
  am ersten `session/new`, Fortsetzung über Neuaufbau).
- Kleine ungekappte Reststrecken (Backend-Factory-Auflösung, DB-Lesungen der Bindung/Prompts)
  sind in-prozess-trivial bzw. durch das 30-s-busy_timeout endlich begrenzt — akzeptables,
  nicht unbegrenztes Restrisiko.

### #5 wichtig / R3 — Backstop ohne Fehlergedächtnis: **TEILWEISE — mechanisch gebaut, aber nicht in die Eskalation verdrahtet (N2)**

- Gebaut und verifiziert: `RequestWatchdogAbort` zählt `_watchdogAbortCount` einmalig,
  inkrementiert `_consecutiveFailures` und setzt `_lastUnhandledError` (Z. 245-261); der
  Zähler wird beim Registry-Ersatz vererbt (`Registry.cs:73-81`) und erst in
  `MarkDeliverySucceeded` gelöscht (Z. 936-941).
- **Aber:** `WatchdogAbortCount` wird nirgendwo ausgewertet — repoweit einzige Lesestellen
  sind die Vererbung und die Property selbst. Die Eskalation (`SessionManager.cs:1009-1011`)
  kennt nur `RunTask.IsCompleted`/`LastUnhandledError`. Im reinen Backstop-Dauerzyklus
  (in-band-Timeout versagt systematisch) entsteht pro Zyklus genau **ein** unhealthy-Tick
  (der Abbruchtakt selbst); der Folgetakt belebt über den Rescan einen fehlerfreien neuen
  Host, womit `_watchdogUnhealthyTicks` sofort wieder gelöscht wird (Z. 1014). Fünf
  **aufeinanderfolgende** betroffene Takte sind in diesem Zyklus praktisch unerreichbar —
  genau das R3-Szenario eskaliert weiterhin nicht. Details als N2.

### #6 wichtig — Fehlerzustand erst nach Queue-Drain gelöscht: **BEHOBEN**

- `MarkDeliverySucceeded` wird jetzt pro quittiertem Verarbeitungsschritt aufgerufen:
  Batch (Z. 1068) und Zwischenprompt (Z. 996) — nicht mehr erst nach vollständigem Drain.
  Der Kommentar an Z. 520-522 begründet korrekt, warum ein leerer Schleifendurchlauf den
  Fehlerzustand nicht löscht.

### #7 wichtig — Timeout-Wrapper CTS-Race/Normalisierung: **BEHOBEN**

- Kooperative Token-Kappung wird eindeutig vom äußeren Abbruch unterschieden und auf
  `OrchestrationTurnTimeoutException` normalisiert (Z. 1133-1142);
  `ReleaseCancellationSourceAfterTaskCompletion` (Z. 1187-1207) gibt die CTS erst nach
  Abschluss der `sendTask` frei und liest dabei eine etwaige Fault-Ausnahme — die
  ObjectDisposed-Falle für späte Token-Registrierungen ist beseitigt. Dasselbe Muster gilt
  für die Etablierungsschritte.

### #8 minor — unobserved faulted Turn-Task im Abbruchpfad: **BEHOBEN**

- `ObserveAbandonedTurnTask` wird im äußeren Abbruchpfad jetzt unabhängig vom
  Completion-Zustand aufgerufen (Z. 1143-1150); bei bereits faulted Tasks läuft die
  OnlyOnFaulted-Continuation synchron und observiert zuverlässig.

### #9 wichtig — kontrollierter Abschluss ohne reliable-Teardown/Retry: **BEHOBEN**

- Sessionroot-Löschung und Bindungslöschung nur noch bei `completionTeardownEvidence?.IsReliable == true`
  (Z. 657-690); andernfalls ausdrücklich keine Datenlöschung und offener persistenter Zustand
  mit Fehler-Log (Z. 684).
- In-Prozess-Retry für `CompleteControlledCompletionAsync` mit Backoff-Rhythmus bis zum
  Anwendungsabbruch (Z. 664-677) — kein Steckenbleiben bis zum Neustart mehr.
- Der Teardown selbst läuft über die blockierende Beendigungs-Quarantäne
  (`EnsureReliableTeardownForHostEndAsync`, Z. 655) — der Abschluss kann die Sicherheitsgrenze
  nicht mehr umgehen.

### #10 wichtig — WAL-Markierung vor Erfolg: **BEHOBEN**

- Die Markierung erfolgt nur noch bei tatsächlich rückgemeldetem `wal`
  (`SqliteHardeningConnectionInterceptor.cs:91-95,111-112`); Misserfolg/Nicht-WAL bleibt
  unmarkiert und wird bei späteren Öffnungen erneut versucht. Der Schlüssel ist der
  kanonisierte Vollpfad (`Path.GetFullPath`, Z. 153); nicht kanonisierbare Pfade werden
  sicherheitshalber nie wegmarkiert (Z. 155-161).

### #11 minor — In-Memory-Erkennung unvollständig: **BEHOBEN**

- Auswertung über `SqliteConnectionStringBuilder.Mode == SqliteOpenMode.Memory` (Z. 144)
  erfasst `Mode=Memory;Cache=Shared`; zusätzlich weiterhin der `:memory:`-Sonderfall (Z. 148).

### #12 minor — Wanduhr im Backstop: **BEHOBEN**

- `CurrentTurnElapsed`/`CurrentSessionEstablishmentElapsed` basieren auf
  `Stopwatch.GetTimestamp`/`GetElapsedTime` (Z. 194-213); der Watchdog verwendet
  ausschließlich diese monotonen Werte (`SessionManager.cs:902-923`).

### #13 minor — Watchdog fire-and-forget: **BEHOBEN**

- Task-Referenz gehalten (`SessionManager.cs:70,216`), beim Dispose nach Cancel mit 2-s-Budget
  abgeschlossen, Restlauf fehlerbeobachtet (Z. 1429-1449).

### #14 minor / R5 — synchroner Dispose unter Registry-Sperre: **BEHOBEN**

- Der Eintrag wird unter der Sperre atomar ersetzt, die Entsorgung läuft asynchron außerhalb
  (`Registry.cs:102-120`). Die Ein-Host-Invariante bleibt über die RunTask-Prüfung und die
  neue fail-closed-Prüfung `HasUnprovenTeardowns` erhalten.

### #15 minor / R6 — fehlende Tests Initial-/Zwischenprompt: **BEHOBEN**

- `TurnTimeout_InInitialPrompt_ShouldRebuildAndContinue` und
  `TurnTimeout_InUserPrompt_ShouldRedeliverAndComplete` existieren und sind substanziell
  (echte Hänger, durable Wiederzustellung, Abschlussnachweis).

## B. Verifikation der Fach-Residualbefunde (review.md)

- **R1:** behoben (siehe #4).
- **R2:** teilweise, wie ehrlich deklariert — kein prozessweiter Reaper für worst-case
  verklemmte Alt-Prozesse. Die Erklärung ist zutreffend; die hostinterne Quarantäne
  verhindert Parallelbetrieb fail-closed, R2 verbleibt als dokumentiertes Restrisiko.
  Ergänzung: siehe N3 — die fail-closed-Registry-Sperre nach einem gescheiterten
  Beendigungs-Endpfad hat ebenfalls keinen Retry.
- **R3:** **nicht behoben** (entgegen der Behauptung) — siehe #5/N2.
- **R4:** behoben — `ContinueWith`-Fehlerbeobachtung am Host-Start (`Registry.cs:87-97`).
- **R5:** behoben (siehe #14).
- **R6:** behoben (siehe #15).
- **R7:** weiterhin Selbstauskunft — `test-results-nachbesserung.md` dokumentiert 3864/3867
  grün inkl. TRX-Pfad; von diesem Re-Review nicht erneut ausgeführt. Die fünf neuen Tests
  wurden inhaltlich gelesen und sind keine Schein-Asserts.

## C. Spezifische Prüffragen des Re-Review-Auftrags

**Pause-vor-Sessionstart / Schritt-1-Zwischenprompt-Ausnahme:** Der Fix verletzt die
Schritt-1-Ausnahme **nicht**. Die Zwischenprompt-Ausnahme betraf den *Deaktivierungs*-Schalter
(Phase 1b, unverändert mit Pending+Processing-Prompts, Z. 818-850); die Pause sperrte
Zwischenprompt-Zustellungen schon in Schritt 1 in Phase 2 ausdrücklich mit (Z. 892-899 —
vorbestehender Text). Die neue Phase 1c (`ShouldSkipSessionStartForPausedProjectAsync`,
Z. 859-878) ist damit semantisch konsistent und enthält korrekte Ausnahmen: bestehende
Session nicht zerstören, kontrollierter Abschluss darf drainen. Der Test
`PausedProject_ShouldNotStartAgentBeforeResume` ist **aussagekräftig**: Der Ingest-Pfad
(`ResumeProjectIngestAsync`, Manager Z. 769-812) prüft die Pause nicht, erzeugt also den
Host — die hostinterne Sperre ist tatsächlich die ausübende Ebene; 900 ms bei 100-ms-Takt
decken mehrere Schleifeniterationen ab, und der Nachweis „Launches leer + Pending durable +
keine Eskalation + Start nach Pausenende" ist vollständig. Eskalationsseitig sind aktiv
pausierte Projekte korrekt ausgenommen (Manager Z. 982-1003).

**Teardown-hängt-selbst / kooperativ nicht endender Prozess:** siehe #3 — interne Kappen an
jeder Teilstrecke, hostinterne Quarantäne blockiert den Ersatz fail-closed, Eskalation greift.
Kein Umgehungspfad über Watchdog-Abbruch oder kontrollierten Abschluss gefunden. Der einzige
echte Austritt ist der Anwendungsabbruch — akzeptiert, da prozessendend; nach Neustart ist die
Quarantäne bewusst flüchtig (dokumentiert).

**Konsistenz mit Pluginwechsel-Mechanik:** Die Mechanismen sind nicht nur konsistent, sondern
nutzen denselben Referenzbestand. Der Pluginwechsel selbst ist zusätzlich fail-closed bei
bestehender Quarantäne (Manager Z. 462-470), quarantäniert unbewiesene Ausgänge inkl.
`timeout-unresolved` und `error:unverified-teardown` (Z. 553-575) und besitzt den
aktiv-retryenden Reaper. Beide Pfade ergänzen sich.

## D. Neue Befunde dieser Iteration

### N1 — Verwaister `backend-start` ist nicht evidenzgedeckt; im Abbruchpfad gar nicht nachgeräumt — **mittel**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:1456-1462`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:1297-1327`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:129` (vakuum-artiges `ProcessTreeEnded = session is null`)

**Begründung:**
`_sessionKey` wird vor `backend-start` gesetzt, `_session` erst nach dessen erfolgreicher
Rückkehr. Überschreitet `backend-start` die harte Kappe oder wird der Schritt durch den
äußeren Abbruch (Watchdog, Pluginwechsel, Shutdown) verlassen, entstehen zwei Lücken:

1. **Timeout-Pfad:** Der Cleanup (`ObserveAbandonedEstablishmentStepTask` mit
   `abandonedSession.DisposeAsync()`) ist fire-and-forget und evidenzlos. Der spätere
   Teardown legt eine Referenz mit `session == null` an, für die `ProcessTreeEnded`
   definitionsgemäß sofort `true` ist — der Prozessnachweis ist damit **formal erbracht,
   ohne dass je ein Prozess geprüft wurde**. Zusätzlich kann der Tokenwiderruf bereits
   gelaufen sein, bevor der verspätet startende Agent seinen MCP-Zugang überhaupt
   registriert — der Widerruf eines noch nicht existierenden Zugangs ist ein No-op und
   die Registrierung danach wirksam.
2. **Abbruchpfad (äußeres ct):** `RunSessionEstablishmentStepAsync` hat keinen catch für
   `ct.IsCancellationRequested` — anders als der Turn-Wrapper wird hier **keinerlei**
   Nachräumung angestoßen (Fehlerbeobachtung existiert nur zufällig als Nebeneffekt der
   CTS-Freigabe-Continuation). Ein nicht-kooperatives Backend, das den Abbruch ignoriert
   und den Start später vollendet, hinterlässt einen nie entsorgten Agentenprozess.

**Abschwächung (warum nicht kritisch):** Der verwaiste Agent erhält niemals einen
`session/prompt` — sämtliche Zustellung liegt im Host-Flow, der diesen Pfad längst verlassen
hat. Ein ACP-Agent ist ohne Prompt inert; die parallel-mutierende Schadensklasse von K1
kann hier nicht entstehen. Der Schaden ist ein ressourcenundichtes, evidenztechnisch falsch
als „beendet" geführtes Prozess-Leck in einem schmalen Zeitfenster (produktiv: Start dauert
> 10 Minuten oder Abbruch genau im Startfenster). Dennoch verletzt es die formale
Kerninvariante, auf der die gesamte Iteration aufbaut.

**Fix-Richtung:** In `RunSessionEstablishmentStepAsync` auch den äußeren Abbruchpfad mit
`ObserveAbandonedEstablishmentStepTask(stepTask, abandonedResultCleanup)` behandeln
(symmetrisch zum Turn-Wrapper, Z. 1143-1150). Zusätzlich das vakuum-artige
`ProcessTreeEnded` für Referenzen hinterfragen, deren Start zeitlich gekappt verwaist war —
mindestens die Dispose-Vollendung des Nachräumers abwarten oder die Referenz solange als
unbewiesen führen.

### N2 — R3-„Behoben"-Behauptung trügt: `WatchdogAbortCount` ist write-only, der permanente Backstop-Zyklus eskaliert weiterhin nicht — **niedrig**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:218,254,940`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationHostRegistry.cs:73-81`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:1006-1019`

**Begründung:**
Der vererbte Zähler wird in der Eskalationsauswertung nirgendwo gelesen. Im
R3-Dauerzyklus (Turn hängt strukturell **und** das in-band-Timeout versagt) gilt pro
Zyklus: ~20 Minuten „gesunder" Hang (kein Fehler, keine Zählung) → Abbruchtakt zählt
einmal unhealthy (`LastUnhandledError` wird synchron gesetzt) → Teardown meist binnen
Sekunden reliable → Rescan desselben oder nächsten Takts belebt einen fehlerfreien
Ersatzhost → `_watchdogUnhealthyTicks` wird sofort gelöscht (Z. 1014). Fünf
aufeinanderfolgende betroffene Takte sind damit praktisch unerreichbar. Praktisch geringe
Schwere (`WaitAsync` ist framework-zuverlässig; der echte Dauerschaden läuft über den
normalen Fehlerpfad und eskaliert korrekt), aber der Commit behauptet „BEHOBEN" — das ist
für das wörtliche R3-Szenario nicht wahr.

**Fix-Richtung:** `WatchdogAbortCount > 0` als zusätzliches Unhealthy-Kriterium in
`EvaluateHostContinuityEscalationAsync` aufnehmen, oder den Zählerstand beim
Reset-Verhalten der Tick-Zählung berücksichtigen.

### N3 — Scheitert der Beendigungs-Endpfad selbst, ist das Projekt retry-los fail-closed gesperrt — **niedrig**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:623-639`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationHostRegistry.cs:58-66`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationRecoverySupervisor.cs:217-246`

**Begründung:**
`EnsureReliableTeardownForHostEndAsync` läuft innerhalb des nicht-werfenden
`RunErrorCleanupStepAsync`. Wirft sie etwas anderes als die Shutdown-OperationCanceledException
(extrem schmaler Pfad, aber nicht ausgeschlossen — z. B. ein Defekt in `TeardownSessionAsync`
selbst), endet der Host mit unbewiesenen Referenzen. Die Registry verweigert dann korrekt
fail-closed jeden Ersatz — aber es existiert **kein Retry**: Der Reaper behandelt nur
Quarantänen des Pluginwechsel-Koordinators, nicht diese Registry-Lage. Das Projekt ist bis
zum Anwendungsneustart dauerhaft gesperrt; die Eskalationsmeldung „die Anwendung versucht
weiterhin automatisch" wäre in dieser Lage falsch.

**Fix-Richtung:** Entweder die Teardown-Endpfade so härten, dass neben der Shutdown-OCE
nichts entkommen kann (weitgehend gegeben), oder die fail-closed-Registry-Sperre in die
Reaper-/Watchdog-Retry-Logik einbeziehen — mindestens aber die ehrliche Eskalation dieses
Endzustands sicherstellen.

### N4 — `_teardownOperationGate.WaitAsync()` ohne Abbruchtoken — **niedrig (Hinweis)**

**Fundstelle:** `ProjectOrchestrationSessionHost.cs:1873` (und Dispose Z. 2021).

Ein unter dem Gate laufender Teardown ist zwar in jeder Teilstrecke gekappt (Summe im
worst case knapp unter einer Minute), aber ein wartender zweiter Teardown (Dispose beim
Shutdown) hat kein eigenes Abbruchtoken. Durch die Shutdown-Gesamtbudgets des Managers
(15 s/Host, 30 s total) aufgefangen — kein unbegrenztes Hängen, nur begrenztes
Shutdown-Rauschen. Hinweis, keine Auflage.

### N5 — `_consecutiveFailures++` im Watchdog-Thread raced mit Schleifenzugriffen — **niedrig (Hinweis)**

**Fundstelle:** `ProjectOrchestrationSessionHost.cs:255` vs. Z. 538/938.

`RequestWatchdogAbort` läuft im Watchdog-Thread und mutiert ein plain int, das die
Schleife gleichzeitig liest/schreibt. Diagnostisch irrelevant (worst case ein
Backoff-Schritt oder ein Eskalationstick zu viel/wenig), der Wert ist ohnehin nur eine
weiche Größe. Hinweis.

## E. Regressionssuche im Diff `eb93d639..b49490b0` (übrige Bereiche)

- `SettingsViewModel`/XAML-/Hilfe-Änderungen: oberflächlich geprüft, keine
  Code-Korrektheitsrelevanz für die Kontinuitätsgarantie; behandelte Usability-Befunde
  stichprobenartig verifiziert (Eskalationstext konkret und handlungsleitend, Manager
  Z. 1055-1062; pausierte Projekte eskalieren nicht aus Alt-Fehlern, Z. 982-1003).
- Keine sonstigen neuen Probleme in den Diff-Hunks erkennbar: Kein Pfad, der durable
  quittierte Arbeit verwirft; keine neue Secret-Exposition; die doppelte Zuweisung
  `_sessionKey` (Z. 1456/1463) ist harmlos; die Abbruch-Ausnahmebehandlung in
  `RunErrorCleanupStepAsync` maskiert keinen früheren Zustand (`??=` bzw. vorheriges
  Setzen des eigentlichen Fehlers).

## F. Gesamturteil

**Die beiden kritischen Kernbefunde sind am realen Code verifiziert behoben.** Der
Ersatzstart ist an den nachgewiesenen Teardown gebunden, der Initialprompt nutzt denselben
evidenzgesicherten Lebenszyklus, und die Lösung teilt die Pluginwechsel-Evidence-Mechanik
statt gegen sie zu kämpfen. Die hostinterne Beendigungs-Quarantäne schließt die zentralen
Umgehungspfade (Teardown-Hänger, nicht-kooperativer Prozess, Watchdog-Abbruch) fail-closed
und eskalierbar. 12 von 15 Code-Befunden sind voll behoben; #5/R3 ist entgegen der
Iterationsbehauptung **nicht** behoben (Zähler write-only, N2), und die Iteration hat mit
N1 eine neue — wenn auch enge und praktisch inerte — Lücke in genau der Evidenz-Invariante
eingeführt, die sie etabliert.

**Freigabefähig: ja — unter zwei verbindlichen Auflagen**, weil keiner der Restbefunde die
parallel-mutierende Schadensklasse erneut öffnet (N1 erzeugt keinen prompt-bekommenen,
handelnden Zweit-Agenten; N2/N3 betreffen Eskalations-/Retry-Qualität in schmalen
Defense-in-depth-Pfaden):

1. **N1 vor Schritt-5-Auslieferung beheben** (kleiner, lokaler Fix: Abbruchpfad des
   Etablierungswrappers symmetrisch nachräumen; vakuum-artiger Prozessnachweis bei
   zeitgekappt-verwaistem Start).
2. **N2 entweder beheben oder die Commithistorie/Doku ehrlich korrigieren** — die
   Behauptung „R3 BEHOBEN" ist im jetzigen Zustand falsch.

N3–N5 sind Hinweise ohne Abnahmerelevanz. R7 bleibt wie im Erstreview eine nicht
unabhängig verifizierte Selbstauskunft; die Testsubstanz ist stichprobenartig bestätigt.
