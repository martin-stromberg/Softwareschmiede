# 🔨 Softwareschmiede

> KI-gestützter Softwareentwicklungs-Workflow als lokale Windows-Desktopanwendung.

[![Pre-Release](https://github.com/martin-stromberg/Softwareschmiede/actions/workflows/staging-ci.yml/badge.svg)](https://github.com/martin-stromberg/Softwareschmiede/actions/workflows/staging-ci.yml)
[![Release](https://github.com/martin-stromberg/Softwareschmiede/actions/workflows/release.yml/badge.svg)](https://github.com/martin-stromberg/Softwareschmiede/actions/workflows/release.yml)
[![Projektseite](https://img.shields.io/badge/Projektseite-martin--stromberg.github.io%2FSoftwareschmiede-blue)](https://martin-stromberg.github.io/Softwareschmiede/)
[![License](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

Softwareschmiede bündelt Projektverwaltung, Aufgabensteuerung, Git-Workflows und KI-CLI-Ausführung in einer nativen WPF-Anwendung. Die Oberfläche läuft lokal unter Windows, speichert Arbeitsdaten in SQLite und lädt SCM-, KI- und IDE-Plugins zur Laufzeit aus dem `plugins/`-Verzeichnis.

## Überblick

- **UI:** WPF auf `.NET 11` (`src/Softwareschmiede.App`)
- **Kernlogik:** Application/Domain/Infrastructure in `src/Softwareschmiede`
- **Persistenz:** SQLite via EF Core
- **Logging:** Serilog (Konsole + Rolling File)
- **Plugin-Modell:** GitHub, BitBucket, Local Directory, GitHub Copilot, Claude CLI, Codex, Devin
- **Tests:** xUnit, FluentAssertions, Moq, FlaUI-E2E

## Kernfunktionen

- **Projekt- und Aufgabenverwaltung** mit lokalem Aufgabenstatus, Protokollierung und To-Do-Listen
- **Repository-Eindeutigkeit über kanonisierte Adressen:** Schreibweisen wie `https://github.com/owner/repo.git`, `git@github.com:owner/repo.git` und `owner/repo` werden als dasselbe Repository erkannt; doppelte Zuordnungen werden verständlich abgelehnt, historische Mehrfachzuordnungen aus Altbeständen werden in der Projektdetailansicht als auflösbarer Konflikt sichtbar gemacht
- **Kompakte WorkItemsList** in Seitenleiste und Dashboard mit dreizeiligen Symbol-Kacheln, vollflächig klickbar, ohne Mengenlimit und mit Prioritätsstaffel (laufende CLI-Ausführung → klärungsbedürftige SCM-Ereignisse → Rest), umschaltbar zwischen den Anzeigemodi Datum, Repository, KI und Art (pro Ansicht persistiert) — in den gruppierten Modi ist jede Gruppe einzeln auf-/zuklappbar (Zugeklappt-Zustand pro Ansicht und Modus persistiert)
- **Plugin-basierte SCM-Integration** für GitHub, BitBucket und lokale Arbeitsverzeichnisse — plugin-geführte git-Operationen laufen ausschließlich über HTTPS; als SSH-URL hinterlegte Repository-Verknüpfungen (`git@…`, `ssh://…`) werden transparent in HTTPS-URLs umgewandelt
- **Plugin-basierte KI-Ausführung** über eingebettete interaktive CLI-Terminal-Sitzungen (ConPTY mit diagnostiziertem Pipe-Fallback) — für ACP-fähige KI-CLIs (Einstieg: Devin) alternativ als strukturierter ACP-Session-Modus mit Chat-Ansicht, beantwortbaren Berechtigungsanfragen und `.acptranscript`-Export, per Plugin-Einstellung umschaltbar (Default: Konsole)
- **Persistente Aufgabenaktivität:** Bestätigt übergebene fachliche Prompts aktualisieren pro Aufgabe einen historischen UTC-Aktivitätszeitstempel (`LastActivityUtc`) über manuelle ACP-Prompts, Promptvorlagen, Issue-Aufbereitung, SCM-Folgeprompts, zeitgesteuerte Prompts und Orchestrierungs-`send_prompt` hinweg; technische Proben, direkte Konsolen-Tastatureingaben, Ausgaben, Heartbeats und fehlgeschlagene oder beschäftigt abgelehnte Übergaben zählen nicht als Aktivität
- **IDE-Integration** mit Visual Studio für `.sln`/`.slnx` und Visual Studio Code als Fallback
- **Dateiexplorer und Diff-Ansicht** direkt in der Aufgabendetailansicht
- **Pull-Request-Workflow** mit PR-Erstellung, Statusanzeige und GitHub-Ereignisüberwachung
- **Erweiterter GitHub-App-Ereignistransport** über den StatusServer: 13 logische Ereignistypen mit versioniertem Normalmodell, durable 256-KiB-begrenzten Rohpayloads und verständlicher Migrationsdiagnose in den Einstellungen; die klassische Ereignisverarbeitung bleibt unverändert
- **GitHub-Ereignisüberwachung** für Issues und Pull Requests aktivierter Projekt-Repositories — umschaltbar zwischen repository-weiter Überwachung mit Trigger-Keyword und der Notifications-Inbox eines separaten Bot-Kontos (@mention oder Zuweisung an das Konto) — mit persistenter Queue, kontrollierter CLI-Zustellung und begrenzbarer Parallelität (global und je KI-Plugin, jeweils leer = unbegrenzt); bei vollem Limit warten Ereignisse mit Wartegrund priorisiert (Fortsetzungen → fällige Verzögerungen → Eingangsreihenfolge; innerhalb derselben Stufe erhalten Aufbereitungsaufträge den Vortritt) auf freie Plätze, die ohne Wartezeit auf den nächsten Poll-Zyklus nachgefüllt werden; eine pausierte Aufgabe belegt trotz weiterlaufendem Prozess keinen Platz — ihr Slot gilt ab dem Setzen der Pause als frei; ebenso belegt eine Aufgabe keinen Platz, deren CLI-Sitzung nachweislich am Eingabeprompt wartet und der kein Ereignis mehr offen ist
- **Pausierbare Aufgaben** mit manueller Pause und automatischer Pausierung bei erkannten KI-Session-Limits
- **Zeitgesteuerte Prompts** mit persistenter Wartestellung — Pläne überleben Ansichtswechsel, CLI-Stopp und App-Neustart und werden zum Zielzeitpunkt bzw. beim nächsten CLI-Start zugestellt
- **Programmupdate aus der Anwendung** gegen GitHub-Releases mit konfigurierbarem Update-Modus und wählbarem Update-Pfad (ausschließlich stabile Versionen oder ausschließlich Release-Kandidaten)
- **CLI-Aufzeichnung mit Konsolentestfenster** zur Diagnose des Terminal-Renderpfads — byte-exakter Mitschnitt, `.clireplay`-Export, zeitgesteuerte Wiedergabe in der aufgezeichneten Terminal-Geometrie und Einzelschritt-Modus (vor/zurück)
- **Automatisches Herunterfahren** nach Abschluss aller laufenden Automatisierungen — mit einstellbarer Wartezeit-Countdown, optionalem „Herunterfahren erzwingen" und persistierten Nebenwerten
- **Konfigurierbarer Datenbankpfad** in den Einstellungen — automatische Trennung nach Release-Art (Standard) oder eigener Speicherort, mit optionaler Übernahme der bestehenden Datenbank beim Wechsel und neustartbasierter Aktivierung

## Terminalintegration

KI-CLI-Tools (Claude CLI, GitHub Copilot CLI, Codex CLI, Devin CLI) laufen interaktiv in einem eingebetteten Terminal direkt in der Aufgabendetailansicht:

- Die Anbieter-CLI wird direkt aus der vom Plugin gelieferten Startbeschreibung gestartet — ohne `cmd.exe`-Zwischenschale. `.cmd`/`.bat`-Shims (z. B. npm-Installationen) werden automatisch zu `cmd.exe /d /s /c` normalisiert.
- Vor jedem Start prüft eine Preflight-Diagnose u. a. PTY-Verfügbarkeit, Executable-Auflösung und CLI-Health. Steht kein Pseudo-Terminal zur Verfügung oder deklariert das Plugin keine PTY-Unterstützung, greift ein diagnostizierter Pipe-Fallback — sichtbar in der Statuszeile als „… (eingeschränkter Modus – kein Pseudo-Terminal)" und als `[Terminal-Diagnose]`-Zeile im Aufgabenprotokoll. CLIs, die zwingend ein Pseudo-Terminal benötigen, schlagen stattdessen mit einer verständlichen Fehlermeldung fehl.
- Der eigene VT100/ANSI-Renderer unterstützt volle Farben, Alternate Screen (Vollbild-TUIs), Scroll-Regionen und 1000 Zeilen Scrollback; die Terminalgröße folgt Fensteränderungen automatisch.
- Terminalausgaben lassen sich mit der Maus oder per Tastatur markieren und mit `Ctrl+Shift+C` kopieren; `Ctrl+C` bleibt als CLI-Eingabe/Abbruchsignal erhalten. Der Erhalt der Auswahl bei Scrollback-Verschiebungen wird noch korrigiert; vollständige Live- und Replay-E2E-Nachweise stehen aus.
- Beim erneuten Öffnen einer Aufgabenseite wird die Terminalanzeige aus einem begrenzten Replay-Puffer (Standard 512 KiB, `Terminal:ReplayBufferByteBudget`) wiederhergestellt.
- Jede Session wird automatisch als byte-exakter Mitschnitt mit Zeitstempel pro Ausgabe-Chunk aufgezeichnet (`CliOutputRecorder` neben `CliOutputLogWriter` über `CompositeTerminalOutputSink`; Budget `Terminal:RecordingByteBudget`, Standard 8 MiB — `<= 0` deaktiviert den Mitschnitt). `[Terminal-Diagnose]`-Markerzeilen gelangen dabei nicht in den Mitschnitt.
- Der Mitschnitt lässt sich als `.clireplay`-Datei exportieren und im **Konsolentestfenster** (Einstellungen → Allgemein → Diagnose) zeitgesteuert oder Chunk für Chunk im Einzelschritt-Modus durch denselben Renderpfad wieder abspielen — gerendert in der im Mitschnitt-Header gespeicherten Terminal-Geometrie; ein Diagnose-Werkzeug für Rendering- und Streaming-Fehler.

Details siehe [Terminal-Dokumentation](docs/help/terminal/index.md).

## ACP-Session-Modus

Neben der Konsolen-Session können KI-CLIs, die das **Agent Client Protocol** (ACP, JSON-RPC über stdio) beherrschen, in einem zweiten, nicht-terminalen Hosting-Modus ausgeführt werden — die Anwendung agiert dabei als ACP-Client. Ein Plugin deklariert die Fähigkeit über das Flag `TerminalProviderCapabilities.SupportsAcp` und liefert eine eigene `AcpSessionSpec` (`IAiPlugin.GetAcpSessionSpecAsync`, Pendant zu `GetTerminalStartSpecAsync`). Implementiert ist der Modus zunächst im **Devin-Plugin** (`devin acp`); alle anderen KI-Plugins und der Konsolen-Modus bleiben unverändert.

- **Moduswahl:** In den Plugin-Einstellungen (Einstellungen → Plugins → Devin CLI) wählt das Enum-Feld **„Session-Modus"** der Gruppe „Session" zwischen `Konsole` (Default, sicherer Fallback) und `ACP`. Die Auswahl wird über den `PluginSettingsService` persistent gespeichert und wirkt beim nächsten CLI-Start — laufende Sessions werden nicht umgeschaltet. Plugins ohne `SupportsAcp` zeigen die Auswahl nicht an.
- **Strukturierte Sitzungsansicht:** Im ACP-Modus ersetzt das `AcpSessionControl` das Terminal-Control in der Aufgabendetailansicht und rendert die eingehenden `session/update`-Ereignisse als kompakte, symbolgeleitete Zeilen — 💬 Antworten, 💭 Denkspur, 🗨 eigene Prompts (lange zugeklappt aufklappbar), 🛠 Werkzeugaufrufe als einzelne Zeile mit Befehl und Statuszeichen — sowie Pläne. Die Eintragsart-Symbole und die Statuszeichen (✓/✗/⊘/⟳) werden über Theme-Ressourcen gefärbt und bleiben im dunklen wie im hellen Design-Modus lesbar. Zur zeitlichen Orientierung setzt der Verlauf sparsame, höchstens minütliche Zeitmarken als dezente Trennzeilen (`HH:mm`, am Verlaufsbeginn/Tageswechsel mit Datum); sie werden aus den Ereigniszeitpunkten in lokaler Benutzerzeit abgeleitet und beim Reattach positionsidentisch rekonstruiert, ohne Streaming-Verläufe zu überladen oder die Aufgabenaktivität zu beeinflussen. Tool-Statusupdates schreiben dieselbe einmalige Werkzeugzeile fort und verschieben sie chronologisch ans aktuelle Verlaufsende. Der eigene Prompt erscheint dank clientseitigem Echo auch dann im Verlauf, wenn der Agent kein `user_message_chunk` sendet. Ausgabetexte sind markier- und kopierbar, eine indeterminierte Arbeitsanzeige oberhalb der Eingabe signalisiert laufende Agenten-Turns, und Prompts lassen sich wahlweise per **Senden**-Schaltfläche oder **Strg+Enter** als `session/prompt` absenden. Die Eingabezeile wird dabei sofort mit der nachweislichen Übergabe an den Agenten geleert — nicht erst am Ende der oft langen Antwort —, sodass der nächste Prompt sofort formuliert werden kann; ein Sendeversuch während eines laufenden Turns wird mit verständlicher Rückmeldung und erhaltenem Text verhindert. Aufgabenstart, -fortsetzung und -abschluss funktionieren wie im Konsolen-Modus; die Fortsetzung nutzt bei bekannter früherer Session-ID `session/load` statt `session/new`. Die Session-ID wird an der Aufgabe persistiert, sodass die Fortsetzung auch nach einem Neustart der Anwendung funktioniert; ist die alte Session nicht mehr verfügbar, wird automatisch eine frische Session begonnen.
- **Berechtigungsanfragen als Protokoll-Objekt:** Auswahl-Rückfragen der CLI (`session/request_permission`) erscheinen als Inline-Karte („Berechtigungsanfrage") direkt in der Sitzungsansicht und werden per Optionsschaltfläche beantwortet — ohne Screen-Matching und ohne `WaitingForInput`-Inaktivitäts-Heuristik; der Eingabebereit-Status ergibt sich im ACP-Modus aus dem Vorliegen ausstehender Protokoll-Anfragen.
- **SCM-Ereignisse:** `ScmEventOrchestrator` sendet Ereignis-Prompts im ACP-Modus über den `ScmAcpPromptSessionAdapter` per `session/prompt`; der Versand bestätigt nur die technische Übertragung, während die Session die turnumfassende Antwort asynchron weiterverfolgt — dadurch blockiert ein langer Agenten-Turn nicht den gesamten SCM-Abruf. Der dateibasierte Antwortkanal (`accepted` → `actions`/`results` → `complete` inkl. `pullRequestNumber` und Attachments) bleibt unverändert. Die Zugriffsauswertung berücksichtigt dabei den protokollseitig verifizierten ACP-Session-Modus — nicht nur die sichtbaren Prozessargumente — damit ein erfolgreich aktivierter Modus wie `bypass` den Antwortkanal korrekt freigibt.
- **Strukturierter Mitschnitt:** Statt `.raw`/`.clireplay` zeichnet der `AcpTranscriptRecorder` den JSON-RPC-Verkehr der Session als Transkript auf (Byte-Budget wie beim Konsolen-Mitschnitt über `Terminal:RecordingByteBudget`). Der Mitschnitt ist **flüchtig** — er wird nur im Arbeitsspeicher gehalten und steht nach einem App-Neustart nicht mehr zur Verfügung; ein entsprechender Hinweis wird ins Aufgabenprotokoll geschrieben. Über die Schaltfläche **„ACP-Transkript"** in der Ribbon-Gruppe **CLI** (Dialogtitel „ACP-Transkript exportieren", Vorschlagsname `acp-transcript-{WorkItemId}.acptranscript`) lässt er sich als `.acptranscript`-JSONL-Datei exportieren (Zeitstempel, Richtung, Methode/Typ und Payload pro Eintrag). Die Konsolen-Exporte „Rohausgabe" und „Aufzeichnung" stehen im ACP-Modus nicht zur Verfügung.
- **Startfehler mit Konsolen-Fallback:** Vor dem Start prüft die ACP-Startdiagnose die Executable-Auflösung; der Handshake umfasst `initialize`, bedingt `authenticate` sowie `session/new`/`session/load`. Danach aktiviert der Host bei Bedarf den aus `--permission-mode` abgeleiteten Modus per `session/set_mode` (z. B. `bypass`); ACP-unbekannte Startflags werden nicht an `devin acp` durchgereicht. Schlägt der Start fehl (fehlende oder zu alte `devin`-Installation ohne `acp`-Subkommando, Handshake-Fehler), erscheint eine laienverständliche Fehlermeldung mit dem konkreten nächsten Schritt — Installation/Aktualisierung von Devin prüfen oder den Session-Modus zurück auf „Konsole" stellen; die technische `[Acp-Diagnose]`-Zeile geht ins Protokoll. Die Aufgabe wird nicht als laufend markiert, und der Konsolen-Modus bleibt jederzeit wählbar und nutzbar.

Die Implementierung liegt in `AcpSessionService`/`AcpSession`/`AcpJsonRpcConnection`/`AcpTranscriptRecorder` (`src/Softwareschmiede/Infrastructure/Acp`), `AcpSessionSpec` und `TerminalProviderCapabilities.SupportsAcp` (Plugin-Contracts), `DevinPlugin`, `AiExecutionService` (modusabhängige Session-Erzeugung), `ScmAcpPromptSessionAdapter`, `AcpSessionViewModel`/`AcpSessionControl`, `CliAcpTranscriptExportService` und `TaskDetailViewModel`. Für Integrationstests und den E2E-Nachweis dient das in der Lösung enthaltene Testprojekt `src/Softwareschmiede.AcpTestServer` als simulierter ACP-Agent. Abgedeckt wird das Feature u. a. durch `AiExecutionServiceAcpTests`, `ScmAcpPromptSessionAdapterTests`, `ScmEventDispatchAcpTests`, `AcpSessionViewModelTests`, `CliAcpTranscriptExportServiceTests`, die Tests unter `src/Softwareschmiede.Tests/Infrastructure/Acp/` sowie den konsolidierten E2E-Test `E2E_AcpSessionMode`.

Zusätzlich existiert eine streng isolierte, fail-closed zertifizierte Copilot-ACP-Orchestrierungsinfrastruktur (`src/Softwareschmiede/Infrastructure/Orchestration`). Sie startet ausschließlich eine native Copilot CLI 1.0.125 mit minimalem privatem `COPILOT_HOME`, Repo-fernem leerem Arbeitsverzeichnis, Umgebungs-Whitelist, internem MCP-Server und harter Werkzeug-Allowlist. Darauf aufbauend ist die projektverankerte Smart-Orchestrierungslaufzeit produktiv über **Einstellungen → Automatisierung → Verarbeitungsmodus** wählbar — genau eine langlebige Orchestrierungs-Session je Projekt mit durablem Ereignisspeicher, Batch-Zustellung, Pausen- und Recovery-Disziplin sowie fail-closed Absenderprüfung. Als Orchestrierungs-Plugin ist neben der GitHub Copilot CLI (versionsfest zertifiziert) jetzt auch **Devin ACP** wählbar — statt einer festen Version wird dabei die funktionale Kompatibilität der lokalen Devin-Installation über eine fail-closed Zertifizierungsprobe mit Aktivierungsnachweis geprüft; ein koordinierter Pluginwechsel beendet die laufende Projektsession kontrolliert (gekappter Tokenwiderruf, nachgewiesener Prozessbaum-Teardown), bevor die neue Session aufgebaut wird. Die Aktivierung ist bewusst fail-closed an vollständige GitHub-App-Einrichtung, erweiterte Rechte-/Webhook-Migration, eindeutige Repository-Zuordnung, die erfolgreiche Zertifizierung des ausgewählten Orchestrierungs-Plugins und die nachgewiesene Abholfähigkeit der smarten Arbeitsaufträge gebunden — ein seitenefektfreier Probe-Abruf der Pending-Schnittstelle mit deklarierter Consumer-Art verläuft im Gate; bei dauerhafter Ablehnung (z. B. nicht für die smarte Orchestrierung registrierter Relay-Token) oder vorübergehender Unerreichbarkeit wird die Aktivierung mit konkreter Ursache und Handlungsanleitung verweigert statt falsch erfolgreich zu melden; klassisch bleibt Standard- und Migrationswert, und beim Rückwechsel werden smart verarbeitete Ereignisse über einen Resume-Watermark nicht erneut klassisch verarbeitet. Im smarten Modus zeigt die Projektdetailansicht eine Orchestrierungs-Kachel mit Sessionzustand und neustartfestem Verlauf, durable FIFO-Zwischenprompts an die laufende Session, dem projektbezogenen Prompt, der projektbezogenen Pause und einer filterbaren Audit-Einsicht der Werkzeugaufrufe. Der Verarbeitung vorgelagert ist ein **projektbezogener Schalter „Smarte Orchestrierung für dieses Projekt"** (`Project.SmartOrchestrationEnabled`): Bestands- und Neuprojekte starten mit dem sicheren Default „deaktiviert", die Aktivierung ist bewusster Opt-in je Projekt. Bei deaktiviertem Projekt werden eingehende smarte SCM-Arbeitsaufträge an der Ingestion (`SmartOrchestrationIngestionService`) nicht aufgenommen, sondern endgültig abgelehnt — sie werden auch nach einer erneuten Aktivierung nicht nachgeholt. Die Ablehnung erscheint nachvollziehbar mit Grund in der Audit-Einsicht (`ToolName = "ingestion_project_disabled"`), der Transportauftrag endet kontrolliert ohne Wiederholungsschleife, und es wird weder eine Orchestrierung angestoßen noch eine Aufgabe gestartet. Der Schalter gilt vollständig downstream und unabhängig vom globalen Verarbeitungsmodus: Bei deaktiviertem Projekt ist die gesamte automatische Verarbeitung ausgeschaltet — durable vorgehaltene Ereignisse werden weder gebündelt noch zugestellt, und es wird für ereignisgetriebene Arbeit weder ein Host noch eine Session erzeugt oder über Rescan/Anwendungsneustart wiederhergestellt, selbst bei aktiviertem Smart-Modus. Bereits durable aufgenommene Ereignisse werden dabei nicht verworfen: Sie bleiben erhalten und werden bei erneuter Aktivierung ohne Neustart sequenzgetreu fortgesetzt; laufende Turns werden niemals hart abgebrochen, und Benutzer-Zwischenprompts bleiben als ausdrückliche Anwenderaktionen zustellbar. Der Wechsel wirkt ohne App-Neustart, weil Ingestion, Batch-Zustellung und Wiederherstellungspfade das Flag jeweils frisch aus der Datenbank lesen. Von der Orchestrierung gestartete Aufgaben bleiben über die normale Aufgabenansicht manuell pausier-, beend-, abschließ- und löschbar; Auditdaten werden 90 Tage, abgeschlossene Ereignisse/Rohpayloads 30 Tage und verwaiste Session-Verzeichnisse 7 Tage vorgehalten, wobei inhaltsfreie Marker den Wiederholungsschutz erhalten. Details stehen in der [Copilot-ACP-Orchestrierungsdokumentation](docs/help/plugins/copilot-acp-orchestrierung.md) sowie unter [Betrieb, Grenzen und Aufbewahrung der Projekt-Orchestrierung](docs/help/projekte/orchestrierung-betrieb.md).

## Issue-Referenz in der issue.md

Beim Start einer Aufgabe erzeugt `DevelopmentProcessService.CreateIssueFileAsync()` eine `issue.md` im lokalen Klon-Verzeichnis. Ist an der Aufgabe eine `IssueReference` mit gültiger Nummer hinterlegt, wird automatisch ein eigener Abschnitt in die Datei geschrieben:

```markdown
# WorkItem: {Title}

**Aufgaben-ID:** {Id}
**Branch:** {BranchName}
**Erstellt:** {CreatedAt:yyyy-MM-dd}

## Verknüpftes Issue

**Kennung:** #{IssueNummer}
**Title:** {IssueReference.Title}

## Anforderung

{RequirementDescription}
```

- Der Block `## Verknüpftes Issue` erscheint **nur**, wenn `WorkItem.IssueReference != null` **und** `IssueNummer > 0`.
- Fehlt die Referenz oder ist die Nummer nicht gesetzt, entfällt der Block; die restliche `issue.md` bleibt unverändert.
- Keine Datenmodell- oder Datenbankänderung notwendig — die `IssueReference` wird per Eager Loading bereits in `WorkItemService.GetDetailAsync()` mitgeladen.

## CLI-Rohausgabe und -Aufzeichnung exportieren

Die Aufgabendetailansicht bietet in der Ribbon-Gruppe **CLI** zwei Exporte an:

- **„Rohausgabe exportieren"** schreibt die persistierten Protokolleinträge vom Typ `LogEntryType.CliOutput` zeilenweise in eine `.raw`-Datei:
  - Der Dialogtitel lautet **„CLI-Rohausgabe exportieren"**, der Vorschlagsname `cli-output-{WorkItemId}.raw`.
  - Die Reihenfolge der exportierten Zeilen entspricht der chronologischen Protokollreihenfolge.
  - Das Ziel muss auf `.raw` enden; bei Dialog-Abbruch wird keine Datei geschrieben.
- **„Aufzeichnung exportieren"** (`CliReplayExport`) schreibt den byte-exakten Mitschnitt der Session als `.clireplay`-Binärdatei für das Konsolentestfenster:
  - Der Dialogtitel lautet **„CLI-Aufzeichnung exportieren"**, der Vorschlagsname `cli-replay-{WorkItemId}.clireplay`; das Ziel muss auf `.clireplay` enden.
  - Der Mitschnitt läuft automatisch während jeder CLI-Session mit und enthält die rohen `OutputChunk`-Bytes mit Zeitstempel pro Chunk. Im Speicher bleiben die Mitschnitte der letzten acht Aufgaben (auch nach dem Session-Ende exportierbar); das Byte-Budget pro Session steuert `Terminal:RecordingByteBudget` (Standard 8 MiB, `<= 0` deaktiviert den Mitschnitt). Bei Budget-Überschreitung bleibt das intakte Präfix als unvollständige Aufzeichnung erhalten.
  - Die `.clireplay`-Datei enthält neben den Chunk-Records Metadaten wie Aufgaben-ID, Plugin-Name, Start-/Endzeitpunkt, initiale Terminalgröße und das `IsComplete`-Flag (`CliReplayRecordingStore`).
  - Liegt für die Aufgabe keine Aufzeichnung vor (kein Session-Start oder deaktivierter Mitschnitt), erscheint ein entsprechender Fehlerhinweis.

Die Implementierung liegt in `TaskDetailViewModel`, `CliRawExportService`, `CliReplayExportService`, `CliOutputRecorder`, `CompositeTerminalOutputSink`, `CliReplayRecordingStore`, `AiExecutionService` und `WpfDialogService`. Abgedeckt wird das Feature u. a. durch `TaskDetailViewModelTests_CliRawExport`, `TaskDetailViewModelTests_CliReplayExport`, `CliReplayExportServiceTests`, `CliOutputRecorderTests`, `CliReplayRecordingStoreTests`, `CompositeTerminalOutputSinkTests`, `AiExecutionServiceCliRecordingTests`, `TaskDetailViewTests` und `E2E_CliRawExport`.

## Konsolentestfenster

Zur Diagnose von Rendering- und Streaming-Fehlern im Terminal-Pfad (`AnsiSequenceParser` → `TerminalBuffer` → `TerminalControl`) existiert ein eigenes Diagnose-Werkzeug:

- Der Einstieg liegt in den **Einstellungen** im Tab **„Allgemein"** im Abschnitt **„Diagnose"** über die Schaltfläche **„Konsolentestfenster öffnen"** (`OpenConsoleTest`). Das Fenster (Titel „Konsolentest") ist nicht modal und bleibt parallel zur Live-Ansicht nutzbar.
- **„Aufzeichnung öffnen…"** lädt eine exportierte `.clireplay`-Datei. Die `TerminalReplaySession` (eine `ITerminalSession`-Implementierung) spielt die aufgezeichneten Chunks zeitgesteuert durch denselben echten Renderpfad wie eine Live-Session — es gibt keinen separaten Replay-Renderer.
- Die Wiedergabe rendert in der im Aufzeichnungs-Header gespeicherten Terminal-Geometrie (`Cols`×`Rows`), nicht in der Fenstergröße: die `TerminalReplaySession` meldet `SupportsResize == false`, sodass der Buffer seine aufgezeichnete Größe behält und Zeilenumbruch sowie absolute Cursorpositionen exakt wie zur Aufzeichnungszeit wirken. Übersteigt die aufgezeichnete Breite den sichtbaren Bereich, wird der Rest über eine horizontale Scrollbar erreichbar (Terminal-Semantik: abschneiden statt umbrechen); ein Hinweis „Aufzeichnung: {Cols}×{Rows}" in der Werkzeugleiste zeigt die aktive Geometrie an. Da die Replay-Session keinen Eingabekanal besitzt, scrollen Pfeiltasten, Bild auf/ab sowie Pos1/Ende die Ansicht direkt — vertikal in den Scrollback, horizontal über die Fensterbreite hinaus.
- Die Wiedergabe wird über **„Abspielen"**, **„Neu starten"** und **„Pausieren/Fortsetzen"** gesteuert. Die einstellbare **Zeitraffer-Schwelle** (Sekunden) deckelt die Wartezeit vor jedem Chunk auf diesen Wert — kürzere Pausen bleiben zeitreal, `0` bedeutet maximale Geschwindigkeit.
- Zusätzlich erlaubt ein **Einzelschritt-Modus** die Wiedergabe Chunk für Chunk: **„Schritt vor"** (`StepForward`) wendet den nächsten aufgezeichneten Chunk zeitstempel-unabhängig an (keine Inter-Chunk-Pause, keine Zeitraffer-Wirkung), **„Schritt zurück"** (`StepBack`) stellt den gerenderten Zustand vor dem zuletzt angewendeten Chunk über einen deterministischen Neuaufbau aus dem verbleibenden Chunk-Präfix wieder her. Die Schritte sind ohne gestartete Wiedergabe ebenso nutzbar wie im pausierten und beendeten Zustand — nur während einer unpausiert laufenden Wiedergabe sind sie deaktiviert. „Abspielen" bzw. „Fortsetzen" setzt die zeitgesteuerte Wiedergabe anschließend an der Schrittposition fort, und **„Neu starten"** ist auch im Schrittmodus (Position > 0) aktiv und führt zurück an den Anfang.
- Rechts zeigt eine Quell-Ansicht die aufgezeichneten Chunks synchron zur Wiedergabeposition (Index, Offset, Byteanzahl und Quelltext mit sichtbar gemachten Steuersequenzen wie `␛`, `\r`, `\n`). Bei einer unvollständigen Aufzeichnung (Budget überschritten) blendet das Fenster einen entsprechenden Hinweis ein.

Die Implementierung liegt in `ConsoleTestViewModel`, `ConsoleTestDialog`, `TerminalControl` (fixe Buffer-Geometrie und horizontale `IScrollInfo`-Achse bei `SupportsResize == false`), `TerminalReplaySession`, `CliChunkSourceTextFormatter`, `CliChunkDisplayEntry`, `SettingsViewModel` und `WpfDialogService`. Abgedeckt wird das Feature u. a. durch `TerminalReplaySessionTests`, `TerminalControlTests`, `ConsoleTestViewModelTests`, `CliChunkSourceTextFormatterTests` und den E2E-Test `E2E_ConsoleTestWindow`.

## Programmupdate

Die Anwendung kann sich selbst gegen die GitHub-Releases von `martin-stromberg/Softwareschmiede` prüfen und aktualisieren:

- In der Fußzeile der Navigations-Seitenleiste prüft der Button **„Programmupdate prüfen"** (`⟳ Prüfen`) manuell auf neue Releases. Ein gefundenes Update wird über den Button **„Programmupdate starten"** (`⇧ Update`) angeboten und vorbereitet.
- Vor der Installation prüft ein Sicherheitsdialog, ob laufende CLI-Aufgaben das Update blockieren würden. Ein Fortschrittsdialog zeigt die Phasen Download, Verifikation, Entpacken und Update-Vorbereitung an und erlaubt den Abbruch.
- Der eigentliche Austausch der Dateien erfolgt durch ein externes Update-Skript nach dem Beenden der Anwendung.

Der Paket-Download läuft primär über die `browser_download_url` des Release-Assets; liefert diese Route einen transienten 5xx-Fehler, versucht `UpdatePackageService` einmalig automatisch die GitHub-API-Asset-URL (`api.github.com/.../releases/assets/{id}` mit `Accept: application/octet-stream`) — scheitert auch dieser Fallback, bleibt das bisherige Fehlerverhalten unverändert.

Vor dem Entpacken verifiziert `UpdatePackageService` die Integrität des heruntergeladenen Pakets gegen das Update-Manifest `update.json`, das ebenfalls als Release-Asset vorliegt und über dieselbe Route mit einmaligem 5xx-Fallback abgerufen wird: Der im Manifest hinterlegte SHA-256 des `release.zip`-Eintrags wird mit dem berechneten Hash der heruntergeladenen Datei verglichen. Weicht der Hash ab oder lässt sich das Manifest nicht abrufen bzw. verwerten (fehlendes Asset, ungültiges JSON, kein brauchbarer Hash-Eintrag), bricht die Update-Vorbereitung kontrolliert ab — ein manipuliertes oder korruptes Paket wird niemals entpackt. Die Verifikation ist ein verbindlicher Schritt jeder Paketvorbereitung und nicht deaktivierbar.

Der Update-Modus ist in den **Einstellungen** im Tab **„Allgemein"** unter **„Updates"** über die Auswahlbox **„Update-Modus"** konfigurierbar:

| Option | Wirkung |
|--------|---------|
| `Aus` | Update-Prüfung und -Installation sind deaktiviert; der Prüf-Button bleibt sichtbar, aber deaktiviert. |
| `Nur prüfen` (Standard) | Die Prüfung läuft; ein gefundenes Update wird angeboten, aber nie automatisch installiert. |
| `Bei Programmstart prüfen und ausführen` | Einmalig nach dem ersten Rendern des Hauptfensters wird geprüft und ein gefundenes Update automatisch installiert. |

Zusätzlich legt die Auswahlbox **„Update-Pfad"** den exklusiven Update-Kanal fest — sie ersetzt die frühere Checkbox „Prerelease-Versionen laden". Der Pfad ist ein reiner Kanalselektor mit zwei festen Werten: `Produktivversionen` berücksichtigt ausschließlich stabile Releases, `Vorabversionen` ausschließlich Release-Kandidaten — niemals gemischt. Unter der Auswahl zeigt eine schreibgeschützte Anzeige den abgeleiteten Kanal („Produktiv (nur stabile Versionen)" bzw. „Release Candidate (nur Vorabversionen)"). Ein Release gilt als Prerelease, wenn das GitHub-Flag `prerelease` gesetzt ist oder der Tag ein SemVer-Prerelease-Suffix (z. B. `-rc.1`) trägt. `GitHubReleaseClient` fragt die Releases paginiert ab (`?per_page=100`, `Link`-Header mit `rel=next`), überspringt Drafts, ungültige Tags, Einträge ohne `release.zip`-Asset sowie alle Kandidaten des jeweils anderen Kanals und wählt die höchste zulässige SemVer-Version über alle Seiten.

Passt der aus dem Update-Pfad abgeleitete Kanal nicht zum Kanal der installierten Version (ermittelt über den `-rc`-Infix im Release-Tag der `version.json`), wird das Update trotzdem angeboten; der Konflikt erscheint als nicht-blockierender Hinweis im Hauptfenster („Der gewählte Update-Pfad passt nicht zur installierten Version. Das Update wird trotzdem angeboten.").

Beide Werte werden in der SQLite-Einstellungstabelle unter den Schlüsseln `updates.mode` und `updates.pfad` gespeichert (`AppSettingService.GetUpdateSettingsAsync`/`SetUpdateSettingsAsync`); der frühere Schlüssel `updates.includePrereleases` wird nicht mehr gelesen und verfällt still. Fehlende oder unbekannte gespeicherte Pfadwerte fallen beim Lesen auf `Produktivversionen` zurück; beim Schreiben akzeptiert der Service nur die zwei bekannten Pfadwerte. Beim Speichern löst `SettingsViewModel` das Event `UpdateSettingsSaved` aus: `MainWindowViewModel` invalidiert ein bestehendes Update-Angebot und bricht einen noch nicht übergebenen Update-Vorgang ab. Vor jeder Prüfung und vor dem Updater-Start werden die gespeicherten Werte erneut gelesen.

Die Implementierung liegt in `UpdateService`, `GitHubReleaseClient`, `UpdatePackageService`, `UpdatePathChannelResolver`, `UpdateVersionComparer`/`SemanticUpdateVersion`, `AppSettingService`, `SettingsViewModel`/`UpdatePathOption` und `MainWindowViewModel` (einmalige Startprüfung über `MainWindow.ContentRendered` → `InitializeUpdatesAfterWindowReadyAsync`). Abgedeckt wird das Feature u. a. durch `AppSettingServiceTests_UpdateSettings`, `UpdatePathChannelResolverTests`, `UpdateServiceTests_Options`, `UpdateServiceTests_PrereleaseChain`, `UpdateVersionComparerTests_SemVer`, `UpdatePackageServiceTests`, `GitHubReleaseClientTests_Filter`, `GitHubReleaseClientTests_Pagination`, `MainWindowViewModelTests_UpdateStartup`, `MainWindowViewModelTests_UpdateSettingsReadFailure` und `E2E_UpdateSettings`.

## Konfigurierbarer Datenbankpfad

Der Speicherort der SQLite-Datenbank (`softwareschmiede.db`) ist in den **Einstellungen** im Tab **„Allgemein"** in der Gruppe **„Datenbank"** konfigurierbar. Die Auswahlbox bietet zwei Modi:

| Option | Wirkung |
|--------|---------|
| `Automatisch getrennt (Standard)` | Bisheriges Verhalten: `DatabasePathResolver` leitet den Pfad aus der Release-Art ab — die normale Version und die Testversion (RC) verwenden jeweils einen eigenen Datenbestand. |
| `Eigener Speicherort` | Die im Textfeld **„Datenbankdatei am eigenen Speicherort"** angegebene Datenbankdatei wird verwendet; Umgebungsvariablen (z. B. `%LocalAppData%`) werden beim Speichern aufgelöst. |

Unter der Auswahl zeigt eine schreibgeschützte Anzeige den aktuell wirksamen Pfad — auch im automatischen Modus. Da die Pfadauflösung synchron vor dem DI-Aufbau erfolgt, kann die Einstellung nicht in der SQLite-Datenbank selbst liegen (Henne-Ei-Problem): Sie wird als JSON-Bootstrap-Konfiguration unter `%LocalAppData%\Softwareschmiede\database-path-<installationshash>.json` gespeichert — benutzerspezifisch **und installationsbezogen** (der Hash des Installationsverzeichnisses verhindert, dass ein in einer RC-Instanz konfigurierter Pfad auch die produktive Installation umleitet), update-überlebend und grundsätzlich atomar geschrieben (temporäre Schwesterdatei + atomarer Ersetzungs-Move). Der Test-Override `SOFTWARESCHMIEDE_TEST_DB_PATH` behält unverändert höchste Priorität; für Tests steuert zusätzlich `SOFTWARESCHMIEDE_TEST_BOOTSTRAP_CONFIG_PATH` einen abweichenden Konfigurationsdateipfad.

Ein Wechsel des wirksamen Pfads wird **erst nach einem Neustart** wirksam, den die Anwendung selbst auslöst (`WpfApplicationRestartService` startet eine neue Instanz der eigenen exe und fährt die laufende kontrolliert herunter); alternativ kann später manuell neu gestartet werden. Liegt im Zielpfad bereits eine Datenbankdatei, wird sie ohne weitere Abfrage verwendet. Fehlt sie, erscheint beim Speichern eine Drei-Wege-Abfrage: **„Übernehmen"** plant eine ausstehende Kopie der bisherigen Datenbank, **„Frisch starten"** beginnt mit einer leeren Datenbank (Migrationslauf beim nächsten Start), **„Abbrechen"** verwirft den Wechsel. Die Übernahme ist eine reine Kopie — die bisherige Datei bleibt am alten Pfad erhalten, es findet keine Zusammenführung zweier Datenbestände statt.

Die Kopie wird von der **neuen Instanz** vor dem Host-Aufbau ausgeführt (`PendingDatabaseCopyProcessor`), nachdem sie das Prozessende der alten Instanz nachweislich abgewartet hat (Kind-Umgebungsvariable `SOFTWARESCHMIEDE_RESTART_WAIT_PID`, bounded wait). Der Kopiermechanismus nutzt die SQLite-Backup-API (`SqliteConnection.BackupDatabase`) mit `Pooling=False` auf beiden Verbindungen und schreibt in eine GUID-eindeutige temporäre Schwesterdatei `<zieldatei>.copying-<guid>`, die erst nach vollständigem Backup atomar auf den Zielpfad verschoben wird — eine abgebrochene Kopie kann am Zielpfad niemals als Fragment liegen bleiben. Jeder Fehlschlag führt zu einem einheitlichen Rollback auf die vorherige Konfiguration (als Snapshot im Kopiereintrag mitpersistiert). Die Anwendung bleibt mehrinstanzfähig: Parallel geöffnete Fenster wechseln nicht automatisch und arbeiten bis zu ihrem eigenen Neustart mit ihrem bisherigen Datenbestand — ein entsprechender Hinweistext steht in der Einstellungsgruppe.

Die Implementierung liegt in `DatabasePathResolver`, `DatabasePathConfigurationStore`/`DatabasePathConfiguration` (statischer, atomar schreibender Bootstrap-Speicher), `IDatabasePathConfigurationService` (injizierbarer Wrapper für die UI), `DatabasePathSwitchService` (Wechsel-Orchestrierung und Abfrage), `PendingDatabaseCopy`/`PendingDatabaseCopyProcessor`/`PendingDatabaseCopyResult`, `WpfApplicationRestartService`/`IApplicationRestartService`, `App.xaml.cs` (Abarbeitung vor dem Host-Aufbau), `SettingsViewModel`/`DatabasePathModeOption` und `SettingsView`. Abgedeckt wird das Feature u. a. durch `DatabasePathResolverTests`, `DatabasePathConfigurationStoreTests`, `PendingDatabaseCopyProcessorTests`, `DatabasePathSwitchServiceTests`, `SettingsViewModelTests` und den E2E-Test `E2E_DatabasePathSettings`.

## GitHub-Ereignisüberwachung

Der **Überwachungsmodus** (Einstellungen → Automatisierung → Aufgaben ausführen) wählt den Eingangskanal der Überwachung. Im Standardmodus **„Benutzerkonto"** pollt die Anwendung Issue- und Pull-Request-Texte repository-weit für aktivierte Projekt-Repositories: alle offenen Referenzen sowie geschlossene mit Aktivität im laufenden Prüffenster; aufgabenverknüpfte Referenzen bleiben unverändert eingeschlossen. Texte mit dem Trigger-Keyword (Standard `$Softwareschmiede`, konfigurierbar unter **Einstellungen → Automatisierung → Aufgaben ausführen**) werden nur angenommen, wenn der Autor beziehungsweise bei einer Bearbeitung der Bearbeiter dem angemeldeten Repository-Owner entspricht oder das Konto `github-actions` ist (Logins `github-actions[bot]` / `app/github-actions`) — damit lösen auch von GitHub-Actions-Workflows erzeugte Issues und Kommentare Aufgaben aus. Die gesamte Überwachung lässt sich dort auch deaktivieren (keine GitHub-Abfragen, keine automatische Zustellung; eingegangene Ereignisse bleiben erhalten und manuell bedienbar). Zu Referenzen ohne lokale Aufgabe wird bei qualifizierten Ereignissen die passende Aufgabe automatisch angelegt oder eine eindeutig passende wiederverwendet — dedupliziert über die kanonischen Referenzschlüssel, auch ohne auflösbare Standard-CLI. Bei Pull Requests wird vor der Anlage zusätzlich geprüft, ob bereits eine aktive Aufgabe denselben Kontext trägt — der PR liegt auf ihrem Aufgaben-Branch oder schließt ihr verknüpftes Issue (`Closes #N` u. a.) —; dann geht das Ereignis an diese Aufgabe, statt eine zweite, kontextlose anzulegen. Angenommene Ereignisse werden dauerhaft gespeichert und unter **SCM-Ereignisse** nachverfolgbar; Kommentare und veröffentlichte PR-Reviews erhalten eine 👀-Reaktion, und nicht sofort zustellbare Ereignisse bleiben in der Queue. Ein Kommentar, auf den das eigene Konto bereits reagiert hat — die Empfangsreaktion ebenso wie eine manuell gesetzte Reaktion —, gilt als bereits bearbeitet und erzeugt kein neues Ereignis; damit bearbeitet eine parallel betriebene zweite Installation (etwa eine Vorabversion mit eigener Datenbank) dieselbe Anfrage nicht doppelt, sofern beide dasselbe GitHub-Konto verwenden. Nicht blockierte Aufgaben werden dabei automatisch gestartet (`New` → `Started`; Klon, Branch und CLI-Start). Die CLI-Auswahl ist dabei aktivierungsbewusst: Zeigt eine gespeicherte Zuordnung (Aufgabe, Projekt- oder globaler Standard) auf ein deaktiviertes, nicht installiertes oder nicht ladbares KI-Plugin, wird sie übersprungen und die nächste Standard-Stufe verwendet; liefert keine Stufe ein ausführbares Plugin, bleibt das Ereignis mit einem verständlichen Wartegrund und Protokolleintrag startfähig wartend statt still gesperrt — eine in der Ereignisübersicht ausdrücklich gewählte CLI wird dagegen nie still ersetzt. Die CLI-Sitzung erhält beim Start dieselbe SCM-Anbindung wie die Anwendung (bei GitHub als Prozessumgebung, nie im Prompt): Der Agent führt erlaubte Issue-/PR-Aktionen — Kommentar, Review, Label, Merge inklusive Admin-Merge, Commit/Push, Schließen — selbst über `gh`/git aus und meldet Status und Result über den Antwortkanal zurück. Nachweis-Bilder (Screenshots), die der Agent im `attachmentsPath`-Verzeichnis des Antwortkanals ablegt, prüft die Anwendung und veröffentlicht sie selbst als Anhänge eines GitHub-Kommentars — verworfene Dateien werden im selben Kommentar einzeln mit Grund ausgewiesen. Der abgeglichene Antwortkanal kann zudem die Beschreibung eines Issues ersetzen: eine dauerhafte Outbox-Aktion schreibt den neuen Body per `PATCH` auf das Issue (der Titel bleibt unberührt) und erkennt eine bereits angewandte Beschreibung am SCM-Aktionsmarker, sodass nichts doppelt geschrieben wird. Erkennt der Abgleich eine stabil abgelegte, aber ungültige CLI-Antwortdatei (`accepted.json`, `actions/{actionId}.json` oder `complete.json` — JSON-Parse- oder Schemafehler einschließlich Korrelationsverstößen), schreibt die Anwendung eine strukturierte Fehler-Rückmeldung als `error.json` ins Versuchsverzeichnis, statt das Ereignis sofort in „Verarbeitung ungeklärt" zu überführen: Die Datei benennt die betroffene Antwortdatei, die Fehlerart und die Parse-Position; das Ereignis bleibt offen und wartet auf eine korrigierte Neuablage im selben Versuch — ohne verbrauchten Zustellversuch —, ein unverändertes Fehlerbild zählt nicht erneut, und erst nach `ScmEvents:MaxResponseCorrectionRounds` (Standard 3) unterschiedlichen fehlerhaften Ablagen geht das Ereignis mit dem letzten Fehler als Grund in „Verarbeitung ungeklärt". Die Zustellung an eine CLI erfolgt kontrolliert: Ein Prompt wird erst geschrieben, wenn die Sitzung mindestens zehn Sekunden ununterbrochen eingabebereit ist — meldet die CLI die Eingabebereitschaft erst seit Kürzerem, bleibt das Ereignis mit entsprechendem Wartegrund in der Queue und wird zum nächsten Versuchszeitpunkt erneut geprüft. Ein ungewisser Zustellstatus wird nicht automatisch erneut gesendet. Der manuelle Neuversand aus der Ereignisübersicht meldet bei verweigertem Neuversand (veränderter Versuchszustand) eine erklärende Meldung statt still wirkungslos zu bleiben. Den Klärungsstatus „Verarbeitung ungeklärt" setzt der Abgleich nur bei tatsächlichem Korrelationsverlust der CLI-Sitzung (fehlende, beendete oder einem anderen Lauf zugeordnete Sitzung) — eine lebende, korrelierte Sitzung belegt laufende Verarbeitung, sodass eine überschrittene Zeitfrist allein nicht mehr zur Falschdeklaration führt. Bei der Zustellung können dem Prompt je Ereignisart konfigurierbare Anhänge mitgegeben werden (Einstellungen → Automatisierung → Aufgaben ausführen: Allgemein, Issue, Issue-Kommentar, Pull Request, Pull-Request-Kommentar inklusive Reviews) — etwa Hinweise auf Skills oder Bearbeitungsregeln; sie verändern weder den gespeicherten Ereignistext noch die Trigger-Prüfung. Nicht mehr relevante Ereignisse lassen sich in der Übersicht endgültig **abbrechen** (Endstatus, keine weiteren Zustell-/Prüfversuche oder GitHub-Antworten; eine laufende CLI-Verarbeitung wird nicht beendet). Ein erfolgreicher Abbruch fordert außerdem die ereignisgesteuerte Startprüfung an — eine dabei auf ein verbleibendes Direktivenziel zurückgestufte Aufgabenpause gibt ihren Ausführungsplatz sofort frei. Einzelne wartende Ereignisse ohne begonnenen Zustellversuch lassen sich in der Übersicht über **„Jetzt verarbeiten…"** einmalig sofort in die Verarbeitung geben: Ein Bestätigungsdialog benennt den aktuellen Wartegrund ausdrücklich, danach überstimmt die Aktion genau für diesen einen Versuch die Zulassungs- und Verzögerungsregeln — Wiederholungs-Backoff und Fälligkeit, Vorgänger-Reihenfolge, eine pausierte Aufgabe, die Parallel-Limits samt Startplatz-Reservierung und die Stabilitätsfrist —, während Zustell-Validierungen, CLI-Bereitschafts- und Konsistenzprüfungen unverändert wirksam bleiben; der Eingriff wird mit dem überstimmten Wartegrund im Aufgabenprotokoll vermerkt. Bei einem per Verzögerungs-Keyword zurückgestellten Ereignis wird die aus der Direktive abgeleitete Aufgabenpause wie beim Abbrechen zurückgestuft; eine bewusst gesetzte Anwenderpause gilt dagegen nur für dieses eine Ereignis als überstimmt und sperrt die übrigen Ereignisse weiter. Im selben Text wie der Trigger kann das konfigurierbare **Verzögerungs-Keyword** (Standard `#verzögert`, eigene Einstellung unter Einstellungen → Automatisierung → Aufgaben ausführen) mit Angaben wie `30min`, `4h`, `2t`, `1w` oder `m1` (Kalendertag im Monat, maximal 32 Tage) eine zeitversetzte Ausführung anfordern: Das Ereignis erhält den Status **Verzögert**, die Aufgabe wird bis zum Zielzeitpunkt pausiert, der Empfang wird auf GitHub kommentiert und der persistierte Wartezustand übersteht Neustarts und blockiert den Auto-Shutdown. Optional erkennt die Anwendung außerdem **neu angelegte Issues** (Issue-Aufbereitung, globaler Schalter `scm.issueaufbereitung.enabled` plus Repository-Freischaltung, Einstellungen → Automatisierung → Issue-Aufbereitung): nach einem einmaligen Beobachtungsbeginn ohne Retro-Scan entsteht pro Issue genau ein interner Aufbereitungsauftrag — eine Zweck-markierte Aufgabe plus ein trigger-freies, in der Ereignisübersicht als „Issue-Aufbereitung" sichtbares Ereignis, das bis zum eigenen Ausführungspfad geparkt bleibt. Trägt das neue Issue zugleich einen qualifizierten Kommentar, wird dessen Ereignis derselben Aufbereitungs-Aufgabe zugeordnet statt eine zweite Aufgabe anzulegen; umgekehrt bindet die Aufbereitungs-Erkennung ihr internes Ereignis an eine bereits vorhandene geeignete Aufgabe — pro Issue bleibt es so bei genau einer Aufgabe. Die Entdeckung ist modusunabhängig: Neben der Erkennung im Enumerationskanal des Modus „Benutzerkonto" enumeriert ein eigener Zyklus (`ScmIssuePreparationMonitoringService`, Poll-Intervall der Ereignisüberwachung) die freigeschalteten Repositories immer unter dem Benutzerkonto — die Aufbereitung greift damit auch im Modus „Separates Konto" und bei deaktivierter Ereignisüberwachung; ein Auswertungs-Checkpoint je Issue dedupliziert beide Erkennungspfade und begrenzt Beschreibungs-Reads auf neue beziehungsweise fehlerbehaftete Referenzen.

Der **Beobachtungsweg für GitHub-Ereignisse** (Einstellungen → Automatisierung → Remote-Übersicht) wählt zusätzlich zwischen dem bisherigen regelmäßigen Abruf und dem GitHub-App-Weg: Im GitHub-App-Modus meldet GitHub Ereignisse über die eingerichtete GitHub-App an den Status-Server, und die App holt sie dort ab — der eigene Abruf für GitHub ruht erst, sobald die Einrichtung über den Status-Endpunkt bestätigt vollständig ist, und reaktiviert sich andernfalls (etwa bei Serverausfall) von selbst, damit keine Ereignisse verloren gehen; über beide Wege doppelt eintreffende Beobachtungen dedupliziert der Ereigniskern nach der „zuerst gewinnt"-Regel. Der Modus **„Separates Konto"** ersetzt die repository-weite Enumeration durch die Überwachung der GitHub-Notifications-Inbox eines eigenen Bot-Kontos: Aus Einträgen mit `reason = mention` entstehen Ereignisse — getriggert wird durch eine frei stehende `@mention` des Bot-Kontos durch den Repository-Owner oder das Konto `github-actions` in einer Issue-/PR-Beschreibung oder einem Kommentar. Als zweiter Auslöser gilt `reason = assign`: Die Zuweisung eines Issues oder Pull Requests an das Bot-Konto macht die Referenzbeschreibung zum Auftragsinhalt — ohne `@mention`- oder Keyword-Pflicht —, sofern der Zuweisende (jüngstes wirksames `assigned`-Ereignis des Referenz-Verlaufs) der Repository-Owner, das Bot-Konto selbst oder ein Konto der Vertrauensliste (`github-actions[bot]`, `app/github-actions`) ist; eine leere Beschreibung, ein nicht bestimmbarer oder unberechtigter Zuweisender und eine vor der Verarbeitung entzogene Zuweisung erzeugen kein Ereignis, jede erneute Zuweisung dagegen eine neue Verarbeitung auf derselben Aufgabe — der zugestellte Prompt trägt dabei einen festen Hinweis auf die Assignee-Herkunft. Voraussetzung ist ein zweiter Personal Access Token (empfohlene Scopes `notifications` + `repo`), der unter **Einstellungen → Plugins → GitHub → Authentifizierung** im Feld **„Personal Access Token des separaten Kontos"** hinterlegt wird (Credential-Key `Softwareschmiede.GitHub.AgentToken`); das Speichern des Modus ohne eingetragenes Token wird abgelehnt. Das Bot-Konto benötigt Collaborator-Schreibrecht auf den überwachten Repositories. Notifications zu Repositories ohne registriertes, aktiviertes Projekt werden verworfen und als Verwerfungsdiagnose in der SCM-Ereignisübersicht sichtbar — ohne den Monitoring-Hinweis auszulösen. Im separaten Modus entfällt die repository-weite Enumeration der Ereignisüberwachung — die Backmerge-Prüfung und die Entdeckung neu angelegter Issues für die Issue-Aufbereitung laufen davon unabhängig in eigenen Zyklen immer unter dem Benutzerkonto. Alle GitHub-API-Zugriffe der Überwachung und der übrigen Lesepfade laufen prozesslos über HTTP (`HttpClient`); `gh`-Kindprozesse entfallen dort vollständig. Die GitHub CLI bleibt nur für die seltenen Komfortaktionen Issue-Anlage, PR-Anlage und PR-Abschluss (Merge/Review) sowie als optionales Werkzeug in Agenten-Sitzungen erforderlich.

Die CLI-Unterstützung ist eingeschränkt: Codex CLI, Claude CLI und Devin CLI werden nur verwendet, wenn Version, Berechtigungen und der konkrete Zugriff auf den geprüften Antwortkanal erfolgreich nachgewiesen sind. Der KI-Simulator funktioniert nur im eigens gestarteten SCM-Modus. GitHub Copilot CLI und andere Plugins werden für diese Ereigniszustellung derzeit nicht unterstützt. Details und Grenzen stehen in der [Dokumentation zur GitHub-Ereignisüberwachung](docs/help/plugins/github-ereignisse/index.md). Vertrauensabfragen der CLIs für neue Aufgabenverzeichnisse werden vor dem Start pfadgenau in der benutzerbezogenen CLI-Konfiguration vorbereitet; bleibt dennoch ein Dialog offen, wird er als eigener Wartegrund angezeigt und die Zustellung nach der Beantwortung im Terminal automatisch fortgesetzt.

Die **Abschlussüberwachung** (Einstellungen → Automatisierung → Aufgaben beenden) beendet Aufgaben mit SCM-Referenz automatisch: Sind alle verknüpften Pull Requests geschlossen oder gemergt — oder, ohne Pull-Request-Verknüpfung, das verknüpfte Issue geschlossen —, startet eine einstellbare Wartezeit (Standard 60 Minuten), deren erkannter Beginn persistiert und damit neustartsicher ist; danach läuft derselbe Abschluss-Pass wie beim manuellen Abschließen (CLI-Stopp, Rückzug geplanter Prompts, Klon-Löschung). Zurückgestellt wird die Beobachtung nur durch transient offene Ereignisse der Aufgabe — abgeschlossene, abgebrochene sowie die terminalen, ausschließlich manuell klärbaren Stati „Verarbeitung ungeklärt" und „Zustellung ungewiss" blockieren weder den automatischen Abschluss noch die Zustellung nachfolgender Ereignisse derselben Aufgabe. Ein vom Agenten über den Antwortkanal im Abschluss gemeldeter Pull Request wird dabei auch dann als Referenz der Aufgabe registriert, wenn das Ereignis nicht sauber abgeschlossen wurde.

## Aktive WorkItemsList

Die Seitenleisten-Sektion **„Aktive Aufgaben"** und die gleichnamige Liste im Dashboard zeigen **alle** aktiven Aufgaben (Status `Started`/`Waiting`) ohne Mengenlimit als kompakte, dreizeilige Kacheln an — die gemeinsame, unbegrenzte Abfrage liegt zugleich der Fußzeilen-Zählung, der Auto-Shutdown-Entscheidung und der Update-Sicherheitsprüfung zugrunde, sodass Anzeige- und Zählmenge nicht divergieren können; im Dashboard scrollt die Liste bei mehr Einträgen als Fensterhöhe:

- **Kachel-Aufbau:** Aufgabentitel, Repository-Name als Untertitel (Fallback: Projektname) und eine Symbolzeile mit Auftragsart-Badge (nur Symbol: `✋` Manuell, `📣` Anweisung, `🔍` Issue-Aufbereitung, `🔀` Pull Request, `⚠` Alert — entfällt bei unbekannter Auftragsart), SCM-Symbol, KI-Symbol und Statussymbol (`⏸`/`⏳`/`▶`/`✓`) sowie einem To-do-Button mit der Anzahl offener To-Dos. Reicht die Kachelbreite nicht für alle Elemente einer Zeile, bricht die Symbolzeile auf eine Folgezeile um, sodass der To-do-Button stets vollständig sichtbar und klickbar bleibt. Plugin-Namen, Auftragsart-Klartext und Status-Volltext (inkl. Pausiert-Countdown) stehen per ToolTip zur Verfügung.
- **Live-Status der Kachel:** Das Statussymbol folgt dem Live-Zustand der CLI-Session — solange ein gehandelter CLI-Prozess läuft, zeigt die Kachel `▶ Läuft` bzw. `⏸ Wartet`; `✓ Bereit` erscheint nur, wenn kein Prozess läuft. Fehlen die persistierten Laufdaten dazu (z. B. nach einer Session-Wiederverwendung), werden sie selbstheilend nachgezogen — Kachel und CLI-Status-Fußzeile der Detailansicht zeigen damit stets denselben fachlichen Zustand.
- **Klickbare Kachel:** Die gesamte Kachel navigiert per Klick zur Aufgabendetailansicht — ein separater Navigations-Button entfällt. Der To-do-Button in der Symbolzeile bleibt eigenständig klickbar und öffnet den Dialog der offenen To-Dos, ohne die Navigation auszulösen.
- **Umschaltbare Anzeigemodi:** Vier Modus-Buttons in der Titelleiste der Liste schalten zwischen **„Datum"** (flache Liste, absteigend nach letzter fachlicher Chat-Aktivität — anwendungsvermittelte Prompt-Übergabe, direkte Konsoleneingaben zählen nicht; Fallback Erstellungszeitpunkt), **„Repository"**, **„KI"** und **„Art"** um. Die Gruppenmodi „Repository" und „KI" sortieren die Gruppen alphabetisch, „Art" folgt der festen Reihenfolge der Auftragsarten; die Einträge innerhalb einer Gruppe sind jeweils nach Priorität und letzter fachlicher Chat-Aktivität sortiert. Fallback-Gruppen („Ohne Repository", „Nicht ausgeführt" bzw. „Ohne Auftragsart") stehen am Ende. Die Buttons sind in Seitenleiste und Dashboard verfügbar und werden — wie die gesamte Aufgabenliste der Seitenleiste — in deren eingeklapptem Zustand (48 px) ausgeblendet; nach dem Aufklappen erscheinen beide wieder.
- **Auf-/zuklappbare Gruppen:** In den drei Gruppenmodi wird jede Gruppe als `Expander` mit Kopfzeile „{Gruppenname} ({Elementanzahl})" gerendert und lässt sich einzeln über ihren Kopf ein- und ausklappen. Eine zugeklappte Gruppe zeigt nur noch ihren Kopf — ihre Kacheln sind verborgen, bleiben aber Teil der Listen- und Zählmenge (rein visuelle Wirkung); der flache Modus „Datum" hat keine Gruppenköpfe. Gruppen ohne gespeicherten Zustand sind aufgeklappt; gespeicherte Zustände aktuell nicht existierender Gruppen werden mitgeführt, sodass eine wiederkehrende Gruppe ihren Zustand zurückerhält.
- **Prioritätsstaffel:** In den gruppierten Modi erscheinen innerhalb jeder Gruppe zuerst Aufgaben mit aktuell laufender CLI-Ausführung, danach klärungsbedürftige Aufgaben — solche mit SCM-Ereignissen in den ausschließlich manuell klärbaren Stati „Verarbeitung ungeklärt"/„Zustellung ungewiss" oder mit endgültig gestopptem Wiederholversand —, danach der Rest; innerhalb einer Staffel bleibt die zeitliche Sortierung (letzte fachliche Chat-Aktivität absteigend) erhalten. Klärungsbedürftige Aufgaben sind damit weit oben in der Liste auffindbar, ohne dass die Queue-Ansicht „SCM-Ereignisse" bekannt sein muss. Im flachen Modus „Datum" führt dagegen allein der Aktivitätszeitstempel: Ein Statuswechsel (läuft/wartet) oder das Ende eines CLI-Prozesses verändert die Position einer Aufgabe nicht — nur ein neuer fachlicher Prompt rückt sie nach vorn; die Prioritätsstaffel wirkt dort nur noch bei gleichem Aktivitätszeitpunkt als Tie-Breaker.
- **Persistenz:** Der gewählte Modus wird pro Ansicht in der `AppSetting`-Tabelle gespeichert (`aktiveaufgaben.listenmodus` für die Seitenleiste, `aktiveaufgaben.listenmodus.dashboard` für das Dashboard) und beim App-Start wiederhergestellt. Der Zugeklappt-Zustand der Gruppen wird ebenfalls pro Ansicht persistiert — als JSON-Sammelwert je Gruppierungsmodus unter `aktiveaufgaben.gruppen.zugeklappt` bzw. `aktiveaufgaben.gruppen.zugeklappt.dashboard` (Schlüssel `AppSettingService.ActiveWorkItemsGroupCollapseKey`/`ActiveWorkItemsGroupCollapseDashboardKey`) — und überlebt Moduswechsel, den View-Neuaufbau durch den 5-s-Refresh und den App-Neustart; fehlende oder ungültige Werte gelten als „alle Gruppen aufgeklappt".
- **Plugin-Symbole:** Die Symbole liefert der Plugin-Vertrag — `IPlugin.PluginSymbol` ist als binärkompatibles Default-Interface-Member deklariert (Fallback `◻`); alle mitgelieferten Plugins definieren eigene Glyphen (z. B. 🐙 GitHub, 🪣 BitBucket, 📁 Local Directory, ✳ Claude CLI, ✈ GitHub Copilot, ◈ Codex, 🤖 Devin, 🧪 KI-Simulator).

Die Implementierung liegt in `ActiveTasksListControl`, `MainWindowViewModel`, `DashboardViewModel`, `WorkItemListMode`, `WorkItemListLayout`, `WorkItemListModeService`, `WorkItemGroupCollapseState`, `WorkItemGroupCollapseBinding`, `WorkItemGroupCollapseService`, `ActiveWorkItemPanelItem`, `ActiveWorkItemPriority`, `ScmEventStore` (Klärungsabfrage `GetWorkItemIdsNeedingClarificationAsync`) und `AiExecutionStatusSymbolConverter`. Abgedeckt wird das Feature u. a. durch `WorkItemListLayoutTests`, `WorkItemGroupCollapseServiceTests_*`, `WorkItemGroupCollapseBindingTests_*`, `AiExecutionStatusSymbolConverterTests` und den E2E-Test `E2E_WorkItemsListModes`.

## Zeitgesteuerter Prompt-Versand

In der Aufgabendetailansicht lässt sich ein (platzhalteraufgelöster) Prompt zu einer Ziel-Uhrzeit an die CLI-Session der Aufgabe planen statt ihn sofort zu senden — pro Aufgabe ist maximal ein Plan aktiv, ein erneutes Planen ersetzt den vorherigen. Geplante Prompts werden vom Singleton `PromptScheduleDispatchService` verwaltet und sind persistent:

- Der Plan wird als `ScheduledPrompt`-Datensatz in der SQLite-Datenbank gespeichert (`ScheduledPromptStore`, Unique-Index auf `WorkItemId`, `DeleteBehavior.Cascade` beim Löschen der Aufgabe) und überlebt damit das Verlassen der Detailansicht, einen CLI-Stopp und einen App-Neustart.
- Beim App-Start stellt `PromptScheduleDispatchService.RestoreScheduledPromptsAsync` die persistierten Pläne wieder her (aufgerufen in `App.xaml.cs` nach `MigrateAsync`): zukünftige Zielzeiten erhalten einen Timer, verstrichene gehen in den Zustand „wartet auf Session" über und werden beim nächsten CLI-Start der Aufgabe nachgestellt (`AiExecutionService.CliProcessStatusChanged` → `DeliverAfterSessionStartAsync`). Liegt zum Fälligkeitszeitpunkt keine aktive `ITerminalSession` vor, wartet der Plan ebenfalls auf die nächste Session statt still verworfen zu werden. Verwaiste Datensätze (Aufgabe nicht mehr vorhanden) werden beim Restore entfernt.
- Eine aktive Pause verschiebt den geplanten Prompt auf das Pausenende — der persistierte Zielzeitpunkt wird mit aktualisiert.
- Die Detailansicht zeigt den persistierten Plan auch nach einem Wiederöffnen an („Prompt in Wartestellung" mit Zielzeit bzw. „Prompt wartet auf CLI-Start"); der `⏳`-Indikator in der aktiven WorkItemsList folgt demselben Zustand (`ScheduledPromptChanged`-Event). Über den Button **„Wartestellung aufheben"** (`CancelScheduledPromptCommand` → `CancelScheduledPromptAsync`) lässt sich ein Plan explizit stornieren — Eintrag und Datensatz werden entfernt. Der Aufgabenabschluss storniert einen geplanten Prompt ebenfalls.
- Jeder Versand ohne beobachtende Detailansicht (Hintergrundversand) schreibt einen `LogEntryType.SystemMessage`-Eintrag („Zeitgesteuerter Prompt versendet." bzw. „Zeitgesteuerter Prompt nach CLI-Start zugestellt.").

Die Implementierung liegt in `PromptScheduleDispatchService`, `ScheduledPromptStore`, `ScheduledPrompt`, `ScheduledPromptInfo`, `TaskDetailViewModel`, `DevelopmentProcessService` und `App.xaml.cs`. Abgedeckt wird das Feature u. a. durch `PromptScheduleDispatchServiceTests`, `TaskDetailViewModelTests_ScheduledPrompt`, `MainWindowViewModelTests_ScheduledPrompt` und den E2E-Test `E2E_ScheduledPrompt`.

## Aufgaben pausieren und Session-Limits erkennen

Aufgaben lassen sich zeitgebunden pausieren. Zusätzlich erkennt die Anwendung Session-Limits in der CLI-Ausgabe und pausiert betroffene Aufgaben automatisch.

### Pause einstellen und aufheben

- In der Ribbon-Gruppe **Aufgabe** der Aufgabendetailansicht öffnet **„Pause einstellen"** (`SetPause`) den `WorkItemPauseDialog` mit Datum- und Uhrzeit-Eingabe (Vorbelegung: nächste volle Minute).
- Der Button ist nur sichtbar, wenn die Aufgabe den Status `New`, `Started` oder `Waiting` hat.
- `WorkItemService.SetPauseAsync` persistiert den UTC-Zeitpunkt in `WorkItem.PausedUntilUtc` und schreibt einen `LogEntryType.SystemMessage`-Eintrag. Über **„Pause aufheben"** im selben Dialog lässt sich eine aktive Pause vorzeitig beenden.
- Der Pause-Endzeitpunkt muss in der Zukunft liegen. Das Ende der Pause ist rein zeitbasiert — es gibt keine automatische Wiederaufnahme der CLI.

### Anzeige

- Die Kachel in der Seitenleisten-Sektion **„Aktive Aufgaben"** zeigt das Statussymbol `⏸`; der Volltext `Pausiert (noch hh:mm:ss)` — ab 24 Stunden Restzeit `d.hh:mm:ss` — steht als ToolTip auf dem Symbol. Die Kachel wird per `Opacity`-Trigger auf `0,55` abgeschwächt (`AiExecutionStatusConverter`/`AiExecutionStatusSymbolConverter`, `ActiveTasksListControl`).
- Die Detailansicht blendet im Ribbon zusätzlich `⏸ Pausiert bis dd.MM.yyyy HH:mm` ein.

### Wirkung einer aktiven Pause

- Blockiert: manueller Start (`StartProcessAsync`/`StartProcessAndCliAsync`), CLI-Neustart (`RestartCliAsync`), Wiederherstellung (`WorkItemRecoveryService`) sowie das Senden und Planen von Prompts.
- Bereits geplante zeitgesteuerte Prompts verschiebt der `PromptScheduleDispatchService` auf das Pausenende statt sie zu verwerfen.
- Ein laufender CLI-Prozess wird niemals unterbrochen — die Pause greift nur für neu ausgelöste Aktionen.
- In der SCM-Ausführungsbegrenzung belegt eine pausierte Aufgabe keinen Platz — weder im globalen noch im Plugin-Zähler: Der Platz gilt ab dem Setzen der Pause als frei, und das nächste wartende SCM-Ereignis startet über die ereignisgesteuerte Startprüfung sofort, ohne auf den nächsten Poll zu warten. Läuft die Pause bei weiterlaufendem Prozess ab, zählt die Aufgabe wieder als belegt (das Limit begrenzt Starts, nicht laufende Prozesse). Dieselbe Freigabe gilt für eine Aufgabe, deren SCM-Sitzung nachweislich am Eingabeprompt wartet und deren Ereignisse alle abgeschlossen sind — auch dann rückt das nächste wartende Ereignis ereignisgesteuert nach; kehrt die Aufgabe zur Arbeit zurück, zählt sie wieder als belegt, wobei ein inzwischen gestarteter Folgelauf das Limit zeitweise überschreiten darf (toleriert — das Limit begrenzt nur Starts).

### Automatische Pause bei Session-Limit

- Enthält eine CLI-Ausgabezeile den Marker `[[SOFTWARESCHMIEDE_RATE_LIMIT:<ISO8601>]]` mit gültigem Zeitstempel, ruft der `CliOutputLogWriter` den `AiPluginLimitService`.
- Der Service persistiert den Reset-Zeitpunkt als `AppSetting` unter `plugins.sessionlimit.<AiPluginPrefix>` und pausiert alle aktiv laufenden Aufgaben desselben Plugin-Prefix (pro Aufgabe ein `SystemMessage`-Eintrag).
- Eine manuell gesetzte, später endende Pause wird dabei nicht verkürzt (Max-Semantik); ein bereits abgelaufener Zeitpunkt wird zwar persistiert, löst aber keine Pause aus.
- Marker ohne gültigen Zeitstempel erzeugen weiterhin nur den `LogEntryType.RateLimit`-Eintrag.

### Update-Sicherheitsprüfung

- `CliUpdateSafetyService.CheckAsync` wertet Aufgaben, deren KI-Plugin ein zukünftiges Session-Limit gespeichert hat, nicht als Update-Risiko — die sonst übliche Heartbeat-Toleranz entfällt für sie komplett.

Abgedeckt wird das Feature u. a. durch `AiPluginLimitServiceTests`, `WorkItemServiceTests_Pause`, `PauseWorkItemDialogViewModelTests`, `CliUpdateSafetyServiceTests` sowie die E2E-Tests `E2E_WorkItemPause` und `E2E_SessionLimitPause`.

## Automatisches Herunterfahren (Auto-Shutdown)

Die Fußzeile der Navigations-Seitenleiste zeigt mit „`{n}` laufende Automatisierung(en)" die Anzahl der aktuell laufenden Automatisierungen an — gezählt wird ausschließlich der Klassifikations-Zustand `Running` (`AiExecutionStatusClassification`); wartende, pausierte oder bereite Aufgaben zählen nicht. Bei eingeklappter Navigation wird der komplette Block wie die übrigen Fußzeilentexte ausgeblendet.

- **Aktivierung:** Sobald mindestens eine Automatisierung läuft (oder die Funktion bereits aktiviert ist bzw. ein Countdown läuft), erscheint die Checkbox **„Nach Leerlauf PC herunterfahren"**. Der Aktivierungszustand ist bewusst ein reiner Session-Schalter und wird nicht persistiert — nach einem App-Neustart ist die Funktion wieder ausgeschaltet.
- **Optionen:** Bei aktivierter Checkbox werden das Eingabefeld **„Wartezeit (Minuten)"** (ganzzahlig 0–1440, ungültige Eingaben werden mit einem Fehlertext quittiert und nicht übernommen) und die Checkbox **„Herunterfahren erzwingen"** eingeblendet. Beide Werte werden in der `AppSetting`-Tabelle persistiert (`autoshutdown.toleranz.minuten`, Standard 5; `autoshutdown.force`, Standard aus) und beim nächsten Programmstart vorausgewählt. Eine geänderte Wartezeit wirkt sofort — ein laufender Countdown wird mit dem neuen Wert ab now neu armiert.
- **Countdown:** Sobald die fachliche Anzahl laufender Automatisierungen auf 0 sinkt, armiert der `AutoShutdownOrchestrator` einen Countdown über die Wartezeit; die Fußzeile zeigt die Restzeit („Herunterfahren in X Min. Y Sek." bzw. „X Std. Y Min.", sekündlich aktualisiert). Jeder Statuswechsel — Prozess-Start/-Ende (`RunningCountChanged`), Laufdaten-Wechsel (`RunDataChanged`) oder der 5-Sekunden-Sicherheitstick — löst eine koaleszierte Neuauswertung aus: Beginnt wieder eine Automatisierung, wird der Countdown disarmiert; bleibt die Anzahl 0, läuft er mit dem bestehenden Endzeitpunkt weiter (kein Verhungern durch periodische Heartbeat-Ereignisse). Pro Null-Phase wird der Shutdown höchstens einmal ausgelöst, vorher erfolgt ein finaler Recheck der Anzahl.
- **Auslösung:** Nach Countdown-Ende ruft der Orchestrator `ISystemShutdownService.RequestShutdownAsync(force)` — unter Windows `shutdown /s /f /t 0` (erzwungen) bzw. `shutdown /s /t 0`; unter Linux/macOS unverändert `shutdown -h now` (das Force-Flag wirkt nur unter Windows). Das Deaktivieren der Checkbox während des Countdowns bricht diesen ab; es gibt keinen zusätzlichen Abbruchdialog unmittelbar vor dem Shutdown.
- **Testschutz:** Ist `SOFTWARESCHMIEDE_TEST_DB_PATH` gesetzt (jeder E2E-Start), registriert die App den `RecordingSystemShutdownService`, der Shutdown-Aufforderungen zeilenweise in `system-shutdowns.log` im Testdatenbank-Verzeichnis protokolliert — Tests lösen damit niemals ein echtes Herunterfahren aus.

Die Implementierung liegt in `AutoShutdownOrchestrator`/`IAutoShutdownOrchestrator`, `RunningAutomationsCount`, `AiExecutionStatusClassification`, `SystemShutdownService`/`RecordingSystemShutdownService`, `AutoShutdownSettingsService`, `MainWindowAutoShutdownFlow`, `AppSettingService` und `MainWindow.xaml`. Abgedeckt wird das Feature u. a. durch `AutoShutdownOrchestratorTests`, `RunningAutomationsCountTests`, `AppSettingServiceTests_AutoShutdown`, `MainWindowViewModelAutoShutdownTests`, `RecordingSystemShutdownServiceTests` und den E2E-Test `General_AutoShutdown_E2E`.

## Remote-Übersicht (Status-Webseite)

Eine externe, rein lesende Status-Webseite macht den Gesamtzustand der Anwendung auch ohne laufende App-Sicht einsehbar (z. B. vom Mobilgerät oder Zweitrechner):

- **App-Seite:** Der `RemoteStatusRelayService` hält eine ausschließlich ausgehende SignalR-Verbindung (`wss://`) zum Relay-Endpunkt `/relay` eines Status-Servers und sendet initial sowie periodisch einen Status-Snapshot (laufende Aufgaben, wartende Anwenderaktionen, letzte SCM-Ereignisse, App-Version). Konfiguriert wird das unter **Einstellungen → Automatisierung → Remote-Übersicht** (Funktionsschalter, Server-URL, Anzeigename, im Credential Store hinterlegtes Relay-Token sowie — Zwei-Token-Modell — ein dediziertes Token für die smarte Orchestrierung, automatisch erzeugte Instanz-ID, ehrlicher Verbindungsstatus). Dort startet auch der geführte Wizard zur GitHub-App-Einrichtung; er nutzt dieselbe Server-Verbindung, überträgt Private Key und Webhook Secret nur einmal an den Server und speichert diese Geheimnisse nicht lokal. Nach erfolgreicher Übertragung zeigt er die vollständige, kopierbare Webhook-URL samt serverseitiger Anbindungs-ID, damit sie bei GitHub eingetragen und der Webhook aktiviert werden kann. Ein Ausrufezeichen zeigt eine fehlende oder unvollständige serverseitige Einrichtung an. Die vollständige Anwenderanleitung steht unter [GitHub-App vollständig einrichten](docs/help/einstellungen/github-app-einrichten.md). Zusätzlich holt der `ScmWorkOrderPullService` über dieselbe Server-URL, dasselbe Relay-Token und dieselbe Instanz-ID serverseitig gepufferte SCM-Arbeitsaufträge ab, reserviert sie atomar mit befristeter Lease, reicht nur ihre generische SCM-Beobachtung in den bestehenden Ereigniskern und meldet `Completed`/`Failed` zurück; nicht lokale Aufträge werden freigegeben, Abstürze überlässt er dem Server-Lease-Ablauf; der erste Lauf erfolgt unmittelbar beim Start und jeder Lauf nimmt den sichtbaren Puffer batchweise vollständig auf. Die App deklariert ihre Pull-/Lease-/Abschlussaufrufe je nach Verarbeitungsmodus authoritative als klassischen oder smarten Consumer; beide serverseitigen Auftragsströme bleiben disjunkt und ältere klassische Apps ohne Deklaration erhalten kompatibel den klassischen Strom. Die Credential-Auflösung folgt dem Zwei-Token-Modell mit genau einer zentralen Zuordnungslogik (`RelayTokenCredentialResolution`): Push und klassischer Pull verwenden das Haupt-Relay-Token, der smarte Orchestrierungs-Pull (Aktivierungsprobe wie Laufzeit) ausschließlich das dedizierte Smart-Token — ein fehlendes Smart-Token wird ehrlich als fehlende Hinterlegung mit Handlungsanleitung gemeldet, niemals still durch das Haupttoken ersetzt, sodass beide Modi jederzeit verlustfrei wechselbar bleiben. Der smarte Pull-Dienst klassifiziert Server-Ablehnungen ehrlich: dauerhafte Ablehnungen (Consumer-Art-Konflikt, ungültiges oder widerrufenes Token) werden mit konkreter serverseitiger Ursache und Handlungsanleitung im Laufzeitstatus gemeldet und eskaliert — Abrufe erfolgen dann in zunehmenden Abständen (2 bis höchstens 60 Minuten) statt im Minutentakt —, während vorübergehende Störungen als Unerreichbarkeit gemeldet im Minutentakt wiederholt werden und bei Erfolg sichtbar heilen; eine Korrektur der Token-Registrierung wird ohne Neustart aufgenommen. Details siehe [Hilfeseite Remote-Übersicht](docs/help/einstellungen/remote-uebersicht.md).
- **Server-Seite:** Die neue, separat zu betreibende Deploy-Einheit `server/Softwareschmiede.StatusServer` (ASP.NET Core) nimmt die Snapshots über einen token-abgesicherten SignalR-Hub entgegen, ergänzt GitHub-Daten (offene Pull Requests, Releases, offene Issues) serverseitig und rendert daraus eine schlanke, JavaScript-freie HTML-Status-Seite (`/`, maschinell `/status.json`) hinter einer Cookie-Anmeldung mit den Berechtigungsstufen Administration und Überwacher — in v1 bewusst rein lesend, ohne Kommando-Rückkanal. Zusätzlich besitzt der Server eine relay-token-geschützte JSON-Admin-API für GitHub-App-Anbindungen; deren Private Keys und Webhook Secrets liegen verschlüsselt in einem separaten SecretStorage und werden niemals über die API zurückgegeben. Signaturvalidierte GitHub-Webhooks der freigegebenen Issue-/Kommentar-/Pull-Request-/Review-/Dependabot-/Workflow-Ereignisse transformiert er in das generische SCM-Ereignismodell und puffert sie als persistente, installationsbezogene SCM-Arbeitsaufträge auch ohne verbundene Softwareschmiede-Instanz. Verpasste oder verworfene Deliveries holt er primär über GitHub-Wiederzustellung und ergänzend checkpoint-gestützt über einen API-Abgleich nach; dieser rekonstruiert neben Erstellungsereignissen auch Zuweisungen, Schließen/Mergen, Wiedereröffnungen, Review-Anfragen, Kommentare, eingereichte Reviews, Dependabot-Zustandswechsel und spät fehlschlagende Workflow-Runs webhook-äquivalent, paginiert die Ressourcenarten getrennt und schreibt Checkpoints bei Rate-Limits nicht fort. Zusätzlich stellt er die versionierte relay-token-geschützte HTTP-Pull-API `/api/scm/work-orders/v1` bereit, über die App-Instanzen fällige Aufträge abfragen, atomar mit befristeter Lease reservieren/verlängern/freigeben und `Completed`/`Failed` zurückmelden können. Jeder Auftrag trägt eine persistente, je Consumer-/Installations-/Repository-Transportstrom strikt monotone `ServerSequence`; Relay-Tokens sind serverseitig authoritative entweder klassische oder smarte Consumer, fehlende Deklarationen bedeuten klassisch, und unbekannte oder nicht zum Token passende Consumer-Deklarationen werden fail-closed abgelehnt. Der Server aktualisiert sich zudem selbst über `msTools.Updater` gegen die GitHub-Releases: Release-Kanal (Stable/Pre-Release) und Automatisierungsmodus (Aus/Nur prüfen/Prüfen und installieren) werden in der Admin-Oberfläche konfiguriert, `data/` und `appsettings*.json` bleiben vom Dateiaustausch unberührt.
- **Repository-Erkennung:** Optional ergänzt der StatusServer die explizit konfigurierte GitHub-Repositoryliste automatisch — über ein benutzerbezogenes Token oder, eingeschränkt auf öffentliche Repositories, über einen konfigurierten Owner. Die Erkennung ist standardmäßig aus; private und archivierte Repositories sowie Forks bleiben ohne ausdrückliche Konfiguration ausgeblendet.
- **Repository-Issue-Statistiken:** Für jedes bekannte GitHub-Repository erhebt der StatusServer bedarfsgesteuert (Seitenaufruf mit Frischefenster oder manuelle Aktualisierung) eine repositorybezogene Issue-Statistik — offene/geschlossene Issues, durchschnittliche und mediane Bearbeitungszeit, Backlog-Trend sowie Aufgabenentwicklung der letzten zwölf Monate und Altersstruktur offener Issues als JavaScript-freie Inline-SVG-Diagramme; Pull Requests werden nachweislich nicht als Issues mitgezählt. Die Statistikseite ist über die numerische GitHub-Repository-Id adressiert und damit stabil bei Umbenennungen; die Synchronisation läuft als fortsetzbarer Hintergrundlauf mit persistentem Fortschritt und Rate-Limit-Backoff. Details siehe [Status-Webseite](docs/help/status-webseite/index.md).- **Verträge:** Die gemeinsamen Snapshot-/Handshake-DTOs sowie die versionierten SCM-Arbeitsauftrags-Pull-DTOs liegen im Contract-Projekt `src/Softwareschmiede.StatusContracts`.

Betrieb, Konfiguration und Deployment des Servers (Ersteinrichtung, Benutzer- und Token-Verwaltung, automatische Updates, `data`-Verzeichnis, systemd-Unit, nginx-Reverse-Proxy mit WebSocket-Upgrade) beschreibt [server/README.md](server/README.md).

## Voraussetzungen

| Komponente | Requirement | Hinweis |
|------------|-------------|---------|
| Windows | 10 (Build 17763+) oder 11 | Pflicht für WPF, Windows Credential Store und ConPTY |
| .NET SDK | 11.0+ | benötigt für Build und Test |
| Git | aktuell | für Repository-Workflows |
| GitHub CLI (`gh`) | optional | nur für die GitHub-Komfortaktionen Issue-/PR-Anlage und PR-Abschluss sowie für Agenten-Sitzungen; Überwachung und Lesepfade laufen über HTTP |
| Copilot CLI (`copilot`) | optional | für `Softwareschmiede.Plugin.GitHubCopilot` |
| Claude CLI (`claude`) | optional | für `Softwareschmiede.Plugin.ClaudeCli` |
| Codex CLI (`codex`) | optional | für `Softwareschmiede.Plugin.Codex` |
| Devin CLI (`devin`) | optional | für `Softwareschmiede.Plugin.Devin` |
| Visual Studio Code (`code`) | optional | IDE-Fallback |

## Schnellstart

```powershell
git clone https://github.com/martin-stromberg/Softwareschmiede.git
cd Softwareschmiede

dotnet restore Softwareschmiede.slnx
dotnet build src/Softwareschmiede.App/Softwareschmiede.App.csproj -c Debug
dotnet run --project src/Softwareschmiede.App/Softwareschmiede.App.csproj
```

Beim Build kopiert `CopyPluginsToOutput` die Plugin-DLLs nach `bin/<Configuration>/plugins/`. Zur Laufzeit lädt der `PluginManager` nur whitelisted First-Party-Plugin-Assemblies — fremde DLLs im `plugins`-Verzeichnis werden nicht ausgeführt und als Warnung protokolliert.

## Typischer Ablauf

1. Projekt anlegen und ein SCM-Plugin bzw. Repository zuordnen.
2. Aufgabe anlegen oder aus externen Quellen übernehmen.
3. KI-Plugin auswählen und den Entwicklungsprozess starten.
4. CLI-Ausgabe in der Aufgabendetailansicht verfolgen.
5. Optional die bisherige CLI-Ausgabe als `*.raw` (**„Rohausgabe exportieren“**) oder den byte-exakten Mitschnitt als `*.clireplay` (**„Aufzeichnung exportieren“**) sichern.
6. Änderungen prüfen, To-Dos abschließen und optional einen Pull Request erstellen.

## Konfiguration

### Zugangsdaten

Tokens werden nicht in Dateien gespeichert, sondern über den **Windows Credential Store** gelesen.

| Schlüssel | Zweck |
|-----------|-------|
| `Softwareschmiede.GitHub.Token` | GitHub Personal Access Token |
| `Softwareschmiede.GitHub.AgentToken` | PAT eines separaten GitHub-Kontos — nur für den Überwachungsmodus „Separates Konto" der SCM-Ereignisüberwachung |
| `Softwareschmiede.ClaudeCli.Token` | Anthropic API Key für Claude CLI |
| `Softwareschmiede.Codex.ExecutablePath` | Optionaler absoluter Pfad zur Codex-CLI |
| `Softwareschmiede.Codex.CommandLineParameters` | Zusätzliche Codex-CLI-Argumente |
| `Softwareschmiede.Devin.ExecutablePath` | Optionaler absoluter Pfad zur Devin-CLI; blanke Kommandonamen (`devin`, `devin.exe`) werden über den PATH aufgelöst |
| `Softwareschmiede.Devin.CommandLineParameters` | Zusätzliche Devin-CLI-Argumente |

Beispiel für GitHub:

```powershell
cmdkey /generic:Softwareschmiede.GitHub.Token /user:github /pass:<DEIN_TOKEN>
```

### App-Einstellungen

Die Konfigurationsbasis liegt in `src/Softwareschmiede/appsettings*.json`. Im aktuellen Stand sind dort u. a. konfiguriert:

- `DirectoryStructure:Enabled`
- `DirectoryStructure:MaxDepth`
- `DirectoryStructure:CacheDurationSeconds`
- `Terminal:ReplayBufferByteBudget`
- `Terminal:DefaultCols`
- `Terminal:DefaultRows`
- `Terminal:RecordingByteBudget`

Zusätzlich bindet die Sektion `ScmEvents` technische Laufzeitoptionen der SCM-Ereignisüberwachung (kein UI-Schalter): `ScmEvents:PollInterval`, `ScmEvents:AcceptanceTimeout`, `ScmEvents:CompletionTimeout`, `ScmEvents:RepositoryResolutionCacheTtl` (Lebensdauer des plugin-internen Auflösungscaches, Standard `00:15:00`) und `ScmEvents:MaxResponseCorrectionRounds` (maximale Zahl über `error.json` zurückgemeldeter, jeweils unterschiedlicher ungültiger CLI-Antwortablagen je Zustellversuch, Standard `3`; Werte < 1 gelten als 1). Details siehe [GitHub-Ereignisüberwachung — Technische Konfiguration](docs/help/plugins/github-ereignisse/installation.md).

### Datenbank und Logs

- **Produktive Releases:** `%LocalAppData%\Softwareschmiede\softwareschmiede.db`
- **RC-/Entwicklungsbuilds:** `{AppContext.BaseDirectory}\softwareschmiede.db`
- **Test-Override:** `SOFTWARESCHMIEDE_TEST_DB_PATH`
- **Logs:** `{AppContext.BaseDirectory}\logs\softwareschmiede-<Datum>.log`

### `start.ps1`

`start.ps1` aktualisiert alle `Properties/launchSettings.json`-Dateien im Repository automatisch auf freie lokale HTTP-Ports. Das ist für lokale Debug-Sessions gedacht; das Skript akzeptiert dabei keinen manuellen Portparameter, sondern vergibt Ports selbst.

## Projektstruktur

```text
.
├── src/
│   ├── Softwareschmiede/                  # Kernlogik, EF Core, Services
│   ├── Softwareschmiede.App/              # WPF-Desktopanwendung
│   ├── Softwareschmiede.Plugin.Contracts/ # Plugin-Verträge
│   ├── Softwareschmiede.StatusContracts/  # Snapshot-/Relay-Verträge der Remote-Übersicht
│   ├── Softwareschmiede.Tests/            # Unit-/UI-/E2E-Tests
│   └── Softwareschmiede.IntegrationTests/ # Integrationstests
├── plugins/                               # Plugin-Projekte
├── server/                                # StatusServer (ASP.NET Core) — separat betriebene Remote-Übersicht
├── docs/                                  # Feature-, Hilfe- und CI/CD-Dokumentation
├── scripts/                               # Build-/Release-/Test-Hilfsskripte
├── site/                                  # Quellen der öffentlichen GitHub-Pages-Projektseite
└── Softwareschmiede.slnx
```

## Tests

Reguläre und OS-nahe Tests werden getrennt ausgeführt:

```powershell
# Reguläre Tests
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" -c Debug
dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj --filter "Category!=OsInterface" -c Debug

# OS-nahe Tests (best effort, inkl. E2E/ConPTY)
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface" -c Debug
dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj --filter "Category=OsInterface" -c Debug

# Nur E2E-Tests
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface&FullyQualifiedName~E2E" -c Debug
```

Als nachweislich umgebungsflaky klassifizierte OS-nahe Tests tragen zusätzlich die Kategorie `Flaky` — immer nur in Kombination mit `OsInterface` (durch `FlakyConventionTests` abgesichert), die blockierende Lane bleibt retry-frei. Schlägt ein `Flaky`-Test in der CI fehl, wiederholt `scripts/Retry-FlakyTests.ps1` genau diesen Fehlschlag einmal; `scripts/Analyze-FlakyTestResults.ps1` wertet TRX-Resultse auf Flake-Ereignisse aus und meldet Quarantäne-Kandidaten. Lokal bildet `scripts/Run-AllTestsIndividually.ps1` denselben Einmal-Retry ab. Details und Vergaberegeln: [OS-Interface-Tests](docs/help/stabilitaet/os-interface-tests.md).

Für Coverage verwenden die CI-Workflows `XPlat Code Coverage` und erzwingen auf `staging` eine **Line-Coverage von mindestens 70 %** für die regulären Tests.

## CI/CD

Die Repository-Automation ist branchbasiert aufgebaut:

- **`pr-staging-ci.yml`** prüft Pull Requests nach `staging` mit Format-Check, Security Scan, Build und Tests.
- **`staging-ci.yml`** baut auf Push nach `staging`, erzeugt bei Versionsänderungen Pre-Releases und prüft die Coverage-Schwelle.
- **`staging-to-main-promotion.yml`** erstellt direkt nach jedem Push auf `staging` einen Draft-PR von `staging` nach `main`, sobald `main` hinter `staging` zurückliegt.
- **`verify-pr-source.yml`** erlaubt Pull Requests nach `main` ausschließlich aus `staging`.
- **`release.yml`** erstellt auf `main`-Pushes oder `v*.*.*`-Tags GitHub-Releases.
- **`sync-staging-with-main.yml`** erstellt nach einem Release einen automatischen Backmerge-PR von `main` nach `staging`.
- **`security-scan.yml`** führt zusätzlich einen geplanten Dependency-Sicherheitscheck aus.
- **`pages.yml`** stellt die statische Projektseite aus `site/` über GitHub Pages unter [martin-stromberg.github.io/Softwareschmiede](https://martin-stromberg.github.io/Softwareschmiede/) bereit — ausgelöst durch Pushes auf `main` mit Änderungen unter `site/` sowie manuell per `workflow_dispatch`.
- **`review-architecture-security.yml`**, **`review-nuget-packages.yml`** und **`review-compliance.yml`** legen zeitgesteuert Issues mit `@softwarewerkstatt`-Erwähnung an — monatlich am 1. Tag des Monats (Architektur- und Sicherheitsreview), wöchentlich montags (NuGet-Paketprüfung) und jährlich am 1. Januar (Compliance- und Copyright-Review). Eine labelbasierte Duplikatprüfung verhindert parallele offene Issues desselben Prüftyps; die Issues entstehen unter der Owner-Identität via `REVIEW_ISSUE_TOKEN` (verbindlicher Workflow-Bestandteil; die SCM-Ereignisüberwachung würde inzwischen auch das `github-actions`-Konto als Autor akzeptieren).
- **`create-review-issue.yml`** enthält die gemeinsame Logik der drei Review-Workflows (`workflow_call`): Secret-Guard, Label-Erzeugung, Duplikatprüfung und Issue-Erzeugung.

Die Release-Pipeline nutzt `semantic-release` aus `package.json` sowie die GitHub CLI für Release-Erstellung und Asset-Upload.

## Dokumentation

- [Anwendungsdokumentation](docs/help/index.md)
- [CI/CD-Dokumentation](docs/CI_CD.md)
- [Contributing Guide](CONTRIBUTING.md)
- [Security Policy](SECURITY.md)
- [Änderungsprotokoll](changes.log)

## Lizenz

Dieses Projekt steht unter der [MIT-Lizenz](LICENSE).
