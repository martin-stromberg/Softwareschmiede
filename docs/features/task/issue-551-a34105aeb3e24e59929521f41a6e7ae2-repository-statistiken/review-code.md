# Code-Review (Abschlusskontrolle): Repositorybezogene Issue-Statistiken im StatusServer

**Geprüfte Änderungen:** uncommitter Arbeitsstand auf `task/issue-551-…` gegen `staging`; gezielte Abschlusskontrolle des letzten niedrigen Restbefunds aus `review-code.6.md` (kulturabhängiger `since`-Parameter) und seines Fixes in `server/Softwareschmiede.StatusServer/Statistics/GitHubRepositoryStatisticsApiClient.cs` (`BuildIssueQuery`) sowie des neuen ar-SA-Regressionstests in `server/Softwareschmiede.StatusServer.Tests/Statistics/GitHubRepositoryStatisticsApiClientTests.cs`. Zusätzlich stichprobenartige Verifikation des behaupteten Kultur-Audits über alle persistierten/protokollrelevanten Formatierungen im Feature-Bereich und eine Delta-Finalkontrolle der bereits bestätigten Kerninvarianten. `review-code.4.md` bis `review-code.6.md` gelten als bestätigte Ausgangspunkte. Kompilierbarkeit wurde per `dotnet build` des Server-Testprojekts verifiziert (0 Fehler; nur bereits vorhandene, themenfremde NU1902-Paketwarnungen). Die Kulturabweichungen wurden empirisch auf der modernen .NET-Laufzeit (pwsh/.NET 8+) verifiziert: `2026-05-30T10:00:00Z` formatiert sich unter ar-SA ohne InvariantCulture als `1447-12-13T10:00:00Z` (UmAlQuraCalendar bestätigt als Standardkalender), und `DateTimeOffset.TryParse` des ISO-8601-Strings `2026-01-01T00:00:00Z` liefert unter ar-SA korrekt das gregorianische Jahr 2026 zurück.

**Ergebnis: Keine Befunde**

## Kontrolle des Restbefunds aus review-code.6.md

| Befund | Status |
|---|---|
| N1 (`since`-Parameter der Inkrementalscans kulturabhängig formatiert) | **Behoben.** `GitHubRepositoryStatisticsApiClient.cs:166` formatiert jetzt `since.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)`; `using System.Globalization;` ist vorhanden (Zeile 1). Das Ergebnis wird zusätzlich durch `Uri.EscapeDataString` geschützt (Doppelpunkte → `%3A`, in Query-Strings wohldefiniert und von GitHub korrekt dekodiert; der vorhandene Test `GetIssuePage_IncrementalNutztSortUpdatedMitSince` erwartet exakt `since=2026-05-30T10%3A00%3A00Z`). `UtcDateTime` normalisiert einen beliebigen `DateTimeOffset`-Offset korrekt nach UTC, sodass das literale `'Z'` semantisch stimmt; `sinceUtc == null` erzeugt weiterhin keinen Parameter — das ist die bereits akzeptierte, unveränderte Semantik. Der neue Test `GetIssuePage_IncrementalSinceIstKulturinvariantGregorianisch` (Testdatei, Zeilen 149-179) ist substanziell: Er enthält eine Kontrollprobe, die nachweist, dass die ar-SA-Kultur im Testlauf überhaupt wirksam ist (nicht-invariante Formatierung weicht ab), und prüft dann die tatsächlich über die HTTP-Schicht gesendete Request-URI. Die Wirksamkeit der Kontrollprobe wurde unabhängig empirisch bestätigt (ar-SA erzeugt Jahr 1447 / UmAlQura-Kalender; die Kontrollprobe kann also nicht wertlos passieren — im Gegenfall würde der Test laut fehlschlagen statt falsch zu passieren). Threadlokalität ist korrekt: `CultureInfo.CurrentCulture` ist threadbezogen und fließt innerhalb des Tests über die `await`-Grenzen mit dem ExecutionContext; die Wiederherstellung im `finally` ist sauber, parallele Tests anderer Collections bleiben unberührt. |

## Hohe Befunde

Keine.

## Mittlere Befunde

Keine.

## Niedrige Befunde

Keine.

## Geprüft und ohne Befund

- **Audit-Stichprobe persistierte Schlüssel:** `MonthKey` (`RepositoryStatisticsCalculator.cs:161`, `"yyyy-MM"`) und `DateKey` (`RepositoryStatisticsCalculator.cs:182`, `"yyyy-MM-dd"`) sind beide mit `CultureInfo.InvariantCulture` formatiert. `FormatMonth` im `RepositoryStatisticsPageComposer` (Zeile 559) arbeitet per reiner, kulturunabhängiger Stringmanipulation auf dem invarianten Schlüssel (`MM/yyyy` für die Anzeige) — kein Kulturparse nötig, kein Befund.
- **Audit-Stichprobe SVG:** Sämtliche SVG-Koordinaten und -Werte sind invariant: `SvgChartBuilder.F` (Zeile 34, `"0.##"` mit InvariantCulture), `SvgChartBuilder.cs:79` sowie alle Beschriftungszahlen in `AgeDistributionChartRenderer.cs:33-36,54` und `IssueActivityChartRenderer.cs:28-30,93`. Dezimalpunkt-Protokollbruch im SVG-Pfad ist damit ausgeschlossen.
- **Audit-Stichprobe Parsing:** `DateTimeOffset.TryParse` der GitHub-ISO-Zeitstempel (`GitHubRepositoryStatisticsApiClient.cs:203,255-256,263`) verwendet implizit die aktuelle Kultur, ist aber für das von GitHub ausschließlich gelieferte ISO-8601-Format empirisch nachweislich kulturunabhängig korrekt (unter ar-SA/UmAlQura wird `2026-01-01T00:00:00Z` als gregorianisches Jahr 2026 gelesen — auf .NET 8+ verifiziert). `int.TryParse`/`long.TryParse` der Rate-Limit-Header (`:407,420`) und der persistierten numerischen Repository-Id (`RepositoryCatalogService.cs:186`) betreffen reine ASCII-Ziffernfolgen ohne Trennzeichen (NumberStyles.Integer), die von GitHub bzw. der eigenen Persistenz stets in ASCII vorliegen — kein Kulturrisiko. Der HTTP-Date-Fallback des Retry-After-Headers (`:411-412`) ist explizit invariant mit `AssumeUniversal`.
- **Endanwender-Anzeige bewusst lokal:** `FormatLocal` (`RepositoryStatisticsPageComposer.cs:586`, `"dd.MM.yyyy HH:mm:ss"` ohne InvariantCulture), die Uhrzeit in `RepositoryStatisticsViewModelFactory.cs:182` und die Zeitzone/Dauer-/Delta-Texte sind reine HTML-Anzeige für den Endanwender und dürfen gemäß Feature-Vorgabe lokal formatiert sein. Ganzzahlige String-Konkatenationen (z. B. `Math.Abs(value)` im Trend-Delta) sind für nicht-negative Ganzzahlen ohne Tausendertrennzeichen kulturunabhängig und ohnehin anzeigeseitig.
- **Kompilierbarkeit der Änderung:** `dotnet build` des Server-Testprojekts endet mit 0 Fehlern; die einzige Produktivänderung (eine Formatierungszeile plus `using`) erzeugt keine neuen Warnungen oder semantischen Brüche. URI-Encoding der Query ist korrekt und testabgesichert; kein Null-/Zeitzonenproblem (`UtcDateTime` ist für jeden Offset definiert); kein Culture-Verhalten mehr im Protokollpfad.
- **Delta-Finalkontrolle der Kerninvarianten:** Die Änderung beschränkt sich auf `BuildIssueQuery` und Tests; die in `review-code.4.md` bis `review-code.6.md` bestätigten Invarianten sind davon unberührt und wurden stichprobenartig bestätigt: PR-Ausschluss vor jeder Persistenz (`ParseIssueItem`/`pull_request`-Erkennung unverändert, `:268-269`), Fehler-/Rate-Limit-Klassifikation inklusive `X-RateLimit-Remaining`-/`Retry-After`-Semantik und 5-Sekunden-Sicherheitsabstand unverändert (`:328-437`), Tokenhygiene intakt (Authorization nur pro Request bei vorhandenem Token, keine Tokens oder Response-Bodies in Ausnahmen, `:293-296`), 404/410-Fallback-Pfade mit `Uri.EscapeDataString` der Namensbestandteile unverändert (`:107-123`), Timeout-/Netzwerk-Mapping unverändert (`:303-315`). Keine der bestätigten Invarianten wird durch die Formatierungskorrektur berührt.
- **Testqualität des neuen Tests:** Der Test fährt die komplette Client-Pipeline über den Mock-Handler (kein bloßer Test der privaten Formatierungsmethode), setzt ein reales nicht-gregorianisches Kulturszenario, enthält eine wirksame Kontrollprobe und stellt die Kultur im `finally` wieder her — er entspricht dem Qualitätsmaßstab der bereits akzeptierten ar-SA-Tests im Calculator.

## Verbleibende bewusst akzeptierte Restrisiken

- **Theoretisches TOCTOU-Restfenster der Identitätsbestätigung** zwischen Bestätigungs-GET und Upsert/Lösch-Commit (aus review-code.5/6 übernommen, prinzipbedingt nicht schließbar, numerisch bestätigt und damit auf ein vernachlässigbares Maß reduziert).
- **Überkonservativer Verzicht nach reiner Umbenennung** ohne Namenswiedervergabe: nicht-destruktiv und selbstheilend über den nächsten id-basierten Scan (aus review-code.6 übernommen).
- **Verdoppelter Requestaufwand der Löschprüfungsstage** durch die numerische Bestätigung je verifizierter Nummer; durch Verifikationsbudget und Rate-Limit-Ventil begrenzt, kein Korrektheitsrisiko (aus review-code.6 übernommen).
- **Request-Latenz während einer GitHub-Vollstörung** im synchronen Auflösungspfad des Root-Endpunkts (unverändert aus review-code.5/6 übernommen).
- **Kulturverhalten des ISO-Parsings** beruht auf dem nachgewiesenen kulturunabhängigen ISO-8601-Parseverhalten moderner .NET-Laufzeiten; eine explizite InvariantCulture-Übergabe wäre rein defensiv und ist kein Befund, da das Verhalten empirisch bestätigt korrekt ist.

**Anzahl der Befunde: 0**
