# Testergebnisse – Repositorybezogene Issue-Statistiken (Issue #551)

**Gesamtstatus: Keine Fehler**

Build, sämtliche automatisierten Tests, Format-Check, die reale End-to-End-Abnahme mit den Repo-Skripten unter `scripts/acceptance/` (25/25 Prüfungen bestanden, Exitcode 0) und die Pflicht-Sichtprüfung aller vier Screenshots sind fehlerfrei. Der in der Voriteration dokumentierte einzige Abnahmefehler („PR-Ausschluss/Skip-Hinweis auf der Endseite erkennbar") ist behoben: Die Endseite enthält jetzt dauerhaft den Hinweis „Pull Requests werden nicht als Issues mitgezählt." (`RepositoryStatisticsPageComposer.cs`, stat-hint), die Skriptprüfung besteht.

Datum: 2026-12-11 · Branch: `task/issue-551-a34105aeb3e24e59929521f41a6e7ae2-repository-statistiken` · Basis: `staging`

---

## 1. Build

Kommando: `dotnet build Softwareschmiede.slnx` (vollständige Projektmappe, synchron im Vordergrund, kein `--no-build`)

**Ergebnis: 0 Fehler, 10 Warnungen** — ausschließlich die bekannten NU1902-Hinweise zu `Microsoft.AspNetCore.Identity.EntityFrameworkCore`/`Microsoft.Extensions.Identity.Core` 11.0.0 (moderate Sicherheitsanfälligkeit, GHSA-47j5-f64q-w7xc); keine Feature-bezogenen Warnungen. Build-Zeit ≈ 6,5 s. Kein Datei-Lock durch `Softwareschmiede.App.exe` aufgetreten; kein Prozess wurde beendet.

## 2. Automatisierte Tests

Kommando: `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` — synchron gestartet und vollständig bis zum Ende abgewartet (nicht absichtlich in den Hintergrund gelegt).

**Ergebnis: 544 Tests gesamt – 540 erfolgreich, 0 fehlgeschlagen, 4 übersprungen.** Dauer: 18 s. Die 4 Skips sind die bewusst nur gegen die echte GitHub-API laufenden `GitHubDiscoveryLiveProtocolTests`.

Der konsolidierte E2E-Test **`server/Softwareschmiede.StatusServer.Tests/E2E/RepositoryStatisticsFlowTests.cs` existiert** und wurde im fehlerfreien Gesamtlauf mit ausgeführt (0 Fehler im gesamten Testprojekt).

## 3. Formatierung

Kommando: `dotnet format Softwareschmiede.slnx --verify-no-changes`

**Ergebnis: Exitcode 0, keine Formatierungsabweichungen.**

## 4. Reale End-to-End-Abnahme

Mit den Repo-Skripten unter `scripts/acceptance/` durchgeführt (keine Ad-hoc-Ersetzung):

- Ergebnisverzeichnis neu und zeitgestempelt: **`C:\Users\Martin\AppData\Local\Temp\issue551-acceptance\run-20261211-191759\`**
- `scripts/acceptance/github_mock.py` auf Standardport 5081 gestartet (Port war frei); deterministische Daten für `octo/demo` (ID 123456789, 130 Rohdatensätze, davon exakt 3 Pull Requests), Request-Aufzeichnung in `github-requests.jsonl`.
- StatusServer real aus dem gebauten Output gestartet (`dotnet server/Softwareschmiede.StatusServer/bin/Debug/net11.0/Softwareschmiede.StatusServer.dll --no-launch-profile`, `ASPNETCORE_ENVIRONMENT=Production`, Port 5055) mit **frischer isolierter SQLite-DB** im Laufverzeichnis, `GitHub__Repositories__0=octo/demo`, `GitHub__ApiBaseUrl`/`RepositoryStatistics__ApiBaseUrl=http://127.0.0.1:5081/`, `RepositoryStatistics__WorkerPollSeconds=1`, Test-Master-Key. Erstregistrierung und Erstscan wurden dadurch real durchgespielt.
- `scripts/acceptance/verify_live_flow.py` synchron ausgeführt: **Exitcode 0, 0 Fehler** (`verify-summary.json`: `"failures": []`, `saw_progress=True`).

### Ergebnisse des Verify-Flows (25/25 Prüfungen OK)

| Schritt | Ergebnis |
|---|---|
| Registrierung des ersten Benutzers über echte Formulare mit Antiforgery | OK |
| Numerischer Statistik-Link `/repositories/123456789/statistics` auf `/` | OK |
| Statistikseite löst Hintergrundscan aus; Fortschritt real gesehen (`saw_progress=True`) | OK |
| Kennzahlen sichtbar: 52 offene / 75 geschlossene Issues, Ø 19 Tage 11 Std., Median 20 Tage, Trend „Stabil (−2)" | OK |
| **PR-Ausschluss/Skip-Hinweis auf der Endseite erkennbar** | **OK** (in der Voriteration der einzige Fehlschlag, jetzt bestanden) |
| Keine PR-Titel („PR 10"/„PR 55") in der Statistik | OK |
| Manueller Refresh per POST mit Antiforgery (PRG) | OK |
| Rate-Limit (`Retry-After: 120`): genau 1 rate-limitierter Issues-Versuch, danach ≥ 5 s kein weiterer Issues-Request | OK |
| Kontrollierter Fehler-/Retry-Zustand auf der Seite | OK |
| Theme dark/light über echte Profil-Formularroute | OK |

### Zusätzliche Beobachtungen aus Request-Log, Datenbank und Endzustand

- **PRs nicht gezählt, datenbestandsseitig nachgewiesen:** 127 Issue-Zeilen in SQLite (= 130 gelieferte Rohdatensätze − 3 Pull Requests); Snapshot: 52 offen / 75 geschlossen, Trend `Stable`; 12 Monatspunkte, 345 Backlog-Stützstellen.
- **Automatische Wiederaufnahme nach Rate-Limit ohne Benutzeraktion:** rate-limitierter Versuch 18:19:44 UTC, nächster Issues-Request erst 18:21:50 UTC (≈ 126 s später, Retry-After 120 s eingehalten); der Worker nahm den fälligen Retry-Lauf selbständig auf und erreichte `Status=Succeeded` (`ScanKind=Incremental`, `sort=updated&since=…`). Die Screenshots zeigen den erfolgreichen Endzustand (letzte erfolgreiche Aktualisierung 19:21:50 lokaler Zeit).
- **Keine Tokens/Authorization-Details:** alle 20 Mock-Requests mit `authorization_present=false`; in der Endseiten-HTML keinerlei GitHub-Tokenmaterial (die einzigen „token"-Treffer sind die Admin-Navigationsroute `/admin/tokens` und Antiforgery-Hidden-Felder); Fehlermeldungen tokenfrei und deutsch.
- Ausschließlich die selbst gestarteten Mock-/Server-/Chrome-Prozesse wurden nach Abschluss beendet; `Softwareschmiede.App.exe` und fremde Prozesse wurden nicht angefasst. Ports 5055/5081 sind nach dem Lauf wieder frei.

## 5. Sichtprüfung der Abnahme-Screenshots

Echte Live-Screenshots gegen `http://127.0.0.1:5055/repositories/123456789/statistics` (kein `file://`), Session-Cookies des registrierten Benutzers, Dark-Theme über den echten Profil-Formularweg. PowerShell-Einstiegspunkt `scripts/acceptance/capture_live_screenshots.ps1` real ausgeführt (Chrome headless, Remote-Debugging-Port 9222); der Fullpage-Screenshot wurde über eine kleine CDP-Ergänzung ausschließlich im Temp-Verzeichnis (`fullpage_capture.py`, kein Repo-Code) erzeugt. **Jede Datei wurde einzeln mit dem Bild-Read-Tool gesichtet:**

| Datei | Sichtprüfung |
|---|---|
| `statistics-desktop-light.png` (1366×1200) | Shell/Header korrekt; Karten vollständig lesbar (52/75, Ø 19 Tage 11 Std., Median 20 Tage 0 Std., orange markierter Trend „Stabil (−2)" mit Schwellenangabe „±3 im 30-Tage-Vergleich"); Datenstand-/Frischeblock mit PR-Ausschluss-Hinweis und Zeitzonenangabe vollständig; Begriffserklärungen sauber umbrochen; Aufgabenentwicklungs-Diagramm ohne Überlappungen. Keine abgeschnittenen Texte, kein horizontaler Overflow, Kontraste gut. **Kein Befund.** |
| `statistics-tablet-light.png` (900×1200) | Kennzahlenkarten brechen korrekt in zweispaltiges Raster um; Diagramm nutzt die Breite ohne Überlappung; alle Texte lesbar; kein horizontaler Scrollbedarf; kein Umbruchdefekt. **Kein Befund.** |
| `statistics-desktop-dark.png` (1366×1200) | Dark-Theme konsistent über Shell, Karten und Diagramm; Kontraste ausreichend; Trend farblich **und** textlich („Stabil (−2)") unterscheidbar; Linien-/Balkenfarben unterscheidbar; keine unleserlichen Flächen. **Kein Befund.** |
| `statistics-fullpage-light.png` (1351×2203, komplette Seite) | Aufgabenentwicklungs-Diagramm vollständig: kombiniertes Balken-/Liniendiagramm über 12 Monate (01/26–12/26), Legende mit sichtbaren Farbkästchen und textlicher Unterscheidung, „laufender Monat (unvollständig)" vollständig beschriftet, Näherungshinweis zu Wiedereröffnungen erkennbar, keine überlappenden Achsen-/Legendentexte. Altersstruktur-Diagramm vollständig (0/3/8/41 über die vier überschneidungsfreien Klassen 0–7/8–30/31–90/über 90 Tage) mit lesbaren Achsen und Legende. Footer korrekt. **Kein Befund.** |

## 6. Fehlgeschlagene Tests

**Keine.** Weder automatisierte Tests noch Abnahmeschritte noch Sichtprüfungen sind fehlgeschlagen; kein Szenario war undurchführbar.

## 7. Zusammenfassung

- Build: **0 Fehler** (10 bekannte NU1902-Warnungen)
- Automatisierte StatusServer-Tests: **540/540 grün**, 0 fehlgeschlagen, 4 bewusst übersprungen (gesamt 544)
- Format-Check: **bestanden** (Exitcode 0)
- Reale End-to-End-Abnahme mit Repo-Skripten: **25/25 Prüfungen bestanden, Exitcode 0** — Happy Path (Registrierung → `/` → numerischer Statistik-Link → Kennzahlen), PR-Ausschluss-Hinweis auf der Endseite, manueller Refresh, Rate-Limit-Backoff mit exakt einem Versuch und eingehaltenem Retry-After, automatische Wiederaufnahme ohne Benutzeraktion bis `Succeeded`, Theme-Wechsel über echte Formularwege
- Pflicht-Screenshots erzeugt und einzeln sichtgeprüft: **Desktop-Light, Tablet-Light, Desktop-Dark, Fullpage-Light** — alle ohne Layoutbefund
- Offene Punkte: **keine**

### Nachweispfade

- Screenshots und Protokolle: `C:\Users\Martin\AppData\Local\Temp\issue551-acceptance\run-20261211-191759\`
  - `statistics-desktop-light.png`, `statistics-tablet-light.png`, `statistics-desktop-dark.png`, `statistics-fullpage-light.png`
  - `verify-summary.json`, `github-requests.jsonl`, `statistics-succeeded.html`, `statistics-ratelimit.html`, `server-stdout.log`, `mock-stdout.log`
