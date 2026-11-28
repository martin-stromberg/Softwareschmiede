# Übersetzte Anforderung

## Fachliche Zusammenfassung

Der Administrationsbereich der Status-Webseite (StatusServer) wird vollständig auf den bestätigten Stitch-Entwurf „Precision Operations" umgebaut (Entwicklungsschritt 4 des Projektplans zu Issue #500). Betroffen sind die Ansichten Benutzerverwaltung (`admin-benutzer`, `admin-benutzer-loeschen`), Token-Verwaltung (`admin-tokens`, `admin-tokens-leer`, `admin-token-widerrufen`), Einstellungen (`admin-einstellungen`) und die Ergebnisseite „Update wird installiert" (`admin-update-installation`). Die Umsetzung erfolgt rein server-seitig gerendert (JS-frei, Token-CSS, keine Literal-Farben, keine `style=`-Attribute), Light + Dark. Der Ist-Funktionsumfang bleibt erhalten; einzige funktionale Anpassung ist eine serverseitige Pflicht-Checkbox-Prüfung beim Token-Widerruf.

## Betroffene Klassen und Komponenten

- `AdminPagesComposer` (`server/Softwareschmiede.StatusServer/Pages/AdminPagesComposer.cs`) — kompletter Umbau der Render-Methoden `RenderUserList`, `RenderTokenList`, `RenderUserDeleteConfirm`, `RenderTokenRevokeConfirm`, `RenderSettings`, `RenderUpdateInstallStarted`.
- `AdminEndpoints` (`server/Softwareschmiede.StatusServer/Endpoints/AdminEndpoints.cs`) — ausschließlich `PostTokenRevoke`: serverseitige Prüfung des neuen Pflicht-Checkbox-Felds (Muster wie `confirmDowntime` in `PostUpdateInstall`).
- `PageShell` (`server/Softwareschmiede.StatusServer/Pages/PageShell.cs`) — Wiederverwendung der vorhandenen Bausteine (`auth-card`, `opt-card`, `error-card`, `diag`, `kv-grid`, `chip`, `pill`, `btn`, `role-chip`, `token-once`); ggf. kleine CSS-Ergänzungen (Kennzahlen-Zeile, Aktions-Buttons, Metadaten-/Profilkarte, Warn-/Error-Card) auf Token-Basis.
- Daten-/DTO-Typen (unverändert gelesen): `UserAdminListItem`, `RelayToken`, `StatusServerUpdateSettings`, `StatusServerUpdateStatus`, `PageUserContext`, `StatusRoles`, `StatusMessages`.
- Tests: `AdminPagesComposerTests` (Markup-Assertions anpassen + neue Assertions für Kennzahlen, Optionskarten, Pflicht-Checkbox client+server, Warn-/Error-Karten), `AdminUserTests`, `AdminTokenTests` (Widerruf mit/ohne Checkbox), `AdminSettingsTests`, `AdminUpdateSettingsTests`, `StatusServerUpdateFlowTests`.
- E2E-Nachweise: HTML-Dumps + PNGs (Light + Dark) unter `docs/projects/task-issue-500-…/e2e-artifacts/`.

## Implementierungsansatz

### Benutzerverwaltung (`RenderUserList`)

- Kennzahlen-Zeile (registriert / aktiv / gesperrt / deaktiviert), aus der bereits geladenen `users`-Liste abgeleitet (keine neue Datenquelle).
- Tabelle im Entwurfs-Layout: Benutzername, Rolle als Badge (`role-chip`), Status-Pillen (aktiv / gesperrt bis {t} UTC / deaktiviert), alle vier Ist-Aktionen (`…/role`, `…/deactivate`/`…/activate`, `…/unlock`, Lösch-Link `…/delete`).
- Letzter-Admin-Schutz: Pill „letzter Admin", deaktivierte Aktionen mit Tooltip (bestehende `title`-Texte) plus Hinweiszeile „Der letzte Administrator kann nicht gelöscht oder deaktiviert werden."
- Anlegen-Formular: `username` (mit `pattern`/`title`-Hinweis), `password` (`minlength`), Rolle als Optionskarten (`opt-card` + radio `name="role"`, Werte `Ueberwacher`/`Administration`); **keine** Passwort-Wiederholung (kein Server-Feld). Entwurfs-Elemente ohne Endpunkt (Bearbeiten, Filter/Suche, Batch-Export, 2FA, Sperr-Banner, „Letzte Anmeldung", Kurzbeschreibung) fallen weg (OF-1/OF-3/OF-6).

### Lösch-Bestätigung (`RenderUserDeleteConfirm`)

- Zentrierte Bestätigungskarte mit Profilkarte des Ziel-Benutzers (Name, Rolle, Status — Aufrufkontext um `UserAdminListItem` bzw. äquivalente Daten erweitern), Konsequenz-Hinweis (unwiderruflich), POST + Abbrechen.
- Optionale Aktion „stattdessen deaktivieren" auf den bestehenden Endpunkt `POST /admin/users/{id}/deactivate` (POST-Formular mit Antiforgery — kein nackter Link, da Mutation).

### Token-Verwaltung (`RenderTokenList`)

- Kennzahlen (registriert / aktiv (gültig) / widerrufen) aus der Token-Liste abgeleitet.
- Prominente Einmal-Klartext-Karte (`?created=` unverändert Single-Use) im Entwurfs-Stil.
- Tabelle: Bezeichnung, Erstellt (UTC), Status-Pillen, Widerruf-Link auf GET-Bestätigungsseite; **ohne** „Zuletzt verwendet" (keine Quelle).
- Geführter Leer-Zustand mit Erklärung (`/relay` lehnt ohne Token ab) und Anlegen-Formular; optionale `/relay`-Info-Karte.
- Anlegen-Formular nur `label` (keine Gültigkeitsdauer/Scopes — OF-6) + Hinweis „einmalig im Klartext, gehasht hinterlegt".

### Widerruf-Bestätigung (`RenderTokenRevokeConfirm`)

- Metadaten-Karte (Bezeichnung, Status, Erstellt), Konsequenz-Hinweis (HTTP-401-Folge), Pflicht-Checkbox (HTML-`required` + serverseitige Prüfung in `PostTokenRevoke`), POST + Abbrechen.

### Einstellungen (`RenderSettings` + `AppendUpdateSection`)

- Sitzungs-Section mit Status-Zeile „Aktiv ({n} Min)"; Feld/Grenzen/Hilfetext unverändert.
- Update-Bereich: alle Ist-Felder sichtbar (installierte/verfügbare Version, Zustand als Status-Badge aus `UpdateStateText`, letzte Prüfung, letzter Fehler als Error-Card, Protokoll-Pfad); Warnkarte für verwaiste Installationssperre mit Reset-Button; Bereich „Kanal und Automatisierung" beibehalten; Aktionen „Jetzt nach Update suchen" + „Update installieren" mit Downtime-Pflicht-Checkbox (Ist-Text).

### Ergebnisseite (`RenderUpdateInstallStarted`)

- Statische Statuskarte ohne Redirect, Hinweis aufs Update-Protokoll; **keine** Versions-Sprunganzeige (keine Datenquelle).

## Konfiguration

Keine neuen Konfigurationseinträge.

## Offene Fragen

Keine — die fachlichen Entscheidungen (OF-1..OF-7) sind im Projekt bereits durch den Projektleiter getroffen (`docs/projects/…/gap-analysis.md`).
