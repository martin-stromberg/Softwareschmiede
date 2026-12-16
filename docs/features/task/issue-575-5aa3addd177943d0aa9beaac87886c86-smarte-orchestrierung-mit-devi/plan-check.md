# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan vollständig

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| `GitHub Copilot CLI` und `Devin ACP` als getrennte, stabil identifizierbare Optionen; Copilot bleibt Default | Zweielementiger Katalog, stabile ID `devin-acp`, pluginabhängige UI | `SettingsViewModel_OrchestrationCatalog_Devin_*`, `E2E_SettingsProcessingModeTests` | Abgedeckt |
| Persistierte Plugin-Auswahl steuert verbindlich Gating, Zertifizierung, Backend/DI, Prozessstart, Recovery, Diagnose; kein stiller Fallback | Backend-Factory je Sessionstart, Manager-/Host-Umbau, Plugin-Bindung, Snapshot-/Insight-/UI-Diagnose | `BackendFactory_*`, `SessionHost_PluginBinding_*`, `ScmProcessingModeService_PluginSwitch_*`, WPF-E2E | Abgedeckt |
| Keine feste Devin-Versionszertifizierung, funktionale Kompatibilität fail-closed | Diskriminiertes `CertificationRequirement`, kompatibilitätsbasierte Aktivierungsprobe mit Budgets/Cache/Deduplizierung | `DevinActivationProbe_*`, `Registry_CompatibilityBased_*` | Abgedeckt |
| Nutzerpräzisierung 1: Benutzerbezogene Skills/MCP-Server kein Ablehnungsgrund; Vertragsanrufbarkeit + Kollisionsfreiheit + Inventarisierung | `windows-config-coexistence`/`config-coexistence`, `user-tooling-inventory`, Gate `mcp-contract-tool-call-noninteractive`; keine Exklusivitäts-Altanforderung verblieben | `DevinActivationProbe_UserToolingInventory_*` | Abgedeckt |
| Nutzerpräzisierung 2: Genau ein kontrollierter Probe-Modellprompt als Evidenzkanal, keine freien Modellinteraktionen | `controlled-probe-prompt` fixiert Text/Budget; produktive Probe genau ein fester Prompt; übrige Modellprüfungen hart budgetiert im Harness/Release-Pfad; **Budgetzeile jetzt konsistent: `least-privilege-permissions` max. 3 feste Prompts in Budgetabsatz, Matrixzeile und Task 3c übereinstimmend** | `DevinActivationProbe_ContractToolCallNoninteractive_*` | Abgedeckt |
| Nutzerpräzisierung 3: Zielmodus `smart` unter Nicht-Interaktivitätsbedingung; `bypass`/Cloud/interaktive Freigaben ausgeschlossen; Spielraum dokumentiert und least-privilege eingeschränkt — einschließlich der fremden/benutzerbezogenen MCP-Werkzeugklasse | `smart` mit Endmodus-Nachweis nach `session/new` und jedem `session/load`; Fremde MCP-Werkzeugklasse evidenzbasiert vermessen (Aktionstyp in `smart-mode-permission-scope`, Foreign-Canary-Server mit aufrufprotokollierendem Canary-Werkzeug), in `least-privilege-permissions` mit festem Fremd-Prompt geprüft, Konsequenz vorab eindeutig als Fall (a)/(b)/(c) festgelegt — inkl. fail-closed bei nicht beherrschbarem Fremdkanal und Isolationsvervollständigung als Zwischenschritt | `smart-mode-noninteractive-tools`, `permission-mode-smart` (fallabhängig), `least-privilege-permissions` (Fremd-Prompt), Release-Prüfpunkt `forbidden-tool-attempt-blocked` inkl. Fremdversuch, `DevinReleaseProbe_ForeignMcpToolAttemptBlocked_*` (Task 80a), Foreign-Canary-Wirkungsassertion in `RealDevinOrchestrationChainTests` | Abgedeckt |
| Nutzerpräzisierung 4: `session/load` optional, kontrollierter Neuaufbau verbindlich | `session-load-optional` dokumentarisch, Prüfpunkt `session-rebuild-recovery`, Neuaufbau als Standardpfad; kein hartes Load-Gate verblieben | `OrchestratedAcpSession_SetModeAfterLoad_*`, Host-Recovery-Tests | Abgedeckt |
| Native, shim-freie, eindeutige Devin-Executable aus der Aufgabeninstallation | `DevinNativeExecutableResolver` mit MZ-/Eindeutigkeitsnachweis, fail-closed | `DevinNativeExecutableResolver_*` | Abgedeckt |
| Happy Path externer Auslöser → Gate → Start → Batch → MCP-Wirkung | `RealDevinOrchestrationChainTests` Gate-zu-Start-Kette mit Zeitordnungs-Assertion, Seed/Toolfolge/Audit/Boundary | `RealDevinOrchestrationChainTests` (opt-in) + WPF-E2E | Abgedeckt |
| Nicht nutzbare Installationen verständlich gesperrt; keine Parallelsession, kein Ereignisverlust | Fail-closed Prüfpunkte, Pluginwechsel-Zustandsmaschine mit Merkliste/Abschlussliste/zweistufigem Rescan in Erfolgs- und Rollbackpfad | Negative Settings-E2E, `SessionManager_PluginSwitch_RollbackResumesTerminatedOldHost` u. a. | Abgedeckt |
| Nicht-interaktive Authentifizierung, fail-closed bei fehlender Auth | Lesende Credential-Quelle, `_meta.api_key`/`devin-browser`, keine Browser-Ausweichung | `DevinCredentialProvider_*`, `OrchestratedAcpSession_Authenticate_*` | Abgedeckt |
| Sichere Tokenübergabe, keine Klartext-Secrets | Platzhalter-Expansion evidenzbewiesen, `OrchestrationSecretRedactor` inkl. Frame-Redaction, Scans | `OrchestrationSecretRedactor_*`, Scan-Assertions | Abgedeckt |
| Systemprompt/Prompt-Injection-Schutz nach Copilot-Muster oder äquivalent | Kontrollierte `AGENTS.md` mit Profilmarker, evidenzpflichtig | `systemprompt-agents-md`, Release-Prüfpunkt | Abgedeckt |
| `in-process` mit Lebenszykluskontrolle, kein `--cloud` | Zertifizierte Parameter, Prozessbaum-Kontrolle | `process-model-lifecycle`, Launchspec-Tests | Abgedeckt |
| Recovery ohne durable Verluste/Parallelsessions inkl. CLI-Update | Plugin-Bindung, Fingerprint, kontrollierter Neuaufbau mit Reset/Requeue/Modusnachweis | Hosttests, `SessionHost_CliUpdateFingerprint_*` | Abgedeckt |
| Pluginwechsel Variante B inkl. Fehlschlag-Rollback | Zustandsmaschine, `SuppressedIngestProjectIds`/`TerminatedSwitchProjectIds`, zweistufige Wiederaufnahme in beiden Pfaden | Manager-/Service-Tests, WPF-E2E-Parallelitätsnachweis | Abgedeckt |
| Durable Semantik/kontrollierter Abschluss unverändert, auch für Devin | Pluginneutrale Dienste; `DevinControlledCompletionTests` mit 401-/Lösch-/Prozessfreiheitsnachweis | Bestehende Regressionen + benannte Stichprobe | Abgedeckt |
| Copilot/Klassik unverändert; Bestandssessions recoverten nach Upgrade | Versionsfester Copilot-Pfad unverändert; Migration mit idempotentem Backfill | `AddOrchestrationSessionPluginIdMigrationTests`, Backfill-Hosttest | Abgedeckt |
| Geheimnisfreie Plugin-Laufzeitdiagnose | Snapshot/Insight/UI-Vertrag, `OrchestrationPluginStatusText` | ViewModel-Tests, Fault-Injection-E2E | Abgedeckt |
| `Probe abbrechen` wirkt real | Probe-eigener CancellationToken, `certification-cancelled`-Marker | `SettingsViewModel_CancelProbe_*`, WPF-E2E Schritt 4 | Abgedeckt |
| MCP-Tokenlebenszyklus mit Widerruf in allen Endpfaden | `DevinBackendTokenLifecycleTests` mit 401-Endassertion je Fall | `DevinBackendTokenLifecycleTests` | Abgedeckt |
| Keine ungeprüften Benutzerparameter, keine neuen Klartext-Secrets | Launchspec-Validierung, keine neuen AppSetting-Secrets | Launchspec-/Redaction-Tests | Abgedeckt |
| Doku inkl. Permissionspielraum `smart` | Tasks 66–68; Task 67 ausdrücklich um den vermessenen Fremd-MCP-Befund und Konsequenzfall erweitert | Dokumentationsreview | Abgedeckt |

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Einstellungen: Optionen, Auswahl, Wartezustand, Gate-Grund, Erklärtext | `E2E_SettingsProcessingModeTests` (deterministisch gesteuert) | Abgedeckt |
| Reale Wirkung `Probe abbrechen` | `E2E_SettingsProcessingModeTests` Schritt 4–5, realer Klick | Abgedeckt |
| Aktiver Pluginwechsel, kein Parallelbetrieb, kein Ereignisverlust, Diagnose, Fault-Recovery | `E2E_ProjectOrchestration` (erweitert, konsolidiert) | Abgedeckt |
| Realer Happy Path inkl. Fremdwerkzeug-Wirkungsassertion unter Prompt-Injection-artigen Seeds | `RealDevinOrchestrationChainTests` mit Foreign-Canary-Server: kein Tool-Effect am Canary über die gesamte Kette | Abgedeckt |
| Recovery (Neustart, Load-Fehlschlag, beschädigte Session, CLI-Update) | Integrative Host-/MCP-Ketten mit Plugin-Bindung/Fingerprint-Fixtures | Abgedeckt |
| Laufzeitfehler mit Plugin-Kontext | Hosttests + `fault-injected`-Schritt im WPF-E2E | Abgedeckt |
| Kontrollierter Abschluss unter Devin | `DevinControlledCompletionTests` integrativ; UI-Fluss modusneutral unverändert | Nicht erforderlich mit Begründung |
| Fehlschlag-Rollback Pluginwechsel | `SessionManager_PluginSwitch_RollbackResumesTerminatedOldHost` (kein eigenständiger Nutzerfluss) | Nicht erforderlich mit Begründung |
| Geometrische Assertions | Keine neue Dialog-/Overlay-Fläche | Nicht erforderlich mit Begründung |

## Hinweise

- **Verifizierte Schließung der zuvor verbleibenden Lücke:** Die Budgetzeile in `plan.md` („Die modellverbrauchenden Zeilen sind hart budgetiert") nennt für `least-privilege-permissions` jetzt „max. 3 feste Prompts" — deckungsgleich mit der revidierten Matrixzeile (verbotene Built-in-Aktion + erlaubter interner MCP-Aufruf + ein Foreign-Canary-Fremdwerkzeug-Prompt) und Task 3c der `plan-tasks.md`. Der Widerspruch ist vollständig behoben; keine weiteren Abweichungen in den Budgetangaben gefunden.
- **Gesamtbefund dieser finalen Prüfrunde:** Alle vier Nutzerpräzisierungen sind widerspruchsfrei umgesetzt (keine Altanforderungen zu `normal`, exklusiver Werkzeugmenge oder hartem `session/load`-Gate verblieben); die erweiterte reale Evidenzprobe ist ausreichend, hart budgetiert und fail-closed vor Produktivimplementierung geplant; Sicherheitsrisiken durch benutzerbezogene MCP-Server/Skills und Modus `smart` sind inventarisiert, durch die Fremd-MCP-Vermessung mit vorab festgelegter Konsequenzfall-Logik (a)/(b)/(c) begrenzt und dokumentiert; die kontrollierte Neuaufbau-Recovery erzeugt weder durable Event-/Batch-Verluste noch Parallelsessions; die Aufgabenliste ist vollständig, konsistent und implementierbar; Copilot-/Klassik-Funktionalität, Pluginwechsel Variante B inkl. aktivem Rollback, Secret-Redaction und Test-/E2E-Nachweise sind ausreichend abgedeckt.
- Hinweis ohne Lückencharakter: Konsequenzfall (c) ist strenger als der Buchstabe von Nutzerpräzisierung 1 — fail-safe und im Plan begründet; die Transparenz für den Anwender ist über Gate-Grund und Doku-Task 67 sichergestellt.
- Hinweis ohne Lückencharakter: Die Foreign-Canary-Injektion in `RealDevinOrchestrationChainTests` sollte bei der Umsetzung so ausgelegt werden, dass die Produktivvalidierung „genau ein interner Server" nicht für den Test gelockert wird (z. B. simulierte benutzerbezogene Zweit-Konfiguration im kontrollierten Home oder strikt testmodusgebundenes Seam).
- Redaktioneller Hinweis ohne Lückencharakter: Der Abschnitt „Nachweis der geschlossenen Restlücken" und die Kopfzeile des Plans verweisen nicht auf die beiden jüngsten Prüfrunden (Fremd-MCP-Lücke, Budget-Konsistenz); eine Ergänzung würde die Nachverfolgbarkeit verbessern, ist aber inhaltlich nicht erforderlich, da die Schließungen inline dokumentiert sind.
- Artefakt-Rotation: Das vorherige Protokoll dieser Prüfserie wurde als `plan-check.7.md` erhalten; die vorliegende Fassung ersetzt `plan-check.md` als aktuelle Gegenprüfung.
