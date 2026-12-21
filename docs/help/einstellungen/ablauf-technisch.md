← [Zurück zur Übersicht](index.md)

# Einstellungen — Technischer Ablauf

## Übersicht

Die Einstellungsansicht (`SettingsView`) lädt beim Öffnen alle verfügbaren SCM- und KI-Plugins über `IPluginManager`. Der Anwender wählt ein Plugin aus, woraufhin `SettingsViewModel` die vom Plugin definierten Einstellungsgruppen (`PluginSettingGroup`) abruft und für jedes Feld (`PluginSettingField`) die gespeicherten Werte via `PluginSettingsService.GetValue()` lädt. Die XAML rendert dynamisch die passenden Eingabekomponenten basierend auf `PluginSettingFieldType`. Beim Speichern werden alle Werte und die Standard-Plugin-Namen persistiert.

## Ablauf

### 0. Verarbeitungsmodus laden, umschalten und absichern

Der globale Verarbeitungsmodus wird beim Laden über `AppSettingService.GetScmProcessingModeAsync` gelesen. Fehlende oder ungültige Werte liefern `ClassicMonitoring`; nur für interne Alt-/Teststände ohne expliziten produktiven Moduswert wird der frühere interne Schalter einmalig als smart kompatibel interpretiert. Sobald `scm.processing.mode` geschrieben ist, ist ausschließlich dieser produktive Schlüssel führend.

Beim Speichern ruft `SettingsViewModel.SaveAsync` vor den übrigen Settings-Schreibvorgängen `ScmProcessingModeService.ChangeModeAsync` auf:

1. **Smarte Aktivierung:** `ValidateSmartActivationAsync` sammelt alle Verweigerungsgründe: nicht vollständige oder nicht abfragbare GitHub-App, fehlgeschlagene/unvollständige Rechte-/Webhook-Migrationsdiagnose (`MetadataError`, `RequiresMigration`, benannte `MissingRequirements`), mindestens eine Repository-Mehrfachzuordnung oder ein ausgewähltes Orchestrierungs-Plugin ohne bestandene Zertifizierungs-/Kompatibilitätsprüfung. Erst bei erfolgreichem Gate werden `scm.processing.mode` und `scm.processing.orchestration.plugin` gemeinsam geschrieben.
2. **Smart→klassisch:** Der Dienst schreibt zuerst im Settings-Speicher den klassischen Modus, den Pluginstand und `scm.processing.classic.resume-watermark-utc` mit dem aktuellen UTC-Zeitpunkt; erst danach startet `ProjectOrchestrationSessionManager.BeginControlledCompletionAsync` nicht blockierend den Drain.
3. **Drain:** Betroffene Projekte werden persistent auf `ProjectOrchestrationTransitionState.Completing` gesetzt. Der vorhandene oder neu erstellte Host erhält zusätzlich eine idempotente in-memory Drain-Markierung. Ein laufender Prompt-Turn wird nicht abgebrochen. Vor jeder neuen Batchbildung prüft der Host Pause, persistenten Zustand und Drain-Markierung; im Drain werden nur Pending-Ereignisse mit durable `RedeliveryUncertaintyMarker` erneut gebündelt. Nach Abschluss dieser Recovery-/laufenden Zustellungen endet der Host, entsorgt Agentensession und MCP-Zugang, setzt den Projektstatus auf `None` und schreibt einen Audit-Lifecycle-Eintrag. `RestoreSessionsAsync` stellt `Completing`-Projekte auch im klassischen Modus nach einem Neustart wieder her.
4. **Watermark:** `ScmEventMonitoringService` wendet `ApplyClassicResumeWatermarkFloor` auf Content-Checkpoints und Notifications-Inbox an; `ScmCheckpointSupport.EnumerateRepositoryAsync` erhält den Floor als optionalen Parameter. Effektiv gilt `max(einzelner Checkpoint-Lookback, Umschaltzeitpunkt)`. Backmerge und Issue-Aufbereitung übergeben bewusst keinen Floor, weil sie keine klassischen Ereignisverarbeitungspfade sind.
5. **Harte Modusgrenzen:** Im smarten Modus kehren `ScmEventMonitoringService.RunOnceAsync` und `ScmWorkOrderPullService.RunOnceAsync` vor Plugin-/Inbox-/Enumerationsarbeit zurück; `ScmSmartWorkOrderPullService` und `ProjectOrchestrationSessionManager` sind umgekehrt nur im smarten Modus aktiv und deklarieren ausschließlich `ConsumerKind.SmartOrchestration`.
6. **Nachweise:** `SmartOrchestrationIngestionService.UpdateStreamWatermarkAsync` schreibt nach erfolgreicher durabler Aufnahme (auch idempotentem Duplikat) monoton die höchste serverseitige Sequenz je normiertem StreamKey (`StreamKeySha256` als Eindeutigkeitsindex). `SmartOrchestrationRuntimeStatus` hält offene smarte Laufzeitfehler thread-sicher in der laufenden Anwendung; die Settings zeigen ihn an, ohne den Modus zu ändern oder einen Pull-Fallback zu aktivieren.

Die klassischen Ausführungsoptionen werden in der View über `IsClassicExecutionOptionsVisible` ausgeblendet, ohne ihre Persistenz zu löschen. Der Panelstatus „aktiviert (smart)" basiert auf `_persistedProcessingMode`, nicht auf einer noch ungespeicherten Auswahl.

### 0a. Orchestrierungs-Plugin-Katalog und kompatibilitätsbasierte Devin-Zertifizierung

`OrchestrationPluginCertificationService.GetCertifiedPlugins` liefert einen zweielementigen Katalog:

- `github-copilot-cli` — versionsfest (`IsVersionPinned = true`, zertifizierte Version 1.0.125); `ValidateAsync` prüft die native Executable und die exakte Versionsgleichheit.
- `devin-acp` — kompatibilitätsbasiert (`IsVersionPinned = false`, leere Versionszeichenfolge, kein Versionslabel in der Anzeige). `ValidateAsync("devin-acp")` delegiert an `DevinOrchestrationActivationProbe.GetOrRunAsync`; der einzige verbindliche Maßstab ist der fail-closed Report der Probe selbst — es gibt keinerlei Versions-Pinning. Ein Fehlschlag liefert `CheckId` und `FailureCode` des leitenden Prüfpunkts (`activation-probe-failed`, `activation-probe-error`, `unknown-plugin`).

Die Aktivierungsprobe (`DevinOrchestrationActivationProbe`) kapselt `DevinOrchestrationCertifier.CertifyActivationAsync` mit drei produktiven Verhaltensmerkmalen:

1. **In-flight-Deduplizierung:** Parallele Aufrufer teilen sich denselben laufenden Probelauf — es entsteht niemals mehr als ein gleichzeitiger Probe-Modellturn.
2. **Kurzzeit-Cache:** Ein Erfolg wird 15 Minuten, ein Fehlschlag 30 Sekunden wiederverwendet. Abbrüche erzeugen niemals ein Cache-Ergebnis.
3. **Probe-eigener Abbruch:** `CancelActiveProbe()` löst den probe-eigenen CancellationToken der geteilten Probe aus. Die Probe endet kontrolliert ohne Ergebnis — ein Abbruch wird weder in ein positives noch in ein negatives Zertifizierungsergebnis umgewidmet. `IOrchestrationPluginCertificationService.CancelActiveProbe` ist Teil des produktiven Vertrags; das `SettingsViewModel` ruft ihn über die Schaltfläche „Probe abbrechen" auf und verwirft den gesamten Speichervorgang (`OperationCanceledException` → verständlicher Reset-Hinweis, keinerlei Persistenzänderung).

Der UI-Wartezustand (`IsCertificationProbeRunning`, `CertificationProbeWaitText`) umschließt in `SaveAsync` genau den `ChangeModeAsync`-Aufruf bei smart + Devin-Auswahl: Speichern und Pluginwechsel sind über `CanExecute` gesperrt, der Wartetext benennt die Dauer von bis zu ca. 3 Minuten (harte 180-s-Grenze der Probe inkl. genau einem Probe-Modellturn).

### 0b. Devin-Aktivierungsprobe: Prüfpunkte, Auth und Koexistenz

`DevinOrchestrationCertifier.CertifyActivationAsync` führt deterministische Prüfpunkte gegen die tatsächliche Installation aus (hartes Gesamtbudget 180 s, Schritt-Timeouts, Prozessbaum-Verifikation, vollständiges Probe-Root-Cleanup):

- **Native Executable:** Shim-freie Auflösung der nativen `devin.exe` mit MZ-Nachweis und Eindeutigkeitsprüfung (`DevinNativeExecutableResolver`; Präzedenz expliziter Parameter → `Softwareschmiede.Devin.ExecutablePath` → `SOFTWARESCHMIEDE_DEVIN_EXE` → `PATH`). Ein konfigurierter Kommandoname ohne Verzeichnisangabe (`devin` oder `devin.exe`) wird als PATH-Suchbegriff behandelt und zur nativen Executable aufgelöst; vollständige Pfade behalten ihre exklusive Vorrangsemantik, und es gibt bei konfigurierten Werten keinen stillen Fallback auf andere Quellen.
- **Credential (`devin-browser` + `_meta.api_key`):** `DevinCredentialProvider` liest `windsurf_api_key` ausschließlich lesend aus der realen `%APPDATA%\devin\credentials.toml` der Benutzeranmeldung (`devin auth login`). Der Schlüssel wird im Speicher als `_meta.api_key` beim ACP-`initialize`-Handshake übergeben (Auth-Methode `devin-browser`); er landet nachweislich weder in Prozessargumenten noch in der Kindprozess-Umgebung noch in Dateien des kontrollierten Profils und ist für die Sessionlebensdauer redaktionsregistriert.
- **`config-coexistence`:** Die kontrollierte Konfiguration greift, der interne MCP-Server ist autorisiert erreichbar, und die host-seitige Inventarisierung wird geheimnisfrei dem Report beigefügt. Die reine Präsenz benutzerbezogener MCP-Server/Skills ist **kein** Fehler — fail-closed ist nur eine **Namenskollision** mit dem internen Servernamen `softwareschmiede` oder `mcp__softwareschmiede__*`-Präfixen.
- **`user-tooling-inventory`:** `DevinUserToolingInventoryScanner` inventarisiert geheimnisfrei die effektiven benutzerbezogenen Konfigurationsorte (`%APPDATA%\devin`, `~/.devin`, `~/.config/devin` bzw. XDG-Devinorte sowie `.devin` im Arbeitsverzeichnis und übergeordneten Projektverzeichnissen bis zur Home-Grenze); unleserliche Dateien werden gezählt. Das Inventar dient Report und Laufzeitdiagnose — es werden niemals Inhalte oder Secrets übernommen.
- **`permission-mode-smart`:** Die kontrollierte `config.json` schreibt `permission_mode = smart` mit least-privilege-Deny-Regeln (`read`, `edit`, `grep`, `glob`, `exec`) und ausschließlich exakten `mcp__softwareschmiede__<tool>`-Allow-Einträgen. Nach dem Handshake wird der Modus zusätzlich verbindlich per `session/set_mode` auf `smart` gesetzt.
- **`mcp-contract-tool-call-noninteractive` (hartes Gate):** Genau ein fester, evidenzverifizierter Probe-Prompt („Call the MCP tool mcp__softwareschmiede__list_project_events exactly once …", Turn-Budget 90 s) muss serverseitig beobachtbar genau einen autorisierten Vertragswerkzeug-Aufruf **ohne** Permission Request auslösen. Kein Aufruf, mehr als ein Aufruf, ein Permission Request oder ein Timeout lassen die Probe hart fehlschlagen.
- **`mcp-contract-toolset-conformant` (hartes Gate, nach dem Probe-Prompt-Turn):** Die Vertragsauswertung erfolgt erst nach Abschluss des Probe-Prompt-Turns und verlangt keine CLI-seitige `tools/list`-Enumeration mehr. CLI-seitig muss mindestens ein autorisierter, prompt-konformer `tools/call` von `list_project_events` beobachtet werden — prompt-konform sind ausschließlich fehlende Argumente oder ein leeres JSON-Objekt; ein schema-gültiges, aber anweisungswidriges `{ "limit": 1 }` scheitert. Ergänzend führt der Certifier eine eigene autorisierte Host-Wire-Probe `tools/list` gegen den injizierten Kontrollserver aus (Request-ID `certifier-host-probe`, Header `X-Softwareschmiede-Probe-Origin: certifier-host`). Erst nach fail-closed Validierung der JSON-RPC-Hülle (`jsonrpc=2.0`, korrespondierende ID, kein `error`, wohlgeformte `result.tools[]`-Einträge) muss die deserialisierte Werkzeugnamensmenge exakt der Namensmenge des Werkzeugvertrags entsprechen. Die host-markierten Beobachtungen werden aus sämtlichen CLI-bezogenen Auswertungen ausgefiltert.

Zulässig sind dadurch weiterhin Legacy-CLIs mit frühem `initialize`/`tools/list`, CLIs mit lazy erst im ersten Werkzeugturn erfolgender `tools/list` und moderne Discover-only-CLIs, die beim Sessionaufbau autorisiert `server/discover` senden und im Probe-Turn direkt `tools/call` ausführen. Der Fake-Devin-Testharness (`Softwareschmiede.AcpTestServer`) bildet diese drei Zeitmodelle über das Verhaltensfeld `mcpHandshake` (`legacy`, `discover-only`, `lazy`) als echte MCP-Client-Simulation ab; produktiv ist daran nichts konfigurierbar. Die Host-Wire-Probe belegt ausschließlich die wirksame Oberfläche des von der Aktivierungsprobe injizierten Kontrollservers; die Korrektheit des produktiven MCP-Servers bleibt dem `OrchestrationRealServerCertifier` und den produktiven End-to-End-Kettennachweisen vorbehalten.

**Dokumentierter Permissionspielraum von `smart` (Evidenzbefund):** Der Modus `smart` wurde evidenzbasiert vermessen. Verbotene Built-in-Aktionen erzeugen keine Dateiwirkung; erlaubte interne Vertragsaufrufe laufen ohne Rückfrage. Für die Klasse **fremder/benutzerbezogener MCP-Werkzeuge** gilt der verbindliche **Konsequenzfall (a)**: Ein Aufrufversuch erzeugt einen Permission Request, den die Orchestrierungshülle grundsätzlich mit `cancelled` beantwortet — es entsteht in keinem Fall ein Tool-Effect am fremden Server. Weil Permission Requests in der Orchestrierung niemals interaktiv freigegeben werden, ist die Fremdwerkzeugklasse damit wirksam ausgeschlossen; eine zusätzliche Deny-Regel für Fremdwerkzeuge (Konsequenzfall b) ist nicht erforderlich. Interaktive Freigaben jeder Art sind ausgeschlossen — die Orchestrierungssession ist nicht-interaktiv.

### 0c. Pluginwechsel-Zustandsmaschine

Alle Modus- und Pluginwechsel werden über das prozessweite Singleton `ScmProcessingModeTransitionLock` serialisiert. `ScmProcessingModeService.ChangeModeAsync` folgt der verbindlichen Reihenfolge **Gate → Terminierung → atomares Schreiben → Wiederaufnahme**:

1. **Gate:** Zuerst wird die Zielkonfiguration vollständig geprüft (inkl. Devin-Aktivierungsprobe). Erst bei erfolgreichem Gate beginnt der Wechsel.
2. **Terminierung:** `ProjectOrchestrationSessionManager.BeginPluginSwitchAsync` setzt den Zustand `PluginSwitchInProgress` mit `TargetPluginId` und sperrt zentral alle neuen Starts. Jeder betroffene Host erhält `TerminateForPluginSwitchAsync`: Abbruch des laufenden Prompt-Turns, kontrolliertes Prozessende, MCP-Tokenwiderruf sowie idempotenter Reset nicht quittierter Arbeit mit Unsicherheitsvermerk. Das Budget beträgt 20 s je Host und 90 s insgesamt; eine Überschreitung erzwingt den Prozessbaum-Kill.
3. **Atomares Schreiben:** Erst nach vollständiger Terminierung werden `scm.processing.mode` und `scm.processing.orchestration.plugin` gemeinsam geschrieben (`CommitPluginSwitchAsync`).
4. **Wiederaufnahme:** Betroffene Projekte werden zweistufig wieder angestoßen — über die Merkliste `SuppressedIngestProjectIds` (während des Wechsels unterdrückte Ingest-/Zwischenprompt-Benachrichtigungen) und einen vollständigen idempotenten pending-Rescan aller Projekte. Die Abschlussliste `TerminatedSwitchProjectIds` protokolliert je Projekt den Beendigungsausgang geheimnisfrei im Diagnoseprotokoll.
5. **Rollback:** Schlägt die Terminierung fehl, wird die Auswahl **nicht** geändert. Der Übergang `TerminatingOldSessions → Stable` unter der alten Auswahl stößt denselben zweistufigen Wiederaufnahmeweg an, sodass alle bereits beendeten Projekte ohne App-Neustart und ohne neues Ereignis weiterarbeiten; die Sperrung wird erst nach Abschluss des Wiederanstoßes gelöst.

### 0d. Devin-Recovery und Session-Bindung

Der verbindliche Recovery-Pfad der Devin-Orchestrierung ist der **kontrollierte Neuaufbau**: `session/load` ist nur eine optionale Optimierung vor dem Neuaufbau. Jeder Load-Fehlschlag (inkl. `Session not found`) führt ohne Sperrung zum kontrollierten Neuaufbau mit Wiederherstellungs-Prompt, neuen Session-IDs und Reset/Requeue mit Recovery-/Unsicherheitsvermerk; durable pending Ereignisse werden erneut zugestellt. Zusätzlich schreibt das Backend nach erfolgreichem `session/new` einen atomaren Executable-Fingerprint (`agent-fingerprint.json`: Pfad, SHA-256, Länge, UTC-mtime); ein Fingerprint-Mismatch (z. B. nach einem CLI-Update) unterdrückt den Load fail-closed zugunsten des Neuaufbaus. Session-ID und Plugin-ID werden ausschließlich gemeinsam persistiert bzw. gelöscht; `session/load` bindet nur bei exakt übereinstimmender persistierter Plugin-ID.

### 0e. Plugin-Laufzeitdiagnose

Der Plugin-Kontext ist geheimnisfrei diagnostizierbar: `ProjectOrchestrationHostRuntimeSnapshot` und `ProjectOrchestrationInsight` melden `ActivePluginId`, `ActivePluginDisplayName`, `BoundSessionPluginId` und `PluginRuntimeState` (bereit/aktiv/fehlerhaft). Die Projektdetailansicht zeigt den Status über `OrchestrationPluginStatusText`; die Settings-Laufzeitstatuszeile ergänzt den Plugin-Kontext — bevorzugt den gemeldeten aktiven Kontext, sonst die zuletzt persistierte Auswahl. Zertifizierungsreports, Gate-Gründe und Diagnosetexte laufen durch die zentrale Secret-Redaction (`OrchestrationSecretRedactor` mit prozessweit referenzgezählter Secret-Registrierung an den Session- und Zertifizierungslebenszyklen).

### 1. Laden der Einstellungen beim Öffnen

Auslöser: Anwender öffnet die Einstellungsansicht.

1. `SettingsView.xaml.cs` wird initialisiert; sein `DataContext` wird auf `SettingsViewModel` gesetzt
2. Das `Loaded`-Event triggert `SettingsViewModel.LoadCommand`
3. `SettingsViewModel.LoadAsync(CancellationToken)` wird aufgerufen:
   - `AppSettingService.GetSettingAsync(AppSettingService.DefaultKiPluginKey)` → lädt String-Name des Standard-KI-Plugins
   - `AppSettingService.GetSettingAsync(AppSettingService.DefaultScmPluginKey)` → lädt String-Name des Standard-SCM-Plugins
   - `DarkModeService.GetAvailableModes()` → liefert verfügbare Design-Modi
   - `IPluginManager.GetSourceCodeManagementPlugins()` → liefert Liste aller `IGitPlugin`-Implementierungen
   - `IPluginManager.GetDevelopmentAutomationPlugins()` → liefert Liste aller `IKiPlugin`-Implementierungen
4. Die geladenen Plugin-Namen werden mit den verfügbaren Plugins abgeglichen:
   - Falls gespeicherter SCM-Plugin-Name existiert: `DefaultScmPlugin` wird auf das gefundene Plugin gesetzt
   - Sonst: `DefaultScmPlugin` wird auf das erste Plugin der Liste gesetzt
   - Analog für KI-Plugin
5. Für beide Standard-Plugins werden die Einstellungsgruppen sofort geladen (siehe Schritt 2)

Beteiligte Komponenten:
- `SettingsViewModel.LoadAsync()` — Orchestrierung des Ladevorgangs
- `AppSettingService.GetSettingAsync()` — Laden der gespeicherten Plugin-Namen
- `IPluginManager.GetSourceCodeManagementPlugins()` / `GetDevelopmentAutomationPlugins()` — Plugin-Discover
- `DarkModeService.Current` — aktuelle Design-Einstellung

### 2. Laden der Plugin-Einstellungsgruppen (SCM oder KI)

Auslöser: Plugin-Auswahl wird in ComboBox geändert, oder beim initialen Laden.

1. `SettingsView.xaml` bindet an `ComboBox.SelectionChanged`-Event
2. Code-Behind (`SettingsView.xaml.cs`) ruft den passenden Command auf:
   - Für SCM: `SettingsViewModel.ScmPluginSelectedCommand` mit Parameter `IGitPlugin plugin`
   - Für KI: `SettingsViewModel.KiPluginSelectedCommand` mit Parameter `IKiPlugin plugin`
3. Der Command ruft die private Methode auf:
   - `LoadScmPluginSettings(plugin)` oder `LoadKiPluginSettings(plugin)`
4. Diese Methode führt `LoadPluginSettings(plugin)` aus:
   - `plugin.GetSettingGroups()` wird aufgerufen → liefert `IEnumerable<PluginSettingGroup>` mit Gruppen und Feldern
   - Für jede `PluginSettingGroup`:
     - Eine neue `PluginSettingGroupEntry` wird erstellt (Container für die UI)
     - Für jedes `PluginSettingField` in der Gruppe:
       - `PluginSettingsService.GetValue(plugin, field)` wird aufgerufen → gibt den String-Wert oder `null` zurück
       - Eine neue `PluginSettingEntry` wird erstellt mit dem geladenen Wert
       - Für `Softwareschmiede.Codex.CommandLineParameters` wird `PluginSettingEntry` ohne Default-Fallback erstellt; ein fehlender Credential wird dadurch als leerer Anwenderwert angezeigt
5. Die Liste wird in `SelectedScmPluginSettings` oder `SelectedKiPluginSettings` gespeichert
6. Die Binding-Maschine triggert die XAML-Neurendrung

Beteiligte Komponenten:
- `SettingsView.xaml` — `ComboBox` mit `SelectionChanged`-Event
- `SettingsView.xaml.cs` — Event-Handler, der Command aufruft
- `SettingsViewModel.ScmPluginSelectedCommand` / `SettingsViewModel.KiPluginSelectedCommand` — Commands (RelayCommand<IGitPlugin> / RelayCommand<IKiPlugin>)
- `SettingsViewModel.LoadScmPluginSettings()` / `SettingsViewModel.LoadKiPluginSettings()` — private Methoden
- `SettingsViewModel.LoadPluginSettings()` — generische Methode
- `IPlugin.GetSettingGroups()` — Plugin-definierte Methode
- `PluginSettingsService.GetValue()` — Abruf aus Credential Store
- `PluginSettingGroupEntry` — Hilfsklasse mit Eigenschaften `GroupName` und `Entries`
- `PluginSettingEntry` — Hilfsklasse mit Eigenschaften `Field` und `Value` / `BoolValue`
- `SettingsViewModel.IsCodexCommandLineParameters()` — Codex-spezifische Erkennung für `CommandLineParameters` ohne Default-Fallback

### 3. Rendering von Plugin-Einstellungen in der XAML

Auslöser: `SelectedScmPluginSettings` oder `SelectedKiPluginSettings` wird aktualisiert.

1. `SettingsView.xaml` bindet an `ItemsControl.ItemsSource="{Binding SelectedScmPluginSettings}"` (bzw. `SelectedKiPluginSettings`)
2. Das `ItemsControl` iteriert über jede `PluginSettingGroupEntry`:
   - Für jede Gruppe wird das ItemTemplate gerendert:
     - `TextBlock` zeigt `GroupName` (z. B. "Authentifizierung")
     - Verschachtelte `ItemsControl` iteriert über `Entries` (die `PluginSettingEntry`-Objekte)
3. Für jede `PluginSettingEntry` wird das ItemTemplate gerendert:
   - `TextBlock` zeigt `Field.Label` (Feldbezeichnung)
   - `ContentControl` mit `ContentTemplateSelector="{StaticResource FieldTemplateSelector}"` wird verwendet:
     - `PluginSettingFieldTemplateSelector` untersucht `entry.Field.FieldType`
     - Die entsprechende DataTemplate wird ausgewählt und das Feld gerendert:
       - **Text** → `TextBox` mit Binding `Text="{Binding Value, UpdateSourceTrigger=PropertyChanged}"`
       - **Secret** → `PasswordBox` mit `PasswordChanged`-Event und Code-Behind-Binding zu `entry.Value`
       - **Url** → `TextBox` (wie Text)
       - **Integer** → `TextBox` (ohne Validierungs-Regel; Validierung erfolgt beim Speichern)
       - **Boolean** → `CheckBox` mit Binding `IsChecked="{Binding BoolValue, UpdateSourceTrigger=PropertyChanged}"`
       - **Enum** → `ComboBox` mit `ItemsSource="{Binding Field.EnumOptions}"` und `SelectedValue="{Binding Value, UpdateSourceTrigger=PropertyChanged}"`
       - **FilePath** → `StackPanel` mit `TextBox` und Browse-Button (`OnFileSelectClick`-Handler)
   - `TextBlock` zeigt `Field.Description` (falls vorhanden) mit sekundärer Textfarbe

Beteiligte Komponenten:
- `SettingsView.xaml` — ItemsControl und DataTemplates
- `PluginSettingFieldTemplateSelector` — Klasse in Code-Behind, wählt richtige DataTemplate
- `PluginSettingGroupEntry` — Datenmodell
- `PluginSettingEntry` — Datenmodell
- `PluginSettingField` — Metadaten (Label, Description, FieldType, EnumOptions)
- Verschiedene WPF-Controls — TextBox, PasswordBox, CheckBox, ComboBox, Button

### 4. Speichern der Plugin-Einstellungen und Standard-Plugins

Auslöser: Anwender klickt den Button **Speichern**.

1. `SettingsView.xaml` bindet `SaveCommand="{Binding SaveCommand}"` an Button
2. `SettingsViewModel.SaveCommand` wird ausgelöst → ruft `SaveAsync(CancellationToken)` auf:
3. Validierung aller Felder:
   - `ValidateRequiredFields()` wird aufgerufen:
     - Für jede `PluginSettingEntry` in `SelectedScmPluginSettings` und `SelectedKiPluginSettings`:
       - Falls `Field.IsRequired` und `Value` ist leer → Fehler, Speichern abgebrochen
       - Falls `FieldType == Integer` und `Value` ist keine gültige Ganzzahl → Fehler
       - Falls `FieldType == Enum` und `Value` nicht in `Field.EnumOptions` → Fehler
   - Falls Validierung fehlgeschlagen: `ErrorMessage` wird gesetzt, Methode kehrt zurück
4. Standard-Plugins speichern:
   - `AppSettingService.SetSettingAsync(AppSettingService.DefaultKiPluginKey, DefaultKiPlugin, ct)` → speichert String-Name des KI-Plugins
   - `AppSettingService.SetSettingAsync(AppSettingService.DefaultScmPluginKey, DefaultScmPlugin?.PluginName, ct)` → speichert String-Name des SCM-Plugins
5. Plugin-Einstellungswerte speichern:
   - `SavePluginSettingsAsync(_defaultScmPlugin, _selectedScmPluginSettings)` wird aufgerufen:
     - Für jede `PluginSettingEntry` in den Einstellungsgruppen:
       - `PluginSettingsService.SetValue(plugin, entry.Field, entry.Value)` wird aufgerufen
       - Bei Boolean-Feldern: `entry.BoolValue` wird als "true"/"false" String gespeichert (Konvertierung erfolgt in `SetValue`)
       - Bei Codex-`CommandLineParameters`: Auch ein leerer Wert wird gespeichert, damit entfernte Parameter nicht durch spätere Defaults wiederhergestellt werden
   - Analog für KI-Plugins
6. Weitere Einstellungen speichern:
   - `WorkingDirectorySettingsService.SaveWorkingDirectoryAsync()`
   - `DarkModeService.SetModeAsync()` (wendet Design sofort an)
7. Erfolgsmeldung anzeigen:
   - `SuccessMessage = "Einstellungen gespeichert."`

Beteiligte Komponenten:
- `SettingsViewModel.SaveAsync()` — Orchestrierung
- `SettingsViewModel.ValidateRequiredFields()` — Validierung
- `SettingsViewModel.ValidateRequiredFieldsForSettings()` — Validierung für einzelne Einstellungsgruppen
- `AppSettingService.SetSettingAsync()` — Speichert in `AppSetting`-Tabelle
- `PluginSettingsService.SetValue()` — Speichert in Credential Store
- `WorkingDirectorySettingsService.SaveWorkingDirectoryAsync()` — Speichert Arbeitsverzeichnis
- `DarkModeService.SetModeAsync()` — Wechselt Theme-Ressourcen
- `PluginSettingEntry` — Datenmodell mit `Value` und `BoolValue`

## Diagramm

```mermaid
flowchart TD
    A[Einstellungen öffnen] --> B[LoadAsync aufgerufen]
    B --> C[Plugins laden<br/>IPluginManager.GetSourceCodeManagementPlugins<br/>IPluginManager.GetDevelopmentAutomationPlugins]
    C --> D[Standard-Plugin-Namen laden<br/>AppEinstellungService.GetSetting]
    D --> E[Plugins Lookup:<br/>Name mit verfügbarem Plugin abgleichen]
    E --> F[Initial: Einstellungsgruppen laden<br/>LadePluginEinstellungen für Standard-Plugins]
    F --> G[UI anzeigen: Register SCM und KI]
    G --> H{Benutzer ändert Plugin?}
    H -->|Ja| I[ScmPluginSelectedCommand<br/>oder KiPluginSelectedCommand]
    I --> F
    H -->|Nein| J{Benutzer klickt Speichern?}
    J -->|Nein| K[Benutzer ändert Werte<br/>Echtzeit-Binding]
    K --> J
    J -->|Ja| L[ValidierePflichtfelder]
    L -->|Fehler| M[ErrorMessage anzeigen]
    M --> N[Abbruch]
    L -->|OK| O[Standard-Plugins speichern<br/>AppEinstellungService.SetSetting]
    O --> P[Plugin-Einstellungen speichern<br/>PluginSettingsService.SetValue]
    P --> Q[Weitere Einstellungen speichern<br/>Arbeitsverzeichnis, Design]
    Q --> R[SuccessMessage anzeigen]
```

## Fehlerbehandlung

### Validierungsfehler beim Speichern

Wenn Validierung fehlgeschlagen:
- `ErrorMessage` wird mit sprechender Nachricht gesetzt (z. B. "Pflichtfeld 'API-Schlüssel' darf nicht leer sein")
- Die Methode kehrt sofort zurück, `PluginSettingsService.SetValue()` wird nicht aufgerufen
- Der Anwender sieht die rote Fehlermeldung oben im Dialog
- Die Einstellung wird nicht persistiert

### Fehler beim Laden von Plugins

Falls `IPluginManager` fehlschlägt oder keine Plugins zurückliefert:
- `ScmPlugins` oder `AiPlugins` ist leer
- Die Register zeigen leere ComboBoxes oder deaktivierte Eingabefelder
- Beim Laden eines Standard-Plugin-Namens wird `FirstOrDefault()` aufgerufen → liefert `null`
- `DefaultScmPlugin` / `DefaultAiPlugin` bleiben `null`
- Die UI reagiert mit leeren Einstellungspanels (durch XAML Bindings)

### Fehler beim Speichern in `PluginSettingsService`

Falls `SetValue()` wirft eine Exception:
- Die Exception wird von `SaveAsync()` gecatcht
- `ErrorMessage` wird mit der Exception-Message gesetzt
- Die Methode kehrt zurück, weitere Einstellungen werden nicht gespeichert
- Der Anwender wird über das Fehler-Banner informiert

## Automatisches Herunterfahren (Auto-Shutdown)

### Übersicht

Der `AutoShutdownOrchestrator` (Application-Layer, Singleton) überwacht die Anzahl fachlich laufender Automatisierungen und armiert bei aktiviertem Schalter einen Countdown über die konfigurierte Wartezeit. Läuft der Countdown ab, wird der OS-Shutdown über `ISystemShutdownService` angefordert. Die UI-Seite liegt in `MainWindowAutoShutdownFlow` (Seitenleisten-Fußzeile des `MainWindow`); Persistenz läuft über `AutoShutdownSettingsService` → `AppSettingService` (Key-Value-Tabelle `AppEinstellungen`, keine Migration).

### Ablauf

#### 1. Fachliche Lauf-Zählung

1. `RunningAutomationsCount.CountAsync` öffnet einen DI-Scope (`IServiceScopeFactory`) und lädt Kandidaten über `IActiveWorkItemsService.GetActiveWorkItemsAsync` — die unbegrenzte, gemeinsame Quelle von Anzeige und Zählung, sodass auch laufende Automatisierungen jenseits jeder Anzeigemenge voll mitgezählt werden.
2. Pro Aufgabe wird ein `AiExecutionStatusData` aus `WorkItem.Status`, `ExecutionStatus`, `ActiveRunId`, `LastHeartbeatUtc`, `RunStatus`, `PausedUntilUtc`, `IRunningAutomationStatusSource.GetLiveRunStatus(id)` und `PromptScheduleDispatchService.GetScheduledPromptStatus(id)` befüllt.
3. `AiExecutionStatusClassification.Classify` (aus der App in den Application-Layer verschoben, `public`) liefert den `AiExecutionState`; gezählt wird ausschließlich `Running`.
4. Zusätzlich zählt der Dienst `ScmIncomingEvents` mit Status `Verzögert` (per Verzögerungs-Keyword zurückgestellte SCM-Ereignisse) als ausstehende Automatisierungen — ein laufender Delay-Timer blockiert den Shutdown-Countdown unabhängig von der Aufgabenkandidatenmenge.
5. `MainWindowViewModel` wendet dieselbe Klassifikation (über den `internal` Adapter in `AppConverters.cs`) auf die gemappte `ActiveWorkItemsList` an und setzt `RunningAutomationsCount` — identisches Ergebnis ohne zweite DB-Abfrage.

Beteiligte Komponenten:
- `RunningAutomationsCount` / `IRunningAutomationsCount` — Zählservice
- `AiExecutionStatusClassification`, `AiExecutionStatusData`, `AiExecutionState` — geteilte Klassifikation
- `IActiveWorkItemsService`, `IRunningAutomationStatusSource`, `PromptScheduleDispatchService` — Datenquellen

#### 2. Aktivierung und Optionen (UI → Orchestrator)

1. Checkbox „Nach Leerlauf PC herunterfahren" → `MainWindowAutoShutdownFlow.AutoShutdownEnabled` → `IAutoShutdownOrchestrator.SetEnabled(bool)`; bei `true` wird sofort eine Auswertung angestoßen und der 5-s-Sicherheitstick armiert, bei `false` wird ein laufender Countdown disarmiert.
2. Textbox „Wartezeit (Minuten):" → `AutoShutdownToleranceMinutes`-Setter validiert (`int.TryParse`, 0–`AppSettingService.AutoShutdownMaxToleranceMinutes` = 1440); gültig → `AutoShutdownSettingsService.SaveToleranceMinutesAsync` + `SetOptions(toleranceMinutes, force)`, ungültig → `AutoShutdownToleranceError` sichtbar, nichts wird angewendet.
3. Checkbox „Herunterfahren erzwingen" → `SaveForceAsync` + `SetOptions`.
4. `SetOptions` speichert beide Werte im Orchestrator; bei laufendem Countdown und geänderter Toleranz wird `CountdownEndUtc = now + newTolerance` neu armiert. `Erzwingen` wird erst beim Auslösen ausgewertet.

#### 3. Countdown-Lebenszyklus (Orchestrator)

1. Trigger-Quellen: `IRunningAutomationStatusSource.RunningCountChanged`, `WorkItemRunDataChangedNotifier.RunDataChanged`, periodischer 5-s-Sicherheitstick (`TimeProvider`-Timer, nur solange aktiviert) sowie `SetEnabled`/`SetOptions`. Alle Trigger laufen in die koaleszierte `EvaluateAsync` (`SemaphoreSlim` + Erneut-Flag — parallele Trigger während einer laufenden Auswertung erzeugen höchstens einen Nachlauf).
2. `EvaluateOnceAsync`: `count = await _zaehlung.CountAsync()`; unter `_syncLock`:
   - `count > 0` → `_shutdownTriggered = false`, laufender Countdown wird disarmiert, `StateChanged` gefeuert.
   - `enabled && count == 0 && !_shutdownTriggered && CountdownEndUtc == null` → `CountdownEndUtc = TimeProvider.GetUtcNow() + toleranz`, Countdown-`ITimer` auf die Restlaufzeit armiert.
   - sonst → keine Änderung; ein armiertes Countdown läuft bei unveränderter Anzahl mit dem bestehenden Endzeitpunkt weiter (verhindert Verhungern durch periodische Heartbeat-`RunDataChanged`-Ereignisse).
3. Countdown-Timer-Callback → `OnCountdownElapsedAsync`: Final-Recheck (`enabled` und `CountAsync() == 0`) → `_shutdownTriggered = true`, `StateChanged`, Warn-Log, `ISystemShutdownService.RequestShutdownAsync(force)`. Negativer Recheck → erneute `EvaluateAsync`. Der Shutdown wird pro Null-Phase höchstens einmal ausgelöst.
4. `Dispose`: Abmeldung beider Events, Entsorgung beider `ITimer`.

Beteiligte Komponenten:
- `AutoShutdownOrchestrator` / `IAutoShutdownOrchestrator` — `SetEnabled`, `SetOptions`, `CountdownEndUtc`, `IsEnabled`, Event `StateChanged`
- `TimeProvider` — DI-registriert; `CreateTimer` für Countdown (One-Shot) und Sicherheitstick (5 s); mit `FakeTimeProvider` deterministisch testbar
- `ISystemShutdownService` — OS-Shutdown-Auslösung

#### 4. Countdown-Anzeige (UI)

1. `AutoShutdownUiVisible` (`MainWindowViewModel`) = `RunningAutomationsCount > 0 || AutoShutdownEnabled || AutoShutdownCountdownActive` — der Block bleibt im Countdown sichtbar, damit deaktiviert werden kann; der gesamte Block ist zusätzlich an `IsNavigationExpanded` gebunden (eingeklappte Navigation blendet ihn aus).
2. Orchestrator-Event `StateChanged` → `MainWindowAutoShutdownFlow.RefreshCountdownDisplay` liest `CountdownEndUtc` per Dispatcher: gesetzt → `AutoShutdownCountdownText` („Herunterfahren in X Min. Y Sek." / „X Std. Y Min." / „Y Sek.") und 1-s-`DispatcherTimer` für die Restzeit-Ticks; `null` → Timer gestoppt, Text geleert.
3. Beim Start lädt `LoadSettingsAsync` einmalig die persistierten Nebenwerte (kein Write-Back, kein Enabled) und reicht sie per `SetOptions` an den Orchestrator; ein zwischenzeitlich vom Anwender geänderter Wert wird nicht überschrieben.

#### 5. OS-Shutdown-Auslösung

1. `SystemShutdownService.RequestShutdownAsync(force, ct)` ruft `ResolveShutdownCommand(force)` (`internal`, für Argument-Mapping-Tests).
2. Windows: `shutdown /s /f /t 0` bei `force == true`, sonst `shutdown /s /t 0`. Linux/macOS: bestehende Kommandos unverändert — das Force-Flag hat dort kein Äquivalent.
3. Prozessstart (`UseShellExecute = false`, `CreateNoWindow = true`) + `WaitForExitAsync`; `ExitCode != 0` → `InvalidOperationException` (vom Orchestrator geloggt, Auslöse-Flag zurückgesetzt, Neuauswertung).

#### 6. Testmodus-Aufzeichnung

1. `App.xaml.cs` `ConfigureServices`: Ist `SOFTWARESCHMIEDE_TEST_DB_PATH` gesetzt (wie beim `IProcessStarter`-Testmodus), wird `ISystemShutdownService` → `RecordingSystemShutdownService` registriert, sonst `SystemShutdownService`.
2. `RecordingSystemShutdownService.RequestShutdownAsync` hängt eine Zeile (`erzwingen|utc|pid`) an `system-shutdowns.log` im Verzeichnis der Testdatenbank an — kein Prozessstart, kein OS-Kontakt. Damit kann kein E2E-/Unit-Test ein echtes Herunterfahren auslösen.

### Fehlerbehandlung

- **Zählfehler in `EvaluateOnceAsync`:** Warn-Log, Zustand bleibt unverändert; der nächste Trigger wertet erneut aus.
- **Zählfehler im Final-Recheck:** `CountdownEndUtc` wird zurückgesetzt und neu ausgewertet — der Orchestrator bleibt nicht mit totem One-Shot-Timer hängen.
- **Fehler beim `RequestShutdownAsync`:** Error-Log, `_shutdownTriggered` wird zurückgesetzt und neu ausgewertet — bei einem transienten Fehler kann die nächste Auswertung erneut armieren.
- **Ungültige Wartezeit-Eingabe:** `AutoShutdownToleranceError` sichtbar; weder persistiert noch an den Orchestrator weitergereicht (letzter gültiger Wert bleibt wirksam). `SetOptions` normalisiert negative Werte defensiv auf 0; `GetAutoShutdownToleranceMinutesAsync` clampt gespeicherte Werte auf 0–1440.

## Datenbankpfad-Wechsel

### Übersicht

Die Konfiguration des Datenbankpfads kann nicht in der SQLite-Datenbank selbst liegen (Henne-Ei-Problem: Die Pfadauflösung läuft synchron in `App.xaml.cs`/`ConfigureServices` vor dem Host- und DI-Aufbau). Sie liegt daher als installationsbezogene JSON-Bootstrap-Datei unter `%LocalAppData%\Softwareschmiede\database-path-<installationshash>.json` (Update-überlebend; der Hash bindet sie an das Installationsverzeichnis). Der Wechselvorgang besteht aus der Vorbereitung in der UI-Schicht (Validierung, Drei-Wege-Abfrage, atomares Speichern inkl. ausstehendem Kopiereintrag), einem optionalen Selbst-Neustart und der eigentlichen Kopie beim Start der neuen Instanz — zwingend vor jedem DbContext.

### Ablauf

#### 1. Pfadauflösung beim Start (vor dem Host-Aufbau)

1. `App.StartupAsync` lädt über `DatabasePathConfigurationStore.Load` die Bootstrap-Konfiguration; fehlende, kaputte oder unleserliche Dateien liefern die Default-Konfiguration (`DatabasePathMode.Automatic`, keine ausstehende Kopie) — niemals eine Ausnahme.
2. `DatabasePathResolver.ResolvePath(baseDirectory, testDbPathOverride, configuration)` ermittelt synchron den wirksamen Pfad mit fester Priorität: `SOFTWARESCHMIEDE_TEST_DB_PATH` (Test-Override, höchste Priorität) → `CustomPath` bei Modus `Custom` → automatische Trennung nach Release-Art (produktiver Tag: `%LocalAppData%\Softwareschmiede\softwareschmiede.db`; RC/versionslos: `{baseDirectory}\softwareschmiede.db`, Klassifikation via `UpdatePathChannelResolver.ResolveChannelForTagName` auf `version.json`).

Beteiligte Komponenten:
- `DatabasePathConfigurationStore.Load` / `.ResolveFilePath` — installationsbezogene Bootstrap-Datei, atomare Schreibweise (temporäre Schwesterdatei + Ersetzungs-Move)
- `DatabasePathResolver.ResolvePath` — DI-freie, synchrone Pfadauflösung
- `DatabasePathConfiguration` (`mode`, `customPath`, `pendingCopy`) — Persistenzmodell der Bootstrap-Datei

#### 2. Abarbeitung einer ausstehenden Kopie beim Start

1. `PendingDatabaseCopyProcessor.ProcessPendingCopyAsync` läuft als allererster Schritt in `StartupAsync`, bevor irgendein DbContext des neuen Prozesses existieren kann.
2. Schritte: (a) Prozessende der Altinstanz abwarten (PID aus `SOFTWARESCHMIEDE_RESTART_WAIT_PID`, bounded 60 s), (b) Validierung und Zielkonflikt-Prüfung — eine inzwischen existierende Zieldatei wird niemals überschrieben, (c) Fragment-Bereinigung der temporären Artefakt-Familie, (d) konsistente Kopie über die SQLite-Backup-API in eine GUID-eindeutige Schwesterdatei (beide Verbindungen mit `Pooling=False`), danach atomarer Move auf den Zielpfad (Commit-Point), (e) Entfernen des Kopiereintrags und einmaliges atomares Speichern.
3. Jeder Fehlschlag der Schritte a–e führt einheitlich zum Rollback auf die im Eintrag gespeicherte vorherige Konfiguration (`PreviousMode`/`PreviousCustomPath`) — die Anwendung startet sicher mit dem bisherigen Datenbestand. Keine Ausnahme verlässt den Processor.
4. Nach der MainWindow-Anzeige wertet `App` das Ergebnis aus: Bei `PendingDatabaseCopyOutcome.Rollback` erscheint die MessageBox „Datenbankübernahme fehlgeschlagen" (`BuildDatabaseCopyFailureUserMessage`) mit laienverständlicher, an der Fehlerursache orientierter Handlungsanweisung; technische Details bleiben im Protokoll.

#### 3. Wechselvorbereitung in den Einstellungen

Auslöser: Anwender klickt **Speichern**; der Datenbankpfad-Wechsel wird bewusst als letzter Teilschritt von `SaveAsync` ausgeführt (`ApplyDatabasePathSwitchAsync`), weil ein etwaiger Neustart die Anwendung beendet.

1. `SettingsViewModel.ValidateCustomDatabasePath` — syntaktische Validierung (Pflichtfeld bei Modus `Custom`, auflösbare Umgebungsvariablen via `Environment.ExpandEnvironmentVariables`, absoluter Pfad, keine ungültigen Zeichen, Endung `.db`).
2. `DatabasePathSwitchService.PrepareSwitchAsync(mode, customPath, copyDecisionCallback, ct)`:
   - Ermittelt aktuellen und neuen wirksamen Pfad über `DatabasePathResolver.ResolvePath`. Normalisierter Gleichheitsvergleich (`Path.GetFullPath`, OrdinalIgnoreCase) = „bereits am Ziel" → `NoChange`, keine Kopie.
   - Semantische Zielvalidierung: Das Zielverzeichnis muss erzeug- und beschreibbar sein (Probe mit temporärer Datei `.write-probe-<guid>`, anschließend Bereinigung) — andernfalls `InvalidTarget` mit verständlicher `ErrorMessage`; die Konfiguration bleibt garantiert unverändert.
   - Zieldatei vorhanden → Wiederverwendung ohne Abfrage und ohne Kopie. Quelldatei fehlt → Wechsel wie „Frisch starten" ohne Abfrage.
   - Nur bei „Ziel leer + Quelle vorhanden" entscheidet die Drei-Wege-Abfrage: `WpfDialogService.ShowDatabaseCopyDecisionDialog` zeigt den `DatabaseCopyDecisionDialog` („Übernehmen" / „Frisch starten" / „Abbrechen"; Fenster-Schließen = Abbrechen). Bei `CopyDatabase` wird ein `PendingDatabaseCopy`-Eintrag (Quelle, Ziel, GUID-eindeutiger temporärer Kopierpfad, vorherige Konfiguration für den Rollback) in die Kandidaten-Konfiguration geschrieben.
   - Atomares Speichern der Kandidaten-Konfiguration; Ergebnis `RestartRequired` bzw. `SaveFailed`.
3. Bei `RestartRequired` fragt `IDialogService.ConfirmDialog` („Neustart erforderlich", Ja/Nein). „Nein" ist fachlich korrekt: Die Konfiguration ist bereits atomar gespeichert und wird — samt ausstehender Kopie — beim nächsten regulären Start wirksam. „Ja" ruft `IApplicationRestartService.Restart` (`WpfApplicationRestartService`): Start einer neuen Instanz der eigenen exe (mit `SOFTWARESCHMIEDE_RESTART_WAIT_PID` = eigene PID) und geordnetes Shutdown der laufenden Instanz; scheitert der Prozessstart, wird nicht beendet und eine Fehlermeldung weist auf den manuellen Neustart hin.
4. Bei `Cancelled` werden die Einstellungsfelder auf den gespeicherten Stand zurückgesetzt; Erfolgsmeldung „… Der Datenbankpfad wurde nicht geändert."

Beteiligte Komponenten:
- `SettingsViewModel.ApplyDatabasePathSwitchAsync` / `.ValidateCustomDatabasePath` — UI-Orchestrierung und Validierung
- `DatabasePathSwitchService.PrepareSwitchAsync` — Wechsel-Orchestrierung (Service-Layer, `IDatabasePathSwitchService`)
- `DatabasePathConfigurationService` (`IDatabasePathConfigurationService`) — injizierbarer UI-Zugriff auf den statischen Store, `GetEffectiveDatabasePath` für die Anzeige „Wirksamer Pfad:"
- `DatabasePathModeOption` — feste Auswahlliste mit den sichtbaren Labels „Automatisch getrennt (Standard)" / „Eigener Speicherort"
- `WpfDialogService.ShowDatabaseCopyDecisionDialog` / `DatabaseCopyDecisionDialog` — Drei-Wege-Abfrage (`DatabaseCopyDecision.CopyDatabase` / `.FreshStart` / `.Cancel`)
- `WpfApplicationRestartService` (`IApplicationRestartService`) — Selbst-Neustart

## Diagramm (Datenbankpfad-Wechsel)

```mermaid
flowchart TD
    A[Speichern in den Einstellungen] --> B[ValidateCustomDatabasePath]
    B -->|ungültig| C[ErrorMessage, Abbruch]
    B -->|gültig| D[PrepareSwitchAsync]
    D --> E{Neuer Pfad = bisheriger?}
    E -->|Ja| F[NoChange: nur Konfiguration speichern]
    E -->|Nein| G{Zielverzeichnis beschreibbar?}
    G -->|Nein| H[InvalidTarget: Konfiguration unverändert]
    G -->|Ja| I{Zieldatei vorhanden?}
    I -->|Ja| J[Wiederverwendung ohne Abfrage]
    I -->|Nein| K{Quelldatei vorhanden?}
    K -->|Nein| L[Wie Frisch starten, ohne Abfrage]
    K -->|Ja| M{Drei-Wege-Dialog}
    M -->|Abbrechen| N[Cancelled: Felder zurücksetzen]
    M -->|Frisch starten| L
    M -->|Übernehmen| O[PendingCopy-Eintrag vormerken]
    J --> P[Konfiguration atomar speichern]
    L --> P
    O --> P
    P --> Q{Jetzt neu starten?}
    Q -->|Nein| R[Wirksam beim nächsten Start]
    Q -->|Ja| S[Neue Instanz + Shutdown]
    S --> T[Start: PendingDatabaseCopyProcessor vor Host-Aufbau]
    T --> U{Kopie erfolgreich?}
    U -->|Ja| V[Neuer Pfad aktiv]
    U -->|Nein| W[Rollback auf bisherige Konfiguration + Meldung]
```

### Fehlerbehandlung

- **Kaputte/fehlende Bootstrap-Datei:** `DatabasePathConfigurationStore.Load` fällt konservativ auf `Automatic` zurück — nie eine Ausnahme, nie ein Startverlust.
- **Ungültiges/nicht beschreibbares Ziel:** `InvalidTarget` vor jeder Konfigurationsänderung; die Probedatei wird bereinigt, das ggf. erzeugte leere Verzeichnis bleibt als akzeptierter kosmetischer Nebeneffekt zurück.
- **Abbrechen im Dialog:** `Cancelled` — keine Konfigurationsänderung, kein Neustart, Einstellungsfelder werden auf den gespeicherten Stand zurückgesetzt.
- **Fehlschlag der Kopie beim Start:** einheitlicher Rollback auf die vorherige Konfiguration (`PreviousMode`/`PreviousCustomPath`); die Anwendung startet mit dem bisherigen Datenbestand, die MessageBox „Datenbankübernahme fehlgeschlagen" differenziert die Handlungsanweisung nach Ursache (Altinstanz nicht beendet / Zieldatei inzwischen vorhanden / sonstiger Übertragungsfehler). Scheitert zusätzlich das Rollback-Speichern, weist ein Hinweis in der Meldung darauf hin und der Ausgleich wird beim nächsten Start erneut versucht.
- **Fehlschlag des automatischen Neustarts:** Die Anwendung wird nicht beendet; die Fehlermeldung weist auf den manuellen Neustart hin — die gespeicherte Konfiguration bleibt wirksam.
