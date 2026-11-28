# Design-Referenz-Mapping (Stitch „Precision Operations")

Quelle: `docs/design/status-webseite-stitch/` — Tailwind/Material-Symbols-Export
(nicht übernehmen); Werte stammen aus der Tailwind-Config der HTML-Dateien.

## Palette (Light, aus dem Export)

| Design-Token | Wert | Mapping auf Projekt-Token |
|---|---|---|
| `surface`/`background` | `#f8f9ff` | `--bg` |
| `surface-container-lowest` | `#ffffff` | `--surface` |
| `surface-container-low` | `#eff4ff` | `--surface-low` (Hover, Chips-Untergrund) |
| `surface-container` | `#e5eeff` | `--border-row`, Trennlinien |
| `surface-container-high` | `#dce9ff` | `--surface-high` (Referenz-/Typ-Chips) |
| `surface-container-highest` | `#d3e4fe` | `--pause-bg`, neutrale Chips |
| `on-surface` | `#0b1c30` | `--fg`, `--label` |
| `on-surface-variant` | `#434655` | `--muted` |
| `outline` | `#737686` | `--muted-faint` |
| `outline-variant` | `#c3c6d7` | `--border` |
| `primary` | `#004ac6` | `--accent-hover` |
| `primary-container` | `#2563eb` | `--accent` (Primary laut Schritt-Text) |
| `on-primary` | `#ffffff` | `--button-fg` |
| `primary-fixed` | `#dbe1ff` | `--pill-run-bg` |
| `on-primary-fixed-variant` | `#003ea8` | `--pill-run-fg`, aktiver Nav-Link |
| `secondary-container` | `#dae2fd` | Warte-Chip-Bg, Watcher-Rollen-Chip |
| `on-secondary-container` | `#5c647a` | Warte-Chip-Fg |
| `tertiary` | `#006329` | Erfolgs-Chip-Fg/Dot |
| `on-tertiary-container` | `#c7ffca` | Erfolgs-Chip-Bg (`--ok-bg`) |
| `error` | `#ba1a1a` | `--danger`, Fehler-Dot |
| `error-container` | `#ffdad6` | `--err-bg` |
| `on-error-container` | `#93000a` | `--err-fg`, `--danger-strong-hover` |

## Gerüst (aus `status-aufgaben.html`, Header)

- `<header>` fixed top, hell (`bg-surface/90`), Innenbreite max. ~1600 px:
  links Signet (28–32 px Quadrat `bg-primary` + Icon) + „Softwareschmiede
  Status" + PROD-Chip (**weglassen**, keine Datenquelle — OF-1);
  `<nav>` mit Status (aktiv), Profil, „Administration"-Dropdown
  (Benutzerverwaltung/Systemkonfiguration — Ist-Ziele: Benutzer, Tokens,
  Einstellungen);
  rechts Benutzer-Chip (Anzeigename + segmentiertes ROLE/ADMIN-Badge) +
  Abmelden-Link (bei uns: POST-Formular-Button).
- `<main>` mit Seiten-`h1` („Status") + Status-Badge mit Dot.
- `<footer>`: „Aktualisiert …"-Hinweis + „Aktualisieren"-Button
  (bei uns: Reload-Link, GET).
- Chip-Optik: `rounded-full`/kleine `rounded`-Labels in `font-code-sm`
  (mono, ~11 px, uppercase für Rollen).

## Dark

Keine eigene Palette im Export — Dark-Werte werden material3-konform aus den
Light-Tokens abgeleitet (dunkle Surfaces, aufgehellte Primary-Töne
(`primary-fixed-dim`/`inverse-primary` `#b4c5ff` als Akzent-Familie).
