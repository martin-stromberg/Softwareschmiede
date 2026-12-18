# Übersetzte Anforderung: Copilot-ACP-Orchestrierungsfundament

## Fachliche Zusammenfassung

Die Anwendung erhält eine produktiv nutzbare, pluginneutral gelegte Orchestrierungsinfrastruktur für ACP-basierte KI-CLIs. Erster zertifizierter Referenz-Agent ist die real installierte GitHub Copilot CLI im ACP-Modus. Der Start ist strikt isoliert (natives Binary, minimales `COPILOT_HOME`, leeres Repo-fernes Arbeitsverzeichnis, Environment-Whitelist, harte Werkzeug-Allowlist und anwendungsverwaltetes Agent-Profil) und wird durch eine automatisierte fail-closed Zertifizierung gegen die reale CLI freigegeben.

## Fachlicher Scope

- **Verarbeitungseinheit:** Eine technische Orchestrierungs-Zertifizierungssession bzw. spätere Orchestrierungssession eines zertifizierten ACP-Plugins. In diesem Schritt wird keine fachliche Projekt-Orchestrierung produktiv aktiviert.
- **Auslösende Ereignisse:** Automatisierter Zertifizierungslauf bzw. späterer expliziter Start einer Orchestrierungssession durch die Anwendung.
- **Erwartete Wirkung:** Copilot wird nachweislich nur mit dem internen bzw. kontrollierten Test-MCP-Server als Werkzeugquelle betrieben; jeder Zertifizierungsprüfpunkt ist protokolliert. Bei Abweichung ist das Plugin nicht orchestrierungsfähig.
- **Umgang mit fehlenden Objekten:** kontrolliertes `COPILOT_HOME`, minimale `config.json`, Agent-Profil, leeres Arbeitsverzeichnis und sitzungsspezifische MCP-Konfiguration werden erzeugt; ein natives Copilot-Binary wird gesucht und bei Nichtauffindbarkeit fail-closed verworfen; eine frühere SessionId wird bei Fortsetzung wiederverwendet.
- **Scope-Ausschlüsse:** Devin wird nicht produktiv angebunden (explizit in der Kundenanforderung); es entsteht kein UI-Benutzerfluss und keine produktive Projekt-Orchestrierung (spätere Projektschritte).

## Verbindliche Akzeptanzkriterien

1. Automatisierter Zertifizierungslauf gegen Copilot CLI 1.0.125 ist grün und belegt einzeln: Start/`initialize`, moderne `server/discover`- und Legacy-`initialize`-Handshake-Behandlung, Authorization-Header bei `server/discover`, `tools/list` und `tools/call`, Werkzeug-Allowlist, Blockierung nicht erlaubter Werkzeugversuche, Agent-Profil inkl. `configOptions`-Nachweis und wirksamer Instruktion, `session/load` inkl. Replay-Idempotenz und vollständiges Prozessende ohne Verwaiste.
2. Die MCP-Konfigurationsdatei enthält nur eine `${VARIABLENNAME}`-Referenz; der Testserver empfängt den expandierten Bearer-Wert; das Token steht in keiner Datei.
3. `--agent softwareschmiede-orchestrator` ist in `configOptions` als `agent.currentValue` bestätigt; die Instruktion steuert einen Probe-Prompt nachweislich; Frontmatter-`tools` ist mindestens so restriktiv wie `--available-tools`.
4. `COPILOT_HOME/config.json` ist minimal (`lastLoggedInUser`/`loggedInUsers`); keine Benutzer-Agenten, MCPs, Instruktionen, trustedFolders oder Caches werden übernommen.
5. Nach Prozessneustart und `session/load` werden Replay-Updates idempotent verarbeitet (keine doppelten Verlaufs-/Audit-Einträge, keine erneuten Wirkungen).
6. Die Session sieht nur Testserver-Werkzeuge; eingebaute MCPs, Benutzerinstruktionen und Benutzer-Agenten sind nicht wirksam.
7. Die Kindprozessumgebung enthält nur deklarierte Whitelist-Schlüssel; ein nicht deklariertes App-Umgebungsgeheimnis fehlt.
8. Nach kontrolliertem Beenden existiert weder der native `copilot.exe` noch ein Shim-/Kindprozess; fremde Prozesse werden nicht beendet.
9. Versions-/Verhaltensabweichungen führen fail-closed zu nicht bestandener Zertifizierung und nicht orchestrierungsfähigem Plugin.
10. `COPILOT_HOME`-Sessiondaten werden als vertrauliche lokale Daten behandelt (geschütztes Verzeichnis, keine Token-/Sessiondaten in Anwendungsprotokollen).
11. Klassischer Verarbeitungsweg und bestehende ACP-/CLI-Funktionen bleiben unverändert und grün.

## Betroffene Klassen und Komponenten

- Neu: Orchestrierungs-Plugin-Abstraktion, Copilot-Launch-Strategie, Environment-Whitelist-Prozessstart, Test-/Zertifizierungsharness, Test-MCP-Server, Replay-idempotenter ACP-Update-Verarbeiter, Prozessbaum-/Native-Executable-Verwaltung.
- Erweitert: `AcpSessionSpec` bzw. Prozessstart nur um opt-in Whitelist-Verhalten (Standard unverändert), ACP-DTOs zur Auswertung von `configOptions`.
- Tests in `src/Softwareschmiede.Tests` und ggf. Integrationstests; keine EF-Migration, keine UI-Komponenten.

## Implementierungsansatz

Die Infrastruktur wird im Hauptprojekt unter `Infrastructure/Orchestration` angelegt. Der klassische Pluginpfad bleibt unverändert; Copilot erhält keine produktive automatische Auswahl. Zertifizierung ist ein expliziter technischer Prüflauf mit kontrolliertem Loopback-Test-MCP-Server. Neue Plugin-Implementierungen müssen dieselbe Zertifizierung bestehen.

## Konfiguration

Keine produktive Benutzerkonfiguration in diesem Schritt. Der Pfad zur Copilot CLI kann technisch auflösbar sein; Zertifizierung ist versionsfest (`1.0.125`) und fail-closed.

## Offene Fragen

Keine.
