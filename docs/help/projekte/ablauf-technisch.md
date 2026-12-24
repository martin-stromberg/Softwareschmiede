← [Zurück zur Übersicht](index.md)

# Projekte — Technischer Ablauf

## Übersicht

Die Projektdetailansicht ist das zentrale UI-Element für die Projektverwaltung. Sie wird durch `ProjectDetailViewModel` gesteuert und zeigt über WPF-MVVM-Binding ein Ribbon-Menü, zwei Kacheln (Projekt und Aufgaben) sowie ein Filter-Overlay. Der Ablauf folgt dem MVVM-Muster: Benutzerinteraktion → ViewModel-Command → Service-Aufruf → Datenbankoperation.

## Ablauf

### 1. Projektdetailansicht öffnen

**Auslöser:** Benutzer klickt auf ein Projekt im Dashboard oder öffnet ein neues Projekt über „Neu".

Beteiligte Komponenten:
- `ProjectListViewModel.SelectProjectCommand` — löst Navigation aus
- `MainWindowViewModel` — wechselt zur Detailansicht
- `ProjectDetailView.xaml` — wird angezeigt
- `ProjectDetailViewModel` — wird instantiiert

**Flow:**
1. `ProjectListViewModel.SelectProjectCommand` wird ausgelöst mit Projekt-ID
2. `MainWindowViewModel` empfängt Navigation und setzt `CurrentViewModel` auf `ProjectDetailViewModel`
3. `ProjectDetailView.xaml` wird geladen und mit `ProjectDetailViewModel` gebunden
4. Setter `ProjectDetailViewModel.ProjectId` wird gesetzt
5. Setter ruft `LoadAsync` auf → siehe Schritt „Projekt laden"

### 2. Projekt laden

**Auslöser:** `ProjectId` wird gesetzt (z.B. beim Öffnen der Ansicht oder bei Neuladen).

Beteiligte Komponenten:
- `ProjectDetailViewModel.LoadAsync` — Ladelogik
- `ProjectService.GetDetailAsync` — lädt Projektdaten
- `WorkItemService.GetByProjektAsync` — lädt Aufgaben
- `ProjectDetailView.xaml` — zeigt Daten an

**Flow:**
1. `IsLoading` wird auf `true` gesetzt → UI zeigt Ladesymbol
2. `ProjectService.GetDetailAsync(_projectId, ct)` wird aufgerufen
3. `Project` wird gesetzt (Property triggert UI-Update)
4. `ProjectName` und `ProjectDescription` werden aus Projekt kopiert (für Bearbeitung)
5. `WorkItemService.GetByProjektAsync(_projectId, ct)` wird aufgerufen
6. `WorkItems`-Collection wird geleert und mit neuen Aufgaben gefüllt (ObservableCollection triggert UI-Update)
7. `SelectedRepository` wird auf erstes Repository gesetzt (falls vorhanden)
8. `IsLoading` wird auf `false` gesetzt → UI zeigt Inhalte

**Fehlerbehandlung:**
- Bei `OperationCanceledException`: Exception wird weitergeleitet (CancellationToken wurde abgebrochen)
- Bei `Exception`: `ErrorMessage` wird gesetzt, `IsLoading` auf `false`

### 3. Projekt speichern (Anlage oder Bearbeitung)

**Auslöser:** Benutzer klickt „Speichern"-Button in Ribbon-Menü (Gruppe „Projekt").

Beteiligte Komponenten:
- `ProjectDetailViewModel.SaveCommand` — Command wird ausgelöst
- `ProjectDetailViewModel.SaveProjectAsync` — Speicherlogik
- `ProjectService.CreateAsync` oder `UpdateAsync` — Datenbankoperation
- `ProjectDetailView.xaml` — zeigt Bearbeitungsfelder

**Flow (Anlage, `_projectId == Guid.Empty`):**
1. `ProjectName.Trim()` wird validiert (nicht leer)
2. `ProjectService.CreateAsync(ProjectName, ProjectDescription, ct)` wird aufgerufen
3. Neues Projekt wird in DB angelegt mit Status „Neu"
4. `_projectId` wird auf neue Projekt-ID gesetzt
5. `RefreshProjectListCallback?.Invoke()` wird aufgerufen → ProjectListViewModel lädt Projektliste neu

**Flow (Bearbeitung, `_projectId != Guid.Empty`):**
1. `ProjectName.Trim()` wird validiert (nicht leer)
2. `ProjectService.UpdateAsync(_projectId, ProjectName, ProjectDescription, ct)` wird aufgerufen
3. Projekt wird in DB aktualisiert
4. `LoadAsync` wird aufgerufen → Projekt wird neu geladen und UI aktualisiert

**Fehlerbehandlung:**
- Bei `OperationCanceledException`: Exception wird weitergeleitet
- Bei `Exception`: `ErrorMessage` wird gesetzt, Speicheroperation bricht ab

### 4. Projekt löschen

**Auslöser:** Benutzer klickt „Löschen"-Button in Ribbon-Menü (Gruppe „Projekt").

Beteiligte Komponenten:
- `ProjectDetailViewModel.DeleteCommand` — Command wird ausgelöst
- `ProjectDetailViewModel.DeleteProjectAsync` — Löschlogik
- `ProjectDetailViewModel.ConfirmDialog` — Bestätigungsdialog (MessageBox)
- `ProjectService.DeleteAsync` — Datenbankoperation
- `ProjectListViewModel` — wird durch Callback benachrichtigt

**Flow:**
1. `ConfirmDialog()` wird aufgerufen → `MessageBox.Show(...)` wird angezeigt
   - Benutzer klickt „Yes": `true` wird zurückgegeben
   - Benutzer klickt „No": `false` wird zurückgegeben, Flow bricht ab
2. `ProjectService.DeleteAsync(_projectId, ct)` wird aufgerufen
3. Projekt wird aus DB gelöscht (Cascade: alle zugeordneten Aufgaben werden auch gelöscht)
4. `RefreshProjectListCallback?.Invoke()` wird aufgerufen → ProjectListViewModel lädt Projektliste neu
5. `BackAction?.Invoke()` wird aufgerufen → Navigation zur Projektübersicht

**Fehlerbehandlung:**
- Bei `OperationCanceledException`: Exception wird weitergeleitet
- Bei `Exception`: `ErrorMessage` wird gesetzt, Löschoperation bricht ab

### 5. Repository zuweisen

**Auslöser:** Benutzer klickt „Zuweisen"-Button in Ribbon-Menü (Gruppe „Repository").

Beteiligte Komponenten:
- `ProjectDetailViewModel.AssignRepositoryCommand` — Command wird ausgelöst
- `ProjectDetailViewModel.RepositoryZuweisenAsync` — Dialog-Logik
- `RepositoryAssignViewModel` — Dialog-ViewModel mit Plugin-Management
- `RepositoryAssignDialog.xaml` — Dialog-Window mit ComboBox und Hilfe-Panel
- `IPluginManager` — lädt verfügbare SCM-Plugins
- `ProjectService.AddRepositoryAsync` — Datenbankoperation
- `ProjectService.GetAllRepositoriesAsync` — lädt verfügbare Repositories

**Flow (Dialog-Öffnung und Plugin-Laden):**
1. `RepositoryAssignViewModel` wird instantiiert mit `IPluginManager` injiziert
2. `RepositoryAssignViewModel.LoadAsync` wird aufgerufen
   - `IPluginManager.GetSourceCodeManagementPlugins()` wird aufgerufen
   - Verfügbare SCM-Plugins werden in `AvailableScmPlugins`-Collection geladen
   - `HasScmPlugins = (AvailableScmPlugins.Count > 0)` wird gesetzt
3. `RepositoryAssignDialog` (Window) wird erstellt und mit ViewModel gebunden
4. Dialog wird modal angezeigt mit `ShowDialog()`
5. **Szenario A — Plugins vorhanden** (`HasScmPlugins == true`):
   - ComboBox zeigt verfügbare Plugins (Namen via `DisplayMemberPath="PluginName"`)
   - ListBox ist initially leer (wartet auf Plugin-Auswahl)
   - Hilfe-Panel ist ausgeblendet
6. **Szenario B — Keine Plugins** (`HasScmPlugins == false`):
   - ComboBox ist ausgeblendet
   - ListBox ist ausgeblendet
   - Hilfe-Panel wird angezeigt mit Text „Keine SCM-Plugins installiert…"
   - Dialog-Eingaben sind deaktiviert; Benutzer kann nur abbrechen

**Flow (Plugin-Auswahl und Repository-Filterung):**
1. Benutzer wählt Plugin aus ComboBox aus → `SelectedScmPlugin` wird gesetzt
2. PropertyChanged-Handler triggert `ReloadRepositoriesForSelectedPlugin()` (Fire-and-Forget)
3. `ReloadRepositoriesForSelectedPlugin()` wird asynchron ausgeführt:
   - `IsLoading = true` wird gesetzt
   - `ProjectService.GetAllRepositoriesAsync(ct)` wird aufgerufen (lädt alle Repositories)
   - Repositories werden gefiltert: `.Where(r => r.PluginType == SelectedScmPlugin.PluginType.ToString())`
   - Gefilterte Repositories werden sortiert: `.OrderBy(r => r.RepositoryName)`
   - `AvailableRepositories` wird mit gefilterten Repositories gefüllt
   - `SelectedRepository` wird auf `null` zurückgesetzt
   - `IsLoading = false` wird gesetzt
4. ListBox wird mit gefilterten Repositories aktualisiert (ObservableCollection triggert UI-Update)
5. Benutzer wählt ein Repository aus (`SelectedRepository` wird gesetzt)

**Flow (Bestätigung und Speicherung):**
1. Benutzer klickt „Zuweisen"-Button oder „Abbrechen"
2. Dialog schließt sich:
   - Bei „Zuweisen": `ShowDialog()` gibt `true` zurück
   - Bei „Abbrechen": `ShowDialog()` gibt `null` oder `false` zurück
3. Bei erfolgreichem „Zuweisen":
   - `ProjectService.AddRepositoryAsync(_projectId, repo.PluginType, repo.RepositoryUrl, repo.RepositoryName, ct)` wird aufgerufen
   - Repository wird dem Projekt zugeordnet
   - `LoadAsync` wird aufgerufen → Projekt wird neu geladen mit neuen Repositories
4. Bei „Abbrechen": Dialog schließt sich, nichts wird geändert

**Fehlerbehandlung:**
- Bei `OperationCanceledException`: Exception wird weitergeleitet
- Bei Exception in `ReloadRepositoriesForSelectedPlugin()`: `Logger.LogError()` wird aufgerufen, `AvailableRepositories` wird geleert, UI bleibt responsive
- Bei Exception in `LoadAsync()` (Plugin-Laden): `Logger.LogError()` wird aufgerufen, `AvailableScmPlugins` bleibt leer, `HasScmPlugins = false`

### 6. Repository öffnen

**Auslöser:** Benutzer klickt „Öffnen"-Button in Ribbon-Menü (Gruppe „Repository").

Beteiligte Komponenten:
- `ProjectDetailViewModel.OpenRepositoryCommand` — Command wird ausgelöst
- `ProjectDetailViewModel.OpenRepository` — Browser-Start-Logik
- `System.Diagnostics.Process.Start` — Windows Shell-Befehl
- `SelectedRepository.RepositoryUrl` — URL aus Repository-Konfiguration

**Flow:**
1. `SelectedRepository` wird überprüft (nicht null)
2. `SelectedRepository.RepositoryUrl` wird gelesen
3. `Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true })` wird aufgerufen
4. Windows Shell öffnet die URL im Standard-Webbrowser

**Fehlerbehandlung:**
- Bei ungültigem URL-Format: nichts wird geöffnet
- Bei `OperationCanceledException`: Exception wird weitergeleitet
- Bei `Exception`: `ErrorMessage` wird gesetzt

### 7. Aufgabe erstellen

**Auslöser:** Benutzer klickt „Neu"-Button in Ribbon-Menü (Gruppe „Aufgaben").

Beteiligte Komponenten:
- `ProjectDetailViewModel.CreateWorkItemCommand` — Command wird ausgelöst
- `ProjectDetailViewModel.CreateWorkItemAsync` — Aufgaben-Erstellungslogik
- `WorkItemService.CreateAsync` — Datenbankoperation
- `TaskDetailViewModel` — wird instantiiert für die Detailansicht
- `ProjectDetailView.xaml` — zeigt neue Aufgabe in Kachel an

**Flow:**
1. `WorkItemService.CreateAsync(_projectId, "Neue WorkItem", "", null, ct)` wird aufgerufen
2. Neue Aufgabe wird in DB angelegt mit Status „Neu" und leerem Titel
3. Neue `WorkItem` wird in `WorkItems`-Collection hinzugefügt (ObservableCollection triggert UI-Update)
4. `TaskDetailViewModel` wird instantiiert
5. `TaskDetailViewModel.WorkItemId` wird auf neue Aufgaben-ID gesetzt
6. `SelectedTaskViewModel` wird gesetzt (UI zeigt Aufgabendetail-Ansicht neben Kacheln)

**Fehlerbehandlung:**
- Bei `OperationCanceledException`: Exception wird weitergeleitet
- Bei `Exception`: `ErrorMessage` wird gesetzt, Aufgabenerstellung bricht ab

### 8. Filter-Overlay öffnen/schließen

**Auslöser:** Benutzer klickt „Filter"-Button in Ribbon-Menü (Gruppe „Aufgaben").

Beteiligte Komponenten:
- `ProjectDetailViewModel.FilterCommand` — Command wird ausgelöst
- `ProjectDetailViewModel.IsFilterOverlayVisible` — Sichtbarkeitsflag
- `ProjectDetailView.xaml` — zeigt/verbirgt Overlay-Panel durch Binding

**Flow:**
1. `FilterCommand` wird ausgelöst (RelayCommand, keine async-Operation)
2. `IsFilterOverlayVisible` wird umgeschaltet (Toggle: `!IsFilterOverlayVisible`)
3. UI aktualisiert sich sofort durch Binding (Visibility Converter: `BoolToVisibilityConverter`)
4. Overlay-Panel wird angezeigt oder ausgeblendet

### 9. Aufgabenfilter setzen

**Auslöser:** Benutzer klickt Radio-Button im Filter-Overlay-Panel.

Beteiligte Komponenten:
- `ProjectDetailViewModel.WorkItemsFilter` — Enum-Property
- `ProjectDetailView.xaml` — enthält Radio-Buttons mit EnumToBoolConverter
- Aufgaben-Kachel — wird durch Filter gefiltert (wenn implementiert)

**Flow:**
1. Radio-Button wird gekickt (z.B. „Alle", „Aktiv", „Archiviert")
2. `WorkItemsFilter`-Property wird gesetzt auf entsprechenden Enum-Wert (`WorkItemFilterType.All`, `WorkItemFilterType.Active`, `WorkItemFilterType.Archived`)
3. UI aktualisiert sich (wenn Filter-Logik in XAML oder ViewModel implementiert ist)

> **Hinweis:** Der aktuelle Code lädt alle Aufgaben und speichert nur den Filter-Wert. Die Filterung der UI-Liste ist manuell zu implementieren (z.B. über `CollectionViewSource` oder in-code Filtering).

### 10. Aufgabe in Detailansicht öffnen

**Auslöser:** Benutzer doppelklickt auf Aufgabe in der Aufgaben-Kachel.

Beteiligte Komponenten:
- `ProjectDetailView.xaml.cs.WorkItemDoubleClick` — Event-Handler
- `ProjectDetailViewModel.OpenWorkItemCommand` — Command wird ausgelöst mit Aufgaben-ID
- `TaskDetailViewModel` — wird instantiiert
- `SelectedTaskViewModel` — wird gesetzt

**Flow:**
1. `WorkItemDoubleClick` Event wird ausgelöst (Event-Setter in ListBoxItem-Style)
2. Event-Handler extrahiert `workItem.Id` aus DataContext
3. `OpenWorkItemCommand.Execute(workItem.Id)` wird aufgerufen
4. `TaskDetailViewModel` wird instantiiert
5. `TaskDetailViewModel.WorkItemId` wird auf aufgaben-ID gesetzt
6. `SelectedTaskViewModel` wird gesetzt (UI zeigt Aufgabendetail-Ansicht)

### 11. Projektübersicht laden (mit Repository-Suggestions)

**Auslöser:** Benutzer öffnet die Projektübersichtsseite (`ProjectListView`).

Beteiligte Komponenten:
- `ProjectListView.xaml` — UI mit Projektkacheln und Suggestions-Panel
- `ProjectListViewModel.LoadCommand` — wird via `Loaded`-Event ausgelöst
- `ProjectListViewModel.LoadAsync` — Ladelogik
- `ProjectService.GetAllAsync` — lädt alle Projekte
- `ProjectService.GetUnassignedRepositoriesAsync` — lädt unzugeordnete Repositories
- `UnassignedRepositories`-Collection — hält Suggestions für UI
- `UnassignedRepositoriesConverter` — formatiert Datumsangaben

**Flow:**
1. `ProjectListView` wird geladen; `Loaded`-Event wird ausgelöst
2. `LoadCommand` wird ausgelöst (RelayCommand)
3. `LoadAsync()` wird asynchron ausgeführt:
   - `IsLoading = true` wird gesetzt → UI zeigt Ladesymbol
   - `ErrorMessage = null` wird gesetzt (alte Fehlermeldung löschen)
   - `projectTask = ProjectService.GetAllAsync(ct)` wird gestartet
   - `suggestionsTask = LoadRepositoriesSuggestionsAsync(ct)` wird gestartet (parallel)
   - `Task.WhenAll(projectTask, suggestionsTask)` wartet auf beide Tasks
4. Nach Abschluss:
   - `Projekte`-Collection wird geleert
   - Projekte aus `projectTask.Result` werden einzeln in Collection hinzugefügt (ObservableCollection triggert UI-Update)
   - `IsLoading = false` wird gesetzt → UI zeigt Inhalte

**Flow (UnassignedRepositories laden):**
1. `LoadRepositoriesSuggestionsAsync()` wird parallel ausgeführt:
   - `IsLoadingRepositories = true` wird gesetzt → Loading-Indikator wird angezeigt
   - `ProjectService.GetUnassignedRepositoriesAsync(ct)` wird aufgerufen
2. In `ProjectService.GetUnassignedRepositoriesAsync()`:
   - Hash-Set aller zugeordneten Repository-URLs wird erstellt: `assignedUrls = SELECT RepositoryUrl FROM GitRepositories`
   - Für jedes SCM-Plugin in `IPluginManager.GetSourceCodeManagementPlugins()`:
     - Try: `plugin.GetAvailableRepositoriesAsync(ct)` wird aufgerufen
     - Alle Repositories werden zu `allRepositories`-Liste hinzugefügt
     - Catch: Plugin-Fehler wird geloggt, andere Plugins werden fortgesetzt
   - Repositories werden gefiltert: `.Where(r => !assignedUrls.Contains(r.Url))`
   - Repositories werden sortiert:
     - Primär: `OrderByDescending(r => r.UpdatedAt)` (neueste zuerst)
     - Sekundär: `ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)` (alphabetisch)
   - Gefilterte und sortierte Liste wird zurückgegeben
3. Zurück in `LoadRepositoriesSuggestionsAsync()`:
   - `UnassignedRepositories`-Collection wird geleert
   - Repositories aus Ergebnis werden einzeln in Collection hinzugefügt (ObservableCollection triggert UI-Update)
   - `IsLoadingRepositories = false` wird gesetzt → Loading-Indikator wird verborgen

**Fehlerbehandlung:**
- Bei `OperationCanceledException`: Exception wird weitergeleitet
- Bei Exception in `LoadRepositoriesSuggestionsAsync()`: Fehler wird geloggt, `UnassignedRepositories` bleibt leer

### 12. Projekt aus unzugeordnetem Repository erstellen (Doppelklick)

**Auslöser:** Benutzer doppelklickt auf Repository im Suggestions-Panel.

Beteiligte Komponenten:
- `ProjectListView.xaml` — ItemsControl mit MouseDoubleClick-Binding
- `ProjectListViewModel.RepositoryDoubleclickCommand` — AsyncRelayCommand<AvailableRepository>
- `ProjectListViewModel.CreateProjectFromRepository` — Projektierstellungslogik
- `ProjectService.CreateAsync` — erstellt Projekt
- `ProjectService.AddRepositoryAsync` — ordnet Repository zu
- `IPluginManager` — findet Plugin für Repository
- `ProjectListViewModel.LoadAsync` — wird aufgerufen zum Neuladen

**Flow:**
1. Benutzer doppelklickt auf Repository-Eintrag
2. `MouseDoubleClick`-Event wird ausgelöst
3. `RepositoryDoubleclickCommand.Execute(avail ablerepo)` wird aufgerufen
4. `CreateProjectFromRepository(avail ablerepo)` wird asynchron ausgeführt:
   - `FindPluginPrefixForRepositoryAsync(repo.Url, ct)` wird aufgerufen:
     - Für jedes SCM-Plugin in `IPluginManager.GetSourceCodeManagementPlugins()`:
       - Try: `plugin.GetAvailableRepositoriesAsync(ct)` wird aufgerufen
       - Liste wird durchsucht: `.Any(r => r.Url == repo.Url)`
       - Wenn gefunden: `plugin.PluginPrefix` wird zurückgegeben
       - Catch: Plugin-Fehler wird geloggt, nächstes Plugin
     - Falls kein Plugin gefunden: leerer String wird zurückgegeben
   - `ProjectService.CreateAsync(repo.Name, null, ct)` wird aufgerufen → neues Projekt wird erstellt
   - `ProjectService.AddRepositoryAsync(project.Id, pluginPrefix, repo.Url, repo.Name, ct)` wird aufgerufen → Repository wird zugeordnet
   - `AddNewProject()` wird aufgerufen:
     - `LoadAsync()` wird erneut ausgeführt (Projekte und Suggestions werden neugeladen)
     - Neues Projekt erscheint in Projektkacheln
     - Repository verschwindet aus Suggestions-Panel (weil es jetzt zugeordnet ist)

**Fehlerbehandlung:**
- Bei `OperationCanceledException`: Exception wird weitergeleitet
- Bei Exception: `ErrorMessage` wird gesetzt, Fehler wird geloggt

### 13. Zurücknavigieren von Projektdetail (mit Suggestions-Update)

**Auslöser:** Benutzer klickt „Zurück"-Button in `ProjectDetailViewModel` oder wählt neues Projekt.

Beteiligte Komponenten:
- `ProjectDetailViewModel.BackCommand` — wird ausgelöst
- `ProjectDetailViewModel.NavigateBackToProjectCallback` — wird aufgerufen
- `ProjectListViewModel.NavigateBackToProject` — wird aufgerufen
- `ProjectListViewModel.LoadRepositoriesSuggestionsAsync` — lädt Suggestions neu

**Flow:**
1. `ProjectDetailViewModel.BackCommand` wird ausgelöst
2. `NavigateBackToProjectCallback?.Invoke()` wird aufgerufen
3. In `ProjectListViewModel.NavigateBackToProject()`:
   - `DetailViewModel = _currentProjectDetailViewModel` wird gesetzt → Detailansicht wird wieder angezeigt
   - `LoadRepositoriesSuggestionsAsync(CancellationToken.None)` wird aufgerufen → Suggestions werden aktualisiert (asynchron im Hintergrund)
4. Repository-Liste wird neu geladen (wie in Schritt 11, Flow-Punkt 2)
   - Repositories, die gerade zugeordnet wurden, verschwinden aus Panel
   - Neue oder aktualisierte Repositories erscheinen

**Fehlerbehandlung:**
- Bei Exception in `LoadRepositoriesSuggestionsAsync()`: Fehler wird geloggt, `UnassignedRepositories` wird nicht aktualisiert (alte Liste bleibt sichtbar)

### 14. Projektbezogenen Schalter der smarten Orchestrierung umschalten

**Auslöser:** Benutzer wählt im Orchestrierungsbereich die Schaltfläche „Aktivieren" oder „Deaktivieren" des Blocks „Smarte Orchestrierung für dieses Projekt".

Beteiligte Komponenten:
- `ProjectDetailViewModel.ToggleSmartOrchestrationEnabledCommand` — Command-Binding der Schaltfläche
- `ProjectDetailViewModel.ToggleSmartOrchestrationEnabledAsync` — UI-seitiger Umschaltfluss
- `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` — Persistenz des Schalters
- `ProjectOrchestrationInsightService.GetAsync` — erneutes Laden des Anzeigefaktums
- `SmartOrchestrationIngestionService.IngestAsync` — verarbeitende Filterstelle für neue Ereignisse

**Flow:**
1. `ToggleSmartOrchestrationEnabledAsync` ermittelt den Zielzustand als Negation von `IsSmartOrchestrationEnabled`.
2. Über einen neuen DI-Scope wird `ProjectOrchestrationService` aufgelöst.
3. `SetSmartOrchestrationEnabledAsync(_projectId, targetEnabled, ct)` lädt das Projekt mit `FindAsync`, setzt `Project.SmartOrchestrationEnabled` und speichert mit `SaveChangesAsync`.
4. Bei der Aktivierung ruft das ViewModel anschließend `ProjectOrchestrationSessionManager.NotifyProjectReactivatedAsync`: Liegt durable vorgehaltene Arbeit oder eine persistierte Session vor, wird über den normalen Ingest-Wiederanstoß genau ein Host sichergestellt und geweckt — die Fortsetzung beginnt ohne Neustart. Ohne durable Arbeit ist auch die Aktivierung selbst kein Wecksignal.
5. Das ViewModel setzt die verständliche Erfolgsmeldung in `OrchestrationOperationMessage` und ruft `LoadOrchestrationDataAsync` auf.
6. `ProjectOrchestrationInsightService.GetAsync` projiziert `SmartOrchestrationEnabled` aus `Projects`; `ApplyOrchestrationInsight` aktualisiert Statustext und Schaltflächenbeschriftung.
7. Beim nächsten smarten Arbeitsauftrag liest `SmartOrchestrationIngestionService.IngestAsync` das Flag erneut direkt aus `Projects`. Es gibt keinen Cache — die Wirkung für neue Ereignisse beginnt mit dem nächsten eingehenden Ereignis. Downstream lesen auch `NotifyEventIngestedAsync`, `ResumeProjectIngestAsync`, `RunPendingWorkRescanAsync`, `RestoreSessionsAsync` (jeweils im Session-Manager) sowie die Batch-Vorbereitung und der Sessionstart des Hosts das Flag frisch: Bei `false` wird weder ein Host erzeugt oder geweckt noch ein Batch gebündelt oder zugestellt; der durable Bestand bleibt erhalten.

**Fehlerbehandlung:**
- Unbekannte Projekt-Id: `InvalidOperationException` aus `SetSmartOrchestrationEnabledAsync`; das ViewModel zeigt die Meldung verständlich in `OrchestrationOperationMessage`.
- `OperationCanceledException` wird weitergeleitet.
- Fehlt der Projekt-Datensatz bei der Ingestion, behandelt `FirstOrDefaultAsync` das Flag fail-safe als `false` und das Ereignis wird abgelehnt.

### 15. Smartes Ereignis bei aktiviertem oder deaktiviertem Projekt aufnehmen

**Auslöser:** `ScmSmartWorkOrderPullService` beansprucht einen serverseitigen Arbeitsauftrag der Consumer-Art `SmartOrchestration` und ruft `SmartOrchestrationIngestionService.IngestAsync`.

**Flow:**
1. Der Auftrag muss ein normalisiertes Ereignis enthalten; ohne Normalisierung endet er vor dem durable Commit als `Failed`.
2. Die lokale Repository-Zuordnung wird über Provider, kanonische Adresse und Verifikations-Fallback auf genau ein Projekt aufgelöst. Nichtzuständigkeit endet als `NotApplicable`; Mehrfachzuordnung oder Auflösungsfehler enden als `Failed` mit redigierter Diagnose.
3. Eine retention-feste `ProjectOrchestrationProcessedEventMarker`-Marke wird zuerst geprüft: Bereits verarbeitete Ereignisse werden idempotent als `Completed` bestätigt, ohne erneutes Audit oder erneute Aufnahme.
4. Danach liest `IngestAsync` `Project.SmartOrchestrationEnabled` per `AsNoTracking`-Projektion frisch aus der Datenbank.
5. **Deaktiviert/fehlend:** `RejectDeterministicAsync` schreibt genau einen Audit-Eintrag (`ToolName = "ingestion_project_disabled"`, `Outcome = "rejected"`, Fehlercode `project-smart-orchestration-disabled: Smarte Orchestrierung in der Projektansicht aktivieren`, maximal 100 Zeichen) und gibt `Completed` mit `ProjectDisabled = true` zurück. Es werden weder `ProjectOrchestrationEvent` noch `ProjectOrchestrationStreamWatermark` geschrieben.
6. **Aktiviert:** Die Absender-Policy wird geprüft. Bei Verwerfung nutzt derselbe Hilfspfad `ingestion_sender_policy` mit stabilem Kurzcode; bei zulässigem Absender erfolgt die atomare durable Aufnahme über `ProjectOrchestrationEventStore.IngestAsync` samt Watermark.
7. `ScmSmartWorkOrderPullService` benachrichtigt den Session-Host nur bei `Completed`, vorhandener Projekt-Id, `!PolicyRejected` und `!ProjectDisabled`. Eine projektbedingte Ablehnung beendet den Transport daher kontrolliert ohne Endlos-Retry und ohne Orchestrierungs-/Aufgabenstart.

## Diagramm

```mermaid
flowchart TD
    Start[Ansicht öffnen] --> Load["LoadAsync()"]
    Load --> LoadProj["ProjektService.GetDetailAsync()"]
    LoadProj --> LoadTasks["AufgabeService.GetByProjektAsync()"]
    LoadTasks --> ShowUI["Projekt-Kachel & Aufgaben-Kachel anzeigen"]
    
    ShowUI --> UserAction{Benutzeraktion?}
    
    UserAction -->|Projekt speichern| SaveProj["SaveCommand"]
    SaveProj -->|Neue ID empty| CreateProj["ProjektService.CreateAsync()"]
    SaveProj -->|ID vorhanden| UpdateProj["ProjektService.UpdateAsync()"]
    CreateProj --> Load
    UpdateProj --> Load
    
    UserAction -->|Projekt löschen| DelCmd["DeleteCommand"]
    DelCmd --> Confirm{"Bestätigung?"}
    Confirm -->|Nein| UserAction
    Confirm -->|Ja| DeleteProj["ProjektService.DeleteAsync()"]
    DeleteProj --> Back["Zurück zur Übersicht"]
    
    UserAction -->|Repository zuweisen| RepoCmd["RepositoryZuweisenCommand"]
    RepoCmd --> Dialog["RepositoryAssignDialog öffnen"]
    Dialog --> LoadPlugins["IPluginManager.GetSourceCodeManagementPlugins()"]
    LoadPlugins --> CheckPlugins{Plugins vorhanden?}
    CheckPlugins -->|Ja| ShowCombo["ComboBox zeigt Plugins"]
    CheckPlugins -->|Nein| ShowHelp["Hilfe-Panel anzeigen"]
    ShowCombo --> SelectPlugin["Benutzer wählt Plugin"]
    SelectPlugin --> ReloadRepos["ReloadRepositoriesForSelectedPlugin()"]
    ReloadRepos --> FilterRepos["Repositories filtern nach PluginTyp"]
    FilterRepos --> Select["Benutzer wählt Repository"]
    Select --> AssignRepo["ProjektService.AddRepositoryAsync()"]
    AssignRepo --> Load
    ShowHelp --> BackDialog["Dialog schließen"]
    
    UserAction -->|Repository öffnen| OpenCmd["OpenRepositoryCommand"]
    OpenCmd --> OpenBrowser["Process.Start(URL)"]
    
    UserAction -->|Aufgabe erstellen| NewCmd["CreateWorkItemCommand"]
    NewCmd --> CreateTask["AufgabeService.CreateAsync()"]
    CreateTask --> ShowDetail["TaskDetailViewModel anzeigen"]
    
    UserAction -->|Filter| FilterCmd["FilterCommand"]
    FilterCmd --> ToggleOverlay["IsFilterOverlayVisible umschalten"]
    ToggleOverlay --> UserAction
    
    UserAction -->|Aufgabe öffnen| OpenTask["OpenWorkItemCommand"]
    OpenTask --> ShowDetail
    
    UserAction -->|Zurück| BackCmd["BackCommand"]
    BackCmd --> Back
```

**Aufnahme eines smarten Ereignisses mit projektbezogenem Schalter:**

```mermaid
flowchart TD
    Order["Smarter SCM-Arbeitsauftrag"] --> Normal{"Normalisiertes Ereignis vorhanden?"}
    Normal -->|Nein| Failed["Failed vor durablem Commit"]
    Normal -->|Ja| Resolve["Repository und Projekt eindeutig auflösen"]
    Resolve --> Applicable{"Zuständigkeit eindeutig?"}
    Applicable -->|Nicht zuständig| NotApplicable["NotApplicable"]
    Applicable -->|Mehrfachzuordnung oder Auflösungsfehler| Failed
    Applicable -->|Genau ein Projekt| Marker{"Retention-feste Verarbeitungsmarke vorhanden?"}
    Marker -->|Ja| CompletedDuplicate["Completed ohne erneute Aufnahme"]
    Marker -->|Nein| Enabled{"Project.SmartOrchestrationEnabled?"}
    Enabled -->|false oder Projekt fehlt| RejectProject["Audit ingestion_project_disabled"]
    RejectProject --> CompletedDisabled["Completed mit ProjectDisabled; keine Aufnahme und keine Host-Benachrichtigung"]
    Enabled -->|true| Sender{"Absender-Policy zulässig?"}
    Sender -->|Nein| RejectSender["Audit ingestion_sender_policy"]
    RejectSender --> CompletedPolicy["Completed mit PolicyRejected; keine Host-Benachrichtigung"]
    Sender -->|Ja| Durable["Durable Ereignisaufnahme und Watermark"]
    Durable --> Notify["Completed; Session-Host benachrichtigen"]
```

## Fehlerbehandlung

**Allgemein:**
- Alle async Operationen sind mit `try-catch` umgeben
- `OperationCanceledException` wird weitergeleitet (normale Cancellation)
- Andere `Exception` werden geloggt und in `ErrorMessage` angezeigt

**Validierung:**
- `SaveCommand`: deaktiviert wenn `ProjectName` leer ist
- `OpenRepositoryCommand`: deaktiviert wenn `SelectedRepository` null ist
- `DeleteCommand`: nur aktiv wenn `ProjectId != Guid.Empty`

**UI-Zustand:**
- `IsLoading` wird während Datenbankoperationen gesetzt
- Fehlermeldung wird mit `ErrorMessage`-Property angezeigt
