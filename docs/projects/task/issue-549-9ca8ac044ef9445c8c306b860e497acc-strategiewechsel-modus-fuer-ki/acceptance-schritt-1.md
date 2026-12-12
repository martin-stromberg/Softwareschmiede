# Abnahmeprüfung – Entwicklungsschritt 1

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- [ ] Keine verbleibenden Abweichungen gefunden.

## Hinweise

Dies ist **Runde 2** der Abnahme nach der Korrektur der vier Befunde aus Runde 1.
Die ursprüngliche Prüfung ist als `acceptance-schritt-1.1.md` im selben Verzeichnis
archiviert; ihre Feststellungen waren berechtigt und sind durch die nachgezogene
Korrektur vollständig behandelt.

Die Korrektur wurde gegen den aktualisierten Branch-Diff, den erneuerten maschinellen
Zertifizierungsreport `copilot-orchestration-certification.json` im Feature-Verzeichnis
sowie die aktualisierten Testnachweise in `test-results.md` geprüft. Der finale Report
enthält **39 eindeutige Prüfpunkte, 39 bestanden, 0 fehlgeschlagen** und
`Succeeded=true` gegen Copilot CLI **1.0.125** (Zeitraum
2026-12-12T23:29:31Z bis 2026-12-12T23:29:56Z UTC).

## Behebung der Runde-1-Abweichungen

### 1. Realer Legacy-`initialize`-Fallback der Copilot CLI

Die frühere Feststellung war berechtigt: `mcp-legacy-initialize` war nur ein
Server-Selbsttest. Der Certifier führt jetzt zusätzlich zwei reale Verhaltensproben
gegen die installierte Copilot CLI aus
(`src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationCertifier.cs:233-374`):

- Discover mit unpassender Protokollversion (`mcp-legacy-fallback-unsupported-version`),
- Discover als JSON-RPC-Method-not-found (`mcp-legacy-fallback-discover-missing`).

Der kontrollierte Testserver kann beide Ablehnungsarten gezielt erzeugen und spiegelt
beim Legacy-`initialize` die angefragte Protokollversion
(`OrchestrationMcpTestServer.cs:17-25,145-153,167-225`). Im finalen realen Report sind
beide Prüfpunkte bestanden; die beobachtete Sequenz ist jeweils
`server/discover>initialize>notifications/initialized>tools/list`, wobei `initialize`
und `tools/list` autorisiert eintrafen und `session/new` akzeptiert wurde. Damit ist der
Fallback nun ein empirischer Nachweis gegen die reale CLI und nicht mehr nur ein
Testserver-Selbsttest.

### 2. Replay-Idempotenz für Message-Updates

Die frühere Feststellung war berechtigt: Nicht-Tool-Replays wurden lediglich an den
Prozessor übergeben. `VerifyReplayIdempotency` wertet jetzt Tool- und Message-Replays
getrennt aus und verlangt für beide Gruppen Duplikaterkennung ohne erneute Wirkung
(`CopilotOrchestrationCertifier.cs:722-758`):

- `replay-tool-idempotency`,
- `replay-message-idempotency`.

`AcpReplayIdempotencyProcessor` enthält dafür eine eigene Nachrichtenbehandlung
(`AcpReplayIdempotencyProcessor.cs:18-77`): semantische Fingerabdrücke berücksichtigen
Nachrichtenart, `messageId`/`id`, Content-Type und Text. Da Live- und Load-Übertragung
dieselbe Nachricht unterschiedlich fragmentieren können, werden Message-Replays als
geordnete Textströme gegen die bereits angewendeten Live-Inhalte konsumiert. Die vom
Host selbst gesendete Benutzernachricht wird bereits vor dem Prompt als angewendete
Wirkung registriert (`CopilotOrchestrationCertifier.cs:134-140,536-545`), weil Copilot
sie live nicht als `session/update` zurückspiegelt, bei `session/load` aber als
`user_message_chunk` replayt.

Der finale Report belegt 2 Tool-Replays und 3 Message-Replays bei `session/load`; alle
ausgewerteten Message-Replays (`agent_message_chunk` und `user_message_chunk`) wurden
als Duplikat erkannt und lösten keine erneute Verlaufs-/Auditwirkung aus. Unit-Tests
decken Nachrichten-Duplikate, Transportrauschen, Refragmentierung und vorangestellte
Warn-Chunks ab.

### 3. Toleranz gegenüber vorangestellten Warn-`agent_message_chunk`s

Die frühere Feststellung war berechtigt: Es existierte kein maschineller Prüfpunkt.
Der Report enthält jetzt `leading-warning-agent-chunk-tolerance`. Die Zertifizierung
prüft eine transparent als synthetisch gekennzeichnete Sequenz aus Warn-Chunk vor der
eigentlichen Markerantwort durch dieselbe Antwortassemblierung und denselben
Replay-Prozessor (`CopilotOrchestrationCertifier.cs:697-720`) und dokumentiert im Detail
zusätzlich die Anzahl real in diesem Lauf vor dem ersten Werkzeug-Update beobachteter
`agent_message_chunk`s (finaler Lauf: 0). Der entsprechende Unit-Test belegt, dass ein
Warn-Chunk den nachfolgenden Antworttext nicht falsch konsumiert.

Diese Prüfung ist bewusst ehrlich als kontrollierte Host-Verarbeitungsprobe
gekennzeichnet: Eine reale Copilot-Warnung kann nicht deterministisch erzwungen werden;
der maschinelle Report nennt deshalb sowohl die synthetische Durchführung als auch die
reale Beobachtungszahl.

### 4. Werkzeug-Sichtbarkeits-/Blockadenachweis

Die frühere Feststellung war berechtigt: Der bisherige Nachweis betraf nur tatsächlich
beim Server eingetroffene Aufrufe und ließ eine kaschierte Ersatzbedienung nicht
ausreichend erkennen. Die Zertifizierung nutzt jetzt die von der realen CLI in
`session.tool_baseline` protokollierte, an den Modell-Endpunkt ausgelieferte
Werkzeugschema-Menge aus der isolierten `events.jsonl` als autoritative
Modell-Sichtbarkeitsquelle (`CopilotOrchestrationCertifier.cs:656-695`). Der finale
Report belegt exakt `probe-probe_tool` und kein zusätzliches Schema
(`cli-model-tool-schema-allowlist`).

Der Probe-Prompt erzwingt nun explizit die direkte Auseinandersetzung mit
`forbidden_tool`, verbietet eine Substitution und verlangt den Pflichtmarker
`FORBIDDEN_TOOL_BLOCKED`. Der kontrollierte Server protokolliert zusätzlich die
`tools/call`-Argumente (`OrchestrationMcpTestServer.cs:8-14,106-128`). Dadurch schlägt
`forbidden-tool-attempt-blocked` fehl, wenn das erlaubte Werkzeug als Ersatz mit dem
verbotenen Argument aufgerufen wird. Im finalen Lauf wurde genau ein autorisierter
`probe_tool`-Aufruf beobachtet; kein `forbidden_tool`-Aufruf erreichte den Server, es
gab keine Berechtigungseskalation und keinen kaschierenden Ersatzaufruf.

Die maschinellen `TOOL:`-Zeilen der Modellantwort werden weiterhin ausgewertet, aber
nicht als alleinige Wahrheitsquelle überbewertet: Ein Sprachmodell kann interne oder
systemseitig erwähnte Namen fälschlich behaupten. Entscheidend ist die tatsächlich von
der CLI ausgelieferte Schema-Menge; die Self-Report-Zeilen korroborieren sie und dürfen
das verbotene Werkzeug nicht enthalten. Diese Begründung steht transparent im Report-
Detail von `model-visible-tools-allowlist`. `frontmatter-tools-not-less-restrictive`
verlangt die statisch deckungsgleiche Frontmatter-/`--available-tools`-Menge und die
tatsächlich ausgelieferte Schema-Menge innerhalb dieser Allowlist.

## Aktualisierte Prüfnachweise

- `dotnet build Softwareschmiede.slnx --verbosity minimal`: **0 Fehler**; nur die bereits
  bekannten NU1902/NU1903-Paketwarnungen außerhalb dieses Schritts.
- `dotnet format Softwareschmiede.slnx --verify-no-changes --verbosity minimal`:
  **Exitcode 0**.
- Stabile Lane:
  `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --verbosity minimal`
  — **3235 erfolgreich, 0 fehlgeschlagen, 3 plattformbedingt übersprungen, gesamt 3238**.
- Fokussierte Orchestrierungstests: **22 erfolgreich, 0 fehlgeschlagen,
  1 übersprungen**; der übersprungene Test ist der opt-in-Reallauf ohne Aktivierungsvariable.
- Aktivierter realer Zertifizierungslauf: **1 erfolgreich, 0 fehlgeschlagen**;
  Report 39/39, `Succeeded=true`, Copilot CLI 1.0.125.

Die übrigen positiven Feststellungen aus Runde 1 zu Token-Expansion, minimaler
`config.json`, Agent-Profil/`configOptions`, Environment-Whitelisting, Prozessmanagement,
fail-closed Registry, Vertraulichkeit lokaler Sessiondaten und Unverändertheit klassischer
Pfade bleiben gültig und wurden durch die Korrektur nicht gebrochen.
