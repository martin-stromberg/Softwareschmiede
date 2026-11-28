# Bestandsaufnahme: Admin-Seiten im „Precision Operations"-Design (Schritt 4, Issue #500)

Analysiert wurde der Administrationsbereich des StatusServers (Benutzer-, Token-, Einstellungs- und Update-Ansichten inkl. Bestätigungs-Zwischenseiten) bezogen auf die Anforderung in `requirement.md` — sowie das in den Schritten 1–3 bereits gemergte Design-System-Fundament.

## Zusammenfassung

- `AdminPagesComposer` rendert alle sechs Admin-Ansichten bereits funktional vollständig (Kennzahlen, Optionskarten, Metadaten-/Profilkarten, Warn-/Error-Karten fehlen noch — reine Darstellungslücken).
- `PageShell` liefert seit Schritt 1–3 das Gerüst (fixe Kopfzeile, Nav, Breadcrumb, Fußzeile) und die CSS-Bausteine (`auth-card`, `opt-card`, `error-card`, `diag`, `kv-grid`, `chip`, `pill`, `btn`, `role-chip`, `note`, `token-once`, `msg`).
- `StatusPageComposer` (Schritt 2) enthält ein eigenes, nicht geteiltes CSS mit Vorlagen für `count-chip`, `card-warn`, `err-card`, `onboard`/`steps` — Stilvorbilder für Kennzahlen-Zeilen und Leer-/Warn-Karten.
- `AdminEndpoints` ist funktional komplett: alle benötigten Routen existieren (keine neuen Routen nötig). Einzige Lücke: `PostTokenRevoke` prüft noch keine Pflicht-Checkbox.
- `GetUserDeleteConfirm` liefert bisher nur `id` + `UserName` an die Bestätigungsseite — für die Profilkarte des Entwurfs (Rolle, Status) reicht `UserAdminService.ListUsersAsync` als Datenquelle.
- `StatusMessages` deckt alle nötigen `?msg=`/`?err=`-Schlüssel ab; kein neuer Schlüssel nötig (der Checkbox-Fehlschlag rendert die Bestätigungsseite direkt mit Fehlermeldung, Muster wie `confirmDowntime`).
- Tests existieren für alle betroffenen Bereiche (`AdminPagesComposerTests`, `AdminUserTests`, `AdminTokenTests`, `AdminSettingsTests`, `AdminUpdateSettingsTests`, `StatusServerUpdateFlowTests`); wörtliche Markup-Assertions müssen mitgezogen werden.

## Details

- [Datenmodell und DTOs](inventory/models.md)
- [Logik und Endpunkte](inventory/logic.md)
- [Enums und Konstanten](inventory/enums.md)
- [Design-Referenz und CSS-Bausteine](inventory/design.md)
- [Tests](inventory/tests.md)
