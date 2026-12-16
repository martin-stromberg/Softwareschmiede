# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan lückenhaft

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| `GitHub Copilot CLI` und `Devin ACP` als getrennte, stabil identifizierbare Optionen; Copilot bleibt Default | Zweielementiger Katalog, stabile ID `devin-acp`, pluginabhängige UI | `SettingsViewModel_OrchestrationCatalog_Devin_*`, `E2E_SettingsProcessingModeTests` | Abgedeckt |
| Persistierte Plugin-Auswahl steuert verbindlich Gating, Zertifizierung, Backend/DI, Prozessstart, Recovery, Diagnose; kein stiller Fallback | Backend-Factory je Sessionstart, Manager-/Host-Umbau, Plugin-Bindung, Snapshot-/Insight-/UI-Diagnose | `BackendFactory_*`, `SessionHost_PluginBinding_*`, `ScmProcessingModeService_PluginSwitch_*`, WPF-E2E | Abgedeckt |
| Keine feste Devin-Versionszertifizierung, funktionale Kompatibilität fail-closed | Diskriminiertes `CertificationRequirement`, kompatibilitätsbasierte Aktivierungsprobe mit Budgets/Cache/Deduplizierung | `DevinActivationProbe_*`, `Registry_CompatibilityBased_*` | Abgedeckt |
| Nutzerpräzisierung 1: Benutzerbezogene Skills/MCP-Server kein Ablehnungsgrund; Vertragsanrufbarkeit + Kollisionsfreiheit + Inventarisierung | `windows-config-coexistence`/`config-coexistence`, `user-tooling-inventory`, Gate `mcp-contract-tool-call-noninteractive`; keine Exklusivitäts-Altanforderung verblieben | `DevinActivationProbe_UserToolingInventory_*` | Abgedeckt |
| Nutzerpräzisierung 2: Genau ein kontrollierter Probe-Modellprompt als Evidenzkanal, keine freien Modellinteraktionen | `controlled-probe-prompt` fixiert Text/Budget; produktive Probe genau ein fester Prompt; übrige Modellprüfungen hart budgetiert im Harness/Release-Pfad | `DevinActivationProbe_ContractToolCallNoninteractive_*` — **aber interner Budget-Widerspruch, siehe L1** | **Lücke** (nur Budget-Konkretisierung, siehe unten) |
| Nutzerpräzisierung 3: Zielmodus `smart` unter Nicht-Interaktivitätsbedingung; `bypass`/Cloud/interaktive Freigaben ausgeschlossen; Spielraum dokumentiert und least-privilege eingeschränkt | `smart` mit Endmodus-Nachweis nach `session/new` und jedem `session/load`; Zulässigkeitsbedingung gate-wirksam; **L1 der Vorprüfung geschlossen:** Fremde MCP-Werkzeugklasse wird evidenzbasiert vermessen (Aktionstyp in `smart-mode-permission-scope` ergänzt, Foreign-Canary-Server mit aufrufprotokollierendem Canary-Werkzeug), in `least-privilege-permissions` mit einem festen Fremd-Prompt geprüft und die Konsequenz ist vorab eindeutig als Fall (a)/(b)/(c) festgelegt — inkl. fail-closed bei nicht beherrschbarem Fremdkanal und Isolationsvervollständigung als Zwischenschritt | `smart-mode-noninteractive-tools`, `permission-mode-smart` (fallabhängig erweitert), `least-privilege-permissions` (Fremd-Prompt ergänzt), Release-Prüfpunkt `forbidden-tool-attempt-blocked` inkl. Fremdversuch, `DevinReleaseProbe_ForeignMcpToolAttemptBlocked_*` (Task 80a), Foreign-Canary-Wirkungsassertion in `RealDevinOrchestrationChainTests` | Abgedeckt |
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

## Fehlende oder unvollständige Testanforderungen

Keine — die in der Vorprüfung beanstandete fehlende Fremd-MCP-Werkzeug-Evidenz ist vollständig nachgezogen (siehe L1-Schließung unten). Verbleibend ist ein interner Widerspruch in der Budgetvorgabe, siehe nächster Abschnitt.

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

## Fehlende oder unvollständige Planbestandteile

- [ ] **L1 (gering) — Interner Widerspruch in der harten Modellbudget-Vorgabe des Evidenz-Harness.** Die Budgetzeile in `plan.md` (Absatz nach der Evidenzmatrix, „Die modellverbrauchenden Zeilen sind hart budgetiert") nennt für `least-privilege-permissions` weiterhin „max. 2 feste Prompts". Die revidierte Matrixzeile `least-privilege-permissions` sowie Task 3c fordern dagegen drei feste Prompts (verbotene Built-in-Aktion + erlaubter interner MCP-Aufruf + **zusätzlich genau ein** Foreign-Canary-Fremdwerkzeug-Prompt). Die Budgetzeile ist die implementierungsleitende Kostenconstraint des Nutzers („keine unbegrenzten Modellinteraktionen"); ein Implementer, der sie als verbindlich liest, könnte den dritten Fremd-Prompt streichen und damit die L1-Schließung inhaltlich korrumpieren. Behebung: Budgetzeile auf „max. 3 feste Prompts" für `least-privilege-permissions` angleichen (Ein-Wort-Fix).

## Hinweise

- **L1 der Vorprüfung (Fremd-MCP-Werkzeuge in `smart`) ist substanziell und implementierbar geschlossen:** Die Konsequenzfälle (a) blockiert/permission-pflichtig, (b) nicht-interaktiv ausführbar aber per Deny beherrschbar (Deny-Regeln werden verbindlich, Gate-Prüfpunkt `permission-mode-smart` fallabhängig erweitert), (c) nicht beherrschbar → erst Isolationsvervollständigung, sonst fail-closed mit verständlichem geheimnisfreiem Gate-Grund sind vorab eindeutig festgelegt; Evidenzzeilen, Gate-Prüfpunkt, Release-Probe, Real-Chain-Assertion, Tasks 3b/3c/3e/29/58/67/80a/94 und die Doku sind konsistent nachgezogen. Die Begründung, dass Fall (c) kein Verstoß gegen Nutzerpräzisierung 1 ist (Ablehnungsgrund ist der unkontrollierbare Ausführungskanal, nicht die Präsenz), ist im Plan explizit und nachvollziehbar dokumentiert und durch die Anforderung („der Agent soll fachlich ausschließlich die freigegebene interne Vertragswerkzeugmenge nutzen", Prompt-Injection-Angriffsfläche externer SCM-Ereignisinhalte) gedeckt.
- Hinweis ohne Lückencharakter: Konsequenzfall (c) ist strenger als der Buchstabe von Nutzerpräzisierung 1 (die nur Präsenz/Kollision regelt). Das ist fail-safe und im Plan begründet, geht aber über die vom Anwender enumerierten fail-closed Bedingungen hinaus. Empfohlen: den Fall in der technischen Dokumentation und im Gate-Grund so darstellen, dass der Anwender die Härtungsentscheidung im Zertifizierungsergebnis transparent nachvollziehen kann (ist über Doku-Task 67 und Gate-Grund weitgehend sichergestellt).
- Hinweis ohne Lückencharakter (Implementierungsdetail spezifizieren): Die Foreign-Canary-Injektion in `RealDevinOrchestrationChainTests` („in die kontrollierte Konfiguration") steht im Spannungsverhältnis zur Validierungsregel „Genau ein interner Server" der produktiven MCP-Konfiguration. Es existieren sichere Umsetzungswege, ohne die Produktivvalidierung aufzuweichen — z. B. Ablage des Canary-Servers in einer *simuliert benutzerbezogenen* zweiten Konfigurationsdatei im kontrollierten Home (bildet den realen Fremdserver-Befund naturgetreu ab) oder ein strikt testmodusgebundenes Seam. Es sollte bei der Umsetzung explizit festgelegt werden, dass die Produktivregel „genau ein interner Server" nicht für den Test gelockert wird.
- Redaktionelle Hinweise (kein Lückencharakter): Der Abschnitt „Nachweis der geschlossenen Restlücken" und die Kopfzeile des Plans verweisen weiterhin nur auf die älteren Prüfrunden; die Schließung der Fremd-MCP-Lücke ist bislang nur inline in der Designentscheidung dokumentiert — für die Nachverfolgbarkeit wäre ein eigener Eintrag hilfreich. Die Validierungsregelzeile „Devin-Permissions" könnte die fall-(b)-Deny-Regeln ebenfalls nennen (bereits über `permission-mode-smart` und Task 29 abgedeckt).
- Artefakt-Rotation: Das vorherige Protokoll dieser Prüfserie wurde als `plan-check.6.md` erhalten; die vorliegende Fassung ersetzt `plan-check.md` als aktuelle Gegenprüfung.
