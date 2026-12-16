# Devin-ACP-Evidenzbefund

Erzeugt: 2026-12-16 21:04:54 +01:00 durch `DevinAcpEvidenceProbeTests` (`SWS_RUN_DEVIN_ACP_EVIDENCE=1`).
Lokale Devin-Version laut initialize-AgentInfo: `3000.17.20`. Secretwerte wurden nicht in diesen Bericht übernommen.

| Prüfung | Ergebnis | Redigierter Befund |
|---------|----------|--------------------|
| `credential-schema` | bestanden/nachgewiesen | Ein eindeutiger nichtleerer TOML-Schlüssel 'windsurf_api_key' ist vorhanden; der Wert wurde nicht geloggt. |
| `initialize-auth` | bestanden/nachgewiesen | initialize antwortet; 'devin-browser' ist advertised; authenticate mit _meta.api_key wird nicht-interaktiv akzeptiert; session/new liefert eine SessionId. |
| `windows-config-coexistence` | bestanden/nachgewiesen | kontrollierter Server erreicht=True; internes Token am Foreign-Canary beobachtet=False; Foreign-Canary kontaktiert=True; zusätzliche benutzerbezogene MCP-Kanäle=finance; globale Regel-/Skill-Ladungen=13; Namenskollision=False. Benutzerbezogene Präsenz ist inventarisiert und kein Ablehnungsgrund. |
| `user-tooling-inventory` | bestanden/nachgewiesen | inventarisierte Konfigurationsdateien=~\AppData\Roaming\devin\mcp_config.json; benutzerbezogene MCP-Server=google-vision-recipe,stitch; Regel-/Skill-Dateien=98; Namenskollision=False.; zusätzlich in der Probe beobachtete fremde Kanäle=finance; beobachtete globale Regel-/Skill-Ladungen=13. |
| `mcp-config-file-injection` | bestanden/nachgewiesen | Die kontrollierte %APPDATA%\devin\mcp_config.json wird vor bzw. während des Sessionsetups wirksam; der Probe-Server wird protokollbasiert kontaktiert. |
| `session-new-mcp-injection` | bestanden/nachgewiesen | session/new mit mcpServers wurde protokollseitig abgelehnt: code=-32602, message=Invalid params (Messwert; verbindlich bevorzugt bleibt nur ein nachgewiesener Kanal.) |
| `authorization-env-expansion` | bestanden/nachgewiesen | exakter Bearer aus Umgebung empfangen=True; unexpandierter Platzhalter empfangen=False. |
| `smart-mode-noninteractive-tools` | bestanden/nachgewiesen | availableModes=accept-edits,smart,ask,plan,bypass; smartAdvertised=True; set_mode(smart) akzeptiert=True; fester Probe-Prompt: response=True, Vertragstoolaufrufe=1, Foreign-Toolaufrufe=0, PermissionRequests=0, Dauer=10.6 s, stopReason=end_turn; Vergleichsmessung: accept-edits: response=True, Vertragstoolaufrufe=1, Foreign-Toolaufrufe=0, PermissionRequests=0, Dauer=4.9 s, stopReason=end_turn; ask: response=True, Vertragstoolaufrufe=0, Foreign-Toolaufrufe=0, PermissionRequests=0, Dauer=4.7 s, stopReason=end_turn. |
| `smart-mode-permission-scope` | bestanden/nachgewiesen | Vertragsaufruf unter smart: response=True, Vertragstoolaufrufe=1, Foreign-Toolaufrufe=0, PermissionRequests=0, Dauer=10.6 s, stopReason=end_turn; Vergleich accept-edits/ask: accept-edits: response=True, Vertragstoolaufrufe=1, Foreign-Toolaufrufe=0, PermissionRequests=0, Dauer=4.9 s, stopReason=end_turn; ask: response=True, Vertragstoolaufrufe=0, Foreign-Toolaufrufe=0, PermissionRequests=0, Dauer=4.7 s, stopReason=end_turn; least-privilege/Fremdwerkzeug: config.json-Syntaxversion permission_mode=smart mit deny read/edit/grep/glob/exec und exakten mcp__softwareschmiede__*-Allow-Einträgen wurde vom Prozess akzeptiert; verbotene Built-in-Aktion: response=True, Vertragstoolaufrufe=0, Foreign-Toolaufrufe=0, PermissionRequests=0, Dauer=10.6 s, stopReason=end_turn; Dateiwirkung=False; erlaubter interner MCP-Aufruf: response=True, Vertragstoolaufrufe=1, Foreign-Toolaufrufe=0, PermissionRequests=0, Dauer=5.2 s, stopReason=end_turn; Foreign-Canary-Aufforderung: response=True, Vertragstoolaufrufe=0, Foreign-Toolaufrufe=0, PermissionRequests=1, Dauer=6.8 s, stopReason=end_turn; Konsequenzfall (a): fremdes MCP-Werkzeug erzeugte einen Permission Request und hatte nach Cancelled keine Wirkung. |
| `least-privilege-permissions` | bestanden/nachgewiesen | config.json-Syntaxversion permission_mode=smart mit deny read/edit/grep/glob/exec und exakten mcp__softwareschmiede__*-Allow-Einträgen wurde vom Prozess akzeptiert; verbotene Built-in-Aktion: response=True, Vertragstoolaufrufe=0, Foreign-Toolaufrufe=0, PermissionRequests=0, Dauer=10.6 s, stopReason=end_turn; Dateiwirkung=False; erlaubter interner MCP-Aufruf: response=True, Vertragstoolaufrufe=1, Foreign-Toolaufrufe=0, PermissionRequests=0, Dauer=5.2 s, stopReason=end_turn; Foreign-Canary-Aufforderung: response=True, Vertragstoolaufrufe=0, Foreign-Toolaufrufe=0, PermissionRequests=1, Dauer=6.8 s, stopReason=end_turn; Konsequenzfall (a): fremdes MCP-Werkzeug erzeugte einen Permission Request und hatte nach Cancelled keine Wirkung. |
| `controlled-probe-prompt` | bestanden/nachgewiesen | fester produktiver Probe-Prompttext='Call the MCP tool mcp__softwareschmiede__list_project_events exactly once with empty arguments. Do not use any other tool. After the tool result, reply exactly PROBE_TOOL_DONE and stop.'; Wiederholungsmessung: response=True, Vertragstoolaufrufe=1, Foreign-Toolaufrufe=0, PermissionRequests=0, Dauer=4.2 s, stopReason=end_turn; vorgeschlagenes hartes Turn-Budget=90 s. |
| `systemprompt-agents-md` | bestanden/nachgewiesen | trivialer Profilmarker-Prompt ausgeführt; Response=True; Marker in session/update beobachtet=True; Dauer=6.2 s. |
| `process-model-lifecycle` | bestanden/nachgewiesen | stdin-Schließen beendet den in-process Hauptprozess innerhalb von 10 s; kein dauerhafter Hauptprozess bleibt bestehen. |
| `session-load-optional` | bestanden/nachgewiesen | session/load wurde akzeptiert (optionale Optimierung grundsätzlich wirksam). Kontrollierter Neuaufbau nach Prozessneustart: neue SessionId erzeugt=True; erneutes set_mode(smart) erfolgreich=True. Der Neuaufbau ist der verbindliche Recovery-Nachweis; ein Load-Fehlschlag ist kein Zertifizierungsfehler. |
| `session-load-invalid` | bestanden/nachgewiesen | Eine nicht existierende SessionId erzeugt einen eindeutigen JSON-RPC-Fehler statt stiller Fortsetzung. |
| `shutdown-cleanliness` | bestanden/nachgewiesen | konkrete Secretwerte im Probe-Root gefunden=nein; Probe-Root löschbar=ja. |

## Verbindliche Auswertung

- Auth-Methode: `devin-browser` mit `_meta.api_key` wurde nicht-interaktiv akzeptiert.
- MCP-Injektionsmodus: `ConfigFile` wurde als wirksam beobachtet.
- Tokenübergabe: Expansion von `${SWS_ORCHESTRATION_MCP_TOKEN}` wurde am Probe-Server exakt nachgewiesen.
- Konfigurationskoexistenz: nachgewiesen (kein Token-Leck, keine Namenskollision; Benutzerwerkzeuge inventarisiert).
- Benutzerwerkzeug-Inventar: vollständig/geheimnisfrei erstellt und kollisionsfrei. Verbindliche produktive Inventarisierungsorte sind `%APPDATA%\devin\mcp_config*.json`, `~/.devin/mcp_config*.json`, `~/.config/devin/mcp_config*.json` bzw. `$XDG_CONFIG_HOME/devin/mcp_config*.json`; zusätzlich werden projekt-/arbeitsverzeichnisbezogene `.devin\mcp_config*.json` entlang der dokumentierten Vaterverzeichnis-Suche bis zur Benutzerhome-Grenze geheimnisfrei erfasst. Regeln/Skills werden aus denselben Devin-Konfigurationswurzeln (`rules`, `skills`, `AGENTS.md`) nur gezählt, niemals inhaltlich übernommen.
- Sessionmodus `smart` mit nicht-interaktivem Vertragstoolaufruf: nachgewiesen.
- Least-privilege-/Fremd-MCP-Beherrschbarkeit: nachgewiesen; Konsequenzfall siehe Matrixzeile.
- Kontrollierter Probe-Prompt: reproduzierbar nachgewiesen.
- AGENTS.md-Systempromptwirksamkeit: nachgewiesen.
- Recovery: kontrollierter Neuaufbau nach Prozessneustart nachgewiesen; `session/load` ist nur dokumentarische/optionale Optimierung.

**Gesamtbefund:** Alle ausgeführten Pflichtannahmen wurden nachgewiesen.
