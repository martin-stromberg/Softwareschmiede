# Plan-Kreuzverhör — Schritt 4: Host-Kontinuität

**Status: Plan vollständig**

Geprüft: `requirement.md` gegen `plan.md` gegen `inventory.md`. (Hinweis: In dieser Umgebung
stehen keine frischen Subagenten zur Verfügung; das Kreuzverhör wurde vom Orchestrator mit
gezielter Gegenprobe je Akzeptanzkriterium und je Risiko geführt — dokumentierte Abweichung.)

## Abdeckung der Akzeptanzkriterien

| AK | Planabdeckung | Prüffrage | Ergebnis |
|----|---------------|-----------|----------|
| AK1 SQLite-Härtung | E3 + Schritt 1 + Szenario 4 + Test 1 | Ist „in den Tests nicht mehr" nachweisbar, wenn nur Harness+App gehärtet werden? | Ja: Die endogenen Lock-Fehler entstehen in der Orchestrierungssuite (einzige Suite mit echter nebenläufiger Schreibkonkurrenz auf dieselbe Datei über längere Zeit); deren zentrale Context-Erzeugung ist das Harness. Zusätzlich wirkt busy_timeout je Verbindung für jeden Nutzer des Interceptors. Negativkontrolle im Test belegt die Wirksamkeit selbst. |
| AK2 Catch-Block-Escape | E5 + Schritt 3 + Szenario 3 + Test 3 | Ist der Neustart auch dann gesichert, wenn der Backoff-Delay selbst oder `_wake` betroffen ist? | Ja: Der äußerste Schleifenfang (E5) deckt nicht enumerierbare Restpfade ab und setzt einen eskalierten Endzustand statt lautlosem Tod — exakt die AK-Alternative „Neustart oder sichtbarer eskalierter Fehlerzustand". |
| AK3 Turn-Timeout | E1/E2 + Schritt 2 + Szenario 2 + Test 2 | Greift das Timeout auch, wenn der Agent die kooperative Cancellation ignoriert? | Ja — Kerndesign: `WaitAsync` verlässt den Turn ohne dessen Rückkehr; die Session-Entsorgung (Prozessende) beendet den hängenden Aufruf als Nebeneffekt; die verwaiste Task wird beobachtet. Alle drei Zustellstellen (Batch, Zwischenprompt, Initialprompt) sind erfasst. Der 19-Minuten-Schaden ist als reproduzierter Testfall abgedeckt (hängender Handler im Fake). |
| AK4 Watchdog | E4 + Schritt 4 + Szenarien 1/6 + Test 4 | Kann der Rescan einen toten Host überhaupt neu beleben? | Ja — belegt in inventory/recovery-landschaft.md: `EnsureHost` ersetzt Einträge mit abgeschlossenem RunTask; der Rescan ruft `ResumeProjectIngestAsync` → `EnsureHost` für alle Projekte mit durablem pending/Delivered/Processing-Stand. Turn-blockierte Hosts (RunTask „lebendig", aber blockiert) deckt der Backstop (`RequestWatchdogAbort` + erneute Belebung im Folgetakt). |
| AK5 Anwender-Meldung | E6 + Schritt 5 + Szenario 5 + Test 4 | Ist die Meldung „verwertbar"? | Ja: Projektname, Zeitraum, Handlungsanleitung; gleiches UI-Vehikel wie die etablierte Quarantäne-Diagnose; Löschung nach Gesundung testbelegt. |

## Gegenprobe Risiken

1. **Watchdog erzeugt Dauerverarbeitung?** Nein: Der Watchdog ruft ausschließlich den
   bestehenden, schalterbewussten `RunPendingWorkRescanAsync`; deaktivierte Projekte werden
   nicht geweckt (Szenario 6 als Test verankert). Kein neuer Zustellpfad entsteht.
2. **Watchdog-Takt + Rescan-DB-Last?** Eine gruppierte Abfrage pro Minute, leerlaufcheap;
   produktives Intervall 60 s. Kein Risiko.
3. **Turn-Timeout schießt gesunde lange Turns ab?** Restrisiko — deshalb 10 min statt
   Minutenbruchteile und Eskalation der Dauer als Produktentscheidung im Abschlussbericht.
   Der Neuaufbau mit Unsicherheitsmarker ist selbst im Fehlgriff verlustfrei (durable
   Führung, Recovery-Hinweis): ein falsch positiver Timeout kostet einen Session-Neuaufbau,
   keine Daten.
4. **Verwaiste Turn-Tasks nach Timeout:** zuverlässig beobachtet (ContinueWith
   OnlyOnFaulted); sie besitzen keinen eigenen DB-/Host-Zugriff (die Persistenz läuft im
   Host-Flow nach dem await, der im Timeout-Fall nie erreicht wird) — keine
   Nebenläufigkeitsgefahr auf dem durable Stand. Einzige geteilte Ressource ist die
   entsorgte Session.
5. **Watchdog-Abort vs. laufende gesunde Verarbeitung:** Der Backstop greift erst beim
   Doppelten des Turn-Timeouts — also nur, wenn das in-band Timeout selbst versagt hat;
   gesunde Turns sind längst zurückgekehrt.
6. **Interaktion Pluginwechsel/Quarantäne:** Der Watchdog verändert keine
   Pluginwechsel-Zustände; `RequestWatchdogAbort` setzt weder Pluginwechsel- noch
   Abschluss-Flags. Quarantänierte Projekte bleiben fail-closed gesperrt (EnsureHost
   verweigert) — der Rescan respektiert das bereits.
7. **Format-/Prozessgates:** Voller Build vor Tests, stabile Lane synchron,
   `dotnet format --verify-no-changes` vor Commit.

## Verbleibende produktive Unsicherheit (kein Planmangel)

Die konkrete Timeout-Dauer (E1) ist begründet, aber eine Produktentscheidung — Eskalation im
Abschlussbericht mit Optionen ist vorgesehen. Die Implementierung ist dadurch nicht blockiert
(ein einziger injizierbarer Parameter).

## Ergebnis

Der Plan deckt alle fünf Akzeptanzkriterien mit überprüfbaren, reproduzierenden Szenarien ab,
respektiert die Schalter-Gates aus Schritt 1 und die Recovery-Verträge der Schritte 1–3 und
enthält einen konkreten, der bestehenden Harness-Infrastruktur folgenden Testplan.
**Status: Plan vollständig.**
