# Interface-Bestand

Im StatusServer existiert für die GitHub-Statusaggregation kein eigenes Interface: `Program.cs` und die Endpunkte verwenden den konkreten `GitHubStatusService` direkt. Ebenso gibt es keinen Enum für Repository-Discovery, Sichtbarkeit, Affiliation oder Sortierung.

Einzig die bereits vorhandene Desktop-`/user/repos`-Implementierung hängt an einem austauschbaren GitHub-Transportinterface. Dieses Interface ist keine StatusServer-Abstraktion, aber relevante Referenz für die vorhandene Link-Header-Paginierung.

## `IGitHubEventApiClient`
Datei: `plugins/Softwareschmiede.Plugin.GitHub/IGitHubEventApiClient.cs`

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `SendAsync` | `GitHubEventApiRequest request`, `CancellationToken ct = default` | `Task<GitHubEventApiResponse>` | Führt exakt eine GitHub-API-Seite oder Mutation aus; JSON-Bodies bleiben rohe Daten (Zeilen 6–7). Die Desktop-Paginierung nutzt diesen Einzelaufruf wiederholt und liest Header wie `Link` aus der Antwort. |
| `UploadAsync` | `GitHubAssetUploadRequest request`, `CancellationToken ct = default` | `Task<GitHubEventApiResponse>` | Lädt eine Nachweis-Datei in den Attachment-Speicher; für die Repository-Discovery nicht relevant (Zeilen 9–12). |

Zugehörige Transportmodelle in derselben Datei:

- `GitHubEventApiRequest(string Host, string Method, string Endpoint, string? JsonBody = null)` (Zeile 16)
- `GitHubEventApiResponse(int StatusCode, string Body, IReadOnlyDictionary<string, string>? Headers = null)`; die Header sind ausdrücklich auch für Pagination und Backoff vorgesehen (Zeilen 22–23).
