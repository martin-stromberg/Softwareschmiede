# Code-Review – Schritt 5 (Interner MCP-Server)

Durchgeführt im selben Agentenkontext (dokumentierte Abweichung, siehe review.md).

## Geprüfte Schwerpunkte

### Sicherheit

- **Loopback-only:** Der HttpListener registriert ausschließlich `http://127.0.0.1:{port}/` — keine externe Erreichbarkeit, keine Firewall-Interaktion. Positivtest vorhanden.
- **Tokenbehandlung:** Klartext-Token existiert nur flüchtig als Rückgabewert von `StartSessionAsync`; Vergleiche erfolgen ausschließlich über SHA-256-Hash. Der Authorization-Header wird niemals in Logs/Audit übernommen — Audit-Parameter werden durch `RedactAndCopyArguments`/`McpJsonUtilities.Redact` zentral maskiert (Schlüsselnamen wie token/secret/password/authorization sowie bekannte Geheimniswerte). Testbewiesen.
- **Fail-closed Repository-Auflösung:** bei `UniquenessConflict` oder Mehrdeutigkeit wird mit `PROJECT_CONFLICT` abgelehnt statt das erste beste Ergebnis zu verwenden.
- **Bestätigungsbindung:** Session+Projekt+Werkzeug+Payload-Hash; einmalig; Ablauf; keine implizite oder dauerhafte Bestätigung (kein „immer bestätigen"-Pfad im Code vorhanden — geprüft).
- **Payloadgrenzen werden vor der Deserialisierung der Argumente erzwungen** (Content-Length plus ReadBlock-Obergrenze, Tiefenprüfung am JsonElement).

### Korrektheit

- **Idempotenz-Race:** Der Unique-Index-Verstoß bei parallelen gleichen requestIds wird abgefangen und die Gewinnerantwort bzw. der Konflikt korrekt aufgelöst.
- **Kanonische Payloads:** ordinal sortierte Schlüssel; `confirm`/`confirmationId`/`requestId` fließen nicht in den Bestätigungs-Payload-Hash ein, damit der bestätigende Folgeaufruf (mit neuer requestId) zur selben Aktion passt.
- **EF-Nutzung:** Lesepfade mit `AsNoTracking`; keine Tracker-Verschmutzung über Aufrufe hinweg, da der Werkzeugdienst scoped ist.
- **Fehlerbehandlung:** Fachfehler werden als Vertragsergebnis statt als Transportfehler zurückgegeben; unerwartete Ausnahmen erzeugen `INTERNAL_ERROR` (retryable) und werden geloggt — ohne Geheimnisse.

### Bekannte, bewusst akzeptierte Grenzen

- `ResolveReferenceNumberAsync`/NodeId-Mapping lesen bestmöglich aus den letzten 200 ingestierten
  Ereignisnutzlasten; Referenzen ohne ingestiertes Ereignis sind nur über ihre Nummer ansteuerbar
  (dokumentierte Vertragssemantik: Nummern sind ohnehin Pflicht-/Hauptweg).
- `OrchestrationMcpServer` wird aktuell nur bei Bedarf aufgelöst; die produktive
  Session-Verdrahtung (Start/Ende mit Orchestrierungs-Session, Batch-Öffnung bei Zustellung)
  ist Kerninhalt von Schritt 6 — die Steuerungs-API (`IOrchestrationMcpServer`) liegt dafür bereit.
- `Dispose` des Servers beim App-Shutdown erfolgt implizit über den DI-Container (Singleton).

### Format/Build

- `dotnet format Softwareschmiede.slnx --verify-no-changes`: sauber.
- Vollständiger Solution-Build: fehlerfrei.
