# Querschnitt — repoweite Verwendungsstellen der Plugin-/Zertifizierungskonvention

Die Anforderung ändert eine projektweite Konvention: Das Orchestrierungs-Plugin wird von einer fest verdrahteten Copilot-Sonderform („exakt eine zertifizierte Version, ein einziges Backend") zu einer auswahlabhängigen Konvention mit zwei Plugins. Betroffen sind alle Verwendungsstellen von `IOrchestrationAcpPlugin`, `OrchestrationPluginOption`, `CertifiedVersion`, `RequiredAgentVersion`, `IOrchestrationAgentBackend`, `ScmOrchestrationPluginKey`/`DefaultOrchestrationPluginId` sowie zugehörige DI- und UI-Texte. Vollständige Fundliste (gesucht in `src/`, `*.cs`/`*.xaml`, ohne bin/obj):

## Produktivcode

## `src/Softwareschmiede/Application/Services/AppSettingService.cs:126`

Aktuelle Umsetzung: Definiert `ScmOrchestrationPluginKey = "scm.processing.orchestration.plugin"` als persistierten anwendungsweiten Schlüssel.
Zugehörige Funktion: Persistierte Plugin-Auswahl.

## `src/Softwareschmiede/Application/Services/AppSettingService.cs:134`

Aktuelle Umsetzung: `DefaultOrchestrationPluginId = "github-copilot-cli"` — einzige bekannte Plugin-ID.
Zugehörige Funktion: Fallback der Plugin-Auswahl, Default im Moduswechsel.

## `src/Softwareschmiede/Application/Services/AppSettingService.cs:455–465`

Aktuelle Umsetzung: `GetScmOrchestrationPluginIdAsync` liest den Schlüssel mit Default-Fallback; Setter schreibt getrimmte ID ohne Validierung gegen einen Katalog.
Zugehörige Funktion: Lese-/Schreibzugriff der Auswahl.

## `src/Softwareschmiede/Application/Services/OrchestrationPluginCertificationService.cs:12`

Aktuelle Umsetzung: `OrchestrationPluginOption(PluginId, DisplayName, CertifiedVersion)` — versionsfestes Katalogmodell.
Zugehörige Funktion: Zertifizierungskatalog (UI + Gating).

## `src/Softwareschmiede/Application/Services/OrchestrationPluginCertificationService.cs:53–59`

Aktuelle Umsetzung: `GetCertifiedPlugins()` liefert genau eine Option (Copilot, `1.0.125`).
Zugehörige Funktion: Kataloganzeige in den Einstellungen.

## `src/Softwareschmiede/Application/Services/OrchestrationPluginCertificationService.cs:62–99`

Aktuelle Umsetzung: `ValidateAsync` lehnt alle Plugin-IDs außer Copilot ab; Copilot wird über native Executable + exakten Versionsgleichstand (`--version`-Probe) geprüft. Kein plugin-spezifischer Verzweigungspunkt.
Zugehörige Funktion: Zertifizierungsprobe im Aktivierungs-Gating und in den Einstellungen.

## `src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs:122–126`

Aktuelle Umsetzung: `ValidateSmartActivationAsync` ruft `certificationService.ValidateAsync(pluginId)` — bereits plugin-parametriert.
Zugehörige Funktion: Aktivierungs-Gating.

## `src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs:146–194`

Aktuelle Umsetzung: `ChangeModeAsync` schreibt `ScmOrchestrationPluginKey` in allen drei Persistenzpfaden (smart neu, smart→klassisch, klassisch); Pluginwechsel im smarten Modus triggert zwar das Gate, aber **keinen** kontrollierten Session-Übergang/Neuaufbau.
Zugehörige Funktion: Modus-/Pluginwechsel-Steuerung.

## `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs:20,49,283–290`

Aktuelle Umsetzung: Ein einziges `IOrchestrationAgentBackend` wird konstruktorinjiziert und an alle Hosts weitergereicht; keine auswahlabhängige Backend-Auflösung, keine Plugin-Bindung der Session.
Zugehörige Funktion: Session-Start und Recovery.

## `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:34,54`

Aktuelle Umsetzung: Host erhält Backend fertig übergeben; pluginneutral gegenüber `IOrchestrationAgentSession`.
Zugehörige Funktion: Zustelllogik/Recovery.

## `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationModels.cs:47–58`

Aktuelle Umsetzung: `IOrchestrationAcpPlugin` mit versionsfestem `RequiredAgentVersion`; kein Auth-/MCP-Injektions-/Recovery-Vertragsteil; `OrchestrationLaunchRequest` enthält Copilot-spezifische `CopilotHome`/`CacheHome`-Felder im angeblich neutralen Vertrag.
Zugehörige Funktion: Pluginvertrag.

## `src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationPlugin.cs:7,27,30`

Aktuelle Umsetzung: Einzige Plugin-Implementierung; `CertifiedVersion = "1.0.125"`, `PluginId = "github-copilot-cli"`.
Zugehörige Funktion: Copilot-Launch-Strategie.

## `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationPluginCertificationRegistry.cs:14–28`

Aktuelle Umsetzung: `TryMarkCertified` verlangt exakten Versionsgleichstand `report.AgentVersion == plugin.RequiredAgentVersion` — kompatibilitätsbasierte Zertifizierung (Devin) strukturell nicht abbildbar.
Zugehörige Funktion: Fail-closed Registry (in Tests verwendet).

## `src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationCertifier.cs:112–113`

Aktuelle Umsetzung: Prüfpunkt `initialize-version` mit exaktem Versionsgleichstand.
Zugehörige Funktion: Copilot-Zertifizierung.

## `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationRealServerCertifier.cs:99–100`

Aktuelle Umsetzung: Gleicher versionsfester `initialize-version`-Prüfpunkt gegen den realen Server.
Zugehörige Funktion: Copilot-E2E-Zertifizierung.

## `src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationAgentBackend.cs:15`

Aktuelle Umsetzung: Einziges produktives `IOrchestrationAgentBackend`.
Zugehörige Funktion: Prozessstart/MCP-Anbindung.

## `src/Softwareschmiede/Infrastructure/Orchestration/RecordingOrchestrationAgentBackend.cs:9`

Aktuelle Umsetzung: Testmodus-Backend ohne Plugin-Bezug.
Zugehörige Funktion: WPF-E2E-Instrumentierung.

## `src/Softwareschmiede.App/App.xaml.cs:444–455`

Aktuelle Umsetzung: `IOrchestrationAgentBackend`-Singleton-Registrierung fest auf Copilot (bzw. Recording im Testmodus); **persistierte Plugin-Auswahl wird beim Backend nicht ausgewertet** — Auswahl wirkt aktuell nur im Gating, nicht in Prozessstart/Recovery/Diagnose.
Zugehörige Funktion: DI/Laufzeitsteuerung.

## `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs:109,239,1211–1219,1321`

Aktuelle Umsetzung: Kataloganzeige mit `"{DisplayName} ({CertifiedVersion})"-Label; hardcodierter Fallback-Katalogeintrag „GitHub Copilot CLI (1.0.125)"; „Nicht zertifiziert: <id>"-Eintrag für unbekannte persistierte IDs.
Zugehörige Funktion: Einstellungs-UI.

## `src/Softwareschmiede.App/Views/SettingsView.xaml:477–491`

Aktuelle Umsetzung: `OrchestrationPluginCombo` plus **fester Copilot-only-Erklärtext** („In dieser Version ist ausschließlich die native GitHub Copilot CLI … freigegeben").
Zugehörige Funktion: Einstellungs-UI.

## Testcode

## `src/Softwareschmiede.Tests/App/ViewModels/SettingsViewModelTests.cs:1179–1237`

Aktuelle Umsetzung: Tests des Katalogladens mit einelementigem Copilot-Katalog und der „Nicht zertifiziert"-Anzeige.
Zugehörige Funktion: UI-Test.

## `src/Softwareschmiede.Tests/Application/Services/ScmProcessingModeServiceTests.cs:137–214`

Aktuelle Umsetzung: Gating-Tests verdrahtet auf `DefaultOrchestrationPluginId`.
Zugehörige Funktion: Moduswechsel-Tests.

## `src/Softwareschmiede.Tests/Application/Services/ScmSmartWorkOrderPullServiceTests.cs:72–77` und `OrchestrationRetentionServiceTests.cs:46`

Aktuelle Umsetzung: `IOrchestrationAgentBackend`-Registrierung mit `FakeOrchestrationAgentBackend`/Mocks.
Zugehörige Funktion: Integrationstests der smarten Pull-/Retention-Pfade.

## `src/Softwareschmiede.Tests/E2E/E2E_SettingsProcessingModeTests.cs:81`

Aktuelle Umsetzung: E2E-Test setzt `ScmOrchestrationPluginKey` auf den Default.
Zugehörige Funktion: WPF-E2E.

## `src/Softwareschmiede.Tests/Infrastructure/Orchestration/CopilotOrchestrationCertificationTests.cs:57`, `CopilotOrchestrationInfrastructureTests.cs:353`, `RealCopilotOrchestrationChainTests.cs:410–414`, `FakeOrchestrationAgentBackend.cs:15`

Aktuelle Umsetzung: Versionsfeste Zertifizierungs-/Registry-Assertions bzw. Fake-Backend.
Zugehörige Funktion: Copilot-Orchestrierungstests.

## Dokumentation

## `docs/help/einstellungen/ablauf-anwender.md:79–84` und `ablauf-technisch.md:13–24`

Aktuelle Umsetzung: Benutzer-/Technikdoku beschreibt „zertifizierte GitHub Copilot CLI" als einzige Option und „nicht exakt zertifizierte native Copilot CLI 1.0.125" als Gate-Grund.
Zugehörige Funktion: Hilfedokumentation.

## Weitere querschnittlich relevante Stellen (ohne die obigen Suchmuster)

## `src/Softwareschmiede/Domain/Entities/Project.cs:26`

Aktuelle Umsetzung: `OrchestrationSessionId` ohne Plugin-Bindung/Plugin-Markierung — bei Pluginwechsel nicht unterscheidbar, welches Backend die Session erzeugt hat.
Zugehörige Funktion: Recovery nach Neustart.

## `src/Softwareschmiede/Infrastructure/Orchestration/OrchestratedAcpSession.cs:56–60,69–74`

Aktuelle Umsetzung: `session/new`/`session/load` immer mit leerem `mcpServers`-Array; kein `authenticate`-Schritt in `OrchestratedAcpSessionFactory` (initialize ohne Auth-Behandlung).
Zugehörige Funktion: ACP-Hülle der Orchestrierung.

## `src/Softwareschmiede/Infrastructure/Acp/AcpSessionService.cs:137–194` (normaler Aufgabenpfad)

Aktuelle Umsetzung: `authenticate` nur mit `methodId` und interaktivem Warten (bis 5 min); `AcpAuthenticateRequest` besitzt kein `_meta`-Feld (`AcpProtocolDtos.cs:43`).
Zugehörige Funktion: Auth-Mechanismus des Aufgabenpfads — relevant als Referenz für die geforderte Devin-`meta.api_key`-Problematik.
