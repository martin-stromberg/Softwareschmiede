# Abnahmeprüfung – Entwicklungsschritt 3

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- Keine Abweichungen gefunden.

## Hinweise

### Geprüfte Akzeptanzkriterien

1. **Formulare, Feldnamen, Actions und Antiforgery-Felder unverändert;
   gleiche Fehlertexte/Trigger:** Erfüllt. Diff-Vergleich des Composers
   (`server/Softwareschmiede.StatusServer/Pages/AuthPagesComposer.cs`)
   gegen die Basis: Registrierung behält `POST /register` mit
   `username` (inkl. `pattern="[a-zA-Z0-9._@+-]+"` und `title`-Hinweis),
   `password` (`minlength` aus `PasswordPolicy.MinLength`) und
   `confirmPassword`; Login behält `POST /login` mit `username`/`password`;
   Profil behält `POST /profile/theme` mit Feldname `theme` (Werte
   `auto`/`light`/`dark` — `<select>` wurde durch gleichnamige
   `input type="radio"` ersetzt) sowie `POST /profile/password` mit
   `currentPassword`/`newPassword`/`confirmPassword` unverändert. Alle
   Formulare tragen weiter `PageShell.AppendHiddenToken`
   (`__RequestVerificationToken`, in den Live-Dumps mit echtem Token
   nachweisbar). Die Fehlertexte und Trigger liegen in
   `Endpoints/AuthEndpoints.cs` — diese Datei ist im Diff **nicht
   enthalten**, Fehlerweitergabe läuft unverändert über
   `AppendMessage(sb, error, isError: true)` über dem Formular.

2. **Registrierungs-Redirect bei null Benutzerkonten und kein
   Registrierungs-Link auf Login:** Erfüllt. `GetRegister`/`PostRegister`
   (`AuthEndpoints.cs:46-47` bzw. `:62-63`) prüfen unverändert
   `userManager.Users.AnyAsync()` und leiten bei vorhandenen Konten auf
   `/` um — die Registrierung ist nur erreichbar, solange kein Konto
   existiert. Auf der Login-Seite gibt es keinen Registrierungs-Link
   (Code-Prüfung + Test `RenderLogin_CenteredCardWithSignet_NoRegisterLink`
   mit `NotContain("/register")`).

3. **Anonyme Seiten (`login`/`register`/`formular-abgelaufen`) mit
   `data-theme="auto"` und ohne Nav; Profil/Fehlerseiten mit
   `user.Theme`:** Erfüllt. `BeginPage` defaultet auf
   `ThemePreference.Auto` → `data-theme="auto"`; `AppendShellHeader`
   rendert bei `user == null` nur das Signet ohne `nav.shell-nav`,
   `shell-user` und Logout-Formular (`PageShell.cs:280-319`). Im Live-Dump
   bestätigt: `anonxlogin.html`, `anonxregister.html`,
   `anonxformexpired.html` jeweils `data-theme="auto"`, kein
   `shell-nav`-Element. Profil nutzt `user.Theme` (`AuthPagesComposer.cs:89`),
   Zugriff-verweigert `user?.Theme ?? Auto` (`:171-172`) — Dumps zeigen
   `light`/`dark` (angemeldet) bzw. `auto` (anonym).

4. **Profil: radio-basierte Optionskarten auto/light/dark ohne JS,
   `checked`-Markierung, `POST /profile/theme` unverändert, keine
   quellenlosen Felder:** Erfüllt. `AppendThemeOption`
   (`AuthPagesComposer.cs:205-212`) rendert `label.opt-card` mit
   `input type="radio" name="theme"` und `checked` am aktuellen Wert —
   Klick auf die gesamte Karte wählt das native Radio (kein JS;
   `:has(:checked)`-Hervorhebung nur progressive Enhancement,
   `PageShell.cs:255-268`). Da `ThemePreference` exakt drei Member hat,
   ist immer genau ein Radio vorselektiert — das Formular übermittelt
   wie zuvor das `<select>` stets einen Wert. Die Kontoinformation-Karte
   zeigt ausschließlich Felder mit Datenquelle (Benutzername,
   Rollen-Badge); Test `RenderProfile_HasAccountThemeAndPasswordCards`
   sichert `NotContain("Erstellt")`/`NotContain("Letzte Anmeldung")`/
   `NotContain("2FA")` ab. Kein Stärke-Meter vorhanden.

5. **Zugriff-verweigert: Diagnose-Karte nur bei `user != null`; anonyme
   Variante ohne Benutzerfelder; Link „Zur Status-Übersicht":** Erfüllt.
   Der `diag`-Block (Sicherheitsdiagnose mit angemeldetem Benutzer,
   aktueller Berechtigung als Rollen-Chip, erforderlicher Rolle
   „Administration" als Pill, Referenz `SEC-POL-RBAC-04`) steht unter
   `if (user is not null)` (`AuthPagesComposer.cs:182-196`). Der anonyme
   Dump `anonxaccessdenied.html` enthält keine Benutzerfelder und keine
   Navigation; `GetAccessDenied` (`AuthEndpoints.cs:257-270`) übergibt den
   Kontext nur bei authentifiziertem Benutzer. Der Link
   „Zur Status-Übersicht" (`href="/"`) ist in beiden Varianten vorhanden.

6. **Tests angepasst + neue substanzielle Assertions; eigenständig
   verifiziert:** Erfüllt. `AuthPagesComposerTests` enthält sieben neue
   Testmethoden (`RenderLogin_CenteredCardWithSignet_NoRegisterLink`,
   `RenderRegister_SetupCardWithHintBlock`,
   `RenderProfile_ShowsThemeOptionCardsWithCurrentValue`,
   `RenderProfile_ThemeOptionCards_HaveLabelsAndDescriptions`,
   `RenderProfile_HasAccountThemeAndPasswordCards`,
   `RenderAccessDenied_WithUser_ShowsDiagnosticsCard`,
   `RenderAccessDenied_Anonymous_OmitsDiagnostics`); bestehende Tests
   wurden auf das neue Markup umgestellt, nicht ausgedünnt (z. B.
   `RenderProfile_Watcher_ShowsDisplayName` prüft jetzt den Rollen-Chip
   direkt). `ProfileTests.cs:80` prüft `value="dark" checked>` statt
   `<option … selected>`. Eigenständig verifiziert:
   `dotnet build server/Softwareschmiede.StatusServer.Tests` sauber
   (0 Warnungen/0 Fehler) und `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1
   dotnet test server/Softwareschmiede.StatusServer.Tests` →
   **181/181 grün** (synchron ausgeführt).

7. **E2E-Nachweise je Light+Dark:** Erfüllt. Unter
   `docs/projects/…/e2e-artifacts/` liegen für alle fünf Seiten HTML-Dump
   plus Light- und Dark-PNG: Login (`anonxlogin.html`,
   `lightxlogin.png`, `darkxlogin.png`), Registrierung
   (`anonxregister.html`, `lightxregister.png`, `darkxregister.png`),
   Profil (`lightxprofile.html/.png`, `darkxprofile.html/.png`),
   Zugriff verweigert (`lightxaccessdenied.html/.png`,
   `darkxaccessdenied.html/.png`, zusätzlich anonyme Variante
   `anonxaccessdenied.html` + `lightxaccessdenied-anon.png` /
   `darkxaccessdenied-anon.png`) und Formular abgelaufen
   (`anonxformexpired.html`, `lightxformexpired.png`,
   `darkxformexpired.png`). Für die anonymen Seiten ist ein gemeinsamer
   HTML-Dump korrekt, da `data-theme="auto"` ist — die Schema-Varianten
   zeigen die Screenshots. HTML-Dumps geprüft (Optionskarten mit
   `checked`, Diagnose-Block mit Benutzerdaten nur angemeldet);
   vier PNGs visuell bestätigt (`darkxprofile.png`, `lightxaccessdenied.png`,
   `darkxlogin.png`, `lightxregister.png`): zentrierte Karten, Signet/
   Brand-Block, radio-Optionskarten mit markierter Auswahl, 403-Karte mit
   Sicherheitsdiagnose — beide Paletten korrekt.

### Zusatzprüfungen

- **Hilfe-Doku konsistent nachgezogen:** `docs/help/status-webseite/`
  (ablauf/beschreibung/einrichtung/fehlerbehebung) beschreibt nun die
  Optionskarten („Automatisch"/„Hell"/„Dunkel") und den Button
  „Schema speichern" passend zum neuen Markup.
- **Diff-Umfang:** Nur `AuthPagesComposer.cs`, `PageShell.cs` (neue
  CSS-Blöcke + extrahierte Helfer `AppendSignetMark`/`AppendRoleChip`),
  die beiden Testdateien, Hilfe-Doku und E2E-Artefakte — keine
  Endpoint-/Sicherheitslogik berührt.
- **`dotnet format --verify-no-changes`:** Eigenständig auf beiden
  geänderten Projekten ausgeführt — ohne Beanstandung (die
  Lösungs-weite Prüfung inkl. WPF-App wurde wegen des bekannten
  `Softwareschmiede.App.exe`-Lock-Risikos nicht erneut angestoßen; die
  betroffenen Projekte sind format-sauber).
- **Test-Plausibilität:** Suite vom Prüer eigenständig synchron
  ausgeführt (s. o.), kein Background-Lauf.

### Beobachtungen (keine Abweichungen)

- Auf „Zugriff verweigert" steht über der Fehler-Karte zusätzlich der
  Seitenkopf (Breadcrumb „Sicherheit" + `h1` „Zugriff verweigert"), die
  Karte selbst trägt `h1` „403 — Zugriff verweigert" — doppelte
  Überschrift, rein kosmetisch und in beiden Varianten konsistent.
- Die anonymen Seiten behalten die schmale Shell-Kopfzeile nur mit
  Signet-Link (Schritt-1-Design für anonyme Seiten); das geforderte
  „ohne Nav" ist erfüllt — Navigation, Benutzer-Block und
  Abmelden-Formular fehlen. Das Produkt-Signet erscheint zusätzlich
  groß im Brand-Block über der Karte.
- Der Submit-Button der Farbschema-Karte heißt nun „Schema speichern"
  (vorher „Anzeige speichern") — Beschriftungsanpassung im
  Design-Rahmen, kein Feld-/Vertragsbruch; Hilfe-Doku ist synchron.
- `RenderFormExpired` rendert bewusst keinen `page-head` mehr, nur die
  zentrierte Erklärungskarte — entspricht der Planvorgabe
  „Erklärungskarte mit Aktions-Links".
