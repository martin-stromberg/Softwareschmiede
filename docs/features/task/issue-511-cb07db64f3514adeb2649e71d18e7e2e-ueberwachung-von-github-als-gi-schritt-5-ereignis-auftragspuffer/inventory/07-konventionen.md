# 7. Konventionen – Ist-Stand

## Projektstruktur

- `src/` — Kernbibliothek (`Softwareschmiede`), WPF-App (`Softwareschmiede.App`),
  Verträge (`Softwareschmiede.Plugin.Contracts`, `Softwareschmiede.StatusContracts`),
  Testprojekte. `server/` — StatusServer + Tests. `plugins/` — Plugin-Projekte.
- Sprache: Code-Kommentare, XML-Docs, UI-Texte und Domain-Begriffe überwiegend
  **Deutsch**; Code-Bezeichner Englisch/deutsch gemischt.
- Kernbibliothek-Schichtung: `Domain/` (Entities, Enums, Interfaces, ValueObjects),
  `Application/Services/` (Geschäftslogik, Hintergrunddienste), `Infrastructure/`
  (Data, Plugins, Terminal, Acp), Migrationen im Wurzelverzeichnis des Projekts.
- Target: `net11.0` (aus `obj/`-Pfaden ersichtlich; Desktop-Workload WPF für App/Tests).
- Formatierung wird per `dotnet format Softwareschmiede.slnx --verify-no-changes` in CI
  und optionalem Pre-Push-Hook (`.githooks/pre-push`) erzwungen.

## Testkonventionen

- **xUnit v3** (`xunit.v3` 4.0.3 + `xunit.runner.visualstudio` 4.0.1) in allen
  Testprojekten: `src/Softwareschmiede.Tests/`,
  `server/Softwareschmiede.StatusServer.Tests/`, `src/Softwareschmiede.IntegrationTests/`.
- Trait-Kategorien: `Category=OsInterface` für umgebungsabhängige Tests (E2E, ConPTY,
  Clipboard, echte Prozessstarts); reguläre Lane `--filter "Category!=OsInterface"`.
  E2E-Tests unter `src/Softwareschmiede.Tests/E2E/` nutzen FlaUI gegen die echte
  WPF-App und sind bewusst auf wenige, lange Szenario-Methoden konsolidiert
  (CLAUDE.md-Konvention).
- StatusServer-Tests: `WebApplicationFactory`-basiert
  (`server/Softwareschmiede.StatusServer.Tests/StatusWebApplicationFactory.cs`),
  strukturiert nach Feature-Ordnern (`Auth`, `E2E`, `GitHub`, `Pages`, `Relay`,
  `Security`, `Status`, `Update`, `TestSupport`).
- Voll-Build vor Tests ist Pflicht (CLAUDE.md); ConPTY-Tests sind in der Agent-Sandbox
  per `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` zu überspringen.

## Patterns

- **MVVM** in der WPF-App: `src/Softwareschmiede.App/ViewModels/` (u. a.
  `MainWindowViewModel`, `SettingsViewModel`-Familie), `Views/`, `Controls/`,
  `Converters/`, `Themes/` (Light/Dark).
- **Plugin-Architektur**: Vertragsassembly + Assembly-Loading aus `plugins/`;
  optionale Fähigkeits-Interfaces statt Pflicht-API (Feature-Detection per
  `is IScmEventSource` etc.).
- **Hintergrunddienste**: `PeriodicBackgroundService`
  (`src/Softwareschmiede/Application/Services/PeriodicBackgroundService.cs`) —
  abstrakte Basisklasse auf `BackgroundService` mit `RunOnceAsync` und Intervall;
  diverse Monitoring-Services leiten davon ab. `ScmEventStartupGate` verzögert Starts
  bis nach der DB-Migration.
- **Notifier-Pattern**: `ScmEventChangeNotifier`, `WorkItemRunDataChangedNotifier` —
  UI/Relay wird erst nach dauerhafter (persistierter) Änderung benachrichtigt.
- **TimeProvider** wird überall injiziert (testbare Zeit).
- Server-HTML: JS-frei server-gerendert (`Pages/PageShell.cs`, Composer-Klassen),
  Theme per CSS Custom Properties, Meta-Refresh statt Polling-JS.
- `partial`-Klassen für große Plugins (`GitHubPlugin` + `.Events` + `.EventResponses`).

## Einstellungs-/Settings-System

### Desktop-App

- Generische Key-Value-Tabelle `AppSettings` (`Domain/Entities/AppSetting.cs`),
  Zugriff ausschließlich über `AppSettingService`
  (`src/Softwareschmiede/Application/Services/AppSettingService.cs`) mit typisierten
  Get/Set-Helfern und Schlüssel-Konstanten (ca. 40 Keys, u. a. SCM-Trigger-Keyword,
  Kontomodus, Remote-Status, Backmerge). Enum-Werte werden als int persistiert.
- Geheimnisse grundsätzlich **nicht** in der DB, sondern im Windows Credential Manager
  (`ICredentialStore`).
- Plugin-Einstellungen: deklarative Felder (`PluginSettingGroup/Field`) in
  `PluginConfigurations`-Tabelle.

### StatusServer

- Zweigleisig: statische Konfiguration über `appsettings.json`/`IOptions`
  (`StatusServerOptions`) vs. laufzeitänderbare Admin-Einstellungen in DB-Tabelle
  `ServerSettings` mit Admin-UI (`/admin/settings`) —
  `Security/ServerSettingsService.cs`. Update-Einstellungen werden aus der DB auf die
  Bibliotheksoptionen angewendet (`ApplyPersistedUpdateSettingsAsync`).

## Dokumentationskonvention

- Projekt-Unterlagen pro Issue unter `docs/projects/task/issue-<nr>-<hash>-<slug>/`
  mit `requirement.md` als Eingabe (vorhandene Beispiele: issue-456, issue-5).
