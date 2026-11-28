# Tasks: Status-Übersicht im „Precision Operations"-Design (Schritt 2)

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Composer | `RenderPageHead`: Badge-Text „keine Daten", Untertitel, `.inst-row` entfernen | Offen | — |
| 2 | Composer | `RenderInstanceCard`: Instanzkarte (Name, Status-Badge, Versions-Chip, Letzter Kontakt, Aktive Automatisierungen, In-Karten-Warnzeile) | Offen | — |
| 3 | Composer | `RenderTasksTable` + `RenderTaskRow`: instanzübergreifende Tabelle (Referenz, Titel, Status, Substatus „pausiert bis", Art/Zweck, Instanz, Repository, Issue-/PR-Chips, Heartbeat) | Offen | — |
| 4 | Composer | `RenderScmFeed` + `RenderScmFeedRow`: aggregierter Feed (Status-Badge, Typ-Chip, Referenz-Chip verlinkt, Diagnose, Quell-Instanz, Zeit) | Offen | — |
| 5 | Composer | `RenderGitHubRepository`: `.gh-grid` Releases + „Offene Pull Requests" + `.err-card` mit Reload-Link | Offen | — |
| 6 | Composer | `RenderOnboarding`: 3-Schritte-Karte + `/admin/tokens`-Link nur für Admins | Offen | — |
| 7 | Composer | `FmtAgo` relativer Zeit-Formatter + `SplitReference` Typ/Rest-Trennung | Offen | — |
| 8 | Composer | `Css`-Konstante umschreiben (Kartenraster, Datentabelle mit `th`, Feed, GH-Grid, Error-Card, Onboarding) — nur Token-Farben | Offen | — |
| 9 | Tests | `StatusPageComposerTests` an neue Struktur anpassen | Offen | — |
| 10 | Tests | Neue Assertions: Instanzkarte, Aufgaben-Tabelle, SCM-Feed, Onboarding (Admin/Watcher), GitHub-Error-Card | Offen | — |
| 11 | Tests | `StatusRelayRoundtripTests`: „Laufende Aufgaben" → „Aktuelle Aufgaben" | Offen | — |
| 12 | Verifikation | `dotnet build` + `dotnet test` StatusServer-Tests + `dotnet format --verify-no-changes` | Offen | — |
| 13 | E2E | StatusServer real starten, Relay-Snapshots pushen, HTML-Dumps (befüllt + leer, Light + Dark), PNGs per Headless-Chrome, Sichtprüfung, `status.html`-Referenz ersetzen | Offen | — |
| 14 | Dokumentation | `docs/help/status-webseite/` aktualisieren + `changes.log` + README-Check | Offen | — |
