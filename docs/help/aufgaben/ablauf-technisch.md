# Aufgaben & KI-Entwicklungsprozess — Technischer Ablauf

## Übersicht

Der Entwicklungsprozess wird durch `DevelopmentProcessService.StartProcessAsync` eingeleitet. Das CLI des KI-Tools wird als nativer Prozess gestartet und via Win32 `SetParent` in die WPF-Aufgabendetailansicht eingebettet. `AiExecutionService` verwaltet den Prozess-Lifecycle als Singleton.

Der fachliche Aufgabenstatus (`WorkItem.Status`) und der persistente Lebenszyklus der KI-Ausführung (`WorkItem.ExecutionStatus`) sind getrennt. Ein gestoppter oder natürlich beendeter CLI-Prozess setzt die KI-Ausführung auf `Completed`, lässt die Aufgabe aber im Gesamtstatus `Started` oder `Waiting`. Erst `DevelopmentProcessService.CompleteAsync` beendet die Aufgabe fachlich und bereinigt den lokalen Klon — als einziger produktiver Einstieg des Geschäftsvorgangs unter der `ScmTaskCoordinator`-Aufgabensperre (CLI-Stopp → Prompt-Abbruch → To-do-Prüfung → Klon-Löschung → Status `Completed` → Protokoll).

Die Seitenleisten-Anzeige aktiver Aufgaben wird durch `MainWindowViewModel.RefreshActiveWorkItemsAsync()` verwaltet, die `WorkItemService.GetActiveWorkItemsAsync()` aufruft und die `ActiveWorkItemsList` ObservableCollection befüllt. Das Dashboard zeigt dieselbe Liste über `DashboardViewModel.ActiveWorkItemsList` an.

## Ablauf

### Navigieren zu Aufgabendetail aus Projektdetail

Ausgelöst durch Doppelklick auf Aufgabe in der Aufgabenliste oder durch Klick auf „Neue Aufgabe".

Beteiligte Komponenten:
- `ProjectDetailView.xaml.cs` — Code-Behind mit `MouseDoubleClick` Event-Handler auf Aufgabenliste
- `ProjectDetailViewModel.OpenWorkItemCommand` — RelayCommand<Guid> mit `OpenWorkItem(id)` Methode
- `ProjectDetailViewModel.NavigateToTaskViewCallback` — Action<TaskDetailViewModel>, gesetzt durch `ProjectListViewModel`
- `ProjectListViewModel.ShowTaskDetailView` — Private Methode, setzt `DetailViewModel = vm`
- `MainWindow.xaml` — DataTemplate für `TaskDetailViewModel` rendert `TaskDetailView`

Ablauf:
1. Nutzer doppelklickt auf Aufgabe in `ProjectDetailView.WorkItemsList`
2. `WorkItemDoubleClick()` in Code-Behind wird ausgelöst
3. `ProjectDetailViewModel.OpenWorkItemCommand.Execute(workItemId)` wird aufgerufen
4. `OpenWorkItem(id)` wird ausgeführt:
   - Neues `TaskDetailViewModel` wird aus DI-Container erstellt
   - `TaskDetailViewModel.BackAction = () => NavigateBackToProjectCallback?.Invoke()` wird gesetzt
   - `TaskDetailViewModel.DetailTitleChangeAction` wird gesetzt, damit der Fenstertitel nach dem Laden auf den Aufgabentitel wechseln kann
   - `TaskDetailViewModel.RefreshWorkItemListCallback = ReloadAufgabenListAsync` wird gesetzt
   - `TaskDetailViewModel.WorkItemId = id` wird gesetzt (triggert Laden)
5. `NavigateToTaskViewCallback?.Invoke(vm)` wird aufgerufen → `ProjectListViewModel.ShowTaskDetailView(vm)`
6. `ProjectListViewModel.DetailViewModel = vm` wird gesetzt
7. MainWindow wechselt DataTemplate: `TaskDetailViewModel` → `TaskDetailView` wird gerendert
8. `TaskDetailViewModel` lädt die Aufgabe und meldet den Titel über `DetailTitleChangeAction`
9. `MainWindowViewModel.Title` bzw. der von `ProjectListViewModel` gemeldete Detailtitel wird auf `Softwareschmiede – {Aufgabentitel}` gesetzt
10. `ProjectDetailView` wird nicht mehr angezeigt

### Asynchrones Laden der Aufgabenprotokolle (Performance-Optimierung)

Beim Laden der Aufgabendetailansicht werden die Aufgabenbasisinformation schnell angezeigt, während Protokolleinträge asynchron im Hintergrund nachgeladen werden. Diese Optimierung verhindert, dass die UI blockiert wird, wenn eine Aufgabe viele Protokolleinträge hat.

**Änderung gegenüber dem bisherigen Ablauf:**

- **Alt:** `WorkItemService.GetDetailAsync()` lädt alle Beziehungen inkl. `WorkItem.LogEntries` mit `Include()` synchron. Bei vielen Protokolleinträgen blockiert der DB-Zugriff die UI.
- **New:** `WorkItemService.GetDetailAsync()` lädt **nicht** die Protokolleinträge. `TaskDetailViewModel` lädt diese asynchron nach.

**Beteiligte Komponenten:**
- `WorkItemService.GetDetailAsync` — Ohne `Include(a => a.LogEntries)` und `ThenInclude(p => p.TestResults)`
- `TaskDetailViewModel.LoadAsync` — Orchestriert Lade-Sequenz mit Fire-and-Forget
- `TaskDetailViewModel.LoadLogAsync` — Private async Methode für Hintergrund-Laden
- `LogService.GetByWorkItemAsync` — Lädt Protokolleinträge asynchron ab
- `TaskDetailViewModel.LogEntries` — ObservableCollection wird durch Fire-and-Forget gefüllt

**Ablauf:**

1. `TaskDetailViewModel.LoadAsync(ct)` wird aufgerufen (wie bisher durch AufgabeId-Setter)
2. `IsLoading = true` wird gesetzt (Lade-Indikator anzeigen)
3. `WorkItem = await _workItemService.GetDetailAsync(_workItemId, ct)` wird aufgerufen
   - Schnell: Gibt Aufgabenbasisinformation zurück **ohne** Protokolleinträge
   - `WorkItem.LogEntries` ist null oder leer
4. UI bindet auf `WorkItem.Title`, `WorkItem.Status`, etc. und zeigt Basisinformation sofort an
5. Fußzeile und Ribbon werden aktualisiert; die Ansicht wird responsive
6. **Fire-and-Forget für Protokoll:** `_ = LoadLogAsync(_logLoadCts.Token)` wird aufgerufen **ohne Await**
   - Diese Zeile gibt sofort zurück; der Hintergrund-Task läuft unabhängig
   - `IsLoading` wird nicht beeinflusst durch diesen Task
7. `LoadLogAsync(ct)` läuft parallel im Hintergrund:
   - `var logEntries = await _logService.GetByWorkItemAsync(_workItemId, ct)`
   - Protokolleinträge werden abrufen (kann mehrere Sekunden dauern bei großen Protokollen)
   - `LogEntries.Clear()` und dann alle Einträge hinzufügen
   - Fehlerbehandlung:
     - `OperationCanceledException`: Stillschweigend ignorieren (Aufgabe gewechselt oder View disposed)
     - Andere Fehler: Mit `_logger.LogError()` protokollieren, nicht an User gezeigt
8. Nach dem Laden der Basisinformation wird `IsLoading = false` gesetzt (nur dann!)
   - Der Anwender kann sofort mit der Aufgabe interagieren
9. Das Protokoll wird still im Hintergrund befüllt; die `ObservableCollection` benachrichtigt das UI-Binding
10. Im `finally`-Block von `LoadAsync`: `IsLoading = false` wird gesetzt (auch bei Fehler)

**Beobachtetes Verhalten:**

- Bei **kleinen Protokollen** (< 100 Einträge): Das Nachladen ist unmerklich schnell; der Anwender sieht kein Unterschied
- Bei **großen Protokollen** (> 10.000 Einträge): Die Aufgabenbasisinformation ist **sofort** sichtbar; das Protokoll wird einige Sekunden später angezeigt
- **UI bleibt responsive:** Während das Protokoll nachgeladen wird, kann der Anwender bereits andere Tabs (Info, CLI, Diff) öffnen, Buttons klicken, etc.

**Abbruch und Cleanup:**

- Wenn der Anwender zur nächsten Aufgabe navigiert (AufgabeId ändert sich):
  - Neuer `CancellationTokenSource` wird erstellt (`_logLoadCts`)
  - Alter Token wird abgebrochen → `LoadLogAsync` wirft `OperationCanceledException`, das stillschweigend ignoriert wird
  - Der alte Hintergrund-Task lädt die Protokolle der alten Aufgabe nicht mehr; die Einträge werden nicht in die neue Aufgabe geschrieben
- Wenn das ViewModel disposed wird (Fenster geschlossen):
  - `_logLoadCts` wird disposed → alle laufenden `await`-Aufrufe werden abgebrochen
  - Laufende Datenbankabfragen werden durch Timeout abgebrochen (Standard-Verhalten)

### Navigieren zurück zur Projektdetailansicht

Ausgelöst durch Klick auf „Zurück"-Button im Ribbon der `TaskDetailView`.

Beteiligte Komponenten:
- `TaskDetailViewModel.BackCommand` — RelayCommand mit `BackAction?.Invoke()`
- `ProjectDetailViewModel.NavigateBackToProjectCallback` — Action, gesetzt durch `ProjectListViewModel`
- `ProjectListViewModel.NavigateBackToProject` — Private Methode, setzt `DetailViewModel = _currentProjectDetailViewModel`

Ablauf:
1. Nutzer klickt „Zurück" Button im Ribbon von `TaskDetailView`
2. `TaskDetailViewModel.BackCommand.Execute()` wird aufgerufen
3. `BackAction?.Invoke()` wird aufgerufen → `NavigateBackToProjectCallback?.Invoke()`
4. `ProjectListViewModel.NavigateBackToProject()` wird aufgerufen
5. `DetailViewModel = _currentProjectDetailViewModel` wird gesetzt
6. MainWindow wechselt DataTemplate: `ProjectDetailViewModel` → `ProjectDetailView` wird gerendert
7. `TaskDetailView` wird nicht mehr angezeigt

### 0. Kombinierter Start-Ablauf: Repository klonen + CLI starten

Ausgelöst durch den „Starten"-Button im Ribbon der `TaskDetailView`. Der Command ist aktiv, wenn der Gesamtstatus nicht `Completed`/`Archived` ist, keine CLI läuft und `WorkItem.ExecutionStatus` `NotStarted` oder `Completed` ist.

Beteiligte Komponenten:
- `TaskDetailViewModel.StartCommand` — RelayCommand mit CanExecute-Bedingung auf Gesamtstatus, Ausführungsstatus und `!IsCliRunning`
- `TaskDetailViewModel.StartAsync` — Orchestriert Plugin-Dialog, Klonen und CLI-Start
- `PluginSelectionService.ResolveSourceCodeManagementPluginAsync` — Wählt das Git-Plugin
- `PluginSelectionDialogService.ShowPluginSelectionDialogAsync` — Zeigt KI-Plugin-Dialog (falls nicht als Projekt-Standard gespeichert)
- `PluginDefaultSettingsService.GetProjectDefaultPluginPrefixAsync` / `SaveProjectDefaultPluginPrefixAsync` — Projekt-Level Plugin-Speicherung
- `DevelopmentProcessService.StartProcessAsync` — Klont Repository und legt Branch an
- `AiExecutionService.StartCliAsync` — Startet den KI-CLI-Prozess
- `PluginSelectionResult` — DTO mit ausgewähltem Plugin-Prefix und SaveAsProjectDefault-Flag

Ablauf:
1. Anwender klickt „Starten" Button im Ribbon
2. `TaskDetailViewModel.StartAsync()` wird aufgerufen
3. Prüfung: Gesamtstatus ist nicht terminal und Ausführungsstatus erlaubt einen Start
4. `PluginSelectionService.ResolveSourceCodeManagementPluginAsync` ermittelt Git-Plugin
5. `PluginDefaultSettingsService.GetProjectDefaultPluginPrefixAsync(projectId, PluginType.KiAutomation)` prüft Projekt-Standard für KI-Plugin
6. Falls kein Projekt-Standard vorhanden:
   - `PluginSelectionDialogService.ShowPluginSelectionDialogAsync` zeigt Dialog mit verfügbaren KI-Plugins
   - Benutzer wählt Plugin und optional Checkbox „Für dieses Projekt verwenden"
   - Falls Checkbox aktiviert: `PluginDefaultSettingsService.SaveProjectDefaultPluginPrefixAsync` speichert als Projekt-Standard
7. Bei `WorkItem.ExecutionStatus == NotStarted` wird `DevelopmentProcessService.StartProcessAsync(workItemId, repositoryUrl, basisBranch, gitPlugin)` aufgerufen:
   - Arbeitsverzeichnis wird ermittelt
   - Repository wird geklont in `{workdir}/softwareschmiede/{workItemId}`
   - Branch wird erstellt oder checked out; ohne `IssueReference` wird ein Branch im Format `task/{workItem.Id:N}-{slug}` erzeugt, mit Issue-Nummer im Format `task/issue-{nummer}-{workItem.Id:N}-{slug}`
   - Status wird auf `Started` gesetzt (nicht zwischendurch auf andere Status)
8. Bei `WorkItem.ExecutionStatus == Completed` wird der vorhandene lokale Klon über `DevelopmentProcessService.RestartCliAsync` weiterverwendet; Repository-Klon und Branch-Erstellung werden nicht erneut ausgeführt.
9. `AiExecutionService.StartTerminalSessionAsync(workItemId, kiPlugin, ...)` startet die interaktive Terminal-Session:
   - KI-Plugin wird geladen
   - `IKiPlugin.GetTerminalStartSpecAsync` liefert die `TerminalSessionStartSpec` (Executable, Argumente, Arbeitsverzeichnis, Umgebung, Capabilities)
   - `AiExecutionService` erzeugt einen `CliOutputLogWriter` für die Aufgabe
   - `ITerminalSessionFactory.StartAsync` (`TerminalSessionService`) löst die Executable auf (`TerminalExecutableResolver`), führt die Preflight-Diagnose aus, wählt das Backend (ConPTY oder diagnostizierter Pipe-Fallback) und ruft `IPseudoConsoleProcessLauncher.Start(normalizedSpec, outputSink)` — der Launcher startet den Prozess direkt und erstellt die `PseudoConsoleSession`
   - Die Session meldet gelesene Terminal-Output-Chunks an den Writer; dieser speichert Ausgabezeilen als `LogEntryType.CliOutput`
   - Event `CliProcessStatusChanged` → `IsCliRunning = true`
   - `CliProcessManager.OnCliProcessStatusChanged` (ebenfalls auf das Event abonniert) startet den
     30s-Heartbeat-Timer, abonniert den `RuntimeStatusChanged`-Substatus der Session (`SubscribeRuntimeStatus`)
     **und** persistiert sofort `WorkItem.ActiveRunId` (neue Lauf-ID) sowie
     `WorkItem.LastHeartbeatUtc` und `WorkItem.ExecutionStatus = Active` über `WorkItemService.SetActiveRunAsync` — dadurch zeigt die
     Seitenleisten-Kachel (siehe „KI-Ausführungsstatus-Konvertierung") sofort `"▶ Läuft"`, ohne auf den
     ersten periodischen Heartbeat warten zu müssen. Der Persistenzaufruf trägt einen `runningGuard`
     (`IsRunning`), der innerhalb der `RunGates`-Sperre erneut geprüft wird — endet der Prozess
     vor dem Schreiben, wird nichts persistiert (siehe Abschnitt „Status-Synchronisation").
10. Fenster wird eingebettet (siehe Abschnitt „Fenster einbetten")
11. UI wählt die CLI-Ansicht mit laufendem Prozess; Anwender sieht die KI-Agenten-Ausgabe
12. Bei Fehler (Klonen oder CLI-Start fehlgeschlagen): Fehler wird angezeigt; beim Erststart bleibt der Status `New`, Rollback des Klonverzeichnisses erfolgt falls nötig

### 0.3. Automatische issue.md-Erstellung und .gitignore-Aktualisierung

Nach dem erfolgreichen Repository-Klon werden automatisch die Aufgabendaten in lokalen Dateien gespeichert:

Beteiligte Komponenten:
- `DevelopmentProcessService.CreateIssueFileAsync` — Erstellt die Datei `issue.md` mit Aufgabebeschreibung
- `DevelopmentProcessService.UpdateGitignoreAsync` — Aktualisiert `.gitignore` mit Eintrag für `issue.md`
- `DevelopmentProcessService.EnsureEffectiveWorkingDirectory` — Ermittelt das effektive Zielverzeichnis und stellt es sicher
- `WorkingDirectoryResolver.ResolveEffectiveWorkingDirectory` — Kombiniert Repository-Root mit relativem Arbeitsverzeichnispfad
- `ILogger<DevelopmentProcessService>` — Protokolliert erfolgreiche Operationen und Fehler

Ablauf:
1. Nach `gitPlugin.CloneRepositoryAsync()` wird `CreateIssueFileAsync(localClonePath, aufgabe, branchName, startConfiguration, ct)` aufgerufen
   - Pfad-Ermittlung via `EnsureEffectiveWorkingDirectory(localClonePath, startConfiguration)`:
     - Falls `startConfiguration?.WorkingDirectoryRelativePath` gesetzt: Effektiver Pfad = `Path.Combine(localClonePath, relativePath)`
     - Andernfalls (null, leer, oder `"."` ): Effektiver Pfad = Repository-Root
     - Verzeichnis wird mit `Directory.CreateDirectory` sichergestellt
   - Markdown-Datei `{effectivePath}/issue.md` wird erstellt
   - Inhalt: `# WorkItem: [Title]`; Metadaten (Aufgaben-ID, Branch-Name, Erstellungsdatum); `## Anforderung` mit Aufgabenbeschreibung
   - Falls `RequirementDescription` null oder leer: Fallback-Text `[Keine Anforderungsbeschreibung verfügbar]` wird verwendet
   - Bei Exception (z. B. IOException): Warnung wird geloggt via `_logger.LogWarning`, Prozess wird nicht unterbrochen
2. Danach wird `UpdateGitignoreAsync(localClonePath, startConfiguration, ct)` aufgerufen
   - Pfad-Ermittlung (analog zu Schritt 1) via `EnsureEffectiveWorkingDirectory`
   - `.gitignore`-Datei wird in `{effectivePath}/.gitignore` gelesen (oder neue Datei erstellt falls nicht vorhanden)
   - Prüfung: Ist `issue.md` bereits als Eintrag vorhanden? (Case-insensitive)
   - Falls nicht vorhanden: Zeile `issue.md` am Ende der Datei hinzufügen (Newline-safe)
   - Geschrieben via `File.WriteAllTextAsync` mit UTF8-Encoding ohne BOM
   - Bei Exception: Warnung wird geloggt, Prozess wird nicht unterbrochen

**Platzierungsvarianten:**

- **Ohne Arbeitsverzeichnis:** `issue.md` und `.gitignore`-Eintrag liegen im Repository-Root (bisheriges Verhalten).
- **Mit Arbeitsverzeichnis:** `issue.md` und `.gitignore`-Eintrag liegen im konfigurierten Arbeitsverzeichnis (z.B. `<Klon>/backend/`), damit Datei und ihr Ignore-Eintrag zusammen sind.

Die Dateien `issue.md` und `.gitignore`-Eintrag sind lokale Dateien und gehören nicht zum VCS. Sie unterstützen den Entwickler, indem sie die Aufgabeninformationen verfügbar machen, ohne sie im Repository zu committen.

### 0.4. CLI-Ausgaben automatisch im Aufgabenprotokoll speichern

Beteiligte Komponenten:
- `AiExecutionService.StartTerminalSessionAsync` — erzeugt den aufgabenbezogenen Output-Writer und hält ihn im Prozess-Handle
- `IPseudoConsoleProcessLauncher.Start(..., outputSink)` — reicht die optionale Senke an die `PseudoConsoleSession` weiter
- `PseudoConsoleSession.ReadLoopAsync` — meldet gelesene Output-Bytes vor der ANSI-Verarbeitung an die Senke
- `CliOutputLineAccumulator` — dekodiert UTF-8 über Chunk-Grenzen und bildet Protokollzeilen
- `CliOutputLogWriter` — queued Zeilen bounded und persistiert sie sequenziell
- `LogService.AddCliOutputAsync` — speichert `LogEntryType.CliOutput` und erkennt Rate-Limit-Marker

Ablauf:
1. Beim Terminal-Session-Start wird ein `CliOutputLogWriter` mit der aktuellen `workItemId` erstellt.
2. Die `PseudoConsoleSession` liest Output weiter unabhängig vom `TerminalControl`; jeder Chunk wird an `OnOutputChunk` gemeldet.
3. Der Writer dekodiert die Bytes als UTF-8 und trennt Zeilen auf LF, CRLF und einzelnem CR.
4. Abgeschlossene Zeilen landen in einer bounded Queue. Bei voller Queue wartet der Output-Reader, bis der Hintergrund-Worker wieder Kapazität schafft.
5. Der Hintergrund-Worker schreibt Zeilen in Stream-Reihenfolge über `LogService.AddCliOutputAsync`.
6. Enthält eine Zeile den Session-Limit-Marker `[[SOFTWARESCHMIEDE_RATE_LIMIT:<ISO8601>]]` mit gültigem Zeitstempel, ruft `PersistLineAsync` anschließend `AiPluginLimitService.ProcessRateLimitAsync` auf — siehe „5.6. Automatische Pause bei Session-Limit-Marker".
7. Beim Prozessende oder Cleanup wird die Senke idempotent abgeschlossen; `CompleteAsync` wartet begrenzt auf bereits angenommene Queue-Einträge.

Die Protokollierung ist UI-unabhängig. Neue `CliOutput`-Einträge müssen nicht live in der Info-Ansicht auftauchen; nach erneutem Laden der Aufgabe werden sie über den normalen Protokollabruf sichtbar.

### 0.4.1. CLI-Rohausgabe exportieren

Ausgelöst durch den Button **Rohausgabe exportieren** in der CLI-Ribbon-Gruppe der `TaskDetailView`.

Beteiligte Komponenten:
- `TaskDetailView.xaml` — stellt den Export-Button mit `AutomationName="CliRawExport"` bereit
- `TaskDetailViewModel.ExportCliRawCommand` — startet den Exportpfad
- `TaskDetailViewModel.ExportCliRawAsync` — orchestriert Dialog, Validierung und Export
- `IDialogService.ShowSaveFileDialogAsync` — liefert den Zielpfad oder `null` bei Abbruch
- `ICliRawExportService.ExportCliRawAsync` — liest `CliOutput`-Einträge und schreibt die `.raw`-Datei
- `LogService.GetByWorkItemAsync` — lädt den persistierten Protokoll-Snapshot

Ablauf:
1. Nutzer klickt in der CLI-Ribbon-Gruppe auf **Rohausgabe exportieren**.
2. `TaskDetailViewModel.ExportCliRawAsync(ct)` prüft zuerst `ExportCanCliRaw`.
3. Das ViewModel öffnet über `IDialogService.ShowSaveFileDialogAsync(...)` einen nativen Save-Dialog mit Filter `Raw files (*.raw)|*.raw` und einem Default-Dateinamen auf Basis der Aufgaben-ID.
4. Bricht der Nutzer den Dialog ab, endet der Ablauf ohne Fehler und ohne Dateioperation.
5. Gibt der Dialog einen Zielpfad zurück, prüft das ViewModel, ob der Pfad auf `.raw` endet.
6. Anschließend ruft das ViewModel `_cliRawExportService.ExportCliRawAsync(_workItemId, targetPath, ct)` auf.
7. `CliRawExportService` lädt die Protokolle der Aufgabe über `LogService.GetByWorkItemAsync(...)`.
8. Der Service filtert auf `LogEntryType.CliOutput`, übernimmt nur `Inhalt` und verbindet die Zeilen mit `Environment.NewLine`.
9. Die resultierende Textdatei wird mit UTF-8 ohne BOM geschrieben.
10. Schlägt der Schreibvorgang fehl, wird die Ausnahme im ViewModel geloggt und als Benutzerfehler angezeigt; der restliche UI-Zustand bleibt unverändert.

### 0.4.2. CLI-Aufzeichnung exportieren (.clireplay)

Ausgelöst durch den Button **Aufzeichnung exportieren** in der CLI-Ribbon-Gruppe der `TaskDetailView` — parallel zum `.raw`-Export.

Beteiligte Komponenten:
- `TaskDetailView.xaml` — Export-Button mit `AutomationName="CliReplayExport"`
- `TaskDetailViewModel.ExportCliReplayCommand` / `ExportCliReplayAsync` — orchestriert Vorab-Prüfung, Dialog, Validierung und Export
- `IDialogService.ShowSaveFileDialogAsync` — liefert den Zielpfad oder `null` bei Abbruch (Filter `CLI-Replay-Dateien (*.clireplay)|*.clireplay`)
- `ICliReplayExportService` / `CliReplayExportService` — `HasRecording` (Vorab-Prüfung) und `ExportCliReplayAsync` (schreibt via `CliReplayRecordingStore`)
- `AiExecutionService.GetCliRecording` — liefert den im Speicher gehaltenen `CliOutputRecording`-Mitschnitt der letzten Terminal-Session der Aufgabe (Registry: letzte 8 Aufgaben)
- `CliReplayRecordingStore` — `.clireplay`-Binärformat: Header (Magic `SWCLRPLY`, Version, Aufgabe/Plugin/Geometrie/`IsComplete`) + Chunk-Records `[OffsetTicks][Length][Bytes]`

Ablauf:
1. Nutzer klickt auf **Aufzeichnung exportieren**.
2. `ExportCliReplayAsync(ct)` prüft `ExportCanCliReplay` und ruft `HasRecording(workItemId)` auf — ohne Mitschnitt endet der Ablauf mit `ErrorMessage` „Für diese Aufgabe liegt noch keine Aufzeichnung vor — sie wird während einer CLI-Ausführung automatisch mitgeschnitten." (der Speicherdialog wird nicht geöffnet).
3. Save-Dialog mit Default-Dateiname `cli-replay-{workItemId:N}.clireplay`; Abbruch → kein Export, kein Fehler.
4. Endungsprüfung `.clireplay` → sonst `ErrorMessage` „Export-Zielpfad muss auf .clireplay enden."
5. `CliReplayExportService.ExportCliReplayAsync` holt die Aufzeichnung über `GetCliRecording` (`null` → `InvalidOperationException`) und schreibt Header + Records via `CliReplayRecordingStore.SaveAsync`.
6. Schreibfehler werden im ViewModel geloggt und als `ErrorMessage` angezeigt.

Der Mitschnitt selbst entsteht beim Session-Start im `AiExecutionService` über den `CliOutputRecorder` (als zweite Senke der `CompositeTerminalOutputSink`) — Details im [technischen Ablauf der Terminal-Integration](../terminal/ablauf-technisch.md).

### 0.5. Aufgabe anlegen und bearbeiten (Status: New)

Ausgelöst durch den „Speichern"-Button in der Info-Ansicht.

Beteiligte Komponenten:
- `TaskDetailViewModel.SaveCommand` — Prüft, ob Titel nicht leer und Status ∈ {New, Started}
- `WorkItemService.UpdateAsync` — Speichert `Title` und `RequirementDescription` in der Datenbank
- `IDialogService` — Zeigt Fehler-Toast bei Validierungsfehlern
- `TaskDetailView.xaml` — Info-Ansicht mit TextBox-Bindungen zu `EditTitle` und `EditRequirementDescription`

Ablauf:
1. Anwender gibt Titel und optional Anforderungsbeschreibung ein
2. Two-Way-Binding aktualisiert `EditTitle` und `EditRequirementDescription` in ViewModel
3. ViewModel berechnet `SaveCan` basierend auf nicht-leerem Titel
4. Anwender klickt „Speichern" → `SaveCommand.Execute()`
5. `WorkItemService.UpdateAsync()` wird aufgerufen
6. Bei Erfolg: `LoadAsync()` neu laden, Aufgabenliste per Callback aktualisieren und die aktuelle Aufgabendetailansicht geöffnet lassen; bei Fehler: `ErrorMessage` anzeigen

### 1. Laden und Wiederverbinden der KI-Ausführung

Beim Laden einer Aufgabe wertet die Detailansicht zuerst den persistenten `ExecutionStatus` aus. Eine beendete oder noch nicht gestartete KI-Ausführung wird nicht automatisch gestartet.

Beteiligte Komponenten:
- `TaskDetailViewModel.LoadAsync` — Lädt Aufgabe, prüft Status und Prozess-Zustand
- `AiExecutionService.IsRunning(workItemId)` — Prüft, ob Prozess läuft
- `WorkItemRecoveryService` — betrachtet nur Aufgaben mit `ExecutionStatus.Active` als Recovery-Kandidaten

Ablauf:
1. Benutzer navigiert zu Aufgabendetailansicht
2. `LoadAsync` wird aufgerufen (registriert in AufgabeId-Property-Setter)
3. Aufgabe wird mit `WorkItemService.GetDetailAsync` geladen
4. Prüfung: `WorkItem.ExecutionStatus == Active`
5. Falls eine Session läuft: Session wird aus `AiExecutionService.GetTerminalSession(workItemId)` geholt und eingebettet
6. Falls keine Session läuft: keine implizite neue CLI wird gestartet; Recovery betrachtet nur aktive, wiederherstellbare Laufdaten
7. Bei `NotStarted` oder `Completed`: `ShowCliPanel` bleibt aus, `StartCommand` kann abhängig vom Gesamtstatus aktiv sein

### 2. Plugin-Wechsel bei laufender CLI (Status: Started/Waiting mit aktiver CLI)

Ausgelöst durch den „Plugin ändern"-Button im Ribbon (nur aktiv wenn `IsCliRunning` && Status ∈ {Started, Waiting}).

Beteiligte Komponenten:
- `TaskDetailViewModel.SwitchPluginCommand` — RelayCommand mit CanExecute-Bedingung: IsCliRunning && Status ∈ {Started, Waiting}
- `TaskDetailViewModel.SwitchPluginAsync` — Orchestriert Dialog, Stop, Restart
- `PluginSelectionDialogService.ShowPluginSelectionDialogAsync` — Zeigt Dialog mit aktuellem Plugin vorselektiert
- `AiExecutionService.StopCliAsync` — Beendet aktuellen Prozess
- `AiExecutionService.StartCliAsync` — Startet neuen Prozess mit gewähltem Plugin
- `PluginDefaultSettingsService.SaveProjectDefaultPluginPrefixAsync` — Speichert neues Plugin als Projekt-Standard falls gewünscht

Ablauf:
1. Anwender klickt „Plugin ändern" Button im Ribbon
2. `SwitchPluginAsync()` wird aufgerufen
3. `PluginSelectionDialogService.ShowPluginSelectionDialogAsync` zeigt Dialog mit verfügbaren Plugins
4. Benutzer wählt neues Plugin und optional Checkbox „Für dieses Projekt verwenden"
5. `AiExecutionService.StopCliAsync()` wird aufgerufen (mit Timeout ~5s)
6. Falls StopCliAsync fehlschlägt: Fehler wird angezeigt, Dialog bleibt offen, kein Neustart durchgeführt
7. Falls erfolgreich: `AiExecutionService.StartCliAsync` mit neuem Plugin-Prefix aufgerufen
8. Neuer Prozess wird eingebettet
9. Falls Checkbox aktiviert: `PluginDefaultSettingsService.SaveProjectDefaultPluginPrefixAsync` speichert neues Standard-Plugin

### 4. Fenster einbetten (`ProcessWindowHost`)

Beteiligte Komponenten:
- `TaskDetailView.xaml.cs` — abonniert `TaskDetailViewModel.TerminalSessionStarted`
- `ProcessWindowEmbedder` (optional) — Hilfsdienst für Handle-Suche
- `ProcessWindowHost.EmbeddedHandle` — DependencyProperty; Setter ruft `EmbedWindow()` auf
- `NativeMethods.SetParent(handle, _hostHandle)` — bindet das CLI-Fenster an den WPF-Container
- `NativeMethods.SetWindowLong` — entfernt `WS_CAPTION` und `WS_THICKFRAME` aus dem eingebetteten Fenster

### 5. Info-, CLI- und Diff-Ansicht wechseln

Ausgelöst durch die Ansichtsleiste in der `TaskDetailView`.

Beteiligte Komponenten:
- `TaskDetailViewModel.InfoViewCommand` — Wechselt zur Stammdaten-/Info-Ansicht
- `TaskDetailViewModel.CliViewCommand` — Wechselt zur CLI-Ansicht, wenn `ShowCliPanel` gilt
- `TaskDetailViewModel.DiffViewCommand` — Wechselt zur Diff-Ansicht, wenn `ShowDiffPanel` gilt
- `TaskDetailViewModel.IsInfoViewSelected`, `IsCliViewSelected`, `IsDiffViewSelected` — abgeleitete Auswahl-Properties für das aktive Detailpanel
- `TaskDetailViewModel.IsInfoViewVisible` — Kompatibilitätsproperty, leitet auf die Info-Auswahl weiter
- `TaskDetailView.xaml` — Gemeinsame Ansichtsleiste und Panel-Sichtbarkeit über die Auswahl-Properties

Ablauf:
1. Beim Laden der Aufgabe wählt `TaskDetailViewModel` eine Standardansicht:
   - Status `New`: Info
   - Status `Started` oder `Waiting`: CLI
   - Status `Completed`: Diff, sofern verfügbar, sonst Info
2. Anwender klickt `Info`, `CLI` oder `Diff` in der Ansichtsleiste
3. Das jeweilige Command setzt die interne Detailansicht
4. `TaskDetailViewModel` benachrichtigt `IsInfoViewSelected`, `IsCliViewSelected`, `IsDiffViewSelected`, `ShowInfoPanel`, `ShowCliPanel` und `ShowDiffPanel`
5. Die XAML blendet das passende Panel ein; der Wechsel ist ein reiner UI-Zustand und startet oder stoppt keine CLI

Die Info-Ansicht ist nicht an den Aufgabenstatus gebunden. Sie bleibt auch bei gestarteten, wartenden und beendeten Aufgaben auswählbar.

### 5.1. Zeitgesteuerter Prompt-Versand planen

Ausgelöst durch Eingabe einer Zielzeit (Stunde und Minute) sowie Klick auf den Button „Zeitgesteuert senden" im Ribbon der `TaskDetailView`.

Beteiligte Komponenten:
- `TaskDetailViewModel.ScheduledPromptTargetHours`, `ScheduledPromptTargetMinutes` — bindbare int?-Properties für die Zeitfelder
- `TaskDetailViewModel.CanSchedulePrompt` — Bedingung: CLI läuft, Vorlage gewählt, gültige Zeit eingegeben
- `TaskDetailViewModel.SchedulePromptCommand` — AsyncRelayCommand zum Planen des Prompts
- `TaskDetailViewModel.SchedulePromptAsync` — Private Methode mit Validierung und Planungslogik
- `PromptScheduleDispatchService.SchedulePromptAsync` — Plant Prompt mit Timer oder sendet sofort
- `PromptTemplatePlaceholderService.Resolve` — Löst Platzhalter im Prompttext auf
- `PseudoConsoleSession.WritePromptAsync` — Schreibt Prompt auf InputStream

Ablauf:
1. Anwender trägt Stunde und/oder Minute in die Zeitfelder ein (z.B. 16 und 30)
2. Anwender wählt eine Promptvorlage aus der ComboBox (z.B. „Fehleranalyse")
3. Vorlage-ComboBox sendet **nicht** sofort, da Zeitfelder befüllt sind
4. Anwender klickt Button „Zeitgesteuert senden"
5. `SchedulePromptCommand.Execute()` wird aufgerufen → `SchedulePromptAsync()` wird ausgeführt
6. Validierung der Zeitfelder:
   - Stunde (wenn gesetzt): muss 0–23 sein
   - Minute (wenn gesetzt): muss 0–59 sein
   - Mindestens eines der Felder muss gesetzt sein
   - Falls ungültig: `ErrorMessage` wird gesetzt, Abbruch
7. `TargetTime` wird berechnet: heutiges Datum + eingegebene Uhrzeit (lokal via `DateTime.Now`)
8. Prompt wird aufgelöst via `PromptTemplatePlaceholderService.Resolve(_workItem)` (benötigt die geladene Aufgabe)
9. `_promptScheduleDispatchService.SchedulePromptAsync(workItemId, promptText, targetTime)` wird aufgerufen:
   - Aktive Pause (`PausedUntilUtc` > jetzt und > `targetTime`): die Zielzeit wird zunächst auf das Pausenende verschoben
   - Liegt `targetTime` in der Vergangenheit/Gegenwart: `SendPromptAsync()` wird sofort aufgerufen, Prompt versendet, keine Warteschlange und **kein** persistierter Datensatz im Erfolgsfall; schlägt auch der Sofortversand fehl, geht der Plan in „wartet auf Session" über und wird persistiert (Lost-Update-geschützt via `UpsertIfMatchingAsync`)
   - Sonst: `ScheduledPromptStore.UpsertAsync` schreibt zuerst den Datensatz (ersetzt einen vorhandenen Plan derselben Aufgabe), danach wird `ScheduledPromptInfo` im internen Dictionary abgelegt (alter Timer wird abgebrochen) und ein `ITimer` via `TimeProvider.CreateTimer` mit der Restlaufzeit gestartet
10. `ScheduledPromptChanged` feuert synchron; das ViewModel befüllt `ScheduledPromptStatus`/`ScheduledPromptTimeDisplay` über `UpdateQueueDisplay()` aus `GetScheduledPromptStatus` („Prompt in Wartestellung" + Zielzeit `HH:mm` lokal, bzw. „Prompt wartet auf CLI-Start")
11. Zeitfelder werden geleert (`null`), `SelectedPromptVorlage` wird zurückgesetzt
12. UI rendert Status-Anzeige mit „Prompt in Wartestellung" und Zielzeit sowie den Button „Wartestellung aufheben"

### 5.2. Automatischer Prompt-Versand bei Erreichen der Zielzeit

Ausgelöst durch Timer-Fälligkeit im `PromptScheduleDispatchService` für einen geplanten Prompt.

Beteiligte Komponenten:
- `PromptScheduleDispatchService._scheduledPrompts` — Dictionary<Guid, ScheduledPromptEntry> mit aktiven Prompts pro Aufgabe (Eintrag optional im Zustand `WaitingForSession` ohne Timer)
- `ITimer` — Timer pro Eintrag, erstellt via `TimeProvider.CreateTimer`
- `PromptScheduleDispatchService.HandleTimerElapsedAsync` — Callback wird bei Fälligkeit aufgerufen (Thread-Pool-Thread)
- `PromptScheduleDispatchService.SendPromptAsync` — Schreibt Prompt an Session oder überführt den Plan in „wartet auf Session"
- `ScheduledPromptStore` — Scoped Service für die Datensatz-Löschung nach erfolgreichem Versand bzw. die Zielzeit-Aktualisierung bei Pause
- `LogService` — schreibt den `SystemMessage`-Eintrag bei Hintergrundversand (per `IServiceScopeFactory` aufgelöst)
- `PromptScheduleDispatchService.PromptSent` — Event, ausgelöst nach erfolgreichem Versand
- `PromptScheduleDispatchService.ScheduledPromptChanged` — Event bei jedem Wartestellungs-Zustandswechsel (Planen, Storno, Versand, „wartet auf Session")
- `AiExecutionService.GetTerminalSession` — Holt aktive Session für die Aufgabe
- `PseudoConsoleSession.WritePromptAsync` — Schreibt Prompt mit Encoding und Flushing
- `TaskDetailViewModel` — abonniert `PromptSent`- und `ScheduledPromptChanged`-Events

Ablauf:
1. Timer des geplanten Prompts feuert (auf Thread-Pool-Thread)
2. `HandleTimerElapsedAsync(workItemId)` wird aufgerufen
3. Lock wird akquiriert; Eintrag wird aus Dictionary entfernt; Info gespeichert
4. Aktive Pause: Bei `PausedUntilUtc` > jetzt wird der Eintrag mit `TargetTime = Pausenende` zurückgelegt, der Timer neu armiert und der persistierte Zielzeitpunkt via `ScheduledPromptStore.UpdateTargetTimeAsync` aktualisiert — kein Versand vor dem Pausenende
5. `SendPromptAsync(workItemId, promptText, redelivery: false, entry.Info)` wird aufgerufen (außerhalb des Locks)
6. `_aiService.GetTerminalSession(workItemId)` holt die aktive Session:
   - Session vorhanden: `PseudoConsoleSession.WritePromptAsync(promptText, ct)` wird aufgerufen
     - Prompt wird zu UTF-8-Bytes + Newline konvertiert
     - Bytes werden auf `InputStream` geschrieben, Stream wird geflusht
     - `MarkInputActivity()` wird aufgerufen (Status-Erkennung)
     - Nach erfolgreicher Schreiboperation: der persistierte Datensatz wird via `DeleteAfterDispatchAsync` gelöscht (Lost-Update-Schutz: ein zwischenzeitlich persistierter neuerer Plan bleibt erhalten), `PromptSent?.Invoke(workItemId)` und `ScheduledPromptChanged?.Invoke(workItemId)` werden ausgelöst
   - Session `null` (CLI zwischenzeitlich beendet oder gewechselt): Log-Warnung, Rückgabe `false` — `MarkWaitingForSession` legt den Eintrag im Zustand „wartet auf Session" zurück (Datensatz bleibt persistiert, kein Verwerfen)
   - `ObjectDisposedException` oder sonstiger `WritePromptAsync`-Fehler: gleiche Behandlung — Plan + Datensatz bleiben erhalten, „wartet auf Session"
7. Protokolleintrag: `WriteDispatchLogAsync` schreibt nach erfolgreichem Versand einen `LogEntryType.SystemMessage`-Eintrag („Zeitgesteuerter Prompt versendet."), **wenn** `PromptSent` keinen Abonnenten hat (keine geöffnete Detailansicht = Hintergrundversand); Fehler beim Protokollieren werden nur geloggt und beeinflussen den Versand nicht
8. `TaskDetailViewModel` (falls abonniert und workItemId trifft zu) empfängt `PromptSent`-Event über `_dispatcherInvoke`:
   - `ScheduledPromptStatus = null` wird gesetzt
   - `ScheduledPromptTimeDisplay = null` wird gesetzt
   - Ansicht wechselt zur CLI via `SelectView(DetailView.Cli)`

### 5.3. Zeitgesteuerte Prompts stornieren

Ausgelöst durch den Button „Wartestellung aufheben" in der `TaskDetailView`, durch den Aufgabenabschluss, durch das Löschen der Aufgabe oder wenn der Anwender einen neuen Prompt plant (Ersetzung). Das Verlassen der Detailansicht (`Dispose`), ein Aufgabenwechsel und ein CLI-Stopp stornieren **nicht** mehr — der persistierte Plan bleibt bestehen.

Beteiligte Komponenten:
- `PromptScheduleDispatchService.CancelScheduledPromptAsync` — Storniert einen geplanten Prompt (In-Memory-Eintrag + persistierter Datensatz)
- `TaskDetailViewModel.CancelScheduledPromptCommand` — `AsyncRelayCommand` hinter dem Button „Wartestellung aufheben" (`AutomationProperties.Name="ReleaseWaiting"` im Status-`StackPanel`; erbt dessen `Visibility`-Binding und ist nur sichtbar, solange `ScheduledPromptStatus` gesetzt ist)
- `DevelopmentProcessService.CompleteCoordinatedAsync` — ruft `await CancelScheduledPromptAsync` als Schritt des einheitlichen Abschluss-Passes auf (gilt für UI- und Monitoring-Abschluss gleichermaßen)
- `TaskDetailViewModel.OnScheduledPromptChanged` — synchronisiert die Statusanzeige nach externen Stornos (Abschluss) und nach dem manuellen Storno über `UpdateQueueDisplay`

Ablauf beim Stornieren:
1. `await _promptScheduleDispatchService.CancelScheduledPromptAsync(workItemId)` wird aufgerufen
2. Lock wird akquiriert; Eintrag wird aus Dictionary entfernt; Timer wird disposed
3. `ScheduledPromptStore.DeleteAsync` entfernt den persistierten Datensatz (über `WithStoreAsync` im eigenen Scope)
4. `ScheduledPromptChanged` feuert → `UpdateQueueDisplay` leert `ScheduledPromptStatus`/`ScheduledPromptTimeDisplay`; Statusanzeige und „Wartestellung aufheben"-Button verschwinden über den `NullOrEmptyToVisibilityConverter`
5. Beim physischen Löschen der Aufgabe entfernt `DeleteBehavior.Cascade` den Datensatz; ein verwaister In-Memory-Eintrag ist harmlos und verschwindet spätestens beim nächsten App-Start

### 5.4. Wiederherstellung beim App-Start und Nachzustellung bei CLI-Start

Ausgelöst durch `App.OnStartup` nach `db.Database.MigrateAsync()` sowie durch `AiExecutionService.CliProcessStatusChanged` mit Status `Started`.

Beteiligte Komponenten:
- `PromptScheduleDispatchService.RestoreScheduledPromptsAsync` — lädt alle persistierten Pläne via `ScheduledPromptStore.GetAllAsync` (in `App.OnStartup` aufgerufen; der Aufruf steht bewusst nach `MigrateAsync`, damit die Tabelle bei einem Update bereits existiert)
- `ScheduledPromptStore` — Scoped Service für `GetAllAsync`, `UpdateTargetTimeAsync`, `DeleteAsync` (aufgelöst per `IServiceScopeFactory`)
- `PromptScheduleDispatchService.OnCliProcessStatusChanged` / `DeliverAfterSessionStartAsync` — Abonnent von `CliProcessStatusChanged`; liefert wartende bzw. fällige Pläne beim Session-Start zu
- `LogService` — schreibt bei Nachzustellung immer einen `SystemMessage`-Eintrag („Zeitgesteuerter Prompt nach CLI-Start zugestellt.")
- `WorkItemService` — Existenz- und `PausedUntilUtc`-Prüfung beim Re-Arm

Ablauf beim App-Start (`RestoreScheduledPromptsAsync`):
1. Alle Datensätze werden via `GetAllAsync` geladen; pro Datensatz wird ein Fehler isoliert geloggt, ohne die übrigen Pläne zu blockieren.
2. Aufgabe existiert nicht mehr → Datensatz wird defensiv gelöscht (durch FK-Cascade praktisch nicht vorkommend).
3. Aktive Pause jenseits der Zielzeit → Zielzeit wird auf das Pausenende vorgeladen und der Datensatz via `UpdateTargetTimeAsync` aktualisiert.
4. Zielzeit in Zukunft → `ScheduledPromptEntry` anlegen + Timer auf die Restdauer armieren.
5. Zielzeit verstrichen → `ScheduledPromptEntry` im Zustand `WaitingForSession` anlegen (kein Timer): Nach einem Neustart existiert noch keine CLI-Session (Kindprozesse sterben mit der App), ein Sofortversand wäre wirkungslos — der Plan wird beim nächsten CLI-Start zugestellt statt verworfen.

Ablauf bei CLI-Start (`CliProcessStatusChanged` → `Started`):
1. `DeliverAfterSessionStartAsync(workItemId)` prüft den In-Memory-Eintrag: liegt ein Eintrag mit `WaitingForSession` oder verstrichener `TargetTime` vor, wird er entnommen und `SendPromptAsync(..., redelivery: true)` aufgerufen.
2. Bei Erfolg: Datensatz löschen, `PromptSent` + `ScheduledPromptChanged` feuern und **immer** einen `SystemMessage`-Protokolleintrag schreiben — auch bei geöffneter Detailansicht, da die Zustellung nicht vom Anwender ausgelöst wurde.
3. Liegt ein Eintrag mit zukünftiger `TargetTime` vor → nichts zu tun (Timer bereits armiert).
4. Schlägt die Zustellung erneut fehl → `MarkWaitingForSession` legt den Eintrag zurück; ein persistenter Sendefehler kann sich so bei jedem CLI-Start wiederholen (Log + „Prompt wartet auf CLI-Start" bleiben sichtbar; auflösbar über „Wartestellung aufheben").

### 5.5. Manuelle Pause setzen und aufheben

Ausgelöst durch den Button **Pause einstellen** (`AutomationName="PauseEinstellen"`) in der Ribbon-Gruppe „Aufgabe" der `TaskDetailView`.

Beteiligte Komponenten:
- `TaskDetailViewModel.SetPauseCommand` — `AsyncRelayCommand` mit CanExecute `CanPause` (`Status` ∈ {`New`, `Started`, `Waiting`} ∧ `!IsLoading`); der Button ist über `Visibility`-Binding ausgeblendet, wenn `CanPause` nicht gilt
- `TaskDetailViewModel.SetPauseAsync` — erzeugt das Dialog-ViewModel, ruft den Dialog und übergibt das Ergebnis an den Service
- `PauseWorkItemDialogViewModel` — Dialog-Zustand: `PausedDate`/`PausedHour`/`PausedMinute` (Vorbelegung: `GetLocalNow().AddMinutes(1)`, da die laufende Minute durch den Sekundenabschnitt bereits in der Vergangenheit läge), `CurrentPauseDisplay`, `IsCurrentlyPaused`, `ValidationError`/`CanConfirm`; `Initialize(currentPauseUtc)` übernimmt eine bestehende Pause als Vorbelegung
- `PauseWorkItemResult` — Record mit `PausedUntilUtc` und `Lift`
- `IDialogService.ShowWorkItemPauseDialogAsync` / `WpfDialogService` — zeigt `WorkItemPauseDialog` modal über `ShowDialogAsync`
- `WorkItemService.SetPauseAsync` — persistiert `WorkItem.PausedUntilUtc` (oder `null` zum Aufheben) mit Validierung und `LogEntryType.SystemMessage`-Eintrag; fordert anschließend über `ScmStartCheckTrigger` die SCM-Startprüfung an (frei werdender Ausführungsplatz)
- `WorkItemRunDataChangedNotifier` — löst die sofortige Aktualisierung der Seitenleisten-Kachel aus

Ablauf:
1. `SetPauseAsync` löst `PauseWorkItemDialogViewModel` aus DI auf und initialisiert es mit dem aktuellen `PausedUntilUtc`.
2. `ShowWorkItemPauseDialogAsync` öffnet den modalen Dialog. Er validiert fortlaufend: Datum gewählt, Stunde 0–23, Minute 0–59, Ergebnis (in lokale Zeit interpretiert, nach UTC normalisiert) muss in der Zukunft liegen — sonst ist `CanConfirm == false` und `ValidationError` wird angezeigt.
3. Ergebnis-Varianten: **Übernehmen** → `PauseWorkItemResult(pausedUntilUtc, Lift: false)`; **Pause aufheben** (nur aktiv bei `IsCurrentlyPaused`) → `PauseWorkItemResult(null, Lift: true)`; **Abbrechen** → `null`, keine Änderung.
4. Bei `Lift` ruft das ViewModel `SetPauseAsync(workItemId, null)`, sonst `SetPauseAsync(workItemId, result.PausedUntilUtc)`.
5. `WorkItemService.SetPauseAsync` lehnt Status außerhalb `New`/`Started`/`Waiting` und nicht-zukünftige Zeitpunkte mit `InvalidOperationException` ab; andernfalls wird `PausedUntilUtc` gespeichert und ein `SystemMessage`-Eintrag („Aufgabe pausiert bis …" / „Pause aufgehoben") geschrieben.
6. `LoadAsync` lädt die Aufgabe neu; `NotifyRunDataChanged` stößt den sofortigen Refresh der Seitenleiste an.

### 5.6. Automatische Pause bei Session-Limit-Marker

Ausgelöst durch den Marker `[[SOFTWARESCHMIEDE_RATE_LIMIT:<ISO8601>]]` in einer CLI-Ausgabezeile.

Beteiligte Komponenten:
- `PseudoConsoleSession` / `CliOutputLogWriter.PersistLineAsync` — zeilenbasierter Persistenzpfad; erzeugt pro Zeile einen `IServiceScope`
- `LogService.AddCliOutputAsync` — speichert den `CliOutput`-Eintrag und bei Marker-Fund den `LogEntryType.RateLimit`-Eintrag an der auslösenden Aufgabe
- `LogService.TryParseRateLimitMarker` — statische, seitenfreie Parsing-Funktion; liefert `resetUtc` auch `null` (Marker ohne gültigen Zeitstempel)
- `AiPluginLimitService.ProcessRateLimitAsync` — orchestriert Limit-Persistenz und Peer-Pause (scoped; wird via `GetService` aufgelöst, damit Scopes ohne Registrierung fehlertolerant bleiben)
- `AppSettingService.SetSettingAsync` — persistiert den Limit-Zeitpunkt unter `plugins.sessionlimit.<AiPluginPrefix>` (ISO-8601-Roundtrip, UTC)
- `WorkItemRunDataChangedNotifier` — Benachrichtigung pro pausierter Aufgabe

Ablauf:
1. Nach `AddCliOutputAsync` prüft `PersistLineAsync` die Zeile erneut mit `TryParseRateLimitMarker`. Nur bei `resetUtc.HasValue` wird `AiPluginLimitService.ProcessRateLimitAsync(workItemId, resetUtc)` aufgerufen — ein Marker ohne Zeitstempel erzeugt also nur den `RateLimit`-Protokolleintrag.
2. `ProcessRateLimitAsync` lädt die auslösende Aufgabe; bei fehlendem `AiPluginPrefix` wird ohne Aktion abgebrochen.
3. Der Zeitpunkt wird als `AppSetting` unter `plugins.sessionlimit.<Prefix>` gespeichert. Liegt er in der Vergangenheit, endet der Ablauf hier (kein Pausieren).
4. Es werden alle Aufgaben mit `Status.IsActiveOrWaiting()`, `ExecutionStatus == Active` und mit gesetztem `AiPluginPrefix` geladen und clientseitig per `StringComparison.OrdinalIgnoreCase` auf dasselbe Prefix gefiltert.
5. Pro betroffener Aufgabe gilt **Max-Semantik**: `PausedUntilUtc` wird auf `max(bisheriger Wert, resetUtc)` gesetzt — eine länger laufende manuelle Pause wird nicht verkürzt. Pro Aufgabe entsteht ein `SystemMessage`-Eintrag („Aufgabe pausiert bis … (Session-Limit des KI-Plugins '…')").
6. Nach `SaveChangesAsync` wird pro Aufgabe `NotifyRunDataChanged` aufgerufen → die Kacheln zeigen sofort „⏸ Pausiert (noch …)".
7. Es werden **keine** Methoden von `AiExecutionService`/`CliProcessManager` aufgerufen — laufende CLI-Prozesse bleiben unangetastet.

### 5.7. Blockade-Pfade bei aktiver Pause

Eine aktive Pause (`PausedUntilUtc > UtcNow`, Referenzkriterium `AiExecutionStatusClassification.IsCurrentlyPaused`) blockiert neu ausgelöste Aktionen an mehreren Stellen; laufende Prozesse werden nie angefasst:

- **Manueller Start / Neustart:** `DevelopmentProcessService.StartProcessAsync`, `StartProcessAndCliAsync` und `RestartCliAsync` rufen nach dem Laden der Aufgabe `ThrowIfPaused` auf → `InvalidOperationException` („Die Aufgabe ist bis … pausiert."). Der Guard in `StartProcessAndCliAsync` steht bewusst vor dem `try`-Block, damit die Pause nicht den Rollback-Pfad (Klon löschen, Status-Reset) auslöst. `RestartCliAsync` deckt auch den Plugin-Wechsel-Pfad (`SwitchPluginAsync`) ab. In der UI verhindern `StartCommand`, `CanStartCli`, `SendCanPromptTemplate` und `CanPromptPlan` die Aktionen bereits über `!IsPaused`.
- **Recovery:** `WorkItemRecoveryService.ScanForRecoveryCandidatesAsync` filtert Aufgaben mit zukünftigem `PausedUntilUtc` aus; `RecoverManuellAsync` lehnt mit `TaskRecoveryRejected ReasonCode=Paused` und `InvalidOperationException` ab.
- **Zeitgesteuerte Prompts:** `PromptScheduleDispatchService` lädt über die optionale `IServiceScopeFactory` + `WorkItemService` den aktuellen `PausedUntilUtc`-Wert — sowohl in `SchedulePromptAsync` (Verschiebung der Zielzeit auf das Pausenende, falls später) als auch in `HandleTimerElapsedAsync` (Timer wird mit `timer.Change(pausedUntil - now)` neu auf das Pausenende scharf gemacht statt zu senden; die `TargetTime` in `ScheduledPromptInfo` und der persistierte `ZielZeitpunktUtc` via `ScheduledPromptStore.UpdateTargetTimeAsync` werden mitaktualisiert). Beim Re-Arm (`RestoreScheduledPromptsAsync`) wird eine aktive Pause jenseits der Zielzeit ebenfalls vorverlegt. Zwischenzeitlich neu geplante Prompts gewinnen (`_scheduledPrompts.ContainsKey`-Prüfung). Ohne Scope-Factory (Unit-Tests) entfällt die Prüfung.
- **Pausen-Ende:** Rein zeitbasiert — `PausedUntilUtc <= UtcNow` macht alle Guards wirkungslos; der Zeitstempel verbleibt inert in der Datenbank. Es gibt keinen automatischen Restart.
- **Gegenläufige Wirkung auf die SCM-Ausführungsbegrenzung:** Dieselbe Pausenprüfung wirkt freigebend in `ScmEventExecutionLimitService.GetOccupancyAsync` — eine pausierte Aufgabe zählt weder in den globalen noch in den Plugin-Zähler, obwohl ihr Prozess weiterläuft; `ICliExecutionLimitSource`/`GetRunningWorkItemIds` bleiben davon bewusst unberührt (geteilter „laufender Prozess"-Vertrag für `CliProcessManager.ReconcileTickAsync`, `IsRunning`, Statusanzeige und Auto-Shutdown). Da `SetPauseAsync` die Startprüfung anfordert, füllt ein wartendes SCM-Ereignis den Platz ohne Poll-Durchlauf nach (Details: [GitHub-Ereignisüberwachung — Technischer Ablauf](../plugins/github-ereignisse/ablauf-technisch.md)). Zweite, nicht pausenbezogene Freigaberegel derselben Zählung: eine Aufgabe mit lebender SCM-Promptsitzung am verifizierten Eingabeprompt (`ReadyStatus == Ready`) ohne offenes Ereignis belegt ebenfalls keinen Platz — ihr Übergang nach `Ready` meldet `IScmPromptSessionAdapter.ReadyStatusChanged` (im `AiExecutionService` verdrahtet) und fordert dieselbe Startprüfung an.

### 5.1. Aktiver CLI-Name in der Fußzeile

Beteiligte Komponenten:
- `TaskDetailViewModel.ActiveCliName` — Name des aktuell ausgeführten KI-Plugins für die Fußzeile
- `TaskDetailViewModel.SetActiveCliName` und `ResolveAiPluginName` — lösen Pluginname aus Prefix und Pluginliste auf
- `TaskDetailView.xaml` — bindet die Fußzeile an `ActiveCliName` und zeigt sie nur bei vorhandenem Wert an

Ablauf:
1. Beim Starten, automatischen Neustarten oder Pluginwechsel wird das tatsächlich verwendete KI-Plugin aufgelöst
2. `ActiveCliName` wird auf den Pluginnamen gesetzt; wenn kein Name auflösbar ist, dient der Prefix als Fallback
3. Bei Stop, Fehler oder Prozessende setzt das ViewModel `ActiveCliName = null`
4. Die Fußzeile zeigt dadurch nur während einer aktiven CLI-Ausführung einen CLI-Namen und behält keine veralteten Werte

### 6. Prozess beendet sich

- `Process.Exited`-Event wird ausgelöst
- `AiExecutionService.CliProcessStatusChanged` → `CliProcessStatus.Stopped` (oder `Fehler`)
- `TaskDetailViewModel.OnCliProcessStatusChanged` → `IsCliRunning = false`
- `CliProcessManager.OnCliProcessStatusChanged` stoppt den Heartbeat-Timer, meldet die
  `RuntimeStatusChanged`-Subscription der Session ab (`UnsubscribeRuntimeStatus`) **und** entfernt
  `WorkItem.ActiveRunId` über `WorkItemService.EndActiveRunAsync` — die Seitenleisten-Kachel zeigt
  daraufhin wieder `"✓ Bereit"` (nicht mehr `"▶ Läuft"`), auch wenn `WorkItem.Status` noch `Started` bleibt
- Anwender kann Status manuell auf `Completed` setzen oder via `CompleteWorkItemCommand`

### 6.1 Status-Synchronisation zwischen Fußzeile und Aufgabenkachel

Die Fußzeile der Aufgabendetailansicht (`TaskDetailViewModel.CliStatusText`) zeigt den Live-Zustand der `ITerminalSession` (`CliRuntimeStatus` aus `CliRuntimeStatusEvaluator`), während die Aufgabenkachel in Seitenleiste und Dashboard die persistierten Laufdaten der `WorkItem` (`ExecutionStatus`, `ActiveRunId`, `LastHeartbeatUtc`, `RunStatus`) über `AiExecutionStatusClassification` auswertet. Damit beide Anzeigen für denselben Lauf stets denselben fachlichen Zustand zeigen — auch wenn ein Lauf über einen Wiederverwendungspfad ohne `Started`-Ereignis entstand oder ein Persistenzschritt fehlschlug — existieren zwei komplementäre Mechanismen (Issue #342): ein Live-Zweig in der Kachel-Klassifikation (Anzeigeseite) und eine selbstheilende Laufdaten-Persistenz (Datenseite).

#### Live-Zweig in der Kachel-Klassifikation

Beteiligte Komponenten:
- `IRunningAutomationStatusSource.GetLiveRunStatus` — Interface-Methode, implementiert in `AiExecutionService`
- `MainWindowViewModel.MapActiveWorkItemPanelItem` — befüllt `LiveRunStatus` bei jedem Listen-Refresh
- `ActiveWorkItemPanelItem.LiveRunStatus` — `WorkItemRunStatus?`-Projektionsfeld der Kachel
- `AiExecutionStatusData` — trägt `LiveRunStatus` als zusätzliches Feld

Ablauf:
1. `GetLiveRunStatus(workItemId)` liefert `null`, wenn `IsRunning(workItemId)` nicht zutrifft (kein gehandelter, nicht beendeter Prozess); `WaitingForInput`, wenn die Session `CliRuntimeStatus.WaitingForInput` meldet; sonst `Running` — auch bei laufendem Handle ohne Session oder `CliRuntimeStatus.Inactive` (ein nachweislich laufender Prozess ohne Wartet-Meldung gilt fachlich als „Läuft").
2. `MapActiveWorkItemPanelItem` schreibt den Wert bei jeder Aktualisierung der `ActiveWorkItemsList` in `ActiveWorkItemPanelItem.LiveRunStatus`.
3. `Classify` wertet `AiExecutionStatusData` in der Reihenfolge `Paused` → `PromptQueued` → **Live-Zweig** → `ExecutionStatus != Active` → `IsActive(Heartbeat)` → `Status == Waiting` → `Ready` aus. Im Live-Zweig gilt: `LiveRunStatus == WaitingForInput` → `Waiting`, sonst gesetzt → `Running`.
4. Der Zweig wirkt ausschließlich aufwärts: Er kann nie auf `Ready` zurückfallen, und bei `LiveRunStatus == null` entscheiden unverändert die persistierten Laufdaten (Heartbeat-Regel bleibt einzige Lebendigkeits-Prüfung für persistierte Läufe). `Paused` und `PromptQueued` behalten Vorrang (bestehende Überlagerungssemantik).
5. Der `WorkItem`-Entity-Eingang der Klassifikation befüllt `LiveRunStatus` mit `null` — der Live-Zustand ist ein reines UI-Projektionsdetail des Kachel-Items, kein persistierter Zustand.

#### Wiederverwendungs-Signal `CliRunActive`

Startanforderungen, die einen bereits laufenden Prozess zurückliefern, feuern kein `CliProcessStatus.Started` — damit die Laufdaten-Persistenz dennoch nachgezogen wird, existiert das dedizierte Signal `AiExecutionService.CliRunActive` (`event Action<Guid>`).

Ablauf:
1. `AiExecutionService.StartCliCoreAsync` und `StartTerminalSessionCoreAsync`: Trifft die Prüfung „Handle vorhanden + `!HasExited`" zu („zweiter Start abgewiesen"), wird vor `return existing` `CliRunActive` mit der Aufgaben-ID gefeuert — bewusst **kein** `Started`-Ereignis und kein `RunningCountChanged` (sonst würden Prompt-Nachzustellung, Fußzeilen-„Started"-Flackern und ein Neuschreiben von `ActiveRunId`/`LastCliStartUtc` ausgelöst).
2. `DevelopmentProcessService.RestartCliCoordinatedAsync`: Im Session-Alive-Early-Return wird `_options.AiExecutionService.NotifyRunActive(workItemId)` aufgerufen; `NotifyRunActive` feuert `CliRunActive` nur, wenn `IsRunning(workItemId)` zutrifft. Deckt indirekt die Aufrufer `ProcessAndCliCoordinatedAsync` und `ScmEventOrchestrator` ab.
3. `CliProcessManager.OnCliRunActive` (einziger produktiver Abonnent; Anmeldung im Konstruktor, Abmeldung in `Dispose`) ruft `EnsureRunDataAsync(workItemId)` per `SafeFireAndForget` auf.

Vertrag wie bei `CliProcessStatusChanged`: Der Invoke aus den Startpfaden läuft unter der klassenweiten Start-Sperre (`AiExecutionService._startLock`) — Abonnenten müssen non-blocking sein und dürfen nicht reentrant `StartCliAsync`/`StartTerminalSessionAsync` aufrufen.

#### `CliProcessManager.EnsureRunDataAsync` (zentraler Selbstheilungspunkt)

Wird aus vier Pfaden aufgerufen: `OnCliRunActive` (`CliRunActive`-Signal), `OnRuntimeStatusChanged` (bei `Running`/`WaitingForInput`; `Inactive` wird weiterhin ignoriert), `UpdateAsync` (Heartbeat-Tick) und `ReconcileTickAsync` (periodischer Abgleich).

Ablauf:
1. `AiExecutionService.IsRunning(workItemId)` `false` → Rückkehr ohne Aktion (beendete oder verwaiste Zustände werden nie wieder aktiv geschrieben).
2. Unter `_lifecycleLock`: Bei `_disposed` Rückkehr; sonst `StartHeartbeatCore(workItemId)` nur, wenn für die Aufgabe noch kein Timer in `_heartbeatTimers` läuft (setzt den Takt nicht zurück).
3. `SubscribeRuntimeStatus(workItemId)` — idempotent und unter `_lifecycleLock` atomar: Ist für die Aufgabe bereits dieselbe Session registriert, erfolgt keine erneute Registrierung; eine abweichende Alt-Registrierung wird zuvor bereinigt.
4. `ExecuteWithWorkItemServiceAsync(workItemId, "Sicherstellen der Laufdaten", s => s.EnsureActiveRunAsync(workItemId, runStatusProvider, runningGuard))` — `runStatusProvider` liefert `GetTerminalSession(workItemId)?.CliRuntimeStatusExtensions.ToWorkItemRunStatus()`, `runningGuard` liefert `IsRunning(workItemId)`; beide werden erst innerhalb der `RunGates`-Sperre ausgewertet.
5. Nach erfolgreicher Persistenz feuert `NotifyRunDataChanged` den Kachel-Refresh an.

#### `WorkItemService.EnsureActiveRunAsync` (idempotente Persistenz)

Signatur: `EnsureActiveRunAsync(Guid id, Func<WorkItemRunStatus?>? runStatusProvider = null, CancellationToken ct = default, Func<bool>? runningGuard = null)`.

Ablauf (innerhalb der `RunGates`-Sperre, siehe unten):
1. `runningGuard?.Invoke() == false` → `LogDebug` + Rückkehr ohne Schreibzugriff (TOCTOU-Schutz: ein zwischen Ereignis und Sperreintritt beendeter Prozess schreibt keinen Phantom-Lauf; ein gleichzeitig anstehendes `EndActiveRunAsync` serialisiert unter derselben Sperre entweder davor — Guard wird `false` — oder danach und hat damit das letzte Wort).
2. `runStatusProvider?.Invoke()` liefert den frischesten Session-Substatus — erst jetzt ausgewertet, damit kein vor dem Sperreintritt gelesener, veralteter Wert als letzter Schreiber landet (Stale-Write-Schutz).
3. Aufgabe nicht gefunden → `InvalidOperationException` (konsistent zu `SetActiveRunAsync`).
4. `Status` `Completed`/`Archived` → `LogDebug` + Rückkehr ohne Wurf (terminale Aufgaben werden nicht wiederbelebt; der periodische Abgleich erzeugt keine Warnungsflut).
5. `ActiveRunId == null` → vollständiger Lauf-Zustand: `ExecutionStatus = Active`, neue `ActiveRunId`, `LastHeartbeatUtc = now`, `LastCliStartUtc ??= now` (ein bekannter echter Startzeitpunkt bleibt erhalten — Sortierstabilität der Liste), `RunStatus = runStatus ?? WorkItemRunStatus.Running`.
6. `ActiveRunId != null` → nur `LastHeartbeatUtc = now`; `RunStatus` wird nur überschrieben, wenn der Provider einen Wert liefert.
7. `SaveChangesAsync`.

#### Prozessweite Serialisierung der Laufdaten (`WorkItemService.RunGates`)

Alle Laufdaten-Mutationen einer Aufgabe laufen unter der statischen `ConcurrentDictionary<Guid, SemaphoreSlim> RunGates`: `StartAsync`, `CompleteAsync`, `ResetStartAsync` (die die Laufdaten zurücksetzen) sowie `SetActiveRunAsync`, `EndActiveRunAsync` und `EnsureActiveRunAsync`. `WorkItemService`-Instanzen sind scoped — die Schreibpfade konvergieren aber aus mehreren Quellen (Selbstheilung, Prozess-Exit, ViewModel) in unterschiedlichen DbContexts auf derselben Datenbankzeile; ohne gemeinsame Sperre könnte ein Sicherstellen-Save nach einem Beenden-Save landen und einen Phantom-Lauf wiederbeleben. Einträge werden bewusst nie entfernt (das Entfernen während wartender Aufrufer wäre selbst eine Race-Bedingung; der Speicherbedarf bleibt durch die Anzahl der Aufgaben begrenzt). `SetActiveRunAsync` trägt ebenfalls einen optionalen `runningGuard`-Parameter mit identischer In-Sperre-Semantik.

#### Periodischer Abgleich (letztes Sicherheitsnetz)

- Der `CliProcessManager`-Konstruktor startet `_abgleichTimer` mit `ReconcileInterval` = `HeartbeatInterval` = 30 s (erster Tick nach Intervall).
- `AbgleichTickAsync` überspringt Ticks bei noch laufendem Durchlauf über den `Interlocked`-Guard `_reconcileRunning` — kein Aufstauen der Durchläufe.
- `ReconcileTickAsync` iteriert `AiExecutionService.GetRunningWorkItemIds()` (Handles mit `!HasExited`, Exception-tolerant) und ruft pro ID `EnsureRunDataAsync` auf — fehlerisoliert (`LogWarning` je Aufgabe). Der Abgleich ist der einzige Mechanismus, der „Prozess läuft ⇒ Laufdaten persistiert" unabhängig von jeglicher Event-Zustellung garantiert.
- `Dispose` räumt den Timer ab und setzt unter `_lifecycleLock` `_disposed`, bevor die Dictionaries geleert werden — in-flight Ticks oder knapp vor der Event-Abmeldung eintreffende Aufrufe können danach keine Timer/Subscriptions mehr anlegen (Dispose-Race).

#### Stopp bei weiterlaufendem Prozess (Divergenzpfad F1)

`TaskDetailViewModel.StopCliAsync` prüft nach `AiExecutionService.StopCliAsync` `IsRunning(_workItemId)`: Läuft der Prozess noch (Beendigungsfehler werden in `StopCliAsync` nur geloggt), wird `ErrorMessage` auf „Der CLI-Prozess konnte nicht beendet werden und läuft weiter. Bitte erneut versuchen." gesetzt und die Methode kehrt zurück — `EndActiveRunAsync` wird **nicht** aufgerufen, `IsCliRunning` bleibt `true`, Session-Anbindung und Fußzeile bleiben live; `CanStopCli` bleibt erneut auslösbar. Nur bei tatsächlich beendetem Prozess läuft der bisherige Pfad (`EndActiveRunAsync` + UI-Update).

#### Halb-Persistierung im Wiederverwendungspfad geschlossen (Divergenzpfad F2)

`TaskDetailViewModel.StartCliAndUpdateStateAsync` ruft bei `IsRunning == true` nach `RestartCliAsync` `WorkItemService.EnsureActiveRunAsync` mit `runStatusProvider` und `runningGuard` auf (zuvor `EnsureActiveRunAsync`, das nur `ExecutionStatus = Active` ohne `ActiveRunId`/`LastHeartbeatUtc`/`RunStatus` setzte) und stößt danach `_runDataChangedNotifier.NotifyRunDataChanged` an — der Pfad persistiert denselben vollständigen Lauf-Zustand wie ein echter `Started`-Lauf, auch wenn `RestartCliAsync` in einen Wiederverwendungs-Early-Return ohne `Started`-Ereignis lief.

#### Zentrales Substatus-Mapping

`CliRuntimeStatusExtensions.ToWorkItemRunStatus` (`Infrastructure/Terminal`) bildet `CliRuntimeStatus` auf `WorkItemRunStatus?` ab: `WaitingForInput` → `WaitingForInput`, `Running` → `Running`, `Inactive` → `null`. Es ist die einzige Quelle dieser Abbildung in `CliProcessManager`, `TaskDetailViewModel` und `AiExecutionService.GetLiveRunStatus` (dort mit Fallback `?? WorkItemRunStatus.Running`).

### 7. Aufgabe abschließen (`CompleteAsync`)

- `DevelopmentProcessService.CompleteAsync` — einziger produktiver Einstieg des Geschäftsvorgangs; fährt unter der `ScmTaskCoordinator`-Aufgabensperre die vollständige Sequenz: `AiExecutionService.StopCliAsync` → `PromptScheduleDispatchService.CancelScheduledPromptAsync` → Offene-To-do-Prüfung → Klonverzeichnis löschen → Status auf `Completed` setzen → Statusübergang protokollieren. Alle Aufrufer (UI über `CompleteWorkItemCommand`, `ScmTaskCompletionMonitoringService`) nutzen denselben Pass.

### 7.1. Issue anlegen und der Aufgabe zuordnen

Beteiligte Komponenten:
- `TaskDetailView` — Ribbon-Gruppe `Issue` mit `IssueAnlegen`-Button
- `TaskDetailViewModel.IssueAnlegenCommand` — Capability-/CanExecute-Prüfung und Ablaufsteuerung
- `IssueCreateDialogViewModel` / `IssueCreateDialog` — editierbare Issue-Daten, optionale Templates und KI-Ausfüllhilfe
- `IIssueCreateProvider` — providerunabhängige Anlage mit Titel und Beschreibung
- `IIssueTemplateProvider` — optionale Template-Fähigkeit
- `IIssueTemplateTextGenerator` — optionale einmalige KI-Textgenerierung
- `WorkItemService.TryAssignIssueReferenceIfNoneAsync` — konkurrenzsichere lokale Zuordnung

Ablauf:
1. Beim Laden der Aufgabe prüft `TaskDetailViewModel`, ob Repository, Provider und `IIssueCreateProvider` verfügbar sind, ob die Anlage für das Repository unterstützt wird und ob noch keine `IssueReference` existiert.
2. Der Anwender öffnet den Dialog. Titel und `RequirementDescription` werden initialisiert; `null` oder Whitespace wird als leerer Beschreibungstext behandelt.
3. Ein Provider mit `IIssueTemplateProvider` lädt Templates. Nichtunterstützung oder eine leere Trefferliste blendet die Template-Auswahl aus; ein Ladefehler wird angezeigt, blockiert die Anlage ohne Template aber nicht.
4. Bei Template-Auswahl wird der Body als `Template-Inhalt`, `---`, `Originalanforderung:` und optional der ursprünglichen Beschreibung aufgebaut. Der Body bleibt über die TextBox editierbar.
5. Für die KI-Aktion wird der ausgewählte KI-Provider mit Template-Inhalt und Originalanforderung aufgerufen. Das Ergebnis ersetzt den editierbaren Body; Fehler ändern den bisherigen Body nicht.
6. Vor dem Erstellen wird die Zuordnung erneut live geprüft. Bei leerem Titel, laufender Operation oder bestehender Zuordnung bleibt „Anlegen" deaktiviert.
7. `IIssueCreateProvider.CreateIssueAsync` erstellt das externe Issue. Bei einem nicht erfolgreichen Ergebnis wird keine lokale Referenz gespeichert.
8. Nach erfolgreicher Provider-Antwort wird `TryAssignIssueReferenceIfNoneAsync` ausgeführt. Die Methode verhindert auch bei parallelen Aktionen eine zweite Zuordnung.
9. Bei erfolgreicher Speicherung ruft das ViewModel `LoadAsync` auf. Die neue Referenz wird angezeigt und die Anlageaktion wird ausgeblendet.
10. Schlägt die lokale Zuordnung nach externer Anlage fehl, werden URL oder Nummer des externen Issues in der Fehlermeldung genannt; ein automatischer erneuter Create-Versuch erfolgt nicht.

Providerumfang:
- GitHub unterstützt Issue-Anlage über `gh` (seltene, ereignisgebundene Mutation) und das Laden von Repository-Templates über die HTTP-REST-API (`GET /repos/{id}/contents/...`).
- Der Jira-Pfad im Bitbucket-Plugin unterstützt die Issue-Anlage mit konfiguriertem Jira-URL, Projekt-Key und Issue-Typ; die Beschreibung wird als Jira-ADF übertragen.
- Nicht unterstützte Template-Fähigkeiten bei Jira/Bitbucket verhindern den No-Template-Pfad nicht.
- Provider ohne `IIssueCreateProvider`, etwa LocalDirectory, bieten die Aktion nicht an.

### 7.1a. GitHub-Code-Scanning-Alert in Aufgabe konvertieren

Beteiligte Komponenten:
- `ProjectDetailViewModel.LoadOpenRequirementAsync` — lädt Issues und Alerts für die Projektdetailansicht.
- `IScmAlertProvider.GetAlertsAsync` — optionale Alert-Quelle des SCM-Plugins.
- `GitHubPlugin.GetAlertsAsync` — liest GitHub-Code-Scanning-Alerts paginiert über die HTTP-REST-API (`GET /repos/{id}/code-scanning/alerts`).
- `ProjectDetailViewModel.CreateWorkItemFromRequirementCommand` — unterscheidet `ScmRequirementKind.Issue` und `ScmRequirementKind.Alert`.
- `IIssueCreateProvider.CreateIssueAsync` — legt aus dem Alert ein neues GitHub-Issue an.
- `WorkItemService.CreateFromAlertAsync` — speichert Aufgabe, `IssueReference` und `AlertReference`.

Ablauf:
1. Beim Laden der Projektdetailansicht werden normale Issues über `GetIssuesAsync` geladen und in `ScmRequirementKind.Issue` gemappt.
2. Unterstützt das gewählte SCM-Plugin `IScmAlertProvider`, werden zusätzlich Alerts über `GetAlertsAsync` geladen und in `ScmRequirementKind.Alert` gemappt.
3. Bereits lokal verarbeitete Issues werden über `IssueReference.IssueNumber` gefiltert; bereits konvertierte Alerts über `AlertReference.SourceKey`.
4. Der Anwender wählt einen Alert aus und bestätigt die Erstellung.
5. Das ViewModel prüft, ob die Issue-Anlage verfügbar ist und ob der Alert inzwischen noch nicht konvertiert wurde.
6. Aus den Alert-Daten wird ein `IssueCreateRequest` gebaut. Der Titel folgt `Code scanning alert: <Rule/Alert-Title>`, der Body enthält Alert-Typ, Severity, Tool, Rule, betroffenen Ort, Alert-URL und Beschreibung.
7. `CreateIssueAsync` erstellt zuerst das externe GitHub-Issue. Schlägt dieser Schritt fehl, wird keine lokale Aufgabe erstellt.
8. Nach erfolgreicher Issue-Anlage speichert `CreateFromAlertAsync` die lokale Aufgabe mit `IssueReference` auf das neue Issue und `AlertReference` auf den ursprünglichen Alert.
9. `AlertReference.SourceKey` ist eindeutig; parallele oder wiederholte Konvertierungsversuche erzeugen keine zweite lokale Aufgabe.
10. Bei Erfolg wird die neue Aufgabe in die Aufgabenliste übernommen und der Alert aus **Offene Anforderungen** entfernt.

Das ursprüngliche Code-Scanning-Alert bleibt in GitHub unverändert. Dependabot- und Secret-Scanning-Alerts werden in diesem Ablauf nicht geladen.

### 7.2. Pull Request erstellen und Issue automatisch schliessen

Beteiligte Komponenten:
- `TaskDetailView` — Ribbon-Gruppe `Pull Request` mit Button `CreatePullRequest`
- `TaskDetailViewModel.PullRequestErstellenCommand` — UI-Command fuer Aufgaben mit Branch, verknuepftem Repository und Pull-Request-Capability des Git-Plugins
- `GitOrchestrationService.PullRequestErstellenAsync` — Hauptpfad fuer Git-Aktionen aus der Aufgabe
- `DevelopmentProcessService.PullRequestErstellenAsync` — aelterer PR-Pfad mit identischem Body-Aufbau
- `IGitWorkspaceBrowserService.LoadSnapshotAsync` — ermittelt die Branch-Commits relativ zur Basisreferenz
- `PullRequestBodyBuilder` — zentrale Normalisierung des Pull-Request-Bodys inklusive Commitliste und Closing-Direktive
- `IGitPlugin.CreatePullRequestAsync` — Provider-Aufruf mit normalisiertem Titel, Branch und Body

Ablauf:
1. Die UI zeigt den PR-Button fuer Aufgaben mit Branch, verknuepftem Repository und Pull-Request-Capability des SCM-/Git-Plugins an; der Aufgabenstatus ist keine Voraussetzung.
2. Der Anwender klickt `PR erstellen`; `TaskDetailViewModel.PullRequestErstellenAsync` ruft den PR-Servicepfad auf.
3. Der Service laedt die Aufgabe inklusive `IssueReference`.
4. Der Branch-Name der Aufgabe wird validiert; ohne Branch wird kein Pull Request erstellt.
5. Der Service laedt die Branch-Commits aus dem lokalen Arbeitsverzeichnis und baut daraus eine Markdown-Liste fuer den Pull-Request-Body.
6. Falls `IssueReference.IssueNumber > 0` gilt und der Body noch keine Closing-Direktive fuer dieselbe Issue enthaelt, wird `Closes #<IssueNumber>` ergaenzt.
7. Bestehende Closing-Direktiven fuer dieselbe Issue werden erkannt und nicht dupliziert; Direktiven fuer andere Issues bleiben erhalten.
8. Das aufgeloeste Git-Plugin pusht den Aufgabenbranch zum Remote, damit `gh pr create` eine Head-Revision findet.
9. Das aufgeloeste Git-Plugin erstellt den Pull Request mit dem normalisierten Body.
10. Bei gueltiger Issue-Nummer wird im Aufgabenprotokoll vermerkt, dass Auto-Close aktiv ist.

Bei GitHub schliesst die `Closes #<IssueNumber>`-Direktive das verknuepfte Issue automatisch, sobald der Pull Request gemergt wird. Andere SCM-Provider erhalten dieselbe Information als normalen Pull-Request-Text, falls sie keine GitHub-kompatible Schliesslogik auswerten.

### 7.3. Pull Request speichern und ueberwachen

Beteiligte Komponenten:
- `GitOrchestrationService.PullRequestErstellenAsync` — speichert erfolgreiche PR-Ergebnisse ueber den PR-Referenzservice
- `PullRequestReferenceService` — laedt, speichert und aktualisiert PR-Referenzen und Workflow-Runs
- `PullRequestMonitoringService` — fuehrt Statusabfragen, Workflow-Upserts und optionale Abschlussversuche aus
- `IGitPlugin.GetPullRequestStatusAsync` — providerabhaengige PR-Statusabfrage
- `IGitPlugin.GetPullRequestWorkflowRunsAsync` — providerabhaengige Workflow-/Action-Abfrage
- `IGitPlugin.CompletePullRequestAsync` — providerabhaengiger Abschluss, Auto-Merge oder Approval
- `TaskDetailViewModel` und `TaskDetailView` — PR-Ansicht in der Aufgabendetailansicht

Ablauf:
1. Nach erfolgreichem Provider-Aufruf liefert `CreatePullRequestAsync` PR-Nummer, URL, Branch, Provider, Repository-ID und, soweit verfuegbar, Head-SHA.
2. `PullRequestReferenceService` legt oder aktualisiert eine `PullRequestReference` fuer Aufgabe, Provider, Repository und PR-Nummer.
3. Die PR-Ansicht laedt die gespeicherten Referenzen inklusive `PullRequestWorkflowRun`-Eintraegen und zeigt PR-, Merge- und Monitoring-Status.
4. `PullRequestMonitoringService` ermittelt faellige PRs anhand von `MonitoringPhase` und `NextCheckUtc`.
5. Fuer GitHub werden Statusdaten per GraphQL-Abfrage und Workflow-Runs per REST (`GET /repos/{id}/actions/runs`, gefiltert ueber `head_sha`) prozesslos ueber HTTP abgefragt. Wenn eine Head-SHA bekannt ist, wird sie zur Zuordnung verwendet.
6. Workflow-Runs werden ueber `ProviderRunId` upserted. `Success` und `Skipped` gelten als unkritische Abschluesse; fehlgeschlagene Conclusions fuehren in eine Fehler- oder Blockierungsphase.
7. Bei erfolgreichen Pre-Merge-Runs und aktivierter GitHub-Einstellung `AutoCompletePullRequests` versucht der Monitor die konfigurierte Abschlussstrategie.
8. `Merge` fuehrt einen direkten `gh pr merge` mit konfigurierter Merge-Methode aus. `AutoMerge` nutzt `gh pr merge --auto`; ein Merge gilt erst nach anschliessender Statusabfrage als tatsaechlich abgeschlossen. `ApprovalOnly` fuehrt `gh pr review --approve` aus und laesst den PR offen.
9. Optionaler Protected-Branch-Bypass wird nur ausgefuehrt, wenn `AllowProtectedBranchBypass` aktiviert ist und der Providerpfad dies unterstuetzt.
10. Nach einem echten Merge werden zuordenbare Post-Merge-Runs weiter abgefragt und mit `IsPostMerge = true` gespeichert.
11. GitHub-API-/CLI-Fehler, Branch-Protection-Blockaden und Berechtigungsprobleme werden in `LastError` sowie einer passenden Monitoring-Phase sichtbar gespeichert und im Aufgabenprotokoll protokolliert.

### 8. Aufgabe löschen (`DeleteAsync`)

Ausgelöst durch den „Löschen"-Button im Ribbon.

Beteiligte Komponenten:
- `TaskDetailViewModel.DeleteCommand` — Prüft `DeleteCan` (Status ∉ {Completed, Archived} && !IsCliRunning)
- `IDialogService.ConfirmDialog` — Zeigt Bestätigungsdialog
- `WorkItemService.DeleteAsync` — Löscht die Aufgabe aus der Datenbank
- `RefreshWorkItemListCallback` — Optional: aktualisiert übergeordnete Listenansicht
- `BackAction` — Navigationscallback zur Rückkehr zur Projektdetailansicht

Ablauf:
1. Anwender klickt „Löschen" im Ribbon
2. `DeleteCommand.Execute()` wird aufgerufen
3. `IDialogService.ConfirmDialog("WorkItem '{Title}' wirklich löschen?...")` wird angezeigt
4. Anwender wählt „Löschen" oder „Abbrechen"
5. Bei „Löschen": `WorkItemService.DeleteAsync()` wird aufgerufen
6. Bei Erfolg: Callback aufgerufen, `BackAction` navigiert zur Projektansicht
7. Bei Fehler (z.B. Status=Completed): `ErrorMessage` zeigt Exception-Message

## Diagramm

```mermaid
flowchart TD
    START[Projektdetailansicht\nWorkItemsList sichtbar] --> DBLCLICK{Doppelklick\nauf WorkItem?}
    DBLCLICK -- Ja --> OEFFNE[OpenWorkItem aufgerufen\nTaskDetailViewModel erstellt]
    OEFFNE --> NAVIGATE1[ProjectListViewModel.ShowTaskDetailView\nDetailViewModel = TaskDetailVM]
    NAVIGATE1 --> SHOW_TASK[TaskDetailView wird angezeigt\nProjectDetailView ausgeblendet]
    
    SHOW_TASK --> LOAD[Aufgabe wird geladen\nAufgabeId triggert LoadAsync]
    LOAD --> STATUS_CHECK{Status?}
    
    STATUS_CHECK -- New --> INFO_NEU[Info-Ansicht anzeigen\nTitel und Anforderung editierbar]
    INFO_NEU --> C[Titel und Anforderung eingeben]
    C --> D{Speichern klicken}
    D -- Gespeichert --> E[Status bleibt New\nWorkItemsList aktualisiert]
    E --> F{Zurück klicken?}
    F -- Ja --> NAVIGATE_BACK[NavigateBackToProject\nDetailViewModel = ProjectDetailVM]
    NAVIGATE_BACK --> SHOW_PROJECT[ProjectDetailView wird angezeigt\nTaskDetailView ausgeblendet]
    F -- Nein --> F
    
    STATUS_CHECK -- Started/Waiting --> CLI_VIEW[CLI-Ansicht anzeigen\nTerminalfenster eingebettet]
    CLI_VIEW --> STARTEN{CLI starten klicken?}
    STARTEN -- Ja --> START_CLI[KiPlugin.StartCliAsync\nProcess.Start]
    START_CLI --> RUNNING[CLI-Prozess läuft\nActiveCliName gesetzt]
    RUNNING --> VIEW_SELECT{Ansicht wählen?}
    VIEW_SELECT -- Info --> INFO[Info-Ansicht anzeigen\nAufgabeneigenschaften + Protokoll]
    VIEW_SELECT -- CLI --> CLI_VIEW2[CLI-Ansicht anzeigen]
    VIEW_SELECT -- Diff --> DIFF_OPTIONAL[Diff-Ansicht anzeigen\nfalls verfügbar]
    INFO --> VIEW_SELECT
    CLI_VIEW2 --> VIEW_SELECT
    DIFF_OPTIONAL --> VIEW_SELECT
    RUNNING --> BEENDEN{Beenden klicken?}
    BEENDEN -- Ja --> BEENDET[Status → Beendet]
    BEENDEN -- Nein --> BEENDEN
    
    STATUS_CHECK -- Beendet --> DIFF_PANEL[Diff-Ansicht anzeigen\nÄnderungen sichtbar]
    DIFF_PANEL --> BACK_END{Zurück klicken?}
    BACK_END -- Ja --> NAVIGATE_BACK
    BACK_END -- Nein --> BACK_END
    
    BEENDET --> BACK_TO_PROJ{Zurück klicken?}
    BACK_TO_PROJ -- Ja --> NAVIGATE_BACK
    BACK_TO_PROJ -- Nein --> BACK_TO_PROJ
    
    SHOW_PROJECT --> END[Projektdetailansicht aktiv]
```

## Seitenleisten-Anzeige aktiver Aufgaben

Dieser Ablauf zeigt, wie aktive Aufgaben in der Navigationsseitenleiste und im Dashboard angezeigt werden.

### Abruf aktiver Aufgaben

Beteiligte Komponenten:
- `WorkItemService.GetActiveWorkItemsAsync()` — Filtert und sortiert aktive Aufgaben
- `MainWindowViewModel.RefreshActiveWorkItemsAsync()` — Ruft Service auf und befüllt UI-Collection
- `DashboardViewModel.LoadAsync()` — Befüllt Dashboard-Liste
- `MainWindowViewModel.ActiveWorkItemsList` — ObservableCollection für Seitenleiste
- `DashboardViewModel.ActiveWorkItemsList` — ObservableCollection für Dashboard

Ablauf in `WorkItemService.GetActiveWorkItemsAsync()`:
1. Filtert Aufgaben mit `Status == WorkItemStatus.Started || Status == WorkItemStatus.Waiting`
2. Sortiert absteigend nach `LastCliStartUtc ?? CreatedAt` (neueste zuerst), Tie-Breaker `Title`, dann `Id`
3. Keine Mengenbegrenzung — die Methode ist die gemeinsame, unbegrenzte Quelle von Anzeige (Seitenleiste/Dashboard) und Zählung (`RunningAutomationsCount`, `CliUpdateSafetyService`), damit Anzeige- und Zählmenge nicht divergieren
4. Verwendet `AsNoTracking()` für Performance
5. Gibt `List<WorkItem>` zurück

`MainWindowViewModel.RefreshActiveWorkItemsAsync()` lädt danach die offenen Todo-Zähler (`TodoService.GetOpenTodoCountsAsync`) sowie die Menge klärungsbedürftiger Aufgaben (`ScmEventStore.GetWorkItemIdsNeedingClarificationAsync` — Aufgaben mit mindestens einem `ScmIncomingEvents`-Eintrag in `ScmIncomingEventStatus.NeedsManualClarification` (`VerarbeitungUngeklärt`, `ZustellungUngewiss`) oder im Hard-Stop-`Wartend` mit `NextAttemptUtc == long.MaxValue`; bei leerer Kandidatenmenge keine DB-Abfrage) und mapped jede `WorkItem` über `MapActiveWorkItemPanelItem` auf ein `ActiveWorkItemPanelItem` — dabei wird der sortierbare Rang `Priority` (`ActiveWorkItemPriority`) gesetzt: `Running` bei `AiExecutionStatusClassification.Classify(...) == AiExecutionState.Running` (identische Klassifikation wie der Fußzeilen-Zähler), sonst `NeedsClarification` bei enthaltener Aufgaben-Id, sonst `Other` — und füllt damit die `ActiveWorkItemsList` (siehe „Plugin-Symbol-Auflösung und Mapping").

### Seitenleisten-Rendering (MainWindow.xaml / ActiveTasksListControl)

Beteiligte Komponenten:
- `MainWindow.xaml` — Seitenleiste mit Sektions-Titel „Aktive Aufgaben", vier Modus-`RadioButton`s und `ActiveTasksListControl`
- `ActiveTasksListControl.xaml` — geteiltes Control mit `ItemsControl`, Kachel-Templates (`WorkItemsTileTemplate`, `WorkItemsTileContentTemplate`) und `GroupStyle`
- `MainWindowViewModel.ActiveWorkItemsList` — Binding-Quelle (`ObservableCollection<ActiveWorkItemPanelItem>`)
- `MainWindowViewModel.WorkItemListMode` — gebunden an die Dependency Property `ListMode` des Controls
- `MainWindowViewModel.IsDashboardVisible` — computed Property, steuert die Sichtbarkeit der Sektion gemeinsam mit `MainWindowViewModel.IsNavigationExpanded` (eingeklappte 48-px-Navigation blendet die Liste zusätzlich aus)
- `AiExecutionStatusSymbolConverter` — liefert den Status-Glyph (`⏸`/`⏳`/`▶`/`✓`)
- `AiExecutionStatusConverter` — liefert den Volltext für Tooltip/`AutomationProperties.HelpText`

Ablauf:
1. `MainWindowViewModel` Constructor ruft `RefreshActiveWorkItemsAsync()` auf
2. Service wird aufgerufen, aktive Aufgaben werden abgerufen und gemappt
3. `ActiveWorkItemsList.ReplaceAll(items)` füllt die Collection
4. Das `ActiveTasksListControl` erzeugt beim Setzen seiner `ItemsSource` eine instanz-eigene `ListCollectionView` über der Collection (bewusst kein `CollectionViewSource.GetDefaultView` — die ItemsSource wird mit dem Dashboard geteilt; eine gemeinsame Default-View würde die Gruppierung einer Ansicht in die andere leaken) und weist sie dem internen `ItemsControl` zu
5. `WorkItemListLayout.Configure(view, ListMode)` setzt die zum Modus gehörigen Sort- und Gruppierungsdeskriptoren (siehe „Anzeigemodus und Gruppierung")
6. Für jedes `ActiveWorkItemPanelItem` wird `WorkItemsTileTemplate` angewendet — ein vollflächiger `Button` (`AutomationProperties.Name="WorkItemNavigate:{Title}"`, `Cursor="Hand"`, `Command={Binding NavigateCommand}` mit `CommandParameter={Binding Id}`) mit eigenem `ControlTemplate` (bisheriger `Border` inkl. `IsActive`/`IsPaused`-Triggern, Hover-/Pressed-Feedback). Das `WorkItemsTileContentTemplate` rendert drei Zeilen:
   - `TextBlock` zeigt `Title` (mit Ellipsis bei Überlauf)
   - `TextBlock` zeigt `RepositoryName` (Repository-Name, Fallback Projektname)
   - Symbolzeile in einem `WrapPanel` (bricht bei Platzmangel auf Folgezeilen um, statt am Kachelrand zu clippen): Auftragsart-Badge (`Border`, darin nur der Symbol-`TextBlock` `KindSymbol` mit `AutomationId="ActiveWorkItemKindSymbol_{Title}"`; Tooltip/`HelpText` „Auftragsart: {KindLabel}", `AutomationId="ActiveWorkItemKind_{Title}"` am Border, ausgeblendet wenn `KindSymbol` `null` — z. B. „✋"), SCM-Glyph (`ScmPluginSymbol`, Tooltip/`HelpText` „SCM: {ScmPluginName}", `AutomationId="ActiveWorkItemScmPlugin_{Title}"`, ausgeblendet wenn leer), KI-Glyph (`AiPluginSymbol`, Tooltip „KI: {KiPluginName}", `AutomationId="ActiveWorkItemAiPlugin_{Title}"`), Status-Glyph via `AiExecutionStatusSymbolConverter` (`AutomationProperties.Name="WorkItemStatus:{Title}"`, Volltext via `AiExecutionStatusConverter` in Tooltip/`HelpText`, `StatusTransitionAnimation.Status` am Symbol-Converter) und der `OpenTodos:{Title}`-Button (`Command` + `Click`-Handler mit `e.Handled = true`, damit der Klick nicht die Kachel-Navigation auslöst)
7. Sichtbarkeit gesteuert durch `!IsDashboardVisible` ∧ `IsNavigationExpanded` (verschachtelter Container: äußerer `Grid` an `IsNavigationExpanded` via `BoolToVisibilityConverter`, innerer `ScrollViewer` an `IsDashboardVisible` via `InverseBoolToVisibilityConverter`):
   - Wenn `CurrentView is DashboardViewModel` oder die Navigation eingeklappt ist (48 px): `Visibility=Collapsed`
   - Sonst: `Visibility=Visible`

### Anzeigemodus und Gruppierung

Beteiligte Komponenten:
- `WorkItemListMode` — Enum `Datum` (flach), `Repository`, `Ki`, `Kind` (Auftragsart) (`src/Softwareschmiede.App/ViewModels/`)
- `ActiveTasksListControl.ListMode` — Dependency Property, an `WorkItemListMode` des jeweiligen ViewModels gebunden
- `WorkItemListLayout` — statische Hilfsklasse, liefert die Deskriptoren je Modus
- `MainWindow.xaml` / `DashboardView.xaml` — je vier `RadioButton`s (`WorkItemsMode:{m}` bzw. `DashboardWorkItemsMode:{m}`), `IsChecked` via `EnumToBoolConverter` mit `ConverterParameter` an `WorkItemListMode` gebunden
- `ItemsControl.GroupStyle` — `ContainerTemplate` des `GroupItem` mit `Expander` (Kopfzeile: Gruppenname + `(ItemCount)`); `AutomationProperties.Name="WorkItemsGroup:{Name}"` am `GroupItem` und `"WorkItemsGroupToggle:{Name}"` am `Expander`

Ablauf bei Moduswechsel:
1. `RadioButton`-Auswahl setzt `WorkItemListMode` im ViewModel (Zwei-Wege über `EnumToBoolConverter.ConvertBack`)
2. Die gebundene Dependency Property `ListMode` ändert sich; `OnListModeChanged` ruft `WorkItemListLayout.Configure(view, modus)` auf
3. `Konfiguriere` löscht `GroupDescriptions`/`SortDescriptions` der View und setzt je Modus:
   - `Datum`: keine Gruppierung, Sort `[Priority asc, SortierZeitpunkt desc, Title asc, Id asc]`
   - `Repository`: `PropertyGroupDescription(RepositoryGruppenName)` + Sort `[RepositoryGroupIsFallback asc, RepositoryGruppenName asc, Priority asc, SortierZeitpunkt desc, Title asc, Id asc]`
   - `Ki`: `PropertyGroupDescription(KiGruppenName)` + Sort `[AiGroupIsFallback asc, KiGruppenName asc, Priority asc, SortierZeitpunkt desc, Title asc, Id asc]`
   - `Art` (`Kind`): `PropertyGroupDescription(KindGroupName)` + Sort `[KindSortOrder asc, Priority asc, SortTimestamp desc, Title asc, Id asc]` — Gruppenköpfe bleiben Klartext (`KindGroupName` = deutscher Anzeigename der Auftragsart, Fallback „Ohne Auftragsart")
4. Durch die Item-Sortierung erscheinen die Gruppen alphabetisch — im Modus „Art" dagegen in der festen Enum-Reihenfolge von `KindSortOrder` (`Manual`, `Instruction`, `PullRequest`, `Alert`, `IssuePreparation`) — mit der Fallback-Gruppe (`WorkItemListLayout.WithoutRepository` / `NotExecuted` / `WithoutKind`) am Ende; das `Priority`-Kriterium (`ActiveWorkItemPriority`: `Running` = 0, `NeedsClarification` = 1, `Other` = 2 — die aufsteigende Sortierreihenfolge ist die fachliche Staffel) sortiert in den Gruppenmodi innerhalb der Gruppe; im flachen `Datum`-Modus führt dagegen der `SortTimestamp` (letzte fachliche Chat-Aktivität `LastActivityUtc ?? CreatedAt` — ausschließlich anwendungsvermittelte Prompt-Übergaben, direkte Konsoleneingaben zählen nicht) absteigend, und `Priority` wirkt nur noch als Tie-Breaker bei Zeitstempel-Gleichstand; gruppen- und staffelintern gilt danach die Sortierung nach letzter fachlicher Chat-Aktivität — identisch zur Datenquelle
5. Jede Gruppe wird über das `GroupStyle.ContainerTemplate` als `Expander` gerendert — Kopfzeile `{CollectionViewGroup.Name} ({ItemCount})`, Inhalt `ItemsPresenter` mit den Kacheln; der Zugeklappt-Zustand des `Expander` folgt dem ansichtsgebundenen Zustand (siehe „Persistenz des Zugeklappt-Zustands der Gruppen")

Die Modus-Buttons in der Seitenleiste werden an `IsNavigationExpanded` gebunden — in der eingeklappten 48-px-Leiste sind sie verborgen; ebenso ist dort die gesamte Aufgabenliste ausgeblendet (Container-`Visibility` an `IsNavigationExpanded`). Da die Template-Anker (`WorkItemsGroup:*`, `WorkItemNavigate:*` u. a.) in beiden Ansichten existieren, sobald das Dashboard sichtbar ist, tragen die Controls die ansichtsspezifischen `AutomationId`s `ActiveWorkItemsListMenu` bzw. `ActiveWorkItemsListDashboard` als E2E-Scoping-Wurzeln; die Modus-Buttons heißen `WorkItemsMode:*` (Seitenleiste) vs. `DashboardWorkItemsMode:*` (Dashboard).

### Persistenz des Anzeigemodus

Beteiligte Komponenten:
- `WorkItemListModeService` — Singleton (`src/Softwareschmiede.App/Services/`), liest/schreibt den Modus je Ansicht über `AppSettingService` in eigenen DI-Scopes (`IServiceScopeFactory`, Muster `DarkModeService` — verhindert `DbContext`-Konflikte mit dem 5-s-Refresh)
- `WorkItemListModeBinding` — kapselt den gemeinsamen Zustand beider ViewModels: hält den Wert, persistiert Anwender-Änderungen per `SafeFireAndForget`, stellt den gespeicherten Modus ohne Write-Back wieder her; Race-Guard `_changed` (vor und nach dem `await` geprüft) verhindert, dass ein verspäteter Ladevorgang eine Benutzerumschaltung überschreibt
- `AppSettingService.ActiveWorkItemsListModeKey` (`"aktiveaufgaben.listenmodus"`) / `ActiveWorkItemsListModeDashboardKey` (`"aktiveaufgaben.listenmodus.dashboard"`) — je Ansicht ein eigener Schlüssel
- `MainWindowViewModel` / `DashboardViewModel` — eigene `WorkItemListMode`-Property, die an `WorkItemListModeBinding.Value` delegiert

Ablauf beim Speichern:
1. Setter von `WorkItemListMode` → `WorkItemListModeBinding.Value` setzt `_changed`, löst `ValueChanged` aus (`OnPropertyChanged`) und ruft `SaveMenuModeAsync` bzw. `SaveDashboardModeAsync` fire-and-forget auf
2. Der Service schreibt den Enum-Namen (`modus.ToString()`, z. B. `"Repository"`) per `AppSettingService.SetSettingAsync` unter dem Ansichts-Schlüssel

Ablauf beim Wiederherstellen:
1. `MainWindowViewModel`-Konstruktor stößt `LoadSavedWorkItemsListModeAsync()` per `SafeFireAndForget` an; beim `DashboardViewModel` geschieht dies aus `Initialize`
2. `WorkItemListModeBinding.LoadSavedValueAsync` liest den Wert über `LoadMenuModeAsync`/`LoadDashboardModeAsync`; `Enum.TryParse` (Groß-/Kleinschreibung tolerant) + `Enum.IsDefined` — fehlender oder ungültiger Wert fällt auf `Datum` zurück
3. Der geladene Wert wird über den optionalen Dispatcher (UI-Thread) auf das Backing-Feld gesetzt und `ValueChanged` ausgelöst — ohne zurückzuschreiben; bei gruppiertem Start zeigt die Liste sofort Gruppenheader

### Persistenz des Zugeklappt-Zustands der Gruppen

Beteiligte Komponenten:
- `WorkItemGroupCollapseState` — In-memory-Halter der zugeklappten Gruppenschlüssel je `WorkItemListMode` (`src/Softwareschmiede.App/Services/`); Gruppen ohne Eintrag gelten als aufgeklappt, `SetCollapsed` meldet nur effektive Änderungen, `Snapshot()` liefert die serialisierbare Momentaufnahme
- `WorkItemGroupCollapseService` — Singleton (`App.xaml.cs`), liest/schreibt den Zustand je Ansicht als JSON-Sammelwert über `AppSettingService` in eigenen DI-Scopes (`IServiceScopeFactory`, Muster `WorkItemListModeService`/`DarkModeService`); Tolerant-Parsing: fehlender Wert, leerer String, ungültiges JSON, unbekannte Modus-Namen und Nicht-String-Elemente ergeben einen leeren Zustand bzw. werden je Eintrag ignoriert
- `WorkItemGroupCollapseBinding` — ansichtsgebundener Zustandshalter nach `WorkItemListModeBinding`-Muster mit `ForMenu`/`ForDashboard`-Fabriken, `Changed`-Event, `LoadSavedStateAsync` mit Race-Guard `_changed` (vor und nach dem `await` geprüft) und Wiederherstellung ohne Write-Back; ohne injizierten Service reiner In-memory-Betrieb (Tests/Debug)
- `AppSettingService.ActiveWorkItemsGroupCollapseKey` (`"aktiveaufgaben.gruppen.zugeklappt"`) / `ActiveWorkItemsGroupCollapseDashboardKey` (`"aktiveaufgaben.gruppen.zugeklappt.dashboard"`) — je Ansicht ein eigener Schlüssel, Wert = JSON-Objekt `{ "<WorkItemListMode-Name>": [ "<Gruppenschlüssel>", … ] }` (Enum-Namen direkt: `Repository`, `Ai`, `Kind`)
- `ActiveTasksListControl.GroupCollapseState` — Dependency Property (Default `null`), in `MainWindow.xaml`/`DashboardView.xaml` an die `WorkItemGroupCollapse`-Property des jeweiligen ViewModels gebunden; der DP-Callback `OnGroupCollapseStateChanged` abonniert `binding.Changed` → `ApplyCollapseState()`
- `WorkItemListLayout.ResolveGroupKey(mode, items)` — löst den gemeinsamen stabilen Schlüssel aller Elemente einer `CollectionViewGroup` auf; `null` bei uneinheitlichen Element-Schlüsseln (namensgleiche Gruppen mit divergenter Element-Identität), leeren Gruppen und im `Date`-Modus
- `ActiveWorkItemPanelItem.RepositoryGroupKey`/`AiGroupKey`/`KindGroupKey` — stabile Persistenzschlüssel je Element (`repo:{GitRepositoryId}`/`repo:none`, `ai:{AiPluginPrefix}`/`ai:none`, `kind:{WorkItemKind-Enum-Name}`), abgeleitet in `WorkItemListLayout` und befüllt in `MainWindowViewModel.MapActiveWorkItemPanelItem`

Ablauf beim Umschalten durch den Anwender:
1. Klick auf den `Expander`-Kopf ändert `IsExpanded`; `OnGroupExpanderToggled` (`ActiveTasksListControl`) löst über `ResolveGroupKey(group)` den stabilen Schlüssel der `CollectionViewGroup` auf und ruft `GroupCollapseState.SetCollapsed(ListMode, key, collapsed)` — bei `null`-Schlüssel bleibt das Umschalten rein visuell und wird weder persistiert noch wiederhergestellt.
2. `WorkItemGroupCollapseBinding.SetCollapsed` aktualisiert den Zustand, setzt `_changed`, feuert `Changed` und serialisiert den Gesamtzustand per `SafeFireAndForget` über `SaveMenuStateAsync`/`SaveDashboardStateAsync` — nur bei effektiver Änderung (das programmatische `IsExpanded`-Setzen beim Materialisieren feuert dasselbe `Expanded`/`Collapsed`-Event, ist aber idempotent und löst keinen Schreibzugriff aus).

Ablauf beim Materialisieren einer Gruppe (Erstanzeige, Moduswechsel, View-Neuaufbau durch den 5-s-Refresh):
1. `CreateView`/`OnListModeChanged` konfigurieren die `ListCollectionView` neu; das `ItemsControl` realisiert neue `GroupItem`-Container mit dem `Expander` aus dem `ContainerTemplate`.
2. Der `Loaded`-Handler `OnGroupExpanderLoaded` setzt `IsExpanded` aus `GroupCollapseState.IsCollapsed(ListMode, ResolveGroupKey(group))` — Gruppen ohne gespeicherten Zustand bleiben aufgeklappt; `GroupCollapseState == null` (Design-/Testkontext ohne injizierten Service) → immer aufgeklappt, Toggle-Events werden ignoriert.

Ablauf bei der Wiederherstellung nach App-Start:
1. `MainWindowViewModel`-Konstruktor stößt `LoadSavedWorkItemGroupCollapseAsync()` per `SafeFireAndForget` an; beim `DashboardViewModel` geschieht dies aus `Initialize`.
2. `WorkItemGroupCollapseBinding.LoadSavedStateAsync` lädt den Sammelwert (Race-Guard `_changed`, Dispatcher-Marshalling für die Seitenleiste) — ohne Write-Back.
3. `Changed` → `ApplyCollapseState()` iteriert `_view.Groups` → `ItemContainerGenerator.ContainerFromItem(group)` → `Expander` im VisualTree → `IsExpanded` setzen; noch nicht realisierte Gruppen erhalten ihren Zustand beim Materialisieren über `OnGroupExpanderLoaded`.

UIA-Anker: `GroupItem.OnApplyTemplate` findet den `Expander` im Template automatisch, und der `GroupItemAutomationPeer` exponiert ihn als `ExpandCollapse`-Provider — der bestehende Anker `WorkItemsGroup:{Name}` am `GroupItem` ist damit direkt per `ExpandCollapsePattern` schaltbar; zusätzlich trägt der `Expander` selbst `AutomationProperties.Name="WorkItemsGroupToggle:{Name}"`. Da `AutomationProperties` im früheren `HeaderTemplate` nicht im UIA-Baum auftauchten, liegt der gesamte Gruppenkopf im `ContainerTemplate` — ein `GroupStyle.HeaderTemplate` gibt es nicht mehr.

### Plugin-Symbol-Auflösung und Mapping

Beteiligte Komponenten:
- `IPlugin.PluginSymbol` — Unicode-Glyph als Default-Interface-Member (`=> IPlugin.FallbackSymbol`, binärkompatibel für bereits kompilierte Plugin-DLLs); `GitPluginBase<TPlugin>`/`CliAiPluginBase` deklarieren es als `virtual`, alle acht Repo-Plugins überschreiben es mit eigenen Glyphen
- `IPlugin.FallbackSymbol` — Konstante `"◻"` für Plugins ohne eigenes Symbol und nicht auflösbare Prefixe
- `MainWindowViewModel.ResolvePlugin(pluginType, prefix)` — Nachfolger von `ResolvePluginName`, liefert `(Name, Symbol)`
- `MainWindowViewModel.MapActiveWorkItemPanelItem` — befüllt die Kachel-Properties

Ablauf in `ResolvePlugin`:
1. Leerer Prefix → `(null, null)` (kein Symbol-Element sichtbar)
2. Plugin-Suche über `IPluginManager` (`GetSourceCodeManagementPlugins`/`GetDevelopmentAutomationPlugins`, Prefix-Vergleich `OrdinalIgnoreCase`)
3. Name = `PluginName` bzw. roher Prefix als Fallback; Symbol = `PluginSymbol` bzw. `FallbackSymbol`, wenn das Plugin nicht auflösbar ist oder `PluginSymbol` leer/`null` liefert (Moq-Mocks ohne Setup liefern `null`)

Ablauf in `MapActiveWorkItemPanelItem` — zusätzlich zu den bisherigen Feldern:
- `RepositoryName` = `GitRepository?.RepositoryName`, Fallback `Project?.Name` bei Aufgaben ohne Repository-Verknüpfung
- `RepositoryGruppenName` = Repository-Name bzw. `WorkItemListLayout.WithoutRepository` (`RepositoryGroupIsFallback = true`)
- `KiGruppenName` = aufgelöster `PluginName`, sonst roher Prefix (eigene Gruppe), sonst `NotExecuted` (`AiGroupIsFallback = true`, nur bei leerem Prefix)
- `Kind` = `workItem.Kind` (Auftragsart der Aufgabe)
- `KindGroupName` = `WorkItemListLayout.KindGroupName(workItem.Kind)` — deutscher Anzeigename als Gruppenname im Modus „Art" (Fallback `WithoutKind` für `Unspecified`/unbekannte Werte)
- `KindSymbol` = `WorkItemListLayout.KindSymbol(workItem.Kind)` — Badge-Glyph (`Manual` → `✋`, `Instruction` → `📣`, `IssuePreparation` → `🔍`, `PullRequest` → `🔀`, `Alert` → `⚠`; `null` bei `Unspecified`/unbekannt)
- `KindLabel` = leer, wenn `KindSymbol` `null` ist, sonst `KindGroupName(workItem.Kind)` — Klartext-Quelle für Tooltip/`HelpText` „Auftragsart: {KindLabel}" (das Badge zeigt nur das Symbol; Sichtbarkeitsbedingung ist `KindSymbol`)
- `RepositoryGroupKey` = `WorkItemListLayout.RepositoryGroupKey(workItem.GitRepositoryId)` — stabiler Persistenzschlüssel der Repository-Gruppe (`repo:{guid}`/`repo:none`)
- `AiGroupKey` = `WorkItemListLayout.AiGroupKey(workItem.AiPluginPrefix)` — stabiler Persistenzschlüssel der KI-Gruppe aus dem rohen Prefix (`ai:{prefix}`/`ai:none`)
- `KindGroupKey` = `WorkItemListLayout.KindGroupKey(workItem.Kind)` — stabiler Persistenzschlüssel der Auftragsart-Gruppe (`kind:{Enum-Name}`)
- `SortierZeitpunkt` = `LastCliStartUtc ?? CreatedAt`

Trigger zur Aktualisierung:
- `MainWindowViewModel.NavigateToDashboard()` ruft `RefreshActiveWorkItemsAsync()` auf
- `MainWindowViewModel.NavigateToProjectList()` ruft `RefreshActiveWorkItemsAsync()` auf
- `MainWindowViewModel.NavigateToSettings()` ruft `RefreshActiveWorkItemsAsync()` auf
- Neu: `IRunningAutomationStatusSource.RunningCountChanged`-Event (bei Prozess-Start/-Stopp)
- Neu: `WorkItemRunDataChangedNotifier.RunDataChanged`-Event (nach persistierter Änderung von aktiver Run-ID, Heartbeat oder Laufstatus)
- Neu: `DispatcherTimer.Tick` (alle 5 Sekunden, Fallback für Heartbeat-Änderungen)

### Automatische Statusaktualisierung bei Prozess-Änderungen (Event-Pfad)

Ausgelöst durch `IRunningAutomationStatusSource.RunningCountChanged`, das von `AiExecutionService` auslöst wird, wenn ein CLI-Prozess startet oder stoppt.

Beteiligte Komponenten:
- `MainWindowViewModel` — Event-Handler `OnRunningCountChanged`, Dispatcher-Marshalling
- `IRunningAutomationStatusSource` — Interface für Prozess-Status-Events (bereits als Singleton in DI registriert)
- `AiExecutionService` — Startet/stoppt CLI-Prozesse und löst das Event aus
- `WorkItemService.GetActiveWorkItemsAsync()` — Ruft aktive Aufgaben ab
- `ObservableCollectionExtensions.ReplaceAll()` — Ersetzt die Collection mit neuen Aufgaben

Ablauf:
1. CLI-Prozess wird gestartet oder gestoppt
2. `AiExecutionService` ruft intern `RaiseRunningCountChanged()` auf (möglicherweise aus dem `Process.Exited`-Hintergrund-Thread)
3. Das registrierte Event `IRunningAutomationStatusSource.RunningCountChanged` wird ausgelöst mit vorherigem und aktuellem Prozess-Zähler
4. `MainWindowViewModel.OnRunningCountChanged(previousCount, currentCount)` wird aufgerufen
5. Der Handler marshallt über `_dispatcherInvoke` auf den UI-Thread (um Thread-Sicherheit zu gewährleisten)
6. `RefreshActiveWorkItemsInBackground()` wird per `SafeFireAndForget` aufgerufen
7. `RefreshActiveWorkItemsAsync()` betritt den `SemaphoreSlim`-Re-Entrancy-Schutz:
   - Falls bereits eine Aktualisierung läuft (WaitAsync mit Timeout=0 scheitert), wird die neue Anfrage übersprungen (Skip-if-busy)
   - Sonst: `WorkItemService.GetActiveWorkItemsAsync()` wird aufgerufen, aktive Aufgaben werden abgerufen
8. `ActiveWorkItemsList.ReplaceAll(items)` ersetzt die Collection vollständig
9. WPF bewertet die neuen `ActiveWorkItemPanelItem`-Instanzen neu:
   - `AiExecutionStatusSymbolConverter` und `AiExecutionStatusConverter` werden erneut aufgerufen für jede Aufgabe
   - Status-Glyph und -Volltext werden neu berechnet (▶ Läuft, ⏸ Wartet, oder ✓ Bereit)
   - Seitenleiste und Dashboard zeigen den aktualisierten Status an (gemeinsame Collection)

### Automatische Statusaktualisierung bei persistierten Laufdaten

Ausgelöst durch `WorkItemRunDataChangedNotifier.RunDataChanged`, nachdem `CliProcessManager` eine Änderung der Aufgaben-Laufdaten erfolgreich über `WorkItemService` gespeichert hat.

Beteiligte Komponenten:
- `CliProcessManager` — persistiert Start, Ende und Laufstatuswechsel einer CLI-Ausführung
- `WorkItemRunDataChangedNotifier` — UI-neutraler Singleton-Notifier für geänderte Laufdaten
- `MainWindowViewModel` — Event-Handler `OnRunDataChanged`, Dispatcher-Marshalling und Refresh der aktiven WorkItemsList
- `WorkItemService.GetActiveWorkItemsAsync()` — liest die persistierten Laufdaten für die sichtbaren Kacheln neu

Ablauf:
1. `CliProcessManager` speichert Laufdaten über `SetActiveRunAsync`, `EnsureActiveRunAsync` oder `EndActiveRunAsync` (im Wiederverwendungspfad der Detailansicht ruft zusätzlich `TaskDetailViewModel.StartCliAndUpdateStateAsync` `EnsureActiveRunAsync` auf).
2. Erst nach erfolgreicher Persistenz ruft `CliProcessManager` (bzw. das `TaskDetailViewModel` im eigenen Sicherstellungspfad) `NotifyRunDataChanged(workItemId)` auf.
3. `MainWindowViewModel.OnRunDataChanged(workItemId)` marshallt über `_dispatcherInvoke` auf den UI-Thread.
4. `RefreshActiveWorkItemsInBackground()` lädt die aktive WorkItemsList neu und verwendet weiter den bestehenden `_refreshGate` gegen überlappende Refreshes.
5. Die Kachel erhält neue `ActiveRunId`-, `LastHeartbeatUtc`- und `RunStatus`-Werte; der Converter zeigt dadurch zeitnah `Running`, `Waiting` oder `Ready`.

### Periodische Statusaktualisierung (Timer-Fallback, alle 5 Sekunden)

Ausgelöst durch `DispatcherTimer.Tick` im `MainWindowViewModel`, die unabhängig vom `RunningCountChanged`-Event läuft.

Beteiligte Komponenten:
- `MainWindowViewModel._updateTimer` — `DispatcherTimer` mit Intervall = 5 Sekunden
- `MainWindowViewModel.OnUpdateTimerTick` — Timer-Tick-Handler
- Gleiche Service-Kette wie oben (Event-Pfad ab Schritt 6)

Ablauf:
1. Timer löst zyklisch `Tick` auf dem UI-Thread aus (alle 5 Sekunden)
2. `MainWindowViewModel.OnUpdateTimerTick(object? sender, EventArgs e)` wird aufgerufen
3. `RefreshActiveWorkItemsInBackground()` wird per `SafeFireAndForget` aufgerufen
4. Weitere Schritte wie oben (ab Schritt 7 im Event-Pfad)

**Zweck des Fallback-Timers:** Die Event-Pfade aktualisieren Start, Stop und persistierte Laufstatuswechsel zeitnah. Diese Timer-basierte Aktualisierung fängt verbleibende Änderungen ohne Event ab:
- **Verpasster Statuswechsel:** Falls ein Event nicht verarbeitet wurde, wird der gespeicherte Laufstatus beim nächsten Timerlauf neu gelesen.
- **Heartbeat-Ablauf:** Status wechselt von `Running` zu `Ready`, wenn `LastHeartbeatUtc` älter als 5 Minuten wird (passiert automatisch, kein Event)
- **Routinerefresh:** Kontinuierliches Vorrücken von `LastHeartbeatUtc` wird erfasst
- **Live-Laufstatus:** Jeder Refresh befüllt `ActiveWorkItemPanelItem.LiveRunStatus` erneut aus `GetLiveRunStatus` — die Kachel folgt dem tatsächlichen Prozesszustand auch dann, wenn zwischenzeitlich weder `RunningCountChanged` noch `RunDataChanged` gefeuert wurde (siehe Abschnitt „Status-Synchronisation").

### Übergangsanimation bei Statuswechsel

Ausgelöst, wenn `ActiveWorkItemsList.ReplaceAll()` neue `ActiveWorkItemPanelItem`-Instanzen in die Collection einfügt und WPF die UI-Elemente neu rendert.

Beteiligte Komponenten:
- `ActiveTasksListControl.xaml` — `ItemsControl` mit Status-`TextBlock`, Attached Behavior `StatusTransitionAnimation.Status`
- `StatusTransitionAnimation` — Static class mit Attached Property und `PropertyChangedCallback`
- `StatusChangeDetection` — Merkt je `WorkItem.Id` den zuletzt beobachteten Status
- `AiExecutionStatusSymbolConverter` — Bindet an das Attached Property (der **Glyph** ist je Zustand konstant; der Volltext enthielte beim Pausiert-Status einen pro Refresh tickenden Countdown und würde die Animation dauerhaft re-triggern)
- `DoubleAnimation` — Opacity-Fade-Animation auf `UIElement.OpacityProperty`

Ablauf:
1. Nach einem Refresh (Event-Pfad oder Timer-Pfad) wird `ActiveWorkItemsList.ReplaceAll(items)` aufgerufen
2. WPF ItemsControl regeneriert die Item-Container; für jedes `ActiveWorkItemPanelItem` wird ein neuer Status-`TextBlock` erzeugt
3. Binding `{Binding ., Converter={StaticResource AiExecutionStatusSymbolConverter}}` wird ausgewertet
4. Der neue Wert wird in das Attached Property `StatusTransitionAnimation.Status` geschrieben
5. `StatusTransitionAnimation.OnStatusChanged()` Callback wird aufgerufen mit:
   - `d`: Ziel-Element (`TextBlock`)
   - `e.NewValue`: Neuer Status-Glyph (z. B. `"▶"`)
6. Callback prüft: Ist `d` ein `FrameworkElement` und ist `DataContext` eine `WorkItem` oder ein `ActiveWorkItemPanelItem`? Sonst abbrechen. (Die Erweiterung auf `ActiveWorkItemPanelItem` war nötig, weil der `DataContext` im Kachel-Template nie eine `WorkItem` ist — ohne sie feuerte die Animation dort faktisch nie.)
7. Callback registriert eine Unloaded-Bereinigung (nur beim ersten Mal), um die Erkennung aus dem Speicher zu entfernen, wenn das Element entladen wird
8. Callback fragt `StatusChangeDetection.HasChanged(id, newStatus)` ab (`id` = `WorkItem.Id` bzw. `ActiveWorkItemPanelItem.Id`):
   - **Erste Beobachtung** (Status noch nicht für diese `Id` gemerkt): `false` → keine Animation
   - **Gleicher Status wie zuletzt** (Routine-Refresh alle 5 s ohne echten Wechsel): `false` → keine Animation
   - **Neuer Status** (echter Wechsel, z. B. von `"✓"` zu `"▶"`): `true` → Animation wird ausgelöst
9. Bei `true` wird eine neue `DoubleAnimation` konstruiert:
   - `From = 0.3`, `To = 1.0` (Opacity-Fade)
   - `Duration = 250 ms` (kurz und unauffällig)
   - `EasingFunction = QuadraticEase` mit `EasingMode = EaseOut` (sanfte Beschleunigung)
10. Animation wird auf dem `TextBlock` mit `BeginAnimation(UIElement.OpacityProperty, animation)` gestartet
11. Visuelles Ergebnis: Status-Symbol fades von gedimmt (0.3) auf vollständige Opazität (1.0) — hebt den Wechsel dezent hervor
12. `AutomationProperties.Name` und `AutomationProperties.HelpText` bleiben während der Animation auslesbar und beeinflussen sie nicht

**Wichtig:** Die Erkennung ist `id`-gekeyted, nicht element-gekeyted. Dadurch wird sichergestellt, dass:
- Animation feuert nur bei echtem Statuswechsel der Aufgabe
- Routine-Refreshs alle 5 Sekunden (ohne Wechsel) triggern keine Animation
- Eine Aufgabe, die von der Liste entfernt und später wieder hinzugefügt wird, als neuer Eintrag erkannt wird (neue Baseline)

### Dashboard-Rendering (DashboardView.xaml)

Ablauf:
1. `DashboardViewModel.LoadAsync()` wird ausgelöst (z.B. via `LoadCommand`)
2. Bestehende Logik für Projekte, Recovery, Statistik-Zähler bleibt unverändert
3. Neue Zeile: `WorkItemService.GetActiveWorkItemsAsync()` wird aufgerufen
4. `ActiveWorkItemsList.ReplaceAll(items)` füllt die Collection
5. Dashboard bindet auf `ActiveWorkItemsList` mit demselben `ActiveTasksListControl` wie die Seitenleiste — mit eigener instanz-eigener `ListCollectionView`, eigener `ListMode`-Bindung (`DashboardViewModel.WorkItemListMode`) und den ansichtsspezifischen Modus-Buttons `DashboardWorkItemsMode:*`; das Control liegt in der Stern-Zeile des Dashboard-Grids innerhalb eines `ScrollViewer` (`VerticalScrollBarVisibility="Auto"`), sodass die unbegrenzte Liste bei mehr Einträgen als Fensterhöhe eingegrenzt wird und scrollt
6. Gleiche Kachel-Templates (`WorkItemsTileTemplate`/`WorkItemsTileContentTemplate`) wie in der Seitenleiste
7. Abschnitt ist immer sichtbar wenn auf Dashboard

### KI-Ausführungsstatus-Konvertierung

Beteiligte Komponenten:
- `AiExecutionStatusConverter : IValueConverter` — Konvertiert `WorkItem`/`ActiveWorkItemPanelItem` zum Status-Volltext (Tooltip/`HelpText` der Kachel)
- `AiExecutionStatusSymbolConverter : IValueConverter` — Konvertiert dieselbe Eingabe zum reinen Status-Glyph (sichtbarer Text der Kachel); in `App.xaml` registriert
- `AiExecutionStatusClassification` / `AiExecutionState` — gemeinsame, aus dem Volltext-Converter extrahierte Statusklassifikation (`Paused`, `PromptQueued`, `Running`, `Waiting`, `Ready`), damit Volltext und Glyph nicht divergieren
- `ActiveWorkItemPanelItem.LiveRunStatus` — Live-Substatus aus `IRunningAutomationStatusSource.GetLiveRunStatus` (siehe Abschnitt „Status-Synchronisation"); `null` bei der `WorkItem`-Entity-Variante und bei nicht laufendem Prozess
- Referenz: `WorkItemRecoveryService.HeartbeatTimeoutMinutes` (standardmäßig 5 Minuten)

Konvertierungs-Logik in `Convert()` (Volltext):
1. Input-Check: Ist Wert vom Typ `WorkItem` oder `ActiveWorkItemPanelItem`? Sonst `string.Empty` zurückgeben
2. Wenn `PausedUntilUtc` gesetzt ist und in der Zukunft liegt (über alle übrigen Stati hinweg):
   - Output: `"⏸ Pausiert (noch {hh\:mm\:ss})"`; ab einer Restzeit von ≥ 24 Stunden im Format `{d\.hh\:mm\:ss}`
3. Wenn für ein Panel-Item ein geplanter Prompt existiert:
   - Output: `"⏳ Prompt in Wartestellung"`
4. Wenn `LiveRunStatus` gesetzt ist (nur `ActiveWorkItemPanelItem`; ein gehandelter Prozess läuft nachweislich):
   - Bei `LiveRunStatus == WorkItemRunStatus.WaitingForInput`: Output `"⏸ Wartet"`
   - Sonst: Output `"▶ Läuft"`
   - Der Zweig wirkt nur aufwärts (nie `Ready`) und steht vor der Auswertung der persistierten Laufdaten — er verhindert, dass die Kachel bei laufendem Prozess fälschlich `"✓ Bereit"` anzeigt, wenn die Laufdaten fehlen oder veraltet sind (Issue 342).
5. Wenn `ExecutionStatus != Active`:
   - Output: `"✓ Bereit"`
6. Wenn `ActiveRunId != null` UND `LastHeartbeatUtc != null` UND `(Jetzt - LastHeartbeatUtc) < 5 Minuten`:
   - Bei `RunStatus == WorkItemRunStatus.WaitingForInput`: Output `"⏸ Wartet"`
   - Sonst: Output `"▶ Läuft"`
7. Wenn `Status == WorkItemStatus.Waiting`:
   - Output: `"⏸ Wartet"`
8. Sonst (Default):
   - Output: `"✓ Bereit"`
9. `ConvertBack()` ist nicht implementiert (Converter ist One-Way)

Der Pausiert-Zweig steht bewusst vor allen übrigen Anzeigen: Eine aktive Pause überlagert den Laufzeitstatus — die Kachel zeigt das `⏸`-Glyph statt `Running` oder `Prompt in Wartestellung`; der Countdown-Volltext bleibt im Tooltip/`HelpText`. `PausedUntilUtc` wird aus `WorkItem` übernommen bzw. über `ActiveWorkItemPanelItem.PausedUntilUtc` (gemappt in `MainWindowViewModel.MapActiveWorkItemPanelItem`) bereitgestellt; das abgeleitete `ActiveWorkItemPanelItem.IsPaused` steuert zusätzlich die Kachel-Abblendung (`Opacity = 0.55` per `DataTrigger` in `ActiveTasksListControl.xaml`). Der Countdown tickt ohne eigenen Timer, weil der 5-Sekunden-Refresh die Panel-Items neu erzeugt.

Der `AiExecutionStatusSymbolConverter` mappt denselben `AiExecutionState` auf die Glyphen `⏸` (Pausiert), `⏳` (PromptQueued), `▶` (Running), `⏸` (Wartet) und `✓` (Bereit); der sichtbare `Text` des Status-`TextBlock` enthält damit nur das Symbol, während `ToolTip` und `AutomationProperties.HelpText` weiterhin den Volltext des `AiExecutionStatusConverter` liefern.

### Navigation zu Aufgabendetail aus aktiver Aufgabe

Ausgelöst durch Klick auf die Aufgabenkachel (die gesamte Kachel ist ein `Button`).

Beteiligte Komponenten:
- `WorkItemsTileTemplate` in `ActiveTasksListControl.xaml` — vollflächiger `Button` mit `Command="{Binding NavigateCommand, RelativeSource={RelativeSource AncestorType=UserControl}}"` und `CommandParameter="{Binding Id}"`; der To-do-Button innerhalb der Kachel bleibt eigenständig klickbar (sein Click-Handling leitet den Klick nicht an den äußeren Button weiter; `OpenTodosButtonClick` setzt zusätzlich `e.Handled = true`)
- `NavigateToWorkItemCommand` des jeweiligen ViewModels — `RelayCommand<Guid>` (`MainWindowViewModel` bzw. `DashboardViewModel`)
- `MainWindowViewModel.NavigateToWorkItem(Guid workItemId)` — Erstellt `TaskDetailViewModel`

Ablauf:
1. Benutzer klickt auf die Aufgabenkachel
2. `NavigateToWorkItemCommand.Execute(workItemId)` wird aufgerufen
3. `NavigateToWorkItem(workItemId)` wird ausgeführt:
   - Neue `TaskDetailViewModel`-Instanz wird aus DI-Container erstellt: `_serviceProvider.GetRequiredService<TaskDetailViewModel>()`
   - `TaskDetailViewModel.BackAction = NavigateToDashboard` wird gesetzt
   - `TaskDetailViewModel.DetailTitleChangeAction` wird gesetzt und aktualisiert den Fenstertitel nur, solange diese Detailansicht noch aktiv ist
   - `MainWindowViewModel.Title` wird zunächst auf `Softwareschmiede – WorkItem` gesetzt
   - `MainWindowViewModel.CurrentView = viewModel` wird gesetzt → navigiert zu `TaskDetailView`
   - `TaskDetailViewModel.WorkItemId = workItemId` wird gesetzt (triggert `LoadAsync()`)
4. Nach dem Laden meldet `TaskDetailViewModel` den Aufgabentitel; `MainWindowViewModel.Title` wird auf `Softwareschmiede – {Aufgabentitel}` gesetzt
5. `IsDashboardVisible` wird neu berechnet (Wert ändert sich zu `false`, wenn zuvor das Dashboard aktiv war)
6. Seitenleisten-Sektion wird durch Visibility-Binding eingeblendet (sofern die Navigation aufgeklappt ist — bei eingeklappter 48-px-Leiste bleibt die Liste ausgeblendet)

## To-Do-Listen-Verwaltung

### Aufgabe laden und To-Dos laden

Beteiligte Komponenten:
- `TaskDetailViewModel.LoadAsync()` — Lädt Aufgabe inklusive `Todos`-Navigation
- `WorkItemService.GetDetailAsync()` — Ruft `.Include(a => a.Todos)` auf
- `TodoService` — CRUD-Operationen für To-Dos
- `TaskDetailViewModel.Todos` — ObservableCollection<TodoViewModel> für Bindung

Ablauf:
1. `TaskDetailViewModel.LoadAsync()` wird aufgerufen
2. `WorkItemService.GetDetailAsync(workItemId)` wird aufgerufen mit `.Include(a => a.Todos)`
3. Alle `Todo`-Entitäten der Aufgabe werden mitgeladen
4. Für jedes `Todo` wird ein neues `TodoViewModel` erstellt
5. `TaskDetailViewModel.Todos.ReplaceAll(todoViewModels)` befüllt die Collection
6. `OffeneTodoCount` wird berechnet (Anzahl der To-Dos mit `CompletedAt == null`)

### Neues To-Do erstellen

Ausgelöst durch Eingabe von Text in das Eingabefeld und Klick auf „Hinzufügen" oder Enter-Taste in `TodoListView`.

Beteiligte Komponenten:
- `TodoListView.xaml` — TextBox und Button „Hinzufügen"
- `TaskDetailViewModel.AddTodoCommand` — Command zum Erstellen
- `TodoService.CreateTodoAsync` — Speichert neues To-Do in der Datenbank

Ablauf:
1. Benutzer gibt Text in TextBox ein
2. Benutzer klickt Button „Hinzufügen" oder drückt Enter
3. `AddTodoCommand.Execute()` wird aufgerufen
4. Validierung: Text darf nicht leer sein; sonst Abbruch mit `ErrorMessage`
5. `TodoService.CreateTodoAsync(workItemId, description, ct)` wird aufgerufen
6. Neue `Todo`-Entität wird erstellt mit `Id`, `WorkItemId`, `Description`, `CreatedAt`
7. `Todo` wird in `DbContext.Todos` hinzugefügt und in die Datenbank gespeichert
8. Zurückgegebene `Todo` wird in ein neues `TodoViewModel` konvertiert
9. `TaskDetailViewModel.Todos.Add(todoViewModel)` wird aufgerufen
10. `OffeneTodoCount` wird erhöht
11. Eingabefeld wird geleert und der Focus bleibt zum schnellen Hinzufügen weiterer To-Dos
12. Ribbon-Badge wird aktualisiert

### To-Do als erledigt markieren (abhaken)

Ausgelöst durch Klick auf die Checkbox neben einem To-Do-Eintrag.

Beteiligte Komponenten:
- `TodoListView.xaml` — CheckBox mit 2-Way-Binding zu `TodoViewModel.IsCompleted`
- `TodoViewModel.IsCompleted` — Read-only computed Property (abgeleitet aus `Todo.CompletedAt != null`)
- `TaskDetailViewModel.TodoAlsErledeltMarkierenCommand` — Command mit Parameter `TodoViewModel.Id`
- `TodoService.MarkTodoAsCompletedAsync` — Setzt `CompletedAt = DateTime.UtcNow` in der Datenbank

Ablauf:
1. Benutzer klickt Checkbox neben To-Do
2. Das Checkbox-Binding versucht, `TodoViewModel.IsCompleted` zu setzen (2-Way-Binding)
3. Da `IsCompleted` read-only ist, wird stattdessen ein Command-Handler ausgelöst:
   - `TodoAlsErledeltMarkierenCommand` mit `CommandParameter={Binding Id}`
4. `TodoAlsErledeltMarkierenCommand.Execute(todoId)` wird aufgerufen
5. `TodoService.MarkTodoAsCompletedAsync(todoId, ct)` wird aufgerufen
6. Das `Todo` wird geladen, `CompletedAt` wird auf `DateTime.UtcNow` gesetzt und in der Datenbank gespeichert
7. In der lokalen `TodoViewModel` wird die `PropertyChanged`-Notification ausgelöst
8. UI zeigt durchgestrichenen Text und reduzierte Opazität für das erledigte To-Do
9. `OffeneTodoCount` wird dekrementiert
10. Ribbon-Badge wird aktualisiert

### To-Do löschen

Ausgelöst durch Klick auf den „Löschen"-Button neben einem To-Do-Eintrag.

Beteiligte Komponenten:
- `TodoListView.xaml` — Button mit Command `TodoDeleteCommand`
- `TaskDetailViewModel.TodoDeleteCommand` — Command mit Parameter `TodoViewModel.Id`
- `TodoService.DeleteTodoAsync` — Löscht das To-Do aus der Datenbank

Ablauf:
1. Benutzer klickt Löschen-Button
2. `TodoDeleteCommand.Execute(todoId)` wird aufgerufen
3. `TodoService.DeleteTodoAsync(todoId, ct)` wird aufgerufen
4. Das `Todo` wird aus der Datenbank gelöscht
5. `TaskDetailViewModel.Todos.Remove(todoViewModel)` entfernt das Item aus der Collection
6. Falls das gelöschte To-Do offen war (nicht erledigt): `OffeneTodoCount` wird dekrementiert
7. Ribbon-Badge wird aktualisiert

### Aufgabenabschluss mit To-Do-Validierung

Ausgelöst durch Klick auf „Beenden" im Ribbon (nur aktiv wenn Status ∈ {Started, Waiting}).

Beteiligte Komponenten:
- `TaskDetailViewModel.CompleteWorkItemCommand` — RelayCommand
- `TaskDetailViewModel.CompleteWorkItemAsync()` — Orchestriert Validierung und Service-Aufruf
- `WorkItemService.CanCompleteTaskAsync()` — Prüft, ob offene To-Dos vorhanden sind
- `DevelopmentProcessService.CompleteAsync()` — Einheitlicher Abschluss-Pass unter der `ScmTaskCoordinator`-Aufgabensperre (CLI-Stopp → Prompt-Abbruch → To-do-Prüfung → Klon-Löschung → Status `Completed` → Protokoll)

Ablauf:
1. Benutzer klickt „Beenden" Button im Ribbon
2. `CompleteWorkItemCommand.Execute()` wird aufgerufen
3. `CompleteWorkItemAsync()` wird ausgeführt
4. `WorkItemService.CanCompleteTaskAsync(workItemId, ct)` wird aufgerufen
5. Service lädt alle offenen To-Dos (mit `CompletedAt == null`):
   - Falls offene To-Dos existieren: Methode gibt `false` zurück
   - Falls keine offenen To-Dos: Methode gibt `true` zurück
6. Falls `CanCompleteTaskAsync()` `false` zurückgibt:
   - `ErrorMessage` wird gesetzt: „Diese Aufgabe kann nicht beendet werden, solange noch {count} offene To-Do(s) vorhanden sind."
   - `CompleteWorkItemCommand` wird blockiert und die Aufgabe wird nicht beendet
7. Falls `CanCompleteTaskAsync()` `true` zurückgibt:
   - `DevelopmentProcessService.CompleteAsync()` wird aufgerufen
   - Status wird auf `Completed` gesetzt
   - Aufgabe wird in der Datenbank aktualisiert
   - UI zeigt ggf. die Diff-Ansicht

## Fehlerbehandlung

| Situation | Verhalten |
|-----------|-----------|
| Speichern mit leerem Titel | „Speichern"-Button ist disabled; kein Service-Aufruf |
| Speichern während CLI läuft | „Speichern"-Button ist disabled (`SaveCan` prüft `!IsCliRunning`) |
| Löschen im Status Beendet/Archiviert | „Löschen"-Button ist disabled (`DeleteCan` prüft Status) |
| Löschen während CLI läuft | „Löschen"-Button ist disabled (`DeleteCan` prüft `!IsCliRunning`) |
| Dialog-Bestätigung abgebrochen | Aufgabe bleibt unverändert; Dialog wird geschlossen |
| Delete-Service wirft Exception | `ErrorMessage` zeigt Exception-Message; Aufgabe bleibt erhalten |
| CLI-Prozess startet nicht | Exception in `StartCliAsync`; `ErrorMessage` in ViewModel gesetzt |
| `SetParent` schlägt fehl | CLI-Fenster bleibt eigenständig; kein Absturz der Anwendung |
| Prozess beendet sich unexpected | `Process.Exited`-Event; `IsCliRunning = false`; Heartbeat bleibt als letzter Wert |
| Heartbeat > 5 Min, kein Prozess | Recovery-Kandidat; Banner auf Dashboard |
| Start/CLI-Neustart/Recovery bei aktiver Pause | `InvalidOperationException` („Die Aufgabe ist bis … pausiert." / „Wiederherstellung nicht möglich, die Aufgabe ist bis … pausiert."); Recovery-Ablehnung wird mit `TaskRecoveryRejected ReasonCode=Paused` geloggt; in der UI sind die betreffenden Buttons deaktiviert |
| Pause-Dialog mit Zeitpunkt in Vergangenheit oder ungültiger Eingabe | `CanConfirm == false`, `ValidationError`-Text im Dialog; zusätzlich wirft `WorkItemService.SetPauseAsync` `InvalidOperationException` als Service-Layer-Absicherung |
| `SetPauseAsync` auf Status `Completed`/`Archived` | `InvalidOperationException`; der Ribbon-Button ist in diesen Fällen ausgeblendet (`CanPause`) |
| Rate-Limit-Marker ohne gültigen Zeitstempel oder ohne `AiPluginPrefix` | Nur `RateLimit`-Protokolleintrag; kein persistiertes Plugin-Limit, keine Pause |
| Session-Limit-Zeitpunkt liegt in der Vergangenheit | Wert wird als `AppSetting` persistiert, löst aber keine Pause aus |
| `AiPluginLimitService` in Scope nicht registriert | `CliOutputLogWriter` löst via `GetService` auf — fehlertolerant, nur der `RateLimit`-Eintrag wird geschrieben |
| Zweiter CLI-Start für gleiche Aufgabe | `AiExecutionService` gibt vorhandenes Handle zurück (kein doppelter Start) und feuert `CliRunActive` — `CliProcessManager` stellt die Laufdaten über `EnsureRunDataAsync` sicher |
| „CLI stoppen" beendet den Prozess nicht | `TaskDetailViewModel.StopCliAsync` setzt `ErrorMessage` („Der CLI-Prozess konnte nicht beendet werden und läuft weiter. Bitte erneut versuchen."), lässt Laufdaten, `IsCliRunning` und Session-Anbindung bestehen — `EndActiveRunAsync` wird nicht aufgerufen; der Button bleibt erneut auslösbar |
| Laufdaten fehlen/verfallen bei laufendem Prozess (Wiederverwendung ohne `Started`-Ereignis, verschluckter Persistenzfehler, Heartbeat-Ausfall) | Kachel zeigt über den `LiveRunStatus`-Zweig sofort `▶ Läuft`/`⏸ Wartet`; `CliProcessManager.EnsureRunDataAsync` → `WorkItemService.EnsureActiveRunAsync` stellt die Laufdaten ereignisgetrieben (`CliRunActive`, `RuntimeStatusChanged`, Heartbeat-Tick) oder spätestens im 30-s-Abgleich wieder her |
| Sicherstellen-/Setzen-Save konkurriert mit Beenden-Save | `WorkItemService.RunGates` serialisiert alle Laufdaten-Mutationen pro Aufgabe prozessweit; `runningGuard` (erneute `IsRunning`-Prüfung in der Sperre) verhindert Phantom-Läufe, `runStatusProvider` (Auswertung in der Sperre) verhindert Stale-Writes |
| Timer-/Subscription-Anlage parallel aus Event-, Heartbeat- und Abgleichpfaden bzw. nach `CliProcessManager.Dispose` | `_lifecycleLock` serialisiert alle mutierenden Zugriffe auf `_heartbeatTimers`/`_updateSemaphores`/`_runtimeStatusSubscriptions`; `_disposed` blockt verspätete Anlagepfade — kein dauerhaft tickender verwaister Heartbeat, keine nicht abmeldbare Subscription |
| Abgleich-Durchlauf dauert länger als 30 s | `AbgleichTickAsync` überspringt überlappende Ticks per `Interlocked`-Guard `_reconcileRunning` |
| Fehler innerhalb des `Process.Exited`-Handlers (z. B. Dispose-Fehler) | `AiExecutionService.HandleExitedCoreAsync` fängt den gesamten Handler-Body ab und loggt; Anwendung stürzt nicht ab (Details: [Stabilität & Fehlerbehandlung](../stabilitaet/index.md)) |
| Überlappende Heartbeat-Ticks derselben Aufgabe | `CliProcessManager` serialisiert pro Aufgabe über ein eigenes `SemaphoreSlim`; Heartbeats anderer Aufgaben bleiben unbeeinflusst |
| Event-Handler wird aus dem `Process.Exited`-Hintergrund-Thread ausgelöst | `MainWindowViewModel.OnRunningCountChanged` marshallt via `_dispatcherInvoke` auf den UI-Thread; kein Zugriff auf UI-Elements ohne Marshalling |
| Überlappende Event- und Timer-Aktualisierungen | `SemaphoreSlim(1,1)` in `RefreshActiveWorkItemsAsync()` mit `WaitAsync(0)` (non-blocking) überspringt neue Anfragen während eine Aktualisierung läuft — keine DbContext-Konflikte, aber auch keine "schwebenden" Anfragen-Queue |
| DispatcherTimer läuft weiter, obwohl Fenster geschlossen | `MainWindowViewModel.Dispose()` wird in `MainWindow.OnClosed` aufgerufen; Timer wird gestoppt und Event-Handler abgemeldet — wichtig für App-Lifecycle |
| Statuserkennung speichert Einträge ohne Limit | Pro aktiver Aufgabe wird ein Eintrag in `StatusChangeDetection._lastStatus` erstellt; maximal ~20 gleichzeitig aktive Aufgaben; Speicher-Overhead ist vernachlässigbar; Einträge werden nicht bereinigt, aber Speicher wird bei App-Shutdown freigegeben |
| Fehlender/ungültiger gespeicherter WorkItemsListn-Modus | `WorkItemListModeService` fällt auf `Datum` zurück (`Enum.TryParse` + `Enum.IsDefined`) — kein Fehler, kein Crash |
| Persistenz-Fehler beim Modus-Wechsel | `SafeFireAndForget` loggt den Fehler; der Live-Modus bleibt wirksam — die Umschaltung selbst ist nicht vom Schreibzugriff abhängig |
| Wiederherstellungs-Ladevorgang vs. Benutzerumschaltung | Race-Guard `_changed` in `WorkItemListModeBinding` (vor und nach dem `await` geprüft) verwirft den geladenen Wert, wenn der Anwender inzwischen selbst umgeschaltet hat |
| Modus-Laden/-Speichern parallel zum 5-s-Aufgaben-Refresh | `WorkItemListModeService` arbeitet in eigenem DI-Scope pro Operation — kein gemeinsamer `DbContext`, keine EF-Core-Nebenläufigkeitsfehler |
