# Tasks: Design-System-Basis „Precision Operations" — Theme-Tokens und gemeinsames Seitengerüst

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Theme-Tokens | `ThemeCss` Light-Palette auf „Precision Operations" umstellen (Primary `#2563EB`, Surface-Stufen, semantische Container-Farben, neue `--chip-*`/`--role-*`/`--shadow`-Tokens) | Offen | — |
| 2 | Theme-Tokens | `DarkThemeVars` konsistent auf die neue Palette ableiten (dunkle Surfaces, aufgehellter Akzent, `--button-fg` für Dark setzen) | Offen | — |
| 3 | Gerüst-CSS | `NavCss` als Shell-CSS umbauen (`header.shell` sticky, `.shell-bar`, `.signet`, `nav.shell-nav`, `.nav-group`-Dropdown, `.shell-user`, `.role-chip`, `form.nav-logout`) | Offen | — |
| 4 | Gerüst-CSS | `Css` umbauen (`header.top` entfernen, `.page-head`/`.crumb`/`.title-row`/`.inst-row` neu, `.page`-Padding, `.page-foot` mit Reload-Link, `.chip`-Basisklassen) | Offen | — |
| 5 | `PageShell` | `BeginPage` um optionalen `user`-Parameter erweitern und Shell-Header vor `.page` rendern | Offen | — |
| 6 | `PageShell` | `AppendShellHeader(sb, user)` implementieren: Signet-Link, Nav (Status/Profil), Admin-Gruppe nur bei `IsAdmin`, `.shell-user` mit Rollen-Chip beider Rollen, Logout-POST + Antiforgery; anonyme Variante nur Signet | Offen | — |
| 7 | `PageShell` | `AppendPageHead(sb, title, context)` implementieren (`h1` + optionale `.crumb`-Kontextzeile); `AppendHeader`/`AppendNav` entfernen | Offen | — |
| 8 | `PageShell` | `EndPage` mit `.page-foot` (Produkthinweis + `href=""`-Reload-Link) umbauen | Offen | — |
| 9 | `StatusPageComposer` | `Render` auf Shell-Header + `.page-head` (h1 „Status" + Badge + `.inst`-Chips) umstellen; `.meta-line` und Footer mit Reload-Link; `header.top`-CSS entfernen | Offen | — |
| 10 | `AuthPagesComposer` | Alle fünf Seiten auf neues Gerüst umstellen (anonym: Signet-only; `AppendPageHead`-Titel, doppelte `h1` entfernen; Profil mit Shell + Kontext) | Offen | — |
| 11 | `AdminPagesComposer` | Alle sechs Seiten auf neues Gerüst umstellen (`AppendPageHead` mit „Administration"-Kontext) | Offen | — |
| 12 | Tests | `StatusPageComposerTests`: gebrochene Assertions anpassen (`inst`, Shell-Klassen) + neue Shell-/Admin-Gruppen-/Rollen-Chip-/Paletten-Assertions | Offen | — |
| 13 | Tests | `AuthPagesComposerTests`: anonyme Shell ohne Nav/Logout assertieren | Offen | — |
| 14 | Tests | `AdminPagesComposerTests`: Kontextzeilen-Assertion ergänzen | Offen | — |
| 15 | Verifikation | `dotnet build` + `dotnet test server/Softwareschmiede.StatusServer.Tests` (mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`) + `dotnet format --verify-no-changes` | Offen | — |
| 16 | E2E-Nachweis | Kestrel-Instanz, HTML-Dumps ≥1 angemeldete Seite Light+Dark + PNG-Screenshots unter `e2e-artifacts/`; Sichtprüfung | Offen | — |
| 17 | Docs | `changes.log`, `docs/help/` (Status-Webseite), README-Prüfung | Offen | — |
