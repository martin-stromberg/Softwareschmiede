# Testinstallation — Zustandsaufnahme (lesend, ohne Eingriff) und erforderliche Nutzerhandlungen

**Datum:** 2026-12-22 · **Methode:** ausschließlich lesender Zugriff auf `C:\Users\Martin\AppData\Local\Softwareschmiede\softwareschmiede.db` (SQLite, `mode=ro`) und Datei-Metadaten. **Kein Neustart, kein Schreibzugriff, kein Eingriff in die laufende Instanz** (Leitplanke 1).

## KRITISCHER BEFUND: Die Testinstallation enthält die Schritt-1–8-Funktionalität NICHT

| Nachweis | Beobachtung |
|---|---|
| `__EFMigrationsHistory` der produktiven Datenbank | letzte angewendete Migration: `20261216202100_AddOrchestrationSessionPluginId` (Stand 2026-12-16) |
| Im Projektrepo vorhandene neuere Migrationen | `20261220190810_AddProjectSmartOrchestrationEnabled` (Schritt-1-Schalter!), `20261222062838_AddOrchestrationSessionFingerprint` (Schritt 6) — **nicht angewendet** |
| `Projekte`-Tabelle | Spalte `SmartOrchestrationEnabled` **existiert nicht** in der produktiven DB |
| `Softwareschmiede.App.dll` unter `C:\Users\Martin\Desktop\Softwareschmiede` | Dateiänderungsdatum **2026-12-04** — die DLL ist älter als die neueste angewendete Migration (2026-12-16), was darauf hindeutet, dass die Instanz zeitweise auch aus anderen Quellen (ggf. Build-Ausgabe) lief bzw. das Desktop-Verzeichnis nicht die zuletzt laufende Bereitstellung ist. **Vor jeder Aktualisierung muss der Nutzer klären/bestätigen, welches Verzeichnis die tatsächlich genutzte Installation ist.** |

**Konsequenz:** Vor dem externen Nachweis (Teil B) muss die Testinstallation auf einen Stand aktualisiert werden, der **alle** Schritte 1–8 enthält. Da die Schritte 6/7/8 erst in diesen Tagen (bis 2026-12-22) gemergt wurden, ist dafür voraussichtlich ein **Pre-Release vom aktuellen `staging`-Stand des Softwareschmiede-Repos** erforderlich — zu prüfen, ob bereits ein ausreichend neues Pre-Release existiert; andernfalls muss eines erzeugt werden (Push/Promotion der Projektstände nach `staging`). Die Aktualisierung erfordert zwingend einen **Neustart der Instanz** → Nutzerhandlung unter Leitplanke 1 (keine aktiven Ausführungen; der Nutzer führt sie selbst durch, weil die laufende Instanz ggf. die Agentensession hostet).

## Einstellungszustand (lesend erhoben)

| Schlüssel (`AppEinstellungen`) | Wert | Bewertung für Teil B |
|---|---|---|
| `scm.processing.mode` | `0` = **ClassicMonitoring** | Smart-Modus ist **deaktiviert** — muss auf `1` (SmartOrchestration) umgestellt werden; das fail-closed Gating erzwingt dabei Diagnose + erfolgreiche Pull-Probe (ScmProcessingModeService). |
| `scm.observation.mode` | `0` | klassisch — wird im Smart-Modus implizit ersetzt |
| `status.remote.enabled` | `True` | ok |
| `status.remote.url` | `https://mstromberg.ddns.net/softwareschmiede` | ok — produktiver Server |
| `scm.processing.orchestration.plugin` | `devin-acp` | ok — projektkonfiguriertes Plugin |
| `scm.plugin.default` | `GitHub` | — |
| `scm.monitoring.enabled` | `True` | klassische Überwachung aktiv |
| `scm.prompt.append.general` | **belegt, aber mit dem ALTEN Worker-Prompt** („Verbindlicher Ablauf für Entwicklungsaufgaben … lifecycle-Skill … UI-Änderung = jede Änderung an XAML …"). Das ist **nicht** der in Schritt 8 empfohlene Orchestrierer-Ergänzungsprompt („Beachte den Skill `softwareschmiede-scm-events` …"). **Konfliktpunkt, siehe unten.** | muss fachlich entschieden werden |
| Smart-Orchestration-Token | nicht in der DB (CredentialStore-Ziel `Softwareschmiede:RemoteStatus:SmartOrchestrationToken` — Windows-Anmeldeinformationsverwaltung; Inhalt/Existenz lesend nicht eindeutig prüfbar ohne interaktive Auswertung) | Nutzer muss Token gemäß Schritt-3-Zwei-Token-Modell hinterlegen (serverseitig als „Smarte Orchestrierung" registriert) |

## Projekt-/Repo-Bestand

- **22 GitHub-Repositories** konfiguriert (`GitRepositories`, nahezu alle `Aktiv=1`, `IssueAufbereitungAktiv=1`), u. a. FinanceManager, Softwareschmiede, Event-Manager, … — **Sample-Calculator ist NICHT darunter** und muss als Projekt mit Repository angelegt werden.
- Für die AK4-Negativprobe („deaktivierte Projekte wurden nachweislich nicht verarbeitet") stehen nach dem Update alle übrigen Projekte mit `SmartOrchestrationEnabled = false` zur Verfügung — die Negativprobe ist also reichlich vorhanden; dokumentiert wird stellvertretend ein benanntes Projekt (Vorschlag: `Softwareschmiede`, weil dort während des Nachweiszeitraums am ehesten echte Ereignisse anfallen und die Nichtverarbeitung damit aussagekräftig ist).

## Konfliktpunkt Ergänzungsprompt (N3) — Eskalationsbedarf

Der vorhandene Inhalt von `scm.prompt.append.general` ist ein **Worker-orientierter** Ablaufprompt aus der klassischen Ära (verweist auf `~/.devin/skills/lifecycle`, XAML-E2E-Nachweise etc.). Der Schritt-8-Ergänzungsprompt ist **Orchestrierer-orientiert** („Beachte den Skill softwareschmiede-scm-events …"). Offene fachliche Frage an den Nutzer:

1. Soll der bestehende Inhalt **ersetzt** werden (das Repo Sample-Calculator ist der einzige smart verarbeitete Kontext; der alte Prompt war für die klassische Welt gedacht, die im Smart-Modus ohnehin nicht läuft)?
2. Oder **kombiniert** werden (alter Text + Skill-Verweis)? Risiko: widersprüchliche Anweisungen (alter Text verlangt z. B. XAML-Screenshot-Nachweise, die im Taschenrechner-Kontext irrelevant sind, und verweist auf Devin-Skill-Pfade, die in der Orchestrierer-Session so nicht gelten müssen).
3. Klärungsvorschlag des Agenten: **Ersetzen** durch den Schritt-8-Wortlaut, ggf. ergänzt um einen projektbezogenen Ergänzungsprompt am Sample-Calculator-Projekt selbst (Installations-/Testlauf-Anweisung für den Pre-Release-Realtest: „Release-ZIP herunterladen, entpacken, Testlauf gemäß README") — die projektbezogene Ergänzung ist ohnehin der vorgesehene Ort für Repo-Spezifika.

## Erforderliche Nutzerhandlungen — konkrete Handlungsanweisung (Reihenfolge verbindlich)

**Vorbemerkung Leitplanke 1:** Alle Schritte, die die Instanz betreffen, nur bei nachweislich keinen aktiven Ausführungen; die Instanz nicht durch den Agenten beenden lassen — der Nutzer führt Update/Neustart selbst durch.

1. **U1 — Bestandsklärung:** Bestätigen, welche Installation die produktive Testinstallation ist (Desktop-Verzeichnis vs. andere Bereitstellung; DLL-Stand 2026-12-04 vs. DB-Migrationen 2026-12-16 ist inkonsistent).
2. **U2 — Installation aktualisieren:** Auf ein Pre-Release mit Stand ≥ allen Schritt-1–8-Merges (Migrationen bis mindestens `20261222062838`). Ggf. muss vorher ein Pre-Release vom aktuellen staging erzeugt werden — der Agent kann den Merge-/Release-Stand prüfen und melden, ob ein ausreichendes Pre-Release existiert.
3. ~~U3 — GitHub-App-Installation erweitern~~ **ENTFÄLLT** (Nutzerbestätigung 2026-12-22: App ist für alle Repositories installiert).
4. **U4 — Smart-Token hinterlegen:** In der Server-Administration (serverseitig) liegt/entsteht ein Token der Consumer-Art „Smarte Orchestrierung"; dieses in den Remote-Status-Einstellungen der App im Feld „Token für die smarte Orchestrierung" eintragen.
5. **U5 — Projekt anlegen:** Sample-Calculator als Projekt mit GitHub-Repository `https://github.com/martin-stromberg/Sample-Calculator` anlegen/verknüpfen; `SmartOrchestrationEnabled` nur dort aktivieren; bei allen übrigen Projekten deaktiviert lassen.
6. **U6 — Ergänzungsprompt setzen** (nach Klärung des Konfliktpunkts oben): globaler Text = Schritt-8-Wortlaut; optional projektbezogener Prompt am Sample-Calculator mit Realtest-Anleitung.
7. **U7 — Smart-Modus aktivieren** (Einstellungen → Smarte Orchestrierung): Das fail-closed Gating führt Diagnose + Pull-Probe aus; erst bei Erfolg wird der Modus aktiv. Etwaige Gate-Begründungen (Reasons) dem Agenten melden oder im Log belassen — sie sind Teil der AK3/AK4-Beleglage.
8. **U8 — Bereitschaft melden:** Danach beginnt der Agent mit Teil B (Drehbuch B0). Wichtig: Issue #1 wird erst nach dieser Meldung angelegt (Backfill-Horizont, siehe e4-Dokument).

**Was der Agent bei gegebener Freigabe selbst übernehmen könnte** (alternativ zu U5/U6): Das direkte Schreiben in die SQLite-Datenbank der laufenden Installation ist **nicht** zulässig (Konfigurationsintegrität, laufende Instanz, EF-Migrationen). Die Konfiguration muss über die UI der Anwendung erfolgen — der Agent kann dabei höchstens die exakten Texte/Schritte liefern (geschehen hiermit). Ausnahme: nichts.

## Nachtrag 2026-12-22 — Entscheidungen und Promotion-Stand

- **Ergänzungsprompt-Konflikt (N3/U6): ENTSCHIEDEN — Ersetzen.** Der alte Worker-Prompt wird durch den Schritt-8-Wortlaut ersetzt („Beachte den Skill `softwareschmiede-scm-events` und folge seinen Anweisungen. Er enthält dein verbindliches fachliches Regelwerk für den Umgang mit den SCM-Ereignissen dieses Repositorys.").
- **Update-Vorgehen (U2): ENTSCHIEDEN — Der Agent prüft laufend selbst die aktiven Ausführungen** (lesend, über die SQLite-Datenbank: `Aufgaben` mit `LaufStatus='Laeuft'` und frischem `LastActivityUtc`-/Heartbeat-Zeitstempel, millisekundenbasiert) und schlägt ein geeignetes Fenster vor; die finale Freigabe liegt beim Nutzer.
- **Promotion vorbereitet:** Branch `projekt-ereignisverarbeitung` (77 Commits, Schritte 1–8) auf origin gepusht, PR #589 gegen `staging` erstellt. Nach Merge entsteht das Pre-Release, das die Testinstallation für Teil B benötigt.
- **Offene Auslegungsfrage an den Nutzer (noch unbeantwortet):** Gelten `WartetAufEingabe`-Aufgaben (Heartbeat frisch, aber keine aktive Berechnung) als blockierende „laufende Ausführungen" im Sinne der Leitplanke, oder nur `Laeuft`-Aufgaben?

## Nachtrag 2 — Promotion durchgeführt (2026-12-22)

- PR #589 nach staging **gemergt** (Merge-Commit, 13:52 UTC) — nach unabhängigem Review der drei CI-Fix-Commits (Freigabe, nur niedrige Hinweise)
- CI-Serie der Promotion fand und fixte **drei echte Produktivbugs**: Audit-Durability-Gap (`fa55edb4`), Probe-Root-Cleanup-Race (`fa55edb4`), Sammelfenster-Umgehung durch Transaktionslücke (`3f29250b`)
- Pre-Release-Build auf staging läuft; sobald verfügbar, ist U2 (Installationsupdate) vorbereitet — Ausführung im freien Fenster nach Leitplanke 1 mit Nutzerfreigabe
- Review-Residuen (niedrig, kein Blocker): Audit-Insert umgeht Service-Validierung (Fail-closed-Kopplung des Abschlusses an Audit-Schreibbarkeit — bewusst); Kommentar zur Busy-Spin-Begründung gilt nur bei leerem Semaphor; Cleanup-Retry cancellation-blind (10s harte Obergrenze, vertretbar); Testlücken Vollbatch-Ausnahme/recoveryOnly-Bypass


## Nachtrag 3 — Konfiguration abgeschlossen, Korrekturen (2026-12-22)

- **KORREKTUR Ergänzungsprompt-Zielfeld:** Das richtige Feld ist der in Schritt 6 geschaffene „Globale Orchestrierungs-Prompt" (Tabelle `OrchestrationPrompts`, Key `global`) — NICHT `scm.prompt.append.general` (das ist der klassische Worker-Anhänge-Prompt und wird von der Orchestrierung nicht verwendet). Nutzer hat korrekt hinterlegt; verifiziert lesend: exakt der Schritt-8-Wortlaut.
- **Befund Reihenfolge-Abhängigkeit:** Der Per-Projekt-Schalter war in der UI erst nach der globalen Smart-Modus-Aktivierung setzbar — die in diesem Dokument beschriebene Reihenfolge war damit unmöglich. Fachlich sind beide Filter unabhängig; als Produktbefund (UX) registriert.
- **Verifizierter Endzustand:** `scm.processing.mode = 1` (aktiv — fail-closed-Gate mit Diagnose+Pull-Probe bestanden, erledigt nebenbei Schritt-3-AK6 extern), Schalter ausschließlich am Projekt Sample-Calculator aktiv (von 23).
- **B0 abgeschlossen:** Issue #1 im Sample-Calculator angelegt (bewusst ohne Technologie-Vorgabe — Designentscheidung im Freiraum des Nutzers, um Aufbereitungs-/Klärungsverhalten zu prüfen). Nachweisführung Teil B läuft.
