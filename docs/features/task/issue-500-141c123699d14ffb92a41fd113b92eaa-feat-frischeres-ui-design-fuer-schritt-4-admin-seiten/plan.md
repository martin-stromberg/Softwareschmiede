# Umsetzungsplan: Admin-Seiten im „Precision Operations"-Design (Schritt 4, Issue #500)

## Ziel

Die vier Admin-Ansichten (Benutzer, Tokens, Einstellungen, Update-Installation) inkl. der beiden Bestätigungs-Zwischenseiten (Benutzer löschen, Token widerrufen) werden inhaltlich und visuell auf das Stitch-Design „Precision Operations" umgestellt — ohne neue Endpunkte, ohne JavaScript, ohne Literal-Farben, ohne `style=`-Attribute. Einzige fachliche Erweiterung: die Widerruf-Bestätigung erhält eine Pflicht-Checkbox, die serverseitig geprüft wird.

## Quellen

- Anforderung: `requirement.md`; Bestandsaufnahme: `inventory.md` + `inventory/`
- Stitch-Referenz: `docs/design/status-webseite-stitch/` (admin-benutzer, admin-benutzer-loeschen, admin-tokens, admin-tokens-leer, admin-token-widerrufen, admin-einstellungen, admin-update-installation)
- Gap-Entscheidungen: `docs/projects/task-issue-500-…-fuer/gap-analysis.md` (OF-1..OF-7)

## Umsetzung

### 1. `PageShell.cs` — CSS-Bausteine ergänzen (Token-basiert, in `Css`)

Neue Klassen (Stilvorlagen: `StatusPageComposer.Css` und Stitch-Referenzen):

- `.counts` + `.count-chip` (Kennzahlen-Zeile: Zahl + Label) für Benutzer- und Token-Seite
- `section.danger-card` + `.danger-band` + `.danger-inner` + `.danger-icon` — zentrierte Bestätigungskarte mit rotem Kopfband (Löschen/Widerrufen)
- `.consequence` — Konsequenz-Callout (err-Tokens)
- `section.status-card` + `.done-icon` — zentrierte Ergebniskarte (Update-Installation), ✓-Zeichen als Text
- `.warn-card` — Warnkarte für die verwaiste Update-Sperre (warn-Tokens)
- `.card-head` — Karten-Kopf mit rechtsbündigem Element (Sitzungs-Status-Pill)
- `.duo` + `ul.tips` — Zweispalten-Raster für den geführten Token-Leerzustand (Erklärkarte + Anlegen-Formular)
- `form label.check` — Checkbox-Zeile (Pflichtbestätigungen); `input[type="time"]` in die Eingabe-Selektoren aufnehmen
- `.page-sub` — Untertitel unter dem Seitentitel

**Dark-Theme-Fix:** In `DarkThemeVars` fehlen derzeit `--danger-strong`, `--danger-strong-hover`, `--danger-border`, `--warn-border`, `--warn-strong` und `--ok-border` — `form button.danger`, `a.action-link.danger`, `.token-once` und `.msg` wären im Dark-Mode ungestylt. Die fehlenden Variablen werden ergänzt (Voraussetzung für die Danger-Elemente dieses Schritts).

### 2. `AdminPagesComposer.cs` — Neuaufbau der sechs Render-Methoden

Unverändert bleiben: alle Routen/Feldnamen (`username`, `password`, `role`, `label`, `minutes`, `channel`, `mode`, `installTime`, `confirmDowntime`), das Antiforgery-Handling (`AppendHiddenToken`), `PageShell.E`-Encoding, PRG-Struktur und `UpdateStateText`-Mapping.

- **`RenderUserList`**: Kennzahlen-Zeile (Registriert/Aktiv/Gesperrt/Deaktiviert aus `UserAdminListItem`-Flags abgeleitet), Tabelle mit `.role-chip`, Status-Pillen und den bisherigen vier Aktionen je Zeile (Letzter-Admin-Schutz samt disabled-Buttons/Tooltips unverändert), Hinweiszeile bei vorhandenem `IsLastActiveAdmin`. Anlegen-Karte: Benutzername (pattern+Hint), Passwort (minlength), **Rolle als `.opt-card`-Radio-Karten statt Select** (Werte unverändert `Administration`/`Ueberwacher`, Default `Ueberwacher`), kein Passwort-Repeat.
- **`RenderTokenList`**: Kennzahlen (Registriert/Gültig/Widerrufen), `.token-once`-Klartext-Karte bei `?created=`, Tabelle (Bezeichnung/Erstellt/Status/Aktion). Leerzustand: geführte `.duo`-Ansicht — Erklärkarte (Zweck der Tokens, `/relay`-Endpunkt-Hinweis, Tipps-Liste) neben dem Anlegen-Formular (nur Bezeichnung).
- **`RenderUserDeleteConfirm(user, target: UserAdminListItem)`** — Signaturwechsel von `(user, id, name)` auf das Listenitem (Profilkarte braucht Rolle/Status): Danger-Card mit Band, Profil-`.kv-grid` (Benutzername, Stufe, Status), `.consequence`-Callout, Abbrechen (`a.btn.secondary`) + „Endgültig löschen" (danger), Alternative „stattdessen deaktivieren" als POST `…/deactivate` (nur wenn nicht deaktiviert und nicht letzter Admin).
- **`RenderTokenRevokeConfirm(user, token, message?, isError)`** — neue optionale Message-Parameter: Danger-Card, Metadaten-`.kv-grid` (Bezeichnung, Erstellt, Status), `.consequence` (HTTP 401 am Relay), **Pflicht-Checkbox `confirmRevoke`** (`.check`), Abbrechen + „Token unwiderruflich widerrufen" (danger).
- **`RenderSettings`**: Sitzungs-Karte mit `.card-head` + Status-Pill „Aktiv · n Min" (Bestand: `minutes`-Form). Update-Karte: `.kv-grid` (Versionen, Letzte Prüfung, Protokoll-Pfad), Zustands-Pill (Mapping Zustand→pill-Klasse), `.msg.err`-Box für `LastError`, `.warn-card` + Reset-Form bei `IsLockStale`, Kanal/Automatisierung-Selects, Aktionen (Check-Button, Install mit `label.check`-Downtime-Checkbox).
- **`RenderUpdateInstallStarted`**: `.status-card` mit `.done-icon`, „Update wird installiert"/„Der Server startet neu", Protokoll-Hinweis, `a.btn.secondary` zurück zu Einstellungen. Kein Redirect/meta refresh, kein Versions-Sprung, kein Fortschrittsbalken (OF-Entscheidungen).

### 3. `AdminEndpoints.cs` — zwei kleine fachliche Änderungen

- `GetUserDeleteConfirm`: lädt das Ziel über `userAdmin.ListUsersAsync` (Item per Id) statt `FindByIdAsync` — liefert `UserAdminListItem` inkl. `IsLastActiveAdmin` an die neue Composer-Signatur; Nicht-Gefunden-Pfad unverändert.
- `PostTokenRevoke`: liest `httpContext.Request.Form` — fehlt `confirmRevoke`, wird die Bestätigungsseite direkt mit Fehlermeldung gerendert (Muster wie `confirmDowntime` in `PostUpdateInstall`, kein Redirect). Token bereits weg → `?err=token-not-found` wie bisher.

### 4. Tests anpassen

- `AdminPagesComposerTests`: Assertions auf neues Markup migrieren (`.count-chip`, `.role-chip`, `.opt-card`, `.danger-card`, `.kv-grid`, `confirmRevoke`, `.warn-card`, `.status-card`, Pills); die bestehende fachliche Abdeckung bleibt erhalten.
- `AdminTokenTests`: Revoke-POST mit `confirmRevoke`-Feld; neuer Fall „ohne Checkbox → Fehlermeldung, Token bleibt gültig".
- `AdminUserTests`, `AdminSettingsTests`, `AdminUpdateSettingsTests`, `StatusServerUpdateFlowTests`: prüfen/angleichen, wo wörtliches Markup betroffen ist (z. B. „Bereit zur Installation" bleibt via `UpdateStateText` erhalten).

### 5. E2E-Verifikation

StatusServer lokal auf freiem Port mit Temp-DB starten, Seed-Daten (Admin + Zweitbenutzer, Tokens inkl. widerrufenem). Pro Ansicht HTML-Dump + PNG in Light und Dark unter `docs/projects/…/e2e-artifacts/` (7 Ansichten × 2 Themes), jedes PNG einzeln visuell prüfen.

## Offene Punkte / Entscheidungen

- Signaturwechsel `RenderUserDeleteConfirm` auf `UserAdminListItem` (interner Composer-Vertrag, kein Endpunkt) — begründet: Profilkarte benötigt Rolle/Status/`IsLastActiveAdmin`.
- Fehlende Dark-Theme-Variablen (`--danger-strong` etc.) werden ergänzt — technische Voraussetzung für die Danger-Elemente im Dark-Mode.
- Entwurfs-Elemente ohne Datenquelle/Endpunkt bleiben weg (OF-1..OF-7): keine Avatar-Initialen, kein „Zuletzt verwendet", kein Versions-Sprung, kein Fortschrittsbalken, keine Icon-Fonts (✓/! als Textzeichen), kein „Bearbeiten"/2FA/Export.

## Risiken

- Wörtliche Markup-Assertions in den Tests müssen sauber mitgezogen werden (größtes Fehlerrisiko).
- `RenderTokenRevokeConfirm` erhält neue Parameter — alle Aufrufer prüfen.
- Kein Mergen/Pushen, nur Commits auf dem Schritt-Branch; kein `Softwareschmiede.App.exe` beenden; `dotnet test` nur im Vordergrund mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`.
