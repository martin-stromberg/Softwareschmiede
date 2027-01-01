# Bestandsaufnahme: Copilot-ACP-Orchestrierungsfundament

Stand: 2026-12-13, Branch `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-1-copilot-acp-orchestrierungsfundament`. Diese Bestandsaufnahme konkretisiert die projektweite Inventur für Schritt 1. Verbindliche Detailquellen:

- [Copilot-/ACP-empirische Befunde](inventory/acp-orchestration-feasibility.md) — übernommen aus der Projektinventur, mit den zentralen empirischen Fakten.
- [ACP-/CLI- und Session-Architektur](inventory/aufgaben-cli.md) — Auszug der für Schritt 1 relevanten Codefakten.
- [Persistenz und Testinfrastruktur](inventory/persistenz-mcp-tests.md) — Testlanes, Paket-/Lizenzlage und vorhandene ACP-Testfähigkeit.

## Ist-Stand im Repository

1. `AcpSessionService` startet ACP-Agenten bereits über stdio/NDJSON, führt `initialize`, optional `authenticate` und `session/new`/`session/load` aus. Standard-Prozessumgebung erbt jedoch die App-Umgebung; ein Environment-Whitelist-Modus fehlt.
2. `AcpSession` verarbeitet `session/update` in einem geordneten Ereignisprotokoll. Es gibt noch keine explizite Replay-/Idempotenzschicht für erneut geladene historische `tool_call`/`tool_call_update`- oder Message-Updates.
3. `AcpProtocol` sendet `session/new`/`session/load` bislang mit leerem `McpServers`-Array. Für Copilot ist das nicht der primäre Injektionsweg; empirisch belegt ist `--additional-mcp-config` als CLI-Flag. `configOptions` wird nicht typisiert ausgewertet.
4. Das produktive `GitHubCopilotPlugin` ist ein reines PTY-Plugin (`TerminalCapabilities` ohne `SupportsAcp`) und bleibt in Schritt 1 unverändert. Dadurch bleibt der klassische Verarbeitungsweg unverändert.
5. Der Windows-`copilot`-Befehl im PATH ist ein npm-cmd-Shim. Das native Binary liegt u. a. unter `%APPDATA%
pm
ode_modules\@github\copilot
ode_modules\@github\copilot-win32-x64\copilot.exe`; der VS-Code-copilot-shim ist ebenfalls ein natives Executable. Für Isolation und Prozessbaumkontrolle ist ein direktes natives Binary erforderlich.
6. Es gibt kein MCP-Server- oder MCP-Client-Paket im Repo. Für Schritt 1 wird kein neues Drittanbieterpaket benötigt: der Zertifizierungs-Testserver kann mit Bordmitteln (`HttpListener`/HTTP-Loopback) die beobachteten MCP-Endpunkte bedienen.
7. Testinfrastruktur: xUnit in `src/Softwareschmiede.Tests`; stabile Lane `--filter "Category!=OsInterface"`; reale externe CLI-/OS-nahe Tests gehören in eine separat markierte Kategorie und müssen in dieser Sandbox mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` laufen (ConPTY ist davon unabhängig, die Variable ist projektweit vorgeschrieben).
8. Lizenzpflege ist manuell in `THIRD_PARTY_LICENSES.md`; keine neue Abhängigkeit geplant.

## Empirische Copilot-Randbedingungen (Projektinventur, Version 1.0.125)

- `initialize` unterstützt ACP v1, `loadSession: true` und HTTP/SSE-MCP.
- Ein kontrolliertes `COPILOT_HOME` benötigt nur minimale `config.json` mit `lastLoggedInUser`/`loggedInUsers`; Tokenmaterial liegt im Windows-Credential-Store.
- `--additional-mcp-config @datei`, `--disable-builtin-mcps`, `--no-custom-instructions`, `--no-ask-user`, `--no-remote`, `--no-remote-export`, `--available-tools` und `--allow-tool` sind die tragenden Isolationsflags.
- MCP-Konfiguration kann Bearer `${VAR}`-Referenzen aus der Prozessumgebung expandieren.
- Ein Agent-Profil `<COPILOT_HOME>/agents/softwareschmiede-orchestrator.agent.md` kann mit `--agent softwareschmiede-orchestrator` aktiviert werden; die `session/new`-Antwort meldet `configOptions` mit `agent.currentValue`.
- `session/load` replayt historische Updates erneut. Der Host muss sie idempotent verarbeiten.
- Vor den eigentlichen Ergebnissen können Warn-`agent_message_chunk`s eintreffen.
- Nach dem Start enthält `COPILOT_HOME` vertrauliche Sessiondaten (`session-store.db`, `session-state`, Logs); sie dürfen nicht in Anwendungsprotokollen landen.

## Lücken für Schritt 1

1. Direkte native Copilot-Auflösung und Ablehnung von cmd/npm-Shims.
2. Kontrollierte Erzeugung von `COPILOT_HOME`, Agent-Profil, leerem Arbeitsverzeichnis und MCP-Konfiguration.
3. Opt-in Environment-Whitelisting beim Prozessstart.
4. Generische Plugin-/Launch-/Zertifizierungsabstraktion.
5. Zertifizierungsharness mit Test-MCP-Server und echten ACP-Aufrufen.
6. Replay-Idempotenz-Verarbeitung.
7. Vollständiger Prozessbaum-Nachweis ohne Beendigung fremder Prozesse.
8. Dokumentierte fail-closed Versions- und Verhaltensprüfung.

## Querschnitt

Keine projektweite Konventionsänderung. Der klassische SCM-/ACP-/CLI-Pfad bleibt bestehen; neue Whitelist- und Orchestrierungsmechanismen sind opt-in und greifen nicht in bestehende Starts ein.
