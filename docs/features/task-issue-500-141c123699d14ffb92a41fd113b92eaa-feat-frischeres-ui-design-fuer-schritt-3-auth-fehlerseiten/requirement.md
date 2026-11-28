# Anforderung — Entwicklungsschritt 3: Auth- und Fehlerseiten im „Precision Operations"-Design

Quelle: `docs/projects/task-issue-500-...-feat-frischeres-ui-design-fuer/project-plan.md`, Schritt 3
(Issue #500, Draft-PR #510). Schritte 1 (Design-System/Gerüst) und 2 (Status-Übersicht) sind gemergt.

## Ziel

Die anonymen und benutzerbezogenen Auth-Seiten des StatusServers werden auf den
genehmigten Stitch-Entwurf (`docs/design/status-webseite-stitch/`) umgebaut —
rein server-seitig gerendertes HTML, ohne JavaScript, ohne externe Ressourcen,
ausschließlich auf den Theme-Tokens aus Schritt 1.

## Umfang (fünf Ansichten)

1. **Login** (`GET/POST /login`): zentrierte Karte mit Produkt-Signet
   (Referenz `login.png` + Design-System; `login.html` ist leer — OF-7).
   Fehlermeldung oberhalb des Formulars. **Kein** Registrierungs-Link.
2. **Registrierung** (`GET/POST /register`, nur im Setup-Modus):
   Ersteinrichtungs-Karte mit Hinweis-Block (Referenz `register.*`).
   Kein Passwort-Stärke-Meter, keine Sichtbarkeits-Toggles (JS-frei, OF-6/OF-7).
3. **Profil** (`GET /profile`, angemeldet): Karte „Kontoinformation"
   (Benutzername + Rollen-Badge), Farbschema-Auswahl als Optionskarten
   (radio-basiert, ohne JS; POST `/profile/theme` unverändert) und
   Passwort-ändern-Karte (Referenz `profil.*`). Keine Felder ohne Datenquelle
   (kein „Erstellt", „Letzte Anmeldung", 2FA, IP, Stärke-Meter).
4. **Zugriff verweigert** (`GET /access-denied`): 403-Block plus
   Sicherheitsdiagnose-Karte (angemeldeter Benutzer, aktuelle Berechtigung,
   erforderliche Rolle) — nur wenn `PageUserContext` vorhanden; anonyme
   Variante ohne benutzerbezogene Felder. Link „Zur Status-Übersicht"
   (Referenz `zugriff-verweigert.*`).
5. **Formular abgelaufen** (Antiforgery-400): Erklärungskarte mit
   Aktions-Links (Referenz `formular-abgelaufen.*`).

## Invarianten / Leitplanken

- Alle Formulare, Feldnamen, Actions und Antiforgery-Felder unverändert;
  gleiche Fehlertexte und Auslöser.
- Registrierungs-Redirect bei null Konten bleibt; kein Registrierungs-Link auf Login.
- Anonyme Seiten (Login, Register, Formular-abgelaufen): weiter
  `data-theme="auto"` und anonyme Shell ohne Navigation.
- Profil/Fehlerseiten mit `user.Theme`; Zugriff-verweigert mit `user?.Theme ?? Auto`.
- Theme-Optionskarten funktionieren ohne JS (radio-inputs);
  Persistenz via `POST /profile/theme` unverändert.
- Keine Literal-Farben außerhalb der Token-Variablen, keine `style=`-Attribute,
  kein JavaScript, keine externen Ressourcen (auch keine Icon-Fonts —
  Icons nur als Inline-SVG wie das bestehende Signet).
- Wörtliche-Markup-Tests werden fachlich korrekt mitgezogen; neue Assertions
  für Optionskarten, Diagnose-Karte und Karten-Layout.
- `SetupAndAuthTests` und `ProfileTests` bleiben grün (ggf. angepasste
  Markup-Assertions für radio statt select).

## E2E-Nachweis

HTML-Dumps von login, register (Ersteinrichtung), profil, zugriff-verweigert
und formular-abgelaufen in Light **und** Dark unter
`docs/projects/.../e2e-artifacts/` plus PNG-Screenshots (headless Chrome),
jede PNG einzeln sichtgeprüft.

## Abgrenzung

- Keine neuen Routen, keine Contract-/Endpunkt-Änderungen.
- Kein Merge/Push/PR — nur Commit(s) auf dem Schritt-Branch, kein Closing-Keyword.
