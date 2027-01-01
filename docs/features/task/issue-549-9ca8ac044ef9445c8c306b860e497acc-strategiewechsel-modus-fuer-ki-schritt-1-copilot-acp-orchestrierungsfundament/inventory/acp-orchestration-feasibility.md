# ACP-/MCP-Durchführbarkeitsprobe für die Orchestrierung

Stand: 2026-12-12. Diese Notiz ergänzt `inventory.md` und `plan-review.md` um die empirischen Befunde, die nach der ersten Planfassung gegen die realen CLIs erhoben wurden. Sie ist bewusst evidenzorientiert: Aussagen mit „belegt“ wurden lokal gegen den jeweiligen CLI-Prozess beobachtet; Aussagen mit „extern“ stammen aus verlinkten bzw. recherchierten Integrationsberichten und müssen im ersten Implementierungsschritt erneut versioniert verifiziert werden.

## Copilot CLI (`copilot --acp`)

### Belegte Fähigkeiten

- `initialize` liefert `loadSession: true`, `mcpCapabilities: { http: true, sse: true }`, `sessionCapabilities.close/list` sowie Modell-/Modus- und Konfigurationsoptionen. Beobachtet zunächst mit 1.0.83, anschließend mit 1.0.125.
- `session/new` gelingt ohne interaktiven Login, wenn die vorhandene Copilot-Anmeldung verwendbar ist.
- `COPILOT_HOME` verlagert Konfiguration, Session-State und Logs. Ein leeres `COPILOT_HOME` führt zu `Authentication required`; das Kopieren der vorhandenen `config.json` in ein neues `COPILOT_HOME` reichte in der Probe aus, weil das eigentliche Token im System-Credential-Store liegt. Dabei wurden keine Benutzer-Agenten, Benutzer-MCPs oder Benutzer-Instruktionen übernommen.
- Ein leeres Arbeitsverzeichnis außerhalb eines Git-Repositories vermeidet projektbezogene `.github/agents`, `.github/mcp.json`, `.mcp.json` und Repository-Instruktionen strukturell.
- Die dokumentierten Startoptionen sind für die Isolation zentral:
  - `--additional-mcp-config @<datei>` für sitzungsspezifische MCP-Konfiguration,
  - `--disable-builtin-mcps` gegen den eingebauten GitHub-MCP-Server,
  - `--no-custom-instructions` gegen AGENTS-/Instruktionsdateien,
  - `--no-ask-user` gegen interaktive Rückfragen,
  - `--no-remote` und `--no-remote-export` gegen Fernsteuerung/Export,
  - `--available-tools='<server>-<tool>,...'` als harte Modell-sichtbare Werkzeug-Allowlist,
  - `--allow-tool='<server>'` oder `--allow-tool='<server>(<tool>)'` zur automatischen Genehmigung dieser MCP-Aufrufe.
  - `COPILOT_AUTO_UPDATE=false` ist zur Versionsstabilität vorgesehen; `COPILOT_HOME` und `COPILOT_CACHE_HOME` können kontrolliert gesetzt werden.

### Weitere verifizierte Befunde (Copilot CLI 1.0.125)

- **`session/load` ist erfolgreich verifiziert:** Nach Prozessende wurde ein neuer `copilot --acp` mit demselben kontrollierten `COPILOT_HOME` und cwd gestartet; `session/load` mit der früheren SessionId wurde akzeptiert und replayte die vorherige Session inklusive `user_message_chunk`, `tool_call`/`tool_call_update` und `agent_message_chunk`; anschließend kam die `session/load`-Antwort mit `configOptions`. Das belegt die prinzipielle Fortsetzbarkeit, zeigt aber auch: Alte Werkzeugresultate treten beim Laden erneut als Updates auf — der Host muss Replay- und Live-Updates unterscheiden bzw. idempotent verarbeiten.
- **Die minimale `config.json` im kontrollierten `COPILOT_HOME` konnte auf `lastLoggedInUser` und `loggedInUsers` reduziert werden**; `session/new` funktionierte damit weiterhin (das eigentliche Token liegt im System-Credential-Store). `trustedFolders`, Feature-Caches und übrige Benutzerkonfiguration sind nicht erforderlich — die kontrollierte config ist daher minimal zu erzeugen statt als Vollkopie.
- **Anwendungsverwaltetes Custom-Agent-Profil funktioniert im ACP-Modus:** Ein benutzerbezogenes Profil unter `<COPILOT_HOME>/agents/softwareschmiede-orchestrator.agent.md` wurde mit `--agent softwareschmiede-orchestrator` akzeptiert; die `session/new`-Antwort zeigte in `configOptions` `agent.currentValue = softwareschmiede-orchestrator` und nur diesen benutzerdefinierten Agenten neben Default. Agent-Profile sind Markdown mit YAML-Frontmatter (GitHub-Dokumentation): `tools` kann die sichtbaren Werkzeuge des Agenten beschränken, `mcp-servers` agentbezogene MCP-Server konfigurieren, der Markdown-Body ist die Agenten-Instruktion. Damit ist ein anwendungsverwaltetes, geschütztes Agent-Profil ein besserer Systemprompt-/Isolationsmechanismus als ein reiner Initialprompt-Fallback. Die tatsächliche Verbindlichkeit der Instruktionen und die exakten Tool-/MCP-Restriktionen müssen zertifiziert werden; `mcp-servers` im Profil ist allenfalls optional zu prüfen — die belegte `--additional-mcp-config`-Injection bleibt primärer Mechanismus.

### End-to-end-MCP-Probe

Ein lokaler HTTP-Testserver wurde per `--additional-mcp-config` mit folgender Konfiguration eingebunden:

```json
{
  "mcpServers": {
    "probe": {
      "type": "http",
      "url": "http://127.0.0.1:<port>/mcp",
      "headers": { "Authorization": "Bearer probe-secret" },
      "tools": ["*"]
    }
  }
}
```

Die Orchestrierungsprobe startete mit `--available-tools=probe-probe_tool` und `--allow-tool=probe`. Beobachtet wurde:

1. Copilot rief `server/discover` mit `Authorization: Bearer probe-secret` auf.
2. Nach einer modernen Discover-Antwort (`supportedVersions: ["2026-07-28"]`, `resultType: "complete"`) rief Copilot `tools/list` mit demselben Bearer-Header auf.
3. Nach einem kurzen Prompt rief das Modell ausschließlich das sichtbare MCP-Werkzeug auf; der Server erhielt `tools/call` erneut mit demselben Bearer-Header.
4. Die ACP-Updates zeigten `tool_call`/`tool_call_update` mit Titel `probe-probe_tool`; `session/prompt` endete mit `stopReason: "end_turn"`.
5. Die Moderne-Handshake-Folge ist für den internen MCP-Server verbindlich: Copilot erwartet bzw. nutzt `server/discover`; ältere bzw. nicht moderne Antworten können eine Legacy-`initialize`-Fallback-Sequenz auslösen. Der Server sollte beide Pfade kontrolliert behandeln.

Damit ist der entscheidende Machbarkeitskern für Copilot belegt: HTTP-MCP auf Loopback, Authorization-Header, harte Werkzeug-Allowlist und realer Werkzeugaufruf durch das Modell.

Eine ergänzende Probe belegt außerdem die Environment-Expansion in der MCP-Konfiguration: Ein Header-Wert `"Bearer ${VARIABLENNAME}"` wurde von der Copilot CLI mit dem Inhalt der gleichnamigen Prozessumgebungsvariable expandiert und am Testserver als expandierter Bearer-Wert empfangen. Für die Produktivarchitektur folgt daraus: Das sitzungsspezifische MCP-Token muss **nicht** im Klartext in der `--additional-mcp-config`-Datei stehen; die Datei darf eine `${...}`-Referenz enthalten, während das eigentliche Token ausschließlich über die ohnehin benötigte Environment-Whitelist des Session-Prozesses übergeben wird. Das reduziert die Vertraulichkeitsanforderung an die Konfigurationsdatei, ersetzt aber nicht Token-Hash-Ablage, Widerruf und Redaction.

### Nebenbefunde und Risiken

- Vor der eigentlichen Antwort kann Copilot Warnungen als `agent_message_chunk` senden (Beispiel: fehlende Connector-Berechtigung der gespeicherten GitHub-Autorisierung). Die Host-Verarbeitung darf solche Zusatzmeldungen nicht als Protokollfehler behandeln.
- Der `copilot`-Befehl ist auf Windows typischerweise ein npm-/cmd-Shim. In der Probe blieb nach dem Beenden des Shim-Prozesses der eigentliche native `copilot.exe`-Prozess zunächst erhalten. Für Produktion muss entweder die native Executable direkt gestartet oder die Prozessgruppe/Prozessbaum kontrolliert beendet werden. Dies ist eine zwingende Änderung an Prozessmanagement und Gesundheitsprüfung.
- `COPILOT_HOME` enthält nach dem Start `session-store.db`, `session-state/<sessionId>` und Logs. Diese Daten können Prompt- und Werkzeugdetails enthalten und müssen als vertrauliche lokale Session-Daten behandelt, zugriffsgeschützt und retention-bereinigt werden.
- Das Bearer-Token kann bei einer statischen Prozesskonfiguration nicht innerhalb desselben laufenden CLI-Prozesses rotiert werden. Pragmatische Auslegung: Rotation erfolgt bei jedem Session-/Prozessneustart; beim Session-Ende wird das Token sofort widerrufen. Falls die Anforderung zwingend Rotation im laufenden Prozess verlangt, müsste die Session kontrolliert neu gestartet und mit `session/load` fortgesetzt werden.
- Die CLI kann sich versionsbedingt ändern. Die ersten Implementierungsschritte müssen daher Versionsfähigkeiten und das tatsächliche Verhalten automatisiert erproben; bei unbekannten oder abweichenden Versionen gilt fail-closed.

## Devin CLI (`devin acp`)

### Belegte und externe Befunde

- Installierte beobachtete Version: 3000.17.16. `initialize` meldet `loadSession: true` sowie HTTP/SSE-MCP-Fähigkeit, aber keine erkennbare `systemPrompt`-Capability.
- Devin verweigert `session/new` in aktuellen Versionen ohne explizites ACP-`authenticate`. Die Fehlermeldung verlangt `meta.api_key`; lokale CLI-Credentials werden in ACP absichtlich nicht verwendet. Externe Integrationsberichte bestätigen, dass `authenticate` mit `{"methodId":"devin-browser","_meta":{"api_key":"..."}}` erforderlich ist.
- Die vorhandene `AcpSessionService`-Implementierung sendet derzeit nur `methodId` ohne `_meta.api_key`; Devin wäre damit im ACP-Modus nicht produktiv startbar.
- Eine lokale Probe mit dem in `credentials.toml` vorhandenen Schlüssel zeigte im stderr die Meldung „API key provided directly via authenticate meta“, lieferte aber innerhalb der Probe keine abschließende `authenticate`-/`session/new`-Antwort. Die Devin-Authentifizierung ist damit lokal weiterhin nicht erfolgreich verifiziert.
- Externe Integrationen berichten außerdem, dass Devin `session/new`-`mcpServers` ignoriert. Der bekannte Workaround ist ein geschütztes Overlay-Konfigurationsroot mit angepasster `mcp_config.json` und umgeleitetem Konfigurationsbasisverzeichnis. Das ist deutlich komplexer und weniger direkt kontrollierbar als die Copilot-Mechanismen.

### Konsequenz

Devin ist derzeit kein belastbarer erster Orchestrierungs-Agent. Devin-Unterstützung darf erst nach erfolgreichem, versioniertem Spike für Authentifizierung, Prozessmodell, MCP-Injektion, Isolation, Token-Redaction und `session/load` freigeschaltet werden. Die Orchestrierungsarchitektur soll pluginneutral bleiben, der erste verifizierte Referenz-Agent jedoch Copilot CLI sein.

## Architekturfolgerungen für den Projektplan

1. **Copilot-first, capability-basiert.** Der smarte Modus wählt nur Plugins aus, die eine explizite Orchestrierungsfähigkeit deklarieren und deren Isolation automatisiert verifiziert ist. Copilot wird als erster Referenz-Agent implementiert; Devin bleibt optionaler späterer Kandidat.
2. **Plugin-spezifischer Launch statt rein generischem `session/new`-MCP.** Der interne MCP-Server wird beim Copilot über `--additional-mcp-config` injiziert. Das ist zwar CLI-spezifisch, aber empirisch belegt und erlaubt Header. Das pluginneutrale ACP-Protokoll bleibt für Sessionsteuerung zuständig.
3. **Isolation über kontrolliertes `COPILOT_HOME` + leeres cwd + CLI-Allowlist + anwendungsverwaltetes Agent-Profil.** Dies ersetzt den früheren, nicht belastbaren Devin-Ansatz aus projektlokalen Deny-Regeln und Hooks. Hooks können ergänzend genutzt werden, sind aber keine tragende Sicherheitsschicht. Das Agent-Profil (`--agent`, Markdown-Body als Instruktion, `tools`-Beschränkung im Frontmatter) ist der bevorzugte Systemprompt-/Verhaltensanker; die `config.json` im kontrollierten `COPILOT_HOME` wird minimal erzeugt (nur `lastLoggedInUser`/`loggedInUsers`). Der Host muss das `session/load`-Replay-Verhalten idempotent verarbeiten.
4. **Environment-Whitelisting.** `AcpSessionSpec` erlaubt bereits Umgebungsvariablen, der Prozess erbt jedoch standardmäßig die gesamte App-Umgebung. Für Orchestrierung muss der Prozess stattdessen mit einer minimalen Whitelist (`PATH`, System-/Proxy-/Locale-Basics, `COPILOT_HOME`, ggf. Token) gestartet werden.
5. **Direkter Native-Start oder Prozessbaumkontrolle.** Der Windows-Shim darf nicht unkontrolliert zu verwaisten Agentenprozessen führen.
6. **Fail-closed Capability-Probe vor Aktivierung.** Bevor ein Projekt in den smarten Modus darf, muss die Anwendung mit dem ausgewählten Plugin eine kurze technische Selbstprüfung gegen eine kontrollierte Test-MCP-Schnittstelle ausführen können: Start, Auth, Tool-Allowlist, Header, Toolaufruf, Blockierung nicht erlaubter Werkzeuge, sauberes Beenden.
7. **MCP-Server muss moderne und Legacy-Handshakes behandeln.** Mindestens `server/discover`, `tools/list`, `tools/call` sowie kontrollierte Legacy-`initialize`/`notifications/initialized` sind zu implementieren und zu testen.
