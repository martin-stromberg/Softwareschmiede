# Bestandsaufnahme: Devin ACP als Orchestrierungs-Plugin der smarten Orchestrierung

Analysiert wurde der vollständige bestehende smarte Orchestrierungspfad (Pluginvertrag, Zertifizierung, Launchspecs, Backend-Auswahl/DI, Sessionmanager, Recovery, interner MCP-Server, Einstellungen/UI) sowie der normale Devin-Plugin-/ACP-Aufgabenpfad, bezogen auf die Anforderung in [requirement.md](requirement.md). Ergänzend wurde die lokal installierte Devin CLI (`3000.17.20`) inklusive einer direkten ACP-Laufzeitprobe untersucht.

## Zusammenfassung

**Vorhanden:**

- Ein weitgehend pluginneutraler Orchestrierungskern ist bereits etabliert: `IOrchestrationAgentBackend`/`IOrchestrationAgentSession` als Backend-Abstraktion, `ProjectOrchestrationSessionManager`/`ProjectOrchestrationSessionHost` mit durable sequenzierter Batchverarbeitung, Recovery (`session/load` → kontrollierter Neuaufbau bei `OrchestrationSessionLoadException`), Pausen-, Audit-, Retention- und Endmeldungssemantik, interner Loopback-MCP-Server mit sessiongebundenem Bearer-Token (Hash-persistiert) und zehn verbindlichen Vertragswerkzeugen — alles pluginneutral.
- Der Pluginvertrag `IOrchestrationAcpPlugin` mit `OrchestrationLaunchRequest`/`OrchestrationLaunchSpec` existiert, ebenso die Isolations-Infrastruktur (`IsolatedAcpProcessFactory` mit vollständig neu aufgebauter Umgebungs-Whitelist, `OrchestratedAcpSession(Factory)` als generische ACP-Hülle inkl. `session/load`-Replay-Markierung und `AcpReplayIdempotencyProcessor`).
- Die Plugin-Auswahl ist bereits persistiert (`scm.processing.orchestration.plugin`, Default `github-copilot-cli`) und wirkt im Aktivierungs-Gating (`ValidateSmartActivationAsync(pluginId)` ist bereits plugin-parametriert); ein Pluginwechsel triggert das Gate erneut.
- Der normale Devin-Aufgabenpfad liefert einschlägige Erkenntnisse: `devin acp`-Startspec mit strict-whitelisteter Parameterfilterung, `RequestedSessionModeId`/`session/set_mode` für Berechtigungsmodi, `session/load`-Fortsetzung, Executable-Auflösung inkl. `Softwareschmiede.Devin.ExecutablePath` und das Wissen, dass Devin `~/.devin/config.json` sowie projektlokal `<cwd>/.devin/config.json` liest.
- Die Devin CLI ist auf dem Entwicklungsrechner installiert und angemeldet (`devin auth status`: Credentials in `%APPDATA%\devin\credentials.toml`).

**Fehlend bzw. hart auf Copilot verdrahtet:**

- Das Zertifizierungsmodell ist durchgehend versionsfest: `IOrchestrationAcpPlugin.RequiredAgentVersion`, `OrchestrationPluginOption.CertifiedVersion` (auch im UI-Label), `OrchestrationPluginCertificationRegistry.TryMarkCertified` (exakter Versionsgleichstand) und `OrchestrationPluginCertificationService.ValidateAsync` (einelementiger Katalog, jede andere Plugin-ID fest abgelehnt). Eine kompatibilitätsbasierte Devin-Prüfung ist strukturell nicht abbildbar.
- Die Backend-Auswahl existiert nicht: `App.xaml.cs` (Z. 444–455) registriert genau ein festes `CopilotOrchestrationAgentBackend`-Singleton; die persistierte Plugin-Auswahl wirkt **nicht** in Prozessstart, Recovery oder Laufzeitdiagnose — sie ist heute faktisch doch nahe am „reinen Anzeigewert" mit Gating-Wirkung, den die Anforderung ausschließt.
- `OrchestrationLaunchRequest` enthält Copilot-spezifische Felder (`CopilotHome`, `CacheHome`) im angeblich neutralen Vertrag; die ACP-Hülle hat keinen `authenticate`-Schritt, keine MCP-Injektion über `session/new`-`mcpServers` (immer leer) und kein `session/set_mode`.
- `Project.OrchestrationSessionId` ist nicht an das erzeugende Plugin gebunden; es gibt keinerlei Pluginwechsel-Übergangssemantik (kein kontrollierter Abschluss/Neuaufbau beim Wechsel, keine Invalidierung).
- Keine Devin-Orchestrierungsartefakte (`DevinOrchestrationPlugin`, nativer Resolver — der normale Pfad akzeptiert sogar `.cmd`/`.bat`-Shims, kein Layout/Backend/Certifier); kein shim-freier Native-Resolver für Devin.
- UI: fester Copilot-only-Erklärtext in `SettingsView.xaml`, versionsfestes Label im ViewModel.
- Die ACP-Laufzeitprobe bestätigt den zentralen Isolationsbedarf: `devin acp` verbindet **vor** dem initialize-Handshake eigenständig die globalen Benutzer-MCP-Server (`stitch`, `google-vision-recipe`, `finance`); der initialize-Handshake selbst blieb in der Probe unbeantwortet (Timeout — ungeklärt, siehe Unsicherheiten).

**Test-Ausgangszustand:** Alle drei ausgeführten Suiten sind vollständig grün: Unit-Tests (`Category!=OsInterface`) **3531 erfolgreich, 0 fehlgeschlagen, 3 übersprungen** (plattformbedingt, feature-irrelevant) von 3534; Integrationstests **465/465 erfolgreich**; StatusServer-Tests **576 erfolgreich, 0 fehlgeschlagen, 4 übersprungen** (Live-GitHub-Tests) — Nachweise in [inventory/tests.md](inventory/tests.md) samt TRX-Reports. Die `OsInterface`-Lane (E2E/ConPTY) wurde sandboxbedingt nicht ausgeführt; über sie wird keine Aussage getroffen.

## Details

- [Datenmodell](inventory/models.md) — Launch-Contracts, Zertifizierungsreports, `OrchestrationPluginOption`, `Project`-Orchestrierungsfelder, `AcpSessionSpec`, Einstellungsschlüssel, Devin-Installation/-Konfiguration des Hosts
- [Logik](inventory/logic.md) — Copilot-Plugin/Backend/Layout/Zertifizierer, ACP-Hülle, Sessionmanager/Host, Modussteuerung, MCP-Server/Werkzeuge, DI-Registrierung, Devin-Plugin normaler Pfad, `AcpSessionService`, Einstellungs-UI, verifizierte `devin acp`-CLI-Fakten
- [Enums](inventory/enums.md) — `ScmProcessingMode`, `ProjectOrchestrationTransitionState`, Event-/UserPrompt-Status
- [Interfaces](inventory/interfaces.md) — `IOrchestrationAcpPlugin`, `IOrchestrationAgentBackend`/`-Session`, `IOrchestrationPluginCertificationService`, `IOrchestrationMcpServer`, `IAcpSessionFactory`
- [Querschnitt](inventory/querschnitt.md) — repoweite Fundliste aller Verwendungsstellen der Plugin-/Zertifizierungskonvention inkl. DI- und UI-Texten
- [Devin-ACP-Recherche](inventory/devin-acp-recherche.md) — gesicherte CLI-/Laufzeitfakten und offene Unsicherheiten (getrennt dokumentiert)
- [Tests](inventory/tests.md) — Test-Ausgangszustand mit Nachweisen, Testklassen und Hilfsmethoden des Bereichs
