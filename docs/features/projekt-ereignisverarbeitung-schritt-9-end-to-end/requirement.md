# Anforderung — Schritt 9: End-to-End-Nachweis an einer Beispielaufgabe im Sample-Calculator-Repository

**Anforderungstyp:** Feature-Wunsch (Nachweis-/Integrationsaufgabe, kein Produktcode-Feature im engeren Sinn)
**Quelle:** `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Abschnitt „Schritt 9" (Projekt „Zuverlässige Ereignisverarbeitung und smarte Orchestrierung"), Abhängigkeiten: Schritte 6, 7, 8 (transitiv 1–5) — alle abgenommen und gemergt.
**Datum der Übersetzung:** 2026-12-22

## Ausgangslage

Die funktionale Kette der smarten Orchestrierung ist in den Schritten 1–8 vollständig implementiert und abgenommen:

- Per-Projekt-Schalter für die smarte Orchestrierung (Schritt 1)
- Server-Fanout mit Backfill-Horizont, Update-Trigger, Fehlersichtbarkeit (Schritt 2), produktiv deployed auf `mstromberg.ddns.net` (Stand 1.86.0-rc.1+)
- Zuverlässiger Pull-Abruf mit Zwei-Token-Modell und fail-closed Aktivierung (Schritt 3)
- Verarbeitungskontinuität des Orchestrierungs-Hosts inkl. Watchdog und Turn-Timeout 10 min (Schritt 4)
- Projektzuordnung fail-closed mit Fairness, Ende des NotApplicable-Loops (Schritt 5)
- Generischer Prompt-Vertrag: verankerter Ergänzungsprompt, Orchestrierer-Skill-Brücke, drei deterministische MCP-Barrieren, Session-Fingerprint-Revokation (Schritt 6)
- Orchestrierer-Batching mit festem 2s-Sammelfenster (Schritt 7)
- Nutzererstellter und abgenommener Event-Behandlungs-Skill `softwareschmiede-scm-events`, installiert unter `%USERPROFILE%\.agents\skills\` (Schritt 8)

Was fehlt, ist der Gesamtnachweis: Die Kette wurde noch nie als Ganzes, mit echten GitHub-Webhooks, gegen den produktiven Status-Server, in der produktiven Testinstallation des Nutzers und mit einer echten Aufgabe durchlaufen.

## Fachliche Anforderung

### Teil A — Vorbereitung des Repositories und der Testinstallation

1. Im Repository `martin-stromberg/Sample-Calculator` (public, „Testrepository für automatisierte Aufgabenbearbeitung"):
   - `staging`-Branch einrichten (fehlt)
   - Minimaler, funktionierender Pre-Release-Workflow: Merge/Push nach `staging` erzeugt bzw. befüllt ein Pre-Release — angelehnt an den Staging-Workflow des Softwareschmiede-Repositories (`.github/workflows/staging-ci.yml`), aber minimal
   - PR-Checks für PRs gegen `staging` (angelehnt an `pr-staging-ci.yml`, minimal), damit die Orchestrierer-Regel „PR-Checks überwachen (fail-fast)" überhaupt greifen kann
2. GitHub-App-Anbindung des Status-Servers auf das Sample-Calculator-Repository ausdehnen, sodass dessen Webhooks (Issues, PRs, Checks) den Server erreichen.
3. Testinstallation des Nutzers: Per-Projekt-Schalter (Schritt 1) so setzen, dass **nur** das Sample-Calculator-Repository verarbeitet wird — alle übrigen Projekte bleiben nachweislich deaktiviert. Smart-Verarbeitungsmodus (`scm.processing.mode`) aktivieren, sofern nicht geschehen; Token für die smarte Orchestrierung hinterlegen (Zwei-Token-Modell, Schritt-3-Entscheidung); Ergänzungsprompt mit Skill-Verweis konfigurieren (Dokumentation aus Schritt 8).
4. Test-Issues im Sample-Calculator dürfen erstellt werden.

### Teil B — Nachweisführung

Eine reale Beispielaufgabe wird vollständig automatisiert über die gesamte Kette umgesetzt:

`GitHub-Webhook → Status-Server (Fanout) → Zwischenspeicherung → Pull-Abruf → Orchestrierungs-Host → Worker-Session`

Konkret durchlaufene Behandlungsweisen — gesteuert allein durch Ergänzungsprompt und Skill `softwareschmiede-scm-events` des Nutzers, nicht durch fest verdrahtete Anweisungen:

1. **Issue-Neuanlage ⇒ Aufbereitung:** Der Orchestrierer prüft die Beschreibung, ersetzt den Body durch eine optimierte Fassung (Titel unverändert) und dokumentiert die Analyse in einem Kommentar.
2. **Zuweisung an `softwarewerkstatt` ⇒ Umsetzung:** Bearbeitung mit Skill-Aufruf (`lifecycle`), Feature-Branch, PR gegen `staging` mit Closing-Tag (`Closes #N`), PR-Checks-Überwachung fail-fast. Übergangsweise (Review-Session technisch nicht verfügbar): kein automatisierter Merge — Kommentar-Bitte an den Nutzer, manueller Admin-Merge ist erwartete, eingeplante Nutzerinteraktion (Residuum B5 aus Schritt 8).
3. **Beendigung ⇒ Aufgabe schließen:** Nach Merge entsteht ein Pre-Release; der Orchestrierer installiert/aktualisiert die lokale Instanz und führt einen Real-Testlauf durch; die Issue-Schließung schließt die Aufgabe bzw. beendet die orchestrierten Sessions.

Der Nachweis umfasst die **Zuverlässigkeitsbeobachtung** über den gesamten Zeitraum. **Benanntes Nebenrisiko:** Die SignalR-Reconnect-Flut der Remote-Übersicht (bis ca. 100 MB Log/Tag, Nicht-Ziel des Projekts) erzeugt Lograuschen in derselben Installation — die Nachweisführung benennt und kompensiert das durch gezielte Filterung der relevanten Signale, ohne den Befund zu beheben.

## Akzeptanzkriterien

| # | Kriterium | Verifikation |
|---|-----------|--------------|
| AK1 | Das Sample-Calculator-Repository verfügt über einen `staging`-Branch und einen minimalen, funktionierenden Pre-Release-Workflow; die GitHub-App-Anbindung liefert Webhooks des Repos an den Status-Server. | externe Verifikation — GitHub-Repository des Nutzers, GitHub-App-/Server-Administration |
| AK2 | Die Beispielaufgabe wurde ohne manuellen Eingriff in die Verarbeitungskette vollständig umgesetzt; das Ergebnis ist ein gemergter Pull Request, der Bestandteil eines Pre-Releases ist. (Der manuelle Admin-Merge als Skill-Übergangsregel und die Pre-Release-Qualitätskontrolle sind keine „Eingriffe in die Verarbeitungskette", sondern vom Skill vorgesehene Interaktionen.) | externe Verifikation — produktiver Status-Server, echte GitHub-Webhooks, Testinstallation, Sample-Calculator-Repository |
| AK3 | Die drei Event-Behandlungsweisen (Neuanlage ⇒ Aufbereitung, Zuweisung ⇒ Umsetzung mit PR, Beendigung ⇒ Aufgabe schließen) sind jeweils nachweisbar — gesteuert durch Ergänzungsprompt und Skill des Nutzers, nicht durch fest verdrahtete Anweisungen. | externe Verifikation — wie oben |
| AK4 | Kein lautloser Ereignisverlust und keine unentdeckte Unterbrechung während des gesamten Nachweises; Störungen wurden mit verwertbarer Meldung behandelt oder automatisch geheilt; deaktivierte Projekte wurden nachweislich nicht verarbeitet. | externe Verifikation — wie oben |
| AK5 | Die Aufgabe wurde mit dem projektkonfigurierten, aktivierten Plugin und dem richtigen Projektbezug umgesetzt; bei Mehrfachereignissen erreichten diese den Orchestrierer gesammelt (Batching, 2s-Sammelfenster). | externe Verifikation — wie oben |
| AK6 | Vor der externen Nachweisführung ist die Kette lokal probehalber durchlaufen: Webhook-Simulation gegen lokalen Server-Testhost, Pull, Orchestrierung mit Testserver/CLI (`Softwareschmiede.AcpTestServer`). | lokal verifizierbar |

## Verbindliche Randbedingungen (Nutzer-Leitplanken)

1. **Niemals** die Softwareschmiede-Instanz beenden oder neustarten, solange Ausführungen laufen; niemals eigenmächtig `Softwareschmiede.App.exe` killen (Self-Hosting-Risiko). Geplante Neustarts der Testinstallation nur nach Prüfung aktiver Ausführungen, im Zweifel Nutzer fragen.
2. Niemals `dotnet test` im Hintergrund; voller Build vor Tests, kein `--no-build`; stabile Lane mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` und `--filter "Category!=OsInterface"`.
3. Produktentscheidungen (Ausgestaltung des minimalen Pre-Release-Workflows, Beispielaufgaben-Wahl, App-Installationsumfang im Sample-Calculator, Initial-Inhalt des leeren Repos) **nicht still entscheiden** — als Entscheidungsvorlagen eskalieren.
4. Kein `> nul` in bash — `/dev/null` verwenden.

## Beobachtungspunkte aus der Schritt-8-Abnahme (Residuen, in den Nachweis einzubeziehen)

- **B3 — Priorisierung bei Mehrfachzuweisung:** Der Skill benennt keine Warteschlangen-/Priorisierungslogik außer Security-Vorrang; bei zwei klärungsfreien Issues während laufender Bearbeitung muss der Orchestrierer improvisieren. Im Nachweis beobachten und dokumentieren, wie er sich verhält.
- **B4 — Schleifenregel vs. selbst ausgelöste Zuweisung:** Die Selbstzuweisung des Orchestrierers erzeugt ein echtes `issueAssigned`-Ereignis des eigenen Accounts. Sie darf nicht von der Verwerfungsregel für selbst ausgelöste Ereignisse erstickt werden — sie ist der „vorgesehene Startpunkt der Fortsetzung". Prüffrage im Nachweis.
- **B5 — Manueller Merge ist erwartete Interaktion:** Bis zur Mehr-Sessions-Fähigkeit endet der Happy-Path mit der Kommentar-Bitte um manuellen Merge — in der Nachweisführung einplanen, nicht als Verstoß werten.

## Mitlaufende externe Verifikationen (aus `pending-verification.md`, in diesem Schritt mit erledigbar)

- Schritt 3, AK6: Aktivierung + Pull in der produktiven Testinstallation (Token „Smarte Orchestrierung", Zwei-Token-Modell) — Voraussetzung für Teil B und zugleich durch ihn verifiziert.
- Schritt 6/8 extern: Reale CLI-Entdeckbarkeit des Skills durch die Orchestrierer-Session; produktive Ergänzungsprompt-Konfiguration.

## Scope-Klärung

**Verarbeitungseinheit:** ein Nachweis-Durchlauf (eine Beispielaufgabe, ein Issue) im Sample-Calculator; Vorbereitungsartefakte im Repo und in der Testinstallation.
**Auslösende Ereignisse:** Issue-Neuanlage, Kommentare, Zuweisung, PR-Checks, Merge, Issue-Schließung — echte GitHub-Webhooks.
**Erwartete Wirkung:** vollständige automatisierte Umsetzung bis zum Pre-Release inkl. Real-Testlauf.

**Scope-Ausschlüsse:**
- Kein Produktcode-Feature im Softwareschmiede-Repo — gefundene Defekte während des Nachweises werden dokumentiert und nur mit Nutzerentscheidung (oder als eigenständige Folgeissues) behoben; unmittelbar blockierende Minimalkorrekturen nach Lifecycle-Regeln dokumentiert.
- SignalR-Reconnect-Flut bleibt Nicht-Ziel (nur benanntes Nebenrisiko mit Kompensation in der Auswertung).
- Kein automatisierter Merge (Übergangsregel des Skills); Merge gegen `main` niemals automatisiert — Promotion staging → main ist im Sample-Calculator nicht Teil des Nachweises, sofern nicht anders entschieden.
