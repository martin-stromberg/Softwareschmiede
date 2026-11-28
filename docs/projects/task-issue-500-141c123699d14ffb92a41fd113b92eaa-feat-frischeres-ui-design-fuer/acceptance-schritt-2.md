# Abnahmeprüfung – Entwicklungsschritt 2

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- Keine Abweichungen gefunden.

## Hinweise

### Geprüfte Akzeptanzkriterien

1. **Gesamtstatus-Badge-Logik unverändert:** Erfüllt. `RenderPageHead`
   (`server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs:93-107`)
   bildet dieselben vier Zustände über dieselben Bedingungen ab wie zuvor:
   `Count == 0` → Badge `offline`, `anyConnected && anyIsStale` → `stale`
   „teilweise veraltet", `anyConnected` → `online` „online", sonst `offline`
   „offline". Einzige Änderung ist der Label-Text des Leer-Zustands von
   „keine Instanz" auf „keine Daten" — exakt die Formulierung, die das
   Akzeptanzkriterium und der Projektplan vorgeben.

2. **Instanzkarten nur Felder mit Datenquelle:** Erfüllt.
   `RenderInstanceCard` (`StatusPageComposer.cs:109-157`) zeigt Instanzname
   bzw. Kurz-ID (`ShortId`), Status-Chip (Online/Veraltet/Offline aus
   `Connected`/`IsStale`), Versions-Chip aus `Snapshot.AppVersion`,
   „Letzter Kontakt" aus `LastSeenUtc` (relativ, bei veralteter Instanz rot)
   und „Aktive Automatisierungen" aus `RunningAutomationsCount`, dazu die
   Warnzeile `.card-warn` bei getrennten/veralteten Instanzen. Host, OS, PID,
   Commit, Laufzeit, Latenz und PROD-Chip fehlen — per Test
   `Render_InstanceCard_ShowsOnlyFieldsWithDataSource` negativ abgesichert
   (`StatusPageComposerTests.cs:345-363`).

3. **„Aktuelle Aufgaben" instanzübergreifend:** Erfüllt. `RenderTasksTable`
   (`StatusPageComposer.cs:159-196`) aggregiert per `SelectMany` die
   `WorkItems` aller Instanzen; Spalten: Aufgabe (Issue-Ref-Chip + Titel),
   Status (`RunPill`), Substatus (inkl. „pausiert bis {t} UTC"),
   Art/Zweck (`Kind` + `Purpose` — Purpose erstmals dargestellt,
   `KindPurposeText` `:393-401`), Instanz, Repository, Referenzen (PR-Chips
   mit `title=`-Tooltip aus `PullRequests.Title` und Status-Chip aus
   `PullRequests.Status`) sowie Letzter Heartbeat relativ. Keine TSK-ID, kein
   Filter/Suchfeld (Test-`NotContain("filtern")`/`"<input type=\"text\""`).
   `RunPill` (`:403-412`) ist wörtlich identisch zur Vorversion.
   Fußzeile zählt aktiv/wartend/pausiert.

4. **SCM-Feed aggregiert, Mapping unverändert:** Erfüllt. `RenderScmFeed`
   (`StatusPageComposer.cs:225-266`) aggregiert die `ScmEvents` aller
   Instanzen, sortiert `OrderByDescending(ReceivedUtc)`; `ScmStatusPill`
   (`:414-420`) ist wörtlich unverändert (Verarbeitet/Aufgenommen→done,
   Abgelehnt/Fehlgeschlagen→err, Wartend/Verzögert→wait, Rest→pause).
   Event-Typ wird per `SplitReference` (`:271-281`, Split am letzten
   Leerzeichen) aus `ReferenceDisplay` als `chip type` gerendert, der Rest
   als verlinkter `chip ref`; Quell-Instanz und relative Zeit je Zeile.

5. **GitHub-Bereich:** Erfüllt. `RenderGitHubRepository`
   (`StatusPageComposer.cs:283-346`) rendert je Repo die Karten „Letzte
   Releases" und „Offene Pull Requests" im `.gh-grid`; bei `repo.Error` eine
   `.err-card` mit Fehlertext, `ErrorUtc`-Zeitpunkt und „Erneut
   prüfen"-Reload-Link (`<a href="">` = GET-Reload), die bisherigen Daten
   bleiben darunter sichtbar. Keine Workflow-Runs, kein Rate-Limit, keine
   Branch-/Tag-Zähler (OF-5). Der Zusatz „· n offene Issues" im `h2` ist
   Ist-Verhalten aus `OpenIssuesCount` (bereits in der Vorversion gerendert,
   echte Datenquelle) — kein verbotener Entwurfs-Zähler.

6. **Leer-Zustand Onboarding-Karte + /admin/tokens:** Erfüllt.
   `RenderOnboarding` (`StatusPageComposer.cs:352-381`) rendert die
   `.onboard`-Karte mit drei nummerierten Schritten (Token erstellen →
   Token hinterlegen → Verbindung prüfen) und Hinweistext auf
   Einstellungen → Automatisierung → Remote-Übersicht. Der Link
   `href="/admin/tokens"` erscheint nur für `user.IsAdmin`; Überwacher
   erhalten stattdessen einen Hinweis — fachlich korrekt (die Token-Seite
   wäre für sie ohnehin 403) und per Test
   `Render_NoInstances_Watcher_HidesTokenLink` abgesichert.

7. **Invarianten:** Erfüllt. `<meta http-equiv="refresh" content="…">` aus
   `refreshSeconds` (`:43`), `/status.json`-Link in der Meta-Zeile (`:56`),
   Read-only: der Composer erzeugt weder `<form>` noch `<button>` — einziger
   Button ist „Abmelden" im Shell-Header (Test
   `Render_OnlineInstance_ContainsAllSectionsAndNoButtons` assertiert das
   weiterhin). Externe Links ausschließlich über die http/https-Whitelist
   `IsSafeHttpUrl` (`:449-451`) in `AppendRefChip`/`AppendLinked`; alle
   Benutzer-/Snapshot-Inhalte laufen durch `E()` (`WebUtility.HtmlEncode`),
   inkl. `title=`-Attributen. Repo-weite Suche bestätigt: keine
   `stale-note`-/`inst-row`-/`Laufende Aufgaben`-Reste in Code oder Doku;
   Dumps enthalten kein `<script>`/`<link>`/`@import`, nur relative und
   `https://github.com`-Links.

8. **Tests angepasst + neue substanzielle Assertions; Relay/E2E grün:**
   Erfüllt. Eigenständig verifiziert:
   `dotnet build server/Softwareschmiede.StatusServer.Tests` sauber
   (0 Warnungen/0 Fehler) und
   `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests`
   synchron → **175/175 grün, 0 übersprungen** (Deckung mit der
   `changes.log`-Angabe). Neue/erweiterte Tests:
   `Render_NoInstances_ShowsOnboardingCard`,
   `Render_NoInstances_Watcher_HidesTokenLink`,
   `Render_GitHubError_ShowsErrorCard`,
   `Render_InstanceCard_ShowsOnlyFieldsWithDataSource`,
   `Render_TasksTable_AggregatesInstancesWithAllColumns`,
   `Render_ScmFeed_AggregatesAcrossInstancesNewestFirst`,
   `Render_AggregatedSections_CarryInstanceReference`; `StatusRelayRoundtripTests`
   auf den neuen Sektionsnamen „Aktuelle Aufgaben" gezogen.

9. **E2E-Nachweise:** Erfüllt. Unter `e2e-artifacts/` liegen `lightx`/`darkx`
   (befüllte Übersicht) und `lightxleer`/`darkxleer` (Leer-Zustand) je als
   `.html` + `.png`; dazu `status.json.txt` als Beleg des Relay-Payloads.
   `lightx.html` gelesen: echte Instanzdaten (zwei Instanzen
   „E2E-Workstation"/„Laptop Martin", letztere offline mit Warnzeile, echte
   App-Versionen), echte Aufgaben-Tabelle (4 Zeilen mit Issue-Chips
   `#500`/`#487`/`#441`, PR-Chips `#509`/`#512` inkl. Titel-Tooltip und
   Status-Chips Open/Draft, „pausiert bis"-Substatus, dim-Markierung der
   Offline-Instanz-Zeile), SCM-Feed mit Typ-Chips (IssueComment/PullRequest/
   Issue) und Quell-Instanzen, GitHub-Bereich mit 5 Releases + 2 offenen PRs
   sowie echtes Antiforgery-Token aus dem Live-Lauf. `lightxleer.html`
   zeigt Badge „keine Daten", die Onboarding-Karte und den Token-Link.
   Drei PNGs visuell geprüft (`lightx.png`, `darkx.png`, `darkxleer.png`):
   Layout korrekt — Gesamtstatus-Badge, Instanzkarten-Raster,
   Aufgaben-Tabelle und SCM-Feed sichtbar, Dark-Palette sauber, Leer-Zustand
   als zentrierte Onboarding-Karte.

### Beobachtungen (keine Abweichungen)

- Der Leer-Zustands-Badge-Text änderte sich von „keine Instanz" auf „keine
  Daten" — entspricht wörtlich dem Akzeptanzkriterium/dem Plan; die
  Zustandslogik selbst ist unverändert.
- Der `/admin/tokens`-Link im Leer-Zustand ist admin-only (Watcher sehen
  einen Hinweis) — sinnvolle Konkretisierung des Plans, getestet.
- PR-`Title` wird als `title=`-Tooltip am PR-Chip dargestellt (nicht als
  eigener sichtbarer Text); `Status` als `chip type`. Deckt die Forderung
  „PR-Title/Status dargestellt".
- `status.html` im Projektverzeichnis wurde als Referenz-Dump auf die
  befüllte neue Übersicht aktualisiert (OF-7); `docs/help/status-webseite/
  api.md` beschreibt den neuen Seitenaufbau konsistent.
- `PageShell.cs` enthält nur zwei Minimal-Änderungen dieses Schritts:
  fehlendes `--err-border` in `DarkThemeVars` ergänzt (wird von
  `.card-warn`/`.err-card` genutzt) und die tote `.inst-row`-Regel entfernt.
- Die stabile Lane `src/Softwareschmiede.Tests` wurde vom Prüfer nicht
  erneut durchlaufen — der Diff berührt ausschließlich den StatusServer
  (Composer, PageShell-Token, Tests, Doku, Artefakte); dessen Suite ist
  vollständig und grün verifiziert. `changes.log` meldet 2880/2883 für die
  stabile Lane (3 bekannte Nichtbestandene, keine neue Regression
  behauptet/geprüft).
- `dotnet format --verify-no-changes` wurde vom Prüfer nicht erneut
  ausgeführt; laut `changes.log` vom Entwicklungsschritt gelaufen.
