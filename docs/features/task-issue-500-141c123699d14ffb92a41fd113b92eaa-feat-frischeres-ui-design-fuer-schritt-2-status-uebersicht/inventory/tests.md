# Bestandsaufnahme: Tests

## Testklassen

### `StatusPageComposerTests`
Datei: `server/Softwareschmiede.StatusServer.Tests/Status/StatusPageComposerTests.cs`

- `Render_OnlineInstance_ContainsAllSectionsAndNoButtons` — meta-refresh, viewport, alte Sektionsnamen („Laufende Aufgaben", „Wartet auf Anwender", „Letzte SCM-Ereignisse", „Offene Pull Requests", „Letzte Releases"), `badge online`, Read-only (kein `<button>` außer Abmelden)
- `Render_ShellHeader_ShowsSignetAndNav` — Shell-Kopfzeile/Nav (Schritt-1-Gerüst)
- `Render_Navigation_AdminShowsAdminGroupAndLogoutForm` — Logout-POST + Antiforgery, Admin-Gruppe, Rollen-Chip
- `Render_Navigation_WatcherHidesAdminLinks` — Watcher ohne Admin-Links, `.role-chip watcher`
- `Render_References_RenderedAsGitHubLinks` — Issue-/PR-/Release-/Event-Links
- `Render_DisconnectedInstance_ShowsOfflineNote` — „offline seit", `badge offline`
- `Render_NoInstances_ShowsEmptyState` — „Keine App-Instanz hat bisher Daten geliefert", `badge offline`
- `Render_GitHubError_ShowsErrorWithTimestamp` — „GitHub-Abruf f", Fehlertext
- `Render_UserContent_IsHtmlEncoded` — XSS-Escaping
- `Render_NullCollections_RenderEmptySections` — null-Listen-Toleranz (M4)
- `Render_NonHttpScheme_UrlRenderedAsTextOnly` — Scheme-Whitelist (M5)
- `Render_AppSections_CarryInstanceTag` — `.inst`-Tag in den drei alten Sektionen
- `Render_Css_AllowsWrappingForMobile` — kein `white-space: nowrap` außer `td.num, td.right`
- `Render_DarkTheme_SetsDataThemeOnHtmlTag` — `data-theme="dark"`
- `Render_Css_DefinesThemeVariablesAndMediaQuery` — Theme-Token-Vertrag
- `Render_NoInlineStyles` — kein `style=`
- `Render_Css_UsesPrecisionOperationsPalette` — `#2563eb`, Chip-/Rollen-Tokens
- `Render_Footer_ShowsProductNoteAndReloadLink` — `page-foot`, Reload-Link

### `StatusRelayRoundtripTests`
Datei: `server/Softwareschmiede.StatusServer.Tests/Relay/StatusRelayRoundtripTests.cs`

- `RegisterAndPushSnapshot_InstanceAppearsOnline` — echte `HubConnection` (Long-Polling) → Instanz online auf Seite + JSON; **assertiert aktuell „Laufende Aufgaben" im HTML**
- Weitere Fälle: Protokollversion, Push ohne Registrierung, ungültiges/widerrufenes/fehlendes Token, Disconnect → `connected:false`/`isStale:true`

### `StatusServerUserFlowTests`
Datei: `server/Softwareschmiede.StatusServer.Tests/E2E/StatusServerUserFlowTests.cs`

- `HappyPath_FullSetupToRelayFlow` — Registrierung → Überwacher + Token → Relay-Snapshot → `badge online` auf `/`
- `RegistrationClosed_AndUnauthenticatedRedirect` — Redirect-Verträge
- `Restart_SameDatabase_AllStateSurvives` — Persistenz
- `Theme_SurvivesServerRestart` — `data-theme="dark"` nach Neustart

## Hilfsmethoden

### `StatusServerDbSeeder` (`TestSupport`)
- `CreateUserAsync`, `SeedRelayTokenAsync`, `RevokeRelayTokenAsync`, `SetSessionDurationAsync`, `GetUserThemeAsync` u. a.

### `AuthTestClient` (`TestSupport`)
- `Create(factory)`, `RegisterFirstUserAsync`, `LoginAsync`, `RefreshAntiforgeryAsync`, `PostFormAsync`, `FollowRedirectAsync`, `Http`

### `StatusWebApplicationFactory` (`TestSupport`)
- In-Memory-`TestServer` mit SQLite-DB (Temp-Pfad), `DatabasePathOverride`

### `TestTimeProvider` (`TestSupport`)
- Steuerbare Zeitquelle für Composer-Tests.
