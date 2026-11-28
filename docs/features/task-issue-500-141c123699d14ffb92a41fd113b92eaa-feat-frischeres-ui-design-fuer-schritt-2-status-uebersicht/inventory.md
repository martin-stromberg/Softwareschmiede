# Bestandsaufnahme: Status-Übersicht im „Precision Operations"-Design (Schritt 2)

Analysiert wurde der `StatusPageComposer` und seine Datenquellen bezogen auf den
Umbau der Status-Übersicht (Instanzkarten, „Aktuelle Aufgaben", „Letzte
SCM-Ereignisse", GitHub-Bereich, Onboarding-Leerzustand).

## Zusammenfassung

- `StatusPageComposer.Render` erzeugt aktuell pro Instanz drei separate
  `<section>`-Blöcke („Laufende Aufgaben (n)", „Wartet auf Anwender (n)",
  „Letzte SCM-Ereignisse (n)") — die instanzübergreifende Aggregation fehlt
  vollständig.
- Instanzkarten existieren nicht; Instanzname erscheint nur als `.inst`-Chip im
  `page-head` und pro Section-Überschrift. `StatusSnapshot.AppVersion` und
  `RunningAutomationsCount` werden bisher **nicht** gerendert.
- `StatusSnapshotWorkItem.Purpose` sowie `StatusSnapshotPullRequest.Title`/`Status`
  werden bisher **nicht** gerendert — die Datenquellen liefern sie bereits.
- SCM-Feed und Aufgaben-Tabellen nutzen `RunPill`/`ScmStatusPill`-Mappings, die
  unverändert übernommen werden können.
- GitHub-Bereich existiert mit Releases + „Offene Pull Requests" +
  `.stale-note`-Fehlerzeile; die Error-Card mit Reload-Link fehlt.
- Leer-Zustand ist aktuell `.stale-note` + `.empty`-Text; die Onboarding-Karte
  mit 3 Schritten und `/admin/tokens`-Link fehlt.
- `PageShell` stellt seit Schritt 1 das Gerüst (`BeginPage`, `AppendShellHeader`,
  `AppendPageHead`, `ThemeCss`, `NavCss`, `.page-foot`, Chip-/Badge-Tokens) —
  die Status-Seite bettet `ThemeCss + eigenes Css + NavCss` ein und baut ihr
  `<head>` selbst (wegen `meta http-equiv="refresh"`).
- Sicherheitsinvarianten vorhanden: `IsSafeHttpUrl` (http/https-Whitelist),
  `E()` = `WebUtility.HtmlEncode`, defensives `?? []` gegen null-Listen
  aus Fremd-Snapshots.

## Details

- [Datenmodell](inventory/models.md)
- [Logik](inventory/logic.md)
- [Tests](inventory/tests.md)
