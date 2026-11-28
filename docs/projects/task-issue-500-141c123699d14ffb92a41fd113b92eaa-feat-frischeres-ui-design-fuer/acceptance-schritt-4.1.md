# Abnahmeprüfung – Entwicklungsschritt 4

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- Keine Abweichungen gefunden.

## Hinweise

### Geprüfte Akzeptanzkriterien

1. **Alle sieben Admin-Ansichten im „Precision Operations"-Design,
   server-gerendert, JS-frei, Token-CSS, keine Literal-Farben, keine
   `style=`-Attribute:** Erfüllt. `AdminPagesComposer` wurde komplett
   umgebaut (`RenderUserList`, `RenderUserDeleteConfirm`, `RenderTokenList`,
   `RenderTokenRevokeConfirm`, `RenderSettings`, `RenderUpdateInstallStarted`).
   In allen 14 Live-Dumps geprüft: `grep -c 'style='` → 0, `grep -c '<script'`
   → 0; alle Hex-Farbwerte liegen ausschließlich in den `:root`-/
   `@media (prefers-color-scheme: dark)`-Tokenblöcken (programmatisch
   verifiziert — keine Komponenten-Regel trägt eine Literal-Farbe). Neue
   CSS-Bausteine (`page-sub`, `counts`/`count-chip`, `card-head`,
   `form label.check`, `danger-card`, `warn-card`, `status-card`/`done-icon`,
   `duo`, `ul.tips`) referenzieren ausschließlich `var(--…)`-Token; die im
   Dark-Schema bisher fehlenden Variablen `--danger-strong(-hover)`,
   `--danger-border`, `--warn-border`, `--warn-strong`, `--ok-border` wurden
   ergänzt, damit Danger-/Warn-Elemente auch dunkel korrekt rendern.

2. **Benutzerverwaltung: Kennzahlen, Tabelle mit Rollen-Chips und
   Status-Pillen, alle Ist-Aktionen, Letzter-Admin-Schutz, Anlegen-Formular
   mit Optionskarten:** Erfüllt. Live-Dump `lightxadmin-users.html` zeigt
   die Kennzahlen-Zeile (4 registriert / 2 aktiv / 1 gesperrt /
   1 deaktiviert — aus der geladenen `users`-Liste abgeleitet, keine neue
   Datenquelle), `role-chip`-Badges, Status-Pillen (`aktiv`,
   `gesperrt bis … UTC`, `deaktiviert`, `letzter Admin`), die vier
   Ist-Aktionen (`…/role`, `…/deactivate`/`…/activate`, `…/unlock`,
   `…/delete`) sowie die Hinweiszeile zum letzten Administrator. Beim
   letzten Admin sind die drei Schutz-Aktionen mit den bestehenden
   `title`-Tooltip-Texten deaktiviert gerendert. Das Anlegen-Formular trägt
   `username` (`pattern`/`title`), `password` (`minlength`) und die Rolle
   als `opt-card`-Radios `name="role"` (`Ueberwacher`/`Administration`,
   `Überwacher` vorselektiert) — keine Passwort-Wiederholung, keine
   quellenlosen Felder (OF-1/OF-3/OF-6).

3. **Lösch-Bestätigung: Profilkarte des Ziel-Benutzers, Konsequenz,
   POST + Abbrechen, „Stattdessen deaktivieren" als POST-Formular:**
   Erfüllt. `RenderUserDeleteConfirm` erhält jetzt das
   `UserAdminListItem` (Signatur geändert; `GetUserDeleteConfirm` lädt es
   über `ListUsersAsync`, nicht gefunden → Fehlerhinweis auf der Liste).
   Die Danger-Card zeigt Benutzername, Berechtigungsstufe als Rollen-Chip
   und Kontostatus, den Hinweis „Unwiderrufliche Auswirkung" sowie
   **Endgültig löschen** + **Abbrechen**. Die Alternative
   **Stattdessen deaktivieren** ist ein `method="post"`-Formular auf
   `/admin/users/{id}/deactivate` mit Antiforgery-Feld (kein nackter Link)
   und entfällt beim letzten aktiven Admin bzw. bei bereits deaktivierten
   Konten (Tests `RenderUserDeleteConfirm_LastAdmin_HidesDeactivateAlternative`,
   `…_Deactivated_HidesDeactivateAlternative`).

4. **Token-Verwaltung: Kennzahlen, Einmal-Klartext-Karte, Tabelle,
   geführter Leer-Zustand, Anlegen nur `label`:** Erfüllt. Kennzahlen
   (registriert / gültig / widerrufen) aus der Token-Liste abgeleitet;
   `?created=` bleibt Single-Use — die Klartext-Karte (`token-once`) steht
   im Live-Dump `lightxadmin-tokens.html` (aus dem Redirect-Body des
   POST-Requests), ein zweiter GET zeigt den „bereits angezeigt"-Hinweis.
   Tabelle mit Bezeichnung, Erstellt (UTC), Status-Pillen und Widerruf-Link
   auf die GET-Bestätigungsseite — ohne „Zuletzt verwendet". Leer-Zustand
   als `.duo`-Geflecht: Erklärungskarte („Noch keine Tokens vorhanden",
   `ul.tips` mit `/relay`-/HTTP-401-Hinweisen) neben dem Anlegen-Formular
   (nur Feld `label` + Hinweis „einmalig im Klartext") — Test
   `RenderTokenList_Empty_ShowsGuidedEmptyState`.

5. **Widerruf-Bestätigung: Metadaten, HTTP-401-Konsequenz, Pflicht-Checkbox
   client- UND serverseitig:** Erfüllt. Die Danger-Card zeigt Bezeichnung,
   Erstellt (UTC) und Status-Pill; der Konsequenz-Kasten benennt die
   HTTP-401-Folge am `/relay`-Endpunkt. Die Checkbox
   `name="confirmRevoke" value="true" required` ist clientseitig Pflicht
   und wird in `PostTokenRevoke` (`AdminEndpoints.cs`) serverseitig geprüft:
   `form["confirmRevoke"].Count == 0` → erneutes Rendern der
   Bestätigungsseite mit Fehlermeldung (kein Redirect, Muster wie
   `confirmDowntime`). Integrationstest in `AdminTokenTests`: POST ohne
   Checkbox → `msg err`-Box + „markieren Sie dazu", Token bleibt gültig;
   mit Checkbox → Redirect + Token widerrufen.

6. **Einstellungen: Sitzungs-Pill, vollständiger Update-Bereich,
   Warnkarte Installations-Sperre, Downtime-Pflicht-Checkbox:** Erfüllt.
   `lightxadmin-settings.html` zeigt die Sitzungs-Karte mit Pill
   „Aktiv · 480 Min", die Updates-Karte mit Status-Badge, Metadaten-Zeile
   (installierte/verfügbare Version, letzte Prüfung, Installationssperre),
   den Bereich „Kanal und Automatisierung" mit allen Ist-Feldern, die
   Aktionen „Jetzt nach Update suchen" und „Update jetzt installieren"
   mit unveränderter `confirmDowntime`-Checkbox. Verwaiste Sperre →
   `warn-card` mit Reset-Formular (Test
   `RenderSettings_StaleLockAndError_ShowsWarnCardResetFormAndErrorBox`).

7. **Ergebnisseite „Update wird installiert": statische Statuskarte, kein
   Redirect/Meta-Refresh, Protokoll-Hinweis:** Erfüllt.
   `RenderUpdateInstallStarted` rendert `status-card` mit `done-icon`,
   Text „Der Server startet neu" und Verweis auf
   `data/updates/update.log` plus Rücksprung-Link; `grep http-equiv="refresh"`
   → 0 Treffer im Dump. Keine Versions-Sprunganzeige (keine Datenquelle).

8. **Tests angepasst + neue substanzielle Assertions; eigenständig
   verifiziert:** Erfüllt. `AdminPagesComposerTests` wurde auf das neue
   Markup umgestellt und um vier Testmethoden erweitert
   (`RenderTokenList_Empty_ShowsGuidedEmptyState`,
   `RenderSettings_StaleLockAndError_ShowsWarnCardResetFormAndErrorBox`,
   `RenderUserDeleteConfirm_LastAdmin_HidesDeactivateAlternative`,
   `RenderUserDeleteConfirm_Deactivated_HidesDeactivateAlternative`,
   `RenderTokenRevokeConfirm_ErrorMessage_UsesErrorBox`); die
   Revoke-Checkbox-Assertion prüft jetzt
   `name="confirmRevoke" value="true" required`. `AdminTokenTests` deckt
   den POST-Flow ohne/mit `confirmRevoke` ab. Eigenständig verifiziert:
   `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test
   server/Softwareschmiede.StatusServer.Tests` synchron →
   **184/184 grün** (nach dem `role-chip`-Fix erneut gelaufen).

9. **E2E-Nachweise je Light+Dark:** Erfüllt. Unter
   `docs/projects/…/e2e-artifacts/` liegen für alle sieben Ansichten
   HTML-Dump plus Light- und Dark-PNG: Benutzerverwaltung
   (`lightxadmin-users`, `darkxadmin-users`), Lösch-Bestätigung
   (`…admin-user-delete`), Token-Liste mit Klartext-Karte (`…admin-tokens`),
   Leer-Zustand (`…admin-tokens-leer`), Widerruf-Bestätigung
   (`…admin-token-revoke`), Einstellungen (`…admin-settings`),
   Update-Ergebnisseite (`…admin-update-install`). Dumps gegen einen
   echten, lokal gestarteten StatusServer mit Seed-Daten (4 Benutzer in
   allen Status-Varianten, 2 Tokens gültig/widerrufen) erzeugt;
   die Update-Installations-Seite wurde direkt über den Composer gerendert
   (kein erreichbarer Endpunkt ohne echten Installationslauf). Alle 14
   PNGs einzeln visuell geprüft: Kennzahlen, Chips, Danger-/Warn-Karten,
   Optionskarten, Status-Karte — beide Paletten korrekt.

### Zusatzprüfungen

- **Diff-Umfang:** `AdminPagesComposer.cs` (Umbau), `PageShell.cs` (neue
  CSS-Blöcke + fehlende Dark-Variablen), `AdminEndpoints.cs`
  (Ziel-Benutzer-Lookup für die Profilkarte, `confirmRevoke`-Pflichtprüfung,
  gemeinsamer `RenderTokenRevokeConfirmAsync`-Helfer), die beiden
  Testdateien, Hilfe-Doku (`ablauf-anwender/ablauf-technisch/api/beschreibung`),
  `server/README.md` (Widerruf-Pflichtbestätigung) und E2E-Artefakte —
  keine weiteren Endpoint-/Sicherheitsänderungen.
- **`dotnet format --verify-no-changes`:** Eigenständig auf
  `Softwareschmiede.StatusServer` und `Softwareschmiede.StatusServer.Tests`
  ausgeführt — ohne Beanstandung.
- **Test-Plausibilität:** Suite vom Prüfer eigenständig synchron
  ausgeführt (s. o.), kein Background-Lauf.

### Beobachtungen (keine Abweichungen)

- Bei der Sichtprüfung fiel auf, dass der `ADMINISTRATION`-Rollen-Chip in
  der schmalen Stufe-Spalte mitten im Wort umbrach (`td` setzt
  `overflow-wrap: anywhere`, das in den Chip hineinwirkt). Behoben über
  `display: inline-block` + `overflow-wrap: normal` am `.role-chip` —
  bewusst **ohne** `white-space: nowrap`, da der Test
  `Render_Css_AllowsWrappingForMobile` nowrap aus Mobil-Usability-Gründen
  nur für zwei ausdrücklich freigegebene Regeln erlaubt; der erste
  nowrap-Ansatz wurde nach dem Testfehlschlag verworfen.
- `lightxadmin-tokens.html` stammt aus dem Response-Body des
  auto-gefolgten Redirects nach dem Anlegen-POST — ein erneuter GET
  würde den Single-Use-Klartext bereits konsumiert finden („bereits
  angezeigt"-Hinweis). Der Dump zeigt damit exakt das, was ein Admin
  unmittelbar nach dem Anlegen sieht.
- Der POST-Handler `PostTokenRevoke` re-rendert bei fehlender Checkbox die
  Seite direkt (Status 200, Fehlermeldung im Kontext) statt zu
  redirecten — gleiches Muster wie `confirmDowntime` bei
  `PostUpdateInstall`, damit die Fehlermeldung bei der Aktion steht.
