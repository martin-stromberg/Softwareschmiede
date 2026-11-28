# Bestandsaufnahme: Umsetzung des Stitch-Redesigns der Status-Webseite (Issue #500)

**Basis:** Vollständige Feature-Bestandsaufnahme aus der Design-Phase unter
`docs/features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/`
— stichprobenartig gegen den Code verifiziert (2026-11-28, Branch
`task/issue-500-…-feat-frischeres-ui-design-fuer`): alle Pfade, Klassennamen und
Mechanismen (Composer, `PageShell.ThemeCss`, Endpunkte, `StatusSnapshotProjector`,
Test-Helper) treffen weiterhin zu. Detailseiten (hier nur verlinkt, nicht wiederholt):

- [Feature-Inventory: Übersicht + Zusammenfassung](../../features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/inventory.md)
- [`PageShell`, Design-Tokens, `PageUserContext`, `ThemePreference`](../../features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/inventory/pages-shell.md)
- [Status-Übersicht `/` — `StatusPageComposer` inkl. Datenmodelle](../../features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/inventory/status-page.md)
- [Login/Registrierung/Profil/Access-Denied/Formular-abgelaufen — `AuthPagesComposer`](../../features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/inventory/auth-pages.md)
- [Benutzer/Tokens/Einstellungen + Zwischenseiten — `AdminPagesComposer`](../../features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/inventory/admin-pages.md)
- [Endpunkte, Antiforgery, POST-only-Interaktionsmodell](../../features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/inventory/endpoints.md)
- [Datenmodelle, Enums, Konstanten](../../features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/inventory/models.md)
- [Tests, Test-Ausgangszustand, redesign-relevante Markup-Assertions](../../features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/inventory/tests.md)

**Design-Vorlage (bestätigt):** `docs/design/status-webseite-stitch/` — 15 Ansichten
als Stitch-HTML (`{slug}.html`), Light-/Dark-PNGs, Composite-Nachweise,
Roh-JSON (`_gen_{slug}.json`); README dort beschreibt Projekt/Design-System
„Precision Operations" (Inter + JetBrains Mono, Primary `#2563EB`). Die HTML-Dateien
sind statische Exporte — semantische/visuelle Vorlage, kein lauffähiger Code.

## Status-Server-Code: Ort, Entry-Point, Routing/Rendering

- **Projekt:** `server/Softwareschmiede.StatusServer/` (`Microsoft.NET.Sdk.Web`,
  `net11.0`). **Separat betriebene Deploy-Einheit** (Kestrel, Self-Update via
  `msTools.Updater`), nicht Teil der WPF-App — die App liefert nur Daten per
  SignalR (README.md:221). „Lokal gehostet" heißt hier: eigener Prozess,
  startbar per `dotnet run --project server/Softwareschmiede.StatusServer`
  (kein `launchSettings.json`; URL via `ASPNETCORE_URLS`/Kestrel-Default,
  SQLite-DB unter `data/statusserver.db` im Content-Root oder
  `Data:DatabasePath`).
- **Entry-Point:** `server/Softwareschmiede.StatusServer/Program.cs` —
  Minimal-API-Setup: DI-Registrierung (Zeilen 19–120),
  `StatusServerDatabaseInitializer.InitializeAsync` (Zeile 124–125, Migrationen +
  Rollen-Seeding), `PathBase`-Behandlung inkl. `PageShell.BasePath` (133–138),
  persistierte Update-Einstellungen (142), Pipeline `UseForwardedHeaders /
  UseAuthentication / UseAuthorization / UseAntiforgery` (144–147).
- **Routing:** `app.MapHub<StatusRelayHub>("/relay")` (149),
  `MapAuthEndpoints()` / `MapAdminEndpoints()` (150–151, in
  `Endpoints/AuthEndpoints.cs` bzw. `AdminEndpoints.cs`), `GET /` (153–169) und
  `GET /status.json` (171–184) direkt in `Program.cs`. Komplette Routentabelle:
  [endpoints.md](../../features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/inventory/endpoints.md).
- **Rendering:** `GET /` injiziert `InstanceSnapshotCache` + `GitHubStatusService`
  + `StatusPageComposer` + `PageUserContext` (via
  `EndpointSecurityExtensions.BuildUserContextAsync`) und liefert
  `composer.Render(...)` als `Results.Content(html, PageShell.HtmlContentType)`
  (`text/html; charset=utf-8`). Alle Seiten = `StringBuilder`-HTML mit
  `const string`-CSS-Literalen im C#-Code — **kein Razor, kein JS, keine externen
  Assets**. Schriftarten des Stitch-Entwurfs (Inter/JetBrains Mono) müssen daher
  per `font-family`-Stack mit System-Fallbacks abgebildet werden (kein
  Webfont-Download möglich ohne neue Asset-Strategie).

## Theme-/Token-System (Issue #489, bereits gemergt)

- `PageShell.ThemeCss` (`Pages/PageShell.cs`): ~40 CSS Custom Properties, Light
  als `:root`-Default, Dark als `DarkThemeVars`-Block zweimal eingesetzt —
  `:root[data-theme="dark"]` **und**
  `@media (prefers-color-scheme: dark) → :root:not([data-theme="light"])`.
  Token-Gruppen und Light/Dark-Werte vollständig in
  [pages-shell.md](../../features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/inventory/pages-shell.md)
  dokumentiert — **das Redesign muss auf diese Tokens aufsetzen** (Tests
  verbieten u. a. Literal-Hexfarben außerhalb der Variablen und `style=`-Attribute).
- `data-theme` am `<html>`-Tag: `auto` für anonyme Seiten, `user.Theme`
  (`ThemePreference Auto/Light/Dark`, Spalte `AspNetUsers.Theme`) für
  angemeldete; Override via `POST /profile/theme` im Profil.
- `StatusPageComposer` nutzt `ThemeCss` + `NavCss` + eigenes `Css` (eigener
  Dokument-Aufbau mit Meta-Refresh), `AuthPagesComposer`/`AdminPagesComposer`
  nutzen `BeginPage` (Theme + Basis-CSS + Nav-CSS gebündelt).

## Datenfluss pro Ansicht

| Ansicht | Datenquelle |
|---------|-------------|
| `/` Status | `InstanceSnapshotCache` (Singleton, `Status/InstanceSnapshotCache.cs`; gefüllt vom SignalR-Hub `StatusRelayHub` via `RegisterInstance`/`PushSnapshot`, Token-auth via `RelayTokenValidator`) + `GitHubStatusService` (`GitHub/`, HttpClient `api.github.com`, Config `GitHub:Repositories/Token/CacheTtlSeconds=60`) |
| `/profile` | `UserManager<ApplicationUser>` / `PageUserContext` (Theme aus `AspNetUsers.Theme`) |
| `/admin/users` | `UserAdminService.ListUsersAsync` → `UserAdminListItem` (Scoped, `Security/UserAdminService.cs`) |
| `/admin/tokens` | `RelayTokenService` (Scoped) + `RelayTokenPlaintextStore` (Singleton, einmaliger Klartext via `?created={key}`) |
| `/admin/settings` | `ServerSettingsService` (`ServerSetting`-Key/Value-Tabelle: Sitzungsdauer, Update-Settings) + `StatusServerUpdateService`/`UpdateStatusMapper` → `StatusServerUpdateStatus` |

**Aufgaben/SCM-Ereignisse werden bereits gerendert.** Die Sektionen
„Laufende Aufgaben (n)", „Wartet auf Anwender (n)" und „Letzte SCM-Ereignisse (n)"
stehen in `StatusPageComposer.cs:133,152,170` und befüllen die Tabellen aus
`StatusSnapshot.WorkItems` bzw. `StatusSnapshot.ScmEvents`. Der Stitch-Entwurf
`status-aufgaben` (prominente „Aktuelle Aufgaben"-Section + SCM-Feed) ist also ein
**Re-Layout vorhandener Daten**, keine neue Datenquelle.

Serverseitige Herkunft dieser Daten (App-Seite, `src/Softwareschmiede/`):
`Application/Services/StatusSnapshotProjector.cs` projiziert read-only aus
`SoftwareschmiedeDbContext` — `WorkItems` (nur `ActiveOrWaitingStatuses`, inkl.
`IssueReference`, `PullRequests`, `GitRepository`; Live-`RunStatus` aus
`IRunningAutomationStatusSource`, `HasActiveRun` via `WorkItemRunActivity`) und
`ScmIncomingEvents` (Top 20 jüngste + blockierende, `MaxScmEvents = 20`;
`ReferenceDisplay`/`Url` aus `ScmEventStore.Observation`-JSON). Push durch
`RemoteStatusRelayService` (BackgroundService) → `RemoteStatusRelayClient`
(SignalR auf `{RemoteStatusUrl}/relay`); Konfiguration in den App-Einstellungen
(„Remote-Übersicht": Enabled, URL, Token, Instanz-Name/-ID via `AppSettingService`).

**Aktuell nicht gerenderte, aber verfügbare Snapshot-Felder** (potenziell
relevant für Stitch-Details): `StatusSnapshot.AppVersion`,
`RunningAutomationsCount`, `CreatedUtc`, `ProtocolVersion`,
`InstanceSnapshotView.RegisteredUtc`; `StatusSnapshotWorkItem.Purpose` (Art/Zweck —
der Stitch-Entwurf zeigt „Art/Zweck", müsste ergänzt werden) sowie PR-`Title`/
`Status` (bisher nur „PR #n"). Keine neuen Contracts nötig — alle Felder werden
bereits übertragen.

## Test- und E2E-Infrastruktur

- **Testprojekt:** `server/Softwareschmiede.StatusServer.Tests` (xunit.v3,
  `Microsoft.AspNetCore.Mvc.Testing`). `StatusWebApplicationFactory.cs` =
  `WebApplicationFactory<Program>` mit isolierter Temp-SQLite-DB je Instanz
  (`DatabasePathOverride` für Neustart-Tests), Update-Subsystem hermetisch
  deaktiviert. `Program` ist `public partial` genau dafür (Program.cs:189).
- **Test-Support:** `TestSupport/AuthTestClient.cs` (Cookie-erhaltender
  HttpClient: `RegisterFirstUserAsync`, `LoginAsync`, `PostFormAsync` mit
  automatischem Antiforgery-Token), `TestSupport/StatusServerDbSeeder.cs`
  (User/Relay-Token/Session-Dauer/Theme direkt in die DB),
  `StatusServerTestDb`, `TestTimeProvider`, `TempUpdateSource`/`UpdateTestFactory`.
- **E2E-Nachweis mit Daten auf der Status-Seite:**
  `E2E/StatusServerUserFlowTests.cs` und `Relay/StatusRelayRoundtripTests.cs`
  bauen eine **echte `HubConnection`** (`Microsoft.AspNetCore.SignalR.Client`)
  gegen die In-Memory-Factory, rufen `RegisterInstance` +
  `PushSnapshot` (echtes `StatusSnapshot`-DTO) auf und prüfen dann das gerenderte
  HTML / `/status.json`. Es gibt **keinen Seed-/Demo-Modus im Server selbst** —
  Instanzdaten kommen nur per Relay-Push (echte App oder SignalR-Client wie in
  den Tests).
- **Screenshot-/Artefakt-Konvention:** In dieser Umgebung **kein
  Browser-Automatisierungs-Tool** — Präzedenzfall Issue #488: real gestartete
  Kestrel-Instanz (`http://127.0.0.1:5099`, Temp-Content-Root, eigene DB), echte
  HTTP-Flows, gerenderte HTML-Seiten als Belege unter
  `docs/features/task/issue-488-…/e2e-artifacts/` abgelegt. Stitch-PNGs dienten
  nur der Design-Phase; für die Umsetzung sind HTML-Dumps (+ ggf. lokale
  Composite-Erzeugung) das Nachweisformat.
- **35 StatusServer-Tests prüfen wörtliches Markup** (Pfade, `class="msg"`,
  `__RequestVerificationToken`, `data-theme`, `badge …`, `pill …`, `inst on-dark`,
  `count gap-top`, `action-link danger`, `NotContain("style=")`,
  `white-space: nowrap`-Einschränkung, deutsche Texte) — vollständige Liste:
  [tests.md „Für das Redesign relevante Markup-Assertions"](../../features/task-issue-500-141c123699d14ffb92a41fd113b92eaa-feat-frischeres-ui-design-fuer/inventory/tests.md).
  Sie bilden den Funktionsvertrag, den das Redesign erhalten bzw. bewusst anpassen
  muss.
- **Test-Ausgangszustand:** alle drei regulären CI-Lanes fehlerfrei
  (StatusServer 165/165, Unit 2880/3 übersprungen, Integration 437/437),
  TRX-Belege unter `docs/features/task-issue-500-…/test-results/`.
  `OsInterface`-Lane enthält keine StatusServer-Tests (für dieses Projekt
  ohne Befundwert).

## Build-/Test-Kommandos

Quellen: `.github/workflows/pr-staging-ci.yml` (Lanes), CLAUDE.md (Regeln).

```bash
# Voller Build VOR jedem dotnet test (CLAUDE.md; nie --no-build lokal)
dotnet build server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj -c Debug

# Primärlane für dieses Projekt (ungefiltert)
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj -c Debug

# Reguläre Lanes (falls berührt)
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj -c Debug --filter "Category!=OsInterface"
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj -c Debug --filter "Category!=OsInterface"

# Format-Check (CI/Pre-Push-Spiegel; ohne --verify-no-changes fixt er)
dotnet format Softwareschmiede.slnx --verify-no-changes

# Server lokal starten (manuelle Sichtprüfung; erster Aufruf → /register)
dotnet run --project server/Softwareschmiede.StatusServer
```

Regeln aus CLAUDE.md: `dotnet test` **niemals im Hintergrund** ausführen
(Build-Lock-Hook); `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` bei jedem Lauf in
dieser Sandbox inline setzen; `Category=OsInterface` separat bzw. hier gar nicht
relevant.

## Einschränkungen und Stolpersteine für die Umsetzung

- **Self-Hosting:** NIEMALS eine laufende `Softwareschmiede.App.exe` beenden —
  die Agent-Session kann darin gehostet sein. Bei Build-Locks (MSB3026/MSB3027)
  auf Teil-Builds ausweichen (StatusServer/StatusContracts sind von der App
  unabhängig — `dotnet build server/…` bzw. `src/Softwareschmiede.StatusContracts`
  reicht hier) und den Anwender informieren.
- **`nul`-Umleitungen** in Bash/PowerShell verboten (`> /dev/null` bzw.
  `> $null`).
- **PR-Checks:** `--watch --fail-fast`; Commit-Messages mit `Closes #500`.
- **Strikt JS-frei:** keine JS-Abhängigkeiten aus dem Stitch-HTML übernehmen —
  Interaktionen bleiben Links + POST-Formulare mit `__RequestVerificationToken`;
  Bestätigungen als GET-Zwischenseiten.
- **Bekannte Lücke:** `GET /login` rendert auch ohne Benutzerkonto (Redirect auf
  `/register` nur für geschützte Seiten via `StatusServerCookieEvents`).
- **Testvertrag:** wörtliche Markup-Assertions (s. oben) — voraussichtlich
  anzupassende Tests kennzeichnen und in denselben Schritten mitziehen.
- `status.html` fehlt im Stitch-Ordner (erster Screen, kein Export) — die
  Light-Status-Ansicht ist nur als PNG vorhanden; `status-aufgaben.html` enthält
  die erweiterte Variante als Referenz.
