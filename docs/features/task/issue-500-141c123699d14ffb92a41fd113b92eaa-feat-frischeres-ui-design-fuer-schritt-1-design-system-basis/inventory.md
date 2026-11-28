# Bestandsaufnahme: Design-System-Basis „Precision Operations" — Theme-Tokens und gemeinsames Seitengerüst

Analysiert wurde das Seitengerüst des `Softwareschmiede.StatusServer`
(`PageShell`, die drei Seiten-Composer, `PageUserContext`) sowie die
bestehenden Markup-Tests, bezogen auf Schritt 1 des Projektplans zu Issue #500.

## Zusammenfassung

- `PageShell` stellt heute den Dokument-Rahmen (`BeginPage`/`EndPage`),
  `header.top` als dunkle Titelzeile (`AppendHeader`) und `nav.topnav`
  (`AppendNav`) bereit; die Theme-Mechanik (`data-theme`,
  `prefers-color-scheme`-Fallback, `DarkThemeVars`-Wiederverwendung) ist
  bereits die vom Projekt geforderte Struktur und muss nicht neu erfunden
  werden.
- `StatusPageComposer` baut seinen Dokument-Kopf selbst (Meta-Refresh) und
  nutzt `PageShell.ThemeCss`, `PageShell.NavCss` sowie `PageShell.AppendNav`;
  sein `header.top` enthält Gesamtstatus-Badge und Instanz-Tags.
- `AuthPagesComposer` und `AdminPagesComposer` rufen durchgängig
  `BeginPage` → `AppendHeader` → (bei angemeldeten Seiten) `AppendNav` →
  `EndPage`; anonyme Seiten (Login, Register, Formular-abgelaufen) rufen nur
  `AppendHeader` ohne Nav.
- `PageUserContext` liefert bereits `UserName`, `IsAdmin`, `Theme` und die
  Antiforgery-Felder — für das Rollen-Badge beider Rollen ist keine neue
  Datenquelle nötig (`StatusRoles.DisplayName` bildet „Überwacher").
- Es existiert keine `PageShell`-Testklasse; Gerüst-/Nav-/Theme-Assertions
  liegen verteilt in `StatusPageComposerTests`, `AuthPagesComposerTests` und
  `AdminPagesComposerTests` und prüfen teils wörtliches Markup
  (`badge online`, `class="inst on-dark"`, `white-space: nowrap`-Verbot,
  `style=`-Verbot, `data-theme`-Attribute, Admin-Links).

## Details

- [Seitengerüst und Composer (Logik)](inventory/logic.md)
- [Modelle, Enums und Konstanten](inventory/models.md)
- [Tests](inventory/tests.md)
- [Design-Referenz-Mapping](inventory/design.md)
