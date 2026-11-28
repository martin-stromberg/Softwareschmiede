# Logik und Endpunkte

## `AdminPagesComposer`
Datei: `server/Softwareschmiede.StatusServer/Pages/AdminPagesComposer.cs` (`public static`)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `RenderUserList(user, users, message?, isError)` | `public` | Benutzerverwaltung: Tabelle (Name/Stufe/Status/Aktionen) + Anlegen-Formular (`POST /admin/users`, Felder `username`,`password`,`role` als Select) |
| `RenderTokenList(user, tokens, message?, isError, createdToken?)` | `public` | Token-Liste: `.token-once`-Block bei `createdToken`, `.empty`-Leerhinweis oder Tabelle (Label/CreatedUtc/Status/Widerruf-Link), Anlegen-Form (`POST /admin/tokens`, Feld `label`) |
| `RenderUserDeleteConfirm(user, targetUserId, targetUserName)` | `public` | GET-Zwischenseite Löschen: Warnung + `POST …/{id}/delete` + Abbrechen-Link |
| `RenderTokenRevokeConfirm(user, token)` | `public` | GET-Zwischenseite Widerruf: Warnung + `POST …/{id}/revoke` + Abbrechen-Link |
| `RenderSettings(user, sessionMinutes, updateSettings, updateStatus, message?, isError)` | `public` | Einstellungen: Sitzungsdauer-Form (`POST …/session-duration`, `minutes`) + `AppendUpdateSection` |
| `RenderUpdateInstallStarted(user, updateLogPath)` | `public` | Statische Ergebnisseite „Der Server startet neu" (kein Redirect, Hinweis aufs Protokoll) |
| `AppendUpdateSection(sb, user, updateSettings, updateStatus)` | `private` | Update-Bereich: Statustabelle (Versionen, `UpdateStateText`, Prüfung, Fehler-Pill, Lock-Pills, Protokoll), Stale-Lock-Reset-Form, „Kanal und Automatisierung" (`channel`/`mode`/`installTime`), Aktionen (`…/update/check`, `…/update/install` mit `confirmDowntime`-Checkbox) |
| `AppendOption(sb, value, label, selected)` | `private` | Select-Option |
| `UpdateStateText(state)` | `private` | `AutoUpdateState` → deutscher Anzeigetext |
| `RenderUserRow(sb, user, item)` | `private` | Tabellenzeile inkl. „letzter Admin"-Pill und Status-Pillen |
| `AppendRoleAction/AppendActivationAction/AppendUnlockAction/AppendDeleteAction` | `private` | Die vier Ist-Aktionen je Benutzerzeile (inline POST-Formulare bzw. Lösch-Link; `disabled`+`title` beim letzten Admin) |

## `PageShell`
Datei: `server/Softwareschmiede.StatusServer/Pages/PageShell.cs` (`internal static`)

| Methode/Member | Zweck |
|----------------|-------|
| `BeginPage(sb, title, theme, user?)` | Dokumentkopf + Theme-/CSS-Einbettung + Shell-Kopfzeile + `<div class="page">` |
| `AppendPageHead(sb, title, context?)` | Breadcrumb (`crumb`) + `h1` im Inhaltsbereich |
| `AppendMessage(sb, message, isError)` | `.msg`/`.msg err`-Statusbox |
| `AppendHiddenToken(sb, fieldName, token)` | Antiforgery-Hidden-Field |
| `AppendRoleChip(sb, isAdmin)` | `.role-chip.admin`/`.watcher` mit deutschem Anzeigenamen |
| `AppendSignetMark(sb)` | Inline-SVG-Signet |
| `EndPage(sb)` | Fußzeile + Dokumentschluss |
| `E(value)` | HTML-Encoding |
| `BasePath` | PathBase-Präfix für alle literalen Links/Actions |
| `ThemeCss`, `DarkThemeVars`, `NavCss`, `Css` | Token-Palette Light/Dark + Gerüst-/Komponenten-CSS (`section`, `form`, `table`, `pill`, `chip`, `auth-card`, `opt-card`/`opt-grid`, `error-card`, `diag`, `kv-grid`, `note`, `btn`, `actions`, `token-once`, `msg`) |

## `AdminEndpoints`
Datei: `server/Softwareschmiede.StatusServer/Endpoints/AdminEndpoints.cs` (`public static`)

| Route | Handler | Anmerkung |
|-------|---------|-----------|
| `GET /admin/users` | `GetUsers` | `?msg=`/`?err=` via `StatusMessages.Resolve` |
| `POST /admin/users` | `PostUser` | bindet `username`,`password`,`role` — **kein** `confirmPassword` |
| `POST /admin/users/{id}/role` | `PostUserRole` | bindet `role` |
| `POST /admin/users/{id}/deactivate` | `PostUserDeactivate` | über `RunUserActionAsync` |
| `POST /admin/users/{id}/activate` | `PostUserActivate` | über `RunUserActionAsync` |
| `GET /admin/users/{id}/delete` | `GetUserDeleteConfirm` | `FindByIdAsync` → `RenderUserDeleteConfirm(user, id, UserName)` |
| `POST /admin/users/{id}/delete` | `PostUserDelete` | über `RunUserActionAsync` |
| `POST /admin/users/{id}/unlock` | `PostUserUnlock` | über `RunUserActionAsync` |
| `GET /admin/tokens` | `GetTokens` | `?created={guid}` → `RelayTokenPlaintextStore.Take` (Single-Use) |
| `POST /admin/tokens` | `PostToken` | bindet `label`; Redirect `?created=` |
| `GET /admin/tokens/{id:long}/revoke` | `GetTokenRevokeConfirm` | 404-Fälle → Liste mit Fehlermeldung |
| `POST /admin/tokens/{id:long}/revoke` | `PostTokenRevoke` | **prüft derzeit kein Checkbox-Feld** → Erweiterungspunkt |
| `GET /admin/settings` | `GetSettings` | `?msg=`/`?err=` |
| `POST /admin/settings/session-duration` | `PostSessionDuration` | bindet `minutes` (5–43200) |
| `POST /admin/settings/update` | `PostUpdateSettings` | bindet `channel`,`mode`,`installTime` |
| `POST /admin/settings/update/check` | `PostUpdateCheck` | Redirect je `Outcome` |
| `POST /admin/settings/update/install` | `PostUpdateInstall` | **Muster:** `form["confirmDowntime"].Count == 0` → `RenderUpdateSettingsErrorAsync` mit Pflichtmeldung; sonst `StartInstallAsync`; bei `InstallationStarted` statische Seite statt Redirect |
| `POST /admin/settings/update/lock-reset` | `PostUpdateLockReset` | Redirect je Ergebnis |

Private Helfer: `RedirectWithMessage`/`RedirectWithError` (PRG über `PageShell.BasePath`), `RunUserActionAsync`, `RenderUsersAsync`/`RenderTokensAsync`/`RenderSettingsAsync` (Bauen `PageUserContext` via `EndpointSecurityExtensions.BuildUserContextAsync`).

## Weitere beteiligte Klassen

- `UserAdminService` (`Security/`): `ListUsersAsync` (liefert `UserAdminListItem` inkl. `IsLastActiveAdmin`), `CreateUserAsync`, `SetRoleAsync`, `SetDeactivatedAsync`, `DeleteUserAsync`, `ResetLockoutAsync`. Kein Abo/Events.
- `RelayTokenService` (`Security/`): `ListAsync`, `CreateAsync` (liefert Klartext), `FindAsync`, `RevokeAsync`; `MaxLabelLength`.
- `RelayTokenPlaintextStore` (`Security/`): `Store`/`Take` — Single-Use-Klartext für `?created=`.
- `ServerSettingsService` (`Security/`): `GetSessionDurationAsync`, `MinSessionDurationMinutes` (5), `MaxSessionDurationMinutes` (43200), `DefaultUpdateInstallTime`.
- `StatusServerUpdateService` (`Update/`): `GetStatusAsync`, `ApplySettingsAsync`, `CheckAndDownloadAsync`, `StartInstallAsync(confirmDowntime)`, `ResetLockAsync`.
- `StatusMessages` (`Endpoints/`): feste `?msg=`/`?err=`-Schlüssel → deutsche Texte.
- `EndpointSecurityExtensions.BuildUserContextAsync(httpContext, userManager, antiforgery)`: baut `PageUserContext` (wird in allen Render-Helfern aufgerufen).
