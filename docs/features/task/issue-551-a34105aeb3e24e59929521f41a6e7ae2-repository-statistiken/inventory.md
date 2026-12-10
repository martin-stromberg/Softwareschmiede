# Bestandsaufnahme: Repositorybezogene Issue-Statistiken in der Statuswebanwendung

Issue #551 · Branch `task/issue-551-a34105aeb3e24e59929521f41a6e7ae2-repository-statistiken` · Basis `staging`
Stand der Aufnahme: Branch-HEAD, reine Fakten (Pfade, Typen, Methoden), keine Bewertung/Implementierung.

---

## 1. Architektur und Composition des StatusServers

### 1.1 Projekte und Composition Root

- `server/Softwareschmiede.StatusServer/Softwareschmiede.StatusServer.csproj` — `Microsoft.NET.Sdk.Web`, `net11.0`, Output `Exe`; Pakete: `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 11.0.0, `Microsoft.EntityFrameworkCore.Sqlite` 11.0.0, `Microsoft.EntityFrameworkCore.Design` 11.0.0, `msTools.Updater` 0.11.0-rc.8; Projektverweise auf `src/Softwareschmiede.StatusContracts` und `src/Softwareschmiede.Plugin.Contracts`. `GenerateDocumentationFile` aktiv, `WarningsAsErrors=CS1591` (XML-Doku auf allen öffentlichen Membern Pflicht).
- `server/Softwareschmiede.StatusServer/Program.cs` — einzige Composition Root (top-level statements, ~276 Zeilen), `public partial class Program` für `WebApplicationFactory`-Tests. Es gibt **keine** Razor-Pages/MVC/Blazor — ausschließlich Minimal-APIs plus String-Building-HTML.

### 1.2 DI-Registrierungen (Program.cs)

- `TimeProvider.System` als Singleton (Z. 22) — alle zeitabhängigen Dienste erhalten eine injizierbare Zeitquelle.
- `InstanceSnapshotCache` Singleton (Z. 23–29), `StatusPageComposer` Singleton (Z. 30).
- Named `HttpClient` `"github-status"` (Z. 35–46): `https://api.github.com/`, User-Agent `softwareschmiede-status-server/1.0`, `Accept: application/vnd.github+json`, Timeout 20 s, optional Bearer-Token aus `GitHub:Token` (via `GitHubTokenNormalizer.Normalize`).
- `GitHubStatusService` als **Singleton** (Z. 47–51) — Kommentar begründet: TTL-/ETag-Cache muss request-übergreifend sein; thread-sicher über `SemaphoreSlim`-Cache (`_cacheLock`) plus per-URL-`ConcurrentDictionary<string, SemaphoreSlim> _fetchLocks`.
- EF Core: `AddDbContext<StatusServerDbContext>` mit SQLite, Pfad aus `Data:DatabasePath` bzw. `<ContentRoot>/data/statusserver.db` (Z. 58–85).
- `ProtectedSecretStorage` Singleton (AES-256-GCM, separates Secrets-Verzeichnis; Master-Key produktiv Pflicht über `SecretStorage:MasterKey`, Z. 95–98).
- Scoped: `GitHubAppConnectionService`, `IGitHubWebhookIngestionService`, `GitHubWebhookEventTransformer`, `ScmWorkOrderStore`, `GitHubAppInstallationStore`, `GitHubInstallationWebhookProcessor`, `GitHubAppInstallationSyncService`, `GitHubReconciliationCheckpointStore`, `GitHubWorkOrderReconciliationService`, `RelayTokenValidator/Service`, `ServerSettingsService`, `UserAdminService`, `StatusServerCookieEvents`, `StatusServerUpdateService`.
- Typed HttpClients (je eigener Registrierung mit BaseAddress `api.github.com`, Timeout 20–30 s): `GitHubAppAuthService` (Z. 104), `GitHubAppInstallationApiClient` (Z. 119), `GitHubReconciliationApiClient` (Z. 129); dazu named client für Update-Quelle (Z. 66).
- `AddHostedService`: `ScmWorkOrderRetentionBackgroundService` (Z. 103), `GitHubAppInstallationSyncBackgroundService` (Z. 136); zusätzlich zwei Hintergrunddienste der `msTools.Updater`-Bibliothek via `builder.UseAutoUpdate` (Z. 63).
- ASP.NET Core Identity: `AddIdentity<ApplicationUser, IdentityRole>` mit `AddEntityFrameworkStores<StatusServerDbContext>` (Z. 138–146); Passwort-Mindestlänge aus `PasswordPolicy.MinLength`; Lockout 3 Fehlversuche / 1 h.

### 1.3 Routing und Pipeline

- Pipeline: PathBase-Middleware → `ApplyPersistedUpdateSettingsAsync` → `UseForwardedHeaders` → `UseAuthentication` → `UseAuthorization` → `UseAntiforgery` (Program.cs Z. 197–218).
- Gemappte Endpunkte (Z. 220–225): `MapHub<StatusRelayHub>("/relay")`, `MapAuthEndpoints()`, `MapAdminEndpoints()`, `MapGitHubAppAdminEndpoints()`, `MapGitHubWebhookEndpoints()`, `MapScmWorkOrderEndpoints()`.
- Zusätzlich inline in Program.cs: `GET /` (Z. 227–244) und `GET /status.json` (Z. 246–271), beide `.RequireAuthorization(StatusRoles.PageAccessPolicy)`.
- `GET /` ruft `gitHub.GetRepositoryStatusOverviewAsync()` **bei jedem Seitenaufruf** auf und rendert synchron — es existiert heute kein Hintergrundabruf für die Statusseite; die Latenz wird über den internen ETag/TTL-Cache des `GitHubStatusService` begrenzt.

### 1.4 Auth / Rollen / Antiforgery

- `server/Softwareschmiede.StatusServer/Security/StatusRoles.cs`: Rollen `Administration` und `Ueberwacher` (`StatusRoles.All`); Policies `PageAccessPolicy` (beide Rollen) und `AdminOnlyPolicy`.
- Cookie-Auth: `LoginPath /login`, `AccessDeniedPath /access-denied`, SlidingExpiration, `StatusServerCookieEvents` steuert admin-konfigurierbare Sitzungsdauer (`ServerSettingsService.DefaultSessionDurationMinutes`).
- `Endpoints/EndpointSecurityExtensions.cs`: `BuildUserContextAsync(...)` erzeugt `PageUserContext` (UserName, IsAdmin, Antiforgery-Token + Feldname, `ThemePreference`); Extension `RequireAntiforgery()` als Endpoint-Filter für alle POST-Formularrouten (liefert bei Verletzung HTML-Fehlerseite 400 statt nackter Fehler).
- Route-Mapping-Muster (Beispiel `Endpoints/AdminEndpoints.cs` Z. 36–55): `app.MapGet("/admin/users", GetUsers).RequireAuthorization(...)` bzw. `MapPost(...).RequireAuthorization(...).RequireAntiforgery()`; statische Handler-Methoden mit DI-Parametern.
- `Pages/PageUserContext.cs`: record mit `UserName`, `IsAdmin`, `AntiforgeryToken`, `AntiforgeryFieldName`, `Theme`.

### 1.5 PageShell/Composer-Muster (serverseitiges HTML)

- `Pages/PageShell.cs` (498 Zeilen, `internal static class`):
  - `HtmlContentType = "text/html; charset=utf-8"` (Z. 14).
  - `BasePath` per `AsyncLocal<string?>` request-lokal; `UseBasePath(string?)` gibt Restore-Scope zurück (Z. 16–49). In Program.cs Z. 200–209 wird der Scope pro Request aus Konfiguration `PathBase` bzw. `context.Request.PathBase` gesetzt. **Alle Links/Formular-Actions/Redirects werden als literale root-absolute Pfade mit `PageShell.BasePath`-Präfix gebaut.**
  - `ThemeCss`: Light-Palette als `:root`-Default, Dark-Palette über `:root[data-theme="dark"]` und `@media (prefers-color-scheme: dark) :root:not([data-theme="light"])`; komplett CSS Custom Properties (`--bg`, `--fg`, `--surface*`, `--accent` `#2563eb`, `--ok-*`, `--err-*`, `--warn-*`, Badge-/Chip-/Pill-Variablen), gepflegt als ein `DarkThemeVars`-Block für beide Einbindungen (Z. 58–122). Design „Precision Operations".
  - `NavCss` (Shell-Kopfzeile, `.nav-group` CSS-only-Dropdown per `:hover`/`:focus-within`, `.page-head`, `.page-foot`) und allgemeines `Css` (Sections, Tabellen, `.pill`, `.chip`, `.msg`, `.empty`, `.note`, `.count-chip`/`.counts` Kennzahlen-Chips, `.kv-grid` Key-Value-Grids, `.opt-card` Radio-Karten, `.error-card`, `.danger-card`, `.warn-card`, `.status-card`, `.duo` Zweispalten-Raster, Media-Queries).
  - Helper: `BeginPage(sb, title, theme, user)`, `EndPage(sb)`, `AppendShellHeader(sb, user)` (Signet-Link auf `/`, Nav `Status` `/`, `Profil` `/profile`, Admin-Dropdown nur bei `IsAdmin`, Benutzerblock mit Rollen-Chip und Abmelden-POST), `AppendSignetMark` (inline SVG-Icon), `AppendRoleChip`, `AppendPageHead(sb, title, context)` (Breadcrumb), `AppendMessage` (Status-/Fehlermeldung), `AppendHiddenToken`, `E(...)` = `WebUtility.HtmlEncode`.
  - Theme-Auflösung: `ThemeName(ThemePreference)` → `auto`/`light`/`dark` als `data-theme`-Attribut am `<html>`-Tag; kein JavaScript irgendwo.
- Composer-Muster: zustandslose Klassen mit `Render(...)`-Methoden, die per `StringBuilder` komplettes HTML bauen; vorhandene Composer:
  - `Status/StatusPageComposer.cs` (661 Zeilen) — eigene, größere private `Css`-Konstante zusätzlich zu `PageShell`; Zeitformatierung `FmtAgo`/`FmtTime` (UTC-Anzeige mit „UTC"-Kennzeichnung am Text), `E()`-Encoding, `IsSafeHttpUrl`-Whitelist (nur absolute http/https-URLs werden verlinkt — Schutz gegen `javascript:`/`data:` aus Fremddaten), `AppendRefChip`/`AppendLinked`.
  - `Pages/AdminPagesComposer.cs`, `Pages/AuthPagesComposer.cs` (nutzen `PageShell.BeginPage/EndPage`).
- Meta-Refresh: Die Statusseite nutzt `<meta http-equiv="refresh" content="{Page:RefreshSeconds}">` (Default 15 s, `appsettings.json`) — bestehender Mechanismus für „automatische" Aktualisierung ohne JS.
- Tests dazu: `server/Softwareschmiede.StatusServer.Tests/Status/StatusPageComposerTests.cs`, `Pages/AdminPagesComposerTests.cs`, `Pages/AuthPagesComposerTests.cs` — direkte String-Assertions mit FluentAssertions auf dem gerenderten HTML.

### 1.6 PathBase

- Konfigurationsschlüssel `PathBase` (top-level), `app.UsePathBase(...)` bei gesetztem Wert; `PageShell.BasePath` async-lokal je Request (Program.cs Z. 197–209, Kommentar erklärt Proxy-Fälle „Präfix durchreichen" vs. „abschneiden"). Jede neue Route/Seite muss Links mit `PageShell.BasePath` präfixen.

---

## 2. Persistenz mit EF Core/SQLite

### 2.1 DbContext und Entities

- `Data/StatusServerDbContext.cs` — `IdentityDbContext<ApplicationUser, IdentityRole, string>`. Zentrale Konvention: `DateTimeOffset` wird als Unix-ms (`long`) persistiert (statische `ValueConverter` `UnixMillisConverter`/`NullableUnixMillisConverter`, Z. 15–21), damit SQLite-`ORDER BY` korrekt sortiert. Entities werden in `OnModelCreating` einzeln konfiguriert (Keys, MaxLength, Unique-Indizes, Cascade-FKs, Enum-as-string bei `ScmWorkOrder.Status`).
- DbSets (Z. 27–48): `RelayTokens`, `ServerSettings`, `GitHubAppConnections`, `GitHubWebhookDeliveries`, `GitHubAppInstallations`, `GitHubAppInstallationRepositories`, `ScmWorkOrders`, `GitHubReconciliationCheckpoints` (plus Identity-Tabellen, u. a. `AspNetUsers` mit `Theme`-Spalte aus `ApplicationUser`).
- Entities im Ordner `Data/`: `ApplicationUser` (mit `ThemePreference`), `GitHubAppConnection`, `GitHubAppInstallation` + `GitHubAppInstallationRepository` (beide in `GitHubAppInstallation.cs`), `GitHubReconciliationCheckpoint`, `GitHubWebhookDelivery`, `RelayToken`, `ServerSetting`, `ThemePreference`; dazu `Scm/ScmWorkOrder.cs`.

### 2.2 Migrationen und Initialisierung

- `Data/StatusServerDatabaseInitializer.cs` — beim Serverstart (Program.cs Z. 187–188): `db.Database.MigrateAsync()` plus idempotentes Anlegen der beiden Rollen.
- `Data/StatusServerDbContextDesignTimeFactory.cs` — `IDesignTimeDbContextFactory` für `dotnet ef migrations` (SQLite `Data Source=statusserver-design.db`).
- `Migrations/`: 8 Migrationen (`20261127095016_InitialCreate` … `20261205150426_ScmWorkOrderEventVersionKeys`) plus `StatusServerDbContextModelSnapshot.cs`; Namensmuster `<yyyyMMddHHmmss>_<Name>`, jeweils `.cs` + `.Designer.cs`.
- Produktiver DB-Pfad: `Data:DatabasePath` oder `<ContentRoot>/data/statusserver.db`; Verzeichnis wird in Program.cs angelegt.

### 2.3 Testdatenbank-Pattern

- `server/Softwareschmiede.StatusServer.Tests/TestSupport/StatusServerTestDb.cs` — In-Memory-SQLite (`Data Source=:memory:`, offene Connection hält DB am Leben), `Context.Database.EnsureCreated()` — **keine Migrationen**, sondern EnsureCreated; für Store-Unit-Tests.
- `server/Softwareschmiede.StatusServer.Tests/TestSupport/StatusServerDbSeeder.cs` — Seeder-Hilfen.
- Integrationstests nutzen echte SQLite-Dateien über die Factory (siehe 5.1).

---

## 3. GitHub-Anbindung

### 3.1 GitHubStatusService (`GitHub/GitHubStatusService.cs`, 801 Zeilen)

- Read-only Aggregation pro konfiguriertem/erkanntem Repository: `pulls?state=open`, `releases`, `issues?state=open&per_page=100` (Z. 533–540). Issues werden bereits heute nachweislich **ohne Pull Requests** gezählt: `issues.Value.Count(i => i.PullRequest is null)` (Z. 555); Response-Typ `GitHubIssueResponse` hat `number` und `pull_request` (JsonElement?, Z. 793–800).
- Caching: in-memory `Dictionary<string, CacheEntry>` mit TTL (`GitHub:CacheTtlSeconds`, Default 60) + ETag/`If-None-Match`/304-Revalidierung + Stale-Fallback bei Fehlern (`GetCachedJsonAsync`, Z. 565–632); Fehler werden über `DescribeError` in deutsche Kategorietexte übersetzt (401/403/404/429/Netzwerk/Timeout/JSON).
- `GitHubRepositoryStatus` (Z. 33–41): `DisplayName` (owner/repo), `Url`, OpenPullRequests, Releases, `OpenIssuesCount`, `FetchedUtc`, `Error`, `ErrorUtc` — **keine numerische Repository-ID** in diesem Modell.
- Auto-Discovery (`GetRepositoryStatusOverviewAsync`, Z. 122–138): Modi `user-token` (`/user/repos`, paginiert, PageSize 100) oder `public-owner` (`/users/{owner}/repos`); Filter (Forks/Archived/Visibility), Sortierung, Kappung (`AutoDiscoverMaxRepositories`); Deduplizierung erfolgt **namensbasiert** über `DisplayName` ordinal-ignore-case (`MergeRepositories`, Z. 162–181). Konfiguration in `Options/StatusServerOptions.cs` (`GitHubOptions`).
- **Wichtig:** Der private Response-Typ `GitHubDiscoveredRepositoryResponse` (Z. 722–745) enthält `full_name`, `fork`, `archived`, `private`, `created_at`, `updated_at`, `pushed_at` — **aber nicht das `id`-Feld** der GitHub-API. Die numerische Repository-ID ist auf dem Discovery-Pfad derzeit nicht verfügbar.
- `GitHubRepositoryOptions` (`Options/GitHubRepositoryOptions.cs`): record `(Owner, Name)`, `DisplayName`, `TryParse` für `owner/name`.

### 3.2 Numerische GitHub-Repository-IDs — vorhandene Quellen

- `Data/GitHubAppInstallation.cs`: `GitHubAppInstallationRepository.RepositoryId` (`long`, numerische GitHub-Repository-ID) + `FullName`; Unique-Index `(InstallationRowId, RepositoryId)`, Index auf `RepositoryId` und `FullName` (DbContext Z. 166–178). Befüllt über Webhook-Primärweg und periodischen API-Abgleich.
- `GitHub/GitHubAppInstallationStore.cs` (466 Zeilen): `FindMappingsByRepositoryIdAsync(long repositoryId)` (Z. 346) und `FindMappingsByFullNameAsync` (Z. 373) — existierende Lookup-Methoden in beide Richtungen; `GitHubRepositoryMappingHit` (Z. 450) enthält ConnectionId/InstallationId/RepositoryId/FullName; `ListAllAsync`-ähnliche Auflistung `GitHubInstallationRepositoryInfo(long RepositoryId, string FullName)` (Z. 406–414).
- `GitHub/GitHubWebhookEventTransformer.cs` Z. 71: extrahiert `repository.id` (numerisch) und `repository.full_name` aus Webhook-Payloads; landet als `NumericRepositoryId` (string) im `ScmWorkOrder` (Z. 136).
- `Scm/ScmWorkOrder.cs`: `NumericRepositoryId` (string, Z. 28), `RepositoryOwner`, `RepositoryName`, `Host`, `RepositoryId` (provider-spezifische stabile Identität).
- `Data/GitHubReconciliationCheckpoint.cs`: numerische `RepositoryId` (`long`) je `(ConnectionId, InstallationId, RepositoryId)` — Fortschrittsdatensatz der Reconciliation (siehe 4.2).
- Konfigurierte/erkannte Repositories über `GitHub:Repositories` bzw. Auto-Discovery haben dagegen aktuell **keine** numerische ID — nur `owner/name`.

### 3.3 Token-/HttpClient-Konfiguration und App-Auth

- User-PAT-Pfad: named client `"github-status"` (Program.cs Z. 35–46) mit optionalem Bearer-Token aus `GitHub:Token`; `GitHubTokenNormalizer.Normalize` (`GitHub/GitHubTokenNormalizer.cs`).
- GitHub-App-Pfad: `GitHub/GitHubAppAuthService.cs` — `CreateAppJwtAsync(connectionId)` (App-JWT aus Private Key), `CreateInstallationAccessTokenAsync(connectionId, installationId)` (Z. 62; Endpoint `app/installations/{id}/access_tokens`), liefert `GitHubInstallationAccessToken` (Token + Ablauf); wirft `GitHubAppAuthenticationException`. App-Geheimnisse im `ProtectedSecretStorage` (AES-256-GCM, separate SQLite).
- `GitHub/GitHubReconciliationApiClient.cs` — Beispiel eines paginierten API-Clients mit Installations-Token: Endpunkte `{repo}/issues?state=all&since=…&per_page=…` (Z. 94), `pulls?state=all&sort=updated` (Z. 133), `issues/comments?since=…` (Z. 175); `ListCreatedActivityAsync(...)` (Z. 42) aggregiert issues/pulls/comments. **Hinweis-Fakt:** Der issues-Endpunkt `state=all` liefert in GitHub auch PRs mit — der Client interessiert sich nur für Erstellungsereignisse; ein PR-Ausschluss nach `pull_request`-Objekt ist dort nicht erkennbar (für die Statistik aber vorgeschrieben).
- `GitHub/GitHubAppInstallationApiClient.cs` — Listet Repositories der Installationen (`GitHubApiInstallationSnapshot` mit numerischen IDs).

### 3.4 Webhook-/SCM-Ereignisdaten

- `Endpoints/GitHubWebhookEndpoints.cs` + `GitHub/GitHubWebhookIngestionService.cs`, `GitHubWebhookSignatureValidator` (HMAC `X-Hub-Signature-256`), `Data/GitHubWebhookDelivery` (Delivery-Deduplizierung, Unique-Index auf `DeliveryId`).
- `GitHub/GitHubInstallationWebhookProcessor.cs` — reaktiver Primärweg der Installation↔Repository-Erkennung aus `installation`-/`installation_repositories`-Events.
- Unterstützte transformierte Events: `issues/opened`, `issue_comment/created`, `pull_request/opened` (`GitHubWebhookEventTransformer` Z. 60–66) — alle anderen Aktionen `Unsupported`. Issue-`closed`/`reopened`-Events werden derzeit **nicht** verarbeitet.

---

## 4. Hintergrunddienste, Fortschritt und Serialisierung

### 4.1 Vorhandene Hintergrunddienste

- `GitHub/GitHubAppInstallationSyncBackgroundService.cs` — Muster: `BackgroundService`, `IServiceScopeFactory`, Optionen-Record (`GitHubInstallationSyncOptions`: `Enabled`, `IntervalMinutes` 360, `InitialDelaySeconds` 30, Section `GitHubInstallationSync`), Schleife mit `Task.Delay` + `OperationCanceledException`-Behandlung, Fehler pro Zyklus geloggt ohne Host-Abbruch (Z. 34–113). Ruft `GitHubAppInstallationSyncService.SyncAllAsync` und anschließend `GitHubWorkOrderReconciliationService.ReconcileConnectionAsync` je erfolgreicher Anbindung.
- `Scm/ScmWorkOrderRetentionBackgroundService.cs` — einfacheres Muster (feste Initialverzögerung 2 min, Intervall 12 h, scoped Store je Zyklus).
- msTools.Updater-Bibliotheksdienste (periodischer Download + tägliche Installation), in Tests via `Update:HostedServicesEnabled=false` deaktiviert.

### 4.2 Persistenter Fortschritt / Fortsetzung nach Abbruch

- `Data/GitHubReconciliationCheckpoint.cs` + `GitHub/GitHubReconciliationCheckpointStore.cs` — das zentrale bestehende Muster für **persistierte Fortschrittsmarken**: Unique-Index `(ConnectionId, InstallationId, RepositoryId)`; `LastScanUtc` wird bewusst **erst nach vollständig erfolgreichem Scan** vorgesetzt (Klassenkommentar Z. 6–9); Fehler wiederholen denselben Zeitbereich, kein Datenverlust. `ListTargetsAsync(connectionId)` (Z. 31) verbindet Installations-Repositories mit ihren Checkpoints; `MarkScanCompletedAsync(...)` (Z. 71) upsertet.
- `GitHub/GitHubWorkOrderReconciliationService.cs` — Scanfenster mit Überlappung `ScanOverlap = 5 min` (Z. 15) gegen Uhren-/Leserennen; Fehler werden pro Repository isoliert (`try/catch` je Target), der Checkpoint bleibt bei Fehler unverändert (Z. 156–169). Ergebnis-Records `GitHubWorkOrderReconciliationResult`/`...Failure`.

### 4.3 Serialisierung / Parallelitätskontrolle

- `GitHubStatusService`: per-Endpunkt-Serialisierung über `ConcurrentDictionary<string, SemaphoreSlim> _fetchLocks` (Z. 85, 570–579) — gleicher Endpunkt nie parallel, verschiedene Endpunkte blockieren sich nicht.
- `Scm/ScmWorkOrderStore.cs` — datenbankbasiertes **Lease-Muster** für verteilte Serialisierung: `TryReserveAsync(id, owner, leaseDuration)` (Z. 213) mit rohem SQL-UPDATE inkl. `LeaseUntilUtc`-Ablaufvergleich, `ReleaseAsync` (Z. 274); dazu Unique-Constraint-Deduplizierung (`DeduplicationKey`, `EventVersionKey` Unique-Indizes) und `TryAddPendingIfAbsentAsync` für idempotente Einstellung.

---

## 5. Teststruktur (`server/Softwareschmiede.StatusServer.Tests`)

### 5.1 WebApplicationFactory-Muster

- `StatusWebApplicationFactory.cs` — `WebApplicationFactory<Program>`, Umgebung **Production**, isolierte SQLite-Datei im Temp-Pfad je Factory-Instanz (`Data:DatabasePath`), fester Test-Master-Key, Update-Subsystem hermetisch (`Update:Enabled=false`), `GitHubInstallationSync:Enabled=false` (Hintergrunddienst in Tests abgeschaltet); `DatabasePathOverride`/`SecretsDirectoryOverride` für Neustart-Persistenz-Tests mit zwei Factory-Instanzen; `DisposeAsync` räumt Temp-Verzeichnis nach `SqliteConnection.ClearAllPools()`.
- `GitHub/GitHubDiscoveryTestWebApplicationFactory.cs` — Muster für hermetische GitHub-Endpunkt-Tests: ersetzt den `"github-status"`-HttpClient per `ConfigureTestServices` + `ConfigurePrimaryHttpMessageHandler` durch einen aufzeichnenden Fake-`HttpMessageHandler` (`RecordedRequest`: URI + If-None-Match); ersetzt optional den `TimeProvider` via `services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(Time);` (Z. 63–67); `GitHub:*`-Konfiguration je Test über `UseSetting`.
- `TestSupport/UpdateTestFactory.cs` — weiteres Factory-Beispiel mit `ConfigureTestServices`.
- `GitHubWebhookEndpointTests.cs` Z. 200 — Beispiel für `ConfigureServices` im Test selbst (per `WithWebHostBuilder` vermutlich).

### 5.2 Zeit-Testmuster

- `TestSupport/TestTimeProvider.cs` — interne, einfach setzbare Zeitquelle (`Now`-Property, `Advance`), Basiszeit 2026-01-01T12:00Z; für reine Unit-Tests (Composer, Services).
- `TestSupport/MutableTimeProvider.cs` — public-Variante mit `UtcNow`-Setter/`Advance`; wird in der Discovery-Factory **mit der echten aktuellen UTC-Zeit initialisiert** (Kommentar: Auth-Cookies mischen DI-Zeit mit realer Uhr — Start in der Vergangenheit ließe Cookies sofort ablaufen).

### 5.3 HTML-Assertions und Auth-Flows

- `TestSupport/AuthTestClient.cs` — cookie-fähiger HttpClient (`HandleCookies=true`, `AllowAutoRedirect=false`), Antiforgery-Extraktion per Regex aus gerendertem HTML, `PostFormAsync` (urlencoded, automatisches Antiforgery-Feld), `FollowRedirectAsync`, `RegisterFirstUserAsync`.
- Assertion-Stil: FluentAssertions auf Strings, z. B. `(await client.FollowRedirectAsync(x)).Should().Contain("Passwort wurde ge&#228;ndert")` — HTML-encodierte Umlaute in Erwartungswerten; Statuscodes/Redirects werden exakt assertiert (`ProfileTests.cs`).
- Composer-Unit-Tests (`StatusPageComposerTests.cs`): `new StatusPageComposer(new TestTimeProvider())`, feste View-Modelle, `Should().Contain(...)` auf gerendertem HTML.

### 5.4 Sonstige Test-Infrastruktur

- Testprojekt `net11.0`, xunit.v3 4.0.3, FluentAssertions 8.11.0, Moq 4.20.72, `Microsoft.AspNetCore.Mvc.Testing` 11.0.0, SignalR-Client; Projektverweis zusätzlich auf `src/Softwareschmiede` (WPF-App) für den Wizard-Transport-E2E-Nachweis.
- `TestSupport/TestRsaKey.cs` (JWT-Tests), `BinaryTestHelpers`, `ScmWorkOrderTestData`/`ScmWorkOrderEndpointTestHelpers`, `TempUpdateSource`.
- E2E: `E2E/StatusServerUserFlowTests.cs`, `E2E/StatusServerUpdateFlowTests.cs` — vollständige HTTP-Flows gegen die Factory.
- Store-Tests mit echter In-Memory-SQLite: z. B. `ScmWorkOrderStoreTests.cs`, `GitHub/GitHubAppInstallationStoreTests.cs`.

---

## 6. Build- und Testkommandos für den StatusServer

Aus `.github/workflows/pr-staging-ci.yml` (CI-Referenz):

- Build Gesamtlösung: `dotnet build Softwareschmiede.slnx -c Debug` (Format-Gate: `dotnet format Softwareschmiede.slnx --verify-no-changes`).
- Testprojekt-Build: `dotnet build server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj -c Debug`
- Tests: `dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj -c Debug` (in CI mit `--no-build` nach separatem Build; TRX-Logger). Kein Category-Filter — die StatusServer-Tests sind die reguläre Lane, keine OsInterface-Aufteilung.
- Lokal: `cd server/Softwareschmiede.StatusServer && dotnet run` (Port 5055, `Properties/launchSettings.json`).
- EF-Migrationen: `dotnet ef migrations add <Name> --project server/Softwareschmiede.StatusServer` (Design-Time-Factory vorhanden).
- Hinweis aus den Projektregeln: `dotnet test` nie im Hintergrund ausführen; voller Build vor Tests.

---

## 7. Diagramme, SVG, Fortschrittsanzeigen — Ist-Zustand

- **Keine Diagramm-/Chart-Komponenten vorhanden.** SVG kommt ausschließlich als statisches Inline-Icon vor: `PageShell.AppendSignetMark` (Z. 444–449), Fehler-Icons in `AuthPagesComposer.cs` (Z. 146, 175). Es gibt keinen wiederverwendbaren SVG-/Chart-Builder, keine Achsen-/Skalen-Hilfen, keine Diagramm-CSS-Klassen.
- **Keine Fortschrittsanzeige-Komponente** (Progressbar o. ä.) vorhanden. Fortschritt existiert nur als Datenmodell (Reconciliation-Checkpoint, unsichtbar) und als Status-Pills/Chips (`.pill`, `.chip`, `.badge` mit Punkt-Indikator).
- Google-Stitch-Design-Entwürfe liegen unter `docs/design/status-webseite-stitch/` (14+1 Ansichten, Light/Dark-PNGs, HTML-Exporte, `_gen_*.json`, README mit Stitch-Projekt-IDs) — das dortige Design-System „Precision Operations" (Primary `#2563EB`) ist bereits in `PageShell.ThemeCss` umgesetzt. Die Stitch-HTML-Exporte sind statische Vorlagen, kein lauffähiger Code. **Kein Statistikseiten-Entwurf darunter** — die Ansichten betreffen Status/Login/Admin/Profil/Fehler. Im Feature-Verzeichnis liegt kein separater Stitch-Entwurf für die Statistikseite (nur `requirement.md`, `todo.md`).

---

## 8. Querschnitt: repositorybezogene Render-/Route-Stellen

Alle Stellen, an denen Repositories heute gerendert oder adressiert werden und an denen Statistik-Links bzw. die neue Route anzuschließen wären:

| # | Stelle | Beschreibung |
|---|--------|--------------|
| 1 | `Program.cs` Z. 227–244 (`GET /`) | Einzige HTML-Seite mit Repository-Darstellung; übergibt `overview.Repositories` an den Composer |
| 2 | `Status/StatusPageComposer.cs` `RenderGitHubRepository` (Z. 338–404) | Rendert je Repository eine `<section>` „GitHub owner/repo" (Releases, offene PRs, offene-Issues-Zähler) — primärer Ort für einen Statistik-Link im Repository-Kontext |
| 3 | `Status/StatusPageComposer.cs` `Render` (Z. 95–97) | Schleife `foreach (var repo in gitHub) RenderGitHubRepository(...)`; Discovery-Abschnitt `RenderGitHubDiscovery` (Z. 275–334) |
| 4 | `Program.cs` Z. 246–271 (`GET /status.json`) | JSON-Sicht mit `GitHub`-Array (owner/repo-basiert, keine IDs) |
| 5 | `Status/StatusPageComposer.cs` `RenderTaskRow` (Z. 225) | Spalte „Repository" in der Aufgabentabelle (`item.RepositoryName` aus App-Snapshots — nur Anzeigename, keine GitHub-ID) |
| 6 | `GitHub/GitHubStatusService.cs` `GetRepositoryStatusOverviewAsync` | Repository-Menge: explizite Konfiguration + Auto-Discovery, namensbasiert dedupliziert |
| 7 | `GitHub/GitHubAppInstallationStore.cs` `FindMappingsByRepositoryIdAsync`/`FindMappingsByFullNameAsync` | Auflösung numerische ID ↔ FullName für App-/Webhook-erkannte Repositories |
| 8 | `Endpoints/GitHubAppAdminEndpoints.cs` (`/api/admin/github-apps`-Gruppe) | JSON-Admin-API der Anbindungen inkl. Installations-/Repository-Status (`MapGet("/", "/status", "/{id:guid}", "/{id:guid}/status")`) — maschinell, keine HTML-Seite |
| 9 | `Pages/PageShell.cs` `AppendShellHeader` | Zentrale Navigation (Status/Profil/Administration) — einzige nav-seitige Anschlussstelle |
| 10 | `server/README.md` Endpunkt-Tabelle | Dokumentierte Route-Liste, bei neuen Routen zu pflegen |

Es existiert heute **keine** Route mit einem Repository-Segment im Pfad (kein `/repositories/...`-Muster); Routen sind flach (`/`, `/profile`, `/admin/...`, `/api/...`). Route-Constraint-Muster vorhanden: `{id:guid}` (GitHubAppAdminEndpoints, ScmWorkOrderEndpoints), `{id:long}` (AdminEndpoints Token-Revoke).

---

## 9. Weitere relevante Fakten

- **Zeitanzeige:** Die Statusseite zeigt Zeiten in **UTC** mit expliziter „UTC"-Kennzeichnung (`FmtTime`/`FmtAgo` in `StatusPageComposer`). Es gibt keine Verwendung von `TimeZoneInfo`/lokaler Serverzeit im gesamten Server (`GetLocalNow`/lokale Monatsgrenzen existieren noch nirgends) — die Anforderung „lokale Serverzeit mit erkennbarer Zeitzone" ist ein neuer Aspekt.
- **Lokalisierung:** Alle UI-Texte sind deutsch; HTML-Encoding überall über `E()`/`WebUtility.HtmlEncode`; externe URLs nur nach `IsSafeHttpUrl`-Whitelist verlinkt.
- **Keine Tokens im HTML:** Tokens werden nur einmalig nach Erstellung angezeigt (`.token-once`); Secret-Werte verlassen den `ProtectedSecretStorage` nur Richtung GitHub-API.
- **`appsettings.json`-Defaults:** `GitHub:CacheTtlSeconds=60`, `Page:RefreshSeconds=15`, Discovery defaultmäßig aus.
- **`internal` vs `public`:** `PageShell` ist `internal`, Composer sind `public`; Testprojekt sieht Internals nicht automatisch — Composer-Tests testen die `public` Composer; `internal`-Sichtbarkeit für Tests ggf. prüfen (kein `InternalsVisibleTo` im csproj erkennbar — `EndpointSecurityExtensions` wird nur innerhalb des Servers genutzt).
- **xUnit v3** mit `[Fact]`; kein Trait-/Category-System im StatusServer-Testprojekt.
- Issue-Bezug: Übersetzte Anforderung in `requirement.md` desselben Verzeichnisses; verbindliche Entscheidungen dort (Route über numerische ID, 30-Tage-Trendregel, Stundenfrische, Hintergrund-Erstbefüllung mit persistiertem Fortschritt, serverseitige SVG-Diagramme ohne JS, PR-Ausschluss).
