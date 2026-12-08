# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan lückenhaft

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| Opt-in-Discovery über `GET /user/repos` bei `GitHub:AutoDiscover=true` und gesetztem benutzerbezogenem Token | Konkret in den Programmabläufen und Umsetzungsschritten beschrieben; inklusive Modusauswahl, URL-Aufbau und Validierung | Mehrere Service-Unit-Tests sowie Endpunkt-Happy-Path geplant | Abgedeckt |
| Vollständige Paginierung der Repository-Discovery mit `per_page=100` | Seitenschleife bis zur ersten Seite mit weniger als 100 Einträgen ist beschrieben | Zwei-Seiten-Test geplant; der kritische Grenzfall einer exakt vollen letzten Seite mit anschließend leerer Abschlussseite fehlt | Lücke |
| Serverseitige Archive- und Fork-Filter, standardmäßig ausgeblendet und per Konfiguration einblendbar | Filterregeln und Options sind konkret festgelegt | Default- und Opt-in-Tests sind geplant | Abgedeckt |
| Konfigurierbare Sichtbarkeit `public`/`all`/`private`; private Repositories standardmäßig nicht offenlegen | Validierung, defensive Filterung und datenschutz-konservativer Default sind festgelegt | `all` ist benannt; ein positiver, eindeutig konkreter Test für `private` sowie die sichtbare Wirkung in HTML/JSON fehlen bzw. sind nur implizit | Lücke |
| Union aus expliziten und erkannten Repositories mit case-insensitiver Deduplizierung und deterministischer Reihenfolge | Explizite Einträge zuerst, danach deterministisch sortierte Discovery-Menge; Deduplizierung ist konkret definiert | Merge-/Deduplizierungstest ist geplant; ein ausdrücklicher Test für Sortier-Tie-Breaker und deterministische Endreihenfolge ist nicht konkret benannt | Lücke |
| Bestehende Aggregation von Pull Requests, Releases und Issue-Anzahl je effektivem Repository bleibt unverändert | `GetRepositoryStatusAsync` wird unverändert auf der gemergten Menge ausgeführt | Endpunkt-Happy-Path und vorhandene Regressionstests sind geplant | Abgedeckt |
| Sichtbarkeit erkannter Repositories auf `/` und in `/status.json` | Endpunkte werden auf die Overview-Methode umgestellt; HTML und additives JSON sind beschrieben | Authentifizierter Endpunkt-zu-Endpunkt-Happy-Path für HTML und JSON ist geplant | Abgedeckt |
| Exakt unverändertes Verhalten bei `AutoDiscover=false` oder fehlender Option | Bestandsablauf, `Discovery=null`, kein zusätzliches HTML-Markup und keine JSON-Felder sind beschrieben | Service-Test und Endpunkt-Kompatibilitätstest sind geplant | Abgedeckt |
| Discovery-Fehler führen nicht zu einer still leeren oder irreführenden Anzeige; explizite Repositories bleiben sichtbar | Statusmodell, Fehlertransport, HTML-Abschnitt und Verwerfen unvollständiger Auto-Mengen sind beschrieben | Konfigurationsfehler ist endpunktbezogen geplant; der sichtbare 403/429- bzw. nicht-benutzerbezogene-Token-Fehler wird nur als Service-/Composer-Test geführt, nicht als E2E-Szenario | Lücke |
| Fehlendes Token ist geklärt; optionaler tokenloser Owner-Fallback nur mit definierter Owner-Quelle | Sichtbarer Konfigurationsfehler ohne Fallback; `AutoDiscoverPublicOwner` definiert die Owner-Quelle und den Fallback | Service- und Endpunkt-Tests für fehlendes Token und Fallback sind geplant; der Validierungsfehler für einen formal ungültigen `AutoDiscoverPublicOwner` fehlt in den konkreten Tests | Lücke |
| TTL-/ETag-Cache wird wiederverwendet; verwertbare Stale-Daten dürfen bei späteren Fehlern genutzt werden | Per-Page-Nutzung von `GetCachedJsonAsync`, Stale-Markierung und Wiederaufnahme über erneute Requests sind beschrieben | TTL- und Stale-Tests sind geplant; ein Discovery-spezifischer ETag/`If-None-Match`/304-Test fehlt | Lücke |
| Konfigurationsoptionen für `affiliation`, `visibility`, `sort`, Sortierrichtung, Archive, Forks und Obergrenze inklusive Validierung | Alle Namen, Defaults, Wertebereiche und Fehlerfälle sind konkret festgelegt | Ein Sammeltest für ungültige Optionen ist geplant, lässt `AutoDiscoverPublicOwner` aber aus; vollständige positive Abdeckung der enum-artigen Werte ist nicht eindeutig konkretisiert | Lücke |
| Keine Persistenz und keine Datenbankmigration für erkannte Repositories | Flüchtige `GitHubRepositoryOptions` und „Keine Datenbankmigrationen“ sind festgelegt | Nicht testpflichtig; durch Umsetzungsumfang abgedeckt | Abgedeckt |
| Keine Aufgaben-/GitHub-Projekt-/SCM-Arbeitsauftrags-Erkennung, keine Admin-UI, keine Webhook-/Reconciliation-Erweiterung und keine Erweiterung der bestehenden Top-N-Endpunkte | Fachlich bleiben diese Bereiche unverändert und Risiken/Designentscheidungen erwähnen Teile davon | Die formalen Scope-Ausschlüsse fehlen im Plan vollständig; sie haben weder Status noch Begründung | Lücke |
| Dokumentation der Konfiguration, Token-Scopes, privaten Sichtbarkeit und Betriebsarten | `server/README.md` und `docs/help/status-webseite/installation.md` sind ausdrücklich eingeplant | Dokumentationsumfang ist konkret benannt | Abgedeckt |

## Fehlende oder unvollständige Testanforderungen

- [ ] Discovery-spezifischer ETag-/Revalidierungstest: Nach TTL-Ablauf muss für eine `/user/repos`- oder Fallback-Page `If-None-Match` gesendet und bei HTTP 304 der vorhandene Payload ohne neue Discoverability-Lücke verwendet werden.
- [ ] Paginierungs-Grenzfall: Eine exakt volle Seite mit 100 Einträgen darf nicht vorzeitig enden; die zusätzliche leere oder partiell gefüllte Abschlussseite muss im Test belegt werden.
- [ ] Konkreter positiver Test für `AutoDiscoverVisibility=private`: Nur private Repositories werden einbezogen; öffentliche bleiben ausgeschlossen. Zusätzlich sollte die positive Abdeckung der enum-artigen Konfigurationswerte für `sort`/`direction` eindeutig als parametrisierter Test oder Testmatrix festgelegt werden.
- [ ] Test für formal ungültigen `GitHub:AutoDiscoverPublicOwner` gemäß Validierungstabelle: kein HTTP-Aufruf, sichtbarer Konfigurationsfehler, explizite Repositories bleiben nutzbar.
- [ ] E2E-Nachweis der Sichtbarkeitsregeln für private Repositories in HTML und/oder `status.json` — mindestens Default-`public` versus bewusst konfiguriertes `all` oder `private`.
- [ ] E2E-Nachweis des sichtbaren Fehlerfalls für nicht-benutzerbezogene Tokens bzw. 403/429 bei `/user/repos`, inklusive verständlichem Hinweis und ohne Tokenwert in HTML/JSON.
- [ ] Der als Pflicht deklarierte Endpunktnachweis für Kappung/Stale (`isTruncated`/`usesStaleData` in HTML und JSON) ist nicht als konkreter Testfall mit eigenem Namen, Setup und Assertions im Abschnitt „Neue Tests“ geführt; die Akzeptanzszenarien verweisen teilweise nur auf Service-/Composer-Tests.
- [ ] Für die externe GitHub-Protokollschnittstelle fehlt eine reale Abnahme über echte GitHub-HTTP-Aufrufe gegen geeignete Seed-/Demo-Daten mit Domain-Randwerten oder zumindest eine ausdrücklich geplante, nachvollziehbare Form dieser Protokollabnahme außerhalb der reinen Fake-Handler-/hermetischen Tests.

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Token-Discovery-Happy-Path vom authentifizierten `GET /` bzw. `GET /status.json` bis zur sichtbaren Repository-Liste | `StatusEndpoints_TokenDiscovery_ShowDiscoveredRepositoriesInHtmlAndJson` | Abgedeckt |
| Deaktivierte Discovery bleibt im externen JSON-/HTML-Verhalten kompatibel | `StatusJson_AutoDiscoverDisabled_KeepsLegacyJsonShape` | Abgedeckt |
| Fehlendes Token ohne Fallback: sichtbarer globaler Fehler bei weiterhin sichtbarem explizitem Repository | `StatusEndpoints_DiscoveryConfigurationError_ShowsErrorAndKeepsExplicitRepository` | Abgedeckt |
| Tokenloser öffentlicher Owner-Fallback | `StatusEndpoints_PublicOwnerFallback_ShowsPublicOwnerRepositories` | Abgedeckt |
| Kappung und Stale-Nutzung als sichtbare HTML-/JSON-Diagnose | In der E2E-Tabelle als Pflicht genannt, aber ohne konkreten Testmethodennamen, Setup und Assertion-Details im Testabschnitt; Stale ist in den Akzeptanzszenarien nur als Service-/Composer-Nachweis verankert | Lücke |
| Private Repository-Sichtbarkeit nach Konfiguration (`public` versus `all`/`private`) | Kein Endpunkt-/E2E-Szenario geplant; nur Service-Ebene benannt | Lücke |
| Nicht-benutzerbezogenes Token oder 403/429 bei `/user/repos` mit sichtbarer, verständlicher Fehleranzeige | Kein Endpunkt-/E2E-Szenario geplant; nur Service- und Composer-Ebene benannt | Lücke |
| Desktop-/WPF-Dialoge, Overlays oder Panels | Nicht erforderlich, weil das Feature ausschließlich server-gerenderte Status-Endpunkte ohne Desktop-Interaktion betrifft | Nicht erforderlich mit Begründung |

## Fehlende oder unvollständige Planbestandteile

- [ ] Der Abschnitt `Scope-Ausschlüsse` ist mit „Keine“ gefüllt, obwohl die Anforderung mehrere explizite Ausschlüsse enthält: keine Verhaltensänderung bei deaktivierter Option, keine Endbenutzer-/Admin-UI, keine Aufgaben-/Projekt-/SCM-Erkennung, keine GitHub-App-/Webhook-/Reconciliation-Erweiterung, keine Vollständigkeitsgarantie der bestehenden Top-N-Endpunkte, kein undefinierter tokenloser Fallback und keine GitHub-App-Installation-Token-Unterstützung. Diese Ausschlüsse müssen mit Status (`offen`/`bestätigt`) und Begründung dokumentiert werden.
- [ ] Die Pflicht-E2E-Abdeckung für Kappung/Stale ist intern uneinheitlich: Die E2E-Tabelle deklariert sie als Pflicht, der konkrete Testabschnitt enthält jedoch keinen eigenen Endpunkttest dafür.
- [ ] Für die per-Page-Stale-Nutzung ist zwar `UsesStaleData` definiert, aber nicht ausdrücklich entschieden, wie mit zeitlich gemischten Pages (teilweise frisch, teilweise stale) umgegangen wird und ob diese Mischung zusätzlich erkennbar oder begrenzt werden muss. Angesichts des ausdrücklich genannten Konsistenzrisikos paginierter Daten sollte diese Entscheidung präzisiert werden.
- [ ] Es fehlt eine geplante reale Protokollabnahme der neuen GitHub-REST-Aufrufe oder eine explizite Begründung/Alternative dafür; die bisherigen Tests sind vollständig hermetisch und prüfen keine echte GitHub-API-Vertragswirklichkeit.

## Hinweise

- Die fachlichen Kernentscheidungen des Plans sind weitgehend konkret: Merge-/Deduplizierungsregeln, Defaults, Fehlermodell, additives JSON, Warte-/Abbruchverhalten, Bestandskompatibilität und Dokumentationsumfang sind nachvollziehbar beschrieben.
- Der tokenlose Fallback ist nicht automatisch ein Scope-Verstoß: Die Anforderung hatte ihn nur solange ausgeschlossen, wie die Owner-Herkunft undefiniert war; der Plan definiert diese Herkunft mit `GitHub:AutoDiscoverPublicOwner`.
- Wegen der fehlenden formalen Scope-Ausschlüsse und mehrerer fehlender Testnachweise ist der Plan trotz insgesamt detaillierter Umsetzungsbeschreibung derzeit nicht vollständig.
