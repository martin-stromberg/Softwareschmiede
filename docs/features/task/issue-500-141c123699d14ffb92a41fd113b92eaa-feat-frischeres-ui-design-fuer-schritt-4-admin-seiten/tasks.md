# Tasks: Admin-Seiten im „Precision Operations"-Design (Schritt 4, Issue #500)

## PageShell.css (Bausteine + Dark-Fix)

- [ ] `DarkThemeVars`: fehlende Variablen ergänzen (`--danger-strong`, `--danger-strong-hover`, `--danger-border`, `--warn-border`, `--warn-strong`, `--ok-border`)
- [ ] `input[type="time"]` in die Eingabe-Selektoren aufnehmen
- [ ] Neue Blöcke in `Css`: `.counts`/`.count-chip`, `.page-sub`, `.card-head`, `section.danger-card`+`.danger-band`+`.danger-inner`+`.danger-icon`, `.consequence`, `section.status-card`+`.done-icon`, `.warn-card`, `.duo`+`ul.tips`, `form label.check`

## AdminPagesComposer (Neuaufbau)

- [ ] `RenderUserList`: Kennzahlen, `.role-chip`, Letzter-Admin-Note, Anlegen-Karte mit Rollen-`.opt-card`s (statt Select)
- [ ] `RenderTokenList`: Kennzahlen, `.token-once`-Karte, Tabelle; Leerzustand als `.duo` (Erklärkarte + Anlegen-Formular)
- [ ] `RenderUserDeleteConfirm(user, UserAdminListItem)`: Danger-Card, Profil-kv-grid, Consequence, Abbrechen+Löschen, Alternative „deaktivieren"
- [ ] `RenderTokenRevokeConfirm(user, token, message?, isError)`: Danger-Card, Meta-kv-grid, Consequence (401), Pflicht-Checkbox `confirmRevoke`
- [ ] `RenderSettings`: Sitzungs-Karte mit `.card-head`-Pill, Update-Karte mit kv-grid + Zustands-Pill + Error-Box + `.warn-card` (Stale-Lock) + Kanal/Modus + Aktionen mit `label.check`-Downtime
- [ ] `RenderUpdateInstallStarted`: `.status-card` mit `.done-icon`, Protokoll-Hinweis, Zurück-Link

## AdminEndpoints

- [ ] `GetUserDeleteConfirm`: Ziel über `userAdmin.ListUsersAsync` laden → `UserAdminListItem` an Composer
- [ ] `PostTokenRevoke`: `confirmRevoke`-Checkbox serverseitig prüfen (Fehlschlag → Bestätigungsseite mit Fehlermeldung rendern, Muster `confirmDowntime`)

## Tests

- [ ] `AdminPagesComposerTests`: Markup-Assertions auf neues Layout migrieren
- [ ] `AdminTokenTests`: Revoke-POST mit `confirmRevoke`; neuer Fall ohne Checkbox
- [ ] Übrige Admin-/Update-Tests auf wörtliches Markup prüfen

## Verifikation

- [ ] `dotnet build` sauber; `dotnet test server/Softwareschmiede.StatusServer.Tests` (Vordergrund, `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`)
- [ ] E2E: 7 Ansichten × Light/Dark — HTML-Dumps + PNGs in `e2e-artifacts/`, jedes PNG sichtgeprüft
- [ ] `docs/help` aktualisieren, README prüfen
