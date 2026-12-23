# Bestandsaufnahme: Orchestrierungs-Oberflächen (Ist-Zustand)

Stand: 2026-12-22, Branch `projekt-ereignisverarbeitung-schritt-10-ui-redesign`

Hinweis: Diese Bestandsaufnahme wurde vom Lifecycle-Agenten selbst erstellt (Umgebung ohne verfügbare Subagenten — dokumentierte Abweichung vom Delegationsmodell). Fokussiert auf den redesign-relevanten Suchraum.

## 1. Betroffene Oberflächen

### 1.1 ProjectDetailView — Orchestrierungsbereich (kritischster Screen)

- `src/Softwareschmiede.App/Views/ProjectDetailView.xaml` (889 Zeilen), Orchestrierungsbereich ab ca. Z. 180–520, nur sichtbar im smarten Verarbeitungsmodus (`IsOrchestrationSectionVisible`).
- Elemente in vertikaler Reihenfolge: „🤖 Orchestrierung"-Kopf mit Aktualisieren-Button → Schalter „Smarte Orchestrierung für dieses Projekt" (`ToggleSmartOrchestrationEnabled`, Schritt-1-Schalter) → Sessionstatus (Status/Session-Text) → Pluginstatus, Tooling-Inventar, Aktivität, Fehler/Konfigurationsblocker, Operationsmeldung → **Session-Verlauf (chronologisch)** (`ListBox` `OrchestrationTranscript`, MaxHeight 180, einfacher TextBlock mit `TextWrapping="Wrap"` pro Zeile, Z. 319-340) → Zwischenprompt-Eingabe + Senden + FIFO-Verlauf (`OrchestrationUserPromptLines`) → projektbezogener Orchestrierungs-Prompt (lange Erklärungstextwand) → Projektbezogene Pause → Audit-Einsicht mit Filter → Repository-Konflikt-Warnung.
- **Ist-Mängel (Nutzerkritik, Screenshot `C:\Session-Verlauf-Chronologisch.png`):** Verlaufszeilen werden horizontal abgeschnitten/mitten im Wort gekappt; jede Zeile beginnt mit identischem Zeitstempel-Präfix `[22.12.2026 16:04:45] Agent`; keine visuelle Unterscheidung der Eintragsarten; Textwand-Charakter. Trotz `TextWrapping="Wrap"` im DataTemplate wirken Einträge fragmentarisch — die Formatierung erfolgt als flacher String (`FormatTranscriptEntry`, siehe 2.1), die ListBox-Darstellung ohne jede Typografie-Hierarchie.
- ViewModel: `src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs` — `OrchestrationTranscriptLines` (Z. 433), `OrchestrationUserPromptLines` (Z. 436), `FormatTranscriptEntry` (Z. 1120): formatiert `[dd.MM.yyyy HH:mm:ss] Typ\nText\nTechnische Kennung: Batch …` als **flachen String** — die Zeichenketten-Formatierung selbst ist die strukturelle Ursache der Textwand (keine typisierten Einträge für die UI).

### 1.2 ScmEventQueueView

- `src/Softwareschmiede.App/Views/ScmEventQueueView.xaml` (150 Zeilen): Liste der SCM-Ereignisse mit Filter „Anzeigen:", Detailbereich (Titel, Status, Herkunft, CLI-Session, Grund, Body), Lade-/Fehler-/Busy-Zustände, Diagnose-Scrollbereich. Auch hier überwiegend TextBlock/TextBox-Flächen.

### 1.3 SettingsView — SCM-/Orchestrierungs-/Prompt-Bereiche

- `src/Softwareschmiede.App/Views/SettingsView.xaml` (1422 Zeilen), ca. Z. 460–720: Orchestrierungs-Transition-Status, Laufzeitfehler, Orchestrierungs-Plugin-Auswahl mit Erklärungstext, Smart-Orchestration-Gate (Status + Diagnostik), **Globaler Orchestrierungs-Prompt** mit sehr langem Erklärungstext (Skill-Verweis-Konvention `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md`), Byte-Zähler; SCM-Verarbeitungsmodus, Trigger-Schlüsselwort, Verzögerungs-Schlüsselwort, globales CLI-Limit; Prompt-Anhänge (5 TextBoxen, ehrlich gekennzeichnet „wirken nur im klassischen Modus").

### 1.4 Weitere orchestrierungsnahe Oberflächen

- `DashboardView.xaml` (135 Zeilen), `TaskDetailView.xaml` (665 Zeilen), `ActiveTasksListControl`, `MainWindow.xaml` (302 Zeilen, Navigation) — im Projektplan als „ggf." genannt; Recherche der konkreten Orchestrierungsanteile erfolgt im Plan/Implementierung detaillierter.

## 2. Datenquellen der Verlaufsanzeige

### 2.1 Transcript-Entität

`src/Softwareschmiede/Domain/Entities/ProjectOrchestrationTranscriptEntry.cs`: `TimestampUtc`, `EntryType` (`lifecycle`, `event-batch`, `user`, `agent`, `thought`, `tool`, `plan`, `notice`, `error`, `system`), `Text` (endanwender-lesbar, geheimnisfrei), `SessionId`, `BatchId`. Bereitstellung über `ProjectOrchestrationInsightService.ListTranscriptAsync` (`src/Softwareschmiede/Application/Services/`). Eintragsarten mit deutschen Anzeigenamen in `FormatTranscriptEntry`: Agent, Überlegung, Werkzeug, Plan, System, Anwender, Ereignisbatch, Fehler.

### 2.2 Zwischenprompts (FIFO)

`FormatUserPrompt` (ProjectDetailViewModel): Status vorgehalten/in Zustellung/zugestellt, Versuche, Zustellfehler, Prompttext.

### 2.3 Audit

`FormatAuditEntry`: Werkzeug, Ergebnis, Fehlercode, Repository, gekürzte technische Kennungen (Batch/Vorgang). Anzeigenamen zentral in `ProjectOrchestrationAuditDisplayNames` — Filter muss dieselben Begriffe finden.

## 3. Technische Rahmenbedingungen

- **WPF/XAML, MVVM**: ViewModels in `src/Softwareschmiede.App/ViewModels/` (ProjectDetailViewModel, ScmEventQueueViewModel, SettingsViewModel, TaskDetailViewModel u. a.). Das Repo-Skill `razor-viewmodel` (`.github/skills/razor-viewmodel/SKILL.md`) beschreibt eine Blazor-Konvention aus FinanceManager — für dieses Repo **nicht** direkt anwendbar; das etablierte WPF-MVVM-Muster ist das verbindliche Pendant (Logik/State im ViewModel, XAML nur Binding).
- **Themes**: `src/Softwareschmiede.App/Themes/DarkTheme.xaml` + `LightTheme.xaml` mit DynamicResource-Brushes (`SurfaceBrush`, `BackgroundBrush`, `BorderBrush`, `PrimaryTextBrush`, `SecondaryTextBrush`, `AccentBrush`, `ErrorBrush`, `WarningBrush`) — der Ist-Zustand nutzt sie bereits konsistent; das Redesign muss beide Themes bedienen.
- **resx-Ressourcen de/en**: Projektregel — aktuell enthalten die Orchestrierungs-XAML-Dateien **hartkodierte deutsche Strings** (z. B. „Session-Verlauf (chronologisch)"), d. h. die resx-Regel ist im Bestand teils verletzt; das Redesign muss die Texte in Ressourcen überführen (Umfang im Plan klären).
- **FlaUI-E2E-Tests**: `src/Softwareschmiede.Tests/E2E/E2E_ProjectOrchestration.cs` u. a. adressieren Elemente über `AutomationProperties.Name/AutomationId` (z. B. `OrchestrationTranscript`, `ToggleSmartOrchestrationEnabled`, `SendIntermediatePrompt`) — diese AutomationIds müssen erhalten bleiben oder Tests angepasst werden (Konsolidierungsregel: minimale Testmethodenzahl).
- **Guard-Tests**: `ProjectDetailViewModelSyncLinesTests`, `ProjectDetailOrchestrationPluginStatusTests` u. a. prüfen die String-Formatierung (`FormatTranscriptEntry` ist `internal static` und direkt getestet) — eine Umstellung auf typisierte Verlaufseinträge erfordert Testanpassung.
- Screenshot des Ist-Zustands: `C:\Session-Verlauf-Chronologisch.png` (außerhalb des Repos).

## 4. Querschnittsliste (repoweite Verwendungen des betroffenen Musters)

- `FormatTranscriptEntry`-Konsumenten/Tests: `src/Softwareschmiede.Tests/App/ViewModels/ProjectDetailViewModelSyncLinesTests.cs`, `TaskDetailViewModelTests_CliRawExport.cs` (ähnliche Listenformatierung in TaskDetailView).
- Ähnliche String-Listen-Muster (`ObservableCollection<string>` für Verläufe) auch in `AcpSessionViewModel.cs` / TaskDetailView — potenziell gleiches Redesign-Muster (Chat-/Verlaufsdarstellung), Scope-Entscheidung im Plan.
- Transcript-Befüllung: `ProjectOrchestrationSessionHost.cs` (Z. 1533/1553), `ProjectOrchestrationTranscriptMapper.cs`.
