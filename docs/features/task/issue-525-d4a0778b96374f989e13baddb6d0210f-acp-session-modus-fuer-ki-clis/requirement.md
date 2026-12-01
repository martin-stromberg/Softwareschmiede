# Übersetzte Anforderung: ACP-Session-Modus für KI-CLIs einführen (Einstieg: Devin, per Plugin umschaltbar)

**Quelle:** Issue #525 / Aufgaben-ID `d4a0778b-9637-4f98-9e13-baddb6d0210f`
**Branch:** `task/issue-525-d4a0778b96374f989e13baddb6d0210f-acp-session-modus-fuer-ki-clis`

## Fachliche Zusammenfassung

Der KI-Plugin-Vertrag (`CliAiPluginBase`/`IAiPlugin`) wird um einen zweiten, nicht-terminalen Hosting-Modus erweitert: Neben der bisherigen Konsolen-Session (ConPTY/`PseudoConsoleSession` hinter `ITerminalSession`) kann eine KI-CLI als ACP-Server (Agent Client Protocol, JSON-RPC über stdio) gehostet werden — die Anwendung agiert dabei als ACP-Client gegen `devin acp`. Zunächst implementiert nur das Devin-Plugin diesen Modus; pro Plugin mit beiden Fähigkeiten wird der Session-Modus (`ACP`/`Konsole`) in den Plugin-Einstellungen gewählt und persistent gespeichert, wobei Konsole der sichere Fallback bleibt. Im ACP-Modus rendert die Aufgaben-Chat-/CLI-Ansicht die strukturierten `session/update`-Events (Nachrichten-Chunks, Tool-Calls mit Status, Pläne) selbst, Rückfragen/Berechtigungen kommen als beantwortbare Protokoll-Objekte (`request_permission`/Interaktions-Anfragen) an, Prompts werden per `session/prompt` statt per Tasten-Simulation gesendet, und als Mitschnitt wird ein strukturiertes Sitzungstranskript persistiert (Nachfolger von `.raw`/`.clireplay` für diesen Modus).

## Fachlicher Scope

- **Verarbeitungseinheit:** Eine KI-CLI-Session einer Aufgabe (Work Item) im gewählten Hosting-Modus — Session-Start, Prompt-Versand, Event-/Statusdarstellung, Interaktionsbeantwortung und Session-Ende. Zum Scope gehört der gesamte Lebenszyklus der Session pro Aufgabe im ACP-Modus, nicht jedoch der Konsolen-Modus selbst (unverändert) und nicht ACP-fähige Erweiterungen anderer Plugins.
- **Auslösende Ereignisse:**
  - Aufgabenstart/-fortsetzung/-abschluss, der eine CLI-Session des betroffenen Plugins startet (wie heute über den Terminal-Session-Pfad, nun modusabhängig).
  - Auswahl des Session-Modus in den Plugin-Einstellungen durch den Anwender (wirkt beim nächsten CLI-Start).
  - SCM-Ereignis, das einen Prompt an die laufende Session auslöst (`ScmEventOrchestrator` → `session/prompt` statt Tasten-Simulation).
  - Eingehende ACP-Anfragen der CLI (`request_permission`/Interaktions-Anfragen) — erfordern eine Beantwortung durch die Anwendung/den Anwender.
  - ACP-Startfehler (fehlende/alte `devin`-Installation ohne `acp`-Subkommando, Start-/Handshake-Fehler).
- **Erwartete Wirkung:**
  - Eine Aufgabe mit Devin im ACP-Modus startet `devin acp`, sendet den Prompt per Protokoll und zeigt Antworten, Tool-Calls (mit Status) und Pläne strukturiert in der Aufgabenansicht — Aufgabenstart, -fortsetzung und -abschluss funktionieren wie im Konsolen-Modus.
  - Auswahl-Rückfragen/Berechtigungsanfragen liegen als beantwortbares Protokoll-Objekt vor — ohne Screen-Matching und ohne `WaitingForInput`-Inaktivitäts-Heuristik (4 s) in diesem Modus.
  - SCM-Ereignisse werden im ACP-Modus gleichwertig verarbeitet (accepted → actions/results → complete inkl. `pullRequestNumber` und Attachments über den dateibasierten Antwortkanal, unverändert).
  - Bei ACP-Startfehlern ist der Fehler eindeutig sichtbar; der Konsolen-Modus bleibt nutzbar — kein stiller Zustandsverlust.
  - Für alle anderen KI-Plugins und den Konsolen-Modus ändert sich nichts.
- **Umgang mit fehlenden Objekten:**
  - **Kein persistierter Session-Modus für ein Plugin:** Standard/Default definieren (Annahme: `Konsole` als sicherer Ausgangswert).
  - **Plugin deklariert keine ACP-Fähigkeit:** Modus-Auswahl wird nicht angeboten; Konsolen-Pfad bleibt einziger Modus.
  - **`devin acp` nicht startbar (Executable fehlt, Version ohne ACP, Handshake schlägt fehl):** Fehler eindeutig in der Aufgabenansicht/dem Status melden; Session nicht als „läuft" markieren; Konsolen-Modus bleibt wählbar und nutzbar — kein stilles Umfallen und kein Verlust des Aufgabenzustands.
  - **Ausstehende ACP-Interaktionsanfrage bei Session-Ende/Abbruch:** Anfrage verwerfen/schließen und als nicht beantwortet behandeln (klären, siehe Offene Fragen).
  - **Aufgabe ohne bestehende Session bei UI-Neuanbindung:** strukturiertes Transkript/Ereignisprotokoll der laufenden Session für die Neuanbindung bereitstellen (Pendant zu `TerminalReplayBuffer`/`RebuildBufferFromReplay`).
- **Scope-Ausschlüsse:**
  - ACP für GitHub Copilot (`copilot --acp`, nativ verfügbar) und Claude (Adapter `claude-code-acp`) — dasselbe Vertrags-Modell, eigene Issues.
  - Codex (kein natives ACP; eigenes `app-server`-Protokoll) und der KI-Simulator bleiben Konsolen-Modus.
  - Automatisches Umleiten ausstehender Rückfragen in Issue-Kommentare — baut auf diesem Issue auf (vgl. #524 für die PTY-seitige Zwischenlösung); nicht Teil dieses Issues.
  - Entfernen/Ablösen des PTY-Modus — Konsole bleibt dauerhaft verfügbar.
  - Änderungen am dateibasierten SCM-Austausch-Protokoll (accepted/actions/complete-JSON inkl. `pullRequestNumber` und Attachments) — bleibt unverändert.
  - Die programmatische Erkennung ausstehender Rückfragen im PTY-Modus (#524) — entfällt nur *im ACP-Modus*, bleibt im Konsolen-Modus bestehen.

## Betroffene Klassen und Komponenten

### Neu zu erstellende Artefakte (voraussichtlich, Namen sind Vorschläge)

- **`SupportsAcp`** (neues Flag in `src/Softwareschmiede.Plugin.Contracts/Domain/Enums/TerminalProviderCapabilities.cs`): deklariert die ACP-Fähigkeit eines CLI-Plugins neben `SupportsPty`/`RequiresPty` (aus der Anforderung: „z. B. `SupportsAcp`").
- **`AcpSessionSpec`** (Value Object in `Softwareschmiede.Plugin.Contracts`, Pendant zu `TerminalSessionStartSpec`): Startbeschreibung für den ACP-Modus — Executable (`devin`), Argumente (`acp` plus ggf. `CommandLineParameters`), Arbeitsverzeichnis, Umgebungsvariablen (aus der Anforderung genannt).
- **ACP-Session-Infrastruktur** (neu unter `src/Softwareschmiede/Infrastructure/`, z. B. `Infrastructure/Acp/`): Prozessstart mit stdio-Umleitung, JSON-RPC-Framing (Content-Length-Header oder NDJSON — je nach ACP-Spezifikation, zu klären), `initialize`-Handshake, `session/new`, `session/prompt`, `session/cancel`, Empfang und Dispatch von `session/update`-Notifications sowie Client-seitige Behandlung eingehender Requests (`session/request_permission`, Dateisystem-/Terminal-Methoden der ACP-Spec, falls implementiert).
- **ACP-Session-Abstraktion** (z. B. `IAcpSession`): Lebenszyklus, Prompt-Versand, Event-Stream, ausstehende Interaktionsanfragen, Exit-/Fehler-Ereignisse; Verhältnis zu `ITerminalSession` zu klären (eigene Abstraktion vs. gemeinsamer Supertyp — siehe Offene Fragen).
- **Strukturierter Renderer / Event-Modell** für `session/update`-Events (Nachrichten-Chunks, Tool-Calls mit Status, Pläne) in `src/Softwareschmiede.App` — neues Control/View bzw. alternativer Inhalt des CLI-Panels in `TaskDetailView` für den ACP-Modus; `TerminalControl`/`TerminalBuffer` bleiben dem Konsolen-Modus vorbehalten.
- **Strukturiertes Sitzungstranskript** (Mitschnitt-Nachfolger von `.raw`/`.clireplay` für den ACP-Modus): persistente Ablage der ACP-Protokoll-Ereignisse einer Session (Format z. B. JSONL — Annahme), inkl. Export-/Anzeige-Anbindung.
- **Plugin-Einstellungsfeld „Session-Modus"**: Auswahl über `PluginSettingFieldType.Enum` in den `GetSettingGroups()` des Devin-Plugins; Anzeige nur bei deklarierter ACP-Fähigkeit.

### Bestehende, voraussichtlich zu ändernde Artefakte

- `src/Softwareschmiede.Plugin.Contracts/Domain/Abstractions/CliAiPluginBase.cs` und `src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/IAiPlugin.cs` — Erweiterung des Vertrags um den nicht-terminalen Hosting-Modus (z. B. `GetAcpSessionSpecAsync` analog zu `GetTerminalStartSpecAsync`, plus Capability-Deklaration; konkrete Vertragsform zu klären).
- `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/PluginSettingField.cs` / `PluginSettingFieldType.cs` — Modus-Auswahl als Enum-Feld; ggf. neue Capability, damit die Modus-Auswahl nur bei ACP-fähigen Plugins erscheint.
- `plugins/Softwareschmiede.Plugin.Devin/DevinPlugin.cs` — ACP-Modus-Implementierung: `devin acp`-Startspec, neue Einstellungsgruppe „Session-Modus", `SupportsAcp`-Capability. (Hinweis: Die Anforderung spricht von „Devin-Plugin (externes Repo)"; im Repo existiert `plugins/Softwareschmiede.Plugin.Devin` — siehe Offene Fragen.)
- `src/Softwareschmiede/Infrastructure/Terminal/PseudoConsoleSession*` — bleibt unverändert für den Konsolen-Modus; die neue ACP-Infrastruktur entsteht daneben.
- `src/Softwareschmiede/Application/Services/AiExecutionService.cs` (`GetTerminalSession`, Start-/Statuspfad), `src/Softwareschmiede/Application/Services/ScmPromptSessionAdapter.cs` (`IScmPromptSessionAdapter` ist auf `ITerminalSession` typisiert) und `src/Softwareschmiede/Application/Services/ScmEventOrchestrator.cs` (`adapter.WritePromptAsync`, Zeilen ~433/~920) — modusabhängige Session-Erzeugung und Prompt-Übergabe via `session/prompt`.
- `src/Softwareschmiede/Infrastructure/Terminal/ITerminalSessionFactory.cs` / `TerminalSessionService.cs` / `TerminalSessionDiagnostics.cs` — Backend-Auswahl um den ACP-Modus erweitern bzw. parallele ACP-Start-Strecke einführen; Pre-Flight-Diagnose für `devin acp` (Version/Verfügbarkeit) analog zur PTY-Diagnose.
- `src/Softwareschmiede.App/ViewModels/TaskDetailViewModel.cs` (`TerminalSessionStarted`, `GetTerminalSession`, `AttachCliStatusSession`, `CliStatusText`, `ShowCliPanel`), `src/Softwareschmiede.App/Views/TaskDetailView.xaml(.cs)` — Status-/Interaktionspfad und modusabhängige Darstellung (strukturierter ACP-Renderer statt `TerminalControl`).
- `src/Softwareschmiede.App/Views/SettingsView.xaml(.cs)`, `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs`, `src/Softwareschmiede.App/ViewModels/PluginSettingEntry.cs`, `src/Softwareschmiede.App/Views/PluginSettingFieldTemplateSelector.cs` — Plugin-Einstellungsgruppen: Modus-Auswahl anzeigen/binden.
- `src/Softwareschmiede/Application/Services/PluginSettingsService.cs` (Schlüsselschema `<PluginPrefix>.<FieldKey>` über `ICredentialStore`) — Persistenz der Moduswahl; die in der Anforderung genannten `PluginKonfigurationen`/`AppEinstellungen` (EF-Core-Tabellen) ggf. betroffen, falls die Moduswahl nicht über den Credential Store läuft (zu klären).
- `src/Softwareschmiede/Infrastructure/Terminal/CliOutputRecorder.cs`, `CliReplayRecordingStore.cs`, `CliOutputChunkRecord.cs`, `src/Softwareschmiede.App/Services/CliRawExportService.cs`, `CliReplayExportService.cs` — Konsolen-Mitschnitte bleiben im PTY-Modus unverändert; für den ACP-Modus ist der strukturierte Transkript-Nachfolger anzubinden (Exportpfade in `TaskDetailViewModel`/`ConsoleTestViewModel` prüfen).
- `src/Softwareschmiede/Infrastructure/Terminal/CliRuntimeStatusExtensions.cs` / `WorkItemRunStatus.WaitingForInput` — Statusabbildung im ACP-Modus: `WaitingForInput` ergibt sich dort aus ausstehenden Protokoll-Anfragen statt aus der I/O-Ruhe-Heuristik (`PseudoConsoleSessionContext`).

### Tests

- Bestehende (Regression, unverändert grün): `PseudoConsoleSessionTests*`, `CliRuntimeStatusEvaluatorTests`, `CliReplayRecordingStoreTests`, `CliRawExport`-/`CliReplayExport`-Tests, `TaskDetailViewModelTests*`, `SettingsViewModelTests*`, SCM-Exchange-Tests (`ScmEventCliExchangeAccessTests`, `ScmResolutionBudgetTests` u. a.), E2E `E2E_ConPty*`, `E2E_CliRawExport`, `E2E_AutoStartCli` (Kategorie `OsInterface`).
- Neu: Unit-Tests für JSON-RPC-Framing/-Dispatch, `session/new`-/`session/prompt`-/`session/cancel`-Sequenzen und `session/update`-Event-Mapping; Tests für `request_permission`-Beantwortung und Statusabbildung (`WaitingForInput` aus Protokoll-Anfragen); Tests für die Modus-Persistenz und die Enum-Einstellung; Tests für ACP-Startfehler (sichtbarer Fehler, Konsolen-Fallback nutzbar); strukturierte-Transkript-Tests; E2E-Tests (FlaUI, konsolidiert) für den Modus-Wechsel in den Plugin-Einstellungen und den Aufgabenfluss im ACP-Modus — ggf. gegen einen simulierten ACP-Server, da reale `devin`-Prozesse umgebungsabhängig sind (Annahme).

## Implementierungsansatz

- **Vertragserweiterung (Plugin-Contracts):** `TerminalProviderCapabilities` um `SupportsAcp` erweitern; `IAiPlugin`/`CliAiPluginBase` um eine ACP-Startspezifikation (`AcpSessionSpec`, z. B. `GetAcpSessionSpecAsync` analog zu `GetTerminalStartSpecAsync`) und ggf. die aktuell gewählte Modus-Auflösung erweitern. Die konkrete Vertragsform (eigenes Spec-Objekt vs. Modus-Feld in `TerminalSessionStartSpec`) ist offen — die Anforderung nennt `AcpSessionSpec` beispielhaft.
- **ACP-Client-Infrastruktur:** Neue Session-Implementierung startet `devin acp` mit stdio-Umleitung, führt den ACP-Handshake (`initialize`, ggf. `authenticate`) durch, erzeugt Sessions per `session/new`, sendet Prompts per `session/prompt` und dispatcht eingehende `session/update`-Notifications sowie ausgehende Requests der CLI (`session/request_permission` u. a.) an die Anwendung. Framing und Methodenumfang nach ACP-Spezifikation; JSON-RPC-Implementierung selbst bauen oder auf eine vorhandene Bibliothek (z. B. StreamJsonRpc) aufsetzen — zu klären.
- **Modus-Auswahl und -Persistenz:** Neues Enum-Einstellungsfeld „Session-Modus" (`ACP`/`Konsole`) in `DevinPlugin.GetSettingGroups()`; Speicherung über den bestehenden `PluginSettingsService`/`ICredentialStore`-Schlüsselmechanismus; wirksam beim nächsten CLI-Start. Startpfad (`TerminalSessionService`/`AiExecutionService`) wählt anhand der persistierten Wahl und der Plugin-Capabilities das Backend; Fehlschlag des ACP-Starts erzeugt eine eindeutige Fehlermeldung ohne Zustandsverlust, Konsole bleibt als Fallback wählbar.
- **Strukturierte Darstellung:** Die Aufgabenansicht erhält für den ACP-Modus einen eigenen Renderer (Nachrichten, Tool-Calls mit Status, Pläne) — ersetzt dort den Terminal-Puffer, ohne den Konsolenpfad (`TerminalControl`/`TerminalBuffer`/`AnsiSequenceParser`) anzutasten. `TaskDetailViewModel` steuert modusabhängig `TerminalSessionStarted`-Bindung vs. ACP-Event-Bindung und bildet den Session-Status aus Protokoll-Ereignissen ab.
- **Interaktion als Protokoll-Objekt:** Eingehende ACP-Anfragen werden der Anwendung als Objekt mit Optionen übergeben und sind dort beantwortbar (UI-Darstellung zu klären); `WaitingForInput`/`ScmPromptReadyStatus` werden im ACP-Modus aus dem Vorliegen ausstehender Anfragen abgeleitet — die #524-Heuristik gilt weiterhin nur dem PTY-Modus.
- **SCM-Anbindung:** `ScmEventOrchestrator` sendet Ereignis-Prompts im ACP-Modus per `session/prompt` statt über `ScmPromptSessionAdapter.WritePromptAsync` auf `ITerminalSession`; der dateibasierte Antwortkanal (`ScmEventExchangeProtocol`: `accepted.json`, `actions/`, `results/`, `complete.json` inkl. `pullRequestNumber`, `attachmentsPath`-Einsammlung) bleibt unverändert. Abhängigkeit: `IScmPromptSessionAdapter` ist heute fest auf `ITerminalSession` typisiert — Verallgemeinerung oder paralleler ACP-Adapter nötig.
- **Mitschnitt:** Statt Rohbyte-Recorder (`CliOutputRecorder`/`.raw`/`.clireplay`) wird im ACP-Modus das strukturierte Protokoll-Transkript persistiert; PTY-Mitschnitte bleiben unverändert.
- **Einführungsreihenfolge (abgeleitet):** 1. Vertrag + Capability + Modus-Einstellung, 2. ACP-Client-Infrastruktur (Start/Handshake/Prompt/Event-Dispatch) mit Fehlersichtbarkeit, 3. Renderer + Interaktionsbeantwortung, 4. SCM-Promptpfad + Statusabbildung, 5. Transkript, 6. Tests/E2E.

## Konfiguration

- **Session-Modus pro Plugin:** Plugin-Einstellungsfeld vom Typ `PluginSettingFieldType.Enum` (Werte mindestens `ACP`, `Konsole`) in den Einstellungsgruppen des jeweiligen KI-Plugins; persistiert über `PluginSettingsService` im `ICredentialStore` unter `<PluginPrefix>.<FieldKey>` (z. B. `Softwareschmiede.Devin.SessionMode` — Name ist Vorschlag). Sichtbar nur für Plugins, die `SupportsAcp` deklarieren; Default: `Konsole` (Annahme). Wirkt beim nächsten CLI-Start — laufende Sessions werden nicht umgeschaltet (aus dem Akzeptanzkriterium abgeleitet).
- **Keine neue globale Anwendungseinstellung** gefordert; ob `PluginKonfigurationen`/`AppEinstellungen` (EF-Core) zusätzlich betroffen sind, hängt von der gewählten Persistenz ab (Credential Store vs. Datenbank — siehe Offene Fragen).

## Akzeptanzkriterien (aus der Anforderung übernommen)

- In den Plugin-Einstellungen der Devin-CLI kann der Session-Modus zwischen `ACP` und `Konsole` umgestellt werden; die Auswahl wird gespeichert und wirkt beim nächsten CLI-Start.
- Eine Aufgabe im ACP-Modus: startet `devin acp`, sendet den Prompt per Protokoll, zeigt Antworten und Tool-Calls strukturiert in der Aufgabenansicht an — Aufgabenstart, -fortsetzung und -abschluss funktionieren wie im Konsolen-Modus.
- Stellt die CLI eine Auswahl-Rückfrage, liegt sie der Anwendung als beantwortbares Protokoll-Objekt vor (kein Screen-Matching, keine Inaktivitäts-Heuristik nötig).
- SCM-Ereignisse werden im ACP-Modus gleichwertig verarbeitet (accepted → actions/results → complete inkl. `pullRequestNumber` und Attachments).
- Schlägt der ACP-Start fehl, ist der Fehler eindeutig sichtbar und der Konsolen-Modus bleibt nutzbar — kein stiller Zustandsverlust.
- Für alle anderen KI-Plugins und den Konsolen-Modus ändert sich nichts.

## Offene Fragen

1. **Lage des Devin-Plugins:** Die Anforderung nennt „Devin-Plugin (externes Repo)", im Repository existiert jedoch `plugins/Softwareschmiede.Plugin.Devin/DevinPlugin.cs`. Wo wird die ACP-Modus-Implementierung tatsächlich umgesetzt — im hiesigen Plugin-Projekt, in einem externen Plugin-Repo oder beidseitig (Vertragsänderung hier, Implementierung extern)?
2. **Session-Abstraktion:** Implementiert die ACP-Session `ITerminalSession` (dessen Mitglieder `Buffer`, `Resize`, `InputStream`, `WriteInputAsync` terminal-spezifisch sind), eine neue parallele Abstraktion (z. B. `IAcpSession`) oder ein gemeinsames Supertyp? Davon hängt ab, wie `AiExecutionService.GetTerminalSession`, `TaskDetailViewModel` und `IScmPromptSessionAdapter` (heute fest auf `ITerminalSession` typisiert) beide Modi tragen.
3. **JSON-RPC-Implementierung:** Eigenbau von Framing + Dispatch oder Nutzung einer vorhandenen Bibliothek (z. B. `StreamJsonRpc`)? Gibt es eine ACP-SDK/Referenzimplementierung für .NET, die vorgegeben werden soll?
4. **ACP-Protokollumfang:** Welche Methoden müssen im ersten Schritt unterstützt werden — nur `initialize`, `session/new`, `session/prompt`, `session/cancel` + `session/update` + `session/request_permission`, oder auch Client-seitige Capabilities der Spec (`fs/read_text_file`, `fs/write_text_file`, `terminal/*`)? Welche `devin acp`-Version(en) werden unterstützt (Versionshandshake/`initialize`-Capabilities)?
5. **Persistenzort der Moduswahl:** Über den bestehenden `PluginSettingsService`/`ICredentialStore`-Mechanismus (analog `ExecutablePath`, `CommandLineParameters`) oder über die EF-Core-Tabellen `PluginKonfigurationen`/`AppEinstellungen`, wie im Abschnitt „Betroffene Stellen" genannt? (Annahme: Credential Store, da dort alle Plugin-Einstellungsfelder liegen.)
6. **Interaktions-UX:** Wie werden ausstehende Berechtigungs-/Auswahlanfragen in der Aufgabenansicht dargestellt und beantwortet (Inline-Panel, Dialog)? Gibt es eine Auto-Antwort-/Policy-Ebene für unbeaufsichtigte Ausführungen, oder ist Beantwortung ausschließlich manuell — und was passiert bei Timeout/Aufgabenabbruch mit offener Anfrage?
7. **Transkript-Format und -Ort:** Dateiformat des strukturierten Sitzungstranskripts (z. B. JSONL der Roh-ACP-Nachrichten vs. normalisiertes Ereignismodell), Ablageort (bei `CliReplayRecordingStore` bzw. den bisherigen Mitschnitt-Pfaden?), Budgetbegrenzung und Export-UI (Pendant zu `CliRawExportService`/`CliReplayExportService`)?
8. **Session-Fortsetzung:** `DevinPlugin.SupportsSessionContinuation()` liefert heute `true` (Fortsetzung über Parameter/`--continue`-Argumente) — wie bildet sich das im ACP-Modus ab (`session/load` bzw. erneutes `session/new` mit Session-ID)? Ist Fortsetzung über ACP Bestandteil des Issues?
9. **Status-/Panel-Semantik:** Welche Darstellung erhält `CliStatusText`/`ShowCliPanel` und die Fußzeile im ACP-Modus (heute Hinweis „kein echtes Pseudo-Terminal" für `IsPseudoTerminal == false`)? Bleibt `DetailView.Cli` der Einstiegspunkt oder gibt es eine eigene ACP-Ansicht inkl. Konsolentestfenster (`ConsoleTestViewModel`)?
10. **Default bei fehlender Moduswahl:** Ist `Konsole` als Default bestätigt (Annahme), oder soll bei ACP-fähigen Plugins `ACP` der Standard sein?
11. **E2E-/Integrationstestbarkeit:** Steht ein deterministischer ACP-Simulator/Test-Server zur Verfügung (Pendant zum `KiSimulator`-Plugin bzw. `SimulatedPseudoConsoleProcessLauncher`/`ScmE2ETerminalSessionFactory`), oder werden ACP-Tests ausschließlich gegen Mock-Implementierungen der Client-Seite gefahren?
