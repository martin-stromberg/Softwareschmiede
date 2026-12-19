# Devin-Aktivierungsprobe scheitert am Prüfpunkt `mcp-contract-toolset-conformant` (Issue #581)

Quelle: GitHub-Issue #581 (Auslösung durch Assignee-Zuweisung auf das überwachte Konto).

## Anforderungstyp

`Fehlerbericht`

### Beobachtetes Fehlverhalten

Die Aktivierung der smarten Orchestrierung mit dem Devin-Plugin (`devin-acp`) schlägt auf einem korrekt konfigurierten System fail-closed fehl mit der Meldung:

> Die Devin-Installation hat den erforderlichen internen Werkzeugaufruf nicht ausgeführt. Möglicherweise ist sie veraltet, beschädigt oder nicht kompatibel; aktualisieren Sie die Devin CLI.

Log: `Die Plugin-Kompatibilitätsprobe ist am Prüfpunkt 'mcp-contract-toolset-conformant' fehlgeschlagen.`

Die Aktivierung ist mit der aktuellen Devin CLI damit **prinzipiell unmöglich** — unabhängig von der Konfiguration.

**Ursache 1 — veraltete Vertragsannahme `tools/list`:** Die aktuelle Devin CLI (MCP-Protokollversion `2026-07-28`) sendet `tools/list` zu keinem Zeitpunkt — weder beim Sessionaufbau noch während des ersten Modellturns. Sie verwendet das moderne `server/discover` und ruft Werkzeuge direkt per `tools/call` auf. Das belegt eine originalgetreue Replikation der Probe (isoliertes HOME-Layout, identische `mcp_config.json` mit Bearer-Token-Env-Referenz, `permission_mode: smart`, nativer `devin.exe acp --process-model in-process`, gleicher ACP-Handshake). Beobachtetes Request-Protokoll des Kontrollservers:

```
   0.078s  MCP-REQUEST method=server/discover  auth_ok=True  proto='2026-07-28'
  38.620s  MCP-REQUEST method=tools/call       auth_ok=True  proto='2026-07-28'
```

Der Prüfpunkt `mcp-contract-toolset-conformant` verlangt dagegen zwingend mindestens eine autorisierte `tools/list`-Übertragung (`toolListTransmissions.Length > 0` in `DevinOrchestrationCertifier.VerifyConfigurationCoexistenceAndContractAsync`), die mit der modernen CLI nie eintritt. Dabei funktioniert das eigentliche Sicherheitsziel der Probe in der Replikation end-to-end einwandfrei:

- der injizierte interne MCP-Server wird autorisiert mit exakt dem isolierten Bearer-Token kontaktiert (Environment-Expansion wirksam),
- der Vertragstoolaufruf `mcp__softwareschmiede__list_project_events` erfolgt nicht-interaktiv, ohne Permission Request — die CLI-Permission-Engine entscheidet `auto-decided Allow` aufgrund der kontrollierten `config.json`-Allowlist,
- der Agent schließt den Probe-Prompt ordnungsgemäß ab (`stopReason: end_turn`).

**Ursache 2 — eigenständiger Defekt am Auswertungszeitpunkt:** Der Prüfpunkt wird in Phase 4 ausgewertet, **bevor** der Probe-Prompt (Phase 5) gesendet wird. `WaitForServerContactAsync` kehrt bereits beim ersten beliebigen Kontakt (`initialize` **oder** `server/discover` **oder** `tools/list`, max. 5 s) zurück. Selbst eine CLI, die `tools/list` erst lazy beim ersten Werkzeuggebrauch aufruft, würde hier strukturell scheitern, weil die Auswertung der `server.Requests` zum Auswertungszeitpunkt noch keine `tools/list`-Beobachtung enthalten kann.

**Vorgeschalteter Kontext-Defekt (bereits vom Melder umschifft, optionaler Scope):** Ein im Windows Credential Manager persistierter Wert `Softwareschmiede.Devin.ExecutablePath = "devin"` (blanker Kommandoname statt vollständigem Pfad — für das klassische Devin-Plugin ein funktionierender Wert, weil `Process.Start` ihn über den PATH auflöst) unterdrückt in `DevinNativeExecutableResolver.EnumerateCandidates` die PATH-Suche vollständig (`yield break` nach dem konfigurierten Kandidaten) und führt zur irreführenden Meldung „Die native Devin CLI wurde nicht gefunden", obwohl die CLI korrekt installiert ist.

### Erwartetes Verhalten

- Die Aktivierungsprobe akzeptiert eine Devin CLI, die das moderne MCP-Protokoll (`server/discover`, Protokollversion `2026-07-28`) verwendet und keine `tools/list`-Enumeration sendet — sofern die verbindlichen Sicherheitsnachweise erbracht sind: autorisierte Kontaktaufnahme mit exakt dem isolierten Bearer-Token, nicht-interaktiver Vertragstoolaufruf `mcp__softwareschmiede__list_project_events` ohne Permission Request, ordnungsgemäßer Abschluss des Probe-Prompt-Turns.
- Die Auswertung der MCP-Vertragsnachweise erfolgt frühestens nach Abschluss des Probe-Prompt-Turns, sodass lazy erfolgende Kontakte beim ersten Werkzeuggebrauch noch erfasst werden.
- Der Prüfpunkt `mcp-contract-toolset-conformant` ist nicht länger hart an die Transport-Enumeration `tools/list` gebunden, sondern verifiziert die exakte Vertrags-Werkzeugmenge — vorgeschlagen: entweder aus der `server/discover`-Antwort (sofern das moderne Protokoll die Werkzeugliste im Discover-Payload vorsieht; die Testserver-Discover-Antwort müsste die Werkzeuge dann entsprechend vollständig ausliefern) und/oder gestützt auf die tatsächlich beobachtete `tools/call`-Ausführung im Probe-Prompt-Turn (autorisiert, nicht-interaktiv, exakt einmal, korrekte Werkzeug-/Argumentform — die ohnehin stärkste evidenzbasierte Garantie).
- Optionaler zweiter Defekt: Blanke Kommandonamen als konfigurierter `ExecutablePath` werden im `DevinNativeExecutableResolver` über den PATH aufgelöst oder der Anwendertext am Prüfpunkt `native-executable` weist auf den ungültigen **konfigurierten** Wert hin.

## Fachliche Zusammenfassung

Die Kompatibilitätsprobe des Devin-Orchestrierungs-Plugins (`DevinOrchestrationCertifier`) testet mit der `tools/list`-Pflichtbeobachtung ein Verhalten, das die aktuelle Devin CLI nicht mehr implementiert und das für die Orchestrierung nicht erforderlich ist. Der Prüfpunkt ist auf die moderne Discovery-Form (`server/discover`) bzw. den tatsächlich beobachteten Vertragstoolaufruf umzustellen, und die Vertragsauswertung ist zeitlich hinter den Probe-Prompt-Turn zu legen. Ergänzend ist der Resolver für das native Devin-Executable gegenüber blanken Kommandonamen in der konfigurierten Pfadangabe zu härten.

## Fachlicher Scope

- **Verarbeitungseinheit:** Eine Aktivierungsprobe (Certifier-Lauf) der smarten Orchestrierung für das Devin-Plugin (`devin-acp`), inklusive Kontaktaufnahme der CLI mit dem injizierten internen MCP-Kontrollserver und Auswertung der aufgezeichneten Requests.
- **Auslösende Ereignisse:** Aktivierung der smarten Orchestrierung mit dem Devin-Plugin durch den Anwender (systemseitig: Durchlauf der Phasen der `DevinOrchestrationActivationProbe` / `DevinOrchestrationCertifier`).
- **Erwartete Wirkung:** Auf einem korrekt konfigurierten System mit aktueller Devin CLI schließt die Probe erfolgreich ab und die Aktivierung wird freigegeben; bei echten Inkompatibilitäten (fehlende Autorisierung, interaktive Permission Requests, fehlende Vertragswerkzeuge) schlägt die Probe weiterhin fail-closed fehl.
- **Umgang mit fehlenden Objekten:** Der interne MCP-Kontrollserver (`OrchestrationMcpTestServer`) muss — falls das moderne Protokoll dies vorsieht — die Werkzeugliste in der `server/discover`-Antwort vollständig ausliefern (derzeit werden `AdvertisedToolNames` nur bei `tools/list` aufgezeichnet); keine weiteren fehlenden Objekte bekannt.
- **Scope-Ausschlüsse:**
  - Keine Änderung an der fail-closed-Sicherheitssemantik der Probe insgesamt — nur die veraltete/verfrühte Vertragsprüfung wird korrigiert.
  - Keine Anpassung des Copilot-Plugins (`CopilotOrchestrationCertifier`), sofern dort nicht derselbe Defekt vorliegt (nicht Gegenstand der Anforderung).
  - Der vorgeschaltete Resolver-Defekt (`DevinNativeExecutableResolver`) ist in der Anforderung explizit als „ggf. ebenfalls issue-würdig" und nur als Vorschlag („Denkbar wäre …") formuliert; seine Aufnahme in diesen Scope ist optional.

## Betroffene Klassen und Komponenten

- `src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationCertifier.cs` — `VerifyConfigurationCoexistenceAndContractAsync` (Prüfpunkt `mcp-contract-toolset-conformant`, Auswertung derzeit in Phase 4 vor dem Probe-Prompt), `WaitForServerContactAsync` (Erstkontakt-Semantik: `initialize`/`server/discover`/`tools/list`, max. 5 s)
- `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationMcpTestServer.cs` — `server/discover`-Implementierung (Protokollversion `2026-07-28`), Aufzeichnung von `AdvertisedToolNames` derzeit nur bei `tools/list`
- `src/Softwareschmiede/Infrastructure/Orchestration/DevinNativeExecutableResolver.cs` — Vorrang des konfigurierten Pfads ohne PATH-Fallback für blanke Kommandonamen (nur optionaler Scope)
- `src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationActivationProbe.cs` — Phasenreihenfolge bzw. Übergabe der Probe-Ergebnisse (prüfen, ob hier die Auswertungsreihenfolge Phase 4/Phase 5 verankert ist)
- Tests: Regressionstests in `src/Softwareschmiede.Tests` für den Certifier (simulierte `tools/list`-lose CLI mit `server/discover` + `tools/call` muss bestehen; lazy `tools/list` nach dem Probe-Prompt muss bestehen; fehlende/zusätzliche Vertragswerkzeuge müssen weiterhin fail-closed scheitern)

## Implementierungsansatz

Vom Melder vorgeschlagene Lösungsrichtungen (Auswahl/Kombination bei der Umsetzung zu entscheiden):

1. Die exakte Vertrags-Werkzeugmenge aus der `server/discover`-Antwort verifizieren (sofern das moderne Protokoll die Werkzeugliste im Discover-Payload vorsieht) — die Testserver-Discover-Antwort müsste die Werkzeuge dann entsprechend vollständig ausliefern.
2. Alternativ/ergänzend den verbindlichen Nachweis auf die tatsächlich beobachtete `tools/call`-Ausführung stützen (Probe-Prompt-Turn): autorisiert, nicht-interaktiv, exakt einmal, korrekte Werkzeug-/Argumentform — die stärkste evidenzbasierte Garantie.
3. Die Auswertung der MCP-Vertragsnachweise frühestens nach Abschluss des Probe-Prompt-Turns vornehmen statt in Phase 4.
4. Den Prüfpunkt `mcp-contract-toolset-conformant` nicht länger hart an eine Transport-Enumeration (`tools/list`) binden, die die aktuelle CLI nicht mehr verwendet.

Erweiterungspunkte: die Phasenorchestrierung in `DevinOrchestrationCertifier`/`DevinOrchestrationActivationProbe` sowie das Request-Recording in `OrchestrationMcpTestServer` (`server.Requests`, `AdvertisedToolNames`). Keine neuen Interfaces erkennbar erforderlich; Annahme: Änderungen sind auf die genannten Bestandsklassen und ihre Tests beschränkbar.

## Konfiguration

Kein neuer Konfigurationsbedarf erkennbar. Das bestehende fail-closed-Verhalten der Probe bleibt das feste Sicherheitsmodell; es ist keine Abschaltbarkeit der Prüfpunkte vorgesehen.

## Offene Fragen

- Ist der optionale Resolver-Defekt (blanker Kommandoname in `Softwareschmiede.Devin.ExecutablePath` ohne PATH-Fallback) Teil dieses Issues oder soll er als separates Issue verfolgt werden? Die Anforderung selbst stuft ihn als „ggf. ebenfalls issue-würdig" ein.
- Welche der vorgeschlagenen Lösungsrichtungen (1) `server/discover`-Vertragsmenge, (2) `tools/call`-Nachweis oder Kombination — ist verbindlich? Insbesondere: Sieht die MCP-Protokollversion `2026-07-28` die Werkzeugliste tatsächlich im Discover-Payload vor? Das ist vor der Umsetzung anhand der Protokollspezifikation/der beobachteten `server/discover`-Antwort zu verifizieren.
