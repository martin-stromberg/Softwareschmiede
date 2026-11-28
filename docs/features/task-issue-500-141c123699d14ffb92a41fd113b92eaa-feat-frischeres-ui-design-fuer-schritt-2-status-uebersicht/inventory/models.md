# Bestandsaufnahme: Datenmodellklassen

## `InstanceSnapshotView`
Datei: `server/Softwareschmiede.StatusServer/Status/InstanceSnapshotCache.cs` (Zeile 164)

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `InstanceId` | `string` | Persistente Instanz-ID der App |
| `InstanceName` | `string?` | Optionaler Anzeigename |
| `Snapshot` | `StatusSnapshot?` | Letzter Snapshot; `null`, solange keiner empfangen |
| `Connected` | `bool` | `true`, solange ≥1 Relay-Verbindung besteht |
| `RegisteredUtc` | `DateTimeOffset?` | Erster Registrierungszeitpunkt in diesem Prozess |
| `LastSeenUtc` | `DateTimeOffset?` | Letzter bekannter Lebenszeitpunkt (neu einzublenden) |
| `IsStale` | `bool` | Getrennt oder Snapshot veraltet (Steuerung Status-Chip/Warnzeile) |

Sortierung: `GetAll()` liefert nach `InstanceName ?? InstanceId` sortiert (OrdinalIgnoreCase).

## `StatusSnapshot`
Datei: `src/Softwareschmiede.StatusContracts/StatusSnapshot.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `InstanceId` | `string` (required) | Instanz-ID |
| `InstanceName` | `string?` | Anzeigename |
| `CreatedUtc` | `DateTimeOffset` | Erzeugungszeitpunkt in der App |
| `ProtocolVersion` | `int` | Relay-Protokollversion |
| `AppVersion` | `string?` | Installierte App-Version — **bisher ungerendert** |
| `RunningAutomationsCount` | `int` | Laufende Automatisierungen — **bisher ungerendert** |
| `WorkItems` | `IReadOnlyList<StatusSnapshotWorkItem>` | Aktive/wartende Aufgaben (Kabel-Fall: null-tolerant lesen) |
| `ScmEvents` | `IReadOnlyList<StatusSnapshotScmEvent>` | Jüngste SCM-Ereignisse (null-tolerant lesen) |

## `StatusSnapshotWorkItem`
Datei: `src/Softwareschmiede.StatusContracts/StatusSnapshotWorkItem.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Title` | `string` (required) | Aufgabentitel |
| `Status` | `string` (required) | Lebenszyklus-Status (Anzeigetext, Fallback in `RunPill`) |
| `RunStatus` | `string?` | Laufzeit-Substatus (`Running`/`WaitingForInput`) |
| `Kind` | `string?` | Fachlicher Ursprung (`Instruction`, `PullRequest`, …) |
| `Purpose` | `string?` | Zweck-Markierung (`IssueAufbereitung`, …) — **bisher ungerendert** |
| `PausedUntilUtc` | `DateTimeOffset?` | Pausiert-bis-Zeitpunkt („pausiert bis {t}") |
| `LastHeartbeatUtc` | `DateTimeOffset?` | Letzter Heartbeat eines Laufs |
| `HasActiveRun` | `bool` | Aktiver Lauf zum Projektionszeitpunkt |
| `RepositoryName` | `string?` | Verknüpftes Git-Repository |
| `IssueNumber` | `int?` | Issue-Nummer beim Provider |
| `IssueUrl` | `string?` | Issue-URL (Linkziel, http/https-Whitelist) |
| `PullRequests` | `IReadOnlyList<StatusSnapshotPullRequest>` | PR-Referenzen (null-tolerant lesen) |

## `StatusSnapshotPullRequest`
Datei: `src/Softwareschmiede.StatusContracts/StatusSnapshotWorkItem.cs` (Zeile 51)

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Number` | `int` | PR-Nummer |
| `Title` | `string` | PR-Titel — **bisher ungerendert** |
| `Url` | `string` | PR-URL (Linkziel) |
| `Status` | `string?` | PR-Status (`Open`, `Merged`, …) — **bisher ungerendert** |
| `RepositoryId` | `string?` | Provider-Repository-Identifier |

## `StatusSnapshotScmEvent`
Datei: `src/Softwareschmiede.StatusContracts/StatusSnapshotScmEvent.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Status` | `string` (required) | `ScmIncomingEventStatus`-Wert (`Wartend`, `Verarbeitet`, …) |
| `Reason` | `string?` | Warte-/Diagnosegrund |
| `ReceivedUtc` | `DateTimeOffset` | Empfangszeitpunkt (Feed-Sortierung/-Anzeige) |
| `ReferenceDisplay` | `string?` | Anzeigetext der Referenz (`IssueComment #478` — enthält Event-Typ) |
| `Url` | `string?` | Linkziel beim Provider |

## `GitHubRepositoryStatus`
Datei: `server/Softwareschmiede.StatusServer/GitHub/GitHubStatusService.cs` (Zeile 32)

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `DisplayName` | `string` | `owner/repo` |
| `Url` | `string` | HTML-URL des Repositories |
| `OpenPullRequests` | `IReadOnlyList<GitHubPullRequestView>` | Offene PRs (`Number`, `Title`, `Url`) |
| `Releases` | `IReadOnlyList<GitHubReleaseView>` | Releases (`Name`, `TagName`, `Url`, `PublishedUtc`) |
| `OpenIssuesCount` | `int?` | Offene Issues (ohne PRs); `null` bei Fehler |
| `FetchedUtc` | `DateTimeOffset?` | Letzter erfolgreicher Abruf |
| `Error` | `string?` | Letzter Fehler (Error-Card) |
| `ErrorUtc` | `DateTimeOffset?` | Zeitpunkt des Fehlers (Error-Card) |

## `PageUserContext`
Datei: `server/Softwareschmiede.StatusServer/Pages/PageUserContext.cs`

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `UserName` | `string` | Anzeigename in der Shell |
| `IsAdmin` | `bool` | Steuert Administration-Gruppe + `/admin/tokens`-Link im Onboarding |
| `AntiforgeryToken`/`AntiforgeryFieldName` | `string` | Abmelde-Formular |
| `Theme` | `ThemePreference` | `data-theme`-Attribut |

## `ThemePreference`
Datei: `server/Softwareschmiede.StatusServer/Data/ThemePreference.cs`

| Wert | Bedeutung |
|------|-----------|
| `Auto` | `data-theme="auto"` (prefers-color-scheme) |
| `Light` | `data-theme="light"` |
| `Dark` | `data-theme="dark"` |
