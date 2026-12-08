# Tasks: StatusServer – optionale automatische Repository-Erkennung (Issue #495)

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Konfiguration | `GitHubOptions.AutoDiscover` mit Default `false` ergänzen | Offen | — |
| 2 | Konfiguration | `GitHubOptions.AutoDiscoverAffiliation` mit Default `owner` ergänzen | Offen | — |
| 3 | Konfiguration | `GitHubOptions.AutoDiscoverVisibility` mit Default `public` ergänzen | Offen | — |
| 4 | Konfiguration | `GitHubOptions.AutoDiscoverSort` mit Default `full_name` ergänzen | Offen | — |
| 5 | Konfiguration | `GitHubOptions.AutoDiscoverSortDirection` als optionale `asc`/`desc`-Einstellung ergänzen | Offen | — |
| 6 | Konfiguration | `GitHubOptions.AutoDiscoverMaxRepositories` mit Default `0` ergänzen | Offen | — |
| 7 | Konfiguration | `GitHubOptions.AutoDiscoverIncludeArchived` mit Default `false` ergänzen | Offen | — |
| 8 | Konfiguration | `GitHubOptions.AutoDiscoverIncludeForks` mit Default `false` ergänzen | Offen | — |
| 9 | Konfiguration | `GitHubOptions.AutoDiscoverPublicOwner` als nullable Fallback-Option ergänzen | Offen | — |
| 10 | Konfiguration | Neue `GitHub`-Discovery-Defaults in `server/Softwareschmiede.StatusServer/appsettings.json` eintragen | Offen | — |
| 11 | Datenmodell | `GitHubRepositoryStatusOverview` als öffentliches Record-Modell anlegen | Offen | — |
| 12 | Datenmodell | `GitHubRepositoryDiscoveryStatus` als öffentliches Record-Modell anlegen | Offen | — |
| 13 | Datenmodell | Internes Response-Modell `GitHubDiscoveredRepositoryResponse` für Discovery-API-Zeilen anlegen | Offen | — |
| 14 | Datenmodell | Internen `DiscoveryMode`-Enum für `UserToken`/`PublicOwner` in `GitHubStatusService` anlegen | Offen | — |
| 15 | Datenmodell | Internen `GitHubDiscoveryResult`-Hilfsrecord in `GitHubStatusService` anlegen | Offen | — |
| 16 | Logik | `ValidateDiscoveryConfiguration` für Affiliation, Visibility, Sort, Direction, MaxRepositories und PublicOwner implementieren | Offen | — |
| 17 | Logik | Erkennung und spezifische Fehlerbehandlung nicht-benutzerbezogener Tokenpräfixe (`ghs_`, `ghr_`) implementieren | Offen | — |
| 18 | Logik | Discovery-Modusauswahl zwischen `user-token`, `public-owner` und Konfigurationsfehler implementieren | Offen | — |
| 19 | Logik | `BuildDiscoveryRelativeUrl` für `/user/repos` und `/users/{owner}/repos` implementieren | Offen | — |
| 20 | Logik | Vollständige Seitenpaginierung mit `per_page=100`, Abbruch bei `<100` Einträgen und durchgereichtem `CancellationToken` implementieren | Offen | — |
| 21 | Logik | Discovery-Pages an `GetCachedJsonAsync` mit TTL-/ETag-/Stale-Verhalten anschließen | Offen | — |
| 22 | Logik | Serverseitige Filter für `archived`, `fork` und `private` implementieren | Offen | — |
| 23 | Logik | Mapping von `full_name` auf `GitHubRepositoryOptions` inklusive Überspringen ungültiger Zeilen implementieren | Offen | — |
| 24 | Logik | Case-insensitive interne Deduplizierung und deterministische Discovery-Sortierung inklusive Tie-Breaker implementieren | Offen | — |
| 25 | Logik | `AutoDiscoverMaxRepositories`-Kappung und `IsTruncated`-Status implementieren | Offen | — |
| 26 | Logik | `MergeRepositories` mit expliziten Einträgen zuerst und Union-/Deduplizierungssemantik implementieren | Offen | — |
| 27 | Logik | `GetRepositoryStatusOverviewAsync` implementieren und bestehende Repository-Aggregation je effektivem Repository anschließen | Offen | — |
| 28 | Logik | `GetRepositoryStatusesAsync` als kompatible Wrapper-Methode auf die Overview-Methode erhalten | Offen | — |
| 29 | Logik | `DescribeDiscoveryError` mit modusspezifischen Fehlertexten für Token-, Rate-Limit- und Fallback-Fälle implementieren | Offen | — |
| 30 | Logik | Sicherstellen, dass bei `AutoDiscover=false` weder Discovery-HTTP-Aufrufe noch Deduplizierungs-/Reihenfolgenänderungen entstehen | Offen | — |
| 31 | UI/HTML | Optionalen `discovery`-Parameter in `StatusPageComposer.Render` ergänzen | Offen | — |
| 32 | UI/HTML | `RenderGitHubDiscovery` für Fehler, Stale-Nutzung, Kappung und leeres Ergebnis mit vorhandenen CSS-Mustern implementieren | Offen | — |
| 33 | Endpunkte | `GET /` auf `GetRepositoryStatusOverviewAsync` umstellen und Discovery an den Composer übergeben | Offen | — |
| 34 | Endpunkte | `GET /status.json` auf `GetRepositoryStatusOverviewAsync` umstellen | Offen | — |
| 35 | Endpunkte | Additives `gitHubDiscovery` nur bei aktiver Discovery serialisieren und bei deaktivierter Discovery die Legacy-JSON-Form beibehalten | Offen | — |
| 36 | Dokumentation | `server/README.md` um Discovery-Konfiguration, Defaults und Fehlerverhalten ergänzen | Offen | — |
| 37 | Dokumentation | `server/README.md` um getrennte Token-Scope-Hinweise für öffentliche und private Repository-Sichtbarkeit ergänzen | Offen | — |
| 38 | Dokumentation | `docs/help/status-webseite/installation.md` um alle Discovery-Konfigurationsschlüssel ergänzen | Offen | — |
| 39 | Dokumentation | `docs/help/status-webseite/installation.md` um Sichtbarkeitswarnung für private Repositories und Fallback-Beschreibung ergänzen | Offen | — |
| 40 | Testinfrastruktur | `CreateSut` in `GitHubStatusServiceTests` um konfigurierbare `GitHubOptions` erweitern | Offen | — |
| 41 | Testinfrastruktur | `FakeHandler` in `GitHubStatusServiceTests` um aufgezeichnete Requests/Header erweitern | Offen | — |
| 42 | Testinfrastruktur | Hilfsmethode `DiscoveryRepoJson` für Discovery-Testdaten erstellen | Offen | — |
| 43 | Testinfrastruktur | `GitHubDiscoveryTestWebApplicationFactory` für hermetische Endpunkt-Tests mit Fake-GitHub-Handler erstellen | Offen | — |
| 44 | Unit-Tests | Test für unverändertes Verhalten bei `AutoDiscover=false` hinzufügen | Offen | — |
| 45 | Unit-Tests | Tests für Paginierung und Query-Parameter der token-basierten Discovery hinzufügen | Offen | — |
| 46 | Unit-Tests | Tests für Standardfilter und Opt-in von Archived/Forks/private Sichtbarkeit hinzufügen | Offen | — |
| 47 | Unit-Tests | Tests für Merge-Reihenfolge und case-insensitive Deduplizierung hinzufügen | Offen | — |
| 48 | Unit-Tests | Tests für fehlendes Token, Fallback-Kombinationen und ungültige Discovery-Optionen hinzufügen | Offen | — |
| 49 | Unit-Tests | Tests für nicht-benutzerbezogene Tokens und discovery-spezifische 403/429-Fehlertexte hinzufügen | Offen | — |
| 50 | Unit-Tests | Tests für Stale-Nutzung, TTL-Verhalten, Teilpage-Fehler und Kappung hinzufügen | Offen | — |
| 51 | Unit-Tests | Test für Überspringen ungültiger `full_name`-Zeilen hinzufügen | Offen | — |
| 52 | Composer-Tests | Tests für Discovery-Fehlerkarte, Kappungshinweis, leeres Ergebnis und `discovery=null` hinzufügen | Offen | — |
| 53 | E2E/Endpunkttests | Endpunkttest für Legacy-JSON-Form bei deaktivierter Discovery hinzufügen | Offen | — |
| 54 | E2E/Endpunkttests | Endpunkttest für Token-Discovery-Happy-Path in HTML und `status.json` hinzufügen | Offen | — |
| 55 | E2E/Endpunkttests | Endpunkttest für sichtbaren Konfigurationsfehler bei fehlendem Token mit erhaltenem explizitem Repository hinzufügen | Offen | — |
| 56 | E2E/Endpunkttests | Endpunkttest für tokenlosen `AutoDiscoverPublicOwner`-Fallback hinzufügen | Offen | — |
| 57 | Verifikation | Vollständigen Debug-Build ohne `--no-build` ausführen | Offen | — |
| 58 | Verifikation | `Softwareschmiede.StatusServer.Tests` synchron im Vordergrund mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ausführen | Offen | — |
| 59 | Verifikation | Reguläre Suites `Softwareschmiede.Tests` und `Softwareschmiede.IntegrationTests` synchron im Vordergrund mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ausführen | Offen | — |
| 60 | Verifikation | `dotnet format Softwareschmiede.slnx --verify-no-changes` ausführen und Befund beheben | Offen | — |
| 61 | Unit-Tests | Positiven Test `GetRepositoryStatusOverviewAsync_VisibilityPrivate_IncludesOnlyPrivateRepositories` hinzufügen | Offen | — |
| 62 | Unit-Tests | Paginierungs-Grenzfalltest `GetRepositoryStatusOverviewAsync_TokenDiscovery_ContinuesPastExactlyFullPage` (volle 100er-Seite + leere und partielle Abschlussseite) hinzufügen | Offen | — |
| 63 | Unit-Tests | Parametrisierten Theory-Test `GetRepositoryStatusOverviewAsync_SortAndDirectionMatrix_AcceptsAllValidValues` für alle `sort`/`direction`-Werte hinzufügen | Offen | — |
| 64 | Unit-Tests | Tie-Breaker-Test `GetRepositoryStatusOverviewAsync_DiscoverySort_UsesFullNameTieBreaker` für deterministische Endreihenfolge hinzufügen | Offen | — |
| 65 | Unit-Tests | ETag-Test `GetRepositoryStatusOverviewAsync_DiscoveryRevalidation_SendsIfNoneMatchAndUses304Payload` hinzufügen | Offen | — |
| 66 | Unit-Tests | Test `GetRepositoryStatusOverviewAsync_InvalidPublicOwner_ReturnsConfigurationErrorWithoutHttp` für formal ungültigen `AutoDiscoverPublicOwner` hinzufügen | Offen | — |
| 67 | Unit-Tests | Test `GetRepositoryStatusOverviewAsync_MixedFreshAndStalePages_UsesOldestFetchedUtc` für zeitlich gemischte Pages hinzufügen | Offen | — |
| 68 | E2E/Endpunkttests | Endpunkttest `StatusEndpoints_VisibilityConfiguration_ControlsPrivateRepositoryVisibilityInHtmlAndJson` (Default `public` versus `private`) hinzufügen | Offen | — |
| 69 | E2E/Endpunkttests | Endpunkttest `StatusEndpoints_DiscoveryForbidden_ShowsUnderstandableErrorWithoutTokenLeak` (403, Token-Leak-Negativassertion) hinzufügen | Offen | — |
| 70 | E2E/Endpunkttests | Endpunkttest `StatusEndpoints_TruncatedDiscovery_ShowsIsTruncatedInHtmlAndJson` hinzufügen | Offen | — |
| 71 | E2E/Endpunkttests | Endpunkttest `StatusEndpoints_StaleDiscovery_ShowsUsesStaleDataInHtmlAndJson` hinzufügen | Offen | — |
| 72 | Testinfrastruktur | Opt-in-Testklasse `GitHubDiscoveryLiveProtocolTests` mit Skip-Bedingung auf `STATUSSERVER_GITHUB_LIVE_TEST_TOKEN` anlegen | Offen | — |
| 73 | Protokollabnahme | Live-Protokolltests für Response-Shape, ETag/304-Revalidierung, ungültiges Token und `/users/{owner}/repos` implementieren | Offen | — |
| 74 | Protokollabnahme | Dokumentierte manuelle Abnahme mit realem PAT gegen echten GitHub-Account (Fork/Archiv/privat als Randwerte) durchführen und Ergebnis im Abschlussbericht festhalten | Offen | — |
