# Bestandsaufnahme: Einstellungen, WPF-UI und Projekt-/Repository-Zuordnung (Issue #549)

Teilbereich der Gesamt-Bestandsaufnahme zum Verarbeitungsmodus „Smarte Orchestrierung".
Stand: Branch `task/issue-549-…`, keine Quellcodeänderungen. Alle Angaben belegt durch Datei-/Typreferenzen.

---

## 1. Einstellungsinfrastruktur

### 1.1 AppSettingService — generischer Key-Value-Speicher

`src/Softwareschmiede/Application/Services/AppSettingService.cs` (778 Zeilen)

- Persistiert alle Einstellungen als Key-Value-Paare in der Tabelle `AppSettings` (`Domain/Entities/AppSetting.cs`), Schlüssel sind `public const string`-Felder am Service selbst.
- Lesen/Schreiben: `GetSettingAsync`/`SetSettingAsync` (Z. 178/206), typisierte Varianten `GetIntSettingAsync`, `GetBoolSettingAsync`, `SetIntSettingAsync`, `SetBoolSettingAsync`. Enum-Werte werden als **int** gespeichert (z. B. `SetScmObservationModeAsync`, Z. 357).
- **Kein Änderungsbenachrichtigungsmechanismus** auf Service-Ebene; die Laufzeitdienste lesen die Werte zyklisch neu (daher „wirkt ohne Neustart").
- Vorbild für den neuen Verarbeitungsmodus: die Kombination aus Schlüssel-Konstante + typsicherem Getter/Setter mit Fallback auf einen Default bei fehlendem/ungültigem Wert (Muster in `GetScmObservationModeAsync`, Z. 345–351: `int.TryParse` + `Enum.IsDefined`, sonst Fallback).

### 1.2 Bestehende, für Issue #549 relevante Schlüssel

| Schlüssel-Konstante | Wert | Bedeutung |
|---|---|---|
| `ScmMonitoringEnabledKey` | `scm.monitoring.enabled` | Laufzeit-Schalter SCM-Ereignisüberwachung (Default an) |
| `ScmAccountModeKey` | `scm.monitoring.accountmode` | Kontomodus (`ScmAccountMode` als int, Z. 117) |
| `ScmObservationModeKey` | `scm.observation.mode` | Beobachtungsweg (`ScmObservationMode` als int, Z. 121) |
| `ScmTriggerKeywordKey` | `scm.trigger.keyword` | Trigger-Keyword (Default `$Softwareschmiede`) |
| `ScmDelayKeywordKey` | `scm.delay.keyword` | Verzögerungs-Keyword (Default `#verzögert`) |
| `ScmPromptAppendGeneral/Issue/IssueComment/PullRequest/PullRequestCommentKey` | `scm.prompt.append.*` | Prompt-Anhänge pro Ereignisart |
| `ScmTaskCompletionEnabledKey` / `…WaitMinutesKey` / `…CheckModeKey` | `scm.taskcompletion.*` | Abschlussüberwachung |
| `ScmIssuePreparationEnabledKey` / `…PluginKey` / `…CommentEnabledKey` | `scm.issueaufbereitung.*` | Issue-Aufbereitung inkl. eigenem KI-Plugin — **direktes Vorbild für die Orchestrierungs-Plugin-Auswahl** |
| `DefaultAiPluginKey` | `ki.plugin.default` | Globale Standard-CLI |
| `IdePluginOrderKey` | `plugins.ide.order` | IDE-Plugin-Reihenfolge |

### 1.3 ScmObservationMode / ScmAccountMode — die zwei bestehenden Modus-Dimensionen

- `src/Softwareschmiede/Domain/Enums/ScmObservationMode.cs`: `InboxPull = 0` (Default, rückwärtskompatibel), `GitHubApp = 1`. Dokumentiert ausdrücklich: wirkt nur auf die Beobachtungsquelle, „die Keyword-basierte Auslösung im Ereigniskern bleibt in beiden Modi unverändert" — genau die Dimension, die Issue #549 als „Verarbeitungsmodus" neu einführen will, existiert also noch nicht.
- `src/Softwareschmiede.Plugin.Contracts/Domain/Enums/ScmAccountMode.cs` (Achtung: liegt im Plugin.Contracts-Projekt, nicht im Haupt-Domain-Projekt): `UserAccount = 0`, `SeparateAccount = 1`. Gilt nur für Ereignispfade; Nicht-Ereignis-APIs laufen immer unter dem Benutzerkonto.
- `src/Softwareschmiede/Application/Services/ScmObservationModeService.cs` (49 Zeilen): `IsInboxPullReplacedAsync(pluginPrefix)` — der Pull-Abruf für GitHub ruht nur, wenn Modus `GitHubApp` **und** die serverseitige Einrichtung über `IGitHubAppAdminService.GetStatusAsync` bestätigt vollständig ist (`status.Value.IsComplete`). Jeder unklare Zustand → Pull bleibt aktiv (Fail-safe). Für die smarte Orchestrierung ist dieses Muster relevant, aber invertiert: der smarte Modus darf nach Vorgabe **nur** mit GitHub-App laufen, ein automatischer Fallback ist dort ausdrücklich untersagt.

### 1.4 PluginSelectionService — KI-Plugin-Auflösung

`src/Softwareschmiede/Application/Services/PluginSelectionService.cs`

- Auflösungskette für KI-Plugins: `ResolveDevelopmentAutomationPluginWithProjectScopeAsync` (Z. 103): Aufgaben-Plugin → Projekt-Default (`plugins.default.*` via `PluginDefaultSettingsService`) → Global-Default → `AppSettingService.DefaultAiPluginKey`; `null` → UI zeigt Plugin-Auswahl-Dialog.
- Aktivierungsbewusste Variante `ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync` (Z. 137): ignoriert deaktivierte/nicht installierte Zuordnungen und meldet sie als `AiPluginResolution.IgnoredPluginPrefixes` — Vorbild für die Orchestrierungs-Plugin-Auflösung (das gewählte Orchestrierungs-Plugin könnte später deaktiviert werden).
- `GetAvailableAiPluginPrefixesAsync` (Z. 62) liefert die Prefixe aller aktivierten KI-Plugins — wiederverwendbar für eine ComboBox „KI-Plugin für die Orchestrierung".
- `PluginActivationService` (aktivierte Plugins) und `PluginDefaultSettingsService` (gespeicherte Defaults) sind die beiden fachlichen Bausteine dahinter.

**Vorbild direkt in den Settings:** Die Issue-Aufbereitung implementiert bereits eine modus-/funktionsgebundene KI-Plugin-Auswahl: `SettingsViewModel.SelectedIssuePreparationAiPlugin` mit `IssuePreparationAiPluginOptions` (Z. 610–618), erster Eintrag = „Globale Standard-CLI verwenden" (Fallback). Das ist exakt das UI-/Persistenzmuster, das für „KI-Plugin für die Orchestrierung" zu kopieren ist.

---

## 2. SettingsViewModel / SettingsView — Anzeige und Editieren

### 2.1 Aufbau

- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs` (1870 Zeilen), `src/Softwareschmiede.App/Views/SettingsView.xaml` (1198 Zeilen) + `SettingsView.xaml.cs`.
- Die View ist ein **TabControl** mit vier Registern (TabItem-Header per Template, SettingsView.xaml Z. 238, 402, 956, 1126): u. a. „Allgemein" (Arbeitsverzeichnis, Updates, Datenbank, Diagnose), der SCM-/Automatisierungs-Tab, Plugins-Tab, IDE-Plugins-Tab.
- Der SCM-Tab besteht aus **Expandern** mit `AutomationProperties.Name` (E2E-relevant):
  - `WorkItemsExecuteExpander` „Aufgaben ausführen" (Z. 412) — Überwachung ein/aus, Kontomodus, Trigger-/Verzögerungs-Keyword, parallele Ausführungen, Prompt-Anhänge
  - `IssuePreparationExpander` „Issue-Aufbereitung" (Z. 571)
  - `WorkItemsExitExpander` „Aufgaben beenden" (Z. 650)
  - `ProcessRunsExpander` „Prozessabläufe" (Backmerge, Z. 714)
  - `RemoteStatusExpander` (Z. 774) — enthält auch die **GitHub-App-Einrichtung** (Z. 888–908: `GitHubAppSetupStatus`-Text, Warnsymbol `GitHubAppSetupWarningIcon` bei `IsGitHubAppSetupIncomplete`, Button `OpenGitHubAppSetupWizard` → `OpenGitHubAppSetupWizardCommand` → `GitHubAppSetupWizardDialog`)
  - Beobachtungsweg-Auswahl: ComboBox `ScmObservationMode` (Z. 918–924) mit Erklärtext `ScmObservationModeHint` (Z. 934) und Warnhervorhebung bei unvollständiger Einrichtung.

### 2.2 Modusabhängige Sichtbarkeit — bestehender Mechanismus

Das ViewModel steuert abhängige Felder bereits über berechnete bool-Properties, genau das Muster für „nur zum aktiven Modus passende Optionen anzeigen":

- `IsTriggerKeywordVisible => IsScmMonitoringEnabled && SelectedAccountMode?.Mode == ScmAccountMode.UserAccount` (Z. 451)
- `IsDelayKeywordVisible` / `IsPromptAppendVisible` (Z. 455/458) — an `IsScmMonitoringEnabled` gekoppelt
- Setter von `IsScmMonitoringEnabled` feuert gezielt `OnPropertyChanged` für alle abhängigen Sichtbarkeiten (Z. 426–432); ebenso `SelectedAccountMode` (Z. 210–211).
- Optionstypen als eigene ViewModel-Klassen mit Label/Mode: `ScmAccountModeOptions.cs`, `ScmObservationModeOptions.cs`, `ScmBackmergeModeOptions.cs`, `ScmTaskCompletionCheckModeOptions.cs` (alle in `src/Softwareschmiede.App/ViewModels/`). Für einen neuen Verarbeitungsmodus-Schalter ist ein `VerarbeitungsmodusOptionen`-Typ nach diesem Muster anzulegen.
- Speichern/Laden/Verwerfen zentral: `LoadCommand`/`SaveCommand`/`DiscardCommand` → `LoadAsync`/`SaveAsync`; die Settings werden **nicht** sofort bei Änderung persistiert, sondern erst über „Speichern".

### 2.3 GitHub-App-Status

- `IGitHubAppAdminService` (`src/Softwareschmiede/Application/Services/GitHubAppAdminService.cs`, Client in `GitHubAppAdminClient.cs`, Modelle in `GitHubAppAdminModels.cs`) wird dem SettingsViewModel als **optionaler** Konstruktorparameter übergeben (Z. 725: `IGitHubAppAdminService? gitHubAppAdminService = null`).
- `IsGitHubAppSetupIncomplete` / `GitHubAppSetupStatusText` (Z. 545–556) steuern Warnsymbol und Statustext; `UpdateObservationModeHint` (Z. 244–263) differenziert zwischen „vollständig eingerichtet", „noch nicht bestätigt" (Warnung) und neutralem Hinweis.
- **Wiederverwendbar:** die Prüfung „GitHub-App vollständig eingerichtet" existiert bereits und ist die technische Voraussetzung, um den smarten Modus überhaupt anbieten/aktivieren zu können.

---

## 3. Ereigniskern (für UI-Kontext relevant)

- `ScmEventOrchestrator` (`src/Softwareschmiede/Application/Services/ScmEventOrchestrator.cs`): „gemeinsamer, dauerhafter Dispatch für Polling und Queue-Bedienung", `DispatchAsync(eventId, …)`; feste Stabilisierungsfrist vor jeder Prompt-Zustellung. Zentrale Stelle, an der der Verarbeitungsmodus verzweigen müsste.
- `ScmEventExchangeService`: 2-Sekunden-Hintergrunddienst für Annahmen/Aktionen/Abschlüsse des lokalen Austauschprotokolls; liest `GetScmMonitoringEnabledAsync` — derselbe Schalter steuert heute Beobachtung **und** Zustellung.
- `ScmEventValidationService` (`Application/Services/ScmEventValidationService.cs`): enthält bereits die **identitätsbasierte Akteursprüfung** — `SameIdentity(actorId, actorLogin, repository.OwnerId, …)` plus `IsTrustedAutomationLogin(trigger.ActorLogin)` (Z. 70–107): „Textversion stammt nicht vom Repository-Owner", vertrauenswürdige Automatisierungslogins sind konzeptionell vorgesehen. Das ist der fachliche Vorläufer der in §2.5 des Issues geforderten Absender-Sicherheitsprüfung (verifizierbare GitHub-Identitäten statt Anzeigenamen).
- `ScmEventExchangeProtocol.cs` / `ScmAcpPromptSessionAdapter.cs`: das im Issue erwähnte „lokale, credentialfreie Informationsaustauschprotokoll" — dateibasiert (`request.json`/`error.json`, Protokollversion 1, `ScmExchangeRequest/Accepted/Action/Complete`), an CLI-Lauf und Arbeitsverzeichnis gebunden, inkl. ACL-gesicherten Schreibrechten. Wird durch den internen MCP-Server ergänzt/ersetzt, ist aber der vorhandene Nachweis, dass promptgetriebene Fernwirkung bereits kontrolliert umgesetzt ist.
- `ScmWorkOrderEventIngestionService` + `ScmWorkOrderPullService`/`ScmWorkOrderPullClient` + `Softwareschmiede.StatusContracts/ScmWorkOrderPullContracts.cs`: Aufnahme serverseitig gepufferter Arbeitsaufträge (GitHub-App-Weg). Die serverseitige Transformation auf `issues.opened`/`issue_comment.created`/`pull_request.opened` liegt **nicht in diesem Repo** (Status-Server); clientseitig kommen bereits normalisierte generische Beobachtungen (`ScmWorkOrderDto.Event`) an. Dedup über `EventKey` (Unique-Index). Wichtig: `ScmWorkOrderEventIngestionService` wendet aktuell noch **Trigger-Keyword/AccountMode** an (Z. ca. 100: `GetScmAccountModeAsync`, `GetScmTriggerKeywordAsync`) — im smarten Modus muss dieser Pfad keywordfrei werden.

---

## 4. Projekt-/Repository-Zuordnung und CRUD

### 4.1 Datenmodell und Constraints

- `Project` (`Domain/Entities/Project.cs`): Id, Name, Description, CreatedAt, Status (`ProjectStatus.Active/Archived`), `Repositories`, `WorkItems`. **Kein Feld für eine Orchestrierungs-SessionId und kein projektbezogener Orchestrierungs-Prompt** — beides muss neu (Entity-Erweiterung + Migration; Legacy-Schema-Pinning beachten, s. u.).
- `GitRepository` (`Domain/Entities/GitRepository.cs`): `ProjectId` ist ** Pflicht-FK** (nicht nullable) — ein Repository-Datensatz gehört strukturell genau einem Projekt.
- `SoftwareschmiedeDbContext` (`Infrastructure/Data/SoftwareschmiedeDbContext.cs`):
  - `Project` ↔ `GitRepository`: 1:n, `OnDelete(Cascade)` (Z. 134–138).
  - **Es existiert KEIN Unique-Index auf `GitRepository.RepositoryUrl`** (der Entity-Block Z. 146–162 enthält nur Key/Length/Defaults). Mehrfachzuordnung derselben URL — auch projektübergreifend — ist damit auf DB-Ebene technisch möglich. Für Issue #549 muss die Eindeutigkeit technisch erzwungen werden (Unique-Index auf normalisierter URL/Alias, ggf. kombiniert mit `PluginType`; Canonicalisierung existiert bereits als `ScmRepositoryAliasKey`).
  - Achtung Migration/Legacy: `PinLegacySchemaNames` (ab Z. 588) pinnt deutsche Tabellen-/Spaltennamen (`Projekte`, `Aufgaben`, `ProjektId` etc.) und Enum-Textwerte — neue Spalten am `Project` müssen dieses Pinning berücksichtigen.
- Laufzeitverhalten heute: `ScmWorkOrderEventIngestionService` sammelt `candidates` pro Alias und nimmt bei Mehrfachtreffern schlicht `candidates[0]` — eine Mehrfachzuordnung würde also stillschweigend willkürlich aufgelöst, nicht gemeldet.

### 4.2 CRUD-Service

`ProjectService` (`Application/Services/ProjectService.cs`):

- Projekt: `GetAllAsync`, `GetByIdAsync`, `GetDetailAsync` (inkl. Repos + WorkItems), `CreateAsync`, `UpdateAsync`, `ArchiveAsync` (Status-Flag, kein Löschen), `DeleteAsync` (Kaskade).
- Repository: `AddRepositoryAsync` (Z. 133/164 — zwei Überladungen, Normalisierung + pluginabhängige Pflichtfeldvalidierung), `RemoveRepositoryAsync`, `GetAllRepositoriesAsync`, `GetUnassignedRepositoriesAsync` (filtert bereits zugeordnete URLs per HashSet-Vergleich heraus, Z. 224–255 — **nur UI-seitige Vermeidung, kein technischer Schutz**), `UpdateRepositorySourceBranchAsync`, `SaveRepositoryWorkingDirectoryAsync`, `SetIssuePreparationEnabledAsync`.
- **Kein Duplikat-Check in `AddRepositoryAsync`**: dieselbe URL kann mehrfach (auch demselben oder verschiedenen Projekten) hinzugefügt werden; nur der Auswahldialog zeigt bereits vergebene nicht mehr an. Ein „Import"-Mechanismus für Repositories existiert nicht (kein Import-Service gefunden).
- Repository-Zuweisung in der UI: `RepositoryAssignViewModel` + `RepositoryAssignDialog.xaml` — Auswahl SCM-Plugin → Repository-Liste aus `IGitPlugin.GetAvailableRepositoriesAsync`, Arbeitsverzeichnis- und Basis-Branch-Auswahl. Gestartet aus dem Projekt-Detail (`AssignRepositoryCommand` im Ribbon, ProjectDetailView.xaml Z. 73).

### 4.3 Pause — nur aufgabenbezogen vorhanden

- `WorkItem.PausedUntilUtc` (DateTimeOffset?, Z. ~110 in WorkItem.cs): blockiert neue Starts, CLI-Neustarts, Recovery und zeitgesteuerte Prompts; ein laufender CLI-Prozess wird nicht unterbrochen — deckt sich fachlich mit der Issue-Anforderung „Pause darf laufende Aufgaben nicht zerstören".
- `WorkItemService.SetPauseAsync(workItemId, pausedUntilUtc)` (Z. 882): validiert Status und Zukunftslage, schreibt Protokolleintrag; UI: `SetPauseCommand` im TaskDetailViewModel + `PauseWorkItemDialog`.
- `E2E_SessionLimitPause.cs` / `E2E_WorkItemPause.cs` testen das Verhalten.
- **Eine projektbezogene Pause existiert nicht** — weder am `Project`-Entity noch als Service-/UI-Konzept. Für §4.6 des Issues (Pause manuell und durch Orchestrierung steuerbar) ist das neu zu schaffen; der aufgabenbezogene Mechanismus ist das fachliche Muster.
- Prompt-Versand an pausierte Aufgaben: `PromptScheduleDispatchService` berücksichtigt die Pause bereits (Versand blockiert); eine „eindeutige Fehlerrückmeldung" als synchrones Schnittstellen-Ergebnis ist für die Orchestrierung neu zu definieren.

---

## 5. Projekt-Detail-/Aufgaben-UI und Chat-/Log-Anzeige

### 5.1 ProjectDetailView — Ausgangspunkt für die Orchestrierungs-Anzeige beim Projekt

- `src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs` (1240 Zeilen) + `Views/ProjectDetailView.xaml` (512 Zeilen).
- Aufbau: Ribbon mit Gruppe „Repository" (`AssignRepositoryCommand`, `OpenRepositoryCommand`), darunter Kacheln für Basis-Branch/Backmerge/Initialisierungsskript (nur sichtbar, wenn ein Repository ausgewählt ist), Aufgabenlisten `OpenWorkItemsList` / `CompletedWorkItemsExpander`+`CompletedWorkItemsList` (Z. 357–426, mit `AutomationProperties.Name`-Markern), offene Anforderungen/Issue-Vorschläge.
- Das ViewModel ist heute rein projekt-/aufgabenorientiert; eine zusätzliche Kachel oder ein zusätzlicher Bereich „Orchestrierungs-Session" ist strukturell gut anschlussfähig (Muster: bedingte Sichtbarkeit über `Visibility`+Converter wie bei den Basis-Branch-Kacheln, Z. 183).
- Navigation in Aufgaben: `NavigateToTaskViewCallback` → `TaskDetailViewModel`; zurück über `BackCommand`. Ein vergleichbarer Navigationspfad „Orchestrierungs-Chat" kann nach diesem Muster als eigene Detailansicht oder eingebetteter Bereich entstehen.

### 5.2 TaskDetailView — wiederverwendbare Bausteine für Chat-/Log-Anzeige und Zwischendurch-Prompts

- `TaskDetailViewModel` (2458 Zeilen) + `TaskDetailView.xaml` (665 Zeilen): Detail-Ansichten als Enum `DetailView` mit Info/Cli/Diff/FileBrowser/PullRequests/Todos — Umschaltung über `SelectView`/`IsCliViewSelected` etc. (Z. 372–387).
- **CLI-/Chat-Anzeige:** `CliChunkDisplayEntry` (eigener ViewModel-Typ) + `CliOutputLogWriter`/`CliOutputLineAccumulator` (Application-Schicht); Exporte `ExportCliRawCommand`, `ExportCliReplayCommand`, `ExportAcpTranscriptCommand` (Z. 617–623). Die CLI-Ausgabe einer Orchestrierungs-Session kann über denselben Renderpfad dargestellt werden.
- **Zwischendurch-Prompts existieren bereits aufgabenbezogen:**
  - Direktversand einer Promptvorlage an die laufende CLI: `SendCanPromptTemplate` (Z. 305) — nur wenn `_isCliRunning && !IsPaused`; `SelectPromptTemplateCommand`.
  - Zeitgesteuert: `SchedulePromptCommand`/`CancelScheduledPromptCommand` → `PromptScheduleDispatchService.SchedulePromptAsync` (persistiert in `ScheduledPrompt`-Tabelle, überlebt Neustarts); Kernversand `SendPromptAsync` → `session.WritePromptAsync(promptText)` über den Session-Adapter (Z. 421–434 in PromptScheduleDispatchService.cs).
  - `IScmPromptSessionAdapter`/`ScmAcpPromptSessionAdapter.WritePromptAsync` (Z. 252) ist damit der bereits vorhandene, wiederverwendbare Kanal „Prompt in eine laufende KI-Session einspeisen" — exakt die Fähigkeit, die die Orchestrierungs-Session für Ereignis-Batches und Benutzer-Zwischenprompts braucht.
- **Session-Verwaltung heute:** `AiExecutionService` hält ACP-SessionIds nur **in-memory** (`ConcurrentDictionary<Guid, string> _acpSessionIds`, Z. 31; Wiederverwendung beim Neustart Z. 549–581). Persistierung einer SessionId existiert **nirgends** — weder am `WorkItem` noch am `Project`. Das ist eine zentrale Lücke für §4.3 des Issues (SessionId am Projekt persistiert, Neustart lädt vorherige Session).
- `E2E_AcpSessionMode.cs` testet den ACP-Session-Modus; `AcpSessionViewModel.cs` existiert als eigener ViewModel-Typ.

### 5.3 ScmEventQueueView — manuelle Eingriffe heute

- `ScmEventQueueViewModel` + `ScmEventQueueView.xaml`: Ereignisübersicht mit Filtern (`Wartend`/`Verarbeitet`/`Abgebrochen`/„Alle") und manuellen Aktionen `OpenEventCommand`, `RetryCommand`, `CheckStatusCommand`, `CancelCommand`, `ConfirmReadyCommand`, `ResendCommand`, `ForceCommand` (Z. 70–81) — die im Issue geforderten „vorhandenen manuellen Klärungs- und Eingriffsmöglichkeiten" des klassischen Modus.
- `MonitoringNotice` zeigt Hinweise bei deaktivierter Überwachung; Navigation zu Aufgabe/Einstellungen über Actions.

---

## 6. E2E-Teststruktur für Settings/Projekt-UI

- Basisinfrastruktur: `src/Softwareschmiede.Tests/E2E/WpfTestBase.cs` (Start einer echten App-Instanz, FlaUI-Treiber, `WaitForElement` etc.), `ElementWaitHelper.cs`, `WpfE2EEnvironmentProbe.cs` (`SkipWhenWpfE2ENotAvailable`), `AppStartupLogInspector.cs` (Startfehler-Diagnose). Category-Marker `E2E` + `[OsInterface]`; `[Collection("E2E")]` serialisiert die Läufe.
- **View-Pattern** (`E2E/Views/README.md` dokumentiert): `BaseWindowView`/`DialogView` mit `IsVisible`/`ForceShow()`/`ForceClose`, `Window.CurrentView()` erkennt die aktive Ansicht an UI-Markern. Bereits vorhandene Views: `SettingsView.cs`, `ProjectDetailView.cs`, `ProjectListView.cs`, `TaskDetailView.cs`, `DashboardView.cs`, `MenuView.cs` + Dialoge unter `Views/Dialogs/` (u. a. `PluginSelectionDialogView.cs`).
- Settings-E2E-Tests: `E2E_SettingsFeatureFlags.cs`, `E2E_SettingsAiPluginPersistence.cs`, `E2E_SettingsCommandLineParameters.cs`, `E2E_DatabasePathSettings.cs`, `E2E_RemoteStatusSettings.cs`, `E2E_UpdateSettings.cs` — sie adressieren Elemente über `AutomationProperties.Name` (z. B. `ScmObservationMode`, `WorkItemsExecuteExpander`).
- Projekt-/Repository-E2E: `ProjectDetailE2ETests.cs`, `E2E_RepositoryManagementTests.cs`, `E2E_WorkingDirectory.cs`, `E2E_RepositoryInitialization*`.
- SCM-E2E: `E2E_ScmEvents.cs` + `ScmE2EFixture.cs` — besonders wertvoll für #549: baut eine komplett isolierte Pipeline (eigene SQLite-DB in `%TEMP%`, simuliertes GitHub-Remote per `E2E_ScmRegressionSimulator`/Konfigurationsdatei, Umgebungsvariablen-Injektion in den App-Prozess) und verifiziert Ende-zu-Ende Queue-Anzeige, Dispatch, Antworten und DB-Zustände. Das Fixture-Muster (`fixture.EnvironmentVariables()`, `fixture.OpenDatabase()`, `fixture.WaitEventAsync`) ist der natürliche Ausgangspunkt für Orchestrierungs-E2E-Nachweise.
- Konsolidierungsregel laut CLAUDE.md: FlaUI-E2E-Tests werden in möglichst wenige Testmethoden gebündelt (Startkosten), ohne Abdeckung zu reduzieren — neue Tests müssen sich in dieses Muster fügen.
- UI-Nachweis-Markierungen: Alle E2E-adressierbaren Elemente tragen `AutomationProperties.Name`/`AutomationId` (Konvention im Projekt); für neue UI-Elemente (Modus-Schalter, Orchestrierungs-Plugin-Auswahl, Session-Anzeige, Zwischenprompt-Eingabe) sind solche Marker von Anfang an einzuplanen.

---

## 7. Zusammenfassung der Befunde für Issue #549

**Direkt wiederverwendbar:**
1. Settings-Persistenzmuster (Schlüssel-Konstante + typsicherer Getter/Setter mit Enum-int-Fallback) in `AppSettingService`.
2. Modusabhängige Optionsanzeige über berechnete `Is*Visible`-Properties + `OnPropertyChanged`-Kaskaden in `SettingsViewModel`; Optionstyp-Muster (`ScmObservationModeOptions.cs`).
3. KI-Plugin-Auswahl pro Funktion: Vorbild Issue-Aufbereitung (`SelectedIssuePreparationAiPlugin`, Fallback-Eintrag „Globale Standard-CLI") + auflösungsseitig `ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync`.
4. GitHub-App-Einrichtungsstatus (`IGitHubAppAdminService.GetStatusAsync().IsComplete`) als Gate für die smarte Modus-Auswahl; `ScmObservationModeService` zeigt das Fail-safe-Prüfmuster.
5. Akteurs-/Vertrauensprüfung in `ScmEventValidationService` (`SameIdentity`, `IsTrustedAutomationLogin`) als fachlicher Ansatzpunkt für §2.5.
6. Prompt-in-laufende-Session: `IScmPromptSessionAdapter.WritePromptAsync` / `ScmAcpPromptSessionAdapter` + `PromptScheduleDispatchService` für Benutzer-Zwischenprompts und Ereignis-Batches.
7. CLI-/Chat-Anzeige (`CliChunkDisplayEntry`, DetailView-Umschaltung) und Aufgaben-Ribbon in `TaskDetailView`/`ProjectDetailView` als Gerüst für die Orchestrierungs-Session-Anzeige beim Projekt.
8. `ScmE2EFixture`/View-Pattern/`AutomationProperties`-Konvention für E2E-Nachweise.

**Lücken / technische Hürden:**
1. **Kein Verarbeitungsmodus** als Dimension — Beobachtungsweg (`ScmObservationMode`), Kontomodus (`ScmAccountMode`) existieren; der neue Schalter ist eine dritte, davon unabhängige Einstellung (Begriffsklärung im Issue spiegelt sich exakt im Code).
2. **Kein Unique-Constraint auf Repository-Zuordnung**: `GitRepository.RepositoryUrl` ist nicht eindeutig; Mehrfachzuordnung ist DB-seitig möglich, UI vermeidet sie nur weich (`GetUnassignedRepositoriesAsync`), die Auflösung nimmt bei Konflikt still `candidates[0]`. Eindeutigkeit muss per Migration + Normalisierung (`ScmRepositoryAliasKey`) erzwungen werden.
3. **Keine Session-Persistierung**: ACP-SessionIds leben nur in-memory im `AiExecutionService`; weder `Project` noch `WorkItem` haben ein SessionId-Feld. Für „SessionId am Projekt persistiert" ist eine Entity-/Schema-Erweiterung nötig (Legacy-Schema-Pinning beachten).
4. **Keine projektbezogene Pause** — nur `WorkItem.PausedUntilUtc` existiert.
5. **Keine Orchestrierungs-Prompts** — weder global noch projektbezogen; `ScmPromptAppend*`-Schlüssel sind ereignisbezogene Anhänge des klassischen Modus, kein Systemprompt-/Orchestrierungsprompt-Konzept. `PromptTemplate`/`PromptTemplateService` existieren zwar als Vorlagenverwaltung, sind aber benutzergerichtet.
6. GitHub-App-Ereignisumfang: die Filterung auf `issues.opened`/`issue_comment.created`/`pull_request.opened` erfolgt **serverseitig** (außerhalb dieses Repos); clientseitig kommen normalisierte Beobachtungen bereits generisch an — Erweiterung des Ereignisumfangs ist daher primär eine Server-/Vertragsfrage (`ScmWorkOrderPullContracts`), clientseitig muss vor allem die Verarbeitung (statt nur Keyword-Pfad) erweitert werden.
7. Der Trigger-Keyword-Zwang sitzt tief: `ScmWorkOrderEventIngestionService` und `ScmEventValidationService` wenden Keywords/AccountMode auch auf dem GitHub-App-Pfad an — im smarten Modus muss die Annahme keywordfrei und strikt identitätsbasiert werden, ohne den klassischen Pfad zu verändern.
8. Einstellungen werden gebündelt über „Speichern" persistiert — ein Moduswechsel mit kontrolliertem Abschluss laufender Verarbeitung (§4.4) braucht daher einen expliziten Wirksamkeits-/Übergangspfad, nicht nur einen weiteren Key-Value-Wert.
