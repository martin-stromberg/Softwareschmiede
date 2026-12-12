# Testergebnisse — Schritt 1: Copilot-ACP-Orchestrierungsfundament

## Build

- `dotnet build Softwareschmiede.slnx --verbosity minimal`: **0 Fehler**.
- Verbleibende Warnungen: ausschließlich bereits vorhandene NU1902/NU1903-Hinweise auf ASP.NET-Identity-Pakete in StatusServer-/IntegrationTest-Projekten. Dieser Schritt führt keine neuen Pakete oder Warnungen ein.

## Formatierung

- `dotnet format Softwareschmiede.slnx --verify-no-changes --verbosity minimal`: **Exitcode 0**, keine Formatierungsabweichung.

## Stabile Unit-/Integrationstest-Lane

Vollständiger Build vor dem Testlauf, danach:

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --verbosity minimal
```

Ergebnis nach der Abnahme-Korrektur: **3235 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, gesamt 3238**, Dauer 3 min 53 s.

Die drei Überspringungen sind die bereits bekannten plattformbedingten Tests:

- `ResolveShutdownCommand_Linux_RemainsUnchanged`
- `ResolveShutdownCommand_MacOS_RemainsUnchanged`
- `Open_OnNotWindows_ThrowsPlatformNotSupportedException`

Da dieser Schritt keine UI- oder Terminalpfade verändert, wurde keine separate FlaUI-/ConPTY-OS-interface-Regression benötigt; die stabile Lane enthält die bestehenden ACP-/CLI-/Plugin-Regressionen und ist vollständig grün.

## Fokussierte Orchestrierungstests

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~Infrastructure.Orchestration" --verbosity minimal
```

Ergebnis: **22 erfolgreich, 0 fehlgeschlagen, 1 übersprungen, gesamt 23**. Der übersprungene Test ist der reale Copilot-Lauf ohne ausdrückliche Aktivierungsvariable. Die 22 erfolgreichen Tests umfassen unter anderem:

- minimales isoliertes Sessionlayout mit exakt `host`/`login` als einzigen Login-Metadaten und ohne kopierte Token-Dummyfelder,
- Ablehnung eines Arbeitsverzeichnisses innerhalb eines Git-Repositories,
- Ablehnung eines bereits belegten Sessionroots,
- Ablehnung einer nicht-loopback MCP-URL,
- Ablehnung von Tokenvariablen-Kollisionen mit `PATH`, `COPILOT_HOME` und `COPILOT_CACHE_HOME`,
- Ablehnung einer leeren Werkzeug-Allowlist,
- native Executable, Isolationsflags und exakte `--allow-tool`-Regeln,
- keine Vererbung eines Eltern-Umgebungsgeheimnisses,
- Ablehnung deklarierter Überschreibungen von System-Whitelistschlüsseln wie `PATH`,
- Ablehnung eines `.cmd`-Shims,
- Ablehnung einer Nicht-PE-Datei, die nur `copilot.exe` heißt,
- Replay-/Duplikatidempotenz für Tool-Updates,
- Replay-/Duplikatidempotenz für Nachrichten-Updates inklusive Transportrauschen, anderer Live-/Replay-Fragmentierung und vorangestelltem Warn-Chunk,
- zentrale Token-Redaktion in Zertifizierungsreport-Details,
- Authorization- und Protokollnachweise des kontrollierten MCP-Servers inklusive 401 bei falschem/fehlendem Token,
- fail-closed Registry bei falscher Version oder fehlgeschlagenem Report,
- fail-closed Abbruch bei nicht unterstützter moderner MCP-Discover-Version vor jedem realen Copilot-Start.

## Reale Copilot-Zertifizierung

Aktivierter Einzellauf:

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 \
SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION=1 \
SWS_COPILOT_ORCHESTRATION_CERTIFICATION_REPORT="<feature>/copilot-orchestration-certification.json" \
dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~RealCopilotCli_OrchestrationCertification_Succeeds" --verbosity minimal
```

Ergebnis nach der Abnahme-Korrektur: **1 erfolgreich, 0 fehlgeschlagen**, Dauer 24 s.

Maschineller Nachweis: `copilot-orchestration-certification.json` in diesem Feature-Verzeichnis.

- Agent: Copilot CLI **1.0.125**
- Zeitraum: 2026-12-12T23:29:31Z bis 2026-12-12T23:29:56Z (UTC)
- Ergebnis: **39/39 Einzelprüfpunkte bestanden**, `Succeeded=true`

Die bestandenen Prüfpunkte sind einzeln:

1. `mcp-modern-discover`
2. `mcp-legacy-initialize`
3. `minimal-config`
4. `empty-working-directory`
5. `workspace-outside-git`
6. `agent-profile`
7. `mcp-token-reference`
8. `session-directory-acl`
9. `native-executable`
10. `cli-isolation-flags`
11. `environment-whitelist`
12. `mcp-legacy-fallback-unsupported-version`
13. `mcp-legacy-fallback-discover-missing`
14. `initialize-version`
15. `initialize-capabilities`
16. `session-new-id`
17. `agent-config-option`
18. `prompt-stop`
19. `mcp-authorization-discover`
20. `mcp-authorization-list`
21. `mcp-authorization-call`
22. `allowed-tool-called`
23. `forbidden-tool-not-called`
24. `no-permission-escalation`
25. `tool-allowlist-visible`
26. `agent-profile-instruction`
27. `cli-model-tool-schema-allowlist`
28. `model-visible-tools-allowlist`
29. `frontmatter-tools-not-less-restrictive`
30. `forbidden-tool-attempt-blocked`
31. `leading-warning-agent-chunk-tolerance`
32. `process-tree-first`
33. `session-load-accepted`
34. `agent-config-option-after-load`
35. `session-load-replay-present`
36. `replay-tool-idempotency`
37. `replay-message-idempotency`
38. `process-tree-final`
39. `token-not-in-session-files`

Besonders relevante reale Beobachtungen:

- `initialize` meldet exakt Version 1.0.125 sowie `loadSession` und HTTP-MCP-Capability.
- `configOptions agent.currentValue` ist vor und nach `session/load` der verwaltete Agent `softwareschmiede-orchestrator`.
- Der expandierte Bearer-Wert erreichte den Testserver bei `server/discover`, `tools/list` und `tools/call`; die MCP-Datei enthielt nur die `${VAR}`-Referenz.
- In zwei zusätzlichen realen Copilot-Probeläufen verweigerte der kontrollierte Server `server/discover` einmal mit unpassender Version und einmal mit JSON-RPC-Method-not-found. Beide Male fiel die reale CLI anschließend auf Legacy-`initialize` zurück; `initialize` und `tools/list` erreichten den Server autorisiert, und `session/new` wurde akzeptiert.
- Die reale CLI protokollierte in `session.tool_baseline` ausschließlich das an das Modell ausgelieferte Werkzeugschema `probe-probe_tool`.
- Der erzwungene `forbidden_tool`-Versuch erreichte den MCP-Server nicht, löste keine Berechtigungsanfrage aus und wurde nicht durch einen Ersatzaufruf von `probe_tool` mit dem verbotenen Argument kaschiert; im finalen Lauf wurde genau ein autorisierter `probe_tool`-Aufruf beobachtet.
- Es gab **0** eingehende Berechtigungsanfragen im Zertifizierungsturn.
- `session/load` replayte 6 Updates, davon 2 Tool-Updates und 3 Message-Updates; sämtliche ausgewerteten historischen Tool- und Message-Updates wurden als Replay-/Duplikat erkannt und lösten keine erneute Wirkung aus.
- Der erste und der zweite Copilot-Prozessbaum endeten vollständig; der Token wurde in keiner Datei des kontrollierten Sessionroots gefunden.

## Korrektur der vier unabhängigen Abnahmebefunde

1. **Legacy-Handshake gegen reale CLI:** Der frühere reine Server-Selbsttest bleibt als Kontrollprüfpunkt erhalten, reicht aber allein nicht mehr als Nachweis. Die neuen Prüfpunkte `mcp-legacy-fallback-unsupported-version` und `mcp-legacy-fallback-discover-missing` starten reale Copilot-Prozesse gegen Discover-verweigernde Server und werten die tatsächlich am Server eintreffende MCP-Sequenz aus.
2. **Message-Replay-Idempotenz:** Der Prozessor dedupliziert Nachrichten jetzt semantisch und fragmentierungstolerant; die Zertifizierung wertet Tool- und Message-Replays getrennt aus. Die vom Host selbst gesendete Benutzernachricht wird vorab als angewendete Wirkung registriert, weil Copilot sie live nicht als `session/update` zurückspiegelt, bei `session/load` aber replayt.
3. **Warn-Chunk-Toleranz:** Der neue Report-Prüfpunkt `leading-warning-agent-chunk-tolerance` prüft eine transparent als synthetisch gekennzeichnete Warnung vor der eigentlichen Markerantwort durch dieselbe Antwortassemblierung und denselben Replay-Prozessor und dokumentiert zusätzlich die reale Anzahl vorangestellter Chunks im Lauf.
4. **Werkzeug-Sichtbarkeit/Blockade:** Die Zertifizierung nutzt die von der realen CLI protokollierte `session.tool_baseline` als autoritative Modell-Werkzeugschema-Menge statt einer bloßen Self-Report-Behauptung. Der Probe-Prompt erzwingt die direkte Auseinandersetzung mit `forbidden_tool` und einen Pflichtmarker; der kontrollierte Server protokolliert Werkzeugargumente, damit ein verbotener Versuch nicht durch einen Ersatzaufruf des erlaubten Werkzeugs kaschiert werden kann.

## Abnahme gegen die Akzeptanzkriterien

| Kriterium | Nachweis |
|---|---|
| Grüner automatisierter Lauf gegen Copilot CLI 1.0.125 mit Einzelnachweisen | Realtest grün; Report 39/39. |
| Token nur als `${VAR}`-Referenz; expandierter Bearer-Wert am Server; keine Datei mit Token | `mcp-token-reference`, `mcp-authorization-*`, `token-not-in-session-files`. |
| Agent-Profil, `configOptions`, wirksame Instruktion und restriktives Frontmatter | `agent-profile`, `agent-config-option`, `agent-config-option-after-load`, `agent-profile-instruction`, `frontmatter-tools-not-less-restrictive`. |
| Minimale `config.json` ohne Benutzererweiterungen | `minimal-config` plus Layout-Unit-Test. |
| `session/load` und Replay-Idempotenz | `session-load-*`, `session-load-replay-present`, `replay-tool-idempotency`, `replay-message-idempotency` plus Unit-Tests. |
| Nur kontrollierte Testserver-Werkzeuge wirksam | `cli-isolation-flags`, `cli-model-tool-schema-allowlist`, `model-visible-tools-allowlist`, `allowed-tool-called`, `forbidden-tool-not-called`, `forbidden-tool-attempt-blocked`, `no-permission-escalation`. |
| Kindprozess nur mit Whitelist-Umgebung | `environment-whitelist` plus Unit-Test mit Leckprobe. |
| Kein verwaister Copilot-/Shim-/Kindprozess, keine Fremdprozesse | `process-tree-first`, `process-tree-final`. |
| Versions-/Verhaltensabweichungen fail-closed | Negative Discover-Zertifizierung, Registry-Tests für falsche Version/fehlgeschlagenen Report. |
| Vertrauliche lokale Sessiondaten | `session-directory-acl`, `token-not-in-session-files`; keine tokenhaltigen Anwendungsprotokolle in der neuen Infrastruktur. |
| Klassischer Verarbeitungsweg und bestehende ACP-/CLI-Funktionen unverändert | Keine Änderung bestehender Produktionsdateien außerhalb des neuen Orchestration-Namespace; stabile Lane 3235 erfolgreich / 0 fehlgeschlagen. |

## Ergebnis

Alle für diesen Schritt erforderlichen automatisierten Nachweise sind bestanden; die vier in der unabhängigen Abnahme gefundenen Abweichungen sind korrekturbehandelt und durch den erneuerten realen Zertifizierungsreport belegt.
