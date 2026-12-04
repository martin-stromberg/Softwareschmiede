# UI (Einstellungen) — Bestandsaufnahme

## `SettingsView`
Dateien: `src/Softwareschmiede.App/Views/SettingsView.xaml` (1081 Zeilen), `SettingsView.xaml.cs` (137 Zeilen)

UserControl mit `TabControl` und vier Tabs (Reihenfolge im XAML):

| Tab | XAML-Zeilen | Inhalt |
|-----|------------|--------|
| **Allgemein** | 238–347 | Designmodus-ComboBox (`AutomationProperties.Name="DesignMode"`), Arbeitsverzeichnis-TextBox (`WorkingDirectory`, Klone-Ablage), Gruppe **Updates** mit ComboBoxen `Update-Mode` und `Update-Path` (Option-Wrapper `UpdateModeOption`/`UpdatePathOption` mit Label-Bindung), Button `OpenConsoleTest` |
| **Automatisierung** | 348–838 | Expander-basierte Gruppen (u. a. „Aufgaben ausführen" mit `AutomationProperties.Name="WorkItemsExecuteExpander"`) |
| **Plugins** | 839–1008 | Plugin-Aktivierung/-Einstellungen, IDE-Plugin-Reihenfolge |
| **Promptvorlagen** | 1009–1078 | Prompt-Template-Verwaltung |

Konventionen im Tab „Allgemein": Jede Gruppe ist ein `StackPanel` (MaxWidth 600, linksbündig) mit `Label`/`TextBlock`-Überschrift (FontWeight SemiBold), erläuterndem `TextBlock` (SecondaryTextBrush) und den Eingabecontrols mit `UpdateSourceTrigger=PropertyChanged`. UI-Automatisierung erfolgt über `AutomationProperties.Name` — das ist die FlaUI-Angriffsfläche der E2E-Tests. **Eine Gruppe „Datenbank" oder irgendein Datenbankpfad-Element existiert nicht.**

Code-behind: `SettingsView.xaml.cs` führt im `Loaded`-Event `vm.LoadCommand.Execute(null)` aus und enthält nur Selektions-Handler für die Plugin-Steuerelemente — keine weitere Logik.

## `SettingsViewModel`
Datei: `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs` (1468 Zeilen)

| Element | Beschreibung |
|---------|-------------|
| `LoadCommand` / `SaveCommand` / `DiscardCommand` | `AsyncRelayCommand`; `LoadAsync` (Zeile 654) liest alle Einstellungen über `AppSettingService` (asynchron, DB), `SaveAsync` (Zeile 774) validiert und schreibt alle Einstellungen, `DiscardAsync` lädt neu |
| `UpdateSettingsSaved`-Event | wird direkt nach erfolgreichem Speichern der Update-Einstellungen mit dem Snapshot ausgelöst (Zeile 95) — bestehendes Muster für „gespeicherte Einstellung hat sofortige Laufzeitwirkung" |
| Abhängigkeiten | `AppSettingService`, `WorkingDirectorySettingsService`, `DarkModeService`, `IPluginManager`, `PluginActivationService`, `PluginSettingsService`, `PromptTemplateService`, `ProjectService`, `IDialogService`, `RemoteStatusConnectionInfo`, `ICredentialStore`, `ILogger` — **weder `IApplicationShutdownService` noch `IUpdateService` noch irgendein pfadbezogener Service** |
| Validierung | `ValidateRequiredFields()` plus Modus-Prüfungen zu Beginn von `SaveAsync`; Fehler über `ErrorMessage`-Property in der UI |
| Option-Wrapper-Konvention | `UpdateModeOption`/`UpdatePathOption`/`ScmBackmergeModeOption` etc. mit statischen `All`-Listen, `ForMode`/`ForPath`-Fabriken und `Label` — ComboBoxen binden `SelectedItem` gegen diese Wrapper |

Der Speichern-Fluss kennt keinerlei Neustart- oder Übernahmelogik; nach dem Speichern erscheint eine `SuccessMessage`. Ein Hinweis „wird erst nach Neustart wirksam" existiert für keine Einstellung.

## Neustart-/Shutdown-Einbindung in der UI

- `MainWindowUpdateFlow` (`src/Softwareschmiede.App/ViewModels/MainWindowUpdateFlow.cs:327`) ruft nach Nutzerbestätigung `IUpdateService.StartPreparedUpdateAsync` — das einzige UI-gesteuerte Beenden der Anwendung.
- Der Update-Fortschrittsdialog läuft über `IUpdateProgressDialogService`/`WpfUpdateProgressDialogService` (`src/Softwareschmiede.App/Services/`).
- Für eine Pfadwahl in der UI existiert kein Folder-Browser-Dialog (siehe [interfaces.md](interfaces.md)); die Arbeitsverzeichnis-Einstellung im Tab „Allgemein" ist eine reine TextBox ohne Durchsuchen-Button.
