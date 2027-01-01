# Unabhängiges Code-Review — Commit `eb93d639`

Geprüft wurde `git diff a26844f5..eb93d639` auf dem Branch
`projekt-ereignisverarbeitung-schritt-4-host-kontinuitaet`, Schwerpunkt Korrektheit und
Risiken der Turn-Überwachung, des Watchdogs, der SQLite-Härtung, der Eskalation sowie der
Host-Cleanup-Härtung. Dieses Review ist eine statische Codeprüfung; Build und Tests wurden
im Rahmen dieses Reviews nicht erneut ausgeführt.

## Befunde

### 1. Turn-Timeout beendet den Remote-Turn nicht, und der Neuaufbau ist nicht evidenz-gated — **kritisch**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:890-918`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:467-479`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:1513-1532`
- `src/Softwareschmiede/Infrastructure/Acp/AcpJsonRpcConnection.cs:100-108`
- `src/Softwareschmiede/Infrastructure/Orchestration/OrchestratedAcpSession.cs:353-361`

**Begründung:**
Die Cancellation des Turns ist beim produktiven ACP-Pfad nur clientseitig:
`AcpJsonRpcConnection` registriert das Token lediglich auf die lokale
`TaskCompletionSource` (`TrySetCanceled`, Zeile 100). Es wird keine ACP-`session/cancel`-Notification
an den Agenten gesendet; `OrchestratedAcpSession.PromptAsync` kennt nur `session/prompt`.
Der remote laufende Turn wird daher ausschließlich indirekt über das anschließende
Prozessende gestoppt.

Genau dieses Prozessende ist aber keine Voraussetzung für den Neuaufbau:
`TeardownSessionAsync` kappt die Entsorgung bei Überschreitung und lässt sie beobachtet im
Hintergrund weiterlaufen (`1513-1532`). Der Fehlerpfad der Schleife ruft den Teardown in
`teardown-after-error` zwar auf, verwertet die zurückgegebene
`OrchestrationSessionTeardownEvidence` jedoch nicht (`467`) und setzt nach dem Backoff den
nächsten Sessionstart fort (`470-479`). Ein verzögerter oder fehlgeschlagener Kill bzw.
Tokenwiderruf verhindert den neuen Host also nicht.

Damit kann der alte, angeblich verwaiste Turn weiterlaufen, während ein neuer Agent dieselbe
persistierte ACP-Session lädt oder neu aufbaut. Selbst wenn keine zwei Prompts auf derselben
technischen JSON-RPC-Verbindung existieren, entstehen zwei logisch parallele Agentenarbeiter
für dasselbe Projekt/dieselbe Session-Historie. Der alte Agent kann währenddessen noch MCP-
Werkzeuge aufrufen oder lokale Aktionen ausführen; das ist genau die parallele, ungeklärte
Mutation, die der Unsicherheitsmarker nur beschreiben, aber nicht verhindern soll. Die
Kommentaraussage, die verwaiste Task besitze keinen durable Zugriff, ist daher zu eng: Die
Task selbst schreibt nicht in EF, wohl aber kann der weiterlaufende Agentenprozess über MCP
oder CLI-Werkzeuge wirken.

**Fix-Richtung:**
- Bei Timeout zuerst protokollkorrekt `session/cancel` senden (best effort), dann die Session
  beenden.
- Prozessbaumende **und** Tokenwiderruf als harte Voraussetzung für jeden Ersatzstart behandeln.
  Ist die Evidence nicht reliable, darf kein neuer Agent für dasselbe Projekt starten; stattdessen
  Fehlerzustand/Quarantäne ähnlich dem Pluginwechsel und späterer Retry.
- Einen Regressionstest mit nicht endender/failing Dispose im Turn-Timeout-Pfad ergänzen, der
  nachweist, dass kein zweiter Launch entsteht, bevor das erste Ende nachgewiesen ist.

### 2. Timeout im Initialprompt umgeht die Teardown-Evidence vollständig — **kritisch**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:1094-1105`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:1162-1200`

**Begründung:**
Der Initialprompt verwendet seit diesem Commit dieselbe Turn-Frist (`1163`). Die neue
ACP-Session-ID wird jedoch bereits vor diesem Prompt durable persistiert (`1096-1100`). Wenn
gerade dieser erste Turn hängt oder fehlschlägt, landet der Start im lokalen `catch` von
`EnsureSessionAsync`. Dort ist die Entsorgung nur best effort: Bei Timeout läuft sie im
Hintergrund weiter (`1176-1190`), alle Fehler werden anschließend pauschal verschluckt
(`1193`, `1199`), und auch ein fehlgeschlagener Tokenwiderruf hat keine Konsequenz (`1198`).
Es wird keine `PendingTeardownReference` angelegt, keine Evidence ausgewertet und keine
Quarantäne oder sonstige Wiederholungskontrolle etabliert.

Die äußere Schleife behandelt den Startfehler danach wie einen normalen Sessionfehler und
kann beim nächsten Versuch dieselbe bereits persistierte Session-ID erneut laden. Der
Initialprompt-Timeout — ein ausdrücklich erwarteter Schadensfall dieses Commits — besitzt
also sogar weniger Schutz als der reguläre Batch-Pfad.

**Fix-Richtung:**
Startfehler-Cleanup und regulärer Teardown müssen denselben evidenzbasierten Lebenszyklus
verwenden. Bereits vor dem ersten Prompt sollte die Session in den host-seitigen
Teardown-Tracking-Strukturen registriert sein; ein erneuter Start darf erst nach reliablem
Prozess-/Token-Nachweis erfolgen. Best-effort-Hintergrunddispose darf höchstens ein
zusätzlicher Rückhalt sein, niemals die einzige Behandlung.

### 3. Watchdog-Abbruch beendet die Schleife ohne Session-Teardown — **wichtig**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:171-180`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:515-545`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:887-917`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:1035-1048`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationHostRegistry.cs:53-62`

**Begründung:**
`RequestWatchdogAbort` bricht nur das Loop-CancellationToken. Der `finally`-Pfad von
`RunAsync` führt einen Teardown jedoch nur für Pluginwechsel oder kontrollierten Abschluss
aus. Ein watchdog-abgebrochener Host endet deshalb mit potenziell weiterlaufendem
Agentenprozess und noch gültigem MCP-Zugang.

Die implizite Annahme ist, dass der nächste Rescan den verwaisten Registry-Eintrag ersetzt
und dabei den alten Host disposed. Das geschieht aber nur, wenn das Projekt durable Arbeit
enthält (`Pending`/`Delivered`/`Processing` bzw. offene Zwischenprompts). Ein nach
`RestoreSessionsAsync` nur wegen persistierter Session-ID gestarteter Host kann im
Initialprompt hängen, ohne dass durable Arbeit existiert; nach dem Watchdog-Abbruch wird er
dann nicht ersetzt und die Session bleibt unbegrenzt liegen. Selbst im Fall durabler Arbeit
läuft der alte Agent mindestens bis zum nächsten Watchdog-Takt weiter, und auch dann wird
die Dispose-Evidence beim Ersatz nicht geprüft.

**Fix-Richtung:**
Der Watchdog-Abbruch muss ein expliziter Lebenszyklusübergang werden: Host-Eintrag atomar
entfernen/markieren, Session zuverlässig teardownen bzw. bei unbewiesenem Ende quarantänieren
und erst danach rehosten. Alternativ muss `RunAsync` bei Watchdog-Abbruch denselben
Teardown-Pfad wie andere kontrollierte Enden ausführen und die Evidence an den Manager
zurückmelden.

### 4. Hänge in Sessionstart, `session/load` oder `session/new` bleiben unbegrenzt und watchdog-unsichtbar — **wichtig**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:984-1106`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:892`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:891-917`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:962-964`

**Begründung:**
Die neue Überwachung beginnt erst unmittelbar im Promptversand über
`_turnStartedUtcTicks`. `backend.StartAsync` einschließlich ACP-Handshake (`1047`),
`LoadSessionAsync` (`1077`) und `StartNewSessionAsync` (`1096`) haben dagegen keine eigene
Zeitkappe. Sie verwenden zwar das Schleifen-CancellationToken, aber kein host-internes
Timeout und keinen Fortschritts-Heartbeat.

Bleibt einer dieser Schritte hängen, ist die RunTask aktiv, es gibt keinen
`LastUnhandledError` und auch keinen laufenden Turn im Sinne des Watchdogs. Der Watchdog
stuft den Host folglich weder als turn-blockiert noch als fehlerhaft ein; die Eskalation
zählt ihn nicht. Die Folgezustellungen können weiterhin unbegrenzt bei lebendem Host
blockieren — dieselbe Schadensklasse wie der behandelte 19-Minuten-Turn, nur unmittelbar
davor.

**Fix-Richtung:**
Für die gesamte Session-Etablierung eine harte Zeitkappe einführen oder einen monotonen
Host-Fortschritts-Heartbeat führen, den der Watchdog auswertet. Bei Überschreitung kontrolliert
abbrechen, evidenzsicher teardownen und als Fehler eskalieren.

### 5. Der Watchdog-Backstop besitzt kein Fehlergedächtnis und kann endlos ohne Eskalation zyklen — **wichtig**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:176-180`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:443-445`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:962-971`

**Begründung:**
Ein Watchdog-Abbruch setzt weder `_lastUnhandledError` noch einen Fehlerzähler. Die Schleife
verlässt sich als normale OperationCanceledException und der neu erzeugte Host beginnt ohne
Kontinuitätsgedächtnis. Wenn das in-band-Timeout systematisch versagt und der Agent bei jedem
Versuch erneut hängt — genau die Defense-in-depth-Lage, für die der Backstop gebaut wurde —
entsteht ein Zyklus „hängen → Watchdog-Abort → Rehost → hängen", ohne dass die
AK5-Eskalation jemals anspringt. Es gibt zwar weiterhin Versuche, aber keine verwertbare
Anwender-Meldung über das strukturelle Dauerversagen.

**Fix-Richtung:**
Watchdog-Abbrüche projektweise zählen bzw. am Host als sichtbaren Fehlerzustand markieren und
in `EvaluateHostContinuityEscalationAsync` berücksichtigen. Der Zähler darf erst nach einem
erfolgreichen quittierten Verarbeitungsschritt zurückgesetzt werden.

### 6. Erfolgreiche Zustellungen löschen den Fehlerzustand erst nach vollständigem Queue-Drain — falsche Eskalation möglich — **wichtig**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:437-439`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:595-603`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:962-971`

**Begründung:**
`_lastUnhandledError` und `_consecutiveFailures` werden nur zurückgesetzt, nachdem
`DeliverPendingEventsAsync` vollständig zurückkehrt. Diese Methode verarbeitet aber in einer
inneren Schleife alle verfügbaren Batches/Prompts. Nach einem Fehler können daher bereits
mehrere Folgebatches erfolgreich quittiert worden sein, während der alte Fehlerzustand weiter
sichtbar bleibt, solange noch Arbeit vorliegt oder laufend neue Arbeit eintrifft.

Der Watchdog interpretiert `LastUnhandledError is not null` als unhealthy und zählt das
Projekt weiter hoch. Bei einem großen oder kontinuierlich nachlaufenden Backlog kann dadurch
eine Eskalation entstehen, obwohl die Wiederbelebung längst funktioniert und messbar Fortschritt
erfolgt. Die Meldung „Wiederbelebung konnte die Verarbeitung nicht fortsetzen" wäre in dieser
Lage falsch. Dieselbe verzögerte Rücksetzung verlängert auch das Fehler-Backoff, weil erfolgreiche
Einzelzustellungen `_consecutiveFailures` nicht reduzieren.

**Fix-Richtung:**
Erfolg und Fehlerzähler pro quittiertem Verarbeitungsschritt aktualisieren, nicht erst beim
vollständigen Queue-Drain. Alternativ einen separaten „letzter erfolgreicher Fortschritt"-Zeitpunkt
führen und die Eskalation nur bei fehlendem Fortschritt auslösen.

### 7. Timeout-Wrapper ist nicht race-frei gegenüber CTS-Lebensdauer und normalisiert Timeout-Cancellation nicht — **wichtig**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:895-918`

**Begründung:**
`turnCancellation.CancelAfter(_turnTimeout)` und `sendTask.WaitAsync(_turnTimeout, ct)` nutzen
exakt dieselbe Frist. Da `CancelAfter` früher gestartet wird, gewinnt kooperative Cancellation
regelmäßig das Rennen; der produktive Pfad endet dann als `OperationCanceledException`, nicht als
der vorgesehene `OrchestrationTurnTimeoutException`. Das bleibt funktional ein Zustellfehler,
untergräbt aber die vorgesehene Diagnose- und Fehlersemantik und macht den spezialisierten
Timeout-Typ im normalen kooperativen Fall weitgehend tot.

Schwerwiegender ist die Lebensdauer: `turnCancellation` ist ein `using`-Objekt und wird beim
Verlassen der Methode disposed, während die verwaiste `sendTask` definitionsgemäß noch laufen
kann. Ein Backend darf das Token auch asynchron erst später registrieren oder weitere Registrierungen
vornehmen; solche Nutzung kann nach dem Dispose mit `ObjectDisposedException` statt kontrollierter
Cancellation scheitern. Der produktive ACP-Pfad registriert aktuell früh, aber die Schnittstelle
garantiert das nicht.

**Fix-Richtung:**
Timeout-Cancellation und äußere Cancellation eindeutig unterscheiden
(`turnCancellation.IsCancellationRequested`) und in `OrchestrationTurnTimeoutException`
normalisieren. Die CTS erst nach Abschluss der `sendTask` freigeben — etwa über eine beobachtete
Continuation, die Ownership übernimmt — oder die harte Timeout-Behandlung von der kooperativen
Token-Kappung sauber trennen.

### 8. Race im Abbruchpfad kann doch eine unobserved faulted Turn-Task erzeugen — **minor**

**Fundstelle:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:908-912`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:924-932`

**Begründung:**
Im äußeren Abbruchfall wird `ObserveAbandonedTurnTask` nur aufgerufen, wenn
`sendTask.IsCompleted` noch `false` ist. Gewinnt jedoch die äußere Cancellation das Rennen in
`WaitAsync`, während die `sendTask` bereits faulted abgeschlossen ist, wurde ihre Ausnahme nicht
notwendigerweise observiert: `WaitAsync` kehrt in diesem Pfad wegen Cancellation zurück, nicht wegen
der faulted Task. `IsCompleted == true` verhindert dann gerade die benötigte Beobachtung.

**Fix-Richtung:**
Die `OnlyOnFaulted`-Continuation in diesem Pfad unabhängig vom Completion-Zustand anhängen; bei
bereits faulted Tasks läuft sie synchron und observiert die Ausnahme zuverlässig. Alternativ bei
`sendTask.IsFaulted` explizit `sendTask.Exception` lesen.

### 9. Kontrollierter Abschluss verwechselt „kein Throw" mit reliablem Teardown und besitzt keinen In-Process-Retry — **wichtig**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:528-545`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:1219-1239`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:859-865`

**Begründung:**
`teardownDone` bedeutet lediglich, dass `TeardownSessionAsync` nicht warf. Die Methode gibt aber
gerade für unbewiesene Enden eine Evidence zurück; diese wird hier nicht ausgewertet. Dadurch kann
der persistente Abschlusszustand abgeschlossen, die Session-Bindung gelöscht und sogar der
Sessionroot entfernt werden, obwohl Prozessende oder Tokenwiderruf nicht nachgewiesen sind. Das ist
besonders riskant, weil ein noch laufender Agent inzwischen weiter auf Dateien oder MCP zugreifen
kann.

Zusätzlich gilt: Wenn `CompleteControlledCompletionAsync` false zurückgibt (z. B. transienter
Datenbankfehler), endet der Host trotzdem. Der Watchdog hilft in diesem Prozess nicht, denn er läuft
nur im aktivierten smarten Modus und überspringt außerdem `Completing`-Projekte im normalen Ingest.
Der persistente Zustand kann daher bis zum nächsten Anwendungsneustart stecken bleiben, obwohl der
Logtext eine erneute Behandlung verspricht.

**Fix-Richtung:**
Evidence und Fehlschläge getrennt behandeln: Bei unreliablem Teardown keine Sessionroot-Löschung und
keine unkommentierte Bindungslöschung; den Abschluss entweder aktiv im Host wiederholen oder einen
modusunabhängigen Watchdog-/Manager-Retry für `Completing` einführen. Wenn der Moduswechsel als
Notausstieg bewusst nicht evidence-gated sein soll, muss der Restzustand wenigstens sichtbar
eskaliert und die Löschung unterbunden werden.

### 10. WAL-Einmalmarkierung wird vor dem Erfolg gesetzt und das Ergebnis wird nie geprüft — **wichtig**

**Fundstellen:**
- `src/Softwareschmiede/Infrastructure/Data/SqliteHardeningConnectionInterceptor.cs:83-115`

**Begründung:**
`ShouldApplyWal` trägt den Datenquellen-Schlüssel per `TryAdd` bereits dann als behandelt ein,
bevor `PRAGMA journal_mode=WAL` überhaupt ausgeführt wurde. Das Ergebnis-Rowset wird zwar gelesen,
aber der zurückgegebene Modus nie ausgewertet. Schlägt die Umstellung transient fehl oder liefert
SQLite den alten Modus zurück, wird dieselbe Datei für den restlichen Prozess nie erneut gehärtet.
Damit fehlt genau die vom Konzept vorgesehene Leser/Writer-Entkopplung, ohne dass ein Fehler sichtbar
wird.

Zusätzlich ist der Schlüssel nicht kanonisiert: Relative und absolute Schreibweise derselben Datei
oder unterschiedliche Pfadnormalisierungen zählen als verschiedene Dateien. Das Mehrfach-Setzen wäre
zwar harmlos, widerspricht aber der behaupteten Einmaligkeit. Umgekehrt würde eine gelöschte und im
selben Prozess neu erzeugte Datenbankdatei am selben Pfad nie erneut auf WAL gesetzt.

**Fix-Richtung:**
Den vollständigen kanonischen Dateipfad als Schlüssel verwenden, den von `PRAGMA journal_mode`
zurückgemeldeten Modus prüfen und die Datei erst bei nachgewiesenem `wal` als behandelt markieren.
Bei Misserfolg/Nicht-WAL den Eintrag wieder entfernen oder spätere Öffnungen erneut versuchen;
optional diagnostisch loggen.

### 11. In-Memory-Erkennung des SQLite-Interceptors ist unvollständig — **minor**

**Fundstelle:**
- `src/Softwareschmiede/Infrastructure/Data/SqliteHardeningConnectionInterceptor.cs:110-115`

**Begründung:**
Nur `DataSource == ":memory:"` wird als In-Memory erkannt. SQLite-Shared-Cache-In-Memory-Verbindungen
der Form `Mode=Memory;Cache=Shared` besitzen typischerweise einen benannten `DataSource`-Wert und
werden daher wie Dateien behandelt: Es wird `PRAGMA journal_mode=WAL` ausgeführt und der Name landet
im statischen Tracking. Das Pragma ist dort erwartbar wirkungslos und das Busy-Timeout grundsätzlich
zulässig, sodass kein akuter Defekt entsteht. Die Dokumentation „In-Memory wird übersprungen" stimmt
aber nicht, und das Timeout kann in Tests, die bewusst sofortige Lock-Fehler erwarten, das Timing
verändern.

**Fix-Richtung:**
Den Verbindungsmodus über `SqliteConnectionStringBuilder` auswerten (`Mode=Memory`) statt nur den
`:memory:`-Sonderfall zu vergleichen. Für Shared-Memory optional gezielt dokumentieren, dass
busy_timeout bewusst gesetzt wird.

### 12. Watchdog-Turnalter basiert auf der systemverstellbaren Wanduhr — **minor**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:892`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:900-907`

**Begründung:**
Das Turnalter wird aus `DateTimeOffset.UtcNow` berechnet. Eine Systemzeitkorrektur nach vorn kann
einen gesunden Turn künstlich über die harte Kappe altern lassen und einen unnötigen Host-Abbruch
auslösen; eine Korrektur nach hinten verzögert die Erkennung. Die internen Timer von `WaitAsync`
und `CancelAfter` sind dagegen monotonisch.

**Fix-Richtung:**
Für die Altersbestimmung eine monotone Zeitquelle verwenden (`Stopwatch.GetTimestamp` bzw. abgeleitete
monotone Elapsed-Zeit) oder den Turn-Start inklusive monotonem Timestamp parallel zur diagnostischen
UTC-Zeit führen.

### 13. Watchdog-Task ist fire-and-forget und wird beim Dispose nicht abgeschlossen — **minor**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:210-215`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:1368-1409`

**Begründung:**
Der Watchdog wird als unbeobachtete Hintergrundtask gestartet und die Task-Referenz nicht
gespeichert. Beim Manager-Dispose wird zwar `_lifetimeCancellation` abgebrochen, aber ein bereits
laufender Takt wird nicht abgewartet. Er kann dadurch parallel zur weiteren Container-/Provider-
Auflösung noch Scopes erzeugen oder Datenbankzugriffe ausführen. Die Fehlerkapselung verhindert
zwar unobserved exceptions weitgehend, erzeugt aber Shutdown-Rauschen und einen unnötigen
Lebenszyklus-Blindfleck.

**Fix-Richtung:**
Die Watchdog-Task speichern und beim Dispose nach dem Cancel mit kleinem Budget awaiten; bei
Überschreitung beobachtet im Hintergrund belassen, analog zu den anderen begrenzten Shutdown-Pfaden.

### 14. Registry-Ersatz entsorgt synchron unter der zentralen Sperre — **minor**

**Fundstelle:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationHostRegistry.cs:41-62`

**Begründung:**
Beim Ersetzen eines toten Hosts wird `DisposeAsync().GetAwaiter().GetResult()` synchron innerhalb
derselben Registry-/Pluginwechsel-Sperre ausgeführt. Ein schwieriger Teardown ist zwar intern
zeitlich gedeckelt, kann aber dennoch viele Sekunden dauern; in dieser Zeit blockieren Hoststarts
und Ingest-Prüfungen aller Projekte. Der Watchdog benutzt genau diesen Pfad nun periodisch und
automatisch, wodurch die vorbestehende Blockade praktisch relevanter wird.

**Fix-Richtung:**
Den Eintrag atomar unter der Sperre austauschen bzw. als „wird ersetzt" markieren, die eigentliche
asynchrone Entsorgung aber außerhalb der Sperre ausführen. Dabei muss die Ein-Host-Invariante über
einen expliziten Zustand erhalten bleiben.

### 15. Planversprechen zu Initial-/Zwischenprompt-Frist ist nicht testgedeckt — **minor**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:774`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:1163`
- `src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationHostContinuityTests.cs`

**Begründung:**
Code-seitig verwenden Batch, Zwischenprompt und Initialprompt denselben Wrapper. Die neuen Tests
decken den Batch-Hänger und einen gesunden Batch-Turn ab, nicht jedoch den Initialprompt oder den
Zwischenprompt. Gerade der Initialprompt ist nach Befund 2 der riskanteste Pfad, weil sein Cleanup
separat und schwächer implementiert ist.

**Fix-Richtung:**
Dedizierte Tests für Timeout im Initialprompt und im Zwischenprompt ergänzen, jeweils mit Nachweis
der Unsicherheitswiederholung und — nach Behebung der Befunde 1/2 — mit Nachweis, dass kein
parallel arbeitender Alt-Agent entsteht.

## Bewertung der ResX-Planabweichung

Die neue Diagnosezeile in `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs:625-632`
verwendet hardcodierte deutsche Strings. Das ist hier **vertretbar und kein eigenständiger
Codebefund**: Das gesamte `SettingsViewModel` ist bereits durchgehend mit hartcodierten deutschen
UI-Texten aufgebaut; im App-Projekt wurden bei dieser Prüfung keine bestehenden `.resx`-Ressourcen
oder eine etablierte ResourceManager-Infrastruktur gefunden. Eine isolierte ResX-Einführung nur für
diese eine Zeile wäre inkonsistent gewesen. Allerdings ist es ehrlich als Planabweichung zu führen,
weil der Plan ausdrücklich ResX de/en vorsah; bei einer späteren Lokalisierungsentscheidung sollte
der gesamte Bereich einheitlich migriert werden.

## Positivbefunde

1. **Alle drei Prompt-Pfade nutzen denselben Timeout-Wrapper**: Batch, Zwischenprompt und
   Initialprompt rufen erkennbar `SendPromptWithTurnTimeoutAsync` auf; es gibt keinen versehentlich
   unbefristeten Prompt-Pfad.

2. **Die harte `WaitAsync`-Frist ist grundsätzlich geeignet, nicht-kooperative Turns abzubrechen**:
   Selbst wenn der Agent das Token ignoriert, kehrt der Host nach der Frist zurück. Damit ist die
   zentrale Kontinuitätsidee vorhanden; die kritischen Mängel betreffen vor allem die anschließende
   Remote-Beendigung und Neuaufbau-Serialisierung.

3. **Verwaiste Tasks haben keinen direkten EF-Schreibzugriff**: Die Batch-/Prompt-Completion liegt
   im Host-Controlflow hinter erfolgreichem `await`; eine nachträglich erfolgreiche verwaiste
   `sendTask` markiert durable Arbeit nicht eigenständig als abgeschlossen.

4. **Cleanup-Härtung ist strukturell deutlich besser als zuvor**: `RunErrorCleanupStepAsync`
   verhindert, dass Fehler in Teardown-/Transcript-Schritten den Neustartpfad direkt verlassen;
   `_loopEnded` liegt im innersten `finally` und wird zuverlässig gesetzt.

5. **Watchdog-Takte sind fehlerkapselt und nicht überlappend**: Jeder Takt wird vollständig awaited;
   einzelne Tick-Fehler werden geloggt und beenden die Schleife nicht. Die Cancellation-Behandlung
   beim Shutdown ist im Grundmuster vorhanden.

6. **Host-Zugriffe des Watchdogs sind überwiegend thread-sicher**: Registry-Snapshots sind Kopien;
   Turn-Start wird über `Interlocked` gelesen/geschrieben; `RequestWatchdogAbort` fängt die
   Dispose-Race des CancellationTokenSource ab. Ein direkter Datenstruktur-Race ist nicht erkennbar.

7. **Eskalationszähler besitzt die geforderte Grundsemantik**: Projekte werden nur bei mehreren
   aufeinanderfolgenden betroffenen Takten gemeldet; gesunde oder nicht mehr kandidierende Projekte
   werden entfernt; deaktivierte Projekte mit reiner Ereignisarbeit sind ausgeschlossen. Die
   Meldung ist zustandsbasiert und erzeugt kein wiederholtes Benachrichtigungs-Spamming.

8. **Schalter-Vorrang ist im Rescan doppelt abgesichert**: Deaktivierte Projekte werden bereits in
   der Kandidatenmenge und erneut in `ResumeProjectIngestAsync` gefiltert; die Zwischenprompt-Ausnahme
   entspricht der bestehenden Schritt-1-Semantik.

9. **SQLite-Härtung ist grundsätzlich richtig platziert**: Der produktive DbContext erhält den
   Interceptor zentral; busy_timeout wird bei synchronen und asynchronen Öffnungen je Verbindung
   gesetzt. Es wurden keine konkurrierenden EF-Retry-Strategien gefunden, mit denen der Interceptor
   kollidieren würde.

10. **Keine offensichtliche Secret-Exposition in den neuen Logs/Meldungen**: Neue Fehler- und
    Statusmeldungen verwenden überwiegend `OrchestrationSecretRedactor` bzw. enthalten keine Prompt-
    oder Tokeninhalte; Projekt-IDs und Projektnamen sind für Diagnose/UI fachlich vorgesehen.

## Gesamturteil

Der Commit implementiert die geforderten Mechanismen sichtbar und in großen Teilen sauber, ist aber
in der derzeitigen Form **nicht als robuste Kontinuitätslösung freigebbar**. Der zentrale kritische
Mangel ist nicht das Erkennen des Timeouts, sondern die fehlende Serialisierung zwischen altem und
neuem Agenten: Weder ist der Remote-Turn protokollkorrekt abgebrochen noch ist der Ersatzstart an
einen nachgewiesenen Prozess-/Token-Teardown gebunden; der Initialprompt-Pfad umgeht selbst die
vorhandene Evidence-Infrastruktur. Diese beiden kritischen Befunde sollten vor einem Merge oder
zumindest vor der Auslieferung des Schritts behoben werden. Die wichtigen Watchdog-, Eskalations-,
Cleanup- und WAL-Befunde sind anschließend mit gezielten Regressionstests abzusichern.
