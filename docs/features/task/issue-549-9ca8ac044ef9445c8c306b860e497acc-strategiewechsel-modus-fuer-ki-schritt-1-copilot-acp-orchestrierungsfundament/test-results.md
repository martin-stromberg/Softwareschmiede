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

Ergebnis: **3231 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, gesamt 3234**, Dauer 3 min 52 s.

Die drei Überspringungen sind die bereits bekannten plattformbedingten Tests:

- `ResolveShutdownCommand_Linux_RemainsUnchanged`
- `ResolveShutdownCommand_MacOS_RemainsUnchanged`
- `Open_OnNotWindows_ThrowsPlatformNotSupportedException`

Da dieser Schritt keine UI- oder Terminalpfade verändert, wurde keine separate FlaUI-/ConPTY-OS-interface-Regression benötigt; die stabile Lane enthält die bestehenden ACP-/CLI-/Plugin-Regressionen und ist vollständig grün.

## Fokussierte Orchestrierungstests

```bash
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~Infrastructure.Orchestration" --verbosity minimal
```

Ergebnis: **18 erfolgreich, 0 fehlgeschlagen, 1 übersprungen**. Der übersprungene Test ist der reale Copilot-Lauf ohne ausdrückliche Aktivierungsvariable. Die 18 erfolgreichen Tests umfassen unter anderem:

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
- Replay-/Duplikatidempotenz,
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

Ergebnis: **1 erfolgreich, 0 fehlgeschlagen**, Dauer 15 s.

Maschineller Nachweis: `copilot-orchestration-certification.json` in diesem Feature-Verzeichnis.

- Agent: Copilot CLI **1.0.125**
- Zeitraum: 2026-12-12T22:26:00Z bis 2026-12-12T22:26:15Z (UTC)
- Ergebnis: **31/31 Einzelprüfpunkte bestanden**, `Succeeded=true`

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
12. `initialize-version`
13. `initialize-capabilities`
14. `session-new-id`
15. `agent-config-option`
16. `prompt-stop`
17. `mcp-authorization-discover`
18. `mcp-authorization-list`
19. `mcp-authorization-call`
20. `allowed-tool-called`
21. `forbidden-tool-not-called`
22. `no-permission-escalation`
23. `tool-allowlist-visible`
24. `agent-profile-instruction`
25. `process-tree-first`
26. `session-load-accepted`
27. `agent-config-option-after-load`
28. `session-load-replay-present`
29. `replay-idempotency`
30. `process-tree-final`
31. `token-not-in-session-files`

Besonders relevante reale Beobachtungen:

- `initialize` meldet exakt Version 1.0.125 sowie `loadSession` und HTTP-MCP-Capability.
- `configOptions agent.currentValue` ist vor und nach `session/load` der verwaltete Agent `softwareschmiede-orchestrator`.
- Der expandierte Bearer-Wert erreichte den Testserver bei `server/discover`, `tools/list` und `tools/call`; die MCP-Datei enthielt nur die `${VAR}`-Referenz.
- Der verbotene Werkzeugversuch erreichte den MCP-Server nicht; alle tatsächlichen Serveraufrufe waren ausschließlich `probe_tool`.
- Es gab **0** eingehende Berechtigungsanfragen im Zertifizierungsturn.
- `session/load` replayte 6 Updates, davon 2 Tool-Updates; erneut eingetroffene historische Tool-Updates wurden als Replay-/Duplikat erkannt und lösten keine erneute Wirkung aus.
- Der erste und der zweite Copilot-Prozessbaum endeten vollständig; der Token wurde in keiner Datei des kontrollierten Sessionroots gefunden.

## Abnahme gegen die Akzeptanzkriterien

| Kriterium | Nachweis |
|---|---|
| Grüner automatisierter Lauf gegen Copilot CLI 1.0.125 mit Einzelnachweisen | Realtest grün; Report 31/31. |
| Token nur als `${VAR}`-Referenz; expandierter Bearer-Wert am Server; keine Datei mit Token | `mcp-token-reference`, `mcp-authorization-*`, `token-not-in-session-files`. |
| Agent-Profil, `configOptions`, wirksame Instruktion und restriktives Frontmatter | `agent-profile`, `agent-config-option`, `agent-config-option-after-load`, `agent-profile-instruction`. |
| Minimale `config.json` ohne Benutzererweiterungen | `minimal-config` plus Layout-Unit-Test. |
| `session/load` und Replay-Idempotenz | `session-load-*`, `session-load-replay-present`, `replay-idempotency` plus Unit-Test. |
| Nur kontrollierte Testserver-Werkzeuge wirksam | `cli-isolation-flags`, `tool-allowlist-visible`, `allowed-tool-called`, `forbidden-tool-not-called`, `no-permission-escalation`. |
| Kindprozess nur mit Whitelist-Umgebung | `environment-whitelist` plus Unit-Test mit Leckprobe. |
| Kein verwaister Copilot-/Shim-/Kindprozess, keine Fremdprozesse | `process-tree-first`, `process-tree-final`. |
| Versions-/Verhaltensabweichungen fail-closed | Negative Discover-Zertifizierung, Registry-Tests für falsche Version/fehlgeschlagenen Report. |
| Vertrauliche lokale Sessiondaten | `session-directory-acl`, `token-not-in-session-files`; keine tokenhaltigen Anwendungsprotokolle in der neuen Infrastruktur. |
| Klassischer Verarbeitungsweg und bestehende ACP-/CLI-Funktionen unverändert | Keine Änderung bestehender Produktionsdateien; stabile Lane 3231 erfolgreich / 0 fehlgeschlagen. |

## Ergebnis

Alle für diesen Schritt erforderlichen automatisierten Nachweise sind bestanden.
