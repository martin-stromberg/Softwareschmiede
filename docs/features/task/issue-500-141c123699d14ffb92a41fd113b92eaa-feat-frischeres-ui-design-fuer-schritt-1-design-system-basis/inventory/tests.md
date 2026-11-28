# Tests

## Testklassen

### `StatusPageComposerTests` (`server/Softwareschmiede.StatusServer.Tests/Status/StatusPageComposerTests.cs`)

- `Render_OnlineInstance_ContainsAllSectionsAndNoButtons` — Meta-Refresh, Sections, `badge online`; nach Entfernen des Logout-Buttons `<button type="submit">Abmelden</button>` darf kein `<button` mehr vorkommen (Read-only-Vertrag).
- `Render_Navigation_AdminShowsAdminLinksAndLogoutForm` — `action="/logout"`, Antiforgery-Feld, `href="/profile"`, `href="/admin/users|tokens|settings"`, Benutzername.
- `Render_Navigation_WatcherHidesAdminLinks` — `action="/logout"` vorhanden; `NotContain` für `/admin/users`, `/admin/tokens`, `/admin/settings` **und** den Text `Administration`.
- `Render_References_RenderedAsGitHubLinks` — hrefs der Referenzen.
- `Render_DisconnectedInstance_ShowsOfflineNote` — „offline seit", `badge offline`.
- `Render_NoInstances_ShowsEmptyState` — Leerzustand, `badge offline`.
- `Render_GitHubError_ShowsErrorWithTimestamp` — Fehlerhinweis.
- `Render_UserContent_IsHtmlEncoded` — XSS-Escaping.
- `Render_NullCollections_RenderEmptySections` — defensive Null-Listen.
- `Render_NonHttpScheme_UrlRenderedAsTextOnly` — Scheme-Whitelist.
- `Render_AppSections_CarryInstanceTag` — `class="inst">Instanz ` ≥ 3×.
- `Render_Css_AllowsWrappingForMobile` — `white-space: nowrap` nur in der einen erlaubten Regel `td.num, td.right { white-space: nowrap; }`; Viewport-Meta vorhanden.
- `Render_DarkTheme_SetsDataThemeOnHtmlTag` — `data-theme="dark"`.
- `Render_Css_DefinesThemeVariablesAndMediaQuery` — `--bg:`, `:root[data-theme="dark"]`, `@media (prefers-color-scheme: dark)`, `:root:not([data-theme="light"])`, `color-scheme` light/dark, `NotContain("background: #f4f5f7")`.
- `Render_NoInlineStyles` — `NotContain("style=")`, `class="inst on-dark"`, `class="count gap-top"`.

### `AuthPagesComposerTests` (`…/Pages/AuthPagesComposerTests.cs`)

- `RenderRegister_ContainsFormAndToken` / `RenderRegister_ShowsUserNameRules` / `RenderRegister_Error_IsEncoded`
- `RenderLogin_ContainsFormAndToken` / `RenderLogin_Error_IsShown`
- `RenderProfile_ContainsUserAndPasswordForm` — u. a. `action="/logout"`.
- `RenderProfile_ShowsThemeSelectWithCurrentValue` — `<select name="theme">`, Optionen mit `selected`.
- `RenderProfile_DarkTheme_SetsDataThemeAttribute` — `data-theme="dark"`.
- `RenderLogin_Anonymous_RendersAutoTheme` — `data-theme="auto"`.
- `RenderProfile_Watcher_ShowsDisplayName` — „Stufe &#220;berwacher", nicht „Ueberwacher".
- `RenderAccessDenied_ContainsReasonAndLink` / `RenderFormExpired_ContainsReasonAndLink`

### `AdminPagesComposerTests` (`…/Pages/AdminPagesComposerTests.cs`)

- `RenderUserList_ShowsRowsActionsAndLastAdminHint` — Tabellen/Pills/Aktions-Actions, „letzter Admin", disabled-Buttons (Regex), Zeichensatz-Hinweis.
- `RenderUserList_AdminTheme_SetsDataTheme` — `data-theme="dark"`.
- `RenderTokenList_*` — Zeilen, Einmal-Klartext, Fehlerbox, Leerzustand.
- `RenderSettings_*` — Sitzungsdauer, Update-Sektion, Stale-Lock/Reset.
- `RenderUpdateInstallStarted_ExplainsRestart`
- `RenderUserList_MessageEncoded_AndAdminNavVisible` — `href="/admin/users|tokens|settings"`.
- `RenderUserDeleteConfirm_*` / `RenderTokenRevokeConfirm_*`

### Endpunkt-/E2E-Tests (Funktionsverträge, kein Gerüst-Markup)

- `SetupAndAuthTests`, `ProfileTests` (`data-theme="dark"` auf `/`, `/admin/users`, `/profile`), `AdminUserTests` (Watcher-403-Seite: `NotContain("/admin/users")`), `AdminTokenTests`, `AdminSettingsTests`, `AdminUpdateSettingsTests`, `StatusServerUserFlowTests`, `StatusServerUpdateFlowTests`.

## Hilfsmethoden

- `StatusWebApplicationFactory` (`…/StatusWebApplicationFactory.cs`) + `TestSupport/`: In-Memory-/Temp-DB-Host für Endpunkt-Tests, Seeder (`CreateUserAsync`), Form-POST-Helper (`PostFormAsync`, `RefreshAntiforgeryAsync`), `TestTimeProvider`.
