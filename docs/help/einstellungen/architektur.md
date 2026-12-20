← [Zurück zur Übersicht](index.md)

# Einstellungen — Architektur

## Beteiligte Komponenten

| Komponente | Typ | Rolle |
|------------|-----|-------|
| `SettingsView.xaml` / `.xaml.cs` | WPF UserControl | Präsentationsschicht; rendert Registerkarten, Eingabefelder und Fehlermeldungen |
| `SettingsViewModel` | ViewModel (MVVM) | Geschäftslogik; lädt Plugin-Listen, verwaltet Einstellungswerte, validiert und speichert |
| `IPluginManager` | Service-Interface | Liefert verfügbare SCM- und KI-Plugins zur Laufzeit |
| `PluginSettingsService` | Service | CRUD-Zugriff auf Plugin-Einstellungswerte im Windows Credential Store |
| `AppSettingService` | Service | Speichert Anwendungseinstellungen (Standard-Plugins, Design-Modus, Verarbeitungsmodus, etc.) in SQLite |
| `ScmProcessingModeService` | Service | Einzige produktive Schreibstelle des globalen SCM-Verarbeitungsmodus; sammelt smarte Gate-Verweigerungen, persistiert Watermark/Modus und startet den kontrollierten Orchestrierungsabschluss |
| `OrchestrationPluginCertificationService` | Service | Fail-closed Prüfung des v1-Orchestrierungskatalogs: versionsfeste Copilot-Zertifizierung (native CLI 1.0.125) und kompatibilitätsbasierte Devin-Aktivierungsprobe |
| `SmartOrchestrationRuntimeStatus` | Singleton | Thread-sicherer sichtbarer offener Fehlerzustand des smarten Pull-/Verbindungspfads; niemals Modus- oder Fallback-Steuerung |
| `OrchestrationPromptService` | Service | Persistiert den globalen Orchestrierungs-Prompt als eigene Entität mit bytegenauer 64-KiB-UTF-8-Validierung |
| `DarkModeService` | Service | Wechselt WPF-Theme zwischen `DarkTheme.xaml` und `LightTheme.xaml` |
| `WorkingDirectorySettingsService` | Service | Verwaltet das lokale Arbeitsverzeichnis für Repository-Klone |
| `IPlugin` / `IGitPlugin` / `IKiPlugin` | Interfaces | Abstraktion für alle Plugins; jedes Plugin definiert `GetSettingGroups()` |
| `PluginSettingGroup` | ValueObject | Enthält Gruppe von zusammenhängenden Einstellungsfeldern (z. B. "Authentifizierung") |
| `PluginSettingField` | ValueObject | Metadaten eines einzelnen Einstellungsfeldes (Label, Typ, Beschreibung, Validierungsregeln) |
| `PluginSettingGroupEntry` | Hilfsklasse | XAML-Bindungs-gerechtes Wrapper-Objekt für `PluginSettingGroup` |
| `PluginSettingEntry` | Hilfsklasse | XAML-Bindungs-gerechtes Wrapper-Objekt für `PluginSettingField` mit aktuellem Wert |
| `PluginSettingFieldTemplateSelector` | WPF ContentTemplateSelector | Wählt basierend auf `PluginSettingFieldType` die richtige DataTemplate aus |
| `DarkTheme.xaml` / `LightTheme.xaml` | ResourceDictionaries | Theme-Definitionen mit Dark-Mode-Farben und Styles für alle Eingabekomponenten |
| `DatabasePathConfigurationStore` | Statischer Gateway | Liest/schreibt die installationsbezogene JSON-Bootstrap-Konfiguration des Datenbankpfads atomar (vor dem Host-Aufbau nutzbar) |
| `DatabasePathResolver` | Statische Auflösung | Ermittelt synchron den wirksamen Datenbankpfad (Priorität: Test-Override → `Custom`-Pfad → automatische Trennung nach Release-Art) |
| `DatabasePathConfigurationService` (`IDatabasePathConfigurationService`) | Service | Injizierbarer UI-Zugriff auf den Bootstrap-Store inkl. `GetEffectiveDatabasePath` für die Anzeige „Wirksamer Pfad:" |
| `DatabasePathSwitchService` (`IDatabasePathSwitchService`) | Service | Orchestriert den Wechsel: Zielvalidierung, Drei-Wege-Abfrage, atomares Speichern inkl. `PendingDatabaseCopy`-Eintrag |
| `PendingDatabaseCopyProcessor` | Statischer Prozessor | Führt ausstehende Kopien beim Start vor jedem DbContext aus (SQLite-Backup-API, atomarer Move, Rollback bei jedem Fehlschlag) |
| `DatabaseCopyDecisionDialog` | WPF-Dialog | Drei-Wege-Abfrage „Datenbankübernahme" (Übernehmen/Frisch starten/Abbrechen) via `WpfDialogService.ShowDatabaseCopyDecisionDialog` |
| `WpfApplicationRestartService` (`IApplicationRestartService`) | Service | Selbst-Neustart: startet neue Instanz der eigenen exe und beendet die laufende geordnet |

## Abhängigkeiten

Die Einstellungsansicht integriert mehrere spezialisierte Services und Plugins:

```
SettingsViewModel
├── AppSettingService (Standard-Plugins, Design-Modus)
├── WorkingDirectorySettingsService (WorkingDirectory)
├── DarkModeService (Theme-Wechsel)
├── IPluginManager (Plugin-Discovery)
│   ├── GetSourceCodeManagementPlugins() → IGitPlugin[] 
│   └── GetDevelopmentAutomationPlugins() → IKiPlugin[]
├── PluginSettingsService
│   ├── GetValue(plugin, field) → String (Credential Store Lookup)
│   └── SetValue(plugin, field, value) → void (Credential Store Speicherung)
└── ILogger<SettingsViewModel> (Fehlerprotokollierung)
```

**Kommunikationsmuster:**

1. **Plugin-Discovery:** `SettingsViewModel` fragt `IPluginManager` nach allen verfügbaren Plugins ab
2. **Einstellungswert-Abfrage:** `SettingsViewModel` ruft `PluginSettingsService.GetValue()` auf, der wiederum im Windows Credential Store nachschaut
3. **Einstellungswert-Speicherung:** `PluginSettingsViewModel` ruft `PluginSettingsService.SetValue()` auf, der den Wert verschlüsselt speichert
4. **Standard-Plugin-Speicherung:** `AppSettingService` speichert Plugin-Namen als String in SQLite `AppSetting`-Tabelle
5. **Theme-Wechsel:** `DarkModeService` wechselt WPF-`ResourceDictionary` zwischen zwei Themes und speichert die Wahl in `AppSettingService`

## Datenfluss

### Beim Laden der Einstellungsansicht

```
SettingsView geöffnet
    ↓
SettingsViewModel.LoadCommand triggert LoadAsync()
    ↓
Plugins laden: IPluginManager.GetSourceCodeManagementPlugins()
                IPluginManager.GetDevelopmentAutomationPlugins()
    ↓
Standard-Plugin-Namen abrufen: AppSettingService.GetSetting(DefaultScmPluginKey)
                                AppSettingService.GetSetting(DefaultKiPluginKey)
    ↓
Plugin-Objekt rekonstruieren: Abgleich des Namens mit verfügbaren Plugins
    ↓
Einstellungsgruppen laden: plugin.GetSettingGroups()
    ↓
Für jedes Feld Wert abrufen: PluginSettingsService.GetValue(plugin, field)
    ↓
PluginSettingEntry-Objekte erzeugen mit geladenen Werten
    ↓
SelectedScmPluginSettings / SelectedKiPluginSettings aktualisieren
    ↓
XAML rendert Eingabefelder basierend auf FieldType
```

### Beim Speichern

```
Anwender klickt "Speichern"
    ↓
SaveAsync() startet
    ↓
ValidierePflichtfelder() durchführen
    ↓
Wenn Validierung erfolgreich:
    ├─ AppSettingService.SetSetting(DefaultScmPluginKey, plugin.PluginName)
    ├─ AppSettingService.SetSetting(DefaultKiPluginKey, pluginName)
    ├─ Für jedes Feld: PluginSettingsService.SetValue(plugin, field, value)
    │   └─ Wert wird verschlüsselt im Credential Store gespeichert
    ├─ WorkingDirectorySettingsService.SaveWorkingDirectory()
    └─ DarkModeService.SetMode() (Theme anwenden)
    ↓
SuccessMessage anzeigen

Wenn Validierung fehlgeschlagen:
    ↓
ErrorMessage anzeigen
    ↓
Speichern abgebrochen, keine Daten persistiert
```

## Diagramm

```mermaid
graph TB
    subgraph "WPF Präsentation"
        SV["SettingsView (XAML)"]
        SVC["SettingsView.xaml.cs (Code-Behind)"]
    end
    
    subgraph "ViewModel"
        VM["SettingsViewModel"]
    end
    
    subgraph "Services"
        PM["IPluginManager"]
        PSS["PluginSettingsService"]
        AES["AppEinstellungService"]
        DMS["DarkModeService"]
        AWS["ArbeitsverzeichnisSettingsService"]
    end
    
    subgraph "Plugins"
        SCM["IGitPlugin (SCM)"]
        KI["IKiPlugin (KI)"]
    end
    
    subgraph "Speicherung"
        CST["Windows Credential Store"]
        DB["SQLite AppEinstellung"]
    end
    
    SV -->|DataBinding| VM
    SVC -->|SelectionChanged Event| VM
    VM -->|Plugin-Discovery| PM
    PM --> SCM
    PM --> KI
    VM -->|GetValue| PSS
    VM -->|SetValue| PSS
    PSS <-->|Verschlüsselter Zugriff| CST
    VM -->|GetSetting/SetSetting| AES
    AES <-->|Persistierung| DB
    VM -->|GetAvailableModes/SetMode| DMS
    DMS -->|Theme-Wechsel| SV
    VM -->|SaveArbeitsverzeichnis| AWS
    AWS -->|Pfad speichern| DB
    SCM -->|GetSettingGroups| VM
    KI -->|GetSettingGroups| VM
```

## Erweiterbarkeit

Das Design der Einstellungsseite ist plugin-centric und erweiterbar:

1. **Neue Plugins hinzufügen:** Ein neues SCM- oder KI-Plugin muss nur `IGitPlugin` / `IKiPlugin` implementieren und `GetSettingGroups()` definieren. Die UI rendert automatisch die Felder.

2. **Neue Feldtypen:** Wenn ein Plugin einen neuen `PluginSettingFieldType` benötigt (z. B. `PasswordPair` mit zwei Passwörtern), muss nur:
   - Der neue Typ zu `PluginSettingFieldType` Enum hinzugefügt werden
   - Eine neue DataTemplate in `SettingsView.xaml` hinzugefügt werden
   - Der `PluginSettingFieldTemplateSelector` angepasst werden

3. **Validierungsregeln erweitern:** Die Validierungsmethode `ValidateRequiredFieldsForSettings()` kann um neue Regeln erweitert werden (z. B. reguläre Ausdrücke für Email-Felder).

4. **Theme-Anpassungen:** Alle Eingabekomponenten nutzen `DynamicResource` Bindings auf zentrale Farb-Brushes in `DarkTheme.xaml` / `LightTheme.xaml`. Farbänderungen an einer Stelle wirken sich auf alle Komponenten aus.
