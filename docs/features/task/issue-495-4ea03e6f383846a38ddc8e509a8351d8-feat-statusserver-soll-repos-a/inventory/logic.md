# Logik-Bestand

## `GitHubStatusService`
Datei: `server/Softwareschmiede.StatusServer/GitHub/GitHubStatusService.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GitHubStatusService(HttpClient, IOptions<StatusServerOptions>, TimeProvider, ILogger<GitHubStatusService>)` | `public` | Initialisiert den Dienst und setzt die Cache-TTL auf `max(5, GitHub.CacheTtlSeconds)` Sekunden (Zeilen 61–77). |
| `GetRepositoryStatusesAsync(CancellationToken)` | `public` | Iteriert ausschließlich `_options.GitHub.Repositories` in konfigurierter Reihenfolge, parst jeden Eintrag mit `GitHubRepositoryOptions.TryParse`, überspringt ungültige Werte mit Warn-Log und ruft je gültigem Repository `GetRepositoryStatusAsync` auf (Zeilen 82–97). Es gibt keine Discovery, Deduplizierung oder Merge-Semantik, weil nur eine explizite Liste existiert. |
| `GetRepositoryStatusAsync(GitHubRepositoryOptions, CancellationToken)` | `private` | Fragt je Repository drei Endpunkte ab: `repos/{owner}/{repo}/pulls?state=open&per_page=20`, `repos/{owner}/{repo}/releases?per_page=5` und `repos/{owner}/{repo}/issues?state=open&per_page=100` (Zeilen 99–109). Die Aufrufe sind nicht vollständig paginiert. Anschließend werden PR-/Release-Viewmodelle gemappt, Issues ohne `pull_request` gezählt, der späteste Erfolgszeitpunkt und der erste Fehler in `GitHubRepositoryStatus` aggregiert (Zeilen 111–136). |
| `GetCachedJsonAsync<T>(string, CancellationToken)` | `private` | Zentraler TTL-/ETag-Cache je relativer Endpunkt-URL (Zeilen 138–188). Innerhalb der TTL wird ohne HTTP-Aufruf aus dem Cache gelesen. Nach TTL-Ablauf wird ein vorhandenes ETag als `If-None-Match` gesendet; HTTP 304 nutzt den alten Payload erneut. Erfolgreiche Antworten werden als roher JSON-Text samt ETag gespeichert. Bei `HttpRequestException`, `JsonException`, `TaskCanceledException` oder `OperationCanceledException` (außer externer Abbruch) wird geloggt, der Fehler mit `DescribeError` übersetzt, im Cache vermerkt und ein eventuell vorhandener alter Payload als stale Wert zurückgegeben. |
| `DescribeError(Exception)` | `private static` | Übersetzt technische Fehler in deutsche Anzeigetexte: 401 ungültiges/abgelaufenes Token, 403/429 Zugriff verweigert oder Rate-Limit, 404 Repository/Endpunkt nicht gefunden, sonstige HTTP-Codes generisch, Netzwerkfehler, Timeout und unlesbare JSON-Antwort (Zeilen 190–215). Es gibt keinen discovery-spezifischen Fehlertext. |
| `TryDeserialize<T>(string)` | `private static` | Deserialisiert einen alten Cache-Payload erneut; bei `JsonException` wird `default` geliefert (Zeilen 217–227). |
| `StoreAsync(string, string?, string?, string?)` | `private` | Aktualisiert den In-Memory-Cache unter Semaphore; trennt letzten Abrufversuch, letzten Erfolg und letzten Fehler (Zeilen 229–248). |
| `CacheEntry.ToResult<T>()` | `public` am internen Record | Rekonstruiert ein `EndpointResult<T>` aus einem Cache-Eintrag, inklusive gespeichertem Fehler/stale Payload (Zeilen 262–268). |
| `EndpointResult<T>.Ok` / `EndpointResult<T>.Failed` | `public static` am internen Record | Erzeugt Erfolgs- bzw. Fehlerergebnisse des Endpunktabrufs (Zeilen 273–277). |

Abonnierte Events: keine.  
Publizierte Events: keine.

Aktuelle fachliche Konsequenz: Ohne Einträge in `GitHub:Repositories` liefert `GetRepositoryStatusesAsync` eine leere Liste. Ein gesetztes `GitHub:Token` verändert nur die HTTP-Authentifizierung, nicht die Repository-Menge.

## `Program` (StatusServer-Endpunkte und DI)
Datei: `server/Softwareschmiede.StatusServer/Program.cs`

| Bereich | Beschreibung |
|---------|--------------|
| Optionsbindung | `builder.Services.Configure<StatusServerOptions>(builder.Configuration)` bindet die gesamte Serverkonfiguration einschließlich `GitHub` (Zeile 20). |
| `GitHubStatusService`-HttpClient | Typed HttpClient mit Basis `https://api.github.com/`, User-Agent `softwareschmiede-status-server/1.0`, Accept `application/vnd.github+json`, Timeout 20 s; bei nicht leerem `GitHub:Token` wird `Authorization: Bearer <token>` gesetzt (Zeilen 31–41). |
| `GET /` | Ruft bei jedem Seitenaufruf `gitHub.GetRepositoryStatusesAsync` auf und übergibt die Liste an `StatusPageComposer.Render` (Zeilen 216–232). Die Endpunkte selbst besitzen keinen zusätzlichen Cache; caching findet nur in `GitHubStatusService` statt. |
| `GET /status.json` | Ruft ebenfalls pro Request `GetRepositoryStatusesAsync` auf und serialisiert die Liste unter der Eigenschaft `GitHub` zusammen mit `GeneratedUtc` und `Instances` (Zeilen 234–247). |

Abonnierte Events: keine in diesem Zusammenhang.  
Publizierte Events: keine in diesem Zusammenhang.

## `StatusPageComposer`
Datei: `server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `StatusPageComposer(TimeProvider)` | `public` | Initialisiert die Zeitquelle für Datums-/Veraltungsanzeigen (Zeilen 21–25). |
| `Render(IReadOnlyList<InstanceSnapshotView>, IReadOnlyList<GitHubRepositoryStatus>, int, PageUserContext)` | `public` | Rendert die komplette HTML-Seite. Nach den Instanz-, Aufgaben- und SCM-Bereichen wird für jedes Element der GitHub-Liste `RenderGitHubRepository` aufgerufen (Zeilen 33–90, insbesondere 84–85). Bei einer leeren GitHub-Liste entsteht kein eigener GitHub-Hinweis oder Fehlerbereich. |
| `RenderGitHubRepository(StringBuilder, GitHubRepositoryStatus, DateTimeOffset)` | `private static` | Rendert je Repository eine eigene `<section>` mit Repository-Link, Quellen-/Zeit-Chip, Anzahl offener Issues, optionaler Fehlerkarte sowie Karten für Releases und offene Pull Requests (Zeilen 283–346). Ein gesetzter `repo.Error` erzeugt die Fehlerkarte „GitHub-Daten konnten nicht abgerufen werden“ inklusive optionalem Fehlerzeitpunkt und Reload-Link (Zeilen 299–306). |
| `AppendRefChip` / `AppendLinked` / `IsSafeHttpUrl` | `private static` | Verlinken GitHub- und Referenz-URLs nur bei absolutem `http`/`https`; sonst Textausgabe (Zeilen 425–451). |
| `FmtAgo` / `FmtTime` / `E` | `private static` | Zeitformatierung und HTML-Encoding (Zeilen 459–486). |

Abonnierte Events: keine.  
Publizierte Events: keine.

## `GitHubReconciliationApiClient` (serverseitige Paginierungsreferenz)
Datei: `server/Softwareschmiede.StatusServer/GitHub/GitHubReconciliationApiClient.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `ListCreatedActivityAsync(...)` | `public` | Liest repository-bezogene Aktivitäten einer GitHub-App-Installation und erzeugt webhook-äquivalente Payloads (Zeilen 42–81). Authentifizierung erfolgt pro Aufruf über ein Installations-Zugriffstoken aus `GitHubAppAuthService` (Zeilen 57–59). |
| `AddIssueDescriptionsAsync` / `AddPullRequestDescriptionsAsync` / `AddIssueCommentsAsync` | `private` | Nutzen `EnumeratePagedArrayAsync` für Issues, Pull Requests und Issue-Kommentare mit `per_page=100` (Zeilen 83–206). |
| `EnumeratePagedArrayAsync(string, string, CancellationToken)` | `private` | Vollständige seitenbasierte Paginierung: hängt `page=N` an, parsed jede Antwort als JSON-Array und endet, wenn eine Seite weniger als 100 Einträge liefert (Zeilen 208–238). Zyklus-/Link-Header-Prüfung existiert hier nicht. |
| `GetJsonAsync(string, string, CancellationToken)` | `private` | Führt GET mit Bearer-Installations-Token aus, wirft `GitHubAppInstallationApiException` bei Nicht-Erfolg und gibt den rohen Body zurück (Zeilen 240–259). Kein TTL-/ETag-Cache. |

Abonnierte Events: keine.  
Publizierte Events: keine.

## `GitHubAppInstallationApiClient` (serverseitige Paginierungsreferenz)
Datei: `server/Softwareschmiede.StatusServer/GitHub/GitHubAppInstallationApiClient.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `ListInstallationsAsync(Guid, CancellationToken)` | `public` | Listet alle Installationen einer GitHub App mit App-JWT über `GET app/installations?per_page=100&page=N`; endet bei einer Seite mit weniger als 100 Einträgen (Zeilen 35–94). |
| `ListInstallationRepositoriesAsync(Guid, long, CancellationToken)` | `public` | Listet alle Repositories einer Installation mit Installations-Token über `GET installation/repositories?per_page=100&page=N`; erwartet ein Objekt mit `repositories`-Array und endet ebenfalls bei `< 100` Einträgen (Zeilen 101–161). Gemappt werden nur numerische Repository-ID und `full_name`. |
| `GitHubAppInstallationApiException(...)` | `public` | Fehlertyp mit optionalem HTTP-Status (Zeilen 170–189). |

Abonnierte Events: keine.  
Publizierte Events: keine.

Beide serverseitigen Clients paginieren vollständig, sind aber an die GitHub-App-/Installations-Authentifizierung gebunden und besitzen keinen ETag-/TTL-Cache. Sie sind daher fachliche Muster, aber keine direkt wiederverwendbare Discovery-Implementierung für die PAT-basierte Statusaggregation.

## `GitHubPlugin` (bestehende Desktop-`/user/repos`-Referenz, nicht StatusServer)
Dateien: `plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.cs`, `plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.Events.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GetAvailableRepositoriesAsync(CancellationToken)` | `public override` in `GitHubPlugin.cs` | Ruft bereits `user/repos?affiliation=owner&per_page=100` über `RestPagesAsync` auf und mappt `name`, `full_name`, `html_url` sowie `updated_at` mit Fallback `created_at` auf `AvailableRepository` (Zeilen 1751–1772). Archive, Forks und private Repositories werden nicht ausgewertet oder gefiltert. Bei einem Fehler wird nur geloggt und eine leere Liste zurückgegeben (Zeilen 1768–1772). |
| `RestPagesAsync(IGitHubEventApiClient, string, string, CancellationToken)` | `private` in `GitHubPlugin.Events.cs` | Extrahiert Elemente aus JSON-Array-Seiten und delegiert an die generischere Link-Header-Paginierung (Zeilen 409–411). |
| `RestPagesAsync(IGitHubEventApiClient, string, string, Func<JsonElement, IEnumerable<JsonElement>?>, CancellationToken)` | `private` in `GitHubPlugin.Events.cs` | Folgt vollständig dem `Link`-Header mit `rel="next"`, sammelt alle Elemente, erkennt zyklische Seitennavigation und validiert jedes Folgeziel mit `ValidateNextPage` (Zeilen 420–442). |
| `ValidateNextPage(string, string, string)` | `private static` in `GitHubPlugin.Events.cs` | Stellt sicher, dass das `next`-Ziel HTTPS, Standardport, kein UserInfo/Fragment, denselben API-Host und denselben initialen Endpunktpfad verwendet; zurückgegeben wird `initialPath + query` (Zeilen 598–607). |

Diese Implementierung gehört zum Desktop-Plugin und nutzt den austauschbaren `IGitHubEventApiClient`-Transport mit eigener Fehler-/Rate-Limit-Semantik. Sie ist nicht in den StatusServer eingebunden und besitzt keinen TTL-/ETag-Cache wie `GitHubStatusService`.
