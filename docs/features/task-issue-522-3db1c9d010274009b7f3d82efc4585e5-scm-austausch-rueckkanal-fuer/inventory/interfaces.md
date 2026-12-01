# Bestandsaufnahme: Interfaces

Die Anforderung erfordert keine Interface-Änderung. Dokumentiert sind die Contracts, die den bestehenden Kanal begrenzen bzw. die der Abgleich nutzt.

## `IScmPromptSessionAdapter`
Datei: `src/Softwareschmiede/Application/Services/ScmPromptSessionAdapter.cs` (Zeile 24)

Rungebundene CLI-Sitzung; liefert die Kanalkorrelation (`CliRunId`, `WorkingDirectory`) und die Kanalprobe.

| Methode / Eigenschaft | Parameter | Rückgabewert | Zweck |
|----------------------|-----------|--------------|-------|
| `CliRunId` | — | `Guid` | Lauf-ID des tatsächlichen Prozessstarts; `cliRunId` im Versuchspfad und allen Kanaldateien. |
| `WorkingDirectory` | — | `string` | Schreibwurzel der CLI; Elternpfad von `.softwareschmiede-scm-exchange`. |
| `PluginPrefix`, `Session`, `IsAlive`, `IsBusy`, `CliRecognition` | — | `string` / `ITerminalSession` / `bool` / `ScmCliRecognition` | Sitzungsidentität und -zustand (u. a. `FlagCorrelationLossIfSessionProblem`). |
| `ReadyStatus`, `ReadySinceUtc`, `ReadyStatusChanged` | — | `ScmPromptReadyStatus` / `DateTimeOffset?` / `event` | Eingabebereitschaft + Stabilisierungsfrist (`DeliveryStabilityPeriod`). |
| `WaitForInputReadyAsync` | `ct` | `Task<ScmPromptReadyStatus>` | Warten auf echtes Promptsignal vor Zustellung. |
| `CheckExchangeAccessAsync` | `exchangePath`, `ct`, `sessionName` | `Task<ScmExchangeAccess>` | Startvertrags-/Dateitool-Probe des Antwortkanals; liefert `RestrictedWriteSids`. |
| `ConfirmReady` | `runId` | `bool` | Einmalige explizite Laufbestätigung. |
| `WritePromptAsync` | `prompt`, `ct` | `Task` | Schreibt den von `BuildPrompt` erzeugten JSON-Prompt in die CLI. |

## `IScmEventResponder`
Datei: `src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/IScmEventResponder.cs` (Zeile 10)

Remote-Seite des SCM-Plugins; wird im Abgleich ausschließlich für Outbox-Ausführung und Hostaktionen genutzt. **Der neue Rückkanal ist explizit NICHT remote — dieser Contract bleibt unberührt.**

| Methode | Parameter | Rückgabewert | Zweck |
|---------|-----------|--------------|-------|
| `ReconcileResponseAsync` | `request`, `ct` | `Task<ScmResponseResult?>` | Remote-Abgleich vor dem Schreiben (`null` = sicher nicht gefunden). |
| `ExecuteResponseAsync` | `request`, `ct` | `Task<ScmResponseResult>` | Remoteaktion ausführen; ungewisser Ausgang über `OutcomeUncertain`. |
