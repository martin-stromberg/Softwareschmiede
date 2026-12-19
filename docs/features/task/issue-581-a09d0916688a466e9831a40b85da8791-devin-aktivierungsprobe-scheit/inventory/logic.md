# Logik

## `DevinOrchestrationCertifier`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationCertifier.cs` (935 Zeilen)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `CertifyActivationAsync` | public | Aktivierungsprobe (`RunAsync(release: false)`) |
| `CertifyReleaseAsync` | public | Freigabeprobe mit modellabhängigen Zusatzprüfpunkten (`RunAsync(release: true)`) |
| `RunAsync` | private | Phasenorchestrierung (siehe unten), hartes Gesamtbudget, Teardown im `finally` |
| `StartInitialSessionAndValidateAsync` | private | Phase 3: Prozessstart, `authenticate`, `initialize`-Handshake, `session/new`, Modus `smart` |
| `VerifyConfigurationCoexistenceAndContractAsync` | private | **Phase 4**: Koexistenz + serverseitige Vertragsmenge (Kern des Fehlerberichts) |
| `RunActivationContractProbeAsync` | private | **Phase 5**: fester Probe-Prompt, Auswertung `mcp-contract-tool-call-noninteractive` |
| `RunReleaseProbesAsync` | private | Nur Freigabeprobe: Vertragstoolfolge, Profilmarker, forbidden-tool, Foreign-Canary, Inventar-Stichprobe |
| `RunControlledRebuildVerificationAsync` | private | Phase 6: Prozessende, Neustart, `session/new`-Recovery |
| `WaitForServerContactAsync` | private | Wartet max. 50 × 100 ms (5 s), kehrt beim **ersten beliebigen** Kontakt zurück: `initialize` **oder** `server/discover` **oder** `tools/list` (Zeilen 716–726) |
| `ResolveNativeExecutableAsync` | private | Prüfpunkt `native-executable` (Schritt-Timeout 10 s) |
| `ReadCredentialAsync` | private | Prüfpunkt `credential-source-present` |
| `PrepareIsolatedLaunch` | private | Phase 2: isoliertes Layout, Launchspec, Inventarisierung |
| `VerifyEnvironmentIsolation` / `VerifyLayoutEvidence` | private static | Prüfpunkte `environment-home-isolation`, `mcp-token-reference`, `empty-working-directory`, `permission-config-contract` |
| `ExecuteCertificationTeardownAsync` | internal static | Ausnahmesicherer Teardown, Prüfpunkt `process-tree-teardown` |
| `RunBoundedSynchronousIoAsync` | internal static | Hart begrenztes Warten auf synchrone IO |
| `CreateReport` / `RedactSecrets` / `Add` | private | Report-Erzeugung mit Secret-Redaction |

### Phasenreihenfolge in `RunAsync` (Zeilen 104–200) — faktischer Ist-Zustand

1. **Phase 1** (Zeilen 129–136): `native-executable`, `credential-source-present` — Abbruch bei Fehlschlag.
2. **Phase 2** (Zeile 139): `PrepareIsolatedLaunch` — Layout, Injektion, Inventar.
3. **Phase 3** (Zeile 148): `StartInitialSessionAndValidateAsync` — Prüfpunkte `authenticate-meta-api-key`, `initialize-handshake`, `session-new`, `permission-mode-smart`.
4. **Phase 4** (Zeile 155): `VerifyConfigurationCoexistenceAndContractAsync` — **hier wird `mcp-contract-toolset-conformant` ausgewertet, BEVOR der Probe-Prompt gesendet wird**.
5. **Phase 5** (Zeilen 160–167): `RunActivationContractProbeAsync` — sendet erst jetzt den Probe-Prompt (`ActivationProbePrompt`, konstant, Zeilen 60–62) und wertet `controlled-probe-prompt` + `mcp-contract-tool-call-noninteractive` aus. Erst in diesem Turn ruft die CLI das Vertragswerkzeug erstmals auf — lazy erfolgende `tools/list`-/Discover-Kontakte können in Phase 4 strukturell noch nicht beobachtet sein.
6. **Phase 6** (Zeilen 171–172): `RunControlledRebuildVerificationAsync`, `VerifyTokenAbsentFromSessionFiles`.

### `VerifyConfigurationCoexistenceAndContractAsync` (Zeilen 289–341) — Prüfpunkte und Fehlertexte

1. `mcp-injection-path` — bestanden, wenn ein autorisierter Request mit Methode `initialize`, `tools/list` **oder** `server/discover` existiert (Zeilen 300–306). **Dieser Prüfpunkt akzeptiert Discover bereits.**
2. `mcp-token-env-expansion` — bestanden bei irgendeinem autorisierten Request (Zeilen 307–310).
3. `config-coexistence` — `internalContact && !inventory.HasNameCollision` (Zeilen 311–316).
4. `mcp-contract-toolset-conformant` (Zeilen 318–340) — Kern des Defekts:
   - `toolListTransmissions` = nur Requests mit `Method == "tools/list" && AuthorizationMatchesExpected && AdvertisedToolNames is not null` (Zeilen 323–326).
   - `exactContractToolSet` verlangt `toolListTransmissions.Length > 0` und exakte Mengengleichheit **aller** Übertragungen (Zeilen 327–331). Eine CLI ohne `tools/list` scheitert hier **immer** — unabhängig von Discover oder erfolgreichem `tools/call`.
   - Fehlertext (Zeilen 338–340): „Die autorisiert übertragene tools/list-Menge weicht vom exakten Vertrag ab oder wurde nicht beobachtet; Beobachtungen=…; fehlende Vertragswerkzeuge=…; unerwartete Zusatzwerkzeuge=…".
   - Die im Issue zitierte Anwendermeldung („Die Devin-Installation hat den erforderlichen internen Werkzeugaufruf nicht ausgeführt. …") entsteht nicht hier, sondern in `OrchestrationPluginCertificationService` als nutzerseitige Übersetzung beliebiger Aktivierungs-Fehlschläge (vgl. Test `CertificationService_ValidateAsync_Devin_ProbeException_GateReasonActivationProbeError`-Kontext in `DevinOrchestrationCertificationTests.cs`, Zeilen ~440–450).

### Prüfpunkt `mcp-contract-tool-call-noninteractive` (Zeilen 577–585, Phase 5)

Zählt autorisierte `tools/call` mit `ToolName == "list_project_events"` in `server.Requests`; verlangt exakt 1 Aufruf und `session.PermissionRequestsCancelled == 0`. Dieser Prüfpunkt ist bereit die „tatsächlich beobachtete `tools/call`-Ausführung", die die Anforderung als stärkste evidenzbasierte Garantie nennt — er ist nur nicht Teil der Vertragsmengen-Verifizierung.

### Vertragswerkzeugmenge

`contractToolNames` stammt aus `McpToolContract.Tools` (`src/Softwareschmiede/Infrastructure/Orchestration/Mcp/McpToolContract.cs`, Zeile 120 im Certifier); injizierbares Test-Override `ServerToolNamesOverride` (Zeilen 47–49, 123).

## `OrchestrationMcpTestServer`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationMcpTestServer.cs` (326 Zeilen)

| Methode/Eigenschaft | Sichtbarkeit | Kurzbeschreibung |
|---------------------|-------------|------------------|
| `Requests` | internal | Thread-sichere Momentaufnahme aller `OrchestrationMcpRequestObservation` |
| `AdvertisedToolNames` | internal | Konfigurierte Werkzeugmenge (`_customToolNames` oder `probe_tool`, plus `forbidden_tool` bei Kompatibilitätssonden) — **statisch, nicht aus einem Request abgeleitet** |
| `ClearRequests` | internal | Leert die Request-Aufzeichnung |
| `HandleContext` | private | Zentrale Request-Behandlung: Auth-Prüfung, Recording, Antwortzusammenstellung |
| `CreateToolListPayload` | private | `tools/list`-Antwort mit vollständigen Werkzeugdefinitionen (name/description/inputSchema) |
| `WriteJsonRpcPayload` | private static | JSON-RPC-Antwortserialisierung |

### Aufzeichnung pro Request (Zeilen 139–168)

- `Method` aus dem JSON-RPC-Body; `ToolName`/`ToolArguments` nur bei `tools/call` (aus `params.name`/`params.arguments`).
- `AuthorizationMatchesExpected`: exakter String-Vergleich des `Authorization`-Headers mit `"Bearer " + token` (Ordinal).
- `HasModernProtocolVersionHeader`: `MCP-Protocol-Version == "2026-07-28"` — wird **aufgezeichnet, aber in keinem Certifier-Prüfpunkt ausgewertet** (Feststellung aus der Codelesung; die Certifier-Auswertungen oben referenzieren dieses Feld nicht).
- `AdvertisedToolNames` wird **nur** gesetzt, wenn `authorizationMatches && method == "tools/list"` (Zeilen 153–155) — bei `server/discover` bleibt es `null`.

### `server/discover`-Antwort (Zeilen 203–215) — enthält die Werkzeugmenge NICHT

```
resultType = "complete"
supportedVersions = ["2026-07-28"]  (bzw. ["1999-01-01"] bei UnsupportedVersion)
capabilities = { tools = {} }       ← leeres Objekt, keine Werkzeugliste, keine Werkzeugmetadaten
_meta["io.modelcontextprotocol/serverInfo"] = { name = "probe", version = "1.0.0" }
instructions, ttlMs = 0, cacheScope = "private"
```

Discover-Verhaltenssteuerung über `OrchestrationMcpDiscoverBehavior`: `MethodNotFound` liefert JSON-RPC-Fehler `-32601` (Zeilen 184–192). Nicht-autorisierte Requests erhalten HTTP 401 (Zeilen 170–175), `notifications/*` HTTP 202.

## `OrchestrationMcpServer` (Produktionsserver, zum Vergleich)
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/Mcp/OrchestrationMcpServer.cs`

- Methodenfilter Zeile 221: nur `server/discover`, `initialize`, `tools/list`, `tools/call` zulässig.
- `BuildDiscoverResult` (Zeilen 351–369): **identische Struktur wie der Testserver** — `capabilities.tools` ist ein leeres Objekt, **keine Werkzeugnamen im Discover-Payload**. Die vollständige Werkzeugliste (alle zehn Vertragswerkzeuge aus `McpToolContract`) liefert ausschließlich `BuildToolsListResult` (Zeilen 386–400).
- Faktischer Schluss aus dem Code: Selbst wenn der Certifier auf Discover umgestellt würde, müsste die Discover-Antwort beider Server erst um die Werkzeugmenge erweitert werden, um Lösungsrichtung 1 zu tragen — oder das Protokoll sieht die Werkzeugliste dort nicht vor (offene Frage der Anforderung kann aus dem Code allein nicht verbindlich beantwortet werden; der Ist-Stand liefert sie jedenfalls nicht).

## `DevinNativeExecutableResolver`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/DevinNativeExecutableResolver.cs` (138 Zeilen)

| Methode | Sichtbarkeit | Kurzbeschreibung |
|---------|-------------|------------------|
| `CreateProduction` | internal static | Produktiver Resolver mit persistierter Plugin-Einstellung aus `ICredentialStore` (Schlüssel `Softwareschmiede.Devin.ExecutablePath`) |
| `Resolve` | internal | Erste eindeutige native `devin.exe`; wirft bei 0 oder >1 Kandidaten; Shims landen in `RejectedCandidates` |
| `IsNativeDevin` | internal static | Dateiname `devin.exe` + MZ-Magic-Bytes |
| `EnumerateCandidates` | private | Kandidatenkette — **Defekt bestätigt** |

### `EnumerateCandidates` (Zeilen 99–137) — Resolver-Defekt im Ist-Zustand

Reihenfolge: (1) expliziter Parameter, (2) persistierte Einstellung `Softwareschmiede.Devin.ExecutablePath`, (3) Umgebungsvariable `SOFTWARESCHMIEDE_DEVIN_EXE`, (4) PATH-Suche. Jede der ersten drei Stufen endet mit `yield break` (Zeilen 104, 111, 118) — ein konfigurierter Wert **unterdrückt die PATH-Suche vollständig**. Ein blanker Kommandoname wie `"devin"` wird nur umgebungsexpandiert, nicht über den PATH aufgelöst: `File.Exists("devin")` ist falsch, der Kandidat wird verworfen (Zeile 55), die PATH-Suche wird nie erreicht — Ergebnis ist die irreführende `InvalidOperationException` „Es wurde keine eindeutige native devin.exe gefunden." Der optionale Scope-Defekt aus der Anforderung ist damit **unverändert vorhanden**.

Wird aufgerufen von: `DevinOrchestrationCertifier.ResolveNativeExecutableAsync` (über `_options.Resolver` oder Neuinstanz), `DevinOrchestrationActivationProbe.CreateProductionRunner` (Zeilen 82–86), produktivem Devin-Backend.

## `DevinOrchestrationActivationProbe`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationActivationProbe.cs` (325 Zeilen)

In-flight-deduplizierter, gecachter Zugang zur Aktivierungsprobe (Erfolg 15 min, Fehlschlag 30 s Cache). **Enthält keine eigene Phasenlogik** — die Phasenreihenfolge ist ausschließlich in `DevinOrchestrationCertifier.RunAsync` verankert; die Probe erzeugt den Certifier nur (`CreateProductionRunner`, Zeilen 80–87) und ruft `CertifyActivationAsync`. Wird aufgerufen von `OrchestrationPluginCertificationService` (`src/Softwareschmiede/Application/Services/OrchestrationPluginCertificationService.cs`) und `src/Softwareschmiede.App/App.xaml.cs` (Abbrechen beim Anwendungsende / UI-Aktion „Probe abbrechen"). Für die Anforderung relevante Methoden: `GetOrRunAsync`, `CancelActiveProbe`, `CancelActiveProbeAndWaitAsync`, `ComputeInputKey`.

## MCP-Client-Simulation des Fake-Devin (`Softwareschmiede.AcpTestServer`)
Datei: `src/Softwareschmiede.AcpTestServer/Program.cs` (870 Zeilen)

| Funktion | Kurzbeschreibung |
|----------|------------------|
| `LoadMcpConfiguration` (implizit, Zeilen ~300–323) | Liest `mcp_config.json` aus dem isolierten `APPDATA/devin`, expandiert Environment-Referenzen im Authorization-Header (`ExpandEnvironmentReferences`) |
| `McpPostAsync` (Zeilen 326–345) | POST mit `Authorization` und `MCP-Protocol-Version: 2026-07-28` an den Kontrollserver |
| `McpEnsureConnectedAsync` (Zeilen 350–368) | Sendet `initialize` (protocolVersion `2026-07-28`) → `notifications/initialized` → **`tools/list`** — **niemals `server/discover`** |
| `McpCallToolAsync` (Zeilen 370–379) | `McpEnsureConnectedAsync` + `tools/call` mit leeren Argumenten |

Zentrale Feststellung: Die Simulation bildet ausschließlich das Legacy-Verhalten (`initialize` + `tools/list`) ab. Es gibt kein Behavior-Feld (z. B. `discover`-Modus), das eine moderne, `tools/list`-lose CLI nachbilden würde — genau deshalb kann der bestehende Positivtest den Fehler aus Issue #581 nicht reproduzieren.
