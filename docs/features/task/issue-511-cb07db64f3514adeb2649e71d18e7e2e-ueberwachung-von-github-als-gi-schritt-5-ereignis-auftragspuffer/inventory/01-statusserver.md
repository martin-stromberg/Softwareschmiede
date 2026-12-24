# 1. StatusServer – Ist-Stand

## Projektstruktur und Technologie

- Projekt: `server/Softwareschmiede.StatusServer/Softwareschmiede.StatusServer.csproj`,
  Testprojekt `server/Softwareschmiede.StatusServer.Tests/`.
- Technologie: **ASP.NET Core** (TargetFramework `net11.0`, siehe `obj/Debug/net11.0/…`),
  Minimal-APIs + SignalR, server-gerendertes HTML **ohne JavaScript** und ohne Blazor
  (`Pages/PageShell.cs`, `Pages/AdminPagesComposer.cs`, `Status/StatusPageComposer.cs`).
- Persistenz: **EF Core + SQLite** (`server/Softwareschmiede.StatusServer/Data/StatusServerDbContext.cs`),
  Datenbankdatei `data/statusserver.db` (Konfigurationsschlüssel `Data:DatabasePath`,
  `Program.cs` ca. Z. 50). Migrationen in `server/Softwareschmiede.StatusServer/Migrations/`
  (InitialCreate + UserTheme).
- Benutzerverwaltung: **ASP.NET Core Identity** mit Cookie-Authentifizierung
  (`Program.cs` ca. Z. 84–110): Rollen `Administration`/`Ueberwacher`
  (`Security/StatusRoles.cs`), Lockout 3 Fehlversuche/1 h, Erst-Registrierung nur solange
  kein Benutzer existiert.
- Self-Update über externe Bibliothek `msTools.Updater` (`Program.cs` ca. Z. 45–65,
  `Update/`-Ordner).
- Reverse-Proxy-Betrieb: `ForwardedHeaders.All` mit geleerten Known-Proxies,
  optionaler `PathBase`-URL-Unterpfad (`Program.cs` ca. Z. 115–145).
- Ausführliche Betriebsdoku: `server/README.md`.

## Hosting-Modell

- Klassisches `WebApplication.CreateBuilder`-Hosting (`Program.cs` Z. 18), Kestrel;
  kein Docker-/IIS-spezifischer Code im Repo sichtbar. `AllowedHosts: *`
  (`appsettings.json`). Reverse Proxy mit PathBase wird explizit unterstützt — relevant
  für einen „öffentlich erreichbaren" Endpunkt.

## Vorhandene Endpunkte

Alle in `server/Softwareschmiede.StatusServer/Program.cs` sowie `Endpoints/` gemappt:

| Endpunkt | Ort | Zugriff |
|----------|-----|---------|
| `GET /` (HTML-Statusseite) | `Program.cs` ca. Z. 150 | Cookie, Policy `PageAccessPolicy` |
| `GET /status.json` | `Program.cs` ca. Z. 168 | Cookie, Policy `PageAccessPolicy` |
| `/relay` (SignalR-Hub) | `Program.cs` ca. Z. 145 (`app.MapHub<StatusRelayHub>("/relay")`) | Relay-Token (kein Identity-Cookie!) |
| `/register`, `/login`, `/logout`, `/profile` | `Endpoints/AuthEndpoints.cs` | anonym/angemeldet |
| `/admin/users`, `/admin/tokens`, `/admin/settings` | `Endpoints/AdminEndpoints.cs` | Policy `AdminOnlyPolicy` |
| `/access-denied` | Auth-Pages | anonym |

**Es existiert kein Webhook-Endpunkt und kein unauthentifizierter bzw. token-authentifizierter
JSON-API-Endpunkt außerhalb des SignalR-Hubs.**

## Authentifizierungskonzepte

1. **Cookie/Identity** für Menschen (s. o.), inkl. Antiforgery für Formulare
   (`app.UseAntiforgery()`, `Endpoints/EndpointSecurityExtensions.cs`).
2. **Relay-Token** für Maschinen (App-Instanzen): `Security/RelayTokenService.cs` —
   Klartext wird einmalig erzeugt (`RandomNumberGenerator.GetBytes(32)`, Base64Url),
   persistiert wird nur der **SHA-256-Hash** (`Data/RelayToken.cs`, Unique-Index auf
   `TokenHash`); Widerruf über `RevokedUtc`. Validierung in
   `Security/RelayTokenValidator.cs`, Vergleich über `Security/SecretComparer.cs`
   (konstante Zeit). `RelayTokenPlaintextStore` hält den Klartext einmalig für die
   Admin-Anzeige im Speicher.
3. Keine weiteren Auth-Mechanismen (kein API-Key-Schema für beliebige Endpunkte, kein JWT).

## Persistenz

`StatusServerDbContext` (`Data/StatusServerDbContext.cs`):
- Identity-Tabellen (`AspNetUsers` u. a., `ApplicationUser` mit `Theme`-Spalte).
- `DbSet<RelayToken> RelayTokens`
- `DbSet<ServerSetting> ServerSettings` — generische Key-Value-Tabelle
  (`Data/ServerSetting.cs`, Key max 100 / Value max 500 Zeichen), verwaltet über
  `Security/ServerSettingsService.cs` (u. a. Sitzungsdauer, Update-Einstellungen).
- Konvention: `DateTimeOffset` wird als **Unix-ms (long)** persistiert (ValueConverter),
  gleiche Konvention wie in der Desktop-App.

Snapshots der App-Instanzen liegen **nicht** in der DB, sondern im Speicher-Cache
`Status/InstanceSnapshotCache.cs` (Singleton, Veraltungsschwelle `App:StaleAfterSeconds`,
Default 300 s).

## Konfigurationsverwaltung

- `appsettings.json` + `IOptions<StatusServerOptions>` (`Options/StatusServerOptions.cs`):
  Sektionen `App` (StaleAfterSeconds), `GitHub` (Repositories, Token, CacheTtlSeconds),
  `Page` (RefreshSeconds), `Update` (Self-Update), top-level `PathBase`, `Data:DatabasePath`.
- Laufzeitänderbare Admin-Einstellungen in der DB-Tabelle `ServerSettings`
  (`/admin/settings` UI; `Security/ServerSettingsService.cs`).
- **Kein** Konfigurationsmodell für GitHub Apps (App-ID, Private Key, Webhook Secret)
  vorhanden.

## Vorhandene GitHub-Integration

`GitHub/GitHubStatusService.cs` (ca. 330 Zeilen):
- Reine **read-only** Aggregation öffentlicher Daten (offene PRs Top-N, Releases Top-N,
  Anzahl offener Issues) für statisch konfigurierte Repositories (`GitHub:Repositories`,
  Format `owner/repo`, Parsing in `Options/GitHubRepositoryOptions.cs`).
- Eigener `HttpClient` (typed client, BaseAddress `https://api.github.com/`,
  `Program.cs` ca. Z. 30–42), Authentifizierung optional mit **PAT** aus
  `GitHub:Token` (Bearer-Header) — ein zweiter HttpClient gleicher Art für den
  Update-Dienst.
- Caching: TTL-basiert (`CacheTtlSeconds`, Default 60 s) plus **ETag**-Wiederverwendung
  (`If-None-Match`), Fehler werden mit Zeitstempel im View-Modell geführt
  (`GitHubRepositoryStatus`-Record).
- **Keine** GitHub-App-Authentifizierung (kein JWT, keine Installations-Tokens),
  keine Webhook-Verarbeitung, keine Schreibzugriffe, kein Octokit.
