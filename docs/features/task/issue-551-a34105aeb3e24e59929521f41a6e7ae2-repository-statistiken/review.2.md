# Plan-Review (Iteration 2): Repositorybezogene Issue-Statistiken im StatusServer

## Status: Offene Aufgaben vorhanden

Die zweite Prüfung des uncommitted Arbeitsbaums zeigt: Alle elf offenen Punkte der ersten
Iteration (`review.1.md`) sind im Produktivcode bzw. in den Teststrukturen adressiert, und die
zuvor vollständig fehlende reale Abnahmeinfrastruktur ist jetzt im Repo vorhanden. Der Build
des Testprojekts (`dotnet build server/Softwareschmiede.StatusServer.Tests` ) wurde im Verlauf
dieses Reviews erfolgreich ausgeführt (0 Fehler, nur bekannte NU1902/NU1903-Paketwarnungen).

Verbleibend sind **2 offene Aufgaben**: eine Lücke in der verbindlichen Credential-Testmatrix
(der komplette Installationspfad ist ungetestet) und ein Eignungsmangel des Screenshot-Wrappers,
der den im Plan dokumentierten Aufruf nicht ausführen kann. Die erneute Live-Ausführung der
Abnahme gehört gemäß Lifecycle zum späteren Testschritt und war nicht Gegenstand dieses Reviews.

## Kontrolle der elf Punkte aus Iteration 1

1. **Katalogauffrischung vor der 404-Entscheidung — behoben.** `RepositoryStatisticsEndpoints.cs:51`
   ruft `catalogService.EnsureConfiguredAndSystemSourcesAsync` vor dem ViewModel-Aufbau; die Methode
   (`RepositoryCatalogService.cs:92`) löst die Konfiguration über den gecachten Identity-Resolver auf
   und ergänzt indizierte Installations-/SCM-Bestände ohne GitHub-Vollscan.
2. **Frische am fachlichen Datenstand — behoben.** `RepositoryStatisticsSyncRequestService.cs:131-141`
   nutzt `snapshot.DataThroughUtc ?? state.WatermarkUtc` als Frischebasis; der GET-Handler ruft mit
   Grund `"page-view"` (`RepositoryStatisticsEndpoints.cs:71`); die Stale-Anzeige in
   `RepositoryStatisticsViewModelFactory.cs:67` basiert auf `DataThroughUtc` und dem Frischeintervall.
   Regressionstests: `RequestAsync_SpaetAbgeschlossenerScanMitAltemDatenstandIstNichtFrisch`,
   `RequestAsync_FrischerDatenstandVerhindertErneutenScan`.
3. **Meta-Refresh — behoben.** `PageShell.cs:381-383` emittiert `<meta http-equiv="refresh">`;
   `RepositoryStatisticsViewModelFactory.cs:118-131` setzt wiederholenden Refresh bei
   Queued/Running/fälligem WaitingForRetry und einen einmaligen Refresh zum `NextRetryUtc`;
   Succeeded/Failed ohne Auto-Refresh. Regressionstests: `Seite_AktiverScanRendertMetaRefresh`,
   `Seite_AbgeschlossenerScanRendertKeinMetaRefresh`.
4. **Zentrale PRG-Schlüssel — behoben.** `StatusMessages.cs:71-103` definiert
   `statistics-refresh-queued/-already-active/-not-before` zentral inklusive Auflösung; die
   Endpunkte verwenden die Konstanten.
5. **Sichtbare fachliche Anforderungen — behoben.** Trend mit Farbe (CSS-Klassen
   `trend-growing/-shrinking/-stable` mit Farbwerten, `RepositoryStatisticsPageComposer.cs:449-454`),
   Richtungssymbol, Delta und angezeigter Schwelle; Zeitzone mit aktuellem UTC-Offset
   (`DescribeLocalTimeZone`); erklärende Leerzustände bei fehlenden Bearbeitungszeiten
   („noch keine geschlossene Issues" / „keine berechenbaren Zeitwerte") und eigenständiger
   erfolgreicher Leerzustand für issue-lose Repositories.
6. **Kontextlinks mit eindeutigen Identitäten — behoben.** `StatusPageComposer.ResolveTaskRepositoryEntry`
   wertet `IssueUrl`, PR-`RepositoryId` (`owner/repo`) und PR-URL aus, bevor der exakte Vollname
   geprüft wird; bare lokale Namen bleiben Text.
7. **Lokale Zeit- und Trendberechnung — behoben.** Monatsgrenzen werden je Monat über
   `localTimeZone.GetUtcOffset(clock)` bestimmt (`RepositoryStatisticsCalculator.cs:104-110`),
   der 30-Tage-Vergleich rechnet über den lokalen Uhrzeitwert mit damals gültigem Offset
   (`:194-198`), und `firstScanUtc` ist als Historienstart leerer Repositories verdrahtet
   (Calculator-Parameter; Übergabe in `RepositoryStatisticsSyncRunner.cs:625`).
8. **Calculator-Testmatrix — behoben.** `RepositoryStatisticsCalculatorBoundaryTests.cs` enthält die
   Schwellen-Grenzmatrix als Theory, exakte 7-/30-Tage-Grenzen, Sommer-/Winterzeit-Monatsgrenzen
   (inkl. Märzumstellung) und das leere Repository mit erstem Scan als Historienstart.
9. **Sync-/Queue-/Resolver-Tests — weitgehend behoben.** `GitHubRepositoryIdentityResolverTests.cs`
   (7 Tests inkl. Positiv-/Negativcache, Kandidatenlogik, Tokenfreiheit), `RepositoryStatisticsSyncRunnerTests.cs`
   (22 Tests inkl. Date-Header vs. Serveruhr, Termination bei wachsender API, Rohzählung mit PR-Vollseite,
   Löschverifikationsmatrix 200/404/410/PR/403/429/Metadatenprüfung, deterministischem Backoff mit
   Wiederanlauf, Catch-up-Verkettung und Mindestabstand, Zähler-Reset, persistenter Queue ohne Wake-up),
   `RepositoryStatisticsSyncQueueTests.cs` (voller Channel, doppelte Wake-ups).
   **Ausnahme: die Installations-Credential-Matrix — siehe offene Aufgabe 1.**
10. **Endpunkt-/WebApplicationFactory-Härtung — behoben.** `RepositoryStatisticsTestWebApplicationFactory.cs`
    (343 Zeilen, aufzeichnender Fake-`github-statistics`-Handler, verkürztes Worker-Polling,
    `DatabasePathOverride` für Restarttests) und `E2E/RepositoryStatisticsFlowTests.cs` decken ab:
    Happy Path mit Polling + DataThrough-Frische (frisch: kein Request; veraltet: genau ein Incremental),
    parallele GET/POST mit genau einem Scan, konsolidierter Linktest über alle sechs Erkennungsquellen
    mit Überwacher-Zugriff und PathBase (Links und Formular-Actions), Rate-Limit-Retry vor/nach Reset
    mit sichtbarem altem Datenstand, leeres Repository, Restart-Fortsetzung über zwei Factory-Instanzen
    auf derselben SQLite-Datei.
11. **Reale Serverabnahme-Infrastruktur — vorhanden, mit einem Eignungsmangel.** `scripts/acceptance/`
    enthält `github_mock.py` (218 Zeilen: deterministische 130 Rohdatensätze mit 3 PRs auf einer vollen
    ersten Rohseite, `Date`-Header via `send_response`, Einzelissue-Verifikation, steuerbarer
    403-Rate-Limit-Fall mit `X-RateLimit-Remaining`/`Retry-After` über `/__control/rate-limit`,
    JSONL-Requestaufzeichnung inklusive Authorization-Nichtvorhandensein), `verify_live_flow.py`
    (261 Zeilen: echte Registrierung/Login/Linkextraktion/Polling/PR-Ausschluss/Refresh mit
    Antiforgery/Rate-Limit-Request-Auswertung mit Genau-ein-Versuch-Nachweis/Theme-Formularweg/
    `auth-cookie.json`-Übergabe; die Formularfeldnamen `username`/`password`/`confirmPassword` passen
    zu `AuthPagesComposer`), `capture_live_screenshots.py` (176 Zeilen: CDP über selbst implementierten
    Stdlib-WebSocket-Client, Cookie-Setzung, Light/Desktop 1366×1200, Light/Tablet 900×1200, Dark über
    echten Profil-Formularweg und Rückstellung auf Light) sowie den PowerShell-Einstiegspunkt
    `capture_live_screenshots.ps1`. **Zum Wrapper siehe offene Aufgabe 2.**

Zusätzlich festgestellt: Der in der ersten Abnahme dokumentierte SVG-Layoutdefekt (abgeschnittene
Beschriftung „laufender Monat (unvollst…") ist im Code behoben — der Text wird im rechtesten Slot
rechtsbündig an der inneren Kante verankert (`IssueActivityChartRenderer.cs:72-83`).

## Offene Aufgaben

- [ ] **1. Credential-Testmatrix: Der Installationspfad ist vollständig ungetestet (Plan §6.2, Credential-Tests).**
  Kein einziger Test seedet eine GitHub-App-Installation oder prüft `GitHubRepositoryStatisticsCredentialKind.Installation`
  (Trefferquote 0 über alle Testdateien). Konkret fehlen die planverbindlichen Nachweise:
  - *„Installation → PAT → anonym wird in der richtigen Reihenfolge für Metadaten per ID verwendet"* —
    `GitHubStatisticsAccessServiceTests.cs` kennt nur PAT/anonym; kein Test mit aktiver Installation.
  - *„bei kurz vor Ablauf stehendem Installationstoken wird derselbe Installation-Token erneuert, nicht
    auf PAT/anonym gewechselt"* — `TokenCache_HaeltTokensBisKurzVorAblauf` prüft nur Cache-Semantik
    isoliert; das service-seitige Erneuern-derselben-Installation (Token-Cache-`TryGet`/`Store`-Pfad in
    `GitHubStatisticsAccessService.cs:166-172` bzw. `InvalidateInstallationToken`) ist ohne Test.
  - *„FullName-Auflösung nutzt zuerst `FindMappingsByFullNameAsync`"* — die Methode wird in
    `GitHubRepositoryIdentityResolver.cs:76` produktiv genutzt, aber kein Resolver-Test seedet
    Installations-Mappings; alle Resolver-Tests laufen ausschließlich über PAT/anonym.
  - *„positiver Cache … erkennt eine simulierte Namenswiedervergabe mit neuer numerischer ID"* —
    `Resolve_PositivcacheVermeidetZweitenApiRequest` prüft nur die erneute Auflösung nach 15 Minuten,
    nicht den Fall einer neuen numerischen ID hinter demselben `owner/repo`.
  Bezug: `server/Softwareschmiede.StatusServer.Tests/Statistics/GitHubStatisticsAccessServiceTests.cs`,
  `GitHubRepositoryIdentityResolverTests.cs`; Produktivcode `GitHubStatisticsAccessService.cs`,
  `GitHubRepositoryIdentityResolver.cs`.

- [ ] **2. `capture_live_screenshots.ps1` kann den im Plan dokumentierten Aufruf nicht ausführen (Plan §7.4).**
  Der Plan schreibt den Aufruf `powershell -File scripts\acceptance\capture_live_screenshots.ps1
  -BaseUrl … -CookieFile … -OutDir … -ChromeDebuggingPort 9222` verbindlich vor. Der Wrapper
  (`scripts/acceptance/capture_live_screenshots.ps1`) reicht alle Argumente jedoch unverändert an
  `capture_live_screenshots.py` weiter, dessen `argparse` ausschließlich `--base-url`, `--cookie-file`,
  `--out-dir` und `--debug-port` akzeptiert — Abweichungen sowohl in der Schreibweise (`-` statt `--`,
  CamelCase) als auch im Parameternamen (`-ChromeDebuggingPort` vs. `--debug-port`). Der plandokumentierte
  Aufruf scheitert daher mit „unrecognized arguments", und die reproduzierbare Abnahme ist nur mit
  undokumentierten Python-Schaltern möglich. Zu beheben z. B. durch deklarierte PowerShell-Parameter mit
  Übersetzung auf die Python-Schalter (oder Angleichung der argparse-Namen). Die grundsätzliche
  Abweichung „CDP-Implementierung in Python statt PowerShell/`System.Net.WebSockets`" ist in beiden
  Dateien nachvollziehbar begründet (PowerShell 5.1 kann die Assembly nicht zuverlässig laden), erfüllt
  die Plan-Nebenbedingung „keine externe Paketinstallation" weiterhin und wird hier als akzeptierte,
  dokumentierte Abweichung gewertet — nicht jedoch die defekte Aufrufkompatibilität.

## Feststellungen ohne offenen Handlungsbedarf im Implementierungsschritt

- `github_mock.py` beantwortet `issues?state=open` mit den gefilterten offenen Issues statt mit der im
  Plan genannten leeren Antwort. Das ist funktional harmlos (bereichert die Statusseite sogar) und für
  die Abnahme-Nachweise irrelevant; als geringfügige Abweichung zur Kenntnis genommen.
- Die vorhandene `test-results.md` beschreibt noch den Zwischenstand der ersten Abnahme (inkl. der damals
  fehlenden `scripts/acceptance/`-Skripte und des inzwischen behobenen SVG-Defekts). Sie ist damit inhaltlich
  überholt, wird aber im späteren Testschritt durch die erneute Live-Ausführung ersetzt; hier keine
  Implementierungslücke.
- Die tatsächliche erneute Ausführung der Kestrel-/Mock-Abnahme, der Unit-/E2E-Tests und die Sichtung der
  Live-Screenshots gehören zum separaten Testschritt und wurden in diesem statischen Review nicht erneut
  durchgeführt. Build der Server-Testprojekte: erfolgreich (0 Fehler).

## Ergebnis der Akzeptanzkriterien-Prüfung

Gegenüber Iteration 1 sind die Kriterien 8–11, 13–15 und 17–20 nun im Code und in der Testinfrastruktur
adressiert: Trend mit Farbe+Text+Schwelle, Datenstand-/Stale-/Fehleranzeige am fachlichen Datenstand,
DataThrough-basierte Stundenfrische, serialisierte Parallelaktualisierung, Rate-Limit-Backoff ohne
Datenverlust mit verständlicher UI, verständliche Leerzustände, Meta-Refresh-Fortschritt mit
persistierten Fortschrittszählern inklusive PR-Skip-Zähler und automatischer Fortsetzung. Die
Kriterien 5 und 20 (nachweislicher PR-Ausschluss und Testabsicherung der Berechnungen) sind erfüllt,
jedoch mit der unter offener Aufgabe 1 genannten Einschränkung der Credential-Testmatrix — der
Installations-Credential-Pfad als Teil der vorgeschriebenen Zugriffsschicht ist der einzige
plane Verbindlichkeit unterliegende Bereich ohne jeden automatisierten Test.
