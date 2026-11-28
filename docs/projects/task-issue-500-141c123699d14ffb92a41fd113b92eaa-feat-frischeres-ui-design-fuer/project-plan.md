# Projektplan — Status-Webseite: Umsetzung des Stitch-Designs „Precision Operations" (Issue #500)

## Übersicht

**Projekttitel:** Umsetzung des bestätigten Stitch-Designs „Precision Operations"
auf der Status-Webseite des StatusServers (GitHub-Issue #500, Draft-PR #510).

**Gesamtziel:** Alle 15 Ansichten der Status-Webseite (status, status-aufgaben,
status-leer, login, register, profil, admin-benutzer, admin-benutzer-loeschen,
admin-tokens, admin-tokens-leer, admin-token-widerrufen, admin-einstellungen,
admin-update-installation, zugriff-verweigert, formular-abgelaufen) werden auf
Basis der mit Issue #489 eingeführten Token-Struktur (`PageShell.ThemeCss`,
CSS Custom Properties, `data-theme`) im neuen Design umgesetzt — jeweils in
Light und Dark, rein server-seitig gerendertes HTML, **ohne JavaScript und ohne
externe Ressourcen**. Der Ist-Funktionsumfang bleibt erhalten; Entwurfs-Elemente
ohne Datenquelle werden weggelassen (Entscheidungen OF-1..OF-7, siehe
`gap-analysis.md`).

**Betroffene Bereiche:**

- `server/Softwareschmiede.StatusServer/Pages/PageShell.cs` — Theme-/Token-
  Palette, Basis- und Navigations-CSS, gemeinsames Seitengerüst.
- `server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs` —
  Status-Übersicht (Instanzkarten, Aufgaben-Tabelle, SCM-Feed, GitHub-Bereich,
  Leer-Zustand).
- `server/Softwareschmiede.StatusServer/Pages/AuthPagesComposer.cs` —
  Login, Registrierung, Profil, Zugriff verweigert, Formular abgelaufen.
- `server/Softwareschmiede.StatusServer/Pages/AdminPagesComposer.cs` —
  Benutzer-, Token-, Einstellungs- und Update-Ansichten inkl.
  Bestätigungs-Zwischenseiten.
- `server/Softwareschmiede.StatusServer/Endpoints/` — nur minimaler Eingriff:
  Pflicht-Checkbox-Prüfung beim Token-Widerrufen; keine neuen Routen.
- `server/Softwareschmiede.StatusServer.Tests/` — wörtliche Markup-Assertions
  je Schritt mitziehen; Endpunkt-Tests über `StatusWebApplicationFactory`.

## Grobe Vorgehensentscheidungen

- **Theme-CSS/Token-Fundament zuerst (Schritt 1).** Die „Precision
  Operations"-Palette (Primary `#2563EB`, Light + Dark) wird als Erweiterung
  der bestehenden Token-Familien umgesetzt — rückwärtskompatibel zu den
  Token-Namen bzw. per sauberem Mapping, damit die drei Composer ohne Bruch
  weiterlaufen und die Umstellung schrittweise erfolgen kann. Das gemeinsame
  Seitengerüst (fixe Kopfzeile mit Signet, gruppierte Nav inkl.
  Administration-Einheit, Benutzer-Kontext mit Rollen-Badge, Breadcrumb,
  Fuß-/Meta-Zeile) wird in `PageShell` zentral gebaut, damit Schritte 2–4 nur
  noch Inhaltsbereiche umbauen.
- **Seiten gruppenweise nach Composer.** Status-Übersicht, Auth-/Fehlerseiten
  und Admin-Seiten sind je ein lieferbarer, abnehmbarer Schritt mit eigener
  Kundenanforderung. Reihenfolge: Status-Übersicht zuerst (größter fachlicher
  Mehrwert, neue Sections „Aktuelle Aufgaben"/„Letzte SCM-Ereignisse"), dann
  Auth, dann Admin.
- **Tests parallel mitziehen.** Pro Schritt werden die wörtlichen Markup-
  Assertions desselben Bereichs angepasst (Layout-Vertrag) bzw. als
  Funktionsvertrag gehalten (Endpunkt-Pfade, Antiforgery-Felder, `data-theme`,
  deutsche Texte, Read-only-Status-Seite). Neue Darstellungen (Kennzahlen,
  Instanzkarten-Felder, neue Sections, Pflicht-Checkbox) erhalten eigene
  Assertions. Nach jedem Schritt: `dotnet build` +
  `dotnet test server/Softwareschmiede.StatusServer.Tests` (mit
  `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`) + `dotnet format --verify-no-changes`.
- **E2E-Nachweise per HTML-Dump-Konvention (Präzedenz Issue #488).** Da kein
  Browser-Automatisierungs-Tool verfügbar ist: real gestartete Kestrel-Instanz
  (Temp-Content-Root, eigene SQLite-DB), echte HTTP-Flows (Registrierung,
  Login, Relay-Push per SignalR-Client für Instanzdaten, Admin-Aktionen),
  gerenderte HTML-Seiten als Belege unter `docs/projects/…/e2e-artifacts/`
  ablegen — Light und Dark je Ansicht, vergleichbar zu den Stitch-
  `.composite.png`-Referenzen.
- **Keine JS-/Backend-Erweiterungen.** Dropdown-Navigation nur CSS-only oder
  flache Links; Pflicht-Checkboxen via HTML-`required` + serverseitiger Prüfung
  im bestehenden Endpunkt; keine neuen Routen, keine Contract-Änderungen.
  Weglassungen gemäß OF-1..OF-7 (siehe gap-analysis.md Abschnitt 10).
- **Ist-Verhalten als invariante Leitplanken.** Registrierungs-Redirect bei
  null Konten, Letzter-Admin-Schutz, Token-Einmal-Klartext, verwaiste
  Installationssperre, Downtime-Bestätigung, Update-Installations-Seite ohne
  Redirect, anonyme Fehlerseiten, Post/Redirect/Get + Antiforgery,
  Meta-Refresh, `/status.json` bleiben erhalten und werden je Schritt explizit
  abgesichert.

## Entwicklungsschritte

### Schritt 1: Design-System-Basis „Precision Operations" — Theme-Tokens und gemeinsames Seitengerüst

Die Status-Webseite erhält als Fundament das neue Design-System: die bestehende
Token-Struktur (`PageShell.ThemeCss`, `DarkThemeVars`, `data-theme`) wird auf
die „Precision Operations"-Palette umgestellt (Primary `#2563EB`, Light +
Dark), und alle Seiten bekommen das neue gemeinsame Gerüst — fixe Kopfzeile mit
Produkt-Signet „Softwareschmiede Status", Navigation mit Status/Profil plus —
nur für Administratoren — gruppierter Administration-Einheit (Benutzer, Tokens,
Einstellungen), Benutzer-Kontext rechts mit Anzeigename und Rollen-Badge für
beide Rollen, Abmelden weiterhin als POST-Formular, optionale
Breadcrumb-/Kontextzeile auf Unterseiten sowie Fuß-/Meta-Zeile mit
Aktualisierungs-Hinweis und Reload-Link. Dazu kommt das Chip-/Badge-System des
Entwurfs für Status-, Referenz- und Rollen-Chips auf Token-Basis.

**Akzeptanzkriterien:**

- `data-theme`-Mechanik unverändert (`auto`/`light`/`dark`,
  `prefers-color-scheme`-Fallback, explizites Light gewinnt); keine
  Literal-Hexfarben außerhalb der Variablen, keine `style=`-Attribute, keine
  externen Ressourcen, kein JavaScript.
- Kopfzeile und Nav auf allen angemeldeten Seiten im neuen Layout;
  Admin-Einheit nur bei `IsAdmin` sichtbar (CSS-only-Dropdown oder flache
  Links); Überwacher erhalten jetzt ebenfalls ein Rollen-Badge; Abmelden bleibt
  POST-Formular mit Antiforgery-Feld.
- Alle Seiten rendern nach dem Umbau weiter fehlerfrei (Zwischenstand:
  bestehende Inhalte auf neuem Gerüst).
- Bestehende Markup-Tests für Gerüst/Nav/Theme angepasst bzw. gehalten; neue
  Assertions für Kopfzeile, Admin-Gruppe, Rollen-Badge und Token-Palette.
- E2E-Nachweis: HTML-Dumps mindestens einer angemeldeten Seite in Light und
  Dark unter `docs/projects/…/e2e-artifacts/`.

**Abhängigkeiten:** —

**Betroffene Bereiche:** `PageShell` (ThemeCss, DarkThemeVars, Css, NavCss,
BeginPage/AppendHeader/AppendNav/EndPage), Seitengerüst aller drei Composer,
StatusServer-Tests (Gerüst-/Nav-/Theme-Assertions).

### Schritt 2: Status-Übersicht im neuen Design — Instanzkarten, „Aktuelle Aufgaben", „Letzte SCM-Ereignisse", GitHub-Bereich, Leer-Zustand

Die Status-Übersicht wird vollständig auf den Entwurf umgebaut: Kopfzeile mit
Gesamtstatus, Instanzkarten je App-Instanz (Instanzname, Status-Chip
Online/Veraltet, Version, Letzter Kontakt, aktive Automatisierungen,
Stale-/Offline-Warnzeile in der Karte), die neue instanzübergreifende
datendichte Tabelle „Aktuelle Aufgaben" (Referenz, Titel, Status, Substatus
inkl. „pausiert bis", Art/Zweck, Instanz, Repository, Issue-/PR-Chips, letzter
Heartbeat), der Feed „Letzte SCM-Ereignisse" über alle Instanzen
(Status-Badge, verlinkter Referenz-Chip, Diagnose, Zeit, Quell-Instanz), der
GitHub-Bereich je Repository (Releases, eigene Untersection „Offene Pull
Requests", Error-Card mit „Erneut prüfen") sowie der geführte Leer-Zustand als
3-Schritte-Onboarding-Karte (Token erstellen → in App hinterlegen → Verbindung
prüfen) mit Link in die Token-Verwaltung.

**Akzeptanzkriterien:**

- Gesamtstatus-Badge mit unveränderter Zustandslogik (online / teilweise
  veraltet / offline / keine Daten).
- Instanzkarten zeigen ausschließlich Felder mit Datenquelle
  (`StatusSnapshot.AppVersion`, `RunningAutomationsCount`, `LastSeenUtc` neu
  eingeblendet); Felder ohne Quelle (Host, OS, PID, Commit, Laufzeit, Latenz,
  PROD-Chip) erscheinen nicht (OF-1).
- „Aktuelle Aufgaben" aggregiert die WorkItems aller Instanzen; `Purpose` und
  PR-`Title`/`Status` werden erstmals dargestellt; keine TSK-ID-Spalte (OF-2),
  kein Filter/Suchfeld (OF-3); `RunPill`-Mapping unverändert.
- SCM-Feed aggregiert die Ereignisse aller Instanzen mit unverändertem
  `ScmStatusPill`-Mapping; Event-Typ erscheint als Text-Chip aus
  `ReferenceDisplay`.
- GitHub-Bereich zeigt Releases, die beibehaltene Untersection „Offene Pull
  Requests" (OF-4) und bei Fehler eine Error-Card mit `Error`/`ErrorUtc` +
  Reload-Link; Workflow-Runs/Rate-Limit/Branch-Tag-Zähler erscheinen nicht
  (OF-5).
- Leer-Zustand als Onboarding-Karte inkl. Link auf `/admin/tokens`.
- Invarianten: Meta-Refresh (`Page:RefreshSeconds`), `/status.json`-Link,
  Read-only-Seite (keine Form-Buttons im Inhaltsbereich), externe Links nur
  http/https, XSS-Escaping, `status.html`-Ersatz nach PNG + `status-aufgaben`/
  `status-leer`-Referenzen (OF-7).
- Markup-Tests des Status-Composers angepasst; neue Assertions für
  Instanzkarten-Felder, Aufgaben-Tabelle (Spalten/Instanzbezug), SCM-Feed und
  Onboarding-Karte; Relay-/E2E-Tests (SignalR-Push → gerendertes HTML) grün.
- E2E-Nachweis: HTML-Dumps der befüllten Status-Übersicht sowie des
  Leer-Zustands in Light und Dark unter `e2e-artifacts/`.

**Abhängigkeiten:** 1

**Betroffene Bereiche:** `StatusPageComposer`, `InstanceSnapshotView`-Daten
(bereits gelieferte Felder neu rendern), Status-/E2E-Tests
(`StatusPageComposerTests`, `StatusServerUserFlowTests`,
`StatusRelayRoundtripTests`).

### Schritt 3: Auth- und Fehlerseiten im neuen Design — Login, Registrierung, Profil, Zugriff verweigert, Formular abgelaufen

Die anonymen und benutzerbezogenen Auth-Seiten werden auf den Entwurf umgebaut:
Login als zentrierte Karte mit Produkt-Signet (nach `login.png` + Design-
System, da `login.html` leer ist — OF-7), Fehlermeldung über dem Formular, kein
Registrierungs-Link; Registrierung als Ersteinrichtungs-Karte mit Hinweis-Block;
Profil mit Kontoinformation-Karte (Benutzername + Rollen-Badge), Farbschema-
Auswahl als Optionskarten (radio-basiert, POST `/profile/theme` unverändert)
und Passwort-ändern-Karte; „Zugriff verweigert" mit 403-Block plus
Sicherheitsdiagnose-Karte (angemeldeter Benutzer, aktuelle Rolle, erforderliche
Rolle Administrator); „Formular abgelaufen" als Erklärungskarte mit
Aktions-Links.

**Akzeptanzkriterien:**

- Alle Formulare, Feldnamen, Actions und Antiforgery-Felder unverändert;
  gleiche Fehlertexte/Trigger.
- Registrierungs-Redirect bei null Benutzerkonten und „kein
  Registrierungs-Link" auf der Login-Seite bleiben.
- Anonyme Seiten (Login, Register, Formular-abgelaufen) weiterhin mit
  `data-theme="auto"` und ohne Nav; Profil/Fehlerseiten mit `user.Theme`.
- Profil: Optionskarten für auto/light/dark funktionieren ohne JS
  (radio-inputs), Persistenz via `POST /profile/theme` unverändert; keine
  Felder ohne Datenquelle (kein „Erstellt"/„Letzte Anmeldung", kein 2FA,
  kein Stärke-Meter).
- Zugriff-verweigert: Diagnose-Karte nur, wenn `PageUserContext` vorhanden;
  anonyme Variante ohne benutzerbezogene Felder; Link „Zur Status-Übersicht".
- Markup-Tests des Auth-Composers angepasst; neue Assertions für
  Optionskarten, Diagnose-Karte und Karten-Layout; Endpunkt-Flow-Tests
  (Setup/Auth/Profile) grün.
- E2E-Nachweis: HTML-Dumps von login, register (Ersteinrichtung), profil,
  zugriff-verweigert, formular-abgelaufen in Light und Dark unter
  `e2e-artifacts/`.

**Abhängigkeiten:** 1

**Betroffene Bereiche:** `AuthPagesComposer`, `PageShell`-Bausteine
(BeginPage/AppendNav/AppendMessage), Auth-/Profil-Tests
(`AuthPagesComposerTests`, `SetupAndAuthTests`, `ProfileTests`).

### Schritt 4: Admin-Seiten im neuen Design — Benutzer, Tokens, Einstellungen, Update-Installation

Der Administrationsbereich wird vollständig auf den Entwurf umgebaut:
Benutzerverwaltung mit Kennzahlen-Zeile (registriert/aktiv/gesperrt/
deaktiviert, aus der Liste abgeleitet), Tabelle mit Rollen-Badges und
Status-Pillen, alle vier Ist-Aktionen im neuen Stil, Letzter-Admin-Schutz
(Pill, deaktivierte Aktionen mit Tooltip, Hinweiszeile), Lösch-Bestätigungsseite
mit Profilkarte + Konsequenz-Hinweis (inkl. optionaler „stattdessen
deaktivieren"-Aktion auf den bestehenden Endpunkt) und Anlegen-Formular mit
Rollen-Optionskarten; Token-Verwaltung mit Kennzahlen, prominenter
Einmal-Klartext-Karte, Tabelle, geführtem Leer-Zustand mit Anlegen-Formular,
Widerruf-Bestätigungsseite mit Metadaten-Karte, Konsequenz-Hinweis und
Pflicht-Checkbox (HTML-`required` + serverseitige Prüfung im bestehenden
POST-Endpunkt) sowie optionaler `/relay`-Info-Karte; Einstellungen mit
Sitzungs-Section (Status-Zeile „Aktiv ({n} Min)"), Update-Bereich
(Status-Badge für `UpdateStateText`, Error-Card für letzten Fehler,
Protokoll-Pfad), Warnkarte für die verwaiste Installationssperre mit Reset,
beibehaltenem Bereich „Kanal und Automatisierung" sowie den Aktionen
„Jetzt nach Update suchen" und „Update installieren" mit Downtime-
Pflicht-Checkbox; Ergebnisseite „Update wird installiert" als statische
Statuskarte ohne Redirect mit Hinweis aufs Update-Protokoll.

**Akzeptanzkriterien:**

- Alle Endpunkte, Feldnamen, Actions und Antiforgery-Felder unverändert —
  einzige Anpassung: `POST /admin/tokens/{id}/revoke` prüft das neue
  Pflicht-Checkbox-Feld serverseitig; keine neuen Routen.
- Kennzahlen-Karten werden aus bereits geladenen Listendaten befüllt (keine
  neue Datenquelle).
- Letzter-Admin-Schutz vollständig erhalten (deaktivierte Aktionen +
  Tooltip + Hinweis); Lösch- und Widerruf-Bestätigungen weiterhin als
  GET-Zwischenseiten mit POST + Abbrechen.
- Einmal-Klartext-Block unverändert Single-Use via `?created=`; Token-Tabelle
  ohne „Zuletzt verwendet" (keine Quelle); Anlegen-Formular nur Bezeichnung
  (keine Gültigkeitsdauer/Scopes — OF-6); Benutzer-Anlegen ohne
  Passwort-Wiederholung (kein Server-Feld).
- Update-Bereich: alle Ist-Felder sichtbar (Versionen, Zustand als Badge,
  Prüfung, Fehler, Sperre, Protokoll, Kanal/Automatisierung/Uhrzeit);
  Downtime-Checkbox mit Ist-Text und Pflicht-Verhalten; verwaiste Sperre mit
  Reset-Button; Update-Installations-Seite ohne Redirect, ohne
  Versions-Sprunganzeige.
- Entwurfs-Aktionen ohne Endpunkt (Benutzer-Bearbeiten, Batch-Export, 2FA,
  Sperr-Banner) erscheinen nicht (OF-6).
- Markup-Tests des Admin-Composers angepasst; neue Assertions für Kennzahlen,
  Optionskarten, Bestätigungs-Checkbox (client `required` + Server-Prüfung) und
  Warn-/Error-Karten; Admin-Flow-Tests inkl. Token-Widerruf mit/ohne Checkbox
  grün.
- E2E-Nachweis: HTML-Dumps von admin-benutzer, admin-benutzer-loeschen,
  admin-tokens, admin-tokens-leer, admin-token-widerrufen, admin-einstellungen
  und admin-update-installation in Light und Dark unter `e2e-artifacts/`.

**Abhängigkeiten:** 1

**Betroffene Bereiche:** `AdminPagesComposer`, `AdminEndpoints`
(Checkbox-Prüfung Token-Widerrufen), Admin-/Token-/Settings-/Update-Tests
(`AdminPagesComposerTests`, `AdminUserTests`, `AdminTokenTests`,
`AdminSettingsTests`, `AdminUpdateSettingsTests`, `StatusServerUpdateFlowTests`).

## Übersichtstabelle

| # | Titel | Abhängigkeiten | Betroffene Bereiche |
|---|-------|----------------|---------------------|
| 1 | Design-System-Basis „Precision Operations" — Theme-Tokens und gemeinsames Seitengerüst | — | `PageShell`, Seitengerüst aller Composer, Gerüst-/Nav-/Theme-Tests |
| 2 | Status-Übersicht: Instanzkarten, „Aktuelle Aufgaben", „Letzte SCM-Ereignisse", GitHub-Bereich, Leer-Zustand | 1 | `StatusPageComposer`, Snapshot-Felder (neu gerendert), Status-/E2E-Tests |
| 3 | Auth- und Fehlerseiten: Login, Registrierung, Profil, Zugriff verweigert, Formular abgelaufen | 1 | `AuthPagesComposer`, `PageShell`-Bausteine, Auth-/Profil-Tests |
| 4 | Admin-Seiten: Benutzer, Tokens, Einstellungen, Update-Installation | 1 | `AdminPagesComposer`, `AdminEndpoints` (Checkbox-Prüfung), Admin-/Token-/Settings-/Update-Tests |

## Offene Punkte

Keine.
