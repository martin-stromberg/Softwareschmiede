# Übersetzte Anforderung: Design-System-Basis „Precision Operations" — Theme-Tokens und gemeinsames Seitengerüst (Schritt 1 von Issue #500)

## Fachliche Zusammenfassung

Die server-seitig gerenderte Status-Webseite des `Softwareschmiede.StatusServer`
erhält als Fundament für das neue Design „Precision Operations" (Stitch-Entwurf,
`docs/design/status-webseite-stitch/`): Die CSS-Token-Palette in
`PageShell.ThemeCss`/`DarkThemeVars` wird auf die neue Farbwelt (Primary
`#2563EB`, Light + Dark) umgestellt, und alle Seiten bekommen ein neues
gemeinsames Gerüst — fixe Kopfzeile mit Produkt-Signet, Navigation inkl.
Admin-gruppierter Einheit, Benutzer-Kontext mit Rollen-Badge, optionale
Kontext-/Breadcrumb-Zeile sowie Fuß-/Meta-Zeile mit Reload-Link. Die
bestehenden Seiteninhalte bleiben fachlich unverändert und werden auf das neue
Gerüst gesetzt (Zwischenstand; Inhalte folgen in Schritten 2–4 des
Projektplans).

## Betroffene Klassen und Komponenten

- `PageShell` (`server/Softwareschmiede.StatusServer/Pages/PageShell.cs`):
  `ThemeCss`, `DarkThemeVars`, `Css`, `NavCss`, `BeginPage`, `AppendHeader`,
  `AppendNav`, `EndPage` — Umbau zu Shell-Header + Page-Head + Footer.
- `StatusPageComposer` (`server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs`):
  eigener Dokument-Kopf (`data-theme`, Meta-Refresh), dunkler `header.top`
  mit Gesamtstatus-Badge und Instanz-Tags — Umstellung auf Shell-Header +
  Page-Head.
- `AuthPagesComposer` (`server/Softwareschmiede.StatusServer/Pages/AuthPagesComposer.cs`):
  Login, Registrierung, Profil, Zugriff verweigert, Formular abgelaufen —
  Aufrufe von `AppendHeader`/`AppendNav` auf das neue Gerüst umstellen;
  anonyme Seiten erhalten die Kopfzeile ohne Nav.
- `AdminPagesComposer` (`server/Softwareschmiede.StatusServer/Pages/AdminPagesComposer.cs`):
  Benutzer-, Token-, Einstellungs-, Lösch-/Widerruf-Bestätigungs- und
  Update-Installations-Seiten — Aufrufe umstellen, Admin-Kontextzeile.
- `PageUserContext` (`server/Softwareschmiede.StatusServer/Pages/PageUserContext.cs`):
  liefert `UserName`, `IsAdmin`, Antiforgery-Felder, `Theme` — Quelle für
  Benutzer-Kontext und Rollen-Badge (beide Rollen: Administration/Überwacher).
- Tests: `StatusPageComposerTests`, `AuthPagesComposerTests`,
  `AdminPagesComposerTests` (wörtliche Markup-Assertions), ggf. neue
  `PageShell`-Tests; Endpunkt-/Flow-Tests bleiben Funktionsverträge.

## Implementierungsansatz

- `ThemeCss`: Light-`:root`-Palette auf „Precision Operations" mappen
  (Surface-Stufen, Primary `#2563EB`, Tertiary/Error-Container-Farben des
  Entwurfs); `DarkThemeVars` konsistent dunkel ableiten. `data-theme`-Mechanik
  (`auto`/`light`/`dark`, `prefers-color-scheme`-Fallback,
  `:not([data-theme="light"])`-Regel) bleibt unverändert.
- Neue Shell-Bausteine in `PageShell`: Shell-Header (Signet „Softwareschmiede
  Status", Nav Status/Profil, Admin-Gruppe nur bei `IsAdmin`, Benutzer-Kontext
  mit Rollen-Badge, Abmelden als POST-Formular mit Antiforgery-Feld),
  Page-Head (Seitentitel + optionale Kontextzeile), Footer/Meta-Zeile mit
  Reload-Link (`href=""`-GET-Reload).
- Chip-/Badge-System auf Token-Basis: Rollen-Chips (Admin/Watcher),
  Status-Badges und Referenz-Chips über eigene `--chip-*`-/`--role-*`-Tokens.
- Kein JavaScript, keine externen Ressourcen (keine Fonts/Icon-CDNs des
  Stitch-Exports — Signet als inline SVG/CSS-Mark), keine `style=`-Attribute,
  keine Literal-Hexfarben außerhalb der Variablendefinitionen.

## Konfiguration

Keine neuen Konfigurationseinträge; `Page:RefreshSeconds` (Meta-Refresh der
Status-Seite) bleibt.

## Offene Fragen

Keine — Designentscheidungen (Admin-Gruppe CSS-only oder flach, wegzulassende
Entwurfs-Elemente OF-1..OF-7) sind durch Projektplan und Gap-Analyse
vorgegeben.
