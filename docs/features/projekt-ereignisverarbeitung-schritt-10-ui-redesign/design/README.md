# Stitch-Designartefakte (Phase 1)

Stitch-Projekt: `projects/13385768892635234457` (Titel: „Softwareschmiede Orchestrierungs-Oberflächen Redesign (Schritt 10)"), erzeugt 2026-12-22.

## Dateien

| Datei | Inhalt |
|---|---|
| `screen1-projekt-orchestrierung-dark.png` / `.html` | **Richtung A:** Projekt-Orchestrierung, Karten-Feed, dunkel. Screen-Id `904cf58637b1419dbfae7ffacc891bcf`, Designsystem `assets/cd00eca6d7574e81b09076a38791a59b` („Project Orchestration Workspace", Indigo #6366F1, Inter + JetBrains Mono, DARK) |
| `screen1b-projekt-orchestrierung-light-timeline.png` / `.html` | **Richtung B:** Projekt-Orchestrierung, kompakte Timeline, hell. Screen-Id `7bc0b89fff454c809930557792767b46`, Designsystem `assets/be2f6255422544c6a85b8901e71fd904` („Developer Light", Blau #0969DA, LIGHT) |
| `screen2-scm-ereignisse-dark.png` | SCM-Ereignisse Master-Detail, Richtung A / Designsystem A. Screen-Id `8e4778bb2a6e4a0aa265014906a467bb` (HTML nicht heruntergeladen — bei Bedarf `projects/13385768892635234457/files/e80c1091a80e4278bcf5f52a3cceb944` via `download_file`) |

## Wichtige Hinweise

- Die HTML-Dateien sind statische Referenz (Tailwind/Material-3-Tokens), **keine** Templates — Abbildung auf WPF/XAML und Projekt-Brushes.
- Erfundene Extras (App-Chrome, Navigation, „Neue Sitzung", Suche, Deploy, Top-Tabs) sind Design-Entgleisungen und werden NICHT umgesetzt — siehe `../plan.md` Abschnitt 1.
- Weitere Screens (SettingsView-Orchestrierungsbereiche, ggf. Dark-Variante von Richtung B bzw. Light-Variante von A) können nach der Richtungsentscheidung im selben Stitch-Projekt mit dem jeweiligen `designSystem`-Parameter nachgeneriert werden.
