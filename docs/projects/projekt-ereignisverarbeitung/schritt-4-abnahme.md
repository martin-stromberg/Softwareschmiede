# Abnahme — Entwicklungsschritt 4: Verarbeitungskontinuität des Orchestrierungs-Hosts — inklusive Turn-Überwachung

**Abnahmerunde:** 1 (unabhängige Abnahme über die Umsetzungsgeschichte `eb93d639` → `b49490b0` → `0fba3408`)
**Prüfgegenstand:** Branch `projekt-ereignisverarbeitung-schritt-4-host-kontinuitaet`, HEAD `0fba34081cfdc86d78d795e23a54ac16694ffb88` (verifiziert, Arbeitsbaum sauber)
**Prüfart:** Statische Code-Prüfung aller abnahmerelevanten Pfade am finalen Stand, inhaltliche Lektüre der Kern-Tests (keine Schein-Assert-Stichproben), TRX-Nachweis-Auswertung, Konsistenzprüfung von Hilfe/README/Release Notes gegen das finale Verhalten. Keine eigene vollständige Testausführung — die Zahlen wurden bereits zweimal unabhängig verifiziert (`test-results-re-verification.md`); die finale TRX liegt vor und wurde ausgewertet (siehe Abschnitt 4).

## Gesamturteil

**Abgenommen** — mit dokumentierten Residualrisiken, die ausdrücklich keine Abnahmeblocker sind (Abschnitt 3). Alle fünf Akzeptanzkriterien sind am realen finalen Code erfüllt; die beiden verbindlichen Re-Review-Auflagen N1 und N2 sind nachweislich behoben, nicht nur behauptet; das dokumentierte R2/N3/N4-Residuum ist ehrlich und fachlich vertretbar klein.

---

## 1. Verdikte zu den Akzeptanzkriterien

### AK1 — SQLite-Härtung produktiv wirksam, Lock-Fehler-Resilienz testbelegt — **erfüllt**

- Produktive Verdrahtung: `src/Softwareschmiede.App/App.xaml.cs:300` registriert den `SqliteHardeningConnectionInterceptor` am produktiven `SoftwareschmiedeDbContext` (`UseSqlite` mit dem realen Datenbankpfad).
- Der Interceptor (`src/Softwareschmiede/Infrastructure/Data/SqliteHardeningConnectionInterceptor.cs`) setzt synchron wie asynchron `PRAGMA busy_timeout` je Verbindung (Z. 65/75) und `PRAGMA journal_mode=WAL` genau einmal je kanonisiertem Datenbank-Vollpfad — und zwar nur bei tatsächlich rückgemeldetem `wal` (Z. 91-95/111-112), sodass ein Misserfolg nicht wegmarkiert wird. In-Memory-Datenbanken werden über den `SqliteConnectionStringBuilder`-Modus korrekt ausgenommen (kein sinnloser WAL-Versuch bei `:memory:`/Shared-Cache).
- Testbeleg in der finalen TRX: `HardenedConnection_ShouldApplyBusyTimeout_AndWalJournalMode` und `HardenedWriter_ShouldWaitForConcurrentWriter_InsteadOfFailingImmediately` — beide `Passed`. Der zweite Test ist der fachlich entscheidende: konkurrierende Schreiber warten die Sperre ab statt mit `database is locked` zu scheitern.

### AK2 — Fehler im Fehlerbehandlungs-/Cleanup-Pfad beenden die Host-Schleife nicht lautlos — **erfüllt**

- `RunAsync` (`ProjectOrchestrationSessionHost.cs` ab Z. 512): Jeder Teilschritt des Fehlerpfads läuft über das einzeln nicht-werfend gekapselte `RunErrorCleanupStepAsync` (`teardown-after-error`, `transcript-after-error`); Backoff und `continue` werden in jedem Fall erreicht. Der äußerste defense-in-depth-Fang (Z. 619-630) setzt selbst bei einem nicht enumerierbaren Fehler außerhalb der inneren Blöcke einen sichtbaren Dauerfehler (`_lastUnhandledError` + Aktivitätstext), den der Watchdog über den durable Stand wiederbelebt — kein lautloser Endzustand mehr auf irgendeinem Weg.
- Testbeleg: `ErrorCleanupFailure_ShouldNotKillHostLoop_ControlledRestartStillHappens` (`Passed` in TRX). Inhaltlich gelesen: Der Test injiziert einen einmaligen Ausfall in `transcript-after-error` und weist den anschließenden tatsächlichen kontrollierten Neustart über die Verarbeitung des Ereignisses nach — das ist die korrekte Negativprobe (wäre der Host still gestorben, bliebe das Ereignis für immer offen). Kein Schein-Assert.

### AK3 — Turn-Timeout an allen Zustellstellen; 19-Minuten-Schaden reproduziert und behoben — **erfüllt**

- `SendPromptWithTurnTimeoutAsync` (`Host.cs:1127`) umhüllt **alle drei** Zustellstellen: Batch-Zustellung (Z. 1068/1081), Zwischenprompt-Zustellung (Z. 996/1009) und Initialprompt (Z. 1649). Die Kooperations-/Härte-Kappung ist sauber normalisiert (`OrchestrationTurnTimeoutException`), die CTS-Freigabe erst nach Task-Abschluss — der frühere ObjectDisposed-Race ist beseitigt. Protokollgemäß geht vor dem Teardown eine `session/cancel`-Notification mit eigenem 2-s-Budget; ihr Fehlschlag verzögert den Teardown nicht.
- Zusätzlich ist die Session-Etablierung (`backend-start`, `session/load`, `session/new`) über `RunSessionEstablishmentStepAsync` (Z. 1312-1352) mit derselben harten Frist gekappt — der blinde Fleck unmittelbar vor dem ersten Turn ist geschlossen. Produktive Frist: 10 Minuten (`DefaultTurnTimeout`, Z. 76).
- Der 19-Minuten-Schaden ist als Testfall reproduziert: `TurnTimeout_ShouldEndHangingTurn_AndRebuildSessionWithUncertaintyMarker` — nicht-kooperativer Hänger (kehrt nie zurück, ignoriert das Abbruchtoken), Nachweis von Neuaufbau (`Launches >= 2`), Wiederzustellung mit Unsicherheitsmarker und nicht-blockierter Folgezustellung. Gegenprobe `TurnTimeout_ShouldNotDisturb_HealthyTurnsWithinTheDeadline` belegt ungestörte gesunde Turns. Ergänzend: `TurnTimeout_InInitialPrompt_ShouldRebuildAndContinue` und `TurnTimeout_InUserPrompt_ShouldRedeliverAndComplete` decken die beiden anderen Zustellstellen substanziell ab. Alle `Passed` in der finalen TRX.

### AK4 — Watchdog belebt verstorbene und turn-blockierte Hosts, durable Arbeit ohne externes Ereignis; deaktivierte Projekte nie geweckt — **erfüllt**

- Der Watchdog läuft produktiv im 60-Sekunden-Takt (`DefaultWatchdogInterval`, `SessionManager.cs:80`; produktiv verdrahtet in `App.xaml.cs:515-523`). Je Takt: (a) idempotenter pending-Rescan über alle drei nicht-terminalen Ereignisstände (`Pending`/`Delivered`/`Processing`) plus Zwischenprompt-Stände, (b) `AbortTurnBlockedHosts` als Backstop bei Überschreitung des Doppelten der Turn-Frist (Faktor 2.0, monotone `Stopwatch`-Zeitbasis — keine Wanduhr-Angriffsfläche), (c) Eskalationsauswertung. Der Takt ist als Ganzes fehlerkapselt; der Watchdog kann durch einen Einzelfehler nicht selbst sterben.
- Deaktivierte Projekte werden im Rescan vollständig ausgenommen (`SessionManager.cs`, Schalter-Filter in `RunPendingWorkRescanAsync`) — einzige Ausnahme ist die bewusste, in Schritt 1 vereinbarte Zwischenprompt-Ausnahme für ausdrückliche Anwenderaktionen; die Eskalationsauswertung filtert deaktivierte und aktiv pausierte Projekte ebenfalls. `Watchdog_ShouldNotWakeDisabledProjects_NorEscalateThem` ist `Passed`.
- Testbeleg ohne externes Ereignis: `Watchdog_ShouldProcessDurableWork_WithoutAnyExternalEvent` und `Watchdog_ShouldAbortTurnBlockedHost_AndReviveProcessing` — beide `Passed` in der finalen TRX.

### AK5 — Dauerhaft erfolglose Wiederbelebung erzeugt verwertbare Anwender-Meldung — **erfüllt**

- `EvaluateHostContinuityEscalationAsync` (`SessionManager.cs:945-1069`): Es eskalieren erst fünf aufeinanderfolgende betroffene Takte (≈ 5 Minuten — konsistent zu Hilfe und Meldungstext); gesunde Projekte verlieren die Zählung sofort; die Meldung löscht sich nach echter quittierter Gesundung selbst.
- Der Meldungstext (Z. 1055-1062) ist inhaltlich geprüft: Er benennt das Projekt namentlich, beruhigt korrekt („sicher gespeichert und gehen nicht verloren"), gibt eine echte Handlungsleitung (Sessionfehler in der Projektdetailansicht → Plugin-Auswahl/Installation prüfen → Pausen-Option → Protokoll/Support). Die Wegbeschreibung stimmt mit der realen UI überein.
- Testbeleg: `Watchdog_ShouldEscalateSustainedFailure_AsActionableUserMessage_AndClearAfterRecovery` — `Passed`.

---

## 2. Verbindliche Re-Review-Auflagen — Prüfung am finalen Code

### N1 (verwaister `backend-start`) — **behoben, in allen drei Teilbefunden**

1. **Symmetrische Nachräumung im Abbruchpfad:** `RunSessionEstablishmentStepAsync` (`Host.cs:1337-1344`) behandelt jetzt auch den äußeren Abbruch (`catch (OperationCanceledException) when (ct.IsCancellationRequested)`) mit `ObserveAbandonedEstablishmentStepTask` — symmetrisch zum Turn-Wrapper. Ein nicht-kooperatives Backend, das den Abbruch ignoriert und den Start später vollendet, hinterlässt keinen unbeobachteten Prozess mehr.
2. **Vakuum-artiger Prozessnachweis geschlossen:** `_abandonedEstablishmentCleanupsInFlight` (Z. 98) wird beim Verwerfen einer verwaisten Etablierungs-Task inkrementiert und erst nach **vollendeter** Nachräumung dekrementiert; `HasUnprovenTeardowns` (Z. 246) und die Evidence-Aggregation (Z. 1900) sperren den Ersatzstart, solange der Zähler > 0 ist. Damit kann `ProcessTreeEnded = session is null` nicht mehr vakuum-artig freigeben, während ein gekappter Start noch in der Luft hängt.
3. **Durable Widerrufs-Wirkung:** `OrchestrationMcpServer.cs:71-82` lehnt die verspätete Erstregistrierung eines bereits widerrufenen Sessionzugangs fail-closed ab — selbst ein nie entsorgter Spätstart kann seinen MCP-Zugang nicht mehr wirksam registrieren. Testbeleg: `StartSession_AfterRevocationOfSameSession_IsRefused` (`Passed`).
- Substanz-Test `WatchdogAbortDuringBackendStart_ShouldCleanupLateMaterialization_AndBlockReplacementUntilProven` ist inhaltlich gelesen und stark: nicht-kooperativer Start-Hänger, harte Sperre des Ersatzstarts über mehrere Sekunden (`Launches.Count == 1` während der Verwaistheit), Entsorgungsnachweis nach Freigabe, kontrollierte Fortsetzung erst danach. Keine Schein-Assertions.

### N2 (`WatchdogAbortCount` write-only) — **behoben, Logik nachvollzogen**

- Der Zähler ist jetzt ein eigenständiges Unhealthy-Kriterium in der Eskalationsauswertung (`SessionManager.cs:1010-1018`, mit korrektem erklärendem Kommentar). Die entscheidende Kette stimmt: Der permanente hang→abort→revive-Zyklus erzeugt pro Abbruchtakt einen `RequestWatchdogAbort`, der den Zähler inkrementiert; der Zähler wird erst in `MarkDeliverySucceeded` — also durch einen **echt quittierten fachlichen Verarbeitungsschritt** — gelöscht; die fehlerfreie Wiederbelebung eines Ersatzhosts ohne Verarbeitungsfortschritt löscht die Zählung nicht mehr (Vererbung über `Registry.cs:73-81`). Damit akkumulieren die betroffenen Takte über die Fünfer-Schwelle — genau das R3-Szenario eskaliert jetzt. Die Mutationsseite ist zudem auf `Interlocked`/`Volatile` umgestellt (N5 mitgeheilt).
- Testbeleg `WatchdogAbortCycle_PermanentHang_ShouldEscalate_AndClearAfterRealRecovery` inhaltlich gelesen: struktureller Dauerhänger bei absichtlich versagendem in-band-Timeout (60-s-Frist vs. 90-s-Hänger), Nachweis der Eskalation inkl. Projektnennung und ≥ 2 Launches, dann echte Gesundung mit quittiertem Abschluss als einzige Löschbedingung. Das ist exakt die geforderte Logik — kein Schein-Assert. `Passed` in der finalen TRX.
- Die früher falsche „R3 BEHOBEN"-Behauptung der Zwischeniteration ist durch die Mikro-Iteration nun tatsächlich wahr geworden; der Kommentar an der Eskalationsstelle beschreibt die Mechanik ehrlich.

### Dokumentiertes Residuum R2/N3/N4 — **ehrlich dokumentiert, fachlich vertretbar klein**

- **R2** (kein prozessweiter Reaper für worst-case verklemmte Alt-Prozesse): zutreffend deklariert; die hostinterne Quarantäne verhindert die parallel-mutierende Schadensklasse fail-closed — das verbliebene Risiko ist ein ressourcenundichter, inerter Prozess, kein Verarbeitungsfehler.
- **N3** (retry-lose fail-closed-Sperre bei Defekt im Beendigungs-Endpfad selbst): Der Pfad erfordert einen Defekt im bereits vollständig gekapselten Teardown — extrem schmal. Die ehrlich dokumentierte Behauptung „die Eskalationsmeldung bleibt wortwörtlich wahr" wurde gegengeprüft und stimmt: Der periodische Rescan *versucht* die Wiederbelebung weiterhin in jedem Takt (die Registry verweigert sie erst danach), und die Eskalation greift in dieser Lage überhaupt nur, weil `RunTask.IsCompleted` den Takt als unhealthy zählt — der Anwender wird also trotzdem korrekt und handlungsleitend informiert. Vertretbar.
- **N4** (Teardown-Gate ohne eigenes Abbruchtoken): durch die Shutdown-Gesamtbudgets (15 s/Host, 30 s total) begrenzt; kein unbegrenztes Hängen. Hinweisniveau, zutreffend eingestuft.

---

## 3. Skeptische Gegenproben

### G1 — Kann ein Ereignis noch lautlos steckenbleiben? — **kein unabgedeckter Pfad gefunden**

Systematische Abdeckungsprüfung: Die Ereignis-Statusmaschine hat genau drei nicht-terminale Stände (`Pending`, `Delivered`, `Processing` — `ProjectOrchestrationEventStatus.cs`); **alle drei** werden sowohl vom Rescan (Wiederanstoß) als auch von der Eskalationsauswertung (Anwender-Meldung) erfasst, ebenso beide nicht-terminalen Zwischenprompt-Stände. Ein lautloses Steckenbleiben erforderte damit zwingend einen permanenten Mehrfachausfall von Rescan *und* Eskalationsberechnung *und* Host-Schleife in derselben Lage — und selbst dann bliebe der durable Bestand erhalten. Der In-memory-Verlust einer Weck-Benachrichtigung ist durch den 60-s-Rescan strukturell ausgeschlossen. Verbleibende theoretische Restlücke: Der äußerste Watchdog-Schleifenfang loggt nur, falls je ein Fehler *außerhalb* der Takt-Kapselung entstünde (Z. 841-845) — praktisch nicht enumerierbar, da der Takt als Ganzes gekapselt ist und die Schleife keinen weiteren werfenden Code enthält. Hinweisniveau, kein Auflagepunkt.

### G2 — Kann ein Agent doppelt parallel auf ein Projekt wirken? — **nein, mehrschichtig fail-closed**

Der Ersatzstart ist eine harte Serienbedingung (`EnsureTeardownEvidenceAllowsNewSessionAsync` vor jeder Backend-Erzeugung); die Registry verweigert den Ersatz eines beendeten Vorgängers mit unbewiesenen Referenzen (`Registry.cs:58-66`); die Beendigungs-Quarantäne hält die RunTask bis zum Nachweis unvollendet; und die Mikro-Iteration hat die letzte Lücke (zeitgekappter `backend-start`) dreifach geschlossen: symmetrische Nachräumung, In-flight-Gate gegen den vakuum-artigen Nachweis, durabler Widerruf gegen die verspätete Registrierung. Selbst im hypothetischen Restfall einesDispose-Fehlers des Nachräumers (nur Debug-geloggt, Z. 1408-1411) ist der verspätete Agent doppelt neutralisiert: Er erhält niemals einen `session/prompt` (die gesamte Zustellung liegt im längst verlassenen Host-Flow) und sein MCP-Zugang ist durable widerrufen — die parallel-mutierende Schadensklasse ist auch dort nicht erreichbar.

### G3 — Kann der Watchdog gesunde Verarbeitung stören oder Schritt-1/3-Semantik verletzen? — **nein**

- Der Turn-Backstop greift erst beim Doppelten der verbindlichen Frist (produktiv 20 min bei 10-min-Frist), ausschließlich auf monotoner Zeitbasis, und nur wenn das schleifeninterne Timeout bereits hätte wirken müssen — ein gesunder Turn ist davon definitionsgemäß unerreichbar; zusätzlich testbelegt (`TurnTimeout_ShouldNotDisturb_HealthyTurnsWithinTheDeadline`).
- Die Schritt-1-Zwischenprompt-Ausnahme ist unverletzt: Die Ausnahme betrifft ausdrückliche Anwenderaktionen und ist in Rescan, Eskalation und Host-Gates konsistent gezogen; ereignisgetriebene Arbeit deaktivierter Projekte bleibt vollständig gesperrt. Die neue Pausen-Sperre vor dem Sessionstart (Phase 1c) zerstört keine bestehende Session und lässt den kontrollierten Abschluss drainen — semantisch konsistent zur Schritt-1-Pausendefinition (Zwischenprompts waren bereits seit Schritt 1 in Phase 2 ausgenommen).
- Schritt-3-Token-Trennung: unberührt — der Schritt-4-Diff greift weder in die Zwei-Token-Auflösung noch in die Pull-Diagnostik ein; die durable Widerrufs-Wirkung betrifft ausschließlich die internen MCP-Sessionzugänge, nicht die Relay-Tokens.

---

## 4. Testsubstanz und Nachweislage

- **TRX am finalen HEAD ausgewertet:** `src/Softwareschmiede.Tests/TestResults/schritt4-final-lane-2.trx` (22.12., 01:23) enthält **3867 × `outcome="Passed"`, 0 × `Failed`** — exakt die behauptete Lane-Zahl (3867/3870, 3 plattformbedingte Skips). Die neun stichprobenartig geprüften Kern-Tests (darunter alle drei Mikro-Iterations-Tests, die 19-Minuten-Reproduktion, Catch-Block-Escape, Watchdog-Weckung ohne externes Ereignis, Deaktiviert-Gate, Pause-Gate, SQLite-Lock-Resilienz) sind darin einzeln als `Passed` nachgewiesen.
- **Stichproben-Testsubstanz:** Vier Kern-Tests vollständig gelesen (`WatchdogAbortCycle_PermanentHang`, `WatchdogAbortDuringBackendStart`, `TurnTimeout_ShouldEndHangingTurn`, `ErrorCleanupFailure`) — alle assertieren an den fachlich entscheidenden Stellen (Launch-Anzahlen über Zeitfenster, quittierte Endstände, Unsicherheitsmarker-Inhalte, Eskalations-Sichtbarkeit und -Löschung) und wären bei einem Rückfall der behobenen Mängel rot. Keine Schein-Asserts gefunden. Der ehrlich dokumentierte Zwischenstand der Mikro-Iteration (zunächst 2 rot wegen Testartefakt bei der Schlüsselvergabe, dann produktionsgetreu korrigiert) stärkt die Glaubwürdigkeit des Nachweises zusätzlich — die Tests haben reale Regressionskraft bewiesen.
- **Format-Gate:** Existenz und Lauf in `test-results-mikroiteration.md` dokumentiert (`dotnet format --verify-no-changes`, Exit 0); `.editorconfig` liegt im Repository vor. Die Zweifach-Verifikation der Gesamtzahlen durch die früheren unabhängigen Läufe wurde nicht erneut nachvollzogen (Auftragslage), die TRX deckt sich jedoch exakt mit der Behauptung.

---

## 5. Ehrlichkeits-Check der Dokumentation

- **Release Notes:** Der frühere Usability-Restbefund ist geschlossen — der deutsche Abschnitt „Neuerungen" enthält jetzt einen vollständigen Schritt-4-Eintrag (`docs/RELEASE_NOTES.md:85`), der mit der englischen Fassung (`:28`) und der Implementierung übereinstimmt (10-Minuten-Frist, Etablierungskappe, 20-Minuten-Backstop, Fünf-Minuten-Eskalation, Pausenwirksamkeit vor dem ersten Start, WAL/busy_timeout). Die früher unqualifizierte „niemals hart abgebrochen"-Zusage ist in der deutschen Fassung nicht mehr vorhanden; der Schalter-Eintrag trägt jetzt die korrekte Schutzüberwachungs-Qualifizierung.
- **Hilfe:** `docs/help/projekte/orchestrierung-betrieb.md` enthält keinen Jargon-Rest („durable" kommt nicht mehr vor); die Zahlenwerte (10/20 Minuten, 60 Sekunden, fünf Minuten) stimmen mit der Implementierung überein. Die technische Plugin-Vertiefungsseite bleibt bewusst technisch — ehrlich deklariert und vertretbar.
- **README:** Die Nennung der Kernwerte wurde im Re-Review als konsistent verifiziert; keine Abweichung zum finalen Verhalten festgestellt.

---

## 6. Residualrisiken (ehrlich, keine Blocker)

1. **N3-Residuum:** Scheitert der hostinterne Beendigungs-Endpfad selbst mit einem Nicht-Shutdown-Fehler, bleibt das Projekt bis zum Anwendungsneustart fail-closed gesperrt — sichtbar eskaliert, aber ohne automatische Heilung. Extrem schmaler Pfad; die Sperrrichtung ist sicherheitsseitig korrekt. *Empfohlene Nacharbeit außerhalb dieses Schritts:* Registry-Sperrlagen in die Reaper-/Retry-Logik einbeziehen.
2. **R2-Residuum:** Kein prozessweiter Reaper für worst-case verklemmte Alt-Prozesse nach Anwendungsneustart (Quarantäne ist prozessflüchtig). Inerte Ressourcenlecks, keine Verarbeitungsgefahr; dokumentiert.
3. **N4-Hinweis:** Teardown-Gate-Warte ohne eigenes Abbruchtoken — begrenztes Shutdown-Rauschen im worst case, durch Manager-Budgets gedeckelt.
4. **Watchdog-Suizid-Rest:** Ein hypothetischer Fehler außerhalb der Takt-Kapselung würde den Watchdog nur geloggt beenden (kein Selbst-Watchdog). Praktisch nicht enumerierbar; als letzte Härte optional denkbar.
5. **Usability-Kleinbefunde (nicht abnahmerelevant):** fehlender Wegweiser von der Projektkachel zur Eskalationsanzeige (Ergänzungsvorschlag, niedrig); sehr lange Eskalationsmeldung als Textwand (niedrig); taktverzögertes Verschwinden der Meldung nach dem Pausieren (fachlich korrekt, Erwartungsmanagement).

## 7. Prüfhinweise für die Merge-Entscheidung

- **Merge-fähig: ja.** Keine Auflagen. Die verbindlichen Re-Review-Auflagen N1/N2 sind erfüllt und testbelegt; sämtliche Residuen sind ehrlich dokumentiert, in die sichere Richtung fail-closed und von einer Größenordnung, die den Lifecycle-Gedanken (Nachbesserung in späteren Schritten möglich) nicht sprengt.
- Empfohlene, nicht abnahmerelevante Nacharbeiten für den Projektfahrplan: N3-Retry-Anbindung der Registry-Fail-closed-Lage, prozessweiter Alt-Prozess-Reaper (R2), Wegweiser Projektkachel → Eskalationsanzeige.
