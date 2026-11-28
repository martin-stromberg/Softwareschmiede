# Abnahmeprüfung – Entwicklungsschritt 1

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- Keine Abweichungen gefunden.

## Hinweise

### Geprüfte Akzeptanzkriterien

1. **`data-theme`-Mechanik unverändert, keine Literal-Farben/JS/externe Ressourcen:** Erfüllt.
   `PageShell.ThemeCss` (`server/Softwareschmiede.StatusServer/Pages/PageShell.cs:31-65`)
   hält die bisherige Struktur: Light-Palette als `:root`-Default,
   `:root[data-theme="dark"]`-Override und
   `@media (prefers-color-scheme: dark) { :root:not([data-theme="light"]) }`
   (explizites Light gewinnt). `ThemeName()` (`PageShell.cs:224-230`) bildet
   weiter `auto`/`light`/`dark` ab. Repo-weite Suche bestätigt: sämtliche
   Hex-Literale stehen ausschließlich in den Variablendefinitionen
   (`PageShell.cs:34-55`, `:73-94`); keine `style=`-Attribute, kein `<script>`,
   kein `<link>`/`@import`/`url()` — das Signet ist Inline-SVG.
   „Precision Operations"-Palette ist umgesetzt (Primary `#2563EB`, neue
   Surface-Stufen `--surface-low/-mid/-high/-highest`, Chip-Tokens
   `--chip-ref/-type/-wait-*`, Rollen-Tokens `--role-admin/-watcher-*`).

2. **Kopfzeile/Nav auf allen angemeldeten Seiten; Admin-Gruppe nur bei
   `IsAdmin`; Watcher-Rollen-Badge; Abmelden POST+Antiforgery:** Erfüllt.
   `AppendShellHeader` (`PageShell.cs:238-279`) rendert die fixierte Kopfzeile
   (`header.shell`, `position: sticky`) mit Signet „Softwareschmiede Status",
   Nav Status/Profil, der Administration-Gruppe (`.nav-group`, CSS-only-Dropdown
   via `:hover`/`:focus-within`, Label-Link führt auf `/admin/users`) nur bei
   `IsAdmin`, `.shell-user` rechts mit Anzeigename und `.role-chip admin|watcher`
   für beide Stufen sowie Logout-`method="post"`-Formular mit
   Antiforgery-Hidden-Feld. Alle Composer-Aufrufstellen übergeben den
   Benutzerkontext (`AdminPagesComposer` 6 Seiten, `AuthPagesComposer.RenderProfile`/
   `RenderAccessDenied`, `StatusPageComposer.Render` via `AppendShellHeader`).

3. **Alle Seiten rendern fehlerfrei:** Erfüllt. Eigenständig verifiziert:
   `dotnet build server/Softwareschmiede.StatusServer.Tests` sauber
   (0 Warnungen/0 Fehler) und `dotnet test` mit
   `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` → **171/171 grün**. E2E-Dumps zeigen
   fehlerfreie Darstellung aller Ansichten.

4. **Markup-Tests angepasst/gehalten + neue Assertions:** Erfüllt. Neue,
   substanzielle Assertions in `StatusPageComposerTests`
   (`Render_ShellHeader_ShowsSignetAndNav`,
   `Render_Navigation_AdminShowsAdminGroupAndLogoutForm`,
   `Render_Navigation_WatcherHidesAdminLinks` inkl. Watcher-Rollen-Chip,
   `Render_Css_UsesPrecisionOperationsPalette`,
   `Render_Footer_ShowsProductNoteAndReloadLink`), `AuthPagesComposerTests`
   (`RenderLogin_Anonymous_ShellHasSignetOnly`,
   `RenderAccessDenied_Watcher_ShowsShellWithoutAdminLinks`) und
   `AdminPagesComposerTests` (`RenderUserList_ShowsAdministrationCrumb`).
   Bestehende Assertions wurden erweitert, nicht ausgedünnt; die
   `data-theme`-/`prefers-color-scheme`-Verträge bleiben abgesichert.

5. **E2E-Nachweis:** Erfüllt. 13 HTML-Dumps + PNGs unter
   `docs/projects/…/e2e-artifacts/`: Status-Seite, Profil und alle drei
   Admin-Seiten je in Light und Dark sowie anonyme Login-Seite. HTML-Inhalt
   geprüft (u. a. `data-theme="light|dark"`, neues Shell-Markup mit echtem
   Antiforgery-Token aus Live-Lauf), drei PNGs (`lightx.png`, `darkx.png`,
   `darkxadmin-users.png`) visuell bestätigt: Shell-Kopfzeile, Admin-Gruppe,
   Rollen-Badge, Breadcrumb „Administration" und beide Farbpaletten korrekt.

### Zusatzprüfungen

- **Anonyme Seiten:** `BeginPage` ohne `user` rendert nur das Signet — im Code
  (`PageShell.cs:248-252`), im Dump `anonxlogin.html` (kein `shell-nav`-Element
  im Body, kein `action="/logout"`) und per Test abgesichert. Ersteinrichtung,
  Anmeldung und „Formular abgelaufen" bleiben anonym.
- **Unbeteiligte Bereiche:** Diff enthält nur die vier Composer-Dateien,
  zugehörige Tests, Hilfe-Doku (`docs/help/status-webseite/`, konsistent
  nachgezogen), `changes.log`, `steps.md` und die E2E-Artefakte. Entfernte
  APIs (`AppendHeader`, `AppendNav`) und Token (`--inst-header`) haben keine
  Referenzen mehr.
- **Test-Plausibilität:** Testsuite eigenständig ausgeführt (s. o.), Behauptung
  „171/171" aus `changes.log` bestätigt.

### Beobachtungen (keine Abweichungen)

- „Fixe Kopfzeile" ist als `position: sticky` umgesetzt — fixiert beim
  Scrollen, bleibt aber im Dokumentfluss; erfüllt die Anforderung, ist nur
  semantisch nicht `position: fixed`.
- Der „Aktualisierungs-Hinweis" (Stand/Aktualisierungs-Intervall) sitzt in der
  Meta-Zeile der Status-Seite, die Fußzeile trägt Produkthinweis + Reload-Link
  (`footer.page-foot`, `href=""` = Reload der aktuellen URL); entspricht der
  Planformulierung „Fuß-/Meta-Zeile".
- `dotnet format --verify-no-changes` wurde vom Prüfer nicht erneut ausgeführt
  (erfordert Lösungs-Build inkl. WPF-App); laut `changes.log` vom
  Entwicklungsschritt gelaufen.
- Die stabile Lane `Softwareschmiede.Tests` wurde vom Prüfer nicht erneut
  durchlaufen — der Diff berührt ausschließlich den StatusServer; dessen
  Testsuite ist vollständig und grün verifiziert.
