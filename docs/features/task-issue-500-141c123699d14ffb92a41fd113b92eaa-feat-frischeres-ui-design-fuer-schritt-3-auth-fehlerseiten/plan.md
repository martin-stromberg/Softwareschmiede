# Umsetzungsplan — Schritt 3: Auth- und Fehlerseiten im „Precision Operations"-Design

## Zielbild je Ansicht

### 1. Login (anonym)
- `.auth-wrap` (max-width ~460px, zentriert, vertikaler Offset) innerhalb `.page`.
- Brand-Block über der Karte: großes `signet-mark` (Inline-SVG aus `PageShell`,
  als eigener Baustein `AppendSignetMark` extrahiert) + `Softwareschmiede Status`
  + Mono-Untertitel (z. B. „OPERATIONS CONTROL & MONITORING").
- `section.auth-card`: `h1` „Anmelden", Sub-Line „Melde dich an, um die
  Status-Übersicht zu sehen.", `AppendMessage(error)` **über** dem Formular,
  Form `POST /login` (Felder unverändert), voller Submit-Button „Anmelden".
- Kein Registrierungs-Link, `data-theme="auto"`, anonyme Shell.

### 2. Registrierung (anonym, Setup)
- Gleicher `.auth-wrap`-Rahmen; Brand-Block mit Chip „ERSTEINRICHTUNG" und
  Hinweis-Zeile (sinngemäß „Initialer Konfigurationsschritt …").
- `section.auth-card`: `h1` „Ersteinrichtung", bestehender Intro-Text,
  `AppendMessage(error)`, Form `POST /register` unverändert
  (username+pattern/title, FieldHint-muted, password+minlength, confirm),
  Hinweis-Block `.note` „Einmaliger Initialvorgang: …" (Registrierung schließt
  dauerhaft) vor dem Submit, Button „Administratorkonto anlegen".
- `data-theme="auto"`, anonyme Shell.

### 3. Profil (angemeldet)
- `AppendPageHead(sb, "Profil", "Konto")`, `AppendMessage` direkt darunter.
- Karte „Kontoinformation": `.kv-grid`-Zeile — „Benutzername" (Wert) +
  „Rolle" (`.role-chip admin|watcher` mit `StatusRoles.DisplayName`).
- Karte „Farbschema": Form `POST /profile/theme` unverändert; `.opt-grid` mit
  drei `label.opt-card` je `input[type=radio] name="theme" value=auto|light|dark`
  (aktueller Wert `checked`), Titel + Kurzbeschreibung; Auswahl-Indikator über
  natives Radio + `label:has(:checked)`-Highlight; Submit „Schema speichern".
- Karte „Passwort ändern": Form `POST /profile/password` unverändert, drei
  Felder, Mindestlängen-Hinweis (`PasswordPolicy.MinLength`), Submit.
- Keine Felder ohne Datenquelle (kein Erstellt/Letzte Anmeldung/2FA/IP/Meter).

### 4. Zugriff verweigert
- `AppendPageHead` beibehalten; zentrierte `.error-card` (max-width ~640px):
  Icon (Inline-SVG Schloss, `--err-*`-Tokens), `h1` „403 — Zugriff verweigert"
  (403 in `--danger`, Mono), Erklärtext (Ist-Text: Berechtigungsstufe reicht
  nicht / Status-Übersicht bleibt zugänglich).
- `.diag`-Karte „Sicherheitsdiagnose" **nur bei user != null**:
  „Angemeldeter Benutzer: {UserName}", „Aktuelle Berechtigung: {DisplayName
  der Rolle}", „Erforderliche Rolle: Administration".
- `.actions`: Primär-Link „Zur Status-Übersicht" → `BasePath + "/"`.
- Theme: `user?.Theme ?? Auto` (unverändert).

### 5. Formular abgelaufen (anonym)
- `.auth-wrap` + `.error-card`: Icon (Inline-SVG Uhr/Schloss), `h1`
  „Formular abgelaufen", Erklärtexte (Ist-Texte), `.note` „Häufige Ursache: …"
  (lange geöffnet / veralteter Tab), `.actions`: Primär „Zur Status-Übersicht"
  (`/`) + Sekundär „Zur Anmeldung" (`/login`).
- `data-theme="auto"`, anonyme Shell.

## CSS-Erweiterungen (`PageShell.Css`, shared — Schritt 4 profitiert)

- `.auth-wrap`, `.brand`/`.brand-title`/`.brand-sub`, `.chip-tag` (kleines
  Kontext-Chip), `section.auth-card` (h1, `.card-sub`, full-width inputs/
  button), `.note` (Hinweis-Block), `.error-card` + `.error-icon` +
  `.err-num`, `.diag`/`.diag-head`/`.diag-row`, `.actions` + `a.btn`/
  `a.btn.secondary`, `.opt-grid` + `label.opt-card` (+`:has(:checked)`,
  `accent-color` auf radio).
- Ausschließlich Token-Referenzen; keine Literal-Farben, keine `style=`.

## PageShell-Bausteine

- `AppendSignetMark(sb)` als interner Baustein (Signet-SVG + Span), genutzt von
  `AppendShellHeader` und dem Brand-Block der anonymen Seiten.

## Tests

- `AuthPagesComposerTests`:
  - halten: Form-/Token-Assertions, Encoding, `data-theme`-Tests,
    anonyme Shell ohne Nav, Access-Denied-Link, Form-Expired-Texte.
  - anpassen: Theme-select-Test → radio-Assertions
    (`type="radio"`, `name="theme"`, `value="dark" checked` o. ä.);
    Watcher-Test: „Stufe …" → Rollen-Chip/`role-chip watcher`.
  - neu: Karten-Layout (`.auth-card`, Brand-Block, kein Registrierungs-Link,
    Hinweis-Block register), Optionskarten (drei `opt-card`, checked-Zustand),
    Diagnose-Karte (mit user: Benutzername/Rollen/„Sicherheitsdiagnose";
    anonym: ohne Diagnose-Block + `data-theme="auto"`).
- `ProfileTests`: `<option … selected>`-Assertion → radio-`checked`-Assertion.
- `SetupAndAuthTests`, `AdminUserTests`: unverändert (Texte/Redirects stabil).

## Verifikation

1. `dotnet build` (volle Solution).
2. `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests` (foreground).
3. `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` (Regression, foreground).
4. `dotnet format Softwareschmiede.slnx --verify-no-changes`.
5. E2E: StatusServer (Temp-DB, freier Port) + Seed-Flow:
   `/register`-Dump vor erstem Konto; anonyme `/login`-Dumps mit zweitem,
   cookie-losem Client (nach Anmeldung redirectet `/login`); Profil Light/Dark
   via `POST /profile/theme`; Watcher-Konto via `/admin/users` →
   `/access-denied`-Dumps mit Diagnose; 400-POST ohne Token →
   formular-abgelaufen-Dump. PNGs via headless Chrome, jede einzeln
   sichtgeprüft; Ablage unter `docs/projects/.../e2e-artifacts/`.

## Offene Punkte

Keine.
