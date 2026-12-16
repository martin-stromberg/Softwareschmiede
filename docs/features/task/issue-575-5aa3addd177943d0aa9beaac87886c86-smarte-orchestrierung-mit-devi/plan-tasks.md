# Tasks: Devin ACP als Orchestrierungs-Plugin der smarten Orchestrierung

| # | Bereich | Aufgabe | Status | Testnachweis |
|---|---------|---------|--------|--------------|
| 1 | Evidenz | `DevinAcpEvidenceProbeTests`-Harness mit minimaler JSON-RPC-Prozesshülle, isoliertem Test-Home, Loopback-MCP-Probe-Servern und Pflichtprobe `visible-mcp-tools-protocol` implementieren | Offen | — |
| 2 | Evidenz | Evidenzprobe lokal mit `SWS_RUN_DEVIN_ACP_EVIDENCE=1` ausführen und alle Pflichtzeilen der Matrix in `devin-acp-evidence.md` redigiert dokumentieren | Offen | — |
| 3 | Evidenz | Aus dem Evidenzbefund die verbindlichen Werte für Auth-Methode, MCP-Injektionsmodus, wirksame Konfigurationspfade, Sessionmodus, Systemprompt-Kanal und protokollbasierten Nachweis der sichtbaren MCP-Werkzeugmenge im Produktplan/Pluginparameter fixieren | Offen | — |
| 4 | Datenmodell | `OrchestrationCertificationRequirement` mit diskriminierten Varianten `VersionPinned` und `CompatibilityBased` anlegen | Offen | — |
| 5 | Datenmodell | `OrchestrationPluginAuthSpec` inklusive verbindlicher Devin-Method-ID `devin-browser`, `_meta.api_key`-Parameterregel und nicht-interaktiver Secretquelle anlegen | Offen | — |
| 6 | Datenmodell | `OrchestrationPluginMcpInjectionMode` mit `ConfigFile` und `SessionNewMcpServers` anlegen | Offen | — |
| 7 | Datenmodell | `OrchestrationHomeIsolation` als validiertes Value Object für kontrollierte Systemumgebungs-Overrides anlegen | Offen | — |
| 8 | Datenmodell | `OrchestrationLaunchRequest` von Copilot-spezifischen Feldern auf neutrales `ConfigDirectories` umstellen | Offen | — |
| 9 | Datenmodell | `OrchestrationLaunchSpec` um kontrollierte Systemumgebungs-Overrides erweitern | Offen | — |
| 10 | Datenmodell | `Project.OrchestrationSessionPluginId` hinzufügen | Offen | — |
| 11 | Datenmodell | EF-Migration `AddOrchestrationSessionPluginId` inklusive idempotentem Backfill nichtleerer Bestands-`OrchestrationSessionId`-Werte auf `github-copilot-cli` erstellen | Offen | — |
| 12 | Pluginvertrag | `IOrchestrationAcpPlugin` um `CertificationRequirement`, `AuthSpec`, `McpInjectionMode` und `RequestedSessionModeId` erweitern und `RequiredAgentVersion` ersetzen | Offen | — |
| 13 | Pluginvertrag | `CopilotOrchestrationPlugin` auf den neuen Vertrag umstellen, ohne Launch- oder Zertifizierungsverhalten zu ändern | Offen | — |
| 14 | Pluginvertrag | `DevinOrchestrationPlugin` mit ID `devin-acp`, kompatibilitätsbasiertem Requirement, AuthSpec, evidenzbasiertem MCP-Injektionsmodus und Zielmodus `normal` anlegen | Offen | — |
| 15 | Zertifizierungskern | `OrchestrationPluginCertificationRegistry.TryMarkCertified` requirement-abhängig machen | Offen | — |
| 16 | Prozessisolation | `IsolatedAcpProcessFactory` um Anwendung kontrollierter Systemumgebungs-Overrides erweitern | Offen | — |
| 17 | Prozessisolation | Validierung der Override-Schlüssel, kanonischen Pfade innerhalb des Sessionroots, UNC-/Symlink-Ausschluss und Kollisionen implementieren | Offen | — |
| 18 | ACP-Hülle | `OrchestratedAcpSessionFactory` um optionalen `authenticate`-Schritt mit `_meta`-Serialisierung und Timeout erweitern | Offen | — |
| 19 | ACP-Hülle | `OrchestratedAcpSession` um MCP-Injektion über `session/new`-`mcpServers` für den Modus `SessionNewMcpServers` inklusive transienter Server-/Authorization-Header-Referenz erweitern | Offen | — |
| 20 | ACP-Hülle | `OrchestratedAcpSession` um verbindliches `session/set_mode` inklusive Validierung gegen `availableModes` erweitern: nach `session/new` und nach jedem erfolgreichen `session/load` vor dem ersten folgenden Prompt, mit fail-closed Neuaufbau bei Fehlschlag/Abweichung | Offen | — |
| 21 | ACP-Hülle | Permission-Request-Behandlung um geheimnisfreie Diagnosezählung bei weiterhin immer Cancelled-Antwort erweitern | Offen | — |
| 22 | Secret-Fluss | `DevinCredentialProvider` zum lesenden, validierenden Laden von `windsurf_api_key` aus realer `%APPDATA%\devin\credentials.toml` implementieren | Offen | — |
| 23 | Secret-Fluss | Sicherstellen und testbar machen, dass der Devin-API-Key weder in Launch-Umgebung, Prozessargumenten noch im isolierten Profil landet | Offen | — |
| 24 | Secret-Redaction | `OrchestrationSecretRedactor` für dynamische Bearer-Token, API-Keys und Secret-Feldnamen implementieren | Offen | — |
| 25 | Secret-Redaction | Frame-Redaction vor allen `FrameTransmitted`-Events sowie Redaction in ACP-stderr/stdout-Verarbeitung, Backend-Logging, Transkripten und Fehlertexten integrieren | Offen | — |
| 26 | Secret-Redaction | Redaction in Zertifizierungsreports, Gate-Gründe und UI-Diagnosetexte integrieren | Offen | — |
| 27 | Devin-Orchestrierung | `DevinNativeExecutableResolver` mit shim-freier nativer Auflösung, MZ-Nachweis und Eindeutigkeitsprüfung implementieren | Offen | — |
| 28 | Devin-Orchestrierung | `DevinOrchestrationLayoutFactory` mit geschützter HOME/APPDATA/LOCALAPPDATA/XDG/tmp/work-Struktur implementieren | Offen | — |
| 29 | Devin-Orchestrierung | Kontrollierte Devin-`config.json` mit `permission_mode:"normal"` und least-privilege-Deny/Allow-Regeln schreiben | Offen | — |
| 30 | Devin-Orchestrierung | Kontrollierte Devin-`mcp_config.json` modusabhängig schreiben: bei `ConfigFile` genau ein interner Remote-Server mit `${SWS_ORCHESTRATION_MCP_TOKEN}`-Headerreferenz, bei `SessionNewMcpServers` eine leere `mcpServers`-Map | Offen | — |
| 31 | Devin-Orchestrierung | Kontrollierte `%APPDATA%\devin\AGENTS.md` als Systemprompt-/Regelträger inklusive Profilmarker und Prompt-Injection-Schutz schreiben | Offen | — |
| 32 | Devin-Orchestrierung | `agent-fingerprint.json` beim Session-Neuaufbau schreiben und bei Recovery gegen die aktuelle Executable prüfen | Offen | — |
| 33 | Devin-Orchestrierung | `DevinOrchestrationPlugin.CreateLaunchSpec` für `devin acp --process-model in-process` ohne `--cloud` und ohne Benutzer-Freitextparameter implementieren | Offen | — |
| 34 | Devin-Orchestrierung | `DevinOrchestrationAgentBackend` mit MCP-Tokenlebenszyklus, Layout, Credential-Übergabe, Prozessstart und kontrolliertem Beenden implementieren | Offen | — |
| 35 | Laufzeit/DI | `IOrchestrationAgentBackendFactory` definieren | Offen | — |
| 36 | Laufzeit/DI | Produktive `OrchestrationAgentBackendFactory` mit benannter Copilot-/Devin-Auflösung und fail-closed unbekannter IDs implementieren | Offen | — |
| 37 | Laufzeit/DI | `ProjectOrchestrationSessionManager` von festem Backend auf Backend-Factory umstellen | Offen | — |
| 38 | Laufzeit/DI | `ProjectOrchestrationService` um gemeinsame Persistierung und Löschung von SessionId und Plugin-ID erweitern | Offen | — |
| 39 | Laufzeit/DI | `ProjectOrchestrationSessionHost` um Plugin-Bindung bei `session/load` und Neuaufbau erweitern | Offen | — |
| 40 | Laufzeit/DI | Host-Recovery um Fingerprint-Mismatch als kontrollierten Neuaufbaugrund erweitern | Offen | — |
| 41 | Laufzeitdiagnose | `ProjectOrchestrationHostRuntimeSnapshot` um `ActivePluginId`, `ActivePluginDisplayName`, `BoundSessionPluginId` und `PluginRuntimeState` erweitern | Offen | — |
| 42 | Laufzeitdiagnose | `ProjectOrchestrationInsight` und `ProjectOrchestrationInsightService` um denselben Plugin-Diagnosevertrag erweitern | Offen | — |
| 43 | Laufzeitdiagnose | `ProjectDetailViewModel` um `OrchestrationPluginStatusText` mit bereit/aktiv/fehlerhaft-Texten erweitern | Offen | — |
| 44 | Laufzeitdiagnose | Projektdetail-View um gebundenes `OrchestrationPluginStatusText`-Element mit AutomationName erweitern | Offen | — |
| 45 | Laufzeitdiagnose | Settings-Laufzeitstatus um geheimnisfreien Plugin-Kontext ergänzen | Offen | — |
| 46 | Laufzeit/DI | `App.xaml.cs` produktiv auf beide Backends plus Backend-Factory umstellen | Offen | — |
| 47 | Laufzeit/DI | `App.xaml.cs` im Orchestrations-Testmodus eine Factory mit Recording-Backend und Plugin-Kontext registrieren | Offen | — |
| 48 | Testmodus | `RecordingOrchestrationPluginCertificationService` mit steuerbaren Ergebnissen, Gründen/Prüfpunkt-IDs sowie festen/manuellen Verzögerungen je Plugin implementieren und nur im Orchestrations-Testmodus registrieren | Offen | — |
| 49 | Pluginwechsel | `ProjectOrchestrationSessionManager.BeginPluginSwitchAsync` mit Zustandsmaschine und zentraler Sperrung neuer Starts implementieren | Offen | — |
| 50 | Pluginwechsel | `ProjectOrchestrationSessionHost.TerminateForPluginSwitchAsync` mit Turn-Abbruch, Prozessende, Tokenwiderruf und Reset nicht quittierter Arbeit implementieren | Offen | — |
| 51 | Pluginwechsel | Timeout-, Kill- und Fehlerverhalten des Übergangs mit 20 s je Host, 90 s Gesamtbudget und Abbruch ohne Auswahländerung implementieren | Offen | — |
| 52 | Pluginwechsel | Geordnete Wiederaufnahme betroffener Projekte nach erfolgreichem Commit der Zielauswahl implementieren | Offen | — |
| 52a | Pluginwechsel | Merkliste `SuppressedIngestProjectIds` im Manager implementieren: während `PluginSwitchInProgress` unterdrückte Ingest-/Zwischenprompt-Benachrichtigungen eintragen und nach `CommitSelection` (sowie im Fehlschlag-Fall unter alter Auswahl) erneut anstoßen | Offen | — |
| 52b | Pluginwechsel | Vollständigen idempotenten pending-Rescan aller Projekte nach dem Commit sowie einmalig nach `RestoreSessionsAsync` implementieren | Offen | — |
| 52c | Pluginwechsel | Abschlussliste `TerminatedSwitchProjectIds` im Manager implementieren: jedes durch den Wechsel beendete Projekt mit Beendigungsausgang eintragen und geheimnisfrei ins Diagnoseprotokoll schreiben | Offen | — |
| 52d | Pluginwechsel | Fehlschlag-Rollback aktiv machen: bei `TerminatingOldSessions → Stable` unter alter Auswahl denselben zweistufigen Wiederaufnahmeweg (Merkliste + vollständiger idempotenter pending-Rescan) anstoßen, sodass alle `TerminatedSwitchProjectIds`-Projekte mit durablem pending Stand ohne App-Neustart und ohne neues Ereignis wieder angestoßen werden; Sperrung erst nach Abschluss des Wiederanstoßes zurücksetzen | Offen | — |
| 53 | Pluginwechsel | `ScmProcessingModeTransitionLock` als prozessweites Singleton anlegen, registrieren und in `ScmProcessingModeService` zur Serialisierung aller Modus-/Pluginwechsel verwenden | Offen | — |
| 54 | Pluginwechsel | `ScmProcessingModeService.ChangeModeAsync` auf Reihenfolge Gate → Terminierung → atomares Schreiben → Wiederaufnahme umstellen | Offen | — |
| 55 | Zertifizierung | `DevinOrchestrationCertifier.CertifyActivationAsync` mit den geplanten deterministischen Aktivierungsprüfpunkten einschließlich hartem Gate-Prüfpunkt `visible-mcp-tools-exact-contract` implementieren | Offen | — |
| 56 | Zertifizierung | Harte 120-s-Grenze, Schritt-Timeouts, Cancellation, Prozessbaum-Kill und Probe-Root-Cleanup der Aktivierungsprobe implementieren | Offen | — |
| 57 | Zertifizierung | In-flight-Deduplizierung sowie 15-min-Erfolgs- und 30-s-Negativcache der Devin-Aktivierungsprobe implementieren | Offen | — |
| 58 | Zertifizierung | `DevinOrchestrationCertifier.CertifyReleaseAsync` mit modell-/semantikabhängigen Prüfpunkten implementieren | Offen | — |
| 59 | Zertifizierung | `OrchestrationRealServerCertifier` plugin-parametrierbar machen oder `DevinRealServerCertifier` ergänzen | Offen | — |
| 60 | Zertifizierung | `OrchestrationPluginCertificationService.GetCertifiedPlugins` auf zweielementigen Katalog erweitern | Offen | — |
| 61 | Zertifizierung | `OrchestrationPluginCertificationService.ValidateAsync` für Devin an die produktive Aktivierungsprobe anbinden | Offen | — |
| 62 | Zertifizierung | `OrchestrationPluginCertificationResult` und Optionen um requirement-gerechte Anzeige sowie optionale `FailureCode`/`CheckId`-Diagnose erweitern | Offen | — |
| 63 | UI | `SettingsViewModel`-Katalog und Label-Logik für Copilot versionsfest und Devin ohne Versionslabel umstellen | Offen | — |
| 64 | UI | Pluginabhängigen Erklärtext in `SettingsViewModel` und `SettingsView.xaml` implementieren | Offen | — |
| 65 | UI | Sichtbaren Zertifizierungs-Wartezustand mit deaktiviertem Speichern/Pluginwechsel und expliziter Schaltfläche `Probe abbrechen` in den Einstellungen implementieren | Offen | — |
| 66 | Dokumentation | `docs/help/einstellungen/ablauf-anwender.md` um Devin-Auswahl, Wartezeit, Gate-Gründe und Pluginwechsel ergänzen | Offen | — |
| 67 | Dokumentation | `docs/help/einstellungen/ablauf-technisch.md` um Auth-, Isolations-, Recovery- und Diagnosarchitektur ergänzen | Offen | — |
| 68 | Dokumentation | Devin-Plugin- und Orchestrierungsdokumentation um die ACP-Orchestrierungsbeziehung und Sicherheitsgrenzen ergänzen | Offen | — |
| 69 | Testinfrastruktur | `AcpTestServer` um `authenticate` inklusive `_meta.api_key`, `authMethods`, `session/set_mode` und Modi-Simulation erweitern | Offen | — |
| 70 | Testinfrastruktur | `RecordingOrchestrationTestControl` als atomar aktualisierbare JSON-Steuerdatei inklusive Umgebungsvariable `SOFTWARESCHMIEDE_TEST_ORCHESTRATION_CONTROL` implementieren | Offen | — |
| 71 | Testinfrastruktur | `FakeOrchestrationAgentBackend` und `OrchestrationSessionHarness` factory-kompatibel und pluginbewusst machen | Offen | — |
| 72 | Testinfrastruktur | `RecordingOrchestrationAgentBackend` um steuerbare Ack-Modi `immediate`/`delayed`/`manual` inklusive cancellation-fähigem in-flight Hold und Logmarker `prompt-ack-waiting` erweitern | Offen | — |
| 73 | Testinfrastruktur | `RecordingOrchestrationAgentBackend` um einmalige, verbrauchbare Fault-Controls `communication-error`, `process-exit` und `load-failure` inklusive Logmarker `fault-injected` erweitern | Offen | — |
| 74 | Tests | `DevinOrchestrationInfrastructureTests` für Resolver und CredentialProvider schreiben | Offen | — |
| 75 | Tests | `DevinOrchestrationInfrastructureTests` für LayoutFactory, controlled overrides und Launchspec schreiben | Offen | — |
| 76 | Tests | `OrchestratedAcpSessionTests` für Auth, MCP-Injektionsmodi und `session/set_mode` schreiben | Offen | — |
| 77 | Tests | `OrchestrationSecretRedactor`-Tests für ACP-Frames, Logs, Reports, Transkripte, UI-Texte und persistente Konfigurationen schreiben | Offen | — |
| 78 | Tests | Registry- und `OrchestrationPluginCertificationServiceTests` für kompatibilitätsbasierte Devin-Zertifizierung und Gate-Gründe schreiben | Offen | — |
| 79 | Tests | `DevinOrchestrationCertificationTests` für Aktivierungsumfang, exakt sichtbare MCP-Vertragswerkzeugmenge, Timeouts, Abbruch, Cache und Report-Redaction schreiben | Offen | — |
| 80 | Tests | `DevinActivationProbe_VisibleMcpToolsExactContract_*` für exakte Vertragsmenge sowie fehlende/zusätzliche/uneindeutige Werkzeuge und nicht ausführbaren Protokollkanal schreiben | Offen | — |
| 81 | Tests | `OrchestrationAgentBackendFactoryTests` schreiben | Offen | — |
| 82 | Tests | `ProjectOrchestrationSessionHostTests` um Plugin-Bindung sowie Neuaufbau bei Abweichung/postmigratorischer Datenintegritätsverletzung erweitern | Offen | — |
| 83 | Tests | `ProjectOrchestrationSessionHostTests` um Recovery einer per Migration auf `github-copilot-cli` backfilled Bestands-Copilot-Session mit unverändertem `session/load` erweitern | Offen | — |
| 84 | Tests | `AddOrchestrationSessionPluginIdMigrationTests` in `Softwareschmiede.IntegrationTests` für Spaltenanlage, Copilot-Backfill nichtleerer Legacy-Sessions, neutrale leere Session-IDs, Idempotenz, `Down()` und Migration bis Latest schreiben | Offen | — |
| 85 | Tests | `ProjectOrchestrationSessionHostTests` um CLI-Update-Fingerprint-Recovery mit zweiter Executable-/manipulierter Fixture erweitern | Offen | — |
| 86 | Tests | Manager-/Service-Tests für vollständige Pluginwechsel-Zustandsmaschine, In-flight-Reset, keine Parallelität und Fehler ohne Auswahländerung schreiben | Offen | — |
| 87 | Tests | `RecordingOrchestrationTestControl_*` für atomare Updates, Validierung, Ack-Delay/Manual-Hold/Cancellation, Verbrauch einmaliger Faults und deterministische Zertifizierungsergebnisse schreiben | Offen | — |
| 88 | Tests | `ProjectDetailViewModelTests` für Pluginstatus bereit/aktiv/fehlerhaft und geheimnisfreie Fehleranzeige schreiben | Offen | — |
| 89 | Tests | `SettingsViewModelTests` für zweielementigen Katalog, pluginabhängige Texte und Wartezustand erweitern | Offen | — |
| 90 | Tests | Bestehende Copilot-Infrastruktur-, Certifier- und Real-Chain-Tests an den geänderten Vertrag anpassen und fachliche Copilot-Erwartungen unverändert halten | Offen | — |
| 91 | Tests | `OrchestrationEndToEndMcpChainTests`, `ScmSmartWorkOrderPullServiceTests` und `OrchestrationRetentionServiceTests` an Factory-DI anpassen | Offen | — |
| 92 | E2E-Tests | `E2E_SettingsProcessingModeTests` im selben konsolidierten Lauf um Devin-Option, deterministisch gesteuerten Wartezustand, positive/negative Probeergebnisse, fail-closed Gate-Anzeige und pluginabhängigen Erklärtext erweitern | Offen | — |
| 93 | E2E-Tests | `E2E_ProjectOrchestration` im selben konsolidierten Lauf um aktiven Pluginwechsel, deterministischen in-flight Hold, Fault-Injection, Recording-Parallelitätsnachweis, Ereigniserhalt und Plugin-Diagnose erweitern | Offen | — |
| 94 | E2E-Tests | `RealDevinOrchestrationChainTests` mit der geplanten Seed-, Toolfolge-, Audit-, Boundary-, Isolation-, Secret-, Timeout- und Cleanup-Matrix implementieren | Offen | — |
| 95 | Verifikation | Vollständigen Build `dotnet build Softwareschmiede.slnx` ausführen und Fehler beheben | Offen | — |
| 96 | Verifikation | Stabile Unit-Test-Lane synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` ausführen und grün machen | Offen | — |
| 97 | Verifikation | Stabile Integrationslane synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj --filter "Category!=OsInterface"` ausführen und grün machen | Offen | — |
| 98 | Verifikation | OsInterface-Lane der Haupttests synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface"` ausführen oder die benannte manuelle Abnahme der Pflicht-E2Es dokumentieren | Offen | — |
| 99 | Verifikation | OsInterface-Integrationslane synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj --filter "Category=OsInterface"` ausführen oder deren exakte CI-/manuelle Abnahme mit diesem Befehl dokumentieren | Offen | — |
| 100 | Verifikation | `dotnet format Softwareschmiede.slnx --verify-no-changes` ausführen und Formatfehler beheben | Offen | — |
| 101 | Testmodus | Manuellen Zertifizierungs-Hold der Recording-Probe cancellation-echt machen: probe-eigenen CancellationToken beachten, bei Abbruch kontrolliert ohne Ergebnis enden und Marker `certification-cancelled plugin=<id>` schreiben | Offen | — |
| 102 | Tests | `SessionManager_PluginSwitch_SuppressedIngestWithoutHost_ResumedAfterCommit` schreiben: durable Ereignis und Zwischenprompt für Projekt ohne alten Host während `PluginSwitchInProgress`, Wiederanstoß und Verarbeitung nach `CommitSelection` ohne App-Neustart/neues Ereignis, Rescan-Sicherheitsnetz und Fehlschlag-Fall unter alter Auswahl | Offen | — |
| 103 | Tests | `SettingsViewModel_CancelProbe_*` schreiben: probe-eigener CancellationToken der geteilten Probe wird ausgelöst, kontrollierte Beendigung, kein Ergebnis/Cache, Auswahl unverändert, verständlicher Wartezustands-Reset, erneute Probe beim nächsten Speichern | Offen | — |
| 104 | Tests | `OrchestratedAcpSession_SetModeAfterLoad_*` schreiben: verbindliches erneutes `session/set_mode` mit Endmodus-Nachweis nach `session/load`; Negativfälle Fehlschlag/Abweichung/Timeout führen fail-closed zum kontrollierten Neuaufbau; Copilot unverändert | Offen | — |
| 105 | Tests | Integrationstestklasse `DevinBackendTokenLifecycleTests` gegen realen Loopback-`OrchestrationMcpServer` schreiben: Tokenwiderruf bei Fehlstart, kontrolliertem Sessionende und `TerminateForPluginSwitchAsync`; Endassertion je Fall, dass wiederverwendetes Bearer-Token mit 401 abgelehnt wird | Offen | — |
| 106 | Tests | Integrationstestklasse `DevinControlledCompletionTests` schreiben: aktive Devin-Session, Auslöser smart → klassisch, Assertions Drain/Endmeldung, Sessionende, Tokenwiderruf (401-Nachweis), Sessionroot-Löschung, keine verbleibenden Devin-Prozesse, Persistenz ohne aktive Bindung | Offen | — |
| 107 | E2E-Tests | `E2E_SettingsProcessingModeTests` um den realen Klick auf `Probe abbrechen` erweitern: Marker `certification-cancelled`, kein `certification-end`, kein Cache, unveränderte Auswahl, verständlicher Reset, frische Probe beim erneuten Speichern — vor dem Erfolgsfall in derselben App-Instanz | Offen | — |
| 108 | Tests | `SessionManager_PluginSwitch_RollbackResumesTerminatedOldHost` schreiben: zwei Projekte/Hosts — Projekt A mit aktiver Alt-Plugin-Session und in-flight/durable pending Arbeit wird kontrolliert beendet, Projekt B verursacht anschließend den Terminierungs-/Timeout-Fehler; Assertions Wiederanstoß von A über den Rescan ohne App-Neustart/neues Ereignis, Host unter alter Plugin-Auswahl, Zustellung/Quittierung der pending Arbeit, keine Parallelität, erhaltener Recovery-/Unsicherheitsvermerk, `Stable` unter alter Auswahl | Offen | — |
| 109 | E2E-Tests | `RealDevinOrchestrationChainTests` auf den verbindlichen Gate-zu-Start-Auslöser umstellen: klassischer Ausgangsmodus, persistierte Devin-Auswahl über produktives `ScmProcessingModeService.ChangeModeAsync` mit realem `ValidateAsync("devin-acp")`, erst danach Ereignis-Seed und Sessionstart; Assertion der Zeitordnung Gate vor Start; keine geeedete interne Session | Offen | — |
