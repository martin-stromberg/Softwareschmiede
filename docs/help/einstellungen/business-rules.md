← [Zurück zur Übersicht](index.md)

# Einstellungen — Business Rules

## Standard-Plugin-Verwaltung

**Beschreibung:** Die Anwendung verwaltet Standard-Plugins für SCM- und KI-Operationen separat. Diese Plugins werden bei der Erstellung neuer Aufgaben oder bei automatisierten Workflows als Fallback verwendet.

**Bedingungen:**
- Ein Standard-Plugin wird als String-Name in der `AppSetting`-Tabelle gespeichert
- Der String-Name entspricht der `PluginName`-Eigenschaft des Plugins
- Es können mehrere SCM- und KI-Plugins gleichzeitig installiert sein
- Nicht alle Plugins müssen als Standard-Plugin fungieren

**Verhalten:**
- Beim Laden der Einstellungen: Der gespeicherte Plugin-Name wird mit der verfügbaren Plugin-Liste abgeglichen
  - Falls ein Plugin mit dem Namen existiert → wird als Standard-Plugin selektiert
  - Falls das Plugin nicht mehr existiert → wird ein Fallback verwendet (erstes Plugin der Liste)
  - Falls keine Plugins verfügbar sind → wird kein Standard-Plugin gesetzt (null)
- Beim Speichern: Der Name des gewählten Plugins wird persistiert
- Bei der Verwendung in Workflows: Das Standard-Plugin wird automatisch für neue Aufgaben verwendet, sofern der Anwender keine explizite Auswahl trifft
- Bei der CLI-Auflösung (`PluginSelectionService.ResolveDevelopmentAutomationPluginWithProjectScopeAsync`) bildet die unter `ki.plugin.default` gespeicherte Standard-KI-CLI die letzte Fallback-Stufe hinter Aufgaben-Plugin, Projekt-Standard und gespeichertem Global-Default; der gespeicherte `PluginName` wird dabei auf ein vorhandenes KI-Plugin abgebildet (robust auch per `PluginPrefix`), ohne Treffer wird nichts vermutet

**Umsetzung:**
- `SettingsViewModel.LoadAsync()` — Abgleich von String-Namen mit Plugin-Objekten (Zeile 181-183 für SCM, analog für KI)
- `SettingsViewModel.SaveAsync()` — Speicherung des Plugin-Namens via `AppSettingService.SetSettingAsync()` (Zeile 226)
- `AppSettingService` — Konstanten `DefaultScmPluginKey` und `DefaultAiPluginKey`

## Globaler SCM-Verarbeitungsmodus

**Beschreibung:** Eingehende SCM-Ereignisse werden global entweder klassisch überwacht oder dem smarten projektverankerten Verarbeitungsweg zugeführt. Der Modus steht über den klassischen Dimensionen Beobachtungsweg und Kontomodus. Die globale smarte Aktivierung ist notwendige, aber nicht hinreichende Bedingung: Jedes Projekt benötigt zusätzlich seinen eigenen aktivierten Schalter `SmartOrchestrationEnabled`.

**Bedingungen:**

- Standard- und Migrationswert ist `ClassicMonitoring`; fehlende oder unbekannte Persistenzwerte sind klassisch
- Smarte Aktivierung ist nur zulässig, wenn die GitHub-App vollständig eingerichtet ist, die Rechte-/Webhook-Migrationsdiagnose erfolgreich und ohne fehlende Voraussetzungen vorliegt, keine Repository-Mehrfachzuordnung besteht und das ausgewählte Orchestrierungs-Plugin zertifiziert nachweisbar ist
- Der v1-Katalog enthält `github-copilot-cli` mit versionsfester nativer Copilot CLI 1.0.125 sowie `devin-acp` mit kompatibilitätsbasierter Aktivierungsprobe; unbekannte Plugins, Shims, abweichende Copilot-Versionen oder eine nicht bestandene Devin-Probe werden nicht akzeptiert
- Der globale Orchestrierungs-Prompt ist auf höchstens 64 KiB UTF-8 begrenzt; für die Ereignisverarbeitung eines Projekts muss er oder der projektbezogene Prompt nichtleer sein

**Verhalten:**

- Eine verweigerte smarte Aktivierung zeigt alle erkannten Gründe und verändert den bisher wirksamen Modus nicht; es entsteht keine halb gespeicherte Modusentscheidung
- Im smarten Modus sind klassischer Pull-/Inbox-Abruf, Kontomodus, Trigger-/Verzögerungs-Keyword und klassische Prompt-Anhänge außer Kraft und ausgeblendet; die `scm.prompt.append.*`-Anhänge werden weder ausgewertet noch migriert, ihre persistierten Werte bleiben aber erhalten
- Auch im global aktivierten smarten Modus werden Ereignisse deaktivierter Projekte nicht verarbeitet; sie werden an der projektbezogenen Ingestion nachvollziehbar abgelehnt. Der sichere Default `false` gilt für Bestands- und Neuprojekte, die Aktivierung ist bewusster Opt-in in der Projektdetailansicht und wirkt ohne Neustart
- Ein smarter Laufzeitfehler wird sichtbar gemeldet und führt niemals zu klassischem Pull-Fallback oder automatischem Moduswechsel
- Beim smart→klassisch-Wechsel wird zuerst der klassische Modus samt Resume-Watermark durable gespeichert, danach der kontrollierte Orchestrierungsabschluss gestartet. Klassische `sinceUtc`-Berechnungen fallen nicht vor diesen Watermark zurück
- Bereits laufende bzw. wegen Kommunikationsfehler/Neustart rückgestellte zugestellte Orchestrierungsereignisse werden abgeschlossen; neue, niemals zugestellte Pending-Ereignisse werden im Drain nicht mehr gestartet. Externe CLI-/Aufgabenläufe außerhalb der Orchestrierungssession werden nicht beendet

**Umsetzung:**

- `ScmProcessingModeService` — einzige produktive Schreibstelle, Gating, Übergangsorchestrierung und Anzeigetext
- `AppSettingService.GetScmProcessingModeAsync()` — fail-safe klassische Auswertung und eingeschränkte Legacy-Kompatibilität des internen Schalters ohne expliziten produktiven Wert
- `OrchestrationPluginCertificationService` — fail-closed pluginspezifische Zertifizierung (native Copilot-Versionsprobe oder Devin-Aktivierungsprobe)
- `SmartOrchestrationIngestionService` — monotone `ProjectOrchestrationStreamWatermark`-Fortschreibung
- `ProjectOrchestrationSessionManager.BeginControlledCompletionAsync()` / `ProjectOrchestrationSessionHost.BeginControlledCompletion()` — persistenter bzw. in-memory Drain
- `ScmEventMonitoringService`, `ScmWorkOrderPullService`, `ScmSmartWorkOrderPullService` — harte modusbasierte Ein-/Aus-Schlüsse
- `SettingsViewModel` / `SettingsView` — modusabhängige Sichtbarkeit, Validierung und verständliche Fehleranzeige

## Plugin-Einstellungen-Verwaltung

**Beschreibung:** Jedes Plugin kann eine Liste von konfigurierbare Einstellungsgruppen definieren. Diese Einstellungen sind Plugin-spezifisch und werden vom Plugin selbst via `GetSettingGroups()` definiert.

**Bedingungen:**
- Ein Plugin implementiert `GetSettingGroups()` und liefert eine Liste von `PluginSettingGroup`-Objekten
- Jede Gruppe ist eine logische Zusammenfassung von zusammenhängenden Feldern (z. B. "Authentifizierung", "Limits")
- Jedes Feld hat einen eindeutigen `Key`, eine Beschreibung, einen Typ und optionale Validierungsregeln
- Einstellungswerte werden im Windows Credential Store gespeichert (für Sicherheit)

**Verhalten:**
- Beim Plugin-Wechsel: Die neuen Einstellungsgruppen werden via `GetSettingGroups()` abgerufen
  - Für jedes Feld wird der aktuelle Wert via `PluginSettingsService.GetValue()` geladen (falls vorhanden)
  - Die Felder werden in der UI gerendert, basierend auf ihrem `FieldType`
- Beim Laden von Codex-`CommandLineParameters`: Ein fehlender gespeicherter Wert bleibt leer; ein eventuell deklarierter `DefaultValue` wird nicht als Anwenderwert angezeigt
- Beim Speichern: Jeder Wert wird validiert, dann via `PluginSettingsService.SetValue()` persistiert
  - Boolean-Werte werden zu "true"/"false" Strings konvertiert
  - Andere Typen werden als String gespeichert
  - Ein leerer Codex-`CommandLineParameters`-Wert wird gespeichert, damit die Anwenderentscheidung "keine zusätzlichen Parameter" nicht später durch automatische Defaults überschrieben wird
- Beim Laden: Alle Werte werden als String aus dem Credential Store abgerufen; die UI interpretiert sie basierend auf `FieldType`

**Umsetzung:**
- `SettingsViewModel.LoadPluginSettings()` — Abruf von `GetSettingGroups()` und Wertladung (Zeile 269-279)
- `SettingsViewModel.SavePluginSettingsAsync()` — Speicherung aller Werte (Zeile 281-293)
- `PluginSettingsService.GetValue()` / `SetValue()` — Interface zu Credential Store
- `PluginSettingEntry` — übernimmt `DefaultValue` nur, wenn der Aufrufer Defaults für dieses Feld zulässt
- Feldtypen: `PluginSettingFieldType` Enum (Text, Secret, Url, Integer, Boolean, Enum, FilePath, CommandLineParameters)

## Codex-Kommandozeilenparameter

**Beschreibung:** Das Feld `CommandLineParameters` des Plugins mit Prefix `Softwareschmiede.Codex` beschreibt zusätzliche Argumente für die Codex CLI. Diese Argumente gelten als explizite Anwenderkonfiguration und dürfen nicht automatisch ergänzt, zurückgesetzt oder aus Plugin-Defaults abgeleitet werden.

**Bedingungen:**
- Das betroffene Plugin hat `PluginPrefix == "Softwareschmiede.Codex"`
- Das betroffene Feld hat `Key == "CommandLineParameters"`
- Die Sonderbehandlung gilt nicht für gleichnamige Felder anderer Plugins

**Verhalten:**
- Ist ein Wert im Credential Store vorhanden, wird exakt dieser Wert in der UI angezeigt und beim CLI-Start verwendet
- Ist kein Wert gespeichert, bleibt das Feld in der Settings-UI leer
- Entfernt ein Anwender vorhandene Parameter und speichert, wird der leere Wert als bewusste Anwenderentscheidung persistiert
- Automatische Defaults oder technisch vermutete Codex-Parameter werden weder angezeigt noch beim Speichern als echter Anwenderwert übernommen

**Umsetzung:**
- `SettingsViewModel.IsCodexCommandLineParameters()` — erkennt ausschließlich `Softwareschmiede.Codex.CommandLineParameters`
- `SettingsViewModel.LoadPluginSettings()` — übergibt für dieses Feld `useDefaultValue: false`
- `PluginSettingEntry` — initialisiert den UI-Wert ohne Default-Fallback, wenn `useDefaultValue` deaktiviert ist
- `CliAiPluginBase.AppendCommandLineParameters()` — hängt nur nicht-leere gespeicherte Credential-Werte an die Prozessargumente an

## Validierung vor dem Speichern

**Beschreibung:** Alle Einstellungswerte werden vor dem Speichern validiert. Validierungsfehler werden dem Anwender angezeigt, und der Speichervorgang wird abgebrochen.

**Bedingungen:**
- Ein Feld kann `IsRequired=true` sein (Pflichtfeld)
- Ein Feld vom Typ `Integer` muss eine gültige Ganzzahl sein (wenn nicht leer)
- Ein Feld vom Typ `Enum` muss einen Wert aus `EnumOptions` enthalten (wenn nicht leer)
- Längenwerte und Format-Validierungen sind nicht standardisiert; können vom Plugin via Custom-Logik definiert werden

**Verhalten:**
- Wenn Validierung fehlgeschlagen:
  - `ErrorMessage` wird mit einer sprechenden Nachricht gesetzt
  - Der Speichervorgang stoppt, kein Wert wird persistiert
  - Die Nachricht wird dem Anwender angezeigt
- Wenn Validierung erfolgreich:
  - Alle Werte werden persistiert
  - Eine Erfolgsmeldung wird angezeigt
  - Die Einstellungen sind sofort verfügbar

**Umsetzung:**
- `SettingsViewModel.ValidateRequiredFields()` — Orchestriert die Validierung (Zeile 295-299)
- `SettingsViewModel.ValidateRequiredFieldsForSettings()` — Konkrete Validierungslogik (Zeile 301-333)
  - Zeilen 307-311: Pflichtfeld-Validierung
  - Zeilen 313-319: Integer-Typ-Validierung
  - Zeilen 321-328: Enum-Wert-Validierung

## Theme-Konsistenz bei Eingabekomponenten

**Beschreibung:** Alle Eingabekomponenten (TextBox, CheckBox, ComboBox, PasswordBox, Button) verwenden zentrale Dark-Mode-Farben aus `DarkTheme.xaml` / `LightTheme.xaml`. Dies garantiert eine konsistente Benutzeroberfläche in beiden Themes.

**Bedingungen:**
- Alle Styles verwenden `DynamicResource` statt `StaticResource` für Farben
- Komponenten-Styles sind zentral in den Theme-ResourceDictionaries definiert
- Hover- und Selected-States nutzen konsistente Akzent-Farben
- Text- und Background-Farben werden dynamisch basierend auf dem aktiven Theme bestimmt

**Verhalten:**
- Beim Design-Wechsel (z. B. von Hell zu Dunkel):
  - `DarkModeService.SetMode()` wird aufgerufen
  - Das WPF-`ResourceDictionary` wird zwischen `LightTheme.xaml` und `DarkTheme.xaml` gewechselt
  - Alle Komponenten mit `DynamicResource` Bindings aktualisieren sofort ihre Farben
  - Keine Komponente-Renderung, nur Farb-Wechsel
  - Der Theme-Wechsel erfolgt nahezu zeitlos
- Während der Benutzerinteraktion (z. B. Hover über Button):
  - WPF-Triggers in den Styles ändern die Überlagerungsfarbe (`#20FFFFFF` für leichtes Highlight)
  - Der Trigger-Zustand ist unabhängig vom aktuellen Theme

**Umsetzung:**
- `DarkTheme.xaml` / `LightTheme.xaml` — Zentrale Theme-Definition mit Farben und Styles (Zeilen 221-242 in DarkTheme für Label und CheckBox)
- `SettingsView.xaml` — Verwendet `{DynamicResource}` Bindings überall (z. B. Zeile 6, 78, 183, etc.)
- `DarkModeService.SetModeAsync()` — Wechselt das aktive ResourceDictionary

## Plugin-Einstellungen beim Plugin-Wechsel

**Beschreibung:** Wenn ein Anwender zwischen Plugins wechselt, werden die Einstellungen des neuen Plugins geladen und angezeigt, während die Einstellungen des alten Plugins erhalten bleiben.

**Bedingungen:**
- Der Anwender hat bereits ein SCM- oder KI-Plugin ausgewählt und dessen Einstellungen modifiziert
- Der Anwender wechselt zu einem anderen Plugin
- Die modifizierten Werte des bisherigen Plugins sind noch nicht gespeichert

**Verhalten:**
- Beim Wechsel zu einem neuen Plugin:
  - Die UI zeigt sofort die Felder des neuen Plugins (lazy Load)
  - Die Werte des vorherigen Plugins bleiben im ViewModel erhalten (nicht verloren)
  - Wenn der Anwender auf "Speichern" klickt, werden **alle** gemodifizierten Werte persistiert
  - Falls der Anwender auf "Verwerfen" klickt, werden **alle** Änderungen verworfen (inkl. des vorherigen Plugins)
  - Wenn der Anwender zurück zum vorherigen Plugin wechselt, sieht er seine modifizierten Werte wieder

> **Hinweis:** Dies unterscheidet sich von der häufigen UI-Praxis, Änderungen sofort beim Wechsel zu persistieren. Hier werden Änderungen erst beim expliziten "Speichern" persistiert, um Konsistenz zu wahren.

**Umsetzung:**
- `SettingsViewModel.ScmPluginSelectedCommand` / `SettingsViewModel.KiPluginSelectedCommand` — Commands für Plugin-Wechsel
- `SettingsViewModel.LoadScmPluginSettings()` / `SettingsViewModel.LoadKiPluginSettings()` — Laden der neuen Einstellungen ohne die alten zu löschen
- `SelectedScmPluginSettings` / `SelectedKiPluginSettings` — Properties die in der UI gebunden sind und bei Plugin-Wechsel aktualisiert werden
- `SaveAsync()` — Speichert **alle** aktuellen Einstellungen (von beiden Plugins, falls beide modifiziert wurden)

## Arbeitsverzeichnis und Standardpfad

**Beschreibung:** Das Arbeitsverzeichnis bestimmt, wo lokal geklonte Repositories gespeichert werden. Ist kein Verzeichnis konfiguriert oder ungültig, wird ein Fallback verwendet.

**Bedingungen:**
- Der Anwender gibt einen lokalen Dateisystem-Pfad ein (z. B. `C:\Projekte`)
- Das Verzeichnis muss physisch auf dem System vorhanden sein oder beschreibbar sein
- Ist kein Arbeitsverzeichnis konfiguriert, wird das Temp-Verzeichnis des Systems verwendet

**Verhalten:**
- Bei der Eingabe: Keine Validierung in der UI (der Anwender kann jeden Pfad eingeben)
- Beim Speichern: Der Pfad wird als String persistiert
- Bei der Verwendung: `WorkingDirectorySettingsService` verwaltet den Pfad
  - Falls der Pfad ungültig oder nicht beschreibbar ist, wird auf das Temp-Verzeichnis zurückgegriffen
  - Der Fallback wird im Aufgabenprotokoll dokumentiert

**Umsetzung:**
- `SettingsViewModel.WorkingDirectory` — Property mit bidirektionaler Bindung (Zeile 33-37)
- `WorkingDirectorySettingsService.SaveWorkingDirectoryAsync()` — Persistierung (aufgerufen in Zeile 224)
- `WorkingDirectorySettingsService.GetWorkingDirectoryAsync()` — Laden mit Fallback-Logik

## Automatisches Herunterfahren — Zählung „laufend"

**Beschreibung:** Der Auto-Shutdown zählt nicht rohe Prozess-Handles, sondern denselben fachlichen Zustand wie die Statusanzeige auf den Aufgabenkacheln — nur so stimmen Anzeige und Countdown-Auslöser überein.

**Bedingungen:**
- Gezählt wird ausschließlich der klassifizierte Zustand `AiExecutionState.Running` über die gemeinsame `AiExecutionStatusClassification`
- `Waiting` (z. B. auf Eingabe wartende Session), `Paused`, `PromptQueued` und `Ready` zählen nicht als laufend
- Eine pausierte Aufgabe mit physikalisch noch laufendem CLI-Prozess zählt nicht (Pause überlagert Running); ein physisch wartender Prozess im Zustand „Wartet" verhindert den Shutdown nicht
- Zusätzlich zählt jedes SCM-Inbox-Ereignis im Status `Verzögert` (per Verzögerungs-Keyword zurückgestellte Zustellung) als eine ausstehende Automatisierung — ein ausstehender Delay-Timer blockiert den Countdown unabhängig vom Aufgabenzustand

**Verhalten:**
- Der Countdown startet erst, wenn die fachliche Anzahl auf 0 fällt — nicht beim Wegfall des letzten Prozess-Handles
- Wartende oder pausierte Sessions werden beim OS-Shutdown mit beendet (bei „Herunterfahren erzwingen" zwangsweise)

**Umsetzung:** `RunningAutomationsCount.CountAsync` — wendet `AiExecutionStatusClassification.Classify` auf die unbegrenzte Kandidatenmenge von `IActiveWorkItemsService.GetActiveWorkItemsAsync` an (gemeinsame Quelle von Anzeige und Zählung; gleiche Semantik wie `MainWindowViewModel.RunningAutomationsCount` auf der Seitenleisten-Liste) und addiert die Anzahl der `ScmIncomingEvents` mit Status `Verzögert`.

## Automatisches Herunterfahren — Countdown-Semantik

**Beschreibung:** Jedes Statuswechsel-Ereignis bricht nicht blind den Countdown ab, sondern löst eine koaleszierte Neuauswertung aus. Das verhindert, dass periodische Heartbeat-Ereignisse einen armierten Countdown unendlich verlängern, ohne den Schutz vor einem Shutdown auf veraltetem Zustand aufzugeben.

**Bedingungen:**
- Trigger: `RunningCountChanged`, `RunDataChanged`, 5-s-Sicherheitstick, `SetEnabled`/`SetOptions`
- Der Auto-Shutdown muss aktiviert sein (`SetEnabled(true)`)

**Verhalten:**
- Neuauswertung ergibt Anzahl > 0 → Countdown disarmiert; bei Rückkehr auf 0 wird ein neuer, voller Countdown armiert
- Neuauswertung ergibt weiterhin Anzahl 0 → ein bereits armiertes Countdown läuft mit dem bestehenden Endzeitpunkt weiter (kein Zurücksetzen)
- Deaktivieren (`SetEnabled(false)`) disarmiert den Countdown sofort
- Änderung der Wartezeit bei laufendem Countdown armiert ihn ab sofort mit dem neuen Wert neu
- Der Shutdown wird pro Null-Phase höchstens einmal ausgelöst (`_shutdownTriggered`); vor der Auslösung erfolgt ein Final-Recheck der Anzahl
- Kein Abbruch-Dialog nach Auslösung — die Wartezeit ist die vorgesehene Abbruchmöglichkeit; endet die App vor Ablauf, wird kein Shutdown ausgelöst

**Umsetzung:** `AutoShutdownOrchestrator.EvaluateAsync`/`OnCountdownElapsedAsync` (koaleszierte Auswertung mit `SemaphoreSlim` + Erneut-Flag; `TimeProvider`-Timer).

## Automatisches Herunterfahren — Persistenz und Erzwingen

**Beschreibung:** Wartezeit und Erzwingen sind dauerhafte Anwendereinstellungen; die Aktivierung ist bewusst ein Sitzungsschalter.

**Bedingungen:**
- Schlüssel `autoshutdown.toleranceMinutes.minuten` (int, Standard `5`, Clamp 0–1440) und `autoshutdown.force` (bool, Standard `false`)
- Die Aktivierungs-Checkbox wird nicht persistiert — Sicherheitsaspekt: kein „vergessenes" Arming nach Neustart

**Verhalten:**
- Beim Start werden Wartezeit und Erzwingen einmalig geladen und vorausgewählt; ein zwischenzeitlich vom Anwender geänderter Wert wird nicht überschrieben
- Ungültige Wartezeit-Eingaben werden in der UI abgelehnt (Fehlertext, letzter gültiger Wert bleibt wirksam)
- „Herunterfahren erzwingen" wirkt nur unter Windows (`/f`-Flag); Linux/macOS haben kein Äquivalent und fahren regulär herunter

**Umsetzung:** `AppSettingService` (`AutoShutdownForceKey`, `AutoShutdownToleranceMinutesKey`, `AutoShutdownDefaultToleranceMinutes`, `AutoShutdownMaxToleranceMinutes`), `AutoShutdownSettingsService` (Singleton → Scope), `SystemShutdownService.ResolveShutdownCommand`.

## Datenbankpfad-Auflösung — Prioritäten

**Beschreibung:** Der wirksame Datenbankpfad wird synchron vor dem Host-Aufbau aufgelöst. Die Konfiguration liegt bewusst nicht in der SQLite-Datenbank selbst (Henne-Ei-Problem), sondern in einer installationsbezogenen JSON-Bootstrap-Datei.

**Bedingungen:**
- Die Test-Umgebungsvariable `SOFTWARESCHMIEDE_TEST_DB_PATH` hat höchste Priorität und wird von der Konfiguration nie verdrängt
- Der konfigurierte Modus `Custom` greift nur bei nicht-leerem `CustomPath`
- Fehlende, kaputte oder unleserliche Bootstrap-Dateien gelten als Default-Konfiguration (`Automatic`)

**Verhalten:**
- Test-Override gesetzt: dieser Pfad, unverändert
- Modus `Custom` mit Pfad: der konfigurierte Pfad
- Sonst: automatische Trennung nach Release-Art — produktiver Tag: `%LocalAppData%\Softwareschmiede\softwareschmiede.db`; RC/versionslos: Datenbank im Anwendungsverzeichnis

**Umsetzung:** `DatabasePathResolver.ResolvePath` (statisch, DI-frei), `DatabasePathConfigurationStore` (Ablage `%LocalAppData%\Softwareschmiede\database-path-<installationshash>.json`, atomare Schreibweise über temporäre Schwesterdatei), `UpdatePathChannelResolver.ResolveChannelForTagName` für die Release-Klassifikation.

## Datenbankpfad-Wechsel — Übernahme-Entscheidung

**Beschreibung:** Beim Wechsel des wirksamen Pfads entscheiden allein die Dateilagen an Quelle und Ziel, ob und welche Abfrage erfolgt. Die Übernahme ist eine reine Kopie — keine Migration, kein Verschieben, keine Zusammenführung.

**Bedingungen:**
- Ein „Wechsel" liegt nur vor, wenn sich der neu wirksame Pfad normalisiert vom bisherigen unterscheidet (Schreibweise-Gleichheit = kein Wechsel)
- Die Zielvalidierung (Verzeichnis erzeug- und beschreibbar, Probe mit temporärer Datei) läuft vor jeder Konfigurationsänderung — bei `InvalidTarget` bleibt die Konfiguration garantiert unverändert

**Verhalten:**
- Zieldatei vorhanden: Wiederverwendung ohne Abfrage und ohne Kopie — die vorhandene Datenbank wird nie überschrieben
- Zieldatei fehlt + Quelldatei vorhanden: Drei-Wege-Abfrage — „Übernehmen" (ausstehende Kopie beim Neustart), „Frisch starten" (leere Datenbank durch den regulären Migrationslauf), „Abbrechen" (keine Konfigurationsänderung, kein Neustart)
- Quelldatei fehlt: nichts übernehmbar — der Wechsel läuft wie „Frisch starten" ohne Abfrage
- Die Quelldatei wird kopiert, nie gelöscht oder verschoben — der bisherige Datenbestand bleibt am alten Pfad erhalten

**Umsetzung:** `DatabasePathSwitchService.PrepareSwitchAsync`, `WpfDialogService.ShowDatabaseCopyDecisionDialog` (`DatabaseCopyDecision.CopyDatabase`/`.FreshStart`/`.Cancel`).

## Datenbankpfad-Wechsel — Wirksamwerden und Kopie-Zeitpunkt

**Beschreibung:** Der Wechsel wird grundsätzlich erst nach einem Neustart wirksam. Die Kopie erfolgt nicht aus der laufenden Instanz (deren SQLite-Handles die Datei offen halten), sondern als ausstehender Eintrag beim Start der neuen Instanz — vor jedem DbContext.

**Bedingungen:**
- Die Konfiguration inklusive `PendingCopy`-Eintrag wird bereits beim Speichern atomar persistiert — die Entscheidung ist damit verbindlich, unabhängig von der Neustart-Antwort
- Beim Neustart übernimmt die neue Instanz die PID der Altinstanz (`SOFTWARESCHMIEDE_RESTART_WAIT_PID`) und wartet bounded (60 s) auf deren Prozessende

**Verhalten:**
- „Jetzt neu starten? — Nein": keine Verwerfung, sondern Wirksamwerden beim nächsten regulären Start — eine ausstehende Kopie wird dann ebenfalls abgearbeitet
- Jeder Fehlschlag der Kopie (inkl. Timeout des Wartens oder inzwischen existierender Zieldatei) führt einheitlich zum Rollback auf die im Eintrag gespeicherte vorherige Konfiguration — die Anwendung startet sicher mit dem bisherigen Datenbestand und zeigt eine verständliche Meldung; keine Ausnahme verlässt den Processor
- Mehrinstanz: Die Konfiguration ist installationsbezogen; bereits geöffnete andere Fenster wechseln nicht mit und arbeiten bis zu ihrem eigenen Neustart mit ihrem bisherigen Datenbestand

**Umsetzung:** `PendingDatabaseCopyProcessor.ProcessPendingCopyAsync` (SQLite-Backup-API in GUID-eindeutige Schwesterdatei, `Pooling=False`, atomarer Move als Commit-Point), `WpfApplicationRestartService` (`IApplicationRestartService`), `App.StartupAsync`/`BuildDatabaseCopyFailureUserMessage`.
