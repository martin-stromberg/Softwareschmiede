# Umsetzungsplan: Status-Übersicht im „Precision Operations"-Design (Schritt 2)

## Übersicht

Der `StatusPageComposer` wird vollständig auf den Stitch-Entwurf umgebaut:
Gesamtstatus-Kopfzeile, Instanzkarten-Raster, instanzübergreifende Tabelle
„Aktuelle Aufgaben", Feed „Letzte SCM-Ereignisse", GitHub-Bereich mit
Releases/PRs/Error-Card und geführter Onboarding-Leerzustand. Signatur von
`Render`, alle Datenquellen und Sicherheitsinvarianten bleiben unverändert.

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|-----------------|------------|
| CSS-Struktur | Composer-eigenes `Css` bleibt eingebettet (`ThemeCss + Css + NavCss`), wird auf Karten-/Feed-/Datentabellen-Layout umgeschrieben; `PageShell`-Gerüst (`AppendShellHeader`, `.page-head`, `page-foot`) wird weiter genutzt | Status-Seite braucht eigenes `<head>` wegen `meta http-equiv="refresh"`; `PageShell.Css` enthält Formular-Styles, die eine read-only-Seite nicht benötigt |
| Aggregation | Flatten per `SelectMany` mit Instanzkontext (Tupel/ private Ansichtsrecords) — Sortierung: SCM-Feed nach `ReceivedUtc` absteigend, Aufgaben in `GetAll()`-Instanzreihenfolge, darin Snapshot-Reihenfolge | Feed ist chronologisch (Entwurf „Letzte SCM-Ereignisse"); Aufgaben bleiben stabil nach Instanz gruppiert wie bisher |
| Status-Chip Instanzkarte | Bestehende `.badge online/stale/offline` mit `.dot` wiederverwenden („Online"/„Veraltet"/„Offline") | Gleiche Zustandslogik wie Gesamt-Badge; Tokens vorhanden |
| Referenz-Aufspaltung SCM | `ReferenceDisplay` am ersten Leerzeichen teilen: Präfix → `.chip type` (Event-Typ), Rest → verlinkter `.chip ref`; ohne Leerzeichen komplette Anzeige als Referenz | `ReferenceDisplay` trägt den Typ bereits im Text (z. B. „IssueComment #478"); kein separates Typ-Feld nötig |
| Zeitdarstellung | Neuer relativer Formatter `FmtAgo` („vor 8 Sek."/„vor 47 Min."/„vor 2 Std.", danach `FmtTime` mit Datum) für „Letzter Kontakt", Heartbeat-Spalte, Feed-Zeit | Entwurf zeigt relative Zeiten; `FmtTime` bleibt für absolute Werte (z. B. „pausiert bis", Stand-Zeile) |
| PR-Darstellung | Pro PR: verlinkter `.chip ref` „PR #n" (Linktext enthält Nummer, `title=`-Attribut den PR-Titel) plus sichtbarer `.chip type` mit `Status`, falls vorhanden | PR-`Title`/`Status` werden erstmals sichtbar (Status als Chip, Titel als Tooltip); ohne JS, ohne Quellen-Erfindung |
| Onboarding-Link `/admin/tokens` | Nur bei `user.IsAdmin` als Aktions-Link; Überwacher erhalten Hinweiszeile (Token-Verwaltung nur für Administratoren) | Watcher landen sonst auf `/access-denied`; Link-Ziel existiert nur für Admins |
| GitHub-Layout | `.gh-grid` mit zwei Karten (Releases links, „Offene Pull Requests" rechts); `Error` → `.err-card` mit Fehlertext/-zeit + Reload-Link, Datenkarten bleiben (Stale-Daten-Verhalten wie bisher) | OF-4/OF-5: PR-Untersection bleibt, Workflows/Rate-Limit/Tag-Zähler entfallen |

## Programmabläufe

### Rendern der Status-Übersicht (`Render`)

1. `now` ermitteln, `<head>` wie bisher (meta-refresh, `ThemeCss + Css + NavCss`),
   `AppendShellHeader`, `.page`-Container öffnen.
2. `RenderPageHead`: `h1` „Status" + Gesamtstatus-Badge (Logik unverändert,
   Text „keine Daten" statt „keine Instanz") + Untertitel-Zeile.
3. `.meta-line` (Stand/Intervall/`/status.json`/Reload) unverändert.
4. Section „App-Instanzen": `h2` + Count-Chip „{n} Instanz(en) registriert";
   `instances.Count == 0` → `RenderOnboarding`, sonst `RenderInstanceCard` je Instanz.
5. `instances.Count > 0` → `RenderTasksTable` (Aggregation über alle Instanzen).
6. `instances.Count > 0` → `RenderScmFeed` (Aggregation über alle Instanzen).
7. `RenderGitHubRepository` je Repo (auch im Leer-Zustand — Entwurf zeigt
   GitHub-Bereich zusammen mit dem Onboarding).
8. `footer.page-foot` + Dokumentende.

### Instanzkarte (`RenderInstanceCard`)

1. `!Connected` oder `IsStale` → Warnzeile in der Karte (offline: „offline seit {t} — Daten veraltet"; stale: „kein Snapshot seit {t} — Daten ggf. veraltet").
2. Kopfzeile: Instanzname (`InstanceName ?? ShortId(InstanceId)`) + `.inst-id`-Kurz-ID + Status-Badge + Versions-Chip (`AppVersion`, nur wenn Snapshot vorhanden).
3. `.kv-grid`: „Letzter Kontakt" (`FmtAgo(LastSeenUtc)`), „Aktive Automatisierungen" (`RunningAutomationsCount`); ohne Snapshot → Hinweis „Noch kein Snapshot empfangen."
4. Keine Felder ohne Datenquelle (Host, OS, PID, Commit, Laufzeit, Latenz, PROD-Chip — OF-1).

### Tabelle „Aktuelle Aufgaben" (`RenderTasksTable`)

1. Aggregation: `instances.SelectMany(i => (i.Snapshot?.WorkItems ?? []).Select(w => (inst: i, item: w)))`.
2. `h2` „Aktuelle Aufgaben" + Count-Chip „{n} Aufgaben"; ohne Einträge `.empty`.
3. Spalten: Aufgabe (Issue-`#n`-Referenz-Chip verlinkt + `Title`), Status (`RunPill` unverändert), Substatus (`RunStatus`, bei `PausedUntilUtc > now` + „pausiert bis {FmtTime}"), Art/Zweck (`Kind`/`Purpose` mit „ / " verbunden), Instanz (Anzeigename), Repository (`RepositoryName`), Referenzen (Issue-Chip + PR-Chips mit Status-Chip), Letzter Heartbeat (`FmtAgo(LastHeartbeatUtc)`; `.err`-Färbung bei `IsStale` der Quell-Instanz).
4. Zeilen veralteter Instanzen erhalten `class="dim"` (Ist-Verhalten).
5. Fußzeile: `{aktiv} aktiv · {wartend} warten · {pausiert} pausiert` + `Aktualisierung alle {n} s` (aus vorhandenen Daten, ohne Filter — OF-2/OF-3).

### Feed „Letzte SCM-Ereignisse" (`RenderScmFeed`)

1. Aggregation über alle Instanzen, sortiert nach `ReceivedUtc` absteigend.
2. `h2` „Letzte SCM-Ereignisse" + Untertitel; ohne Einträge `.empty`.
3. Je Ereignis eine `.feed-row`: links `ScmStatusPill` (unverändert) + `.chip type` (Event-Typ aus `ReferenceDisplay`) + Diagnosetext (`Reason`); rechts `.chip ref` verlinkt (Rest der `ReferenceDisplay`, sonst „Ereignis") + `.inst`-Quell-Instanz + Zeit (`FmtAgo`).

### GitHub-Bereich (`RenderGitHubRepository`)

1. `h2` „GitHub" + Repo-Name (verlinkt via `IsSafeHttpUrl`) + `.src gh`-Tag + „{n} offene Issues" (Ist-Verhalten).
2. `repo.Error` → `.err-card`: Überschrift „GitHub-Daten konnten nicht abgerufen werden", `Error`-Text, `ErrorUtc`, Reload-Link „Erneut prüfen" (`href=""`).
3. `.gh-grid`: Karte „Letzte Releases (n)" (Tag-Mono-Link, Name, `PublishedUtc`-Datum) + Karte „Offene Pull Requests (n)" (`#n` verlinkt, Titel verlinkt).
4. Keine Workflow-/Rate-Limit-/Branch-Tag-Elemente (OF-5).

### Onboarding-Leerzustand (`RenderOnboarding`)

1. Zentrierte Karte: `h3` „Keine App-Instanzen registriert" + Erklärtext.
2. `.steps`-Raster: „1 Token erstellen" → „2 Token hinterlegen" → „3 Verbindung prüfen" (fachlich deckungsgleich zum Ist-Hinweis „Remote-Übersicht aktivieren").
3. `user.IsAdmin` → Aktions-Link auf `BasePath + "/admin/tokens"`; sonst Hinweiszeile.

## Neue Klassen

Keine — ausschließlich private Methoden/Umbau innerhalb `StatusPageComposer`.

## Änderungen an bestehenden Klassen

### `StatusPageComposer` (Logikklasse)

- **Geänderte Methoden:** `Render` — neue Seitenstruktur (Instanzkarten-Section, Aufgaben-Tabelle, SCM-Feed, GitHub, Onboarding)
- **Geänderte Methoden:** `RenderPageHead` — Badge-Text „keine Daten"; `.inst-row` entfällt (Instanzen haben eigene Karten); Untertitel ergänzt
- **Ersetzt:** `RenderInstance` → `RenderInstanceCard` (Kartenlayout statt drei Sections)
- **Ersetzt:** `RenderWorkItemRow` → `RenderTaskRow` (neue Spalten inkl. Instanz, Purpose, PR-Chips)
- **Neue Methoden (private):** `RenderTasksTable`, `RenderScmFeed`, `RenderScmFeedRow`, `RenderOnboarding`, `FmtAgo`, `SplitReference` (Referenz-Typ/Rest-Trennung)
- **Geänderte Methoden:** `RenderGitHubRepository` — `.gh-grid`-Karten + `.err-card`
- **Unverändert:** `RunPill`, `ScmStatusPill`, `IsWaiting`, `AppendLinked`, `IsSafeHttpUrl`, `ShortId`, `FmtTime`, `E`
- **CSS:** `Css`-Konstante umgeschrieben (`.inst-grid`/`.inst-card`/`.kv-grid`/`.tasks`/`.feed`/`.gh-grid`/`.err-card`/`.onboard`/`.steps`/`th`-Styling); nur Token-Farben, kein `white-space: nowrap` außer den kurzen Zahlen-/Link-Spalten

## Datenbankmigrationen

Keine.

## Validierungsregeln

Keine (read-only-Seite ohne Eingaben).

## Konfigurationsänderungen

Keine.

## Seiteneffekte und Risiken

- **Wörtliche Markup-Tests** (`StatusPageComposerTests`, Assertion „Laufende Aufgaben" in `StatusRelayRoundtripTests`) brechen absichtlich — werden fachlich mitgezogen.
- **`docs/help/status-webseite/`** beschreibt die alte Sektionsstruktur — wird in Schritt 9 nachgezogen.
- **`docs/projects/…/status.html`** (Ist-Referenz) wird durch neuen Dump ersetzt.
- Keine Risiken für andere Seiten: `PageShell` bleibt unverändert.

## Umsetzungsreihenfolge

1. **`StatusPageComposer` umbauen** (Markup + CSS)
   - Voraussetzungen: `PageShell`-Gerüst aus Schritt 1 (vorhanden)
   - Beschreibung: Methodenstruktur gemäß Programmabläufen; alle neuen Felder nur aus vorhandenen Datenquellen
2. **Composer-Tests mitziehen und erweitern**
   - Voraussetzungen: Schritt 1
   - Beschreibung: `StatusPageComposerTests` an neue Struktur anpassen; neue Assertions für Instanzkarten, Aufgaben-Tabelle (Spalten/Instanzbezug/Purpose/PR), SCM-Feed (Aggregation/Quell-Instanz/Typ-Chip), Error-Card, Onboarding-Karte; `StatusRelayRoundtripTests`-Assertion „Aktuelle Aufgaben"
3. **Build + StatusServer-Tests**
   - Voraussetzungen: Schritte 1–2
   - Beschreibung: `dotnet build`, `dotnet test server/Softwareschmiede.StatusServer.Tests` mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, `dotnet format --verify-no-changes`
4. **E2E-Nachweis**
   - Voraussetzungen: Schritt 3
   - Beschreibung: StatusServer real starten (freier Port, Temp-DB), Admin registrieren, Relay-Token erstellen, Snapshots per echter `HubConnection` pushen (eine Instanz online, eine nach Push getrennt), HTML-Dumps befüllt + leer je Light/Dark unter `docs/projects/…/e2e-artifacts/`, PNGs per Headless-Chrome, Sichtprüfung, `status.html`-Referenz ersetzen
5. **Dokumentation**
   - Voraussetzungen: Schritte 3–4
   - Beschreibung: `docs/help/status-webseite/` aktualisieren, `changes.log`, README-Check

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `Render_InstanceCard_ShowsVersionAutomationsAndLastContact` | `StatusPageComposerTests` | Instanzkarte: Name, Status-Chip, `AppVersion`, `RunningAutomationsCount`, `FmtAgo(LastSeenUtc)`; keine Quellen-losen Felder (kein „Host:", „PID:", „Laufzeit") |
| `Render_TasksTable_AggregatesInstancesWithColumns` | `StatusPageComposerTests` | Überschriften aller Spalten; WorkItems zweier Instanzen in einer Tabelle; Instanzname je Zeile; `Purpose`-Text; PR-`#n`-Chip mit `Status`-Chip + `title=`-Titel; „pausiert bis" im Substatus; `FmtAgo`-Heartbeat |
| `Render_ScmFeed_AggregatesAcrossInstances` | `StatusPageComposerTests` | Events zweier Instanzen in einem Feed, `ReceivedUtc`-Sortierung, `.chip type` aus `ReferenceDisplay`, Quell-Instanz je Zeile |
| `Render_NoInstances_ShowsOnboardingCard` | `StatusPageComposerTests` | Badge „keine Daten", 3-Schritte-Onboarding, `/admin/tokens`-Link (Admin) |
| `Render_NoInstances_Watcher_HidesTokenLink` | `StatusPageComposerTests` | Onboarding ohne Admin-Link für Überwacher |
| `Render_GitHubError_ShowsErrorCard` | `StatusPageComposerTests` | `.err-card` mit `Error`/`ErrorUtc` + „Erneut prüfen"-Reload-Link |

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `Render_OnlineInstance_ContainsAllSectionsAndNoButtons` | Neue Sektionsnamen („App-Instanzen", „Aktuelle Aufgaben", „Letzte SCM-Ereignisse", „Offene Pull Requests", „Letzte Releases"); Read-only-Assertion bleibt |
| `Render_DisconnectedInstance_ShowsOfflineNote` | Warnzeile liegt jetzt in der Karte |
| `Render_NoInstances_ShowsEmptyState` | Onboarding-Markup ersetzt `.empty`-Text |
| `Render_NullCollections_RenderEmptySections` | Neue Sektionsnamen |
| `Render_AppSections_CarryInstanceTag` | Instanzbezug jetzt über Karten + Tabellen-/Feed-Spalte statt Section-Tags |
| `Render_References_RenderedAsGitHubLinks` | Linkziele bleiben, Struktur ändert sich (Chips statt Zeilen) |
| `Render_GitHubError_ShowsErrorWithTimestamp` | Error-Card statt `.stale-note` |
| `StatusRelayRoundtripTests.RegisterAndPushSnapshot_InstanceAppearsOnline` | „Laufende Aufgaben" → „Aktuelle Aufgaben" |

### E2E-Tests (Pflicht)

| Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium |
|----------|------------------------|-------------------------------|
| Befüllte Status-Übersicht real gerendert (Relay-Push → HTML) | E2E-Nachweis via `dotnet run` + HTML-Dumps `e2e-artifacts/` (Konvention Schritt 1; kein Browser-Automatisierungs-Tool verfügbar) | Instanzkarten, Aufgaben-Tabelle, SCM-Feed, GitHub-Bereich |
| Leer-Zustand real gerendert | E2E-Nachweis via HTML-Dump vor Relay-Verbindung | Onboarding-Karte |
| Relay-Roundtrip online | `StatusRelayRoundtripTests` (bestehend, grün) | End-to-End-Datenfluss unverändert |

## Offene Punkte

Keine.
