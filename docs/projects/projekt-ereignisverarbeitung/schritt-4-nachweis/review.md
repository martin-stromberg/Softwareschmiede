# Unabhängiges Review — Schritt 4: Verarbeitungskontinuität des Orchestrierungs-Hosts

Geprüft: Commit `eb93d639` gegen `plan.md` und die Akzeptanzkriterien AK1–AK5 aus
`docs/projects/projekt-ereignisverarbeitung/project-plan.md` (Schritt 4). Prüfung am realen
Code des ausgecheckten Branches, nicht an Selbstauskünften. Der behauptete volle
Testlauf (3859 grün) wurde **nicht** unabhängig nachvollzogen (Laufzeit ~7 min); die
Testdateien und ihre Aussagen wurden jedoch inhaltlich gelesen und sind substanziell.

---

## AK1 — SQLite-Härtung (Busy-Timeout/WAL): **Erfüllt**

- Produktive Registrierung verifiziert: `src/Softwareschmiede.App/App.xaml.cs:293-303` —
  `AddInterceptors(new SqliteHardeningConnectionInterceptor())` direkt am einzigen
  produktiven `UseSqlite` (Z. 295).
- Der Interceptor `src/Softwareschmiede/Infrastructure/Data/SqliteHardeningConnectionInterceptor.cs`
  setzt in `ConnectionOpened`/`ConnectionOpenedAsync` (Z. 43-56) `PRAGMA busy_timeout=30000`
  je Verbindung und `PRAGMA journal_mode=WAL` einmalig je Datenbankdatei
  (`ShouldApplyWal`, Z. 107-114, prozessweite Einmalmarkierung — zulässig, da WAL persistent
  in der Datei ist).
- Umgehungsprüfung: repoweit existieren nur zwei weitere `UseSqlite`/`SqliteConnection`-Stellen
  außerhalb von Tests — die Design-Time-Factory (`SoftwareschmiedeDbContextDesignTimeFactory.cs:12`,
  ohne Lock-Relevanz, da nur für Migrationstooling) und der `PendingDatabaseCopyProcessor`
  (Backup-Restore-Kopiermpfad, kein Orchestrierungs-Konkurrenzpfad). Kein produktiver DbContext
  umgeht den Interceptor.
- Test-Harness gehärtet: `OrchestrationSessionHarness.cs` registriert denselben Interceptor
  (Diff verifiziert) — die endogene Lock-Fehlerquelle (Orchestrierungssuite) fährt die Härtung.
- Tests `SqliteHardeningTests.cs` mit Positivnachweis (Wartezeit > 1,5 s statt sofortigem
  SQLITE_BUSY) und Negativkontrolle vorhanden und substanziell.

## AK2 — Fehlerbehandlungs-/Cleanup-Pfad beendet die Schleife nicht lautlos: **Erfüllt**

- `ProjectOrchestrationSessionHost.cs:447-480`: Im Catch der Zustellschleife sind
  Teardown (`teardown-after-error`) und Transcript (`transcript-after-error`) einzeln über
  `RunErrorCleanupStepAsync` (Z. 569-584) nicht-werfend gekapselt; `RecordLifecycleAuditAsync`
  ist intern selbst abgesichert (Z. 1612-1616); das Backoff-Delay ist separat gegen Abbruch
  gefangen. Backoff und `continue` werden damit in jedem erreichbaren Fall erreicht.
- `RunErrorCleanupStepAsync` fängt `Exception` vollständig, setzt `_lastUnhandledError`
  (sichtbarer, eskalierter Zustand) und loggt — kein stilles Verschlucken.
- Äußerster Fang (Z. 499-510) plus `finally` mit verschachteltem `try/catch/finally`
  (Z. 511-559): `_loopEnded.TrySetResult()` liegt im innersten `finally` (Z. 557) und wird
  selbst dann erreicht, wenn der Abschlusspfad selbst wirft.
- Gegenprobe „Ausnahme IM äußersten Catch": Der äußerste Catch (Z. 506-509) besteht aus
  String-Verkettung, `Redact` und `LogError`. Würfe hier (praktisch kaum vorstellbar) laufen
  in das `finally` (Z. 511), dessen innerer Catch (Z. 548) die Cleanup-Teilschritte absichert;
  `_loopEnded` wird trotzdem gesetzt. Die Ausnahme selbst würde dann die RunTask faulten —
  das wäre ein Host-Tod, aber **kein lautloser**: Die Watchdog-Eskalation wertet
  `RunTask.IsCompleted` als unhealthy aus (`ProjectOrchestrationSessionManager.cs:962-964`)
  und der Rescan ersetzt den verwaisten Eintrag (`ProjectOrchestrationHostRegistry.cs:57-66`).
  Restrisiko als R4 vermerkt.
- Test `ErrorCleanupFailure_ShouldNotKillHostLoop_ControlledRestartStillHappens` injiziert den
  Cleanup-Fehler real über den Hook und weist Verarbeitungsabschluss nach — substanziell.

## AK3 — Turn-Überwachung mit Timeout: **Erfüllt** (mit Residualbefund R1/R2)

- Alle drei Zustellstellen gefristet — verifiziert:
  - Batch: `ProjectOrchestrationSessionHost.cs:845`
  - Zwischenprompt: Z. 774
  - Initialprompt: Z. 1163
  alle über `SendPromptWithTurnTimeoutAsync` (Z. 890-919). Die Frist hängt nicht an
  kooperativer Cancellation: `sendTask.WaitAsync(_turnTimeout, ct)` kehrt auch dann, wenn der
  Agent das Abbruchtoken ignoriert; zusätzlich kooperative Kappung über
  `turnCancellation.CancelAfter` (Z. 895-896).
- Verwaiste Turn-Tasks: `ObserveAbandonedTurnTask` (Z. 924-932) in beiden Verlassenswegen
  (Timeout Z. 904, host-seitiger Abbruch Z. 911) — kein unobserved fault. Die verwaiste Task
  **kann nicht in den durable Stand schreiben**: sämtliche Persistenz (`PersistAgentUpdatesAsync`,
  Batch-Completion) liegt im Host-Flow hinter dem erfolgreichen await; der Batch ist über
  `CloseDeliveryBatch` im finally (Z. 877) geschlossen und der Tokenwiderruf im Teardown
  schneidet den Alt-Agenten vom MCP ab.
- Nicht quittierte Zustellungen werden wieder vorgehalten: Batch mit
  `ResetBatchToPendingAsync` + Recovery-Hinweis (Z. 858-873), Zwischenprompt mit
  `DeliveryError` und AttemptCount-Recovery (Z. 795-812).
- Der 19-Minuten-Schaden ist als reproduzierter Testfall abgedeckt
  (`TurnTimeout_ShouldEndHangingTurn_AndRebuildSessionWithUncertaintyMarker` — simuliert
  nicht-kooperativen Hänger inkl. ignoriertem Abbruchtoken, also exakt den Schadensfall)
  plus Gegenprobe für gesunde Turns.
- **Planabweichung (gering):** Der Testplan des Plans versprach zusätzlich den Nachweis, dass
  „Zwischenprompt-Pfad und Initialprompt dieselbe Frist" nutzen — ein solcher Test existiert
  nicht (0 Treffer in der Continuity-Suite). Die code-seitige Tatsache (alle drei Stellen
  nutzen denselben Wrapper) ist verifiziert, der versprochene Test fehlt jedoch.
- **Verhaltenszäsur ehrlich:** Die Umstellung der drei Pluginwechsel-Tests auf
  `DisposeCompletionBarriersByProjectId` ist gerechtfertigt und verwässert die Testaussage
  nicht: Vorher blockierte ein hängender Turn die Beendigung, weil der Host den
  Backend-Aufruf direkt awaitete; jetzt beendet `WaitAsync(ct)` das Warten abbruchseitig
  unabhängig von der Turn-Rückkehr — die alte Blockade existiert produktiv nicht mehr, der
  Test hätte die alte Simulationsgrundlage gegen eine nicht mehr existierende Realität
  behalten. Der verbleibende ehrliche Nicht-Ende-Nachweis (Entsorgung endet nicht →
  Prozessende nicht nachweisbar → Quarantäne/Reaper) ist real: Der `_sessionDisposeTimeout`
  deckelt zwar das Warten, aber die Evidence bleibt dann fail-closed offen
  (`TeardownSessionCoreAsync`, Z. 1517-1537). Die State-Machine-Assertionen der drei Tests
  sind unverändert.

## AK4 — Periodischer Watchdog/Rescan: **Erfüllt** (mit Residualbefund R1/R3/R5)

- Watchdog läuft produktiv: `App.xaml.cs:515-522` übergibt
  `watchdogInterval: DefaultWatchdogInterval` (60 s, Manager Z. 79); Start in der
  Manager-Erzeugung (Z. 214-215), Abbruch über `_lifetimeCancellation`, je Takt vollständig
  fehlerkapselt (Z. 829-842) plus äußerster Fang (Z. 845-848).
- Verstorbene Hosts: `RunPendingWorkRescanAsync` (Z. 1023-1096) re-notifiziert alle Projekte
  mit durablem pending/delivered/processing-Stand oder offenen Zwischenprompts;
  `EnsureHost` ersetzt Einträge mit abgeschlossener RunTask (`ProjectOrchestrationHostRegistry.cs:57-66`).
- Turn-blockierte Hosts: `AbortTurnBlockedHosts` (Z. 891-917) — harte Kappe 2× Turn-Frist,
  `RequestWatchdogAbort` bricht nur das schleifeneigene Token ohne Pluginwechsel-/Abschluss-Semantik
  (`ProjectOrchestrationSessionHost.cs:176-181`); der Folgetakt belebt über den Rescan neu.
  Test `Watchdog_ShouldAbortTurnBlockedHost_AndReviveProcessing` weist den Zyklus real nach.
- **Schritt-1-Gates respektiert — Gegenprobe bestanden:** Der Rescan filtert deaktivierte
  Projekte doppelt: in der Kandidatenmenge (Z. 1060-1066) und pro Projekt erneut in
  `ResumeProjectIngestAsync` (Z. 779-800). Deaktivierte Projekte werden niemals geweckt;
  die Zwischenprompt-Ausnahme ist konsistent zur host-internen Semantik (ausdrückliche
  Anwenderaktion darf die Session starten, die ereignisgetriebene Batchbildung bleibt über
  `IsSmartOrchestrationEnabledAsync` in `PrepareNextDeliveryAsync`, Z. 707-711, gesperrt);
  `Completing`-Projekte werden übersprungen. Test
  `Watchdog_ShouldNotWakeDisabledProjects_NorEscalateThem` deckt genau das ab (kein Host,
  kein Batch, keine Eskalation, Fortsetzung erst nach Reaktivierung).
- Test `Watchdog_ShouldProcessDurableWork_WithoutAnyExternalEvent` belegt den AK-Kern
  (kein Notify, nur Watchdog → Completed).

## AK5 — Verwertbare Anwender-Meldung bei Dauerversagen: **Erfüllt** (mit Residualbefund R3)

- Eskalationslogik `EvaluateHostContinuityEscalationAsync` (Manager Z. 928-1013): zählt
  aufeinanderfolgende betroffene Takte projektweise, Schwelle 5 (produktiv ≈ 5 Minuten),
  Reset bei Gesundheit oder Wegfall der durablem Arbeit, Löschung via `ClearHostContinuity`,
  sobald kein Projekt mehr über der Schwelle liegt (Z. 986-990) sowie bei deaktiviertem
  Smart-Modus (Z. 859-866).
- Verwertbarkeit: Die Meldung benennt das/die Projekte namentlich (Namensauflösung Z. 992-1007),
  benennt die durable Absicherung („gehen nicht verloren"), was automatisch weiter versucht
  wird und was der Anwender tun kann (Plugin-/CLI-Konfiguration prüfen, Projekt pausieren) —
  handlungsleitend statt nur Fehlertext. `HostContinuitySinceUtc` liefert das „seit wann" für
  die Anzeige (`SettingsViewModel.cs:628-632`).
- Unabhängiger Slot in `SmartOrchestrationRuntimeStatus` (`ReportHostContinuity`/
  `ClearHostContinuity`), wird von den anderen Löschpfaden nicht angetastet — wie geplant.
- Deaktivierte Projekte eskalieren nie über Ereignisarbeit (Kandidatenmenge auf
  `enabledProjectIds` beschränkt, Z. 955); Zwischenprompt-only-Kandidaten eskalieren —
  plan- und schritt-1-konform.
- Test `Watchdog_ShouldEscalateSustainedFailure_AsActionableUserMessage_AndClearAfterRecovery`
  weist Meldung, Projektnamen und Löschung nach Gesundung real nach.

---

## Residualbefunde

**R1 (mittel) — Hänge außerhalb des Turns sind weiterhin stumm und unbegrenzt.**
Die Turn-Frist gilt nur für `SendPromptAndWaitTurnEndAsync`. `backend.StartAsync`,
`LoadSessionAsync` und `StartNewSessionAsync` in `EnsureSessionAsync`
(`ProjectOrchestrationSessionHost.cs:996-1106`) besitzen **keine** Zeitkappe. Hängt eine
Session-Etablierung (z. B. der ACP-Handshake oder `session/load` eines korrupten Bestands),
ist der Host weder verstorben (RunTask läuft) noch turn-blockiert (`_turnStartedUtcTicks`
wird erst im Prompt-Versand gesetzt) noch fehlerhaft (`LastUnhandledError` bleibt leer):
Der Watchdog-Backstop greift nicht (kein Turn in progress), die Eskalation zählt den Host
als gesund (`Manager Z. 962-965` — kein Kriterium erfüllt), die Schleife blockiert alle
Folgezustellungen unbegrenzt bei lebendem Host. Das ist exakt die Schadensklasse, die
Schritt 4 beseitigen soll — nur eine Streifenbreite neben dem behandelten Turn. AK-wörtlich
nicht verletzt (AK3/AK4 sprechen von Turns), fachlich aber der größte verbleibende
Kontinuitätsblindfleck. Empfehlung: Zeitkappe um den Sessionstart-Block oder ein
„Schleifen-Fortschritts"-Heartbeat als Watchdog-Kriterium.

**R2 (niedrig) — Verwaiste Turn-Tasks können bei nicht-endender Entsorgung akkumulieren.**
Beendet die Session-Entsorgung nicht (Dispose-Timeout greift, `_sessionDisposeTimeout`), kann
der Agentenprozess samt verwaistem Turn weiterleben; zwar ist der MCP-Zugang über den
unabhängig versuchten Tokenwiderruf gekappt, aber Prozess/Task-Ressourcen akkumulieren je
Timeout-Ereignis (gebremst durch das Fehler-Backoff, unbegrenzt im worst case). Der
Teardown-Nachweis wird im Fehlerpfad nicht ausgewertet (`teardown-after-error` ignoriert die
Evidence, Z. 467) — außerhalb des Pluginwechsels gibt es keinen Reaper für solche
Alt-Prozesse. Im Erprobungsschaden-Szenario (kooperatives Prozessende) irrelevant, bei
wirklich verklemmten Prozessen ein echter Rest-Verlust der Kontinuitätsgarantie.

**R3 (niedrig) — Eskalationslücke im Backstop-Pfad.**
Der Watchdog-Abbruch (`RequestWatchdogAbort`) beendet die Schleife als sauberen Abbruch:
`_consecutiveFailures`/`_lastUnhandledError` werden nicht gesetzt, und der neu belebt Host
beginnt zählerlos. Ein Projekt, dessen Turns strukturell immer hängen **und bei dem das
in-band-Timeout versagt** (genau die Lage, für die der Backstop existiert), zykelt
hang→abort→revive ohne jemals zu eskalieren. Praktisch unwahrscheinlich (`WaitAsync` ist
Framework-zuverlässig), aber der Backstop-Pfad selbst ist eskalationsblind — defense in
depth hat hier kein eigenes Fehlergedächtnis.

**R4 (niedrig) — Faulted RunTask ist nicht fehlerbeobachtet.**
Entkommt entgegen aller Kapselung doch eine Ausnahme aus `RunAsync` (z. B. ein Wurf im
äußersten Catch selbst), endet die RunTask faulted ohne jede Beobachtung — potenziell
unobserved task exception. Die fachliche Kontinuität ist auch dann über den Watchdog
gegeben (`RunTask.IsCompleted` → unhealthy → Eskalation/Neubelebung), die Reinheit der
„niemals lautlos"-Garantie wäre mit einer `ContinueWith`-Fehlerbeobachtung am
`Task.Run` in `EnsureHost` (`ProjectOrchestrationHostRegistry.cs:60`) vollständig.

**R5 (niedrig, vorbestehend — nicht diesem Commit zuzurechnen) — Synchrone Dispose unter
Registry-Sperre bremst die Wiederbelebung aller Projekte.**
`EnsureHost` führt `existing?.Host.DisposeAsync().AsTask().GetAwaiter().GetResult()`
synchron unter der Registry-Sperre aus (`ProjectOrchestrationHostRegistry.cs:61`). Die
Entsorgung kann bis zu ~25 s dauern (Dispose-Timeout + Widerrufs-Timeout + Gate-Warte);
in dieser Zeit blockieren die Host-Sicherstellungen **aller** Projekte — auch die
Watchdog-Wiederbelebung unbeteiligter Projekte. Gedeckelt, nicht unbegrenzt, aber ein
konkurrierender Bremsklotz genau auf dem AK4-Pfad. Der Mechanismus ist älter als dieser
Schritt; Schritt 4 baut darauf auf, ohne ihn zu verschlechtern.

**R6 (hinweis) — Plan-Testabweichung ohne Test für Initial-/Zwischenprompt-Frist.**
Der Testplan versprach den Nachweis, dass alle drei Zustellstellen dieselbe Frist nutzen;
existiert nur code-seitig (verifiziert), nicht als Test. Die Batch-Stelle ist testgedeckt,
die beiden anderen nicht. Angesichts des gemeinsamen Wrappers geringes Risiko, aber eine
ehrliche Lücke gegenüber dem eigenen Plan.

**R7 (hinweis) — Testergebnis nicht unabhängig verifiziert.**
Der behauptete grüne Finallauf (3859/3862) stammt aus der Selbstauskunft
(`test-results.md`); er wurde in diesem Review nicht erneut ausgeführt. Die neuen Tests
sind inhaltlich substanziell und keine Schein-Asserts (Stichproben: echte Hänger-Simulation,
echte Gate-Prüfungen, Negativkontrollen). Das ehrlich protokollierte Flakiness-Protokoll
zweier Umgebungstests ist plausibel, bleibt aber eine Selbstauskunft.

---

## Gesamturteil

Alle fünf Akzeptanzkriterien sind am Code nachweislich und substanziell erfüllt; die
behauptete Verhaltenszäsur (hängende Turns blockieren die kontrollierte Beendigung nicht
mehr) ist real und die Testumstellung ehrlich statt verwässert. Der einzige fachlich
nennenswerte Restbefund ist R1: Hänge in der Session-Etablierung (außerhalb des Turns)
bleiben weiterhin stumm, unbegrenzt und watchdog-unerkennbar — dieselbe Schadensklasse,
einen Halbschritt neben dem behandelten Pfad. R1 sollte vor Projektfortschritt mindestens
als bekanntes Restrisiko in die Projektakte (oder als Korrekturaufgabe) übernommen werden.
