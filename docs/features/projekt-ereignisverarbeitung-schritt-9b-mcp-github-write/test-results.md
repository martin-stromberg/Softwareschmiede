# Testergebnisse Schritt 9b

## Ausgeführte Lane (selbst durchgeführt, reproduzierbar)

Befehl (synchron im Vordergrund, kein `--no-build`, voller Build zuvor mit 0 Warnungen/0 Fehlern):

```
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis der finalen Lane am 2026-12-22: **Fehler: 0, erfolgreich: 3927, übersprungen: 3, gesamt: 3930, Dauer: 7 m** — exakte Zähler wie im Konsolenabschluss ausgegeben.

Fokussierte Vorabprüfung derselben Konfiguration: `--filter "FullyQualifiedName~OrchestrationPromptComposerTests|FullyQualifiedName~OrchestrationMcpToolServiceTests|FullyQualifiedName~OrchestrationMcpServerTests"` → 104 erfolgreich, 0 Fehler.

Formatierung: `dotnet format Softwareschmiede.slnx` ausgeführt (fixierend), keine weiteren Diff-Abweichungen danach.

## Befund zum E2E-Test `ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E` (Nutzerentscheidung umgesetzt)

Der Test war in zwei isolierten Einzelläufen sowie in einem früheren, im Hintergrund gestarteten Lane-Lauf mit `session/end`-Timeout rot — **identisch reproduzierbar auch auf dem Basiscommit ohne die 9b-Änderungen** (Nachweis: `git stash` aller Änderungen, isolierter Einzellauf, gleicher Fehler; Arbeitsstand anschließend vollständig per `git stash pop` wiederhergestellt). Forensik am Orchestration-Recording zeigte, dass `session/end` erst beim App-Shutdown geschrieben wurde.

Entscheidende Wendung: In der finalen, sauber im Vordergrund ausgeführten stabilen Lane (oben) ist der Test **grün** — 0 Fehler bei 3930 Tests ohne Ausschluss dieses Tests (er trägt lediglich das Trait `Category=E2E`, das in dieser Lane nicht ausgeschlossen wird). Die früheren Rotläufe geschahen unter den in `CLAUDE.md` beschriebenen Korruptionsbedingungen dieser Sandbox (Hintergrund-Testläufe, deren Build-Sperre vorzeitig freigegeben wird, mit anschließender bin/-Korruption durch den Stop-Hook; die isolierten Einzelläufe überschritten das Vordergrund-Zeitfenster und wurden vom Harness automatisch hintergründet).

**Feststellung:** pre-existing/umgebungsbedingter Befund, **kein Blocker für 9b** (verbindliche Nutzerentscheidung) — zugleich ist der Test im finalen Nachweislauf nachweislich grün.

## Abdeckung der neuen Vertragsfläche

- `OrchestrationMcpToolServiceTests`: Bestätigungs-Zweiphasenfluss für `comment_add`, Nutzlastmanipulation → `CONFIRMATION_INVALID`, Gating (vier Sperren), `reaction_add` ohne Schranke, Ledger-CRUD inklusive Statuszwang und idempotentem Löschen, RawPayload-Filterung (neu und historisch eingebettet).
- `OrchestrationMcpServerTests.ModernDiscoverHandshake_AndToolsList`: exakt 18 Werkzeuge in `tools/list`.
- `OrchestrationPromptComposerTests.SystemPrompt_ShouldExplainSessionDelegation`: Delegations-Vertragsinhalt des Systemprompts.
- `GitHubWebhookEventTransformerTests`: Transport der Kommentar-Inhalts-IDs.

## Reale End-to-End-Abnahme / externe Verifikation

- **Live-Lauf der produktiven Orchestrierung wird nicht manuell angestoßen** (verbindliche Nutzerentscheidung, `requirement.md`): Der authentische Vollautomatik-Nachweis erfolgt erst nach Installation des Fixes mit einem frischen, natürlich eingehenden Issue. Die Wirkung der Schreibwerkzeuge gegen den echten GitHub-Provider ist damit eine **offene externe Verifikation** — sie ist nicht Teil des Abschlusses dieses Schritts, sondern wird beim ersten echten Ereignis nach Installation sichtbar.
- Die MCP-Protokollkette selbst ist durch die echten HTTP-`tools/call`-Protokolltests (`OrchestrationMcpServerTests`) und die Service-Tests mit schreibfähigem Test-Provider abgenommen.

## Sichtprüfung der Abnahme-Screenshots

Nicht anwendbar — keine UI-Änderung (siehe `review-usability.md`); der Schritt erzeugt keine neuen Abnahme-Screenshots.
