# Plan-Review — Schritt 1: Copilot-ACP-Orchestrierungsfundament

## Prüfung des Plans gegen requirement.md

| Anforderung | Planabdeckung | Umsetzung / Nachweis |
|---|---|---|
| Pluginneutrale produktiv nutzbare Orchestrierungsinfrastruktur ohne fachliche Aktivierung | Abstraktion `IOrchestrationAcpPlugin`, Launch-Request/Spec, isolierte Prozessfabrik, generische ACP-Sessionhülle und fail-closed Registry | Erfüllt — neue Infrastruktur liegt unter `src/Softwareschmiede/Infrastructure/Orchestration`; keine Verdrahtung in klassische Aufgaben-/Plugin-Auswahl. |
| Copilot CLI 1.0.125 als erster zertifizierter Referenz-Agent | Copilot-spezifische Launch-Strategie mit versionsfester Zertifizierung | Erfüllt — realer Report `copilot-orchestration-certification.json` meldet `agentVersion` 1.0.125 und 31 bestandene Prüfpunkte. |
| Nur natives Binary, keine npm-/cmd-Shims | Resolver mit explizitem fail-closed Verhalten | Erfüllt — Shim-Pfade werden verworfen; eine nur dem Namen nach vorhandene Nicht-PE-`copilot.exe` wird nach Review-Härtung ebenfalls verworfen; explizite Pfade sind exklusiv. |
| Minimales kontrolliertes `COPILOT_HOME` | Layout-Factory kopiert nur Login-Metadaten und erzeugt Agent-Profil/Arbeits-/Cacheverzeichnisse | Erfüllt — reale Zertifizierung prüft exakt `lastLoggedInUser`/`loggedInUsers`; keine Benutzer-Agenten, MCPs, Instruktionen, `trustedFolders` oder Caches. |
| Repo-fernes leeres Arbeitsverzeichnis | Sessionlayout außerhalb von Git; Zertifizierungsprüfpunkt | Erfüllt — Layout-Erzeugung bricht innerhalb eines Git-Repositories ab; Report enthält `empty-working-directory` und `workspace-outside-git`. |
| Vertrauliche lokale Sessiondaten | Private Verzeichnisse, keine Token-/Sessiondaten in Anwendungsprotokollen | Erfüllt — ACL-/Unix-Modus-Härtung; Report enthält `session-directory-acl` und `token-not-in-session-files`. Die Orchestrierungsinfrastruktur schreibt keine tokenhaltigen Anwendungsprotokolle. |
| Token nur als `${VAR}`-Referenz in MCP-Datei und real nur im Kindprozess | MCP-Konfiguration mit Environment-Referenz; reales Token nur in `ProcessStartInfo.Environment` | Erfüllt — `mcp-token-reference` und alle MCP-Authorization-Prüfpunkte sind grün; der Testserver empfängt den expandierten Bearer-Wert. |
| Umgebungs-Whitelist | `IsolatedAcpProcessFactory` leert die vorbefüllte Umgebung und fügt nur System-/deklarierte Schlüssel ein | Erfüllt — Unit-Test und realer `environment-whitelist`-Prüfpunkt; das Leckprobe-Geheimnis der Elternumgebung fehlt. |
| Harte Werkzeug-Allowlist und Blockierung nicht erlaubter Versuche | `--available-tools`, exakte `--allow-tool`-Regeln und restriktives Agent-Frontmatter | Erfüllt — reale Zertifizierung: ausschließlich `probe_tool` erreichte den Server, `forbidden_tool` nicht, null Berechtigungseskalationen. |
| Anwendungsverwaltetes Agent-Profil und `configOptions`-Nachweis | Profil im privaten `COPILOT_HOME`, Start mit `--agent`, Auswertung von `configOptions` | Erfüllt — `agent-config-option` und `agent-config-option-after-load` sind grün; Profilmarker steuert die Abschlussantwort. |
| Moderner und Legacy-MCP-Handshake | Kontrollierter Loopback-Testserver mit `server/discover` und `initialize` | Erfüllt — positive Selbstprüfung und reale Copilot-Nutzung; negativer Test bricht bei ungeeigneter Discover-Version vor jedem realen Start fail-closed ab. |
| ACP `initialize`/`session/new`/`session/load` | Generische Orchestrierungshülle mit Capability- und Ergebnisprüfung | Erfüllt — reale Zertifizierung belegt Handshake, neue Session, Prozessneustart und akzeptiertes `session/load`. |
| Replay-Idempotenz | Semantische Fingerabdrücke für Tool-/Nachrichten-Updates | Erfüllt — Unit-Test und realer `replay-idempotency`-Prüfpunkt; historische Tool-Updates lösen keine erneute Wirkung aus. |
| Vollständiges Prozessende ohne Verwaiste, ohne Fremdprozesse | Prozessbaumaufzeichnung, `Kill(entireProcessTree: true)` und Nachprüfung | Erfüllt — beide Prozessbaum-Prüfpunkte sind grün; die Nachprüfung enumeriert nach Review-Härtung zusätzlich den Baum erneut statt nur den früheren Snapshot. |
| Fail-closed bei Versions-/Verhaltensabweichung | Report erfolgreich nur bei allen Checks; Registry verlangt exakte Plugin-ID und Version | Erfüllt — negative Discover-Verhaltensprüfung und Registry-Tests für falsche Version/fehlgeschlagenen Report. |
| Klassischer Verarbeitungsweg und bestehende ACP-/CLI-Funktionen unverändert | Keine Änderung an bestehenden Produktpfaden; Regression über stabile Lane | Erfüllt — die Änderung besteht aus neuem Infrastructure-Namespace, Tests und Dokumentation; keine bestehenden Produktionsdateien wurden verändert. |

## Abweichungen und präzisierende Implementierungsentscheidungen

- Die Copilot-CLI-Dokumentation unterscheidet Sichtbarkeit (`--available-tools`) und Berechtigung (`--allow-tool`). Die anfänglich geplante pauschale Tool-Regel wurde während der realen Zertifizierung auf die tatsächlich wirksame exakte MCP-Syntax `<server>(<tool>)` präzisiert. Dadurch ist die Blockade strenger nachweisbar: Es gab im Zertifizierungsturn null eingehende Berechtigungsanfragen.
- Die Zertifizierung verlangt nicht exakt einen `tools/call`, sondern mindestens einen und ausschließlich autorisierte Aufrufe des erlaubten Werkzeugs. Das ist keine Aufweichung der Sicherheitsinvariante: Die fachliche Anforderung betrifft erlaubte Ausführung und Blockade verbotener Werkzeuge, nicht eine künstliche Aufrufzahl; Mehrfachaufrufe desselben erlaubten Werkzeugs sind zulässig.
- Replay-Fingerabdrücke sind semantisch statt roher JSON-Bytes, weil Copilot bei Replay transportbedingt unterschiedliche Feldanordnungen/Details liefern kann. Dadurch bleibt die Wirkung idempotent auch bei strukturell gleichen, aber serialisierungsabweichenden historischen Updates.
- Die Executable-Prüfung wurde im Review um einen PE-Magic-Check (`MZ`) unter Windows gehärtet, damit eine beliebige Textdatei namens `copilot.exe` nicht als natives Binary gilt.
- Die Prozessbaum-Nachprüfung wurde im Review von einem reinen Vorher-Snapshot auf eine erneute Baumaufzählung nach dem Beenden erweitert, damit auch sehr spät erzeugte Kindprozesse erfasst werden.
- Im Review wurden zusätzliche fail-closed Schutzgrenzen präzisiert, ohne den fachlichen Scope zu erweitern: Loopback-Zwang für die tokenführende MCP-URL, exakte statt pauschaler MCP-Tool-Aktivierung, `host`/`login`-Whitelist in den Login-Metadaten, Ablehnung belegter Sessionroots, keine Überschreibung von System-/Copilot-Umgebungsschlüsseln und keine leere Werkzeug-Allowlist. Diese Punkte verstärken nur die bereits geforderte Isolation und Tokenvertraulichkeit.

## Bewertung

Der Plan ist vollständig umgesetzt. Es gibt keine offene Planlücke. Die reale Zertifizierung und die fail-closed Negativnachweise belegen die sicherheitsrelevanten Akzeptanzpunkte einzeln; klassische Verarbeitungswege bleiben unverändert.
