# Tests

## Testklassen

### `AdminPagesComposerTests`
Datei: `server/Softwareschmiede.StatusServer.Tests/Pages/AdminPagesComposerTests.cs`

- `RenderUserList_ShowsRowsActionsAndLastAdminHint` — Zeilen, Status-Pillen, Aktions-Actions, Lösch-Link, Antiforgery, `pattern`/„Erlaubte Zeichen", `>Überwacher<`, disabled-Buttons des letzten Admins
- `RenderUserList_AdminTheme_SetsDataTheme` — `data-theme="dark"`
- `RenderTokenList_ShowsRowsAndOneTimePlaintext` — „nur jetzt", Klartext, Status-Pillen, Revoke-Link (kein Direkt-POST), Anlegen-Action
- `RenderTokenList_ErrorMessage_UsesErrorBox` — `.msg err`
- `RenderTokenList_Empty_ShowsEmptyState` — „Noch keine Relay-Tokens vorhanden"
- `RenderSettings_ShowsCurrentValueAndRange` — Session-Action, `value="120"`, Grenzen 5/43200
- `RenderSettings_ShowsUpdateSection` — Versionsfelder, `UpdateStateText`, selected-Optionen, `installTime`, Check-/Install-Actions, „Downtime bestätigen", Protokoll-Pfad, kein Lock-Reset ohne Stale-Lock
- `RenderSettings_StaleLockAndError_ShowsResetFormAndErrorPill` — Reset-Form, „verwaist", Fehler-Pill
- `RenderUpdateInstallStarted_ExplainsRestart` — „startet neu", Log-Pfad aus Parameter
- `RenderUserList_MessageEncoded_AndAdminNavVisible` — Escaping + Admin-Nav
- `RenderUserList_ShowsAdministrationCrumb` — Breadcrumb
- `RenderUserDeleteConfirm_ShowsTargetConsequenceAndForm` — Ziel, „unwiderruflich", POST, Abbrechen
- `RenderTokenRevokeConfirm_ShowsLabelConsequenceAndForm` — Label, „unwiderruflich", POST, Abbrechen

### `AdminUserTests` (`Auth/`, HTTP-Flows via `StatusWebApplicationFactory`)
- `AdminUsers_Create_Deactivate_Delete_Unlock`, `AdminUsers_LastActiveAdmin_IsProtected`, `AdminUsers_InvalidUserName_ExplainsAllowedCharacters`, `AdminUsers_SetRole_ChangesAccess`, `AdminUsers_MutationOnMissingUser_RedirectsWithErr`, `AdminPages_UnknownMessageKeys_RenderNoStatusBox`, `AdminEndpoints_WatcherRole_IsForbidden`

### `AdminTokenTests` (`Auth/`)
- `AdminTokens_CreateShowsOnce_RevokeBlocks` — Einmal-Klartext (`<code>`-Extraktion 43 Zeichen), Hash-Only-DB, `?created=`-Refresh-Verhalten, Widerruf über Bestätigungsseite + POST (derzeit ohne Checkbox-Feld), unbekannte Id → `?err=token-not-found`

### `AdminSettingsTests` (`Auth/`)
- `AdminSettings_SessionDuration_IsApplied` — Persistenz + Cookie-Expiry

### `AdminUpdateSettingsTests` (`Auth/`)
- `UpdateSettings_Post_PersistsAndAppliesToRuntimeOptions`, `UpdateSettings_InvalidValues_RenderErrors`, `UpdateSettings_RequiresAdminRoleAndAntiforgery`, `UpdateCheck_Post_RedirectsPerOutcome`, `UpdateInstall_WithoutDowntimeConfirmation_RendersError`, `UpdateInstall_NoReadyPackage_RedirectsWithError`, `UpdateInstall_CanceledInstall_RedirectsNotStarted`, `UpdateLockReset_NoLock_RedirectsWithError`

### `StatusServerUpdateFlowTests` (`E2E/`)
- `LocalFolderSource_CheckAndDownload_ReachesReadyToInstall` (assertet „Bereit zur Installation" im HTML), `LocalFolderSource_HashMismatch_CheckFails`, `Restart_SameDatabase_UpdateSettingsApplyOnStartup`

## Hilfsmethoden

### `AuthTestClient` (`TestSupport/`)
- `Create(factory)` — Cookie-Client ohne Auto-Redirect
- `RefreshAntiforgeryAsync(path)` — GET + Token-Extraktion (Regex auf `*VerificationToken*`-Hidden-Feld)
- `ExtractAntiforgery(html, source)` — Token aus HTML übernehmen
- `PostFormAsync(path, fields?, includeAntiforgery)` — Form-POST; eigene Felder (z. B. Checkbox) frei kombinierbar
- `FollowRedirectAsync(response)` — PRG-Ziel als HTML
- `RegisterFirstUserAsync`/`LoginAsync`/`LogoutAsync` — Auth-Flows

### `StatusServerDbSeeder` (`TestSupport/`)
- `CreateUserAsync(name, pw, role)`, `GetUserIdAsync`, `GetRolesAsync`, `GetLockoutEndAsync`, `GetSessionDurationAsync`, `GetUpdateSettingsAsync`
- `GetRelayTokenAsync(label)`, `CountRelayTokensAsync`, `IsRelayTokenValidAsync(plaintext)`, `SetDeactivatedAsync`

### `UpdateTestFactory`/`TempUpdateSource` (`TestSupport/`)
- Lokale Update-Quelle (`AutoUpdateLocalFolderSource`): `WritePackage`, `WriteManifest` (mit `sha256Override`), `DatabasePathOverride`
