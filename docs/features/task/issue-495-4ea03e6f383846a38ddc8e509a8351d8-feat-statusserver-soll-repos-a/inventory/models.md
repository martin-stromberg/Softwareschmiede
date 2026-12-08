# Datenmodell-Bestand

## `StatusServerOptions`
Datei: `server/Softwareschmiede.StatusServer/Options/StatusServerOptions.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `PathBase` | `string?` | Optionaler Reverse-Proxy-Unterpfad (Zeilen 6–9); für die Repository-Discovery nicht direkt relevant. |
| `App` | `AppSectionOptions` | Veraltungsschwelle der App-Snapshots (Zeilen 11–12). |
| `GitHub` | `GitHubOptions` | Serverseitige GitHub-Aggregation (Zeilen 14–15); hier liegt die betroffene Konfiguration. |
| `Page` | `PageOptions` | Refresh-Intervall der Status-Seite (Zeilen 17–18). |

## `GitHubOptions`
Datei: `server/Softwareschmiede.StatusServer/Options/StatusServerOptions.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Repositories` | `List<string>` | Explizit zu aggregierende Repositories im Format `owner/repo`; Default leer (Zeilen 32–33). Dies ist aktuell die einzige Repository-Quelle. |
| `Token` | `string?` | Optionales Read-Token für die GitHub-API (Zeilen 35–36); wird in `Program.cs` als Bearer-Token des `GitHubStatusService`-HttpClients verwendet. |
| `CacheTtlSeconds` | `int` | Mindestabstand zwischen zwei Abrufen desselben Endpunkts; Default 60 (Zeilen 38–39). |

Nicht vorhanden sind `AutoDiscover`, Archive-/Fork-Filter, `affiliation`, `visibility`, `sort` oder eine Obergrenze für automatisch erkannte Repositories.

## `GitHubRepositoryOptions`
Datei: `server/Softwareschmiede.StatusServer/Options/GitHubRepositoryOptions.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Owner` | `string` | Besitzer (Organisation oder Benutzer) des Repositories; positionaler Record-Parameter (Zeile 6). |
| `Name` | `string` | Repository-Name; positionaler Record-Parameter (Zeile 6). |
| `DisplayName` | `string` | Anzeigename `owner/name` (Zeilen 8–9). |

Statische Hilfsmethode: `TryParse(string? value, out GitHubRepositoryOptions? repository)` akzeptiert genau zwei nichtleere, `/`-getrennte Teile und erzeugt `GitHubRepositoryOptions` (Zeilen 15–27). Der Typ enthält keine Felder für `fork`, `archived`, `private`, Herkunft (`explizit`/`erkannt`) oder sonstige Discovery-Metadaten.

## `GitHubPullRequestView`
Datei: `server/Softwareschmiede.StatusServer/GitHub/GitHubStatusService.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Number` | `int` | Pull-Request-Nummer (Zeile 14). |
| `Title` | `string` | Anzeigetitel (Zeile 14). |
| `Url` | `string` | HTML-URL beim Provider (Zeile 14). |

## `GitHubReleaseView`
Datei: `server/Softwareschmiede.StatusServer/GitHub/GitHubStatusService.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Name` | `string` | Release-Name, bereits mit Fallback auf Tag befüllt (Zeile 21). |
| `TagName` | `string` | Tag-Name (Zeile 21). |
| `Url` | `string` | HTML-URL beim Provider (Zeile 21). |
| `PublishedUtc` | `DateTimeOffset?` | Veröffentlichungszeitpunkt UTC (Zeile 21). |

## `GitHubRepositoryStatus`
Datei: `server/Softwareschmiede.StatusServer/GitHub/GitHubStatusService.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `DisplayName` | `string` | Anzeigename `owner/repo` (Zeilen 32–34). |
| `Url` | `string` | HTML-URL des Repositories (Zeilen 32–35). |
| `OpenPullRequests` | `IReadOnlyList<GitHubPullRequestView>` | Offene Pull Requests, aktuell Top-N des Pulls-Endpunkts (Zeilen 32–36). |
| `Releases` | `IReadOnlyList<GitHubReleaseView>` | Letzte Releases, aktuell Top-N des Releases-Endpunkts (Zeilen 32–37). |
| `OpenIssuesCount` | `int?` | Anzahl offener Issues ohne Pull Requests; `null` bei Fehler (Zeilen 32–38). |
| `FetchedUtc` | `DateTimeOffset?` | Letzter erfolgreicher Abrufzeitpunkt der beteiligten Endpunkte; `null`, wenn nie erfolgreich (Zeilen 32–39). |
| `Error` | `string?` | Letzter anzeigbarer Fehler eines Endpunkts (Zeilen 32–40). |
| `ErrorUtc` | `DateTimeOffset?` | Zeitpunkt des letzten Fehlers (Zeilen 32–40). |

Das Modell ist strikt repository-bezogen. Es besitzt kein Feld für Discovery-Herkunft, Filterstatus oder einen repository-unabhängigen Discovery-Fehler.

## Interne Response-/Cache-Modelle in `GitHubStatusService`
Datei: `server/Softwareschmiede.StatusServer/GitHub/GitHubStatusService.cs`

| Modell | Eigenschaften | Beschreibung / Zweck |
|--------|---------------|----------------------|
| `GitHubPullRequestResponse` | `Number`, `Title`, `HtmlUrl` | JSON-Antwortmodell des Pulls-Endpunkts (`number`, `title`, `html_url`, Zeilen 280–290). |
| `GitHubReleaseResponse` | `Name`, `TagName`, `HtmlUrl`, `PublishedAt` | JSON-Antwortmodell des Releases-Endpunkts (`name`, `tag_name`, `html_url`, `published_at`, Zeilen 292–305). |
| `GitHubIssueResponse` | `Number`, `PullRequest` | JSON-Antwortmodell des Issues-Endpunkts; `pull_request` dient nur zum Ausschluss von PRs aus der Issue-Zählung (Zeilen 307–314). |
| `CacheEntry` | `ETag`, `Payload`, `FetchedUtc`, `LastSuccessUtc`, `Error`, `ErrorUtc` | In-Memory-Cache je Endpunkt-URL; trennt letzten Abrufversuch, letzten Erfolg und letzten Fehler (Zeilen 250–269). |
| `EndpointResult<T>` | `Value`, `FetchedUtc`, `Error`, `ErrorUtc` | Internes Ergebnis eines Cache-/HTTP-Abrufs inklusive optionalem stale Wert (Zeilen 271–278). |

Nicht vorhanden ist ein Response-Modell für `GET /user/repos`; insbesondere fehlen serverseitig typisierte Felder `full_name`, `fork`, `archived` und `private`.

## `AvailableRepository` (Desktop-Plugin-Referenz, nicht StatusServer)
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/AvailableRepository.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Name` | `string` | Anzeigename des Repositories (Zeilen 3–5). |
| `UpdatedAt` | `DateTime` | Zeitpunkt der letzten Aktualisierung (Zeilen 5–6). |
| `NameWithOwner` | `string` | Vollständiger Name `owner/repo` (Zeilen 6–7). |
| `Url` | `string` | Repository-URL/-Pfad (Zeilen 7–8). |

Dieses Vertragsmodell wird von der bereits vorhandenen Desktop-GitHub-Repositoryliste verwendet. Es enthält ebenfalls keine Archive-/Fork-/Private-Metadaten und ist nicht das StatusServer-Aggregationsmodell.
