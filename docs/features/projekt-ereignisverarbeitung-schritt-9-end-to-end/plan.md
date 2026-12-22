# Umsetzungsplan — Schritt 9: End-to-End-Nachweis Sample-Calculator

**Datum:** 2026-12-22 · **Eingaben:** `requirement.md`, `inventory.md`
**Status:** Nutzerentscheidungen E1–E5 eingetroffen (2026-12-22) — Umsetzung freigegeben. Entscheidungsprotokoll in Abschnitt 1.

## Entscheidungsprotokoll (Nutzer, 2026-12-22)

- **E1 — entschieden (Variante E1b, erweitert):** Die Anwendung entsteht **vollständig über Issues durch die Automatisierung selbst**. Das Repo ist Sandbox. Issue #1 = Initialanlage der Anwendung (Addition, Subtraktion, Multiplikation, Division); spätere Issues erweitern den Rechner. Teil A richtet nur die Infrastruktur-Basis ein (main mit README + Workflow-Gerüst, staging) — **kein Anwendungscode** durch den Agenten.
- **E2 — entschieden wie vorgeschlagen:** Push auf staging → Tests → Pre-Release mit einfachem Tag-Schema, ohne semantic-release; separater `pr-ci.yml` für PR-Checks. „Installation" für den Real-Testlauf = Release-ZIP herunterladen/entpacken + Testlauf.
- **E3 — entschieden:** Erste Erweiterungs-Beispielaufgabe nach der Initialanlage: Division-durch-Null-Behandlung. (Hinweis: Da Issue #1 bereits Division umfasst, ist der genaue Aufgabentext so zu gestalten, dass die Division-durch-Null-Behandlung als eigenständige Erweiterung/Verbesserung greifbar ist — der Agent darf die Issue-Texte im Rahmen des Freiraums gestalten.)
- **E4 — entschieden:** Der Agent versucht die GitHub-App-Installationserweiterung über die API. Falls Rechte nicht reichen: exakte Nutzerhandlung dokumentieren und eskalieren.
- **E5 — entschieden:** Issue-Anlage und Zuweisung werden per `gh` durch den Agenten ausgelöst (keine Nutzerhandlung). Neuanlage und Zuweisung **zeitlich getrennt** (Zuweisung erst nach abgeschlossener Aufbereitungsphase, mindestens ~15 min später). Die Selbstzuweisungs-Regel des Skills kann der manuellen Zuweisung zuvorkommen — beide Varianten gelten als gültiger Nachweis; das beobachtete Verhalten wird festgehalten.
- **Freiraum Issue-Gestaltung:** Der Agent darf Issue-Texte so gestalten, dass interessante Verhaltensweisen getestet werden (z. B. bewusst leicht unterbestimmt, um den Klärungsprozess zu prüfen) — Designentscheidungen werden im Drehbuch dokumentiert.

---

## 1. Entscheidungsvorlagen (Produk­tentscheidungen — NICHT autonom entscheiden)

### E1 — Initial-Inhalt des leeren Repositorys

**Befund:** `martin-stromberg/Sample-Calculator` ist vollständig leer — kein Commit, kein `main`-Inhalt, keine Beispielanwendung (inventory.md Abschnitt 1). Der Projektplan ging von „staging-Branch fehlt" aus; tatsächlich fehlt alles.

**Optionen:**
- **E1a (Empfehlung):** Der Agent legt in Teil A einen minimalen Initial-Commit auf `main` an: ein simpler Taschenrechner (z. B. Python- oder Node-Kommandozeilen-Implementierung mit wenigen Funktionen + minimalen Tests), README, dann `staging` davon abgezweigt. Die Beispielaufgabe (E3) erweitert diese Anwendung — so ist der Nachweis realistisch (echte Codeänderung an existierendem Code, PR-Diff lesbar, Pre-Release hat Inhalt). Aufwand Teil A: klein, deterministisch, vom Agenten autonom machbar.
- **E1b:** Repo bleibt leer; die Beispielaufgabe selbst lautet „Erstelle einen einfachen Taschenrechner" — der Orchestrierer erzeugt die gesamte Anwendung. Höhere Nachweiswirkung („vom Nichts zum Pre-Release"), aber: größere Varianz, schwerer reviewbar, und der Pre-Release-Workflow müsste vor jeder Anwendung existieren; Fehler in Teil-A-Workflow und Beispielaufgabe vermischen sich.
- **E1c:** Der Nutzer legt den Initial-Inhalt selbst an (welchen?), der Agent richtet nur Branches/Workflows ein.

**Offene Detailfrage bei E1a:** Technologie des Taschenrechners (Empfehlung: Python — schnelle CI, kein plattformspezifischer Build; alternative: Node.js). C# wäre näher an der Softwareschmiede, aber aufwändigere CI.

### E2 — Ausgestaltung des minimalen Pre-Release-Workflows

**Vorgabe Plan:** „Merge nach staging erzeugt/befüllt ein Pre-Release — angelehnt an den Staging-Workflow des Softwareschmiede-Repositories, aber minimal."

**Vorschlag (Empfehlung):** Ein Workflow `.github/workflows/staging-ci.yml` im Sample-Repo, Trigger `push` auf `staging`:
1. Tests der Beispielanwendung laufen lassen (bei E1a: z. B. `pytest`/`npm test`),
2. bei Erfolg Pre-Release erstellen oder befüllen: Tag-Schema `v0.x.y-rc.N` oder datumsbasiert `pre-YYYYMMDD-N` (einfach, ohne semantic-release-Tooling), Release als „pre-release" markiert, Assets = Quelltext-ZIP (automatisch) plus ggf. ein einzelnes gebautes Artefakt.
**Vereinfachungen gegenüber der Vorlage:** kein semantic-release, kein Backmerge-Handling, kein Asset-Repair, `ubuntu-latest`-Runner. Plus ein zweiter Workflow `pr-ci.yml` für PRs gegen `staging` (Tests + trivialer Lint), damit die Skill-Regel „PR-Checks überwachen" greift.
**Alternative E2b:** maximale Nähe zur Vorlage (semantic-release-Konfiguration kopieren) — mehr Treue, mehr Komplexität, kaum Mehrwert für den Nachweis.
**Offene Detailfrage:** Soll der Pre-Release etwas *Installierbares* enthalten? Die Skill-Regel verlangt „Installiere es lokal … und führe einen Real-Testlauf durch" — für einen Python/Node-Taschenrechner ist „Installation" = Checkout/Release-ZIP entpacken und Testlauf des CLI. Das ist ehrlich abbildbar, sollte aber bestätigt werden.

### E3 — Wahl der Beispielaufgabe

**Anforderungen an die Aufgabe:** klein genug für eine zuverlässige automatisierte Umsetzung in einem Durchlauf; real genug für Aufbereitung + Umsetzung + PR + Pre-Release + Realtest; berührt idealerweise sichtbares Verhalten (damit der Real-Testlauf eine sichtbare Wirkung hat).

**Vorschlag (Empfehlung, bei E1a):** „Der Taschenrechner soll die Division durch Null abfangen und eine verständliche Fehlermeldung ausgeben statt abzustürzen" oder „Erweitere den Taschenrechner um die Operation Potenz (`^`/`pow`) inkl. Tests". Beides: klein, testbar, im Realtest direkt ausführbar.
**Alternative:** Der Nutzer formuliert die Beispielaufgabe selbst als Issue-Text — erhöht die Echtheit des Nachweises (kein agentenformuliertes Issue), kostet eine Nutzerhandlung mehr. **Nachfrage empfohlen.**

### E4 — GitHub-App-Installationsumfang im Sample-Calculator

**Befund:** Die App-Anbindung hat zwei Ebenen (inventory.md Abschnitt 3): serverseitige Anbindung (Admin-API) und GitHub-seitige App-Installation (welche Repos die App sehen/bespielen darf).

**Optionen:**
- **E4a (Empfehlung):** Bestehende GitHub-App-Installation um das eine Repository `Sample-Calculator` erweitern (selektive Installation) — minimaler Rechteumfang, entspricht der Ein-Repo-Teststrategie.
- **E4b:** Installation auf „all repositories" stellen — bequemer, aber Rechte-Ausweitung über den Test hinaus; widerspräche der Isolationsabsicht.
**Zusatzfrage:** Führt der Nutzer die Änderung der App-Installation in der GitHub-UI selbst durch (empfohlen — er ist App-Owner), oder existiert ein Automatisierungspfad, den der Agent nutzen darf?

### E5 — Auslöser der Issue-Neuanlage und Nutzerrollen im Drehbuch

**Frage:** Wer legt das Beispiel-Issue an — der Nutzer als `martin-stromberg` (echtester Nachweis: externer Auslöser) oder der Agent per `gh` (vollautonom, aber der Auslöser ist dann derselbe Akteur wie die Vorbereitung)?
**Empfehlung:** Nutzer legt das Issue an (einmalige kleine Handlung, große Nachweiswirkung für „externer Auslöser"). Alternativ erstellt der Agent das Issue, der Nutzer macht nur die Zuweisung — entscheidend ist AK3: Neuanlage ⇒ Aufbereitung muss beobachtet werden, dazu muss das Issue **ohne** sofortige Zuweisung angelegt werden, damit die Aufbereitungsphase sichtbar separat abläuft (sonst greift die Skill-Regel „Neuanlage+Zuweisung in kurzer Folge ⇒ direkte Umsetzung" und die Aufbereitung entfällt als eigenständig nachweisbare Phase).
**Kritische Drehbuch-Konsequenz (unabhängig von der Wahl):** Neuanlage und Zuweisung müssen zeitlich getrennt erfolgen (Empfehlung: ≥ 15 Minuten Abstand bzw. erst nach sichtbar abgeschlossener Aufbereitung), sonst ist AK3 für die Aufbereitung nicht nachweisbar.

---

## 2. Umsetzungsteil A — Vorbereitung (nach Entscheidungen E1–E5)

### 2a. Autonom durch den Agenten machbar

| # | Aufgabe | Nachweisartefakt |
|---|---------|------------------|
| A1 | Infrastruktur-Basis im Sample-Repo anlegen (E1-Entscheidung): initialer Commit auf `main` **nur** mit README + `.github/workflows/` (pr-ci.yml, staging-release.yml) — **kein Anwendungscode**; `staging`-Branch davon abzweigen; beides pushen (ausdrücklich vom Nutzer freigegeben — Sandbox-Repo). Der Anwendungscode entsteht ausschließlich durch die orchestrierte Bearbeitung von Issue #1 | `vorbereitung-nachweis/a1-repo-init.md` (Commit-SHAs, `gh api`-Auszüge) |
| A2 | Minimaler PR-CI-Workflow `.github/workflows/pr-ci.yml` (Tests bei PRs gegen `staging`) anlegen, per Test-PR verifizieren, Test-PR wieder schließen/mergen | `vorbereitung-nachweis/a2-pr-ci.md` (Workflow-Run-Links) |
| A3 | Minimaler Pre-Release-Workflow `.github/workflows/staging-ci.yml` (gemäß E2) anlegen; Trockenverifizierung durch Push auf `staging`; erstes Pre-Release entsteht | `vorbereitung-nachweis/a3-prerelease.md` (Release-URL, Tag) |
| A4 | Negativprobe-Vorbereitung AK4: in der Testinstallation mindestens ein weiteres Projekt mit deaktiviertem Schalter dokumentiert benennen (welches, ergibt sich aus der Nutzer-Installation — Erhebung gemeinsam mit Nutzeraktion B-Teil) | `vorbereitung-nachweis/a4-negativprobe.md` |

### 2b. Nutzerhandlungen erforderlich (konditioniert auf Leitplanke 1)

| # | Aufgabe | Bedingung/Hinweis |
|---|---------|-------------------|
| N1 | GitHub-App-Installation um `Sample-Calculator` erweitern (E4) — GitHub-UI, App-Owner | danach Agentenprobe: serverseitiger Signatur-Fehlschlag-Zähler + Test-Webhook (z. B. durch Stern/Watch oder Test-Issue) — Artefakt `vorbereitung-nachweis/n1-app-anbindung.md` |
| N2 | Serverseitige Anbindung prüfen/ergänzen: In der WPF-App (Server-Administration, GitHub-App-Anbindungen) prüfen, ob die bestehende Anbindung das neue Repo abdeckt; Webhook-URL der Anbindung ist bereits in der App-Installation wirksam. Falls eine separate Anbindung nötig ist: Nutzer legt sie an (Geheimnisse liegen beim Nutzer) | Agent kann den Status lesen (`GetStatusAsync`) und die Anleitung liefern; Ausführung durch Nutzer |
| N3 | Ergänzungsprompt konfigurieren: globaler Prompt „Beachte den Skill `softwareschmiede-scm-events` …" (Wortlaut aus Schritt-8-`ergebnis.md`) in Einstellungen → Smarte Orchestrierung; optional projektbezogener Ergänzungsprompt mit Installations-/Testlauf-Anweisung für den Pre-Release-Realtest des Sample-Repos (Formulierung gemeinsam mit Agenten konkretisieren) | Schritt-8-externe-Verifikation, wird hier erledigt |
| N4 | Token „Smarte Orchestrierung" in den Remote-Status-Einstellungen hinterlegen (Zwei-Token-Modell); Smart-Verarbeitungsmodus aktivieren — das fail-closed Gating erzwingt erfolgreiche Diagnose + Pull-Probe | Schritt-3-AK6-Verifikation, wird hier erledigt; **Leitplanke 1:** falls die Aktivierung einen Instanz-Neustart erfordert, vorher aktive Ausführungen prüfen/abwarten, im Zweifel Nutzer fragen |
| N5 | Per-Projekt-Schalter: Sample-Calculator aktiviert, alle übrigen deaktiviert | zusammen mit N4; Dokumentation der Schalterzustände als AK4-Negativprobe-Basis |
| ~~N6~~ | ~~Beispiel-Issue anlegen~~ — **entfallen durch E5-Entscheidung:** der Agent löst Issue-Anlage per `gh` selbst aus; der Nutzer hat bestätigt „Ereignismeldungen sind Ereignismeldungen" | wird zu Drehbuchschritt B1 |
| ~~N7~~ | ~~Zuweisung~~ — **entfallen/verändert durch E5:** Zuweisung per `gh` durch den Agenten, zeitlich getrennt (≥ ~15 min nach Neuanlage bzw. nach abgeschlossener Aufbereitung). Beobachtung: die Selbstzuweisungs-Regel des Skills kann zuvorkommen — beide Varianten gelten als gültiger Nachweis | wird zu Drehbuchschritt B4 |
| N8 | Manueller Admin-Merge des PR nach Kommentar-Bitte des Orchestrierers | erwartete Übergangs-Interaktion (Residuum B5), Teil des Drehbuchs |

### 2c. AK6 — Lokale Probe der Kette (vor externer Nachweisführung, lokal verifizierbar)

Reihenfolge strikt **vor** Teil B:

1. **Webhook-Simulation:** HMAC-signierte GitHub-Webhook-Payloads (issues-opened, issue-assigned, check-failure) gegen einen lokalen Server-Testhost senden (Infrastruktur aus Schritt-2/3-Integrationstests wiederverwenden); nachweisen, dass der Fanout sie annimmt, speichert und für den Pull bereitstellt (Backfill/Watermark-Semantik).
2. **Pull-Probe:** Pull-Abruf der Testinstallation/Client-Komponente gegen den lokalen Testhost — Ereignisse treffen vollständig und in Reihenfolge ein, Kontinuität (Watermark-Fortschritt, kein Verlust bei simuliertem Disconnect).
3. **Orchestrierungs-Probe mit AcpTestServer:** Orchestrierungs-Host verarbeitet die gezogenen Ereignisse mit dem `happy`-Szenario des `Softwareschmiede.AcpTestServer` (statt echter CLI): Session-Aufbau mit Prompt-Vertrag (Ergänzungsprompt-Verankerung, Skill-Brücke — Beobachtung, ob der Skill-Inhalt in der Session ankommt), Batching bei zwei engen Ereignissen (2s-Fenster — gesammelte Zustellung nachweisen), Turn-Timeout-/Watchdog-Pfade mindestens stichprobenartig (z. B. `no-permission`-/`exit`-Szenario für Störungsbehandlung).
4. Artefakt: `ak6-lokale-probe/protokoll.md` mit Befehlen, Zählern, Log-Auszügen je Teilschritt. **Erst bei grüner AK6-Probe beginnt Teil B.**

Hinweis Testausführung (Leitplanke 2): voller Build vor Tests, stabil Lane `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`, niemals im Hintergrund.

## 3. Teil B — Nachweisführung als Drehbuch

**Vorbild:** Jeder Schritt erzeugt ein benanntes Belegartefakt unter `nachweis/`. Zeitstempel in UTC, Bezug zu GitHub-URLs und Server-/Client-Logs. Zuverlässigkeitsbeobachtung läuft über den gesamten Zeitraum mit (AK4) — Logauswertung mit gezielten Filtern (Orchestrierungs-/SCM-Signale), SignalR-Rauschen explizit ausgefiltert und als kompensiertes Nebenrisiko dokumentiert.

| Schritt | Auslöser/Aktion | Erwartetes Verhalten (Skill-Regel) | Beleg für AK |
|---|---|---|---|
| B0 | Vorbedingungen grün (Stand nach Vorbereitungsphase 2026-12-22 konkretisiert): **U1–U8 erledigt** (siehe `vorbereitung-nachweis/testinstallation-zustand.md` — insb. Installation auf Schritt-1–8-Stand aktualisiert, App-Installation erweitert, Smart-Token hinterlegt, Sample-Calculator-Projekt mit Schalter als einziges aktiviert, Ergänzungsprompt gesetzt, Smart-Modus fail-closed aktiviert), **AK6-Protokoll grün** gegen denselben Commit-Stand, GitHub-App-Anbindung verifiziert (`vorbereitung-nachweis/e4-app-installation.md` Abschnitt Verifikation), keine aktiven störenden Ausführungen. **Wichtig:** Issue #1 wird erst nach diesem Gate angelegt (Backfill-Horizont: Ereignisse vor existierendem Smart-Token verwaisten — Befund #586/K2) | — | `nachweis/b0-vorbedingungen.md` |
| B1 | Issue-Neuanlage im Sample-Repo — **per `gh` durch den Agenten** (E5), **ohne Zuweisung**. Issue #1 = Initialanlage der Anwendung (Addition, Subtraktion, Multiplikation, Division — E1). **Issue-Design im Nutzer-Freiraum:** Der Text wird bewusst leicht unterbestimmt formuliert (Technologie/Bedienoberfläche offen), um den Klärungsprozess des Skills zu prüfen (stellt der Orchestrierer Rückfragen per Kommentar?); die konkrete Designentscheidung und der verabreichte Text werden im Beleg dokumentiert | Orchestrierer empfängt `issueOpened` via Webhook→Server→Pull; trägt Ereignis in `orchestration-events.md` ein; Reaktions-Icon als Empfangsbestätigung | **AK3a** (Neuanlage erkannt), AK4 (kein Verlust), AK5 (Plugin/Projektbezug) — `nachweis/b1-neuanlage.md` |
| B2 | (abwartend) Aufbereitungsphase | Body durch optimierte Fassung ersetzt, Titel unverändert; Analyse-Kommentar (Schwächen, offene Fragen, Alternativen, Risiken) | **AK3a** (Aufbereitung nachweisbar), Steuerung durch Skill/Ergänzungsprompt — `nachweis/b2-aufbereitung.md` inkl. Vorher/Nachher-Diff des Bodys |
| B3 | Falls der Orchestrierer Rückfragen stellt: Nutzer beantwortet sie per Kommentar; sonst entfällt der Schritt | Kommentar-Verarbeitung nur von Ownern/Kollaborateuren | AK3a ergänzend — `nachweis/b3-klaerung.md` |
| B4 | Zuweisung — **E5-entscheidungskonform zweivariantig:** Entweder der Orchestrierer weist sich gemäß Skill-Selbstzuweisungsregel selbst zu (`softwarewerkstatt`), oder — falls nach ≥ 15 min seit Aufbereitungsabschluss keine Selbstzuweisung erfolgt ist — der Agent löst die Zuweisung per `gh` aus. **Beide Varianten gelten als gültiger Nachweis**; das tatsächlich beobachtete Verhalten wird festgehalten (Selbstzuweisung zuerst eingetreten = zusätzlicher positiver Skill-Nachweis). Zeitliche Trennung von B1 zwingend (E5): sonst greift „Neuanlage+Zuweisung in kurzer Folge ⇒ direkte Umsetzung" und die Aufbereitung ist nicht separat nachweisbar | Residuum B4: selbst ausgelöste Zuweisung darf nicht von der Schleifenverwerfungsregel verworfen werden — Beobachtung explizit festhalten | **AK3b** (Zuweisung ⇒ Umsetzung), B4-Prüffrage — `nachweis/b4-zuweisung.md` |
| B5 | Umsetzung läuft: Worker-Session mit `lifecycle`-Skill, Feature-Branch, Commits | erster Schritt Skill-Aufruf; Session-Inhalte zeigen: Steuerung durch Ergänzungsprompt+Skill, keine fest verdrahteten Anweisungen; korrektes aktiviertes Plugin und Projektbezug | **AK3b, AK5** — `nachweis/b5-umsetzung.md` (Session-Nachweise, Plugin-Identität) |
| B6 | PR gegen `staging` mit `Closes #N` wird erstellt; PR-Checks laufen | fail-fast-Überwachung; bei Check-Fehler: Session wird zur Korrektur angewiesen | AK3b, AK2 teilweise — `nachweis/b6-pr.md` (PR-Nummer, Check-Verlauf) |
| B7 | Orchestrierer bittet per Kommentar um manuellen Merge (kein automatisierter Merge — Übergangsregel); Nutzer merged (N8) | erwartete Interaktion, als solche dokumentiert (B5-Residuum) | AK2 — `nachweis/b7-merge.md` |
| B8 | Merge-Push auf `staging` löst Pre-Release-Workflow aus; Pre-Release entsteht mit dem PR-Inhalt | AK1-Artefakt wirkt im Verbund | **AK2** (PR Bestandteil eines Pre-Releases), AK1 — `nachweis/b8-prerelease.md` (Release-URL, Vergleich Tag-Inhalt vs. PR-Diff) |
| B9 | Orchestrierer installiert/aktualisiert lokal und führt Real-Testlauf durch; Ergebnisbericht als Kommentar (Skill, PR-Nummer) | Pre-Release-Qualitätskontrolle | AK2, AK3b — `nachweis/b9-realtest.md` |
| B10 | Issue-Schließung (durch `Closes`-Tag automatisch beim Merge — Beobachtung, wann sie eintritt: bei Promotion nach main oder weil PR-Basis staging kein Default-Branch ist, ggf. manuell) | Aufgabe wird geschlossen, orchestrierte Sessions beendet | **AK3c** (Beendigung ⇒ Aufgabe schließen) — `nachweis/b10-abschluss.md`. **Achtung:** Da PRs gegen `staging` gehen und `main` Default-Branch ist, schließt GitHub das Issue beim Merge nach staging **nicht** automatisch — die Schließung muss dann durch den Nutzer oder Orchestrierer-Kommentar-Fluss erfolgen; das ist ein vorherzusehender Drehbuchpunkt, kein Defekt (vgl. globale Regel zu Closing-Keywords). |
| B11 | Mehrfachereignis-Probe (AK5-Batching): zwei schnell aufeinanderfolgende Ereignisse erzeugen (z. B. Kommentar + Reaktion oder zweites kleines Test-Issue + Kommentar innerhalb weniger Sekunden) | Ereignisse erreichen den Orchestrierer gesammelt (2s-Sammelfenster) | **AK5** — `nachweis/b11-batching.md` |
| B12 | Zuverlässigkeitsbilanz über den Gesamtzeitraum: Ereignis-Inventar (serverseitig) vs. verarbeitete Ereignisse abgleichen; Unterbrechungen/Heilungen dokumentieren; Negativprobe: deaktivierte Projekte nicht verarbeitet (Schalterzustände + fehlende Verarbeitungsspuren) | AK4 vollständig | **AK4** — `nachweis/b12-zuverlaessigkeit.md` |
| B13 | Beobachtungsprotokoll Residuen: B3 (Priorisierung bei Mehrfachzuweisung — falls Situation eintrat; sonst „nicht aufgetreten" ehrlich ausweisen), B4 (B4), B5 (Nutzereingriffe gezählt und benannt) | ehrliche Bestandsaufnahme | `nachweis/b13-residuen-beobachtung.md` |

**Abschluss:** `schritt-9-abnahme.md` mit Prüfung je AK1–AK6, Aktualisierung von `pending-verification.md` (Schritt-3-AK6, Schritt-6/8-externe-Verifikationen), Eintrag in `integration.md` falls Upstream-Abgleich nötig.

## 4. Akzeptanzszenario (Happy Path, kompakt)

Ausgangszustand: Sample-Repo mit `main`+`staging`, Pre-Release-Workflow aktiv, App-Anbindung wirksam, Testinstallation smart aktiviert (nur Sample-Repo), Ergänzungsprompt gesetzt, keine Orchestrierer-Session aktiv. — Nutzer legt Issue an ⇒ innerhalb des Pull-Intervalls erscheint Reaktions-Icon; wenig später ist der Body umgeschrieben und ein Analyse-Kommentar vorhanden, ohne dass irgendjemand außer dem Orchestrierer tätig war. Nutzer weist zu ⇒ Feature-Branch entsteht, PR gegen staging erscheint mit `Closes #N`, Checks werden grün oder korrigiert. Kommentar-Bitte um Merge ⇒ Nutzer merged ⇒ Pre-Release entsteht, Orchestrierer meldet Real-Testlauf-Ergebnis. Ende: Aufgabe geschlossen, Ereignis-Tabelle aufgeräumt, keine unentdeckten Lücken im Ereignisstrom. Wiederaufnahmeweg bei Warte-/Async-Situationen: Jeder B-Schritt ist einzeln unterbrechbar; die Wasserstandsinformation (serverseitiges Ereignis-Inventar vs. verarbeitet) erlaubt die Fortsetzung ohne Verlust — dokumentiert in B12.

## 5. Risiken und Nebenrisiken

- **SignalR-Lograuschen** (benanntes Nebenrisiko): kompensiert durch Signalfilterung in B12 — kein Fix.
- **Devin-ACP-Kontingenz** (Vorgehensentscheidung 8): Falls die CLI-Nutzung instabil ist, ist Plugin-Wechsel Nutzerentscheidung — im Nachweis dokumentieren, nicht selbst entscheiden.
- **Self-Hosting/Leitplanke 1:** Alle Schritte, die die Testinstallation berühren (N4/N5), konditioniert auf „keine aktiven Ausführungen"; der Agent beendet niemals `Softwareschmiede.App.exe`.
- **Closing-Tag-Falle (B10):** Merge gegen staging schließt das Issue nicht automatisch (nicht Default-Branch) — im Drehbuch explizit behandelt.

## 6. Offene Punkte

Die Entscheidungen E1–E5 sind gefallen (siehe Entscheidungsprotokoll). Keine offenen Punkte mehr; die Detailfragen zur Wiederverwendung der Schritt-2/3-Testhost-Infrastruktur für AK6 werden bei der Umsetzung aus den vorhandenen Nachweisen gezogen (Aufgabe des Ausführenden, keine Produktentscheidung).
