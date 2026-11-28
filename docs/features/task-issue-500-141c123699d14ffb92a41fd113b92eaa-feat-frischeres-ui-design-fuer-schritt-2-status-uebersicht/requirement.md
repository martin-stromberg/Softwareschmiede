# Übersetzte Anforderung

## Fachliche Zusammenfassung

Die Status-Übersicht (`GET /`, `StatusPageComposer.Render`) wird vollständig auf den
Stitch-Entwurf „Precision Operations" umgebaut (Referenzen `docs/design/status-webseite-stitch/`:
`status-aufgaben.png/.dark.png/.html` als Hauptreferenz für Instanzkarten + Aufgaben-Tabelle +
SCM-Feed + GitHub-Bereich, `status-leer.*` für den Leer-Zustand, `status.png` als Gesamt-Referenz).
Inhaltlich werden die bisherigen per-Instanz-Sektionen („Laufende Aufgaben", „Wartet auf
Anwender", „Letzte SCM-Ereignisse") durch instanzübergreifende, datendichtere Darstellungen
ersetzt und eine neue Instanzkarten-Ebene sowie ein geführter Leer-Zustand eingeführt.
Der Ist-Funktionsumfang bleibt erhalten; Entwurfs-Elemente ohne Datenquelle werden weggelassen
(Entscheidungen OF-1..OF-7 aus `docs/projects/…/gap-analysis.md`).

## Betroffene Klassen und Komponenten

- `StatusPageComposer` (`server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs`) —
  einzige zu ändernde Render-Klasse; Signatur von `Render` bleibt unverändert.
- Datenquellen (unverändert, nur neu/ausführlicher gerendert):
  - `InstanceSnapshotView` (`InstanceId`, `InstanceName`, `Snapshot`, `Connected`,
    `LastSeenUtc`, `IsStale`)
  - `StatusSnapshot` (`AppVersion`, `RunningAutomationsCount`, `WorkItems`, `ScmEvents` —
    `AppVersion` und `RunningAutomationsCount` werden erstmals eingeblendet)
  - `StatusSnapshotWorkItem` (`Title`, `Status`, `RunStatus`, `Kind`, `Purpose` —
    erstmals gerendert, `PausedUntilUtc`, `LastHeartbeatUtc`, `IssueNumber`, `IssueUrl`,
    `RepositoryName`, `PullRequests` mit `Number`/`Title`/`Status`/`Url`)
  - `StatusSnapshotScmEvent` (`Status`, `Reason`, `ReceivedUtc`, `ReferenceDisplay`, `Url`)
  - `GitHubRepositoryStatus` (`DisplayName`, `Url`, `OpenPullRequests`, `Releases`,
    `OpenIssuesCount`, `FetchedUtc`, `Error`, `ErrorUtc`)
- `PageShell` — unverändert; `ThemeCss`, `NavCss`, `AppendShellHeader`, `.page-head`,
  `.page-foot`, Chip-/Badge-Tokens werden wiederverwendet. Seiten-CSS der Status-Seite
  wird im Composer auf das Karten-/Tabellen-/Feed-Layout erweitert (nur Token-Farben).
- Tests: `StatusPageComposerTests` (wörtliche Markup-Assertions mitziehen + neue
  Assertions), `StatusServerUserFlowTests`, `StatusRelayRoundtripTests` (grün halten).

## Implementierungsansatz

- Gesamtstatus-Badge in der Kopfzeile mit unveränderter Zustandslogik
  (online / teilweise veraltet / offline / keine Daten).
- Section „App-Instanzen" mit Kartenraster: je Instanz eine Karte mit Instanzname,
  Status-Chip (Online/Veraltet aus `Connected`/`IsStale`), Version-Chip (`AppVersion`),
  Detail-Grid (Letzter Kontakt `LastSeenUtc`, Aktive Automatisierungen
  `RunningAutomationsCount`) und — bei getrennter/veralteter Instanz — Warnzeile in
  der Karte. Felder ohne Datenquelle (Host, OS, PID, Commit, Laufzeit, Latenz,
  PROD-Chip) erscheinen nicht (OF-1).
- Neue instanzübergreifende Tabelle „Aktuelle Aufgaben": aggregiert die `WorkItems`
  aller Instanzen; Spalten Referenz (Issue-`#n` verlinkt, sonst Titel), Titel, Status
  (`RunPill`-Mapping unverändert), Substatus inkl. „pausiert bis {t}", Art/Zweck
  (`Kind` + `Purpose`), Instanz, Repository, Issue-/PR-Chips (`Number`, `Title`,
  `Status` — erstmals dargestellt), Letzter Heartbeat. Keine TSK-ID-Spalte (OF-2),
  kein Filter/Suchfeld (OF-3).
- Neuer Feed „Letzte SCM-Ereignisse" über alle Instanzen: Status-Badge
  (`ScmStatusPill`-Mapping unverändert), verlinkter Referenz-Chip aus
  `ReferenceDisplay`/`Url` (enthält den Event-Typ als Text-Chip), Diagnose (`Reason`),
  Zeit (`ReceivedUtc`), Quell-Instanz.
- GitHub-Bereich je Repository: Releases-Liste, beibehaltene Untersection „Offene
  Pull Requests" (OF-4), bei Fehler Error-Card mit `Error`/`ErrorUtc` + Reload-Link
  („Erneut prüfen"); Workflow-Runs/Rate-Limit/Branch-Tag-Zähler erscheinen nicht (OF-5).
- Leer-Zustand als 3-Schritte-Onboarding-Karte (Token erstellen → in App hinterlegen →
  Verbindung prüfen) mit Link auf `/admin/tokens`; fachlich deckungsgleich zum
  Ist-Hinweis.
- Invarianten: Meta-Refresh (`Page:RefreshSeconds`), `/status.json`-Link,
  Read-only-Seite (keine Form-Buttons im Inhaltsbereich), externe Links nur http/https
  (`IsSafeHttpUrl`), XSS-Escaping aller Fremdinhalte, kein JS, keine `style=`-Attribute,
  keine Literal-Farben außerhalb der Token-Definitionen.

## Konfiguration

Keine neuen Konfigurationseinträge. `Page:RefreshSeconds`, `App:StaleAfterSeconds` und
`GitHub:Repositories` bleiben unverändert.

## Offene Fragen

Keine — die fachlichen Entscheidungen OF-1..OF-7 sind in `gap-analysis.md` getroffen;
die Sortierlogik der aggregierten Tabellen/Feeds wird im Plan festgelegt
(Empfehlung: Heartbeat/Received absteigend, Instanzname stabilisierend).
