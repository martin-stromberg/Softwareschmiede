# Logik: Seitengerüst und Composer

## `PageShell`
Datei: `server/Softwareschmiede.StatusServer/Pages/PageShell.cs`

| Element | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `HtmlContentType` | internal const | `text/html; charset=utf-8` |
| `BasePath` | internal static prop | PathBase-Präfix für Links/Actions/Redirects |
| `ThemeCss` | internal const | Light-`:root`-Palette + `:root[data-theme="dark"]` + `@media (prefers-color-scheme: dark) :root:not([data-theme="light"])`; bettet `DarkThemeVars` zweimal ein |
| `DarkThemeVars` | private const | Deklarationsblock der Dark-Palette (nur Overrides; Light-Tokens ohne Dark-Gegenstück gelten weiter, z. B. `--header-bg`, `--button-fg`, `--ok-border`) |
| `NavCss` | internal const | CSS für `nav.topnav` inkl. `.nav-user`, `form.nav-logout`; wird auch von `StatusPageComposer` eingebettet |
| `Css` | private const | Basis-CSS: `body`, `.page`, `header.top`, `section`, `.msg`, Formulare, `table`, `.pill`, `a.action-link`, `.token-once`, `.empty`, `footer` |
| `BeginPage(sb, title, theme = Auto)` | public | `data-theme` am `<html>`-Tag, Head, `ThemeCss + Css + NavCss`, öffnet `<div class="page">` |
| `ThemeName(theme)` | internal | `auto`/`light`/`dark`-Attributwert |
| `AppendHeader(sb, title)` | public | `<header class="top"><h1>{title}</h1></header>` (dunkle Titelzeile) |
| `AppendNav(sb, user)` | public | `nav.topnav`: Status-, Profil-Link; Admin-Links (`/admin/users`, `/admin/tokens`, `/admin/settings`) nur bei `user.IsAdmin`; `.nav-user` mit UserName + „ · Administration" nur für Admins (Überwacher ohne Rollenanzeige); `form.nav-logout` POST `/logout` mit Antiforgery-Hidden-Feld |
| `AppendMessage(sb, message, isError)` | public | `.msg` / `.msg err` Box |
| `AppendHiddenToken(sb, fieldName, token)` | public | Antiforgery-Hidden-Input |
| `EndPage(sb)` | public | `<footer>softwareschmiede-status · server-gerendert</footer>` + schließende Tags |
| `E(value)` | public | `WebUtility.HtmlEncode` |

## `StatusPageComposer`
Datei: `server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Render(instances, gitHub, refreshSeconds, user)` | public | Eigenes Dokument: `data-theme` aus `user.Theme`, `meta refresh`, Titel „Softwareschmiede-Status", `ThemeCss + Css(eigenes) + NavCss`; `RenderHeader` + `AppendNav` + `.meta-line` (Stand/Intervall/`/status.json`); Instanz-Sections, GitHub-Sections, eigener Footer mit „read-only" |
| `RenderHeader(sb, instances, now)` | private | `header.top` mit `h1` „Softwareschmiede-Status", `.badge online\|offline\|stale` (Logik: keine Instanz → offline „keine Instanz"; connected + stale → „teilweise veraltet"; connected → „online"; sonst „offline"), `span.inst on-dark` je Instanz |
| `RenderInstance` | private | `.stale-note` bei offline/stale; drei Sections „Laufende Aufgaben/Wartet auf Anwender/Letzte SCM-Ereignisse" mit `.src app`- und `.inst`-Tags |
| `RenderWorkItemRow`, `RunPill` | private | Tabellenzeilen; Pill-Mapping pausiert/wartet/läuft |
| `RenderScmEventRow`, `ScmStatusPill` | private | Event-Zeilen; Pill-Mapping Verarbeitet/Abgelehnt/Wartend |
| `RenderGitHubRepository` | private | `.stale-note` bei `Error`; Section mit PR- und Release-Tabellen |
| `AppendLinked`, `IsSafeHttpUrl` | private | http/https-Whitelist für Fremd-URLs |
| `FmtTime`, `ShortId`, `E` | private | Zeitformat, ID-Kürzung, Encoding |
| `Css` | private const | Eigenes Seiten-CSS: `header.top`, `.badge` (+`.dot`), `.meta-line`, `section`, `.src`, `.count`, Tabellen, `.pill`, `.inst(.on-dark)`, `.stale-note`, `.dim`, `.empty`, `footer`, `@media (max-width: 600px)` |

## `AuthPagesComposer`
Datei: `server/Softwareschmiede.StatusServer/Pages/AuthPagesComposer.cs`

| Methode | Gerüst-Aufrufe |
|---------|----------------|
| `RenderRegister(field, token, error)` | `BeginPage` (auto) + `AppendHeader("Softwareschmiede-Status")`, keine Nav |
| `RenderLogin(field, token, error)` | `BeginPage` (auto) + `AppendHeader("Softwareschmiede-Status")`, keine Nav |
| `RenderProfile(user, message, isError)` | `BeginPage(user.Theme)` + `AppendHeader("Profil")` + `AppendNav` |
| `RenderFormExpired()` | `BeginPage` (auto) + `AppendHeader("Softwareschmiede-Status")`, keine Nav |
| `RenderAccessDenied(user?)` | `BeginPage(user?.Theme ?? auto)` + `AppendHeader` + `AppendNav` nur wenn `user` gesetzt |

## `AdminPagesComposer`
Datei: `server/Softwareschmiede.StatusServer/Pages/AdminPagesComposer.cs`

| Methode | Gerüst-Aufrufe (Titel) |
|---------|------------------------|
| `RenderUserList` | `AppendHeader("Benutzerverwaltung")` + `AppendNav` |
| `RenderTokenList` | `AppendHeader("Relay-Tokens")` + `AppendNav` |
| `RenderUserDeleteConfirm` | `AppendHeader("Benutzer löschen")` + `AppendNav` |
| `RenderTokenRevokeConfirm` | `AppendHeader("Token widerrufen")` + `AppendNav` |
| `RenderSettings` | `AppendHeader("Einstellungen")` + `AppendNav` |
| `RenderUpdateInstallStarted` | `AppendHeader("Update wird installiert")` + `AppendNav` |

## Querverweise

- `Program.cs` (Zeile ~153–169): `GET /` ruft `StatusPageComposer.Render` mit `PageUserContext` aus `EndpointSecurityExtensions.BuildUserContextAsync`.
- `AuthEndpoints`/`AdminEndpoints` rufen die Composer statisch; `PageShell.BasePath` wird in `Program` bei gesetztem `PathBase` initialisiert.
