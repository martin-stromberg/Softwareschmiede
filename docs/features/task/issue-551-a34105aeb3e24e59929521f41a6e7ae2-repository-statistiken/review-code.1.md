# Code-Review: Repositorybezogene Issue-Statistiken (Issue #551)

**Geprüfte Änderungen:** Diff gegen `staging` (uncommitted), Produktivcode `server/Softwareschmiede.StatusServer/**` (Statistics/, Endpoints/, Data/, Migration, Program.cs, GitHubStatusService, StatusPageComposer, WebhookIngestion) und Tests `server/Softwareschmiede.StatusServer.Tests/{Statistics,DataMigration}`.

**Ergebnis: Befunde vorhanden** (3 mittel, 8 niedrig)

Die Implementierung ist insgesamt sehr durchdacht: saubere Trennung von Berechnung/Darstellung/Zugriff, injizierbare Zeitquelle, defensive API-Klassifikation, atomares Lease-UPDATE mit korrekter ChangeTracker-Behandlung, konsequente HTML-Codierung, Antiforgery + PRG beim Refresh, PR-Ausschluss über `pull_request`-Objekt, solide Testabdeckung (95+ Testfälle in den neuen Suiten inkl. PR-Ausschluss, Trendregel, Backlog, Migration). Die folgenden Befunde sind dennoch konkret adressierbar.

## Mittlere Befunde

### M1 — Race Condition: `RequestAsync` kann eine atomar gewonnene Lease überschreiben (Parallelverletzung zu Akzeptanzkriterium 14)
- **Datei:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsSyncRequestService.cs:82-163`; Wechselwirkung mit `RepositoryStatisticsStore.TryAcquireLeaseAsync` (`RepositoryStatisticsStore.cs:238-278`)
- **Ursache:** `RequestAsync` arbeitet als nicht-atomares Read-Modify-Write auf der getrackten Entität. Sequenz: (1) Request liest Zustand `Failed`/`Succeeded` oder `Running` mit abgelaufener Lease (kein `AlreadyActive`); (2) der Worker gewinnt zeitgleich die Lease per atomarem rohen UPDATE (`Status=Running`, `LeaseOwner=worker-…`); (3) `SaveChangesAsync` des Requests schreibt danach `Status=Queued`, `LeaseOwner=null`, `LeaseUntilUtc=null` über die gewonnene Lease. Die DB zeigt wieder `Queued`, der Worker läuft aber bereits — ein zweiter Aktivierungszyklus kann denselben Kandidaten erneut akquirieren: **zwei parallele Läufe desselben Repositories**, genau das von AK 14 verbotene Szenario. EF schreibt hier alle explizit gesetzten (geänderten) Properties, das Zeitfenster ist klein, aber real (gerade bei manuellem Refresh während verwaister Läufe).
- **Fixvorschlag:** Den Queue-Übergang ebenfalls als atomares, bedingtes UPDATE ausführen (z. B. `UPDATE … SET Status='Queued', … WHERE RepositoryId=@id AND Status NOT IN ('Queued','WaitingForRetry') AND NOT (Status='Running' AND LeaseUntilUtc > @now)` analog zu `TryAcquireLeaseAsync`) und das Ergebnis (betroffene Zeilen) als `Enqueued`/`AlreadyActive`-Entscheidung verwenden, statt auf einem zuvor gelesenen Snapshot zu schreiben. Alternativ nach dem Speichern den Zustand erneut lesen und bei verlorenem Rennen die fremde Lease respektieren.

### M2 — Katalogpflege im Request-Pfad der Statusseite: N+1-Schreibzugriffe und synchrone GitHub-API-Aufrufe pro Seitenaufruf
- **Datei:** `server/Softwareschmiede.StatusServer/Program.cs:265-296` (Root-Handler), `Statistics/RepositoryCatalogService.cs:45-134` (`UpsertFromStatusRepositoriesAsync`, `EnsureSystemSourcesAsync`), `Statistics/RepositoryStatisticsStore.cs:62-121` (`UpsertCatalogEntryAsync` mit `SaveChanges` je Eintrag)
- **Ursache:** Bei **jedem** Aufruf von `/` (Auto-Reload alle 15 s je geöffnetem Browser) werden (a) je Repository mindestens ein SELECT plus INSERT/UPDATE in jeweils eigener `SaveChanges`-Roundtrip ausgeführt (kein Batch- oder Skip-wenn-unverändert-Pfad — `UpdatedUtc`/`LastSeenUtc` werden immer neu geschrieben, also immer ein Write je Eintrag), (b) Installations- und SCM-Bestände komplett erneut gescannt und (c) `AnalyzeAppSnapshotsAsync` über den Resolver bei Cache-Leerlauf **synchrone GitHub-API-Aufrufe im HTTP-Request** auslösen kann (Timeout bis 30 s im schlimmsten Fall, je Kandidat). Das verschlechtert Latenz, SQLite-Schreiblast und API-Budget der zentralen Statusseite dauerhaft.
- **Fixvorschlag:** Katalogpflege komplett in den bereits vorhandenen `RepositoryCatalogBackgroundService` verlagern (Intervalllauf) und im Seiten-Handler nur noch lesen (`ListEntriesAsync`); Schreibzugriffe auf tatsächliche Änderungen reduzieren (Vergleich vor Update bzw. `LastSeenUtc`-Schreiben drosseln, z. B. nur wenn älter als x Minuten) und Upserts gebündelt in einer Transaktion/einem SaveChanges ausführen.

### M3 — Trendzustände sind nicht farblich unterscheidbar (Akzeptanzkriterium 9 verletzt)
- **Datei:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:231-243` (`DescribeTrend`), `RenderMetricCards` (189-197), CSS-Konstante ab Zeile 281
- **Ursache:** AK 9 verlangt, dass die Zustände wächst/schwankt/stabil „farblich (grün/orange/rot) **und** zusätzlich textlich unterscheidbar" sind. `DescribeTrend` liefert nur Text („wachsend (+3)" etc.); die Metrik-Karte erhält keine zustandsabhängige CSS-Klasse, im Statistics-CSS existiert keine Trend-Farbklasse. Die farbliche Unterscheidbarkeit fehlt vollständig.
- **Fixvorschlag:** Je `TrendState` eine Klasse auf die Metrik-Karte bzw. den Wert setzen (z. B. `trend-growing`/`trend-stable`/`trend-shrinking` mit grün/orange/rot, dark-/light-tauglich über CSS Custom Properties) und die Textbezeichnung beibehalten; Composer-Test auf die Klassen erweitern.

## Niedrige Befunde

### N1 — Veraltete rekonstruierte `closed`-Ereignisse überleben eine Wiedereröffnung
- **Datei:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsStore.cs:181-199` (`MaintainReconstructedEventsAsync`)
- **Ursache:** Stale-`closed`-Bereinigung erfolgt nur, wenn `ClosedUtc` gesetzt ist. Wird ein Issue wiedereröffnet (`ClosedUtc` → `null`), bleibt das alte rekonstruierte `closed`-Event bestehen, obwohl die Stammdaten keinen Abschluss mehr kennen. Aktuell folgenlos (Berechnung nutzt nur Stammdaten), aber inkonsistent für die explizit geplante spätere ereignisbasierte Backlog-Berechnung.
- **Fixvorschlag:** Im `else`-Zweig (kein `ClosedUtc`) alle rekonstruierten `closed`-Events des Issues entfernen — symmetrisch zum Stale-Pfad.

### N2 — Catch-up-Kette ohne Obergrenze/Mindestintervall
- **Datei:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsSyncRunner.cs:688-694`
- **Ursache:** Jeder Scan, der länger als `ScanOverlapMinutes` (Default 5 min) dauert, reiht sofort mit `force: true` den nächsten ein. Bei großen Repositories oder dauerhaft hoher Issue-Fluktuation entsteht ein potenziell endloser Scan-Loop mit permanentem GitHub-API-Druck (nur Rate-Limit-Backoff begrenzt ihn indirekt). Ein fachlicher Fortschritt pro Kette ist zwar gegeben, aber es gibt kein explizites Schutzventil.
- **Fixvorschlag:** Catch-up nur auslösen, wenn seit `ScanStartedUtc` neue Aktivität plausibel ist, oder ein Mindestintervall/Kettenlängen-Limit (z. B. max. n verkettete Catch-ups, danach regulärer Rhythmus) einführen.

### N3 — Altersklassen und Trend-Vergleichszeitpunkt in UTC statt lokaler Serverzeit
- **Datei:** `server/Softwareschmiede.StatusServer/Statistics/Calculation/RepositoryStatisticsCalculator.cs:73` (Alter aus `nowUtc - CreatedUtc`), `:171-173` (`nowUtc.AddDays(-30)`)
- **Ursache:** Das Requirement legt die Zeitbasis („Aggregationen, Monatsgrenzen, **Altersklassen** … in lokaler Serverzeit") fest. Die Altersklassen werden tageweise rein in UTC gerechnet; issues nahe an Klassengrenzen können dadurch um einen Tag falsch einsortiert werden, und der 30-Tage-Vergleichszeitpunkt ist nicht am lokalen Kalendertag ausgerichtet. Praktisch kleine Abweichung, aber eine dokumentierte Abweichung von der Festlegung.
- **Fixvorschlag:** Alter und Vergleichszeitpunkt über `TimeZoneInfo.ConvertTime` in lokale Tagesgrenzen überführen (analog zur Monatslogik) oder die Abweichung explizit in der Implementierungsdokumentation festhalten.

### N4 — Keine automatische Fortschrittsaktualisierung während laufender Scans
- **Datei:** `server/Softwareschmiede.StatusServer/Statistics/RepositoryStatisticsPageComposer.cs:140-159`
- **Ursache:** Die Fortschrittskarte aktualisiert sich nur bei manuellem Neuladen (Hinweistext). AK 13 verlangt zwar nur „erkennbaren" Fortschritt — formal erfüllt —, aber bei Erstbefüllungen, die viele Minuten bis Stunden laufen können, starrt der Nutzer auf einen ein gefrorenen Stand; die Seite hat auch kein `<meta http-equiv="refresh">` o. ä. während `ScanActive`.
- **Fixvorschlag:** Während `ScanActive` ein Meta-Refresh (z. B. 10–15 s) in die Seite einbetten; kostet keine JavaScript-Abhängigkeit.

### N5 — Negative Backlog-Werte werden im SVG gekappt, aber als Text negativ ausgegeben
- **Datei:** `server/Softwareschmiede.StatusServer/Statistics/Svg/SvgChartBuilder.cs` (`YForValue` mit `Math.Clamp(value/axisMax, 0, 1)`), `IssueActivityChartRenderer.cs` (Wert-Label `point.BacklogEnd`)
- **Ursache:** Der Calculator lässt negative Backlogs bewusst als Datenqualitätssignal zu, die Linie wird aber bei 0 geklemmt, während das Wertlabel den negativen Wert zeigt — die Linie suggeriert „0", der Text „−n". Inkonsistente Visualisierung des ohnehin schon erklärungsbedürftigen Sonderfalls.
- **Fixvorschlag:** Entweder negative Werte in der Achse mit abbilden (Minimum in die Skala einbeziehen) oder Label und Linie konsistent behandeln und einen erläuternden Hinweis ausgeben.

### N6 — Semantisch falsche `Sqlite:Autoincrement`-Annotation auf fremdvergebenem Primärschlüssel
- **Datei:** `server/Softwareschmiede.StatusServer/Migrations/20261210213823_RepositoryIssueStatistics.cs` (`GitHubRepositoryCatalogEntries.RepositoryId`)
- **Ursache:** `RepositoryId` ist die extern von GitHub vergebene numerische Id, wird also immer explizit eingefügt — die Autoincrement-Annotation ist semantisch falsch (in SQLite funktional harmlos, erzwingt aber die `sqlite_sequence`-Buchführung und verwirrt bei späteren Modelländerungen/Migrations-Diffs).
- **Fixvorschlag:** Annotation entfernen (ValueGeneratedNever am Modell bzw. Migration ohne Autoincrement neu erzeugen); bestehende Datenbanken sind davon nicht betroffen, da die Migration noch nicht ausgeliefert ist.

### N7 — Statistikseite: Refresh-POST bei unbekannter Id ohne Rückmeldung
- **Datei:** `server/Softwareschmiede.StatusServer/Endpoints/RepositoryStatisticsEndpoints.cs:70-92`
- **Ursache:** `UnknownRepository` fällt im `switch` auf `_ => null` und redirectet kommentarlos auf die Statistikseite, die dann 404 rendert. Funktional kontrolliert, aber der Nutzer erhält keinen Hinweis, warum nichts eingereiht wurde. Zusätzlich ist der Endpoint erreichbar, ohne dass die Id vorab validiert wird.
- **Fixvorschlag:** Bei `UnknownRepository` direkt 404 bzw. den 404-Composer rendern oder einen eigenen Meldungsschlüssel ergänzen.

### N8 — Testlücke beim kritischsten Nebenläufigkeitspfad
- **Datei:** `server/Softwareschmiede.StatusServer.Tests/Statistics/` (kein Test für das Zusammenspiel `RequestAsync` ↔ `TryAcquireLeaseAsync`)
- **Ursache:** Die Suite deckt Runner, Store, Calculator, Endpoints, Composer und API-Klassifikation ordentlich ab, aber es gibt keinen Test, der das gleichzeitige Enqueue/Acquire-Verhalten (M1) oder die Lease-Verwaistungs-Übernahme konkurrierender Aktivierungen prüft — ausgerechnet der Bereich, den AK 14 explizit fordert. Die vorhandenen Tests würden M1 nicht entdecken (kein falsch positives Sicherheitsgefühl, aber eine echte Lücke).
- **Fixvorschlag:** Test mit interleavter Ausführung (Lease atomar gewinnen, dann Request mit vorher gelesenem Zustand speichern) bzw. nach dem Fix: Verhalten des atomaren Bedingungs-UPDATEs bei bereits laufender/aktiver Lease absichern.

## Geprüft und ohne Befund

- **EF/SQLite/Migration:** Unix-Millisekunden-Konverter konsistent zwischen LINQ und Raw-SQL (Lease/Retry-Vergleiche), Seitentransaktionen korrekt (Fortschrittsmarken erst nach Upserts committed), `ExecuteDelete`+Detach-Behandlung korrekt, sinnvolle Indizes, destruktive Löschung nur nach 404/410-Einzelverifikation, Migration rein additiv (upgrade-sicher), idempotente Upserts.
- **GitHub-API:** PR-Ausschluss über `pull_request`-Objekt korrekt und getestet; `since`/Sortierungs-Semantik konsistent zum Scanfenster; Wasserzeichen-/Überlappungslogik ohne erkennbare Scan-Lücke; Rate-Limit-/Backoff-Klassifikation inkl. `Retry-After`/`X-RateLimit-Reset` korrekt; `/repositories/{id}/issues` ist zwar undokumentiert, existiert aber und ist zusätzlich durch den owner/name-Fallback abgesichert; keine Tokens in Exceptions/Logs/HTML (PAT nur prozessintern, `internal`).
- **Nebenläufigkeit im Übrigen:** Lease-UPDATE atomar und mit ChangeTracker-Detach abgesichert, Wake-up-Channel nur Hinweis, Shutdown-Requeue kooperativ, Budget-Yield korrekt, ein Worker sequenziell (Version-1-Festlegung).
- **HTML/SVG/Security:** alle dynamischen Texte HTML-codiert, URL-Whitelist http/https, Antiforgery + PRG, `PageAccessPolicy` auf beiden Endpunkten, keine ungeprüften Fremdinhalte, SVG-Text escaped.
- **Zeit-/Berechnungslogik im Kern:** Monatsfenster/12-Monats-Regel, Median/Average, Trend-Schwellenregel inkl. 7–30-Tage-Kennzeichnung und < 7 Tage-Hinweis entsprechen der Festlegung; deterministisch mit injizierbarer Zeit testbar.
- **CS1591/XML-Doku:** neue öffentliche API-Flächen sind überwiegend vollständig dokumentiert; keine Verstöße aufgefallen.
- **Blazor/`RaiseUiActionRequested`-Regel:** nicht anwendbar — es wurden keine Blazor-Komponenten/UI-Aktionen geändert (rein serverseitig gerenderte HTML-Seiten).

## Hinweise zur Verifikation

- Das Review ist statisch erfolgt; ein vollständiger Build/Testlauf wurde in diesem Schritt nicht ausgeführt und sollte vor dem Merge mit der projektüblichen Lane (`dotnet test src/Softwareschmiede.Tests/...` bzw. der Server-Test-Suite) erfolgen.
