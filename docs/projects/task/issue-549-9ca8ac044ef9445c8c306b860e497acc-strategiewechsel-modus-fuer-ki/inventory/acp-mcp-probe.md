# Bestandsaufnahme: ACP-/MCP-Fähigkeiten der Devin CLI (empirischer Probe)

Erhebungszeitpunkt: 2026-12-12, lokale Devin CLI `3000.17.16` auf dem Entwicklungsrechner.
Dieses Dokument ergänzt die repositoryinterne Bestandsaufnahme um externe Protokollfakten, die für die Architektur des internen MCP-Servers entscheidend sind. Es entstand durch einen minimalen `initialize`-Handshake gegen `devin acp`; es wurde keine Session erzeugt und kein Prompt gesendet.

## 1. Beobachtete Agent-Capabilities

Die Devin CLI antwortete auf ACP `initialize` u. a. mit:

```json
{
  "protocolVersion": 1,
  "agentCapabilities": {
    "loadSession": true,
    "mcpCapabilities": {
      "http": true,
      "sse": true
    },
    "sessionCapabilities": {
      "list": {},
      "delete": {},
      "additionalDirectories": {},
      "close": {}
    }
  },
  "agentInfo": {
    "name": "affogato",
    "title": "Devin Agent",
    "version": "3000.17.16"
  }
}
```

Relevante Folgerungen:

- Devin unterstützt ACP-seitig **HTTP-MCP-Server** (`mcpCapabilities.http=true`) und zusätzlich SSE.
- Devin unterstützt `session/load` (`loadSession=true`) — Grundlage für die am Projekt persistierte Orchestrierungs-SessionId.
- In den beobachteten `sessionCapabilities` ist **kein** `systemPrompt`-Eintrag enthalten. Nach ACP-Spezifikation darf ein Client das optionale `systemPrompt`-Feld nur senden, wenn der Agent diese Fähigkeit ausdrücklich anbietet. Für Devin 3000.17.16 ist das Protokollfeld daher nicht verlässlich nutzbar.
- Der von der Anwendung vorgegebene Systemprompt muss deshalb capability-bewusst behandelt werden: Agents mit `sessionCapabilities.systemPrompt` erhalten ihn als ACP-`systemPrompt`; Agents ohne diese Fähigkeit — insbesondere die aktuell einzige ACP-fähige produktive CLI Devin — erhalten denselben Anwendungstext als klar markierten, nicht überschreibbaren Steuerabschnitt des Initialprompts. Die fachliche Anforderung „von der Anwendung vorgegebener Systemprompt“ bleibt dadurch erfüllbar, auch wenn Devin ihn nicht als eigenes Protokollfeld entgegennimmt.

## 2. ACP-v1-Schemafakten zu MCP-Servern

Das aktuelle ACP-v1-Schema (`McpServer`) kennt drei Transportformen:

1. `{"type":"http", "name":..., "url":..., "headers":[{"name":...,"value":...}]}` — nur zulässig bei `mcpCapabilities.http=true`.
2. `{"type":"sse", ...}` — nur bei `mcpCapabilities.sse=true`.
3. stdio mit `name`, `command`, `args`, `env` — muss von allen Agents unterstützt werden, erfordert aber einen separaten Prozess.

Da die beobachtete Devin-Version HTTP unterstützt, kann die Anwendung ihren internen MCP-Server direkt als loopback-gebundenen HTTP-Endpunkt bereitstellen und die temporären Zugangsdaten als HTTP-Header in `session/new` bzw. `session/load` übergeben. Ein separater stdio-Proxyprozess ist für Devin nicht erforderlich. Für zukünftige ACP-Agents ohne HTTP-Fähigkeit wäre ein solcher Proxy eine spätere Erweiterung, kein Bestandteil der ersten Umsetzung.

## 3. Sicherheitsrelevanter Nebenbefund

Die MCP-Zugangsdaten stehen zwangsläufig im `session/new`-/`session/load`-Frame. Die vorhandene `AcpTranscriptRecorder`-Infrastruktur zeichnet ACP-Frames zur Transkriptanzeige auf. Ohne gezielte Maskierung könnten temporäre Bearer-Tokens oder andere Zugangsdaten in Transkripten landen. Die Implementierung muss daher eine zentrale Maskierung/Redaction für bekannte Orchestrierungs-Zugangsdaten und MCP-Header vorsehen, bevor Frames persistiert oder angezeigt werden. Das Audit darf diese Daten ebenfalls nicht enthalten.

## 4. Grenzen des Probes

- Es wurde nur `initialize` geprüft, nicht `session/new` mit einer konkreten HTTP-MCP-Konfiguration.
- Ob eine konkrete MCP-Anfrage mit einem Bearer-Header erfolgreich durchgereicht wird, ist im ersten Implementierungsschritt durch einen isolierten Integrationstest zu verifizieren.
- Die beobachteten Capability-Werte sind versionsabhängig; die Implementierung darf sie nicht hart kodieren, sondern muss sie zur Laufzeit aus der `initialize`-Antwort auswerten.

## 5. Recherche zur Werkzeug- und Berechtigungsisolierung der Orchestrierungs-Session

Ergänzende externe Prüfung der Devin-CLI-Dokumentation und der lokalen `--help`-Ausgabe (2026-12-12):

- Eine Orchestrierungs-Session ist sonst eine vollwertige Devin-Agenten-Session mit Datei-, Such-, Web- und Shell-Werkzeugen. Die fachliche Vorgabe „ausschließlich die projektbezogene, kontrollierte Schnittstelle" ist daher **nicht** allein durch den Systemprompt durchsetzbar.
- Der Devin-Permission-Modus `normal` verlangt zwar für Shell-/Schreib-/Fetch-Aktionen eine Bestätigung, erlaubt aber Read-only-Werkzeuge automatisch. Das reicht allein nicht aus.
- Devin unterstützt projektbezogene Berechtigungsdateien (`.devin/config.json`, `.devin/config.local.json`) mit toolbasierten `deny`-Regeln (u. a. `exec`, `edit`, `write`, `read`, `grep`, `glob`, `webfetch`) und MCP-Allow-Matchern (`mcp__<server>__*`). Projektlokale Regeln haben höhere Priorität als Benutzerregeln.
- Devin unterstützt zusätzlich `PreToolUse`- und `PermissionRequest`-Hooks. Ein kontrollierter Hook im anwendungsverwalteten Orchestrierungs-Arbeitsverzeichnis kann jede Nicht-MCP-Werkzeugausführung hart blockieren und damit eine zweite, promptunabhängige Schutzschicht bilden.
- Die OS-Sandbox der Devin CLI ist auf Windows nur innerhalb von WSL 2 verfügbar; sie steht für die Windows-WPF-Anwendung daher nicht als verlässliche Schutzschicht zur Verfügung.

Architekturimplikation (noch keine Entscheidung): Die Orchestrierungs-Session benötigt ein eigenes, anwendungsverwaltetes, leeres Arbeitsverzeichnis ohne SCM-Credentials sowie eine kontrollierte Projekt-/Hook-Konfiguration, die sämtliche eingebauten Devin-Werkzeuge sperrt und nur die MCP-Werkzeuge des internen Servers erlaubt. Zusätzlich muss die Anwendung eingehende ACP-Berechtigungsanfragen der Orchestrierung automatisch ablehnen, sofern sie nicht eindeutig einem erlaubten internen MCP-Werkzeug zugeordnet sind. Diese Isolationswirkung ist in der Implementierung empirisch gegen die reale Devin CLI zu verifizieren.

