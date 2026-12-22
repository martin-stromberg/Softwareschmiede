# Anforderung (übersetzt)

**Anforderungstyp:** Feature-Wunsch (mit Fehlerbehebungsanteil — zwei reproduzierte Erprobungsschäden)
**Quelle:** `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Schritt 4 (verbindlich), Risikozeile M3

## Titel

Verarbeitungskontinuität des Orchestrierungs-Hosts — inklusive Turn-Überwachung

## Ausgangslage / beobachtetes Fehlverhalten

Zwei in der Erprobung reproduzierte Schäden plus strukturelle Resilienzlücken:

1. **Stiller Host-Tod:** Eine Ausnahme im nicht abgesicherten Cleanup-/Audit-Teil des
   Fehlerbehandlungsblocks von `ProjectOrchestrationSessionHost.RunAsync` (Catch-Block ab
   Zeile 388: `TeardownSessionAsync()`, `RecordLifecycleAuditAsync()`, `RecordTranscriptAsync()`
   ohne eigene Absicherung) kann die Host-Schleife beenden, ohne dass der angekündigte
   „kontrollierte Neustart" erfolgt. Es gibt keinen periodischen Watchdog
   (`ProjectOrchestrationHostRegistry.EnsureHost` ohne Continuation/Überwachung des RunTasks).
2. **Hängender Turn bei lebendem Host (M3, der 19-Minuten-Erprobungsschaden):**
   `SendPromptAndWaitTurnEndAsync` blockiert bis zum quittierten Turn-Ende — ohne Timeout.
   Ein hängender ACP-Turn blockiert alle Folgezustellungen des Projekts unbegrenzt bei
   vollständig lebendem Host.
3. **SQLite ohne Lock-Resilienz:** `App.xaml.cs:295` — `options.UseSqlite($"Data Source={dbPath}")`
   ohne Busy-Timeout, ohne WAL, ohne Retry; wiederholte endogene `database is locked`-Fehler
   in Tests und produktiv unter Schreibkonkurrenz.
4. **Kein periodischer Wiederanstoß:** Liegengebliebene durable Arbeit wird nur nach
   App-Neustart, Pluginwechsel oder transientem Rescan-Fehler erneut angestoßen — ein
   verstorbener Host ohne neues externes Ereignis bleibt tot.
5. **Schweigen bei Dauerversagen:** Dauerhaft erfolglose Wiederbelebung erzeugt keine
   verwertbare Anwender-Meldung.

## Akzeptanzkriterien (verbindlich aus Schritt 4)

1. **AK1:** Die produktive SQLite-Konfiguration ist gegen Locking abgehärtet
   (Busy-Timeout/WAL/Retry oder gleichwertig); wiederholte endogene `database is locked`-Fehler
   treten in den Tests nicht mehr auf. `[lokal verifizierbar]`
2. **AK2:** Fehler innerhalb des Fehlerbehandlungs-/Cleanup-Pfads beenden die Host-Schleife
   nicht lautlos; der angekündigte kontrollierte Neustart erfolgt tatsächlich oder es entsteht
   ein sichtbarer, eskalierter Fehlerzustand. `[lokal verifizierbar]` (Test des Catch-Block-Escape)
3. **AK3:** Turn-Überwachung mit Timeout: Ein hängender ACP-Turn wird nach einer definierten
   Frist erkannt und mit definierter Behandlung beendet (kein unbegrenztes Blockieren aller
   Folgezustellungen bei lebendem Host); der 19-Minuten-Schaden ist als reproduzierter Testfall
   abgedeckt und behoben. `[lokal verifizierbar]`
4. **AK4:** Ein periodischer Watchdog/Rescan belebt verstorbene und turn-blockierte Hosts und
   stößt liegengebliebene durable Arbeit ohne externes Ereignis wieder an; nach simuliertem
   Host-Absturz wird ein eingespeistes Ereignis ohne neues externes Ereignis verarbeitet.
   `[lokal verifizierbar]`
5. **AK5:** Dauerhaft erfolglose Wiederbelebung erzeugt eine verwertbare Anwender-Meldung
   statt Schweigen. `[lokal verifizierbar]`

## Verbindliche Rahmenbedingungen

- Die Schalter-Gates aus Schritt 1 (`SmartOrchestrationEnabled` projektbezogen, globaler
  Verarbeitungsmodus) haben Vorrang: Der Watchdog/Rescan darf deaktivierte Projekte nicht
  wecken (Ausnahme: Benutzer-Zwischenprompt-Ausnahme und kontrollierter Abschluss gemäß
  bestehender Semantik) und keine unerwünschte Dauerverarbeitung erzeugen.
- Die downstream-Gates und die Zwischenprompt-Ausnahme mit prompt-only-Absicherung aus den
  Schritten 1–3 dürfen nicht aufgeweicht werden.
- Ereignisse gehen niemals verloren: Der durable projektbezogene Speicher ist führend;
  ungeklärte Zustellungen werden mit Recovery-/Unsicherheitsmarker wieder vorgehalten.
- Kein automatischer Fallback in den klassischen Modus.

## Abhängigkeiten

Schritt 3 (abgeschlossen/gemergt). Betroffene Bereiche: WPF-Anwendung/Orchestrierung
(Host-Lebenszyklus, Turn-Überwachung, Recovery, SQLite-Persistenz).

## Offene Produktentscheidungen (im Plan begründet bzw. im Abschlussbericht eskaliert)

- Konkrete Timeout-Dauer der Turn-Überwachung (der Plan nennt keine Zahl).
- Konkrete Behandlungsstrategie bei Turn-Timeout (Plan nennt „z. B. kontrollierter
  Session-Neuaufbau mit Unsicherheitsmarker, Eskalation bei Wiederholung" — technisch frei
  ausgestaltbar).
