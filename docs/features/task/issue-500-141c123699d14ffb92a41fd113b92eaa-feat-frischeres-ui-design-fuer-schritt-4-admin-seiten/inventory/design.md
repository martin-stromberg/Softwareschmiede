# Design-Referenz und vorhandene CSS-Bausteine

## Stitch-Referenz (`docs/design/status-webseite-stitch/`)

| Ansicht | Dateien | Zentrale Entwurfs-Elemente |
|---------|---------|----------------------------|
| `admin-benutzer` | `.html`, `.png`, `.dark.png`, `.composite.png` | Breadcrumb, Kennzahlen-Zeile (registriert/aktiv/gesperrt/inaktiv) im Kopf, Tabelle mit Avatar-Initialen, Rollen-Badge, Status-Pillen, Letzter-Admin-Hinweiszeile, Anlegen-Karte mit Rollen-Optionskarten |
| `admin-benutzer-loeschen` | `.html`, `.png`, `.dark.png` | Zentrierte Danger-Karte mit rotem Kopfband, Icon-Badge, Profilkarte (Name/Rolle/Status), Konsequenz-Callout, Abbrechen + „Endgültig löschen", Alternative „stattdessen deaktivieren" |
| `admin-tokens` | `.html`, `.png`, `.dark.png` | Kennzahlen (registriert/aktiv/widerrufen), Einmal-Klartext-Karte mit Secret-Box, Tabelle, Anlegen-Karte |
| `admin-tokens-leer` | `.html`, `.png`, `.dark.png` | Geführter Leer-Zustand (Erklärkarte + `/relay`-Endpunkt-Info + Tipps) neben Anlegen-Formular |
| `admin-token-widerrufen` | `.html`, `.png`, `.dark.png` | Danger-Karte, Metadaten-Karte, Konsequenz-Callout (HTTP 401), **Pflicht-Checkbox**, Abbrechen + „Token unwiderruflich widerrufen" |
| `admin-einstellungen` | `.html`, `.png`, `.dark.png` | Kopfzeile mit Sitzungs-Status „Aktiv (60 Min)", Sitzungs-Karte, Update-Karte mit Versions-/Status-Blöcken, Warnkarte verwaiste Sperre mit Reset, Downtime-Checkbox, Install-Button |
| `admin-update-installation` | `.html`, `.png`, `.dark.png` | Zentrierte Status-Karte: Erfolgs-Icon, „Update wird installiert", Fortschritts-/Hinweisbereich, Protokoll-Hinweis, Link zurück zu Einstellungen |

Entwurfs-Elemente **ohne** Datenquelle/Endpunkt (werden per OF-1..OF-7 weggelassen): Material-Icons/Icon-Fonts, Avatar-Initialen, „Letzte Anmeldung", „Kurzbeschreibung", Filter/Suche, Batch-Export, 2FA, Sperr-Banner, „Bearbeiten", Gültigkeitsdauer/Scopes, Versions-Sprung `v2.4.1 → v2.4.2`, Fortschrittsbalken, Audit-/TLS-Meta-Fußzeilen, JS-Schließ-/Kopier-Buttons, Passwort-Sichtbar-Toggle, SEC-Referenz-Chips (Referenz-Codes nur, wo schon eingeführt wie `SEC-POL-RBAC-04`-Stil — optional).

## Vorhandene CSS-Bausteine (`PageShell.Css`/`NavCss`)

- Karten: `section` (Basis-Karte), `section.auth-card`, `section.error-card` (zentriert, `error-icon`, `err-num`), `.note`, `.diag`/`.diag-head`/`.diag-row`/`.diag-pill`
- Formulare: `form label`, `input[text|password|number]`, `select`, `form button`, `button.danger`, `form.inline`, `a.action-link`(+`.danger`), `label.opt-card` in `.opt-grid` (radio-gesteuert, `:has(:checked)`-Highlight)
- Badges/Chips: `.pill` (`.done`/`.err`/`.pause`/`.wait`), `.chip` (`.ref`/`.type`/`.ok`/`.err`/`.wait`), `.role-chip` (`.admin`/`.watcher`), `.chip-tag`
- Sonstiges: `.msg`/`.err`, `.token-once`, `.empty`, `.kv-grid`/`.kv`/`.kv-label`/`.kv-value`, `.actions`, `a.btn`(+`.secondary`), `table`, `.muted`

## Stilvorbilder aus `StatusPageComposer.Css` (Schritt 2, nicht geteilt)

`.badge`(+`.dot`, `.online`/`.offline`/`.stale`), `.count-chip`, `.card-warn`, `.err-card`, `.onboard`/`.steps`/`.step`, `.table-foot`, `.meta-line`, `.page-sub` — geeignete Muster für Kennzahlen-Zeilen, Warn-/Error-Karten und geführte Leer-Zustände; für den Admin-Bereich in `PageShell.Css` als Token-basierte Blöcke nachzuziehen.

## Harte Layout-Regeln (aus Anforderung/Projektplan)

Token-CSS (Custom Properties), keine Literal-Hexfarben außerhalb der Variablen, keine `style=`-Attribute, kein JavaScript, keine externen Ressourcen, alle Texte deutsch, XSS-Escaping via `PageShell.E`.
