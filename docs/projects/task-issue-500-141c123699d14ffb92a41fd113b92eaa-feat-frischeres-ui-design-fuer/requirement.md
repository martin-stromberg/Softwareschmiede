# Projektanforderung – Status-Webseite: Umsetzung des bestätigten Stitch-Designs „Precision Operations"

Quelle: GitHub-Issue martin-stromberg/Softwareschmiede #500 (frischeres UI-Design
für die Status-Webseite), Draft-PR #510.
Design-Referenz: `docs/design/status-webseite-stitch/` (Google Stitch, Projekt
`7540435568831394111`, Design-System `assets/25e6f8dbb3604bef8ac4be3fa1415efc`
„Precision Operations" — Light, Inter + JetBrains Mono-Labels, Primary `#2563EB`,
datendichtes Dashboard).
Vorgänger-Dokumente: Feature-Anforderung der Design-Phase unter
`docs/features/task-issue-500-…/requirement.md` inkl. `inventory/` (Ist-Stand der
Composer/Endpunkte).

Kennzeichnung in diesem Dokument: **[belegt]** = aus Issue-Kommentaren, Stitch-
Artefakten oder Code-Inventar verifiziert; **[Annahme]** = sinnvolle Festlegung,
die im Planungs-/Umsetzungslauf noch abzustimmen ist.

## 1. Ziel

Der vom Anwender bestätigte Stitch-Design-Entwurf **[belegt]** („Das Design von
Stitch sieht mir einiges besser aus") wird auf der Status-Webseite des
ASP.NET-Core-StatusServers (`server/Softwareschmiede.StatusServer`)
umgesetzt: alle **15 Ansichten** (status, status-aufgaben, status-leer, login,
register, profil, admin-benutzer, admin-benutzer-loeschen, admin-tokens,
admin-tokens-leer, admin-token-widerrufen, admin-einstellungen,
admin-update-installation, zugriff-verweigert, formular-abgelaufen) in **Light
und Dark**, auf Basis der mit Issue #489 bereits gemergten Token-Struktur
(`PageShell.ThemeCss` / `DarkThemeVars`, CSS Custom Properties, `data-theme`).

Harte Rahmenbedingungen **[belegt]**, die aus der Design-Phase übernommen werden:

- Rein server-seitig gerendertes HTML durch die C#-Composer-Klassen — **kein
  JavaScript** und keine clientseitigen Frameworks. Die Stitch-Exporte nutzen
  Tailwind-CDN und Material-Symbols-Fonts; diese dienen nur als visuelle/
  semantische Vorlage und werden **nicht** übernommen — die Umsetzung erfolgt
  als eigenes CSS auf Token-Basis. **[belegt: README des Entwurfs + harter
  Projekt-Constraint]**
- Interaktionen ausschließlich über Links und POST-Formulare; destruktive
  Aktionen über eigene GET-Bestätigungs-Zwischenseiten (kein modaler Dialog).
- Kein Registrierungs-Link auf der Login-Seite **[belegt, Anwender-Entscheidung]**;
  Ersteinrichtung läuft über die bestehende Weiterleitung auf `/register`, wenn
  noch kein Benutzerkonto existiert (`StatusServerCookieEvents.RedirectToLogin`).
- Der Funktionsumfang je Ansicht bleibt grundsätzlich der dokumentierte
  Ist-Funktionsumfang (`inventory/`); der Entwurf gestaltet die Darstellung neu
  und stellt vorhandene, bisher ungenutzte Datenfelder dar. Anzeigeelemente des
  Entwurfs ohne Datenquelle sind in der Gap-Analyse (Abschnitt 8 / separates
  `gap-analysis.md`) gebündelt.

## 2. Fachliche Anforderungen (aus dem Stitch-Entwurf abgeleitete Informationsanzeige)

### 2.1 Gemeinsames Gerüst (alle angemeldeten Ansichten)

- **Fixe Kopfzeile** mit Produkt-Signet („Softwareschmiede Status"), Nav mit den
  Einträgen **Status** und **Profil** sowie — nur bei `IsAdmin` — einer
  **Administration-Gruppe** (Benutzer, Tokens, Einstellungen; verlinkt auf die
  bestehenden Routen `/admin/users`, `/admin/tokens`, `/admin/settings`).
  Die Stitch-Dropdown-Optik ist CSS-only (`:hover`/`:focus-within`) umzusetzen;
  Fallback: Admin-Links als normale Nav-Einträge. **[Annahme: Dropdown optional,
  entscheidend ist die gruppierte Darstellung]**
- **Benutzer-Kontext rechts**: Anzeigename + Rollen-Badge (Administrator/
  Überwacher), Abmelden weiterhin als **POST-Formular** (`POST /logout`) —
  Stitch zeigt einen Link, produktiv bleibt es ein Formular-Button.
  **[belegt: Ist-Endpunkte]**
- **Breadcrumb-/Kontextzeile** auf Unterseiten (z. B. `Softwareschmiede /
  Administration / Token-Verwaltung`) gemäß Entwurf. **[Annahme: rein visuell]**
- **Fußzeile/Meta-Zeile** je Seite mit Aktualisierungs-Hinweis („Aktualisiert
  vor …") und optionalem „Aktualisieren"-Link (einfacher GET-Reload).
- **Badge-/Chip-System** für Status (Aktiv/Gesperrt/Deaktiviert/Widerrufen/
  Online/Veraltet/läuft/wartet/pausiert/verarbeitet usw.), Referenz-Chips
  (`#500`, `PR #510`, `#tok-5519`, `TSK-…`) und Rollen — konsistent in beiden
  Schemata auf den vorhandenen Token-Familien (`--ok-*`, `--err-*`, `--warn-*`,
  `--badge-*`, `--pill-*`) bzw. einer erweiterten, rückwärtskompatiblen
  Token-Palette des „Precision Operations"-Farbwerts (Primary `#2563EB`).

### 2.2 Status-Übersicht `/` (Screens `status`, `status-aufgaben`, `status-leer`)

- **Kopfzeile mit Gesamtstatus** („online" / „teilweise veraltet" / „offline" /
  „Keine Daten") — Semantik des heutigen Gesamt-Badges übernehmen, im neuen
  Design darstellen. **[belegt: Ist-Logik `RenderHeader`]**
- **Instanzkarten** je registrierter App-Instanz im Entwurfs-Layout:
  - Pflichtfelder mit vorhandener Datenquelle: Instanzname (`InstanceName`),
    Status-Chip (Online/Veraltet aus `Connected`/`IsStale`), **Version**
    (`StatusSnapshot.AppVersion` — vorhanden, heute ungerendert **[belegt]**),
    **Letzter Kontakt** (`LastSeenUtc`), **aktive Automatisierungen/Sitzungen**
    (`RunningAutomationsCount` — vorhanden, heute ungerendert **[belegt]**),
    Stale-Warnhinweis („Daten älter als … / Instanz möglicherweise offline" —
    heute `.stale-note`, im Entwurf als prominente Warnzeile in der Karte).
  - Entwurfsfelder **ohne** Datenquelle (Host, Betriebssystem, PID,
    Commit-Hash, Laufzeit, „Latenz Cluster") → Gap, siehe Abschnitt 8 (OF-1).
    Standardannahme: weglassen bzw. nur Felder zeigen, die `StatusSnapshot`
    liefert. **[Annahme]**
- **NEU: Section „Aktuelle Aufgaben"** — datendichte Tabelle über alle Instanzen
  hinweg (nachträglich vom Anwender angefordert und als Screen `status-aufgaben`
  bestätigt **[belegt]**), Spalten:
  - Aufgaben-Referenz/ID + Titel (`StatusSnapshotWorkItem.Title`; ID-Feld fehlt
    im Contract → OF-2),
  - **Status** (`Status`) und **Substatus** (`RunStatus`, inkl. „Pausiert bis
    {t}" aus `PausedUntilUtc`),
  - **Art/Zweck** (`Kind`, `Purpose` — `Purpose` heute ungenutzt **[belegt]**),
  - **Instanz** (aus dem Besitzer-Snapshot, `InstanceName`),
  - **Repository** (`RepositoryName`),
  - **Referenzen**: Issue-Chip (`IssueNumber`/`IssueUrl`) und PR-Chips
    (`PullRequests`: `Number`/`Url`, optional `Title`/`Status` — beide heute
    ungenutzt **[belegt]**),
  - **Letzter Heartbeat** (`LastHeartbeatUtc`).
  - Pill-Mapping der heutigen `RunPill`-Logik beibehalten (läuft / wartet auf
    Eingabe / pausiert / sonstiger Status). Filter-/Suchfeld des Entwurfs ist
    ohne JS nicht umsetzbar → **Nicht-Ziel** bzw. OF-3 (optional GET-Filter).
    **[Annahme]**
- **NEU: Feed „Letzte SCM-Ereignisse"** — Ereignisliste mit Status-Badge
  (Mapping der heutigen `ScmStatusPill`-Logik: verarbeitet/aufgenommen →
  Erfolg, abgelehnt/fehlgeschlagen → Fehler, wartend/verzögert → Warten),
  Referenz-Chip (`ReferenceDisplay` verlinkt auf `Url`), Diagnose-Text
  (`Reason`), Zeitstempel (`ReceivedUtc`) und Quell-Instanz (Besitzer-Snapshot).
  Event-Typ-Icons (IssueComment/PullRequest/Push/WorkflowRun) sind im Contract
  nicht als eigenes Feld vorhanden — `ReferenceDisplay` enthält den Typ im Text
  (z. B. „IssueComment #478") → als Text-Chip darstellen. **[belegt/Annahme]**
- **Leer-Zustand** (`status-leer`): geführter Empty-State mit 3-Schritte-
  Onboarding (Token erstellen → Token in der App-Instanz hinterlegen →
  Verbindung prüfen) und Link in die Token-Verwaltung — fachlich deckungsgleich
  zum heutigen Hinweis „Einstellungen → Automatisierung → Remote-Übersicht",
  aber als Onboarding-Karte umgesetzt. **[belegt: Entwurf; Annahme: exakte
  Schritt-Texte aus Ist-Hinweis ableiten]**
- **GitHub-Bereich** je konfiguriertem Repository (`GitHubRepositoryStatus`):
  - Releases-Liste (Tag, Name, Datum, externer Link „Auf GitHub ansehen") —
    vorhanden (`Releases`), im Entwurfs-Layout.
  - **Offene Pull Requests** bleiben darstellbar (`OpenPullRequests` — Ist-
    Funktionsumfang, im Entwurf nicht als eigene Section gezeigt → OF-4).
  - Fehlerzustand „GitHub-Abruf fehlgeschlagen" als Error-Card mit
    Fehlertext/-zeit (`Error`/`ErrorUtc`) und „Erneut prüfen" (Link/Reload).
    Rate-Limit-Details („HTTP_429 / Reset in …") und Workflow-Runs des
    Entwurfs haben **keine** Datenquelle → OF-5. **[belegt: Datenquelle;
    Annahme: weglassen]**
- Meta-Refresh (`Page:RefreshSeconds`, Standard 15 s) und Link auf
  `/status.json` bleiben erhalten.

### 2.3 Login `/login` (Screen `login`)

- Zentrierte Karte im Entwurfs-Design: Produkt-Signet, Benutzername + Passwort,
  Anmelden-Button, Fehlermeldung über dem Formular (bestehendes `.msg`-Konzept
  im neuen Stil). **Kein Registrierungs-Link.**
- `login.html` ist im Export leer (0 Zeilen) — Umsetzung nach `login.png`
  (Light/Dark) und Design-System. **[belegt]**

### 2.4 Registrierung `/register` (Screen `register`)

- Ersteinrichtungs-Karte: Benutzername, Passwort, Passwort wiederholen,
  Passwort-Hinweis, Hinweis-Block „nur erreichbar, solange kein
  Administratorkonto existiert; danach permanent deaktiviert" — deckt sich mit
  dem Ist-Text. **[belegt]**
- Anonyme Seite: `data-theme="auto"`, keine Nav (Ist-Verhalten).

### 2.5 Profil `/profile` (Screen `profil`)

- **Kontoinformation-Karte**: Benutzername, Rolle (Badge), Erstellt,
  Letzte Anmeldung — soweit im `PageUserContext`/Benutzermodell vorhanden
  (Ist-Anzeige prüfen; nicht vorhandene Felder weglassen). **[Annahme]**
- **Farbschema-Auswahl** (Automatisch / Hell / Dunkel) als ausgewählbare
  Optionskarten statt Select — weiterhin `POST /profile/theme`,
  `ThemePreference.Auto`/`Light`/`Dark` unverändert. **[belegt: Ist-Endpunkt]**
- **Passwort ändern**-Karte (aktuelles/neues/wiederholen, Richtlinien-Hinweis),
  Erfolgs-/Fehlermeldungen (`?msg=password-changed` usw.) im neuen Stil.
- Dekorative Entwurfselemente ohne Ist-Entsprechung (2FA/TOTP-Hinweis,
  Passwortstärke-Meter, Audit-IDs) → weglassen (Nicht-Ziel). **[Annahme]**

### 2.6 Benutzerverwaltung `/admin/users` (Screens `admin-benutzer`, `admin-benutzer-loeschen`)

- **Kopf-/Kennzahlenbereich**: Zähler registriert/aktiv/gesperrt/deaktiviert
  (aus der Benutzerliste ableitbar). **[Annahme: aus Ist-Daten ableitbar]**
- **Tabelle „Autorisierte Benutzer"**: Benutzername (+ Kurzbeschreibung, sofern
  vorhanden), **Rolle** als Badge, **Status** (Aktiv / Gesperrt bis {t} /
  Deaktiviert — inkl. Fehlversuch-Hinweis, soweit Lockout-Daten vorhanden),
  **Letzte Anmeldung**, **Aktionen** als Icon-/Text-Buttons.
- **Letzter-Admin-Schutz** bleibt vollständig: Pill „letzter Administrator",
  deaktivierte Aktionen mit Tooltip (Ist-Verhalten), Hinweiszeile im Entwurf.
  **[belegt]**
- **Bestätigungsseite „Benutzer löschen"**: Profilkarte des zu löschenden
  Benutzers (Name, Rolle, Status, ggf. Erstellt) + **Konsequenz-Hinweis**
  (unwiderruflich; verknüpfte Tokens/Sessions verlieren Gültigkeit — Ist-Text
  im neuen Layout) + Abbrechen-Link + Danger-Button. Optionaler Alternativ-Link
  „stattdessen deaktivieren" auf die Deaktivieren-Aktion. **[belegt: Ist-
  Zwischenseite; Annahme: Alternativ-Link übernehmbar, da Deaktivieren existiert]**
- **Anlegen-Formular** (Benutzername, Rolle als Optionskarten/Select, initiales
  Passwort + Wiederholung, Richtlinien-Hinweis) im Entwurfs-Layout.
- Entwurfs-Aktionen ohne Backend (Benutzer „Bearbeiten", „Sofort entsperren",
  Batch-Export JSON, 2FA-Erzwingung, Sicherheits-Sperr-Banner mit Entsperr-
  Aktion) → weglassen, sofern kein Ist-Endpunkt existiert; sonst Nicht-Ziel.
  **[Annahme → OF-6]**

### 2.7 Token-Verwaltung `/admin/tokens` (Screens `admin-tokens`, `admin-tokens-leer`, `admin-token-widerrufen`)

- **Einmal-Klartext-Block** (`?created={key}` via `RelayTokenPlaintextStore.Take`)
  als prominente Erfolgs-/Warnkarte „Einmalig sichtbar — jetzt kopieren" —
  Ist-Verhalten (Single-Use, nie wieder angezeigt) unverändert. **[belegt]**
- **Token-Tabelle**: Name/Verwendungszweck, Erstellt, Zuletzt verwendet,
  Status (Aktiv/Widerrufen), Aktion „Widerrufen" (→ GET-Bestätigungsseite).
  Kennzahlen (registriert/aktiv/widerrufen) ableitbar. **[Annahme]**
- **Leer-Zustand** (`admin-tokens-leer`): geführte Karte „Keine Tokens
  vorhanden" mit Erklärung (ohne Token lehnt `/relay` ab) und direktem
  Anlegen-Formular.
- **Anlegen-Formular**: Token-Bezeichnung (Pflicht). Entwurfs-Felder
  Gültigkeitsdauer und Rechtebereich/Scopes existieren im Ist-Backend nicht →
  **nicht übernehmen** (OF-6/Nicht-Ziel), sofern nicht als Ausbau beschlossen.
  Hinweistext „wird einmalig im Klartext angezeigt und gehasht hinterlegt"
  übernehmen.
- **Bestätigungsseite „Token widerrufen"**: Metadaten-Karte (Bezeichnung,
  Status, ggf. letzte Verwendung) + **Konsequenz-Hinweis** („Instanz verliert
  sofort den Zugang; HTTP 401; neues Secret nötig" — Ist-Text) + Abbrechen +
  Danger-Button „Token unwiderruflich widerrufen". Die Entwurfs-
  Bestätigungs-Checkbox („Ich bestätige, dass …") ist server-seitig als
  `required`-Checkbox ohne JS umsetzbar → **übernehmen**. **[Annahme]**
- CURL-Beispiel-/Endpunkt-Hinweisblöcke des Entwurfs: als optionale
  Info-Karte mit dem realen Relay-Endpunkt (`/relay`), wenn fachlich korrekt.
  **[Annahme]**

### 2.8 Einstellungen `/admin/settings` (Screens `admin-einstellungen`, `admin-update-installation`)

- **Section „Sitzung"**: Sitzungsdauer in Minuten (Ist-Feld, `min=5 max=43200`),
  Hilfetext, Speichern — im Entwurf mit Status-Zeile „Aktiv ({n} Min)".
- **Section „Anwendungs-Update"**: Installierte Version, Zustand
  (`UpdateStateText`-Werte als Status-Badge), verfügbare Version, letzte
  Prüfung, letzter Fehler (Error-Card/Pill, inkl. „Abruf fehlgeschlagen"-
  Darstellung des Entwurfs), Update-Protokoll-Pfad.
- **Verwaiste Installationssperre** (`IsLockStale`): Warnkarte mit Erklärung
  und „Sperre zurücksetzen" (POST `…/update/lock-reset`) — exakt wie Entwurf.
- **Kanal und Automatisierung** (Release-Kanal `stable`/`prerelease`,
  Automatisierung `off`/`check`/`install`, Installationsuhrzeit) — Ist-Felder,
  im Entwurf nicht explizit gezeigt, aber **beizubehalten**. **[belegt: Ist-
  Funktionsumfang]**
- **Aktionen**: „Jetzt nach Update suchen" (entspricht „Erneut prüfen") und
  „Update installieren" mit **Downtime-Bestätigungs-Checkbox** — der Entwurf
  zeigt eine „Wartungsmodus während des Updates"-Checkbox; die Ist-Semantik
  (Downtime bestätigen, Server-Neustart) bleibt maßgeblich. **[belegt/Annahme:
  Checkbox-Text aus Ist übernehmen]**
- **Ergebnisseite „Update wird installiert"**: statische Seite ohne Redirect
  (Ist-Verhalten, Server wird gestoppt), im Entwurfs-Layout mit
  Fortschritts-/Statuskarte und Hinweis aufs Update-Protokoll. Versions-
  Sprunganzeige („v2.4.1 → v2.4.2") nur, wenn die Daten verfügbar sind.
  **[Annahme]**

### 2.9 Fehlerseiten (Screens `zugriff-verweigert`, `formular-abgelaufen`)

- **Zugriff verweigert `/access-denied`**: großer 403-Block + **Sicherheits-
  diagnose-Karte** (angemeldeter Benutzer, aktuelle Berechtigung, erforderliche
  Rolle Administrator) — aus `PageUserContext` ableitbar; Link „Zur Status-
  Übersicht"; Nav nur wenn angemeldet (Ist-Verhalten). **[belegt/Annahme]**
- **Formular abgelaufen** (Antiforgery/CSRF): Erklärungskarte mit Ursache
  („Seite zu lange geöffnet"), Aktionen „Formular neu laden"/„Zur Status-
  Übersicht". Seite kann **anonym** auftreten → `data-theme="auto"`, keine
  Nav und keine benutzerbezogenen Diagnosefelder, wenn kein Kontext vorhanden
  (Stitch zeigt angemeldete Variante). **[belegt: Ist-Verhalten]**

## 3. Betroffene Bereiche

- `server/Softwareschmiede.StatusServer/Pages/PageShell.cs` — `ThemeCss`/
  `DarkThemeVars` (Token-Erweiterung auf die „Precision Operations"-Palette,
  rückwärtskompatibel zu bestehenden Token-Namen bzw. sauberes Mapping),
  `Css`/`NavCss` (neues Kopfzeilen-/Nav-Layout inkl. Admin-Gruppe,
  Benutzer-Kontext, Breadcrumbs, Footer), `BeginPage`/`AppendNav`/
  `AppendMessage`/`EndPage`.
- `server/Softwareschmiede.StatusServer/Status/StatusPageComposer.cs` —
  vollständiges Re-Layout der Status-Übersicht: Instanzkarten, neue Sections
  „Aktuelle Aufgaben" und „Letzte SCM-Ereignisse" über alle Instanzen,
  GitHub-Bereich (Releases, offene PRs, Fehler-Card), Leer-Zustand,
  Meta-Zeile.
- `server/Softwareschmiede.StatusServer/Pages/AuthPagesComposer.cs` —
  `RenderLogin`, `RenderRegister`, `RenderProfile`, `RenderAccessDenied`,
  `RenderFormExpired` im neuen Design.
- `server/Softwareschmiede.StatusServer/Pages/AdminPagesComposer.cs` —
  `RenderUserList`, `RenderUserDeleteConfirm`, `RenderTokenList`,
  `RenderTokenRevokeConfirm`, `RenderSettings`, `RenderUpdateInstallStarted`.
- Datenquellen (lesend, keine Contract-Änderung im Basisumfang):
  `Status/InstanceSnapshotCache.cs` (`InstanceSnapshotView`),
  `src/Softwareschmiede.StatusContracts/` (`StatusSnapshot`,
  `StatusSnapshotWorkItem`, `StatusSnapshotPullRequest`,
  `StatusSnapshotScmEvent`), `GitHub/GitHubStatusService.cs`
  (`GitHubRepositoryStatus`), `Data/ThemePreference.cs`, `PageUserContext`.
- Endpunkte nur dort anfassen, wo die Umsetzung es erfordert (z. B. neue
  Pflicht-Checkbox auf Token-Widerrufen-POST); Ziel: keine neuen Routen.
- Tests: `server/Softwareschmiede.StatusServer.Tests` — gerenderte-HTML-
  Aussagen je Ansicht (Light + Dark via `data-theme`), Endpunkt-Tests über
  `StatusWebApplicationFactory`; E2E-Screenshots als visueller Nachweis.

## 4. Abläufe

- **Light/Dark**: ausschließlich über die bestehende Token-Struktur —
  `:root`-Palette (Light) + `DarkThemeVars` + `data-theme`-Attribut aus
  `ThemePreference` (Auto via `prefers-color-scheme`, Override per
  `POST /profile/theme`). Kein zweites CSS-System, keine Inline-Farbwerte.
- **Kein JavaScript**: Dropdown-Nav nur, wenn CSS-only (`:hover`,
  `:focus-within`) sauber möglich, sonst flache Links; Pflicht-Checkboxen via
  HTML-`required` + server-seitiger Validierung; Icons optional als Inline-SVG
  oder Text-Chips (kein Icon-Font/CDN — kein externer Ressourcen-Bezug).
- **Post/Redirect/Get** und Antiforgery-Verhalten bleiben unverändert
  (Ist-Endpunkte, `StatusServerCookieEvents.RedirectToLogin`,
  Formular-abgelaufen-Seite).
- **Meta-Refresh** auf der Status-Übersicht bleibt (`Page:RefreshSeconds`);
  „Aktualisieren"-Elemente sind einfache Links auf dieselbe Route.

## 5. Konfiguration

- **Keine neuen Einstellungen** im Basisumfang. `Page:RefreshSeconds`,
  Theme-Verhalten (#489), Update-Einstellungen und Sitzungsdauer sind
  bestehende Konfiguration und bleiben unverändert.
- Falls die Gap-Analyse neue Anzeigedaten erfordert (OF-1/OF-2/OF-5), ist die
  Auswirkung auf Contracts/App-Seite **vor** Umsetzung mit dem Anwender zu
  entscheiden — dann ggf. doch eigene Anforderung/Teilprojekt.

## 6. Akzeptanzkriterien

- Alle **15 Stitch-Ansichten** sind in den Composer-Klassen im „Precision
  Operations"-Design umgesetzt — jeweils **Light und Dark** via Token/`data-
  theme`; Screenshots der echten gerenderten Seiten (E2E/Test-App) als
  Nachweis, vergleichbar zu den `.composite.png`-Referenzen.
- Die Status-Übersicht zeigt die Sections **„Aktuelle Aufgaben"** und **„Letzte
  SCM-Ereignisse"** befüllt aus `StatusSnapshotWorkItem`/`StatusSnapshotScmEvent`
  (inkl. Issue-/PR-Chips, Run-/Status-Pills, Heartbeat, Instanzbezug) sowie die
  Instanzkarten mit den verfügbaren Feldern (Version, letzter Kontakt,
  laufende Automatisierungen, Stale-Warnung).
- **Bestehendes Verhalten bleibt erhalten**: Registrierungs-Weiterleitung bei
  null Benutzerkonten (kein Registrierungs-Link), Letzter-Admin-Schutz
  (deaktivierte Aktionen), Token-Einmal-Klartext (Single-Use-Anzeige),
  verwaiste Installationssperre mit Reset, Downtime-Bestätigung vor Update,
  Update-Installations-Seite ohne Redirect, anonyme Fehlerseiten ohne Nav,
  Post/Redirect/Get + Antiforgery, Meta-Refresh, `/status.json`.
- Kein JavaScript und keine externen Ressourcen (Fonts/CDN) im ausgelieferten
  HTML; alle Interaktionen über Links/POST-Formulare; destruktive Aktionen
  weiterhin über Bestätigungs-Zwischenseiten.
- `dotnet build` sauber; StatusServer-Tests (gerendertes HTML + Endpunkte)
  grün; `dotnet format … --verify-no-changes` ohne Befund.
- Screenshots/Bilder der umgesetzten Ansichten werden im Issue #500 als
  Kommentar zur Abnahme bereitgestellt (Abnahme per Kommentardiskussion,
  **[belegt: Anwender-Entscheidung]**).

## 7. Explizite Nicht-Ziele

- **Keine Änderungen** an App-Instanz-Registrierung/Relay, Token-Erzeugungs- und
  Hash-Logik, Update-Mechanik selbst, Session-/Auth-Mechanik — nur deren
  **Darstellung**.
- **Kein JavaScript-Framework-/SPA-Umbau**, kein Tailwind, kein Icon-Font-CDN,
  kein Blazor.
- **Der frühere manuelle Entwurf** `docs/design/status-webseite/` wird **nicht**
  umgesetzt (vom Anwender verworfen; Stitch-Entwurf ist bestätigt).
- Keine neuen Backend-Funktionen aus dem Entwurf ohne expliziten Beschluss:
  Benutzer-Bearbeiten/Entsperren, Token-Gültigkeitsdauer/Scopes, 2FA,
  Audit-Event-Anzeige, Batch-Export, Workflow-Run-Anzeige.
- Keine Erweiterung der Contracts/App-Snapshot-Lieferung im Basisumfang
  (Betrifft OF-1/OF-2/OF-5 — nur nach Anwender-Entscheid).
- Kein Registrierungs-Link auf `/login`.

## 8. Offene Fragen (echte Unklarheiten aus der Gap-Analyse)

1. **OF-1 — Instanzkarten-Felder ohne Datenquelle:** Host, Betriebssystem, PID,
   Commit-Hash, Laufzeit/Uptime, „Latenz Cluster" und „PROD"-Chip zeigt der
   Entwurf, `StatusSnapshot` liefert sie nicht. Optionen: (a) weglassen
   **[Annahme-Standard]**, (b) Contract um Anzeigefelder erweitern (App-Seite
   muss sie liefern — größerer Eingriff), (c) teilweise aus statischen
   Server-Daten (nicht sinnvoll möglich).
2. **OF-2 — Aufgaben-ID:** Der Entwurf zeigt `#TSK-####`; `StatusSnapshotWorkItem`
   hat **kein** Id-Feld. Optionen: (a) Spalte weglassen bzw. Issue-Nummer als
   primäre Referenz nutzen **[Annahme-Standard]**, (b) Contract um Task-Id
   erweitern.
3. **OF-3 — Filter/Suche in „Aktuelle Aufgaben":** Stitch zeigt Such-/
   Filter-Inputs. Ohne JS nur als GET-Query-Filter umsetzbar — gewünscht oder
   Nicht-Ziel? **[Annahme-Standard: Nicht-Ziel]**
4. **OF-4 — Offene Pull Requests:** Ist-Section `Offene Pull Requests (n)` hat
   im Entwurf keine dedizierte Section (nur PR-Chips an Aufgaben). Optionen:
   (a) als eigene GitHub-Untersection im neuen Stil beibehalten
   **[Annahme-Standard — kein Informationsverlust]**, (b) entfallen lassen.
5. **OF-5 — GitHub-Extras:** Workflow-Runs, Branch-/Tag-Zähler, Rate-Limit-
   Reset-Zeit haben keine Quelle in `GitHubRepositoryStatus`. Weglassen
   **[Annahme-Standard]** oder `GitHubStatusService` erweitern?
6. **OF-6 — Entwurfs-Aktionen ohne Backend:** Benutzer-Bearbeiten, Sofort-
   Entsperren, Token-Scopes/-Laufzeit, „Konto/Token pausieren" als
   Alternativ-Aktion: ausschließlich Ist-Aktionen darstellen
   **[Annahme-Standard]**, kleinere Erweiterungen (z. B. Deaktivieren-Link auf
   der Lösch-Seite) sind zulässig, solange ein Ist-Endpunkt existiert.
7. **OF-7 — Fehlende HTML-Referenzen:** `status.html` fehlt und `login.html`
   ist leer — für diese beiden Ansichten stehen nur die PNGs (Light/Dark/
   Composite) zur Verfügung; Umsetzung nach PNG + Design-System
   **[Annahme: ausreichend, da Sektionen durch `status-aufgaben`/`status-leer`
   abgedeckt sind]**.
