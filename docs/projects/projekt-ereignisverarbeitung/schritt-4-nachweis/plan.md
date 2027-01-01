# Umsetzungsplan — Schritt 4: Verarbeitungskontinuität des Orchestrierungs-Hosts

Eingaben: `requirement.md`, `inventory.md` (+ Detaildokumente). Verbindliche AKs 1–5 aus dem Projektplan.

## Scope-Klärung

**Verarbeitungseinheit:** Die projektbezogene Orchestrierungs-Host-Schleife
(`ProjectOrchestrationSessionHost`), ihre Registry/Manager-Umgebung
(`ProjectOrchestrationSessionManager`, `ProjectOrchestrationHostRegistry`,
`ProjectOrchestrationRecoverySupervisor`) sowie die SQLite-Anbindung der Anwendung.

**Auslösende Ereignisse:** intern — Schleifenfehler, Turn-Hänger, Watchdog-Takt; extern —
Ereignis-Ingest, App-Neustart (unverändert).

**Erwartete Wirkung:** Kein stiller Host-Tod, kein unbegrenzt hängender Turn, keine endogenen
`database is locked`-Fehler, periodischer Wiederanstoß ohne externes Ereignis, sichtbare
Eskalation bei Dauerversagen.

**Umgang mit noch nicht vorhandenen Objekten:** Es werden keine neuen persistenten Entitäten,
Felder oder Enum-Mitglieder erzeugt (reine Laufzeit-/Konfigurationsänderung) —
Backup-Vollständigkeit und EnumCoverageTests sind nicht betroffen. Die UI-Erweiterung nutzt den
bestehenden Laufzeitstatus-Mechanismus (neuer unabhängiger Slot, kein persistiertes Feld).

**Scope-Ausschlüsse:**
1. *Kein automatischer Fallback in den klassischen Modus* — bleibt explizit ausgeschlossen
   (Projekt-Design, kein Verzicht gegenüber Nutzererwartung).
2. *Keine quantitative Latenzgarantie* für die Wiederbelebung (Projektplan: ausdrücklich nicht
   gefordert). Der Watchdog-Takt ist ein Best-Effort-Intervall.
3. *Keine Änderung der ACP-Backend-Implementierungen* (Copilot/Devin/Recording): Das
   Turn-Timeout wird host-seitig implementiert; die kooperative Cancellation-Semantik der
   Backends bleibt unverändert. (Status: bestätigt — technische Detailfreiheit, keine
   Nutzererwartung betroffen.)

## Entscheidungen (mit Begründung)

**E1 — Turn-Timeout-Dauer: 10 Minuten (produktiv), testweise injizierbar.**
Der Projektplan nennt keine Zahl. Ableitung: Der Erprobungsschaden (19 Minuten ohne
jede Reaktion) muss mit großem Abstand unterschritten werden; zugleich bearbeitet der
Orchestrierer in einem Turn u. U. mehrere MCP-Werkzeugaufrufe mit echten Netzoperationen
seriell — Minutenwerte sind legitim, ein Timeout im Sekunden-/Kleinminutenbereich würde
gesunde Turns abschießen. 10 Minuten liegt deutlich unter dem Schadenswert und deutlich
über plausiblen Batch-Bearbeitungszeiten reiner Vermittlungstätigkeit. **Dies ist eine
Produktentscheidung mit Restunsicherheit und wird im Abschlussbericht mit Optionen
(5/10/15 Minuten, ggf. einstellbar) zur Bestätigung eskaliert** — die Implementierung macht
die Dauer über einen einzigen injizierbaren Parameter änderbar.

**E2 — Behandlung bei Turn-Timeout: kontrollierter Session-Neuaufbau mit Unsicherheitsmarker.**
Der Plan nennt genau diese Variante als erstes „z. B." — sie liegt vollständig auf bereits
gebauter, testgedeckter Recovery-Mechanik: Der Turn wird über `Task.WaitAsync(timeout)`
verlassen (ohne auf kooperative Cancellation des hängenden Agenten vertrauen zu müssen),
die Zustellung gilt als nicht quittiert (Batch/Prompt wird wie bei jedem Zustellfehler mit
Recovery-Hinweis/Unsicherheitsmarker wieder vorgehalten), die Session wird entsorgt
(Prozessende beendet den hängenden Turn als Nebeneffekt; die verwaiste Task wird zuverlässig
beobachtet — kein unobserved fault) und kontrolliert neu gestartet. Eskalation bei
Wiederholung erfolgt über AK5 (Watchdog zählt anhaltende Fehlfolgen). Die harte Kappung des
gesamten Turns ist damit der Timeout selbst; kein zusätzlicher Kill-Schalter nötig.

**E3 — SQLite-Härtung: Busy-Timeout 30 s je Verbindung + WAL je Datenbank.**
Zentral in `Softwareschmiede.Infrastructure.Data`:
- `SqliteHardening` liefert die gehärtete Verbindungszeichenfolge (`Default Timeout`=30 über
  `SqliteConnectionStringBuilder`) und wendet `PRAGMA busy_timeout` + `PRAGMA journal_mode=WAL`
  beim Verbindungsöffnen an. Umsetzung über einen `DbConnectionInterceptor`
  (`SqliteHardeningConnectionInterceptor`), der beim Öffnen jeder Verbindung beide Pragmas
  setzt — damit greift die Härtung unabhängig davon, wer den DbContext erzeugt, solange der
  Interceptor registriert ist. WAL ist persistent in der Datenbankdatei; busy_timeout gilt je
  Verbindung. Kein Retry nötig — AK1 erlaubt die Oder-Kombination ausdrücklich.
- Registrierung produktiv in `App.xaml.cs` (AddDbContext) und im Test-Harness
  (`OrchestrationSessionHarness`), damit die Orchestrierungs-Testsuite — die endogene
  Lock-Fehlerquelle — die Härtung tatsächlich fährt.

**E4 — Watchdog: periodischer Hintergrund-Loop im `ProjectOrchestrationSessionManager`.**
- Intervall produktiv 60 s (testweise injizierbar). Begründung: weit unter jeder fachlich
  spürbaren Verzögerung, weit über jeder DB-Lastrelevanz bei wenigen Projekten; der Rescan
  ist ohnehin idempotent und cheap im Leerlauf (eine gruppierte Abfrage).
- Je Takt: (a) `RunPendingWorkRescanAsync` — erbt vollständig die Schalter-Gates
  (deaktivierte Projekte werden nicht geweckt; Zwischenprompt-Ausnahme; Completing), keine
  eigene neue Gate-Logik, kein Aufweichen der Schritt-1-Semantik; (b) Turn-Blockade-Backstop:
  Hosts, deren Turn trotz in-band Timeout hart überzogen ist (Schwelle: das Doppelte des
  Turn-Timeouts als defense-in-depth), werden über einen neuen host-seitigen
  Watchdog-Abbruch (`RequestWatchdogAbort()` — bricht das schleifeneigene Abbruchtoken,
  ohne Pluginwechsel-/Abschluss-Semantik zu setzen) beendet; der Eintrag endet, der nächste
  Rescan-Takt belebt den Host mit durablem Stand neu; (c) Eskalationsprüfung für AK5.
- Fehler im Watchdog selbst beenden ihn nie lautlos: Jeder Takt ist vollständig abgesichert,
  der Loop läuft bis zum Manager-Shutdown weiter.

**E5 — AK2-Absicherung: Fehlerbehandlungs- und Cleanup-Pfad individuell gekapselt.**
- Im Catch-Block der Host-Schleife werden `TeardownSessionAsync` und `RecordTranscriptAsync`
  einzeln in nicht-werfende Hüllen gefasst (Fehler → Log + `_lastUnhandledError`-Eskalation);
  der Neustart-Backoff und `continue` werden in jedem Fall erreicht — der angekündigte
  kontrollierte Neustart erfolgt damit tatsächlich.
- Der `finally`-Block (Pluginwechsel-Reset, kontrollierter Abschluss) wird ebenfalls gegen
  Escape abgesichert: Einzelne Teilschritte gekapselt, Gesamtfehler wird als sichtbarer
  eskalierter Fehlerzustand (`_lastUnhandledError` + LogError) festgehalten statt die
  Schleife unkommentiert enden zu lassen.
- Zusätzlich äußerster Fang um die gesamte Schleife: Selbst ein nicht enumerierbarer Fehler
  außerhalb der inneren Blöcke endet als eskalierter, geloggter Endzustand
  (`CurrentActivity`/`LastUnhandledError` gesetzt), niemals lautlos.

**E6 — AK5-Meldung: neuer unabhängiger Slot im `SmartOrchestrationRuntimeStatus`.**
Analog zum Quarantäne-Vorbild: `ReportHostContinuity`/`ClearHostContinuity`,
Snapshot-Erweiterung mit Default-Parametern (rekordkompatibel), Anzeige im
`SettingsViewModel` als weitere Laufzeitdiagnose-Zeile (bestehende ResX-Texte wo möglich;
neue UI-Texte in Resources de+en — es ist nur eine kurze Label-Erweiterung). Auslöser im
Watchdog: Projekte, deren Host über einen Eskalationsschwellenwert (`ConsecutiveFailureCount
>= 5` — aufeinanderfolgende Session-/Zustellfehler ohne Zwischenerfolg) hinaus dauerhaft
erfolglos bleiben oder deren Wiederbelebung wiederholt fehlschlägt, werden namentlich
(Namensauflösung wie beim Quarantäne-Resolver) gemeldet; sobald kein Projekt mehr über der
Schwelle liegt, wird der Zustand gelöscht. Verwertbar heißt: Projektname, seit wann, was
versucht wird, was der Anwender tun kann (Plugin-/CLI-Konfiguration prüfen, Projekt
pausieren/reaktivieren).

## Umsetzungsschritte

1. **AK1 SQLite-Härtung:** `SqliteHardening` + `SqliteHardeningConnectionInterceptor` in
   `src/Softwareschmiede/Infrastructure/Data/`; Registrierung in `App.xaml.cs` und
   Test-Harness.
2. **AK3 Turn-Timeout:** Host-Konstruktorparameter `turnTimeout` (nullable, Default
   10 min) durch Manager-Konstruktor durchgereicht (Muster wie `sessionDisposeTimeout`);
   `SendPromptWithTurnTimeoutAsync`-Hülle im Host an allen drei Zustellstellen;
   `OrchestrationTurnTimeoutException`; Turn-Verfolgung (`IsTurnInProgress`,
   `TurnStartedUtc`, `CurrentTurnTimeout` für den Watchdog); verwaiste Turn-Tasks beobachtet.
3. **AK2 Cleanup-Härtung:** nicht-werfende Hüllen im Catch- und finally-Block von `RunAsync`;
   äußerster Schleifenfang mit eskaliertem Endzustand.
4. **AK4 Watchdog:** Hintergrund-Loop im Manager (Start in der Erzeugung, Abbruch über
   `_lifetimeCancellation`, harte Fehlerkapselung je Takt); `RequestWatchdogAbort` im Host;
   Registry-Auskopplung beendeter Einträge bleibt bestehendem `EnsureHost`-Verhalten überlassen.
5. **AK5 Eskalation:** RuntimeStatus-Slot + Snapshot + SettingsViewModel-Anzeige + ResX (de/en);
   Watchdog-Auswertung mit Projektnamen-Auflösung.
6. **Tests** (siehe unten), dann Format-Gate, Dokumentation, Commit.

## Akzeptanzszenarien (überprüfbar)

**Szenario 1 (Happy Path, AK4-Kern):** Smarte Orchestrierung aktiv, Projekt aktiviert.
Ein Ereignis wird durable eingespeist, aber kein externer Wiederanstoß erfolgt (simuliert:
Ingest ohne Notify — bzw. Host stirbt nach der Aufnahme). Ohne jedes neue externe Ereignis
wird das Ereignis spätestens nach dem Watchdog-Takt verarbeitet: Der durable Endzustand ist
`Completed`, ein Batch-Prompt erreichte den Agenten.

**Szenario 2 (AK3, der 19-Minuten-Schaden):** Der gefälschte Agent hängt im Turn
(PromptHandler kehrt nie zurück). Nach Ablauf der injizierten Turn-Frist (statt 19 Minuten:
testweise 1–2 s) wird der Turn beendet, der Batch mit Unsicherheitsmarker wieder vorgehalten,
die Session neu aufgebaut; nach Gesundung des Agenten werden das Ereignis und nachfolgende
Ereignisse vollständig verarbeitet — kein unbegrenztes Blockieren.

**Szenario 3 (AK2, Catch-Block-Escape):** Zustellfehler tritt auf; der testseitig injizierte
Fehler im Cleanup-Pfad (Teardown/Transcript) wirft. Die Host-Schleife läuft dennoch weiter:
Der kontrollierte Neustart erfolgt, nachfolgende Ereignisse werden verarbeitet, der Host ist
nicht tot (`RunTask` nicht abgeschlossen), der Zusatzfehler ist als eskalierter Zustand
sichtbar.

**Szenario 4 (AK1):** Zwei gehärtete Verbindungen auf derselben SQLite-Datei: Ein Writer hält
die Schreibtransaktion kurz; der zweite Writer wartet (busy_timeout) und wird erfolgreich,
statt sofort mit `database is locked` zu scheitern; `PRAGMA journal_mode` ist `wal` nach der
Härtung. Negativkontrolle: ungehärtete Verbindung scheitert sofort.

**Szenario 5 (AK5):** Der Agentenstart schlägt dauerhaft fehl. Nach Überschreiten der
Eskalationsschwelle meldet der Laufzeitstatus eine verwertbare, projektnamentlich benannte
Host-Kontinuitätsdiagnose; nach Gesundung und erfolgreicher Verarbeitung wird sie gelöscht.

**Szenario 6 (Schalter-Vorrang, Regressionsschutz Schritt 1):** Deaktiviertes Projekt mit
durablem pending Stand: Der Watchdog weckt es nicht — kein Host, kein Batch, keine
Dauerverarbeitung; mit vorgehaltenem Benutzer-Zwischenprompt greift weiterhin nur die
Zwischenprompt-Ausnahme (prompt-only). Bestätigt durch die bestehenden
`ProjectOrchestrationSmartEnabledTests` plus Watchdog-spezifischer Ergänzung.

## Testplan

Neue/erweiterte Tests (alle in `src/Softwareschmiede.Tests`, Kategorie Standard-Lane):
1. `SqliteHardeningTests` — Szenario 4 (busy_timeout wirkt, WAL gesetzt, Negativkontrolle).
2. `ProjectOrchestrationTurnTimeoutTests` — Szenario 2; zusätzlich: gesunder Turn unter der
   Frist bleibt ungestört; Zwischenprompt-Pfad und Initialprompt nutzen dieselbe Frist.
3. `ProjectOrchestrationHostResilienceTests` — Szenario 3 (Catch-Block-Escape über testseitig
   injizierte Cleanup-Fehler-Hooks, Muster analog der bestehenden Manager-Failure-Hooks).
4. `ProjectOrchestrationWatchdogTests` — Szenario 1 (Wiederanstoß ohne externes Ereignis),
   turn-blockierte Host-Wiederbelebung (Watchdog-Backstop), Szenario 5 (Eskalation + Löschung),
   Szenario 6 (Schalter-Vorrang unter Watchdog-Bedienung).
5. Regression: bestehende Suiten `ProjectOrchestrationSessionHostTests`,
   `ProjectOrchestrationSmartEnabledTests`, Pluginwechsel-/Dispose-Budget-Suiten müssen
   unverändert grün bleiben.

E2E/UI: Die einzige UI-Auswirkung ist eine zusätzliche Diagnosezeile im bestehenden
Einstellungsbereich (gleicher Mechanismus wie die bereits vorhandene Quarantäne-Zeile) —
kein neuer Benutzerfluss, kein neuer Dialog. Die reale End-to-End-Abnahme der
Orchestrierung erfolgt projektseitig extern (produktive Testinstallation); lokal wird die
Abnahme durch die vollautomatisierten Harness-Tests mit echtem MCP-Loopback geführt (das
etablierte Nachweisniveau der Schritte 1–3, vgl. schritt-1/3-nachweis).

## Querschnittsliste (repoweite Prüfung)

- Alle `UseSqlite`-Produktivstellen: nur `App.xaml.cs:295` — erfasst. Design-Time-Factory
  ohne Lock-Relevanz. Teststellen: Harness zentral, einzelne Tests nutzen eigene Contexts —
  nicht alle umstellbar; die endogene Fehlerquelle ist die Orchestrierungssuite (Harness),
  deren Härtung der AK genügt.
- `SendPromptAndWaitTurnEndAsync`-Implementierungen bleiben unverändert (Timeout host-seitig).
- Neue persistierte Felder/Enums: keine — Backup-DTOs und EnumCoverageTests unberührt.
- Neue UI-Texte: minimal (ein Label), ResX de+en.

## Offene Punkte

Keine. (Die Timeout-Dauer ist als begründete Entscheidung E1 getroffen und wird als
Produktentscheidung im Abschlussbericht zur Bestätigung eskaliert — sie blockiert die
Umsetzung nicht, weil sie über genau einen Parameter änderbar ist.)
