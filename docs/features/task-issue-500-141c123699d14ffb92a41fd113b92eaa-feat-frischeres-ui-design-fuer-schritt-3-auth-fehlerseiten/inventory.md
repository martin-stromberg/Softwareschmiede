# Bestandsaufnahme — Schritt 3: Auth- und Fehlerseiten

## Produktionscode

### `server/Softwareschmiede.StatusServer/Pages/AuthPagesComposer.cs` (145 Z.)
Statischer Composer, fünf Render-Methoden, alle auf dem Schritt-1-Gerüst:

| Methode | Aufrufer | Ist-Aufbau |
|---------|----------|------------|
| `RenderRegister(field, token, error?)` | `AuthEndpoints.GetRegister`/`PostRegister` (nur bei 0 Konten) | `BeginPage` (auto, anonym) + `AppendPageHead` + `<section>`: Intro-muted, `AppendMessage(error)`, Form `POST /register` (username mit `UserNamePolicy.AllowedCharactersPattern`+FieldHint, password `minlength=8`, confirmPassword), Button „Administratorkonto anlegen" |
| `RenderLogin(field, token, error?)` | `AuthEndpoints.GetLogin`/`PostLogin` | analog: Form `POST /login` (username, password), Button „Anmelden" |
| `RenderProfile(user, message?, isError)` | `GetProfile`, `PostProfilePassword`, `PostProfileTheme` | `BeginPage(user.Theme, user)` + PageHead „Profil"/crumb „Konto"; eine `<section>`: „Angemeldet als **name** · Stufe X", `AppendMessage`, Theme-`<select name="theme">` mit `<option>` auto/light/dark + `selected`, Form `POST /profile/theme`, Passwort-Form `POST /profile/password` (currentPassword/newPassword/confirmPassword) |
| `RenderFormExpired()` | `EndpointSecurityExtensions.RequireAntiforgery`-Filter (HTTP 400) | `BeginPage` (auto, anonym), zwei muted-Absätze, Link „Zur Status-Übersicht" → `BasePath + "/"` |
| `RenderAccessDenied(user?)` | `AuthEndpoints.GetAccessDenied` (`AllowAnonymous`, Context nur bei Auth) | `BeginPage(user?.Theme ?? Auto, user)`, muted-Text „Deine Berechtigungsstufe reicht …", Link „Zur Status-Übersicht" |

### `server/Softwareschmiede.StatusServer/Pages/PageShell.cs` (316 Z.)
- `ThemeCss`/`DarkThemeVars`: komplette „Precision Operations"-Token-Palette
  (Light `:root`, Dark `data-theme="dark"` + `prefers-color-scheme`-Fallback),
  u. a. `--surface*`, `--err-*`, `--warn-*`, `--accent*`, `--role-*`, `--chip-*`.
- `NavCss`: `header.shell`, `.signet`/`.signet-mark` (Inline-SVG),
  `.nav-group` (CSS-only-Dropdown), `.role-chip.admin|.watcher`,
  `.page-head` (`.crumb`, `h1`), `footer.page-foot`.
- `Css` (shared): `section`-Karte, `.msg|.msg.err`, `form label`,
  `form input[text|password|number]/select` (max-width 380px), `form button`,
  `.action-link`, `table`, `.pill`, `.chip`, `.token-once`, `.empty`.
- API: `BeginPage(sb, title, theme=Auto, user=null)`, `AppendShellHeader`,
  `AppendPageHead`, `AppendMessage`, `AppendHiddenToken`, `EndPage`,
  `E`, `ThemeName`, `BasePath`, `HtmlContentType`.
- Anonyme Header-Variante (user=null): nur Signet — bereits im Einsatz.

### `PageUserContext` (record)
`UserName?, IsAdmin, AntiforgeryToken, AntiforgeryFieldName, Theme` —
alles vorhanden, was Profil/Diagnose-Karte brauchen (kein „Erstellt"-/
„Letzte Anmeldung"-Datum → diese Felder entfallen, OF-konform).

### Endpunkte (`AuthEndpoints.cs`, `EndpointSecurityExtensions.cs`)
- `GET /register`: Redirect → `/` sobald ein Konto existiert (Invariante).
- `GET /login`: Redirect → `/` wenn authentifiziert (wichtig für E2E-Dumps:
  Login-Dump nur anonym möglich).
- `POST /profile/theme`: liest `form["theme"]` (`Enum.TryParse<ThemePreference>`,
  Werte `auto|light|dark` case-insensitive) — Feldname/Werte bleiben identisch,
  nur das Widget wechselt von `<select>` zu radio-inputs.
- `GET /access-denied`: `AllowAnonymous`, Context nur bei `IsAuthenticated`.
- `RequireAntiforgery`: 400 + `RenderFormExpired()` bei jeder fehlgeschlagenen
  Token-Validierung (anonym wie angemeldet).
- `StatusRoles.DisplayName`: „Administration"/„Überwacher" (deutsche Anzeige).
- `PasswordPolicy.MinLength = 8`; `UserNamePolicy.FieldHint` + Pattern
  (`[a-zA-Z0-9._@+-]+`).

## Tests (betroffen)

- `Pages/AuthPagesComposerTests.cs` (12 Tests): Form-/Token-Felder,
  Zeichensatz-Hinweis, Encoding, Theme-select-Markup
  (`<select name="theme">`, `<option … selected>` — muss auf radio-Markup
  umgestellt werden), `data-theme`, anonyme Shell, Watcher-Anzeigename
  („Stufe &#220;berwacher" — fällt mit Rollen-Badge weg/ändert sich),
  Access-Denied-Grund+Link, Form-Expired-Texte+Link.
- `Auth/ProfileTests.cs`: `Profile_SaveTheme_PersistsAndAppliesToAllPages`
  assertet `<option value="dark" selected>` → auf radio-`checked` umstellen;
  `Profile_SaveTheme_InvalidValue_ShowsError` assertet `class="msg err"`.
- `Auth/SetupAndAuthTests.cs`: Fehlertexte („Benutzername oder Passwort ist
  falsch", „gesperrt", „deaktiviert", „abgelaufen", „Zeichen", „-._@+"),
  Redirects, kein Register-Link implizit.
- `Auth/AdminUserTests.cs`: `deniedPage.Should().Contain("Zugriff verweigert")`.
- `TestSupport/AuthTestClient.cs`: `ExtractAntiforgery` regext das
  Hidden-Feld — funktioniert mit jedem Formular-Markup.

## Design-Referenz (`docs/design/status-webseite-stitch/`)

- `login.html` leer (OF-7) → Referenz `login.png`/`.dark.png` + Design-System:
  zentrierte Karte, großes Signet + Titel + Mono-Untertitel über der Karte,
  Karte mit „Anmelden", zwei Felder, voller Primär-Button, Fehler-Panel
  innerhalb der Karte.
- `register.*`: Brand-Zeile „INITIAL SETUP & SYSTEM CONFIGURATION" +
  Erklärtext, Karte mit Schritt-Badge, Felder mit Meta-Labels,
  Hinweis-Box „Einmaliger Initialvorgang" im Karteninneren.
- `profil.*`: drei Karten — Kontoinformation (Key-Value-Zellen,
  Rollen-Badge), Farbschema (drei Optionskarten mit radio, Preview-Thumbs,
  „Schema speichern"), Passwort ändern (Felder + Hinweiszeilen).
- `zugriff-verweigert.*`: zentrierte Error-Card mit Akzent-Streifen,
  „403 — Zugriff verweigert", Diagnose-Box „Sicherheitsdiagnose"
  (Angemeldeter Benutzer / Aktuelle Berechtigung / Erforderliche Rolle),
  Primär-Link „Zur Status-Übersicht".
- `formular-abgelaufen.*`: zentrierte Erklärungskarte mit Icon,
  Ursachen-Hinweis-Box „Häufige Ursache", Aktions-Zeile
  (Primär + Sekundär-Link).

## E2E-Werkzeug

- Seeder-Projekt `C:/Users/Martin/AppData/Local/Temp/status-e2e-seed/`
  (Registrierung via Antiforgery-Formular, Theme-POST, Relay-Seeding, Dumps).
- Headless Chrome: `C:/Program Files/Google/Chrome/Application/chrome.exe
  --headless --screenshot`. `data-theme="auto"` folgt `prefers-color-scheme`;
  für Dark-PNGs anonymer Seiten ggf. `data-theme`-Substitution in Temp-Kopie.
- StatusServer lokal: `dotnet run --project server/Softwareschmiede.StatusServer`
  mit freiem Port + Temp-DB.
