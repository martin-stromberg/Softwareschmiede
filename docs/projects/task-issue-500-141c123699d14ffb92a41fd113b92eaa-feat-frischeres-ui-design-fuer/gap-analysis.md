# Gap-Analyse — Stitch-Entwurf „Precision Operations" ↔ Ist-Stand StatusServer

Basis: `requirement.md` (Abschnitt 2) und `inventory.md` (inkl. Feature-Inventory-
Details unter `docs/features/task-issue-500-…/inventory/`). Design-Vorlage:
`docs/design/status-webseite-stitch/` (15 Ansichten, Light + Dark).

**Getroffene Entscheidungen zu den offenen Fragen OF-1..OF-7** (Projektleiter,
bestätigt; fließen hier und im Projektplan ein):

- **OF-1:** Instanzkarten-Felder ohne Datenquelle (Host, OS, PID, Commit-Hash,
  Laufzeit, Latenz, PROD-Chip) **weglassen**; nur rendern, was `StatusSnapshot`
  liefert (`AppVersion`, `RunningAutomationsCount` dürfen neu einfließen).
- **OF-2:** **Keine** TSK-ID-Spalte; Issue-/PR-Referenzen sind die
  Primär-Referenz.
- **OF-3:** Filter/Suche in „Aktuelle Aufgaben" ist **Nicht-Ziel**.
- **OF-4:** Ist-Section „Offene Pull Requests" als eigene GitHub-Untersection
  im neuen Stil **beibehalten** (kein Informationsverlust).
- **OF-5:** GitHub-Extras ohne Quelle (Workflow-Runs, Rate-Limit-Reset,
  Branch-/Tag-Zähler) **weglassen**.
- **OF-6:** Nur **Ist-Aktionen** darstellen; kleinere Ergänzungen nur, wenn ein
  Ist-Endpunkt existiert.
- **OF-7:** `status` (kein HTML-Export) und `login` (leerer HTML-Export) werden
  nach **PNG + Design-System** umgesetzt.

**Legende „Gap":**

- **neu gestalten** — Ist-Funktionalität/-Datenquelle vorhanden, Darstellung wird
  auf den Entwurf umgebaut.
- **fehlt (darstellen)** — im Ist nicht gerendert, aber aus vorhandener
  Datenquelle befüllbar.
- **wegfallen** — Entwurfs-Element ohne Datenquelle bzw. ohne Ist-Endpunkt;
  wird nicht umgesetzt (kein Funktionsverlust).
- **unverändert** — Verhalten/Semantik bleibt; nur optisch vom neuen Gerüst
  mitformatiert.

Composer-Kürzel: `PageShell` = `server/Softwareschmiede.StatusServer/Pages/PageShell.cs`,
`Status` = `Status/StatusPageComposer.cs`, `Auth` = `Pages/AuthPagesComposer.cs`,
`Admin` = `Pages/AdminPagesComposer.cs`.

## 1. Gemeinsames Gerüst (alle angemeldeten Ansichten)

| Stitch-Funktionalität | Ist-Stand (Composer / Datenquelle) | Gap | Resultierende Anforderung |
|---|---|---|---|
| Fixe Kopfzeile mit Produkt-Signet „Softwareschmiede Status" | `PageShell.AppendHeader` → `header.top` (dunkle Titelzeile, `h1`); CSS `PageShell.Css`/`NavCss` | neu gestalten | Kopfzeile im „Precision Operations"-Layout (Signet links, heller Header), konsistent über `PageShell` für alle Seiten |
| Nav: Status, Profil + Administration-Gruppe (Benutzer, Tokens, Einstellungen) | `PageShell.AppendNav` → `nav.topnav`; Admin-Links nur bei `PageUserContext.IsAdmin`, flach | neu gestalten | Admin-Links als gruppierte „Administration"-Einheit; Dropdown nur CSS-only (`:hover`/`:focus-within`), sonst flache Links; Zielrouten unverändert |
| Benutzer-Kontext rechts: Anzeigename + Rollen-Badge | `nav-user` span: UserName, bei Admin „ · Administration"; Überwacher ohne Rollenzusatz | neu gestalten | Anzeigename + Rollen-Badge für **beide** Rollen (Administrator/Überwacher), Quelle `PageUserContext` |
| Abmelden | `form.nav-logout` → `POST /logout` + Antiforgery-Hidden | unverändert | Bleibt POST-Formular-Button (Stitch-Link-Optik wird als Button umgesetzt), kein GET |
| Breadcrumb-/Kontextzeile auf Unterseiten | fehlt | fehlt (darstellen) | Reine visuelle Kontextzeile (z. B. „Softwareschmiede / Administration / Token-Verwaltung"); keine neue Navigationslogik |
| Fuß-/Meta-Zeile „Aktualisiert vor …" + „Aktualisieren" | `EndPage`-Footer „softwareschmiede-status · server-gerendert"; Status-Seite: `.meta-line` (Stand, Intervall, `/status.json`-Link) | neu gestalten | Meta-Zeile je Seite mit Aktualisierungs-Hinweis und einfachem GET-Reload-Link; Produkt-Fußzeile bleibt |
| Badge-/Chip-System (Status, Referenz-Chips `#500`/`PR #510`, Rollen, Art/Typ) | Token-Familien `--ok-*`, `--err-*`, `--warn-*`, `--pause-*`, `--badge-*`, `--pill-*`, `--src-*`; Klassen `.pill`, `.badge`, `.inst`, `.src`, `.msg` | neu gestalten | Chip-/Badge-System des Entwurfs auf Token-Basis; Palette auf „Precision Operations" (Primary `#2563EB`) umstellen, bestehende Token-Namen rückwärtskompatibel behalten bzw. sauber mappen |

## 2. Status-Übersicht `/` (Screens `status`, `status-aufgaben`, `status-leer`)

| Stitch-Funktionalität | Ist-Stand (Composer / Datenquelle) | Gap | Resultierende Anforderung |
|---|---|---|---|
| Gesamtstatus in Kopfzeile („online" / „teilweise veraltet" / „offline" / „Keine Daten") | `Status.RenderHeader`: `.badge online\|offline\|stale`, Semantik aus `instances`/`Connected`/`IsStale` | neu gestalten | Gleiche Zustandslogik im neuen Badge-Design; „Keine Daten" = bisheriger „keine Instanz"-Fall |
| Instanzkarten je App-Instanz | Kein Karten-Layout: nur `.inst on-dark`-Tag im Header + `.inst`-Tag je Section; Daten `InstanceSnapshotView` | neu gestalten | Karte je Instanz: Instanzname, Status-Chip (Online/Veraltet aus `Connected`/`IsStale`), Version (`StatusSnapshot.AppVersion` — heute ungerendert), Letzter Kontakt (`LastSeenUtc`), aktive Automatisierungen (`RunningAutomationsCount` — heute ungerendert), Stale-/Offline-Warnzeile in der Karte (heute `.stale-note`) |
| Karten-Felder Host, OS, PID, Commit-Hash, Laufzeit, „Latenz Cluster", PROD-Chip | `StatusSnapshot` liefert sie nicht | wegfallen (OF-1) | Nicht darstellen; Karte enthält nur Felder mit Datenquelle |
| Section „Aktuelle Aufgaben" — datendichte Tabelle über **alle** Instanzen | Sections „Laufende Aufgaben (n)" + „Wartet auf Anwender (n)" **je Instanz**; `RenderWorkItemRow`, `RunPill` | neu gestalten | Eine Tabelle über alle Instanzen; Spalten: Referenz (Issue-`#n` verlinkt `IssueUrl`, sonst Titel), Status (`Status`), Substatus (`RunStatus` inkl. „pausiert bis {t}" aus `PausedUntilUtc`), Art/Zweck (`Kind` + `Purpose` — `Purpose` heute ungerendert), Instanz (Besitzer-`InstanceName`), Repository (`RepositoryName`), Issue-/PR-Chips (`PullRequests`: `Number`/`Url`, optional `Title`/`Status` — heute ungerendert), Letzter Heartbeat (`LastHeartbeatUtc`); `RunPill`-Mapping unverändert |
| TSK-ID-Spalte `#TSK-####` | `StatusSnapshotWorkItem` hat kein Id-Feld | wegfallen (OF-2) | Keine ID-Spalte; Issue-/PR-Referenz ist Primär-Referenz |
| Filter-/Suchfeld in der Aufgaben-Tabelle | ohne JS nicht sinnvoll umsetzbar | wegfallen (OF-3) | Nicht-Ziel |
| Feed „Letzte SCM-Ereignisse" über alle Instanzen | Section „Letzte SCM-Ereignisse (n)" je Instanz; `RenderScmEventRow`, `ScmStatusPill` | neu gestalten | Feed-Layout: Status-Badge (Mapping unverändert), Referenz-Chip verlinkt (`ReferenceDisplay` → `Url`; enthält Typ im Text, z. B. „IssueComment #478"), Diagnose `Reason`, Zeit `ReceivedUtc`, Quell-Instanz |
| Geführter Leer-Zustand mit 3-Schritte-Onboarding | `.stale-note`-Hinweis (Remote-Übersicht in den App-Einstellungen) + `.empty`-Section „Keine App-Instanz …" | neu gestalten | Onboarding-Karte mit drei Schritten (Token erstellen → Token in der App-Instanz hinterlegen → Verbindung prüfen) und Link auf `/admin/tokens`; fachlich deckungsgleich zum Ist-Hinweis |
| GitHub-Bereich: Releases (Tag, Name, Datum, „Auf GitHub ansehen") | `RenderGitHubRepository`: Releases-Tabelle aus `GitHubRepositoryStatus.Releases` | neu gestalten | Releases-Liste im Entwurfs-Layout, externe Links weiterhin nur http/https (`IsSafeHttpUrl`) |
| GitHub-Bereich: Offene Pull Requests | `Offene Pull Requests (n)`-Tabelle aus `OpenPullRequests` | neu gestalten | Als eigene Untersection im GitHub-Bereich beibehalten (OF-4) |
| GitHub-Bereich: Workflow-Runs, Rate-Limit/Reset-Zeit, Branch-/Tag-Zähler | `GitHubRepositoryStatus` ohne diese Felder | wegfallen (OF-5) | Nicht darstellen |
| GitHub-Fehlerkarte „Abruf fehlgeschlagen" + „Erneut prüfen" | `.stale-note` mit `Error`/`ErrorUtc`; Section wird mit Altdaten gerendert | neu gestalten | Error-Card mit Fehlertext/-zeit und Reload-Link („Erneut prüfen" = GET-Reload) |
| Meta-Refresh + `/status.json`-Verweis | `<meta http-equiv="refresh">` (`Page:RefreshSeconds`, 15 s), `.meta-line` | unverändert | Beibehalten |
| Read-only-Seite (keine Buttons außer Abmelden) | Test-Assertion `Render_OnlineInstance_ContainsAllSectionsAndNoButtons` | unverändert | Weiterhin keine `<form>`/`<button>` im Inhaltsbereich der Status-Seite |

## 3. Login `/login` (Screen `login`)

| Stitch-Funktionalität | Ist-Stand (Composer / Datenquelle) | Gap | Resultierende Anforderung |
|---|---|---|---|
| Zentrierte Karte: Produkt-Signet, Benutzername + Passwort, Anmelden-Button | `Auth.RenderLogin`: `<section>` mit Form (`POST /login`, Antiforgery), Felder `username`/`password` | neu gestalten | Karten-Layout nach `login.png` + Design-System (`login.html` ist leer — OF-7); Felder/Action unverändert |
| Fehlermeldung über dem Formular | `.msg err` (falsche Zugangsdaten, gesperrt mit Dauer, deaktiviert) | neu gestalten | Fehlerbox im neuen Stil, gleiche Texte/Trigger |
| (kein Registrierungs-Link) | Ist hat keinen — Anwender-Entscheidung | unverändert | Kein Registrierungs-Link; Ersteinrichtung weiter über Redirect auf `/register` |

## 4. Registrierung `/register` (Screen `register`)

| Stitch-Funktionalität | Ist-Stand (Composer / Datenquelle) | Gap | Resultierende Anforderung |
|---|---|---|---|
| Ersteinrichtungs-Karte: Benutzername, Passwort ×2, Passwort-Hinweis | `Auth.RenderRegister`: Form mit `username` (+`pattern`/`title`-Zeichensatz-Hinweis), `password` (`minlength=8`), `confirmPassword` | neu gestalten | Felder, Hinweise und Action unverändert im Entwurfs-Layout |
| Hinweis-Block „nur erreichbar, solange kein Administratorkonto existiert" | `.muted`-Erklärtext (schließt sich danach dauerhaft) | neu gestalten | Hinweis-Block im neuen Stil, Ist-Text übernehmen |
| Anonyme Seite ohne Nav | `data-theme="auto"`, keine `nav.topnav` | unverändert | Beibehalten |

## 5. Profil `/profile` (Screen `profil`)

| Stitch-Funktionalität | Ist-Stand (Composer / Datenquelle) | Gap | Resultierende Anforderung |
|---|---|---|---|
| Kontoinformation-Karte (Name, Rolle als Badge; Erstellt / Letzte Anmeldung) | `Auth.RenderProfile`: „Angemeldet als {UserName} · Stufe {DisplayName}"; `PageUserContext` liefert nur `UserName`/`IsAdmin`/`Theme` | neu gestalten | Karte mit Benutzername + Rollen-Badge; „Erstellt"/„Letzte Anmeldung" **weglassen** — keine Datenquelle in `PageUserContext`/Render-Signatur (OF-1-Prinzip) |
| Farbschema-Auswahl als Optionskarten (Automatisch/Hell/Dunkel) | `<select name="theme">` (auto/light/dark, `selected`) → `POST /profile/theme` | neu gestalten | Optionskarten via `input type="radio"` (ohne JS wählbar), Endpunkt und `ThemePreference`-Werte unverändert |
| Passwort-ändern-Karte (aktuell/neu/wiederholen + Richtlinie) | Form `POST /profile/password` (3 Felder, `minlength=8`) | neu gestalten | Felder/Action unverändert; Erfolgs-/Fehlermeldungen (`?msg=`) im neuen `.msg`-Stil |
| 2FA/TOTP-Hinweis, Passwortstärke-Meter, Audit-IDs | keine Quelle, kein Endpunkt | wegfallen | Nicht darstellen |

## 6. Benutzerverwaltung `/admin/users` (Screens `admin-benutzer`, `admin-benutzer-loeschen`)

| Stitch-Funktionalität | Ist-Stand (Composer / Datenquelle) | Gap | Resultierende Anforderung |
|---|---|---|---|
| Kennzahlen registriert/aktiv/gesperrt/deaktiviert | Nicht gerendert; aus `UserAdminListItem` ableitbar (`IsDeactivated`, `IsLockedOut`) | fehlt (darstellen) | Zähler-Kartenzeile aus der bereits geladenen Benutzerliste ableiten (keine neue Datenquelle) |
| Tabelle „Autorisierte Benutzer" | `Admin.RenderUserList`/`RenderUserRow`: Benutzername, Stufe, Status-Pillen, Aktionszelle | neu gestalten | Tabelle im Entwurfs-Layout: Benutzername, Rolle als Badge, Status (aktiv / gesperrt bis {t} / deaktiviert), Aktionen; „Letzte Anmeldung" und „Kurzbeschreibung" ohne Quelle in `UserAdminListItem` → weglassen |
| Aktionen: Stufenwechsel, Aktivieren/Deaktivieren, Entsperren, Löschen | 4 Inline-POST-Formulare (`…/role`, `…/activate`, `…/deactivate`, `…/unlock`) + Lösch-Link `…/delete` | neu gestalten | Alle vier Ist-Aktionen als Icon-/Text-Buttons im neuen Stil; Mechanik (POST + Antiforgery bzw. GET-Bestätigungsseite) unverändert |
| Entwurfs-Aktionen „Bearbeiten", „Sofort entsperren", Batch-Export, 2FA-Erzwingung, Sperr-Banner | „Sofort entsperren" ≙ Ist-Endpunkt `POST …/unlock`; Rest ohne Endpunkt | teils wegfallen (OF-6) | Entsperren als bestehende Unlock-Aktion darstellen; Bearbeiten/Export/2FA/Banner-Entsperrung ohne Endpunkt weglassen |
| Letzter-Admin-Schutz | `pill pause` „letzter Admin", `disabled`-Buttons + Tooltip | neu gestalten | Pill, deaktivierte Aktionen mit Tooltip **und** Hinweiszeile des Entwurfs; Schutzlogik unverändert |
| Bestätigungsseite „Benutzer löschen": Profilkarte + Konsequenz-Hinweis + Alternativ-Aktion | `Admin.RenderUserDeleteConfirm`: `h1` + Warnung (unwiderruflich) + POST + Abbrechen | neu gestalten | Profilkarte des Ziel-Benutzers (Name, Rolle, Status — aus `targetUserId`/Aufrufkontext), Konsequenz-Hinweis, Abbrechen-Link, Danger-Button; optionaler „stattdessen deaktivieren"-Link erlaubt (Endpunkt `POST …/deactivate` existiert) |
| Anlegen-Formular: Rolle als Optionskarten, Passwort + Wiederholung | `POST /admin/users` bindet `username`, `password`, `role` (Select) | neu gestalten | Rolle als Optionskarten/Radios; **Passwort-Wiederholung weglassen** — `PostUser` bindet kein `confirmPassword`, ohne Validierung irreführend (OF-6) |

## 7. Token-Verwaltung `/admin/tokens` (Screens `admin-tokens`, `admin-tokens-leer`, `admin-token-widerrufen`)

| Stitch-Funktionalität | Ist-Stand (Composer / Datenquelle) | Gap | Resultierende Anforderung |
|---|---|---|---|
| Einmal-Klartext-Karte „Einmalig sichtbar — jetzt kopieren" | `.token-once`-Block via `?created={key}` + `RelayTokenPlaintextStore.Take` (Single-Use) | neu gestalten | Prominente Erfolgs-/Warnkarte; Single-Use-Verhalten und Text unverändert |
| Kennzahlen registriert/aktiv/widerrufen | Nicht gerendert; aus Token-Liste ableitbar (`RevokedUtc`) | fehlt (darstellen) | Zähler aus Listendaten ableiten |
| Token-Tabelle (Bezeichnung, Erstellt, Zuletzt verwendet, Status, Widerrufen) | `Admin.RenderTokenList`: Bezeichnung, `CreatedUtc`, Status-Pillen (gültig / widerrufen {t}), Revoke-Link | neu gestalten | Tabelle im Entwurfs-Layout; „Zuletzt verwendet" **weglassen** — `RelayToken` hat kein `LastUsed`-Feld (OF-1-Prinzip); Aktion „Widerrufen" bleibt Link auf GET-Bestätigungsseite |
| Leer-Zustand: geführte Karte mit direktem Anlegen-Formular | `.empty`-Hinweis („…lehnt alle Verbindungen ab") + Anlegen-Section | neu gestalten | Onboarding-artige Leer-Karte mit Erklärung (`/relay` lehnt ohne Token ab) und Anlegen-Formular |
| Anlegen-Formular: Bezeichnung (+ Gültigkeitsdauer, Scopes) | `POST /admin/tokens` bindet nur `label` (`maxlength=200`) | neu gestalten | Nur Bezeichnung; **Gültigkeitsdauer/Scopes weglassen** (OF-6, kein Endpunkt); Hinweis „einmalig im Klartext, gehasht hinterlegt" übernehmen |
| Bestätigungsseite „Token widerrufen": Metadaten-Karte + Konsequenz + Pflicht-Checkbox | `Admin.RenderTokenRevokeConfirm`: Warnung + POST `…/revoke` + Abbrechen; `PostTokenRevoke` prüft derzeit keine Checkbox | neu gestalten | Metadaten-Karte (Bezeichnung, Status, Erstellt), Konsequenz-Hinweis, Abbrechen, Danger-Button; **`required`-Checkbox übernehmen** — HTML-`required` + serverseitige Prüfung des Checkbox-Felds im bestehenden POST-Endpunkt (kleinste Endpunkt-Anpassung, keine neue Route) |
| CURL-/Endpunkt-Info-Blöcke | nicht gerendert; realer Endpunkt `/relay` bekannt | fehlt (darstellen, optional) | Optionale Info-Karte mit realem Relay-Endpunkt `/relay`, wenn fachlich korrekt |

## 8. Einstellungen `/admin/settings` (Screens `admin-einstellungen`, `admin-update-installation`)

| Stitch-Funktionalität | Ist-Stand (Composer / Datenquelle) | Gap | Resultierende Anforderung |
|---|---|---|---|
| Section „Sitzung" mit Status-Zeile „Aktiv ({n} Min)" | `Admin.RenderSettings`: `POST …/session-duration`, `input number` min 5 max 43200, Hilfetext | neu gestalten | Feld, Grenzen, Hilfetext unverändert; Status-Zeile des Entwurfs ergänzen |
| Update-Bereich: installierte/verfügbare Version, Zustand, letzte Prüfung, letzter Fehler, Protokoll-Pfad | `AppendUpdateSection`: Statustabelle aus `StatusServerUpdateStatus`; `UpdateStateText` als Text, `LastError` als `pill err` | neu gestalten | Gleiche Felder; Zustand als **Status-Badge** (Mapping der `UpdateStateText`-Werte), Fehler als Error-Card/Pill im Entwurfs-Stil |
| Verwaiste Installationssperre (Warnkarte + „Sperre zurücksetzen") | `IsLockStale` → `pill pause` „verwaist" + `POST …/update/lock-reset` | neu gestalten | Warnkarte mit Erklärung und Reset-Button (Endpunkt unverändert) |
| „Wartungsmodus während des Updates"-Checkbox | Ist: Downtime-Bestätigungs-Checkbox `confirmDowntime` (Pflicht, sonst Fehler) | neu gestalten | Checkbox im Entwurfs-Layout mit **Ist-Text** („Downtime bestätigen — Server wird neu gestartet"); Pflicht-Semantik bleibt |
| Aktionen „Jetzt nach Update suchen" / „Update installieren" | `POST …/update/check` + `POST …/update/install` | unverändert | Beibehalten, neue Optik |
| Kanal + Automatisierung + Installationsuhrzeit | `POST …/update` mit `channel`/`mode`/`installTime`-Selects | neu gestalten | Ist-Felder beibehalten (im Entwurf nicht explizit gezeigt) |
| Ergebnisseite „Update wird installiert" (Fortschritts-/Statuskarte, Versions-Sprung) | `Admin.RenderUpdateInstallStarted`: statische Seite ohne Redirect, Erklärung + `updateLogPath` | neu gestalten | Statuskarte + Hinweis aufs Update-Protokoll; Versions-Sprunganzeige **weglassen** — Render-Signatur liefert nur `updateLogPath`, keine Versionsdaten (OF-1-Prinzip); kein Redirect bleibt |

## 9. Fehlerseiten (Screens `zugriff-verweigert`, `formular-abgelaufen`)

| Stitch-Funktionalität | Ist-Stand (Composer / Datenquelle) | Gap | Resultierende Anforderung |
|---|---|---|---|
| 403-Block + Sicherheitsdiagnose-Karte (angemeldeter Benutzer, aktuelle/erforderliche Rolle) + Link „Zur Status-Übersicht" | `Auth.RenderAccessDenied(user?)`: Erklärung + `/`-Link; Nav nur bei Anmeldung | neu gestalten | 403-Block + Diagnose-Karte aus `PageUserContext` (Name, Rolle Überwacher, erforderlich Administrator); anonyme Variante ohne benutzerbezogene Felder; Nav-Verhalten unverändert |
| „Formular abgelaufen": Erklärungskarte + Aktionen | `Auth.RenderFormExpired()`: Erklärung + `/`-Link; `data-theme="auto"`, keine Nav (kann anonym auftreten) | neu gestalten | Erklärungskarte (Ursache: Seite zu lange geöffnet) + Links „Formular neu laden"/„Zur Status-Übersicht"; anonyme Variante ohne Nav/Diagnosefelder bleibt |

## 10. Konsolidierte Weglassungen (gebündelte Gap-Ergebnisse)

Nicht umzusetzende Entwurfs-Elemente ohne Datenquelle/Endpunkt (kein
Funktionsverlust gegenüber Ist):

- Instanzkarten: Host, OS, PID, Commit-Hash, Laufzeit, „Latenz Cluster",
  PROD-Chip (OF-1).
- Aufgaben: TSK-ID-Spalte (OF-2), Filter/Suche (OF-3).
- GitHub: Workflow-Runs, Rate-Limit/Reset, Branch-/Tag-Zähler (OF-5).
- Profil: Erstellt/Letzte Anmeldung, 2FA/TOTP, Passwortstärke-Meter, Audit-IDs.
- Benutzer: Letzte Anmeldung, Kurzbeschreibung, Bearbeiten, Batch-Export,
  2FA-Erzwingung, Sperr-Banner-Entsperraktion, Passwort-Wiederholung im
  Anlegen-Formular (OF-6).
- Tokens: Zuletzt verwendet, Gültigkeitsdauer, Scopes (OF-6).
- Einstellungen: Versions-Sprunganzeige auf der Update-Installations-Seite.

## 11. Ist-Funktionsumfang ohne explizite Entwurfs-Section (beizubehalten)

- „Offene Pull Requests" als GitHub-Untersection (OF-4).
- „Kanal und Automatisierung" + Installationsuhrzeit im Update-Bereich.
- Alle vier Benutzer-Aktions-Endpunkte inkl. Letzter-Admin-Deaktivierung.
- Meta-Refresh, `/status.json`-Link, Post/Redirect/Get + Antiforgery,
  anonyme Fehlerseiten ohne Nav, Update-Installations-Seite ohne Redirect,
  Token-Einmal-Klartext (Single-Use), Registrierungs-Weiterleitung bei null
  Benutzerkonten, Read-only-Status-Seite (keine Form-Buttons im Inhalt).

## 12. Testvertrag-Auswirkungen

35 StatusServer-Tests prüfen wörtliches Markup (vollständige Liste:
`inventory/tests.md` „Für das Redesign relevante Markup-Assertions").
**Erhaltenswerte Assertions** (Funktionsvertrag): `action=`/`href=`-Pfade,
`__RequestVerificationToken`-Felder, `data-theme`, Theme-CSS-Selektoren,
`NotContain("style=")`, Button-Verbot auf `/`, `disabled`-Regex, deutsche
UI-Texte, destruktive Aktionen über GET-Bestätigungsseiten.
**Bewusst anzupassende Assertions** (Layout-Vertrag): konkrete
Klassen-Strings (`badge online`, `inst on-dark`, `count gap-top`,
`action-link danger`, `pill …`, `token-once`), `white-space: nowrap`-
Einschränkung, `msg`-Klassen-Details — jeweils in dem Schritt mitziehen, der
die Ansicht umbaut.
