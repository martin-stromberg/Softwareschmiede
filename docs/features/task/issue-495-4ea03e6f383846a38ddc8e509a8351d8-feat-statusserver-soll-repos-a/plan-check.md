# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan vollständig

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| Opt-in-Discovery über `GET /user/repos` bei `GitHub:AutoDiscover=true` und gesetztem benutzerbezogenem Token | Programmablauf „Token-basierte Discovery und Merge“, Designentscheidung Discovery-Integration, Umsetzungsschritte 3–5 | Service-Unit-Tests (`...TokenDiscovery_PaginatesAllPages`, `...UsesConfiguredQueryParameters`), Endpunkt-Happy-Path `StatusEndpoints_TokenDiscovery_ShowDiscoveredRepositoriesInHtmlAndJson` | Abgedeckt |
| Vollständige Paginierung mit `per_page=100` bis Seite < 100 | Programmablauf Schritt 7, Umsetzungsschritt 4 | `...PaginatesAllPages` plus Grenzfall-Test `...ContinuesPastExactlyFullPage` (belegt sowohl leere als auch partielle Abschlussseite) | Abgedeckt |
| Serverseitige Archive- und Fork-Filter, Default ausgeblendet, per Konfiguration einblendbar | Filterregeln in Programmablauf Schritt 8, Optionen `AutoDiscoverIncludeArchived`/`AutoDiscoverIncludeForks` | `...DefaultFilters_ExcludesArchivedForksAndPrivate` und `...IncludeArchivedAndForks_IncludesThem` | Abgedeckt |
| Konfigurierbare Sichtbarkeit `public`/`all`/`private`; private Repositories standardmäßig nicht offenlegen | Default `public`, defensive Filterung, Validierungsregeln | Positive Einzeltests für `all` und `private` (`...VisibilityPrivate_IncludesOnlyPrivateRepositories`), E2E `StatusEndpoints_VisibilityConfiguration_ControlsPrivateRepositoryVisibilityInHtmlAndJson` mit beiden Setup-Varianten | Abgedeckt |
| Merge-Semantik: Union, explizit zuerst, case-insensitive Deduplizierung, deterministische Reihenfolge | Designentscheidungen Merge/Deduplizierung/Sortierung inkl. `full_name`-Tie-Breaker | `...Merge_ExplicitFirstAndDeduplicatesCaseInsensitive`, `...DiscoverySort_UsesFullNameTieBreaker` (Determinismus bei variierender API-Reihenfolge), `...SortAndDirectionMatrix_AcceptsAllValidValues` | Abgedeckt |
| Bestehende Aggregation von Pull Requests, Releases und Issue-Anzahl je Repository unverändert | Umsetzungsschritt 5: `GetRepositoryStatusAsync` je effektivem Repository unverändert | Endpunkt-Happy-Path, bestehende `GitHubStatusServiceTests` als Regression | Abgedeckt |
| Sichtbarkeit auf `/` und `/status.json` | Umsetzungsschritte 7–8, additives `gitHubDiscovery`-Modell | Authentifizierter Endpunkt-Happy-Path für HTML und JSON | Abgedeckt |
| Exakt unverändertes Verhalten bei `AutoDiscover=false` | Bestandsablauf, `Discovery=null`, kein zusätzliches Markup/JSON-Feld; Scope-Ausschluss 1 (bestätigt) | `...AutoDiscoverDisabled_DoesNotCallDiscoveryAndPreservesExplicitBehavior`, `StatusJson_AutoDiscoverDisabled_KeepsLegacyJsonShape`, `StatusRelayRoundtripTests` als Regression | Abgedeckt |
| Discovery-Fehler nicht still leer/irreführend; explizite Repositories bleiben sichtbar | Fehlermodell mit additivem `GitHubRepositoryDiscoveryStatus`, Verwerfen unvollständiger Auto-Mengen, HTML-Fehlerkarte | Service-Tests `...DoesNotShowPartialAutoRepositories`, `...DiscoveryFailureWithStale...`, Composer-Test `Render_GitHubDiscoveryError_ShowsGlobalErrorCard`, E2E `...DiscoveryConfigurationError...` und `...DiscoveryForbidden_ShowsUnderstandableErrorWithoutTokenLeak` (inkl. negativer Token-Leak-Assertion) | Abgedeckt |
| Fehlendes Token geklärt; tokenloser Fallback nur mit definierter Owner-Quelle | Sichtbarer Konfigurationsfehler ohne Fallback; `AutoDiscoverPublicOwner` definiert; Validierung der Owner-Zeichenfolge | `...MissingTokenWithoutFallback_ReturnsVisibleConfigurationError`, `...PublicOwnerFallback_UsesUsersEndpoint`, `...PublicOwnerFallback_RejectsPrivateVisibility`, `...InvalidPublicOwner_ReturnsConfigurationErrorWithoutHttp`, E2E-Fallback-Test | Abgedeckt |
| TTL-/ETag-Cache wiederverwendet; Stale-Daten bei späteren Fehlern nutzbar und erkennbar | Per-Page-Cache-Granularität, `UsesStaleData`/`FetchedUtc` (konservativ ältester Stand), gemischte Pages festgelegt | `...DiscoveryWithinTtl_UsesCachedPages`, `...DiscoveryRevalidation_SendsIfNoneMatchAndUses304Payload` (inkl. `If-None-Match`-Header-Assertion), `...MixedFreshAndStalePages_UsesOldestFetchedUtc`, E2E `...StaleDiscovery_ShowsUsesStaleDataInHtmlAndJson` | Abgedeckt |
| Alle Konfigurationsoptionen inkl. Validierung (`affiliation`, `visibility`, `sort`, Richtung, Archive, Forks, Obergrenze, PublicOwner) | Konfigurationstabelle, Validierungsregel-Tabelle vollständig | `...InvalidDiscoveryOptions_ReturnConfigurationErrorWithoutHttp`, `...SortAndDirectionMatrix_AcceptsAllValidValues`, `...InvalidPublicOwner_...` | Abgedeckt |
| Kappung sichtbar (`AutoDiscoverMaxRepositories`) | Kappung nach Filter/Sortierung, `IsTruncated`/`MaxRepositories` im Status, HTML-Hinweis | Service-Test `...MaxRepositories_TruncatesAndReportsStatus`, E2E `...TruncatedDiscovery_ShowsIsTruncatedInHtmlAndJson` mit konkretem Setup (Limit 1, zwei Repositories) | Abgedeckt |
| Keine Persistenz/keine Datenbankmigration | Flüchtige `GitHubRepositoryOptions`, Abschnitt „Datenbankmigrationen: Keine“ | Nicht testpflichtig | Abgedeckt |
| Scope-Ausschlüsse (keine Admin-UI, keine Aufgaben-/SCM-/Webhook-Erweiterung, keine Top-N-Änderung, keine Installationstoken-Unterstützung) | Ausschlusstabelle mit Begründung und Status `bestätigt` für alle sechs Ausschlüsse; zwei entfallene Ausschlüsse (tokenloser Fallback, fehlendes Token) mit Auflösungsbegründung dokumentiert | Entsprechende Negativ-/Kompatibilitätstests vorhanden | Abgedeckt |
| Dokumentation (Konfiguration, Token-Scopes getrennt öffentlich/privat, Sichtbarkeitshinweise, Fallback, Rate-Limit) | Umsetzungsschritt 9 konkret benannt für `server/README.md` und `docs/help/status-webseite/installation.md` | Dokumentationsumfang konkret beschrieben | Abgedeckt |
| Externe Protokollabnahme der GitHub-REST-Schnittstelle | Opt-in `GitHubDiscoveryLiveProtocolTests` (Skip ohne `STATUSSERVER_GITHUB_LIVE_TEST_TOKEN`) plus dokumentierte manuelle Abnahme gegen reale Seed-Daten mit Domain-Randwerten (Fork, archiviert, privat); Begründung, warum kein fester CI-Test möglich ist | Live-Tests für Response-Shape, ETag/304, Fehlerverhalten und tokenlosen Endpunkt | Abgedeckt |

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Token-Discovery-Happy-Path vom authentifizierten `GET /` / `GET /status.json` bis zur sichtbaren Repository-Liste | `StatusEndpoints_TokenDiscovery_ShowDiscoveredRepositoriesInHtmlAndJson` | Abgedeckt |
| Deaktivierte Discovery: kompatible JSON-Form ohne `gitHubDiscovery` | `StatusJson_AutoDiscoverDisabled_KeepsLegacyJsonShape` | Abgedeckt |
| Fehlendes Token ohne Fallback: sichtbarer Fehler, explizites Repository bleibt | `StatusEndpoints_DiscoveryConfigurationError_ShowsErrorAndKeepsExplicitRepository` | Abgedeckt |
| Tokenloser öffentlicher Owner-Fallback | `StatusEndpoints_PublicOwnerFallback_ShowsPublicOwnerRepositories` | Abgedeckt |
| Kappung in HTML und JSON | `StatusEndpoints_TruncatedDiscovery_ShowsIsTruncatedInHtmlAndJson` (konkretes Setup und Assertions benannt) | Abgedeckt |
| Stale-Nutzung in HTML und JSON über zwei aufeinanderfolgende Requests | `StatusEndpoints_StaleDiscovery_ShowsUsesStaleDataInHtmlAndJson` (konkretes Setup und Assertions benannt) | Abgedeckt |
| Private Sichtbarkeit nach Konfiguration (`public` vs. `private`) in HTML und JSON | `StatusEndpoints_VisibilityConfiguration_ControlsPrivateRepositoryVisibilityInHtmlAndJson` | Abgedeckt |
| 403 bei `/user/repos`: verständliche Fehleranzeige ohne Token-Leak, explizites Repository sichtbar | `StatusEndpoints_DiscoveryForbidden_ShowsUnderstandableErrorWithoutTokenLeak` | Abgedeckt |
| Desktop-/WPF-Dialoge, Overlays, Panels, geometrische Assertions | Nicht erforderlich — Feature betrifft ausschließlich server-gerenderte Endpunkte ohne Desktop-Interaktion; Begründung im Plan enthalten | Nicht erforderlich mit Begründung |

## Hinweise

- Alle in der vorherigen Gegenprüfung (`plan-check.1.md`) beanstandeten Lücken sind im überarbeiteten Plan geschlossen: Paginierungs-Grenzfall exakt volle Seite, positiver `visibility=private`-Test, Sortier-Tie-Breaker-/Matrix-Tests, ungültiger `AutoDiscoverPublicOwner`-Test, ETag/`If-None-Match`/304-Nachweis, E2E-Abdeckung für private Sichtbarkeit und 403-Fehlerfall, konkret benannte Kappungs-/Stale-Endpunkttests, externe Protokollabnahme sowie die vollständige Scope-Ausschluss-Tabelle mit Status und Begründung.
- Die Scope-Klärung ist vollständig gefüllt (Verarbeitungseinheit, auslösende Ereignisse, erwartete Wirkung, Umgang mit fehlenden Objekten). Alle sechs Scope-Ausschlüsse tragen Status `bestätigt` mit nachvollziehbarer Begründung; die zwei aufgelösten ursprünglichen Ausschlüsse sind transparent dokumentiert.
- Der Abschnitt `Akzeptanzszenarien` enthält zehn Szenarien mit benanntem Ausgangszustand (inklusive „nicht vorhandene" Objekte/Konfigurationen) und einem vollständigen Happy Path vom externen Auslöser bis zur sichtbaren Wirkung; Warte-/Abbruchverhalten und Wiederaufnahmewege sind im eigenen Abschnitt definiert.
- `inventory/querschnitt.md` existiert nicht; der Plan dokumentiert dies ausdrücklich im Risikoabschnitt — keine Querschnittslücke.
- Validierungsregeln beschränken sich auf die GitHub-Domain-Vertragswerte (keine engeren Implementierer-Annahmen); Testdaten-Factory deckt Fork/Archive/Private/Zeitstempel ab.
- Kleinigkeit ohne Lückencharakter: Das Akzeptanzszenario 10 verweist für den Endpunkt-Fehlerfall nur generisch auf „Endpunkt-Fehlerfall" — die Substanz ist jedoch durch `StatusEndpoints_DiscoveryConfigurationError_ShowsErrorAndKeepsExplicitRepository` und die Service-Tests abgedeckt.
