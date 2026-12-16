# Devin-ACP-Recherche — gesicherte Fakten und Unsicherheiten

Recherchezeitpunkt: 2026-12-16, lokale Installation `devin 3000.17.20` (`devin.exe` unter `%LOCALAPPDATA%\devin\cli\bin\devin.exe`, gefunden über PATH). Quellen: lokale CLI-Hilfe (`devin --help`, `devin acp --help`, `devin auth --help`), `devin auth status`, eine direkte stdio-Laufzeitprobe gegen `devin acp --process-model in-process` sowie die repointerne Dokumentation `docs/help/plugins/devin-plugin/technisch.md`.

## Gesicherte Fakten

### CLI-Oberfläche (lokal verifiziert)

- `devin acp` startet einen ACP-Server über stdio. Optionen laut `devin acp --help`:
  - `--agent-type` (Werte `summarizer`, `review`, `codemap`, `lister`; ohne Angabe Default-Agent)
  - `--model` (auch über Env `DEVIN_MODEL` lesbar)
  - `--refusal-fallback` (auch über Env `DEVIN_REFUSAL_FALLBACK`, kommagetrennt)
  - `--cloud` — Relay in die Devin Cloud (WebSocket-Proxy); laut Anforderung ausdrücklich nicht zulässig
  - `--process-model` — `daemon` (Hintergrund-Daemon, von `devin`-Kommandos geteilt, wird bei Bedarf gestartet) oder `in-process` (innerhalb des Kommandos, kein Daemon)
- **Der `acp`-Unterbefehl hat keine `--config`-Option.** `--config <PATH>` existiert nur am Hauptkommando (`devin --help`). Ob `--config` beim Aufruf `devin --config x acp` (Position vor dem Unterbefehl) akzeptiert wird und wirkt, ist nicht verifiziert.
- Es gibt **keine** dokumentierte MCP-Konfigurationsoption am `acp`-Unterbefehl (kein `--additional-mcp-config`-Äquivalent wie bei Copilot).
- Authentifizierung: `devin auth login|logout|status`; `devin auth status` meldet „Logged in (via Devin)" mit Credentials-Datei `%APPDATA%\devin\credentials.toml` und API-Server `https://server.codeium.com`. Das normale `DevinPlugin` setzt bewusst keine Tokens/ApiKeys — die CLI liest ihre eigene Anmeldung.
- `--permission-mode` am Hauptkommando kennt `normal`, `accept-edits`, `smart`, `dangerous`, `autonomous`; im ACP-Modus bildet das bestehende Plugin ihn protokollseitig über `session/set_mode` ab (`dangerous`/`yolo` → `bypass`), weil `devin acp` das Startflag nicht kennt (clap-Parsefehler, Exit 2 — im Plugin-Code dokumentiert).

### Laufzeitprobe `devin acp --process-model in-process` (2026-12-16, NDJSON/JSON-RPC über stdio)

- Unmittelbar nach Prozessstart — **noch vor jeder Antwort auf `initialize`** — sendet Devin proprietäre Benachrichtigungen `_cognition.ai/mcp/serversChanged` und eine Folge von `_cognition.ai/output`-Meldungen, die den Verbindungsaufbau zu den **benutzerseitig konfigurierten MCP-Servern** dokumentieren (beobachtet: `stitch` über `stitch.googleapis.com` inkl. OAuth-Token-Suche, `google-vision-recipe` als stdio-Server, `finance` über einen privaten Host). Beleg: Die Devin-ACP-Seite lädt und verbindet die **globale Benutzer-MCP-Konfiguration eigenständig**, ohne dass der Client etwas dazu beiträgt — eine unbeaufsichtigte Isolation erfordert zwingend eine Kontrolle dieser Konfiguration (Home-/XDG-Steuerung oder vergleichbar).
- Die `initialize`-Antwort blieb in der Probe **45–60 s aus** (keine Antwort eingetroffen, nur die o. g. Benachrichtigungen). Das kann daran liegen, dass der Agent die MCP-Verbindungsaufbauten abwartet, oder an einem weiteren unbekannten Blocker. **Unsicherheit — keine gesicherte Aussage zum Handshake-Verhalten.**
- stderr zeigt strukturiertes chisel-Logging und eine Logdatei unter `%APPDATA%\devin\cli\logs\devin_<datum>_<pid>.log`; die CLI initialisiert sich ansonsten normal („CLI init complete; dispatching command").

### Bestehende Repo-Erkenntnisse zum Devin-ACP-Pfad (normaler Aufgabenpfad)

- `DevinPlugin.GetAcpSessionSpecAsync` startet `devin acp` im Aufgabenverzeichnis mit strict-whitelistet gefilterten Startparametern; `RequestedSessionModeId` für Berechtigungsmodi; `session/load`-Fortsetzung über Capability im normalen Pfad (`AcpSessionService`).
- `ScmCliAccessEvaluator` (Zeilen 63–69) belegt, dass die Devin CLI Konfiguration aus `~/.devin/config.json`, einem XDG-Pfad **und projektlokal `<cwd>/.devin/config.json`** liest — ein möglicher Isolations-/Injektionshebel für die Orchestrierung (Arbeitsverzeichnis liegt in der Orchestrierung ohnehin in kontrolliertem, repo-fernem Root).
- Die Anforderung nennt frühere Befunde, dass Devin ACP `authenticate` mit `meta.api_key` benötigen und `session/new`-`mcpServers` ignorieren kann. Im Repo existiert dazu **kein** Beleg in Code oder Doku; der aktuelle `AcpAuthenticateRequest` (`AcpProtocolDtos.cs:43`) hat kein `_meta`-Feld. Die Beobachtung der Probe (globale MCP-Server werden verbunden, ohne dass `session/new` je erreicht wurde) ist *konsistent* mit der Vermutung, dass `session/new`-`mcpServers` nicht der wirksame Injektionsweg ist, beweist aber nichts darüber, ob der Agent übergebene mcpServers zusätzlich annehmen würde.

## Unsicherheiten / nicht verifiziert

1. **initialize-Handshake**: Antwortverhalten, `protocolVersion`, `agentCapabilities.loadSession`, `authMethods` und Agent-Info von `devin acp` konnten nicht bestimmt werden (Timeout der Probe). Die normale Aufgabenpfad-Nutzung in Produktion belegt indirekt, dass der Handshake grundsätzlich funktioniert (E2E-/Produktivnutzung), allerdings im dortigen Prozessmodell (Daemon-Default) und interaktivem Kontext.
2. **`authenticate` mit `meta.api_key`**: kein Repo-Beleg, keine verifizierte CLI-Dokumentation lokal gefunden; ob und welche Auth-Methode Devin deklariert und ob ein API-Key nicht-interaktiv übergebbar ist, ist offen. `devin auth` hat keine dokumentierte nicht-interaktive Tokenübergabe in der lokalen Hilfe.
3. **Session-Persistenz/`session/load`**: Ablageort und Format der Devin-Sessiondaten (u. a. ob sie an Home-Verzeichnis/XDG gebunden sind und mit `--process-model in-process` funktionieren) ist nicht verifiziert. Hinweis aus der CLI-Hilfe: Der `summarizer`-Agent persistiert unter `$XDG_DATA_HOME/devin/summaries/` — indirekter Beleg, dass Devin XDG-Konventionen nutzt.
4. **`--process-model in-process`**: von der Anforderung als bevorzugte Betriebsform genannt; ob Session-Isolation, Umgebungssteuerung und kontrolliertes Beenden damit erreicht werden, ist ungeprüft. Die Probe zeigt, dass der Start grundsätzlich erfolgt.
5. **Systemprompt-/Steuerungsmechanismus**: Devin hat `rules`-, `skills`- und `plugins`-Unterbefehle sowie agent rules; ob ein Copilot-ähnlicher Agent-Profil-Mechanismus (tools-Allowlist mit Frontmatter) existiert, ist nicht verifiziert.
6. **Versionsverhalten**: Die installierte Version `3000.17.20` weicht von den im Plugin-Code genannten Vermessungsständen (`v3000.11.x`, `v3000.16`) ab — die dort dokumentierten Optionsmengen können sich verschieben; die lokale Hilfe ist der jeweils aktuelle Stand.
7. **Online-Dokumentation**: https://docs.devin.ai/cli/reference/commands wird in der Repo-Doku referenziert, wurde für diese Bestandsaufnahme aber nicht ausgewertet (lokale Verifikation bevorzugt).
