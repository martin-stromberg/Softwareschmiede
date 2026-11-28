# Abnahmeprüfung – Entwicklungsschritt 4

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- Keine Abweichungen gefunden.

## Hinweise

### Geprüfte Akzeptanzkriterien

1. **Endpunkte, Feldnamen, Actions und Antiforgery-Felder unverändert —
   einzige Änderung: serverseitige Checkbox-Prüfung bei
   `POST /admin/tokens/{id}/revoke`; keine neuen Routen:** Erfüllt.
   Routenvergleich Basis vs. HEAD in `server/Softwareschmiede.StatusServer/Endpoints/AdminEndpoints.cs:32-58`:
   Die `MapGet`/`MapPost`-Liste ist zeilenidentisch — 15 Mappings, keine
   neue Route, keine entfernte Route, `RequireAuthorization(AdminOnlyPolicy)`
   und `RequireAntiforgery()` an denselben Stellen. Einzige fachliche
   Handler-Änderung: `PostTokenRevoke` (`AdminEndpoints.cs:240-263`) liest
   jetzt das Formular und prüft `form["confirmRevoke"].Count == 0` →
   erneutes Rendern der Bestätigungsseite mit Fehlermeldung, kein
   Redirect (gleiches Muster wie `confirmDowntime` in
   `PostUpdateInstall`, `:394`). Daneben lädt `GetUserDeleteConfirm`
   (`:136-159`) das Ziel jetzt als `UserAdminListItem` über
   `userAdmin.ListUsersAsync` statt `userManager.FindByIdAsync` —
   nötig für die Profilkarte (Rolle, Status, `IsLastActiveAdmin`); Route,
   Methode und Verhalten („nicht gefunden" → Fehlerhinweis auf der Liste)
   sind unverändert. Alle Formular-Feldnamen in den Dumps stimmen mit den
   gelesenen Handlern überein: `username`/`password`/`role`,
   `label`, `minutes`, `channel`/`mode`/`installTime`, `confirmDowntime`,
   `confirmRevoke`; jedes Formular trägt `__RequestVerificationToken`
   (in den Dumps mit echtem Token-Wert sichtbar).

2. **Kennzahlen aus geladenen Listendaten (keine neue Quelle):**
   Erfüllt. `AdminPagesComposer.cs:35-43` (registriert/aktiv/gesperrt/
   deaktiviert) und `:106-111` (registriert/gültig/widerrufen) zählen
   direkt über den übergebenen `users`-/`tokens`-Parameter — der Diff
   zeigt keine neue Service-Abhängigkeit oder zusätzliche Abfrage.
   Live-Dump plausibilisiert: `lightxadmin-users.html` zeigt
   4/2/1/1 passend zu den vier Seed-Konten (archiv deaktiviert, ops-temp
   gesperrt, seedadmin+watcher aktiv); `lightxadmin-tokens.html`
   2/1/1 passend zu gültig+widerrufen.

3. **Letzter-Admin-Schutz komplett; Bestätigungen als GET-Zwischenseiten
   mit POST + Abbrechen:** Erfüllt. Der Schutz (bereits in der Basis
   vorhanden) steht vollständig im neuen Markup: `pill pause „letzter
   Admin"` (`AdminPagesComposer.cs:537-538`), `disabled` + `title`-Tooltips
   auf Herabstufen/Deaktivieren/Löschen (`:566-576`, `:600-607`,
   `:625-629`) sowie Hinweiszeile unter der Tabelle (`:51-55`) — im Dump
   `lightxadmin-users.html` an `seedadmin` alle drei Tooltips sichtbar.
   Löschen und Widerrufen laufen weiterhin über die GET-Links
   `/admin/users/{id}/delete` bzw. `/admin/tokens/{id}/revoke` zu
   Zwischenseiten mit POST-Formular und `Abbrechen`-Link (Dumps
   `…admin-user-delete`, `…admin-token-revoke`).

4. **Einmal-Klartext Single-Use via `?created=`; keine
   „Zuletzt-verwendet"-Spalte; Anlegen nur Bezeichnung; Benutzer-Anlegen
   ohne Passwort-Wiederholung:** Erfüllt. `GetTokens`
   (`AdminEndpoints.cs:194-204`) holt den Klartext unverändert einmalig
   per `plaintextStore.Take(key)`; der Dump `lightxadmin-tokens.html`
   enthält die `token-once`-Karte mit tatsächlichem Klartext
   (`SNl3-jc748iB-…`, im `<code>`-Block) — nicht nur eine
   Platzhalter-Anzeige. Die Token-Tabelle hat die Spalten
   Bezeichnung/Erstellt (UTC)/Status/Aktionen — `grep` über Quelle und
   Dumps findet kein „Zuletzt verwendet" und kein `LastUsed`. Das
   Token-Formular enthält nur `label` (`required maxlength`),
   `confirmPassword` existiert nur in `AuthPagesComposer`/
   `AuthEndpoints` (Registrierung/Profil) — nicht im Admin-Anlegen.

5. **Update-Bereich: alle Ist-Felder, Downtime-Pflicht, verwaiste Sperre
   + Reset, Install-Seite ohne Redirect/Versions-Sprung:** Erfüllt.
   Feld-für-Feld-Abgleich Basis→Neu: Installierte Version, Zustand
   (jetzt Status-Pill im `card-head` via `UpdateStateText`/
   `UpdateStatePillClass`, `AdminPagesComposer.cs:385-387`), Verfügbare
   Version, Letzte Prüfung, Installationssperre (keine/aktiv/verwaist,
   `:394-405`), Update-Protokoll (`:408-413`), Letzter Fehler als
   `msg err`-Box (`:417-421`), Kanal/Automatisierung/Uhrzeit
   unverändert (`:436-459`), beide Aktionen mit Ist-Actions
   (`:464-471`). `confirmDowntime` behält Text und Pflicht-Verhalten
   der Basis bei (serverseitige Prüfung; kein client-`required` —
   identisch zur Basis, die Vorgabe forderte client-`required` nur für
   die neue `confirmRevoke`-Checkbox). Verwaiste Sperre → `warn-card`
   mit Reset-Formular (`:423-431`). `RenderUpdateInstallStarted`
   (`:358-377`) ist statisch: `grep http-equiv="refresh"` auf
   `lightxadmin-update-install.html` → 0 Treffer, kein Redirect im
   Handler (`AdminEndpoints.cs:414-421`), keine Versions-Sprunganzeige,
   nur Protokoll-Hinweis + Rücksprung.

6. **Keine Entwurfs-Aktionen ohne Endpunkt (Bearbeiten, Batch-Export,
   2FA, Sperr-Banner):** Erfüllt. `grep`-Lauf über
   `server/Softwareschmiede.StatusServer/` und alle 14 Admin-Dumps
   nach „Bearbeiten|Export|2FA|Zwei-Faktor|Sperr-Banner|href=\"#\"|
   action=\"#\"" → keine Treffer. Formular-Audit der Dumps: alle
   `action=`-Ziele sind reale Routes aus `MapAdminEndpoints`
   (`…/role`, `…/activate`, `…/deactivate`, `…/unlock`, `…/delete`,
   `…/revoke`, `…/session-duration`, `…/update`, `…/update/check`,
   `…/update/install`) — das einzige `href=""` ist der vorhandene
   „Seite neu laden"-Footer-Link, `href="/"` das Signet.

7. **Tests: neue substanzielle Assertions inkl. Checkbox client+server;
   eigenständig verifiziert:** Erfüllt. `AdminPagesComposerTests` wurde
   umgebaut und erweitert — u. a. Kennzahlen-Chips, `role-chip`-Badges,
   `opt-card`-Radios, geführter Leer-Zustand (`duo`/`tips`/`HTTP 401`),
   `warn-card` + `msg err`, `status-card`, Danger-Card inkl.
   Deaktivieren-Alternative für Normalfall/letzter Admin/deaktiviertes
   Konto (drei neue `RenderUserDeleteConfirm_*`-Methoden) und
   `RenderTokenRevokeConfirm` mit
   `name="confirmRevoke" value="true" required` (clientseitig) sowie
   `RenderTokenRevokeConfirm_ErrorMessage_UsesErrorBox`.
   `AdminTokenTests` deckt die Serverseite ab: POST ohne Checkbox →
   direktes Re-Render mit `msg err` + „markieren Sie dazu" und das
   Token bleibt gültig (`IsRelayTokenValidAsync == true`); POST mit
   Checkbox → Redirect + `RevokedUtc` gesetzt. **Eigene Verifikation:**
   `dotnet build server/Softwareschmiede.StatusServer.Tests` → 0 Fehler;
   `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test
   server/Softwareschmiede.StatusServer.Tests` synchron →
   **184/184 bestanden, 0 übersprungen** — die behauptete Zahl stimmt.

8. **E2E: 7 Admin-Ansichten je Light+Dark als `.html` + `.png`:** Erfüllt.
   Unter `docs/projects/…/e2e-artifacts/` liegen für
   `admin-users`, `admin-user-delete`, `admin-tokens`,
   `admin-tokens-leer`, `admin-token-revoke`, `admin-settings`,
   `admin-update-install` je `lightx*`/`darkx*`-HTML + PNG (28 Dateien,
   Light- und Dark-PNGs mit unterschiedlichen Dateigrößen — keine
   Duplikate). Widerruf-Dump eigenständig gelesen:
   `name="confirmRevoke" value="true" required` + „Unwiderrufliche
   Auswirkung" mit `/relay` + `HTTP 401`. Klartext-Dump zeigt echten
   Klartext (s. Kriterium 4). Vier PNGs visuell geprüft:
   `lightxadmin-users` (Kennzahlen-Chips, Rollen-Badges, Status-Pillen,
   deaktivierte Buttons beim letzten Admin, Optionskarten mit
   vorselektiertem „Überwacher"), `darkxadmin-token-revoke`
   (Danger-Card mit Konsequenz-Kasten, Checkbox, Abbrechen +
   „Token unwiderruflich widerrufen"), `lightxadmin-user-delete`
   (Profilkarte, „Stattdessen deaktivieren"-Strip),
   `darkxadmin-settings` („Aktiv · 480 Min"-Pill, Updates-Karte mit
   Status-Badge „Bereit", Downtime-Checkbox) — beide Paletten
   konsistent gerendert. Alle 14 Dumps: `style=` → 0, `<script` → 0
   (JS-frei, Token-CSS).

### Zusatzprüfungen

- **`dotnet format --verify-no-changes`:** Eigenständig auf
  `Softwareschmiede.StatusServer.csproj` und
  `Softwareschmiede.StatusServer.Tests.csproj` ausgeführt — Exit 0,
  ohne Beanstandung.
- **Diff-Umfang plausibilisiert:** Neben den drei Server-Dateien nur die
  beiden Testdateien, Hilfe-Doku (`ablauf-anwender`, `ablauf-technisch`,
  `api`, `beschreibung`), `server/README.md` und die E2E-Artefakte.
  Die Doku-Änderungen wurden stichprobenartig gegengeprüft
  (Pflicht-Checkbox `confirmRevoke` dokumentiert, Seitentitel
  „Update wird installiert" korrigiert).
- **`PageShell.cs`-Diff** ist rein additiv: neue Token
  (`--danger-strong*`, `--warn-border`, `--ok-border` u. a. im
  Dark-Schema) plus neue Klassen (`page-sub`, `counts`/`count-chip`,
  `card-head`, `label.check`, `danger-card`, `warn-card`,
  `status-card`/`done-icon`, `duo`, `tips`) und der
  `role-chip`-Umbruch-Fix (`display: inline-block;
  overflow-wrap: normal`).

### Beobachtungen (keine Abweichungen)

- `PostTokenRevoke` re-rendert bei fehlender Checkbox direkt mit
  HTTP 200 + Fehlermeldung statt per Redirect — bewusstes Muster
  analog `confirmDowntime`, damit die Meldung im Aktionskontext steht.
- `lightxadmin-tokens.html` zeigt die `token-once`-Karte mit
  tatsächlichem Klartext (Single-Use per `Take`) — ein erneuter GET
  desselben `?created=`-Links würde den „bereits angezeigt"-Hinweis
  liefern.
- Beim letzten aktiven Admin ist auch „Sperrung zurücksetzen"
  `disabled` — korrekt, da das Konto nicht gesperrt ist (Button
  hängt an `IsLockedOut`, nicht am Admin-Schutz).
