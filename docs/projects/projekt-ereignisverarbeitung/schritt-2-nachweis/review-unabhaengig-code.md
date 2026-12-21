# Unabhängiges Code-Review — Schritt 2 (projekt-ereignisverarbeitung-schritt-2-server-ereignisbereitstellung)

Prüfer: unabhängiger Review-Agent (nicht an der Implementierung beteiligt).
Gegenstand: `git diff projekt-ereignisverarbeitung...HEAD` (45 Dateien, +3.617 Zeilen), Fokus `server/Softwareschmiede.StatusServer/`.
Das bisherige `review-code.md` ist ein Selbstreview und wurde entsprechend skeptisch nachgeprüft — mehrere seiner „✅"-Aussagen halten der unabhängigen Prüfung nicht stand.

## Kritische Befunde

### K1 — Update-Trigger erbt die Berechtigung sämtlicher Consumer-Tokens (Privileg-Vererbung ohne Trennung)

**Fundstellen:** `server/Softwareschmiede.StatusServer/Program.cs:278-296` (UseWhen-Middleware), `server/Softwareschmiede.StatusServer/Update/StatusServerUpdateTools.cs:39-68`, `server/Softwareschmiede.StatusServer/Endpoints/ScmWorkOrderEndpoints.cs:196-205`

Die `/mcp`-Absicherung akzeptiert **jedes** gültige Relay-Token — es gibt keine Berechtigungstrennung. Dieselben Relay-Tokens werden aber flächendeckend an Consumer-Clients (Softwareschmiede.App-Installationen auf Anwender-Maschinen) ausgegeben, damit diese ihre Arbeitsaufträge abrufen (`ScmWorkOrderEndpoints`, `StatusRelayHub`). Folgen:

1. **Jeder Inhaber eines beliebigen Consumer-Tokens kann den internetexponierten Server aktualisieren und neu starten** — inkl. `install=true` (Code-Austausch, Downtime). Das ist ein massiver Privilegien-Sprung: ein Token, das zum *Lesen eines Auftragsstroms* ausgegeben wurde, steuert die *Server-Software-Installation*.
2. Dieselben Tokens werden am Work-Order-Endpunkt **auch als Query-Parameter `access_token` akzeptiert** (`ScmWorkOrderEndpoints.cs:202-204`) — sie landen damit potenziell in URLs, Browser-/Proxy-/Access-Logs. Die Begründung der MCP-Middleware („hochwertige Token gehören nicht in URLs", Kommentar in `Program.cs:273-277`) gilt damit im selben System schon für den Bestandspfad nicht — die durch den Update-Trigger aufgewerteten Tokens sind leckagegefährdet.
3. Die Planbegründung „Inhaber eines gültigen Relay-Tokens = bestehende Maschinen-Admin-Berechtigung" (plan.md:72) ist fachlich falsch: Consumer-Tokens sind eben keine Admin-Berechtigung, sondern Client-Zugänge.

Zwar kontrolliert ein Angreifer mit Token den *Inhalt* des Updates nicht (Quelle serverseitig fixiert, SHA-256-Manifest), aber er kann beliebig oft Installationen/Neustarts auslösen — ein dauerhaftes DoS- und Downtime-Primitive gegen den produktiven Server, plus erzwungene Updates zum jeweils neuesten Pre-Release.

**Erwartung:** dedizierte Berechtigung für den Update-Trigger (z. B. eigenes Token-Flag/Scope, separates Admin-Maschinen-Token oder Beschränkung auf Tokens ohne Consumer-Rolle), mindestens jedoch eine bewusste, dokumentierte Risikoentscheidung mit Begründung — siehe W1.

## Wichtige Befunde

### W1 — Die von AK7 zwingend geforderte Bedrohungsbetrachtung existiert nicht

**Fundstelle:** requirement.md:34/47 (AK7: „dokumentierte Bedrohungsbetrachtung"), plan.md:72 (Schritt 17: „eigenes Dokument `docs/projects/projekt-ereignisverarbeitung/schritt-2-bedrohungsbetrachtung-update-trigger.md`")

Das Dokument ist im gesamten Repo nicht vorhanden (verifiziert per Dateisuche, auch nicht im Diff). AK7 verlangt es ausdrücklich — der Selbstreview und der plan-check verweisen auf die Begründungspflicht der Gleichwertigkeit, geliefert wurde sie nicht. Gerade angesichts von K1 ist das kein Formalismus: die zentrale Sicherheitsannahme ist ungeprüft und undokumentiert.

### W2 — Kein Audit-Logging des Update-Triggers; Token-Identität wird verworfen

**Fundstellen:** `StatusServerUpdateTools.cs` (gesamte Datei — kein `ILogger`), `Program.cs:288` (`IsValidAsync` statt `ValidateAsync`)

Der Tool-Aufruf erzeugt keinen einzigen Audit-Log-Eintrag (welches Token, wann, mit welchen Parametern, welches Ergebnis). Die Middleware nutzt zudem `IsValidAsync` und verwirft damit die verfügbare Token-Identität (`ValidateAsync` liefert `RelayTokenIdentity` inkl. TokenId). Bei Missbrauch (K1) oder einer versehentlich ausgelösten Installation ist forensisch nicht nachvollziehbar, wer den Trigger ausgelöst hat. Für einen internetexponierten Code-Austausch-Endpunkt ist Audit-Logging Pflicht, nicht Kür.

### W3 — Kein Rate-Limiting / kein Missbrauchsschutz gegen wiederholte Installationen

**Fundstelle:** `StatusServerUpdateTools.cs:39-68`

`trigger_update` kann beliebig oft aufgerufen werden. Jede erfolgreiche Installation startet den Server neu — ein legitimes (oder kompromittiertes) Token kann den Server in eine Dauer-Neustart-Schleife versetzen. Es gibt weder eine Mindestinvervall-Sperre noch eine Zählung/Begrenzung. `confirmDowntime` schützt nur vor *versehentlicher* Auslösung (der Angreifer setzt beide Parameter selbst), nicht vor missbräuchlicher Wiederholung.

### W4 — Backfill-Scan wächst unbegrenzt und erzeugt permanenten Log-Spam

**Fundstellen:** `GitHubWebhookBackfillService.cs:90-175`, `GitHubWebhookBackfillBackgroundService.cs:23` (15-Minuten-Intervall)

- Der Scan fährt **bei jedem Lauf den gesamten Belegbestand ab dem Watermark** erneut durch (Offset-Paginierung über `GitHubWebhookDeliveries`, deren Zeilen niemals gelöscht werden — die Retention leert nur Payloads). Es gibt keinen Scan-Fortschritt/High-Watermark; die Laufzeit jedes Intervalls wächst linear mit der Gesamtbelegzahl, dauerhaft, für jede aktivierte Consumer-Art. Die Idempotenz macht das korrekt, aber nicht effizient — auf einem produktiven Server mit Monaten Beleggeschichte wird das zum Dauerlast-Problem (jeweils alle 15 min, pro Art).
- **Nicht rekonstruierbare Belege** (payload-geleert oder Transformationsfehler, `notReconstructable++`, Zeile 125) werden **bei jedem einzelnen Lauf erneut als Warning geloggt** (`LogWarning` Zeile ~166) — ein einmal defekter Beleg erzeugt 96 Log-Warnungen pro Tag, permanent. Das untergräbt den Log-Wert und die Fehlersichtbarkeit, die der Schritt eigentlich verbessern soll.

**Erwartung:** Scan-Fortschritt je Consumer-Art persistieren (Hochwassermarke der abgearbeiteten Belege) oder zumindest nicht-rekonstruierbare Belege als endgültig markieren/stumm zählen statt wiederholt warnen.

### W5 — Failed-Aufträge: kein Löschungspfad *und* kein Wiederaufnahmepfad — unbegrenztes Wachstum ohne Lösungsweg

**Fundstellen:** `ScmWorkOrderStore.cs:516-530` (`CleanupRetainedAsync`), Fehlersicht `AdminPagesComposer.RenderEventErrorStates`

Die Retention löscht `Failed` bewusst nie (nachvollziehbare Projektregel-Entscheidung). Aber es existiert **keinerlei Mechanismus** — weder Admin-Aktion noch API —, um endgültig fehlgeschlagene Aufträge nach Ursachenbehebung erneut anzustoßen oder bewusst/spurenfrei zu entfernen (verifiziert per Volltextsuche über alle Server-Quellen). Konsequenzen:

- Die Tabelle `ScmWorkOrders` inkl. gespeicherter Payloads wächst bei jedem systematischen Fehler (z. B. defekter Consumer über Tage) unbegrenzt — exakt die Speicherproblem-Klasse, die die Retention ursprünglich verhindern sollte, nur zeitverschoben.
- Die UI-Aussage „sie bleiben hier sichtbar, bis die Ursache behoben ist" ist hohl: Nach der Ursachenbehebung ändert sich nichts — die Aufträge bleiben terminal `Failed` und die Fehleranzeige zeigt den „Fehlerzustand" für immer, trainiert den Admin also auf Alarm-Ignoranz.

**Erwartung:** mindestens ein spurenfreier (auditierter) Admin-Lösch-/Quittierpfad oder ein Requeue; idealerweise beides.

## Minor-Befunde

### M1 — Lost-Update-Race beim 401-Zähler
`GitHubAppConnectionService.cs:52-57`: `RejectedWebhookDeliveryCount++` ist Read-Modify-Write ohne Sperre/Optimistic-Concurrency; zwei gleichzeitige Ablehnungen verlieren ein Inkrement. Für einen groben Fehlerindikator vertretbar, aber der Zähler ist dann „mindestens so viele", nicht exakt.

### M2 — Der 401-Zähler misst nicht „verlorene GitHub-Zustellungen", sondern sämtlichen signatur-invaliden Internet-Traffic
`GitHubWebhookEndpoints.cs` (~Zeile 86-100): Der Endpunkt ist `AllowAnonymous` und internetexponiert; jeder Scanner/Bot, der die URL rattert, erzeugt 401-Zählungen und löst den Dauerfehler-Alarm aus, ohne dass je ein echtes GitHub-Ereignis verloren ging. Die Semantik „Zähler über Null = endgültig verlorene Ereignisse" (Fehlersicht-Text) stimmt so nicht. Mindestens eine Prüfung auf plausible GitHub-Header (`X-GitHub-Delivery`-Format) vor der Zählung wäre nötig — oder der UI-Text muss die Unschärfe ehrlich benennen.

### M3 — PK-Race bei gleichzeitiger Erst-Tokenanlage derselben Consumer-Art schlägt als 500 durch
`ScmConsumerKindWatermarkService.cs:97-132`: Zwei parallele Erst-Tokenanlagen derselben Art lesen beide `preexistingActive == 0` und fügen beide dieselbe Watermark-PK ein — das zweite `SaveChanges` (das auch den Token enthält, `RelayTokenService.cs:72-76`) wirft `DbUpdateException` unbehandelt → HTTP 500, Token nicht angelegt. Anders als `EnsureDeploymentWatermarkAsync` (Zeile 54-62) wird die Race hier nicht abgefangen. Selten (zwei Admins gleichzeitig), aber trivial mitigierbar.

### M4 — `EnsureDeploymentWatermarkAsync` verschluckt alle `DbUpdateException` pauschal
`ScmConsumerKindWatermarkService.cs:54-62`: Der Catch kommentiert die Race als Grund, fängt aber *jede* `DbUpdateException` — auch reale Schema-/Integritätsfehler beim allerersten Start, die dann als „Watermark nicht gesetzt" still die komplette Nachrüstung deaktivieren (fail-closed, aber unsichtbar). Mindestens ein Log-Eintrag im Catch fehlt.

### M5 — Request-CancellationToken steuert den Installationsanlauf
`StatusServerUpdateTools.cs:62`: Bricht der MCP-Client die Verbindung ab (oder der Server beginnt im Zuge der Installation den eigenen Shutdown), propagiert der Abbruch in `StartInstallAsync`. Der Effekt ist bibliotheksintern und ungetestet — halb-angestoßene Installationen sind nicht ausgeschlossen. Für den Check-Teil ist der Request-Abbruch richtig; für den Install-Teil wäre ein losgelöstes Token erwägenswert.

## Verifiziert unproblematisch (bewusst scharf nachgeprüft, ohne Befund)

- **Middleware-Fail-Closed:** `Program.cs:278-296` — ohne/ungültigem Token 401 vor jeder Endpunktausführung; `RelayTokenValidator` gibt bei `null`/leer/DB-Fehler (Exception → 500) niemals Zugriff; `UseWhen` steht vor `MapMcp`, `PathBase`-Stripping erfolgt vorher, `StartsWithSegments` respektiert Segmentgrenzen (kein `/mcpfoo`-Bypass), kein Query-Token, kein Cookie-Fallback am `/mcp`-Pfad. Stateless MCP ändert daran nichts (jede Anfrage läuft durch die Middleware).
- **`confirmDowntime`:** wirksam gegen *versehentliche* Installation (Ablehnungspfad im Tool korrekt) — aber eben nur dagegen (siehe W3).
- **Synthetischer Key `backfill/{deliveryId}`:** kann nicht mit echten Schlüsseln kollidieren — Dedupe (`CreateDeduplicationKey`/`CreateEventVersionKey`, `ScmWorkOrderStore.cs:47-104`) ist inhalts- und consumer-art-basiert und verwendet die Delivery-Id nicht; GitHub-Delivery-Ids (GUIDs) enthalten keinen `/`. Die Nachrüstung desselben Ereignisses erzeugt denselben EventKey und wird korrekt dedupliziert.
- **Generationslogik** (Token-Löschung/Neuanlage): Watermark-Fortschreibung bei Generationsbeginn korrekt implementiert (Persistenzstand statt Änderungsnachweis gezählt — Kommentar stimmt mit dem Code überein); die im Selbstreview genannte Doppelsetz-Race ist korrekt beschrieben, verschweigt aber M3.
- **Reconciliation-Baseline-Floor:** `GitHubWorkOrderReconciliationService` — Floor greift nur bei fehlendem Checkpoint, progressive Checkpoints laufen weiter; Kandidatenfilter je Art korrekt.
- **Horizont-Durchsetzung:** In-Schleifen-Wächter (`delivery.ReceivedUtc < watermark → continue`) und SQL-Filter vorhanden; ohne Bereitstellungs-Watermark wird verweigert statt unbegrenzt gescannt.
- **Webhook-401-Zählstelle:** Inkrement liegt ausschließlich im Signatur-Fehlerpfad (nicht bei 400/404/413/503); Best-effort-Catch verändert die Antwort nicht.
- **HTML-Ausgabe:** neue Admin-Seiten nutzen `PageShell.E`-Encoding an den relevanten Stellen.
- **Secrets:** keine Tokens/Secrets in Logs oder im neuen Code; Update-Tool loggt keine sicherheitsrelevanten Eingaben (es loggt gar nichts — siehe W2).

## Ergebnis

**1 kritischer Befund, 5 wichtige Befunde, 5 Minor-Befunde.** Die im Selbstreview vergebene Gesamtaussage „keine blockierenden Befunde" ist nicht haltbar: K1 (Berechtigungskonzept des Update-Triggers) und W1 (fehlende, von AK7 zwingend geforderte Bedrohungsbetrachtung) berühren direkt die Abnahmekriterien AK6/AK7 des Schritts.
