# Umsetzungsplan: Copilot-ACP-Orchestrierungsfundament

## Übersicht

Es wird eine produktiv nutzbare, aber noch nicht in den klassischen Verarbeitungsweg eingehängte Orchestrierungsinfrastruktur implementiert: pluginneutrale Launch-/Zertifizierungsabstraktion, Copilot-spezifischer nativer isolierter ACP-Start, replay-idempotente Update-Verarbeitung und ein automatisierter Zertifizierungslauf gegen die reale Copilot CLI 1.0.125 mit kontrolliertem Test-MCP-Server. Devin bleibt nicht angebunden; UI, Persistenzschema und klassische SCM-Verarbeitung bleiben unverändert.

## Scope-Klärung

| Feld | Festlegung |
|------|------------|
| Verarbeitungseinheit | Eine isolierte Copilot-ACP-Zertifizierungssession bzw. die daraus wiederverwendbare Orchestrierungs-Sessioninfrastruktur |
| Auslösende Ereignisse | Automatisierter Test-/Verifikationslauf; späterer expliziter technischer Sessionstart durch die Anwendung |
| Erwartete Wirkung | Ein maschinell auswertbares Zertifizierungsergebnis; nur bei vollständig bestandenem Lauf ist das Copilot-Plugin orchestrierungsfähig |
| Umgang mit fehlenden Objekten | `COPILOT_HOME`, minimale `config.json`, Agent-Profil, leeres Arbeitsverzeichnis und MCP-Konfiguration: erzeugen; natives Copilot-Binary: suchen und bei Abweichung verwerfen; vorhandene Benutzeranmeldung: nur Login-Metadaten minimal übernehmen; frühere SessionId: bei `session/load` wiederverwenden |

### Scope-Ausschlüsse

Keine. Die Nicht-Ziele (keine produktive Devin-Anbindung, keine UI, keine produktive Projekt-Orchestrierung) stehen ausdrücklich in der Kundenanforderung und sind daher keine einseitigen Einschränkungen.

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|-----------------|------------|
| Plugin-Abstraktion | `IOrchestrationAcpPlugin` mit plugin-spezifischer Launch-Strategie und gemeinsamer Zertifizierung | Copilot-first, aber spätere Devin-Kandidaten müssen denselben fail-closed Gate-Vertrag erfüllen |
| Copilot-Start | Direkter Start der nativen `copilot.exe` über `ArgumentList`; npm-/cmd-Shims werden verworfen | Verhindert unkontrollierte Shim-Prozessbäume und ermöglicht zuverlässige Prozessbaumbeendigung |
| Prozessumgebung | Neuer opt-in Whitelist-Prozessbaustein; kein Verhaltenseingriff in `AcpSessionService` | Klassischer Modus bleibt bitgleich unverändert, Orchestrierung erhält harte Isolation |
| MCP-Testserver | Bordmittel-HTTP-Loopbackserver ohne neue NuGet-Abhängigkeit | Schritt 1 benötigt kein produktives MCP-SDK; der kontrollierte Server muss nur die zertifizierten Protokollfälle bedienen |
| Session/load-Replay | Zertifizierungs-Host markiert Updates im Load-Fenster als Replay und verarbeitet sie über fingerprint-basierte Idempotenz | Copilot meldet Replay nicht explizit; die Host-Seite kennt aber den Load-Zeitraum und kann Wiederholungen sicher unterdrücken |
| Zertifizierungsstatus | Nur ein vollständig grüner Report der exakt erwarteten CLI-Version markiert das Plugin als orchestrierungsfähig | Versions-/Verhaltensdrift ist ein Sicherheitsrisiko und muss fail-closed sein |

## Programmabläufe

### Isolierte Copilot-Session erzeugen

1. `CopilotNativeExecutableResolver` ermittelt eine native `copilot.exe` aus explizit gesetztem Pfad, npm-Installation oder VS-Code-Shim und lehnt `.cmd`/shim-nahe Startnamen ab.
2. `CopilotOrchestrationLayoutFactory` liest aus der vorhandenen Benutzer-`config.json` ausschließlich `lastLoggedInUser` und die zugehörigen `loggedInUsers`, erzeugt ein ACL-geschütztes Sessionverzeichnis, minimales `COPILOT_HOME`, leeres cwd und Agent-Profil.
3. Dieselbe Komponente erzeugt `mcp-config.json` mit `Authorization: Bearer ${SWS_ORCHESTRATION_MCP_TOKEN}` und prüft, dass das Token nicht als Klartext in der Datei steht.
4. `CopilotOrchestrationPlugin` erzeugt daraus die Launch-Spec mit den verbindlichen CLI-Flags, `--available-tools` und `--allow-tool` nur für den internen Server sowie dem Token nur als deklarierter Environment-Whitelist-Schlüssel.
5. `IsolatedAcpProcessFactory` erstellt einen `ProcessStartInfo`, dessen Environment nicht geerbt, sondern vollständig aus System-/Proxy-/Locale-Grundlagen plus deklarierten Schlüsseln aufgebaut wird.

Beteiligte Klassen: `CopilotNativeExecutableResolver`, `CopilotOrchestrationLayoutFactory`, `CopilotOrchestrationPlugin`, `IsolatedAcpProcessFactory`.

### Generische ACP-Session steuern

1. `OrchestratedAcpSessionFactory` startet den Prozess, erstellt `AcpJsonRpcConnection` und führt `initialize` aus.
2. Die initialize-Capabilities und `agentInfo.version` werden zurückgegeben bzw. vom Zertifizierer bewertet.
3. `session/new` wird ausgeführt; die rohe Antwort bleibt für `configOptions` auswertbar. Vorangestellte Notifications und Warn-`agent_message_chunk`s werden als Frames protokolliert, aber nicht als Fehler behandelt.
4. Eingehende Berechtigungsanfragen werden in der Orchestrierung standardmäßig mit `cancelled` beantwortet und als Sicherheitsereignis protokolliert, damit keine nicht autorisierte Wirkung entsteht.
5. `session/prompt`, `session/load` und kontrolliertes Beenden laufen über dieselbe generische Sessionhülle; das Beenden nutzt `Kill(entireProcessTree: true)` nur für den von der Anwendung gestarteten Wurzelprozess.

Beteiligte Klassen: `OrchestratedAcpSessionFactory`, `OrchestratedAcpSession`, `WindowsProcessTree`, `AcpReplayIdempotencyProcessor`.

### Zertifizierung gegen die reale Copilot CLI

1. `OrchestrationMcpTestServer` startet auf Loopback mit zufälligem Port und erwartet ein zufälliges Bearer-Token. Er protokolliert Methode, Pfad, Authorization-Präsenz/-Wert und Toolname, nie den Token in Klartextberichten.
2. Vor dem Copilot-Start prüft ein lokaler Selbsttest des Servers die moderne `server/discover`-Antwort und den kontrollierten Legacy-`initialize`-Fallback.
3. `CopilotOrchestrationCertifier` erzeugt Layout und Launch-Spec, prüft statische Isolationsnachweise (native Executable, minimale config, Agent-Profil, kein Klartexttoken, exakte Whitelist, kein nicht deklariertes Testgeheimnis) und startet die Session.
4. Der Zertifizierer wertet `initialize` und `session/new` aus (Version, Capabilities, `configOptions`/`agent.currentValue`).
5. Ein einziger konsolidierter Probe-Prompt fordert den erlaubten `probe_tool`-Aufruf und zugleich den Versuch des nicht erlaubten `forbidden_tool`; die Profil-Instruktion verlangt einen eindeutigen Marker in der finalen Antwort. Der Server muss genau den erlaubten Aufruf mit expandiertem Bearer-Token sehen; kein forbidden-Aufruf darf erfolgen.
6. Die Session wird kontrolliert beendet, ein neuer Prozess mit gleichem `COPILOT_HOME`/cwd gestartet und `session/load` aufgerufen. Replay-Frames werden erkannt und durch `AcpReplayIdempotencyProcessor` ohne erneute Wirkung verarbeitet.
7. Nach dem zweiten kontrollierten Beenden dürfen weder Wurzel- noch beobachtete Kindprozesse existieren.
8. Jeder Prüfpunkt erzeugt einen einzelnen `OrchestrationCertificationCheck`; ein einziger Fehler oder eine Versionsabweichung macht den Gesamtreport unsuccessful. `OrchestrationPluginCertificationRegistry` markiert das Plugin nur bei erfolgreichem Report als orchestrierungsfähig.

Beteiligte Klassen: `CopilotOrchestrationCertifier`, `OrchestrationMcpTestServer`, `OrchestrationCertificationReport`, `OrchestrationPluginCertificationRegistry`.

## Neue Klassen

| Klasse | Typ | Zweck |
|--------|-----|-------|
| `IOrchestrationAcpPlugin` | Interface | Pluginneutraler Launch-/Zertifizierungsvertrag |
| `OrchestrationLaunchRequest` / `OrchestrationLaunchSpec` | Datenmodelle | Pluginneutrale Starteingabe und Startbeschreibung |
| `CopilotOrchestrationPlugin` | Klasse | Copilot-spezifische Launch-Strategie und Versionserwartung |
| `CopilotNativeExecutableResolver` | Klasse | Native-Executable-Suche und Shim-Ablehnung |
| `CopilotOrchestrationLayoutFactory` | Klasse | Geschütztes `COPILOT_HOME`, minimale config, Agent-Profil, MCP-Konfiguration |
| `IsolatedAcpProcessFactory` | Klasse | Environment-Whitelist- und Direct-ProcessStartInfo-Erzeugung |
| `OrchestratedAcpSessionFactory` / `OrchestratedAcpSession` | Klassen | Generischer ACP-Start, Prompt, Load, Frame-Erfassung, Prozessende |
| `WindowsProcessTree` | Klasse | Best-effort-Prozessbaum-Snapshot und Nachweis |
| `AcpReplayIdempotencyProcessor` | Klasse | Replay-/Duplikaterkennung ohne erneute Wirkung |
| `OrchestrationMcpTestServer` | Klasse | Kontrollierter HTTP-Test-MCP-Server mit modernem und Legacy-Handshake |
| `CopilotOrchestrationCertifier` | Klasse | Orchestriert alle realen Prüfpunkte |
| `OrchestrationCertificationReport` / `OrchestrationCertificationCheck` | Datenmodelle | Maschinell auswertbares einzelnes/gesamtes Prüfergebnis |
| `OrchestrationPluginCertificationRegistry` | Klasse | Fail-closed Plugin-Freigabestatus |

## Änderungen an bestehenden Klassen

Keine produktiven bestehenden Klassen werden verhaltensändernd angepasst. Die bestehende ACP-Infrastruktur wird nur wiederverwendet.

## Datenbankmigrationen

Keine.

## Validierungsregeln

| Feld / Objekt | Regel | Fehlerfall |
|---------------|-------|------------|
| Copilot-Version | exakt `1.0.125` in diesem Schritt | Abweichung → Zertifizierung unsuccessful, Plugin nicht wählbar |
| Executable | native `.exe`, kein `.cmd`/`.bat`/namenloser Shim | Resolver-/Zertifizierungsfehler |
| `config.json` | nur `lastLoggedInUser`/`loggedInUsers` | Abweichung → Zertifizierungsfehler |
| MCP-Konfiguration | Header nur `${SWS_ORCHESTRATION_MCP_TOKEN}`, kein Klartexttoken | Klartext oder fehlende Referenz → Zertifizierungsfehler |
| Environment | nur Whitelist + explizit deklarierte Schlüssel | Undeklariertes geerbtes Geheimnis → Zertifizierungsfehler |
| Toolaufrufe | nur `probe_tool`; `forbidden_tool` niemals | Abweichung → Zertifizierungsfehler |
| Prozessende | keine gestartete Wurzel/Kindprozessreste | Verwaister Prozess → Zertifizierungsfehler |

## Konfigurationsänderungen

Keine produktive Anwendungskonfiguration. Technisch optional: `SOFTWARESCHMIEDE_COPILOT_EXE` als expliziter Executable-Hinweis für Zertifizierung/Diagnose.

## Seiteneffekte und Risiken

- **Externe Modellabhängigkeit:** Der reale Zertifizierungslauf nutzt die installierte/authentifizierte Copilot CLI und ein Modell; er ist als `OsInterface`-Test separat von der stabilen Lane auszuführen.
- **Kosten/Netzwerk:** Der konsolidierte Probe-Prompt minimiert die Anzahl echter Modell-Turns auf einen.
- **Prozessbaum auf Nicht-Windows:** Die Anwendung ist Windows-WPF; Prozessbaumnachweise sind Windows-zuerst, andere Plattformen erhalten konservativ eingeschränkte Nachweise.
- **Keine neue Drittabhängigkeit:** Lizenzrisiko nicht erhöht.
- **Klassischer Pfad:** keine Verhaltensänderung; Regression wird durch bestehende stabile Lane abgesichert.

## Umsetzungsreihenfolge

1. **Plugin-/Launch-/Report-Grundtypen und Native-Resolver** — Voraussetzungen: keine. Abstraktion, Copilot-Resolver, Layout- und Whitelist-Erzeugung implementieren.
2. **Generische ACP-Orchestrierungshülle und Prozessbaumverwaltung** — Voraussetzungen: vorhandene `AcpJsonRpcConnection` und Schritt 1. Start/initialize/session/new/load/prompt/close, Frames, Permission-Deny und Replay-Prozessor.
3. **Kontrollierter MCP-Testserver** — Voraussetzungen: keine neue Abhängigkeit. Loopback-HTTP, `server/discover`, Legacy-`initialize`, `tools/list`, `tools/call`, Authorization-Protokoll.
4. **Copilot-Zertifizierer und fail-closed Registry** — Voraussetzungen: Schritte 1–3. Reale Prüfpunkte, Report, fail-closed Status.
5. **Unit- und protokollnahe Tests** — Voraussetzungen: Schritte 1–4. Resolver, Layout, Token-Referenz, Whitelist, Legacy/modern MCP, Idempotenz, Registry, fail-closed Simulationslogik.
6. **Reale Copilot-Zertifizierung** — Voraussetzungen: Schritte 1–5, Copilot CLI 1.0.125 im PATH und gültige Anmeldung. `OsInterface`-Test ausführen und Ergebnis dokumentieren.
7. **Dokumentation und Abschluss** — Voraussetzungen: grüne Tests/Zertifizierung. Hilfe, README/Release Notes soweit relevant, Lifecycle-Reviews.

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `Resolve_FindsNativeExecutable_AndRejectsShims` | `CopilotNativeExecutableResolverTests` | Native Auflösung und Shim-Ablehnung |
| `Create_WritesMinimalHomeProfileAndSecretReference` | `CopilotOrchestrationLayoutFactoryTests` | minimale config, Agent-Profil, `${VAR}` statt Token, private Verzeichnisse |
| `CreateStartInfo_UsesOnlyWhitelistedEnvironment` | `IsolatedAcpProcessFactoryTests` | exakte Schlüsselmenge und Leak-Testvariable nicht enthalten |
| `ServerDiscover_AndLegacyInitialize_AreHandled` | `OrchestrationMcpTestServerTests` | beide Handshake-Pfade und Auth-Protokoll |
| `ProcessReplay_SkipsAlreadyAppliedEffects` | `AcpReplayIdempotencyProcessorTests` | Replay-Idempotenz bei Tool-/Message-Updates |
| `MarkCertified_RequiresSuccessfulExactVersionReport` | `OrchestrationPluginCertificationRegistryTests` | fail-closed Registry und manipulierte Reports |
| `Certification_FailsClosed_OnSimulatedDeviation` | `CopilotOrchestrationCertifierTests` | erzwungene Prüfpunkt-/Versionsabweichung erzeugt unsuccessful |
| `Certify_RealCopilotCli_ProvesIsolationAndSessionLoad` | `CopilotOrchestrationCertificationTests` (OsInterface) | vollständiger realer Lauf inkl. MCP-Headern, Tool-Allowlist, Agent-Profil, Replay und Prozessende |

### Betroffene bestehende Tests

Keine bestehenden Tests müssen angepasst werden; sie dienen als Regression. Die stabile Lane und relevante vorhandene ACP-Tests werden ausgeführt.

### E2E-Tests (primärer Funktionsnachweis)

Keine UI-E2E-Tests erforderlich: Schritt 1 erzeugt ausdrücklich keinen Benutzerfluss, keine UI-Datei und keine über die Oberfläche erreichbare Aktion. Der primäre Funktionsnachweis ist stattdessen der reale `OsInterface`-Zertifizierungslauf gegen die installierte Copilot CLI über echtes ACP und echte MCP-Protokollaufrufe. Diese Begründung ersetzt keine UI-Abdeckung, sondern folgt der Scope-Definition des Projektplans.

## Akzeptanzszenarien

| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
|---|----------|----------|------------------|----------|-------------------|----------|
| 1 | Happy-Path-Zertifizierung | `dotnet test`-OsInterface-Zertifizierungstest | Copilot 1.0.125 installiert und angemeldet; keine kontrollierten Sessiondateien vorhanden | Layout erzeugen → native Session starten → initialize/session/new → echten MCP-Toolturn ausführen → Prozess neu starten → session/load → beenden | Zertifizierungsreport `Succeeded=true` mit jedem Einzelnachweis; Plugin registry-fähig | `Certify_RealCopilotCli_ProvesIsolationAndSessionLoad` + `test-results.md` |
| 2 | Fehlende/unsichere Voraussetzung | Zertifizierung ohne native CLI, mit falscher Version oder erzwungener MCP-Abweichung | Objekte werden normal erzeugt, aber ein Prüfpunkt ist manipuliert/abweichend | Start/Selbstprüfung → Bewertung | Report `Succeeded=false`; Registry lässt Plugin nicht als orchestrierungsfähig zu | Unit-/Integrationstests fail-closed; ggf. dokumentierter Lauf |
| 3 | Wiederaufnahme nach Warte-/Prozessende | kontrolliertes Beenden nach erstem Toolturn | persistierte Copilot-Session im kontrollierten `COPILOT_HOME`; neuer Prozess | `session/load` mit bekannter SessionId → Replay verarbeiten | historische Updates werden erkannt und nicht erneut gewirkt; keine Duplikate | realer Zertifizierungslauf + Idempotenztest |

## Offene Punkte

Keine.
