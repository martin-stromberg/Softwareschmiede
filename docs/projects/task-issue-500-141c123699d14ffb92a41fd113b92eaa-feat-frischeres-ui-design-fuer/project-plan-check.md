# Projektplan-Prüfung — Umsetzung Stitch-Design „Precision Operations" (Issue #500)

Geprüft: `project-plan.md` (4 Entwicklungsschritte) gegen `requirement.md`
(inkl. OF-1..OF-7), `gap-analysis.md` (getroffene OF-Entscheidungen),
`inventory.md` und `docs/design/status-webseite-stitch/README.md` (15 Ansichten).

## Ergebnis

**Status:** Projektplan vollständig

Alle Muss-Anforderungen sind den Schritten 1–4 zugeordnet, alle 15 Ansichten in
Light+Dark abgedeckt (inkl. E2E-HTML-Dump-Nachweis je Schritt), die
Ist-Invarianten sind als explizite Leitplanken bzw. Akzeptanzkriterien
eingearbeitet, die Nicht-Ziele werden eingehalten, die Abhängigkeiten sind
zyklenfrei und verweisen nur auf frühere Schritte, und OF-1..OF-7 sind
entsprechend der Gap-Analyse-Entscheidungen eingearbeitet.

## Abgleich Anforderung ↔ Entwicklungsschritte

| Anforderung (requirement.md) | Schritt | Abgedeckt? | Anmerkung |
|---|---|---|---|
| Gemeinsames Gerüst §2.1: fixe Kopfzeile + Signet | 1 | ja | Akzeptanzkriterium „Kopfzeile und Nav auf allen angemeldeten Seiten" |
| §2.1 Nav Status/Profil + Admin-Gruppe nur bei `IsAdmin`, CSS-only-Dropdown/Fallback flach | 1 | ja | explizit in Schritt 1 + AK |
| §2.1 Benutzer-Kontext: Anzeigename + Rollen-Badge beide Rollen | 1 | ja | „Überwacher erhalten jetzt ebenfalls ein Rollen-Badge" |
| §2.1 Abmelden als POST-Formular (Invariante POST-Logout) | 1 | ja | „bleibt POST-Formular mit Antiforgery-Feld" |
| §2.1 Breadcrumb-/Kontextzeile | 1 | ja | „optionale Breadcrumb-/Kontextzeile" |
| §2.1 Fuß-/Meta-Zeile „Aktualisiert vor" + Reload-Link | 1 | ja | Teil des Gerüsts |
| §2.1 Badge-/Chip-System auf Token-Basis (Primary `#2563EB`, rückwärtskompatibel) | 1 | ja | „Chip-/Badge-System des Entwurfs … auf Token-Basis"; Palette in Vorgehensentscheidung |
| §2.2 Gesamtstatus-Badge (online/teilweise veraltet/offline/keine Daten) | 2 | ja | AK „unveränderte Zustandslogik" |
| §2.2 Instanzkarten (Name, Status-Chip, Version `AppVersion`, `LastSeenUtc`, `RunningAutomationsCount`, Stale-Warnung) | 2 | ja | inkl. AK „nur Felder mit Datenquelle" (OF-1) |
| §2.2 Section „Aktuelle Aufgaben" aus `StatusSnapshotWorkItem` (Status, Substatus inkl. „pausiert bis", Kind/Purpose, Instanz, Repository, Issue-/PR-Chips, Heartbeat; RunPill-Mapping) | 2 | ja | vollständig; Purpose + PR-Title/Status neu dargestellt |
| §2.2 Feed „Letzte SCM-Ereignisse" aus `StatusSnapshotScmEvent` (Badge via `ScmStatusPill`, verlinkter `ReferenceDisplay`-Chip, `Reason`, `ReceivedUtc`, Quell-Instanz, Typ als Text-Chip) | 2 | ja | AK deckt alle Punkte |
| §2.2 Leer-Zustand `status-leer`: 3-Schritte-Onboarding + Link Token-Verwaltung | 2 | ja | AK „Onboarding-Karte inkl. Link auf `/admin/tokens`" |
| §2.2 GitHub-Bereich: Releases, offene PRs (Ist-Section beibehalten, OF-4), Error-Card `Error`/`ErrorUtc` + „Erneut prüfen" | 2 | ja | explizit in AK |
| §2.2 Invarianten Meta-Refresh (`Page:RefreshSeconds`), `/status.json`, Read-only-Seite | 2 | ja | AK „Invarianten" + Button-Verbot |
| §2.3 Login `login`: Karte, Felder, Fehlermeldung, kein Registrierungs-Link; Umsetzung nach `login.png` (leeres HTML, OF-7) | 3 | ja | explizit |
| §2.4 Registrierung `register`: Ersteinrichtungs-Karte + Hinweis-Block; anonym `data-theme="auto"` ohne Nav | 3 | ja | AK: Redirect bei null Konten, `data-theme="auto"`, keine Nav |
| §2.5 Profil `profil`: Kontoinfo (Name + Rollen-Badge), Farbschema-Optionskarten (radio, `POST /profile/theme`), Passwort-ändern-Karte; Weglassungen (Erstellt/Letzte Anmeldung, 2FA, Stärke-Meter) | 3 | ja | AK nennt Optionskarten, Persistenz und die Weglassungen explizit |
| §2.6 Benutzerverwaltung `admin-benutzer`: Kennzahlen, Tabelle Rollen-Badge/Status, alle vier Ist-Aktionen, Anlegen-Formular mit Optionskarten | 4 | ja | Kennzahlen aus Listendaten; Passwort-Wiederholung weggelassen (kein Server-Feld) |
| §2.6 Invariante Letzter-Admin-Schutz (Pill, deaktivierte Aktionen + Tooltip, Hinweiszeile) | 4 | ja | explizites AK |
| §2.6 `admin-benutzer-loeschen`: Profilkarte + Konsequenz-Hinweis + Abbrechen + Danger + optional „stattdessen deaktivieren" | 4 | ja | GET-Zwischenseite bleibt |
| §2.7 `admin-tokens`: Kennzahlen, Tabelle, Anlegen nur Bezeichnung (kein Gültigkeitsdauer/Scopes, OF-6) | 4 | ja | „Zuletzt verwendet" weggelassen (keine Quelle) |
| §2.7 Invariante Token-Einmal-Klartext (Single-Use via `?created=`) als prominente Karte | 4 | ja | explizites AK |
| §2.7 `admin-tokens-leer`: geführte Karte + Anlegen-Formular | 4 | ja | |
| §2.7 `admin-token-widerrufen`: Metadaten-Karte + Konsequenz + Abbrechen + Danger + Pflicht-Checkbox (`required` + serverseitige Prüfung) | 4 | ja | einzige geplante Endpunkt-Anpassung, keine neue Route |
| §2.7 optionale `/relay`-Info-Karte | 4 | ja | als optional geführt |
| §2.8 `admin-einstellungen`: Sitzung (Status-Zeile), Update-Bereich (`UpdateStateText`-Badge, Error-Card, Protokoll-Pfad), Kanal/Automatisierung/Uhrzeit beibehalten, Aktionen + Downtime-Pflicht-Checkbox | 4 | ja | AK „alle Ist-Felder sichtbar" |
| §2.8 Invariante verwaiste Installationssperre (`IsLockStale`) + Reset | 4 | ja | explizites AK |
| §2.8 `admin-update-installation`: statische Seite ohne Redirect, Statuskarte, Protokoll-Hinweis, ohne Versions-Sprunganzeige | 4 | ja | explizites AK |
| §2.9 `zugriff-verweigert`: 403-Block + Sicherheitsdiagnose aus `PageUserContext`, anonyme Variante | 3 | ja | AK deckt beide Varianten |
| §2.9 `formular-abgelaufen`: Erklärungskarte + Aktions-Links; Invariante anonyme Fehlerseiten ohne Nav/`data-theme="auto"` | 3 | ja | AK: anonyme Seiten ohne Nav |
| Invariante Registrierungs-Weiterleitung bei null Konten | 3 | ja | explizites AK |
| Invarianten PRG/Antiforgery, keine neuen Routen | übergreifend | ja | „Ist-Verhalten als invariante Leitplanken" + AK je Schritt |
| Light + Dark für alle 15 Ansichten (Token/`data-theme`) | übergreifend | ja | Gesamtziel + E2E-Dumps Light/Dark je Schritt |
| Nicht-Ziel: kein JS/JS-Framework/Tailwind/Icon-Font-CDN/Blazor, keine externen Ressourcen | übergreifend | ja | AK Schritt 1 + „Keine JS-/Backend-Erweiterungen" |
| Nicht-Ziel: kein Contract-/Snapshot-Umbau | übergreifend | ja | „keine Contract-Änderungen"; Weglassungen OF-1/2/5 |
| Nicht-Ziel: früherer manueller Entwurf wird nicht umgesetzt | übergreifend | ja | Plan setzt ausschließlich den Stitch-Entwurf um |
| Nicht-Ziel: keine neuen Backend-Funktionen (Bearbeiten, Scopes, 2FA, Batch-Export, Workflow-Runs) | 2, 4 | ja | OF-5/OF-6-Weglassungen explizit |
| Betroffene Bereiche §3: `PageShell`, `StatusPageComposer`, `AuthPagesComposer`, `AdminPagesComposer`, `Endpoints` (minimal), Tests, E2E-Nachweise | 1–4 | ja | je Schritt „Betroffene Bereiche" benannt; E2E-Konvention (HTML-Dump, Präzedenz #488) |
| Testbarkeit §6: `dotnet build` + StatusServer-Tests + `dotnet format --verify-no-changes` | übergreifend | ja | „Tests parallel mitziehen" inkl. `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` |

## OF-1..OF-7-Entscheidungen

| OF | Entscheidung (gap-analysis.md) | Eingearbeitet? |
|---|---|---|
| OF-1 Instanzkarten-Felder ohne Quelle weglassen | weglassen | ja — Schritt 2 AK („Felder ohne Quelle … erscheinen nicht") |
| OF-2 keine TSK-ID-Spalte | weglassen | ja — Schritt 2 AK |
| OF-3 Filter/Suche Nicht-Ziel | Nicht-Ziel | ja — Schritt 2 AK („kein Filter/Suchfeld") |
| OF-4 „Offene Pull Requests" als Untersection beibehalten | beibehalten | ja — Schritt 2 AK |
| OF-5 GitHub-Extras ohne Quelle weglassen | weglassen | ja — Schritt 2 AK |
| OF-6 nur Ist-Aktionen; Ergänzungen nur mit Ist-Endpunkt | Ist-Aktionen | ja — Schritt 4 (Anlegen-Formulare, Weglassungen, Deaktivieren-Link erlaubt) |
| OF-7 `status`/`login` nach PNG + Design-System | PNG-Basis | ja — Schritt 2 (status.html-Ersatz) und Schritt 3 (login.png) |

## Abhängigkeitsprüfung

- Schritt 1: keine Abhängigkeiten (Fundament).
- Schritte 2, 3 und 4: jeweils Abhängigkeit „1" — verweisen ausschließlich auf
  den früheren Schritt 1 (Gerüst/Tokens). Keine Querabhängigkeiten zwischen
  2/3/4, keine Referenz auf spätere Schritte → zyklenfrei, topologisch
  sortierbar (1 → 2/3/4 beliebig parallelisierbar nach 1).

Jeder Schritt ist eigenständig verständlich (fachliche Beschreibung + Scope),
eigenständig lieferbar (Composer-Gruppierung = abnehmbare Einheit), testbar
(eigene AK inkl. Markup-/Endpunkt-Tests und E2E-Artefakte) und als
Lifecycle-Eingabe tauglich (klare Eingangsbedingung „Gerüst aus Schritt 1",
messbare AK).

## Fehlende oder unvollständige Punkte

Keine blockierenden Lücken. Alle Muss-Anforderungen, Invarianten, Nicht-Ziele
und OF-Entscheidungen sind abgedeckt.

## Hinweise (nicht blockierend)

- Die Weglassung von „Letzte Anmeldung"/„Kurzbeschreibung" in der
  Benutzer-Tabelle (gap-analysis.md §6, „ohne Quelle in `UserAdminListItem`")
  ist im Plan nicht explizit genannt — ergibt sich aber aus dem vereinbarten
  OF-1/OF-6-Prinzip „nur Felder mit Datenquelle". Bei der Umsetzung ggf.
  kurz gegen die Gap-Analyse abgleichen.
- Der Hinweistext „einmalig im Klartext angezeigt und gehasht hinterlegt" im
  Token-Anlegen-Formular und der „Fehlversuch-Hinweis" in der Benutzer-Status-
  Pille sind Einzelheiten aus requirement.md §2.6/§2.7, die im Plan implizit
  (über „Ist-Texte/Verhalten unverändert") mitlaufen — nicht explizit als AK.
- „Keine neuen Konfigurationseinstellungen" (requirement.md §5) ist im Plan
  nicht als eigene Aussage formuliert, folgt aber aus „keine neuen Routen,
  keine Contract-Änderungen" und dem Ist-Verhaltens-Invarianten-Block.
- Schriftarten (Inter/JetBrains Mono) müssen wegen „keine externen Ressourcen"
  über `font-family`-Stacks mit System-Fallbacks abgebildet werden — im
  Inventory als Stolperstein dokumentiert, im Plan nur implizit enthalten.
- Der Abnahme-Nachweis „Screenshots/Bilder als Kommentar in Issue #500"
  (requirement.md §6) ist kein Entwicklungsschritt — der Plan deckt die
  Artefakt-Erzeugung (`e2e-artifacts/`) ab; das Posting im Issue ist beim
  Abschluss/Promotion ergänzend zu erledigen.
