# Datenmodell und DTOs

## `UserAdminListItem`
Datei: `server/Softwareschmiede.StatusServer/Security/UserAdminService.cs` (Zeile ~418)

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `string` | Benutzer-Id (Guid-String) — Routenparameter aller Mutations-Endpunkte |
| `UserName` | `string` | Benutzername |
| `Role` | `string` | Berechtigungsstufe (`StatusRoles.Administration`/`Ueberwacher`) |
| `IsDeactivated` | `bool` | Konto deaktiviert |
| `LockoutEnd` | `DateTimeOffset?` | Ende der Sperrung (UTC), falls gesperrt |
| `IsLockedOut` | `bool` | Sperrung wirkt aktuell (`LockoutEnd > now`) |
| `IsLastActiveAdmin` | `bool` | Einziger aktiver Administrator (Schutz-Flag für die UI) |

Quelle: `UserAdminService.ListUsersAsync` (alphabetisch sortiert). Aus diesen Feldern sind die Kennzahlen registriert/aktiv/gesperrt/deaktiviert ableitbar: `registriert = Count`, `deaktiviert = IsDeactivated`, `gesperrt = !IsDeactivated && IsLockedOut`, `aktiv = Rest`.

## `RelayToken`
Datei: `server/Softwareschmiede.StatusServer/Data/RelayToken.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Id` | `long` | Primärschlüssel — Routenparameter `…/{id}/revoke` |
| `Label` | `string` | Bezeichnung (max. `RelayTokenService.MaxLabelLength` = 200) |
| `TokenHash` | `string` | SHA-256-Hash (Base64) — Klartext wird nie gespeichert |
| `CreatedUtc` | `DateTimeOffset` | Erstellungszeitpunkt (UTC) |
| `RevokedUtc` | `DateTimeOffset?` | Widerrufszeitpunkt; `null` = gültig |

Kennzahlen ableitbar: `registriert = Count`, `widerrufen = RevokedUtc != null`, `aktiv/gültig = Rest`. **Kein** `LastUsed`-Feld → Entwurfs-Spalte „Zuletzt verwendet" fällt weg (OF-1).

## `StatusServerUpdateStatus`
Datei: `server/Softwareschmiede.StatusServer/Update/StatusServerUpdateStatus.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `InstalledVersion` | `string?` | Installierte Version (`null` = unbekannt → „unbekannt") |
| `AvailableVersion` | `string?` | Verfügbare Version (`null` → „—") |
| `State` | `AutoUpdateState` | Lebenszyklus-Zustand → `UpdateStateText`-Mapping |
| `LastCheckedAt` | `DateTimeOffset?` | Letzte Quellprüfung (`null` → „—") |
| `LastError` | `string?` | Letzte Fehlermeldung → Error-Card |
| `IsLocked` | `bool` | Installations-Lock aktiv |
| `IsLockStale` | `bool` | Lock verwaist → Warnkarte + Reset |
| `UpdateLogPath` | `string?` | Pfad des Skript-Protokolls → `<code>`-Anzeige |

## `StatusServerUpdateSettings`
Datei: `server/Softwareschmiede.StatusServer/Update/StatusServerUpdateSettings.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Channel` | `StatusServerUpdateChannel` | `Stable`/`ReleaseCandidate` → Select `channel` |
| `Mode` | `StatusServerAutomationMode` | `Off`/`CheckOnly`/`CheckAndInstall` → Select `mode` |
| `ScheduledInstallTime` | `TimeOnly?` | Installationsuhrzeit → `input type="time"` `installTime` |

Codec: `StatusServerUpdateSettingsCodec` (`FormatChannel`/`FormatMode`/`FormatInstallTime`, `TryParse*`).

## `PageUserContext`
Datei: `server/Softwareschmiede.StatusServer/Pages/PageUserContext.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `UserName` | `string?` | Anzeigename in der Shell-Kopfzeile |
| `IsAdmin` | `bool` | Steuert Admin-Nav-Gruppe und Rollen-Chip |
| `AntiforgeryToken` | `string` | Request-Token für `AppendHiddenToken` |
| `AntiforgeryFieldName` | `string` | Feldname (`__RequestVerificationToken`) |
| `Theme` | `ThemePreference` | `data-theme` der Seite (Light/Dark/Auto) |

## `ApplicationUser`
Datei: `server/Softwareschmiede.StatusServer/Data/` (Identity-Entity)

Relevante Felder für die Lösch-Bestätigung: `Id`, `UserName`, `IsDeactivated`, `LockoutEnd`. Rolle via `UserManager.GetRolesAsync` bzw. komfortabler über `UserAdminService.ListUsersAsync` (liefert direkt `UserAdminListItem` mit `IsLastActiveAdmin`).
