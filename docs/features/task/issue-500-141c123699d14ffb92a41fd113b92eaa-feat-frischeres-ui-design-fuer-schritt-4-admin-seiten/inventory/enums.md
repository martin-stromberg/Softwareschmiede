# Enums und Konstanten

## `AutoUpdateState` (`msTools.Updater`)
Werte: `Idle`, `Checking`, `UpdateAvailable`, `Downloading`, `ReadyToInstall`, `Installing`, `Success`, `Failed`, `Disabled`.
Mapping auf deutsche Texte liegt in `AdminPagesComposer.UpdateStateText` (Bereit / Prüfung läuft / Update verfügbar / Download läuft / Bereit zur Installation / Installation läuft / Update installiert / Fehlgeschlagen / Deaktiviert).

## `StatusServerUpdateChannel` (`Update/`)
Werte: `Stable` (Codec `stable`), `ReleaseCandidate` (Codec `prerelease`).

## `StatusServerAutomationMode` (`Update/`)
Werte: `Off` (Codec `off`), `CheckOnly` (Codec `check`), `CheckAndInstall` (Codec `install`).

## `ThemePreference` (`Data/`)
Werte: `Auto`, `Light`, `Dark` → `data-theme="auto|light|dark"`.

## `StatusRoles` (`Security/StatusRoles.cs`)
Konstanten: `Administration = "Administration"`, `Ueberwacher = "Ueberwacher"`, `All` (beide), `PageAccessPolicy`, `AdminOnlyPolicy`; `DisplayName(role)` → „Administration"/„Überwacher".

## Weitere Konstanten
- `PasswordPolicy.MinLength` — Mindestlänge des Anlegen-Passworts (Markup `minlength` + Label-Text).
- `UserNamePolicy.AllowedCharactersPattern` (`[a-zA-Z0-9._@+-]+`) und `UserNamePolicy.FieldHint` („Erlaubte Zeichen…") — `pattern`/`title`/Hinweis im Anlegen-Formular.
- `RelayTokenService.MaxLabelLength` (200) — `maxlength` der Token-Bezeichnung.
- `ServerSettingsService.MinSessionDurationMinutes` (5), `MaxSessionDurationMinutes` (43200), `DefaultUpdateInstallTime`.
- `StatusMessages.*` — feste `?msg=`/`?err=`-Schlüssel (u. a. `user-created`, `role-changed`, `user-deactivated`, `user-activated`, `user-deleted`, `lockout-reset`, `token-revoked`, `settings-saved`, `user-not-found`, `token-not-found`, `update-*`).
