# Datenmodell

## `OrchestrationMcpRequestObservation`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationMcpTestServer.cs` (Zeilen 8–19)

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `Method` | `string` | JSON-RPC-Methode des beobachteten Requests (`initialize`, `server/discover`, `tools/list`, `tools/call`, `notifications/*`, …) |
| `ToolName` | `string?` | Werkzeugname, nur bei `tools/call` aus `params.name` |
| `AuthorizationMatchesExpected` | `bool` | Exakter Ordinal-Vergleich des `Authorization`-Headers mit dem erwarteten Bearer-Token |
| `HasModernProtocolVersionHeader` | `bool` | `MCP-Protocol-Version`-Header == `2026-07-28`; wird aufgezeichnet, aber im Certifier derzeit nicht ausgewertet |
| `TimestampUtc` | `DateTimeOffset` | Beobachtungszeitpunkt |
| `ToolArguments` | `string?` | Rohe Argumente bei `tools/call` (`params.arguments` als JSON-Text) |
| `AdvertisedToolNames` | `IReadOnlyList<string>?` | **Nur bei autorisiertem `tools/list`** die in dieser Antwort übertragenen Werkzeugnamen; sonst `null` — bei `server/discover` niemals gesetzt |

## `DevinOrchestrationCertificationOptions`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationCertifier.cs` (Zeilen 9–50)

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `ExecutablePath` | `string?` | Optionaler expliziter Pfad zur nativen `devin.exe` |
| `SessionRoot` | `string?` | Vorgegebener Probe-Root (Standard: eindeutiges Temporärverzeichnis) |
| `TotalBudget` | `TimeSpan` | Hartes Gesamtbudget der Aktivierungsprobe (Standard 180 s) |
| `ReleaseTotalBudget` | `TimeSpan` | Gesamtbudget der Freigabeprobe (Standard 10 min) |
| `PromptTimeout` | `TimeSpan` | Maximale Dauer eines einzelnen Probe-Modellturns (Standard 90 s) |
| `NativeExecutableStepTimeout` | `TimeSpan` | Schritt-Timeout der Executable-Auflösung (10 s) |
| `CredentialStepTimeout` | `TimeSpan` | Schritt-Timeout der Credential-Prüfung (5 s) |
| `KeepProbeRoot` | `bool` | Probe-Root zur Diagnose behalten |
| `ForceFailedCheck` | `bool` | Erzwingt einen fehlgeschlagenen Prüfpunkt (fail-closed-Verhaltensprüfung) |
| `CredentialProvider` | `DevinCredentialProvider?` | intern, injizierbar (nur Tests) |
| `InventoryScanner` | `DevinUserToolingInventoryScanner?` | intern, injizierbar (nur Tests) |
| `Resolver` | `DevinNativeExecutableResolver?` | intern, injizierbar (nur Tests) |
| `ServerToolNamesOverride` | `IReadOnlyList<string>?` | intern, simulierte serverseitige `tools/list`-Werkzeugmenge des Kontrollservers (nur Tests) — Grundlage der bestehenden Divergenz-Fehlfalltests |

## `DevinNativeExecutableResolution`
Datei: `src/Softwareschmiede/Infrastructure/Orchestration/DevinNativeExecutableResolver.cs` (Zeile 5)

| Eigenschaft | Typ | Beschreibung / Zweck |
|-------------|-----|----------------------|
| `NativePath` | `string` | Aufgelöster Pfad der nativen `devin.exe` |
| `Source` | `string` | Auflösungsquelle (`expliziter Parameter`, Einstellungsschlüssel, `SOFTWARESCHMIEDE_DEVIN_EXE`, `PATH`) |
| `RejectedCandidates` | `IReadOnlyList<string>` | Verworfene Shim-/unbrauchbare Kandidaten |

Hinweis: `OrchestrationCertificationReport`/`OrchestrationCertificationCheck` liegen in `OrchestrationModels.cs` und sind der Reportvertrag aller Prüfpunkte (Id/Passed/Detail); sie werden durch die Anforderung nicht verändert, sondern nur konsumiert.
