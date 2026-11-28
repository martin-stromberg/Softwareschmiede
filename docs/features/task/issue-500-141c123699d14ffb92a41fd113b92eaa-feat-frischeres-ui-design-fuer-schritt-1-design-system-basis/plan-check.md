# Plan-Check: Schritt 1 — Design-System-Basis „Precision Operations"

Geprüft: `plan.md` gegen `requirement.md`, `inventory/` und die
Akzeptanzkriterien aus `project-plan.md` (Schritt 1).

## Akzeptanzkriterien-Abdeckung

| Kriterium | Abgedeckt durch |
|---|---|
| `data-theme`-Mechanik unverändert; keine Literal-Hexfarben außerhalb Variablen, keine `style=`, keine externen Ressourcen, kein JS | Plan: `ThemeCss`/`DarkThemeVars` bleiben Mechanik-tragend; Signet als Inline-SVG; Dropdown CSS-only; CSS-Prüfungen per Test |
| Kopfzeile + Nav auf allen angemeldeten Seiten; Admin-Einheit nur bei `IsAdmin` (CSS-Dropdown oder flach); Überwacher-Rollen-Badge; Abmelden POST + Antiforgery | `AppendShellHeader` (Plan §Änderungen); Watcher-Fall explizit getestet |
| Alle Seiten rendern fehlerfrei (Zwischenstand) | Umstellungen sind Aufruf-Ersetzungen; Flow-Tests bleiben Vertrag |
| Markup-Tests angepasst + neue Assertions (Kopfzeile, Admin-Gruppe, Rollen-Badge, Palette) | Plan §Tests |
| E2E-Nachweis HTML-Dumps Light+Dark unter `e2e-artifacts/` | Umsetzungsreihenfolge Schritt 5 |

## Risiken / Abhängigkeiten

- Wörtliche Assertions (`inst on-dark`, Button-Verbot, `nowrap`-Verbot,
  `Administration`-Verbot für Watcher, `style=`-Verbot) sind im Plan
  benannt — Implementierung muss `.nav-group` ohne `<button>` und ohne
  `white-space: nowrap` bauen.
- `StatusPageComposer` bettet `PageShell.Css` **nicht** ein — Shell-,
  `.page-head`- und `.inst-row`-Stile müssen in `NavCss` (wird eingebettet)
  oder im eigenen `Css` der Status-Seite liegen. **Entscheidung:**
  Shell/Gerüst-Stile kommen in `NavCss`, damit beide Einbettungspfade sie
  erhalten.
- Sticky statt fixed: visuell gleichwertig (Kopfzeile bleibt oben), ohne
  Body-Offset — im Plan begründet.

## Ergebnis

Plan ist vollständig und umsetzbar; Abschnitt „Offene Punkte" ist leer.
Freigabe für die Implementierung.
