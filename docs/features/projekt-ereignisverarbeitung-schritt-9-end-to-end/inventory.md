# Bestandsaufnahme — Schritt 9: End-to-End-Nachweis Sample-Calculator

**Datum:** 2026-12-22 · **Branch:** `projekt-ereignisverarbeitung-schritt-9-end-to-end`
**Methodik:** `gh api`/`gh issue`/`gh release` gegen `martin-stromberg/Sample-Calculator` (authentifiziert als `martin-stromberg`, Scopes repo+workflow), Dateilektüre im Softwareschmiede-Repo, Projektartefakte Schritte 1–8.

---

## 1. Ist-Zustand des Sample-Calculator-Repositorys (per `gh` geprüft)

| Prüfung | Ergebnis |
|---|---|
| Repo-Metadaten | `martin-stromberg/Sample-Calculator`, public, Beschreibung „Testrepository für automatisierte Aufgabenbearbeitung", `default_branch: main` |
| Branches | **keine** — `gh api .../branches` liefert leere Liste |
| Inhalt | **„This repository is empty"** (HTTP 404 auf `/contents`) — das Repo hat **keinen einzigen Commit** |
| Workflows | keine (Repo leer) |
| Issues | keine (weder offen noch geschlossen) |
| Releases | keine |

**Zentraler Befund:** Der Projektplan sagt nur „staging-Branch fehlt noch" — tatsächlich fehlt das **gesamte Repository-Inventar**: kein Initial-Commit, kein `main`-Inhalt, keine Beispielanwendung (der „Sample Calculator" als Anwendung existiert nicht), keine Actions-Infrastruktur. Teil A muss daher zwangsläufig mehr leisten als im Plan wörtlich steht — oder die Beispielaufgabe selbst erzeugt die Anwendung (siehe Entscheidungsvorlage E1 in `plan.md`).

## 2. Vorlage: Staging-/Pre-Release-Workflow des Softwareschmiede-Repos

Dateien in `.github/workflows/` (Bestandsaufnahme der relevanten Teile):

- **`staging-ci.yml`** (Anzeigename „Pre-Release", 393 Zeilen): Trigger `push` auf `staging`. Jobs: `detect-backmerge` (überspringt CI bei reinen main→staging-Backmerges), `static-checks` (u. a. `dotnet format --verify-no-changes`), `version` (semantic-release dry-run gegen Branch `staging`, RC-Versionsermittlung), `prerelease` (erzeugt GitHub-Pre-Release mit gebauten Assets). Permissions `contents: write`, `checks: write`; Concurrency-Gruppe `staging-ci` mit cancel-in-progress.
- **`pr-staging-ci.yml`**: PR-Checks für PRs gegen `staging` (Format-Check u. a.) — wird zusätzlich lokal durch `.githooks/pre-push` gespiegelt.
- **`release.yml`**: Vollrelease bei Push auf `main`/Tag `v*.*.*` — Windows-Runner, 45 min Timeout, `resolve-release-version.mjs` mit Asset-Repair. **Für das Sample-Repo nicht nötig** (Promotion staging→main ist nicht Teil des Nachweises).
- **`staging-to-main-promotion.yml`, `sync-staging-with-main.yml`, `verify-pr-source.yml`, `create-review-issue.yml`, Review-/Security-Workflows**: Softwareschmiede-spezifisch, für den minimalen Sample-Workflow nicht erforderlich.

**Ableitung für den minimalen Pre-Release-Workflow (Teil A):** Kernidee ist „Push/Merge auf `staging` ⇒ Pre-Release". Die Softwareschmiede-Vorlage ist stark auf die WPF-Anwendung zugeschnitten (semantic-release-Konventionen, Windows-Build, Asset-Repair). Für das Sample-Repo genügt ein Bruchteil — Ausgestaltung ist Produktentscheidung (E2 in `plan.md`).

## 3. GitHub-App-Anbindung / Status-Server

- Serverseitige Anbindungen werden über die **GitHub-App-Admin-API des Status-Servers** verwaltet; die WPF-App kapselt sie in `src/Softwareschmiede/Application/Services/GitHubAppAdminService.cs` (Methoden `GetStatusAsync`, `GetMigrationDiagnosticsAsync`, `SaveConnectionAsync` — Letztere übermittelt Name, App-ID und flüchtig gehaltene Geheimnisse; der Server liefert die Webhook-URL der Anbindung zurück). Authentifizierung über das Relay-Token der konfigurierten Remote-Status-Verbindung (`AppSettingService` + `ICredentialStore`).
- Die **App-Installation auf GitHub-Seite** (welche Repositories die GitHub App sehen darf) ist eine separate Ebene: Die App muss im Account `martin-stromberg` für das Repository `Sample-Calculator` installiert/freigegeben sein (GitHub-UI unter den App-Installationseinstellungen bzw. App-Installation auf „all repositories" oder selektiv). Umfang ist Produktentscheidung (E4).
- Produktiver Server: `mstromberg.ddns.net`, Stand 1.86.0-rc.1+ mit Fanout-Nachrüstung (Schritt 2, AK10 erfüllt 2026-12-21, `schritt-2-ak10-nachweis.md`). SSH-Zugang wurde in der Projekthistorie genutzt; der bedarfsausgelöste Update-Trigger (MCP-Endpunkt) existiert seit Schritt 2 — für Schritt 9 ist **kein** Server-Deployment nötig (die Kette ist deployed), nur die Repo-Anbindung.
- Webhook-Eingangspfad: Signatur-Fehlschläge werden seit Schritt 2 je Anbindung gezählt/angezeigt (AK5 Schritt 2) — nützlich als Diagnosesignal beim Anbindungstest.

## 4. Testinstallation: Schalter, Verarbeitungsmodus, Token, Ergänzungsprompt

- **Per-Projekt-Schalter (Schritt 1):** In den Projekteinstellungen der WPF-App; für Teil A ist zu setzen: Sample-Calculator aktiviert, alle übrigen Projekte deaktiviert. Der Nachweis „deaktivierte Projekte wurden nicht verarbeitet" (AK4) braucht mindestens ein weiteres konfiguriertes, aber deaktiviertes Projekt als Negativprobe.
- **Smart-Verarbeitungsmodus:** `src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs` implementiert das fail-closed Aktivierungs-Gating (`ValidateSmartActivationAsync`): Aktivierung nur nach erfolgreicher Diagnose inkl. Pull-Probe (`ISmartOrchestrationPullProbe`); Fehlschläge liefern begründete `Reasons`. Laut Projektplan-Dokumentation (K1-Tabelle) war der Smart-Modus in der Testinstallation zuletzt **deaktiviert** — Aktivierungsstand bei Vorbereitungsbeginn erheben.
- **Token (Schritt 3, Zwei-Token-Modell):** Ein serverseitig als „Smarte Orchestrierung" registriertes Token muss in den Remote-Status-Einstellungen im Feld „Token für die smarte Orchestrierung" hinterlegt sein (offene externe Verifikation AK6 aus Schritt 3 — wird mit diesem Schritt erledigt).
- **Ergänzungsprompt (Schritt 8, `ergebnis.md`):** Empfohlener globaler Ergänzungsprompt (Einstellungen → Smarte Orchestrierung): „Beachte den Skill `softwareschmiede-scm-events` und folge seinen Anweisungen. …" — Konfiguration ist **Nutzerhandlung** in der produktiven Testinstallation. Projektbezogene Ergänzungsprompts können repo-spezifische Installations-/Testlauf-Anweisungen für den Pre-Release-Realtest ergänzen (nach ersten Durchläufen konkretisieren).
- **Prompt-Vertrag (Schritt 6):** Ergänzungsprompt ist im Systemprompt verankert; drei deterministische MCP-Barrieren und Session-Fingerprint-Revokation sorgen dafür, dass Konfigurationsänderungen wirken bzw. Sessions invalidiert werden — für den Nachweis relevant: Nach dem Setzen des Ergänzungsprompts müssen laufende Orchestrierer-Sessions neu aufgebaut werden (Fingerprint-Revokation), damit der Prompt greift.
- **Skill-Brücke:** Der Skill liegt unter `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md` (7409 Bytes, byte-identisch mit der Referenzkopie in `docs/features/projekt-ereignisverarbeitung-schritt-8-event-skill/skill-entwurf/SKILL.md`, in Schritt 8 verifiziert). Reale CLI-Entdeckbarkeit ist noch eine offene externe Verifikation — sie wird in Teil B mitbeantwortet.

## 5. Der Skill als „Drehbuch des Orchestrierers" (was der Nachweis zeigen muss)

Kernaussagen von `SKILL.md` (`C:\Users\Martin\.agents\skills\softwareschmiede-scm-events\SKILL.md`):

- **Z. 14:** Selbstzuweisung, sobald keine offenen Fragen bestehen — es sei denn, ein Owner/Kollaborateur hat eine gegenteilige Anweisung kommentiert.
- **Z. 20–23:** Ereignis-Tabelle `orchestration-events.md` im Arbeitsverzeichnis; selbst ausgelöste Ereignisse (Account `softwarewerkstatt`) verwerfen, außer vorgesehener Fortsetzungs-Startpunkt.
- **Z. 27–30:** Kommentare nur von Ownern/Kollaborateuren; Ein-Aufgabe-Regel mit Security-Ausnahme.
- **Z. 34–36:** Neuanlage ⇒ Aufbereitung (Body ersetzen, Titel unverändert, Analyse-Kommentar); Zuweisung ⇒ Umsetzung; Neuanlage+Kommentar+Zuweisung in kurzer Folge ⇒ direkte Umsetzung (Analyse innerhalb der Bearbeitung).
- **Z. 39–41:** Fehlgeschlagene PR-Checks ⇒ zuständige Session anweisen; Issue-Schließung ⇒ Aufgabe schließen / Sessions beenden; Wiedereröffnung kontextabhängig.
- **Z. 43–50, 52–60:** Zwei-Phasen-Modell (Implementierungs- und Review-Session — technisch noch nicht verfügbar; Übergangsregel: kein automatisierter Merge, Kommentar-Bitte an den Nutzer); erster Schritt ist immer Skill-Aufruf (`lifecycle`); PRs gegen `staging` mit `Closes #N`; nach Merge: Pre-Release installieren/aktualisieren + Real-Testlauf; Ergebnisbericht mit Skill-Angabe, PR-Nummer, ggf. Blockern.
- **Z. 62–66, 68–71:** Kommentardisziplin (knapp, sachlich, nur am Ereignisursprung), Reaktions-Icons als Empfangsbestätigung/Erledigungszeichen; Eskalation als klar erkennbarer Kommentar.

**Konsequenz für den Nachweis:** Die zu prüfende „Steuerung durch Ergänzungsprompt und Skill" (AK3) zeigt sich daran, dass der Orchestrierer diese Regeln ohne fest verdrahtete Anweisung befolgt — belegbar über die Session-Inhalte (Batch-Prompts enthalten nur Ereignisdaten, keine Verhaltensanweisungen) und das beobachtete Verhalten.

## 6. Lokale Probbarkeit der Kette (AK6)

- **`Softwareschmiede.AcpTestServer`** (`src/Softwareschmiede.AcpTestServer/Program.cs`): kontrollierter NDJSON-ACP-Testserver, Version 3000.11.0. Szenarien: `exit`, `stderr-exit`, `handshake-error`, `no-permission`, `permission`, `happy`, `auth-required`; Steuerung über `%TEMP%\acp-testserver-scenario.txt` oder Env `ACP_TEST_SCENARIO`. Das `happy`-Szenario erlaubt eine vollständige Orchestrierungs-Session ohne echte Devin-CLI. Damit ist die hostseitige Kette (Prompt-Vertrag, Skill-Brücke, Batching, Turn-Überwachung) lokal probbar — allerdings **nicht** das fachliche Verhalten eines echten Agenten (Aufbereitung, Umsetzung); das kann nur der externe Nachweis zeigen.
- **Webhook-Simulation:** Der Status-Server-Fanout wurde in Schritt 2 bereits mit Integrationstests/Proben abgesichert; für AK6 ist eine simulierte Webhook-Zustellung gegen einen lokalen Server-Testhost vorzusehen (HMAC-signierte GitHub-Webhooks künstlich erzeugen), dann Pull über die Pull-Schnittstelle und Orchestrierung mit dem AcpTestServer. Konkrete vorhandene Test-Infrastruktur: `Softwareschmiede.IntegrationTests` und die in Schritt 2/3 verwendeten Server-Testhost-Proben — Details der Wiederverwendung sind bei der Umsetzung aus den Schritt-2/3-Nachweisen zu ziehen.
- Grenzen der lokalen Probe: echtes Batching mehrerer GitHub-Ereignisse, Signaturprüfung des produktiven Servers, Token-Fluss über `mstromberg.ddns.net` und echte CLI-Sessions bleiben dem externen Nachweis vorbehalten.

## 7. Offene externe Verifikationen (Querschnitt, `pending-verification.md`)

| Vermerk | Relevanz für Schritt 9 |
|---|---|
| Schritt 3 AK6 (Aktivierung + Pull in Testinstallation, Smart-Token) | direkte Voraussetzung und Mitnachweis |
| Schritt 6 extern (reale CLI-Entdeckbarkeit des Skills) | wird in Teil B mitverifiziert |
| Schritt 8 extern (produktive Ergänzungsprompt-Konfiguration) | Nutzerhandlung in Teil A |
| Serverseitiges Lizenz-Inventar | nicht Teil dieses Schritts, bleibt Projektsteuerungsthema |
| E2E-Neustart-Flake (`ProjectDetail_...E2E`) | irrelevant hier (kein Test-Feature), bleibt registriert |

## 8. Residuen aus Schritt 8 (B3–B5) — Beobachtungspunkte

Wie in `requirement.md` übernommen: B3 Priorisierung bei Mehrfachzuweisung (Improvisation des Orchestrierers beobachten), B4 selbst ausgelöste Zuweisung vs. Schleifenregel (darf nicht verworfen werden), B5 manueller Merge als erwartete Nutzerinteraktion einplanen.

## 9. Sonstige Umgebungsfakten

- `gh` ist authentifiziert als `martin-stromberg` (Scopes: repo, workflow) — Workflow-Dateien im Sample-Repo können damit per API/CLI angelegt werden.
- `softwarewerkstatt` ist der Bot-/GitHub-App-Account; Zuweisungen an ihn sind der Umsetzungs-Trigger. Der Orchestrierer agiert über `gh` als `softwarewerkstatt` innerhalb der KI-Sessions (Token-/Auth-Frage der Worker-Sessions: Die CLI-Sessions verwenden die Host-Konfiguration — Detail der Session-Umgebung bei Teil-A-Vorbereitung verifizieren).
- SignalR-Reconnect-Flut: bis ca. 100 MB Log/Tag in derselben Installation — Auswertung der Zuverlässigkeitsbeobachtung muss gezielt filtern (z. B. nach Orchestrierungs-/SCM-Signalen statt Volltext).
- Der Account `martin-stromberg` ist Owner des Sample-Repos — seine Kommentare/Zuweisungen sind die legitimen Nutzer-Interaktionen im Drehbuch (Skill Z. 27).
