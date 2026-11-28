# Umsetzungsplan: Design-System-Basis „Precision Operations" — Theme-Tokens und gemeinsames Seitengerüst

## Übersicht

`PageShell` wird zum neuen Gerüst umgebaut: Die Token-Palette wechselt auf
„Precision Operations" (Primary `#2563EB`, Light + Dark), und an die Stelle von
`header.top`/`nav.topnav` treten eine fixe (sticky) Shell-Kopfzeile mit
Signet + Navigation + Benutzer-Kontext sowie ein Inhalts-`page-head` mit
optionalem Kontext und eine Footer-/Meta-Zeile mit Reload-Link. Alle drei
Composer werden auf die neuen Bausteine umgestellt; die Markup-Tests werden
fachlich mitgezogen und um Shell-Assertions erweitert.

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|------------------|------------|
| Shell-Kopfzeile | `position: sticky; top: 0` (hell, `var(--surface)`) | „Fixe Kopfzeile" ohne Offset-Buchhaltung eines `fixed`-Elements; bleibt beim Scrollen sichtbar, einfacher ohne JS |
| Administration-Einheit | CSS-only-Dropdown: `.nav-group` mit `:hover`/`:focus-within`-Menü, Label als `<a href="/admin/users">` | Entwurf zeigt Dropdown; `:focus-within` macht es tastaturbedienbar, Label-Link liefert sinnvolles Fallback-Ziel; keine Buttons nötig (Read-only-Vertrag der Status-Seite bleibt) |
| Signet | Inline-SVG (server-/hub-artiges Glyphe) in Primary-Quadrat + Text „Softwareschmiede Status" | Keine externen Ressourcen; Material-Symbols-Icon des Entwurfs wird als freie SVG-Glyphe gemappt |
| Anonyme Seiten | Shell-Header nur mit Signet (kein Nav/User-Block) | Branding-Konsistenz ohne Funktionsänderung; `data-theme="auto"` bleibt |
| Seitentitel | `AppendHeader` → `AppendPageHead(sb, title, context?)`: `h1` im Inhalt + optionale `.crumb`-Kontextzeile | Entwurf hat Produktname im Signet und Seitentitel im Content; Doppel-`h1` entfällt |
| `AppendNav` | Entfällt — Navigation ist Teil von `AppendShellHeader` | Ein Gerüst, ein Baustein; `PageShell.BeginPage` erhält optionalen `user`-Parameter, `StatusPageComposer` ruft `AppendShellHeader` direkt |
| Token-Namen | Bestehende Familien behalten (`--ok-*`, `--err-*`, `--warn-*`, `--pause-*`, `--badge-*`, `--pill-*`, `--src-*`); neue Familien `--surface-*`, `--chip-*`, `--role-*`, `--shadow` | Rückwärtskompatibles Mapping; Inhalts-CSS der Composer läuft in Schritten 2–4 unverändert weiter |
| Footer/Meta-Zeile | `EndPage` rendert Produkt-Fußzeile + Reload-Link (`href=""`); Status-`.meta-line` erhält denselben Reload-Link | „Aktualisierungs-Hinweis und Reload-Link" ohne JS; `href=""` = GET-Reload der aktuellen URL |

## Programmabläufe

### Seitenaufbau angemeldete Seite (neu)

1. `BeginPage(sb, title, theme, user)` — Dokument-Kopf, `data-theme`,
   `ThemeCss + Css + NavCss`; danach `AppendShellHeader(sb, user)` und
   öffnender `<div class="page">`.
2. Composer ruft `AppendPageHead(sb, seitenTitel, context)` — `h1` +
   optionale Kontextzeile (z. B. „Administration").
3. Bestehender Inhalt (unverändert).
4. `EndPage(sb)` — `.page-foot` mit Produkt-Hinweis + `href=""`-Reload-Link.

### Seitenaufbau anonyme Seite

Wie oben, aber `AppendShellHeader(sb, null)` — nur Signet, keine Nav,
kein Benutzer-Block, kein Logout-Formular.

### Status-Seite

`StatusPageComposer.Render` baut den Dokument-Kopf weiter selbst
(Meta-Refresh); danach `AppendShellHeader(sb, user)`, `.page-head` mit
`h1` „Status" + Gesamtstatus-`.badge` (Logik unverändert) + `.inst`-Chips
statt `header.top`, `.meta-line` erweitert um Reload-Link, bestehende
Sections, `.page-foot` mit „read-only"-Hinweis.

### Administration-Gruppe

Nur bei `user.IsAdmin`: `.nav-group` (Label-Link „Administration" +
Untermenü Benutzer/Tokens/Einstellungen). Bei Überwachern wird weder die
Gruppe noch der Text „Administration" gerendert; stattdessen erscheint der
Watcher-Rollen-Chip.

## Neue Klassen

Keine.

## Änderungen an bestehenden Klassen

### `PageShell` (static class)

- **Geänderte Konstanten:**
  - `ThemeCss` — neue Light-Palette (Precision Operations, siehe
    `inventory/design.md`): `--bg #f8f9ff`, `--fg/--label #0b1c30`,
    `--surface #ffffff`, `--surface-low/-mid/-high/-highest` (neu),
    `--border #c3c6d7`, `--border-input #9aa0b4`, `--border-row #e5eeff`,
    `--muted #434655`, `--muted-faint #737686`, `--accent #2563eb`,
    `--accent-hover #004ac6`, `--accent-soft-bg #dbe1ff` (neu),
    `--accent-soft-fg #003ea8` (neu), `--danger/-strong/-strong-hover
    #ba1a1a/#ba1a1a/#93000a`, `--danger-border #ff897d`,
    `--ok-bg #c7ffca`, `--ok-fg #005320`, `--err-bg #ffdad6`,
    `--err-fg #93000a`, `--warn-*` (Amber behalten, entschärft),
    `--pause-bg #d3e4fe`, `--pause-fg #434655`, `--hover #eff4ff`,
    `--badge-online-*` (grün, Container-Familie), `--badge-offline-*`
    (Error-Container), `--badge-stale-*` (Secondary-Container),
    `--src-app #2563eb`, `--src-gh #006329`, `--pill-run-*` (Primary-Fixed),
    `--chip-ref-*`, `--chip-type-*`, `--role-admin-*`, `--role-watcher-*`
    (alle neu), `--shadow` (neu). Entfernt: `--header-bg`, `--header-fg`,
    `--inst-header` (dunkler Header entfällt).
  - `DarkThemeVars` — konsistente Dark-Ableitung: `--bg #0b1220`,
    `--fg #e2e9f8`, `--surface #141d2f`, `--surface-*`-Stufen,
    `--border/-input/-row` dunkel, `--label`, `--muted`, `--muted-faint`,
    `--accent #8faaff`, `--accent-hover #b4c5ff`, `--button-fg #0b1c30`
    (Kontrast), `--accent-soft-*`, `--danger #ff897d`, `--ok-*/--err-*/
    `--warn-*/--pause-*` dunkel, `--hover`, `--badge-*`, `--src-*`,
    `--pill-run-*`, `--chip-*`, `--role-*`, `--shadow`.
  - `NavCss` — wird zum Shell-CSS: `header.shell` (sticky), `.shell-bar`,
    `a.signet`, `.signet-mark`, `.signet-name`, `nav.shell-nav`,
    `.nav-link` (+ aktiver Zustand), `.nav-group`/`.nav-group-menu`
    (Hover/focus-within-Dropdown), `.shell-user`, `.user-name`,
    `.role-chip.admin`/`.watcher`, `form.nav-logout`-Button.
  - `Css` — `header.top`-Regeln entfernen; neu `.page-head`, `.crumb`,
    `.title-row`, `.inst-row`; `.page`-Top-Padding an Shell-Höhe angepasst;
    `footer`/`.page-foot` mit Reload-Link-Optik; Chip-Basisklassen
    (`.chip`, `.role-chip`) ergänzt.
- **Geänderte Methoden:**
  - `BeginPage(sb, title, theme = Auto, user = null)` — neuer optionaler
    Parameter `user`; ruft nach `</head><body>` `AppendShellHeader` auf,
    danach `<div class="page">`.
  - `AppendHeader(sb, title)` → **`AppendPageHead(sb, title, context = null)`**
    (umbenannt): `.page-head` mit `.crumb` (optional, escaped) + `h1`.
  - `AppendNav(sb, user)` → **`AppendShellHeader(sb, PageUserContext? user)`**
    (umbenannt/umgebaut): Signet-Link auf `{BasePath}/`, bei `user != null`
    zusätzlich `nav.shell-nav` (Status, Profil, Admin-Gruppe bei
    `IsAdmin`), `.shell-user` (UserName + `.role-chip` für beide Rollen,
    `form.nav-logout` POST + Antiforgery-Hidden-Feld).
  - `EndPage(sb)` — `.page-foot` mit „softwareschmiede-status ·
    server-gerendert" + `<a href="">Seite neu laden</a>`.
- **Entfernte Methoden:** `AppendHeader`, `AppendNav` (ersetzt).

### `StatusPageComposer` (class)

- **Geänderte Methode `Render`:** nach dem eigenen Head
  `PageShell.AppendShellHeader(sb, user)`; `RenderHeader` wird zu
  `.page-head`-Ausgabe (`h1` „Status" + `.badge` + `.inst`-Chips — Klasse
  `on-dark` entfällt); `.meta-line` erhält Reload-Link; Footer wird
  `.page-foot` (Produkthinweis + „read-only" + Reload-Link).
- **Geändertes `Css`:** `header.top`-Regeln entfernt; `.page-head`-nahe
  Ergänzungen (`.title-row`, `.inst-row`) kommen aus `NavCss` (mit
  eingebettet) — `StatusPageComposer.Css` behält Sections/Tabellen/Pills;
  `.badge` bleibt, Farben über neue `--badge-*`-Tokens.
- **Geänderte Methode `RenderHeader` → `RenderPageHead`:** gleiche
  Zustandslogik, neues Markup (`.page-head` statt `header.top`,
  `.inst` statt `.inst on-dark`).

### `AuthPagesComposer` (static class)

- `RenderRegister`: `AppendPageHead(sb, "Ersteinrichtung")` statt
  `AppendHeader`; inneres `<h1>Ersteinrichtung</h1>` entfällt (Seitentitel
  trägt die Überschrift).
- `RenderLogin`: `AppendPageHead(sb, "Anmeldung")`; inneres `<h1>` entfällt.
- `RenderProfile`: `BeginPage(..., user)` (Shell mit Nav) +
  `AppendPageHead(sb, "Profil", "Konto")`; bisheriger
  `AppendHeader`+`AppendNav`-Aufruf entfällt; innerer Aufbau unverändert.
- `RenderFormExpired`: `AppendPageHead(sb, "Formular abgelaufen")`;
  inneres `<h1>` entfällt.
- `RenderAccessDenied`: `BeginPage(..., user?.Theme ?? Auto, user)` —
  Shell-Header bekommt `user` (anonym → nur Signet); `AppendPageHead(sb,
  "Zugriff verweigert")`; inneres `<h1>` entfällt.

### `AdminPagesComposer` (static class)

- Alle Render-Methoden: `BeginPage(..., user)` + `AppendPageHead(sb, titel,
  "Administration")`; `AppendHeader`/`AppendNav`-Aufrufe entfallen;
  `<h1>`-Duplikate in den Bestätigungs-Sections bleiben vorerst als
  Section-Überschriften (`h2`/`h1` in `<section>`) bestehen — Inhalte sind
  Schritt-4-Thema; lediglich Gerüst-Aufrufe wechseln.

Konkret:
- `RenderUserList` → `AppendPageHead(sb, "Benutzerverwaltung", "Administration")`
- `RenderTokenList` → `AppendPageHead(sb, "Relay-Tokens", "Administration")`
- `RenderUserDeleteConfirm` → `AppendPageHead(sb, "Benutzer löschen", "Administration / Benutzerverwaltung")`
- `RenderTokenRevokeConfirm` → `AppendPageHead(sb, "Token widerrufen", "Administration / Relay-Tokens")`
- `RenderSettings` → `AppendPageHead(sb, "Einstellungen", "Administration")`
- `RenderUpdateInstallStarted` → `AppendPageHead(sb, "Update wird installiert", "Administration / Einstellungen")`

## Datenbankmigrationen

Keine.

## Validierungsregeln

Keine.

## Konfigurationsänderungen

Keine.

## Seiteneffekte und Risiken

- **Wörtliche Markup-Tests brechen erwartbar:** `class="inst on-dark"`,
  `NotContain("Administration")`-Fall (Watcher — muss weiterhin sauber
  bleiben: Gruppe wird nur bei `IsAdmin` gerendert, Watcher-Chip heißt
  „Überwacher"), `white-space: nowrap`-Verbot (Shell-CSS darf kein
  `nowrap` einführen), `NotContain("<button")` nach Logout-Button
  (Dropdown ohne `<button>` bauen), `background: #f4f5f7`-Verbot (Palette
  ändert sich ohnehin).
- **Watcher-403-Seite:** `AdminUserTests` verlangt `NotContain("/admin/users")`
  — die anonyme/Watcher-Shell darf keine Admin-Links enthalten (gewährleistet,
  da Admin-Gruppe nur bei `IsAdmin` gerendert wird).
- **Profil-Theme-Test:** `ProfileTests` prüft `data-theme="dark"` auf `/`,
  `/admin/users`, `/profile` — `BeginPage`-`user`-Pfad muss `user.Theme`
  weiter an `data-theme` durchreichen.
- **Sticky-Header:** Bei sehr langen Admin-Tabellen bleibt die Kopfzeile
  stehen — bewusste Designentscheidung (Entwurf: fixed).

## Umsetzungsreihenfolge

1. **PageShell umgebaut** (Palette, Shell-Header, PageHead, Footer, Chips)
   - Voraussetzungen: keine
   - Beschreibung: `ThemeCss`/`DarkThemeVars`/`Css`/`NavCss` ersetzen;
     `BeginPage` (user-Parameter), `AppendShellHeader`,
     `AppendPageHead`, `EndPage`; `AppendHeader`/`AppendNav` entfernen.
2. **Composer umgestellt**
   - Voraussetzungen: Schritt 1
   - Beschreibung: `AuthPagesComposer`, `AdminPagesComposer`,
     `StatusPageComposer` auf neue Bausteine umstellen (Aufrufe, Titel,
     Kontextzeilen; Status-`RenderHeader` → `.page-head`).
3. **Tests angepasst und erweitert**
   - Voraussetzungen: Schritte 1–2
   - Beschreibung: gebrochene Assertions fachlich korrigieren;
     neue Assertions für Signet/Kopfzeile, Admin-Gruppe (Admin ja /
     Watcher nein), Rollen-Badge beider Rollen, Token-Palette
     (`--accent: #2563eb` o. ä.), Footer-Reload-Link.
4. **Build + Testlauf + Format-Check**
   - Voraussetzungen: Schritte 1–3
   - Beschreibung: `dotnet build`, `dotnet test
     server/Softwareschmiede.StatusServer.Tests` (mit
     `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`), `dotnet format --verify-no-changes`.
5. **E2E-Nachweis**
   - Voraussetzungen: Schritt 4
   - Beschreibung: Kestrel-Instanz mit Temp-DB starten, Admin registrieren,
     anmelden, angemeldete Seite(n) in Light und Dark als HTML-Dump unter
     `docs/projects/task-issue-500-…/e2e-artifacts/` ablegen; PNG-
     Screenshots per Headless-Chrome; Sichtprüfung jeder PNG.

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft? |
|--------------------|------------|---------------------|
| `Render_ShellHeader_ShowsSignetAndNav` | `StatusPageComposerTests` | `class="shell"`, `signet`, „Softwareschmiede Status", Nav-Links Status/Profil |
| `Render_ShellHeader_AdminShowsAdminGroup` | `StatusPageComposerTests` | `nav-group`, „Administration", drei Admin-Links (erweitert bestehenden Nav-Test oder separat) |
| `Render_ShellHeader_WatcherShowsRoleChip` | `StatusPageComposerTests` | `role-chip watcher` + „Überwacher"; kein „Administration" |
| `Render_ShellHeader_AdminShowsRoleChip` | `StatusPageComposerTests`/`PageShellTests` | `role-chip` + „Administration" |
| `Render_AnonymousShell_NoNavNoLogout` | `AuthPagesComposerTests` | Login: Signet vorhanden, kein `nav.shell-nav`, kein `action="/logout"` |
| `Render_Css_UsesPrecisionOperationsPalette` | `StatusPageComposerTests` | `#2563eb`, `--bg: #f8f9ff`, kein Hex außerhalb Variablen (Spot-Check) |
| `EndPage`/Footer-Reload-Link | `PageShellTests` oder in Composer-Tests | `<a href="">` Reload-Link in `.page-foot` |
| `AppendPageHead_ContextLine` | `AdminPagesComposerTests` | `.crumb` mit „Administration" auf Admin-Seiten |

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `Render_NoInlineStyles` | `class="inst on-dark"` → `class="inst"` (heller Header) |
| `Render_Navigation_*` (2 Tests) | Assertion-Texte auf neue Shell-Klassen erweitern (`nav.shell-nav`, `nav-group`, `role-chip`) |
| `Render_AppSections_CarryInstanceTag` | prüfen: `class="inst">Instanz ` bleibt bestehen (Section-Tags unverändert) — kein Bruch erwartet |
| `Render_Css_DefinesThemeVariablesAndMediaQuery` | bleibt gültig (Mechanik unverändert); Palette-Assertions ergänzen |

### E2E-Tests (Pflicht)

Keine neuen automatisierten E2E-Testmethoden: Die Gerüst-Umstellung wird über
die angepassten Markup-Tests abgesichert; der vorgeschriebene E2E-Nachweis
erfolgt als HTML-Dump + Screenshot (siehe Umsetzungsreihenfolge Schritt 5 —
Projektplan-Konvention statt FlaUI, da StatusServer-Seiten server-gerendertes
HTML ohne Desktop-UI sind). Bestehende Flow-Tests (`StatusServerUserFlowTests`,
`SetupAndAuthTests`, `ProfileTests`, `AdminUserTests`) müssen grün bleiben.

## Offene Punkte

Keine.
