# Plan-Review (Iteration 3): Repositorybezogene Issue-Statistiken im StatusServer

## Status: Vollständig umgesetzt

Die dritte, unabhängige Prüfung des uncommitted Arbeitsbaums gegen `plan.md`, `inventory.md` und
die Akzeptanzkriterien der `requirement.md` zeigt: Die beiden in Iteration 2 (`review.2.md`) offenen
Aufgaben sind vollständig behoben, und die zahlreichen Iteration-3-Änderungen (Behebung der
Code-Review-Befunde M1/N1–N5 aus `review-code.2.md` sowie der Usability-Befunde aus
`review-usability.2.md`, neuer Credential-Testharness) haben keine Plananforderung gebrochen.
Der Build des Testprojekts (`dotnet build server/Softwareschmiede.StatusServer.Tests`) wurde im
Verlauf dieses Reviews ausgeführt: 0 Fehler, nur die bekannten NU1902-Paketwarnungen. Die erneute
Live-Ausführung der Abnahme gehört gemäß Lifecycle zum späteren Testschritt und war nicht
Gegenstand dieses statischen Reviews.

## Kontrolle der zwei offenen Punkte aus Iteration 2

### 1. Installations-Credential-Testmatrix — behoben

Der zuvor vollständig ungetestete Installationspfad ist jetzt durch drei neue Testdateien und eine
gemeinsame, echte Testinfrastruktur abgedeckt (keine Schein-Mocks: `StatisticsCredentialTestHarness.cs`
seedet vollständige GitHub-App-Anbindungen mit frischem RSA-Schlüssel über `ProtectedSecretStorage`,
reale `GitHubAppConnectionService`/`GitHubAppAuthService`/`GitHubAppInstallationStore`-Kette):

- `GitHubStatisticsAccessServiceInstallationTests.cs` (3 Tests):
  - `Reihenfolge_InstallationPatAnonymWirdExaktEingehalten` — beweist per aufgezeichneter
    Authorization-Sequenz die exakte Kandidatenreihenfolge Installation → PAT → anonym inklusive
    Metadaten-vor-Probe je Kandidat (Plan §2.4, Credential-Matrix Zeile 2);
  - `MehrereInstallationen_WerdenNachConnectionUndInstallationSortiert` — sortierte Reihenfolge
    `(ConnectionId, InstallationId)` über mehrere Anbindungen hinweg;
  - `Installationstoken_WirdKurzVorAblaufFuerDieselbeInstallationErneuert` — service-seitiger
    `GetTokenAsync`-Pfad: Cache bis `expires_at − 5min`, danach Erneuerung derselben
    Connection/Installation, nachweislich ohne PAT-/anonym-Wechsel (genau der in Iteration 2
    beanstandete Nachweis).
- `RepositoryStatisticsInstallationSyncTests.cs` (3 Tests) auf Scan-Ebene:
  - `Scan_Ein401ErneuertTokenDerselbenInstallationOhneDowngrade` — ein als abgelaufen
    klassifizierter 401 mitten im Scan invalidiert nur das Installationstoken; der Retry läuft
    mit neuem Token derselben Installation, niemals mit PAT oder anonym (Plan §2.4 Token-Lebenszyklus);
  - `Scan_FehlerUndHtmlEnthaltenKeineTokensOderResponseBodies` — Tokenfreiheit des persistierten
    Fehlertexts und des gerenderten HTML;
  - `Scan_FehlgeschlageneTokenErneuerungWirdKontrolliertAlsAuthenticationPersistiert` — fehlgeschlagene
    Erneuerung wird terminal als `authentication:` persistiert statt die Stage-Maschine zu verlassen.
- `GitHubRepositoryIdentityResolverInstallationTests.cs` (2 Tests):
  - `Resolve_FullNameMappingHatVorrangVorPatUndAnonym` — `FindMappingsByFullNameAsync` wird vor
    PAT/anonym verwendet (genau der bisher fehlende Resolver-Nachweis);
  - `Resolve_NamenswiedervergabeLiefertNachCacheablaufNeueNumerischeId` — der Positivcache endet
    nach 15 Minuten und erkennt eine simulierte Namenswiedervergabe mit neuer numerischer ID; beide
    Identitäten bleiben getrennte stabile Katalogeinträge.

Damit sind alle vier in Iteration 2 konkret genannten Lücken geschlossen.

### 2. PowerShell-Wrapper-Aufrufkompatibilität — behoben

`scripts/acceptance/capture_live_screenshots.ps1` deklariert jetzt echte PowerShell-Parameter
(`-BaseUrl`, `-CookieFile`, `-OutDir`, `-ChromeDebuggingPort`, `-StatPath`, `-PrintArgs`) und
übersetzt sie korrekt auf die argparse-Schalter (`--base-url`, `--cookie-file`, `--out-dir`,
`--debug-port`, `--stat-path`, `--print-args`). Der im Plan §7.4 verbindlich dokumentierte Aufruf
`powershell -File … -BaseUrl … -CookieFile … -OutDir … -ChromeDebuggingPort 9222` ist damit
ausführbar; die Python-Seite akzeptiert alle übersetzten Schalter (verifiziert an
`capture_live_screenshots.py:129-137`). Die bereits in Iteration 2 als begründet akzeptierte
Abweichung (CDP-Implementierung in Python statt `System.Net.WebSockets`) bleibt unverändert
dokumentiert und weiterhin tragfähig.

## Prüfung der Iteration-3-Änderungen gegen den Plan

Stichprobenartig vollständig geprüft: Runner, Store, Request-Service, Endpunkte, ViewModelFactory,
Composer, SVG-Renderer, Resolver, Katalogdienst, beide Hintergrunddienste, API-Client,
Access-Service, Program.cs, appsettings/README, Migration, Migrationstest, E2E-/Endpunkt-/
Regressionstests, Acceptance-Skripte.

**Keine Plananforderung gebrochen.** Im Einzelnen die sicherheitsrelevanten Invarianten:

- Authoritative SQLite-Queue mit atomarem bedingtem Lease-UPDATE (`TryAcquireLeaseAsync`,
  `TryEnqueueScanAsync`, `TryInsertQueuedStateAsync` mit ChangeTracker-Detach); der Channel ist
  bounded (1024, `DropWrite`) reiner Wake-up-Hinweis; Worker-Polling mit deterministischer
  Kandidatenwahl (`QueuedAtUtc`, dann `RepositoryId`) und Verwaistungs-Recovery — Plan §2.5.1/§2.5.2.
- Die Lease-Owner-Verifikation an den kritischen Zustandswechseln (N2-Fix: `WriteFailureAsync`,
  `TryRequeueOnShutdownAsync`, `PersistYieldAsync`, `ReplaceAggregatesAndCompleteScanAsync` mit
  `AsNoTracking`-Gegenlesung) verstärkt die plan geforderte sichere Serialisierung (AK 14),
  statt sie zu schwächen; `TryAcquireLeaseAsync` setzt `NextRetryUtc` erst beim tatsächlichen
  Wiederanlauf zurück — der Widerspruch „läuft"/„gesperrt" ist behoben, ohne die Sperrlogik
  vor `NextRetryUtc` zu verletzen (Request-Service prüft weiterhin zuerst den Retry-Zeitpunkt).
- Mengenorientierte Seitenverarbeitung (`UpsertIssueBatchAsync`) hält die Plan-Invarianten ein:
  Upserts additiv, `opened`-/`closed`-Rekonstruktion idempotent inklusive Wiedereröffnungs-Bereinigung,
  echte Events (`IsReconstructed=false`) unangetastet, Unique-Dedup über den Schlüssel
  `(IssueNumber, EventType, OccurredUtc)` — Plan §2.5.4.
- Festes Scanfenster weiterhin unverändert: `ScanThroughUtc` aus dem GitHub-`Date`-Header minus 10 s,
  Fallback Serverzeit minus `ClockSkewSafetySeconds`, sekundengenau normalisiert, niemals ersetzt;
  Termination am ersten Rohdatensatz oberhalb der Obergrenze bzw. unvollständiger Rohseite;
  Monotonieverletzung → nichtdestruktiver `invalid-response`-Abbruch — Plan §2.5.3.
- Verifizierter Bestandsabgleich unverändert sicher: Metadaten-Gegenprobe vor der ersten
  Einzelprüfung, Löschung ausschließlich bei direktem 404/410, PR-Antwort/200 konservativ
  erhalten, Budget begrenzt, niemals bei Incremental — Plan §2.5.6.
- Credential-Matrix und Token-Lebenszyklus im Produktivcode unverändert plankonform
  (`GitHubStatisticsAccessService` Probe-Logik, `ExecuteWithTokenRefreshAsync` mit genau einer
  401-Erneuerung, `GitHubAppAuthenticationException` → kontrollierter tokenfreier
  authentication-Fehler ohne Downgrade); kein statisches Authorization-Default am
  `github-statistics`-Client (Program.cs:140-155), E2E-Nachweis der Header-Losigkeit des
  anonymen Laufs über die echte DI-Registrierung (`RepositoryStatisticsFlowTests.cs:155`).
- Frische weiterhin am fachlichen Datenstand (`DataThroughUtc ?? WatermarkUtc`,
  `RepositoryStatisticsSyncRequestService.cs:112-125`); manueller Refresh erzwingt keinen
  Full-Scan; Catch-up-Kette mit den zwei Schutzventilen `activityObserved` und
  `CatchUpMinIntervalMinutes` (als zusätzliche Option dokumentiert in appsettings/README —
  plausibles Additum, keine Verschlechterung der On-Demand-Kostensemantik).
- Endpoint-Härtung (M1-Fix) plangemäß: Die Katalogauffrischung vor der 404-Entscheidung ist
  best-effort gekapselt (`RepositoryStatisticsEndpoints.cs:56-66`) und bleibt inhaltlich die
  vorgeschriebene gezielte `EnsureConfiguredAndSystemSourcesAsync`-Auffrischung ohne Vollscan;
  der Resolver eskaliert keine API-Fehler mehr in Seitenaufrufe, sondern erzeugt kurzzeitig
  gecachte negative Ergebnisse — vereinbar mit der Best-effort-Katalogsemantik des Plans.
- Darstellung: Meta-Refresh kanonisch ohne veraltete PRG-Query, Meldungs-Suppression nach
  Zustandswechsel, Severity-Klassen, deaktivierte Refresh-Schaltfläche mit Begründung,
  Zeitzone auch vor dem ersten Snapshot, Glossar, verständliche Stage-/Fehlertexte,
  Daten-Tabellen als Textalternative, `aria-labelledby`+`aria-describedby` verknüpft,
  kontrastgesteigerte Light-Theme-Farben — alles additive Verbesserungen innerhalb der
  Planvorgaben (kein JavaScript auf der Produktseite, inline SVG, Farbe nie alleiniges Merkmal).
- Testmatrix insgesamt: 165+ Testmethoden in 17 Dateien, darunter alle planverbindlichen Blöcke
  aus §6.1–§6.4 (Calculator 18+8, Store 12, Katalog 6, Resolver 7+2, ApiClient 12, AccessService
  6+3, Runner 24, Queue 2, Regression 24, Composer 8, Endpunkt 8, E2E 6 konsolidierte Flüsse,
  Migrationstest mit Bestandsdaten von `20261205150426_ScmWorkOrderEventVersionKeys` auf latest).
- Acceptance-Infrastruktur unverändert vollständig und jetzt aufrufkompatibel
  (`github_mock.py` 218 Zeilen, `verify_live_flow.py` 261, `capture_live_screenshots.py` 181,
  `.ps1`-Wrapper 50); der Dark-Theme-Nachweis nutzt weiterhin den echten Profil-Formularweg.

## Dokumentierte, als akzeptiert bewertete Abweichungen (kein Handlungsbedarf)

1. **Reanchor bei Budgeterschöpfung mitten in der Sondierung** (`RepositoryStatisticsSyncRunner.cs:396-402`):
   Ohne bereits gefundenen Kandidaten wird die zuletzt committed Position (`NextPage`) statt
   Seite 1 fortgesetzt und der Anker damit für diesen Scan verworfen. Plan §2.5.5 spezifiziert
   die Neuverankerung verbindlich, kennt aber den Fall der Budgeterschöpfung mitten in der
   binären Suche nicht (die dortigen Fallback-Regeln betreffen Ordnungsverletzung, Sondierungsfehler
   und leeren Kandidaten nach abgeschlossener Suche). Die gewählte Umsetzung ist nichtdestruktiv,
   vermeidet den in `review-code.2.md` (N5) beanstandeten Vollneuscan-Verstärker, und ausgelassene
   Zeilen fallen in den ohnehin akzeptierten Eventually-consistent-Bereich (Plan §9), der durch
   spätere Full-Reconciliationen korrigiert wird. Die Entscheidung ist testbelegt
   (`Reanchor_BudgetAusfallBehaeltLetzteCommittedSeiteStattSeiteEins`) und im Code dokumentiert.
2. **Fortschrittskarte ohne „Seitenzahl"** (`RepositoryStatisticsPageComposer.cs:182-204`):
   Plan §2.8 zählt die Seitenzahl als Inhalt der Fortschrittskarte; die Usability-Iteration hat sie
   zugunsten der fachlich verständlichen Zähler (verarbeitete Issues, nicht mitgezählte PRs,
   Löschprüfung) entfernt. Das Requirement (AK 13: „persistierter Fortschritt mit erkennbarem
   Status") bleibt voll erfüllt; `ProcessedPages` ist weiterhin persistiert und im ViewModel
   vorhanden. Bewertet als bewusste, nutzenbegründete Abweichung derselben Klasse wie die bereits
   in Iteration 2 akzeptierte CDP-Implementierungsabweichung.
3. **`AttemptCount` aus dem Sync-State-Schema entfernt**: Plan §2.2 listet das Feld, ohne ihm je
   eine Semantik zuzuweisen; die Retry-/Endstatuslogik fährt vollständig über
   `NoProgressFailureCount`. Die Entfernung vor der ersten Auslieferung der Migration folgt
   ausdrücklich der Fixempfehlung aus `review-code.2.md` (N4) und verkleinert die Schemafläche;
   Migration und ModelSnapshot sind konsistent.
4. **Resolver behandelt alle API-Fehlerkategorien als Kandidaten-Miss** (`GitHubRepositoryIdentityResolver.cs:107-115`):
   Die Katalogauflösung ist bewusst best-effort; negative Ergebnisse werden 15 Minuten gecacht.
   Kein Konflikt mit Plan §2.3, der Fehlerverhalten der Auflösung nicht weiter festlegt.

## Feststellungen ohne offenen Handlungsbedarf

- `test-results.md` beschreibt weiterhin den Abnahmezwischenstand aus Iteration 1 und wird
  planmäßig im späteren Testschritt durch die erneute Live-Ausführung ersetzt — keine
  Implementierungslücke.
- Die erneute Live-Ausführung der Kestrel-/Mock-Abnahme, der vollständige Testlauf und die
  Sichtung der Live-Screenshots gehören zum separaten Testschritt und wurden in diesem
  statischen Review nicht durchgeführt.
- Build-Verifikation im Review: `dotnet build server/Softwareschmiede.StatusServer.Tests` —
  erfolgreich, 0 Fehler (inkrementell aktuell, d. h. der vorliegende Quellstand ist kompilierbar).

## Ergebnis der Akzeptanzkriterien-Prüfung

Alle 20 Akzeptanzkriterien sind im Produktivcode adressiert und durch automatisierte Tests
abgesichert; die zuvor einzige verbliebene plane Verbindlichkeit ohne Test (Installationspfad der
Credential-Matrix) ist jetzt ebenfalls testbelegt. Die statische Vollständigkeit und Eignung der
Implementierung, der Tests und der Abnahmeinfrastruktur ist gegeben; die verbleibende Bewährung
ist die erneute Live-Ausführung im Testschritt.
