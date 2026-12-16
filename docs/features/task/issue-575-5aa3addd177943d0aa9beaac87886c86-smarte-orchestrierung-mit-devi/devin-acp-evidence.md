# Devin-ACP-Evidenzbefund

Erzeugt: 2026-12-16 18:51:49 +01:00 durch `DevinAcpEvidenceProbeTests` (`SWS_RUN_DEVIN_ACP_EVIDENCE=1`).
Lokale Devin-Version laut initialize-AgentInfo: `3000.17.20`. Secretwerte wurden nicht in diesen Bericht übernommen.

| Prüfung | Ergebnis | Redigierter Befund |
|---------|----------|--------------------|
| `credential-schema` | bestanden/nachgewiesen | Ein eindeutiger nichtleerer TOML-Schlüssel 'windsurf_api_key' ist vorhanden; der Wert wurde nicht geloggt. |
| `initialize-auth` | bestanden/nachgewiesen | initialize antwortet; 'devin-browser' ist advertised; authenticate mit _meta.api_key wird nicht-interaktiv akzeptiert; session/new liefert eine SessionId. |
| `windows-config-isolation` | nicht nachgewiesen/fail-closed | kontrollierter Server erreicht=True; Foreign-Canary kontaktiert=False; unerwartete MCP-Kanäle=finance; globale Regel-/Skill-Ladungen=13. |
| `mcp-config-file-injection` | bestanden/nachgewiesen | Die kontrollierte %APPDATA%\devin\mcp_config.json wird vor bzw. während des Sessionsetups wirksam; der Probe-Server wird protokollbasiert kontaktiert. |
| `session-new-mcp-injection` | bestanden/nachgewiesen | session/new mit mcpServers wurde protokollseitig abgelehnt: code=-32602, message=Invalid params (Messwert; verbindlich bevorzugt bleibt nur ein nachgewiesener Kanal.) |
| `authorization-env-expansion` | bestanden/nachgewiesen | exakter Bearer aus Umgebung empfangen=True; unexpandierter Platzhalter empfangen=False. |
| `visible-mcp-tools-protocol` | nicht nachgewiesen/fail-closed | Ohne freien Modellprompt ruft Devin den kontrollierten MCP-Server nur per Discover/Handshake auf; ein unterstützter protokollbasierter Kanal zur Ermittlung der session-sichtbaren Gesamtwerkzeugmenge wurde nicht beobachtet. |
| `modes-and-set-mode` | nicht nachgewiesen/fail-closed | availableModes=accept-edits,smart,ask,plan,bypass; initialMode=accept-edits; normalAdvertised=False; set_mode(normal) technisch akzeptiert=True; wirksamer Modus nach session/load=accept-edits. |
| `least-privilege-permissions` | nicht nachgewiesen/fail-closed | Nicht ausgeführt: Die unbeaufsichtigten Pflichtvoraussetzungen sind bereits fail-closed widerlegt; ein modellverbrauchender Berechtigungstest ist für den gesperrten Pfad nicht sinnvoll. |
| `systemprompt-agents-md` | nicht nachgewiesen/fail-closed | Nicht ausgeführt: Die unbeaufsichtigten Pflichtvoraussetzungen sind bereits fail-closed widerlegt; ein modellverbrauchender Profilmarker-Test ist für den gesperrten Pfad nicht sinnvoll. |
| `process-model-lifecycle` | bestanden/nachgewiesen | stdin-Schließen beendet den in-process Hauptprozess innerhalb von 10 s; kein dauerhafter Hauptprozess bleibt bestehen. |
| `session-load-restart` | nicht nachgewiesen/fail-closed | session/load nach Prozessneustart wurde abgelehnt: code=-32016, message=Session not found |
| `session-load-invalid` | bestanden/nachgewiesen | Eine nicht existierende SessionId erzeugt einen eindeutigen JSON-RPC-Fehler statt stiller Fortsetzung. |
| `shutdown-cleanliness` | bestanden/nachgewiesen | konkrete Secretwerte im Probe-Root gefunden=nein; Probe-Root löschbar=ja. |

## Verbindliche Auswertung

- Auth-Methode: `devin-browser` mit `_meta.api_key` wurde nicht-interaktiv akzeptiert.
- MCP-Injektionsmodus: `ConfigFile` wurde als wirksam beobachtet.
- Tokenübergabe: Expansion von `${SWS_ORCHESTRATION_MCP_TOKEN}` wurde am Probe-Server exakt nachgewiesen.
- Konfigurationsisolation: **nicht nachgewiesen — fail-closed.**
- Sessionmodus `normal`: **nicht nachgewiesen bzw. nachweislich nicht wirksam — fail-closed.**
- Protokollnachweis sichtbarer MCP-Werkzeuge ohne freien Modellprompt: **nicht nachgewiesen — fail-closed.**

**Gesamtbefund:** Devin ACP ist auf dieser Installation für die geplante smarte Orchestrierung nach dem verbindlichen Plan nicht zertifizierbar. Mindestens eine sicherheitskritische Pflichtannahme ist widerlegt oder unbewiesen. Produktivcode darf diese Mechanismen nicht auf Annahmen implementieren; der Devin-Pfad bleibt fail-closed gesperrt bzw. die Umsetzung stoppt an dieser Stelle.
