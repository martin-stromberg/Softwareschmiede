# Bestandsaufnahme: Devin-Aktivierungsprobe scheitert am Prüfpunkt `mcp-contract-toolset-conformant` (Issue #581)

Bestandsaufnahme der Devin-Orchestrierungszertifizierung (`DevinOrchestrationCertifier`, `OrchestrationMcpTestServer`, `DevinNativeExecutableResolver`) und ihrer Tests bezogen auf den Fehlerbericht in `requirement.md`.

## Zusammenfassung

- **Ursache 1 (veraltete `tools/list`-Vertragsannahme) ist im Code bestätigt:** Der Prüfpunkt `mcp-contract-toolset-conformant` in `DevinOrchestrationCertifier.VerifyConfigurationCoexistenceAndContractAsync` verlangt zwingend mindestens eine autorisierte `tools/list`-Übertragung (`toolListTransmissions.Length > 0`, Zeile 330). Eine CLI, die ausschließlich `server/discover` + `tools/call` verwendet, kann diesen Prüfpunkt niemals bestehen.
- **Ursache 2 (verfrühter Auswertungszeitpunkt) ist im Code bestätigt:** Die Vertragsauswertung läuft in Phase 4 (`RunAsync`, Zeile 155), **bevor** der Probe-Prompt in Phase 5 (Zeile 162) gesendet wird. `WaitForServerContactAsync` (Zeilen 716–726) kehrt bereits beim ersten beliebigen Kontakt (`initialize` **oder** `server/discover` **oder** `tools/list`, max. 50 × 100 ms = 5 s) zurück.
- **Die `server/discover`-Antwort enthält die Werkzeugmenge NICHT:** Weder der Produktionsserver (`OrchestrationMcpServer.BuildDiscoverResult`, `capabilities.tools` = leeres Objekt) noch der Testserver (`OrchestrationMcpTestServer`, Zeilen 203–215) liefern Werkzeugnamen im Discover-Payload. `AdvertisedToolNames` wird nur bei autorisiertem `tools/list` aufgezeichnet (Zeilen 153–155).
- **Resolver-Defekt (blanker Kommandoname) besteht weiterhin:** `DevinNativeExecutableResolver.EnumerateCandidates` (Zeilen 107–112) beendet die Kandidatenaufzählung nach dem konfigurierten Wert mit `yield break` — kein PATH-Fallback, keine Auflösung blanker Kommandonamen.
- **Der Fake-Devin-Testclient simuliert das moderne Verhalten nicht:** `Softwareschmiede.AcpTestServer/Program.cs` (`McpEnsureConnectedAsync`, Zeilen 350–368) sendet bei `mcpClient: true` immer `initialize` + `notifications/initialized` + **`tools/list`** — niemals `server/discover`. Genau deshalb besteht der Positivtest heute: Er bildet die Legacy-CLI nach, nicht die aktuelle. Es existiert **kein** Test, der eine `tools/list`-lose CLI (nur `server/discover` + `tools/call`) simuliert — der reproduzierende Regressionstest fehlt also noch.
- **UI-Relevanz:** Der betroffene Ablauf ist reine Infrastruktur. `DevinOrchestrationActivationProbe` wird aus `App.xaml.cs` und `OrchestrationPluginCertificationService` aufgerufen, die Prüflogik selbst liegt vollständig in `src/Softwareschmiede` (Infrastructure) und den Tests — keine XAML-/UI-Dateien erforderlich.
- **Copilot-Vergleich:** `CopilotOrchestrationCertifier` referenziert `server/discover`/`tools/list` ebenfalls (nicht Scope dieser Anforderung).

Test-Ausgangszustand: siehe [Tests](inventory/tests.md) — stabiler Lane-Lauf (`Category!=OsInterface`) mit dokumentiertem Ergebnis.

## Details

- [Logik](inventory/logic.md) — `DevinOrchestrationCertifier` (Phasenreihenfolge, Prüfpunkte, Fehlertexte), `OrchestrationMcpTestServer` (Discover-Antwort, Request-Recording), `DevinNativeExecutableResolver`, `DevinOrchestrationActivationProbe`, MCP-Client-Simulation des ACP-Testservers, Produktions-`OrchestrationMcpServer`
- [Datenmodell](inventory/models.md) — `OrchestrationMcpRequestObservation`, `DevinOrchestrationCertificationOptions`
- [Enums](inventory/enums.md) — `OrchestrationMcpDiscoverBehavior`
- [Tests](inventory/tests.md) — Test-Ausgangszustand, bestehende Testklassen und Hilfsmethoden, Testlücken
