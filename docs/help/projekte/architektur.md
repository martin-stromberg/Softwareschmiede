← [Zurück zur Übersicht](index.md)

# Projekte — Architektur und Komponentenübersicht

## Beteiligte Komponenten

| Komponente | Typ | Rolle |
|-----------|-----|-------|
| `ProjectDetailView.xaml` | UserControl (XAML) | Benutzeroberfläche mit Ribbon-Menü, Projekt-Kachel, Aufgaben-Kachel und Filter-Overlay |
| `ProjectDetailView.xaml.cs` | Code-behind | Event-Handler für Aufgaben-Doppelklick |
| `ProjectDetailViewModel` | ViewModel (C#) | Logik für Laden, Speichern, Löschen, Repository-Management und Filter |
| `RepositoryAssignDialog.xaml` | Window (XAML) | Modaler Dialog zur Repository-Auswahl |
| `RepositoryAssignDialog.xaml.cs` | Code-behind | Dialog-Steuerung und Lifecycle-Management |
| `RepositoryAssignViewModel` | ViewModel (C#) | Logik für Laden der verfügbaren Repositories und Auswahl |
| `RibbonGroup` | Custom Control | Visuelle Gruppe von Ribbon-Buttons |
| `RibbonLargeButton` | Custom Control | Großer Ribbon-Button mit Icon und Text |
| `RibbonSmallButton` | Custom Control | Kleiner Ribbon-Button mit Icon und Text |
| `ProjectService` | Service (C#) | Geschäftslogik für Projekt-CRUD und Repository-Management |
| `ProjectOrchestrationService` | Service (C#) | Persistiert projektbezogene Orchestrierungssteuerung, darunter `SmartOrchestrationEnabled` und die Pause |
| `ProjectOrchestrationInsightService` | Service (C#) | Liefert der Detailansicht den persistierten Schalterzustand, Sessionfakten, Verlauf, Zwischenprompts und Auditdaten |
| `SmartOrchestrationIngestionService` | Service (C#) | Entscheidet die Aufnahme smarter SCM-Arbeitsaufträge; prüft den Projektschalter je Ereignis vor der durable Aufnahme |
| `ScmSmartWorkOrderPullService` | Hintergrunddienst (C#) | Polli smarte SCM-Arbeitsaufträge und benachrichtigt den Session-Host nur nach erfolgreicher, nicht abgelehnter Aufnahme |
| `WorkItemService` | Service (C#) | Geschäftslogik für Aufgaben-Verwaltung |
| `TaskDetailViewModel` | ViewModel (C#) | Verwaltung der Aufgabendetail-Ansicht (inline eingebunden) |

## Abhängigkeiten

```
ProjectDetailView (XAML)
├── ProjectDetailViewModel (Binding)
│   ├── ProjectService (Dependency Injection)
│   │   └── SoftwareschmiedeDbContext
│   ├── WorkItemService (Dependency Injection)
│   │   └── SoftwareschmiedeDbContext
│   ├── IServiceProvider (DI-Container)
│   │   ├── TaskDetailViewModel (On-demand instantiation)
│   │   ├── RepositoryAssignViewModel (On-demand instantiation)
│   │   ├── ProjectOrchestrationService (projektbezogene Steuerung)
│   │   └── ProjectOrchestrationInsightService (Anzeigefakten/Audit)
│   └── ILogger<ProjectDetailViewModel>
│
├── RepositoryAssignDialog (via RepositoryDialogOeffnenFunc)
│   └── RepositoryAssignViewModel
│       ├── ProjectService
│       └── ILogger<RepositoryAssignViewModel>
│
├── TaskDetailView (via SelectedTaskViewModel binding)
│   └── TaskDetailViewModel
│
└── Custom Controls (Ribbon UI)
    ├── RibbonGroup
    ├── RibbonLargeButton
    └── RibbonSmallButton

ScmSmartWorkOrderPullService (unabhängiger Hintergrunddienst, nur im Smart-Modus)
└── SmartOrchestrationIngestionService
    ├── SoftwareschmiedeDbContext (Projektschalter, Ereignisse, Watermark)
    └── ProjectOrchestrationAuditService (Ablehnungs-/Auditaufzeichnung)
```

## UI-Struktur

Die Projektdetailansicht ist in drei visuelle Bereiche unterteilt:

1. **Ribbon-Menü** (GridRow 0)
   - StackPanel mit horizontaler Anordnung
   - Vier RibbonGroup-Container mit jeweils Buttons
   - Buttons sind Command-gebunden

2. **ScrollViewer mit Inhalts-Kacheln** (GridRow 1)
   - **Projekt-Kachel:** TextBlock (Icon) + TextBox (Name) + TextBox (Beschreibung)
   - **Orchestrierungs-Kachel:** nur im globalen Smart-Modus sichtbar; oberster Block ist der projektbezogene Schalter „Smarte Orchestrierung für dieses Projekt" mit Zustandstext und Aktivieren/Deaktivieren-Schaltfläche, gefolgt von Sessionstatus, Verlauf, Zwischenprompts, Prompt und Pause; die Audit-Einsicht ist dagegen ein eigener Dialog des Ribbon-Aufrufs
   - **Aufgaben-Kachel:** ListBox mit DataTemplate (Titel + Status)
   - **Filter-Overlay:** Border mit RadioButtons (Alle/Aktiv/Archiviert)
   - **Aufgabendetail-Inline:** TaskDetailView wenn SelectedTaskViewModel nicht null

## Datenfluss

**Projekt laden:**
```
BenutzernavigationZuProjekt
    ↓
ProjectListViewModel setzt ProjectDetailViewModel.ProjectId
    ↓
PropertyChanged löst LoadAsync aus
    ↓
ProjectService.GetDetailAsync() + WorkItemService.GetByProjektAsync()
    ↓
Projekt, Aufgaben, ProjectName, ProjectDescription, SelectedRepository werden gesetzt
    ↓
UI aktualisiert via Data Binding
```

**Projekt speichern:**
```
Benutzer bearbeitet Name/Beschreibung in TextBoxen
    ↓
ProjectName/ProjectDescription Properties ändern sich (UpdateSourceTrigger=PropertyChanged)
    ↓
Benutzer klickt "Speichern"-Button
    ↓
SaveCommand ruft SaveProjectAsync auf
    ↓
Prüfung: IsNeuanlage (leere ID)?
    ├─ Ja: ProjectService.CreateAsync() → neue ID → BackAction
    └─ Nein: ProjectService.UpdateAsync() → LoadAsync() → UI aktualisiert
    ↓
RefreshProjectListCallback wird aufgerufen
```

**Repository zuweisen:**
```
Benutzer klickt "Zuweisen"-Button
    ↓
RepositoryZuweisenCommand ruft RepositoryZuweisenAsync auf
    ↓
RepositoryAssignViewModel wird instantiiert und LoadAsync() aufgerufen
    ↓
ProjectService.GetAllRepositoriesAsync() lädt Repositories in VerfuegbareRepositories
    ↓
RepositoryDialogOeffnenFunc öffnet RepositoryAssignDialog modal
    ↓
Benutzer wählt Repository aus (SelectedRepository wird gesetzt)
    ↓
Benutzer klickt "Zuweisen" oder "Abbrechen"
    ├─ Zuweisen: Dialog gibt true zurück → ProjectService.AddRepositoryAsync() → LoadAsync()
    └─ Abbrechen: Dialog gibt false zurück → keine Änderung
    ↓
UI aktualisiert mit neuen Repositories
```

**Projektbezogenen Orchestrierungsschalter umschalten:**
```
Benutzer wählt "Aktivieren"/"Deaktivieren" in der Orchestrierungs-Kachel
    ↓
ToggleSmartOrchestrationEnabledCommand ruft ProjectDetailViewModel.ToggleSmartOrchestrationEnabledAsync auf
    ↓
ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync persistiert Project.SmartOrchestrationEnabled
    ↓
Bei Aktivierung: ProjectOrchestrationSessionManager.NotifyProjectReactivatedAsync stößt die
Fortsetzung durable vorgehaltener Arbeit ohne Neustart an (ohne Bestand kein Wecksignal)
    ↓
ProjectOrchestrationInsightService.GetAsync projiziert den neuen Zustand zurück in die Ansicht
    ↓
Der nächste eingehende smarte SCM-Arbeitsauftrag wird von SmartOrchestrationIngestionService
mit dem frisch aus der Datenbank gelesenen Flag bewertet — ohne Anwendungsneustart.
Downstream lesen auch der Session-Manager (Ingest-Benachrichtigung, Wiederanstoß, pending-Rescan,
Neustart-Wiederherstellung) und der Session-Host (Batch-Bildung, Sessionstart) das Flag frisch:
Bei deaktiviertem Projekt wird weder ein Host erzeugt/geweckt noch ein Ereignis gebündelt/zugestellt.
Die unter der Zwischenprompt-Ausnahme dennoch möglichen Sessions sind prompt-only abgesichert:
Der Session-Host verwendet die eingeschränkte Initialprompt-Variante
(OrchestrationPromptComposer.BuildInitialPrompt mit userPromptOnly), und
OrchestrationMcpToolService.ListProjectEventsAsync verweigert bei deaktiviertem Projekt je Aufruf
frisch geprüft mit ORCHESTRATION_DISABLED ohne Ereignisdaten-Exposition
```

**Aufnahme neuer smarter Ereignisse:**
```
ScmSmartWorkOrderPullService empfängt einen smarten Arbeitsauftrag
    ↓
SmartOrchestrationIngestionService löst Repository und Projekt eindeutig auf
    ↓
Retention-feste Idempotenzmarke?
    ├─ Ja: bereits verarbeitetes Ereignis wird idempotent abgeschlossen
    └─ Nein: Project.SmartOrchestrationEnabled wird je Ereignis gelesen
        ├─ false/fehlend: Audit "ingestion_project_disabled" + Completed/ProjectDisabled,
        │   keine durable Aufnahme, kein Watermark, keine Host-Benachrichtigung
        └─ true: Absender-Policy, durable Aufnahme und Watermark;
            ScmSmartWorkOrderPullService benachrichtigt den Session-Host
    ↓
ProjectOrchestrationSessionHost bewertet vor CreateDeliveryBatchAsync das feste,
nicht gleitende Sammelfenster (produktiv 2 s ab IngestedUtc des ältesten frischen
Pending-Ereignisses); Weckung/Fensterende → erneute vollständige Bewertung mit
Zwischenprompt-Vorrang, danach erst durable Batchbildung. Recovery/Abschluss,
volle Batches und gealterter Backlog warten nicht zusätzlich.
```

## Converter

Folgende WPF-Value-Converter werden in der Ansicht verwendet:

- **`BoolToVisibilityConverter`** — Zeigt Loading-Symbol und Filter-Overlay wenn entsprechende Properties true sind
- **`InverseBoolToVisibilityConverter`** — Versteckt Aufgaben-Kachel im Anlage-Modus (IsNeuanlage ist true)
- **`NullOrEmptyToVisibilityConverter`** — Zeigt TaskDetailView nur wenn SelectedTaskViewModel nicht null ist
- **`EnumToBoolConverter`** — Bindet WorkItemFilterType Enum-Werte an RadioButton-Selection

## Disposa​l und Cleanup

- `ProjectDetailViewModel` implementiert `IDisposable`
- `_loadCts` (CancellationTokenSource) wird bei jedem neuen Laden abgebrochen und disposed
- Wenn `SelectedTaskViewModel` eine neue Instanz wird, wird die alte disposed (falls `IDisposable`)
- Bei Disposal des ViewModels: `_loadCts` wird disposed und `_selectedTaskViewModel` wird disposed

Dies verhindert Memory Leaks und stellt sicher, dass Background-Tasks nicht auf disposed ViewModels zugreifen.
