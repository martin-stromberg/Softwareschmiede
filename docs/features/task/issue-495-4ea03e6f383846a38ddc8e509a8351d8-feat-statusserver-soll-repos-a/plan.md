# Umsetzungsplan: StatusServer – optionale automatische Repository-Erkennung (Issue #495)

## Übersicht

`GitHubStatusService` wird um eine opt-in Repository-Discovery erweitert: Bei `GitHub:AutoDiscover=true` ermittelt der StatusServer Repositories entweder benutzerbezogen über `GET /user/repos` oder — als kleiner, explizit konfigurierbarer tokenloser Fallback — öffentlich über `GET /users/{owner}/repos`, paginiert vollständig, filtert Forks/Archive/Sichtbarkeit und ergänzt die effektive Repository-Menge um die explizit konfigurierten `GitHub:Repositories`. Die bestehende Aggregation von Pull Requests, Releases und offenen Issues je Repository bleibt unverändert; neu sind nur die Ermittlung der Repository-Menge, eine repository-übergreifende Discovery-Statusanzeige in HTML/`status.json`, Konfiguration, Dokumentation und Tests. Bei `GitHub:AutoDiscover=false` bleiben Aufrufe, Reihenfolge, HTML- und JSON-Verhalten der bestehenden Deployments unverändert.

## Scope-Klärung

| Feld | Festlegung |
|------|------------|
| Verarbeitungseinheit | Ein anzuzeigendes GitHub-Repository im Format `owner/repo`; die Discovery erzeugt daraus flüchtige `GitHubRepositoryOptions` und verändert nicht die fachliche Aggregation je Repository. |
| Auslösende Ereignisse | `GET /` und `GET /status.json`; beide rufen die GitHub-Statusermittlung auf. Die Discovery wird nur bei `GitHub:AutoDiscover=true` aktiv und unterliegt denselben TTL-/ETag-Zeitfenstern wie die bestehenden Endpunktaufrufe. |
| Erwartete Wirkung | Zusätzlich erkannte Repositories erscheinen ohne manuelle Pflege in der GitHub-Sektion der HTML-Seite und im vorhandenen `gitHub`-Array von `/status.json` mit Pull Requests, Releases und Issue-Anzahl. Explizit konfigurierte Repositories bleiben auch bei Discovery-Fehlern sichtbar; Discovery-Fehler, Stale-Nutzung und Kappung werden repository-übergreifend erkennbar. |
| Umgang mit fehlenden Objekten | Explizite `GitHub:Repositories` werden wie bisher gelesen und wiederverwendet. Neu erkannte Repositories werden nur im Arbeitsspeicher erzeugt, nicht persistiert. `GitHub:Token` wird ausschließlich wiederverwendet; das Feature verwaltet keine Tokens. Fehlt das Token, wird nur dann der tokenlose Fallback verwendet, wenn `GitHub:AutoDiscoverPublicOwner` gültig konfiguriert ist und die Sichtbarkeit `public` verlangt; sonst entsteht ein sichtbarer Konfigurations-/Statusfehler. Cache-Einträge werden im vorhandenen In-Memory-TTL-/ETag-Mechanismus wiederverwendet; verwertbare Stale-Pages dürfen bei späteren Fehlern weiterverwendet und müssen als veraltet/fehlerbehaftet erkennbar sein. |

### Scope-Ausschlüsse

| # | Einschränkung / Ausschluss | Begründung | Status |
|---|----------------------------|------------|--------|
| 1 | Keine Verhaltensänderung für Deployments mit `GitHub:AutoDiscover=false` oder ohne die neue Option: keine Discovery-Aufrufe, kein Discovery-HTML-Markup, kein `gitHubDiscovery`-JSON-Feld, unveränderte Reihenfolge/Duplikatbehandlung expliziter Einträge | Bestandsschutz bestehender Deployments ist ausdrückliches Akzeptanzkriterium der Anforderung; der Opt-in-Charakter verbietet implizite Änderungen | bestätigt (requirement.md, Scope-Ausschlüsse) |
| 2 | Keine automatische Auswahl durch Endbenutzer und keine neue Admin-UI; die Discovery ist eine deployment-weite Serverkonfiguration | Eine Admin-/Benutzer-UI wäre ein eigenes größeres Feature (Authentifizierungs-, Persistenz- und Bedienkonzept) und ist von der Anforderung ausdrücklich ausgeschlossen; die serverseitige Konfiguration deckt den geforderten Nutzen vollständig ab | bestätigt (requirement.md, Scope-Ausschlüsse) |
| 3 | Keine automatische Erkennung, Anlage oder Bearbeitung von Softwareschmiede-Aufgaben, GitHub-Projekten oder SCM-Arbeitsaufträgen | Die ursprünglich genannte „Aufgaben"-Erwartung ist laut Anforderung nicht Teil dieses Features; Aufgaben-/SCM-Integration folgt eigenen fachlichen Regeln und darf nicht implizit aus der Repository-Menge abgeleitet werden | bestätigt (requirement.md, Scope-Ausschlüsse) |
| 4 | Keine Erweiterung der GitHub-App-/Webhook-/Reconciliation-Verarbeitung | Die Discovery betrifft ausschließlich die PAT-basierte Statusaggregation; die Reconciliation besitzt eigene Authentifizierung und Verträge und bleibt bewusst unangetastet, um Seiteneffekte auf Webhook-Verarbeitung zu vermeiden | bestätigt (requirement.md, Scope-Ausschlüsse) |
| 5 | Keine Vollständigkeitsgarantie für Pull-Request-, Release- oder Issue-Listen über die bestehenden Top-N-/Seitenbegrenzungen hinaus; die neue vollständige Paginierung gilt nur für die Repository-Discovery (`/user/repos` bzw. Fallback) | Eine Paginierung der Inhalts-Endpunkte würde das etablierte Laufzeit- und Rate-Limit-Verhalten je Repository verändern und ist ein eigenständiges fachliches Thema; die Anforderung begrenzt den Paginierungsumfang ausdrücklich auf die Discovery | bestätigt (requirement.md, Scope-Ausschlüsse) |
| 6 | Keine Unterstützung von GitHub-App-Installation-Tokens (`ghs_`) oder Refresh-Tokens (`ghr_`) für die Discovery; stattdessen spezifische, verständliche Fehlermeldung ohne HTTP-Aufruf | GitHub selbst unterstützt `/user/repos` für Installations-Tokens nicht — das ist eine externe Plattformgrenze, die keine Implementierung aufheben kann. Das definierte Verhalten (sofortiger fachlicher Fehler statt undurchsichtigem 403) erfüllt die Klärungsbedingung der Anforderung („solange Verhalten und Fehlermeldung nicht festgelegt sind" — jetzt festgelegt) | bestätigt (requirement.md, Scope-Ausschlüsse; Verhalten durch diesen Plan festgelegt) |

Hinweis zu zwei ursprünglich in der Anforderung genannten Ausschlüssen, die **entfallen**, weil sie durch eingeplanten Scope aufgelöst werden:

- **Tokenloser Fallback:** Der Ausschluss galt nur „solange die Herkunft des benötigten `{owner}` nicht definiert ist". Dieser Plan definiert die Herkunft verbindlich über die neue Option `GitHub:AutoDiscoverPublicOwner`; der Fallback ist damit klein und realistisch als eigener Betriebsmodus `public-owner` eingeplant.
- **Fehlendes Token:** Die Anforderung hatte offen gelassen, ob der Fall inaktiv bleibt oder sichtbar gemeldet wird. Der Plan legt verbindlich fest: sichtbarer Konfigurations-/Statusfehler, sofern kein gültiger `AutoDiscoverPublicOwner`-Fallback greift — damit entfällt dieser Punkt als Unklarheit vollständig.

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|-----------------|------------|
| Discovery-Integration | Die Discovery bleibt als Service Layer-Logik innerhalb von `GitHubStatusService`; kein eigener Discovery-Service und kein neues Interface | Die Discovery teilt denselben HttpClient, dieselben Options, denselben TTL-/ETag-Cache und dieselbe Fehlersemantik wie die bestehende Aggregation. Eine zusätzliche Abstraktion hätte nur indirekten Nutzen und würde die Cache-/Stale-Logik verkomplizieren. |
| Merge-Semantik | Immer Union aus expliziter Liste und Discovery, sobald `AutoDiscover=true`; explizit konfigurierte Repositories stehen in konfigurierter Reihenfolge zuerst, erkannte folgen danach deterministisch | Das entspricht der naheliegenden Erwartung, dass manuelle Einträge nicht verloren gehen und die Discovery ergänzend wirkt. Außerdem bleibt die bisherige konfigurierte Reihenfolge auch im Opt-in-Fall dominant. |
| Deduplizierung | `owner/repo` wird ordinal-ignore-case dedupliziert; bei Überschneidungen gewinnt der explizite Eintrag und damit dessen Position | GitHub-Namen sind case-insensitiv. Ohne eindeutige Regel würden Repositories doppelt abgefragt und angezeigt. |
| `affiliation`-Default | `GitHub:AutoDiscoverAffiliation = "owner"` | Verhindert konservativ, dass unerwartet viele Fremd-, Collaborator- oder Organisations-Repositories auftauchen. Der GitHub-Default `owner,collaborator,organization_member` bleibt per Konfiguration erreichbar. |
| Private Repositories | `GitHub:AutoDiscoverVisibility = "public"` als Default; `all` und `private` sind konfigurierbar | Private Repository-Namen wären für alle Seitenberechtigten der Rollen `Administration` und `Ueberwacher` sichtbar. Der Datenschutz-konservative Default vermeidet unbeabsichtigte Offenlegung, ohne die Nutzung privater Repositories auszuschließen. |
| Sortierung | `GitHub:AutoDiscoverSort = "full_name"` und optionales `GitHub:AutoDiscoverSortDirection` (leer = GitHub-Standard: `asc` bei `full_name`, sonst `desc`); die endgültige Discovery-Reihenfolge wird lokal nach dem gewählten Feld, Richtung und `full_name` als Tie-Breaker bestimmt | `full_name` ist der einzige dauerhaft stabile, für Anwender verständliche Standard. Die konfigurierbare GitHub-Sortierung bleibt vor allem für Kappungsentscheidungen nützlich; der lokale Tie-Breaker macht die Anzeige auch bei gleichen Zeitstempeln deterministisch. |
| Obergrenze | `GitHub:AutoDiscoverMaxRepositories = 0` bedeutet unbegrenzt; positive Werte begrenzen nur die zusätzlich durch Discovery wirksamen Repositories | Die Anforderung verlangt vollständige Paginierung; ein Default-Deckel wäre eine versteckte fachliche Einschränkung. Die optionale Obergrenze schützt Rate-Limit und Seitenlänge in großen Konten und wird sichtbar gemacht. |
| Cache-Granularität | Jede `/user/repos`- bzw. Fallback-Page wird einzeln über den vorhandenen `GetCachedJsonAsync`-TTL-/ETag-Mechanismus gecacht | Das nutzt den bewährten Cache unverändert, inklusive 304 und Stale-Fallback. Ein aggregierter Zusatzcache hätte keinen validen ETag für die Gesamtmenge und wäre komplexer. Konsistenz wird dadurch abgesichert, dass eine fehlende nicht-stale Page die gesamte Discovery als fehlerhaft statt teilweise behandelt. |
| Fehlermodell | Neues additives `GitHubRepositoryDiscoveryStatus`-Modell neben der unverändert repository-zentrierten `GitHubRepositoryStatus`-Liste; `gitHub` in `/status.json` bleibt ein Array, zusätzlich erscheint bei aktiver Discovery `gitHubDiscovery` | Ein Pseudo-Repository oder ein breaking Objektwechsel unter `gitHub` würde Bestandsnutzer verwirren bzw. brechen. Ein separates additives Modell transportiert repository-übergreifende Fehler auch dann, wenn kein auto-erkanntes Repository vorhanden ist. |
| Öffentliche API des Services | Die bestehende `GetRepositoryStatusesAsync`-Signatur bleibt erhalten und delegiert an die neue `GetRepositoryStatusOverviewAsync`; Endpunkte verwenden nur die neue Overview-Methode | So bleibt der bestehende interne Aufrufvertrag kompilier- und testbar, während neue Aufrufer Discovery-Statusinformationen nicht versehentlich verlieren. |
| Fehlendes Token | `AutoDiscover=true` ohne Token ist ein sichtbarer Konfigurations-/Statusfehler, sofern kein gültiger `AutoDiscoverPublicOwner`-Fallback greift | Stilles Inaktivsein würde eine ausdrücklich aktivierte Funktion als leere Anzeige falsch interpretierbar machen. |
| Tokenloser Fallback | Optionaler Fallback über `GitHub:AutoDiscoverPublicOwner` mit `GET /users/{owner}/repos`, ausschließlich wenn kein Token gesetzt ist und die effektive Sichtbarkeit `public` ist | Der Fallback ist klein implementierbar und deckt öffentliche Einzel-/Community-Repositories ohne Token ab. Er wird bewusst nicht bei vorhandenem, aber ungültigem oder nicht-benutzerbezogenem Token verwendet, damit Konfigurationsfehler nicht verschleiert werden. |
| Nicht-benutzerbezogene Tokens | Tokens mit bekannten GitHub-App-/Refresh-Präfixen (`ghs_`, `ghr_`) werden ohne HTTP als ungeeignet für `/user/repos` gemeldet; bei anderen Tokens wird ein 403/429 der Discovery mit einem klaren Hinweis auf ein benutzerbezogenes Token versehen | Die Token-Präfixe sind von GitHub dokumentiert. Die Prüfung erzeugt eine präzise Fehlermeldung für den häufigsten Fehlkonfigurationsfall, während unbekannte künftige Tokenformen über die HTTP-Fehlerbehandlung verständlich bleiben. Kein Tokenwert wird geloggt oder angezeigt. |
| Paginierungsumfang | Vollständige Paginierung nur für die neue Repository-Discovery; die bestehenden Pulls-/Releases-/Issues-Endpunkte behalten ihre bisherigen Top-N-/Seitenbegrenzungen | Die Anforderung betrifft die Ermittlung der Repository-Menge, nicht eine Änderung der bestehenden Inhaltsaggregation. Dadurch bleibt das etablierte Laufzeit- und Rate-Limit-Verhalten je Repository unverändert. |
| HTML-Darstellung | Ein kompakter, repository-übergreifender Abschnitt „GitHub Repository-Erkennung" wird nur bei Fehler, Stale-Nutzung, Kappung oder leerem Discovery-Ergebnis gerendert; im Normalfall bleibt die Seite frei von zusätzlichem Noise | Fehler müssen sichtbar sein, aber erfolgreiche Repositories sind bereits die eigentliche Anzeige. Die Darstellung verwendet vorhandene `section`-, `err-card`- und Hinweis-Muster des `StatusPageComposer`; es gibt keine neue Admin-UI. |
| Gemeinsame Paginierungslogik mit GitHub-App-Clients | Keine Extraktion gemeinsamer Hilfslogik aus `GitHubReconciliationApiClient` oder `GitHubAppInstallationApiClient` | Diese Clients verwenden GitHub-App-/Installations-Authentifizierung und keinen TTL-/ETag-Cache. Eine gemeinsame Abstraktion würde zwei unterschiedliche Verträge verwischen. |
| Umgang mit zeitlich gemischten Pages (frisch + stale) | Gemischte Pages sind zulässig und werden nicht zusätzlich granular sichtbar gemacht: `UsesStaleData=true`, sobald mindestens eine verwendete Page stale ist; `FetchedUtc` meldet konservativ den **ältesten** Datenstand aller verwendeten Pages; die maximale zeitliche Streuung ist durch die TTL plus eine Revalidierungsrunde begrenzt | Die Pages entstehen innerhalb desselben TTL-Fensters und werden bei Ablauf gemeinsam revalidiert; eine Abweichung entsteht nur, wenn genau in dieser Runde einzelne Pages scheitern. Eine per-Page-Diagnose wäre implementierungs- und darstellungsseitig unverhältnismäßig komplex, ohne dass der Anwender daraus andere Handlungen ableiten könnte — relevant ist nur „Daten mindestens teilweise veraltet, bis zu diesem Stand". Der konservative älteste Zeitpunkt vermeidet eine irreführend zu frische Angabe. |
| Externe Protokollabnahme der GitHub-REST-Schnittstelle | Kombination aus opt-in Live-Protokolltest (`GitHubDiscoveryLiveProtocolTests`, nur bei gesetzter Umgebungsvariable) und dokumentierter manueller Abnahme mit realem PAT; CI bleibt vollständig hermetisch | Die Schnittstellenwirklichkeit von `/user/repos` (Felder `full_name`/`fork`/`archived`/`private`, Paginierungsabbruch, ETag/`If-None-Match`/304, 403-Verhalten) kann nur gegen die echte GitHub-API belegt werden. Ein fester CI-Test ist umgebungsrealistisch nicht möglich, weil dafür ein geheimes PAT und Rate-Limit-Budget nötig wären und externe Netzwerkausfälle den CI destabilisieren würden. Der opt-in Live-Test plus die dokumentierte manuelle Abnahme sind die maximal realistische Form der Protokollabnahme. |

## Programmabläufe

### Bestandsverhalten bei deaktivierter Discovery

1. `GET /` oder `GET /status.json` ruft `GitHubStatusService.GetRepositoryStatusOverviewAsync` auf.
2. Da `GitHub:AutoDiscover=false` gesetzt oder nicht vorhanden ist, verarbeitet der Service ausschließlich `_options.GitHub.Repositories` in konfigurierter Reihenfolge mit `GitHubRepositoryOptions.TryParse`.
3. Ungültige Einträge werden wie bisher mit Warn-Log übersprungen; Duplikate werden nicht zusätzlich dedupliziert.
4. Für jedes gültige Repository läuft unverändert `GetRepositoryStatusAsync` mit den drei bestehenden Endpunkten für Pull Requests, Releases und Issues.
5. Die Rückgabe enthält `Discovery = null`. `StatusPageComposer.Render` erzeugt keinen Discovery-Abschnitt; `/status.json` serialisiert weiterhin exakt nur `generatedUtc`, `instances` und `gitHub` als Array.

Beteiligte Klassen/Komponenten: `GitHubStatusService`, `GitHubRepositoryOptions`, `StatusPageComposer`, `Program`.

### Token-basierte Discovery und Merge

1. `GetRepositoryStatusOverviewAsync` liest zunächst die explizit konfigurierten Repositories in der bestehenden Reihenfolge.
2. Bei `AutoDiscover=true` und gesetztem, nicht leerem `GitHub:Token` wählt der Service den Modus `user-token`.
3. Vor dem ersten HTTP-Aufruf validiert der Service die Discovery-Konfiguration: `AutoDiscoverAffiliation`, `AutoDiscoverVisibility`, `AutoDiscoverSort`, `AutoDiscoverSortDirection`, `AutoDiscoverMaxRepositories` und — nur fallback-relevant — `AutoDiscoverPublicOwner`.
4. Bekannte nicht-benutzerbezogene Tokenpräfixe (`ghs_`, `ghr_`) führen ohne HTTP-Aufruf zu einem discovery-spezifischen Konfigurationsfehler.
5. Für Seite `1..n` baut `BuildDiscoveryRelativeUrl` eine URL der Form `user/repos?affiliation=...&visibility=...&sort=...&direction=...&per_page=100&page=N`; alle Werte werden validiert/normalisiert und query-sicher kodiert.
6. Jede Seite wird über `GetCachedJsonAsync<GitHubDiscoveredRepositoryResponse[]>` geladen. Dadurch gelten TTL, `If-None-Match`, 304 und Stale-Payloads wie bei den bestehenden Endpunkten.
7. Die Paginierung endet, sobald eine Seite weniger als 100 Einträge liefert. Liefert eine Seite weder verwertbare aktuelle noch stale Daten, wird die Discovery insgesamt als fehlgeschlagen behandelt; bereits gelesene andere Pages werden nicht als unvollständige Repository-Menge angezeigt.
8. Alle verwertbaren Einträge werden zu einer Menge zusammengeführt. Der Service filtert serverseitig:
   - `archived=true` nur einbeziehen, wenn `AutoDiscoverIncludeArchived=true`;
   - `fork=true` nur einbeziehen, wenn `AutoDiscoverIncludeForks=true`;
   - bei `AutoDiscoverVisibility=public` private Einträge zusätzlich defensiv ausblenden;
   - bei `AutoDiscoverVisibility=private` nur private Einträge einbeziehen;
   - bei `AutoDiscoverVisibility=all` keine Sichtbarkeitsfilterung.
9. `full_name` wird mit `GitHubRepositoryOptions.TryParse` in `owner`/`name` zerlegt. Unleserliche oder ungültige Einträge werden mit Warn-Log übersprungen.
10. Die auto-erkannten Repositories werden intern case-insensitiv dedupliziert und deterministisch nach dem konfigurierten Sortierfeld, der effektiven Sortierrichtung und `full_name` als Tie-Breaker sortiert.
11. Bereits explizit konfigurierte Repositories werden aus der zusätzlichen Discovery-Menge entfernt, damit sie keine zusätzlichen Repository-Abrufe erzeugen und nicht gegen `AutoDiscoverMaxRepositories` zählen.
12. Bei positivem `AutoDiscoverMaxRepositories` wird die verbleibende Discovery-Menge gekappt; der Discovery-Status erhält `IsTruncated=true` und `MaxRepositories=<Wert>`.
13. `MergeRepositories` bildet die effektive Menge: zuerst explizite Repositories in Originalreihenfolge, danach die verbleibenden auto-erkannten Repositories in deterministischer Discovery-Reihenfolge.
14. Für jedes effektive Repository läuft unverändert `GetRepositoryStatusAsync`; Pull Requests, Releases, Issue-Anzahl, Cache, Stale-Verhalten und repository-bezogene Fehleranzeige bleiben gleich.
15. Das Ergebnis ist `GitHubRepositoryStatusOverview` mit der Repository-Liste und einem `GitHubRepositoryDiscoveryStatus` (`Mode="user-token"`, Anzahl, Kappungs-/Stale-Informationen sowie optionalem Fehler).

Beteiligte Klassen/Komponenten: `GitHubStatusService`, `GitHubOptions`, `GitHubRepositoryOptions`, `GitHubDiscoveredRepositoryResponse`, `GitHubRepositoryStatusOverview`, `GitHubRepositoryDiscoveryStatus`.

### Tokenloser Fallback über konfigurierten Owner

1. Der Fallback wird nur geprüft, wenn `AutoDiscover=true` und kein verwertbares `GitHub:Token` gesetzt ist.
2. Ist `AutoDiscoverPublicOwner` leer, entsteht ohne HTTP-Aufruf ein sichtbarer Discovery-Konfigurationsfehler: Auto-Discovery benötigt ein benutzerbezogenes Token oder einen konfigurierten öffentlichen Owner.
3. Ist `AutoDiscoverVisibility` nicht `public`, entsteht ein sichtbarer Konfigurationsfehler, weil der tokenlose Endpunkt keine privaten Repositories liefern kann.
4. Bei gültigem Owner verwendet der Service den Modus `public-owner` und Seiten der Form `users/{owner}/repos?type=owner&sort=...&direction=...&per_page=100&page=N`.
5. `affiliation` und `visibility` werden nicht an diesen Endpunkt übergeben, weil GitHub sie dort nicht unterstützt; der Endpunkt ist fachlich auf öffentliche Owner-Repositories beschränkt. Die serverseitigen Fork-/Archive-Filter und die defensive Private-Filterung laufen unverändert.
6. Paginierung, Cache, Fehler-, Merge- und Anzeigebehandlung entsprechen der token-basierten Discovery; der Discovery-Status enthält `Mode="public-owner"`.
7. Der Fallback wird nicht verwendet, wenn ein Token gesetzt ist und dieses ungültig oder nicht benutzerbezogen ist; in diesem Fall bleibt der Tokenfehler sichtbar.

Beteiligte Klassen/Komponenten: `GitHubStatusService`, `GitHubOptions`, `GitHubRepositoryDiscoveryStatus`.

### Discovery-Fehler, Stale-Daten und Kappung

1. HTTP-, Netzwerk-, Timeout- und JSON-Fehler laufen durch `GetCachedJsonAsync` und werden geloggt.
2. Für Discovery-Endpunkte nutzt der Service eine modusabhängige `DescribeDiscoveryError`-Erweiterung: Bei `user-token` enthält ein 403/429 zusätzlich den Hinweis, dass ein benutzerbezogenes Token erforderlich ist und GitHub-App-Installations-Tokens `/user/repos` nicht unterstützen; bei `public-owner` wird auf das niedrigere anonyme Rate-Limit und die Beschränkung auf öffentliche Repositories hingewiesen.
3. Besitzt eine fehlerhafte Page einen verwertbaren stale Payload, verwendet die Discovery diese Daten weiter, setzt `UsesStaleData=true` und behält `Error`/`ErrorUtc` im Discovery-Status sichtbar.
4. Besitzt eine fehlerhafte Page keinen verwertbaren Payload, wird keine unvollständige Auto-Menge angezeigt. Explizit konfigurierte Repositories werden dennoch normal verarbeitet.
5. Kappung durch `AutoDiscoverMaxRepositories` ist kein Fehler; sie wird über `IsTruncated=true` und `MaxRepositories` maschinell sichtbar und in HTML als Hinweis erklärt.
6. Der Nutzer kann die Blockade oder den veralteten Zustand eindeutig einordnen: Der HTML-Abschnitt nennt den Grund, den Zeitpunkt und bietet denselben Reload-Link wie die bestehenden repository-bezogenen Fehlerkarten.

Beteiligte Klassen/Komponenten: `GitHubStatusService`, `GitHubRepositoryDiscoveryStatus`, `StatusPageComposer`.

### Warte- und Abbruchverhalten

1. Die Discovery erzeugt keinen Hintergrundprozess und keinen persistenten Wartezustand. Der Browser- bzw. API-Request wartet synchron, bis die benötigten GitHub-Aufrufe entweder aus dem Cache beantwortet oder abgeschlossen bzw. fehlgeschlagen sind.
2. Das vorhandene `CancellationToken` der Endpunkte wird unverändert durch alle neuen Discovery- und Repository-Abrufe gereicht. Bricht der Client den Request ab, wird kein halbfertiger Discovery-Zustand dauerhaft gespeichert.
3. Bereits erfolgreich abgeschlossene einzelne Pages können wie bisher im In-Memory-Cache verbleiben. Ein späterer neuer `GET /` oder `GET /status.json` ist der wirksame Wiederaufnahmeweg: Er beginnt die Ermittlung erneut, nutzt vorhandene unverfallene bzw. revalidierbare Cache-Pages und führt fehlende Abrufe erneut aus.
4. Der Nutzer erfährt den Fortschritt nicht zwischenschrittweise; das entspricht dem bestehenden synchronen Seitenmodell. Erkennbare Endzustände sind daher nur erfolgreiche Anzeige, teilweise repository-bezogene Fehler oder der repository-übergreifende Discovery-Status nach Abschluss des Requests.

Beteiligte Klassen/Komponenten: `Program`, `GitHubStatusService`, `StatusPageComposer`.

### HTML- und JSON-Ausgabe

1. `GET /` ruft `GetRepositoryStatusOverviewAsync` auf und übergibt `overview.Repositories` sowie optional `overview.Discovery` an `StatusPageComposer.Render`.
2. `StatusPageComposer.Render` erhält einen optionalen zusätzlichen Parameter. Bei `null` bleibt das HTML unverändert.
3. Ist Discovery aktiv und liegt ein Fehler, Stale-Nutzung, Kappung oder ein leeres Ergebnis vor, rendert `RenderGitHubDiscovery` einen kompakten Abschnitt vor den repository-bezogenen GitHub-Sektionen. Fehler verwenden die vorhandene `err-card`; Kappung/Stale-Hinweise verwenden vorhandene Hinweis-/Warnmuster ohne neue Inline-Styles.
4. `GET /status.json` behält `gitHub` als Array der Repository-Stati. Nur wenn `overview.Discovery` nicht `null` ist, wird zusätzlich `gitHubDiscovery` serialisiert. Bei deaktivierter Discovery wird exakt die bisherige anonyme JSON-Form ohne dieses Feld zurückgegeben.
5. `gitHubDiscovery` ist rein informativ und read-only. Feldkonvention des neuen JSON-Objekts:

| Feld | Typ und Null-Semantik | Bedeutung / Einheit |
|------|-----------------------|---------------------|
| `mode` | `string`, nie `null` | `user-token` oder `public-owner`; kein leerer Wert. |
| `repositoryCount` | `int >= 0` | Anzahl der zusätzlich durch Discovery in die effektive Anzeige übernommenen Repositories nach Filterung, Deduplizierung gegen die explizite Liste und Kappung; `0` bedeutet konkret kein zusätzliches Repository, nicht „unbekannt“. |
| `isTruncated` | `bool` | `true`, wenn wegen positiver Obergrenze verwertbare zusätzliche Repositories weggelassen wurden; sonst `false`. |
| `maxRepositories` | `int?` | Positive konfigurierte Obergrenze; `null` bedeutet ausdrücklich unbegrenzt (Konfiguration `0`). |
| `usesStaleData` | `bool` | `true`, wenn mindestens eine Discovery-Page wegen eines aktuellen Fehlers aus einem früheren erfolgreichen Cache-Payload stammt. |
| `fetchedUtc` | ISO-8601-UTC-Zeitpunkt oder `null` | Konservativ ältester erfolgreicher Datenstand aller verwendeten Discovery-Pages (bei zeitlich gemischten frischen/stale Pages also der ungünstigste Wert); `null`, wenn noch nie eine Discovery-Page erfolgreich war. |
| `error` | `string?` | Verständlicher deutscher Fehler-/Konfigurationstext; `null` bedeutet keinen aktuellen Discovery-Fehler. Bei Stale-Nutzung kann trotz verwendeter Daten ein Fehler gesetzt sein. |
| `errorUtc` | ISO-8601-UTC-Zeitpunkt oder `null` | Zeitpunkt des letzten Discovery-Fehlers; `null`, wenn `error` `null` ist. |

Beteiligte Klassen/Komponenten: `Program`, `StatusPageComposer`, `GitHubRepositoryStatusOverview`, `GitHubRepositoryDiscoveryStatus`.

## Neue Klassen

| Klasse | Typ | Zweck |
|--------|-----|-------|
| `GitHubRepositoryStatusOverview` | Datenmodellklasse (public record) | Bündelt `IReadOnlyList<GitHubRepositoryStatus> Repositories` und `GitHubRepositoryDiscoveryStatus? Discovery` für Endpunkte, ohne das bestehende Repository-Statusmodell zu verändern. |
| `GitHubRepositoryDiscoveryStatus` | Datenmodellklasse (public record) | Repository-übergreifender Discovery-Status für HTML und additives JSON: `Mode`, `RepositoryCount`, `IsTruncated`, `MaxRepositories`, `UsesStaleData`, `FetchedUtc`, `Error`, `ErrorUtc`. |
| `GitHubDiscoveredRepositoryResponse` | internes Response-Modell | Typisierte Antwortzeile von `/user/repos` bzw. `/users/{owner}/repos` mit `full_name`, `fork`, `archived`, `private` sowie `created_at`, `updated_at`, `pushed_at` für deterministische Sortierung. |
| `DiscoveryMode` | interner Enum in `GitHubStatusService` | Unterscheidet `UserToken` und `PublicOwner` für URL-Aufbau und modusspezifische Fehlertexte. |
| `GitHubDiscoveryResult` | interner Hilfsrecord in `GitHubStatusService` | Transportiert die gemergte/rohe Discovery-Menge und den aggregierten Discovery-Status innerhalb des Services. |
| `GitHubDiscoveryTestWebApplicationFactory` | Testinfrastruktur-Klasse | `StatusWebApplicationFactory`-Erweiterung bzw. Hilfsfabrik, mit der Endpunkt-Tests `GitHubStatusService` hermetisch gegen einen Fake-`HttpMessageHandler` und kontrollierte GitHub-Konfiguration betreiben können. |

## Änderungen an bestehenden Klassen

### `GitHubOptions` (Konfigurationsklasse)

- **Neue Eigenschaften:** `AutoDiscover` (`bool`) — aktiviert die Repository-Discovery; Standard `false`.
- **Neue Eigenschaften:** `AutoDiscoverAffiliation` (`string`) — kommagetrennte GitHub-Affiliation für `/user/repos`; Standard `owner`.
- **Neue Eigenschaften:** `AutoDiscoverVisibility` (`string`) — `public`, `all` oder `private`; Standard `public`.
- **Neue Eigenschaften:** `AutoDiscoverSort` (`string`) — `created`, `updated`, `pushed` oder `full_name`; Standard `full_name`.
- **Neue Eigenschaften:** `AutoDiscoverSortDirection` (`string?`) — optional `asc`/`desc`; Standard `null` = GitHub-/Feature-Regel (`asc` bei `full_name`, sonst `desc`).
- **Neue Eigenschaften:** `AutoDiscoverMaxRepositories` (`int`) — maximale zusätzlich auto-erkannte Repositories; Standard `0` = unbegrenzt.
- **Neue Eigenschaften:** `AutoDiscoverIncludeArchived` (`bool`) — archivierte Repositories einbeziehen; Standard `false`.
- **Neue Eigenschaften:** `AutoDiscoverIncludeForks` (`bool`) — Forks einbeziehen; Standard `false`.
- **Neue Eigenschaften:** `AutoDiscoverPublicOwner` (`string?`) — Owner für den tokenlosen öffentlichen Fallback; Standard `null`.

### `GitHubStatusService` (Service)

- **Neue Methoden:** `GetRepositoryStatusOverviewAsync(CancellationToken)` — liefert `GitHubRepositoryStatusOverview` inklusive optionalem Discovery-Status.
- **Geänderte Methoden:** `GetRepositoryStatusesAsync(CancellationToken)` — Signatur und Rückgabe bleiben bestehen; intern delegiert sie an `GetRepositoryStatusOverviewAsync` und gibt nur `Repositories` zurück, damit bestehende Aufrufer unverändert bleiben.
- **Neue Methoden:** `ParseExplicitRepositories()` — zentrale, unveränderte Auswertung von `GitHub:Repositories` inklusive Warn-Log für ungültige Einträge.
- **Neue Methoden:** `DiscoverRepositoriesAsync(CancellationToken)` — validiert Modus/Konfiguration, paginiert Discovery-Endpunkte, filtert, dedupliziert, sortiert, kappt und erzeugt `GitHubDiscoveryResult`.
- **Neue Methoden:** `BuildDiscoveryRelativeUrl(DiscoveryMode, int)` — erzeugt die jeweilige Page-URL mit `per_page=100` und validierten Parametern.
- **Neue Methoden:** `ValidateDiscoveryConfiguration()` — prüft Discovery-Options, Tokenform und fallback-spezifische Kombinationen und liefert bei Fehlern einen verständlichen deutschen Statustext.
- **Neue Methoden:** `MergeRepositories(...)` — Union mit expliziten Einträgen zuerst und case-insensitiver Deduplizierung.
- **Neue Methoden:** `DescribeDiscoveryError(Exception, DiscoveryMode)` — modusabhängige deutsche Fehlererklärung für Discovery-Endpunkte; nutzt die bestehende `DescribeError`-Kategorisierung als Basis.
- **Geänderte Methoden:** `GetCachedJsonAsync<T>` — erhält eine interne Möglichkeit, discovery-spezifische Fehlertexte zu verwenden, ohne das Verhalten der drei bestehenden Repository-Endpunkte zu ändern.
- **Neue Events:** keine.
- **Neue Event-Handler:** keine.

### `StatusPageComposer` (HTML-Renderer)

- **Geänderte Methoden:** `Render(...)` — erhält am Ende einen optionalen Parameter `GitHubRepositoryDiscoveryStatus? discovery = null`; bestehende Aufrufe bleiben kompilier- und verhaltensgleich.
- **Neue Methoden:** `RenderGitHubDiscovery(StringBuilder, GitHubRepositoryDiscoveryStatus, DateTimeOffset)` — rendert bei Fehler, Stale-Nutzung, Kappung oder leerem Ergebnis einen repository-übergreifenden Discovery-Abschnitt mit vorhandenen CSS-Klassen.
- **Neue Events:** keine.
- **Neue Event-Handler:** keine.

### `Program` (Endpunkte)

- **Geänderte Endpunkte:** `GET /` — nutzt `GetRepositoryStatusOverviewAsync` und übergibt `Repositories` plus `Discovery` an `StatusPageComposer.Render`.
- **Geänderte Endpunkte:** `GET /status.json` — nutzt `GetRepositoryStatusOverviewAsync`; bei `Discovery=null` wird exakt die bisherige JSON-Form zurückgegeben, sonst zusätzlich `gitHubDiscovery`.
- **DI:** Keine neue Produktiv-DI-Registrierung erforderlich; `GitHubStatusService` bleibt der vorhandene typed HttpClient.

### `appsettings.json` (Konfigurationsdatei)

- Die neuen `GitHub`-Schlüssel werden mit ihren nicht aktivierenden Defaultwerten dokumentiert bzw. eingetragen; `AutoDiscover` bleibt `false`, `Token` und `AutoDiscoverPublicOwner` bleiben `null`.

### `server/README.md` und `docs/help/status-webseite/installation.md` (Dokumentation)

- Konfigurationstabellen um alle Discovery-Schlüssel ergänzen.
- Token-Scope-Hinweise verbindlich trennen: Für öffentliche Repositories genügt bei einem klassischen PAT `public_repo`; für private Repositories ist dort der breitere `repo`-Scope erforderlich. Empfohlen wird ein fine-grained PAT mit Repository-Zugriff auf die gewünschten Repositories: Für rein öffentliche Repositories genügt die automatisch enthaltene `Metadata:read`-Berechtigung; für private Repositories sind zusätzlich read-only `Issues`, `Pull requests` und `Contents` (für Releases) erforderlich.
- Sichtbarkeitshinweis ergänzen: Bei `AutoDiscoverVisibility=all` oder `private` sind Namen privater Repositories für alle berechtigten Status-Seiten-Nutzer der Rollen `Administration` und `Ueberwacher` sichtbar.
- Tokenlosen Fallback, Vorrang des Tokens, fehlende Unterstützung nicht-benutzerbezogener Tokens für `/user/repos`, Kappung und Fehler-/Stale-Anzeige verständlich dokumentieren.

### `GitHubStatusServiceTests` und Testinfrastruktur

- **Geänderte Hilfsmethoden:** `CreateSut` akzeptiert eine Konfigurations-Callback für `GitHubOptions`, damit Discovery-Optionen und Tokenformen gesetzt werden können.
- **Geänderte Hilfsmethoden:** `FakeHandler` zeichnet zusätzlich angefragte URIs und Header auf; `CallCount` bleibt bestehen.
- **Neue Hilfsmethoden:** JSON-Array-Erzeuger für Discovery-Repositories (`full_name`, `fork`, `archived`, `private`, Zeitstempel) und für die drei bestehenden Repository-Endpunkte.

## Datenbankmigrationen

Keine.

## Validierungsregeln

| Feld / Objekt | Regel | Fehlerfall |
|---------------|-------|------------|
| `GitHub:AutoDiscoverAffiliation` | Kommagetrennte, nichtleere Werte; jeder Wert muss `owner`, `collaborator` oder `organization_member` sein (case-insensitiv, normalisiert); kein `type`-Parameter wird zusätzlich im `/user/repos`-Modus verwendet | Ungültiger Wert → kein Discovery-HTTP-Aufruf; Discovery-Status mit verständlichem Konfigurationsfehler, explizite Repositories bleiben sichtbar. |
| `GitHub:AutoDiscoverVisibility` | Muss `public`, `all` oder `private` sein (case-insensitiv, normalisiert) | Ungültiger Wert → sichtbarer Konfigurationsfehler. |
| `GitHub:AutoDiscoverSort` | Muss `created`, `updated`, `pushed` oder `full_name` sein (case-insensitiv, normalisiert) | Ungültiger Wert → sichtbarer Konfigurationsfehler. |
| `GitHub:AutoDiscoverSortDirection` | Leer/`null` erlaubt; sonst `asc` oder `desc` (case-insensitiv, normalisiert) | Ungültiger Wert → sichtbarer Konfigurationsfehler. |
| `GitHub:AutoDiscoverMaxRepositories` | Muss `>= 0` sein; `0` bedeutet unbegrenzt | Negativer Wert → sichtbarer Konfigurationsfehler. |
| `GitHub:AutoDiscoverPublicOwner` | Wenn gesetzt: trimmbar, nicht leer, keine `/`, `?`, `#` oder Whitespace; GitHub-Login-nahe Zeichenfolge (Buchstaben/Ziffern/Bindestrich, kein führender/finaler Bindestrich, Länge maximal 39) | Ungültiger Wert → Fallback nicht aktiv; sichtbarer Konfigurationsfehler. |
| Tokenform für `/user/repos` | `ghs_` und `ghr_` werden als nicht-benutzerbezogen abgelehnt; andere Formen werden nicht präventiv bewertet | Bekannter ungeeigneter Präfix → kein HTTP-Aufruf; spezifischer Discovery-Fehler ohne Tokenwert. |
| Fallback-Kombination | Ohne Token ist `AutoDiscoverPublicOwner` erforderlich und `AutoDiscoverVisibility` muss `public` sein | Fehlender Owner oder private/all-Sichtbarkeit ohne Token → sichtbarer Konfigurationsfehler. |
| Discovery-Response-Zeile | `full_name` muss dem bestehenden `owner/repo`-Format von `GitHubRepositoryOptions.TryParse` entsprechen | Ungültige Zeile → Warn-Log und Überspringen dieser Zeile; gültige Zeilen bleiben nutzbar. |
| Discovery-Page | JSON muss ein Array liefern; bei HTTP-/JSON-/Timeout-Fehlern ohne verwertbaren stale Payload ist die Gesamt-Discovery unvollständig | Fehler → keine teilweise Auto-Menge; Discovery-Status mit Fehler, explizite Repositories bleiben sichtbar. |

## Konfigurationsänderungen

| Eintrag | Typ | Standardwert | Zweck |
|---------|-----|--------------|-------|
| `GitHub:AutoDiscover` | `bool` | `false` | Opt-in-Schalter für automatische Repository-Erkennung. |
| `GitHub:AutoDiscoverAffiliation` | `string` | `owner` | Einschränkung der `/user/repos`-Menge auf owner/collaborator/organization_member-Kombinationen. |
| `GitHub:AutoDiscoverVisibility` | `string` | `public` | Sichtbarkeitsfilter; verhindert standardmäßig die Anzeige privater Repository-Namen. |
| `GitHub:AutoDiscoverSort` | `string` | `full_name` | Primäres GitHub-/Discovery-Sortierfeld. |
| `GitHub:AutoDiscoverSortDirection` | `string?` | `null` | Optionale Sortierrichtung; `null` nutzt `asc` bei `full_name`, sonst `desc`. |
| `GitHub:AutoDiscoverMaxRepositories` | `int` | `0` | Obergrenze zusätzlich auto-erkannter Repositories; `0` = unbegrenzt. |
| `GitHub:AutoDiscoverIncludeArchived` | `bool` | `false` | Archivierte Repositories optional einbeziehen. |
| `GitHub:AutoDiscoverIncludeForks` | `bool` | `false` | Forks optional einbeziehen. |
| `GitHub:AutoDiscoverPublicOwner` | `string?` | `null` | Owner für tokenlose öffentliche Repository-Erkennung über `/users/{owner}/repos`. |

## Seiteneffekte und Risiken

- **GitHub-Rate-Limit:** Bei vielen erkannten Repositories steigt die Zahl der API-Abrufe deutlich (Discovery-Pages plus drei bisherige Endpunkte je effektivem Repository). Der TTL-/ETag-Cache begrenzt Folgeaufrufe; `AutoDiscoverMaxRepositories` ist die bewusste Betriebsbegrenzung. Der erste Abruf kann trotzdem viele Requests auslösen und in der Anzeige einzelne Repository-Fehler erzeugen.
- **Private Repository-Namen:** Bei `AutoDiscoverVisibility=all` oder `private` werden private Namen allen berechtigten Status-Seiten-Nutzern gezeigt. Der Default `public` minimiert dieses Risiko; die Dokumentation muss es ausdrücklich nennen.
- **Token-Rechte:** Dasselbe `GitHub:Token` wird bereits vom Update-Client mitverwendet. Die Discovery kann ein breiteres Leserecht erfordern; ein unzureichendes Token führt zu sichtbaren Discovery-/Repository-Fehlern, verändert aber den Update-Client nicht.
- **JSON-Vertrag:** Bei aktiver Discovery wird `gitHubDiscovery` zusätzlich ausgegeben. Das ist additiv und für typische JSON-Konsumenten kompatibel; bei deaktivierter Discovery bleibt die bisherige Form ohne dieses Feld erhalten. `gitHub` bleibt in beiden Fällen ein Array.
- **Reihenfolge/Duplikate:** Nur im Opt-in-Fall werden Duplikate zwischen expliziter Liste und Discovery entfernt sowie auto-erkannte Repositories nach expliziten einsortiert. Bei `AutoDiscover=false` bleibt auch eine etwaige doppelte explizite Konfiguration unverändert.
- **Konsistenz paginierter Daten:** GitHub liefert keine transaktionale Gesamtübersicht über alle Pages. Der Default `full_name` und lokale Tie-Breaker reduzieren Verschiebungen; bei gleichzeitigen Repository-Änderungen kann die Menge trotzdem vom idealen Zeitpunkt abweichen. Fehlerhafte unvollständige Pages werden nicht als scheinbar vollständige Menge angezeigt.
- **Tokenloser Fallback:** Der anonyme Endpunkt hat ein niedriges Rate-Limit und zeigt nur öffentliche Repositories. Das wird dokumentiert und im Fehlertext berücksichtigt; er ersetzt kein benutzerbezogenes Token.
- **Drittanbieter-Pakete:** Es ist kein neues NuGet-/Drittanbieter-Paket und keine Versionsänderung erforderlich; es besteht kein Copyleft-Lizenzrisiko.
- **Desktop-Plugin und GitHub-App-Reconciliation:** Diese Bereiche bleiben unverändert. Die dortigen Paginierungsimplementierungen werden nicht angefasst; es entstehen keine Seiteneffekte auf Aufgaben, Webhooks oder SCM-Arbeitsaufträge.
- **Querschnittsliste:** Es existiert kein `inventory/querschnitt.md`; nach Bestandsaufnahme liegt keine projektweite Konventionsänderung vor.

## Umsetzungsreihenfolge

1. **Discovery-Konfiguration in `GitHubOptions` und `appsettings.json` ergänzen**
   - Voraussetzungen: Keine.
   - Beschreibung: Alle neuen Options-Eigenschaften mit Defaults und XML-Dokumentation anlegen; nicht aktivierende Default-Einträge in `appsettings.json` ergänzen.

2. **Overview-/Discovery-Statusmodelle und Discovery-Response-Modell anlegen**
   - Voraussetzungen: Schritt 1.
   - Beschreibung: `GitHubRepositoryStatusOverview`, `GitHubRepositoryDiscoveryStatus`, internes `GitHubDiscoveredRepositoryResponse` und interne Hilfs-/Enum-Typen in der bestehenden Struktur ergänzen; keine öffentlichen JSON-Breaking-Changes.

3. **Discovery-Konfigurationsvalidierung und Modusauswahl implementieren**
   - Voraussetzungen: Schritte 1–2.
   - Beschreibung: Wertebereiche normalisieren/prüfen, Tokenpräfixe erkennen, Fallback-Kombinationen bewerten und verständliche deutsche Konfigurationsfehler erzeugen.

4. **Paginierte Discovery mit Cache, Filterung und Sortierung implementieren**
   - Voraussetzungen: Schritte 1–3; vorhandener `GetCachedJsonAsync`-Mechanismus.
   - Beschreibung: `BuildDiscoveryRelativeUrl`, Seitenschleife bis `<100`, per-Page-TTL/ETag/Stale-Nutzung, serverseitige Filter, `full_name`-Mapping, Deduplizierung, deterministische Sortierung und Kappung.

5. **Merge und bestehende Aggregation anschließen**
   - Voraussetzungen: Schritt 4.
   - Beschreibung: Explizite Repositories zuerst, Discovery ergänzend, case-insensitive Deduplizierung; `GetRepositoryStatusAsync` je effektivem Repository unverändert aufrufen; `GetRepositoryStatusesAsync` als kompatible Wrapper-Methode behalten.

6. **Discovery-Fehler und Stale-/Kappungsstatus transportieren**
   - Voraussetzungen: Schritte 4–5.
   - Beschreibung: `DescribeDiscoveryError` ergänzen, bekannte Tokenformen und 403/429 verständlich erklären, Stale-Nutzung und Kappung im Statusmodell setzen; explizite Repositories dürfen nie unterdrückt werden.

7. **HTML-Ausgabe erweitern**
   - Voraussetzungen: Schritte 2 und 6; vorhandene `StatusPageComposer`-Muster.
   - Beschreibung: Optionalen `discovery`-Parameter und `RenderGitHubDiscovery` implementieren; keine Inline-Styles, vorhandene Fehler-/Warnkarten wiederverwenden, bei `Discovery=null` keinerlei Markup-Änderung.

8. **Endpunkte `/` und `/status.json` umstellen**
   - Voraussetzungen: Schritte 5–7.
   - Beschreibung: `GetRepositoryStatusOverviewAsync` verwenden; HTML erhält Discovery, JSON behält bei deaktivierter Discovery exakt die bisherige Form und fügt bei aktiver Discovery `gitHubDiscovery` additiv hinzu.

9. **Dokumentation aktualisieren**
   - Voraussetzungen: Schritte 1–8, damit beschriebene Namen/Defaults final sind.
   - Beschreibung: `server/README.md` und `docs/help/status-webseite/installation.md` um Konfiguration, Sichtbarkeit, Token-Scopes, Fallback, Fehlerverhalten und Rate-Limit-Hinweise ergänzen.

10. **Unit- und Composer-Tests ergänzen/anpassen**
    - Voraussetzungen: Schritte 1–8.
    - Beschreibung: `GitHubStatusServiceTests` und `StatusPageComposerTests` um Discovery-, Merge-, Cache-, Fehler-, Fallback-, Kappungs- und Kompatibilitätsfälle erweitern.

11. **Hermetische Endpunkt-Tests ergänzen**
    - Voraussetzungen: Schritte 1–8.
    - Beschreibung: Zuerst die Testinfrastruktur für kontrollierte GitHub-HTTP-Antworten schaffen und danach Endpunkt-Tests für `/`/`/status.json` inklusive Authentifizierung, JSON-Vertrag und HTML-Sichtbarkeit ergänzen.

12. **Vollständige Verifikation**
    - Voraussetzungen: Schritte 1–11; .NET-Desktop-Workload.
    - Beschreibung: Vollständigen Debug-Build ohne `--no-build` ausführen, anschließend die regulären Testsuiten mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` synchron im Vordergrund laufen lassen und `dotnet format Softwareschmiede.slnx --verify-no-changes` prüfen.

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `CreateSut(..., Action<GitHubOptions>? configureGitHub)` | `GitHubStatusServiceTests` | Ermöglicht token-/discovery-spezifische Options ohne die bestehenden Default-Tests zu verändern. |
| `DiscoveryRepoJson(...)` | `GitHubStatusServiceTests` | Erzeugt kontrollierte `/user/repos`- bzw. Fallback-JSON-Zeilen inklusive Fork/Archive/Private/Zeitstempeln. |
| `RecordedRequests` im `FakeHandler` | `GitHubStatusServiceTests` | Prüft aufgerufene Pfade, Query-Parameter und `If-None-Match`. |
| `GetRepositoryStatusesAsync_AutoDiscoverDisabled_DoesNotCallDiscoveryAndPreservesExplicitBehavior` | `GitHubStatusServiceTests` | Bei `AutoDiscover=false` werden keine `/user/repos`- oder `/users/.../repos`-Aufrufe ausgeführt; explizite Reihenfolge/Duplikate und drei Endpunkte je Repository bleiben unverändert. |
| `GetRepositoryStatusOverviewAsync_TokenDiscovery_PaginatesAllPages` | `GitHubStatusServiceTests` | Zwei volle/teilweise Pages werden mit `per_page=100` und aufsteigender `page` abgerufen, bis eine Seite `<100` liefert. |
| `GetRepositoryStatusOverviewAsync_TokenDiscovery_UsesConfiguredQueryParameters` | `GitHubStatusServiceTests` | `affiliation`, `visibility`, `sort`, aufgelöste `direction` und `per_page=100` stecken in der `/user/repos`-URL. |
| `GetRepositoryStatusOverviewAsync_DefaultFilters_ExcludesArchivedForksAndPrivate` | `GitHubStatusServiceTests` | Standardfilterung blendet Archive, Forks und private Repositories auch dann aus, wenn die API sie liefert. |
| `GetRepositoryStatusOverviewAsync_IncludeArchivedAndForks_IncludesThem` | `GitHubStatusServiceTests` | Die beiden Opt-in-Filter zeigen archivierte Repositories bzw. Forks. |
| `GetRepositoryStatusOverviewAsync_VisibilityAll_IncludesPrivateRepositories` | `GitHubStatusServiceTests` | Private Repositories erscheinen bei bewusster Konfiguration `all` zusammen mit öffentlichen. |
| `GetRepositoryStatusOverviewAsync_VisibilityPrivate_IncludesOnlyPrivateRepositories` | `GitHubStatusServiceTests` | Bei `AutoDiscoverVisibility=private` werden ausschließlich private Repositories übernommen; öffentliche Einträge derselben API-Antwort bleiben nachweislich ausgeschlossen (positiver Einzeltest für `private`). |
| `GetRepositoryStatusOverviewAsync_TokenDiscovery_ContinuesPastExactlyFullPage` | `GitHubStatusServiceTests` | Grenzfall Paginierung: Eine exakt volle Seite mit 100 Einträgen darf nicht vorzeitig enden — es muss eine weitere Anfrage für `page=2` erfolgen; erst die leere (0 Einträge) oder partiell gefüllte Abschlussseite beendet die Paginierung. Beide Varianten (leere Abschlussseite, partielle Abschlussseite) werden belegt. |
| `GetRepositoryStatusOverviewAsync_SortAndDirectionMatrix_AcceptsAllValidValues` | `GitHubStatusServiceTests` | Parametrisierter Theory-Test über alle gültigen `sort`-Werte (`created`, `updated`, `pushed`, `full_name`) × `direction`-Werte (`asc`, `desc`, ungesetzt): jeweils korrekte URL-Parameter, kein Konfigurationsfehler, korrekte Auflösung der Default-Richtung (`asc` bei `full_name`, sonst `desc`). |
| `GetRepositoryStatusOverviewAsync_DiscoverySort_UsesFullNameTieBreaker` | `GitHubStatusServiceTests` | Bei gleichem Sortierschlüssel (z. B. identischem `updated_at`) entscheidet `full_name` als Tie-Breaker; wiederholte Aufrufe mit unterschiedlicher API-Reihenfolge liefern dieselbe Endreihenfolge (deterministische Endreihenfolge nach expliziten Einträgen). |
| `GetRepositoryStatusOverviewAsync_DiscoveryRevalidation_SendsIfNoneMatchAndUses304Payload` | `GitHubStatusServiceTests` | ETag-/Revalidierungsnachweis: Nach TTL-Ablauf wird für eine `/user/repos`- oder Fallback-Page `If-None-Match` mit dem ursprünglichen ETag gesendet (Assertion über `RecordedRequests`-Header); bei HTTP 304 wird der vorhandene Cache-Payload ohne neue Discoverability-Lücke verwendet — die Repositories bleiben vollständig sichtbar, `UsesStaleData` bleibt `false`, `Error` bleibt `null`. |
| `GetRepositoryStatusOverviewAsync_InvalidPublicOwner_ReturnsConfigurationErrorWithoutHttp` | `GitHubStatusServiceTests` | Formal ungültiger `AutoDiscoverPublicOwner` (z. B. mit `/`, Leerzeichen, führendem/finalem Bindestrich oder >39 Zeichen): kein HTTP-Aufruf, sichtbarer Konfigurationsfehler im Discovery-Status, explizite Repositories werden weiter normal aggregiert. |
| `GetRepositoryStatusOverviewAsync_MixedFreshAndStalePages_UsesOldestFetchedUtc` | `GitHubStatusServiceTests` | Zeitlich gemischte Pages: Eine Page frisch revalidiert, eine andere stale — Ergebnis nutzt beide, `UsesStaleData=true` und `FetchedUtc` entspricht dem ältesten (stale) Datenstand, nicht dem frischeren. |
| `GetRepositoryStatusOverviewAsync_Merge_ExplicitFirstAndDeduplicatesCaseInsensitive` | `GitHubStatusServiceTests` | Explizite Einträge stehen zuerst; `Owner/Repo` und `owner/repo` werden nicht doppelt verarbeitet. |
| `GetRepositoryStatusOverviewAsync_MissingTokenWithoutFallback_ReturnsVisibleConfigurationError` | `GitHubStatusServiceTests` | Kein HTTP-Aufruf; Discovery-Status enthält Konfigurationsfehler; explizite Repositories werden trotzdem aggregiert. |
| `GetRepositoryStatusOverviewAsync_PublicOwnerFallback_UsesUsersEndpoint` | `GitHubStatusServiceTests` | Ohne Token und mit gültigem Owner wird `/users/{owner}/repos?type=owner...` paginiert; `Mode="public-owner"`. |
| `GetRepositoryStatusOverviewAsync_PublicOwnerFallback_RejectsPrivateVisibility` | `GitHubStatusServiceTests` | `visibility=all`/`private` ohne Token erzeugt einen verständlichen Konfigurationsfehler statt still unvollständiger Daten. |
| `GetRepositoryStatusOverviewAsync_InstallationTokenPrefix_ReturnsSpecificErrorWithoutHttp` | `GitHubStatusServiceTests` | `ghs_`/`ghr_` erzeugen einen spezifischen benutzerbezogenen Tokenhinweis und keinen HTTP-Aufruf. |
| `GetRepositoryStatusOverviewAsync_DiscoveryForbidden_ContainsUserTokenHint` | `GitHubStatusServiceTests` | 403/429 in `/user/repos` enthält einen verständlichen Hinweis auf benutzerbezogene Tokens bzw. Rate-Limit. |
| `GetRepositoryStatusOverviewAsync_DiscoveryFailureWithoutStale_DoesNotShowPartialAutoRepositories` | `GitHubStatusServiceTests` | Erfolgreiche erste Page plus fehlerhafte zweite Page ohne Stale erzeugt keine halbe Auto-Menge; explizite Repositories bleiben sichtbar. |
| `GetRepositoryStatusOverviewAsync_DiscoveryFailureWithStale_UsesStaleAndReportsError` | `GitHubStatusServiceTests` | Ein alter Page-Payload wird weiterverwendet; `UsesStaleData=true`, `Error`/`ErrorUtc` sind gesetzt. |
| `GetRepositoryStatusOverviewAsync_DiscoveryWithinTtl_UsesCachedPages` | `GitHubStatusServiceTests` | Wiederholte Statusaufrufe innerhalb der TTL verursachen keine neuen Discovery-HTTP-Aufrufe. |
| `GetRepositoryStatusOverviewAsync_MaxRepositories_TruncatesAndReportsStatus` | `GitHubStatusServiceTests` | Positive Obergrenze begrenzt nur zusätzliche Auto-Repositories und setzt `IsTruncated`/`MaxRepositories`. |
| `GetRepositoryStatusOverviewAsync_InvalidDiscoveryOptions_ReturnConfigurationErrorWithoutHttp` | `GitHubStatusServiceTests` | Ungültige `affiliation`/`visibility`/`sort`/`direction`/negative Obergrenze erzeugen jeweils keinen HTTP-Aufruf und einen klaren Fehler. |
| `GetRepositoryStatusOverviewAsync_InvalidDiscoveredFullName_SkipsOnlyThatEntry` | `GitHubStatusServiceTests` | Ungültige API-Zeilen werden übersprungen, gültige Zeilen bleiben nutzbar. |
| `Render_GitHubDiscoveryError_ShowsGlobalErrorCard` | `StatusPageComposerTests` | Discovery-Fehler erscheinen als repository-übergreifende Fehlerkarte mit Zeitpunkt und Reload-Link. |
| `Render_GitHubDiscoveryTruncated_ShowsWarning` | `StatusPageComposerTests` | Kappung wird verständlich als Hinweis gerendert. |
| `Render_GitHubDiscoveryEmpty_ShowsExplanation` | `StatusPageComposerTests` | Ein erfolgreiches, aber leeres Discovery-Ergebnis erzeugt einen erklärenden statt still leeren Zustand. |
| `Render_NoDiscovery_DoesNotRenderDiscoverySection` | `StatusPageComposerTests` | Ohne Discovery-Objekt bleibt das bisherige HTML ohne Discovery-Abschnitt. |
| `CreateGitHubDiscoveryFactory(...)` | `GitHubDiscoveryTestWebApplicationFactory` | Hermetische Serverfabrik mit Fake-GitHub-Handler, kontrollierten `GitHub:*`-Settings und bestehender Auth-/Datenbankisolation. |
| `StatusJson_AutoDiscoverDisabled_KeepsLegacyJsonShape` | `GitHubDiscoveryEndpointTests` | Bei deaktivierter Discovery existiert kein `gitHubDiscovery`-Feld; `gitHub` bleibt ein Array. |
| `StatusEndpoints_TokenDiscovery_ShowDiscoveredRepositoriesInHtmlAndJson` | `GitHubDiscoveryEndpointTests` | Authentifizierter Happy Path vom `GET` bis zur sichtbaren Repository-Liste in HTML und `status.json`. |
| `StatusEndpoints_DiscoveryConfigurationError_ShowsErrorAndKeepsExplicitRepository` | `GitHubDiscoveryEndpointTests` | Fehlendes Token ohne Fallback erzeugt sichtbaren Fehler in HTML/`gitHubDiscovery`; explizites Repository bleibt in `gitHub`. |
| `StatusEndpoints_PublicOwnerFallback_ShowsPublicOwnerRepositories` | `GitHubDiscoveryEndpointTests` | Tokenloser Fallback ist endpunktübergreifend sichtbar und nutzt den `public-owner`-Modus. |
| `StatusEndpoints_VisibilityConfiguration_ControlsPrivateRepositoryVisibilityInHtmlAndJson` | `GitHubDiscoveryEndpointTests` | Sichtbarkeitsregeln endpunktbezogen: Fake-Handler liefert ein öffentliches und ein privates Repository. Setup-Variante A (Default `public`): Das private Repository erscheint weder in HTML noch im `gitHub`-Array. Setup-Variante B (`AutoDiscoverVisibility=private`): Nur das private Repository erscheint in HTML und JSON, das öffentliche nicht. Belegt die datenschutzrelevante Wirkung der Konfiguration am realen Serialisierungs- und Renderweg. |
| `StatusEndpoints_DiscoveryForbidden_ShowsUnderstandableErrorWithoutTokenLeak` | `GitHubDiscoveryEndpointTests` | Fake-Handler antwortet auf `/user/repos` mit HTTP 403. Assertions: HTML enthält eine verständliche Fehlerkarte mit Hinweis auf benutzerbezogenes Token; `gitHubDiscovery.error` ist gesetzt; weder HTML noch JSON enthalten den konfigurierten Tokenwert (explizite negative Assertion auf den Token-String); ein konfiguriertes explizites Repository bleibt sichtbar. |
| `StatusEndpoints_TruncatedDiscovery_ShowsIsTruncatedInHtmlAndJson` | `GitHubDiscoveryEndpointTests` | Setup: `AutoDiscoverMaxRepositories=1`, Fake-Handler liefert zwei nicht-konfigurierte Repositories. Assertions: Genau ein zusätzliches Repository erscheint in HTML und `gitHub`; `gitHubDiscovery.isTruncated` ist `true`, `maxRepositories` ist `1`; HTML enthält den Kappungshinweis. |
| `StatusEndpoints_StaleDiscovery_ShowsUsesStaleDataInHtmlAndJson` | `GitHubDiscoveryEndpointTests` | Setup: `CacheTtlSeconds=0` bzw. minimale TTL in der Testfabrik; erster Endpunktaufruf erfolgreich (befüllt Cache), danach schaltet der Fake-Handler auf HTTP 500 um, zweiter Endpunktaufruf. Assertions: Discovery-Repositories bleiben sichtbar; `gitHubDiscovery.usesStaleData` ist `true` und `error`/`errorUtc` gesetzt; HTML enthält den Stale-/Fehlerhinweis mit Zeitpunkt. |
| `GitHubDiscoveryLiveProtocolTests` (Testklasse, opt-in) | `GitHubDiscoveryLiveProtocolTests` | Externe Protokollabnahme gegen die echte GitHub-API. Alle Methoden sind mit einer Skip-Bedingung versehen und laufen nur, wenn die Umgebungsvariable `STATUSSERVER_GITHUB_LIVE_TEST_TOKEN` (benutzerbezogenes PAT) gesetzt ist; ohne die Variable melden sie sauber „Skipped" und sind im regulären Lauf wirkungslos. Details siehe Abschnitt „Externe Protokollabnahme". |
| `LiveProtocol_UserRepos_ResponseShapeContainsRequiredFields` | `GitHubDiscoveryLiveProtocolTests` | Echter `GET /user/repos?per_page=100&page=1`: Jede Zeile enthält die Felder `full_name`, `fork`, `archived`, `private` mit den erwarteten JSON-Typen — belegt die Vertragswirklichkeit des Response-Modells. |
| `LiveProtocol_UserRepos_EtagRevalidation_Returns304` | `GitHubDiscoveryLiveProtocolTests` | Zweiter Aufruf derselben URL mit dem beim ersten Aufruf empfangenen ETag als `If-None-Match` liefert HTTP 304 — belegt, dass der geplante Cache-/Revalidierungsmechanismus mit der echten API funktioniert. |
| `LiveProtocol_UserRepos_InvalidToken_Returns401Or403` | `GitHubDiscoveryLiveProtocolTests` | Aufruf mit nachweislich ungültigem Token liefert 401/403 — belegt die Fehlerkategorie, auf der die discovery-spezifischen Fehlertexte aufbauen. |
| `LiveProtocol_PublicOwnerRepos_ResponseShapeAndPagination` | `GitHubDiscoveryLiveProtocolTests` | Tokenloser Aufruf von `/users/{owner}/repos` gegen einen bekannten öffentlichen Owner (Owner aus Umgebungsvariable `STATUSSERVER_GITHUB_LIVE_TEST_OWNER`): Response-Shape und `type=owner`-Parameter werden von der echten API akzeptiert. |

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `GitHubStatusServiceTests` (alle bestehenden Methoden) | `CreateSut` und `FakeHandler` werden erweitert; bestehende Assertions bleiben fachlich gültig, weil `AutoDiscover=false` der Default ist und `GetRepositoryStatusesAsync` als Wrapper erhalten bleibt. |
| `StatusPageComposerTests` | Der neue optionale Render-Parameter erfordert keine Änderung bestehender Aufrufe; bestehende Tests bleiben als Regression für `discovery=null` relevant. |
| `StatusRelayRoundtripTests` | Keine fachliche Anpassung geplant; sie dienen als Regression, dass `/status.json` bei deaktivierter Discovery unverändert bleibt. |

### E2E-Tests (primärer Funktionsnachweis)

Dieses Feature betrifft keine Desktop-/WPF-Benutzerinteraktion und keine Dialoge, Overlays oder Panels. Daher sind FlaUI- und geometrische BoundingBox-Assertions nicht anwendbar. Der tatsächlich sichtbare Benutzerfluss ist der authentifizierte Aufruf der server-gerenderten Status-Webseite und des maschinellen Endpunkts; dafür werden hermetische Endpunkt-zu-Endpunkt-Tests mit `WebApplicationFactory` geplant, die echte HTTP-Anfragen durch die produktive Endpunktpipeline senden.

| Priorität | Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium | Warum E2E nötig ist |
|-----------|----------|------------------------|-------------------------------|---------------------|
| Pflicht | Token-Discovery-Happy-Path: explizites Repository + zwei auto-erkannte Repositories werden in HTML und JSON sichtbar | `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubDiscoveryEndpointTests.cs` | Vom `GET /` bzw. `GET /status.json` über Discovery, Merge und bestehende Aggregation bis zur sichtbaren Anzeige | Unit-Tests prüfen nur Service-Logik; erst dieser Test belegt die produktive Endpunktverdrahtung und Serialisierung. |
| Pflicht | Discovery-Konfigurationsfehler ohne Token: explizites Repository bleibt sichtbar, globaler Fehler erscheint | `GitHubDiscoveryEndpointTests` | Fehlerbehandlung und nicht-leere irreführende Anzeige | Der Fehler muss im tatsächlichen HTML- und JSON-Vertrag nachgewiesen werden. |
| Pflicht | Deaktivierte Discovery: keine neuen GitHub-Aufrufe, kein `gitHubDiscovery`, bisherige JSON-Form | `GitHubDiscoveryEndpointTests` | Exakte Kompatibilität bestehender Deployments | Die externe Schnittstelle kann nur auf Endpunktebene verlässlich geprüft werden. |
| Pflicht | Tokenloser Fallback über `AutoDiscoverPublicOwner` | `GitHubDiscoveryEndpointTests` | Öffentliche Owner-Repositories erscheinen ohne Token; Modus ist `public-owner` | Der Fallback ist ein eigenständiger systemweiter Betriebsmodus und soll nicht nur intern getestet werden. |
| Pflicht | Kappung in HTML und JSON: `AutoDiscoverMaxRepositories=1` bei zwei erkennbaren Repositories | `GitHubDiscoveryEndpointTests.StatusEndpoints_TruncatedDiscovery_ShowsIsTruncatedInHtmlAndJson` | `isTruncated=true`/`maxRepositories` in JSON, Kappungshinweis in HTML, genau ein zusätzliches Repository sichtbar | Sichtbare Diagnoseinformationen sollen nicht nur als interne Felder existieren; der Nachweis gehört auf Endpunktebene, weil er den realen Serialisierungs- und Renderweg betrifft. |
| Pflicht | Stale-Nutzung in HTML und JSON: erfolgreicher Erstaufruf, dann GitHub-Fehler bei abgelaufener TTL | `GitHubDiscoveryEndpointTests.StatusEndpoints_StaleDiscovery_ShowsUsesStaleDataInHtmlAndJson` | `usesStaleData=true` und `error`/`errorUtc` in JSON, Stale-/Fehlerhinweis mit Zeitpunkt in HTML, Repositories bleiben sichtbar | Der Stale-Pfad entsteht erst aus dem Zusammenspiel von Cache, TTL und Fehlerbehandlung über zwei aufeinanderfolgende HTTP-Requests — nur auf Endpunktebene realistisch nachweisbar. |
| Pflicht | Private Sichtbarkeit nach Konfiguration: Default `public` blendet private Repositories aus, `private` zeigt ausschließlich private | `GitHubDiscoveryEndpointTests.StatusEndpoints_VisibilityConfiguration_ControlsPrivateRepositoryVisibilityInHtmlAndJson` | Datenschutzrelevante Sichtbarkeitsregeln in HTML und `status.json` | Die Wirkung der Konfiguration ist ein sicherheitsrelevanter, anwendersichtbarer Vertrag und muss am realen Render-/Serialisierungsweg belegt werden. |
| Pflicht | 403 bei `/user/repos` (nicht-benutzerbezogenes/unzureichendes Token): verständliche Fehleranzeige ohne Token-Leak | `GitHubDiscoveryEndpointTests.StatusEndpoints_DiscoveryForbidden_ShowsUnderstandableErrorWithoutTokenLeak` | Fehler führt nicht zu still leerer Anzeige; kein Tokenwert in HTML/JSON; explizite Repositories bleiben sichtbar | Der Fehlerfall ist für Anwender sichtbar und sicherheitsrelevant (Token-Vertraulichkeit); beides kann nur endpunktbezogen geprüft werden. |

Bestehende E2E-/Endpunkttests müssen nicht angepasst werden: `StatusRelayRoundtripTests` konfiguriert keine GitHub-Repositories und bleibt eine Kompatibilitätsabsicherung des deaktivierten Falls.

### Externe Protokollabnahme (echte GitHub-API)

Die bisherigen Tests sind vollständig hermetisch (Fake-`HttpMessageHandler`) und prüfen nicht die Vertragswirklichkeit der echten GitHub-REST-API. Umgebungsrealistische Abnahme in zwei Stufen:

1. **Opt-in Live-Protokolltests** `GitHubDiscoveryLiveProtocolTests` (Bestandteil von `Softwareschmiede.StatusServer.Tests`): Jede Methode prüft zu Beginn, ob `STATUSSERVER_GITHUB_LIVE_TEST_TOKEN` gesetzt ist; ohne die Variable wird sauber übersprungen (`Skip`-Bedingung, kein Fehler). Im regulären CI-/Sandbox-Lauf sind diese Tests damit wirkungslos und erzeugen keine Netzwerkabhängigkeit. Mit gesetzter Variable führen sie echte HTTPS-Aufrufe gegen `api.github.com` aus und belegen: Response-Shape (`full_name`, `fork`, `archived`, `private` vorhanden und typkorrekt), ETag/`If-None-Match`/304-Revalidierung, Fehlerverhalten bei ungültigem Token sowie die Akzeptanz des tokenlosen `/users/{owner}/repos`-Endpunkts inklusive `type=owner`. Der Test verbraucht bewusst nur wenige Requests (eine Page je Endpunkt), um das Rate-Limit zu schonen; der Tokenwert wird weder geloggt noch in Assertions ausgegeben.
2. **Dokumentierte manuelle Abnahme** als Bestandteil der Umsetzungsverifikation: Die Dokumentation im Feature-Verzeichnis (bzw. der Abschlussbericht der Implementierung) beschreibt die einmalige manuelle Abnahme durch den Anwender oder die ausführende Person: lokaler StatusServer-Start mit realem PAT und `AutoDiscover=true` gegen den eigenen GitHub-Account (reale Seed-Daten mit bekannten Randwerten: mindestens ein Fork, ein archiviertes und — bei vorhandenem `repo`-Scope — ein privates Repository), Sichtprüfung von `/` und `/status.json` hinsichtlich Filterung, Fehleranzeige bei absichtlich ungültigem Token und `gitHubDiscovery`-Feldinhalten. Ergebnis und Datum werden im Abschlussbericht festgehalten.

Begründung der Alternative zu einem festen CI-Protokolltest: Ein dauerhaft laufender Echttest ist nicht möglich, weil er ein geheimes PAT im CI, Rate-Limit-Budget und externe Netzwerkverfügbarkeit voraussetzen würde; Flakiness durch GitHub-Ausfälle würde den CI destabilisieren. Die Kombination aus opt-in automatisiertem Live-Test und dokumentierter manueller Abnahme ist die maximale realistische Form der Protokollabnahme in dieser Umgebung.

## Akzeptanzszenarien

| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
|---|----------|----------|------------------|----------|-------------------|----------|
| 1 | Happy Path token-basierte Discovery | Authentifizierter Aufruf von `GET /` oder `GET /status.json` | `AutoDiscover=true`, benutzerbezogenes Token gesetzt, ein explizites Repository konfiguriert, keine auto-erkannten Objekte persistent vorhanden | Discovery lädt alle `/user/repos`-Pages, filtert Archive/Forks/private nach Defaults, dedupliziert gegen die explizite Liste, merged explizit zuerst und aggregiert je Repository PRs/Releases/Issues | HTML zeigt explizites und auto-erkannte Repositories in deterministischer Reihenfolge; `gitHub` enthält dieselben Repository-Stati; `gitHubDiscovery` meldet `mode=user-token` ohne Fehler | `GitHubDiscoveryEndpointTests.StatusEndpoints_TokenDiscovery_ShowDiscoveredRepositoriesInHtmlAndJson`; Service-Unit-Tests |
| 2 | Deaktivierte Discovery | Authentifizierter Aufruf von `GET /status.json` | `AutoDiscover=false` oder Option nicht vorhanden; nur explizite Repositories konfiguriert | Kein Discovery-HTTP-Aufruf; bestehende Repository-Endpunkte laufen wie bisher | JSON besitzt kein `gitHubDiscovery`-Feld; HTML besitzt keinen Discovery-Abschnitt; Reihenfolge und Verhalten entsprechen dem Bestand | `GitHubDiscoveryEndpointTests.StatusJson_AutoDiscoverDisabled_KeepsLegacyJsonShape`; bestehende Regressionstests |
| 3 | Fehlendes Token ohne Fallback | Authentifizierter Aufruf von `GET /` | `AutoDiscover=true`, kein Token, kein `AutoDiscoverPublicOwner`; explizites Repository konfiguriert | Konfigurationsvalidierung stoppt Discovery vor HTTP; explizite Liste wird weiter verarbeitet | Explizites Repository erscheint normal; zusätzlich erklärt ein Discovery-Fehler die fehlende Konfiguration mit Zeitpunkt; `gitHubDiscovery.error` ist gesetzt | `GitHubDiscoveryEndpointTests.StatusEndpoints_DiscoveryConfigurationError_ShowsErrorAndKeepsExplicitRepository` |
| 4 | Tokenloser öffentlicher Fallback | Authentifizierter Aufruf von `GET /` | `AutoDiscover=true`, kein Token, gültiger `AutoDiscoverPublicOwner`, `visibility=public` | Discovery verwendet `GET /users/{owner}/repos` vollständig paginiert, filtert serverseitig und nutzt nur öffentliche Owner-Repositories | Öffentliche Repositories erscheinen ohne Token; `gitHubDiscovery.mode=public-owner`; keine privaten Daten werden erwartet oder angezeigt | `GitHubDiscoveryEndpointTests.StatusEndpoints_PublicOwnerFallback_ShowsPublicOwnerRepositories` |
| 5 | Nicht-benutzerbezogenes Token | Authentifizierter Aufruf von `GET /` | `AutoDiscover=true`, `GitHub:Token` beginnt mit `ghs_` oder GitHub lehnt `/user/repos` mit 403 ab | Bekannter Präfix erzeugt sofortigen Konfigurationsfehler; unbekannte Formen erhalten nach HTTP-Fehler einen discovery-spezifischen erklärten 403/429-Text | Verständlicher Hinweis, dass ein benutzerbezogenes PAT erforderlich ist und Installations-/Refresh-Tokens nicht geeignet sind; kein Tokenwert wird angezeigt; explizite Repositories bleiben sichtbar | `GitHubDiscoveryEndpointTests.StatusEndpoints_DiscoveryForbidden_ShowsUnderstandableErrorWithoutTokenLeak`; Service-Unit-Tests |
| 6 | Stale-Discovery nach früherem Erfolg | Erneuter Aufruf nach Ablauf der TTL | Eine Discovery-Page war früher erfolgreich gecacht; GitHub liefert nun HTTP 500 oder Netzwerkfehler | `GetCachedJsonAsync` nutzt den alten Payload als stale Daten; Discovery merged weiter, markiert aber `UsesStaleData` und `ErrorUtc` | Auto-Repositories bleiben sichtbar, zusätzlich wird erkennbar, dass die Discovery-Daten veraltet/fehlerbehaftet sind; Reload-Link ist vorhanden | `GitHubDiscoveryEndpointTests.StatusEndpoints_StaleDiscovery_ShowsUsesStaleDataInHtmlAndJson`; Service-Unit-Test `...DiscoveryFailureWithStale...` |
| 7 | Kappung der Discovery | Authentifizierter Aufruf von `GET /` | `AutoDiscoverMaxRepositories=1`, zwei zusätzlich erkennbare Repositories | Discovery vollständig paginiert, filtert und sortiert, kappt erst danach auf ein zusätzliches Repository | Nur das deterministisch erste zusätzliche Repository erscheint; HTML/JSON melden die Kappung über `isTruncated` und `maxRepositories` | `GitHubDiscoveryEndpointTests.StatusEndpoints_TruncatedDiscovery_ShowsIsTruncatedInHtmlAndJson`; Service-Unit-Test `...MaxRepositories_TruncatesAndReportsStatus` |
| 8 | Private Sichtbarkeit nach Konfiguration | Authentifizierter Aufruf von `GET /` und `GET /status.json` | `AutoDiscover=true`, Token gesetzt; API liefert ein öffentliches und ein privates Repository; einmal Default `public`, einmal `private` konfiguriert | Discovery filtert serverseitig nach der effektiven Sichtbarkeit | Bei `public` erscheint nur das öffentliche Repository in HTML und `gitHub`; bei `private` erscheint ausschließlich das private — die Konfiguration wirkt nachweislich auf beide Ausgabewege | `GitHubDiscoveryEndpointTests.StatusEndpoints_VisibilityConfiguration_ControlsPrivateRepositoryVisibilityInHtmlAndJson` |
| 9 | ETag-Revalidierung ohne Datenlücke | Erneuter Aufruf nach TTL-Ablauf bei unveränderten GitHub-Daten | Discovery-Pages wurden früher mit ETag gecacht; GitHub-Daten unverändert | `If-None-Match` wird gesendet; GitHub antwortet 304; Cache-Payload wird ohne neuen Download-Körper weiterverwendet | Repositories bleiben lückenlos sichtbar; `usesStaleData=false`, kein Fehler; Rate-Limit wird geschont | Service-Unit-Test `...DiscoveryRevalidation_SendsIfNoneMatchAndUses304Payload`; Live-Protokolltest `LiveProtocol_UserRepos_EtagRevalidation_Returns304` |
| 10 | Discovery-Fehler ohne verwertbare Daten | Authentifizierter Aufruf von `GET /` | Keine erfolgreiche Discovery im Cache; erste oder zweite Page schlägt ohne stale Payload fehl; explizites Repository konfiguriert | Discovery verwirft unvollständige Auto-Pages und verarbeitet nur die explizite Liste | Keine scheinbar vollständige, aber halbe Auto-Menge; Discovery-Fehler ist sichtbar; explizites Repository bleibt vollständig sichtbar | Service-Unit-Test `...DoesNotShowPartialAutoRepositories`; Endpunkt-Fehlerfall |

## Offene Punkte

Keine.
