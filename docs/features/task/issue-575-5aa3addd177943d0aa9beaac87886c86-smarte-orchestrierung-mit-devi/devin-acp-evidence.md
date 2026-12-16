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

## Revisionsvermerk (Planrevision nach Issue #575)

Die obigen Rohmesswerte bleiben unverändert gültig und werden nicht verwässert. Die **Bewertung** von vier Zeilen ist durch die verbindlichen Nutzerpräzisierungen in Issue #575 und die darauf aufbauende Planrevision (`plan.md`, `requirement.md`) jedoch ersetzt:

- `windows-config-isolation`: Die Beobachtung `unerwartete MCP-Kanäle=finance` und `globale Regel-/Skill-Ladungen=13` ist **kein fail-closed Befund mehr**. Benutzerbezogene Skills/Regeln/MCP-Server sind kein Ablehnungsgrund; sie werden inventarisiert/berichtet. Fail-closed bleiben nur: internes Bearer-Token in einem fremden Kanal oder Namenskollision mit dem internen Server/`mcp__softwareschmiede__*`-Präfixen. Die revidierte Zeile heißt `windows-config-coexistence`.
- `visible-mcp-tools-protocol`: Der Befund „kein protokollbasierter Kanal ohne Modellprompt" ist als **Tatsachenfeststellung** weiterhin zutreffend und im Plan erklärt (kein freier ACP-RPC für die modell-sichtbare Gesamtwerkzeugmenge; ein MCP-Server sieht nur seine eigene Verbindung). Die daraus abgeleitete fail-closed Konsequenz entfällt; zulässiger Evidenzkanal ist jetzt ein kleiner, kontrollierter Modellprompt bzw. ein beobachteter Toolaufruf.
- `modes-and-set-mode`: Der Befund `normalAdvertised=False` ist Tatsache; der Modus `normal` ist nicht mehr gefordert. Zielmodus ist jetzt `smart` (advertised), zulässig nur bei nachgewiesener nicht-interaktiver Nutzbarkeit der internen MCP-Werkzeuge ohne blockierende Permission Requests — das ist durch die erweiterte Probe `smart-mode-noninteractive-tools` noch zu belegen.
- `session-load-restart`: Der Befund `Session not found` (`-32016`) nach Prozessneustart ist Tatsache und bedeutet, dass `session/load` auf dieser Installation über Prozessneustarts nicht funktioniert. Er ist **kein Zertifizierungshindernis** mehr: Der kontrollierte Neuaufbau ist der verbindliche Recovery-Pfad; `session/load` bleibt optionale Optimierung.

Die nicht ausgeführten modellverbrauchenden Zeilen (`least-privilege-permissions`, `systemprompt-agents-md`) sind in der erweiterten Evidenzprobe (Tasks 3b/3c der revidierten `plan-tasks.md`) nachzuholen. Der positive Restbefund (Auth, `ConfigFile`-Injektion, Token-Expansion, Prozesslebenszyklus, `session-load-invalid`, Shutdown-Sauberkeit) bleibt verbindlich.
