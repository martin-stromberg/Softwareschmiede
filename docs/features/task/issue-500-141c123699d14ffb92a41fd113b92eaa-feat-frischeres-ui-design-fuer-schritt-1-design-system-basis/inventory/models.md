# Modelle, Enums und Konstanten

## `PageUserContext`
Datei: `server/Softwareschmiede.StatusServer/Pages/PageUserContext.cs`

Record; Quelle des Benutzer-Kontexts für Nav/Shell.

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `UserName` | `string?` | Anzeigename des angemeldeten Benutzers |
| `IsAdmin` | `bool` | `true` bei Stufe `Administration` (steuert Admin-Links) |
| `AntiforgeryToken` | `string` | Request-Token für Hidden-Felder |
| `AntiforgeryFieldName` | `string` | Feldname des Antiforgery-Hidden-Felds |
| `Theme` | `ThemePreference` | Wirksame Theme-Einstellung → `data-theme` |

## `ThemePreference`
Datei: `server/Softwareschmiede.StatusServer/Data/ThemePreference.cs`

| Wert | Bedeutung |
|------|-----------|
| `Auto` | System-Schema (`prefers-color-scheme`), `data-theme="auto"` |
| `Light` | Explizit hell, `data-theme="light"` (gewinnt gegen System-Dark) |
| `Dark` | Explizit dunkel, `data-theme="dark"` |

## `StatusRoles`
Datei: `server/Softwareschmiede.StatusServer/Security/StatusRoles.cs`

| Element | Bedeutung |
|---------|-----------|
| `Administration` | Rollen-Schlüssel „Administration" |
| `Ueberwacher` | Rollen-Schlüssel „Ueberwacher" (ASCII-Umschrift) |
| `DisplayName(role)` | Deutscher Anzeigename: `Administration` → „Administration", `Ueberwacher` → „Überwacher" |
| `PageAccessPolicy` / `AdminOnlyPolicy` | Authorization-Policies |

Hinweis: `PageUserContext` enthält nur `IsAdmin` — für das Rollen-Badge wird
`StatusRoles.DisplayName(IsAdmin ? Administration : Ueberwacher)` verwendet
(bereits so im Ist: `AppendNav` und `RenderProfile`).

## Vorhandene Theme-Token-Familien (Light `:root`, `PageShell.ThemeCss`)

`--bg`, `--fg`, `--surface`, `--border`, `--border-input`, `--border-row`,
`--label`, `--muted`, `--muted-faint`, `--header-bg`, `--header-fg`,
`--inst-header`, `--accent`, `--accent-hover`, `--button-fg`, `--danger`,
`--danger-strong`, `--danger-strong-hover`, `--danger-border`,
`--ok-*`, `--err-*`, `--warn-*`, `--pause-*`, `--hover`,
`--badge-online-*`, `--badge-offline-*`, `--badge-stale-*`,
`--src-fg`, `--src-app`, `--src-gh`, `--pill-run-*`.
Dark überschreibt nur eine Untermenge (`DarkThemeVars`); Tokens ohne
Dark-Eintrag gelten in beiden Schemata.
