# Bestandsaufnahme: Logikklassen

## `StatusPageComposer`
Datei: `server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `Render(instances, gitHub, refreshSeconds, user)` | `public` | Komplette Seite: selbst gebauter `<head>` (meta-refresh, `ThemeCss + Css + NavCss`), `AppendShellHeader`, `page-head` mit Gesamtstatus-Badge, `.meta-line` (Stand/Intervall/`/status.json`/Reload), Instanz-Sektionen oder Leer-Hinweis, GitHub-Sektionen, `page-foot` |
| `RenderPageHead(sb, instances, now)` | `private` | Gesamtstatus-Badge (Logik: 0 Instanzen → „keine Instanz"/offline; `anyConnected` + `any IsStale` → „teilweise veraltet"/stale; `anyConnected` → online; sonst offline) + `.inst-row` mit `.inst`-Chips je Instanz |
| `RenderInstance(sb, instance, now)` | `private` | `.stale-note` bei getrennter/veralteter Instanz + drei `<section>` („Laufende Aufgaben", „Wartet auf Anwender" — WorkItems + wartende ScmEvents, „Letzte SCM-Ereignisse"), `.dim` bei `IsStale` |
| `IsWaiting(item, now)` | `private static` | `RunStatus == "WaitingForInput"` \|\| `PausedUntilUtc > now` |
| `RenderWorkItemRow(sb, item, now)` | `private` | Tabellenzeile: Issue-`#n` (verlinkt), Titel + `.inst`-Repo-Chip, `RunPill`, Details (Kind / „pausiert bis" / „Heartbeat"), PR-Links + „Issue"-Link |
| `RunPill(item, now)` | `private static` | Pill-Mapping: pausiert → `.pill pause` „pausiert"; `WaitingForInput` → `.pill wait` „Wartet auf Eingabe"; `HasActiveRun`/`Running` → `.pill run` „läuft"; sonst `.pill wait` mit `RunStatus ?? Status` |
| `RenderScmEventRow(sb, e, now)` | `private static` | Tabellenzeile: Zeit, `ReferenceDisplay` verlinkt, `ScmStatusPill`, `Reason` |
| `ScmStatusPill(status)` | `private static` | `Verarbeitet`/`Aufgenommen` → `.pill done`; `Abgelehnt`/`Fehlgeschlagen` → `.pill err`; `Wartend`/`Verzögert` → `.pill wait`; sonst `.pill pause` |
| `RenderGitHubRepository(sb, repo, now)` | `private static` | `.stale-note` bei `Error` (+`ErrorUtc`) + `<section>` mit Repo-Link, `.src gh`-Tag, `OpenIssuesCount`, Untersektion „Offene Pull Requests (n)", Untersektion „Letzte Releases (n)" |
| `AppendLinked(sb, text, url)` | `private static` | Verlinkt nur bei `IsSafeHttpUrl`, sonst Klartext |
| `IsSafeHttpUrl(url)` | `private static` | http/https-Whitelist gegen aktive Schemes |
| `ShortId(instanceId)` | `private static` | Kürzung auf 8 Zeichen + „…" für die Anzeige |
| `FmtTime(value, now)` | `private static` | `HH:mm:ss`; bei anderem Tag/>24 h zusätzlich `dd.MM.` |
| `E(value)` | `private static` | `WebUtility.HtmlEncode` |

Abonnierte Events: —
Publizierte Events: —

## `PageShell` (Schritt-1-Gerüst, unverändert einzubinden)
Datei: `server/Softwareschmiede.StatusServer/Pages/PageShell.cs`

| Member | Sichtbarkeit | Kurzbeschreibung |
|--------|-------------|------------------|
| `ThemeCss` | `internal const` | `:root`-Light-Palette + `data-theme="dark"`-Override + `prefers-color-scheme`-Fallback; Chip-/Rollen-/Badge-Tokens |
| `NavCss` | `internal const` | Shell-Header, Nav, `.page-head`/`.crumb`, `.inst-row`, `footer.page-foot` |
| `BasePath` | `internal static` | PathBase-Präfix für Links/Aktionen |
| `AppendShellHeader(sb, user)` | `public static` | Fixe Kopfzeile: Signet, Nav (Status/Profil/Admin-Gruppe bei `IsAdmin`), User-Block mit Rollen-Chip + Logout-POST |
| `AppendPageHead(sb, title, context)` | `public static` | `.page-head` mit optionalem `.crumb` + `h1` — Status-Seite nutzt eigenes `RenderPageHead` (Badge) |
| `EndPage(sb)` | `public static` | `footer.page-foot` + `</div></body></html>` — Status-Seite rendert Footer selbst (mit „read-only"-Hinweis) |
| `ThemeName(theme)` | `internal static` | `auto`/`light`/`dark` |
| `E(value)` | `public static` | HTML-Encoding |

## `InstanceSnapshotCache`
Datei: `server/Softwareschmiede.StatusServer/Status/InstanceSnapshotCache.cs`

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `GetAll()` | `public` | `InstanceSnapshotView`-Liste (sortiert, `IsStale`-Berechnung) |
| `MarkConnected`/`MarkDisconnected`/`UpdateSnapshot` | `public` | Zustandsübergänge via `StatusRelayHub` |

## Aufrufkette

`Program.cs:153-169` — `GET /` → `composer.Render(cache.GetAll(), repositories, options.Page.RefreshSeconds, user)` → `Results.Content(html, HtmlContentType)`.
