# Bestandsaufnahme – Sofortiges Leeren der Prompt-Eingabe (Schritt 2)

Stand: Branch `task/issue-560-ea42971b45b640808698af9d9df5dad0-korrekturen-stabile-aktivitaet-schritt-2-prompt-leerung`, Basis `task/issue-560-…-korrekturen-stabile-aktivitaet` (inkl. Schritt 1 und Commit `34d5cf9b`).

Die projektweite Bestandsaufnahme der Prompt-Wege liegt unter `docs/projects/task/issue-560-ea42971b45b640808698af9d9df5dad0-korrekturen-stabile-aktivitaet/inventory/prompt-pfade.md` und wurde für diesen Schritt verifiziert und aktualisiert. Detaildokumente:

- [inventory/vertrag-und-implementierungen.md](inventory/vertrag-und-implementierungen.md) — Verträge, Implementierungen, interner Ablauf von `AcpSession.SendPromptAsync` und `AcpJsonRpcConnection`
- [inventory/aufrufschichten.md](inventory/aufrufschichten.md) — alle fünf fachlichen Aufrufschichten und ihr heutiges await-Ende
- [inventory/tests-und-testserver.md](inventory/tests-und-testserver.md) — Testinfrastruktur, `FakeAcpAgent`, `ReplayableFakeAcpSession`, `Softwareschmiede.AcpTestServer`, betroffene Testbestände

## Kernfakten

1. **Kein getrenntes Übergabesignal:** `AcpSession.SendPromptAsync` (`src/Softwareschmiede/Infrastructure/Acp/AcpSession.cs` Z. 160–228) awaitet `_connection.SendRequestAsync("session/prompt", …)`; dieser await endet erst mit der korrelierten JSON-RPC-Response nach dem kompletten Turn (`stopReason`). Der erfolgreiche Transport-Schreibvorgang (`WriteMessageAsync` unter `_writeLock` in `AcpJsonRpcConnection` Z. 96–99/288–297) ist nach außen nicht separat beobachtbar.
2. **UI leert erst am Turn-Ende:** `AcpSessionViewModel.SendPromptAsync` (`src/Softwareschmiede.App/ViewModels/AcpSessionViewModel.cs` Z. 194–212) awaitet den vollen Turn und leert `PromptInput` erst danach (Z. 204); bei Exception bleibt der Text erhalten und `ErrorMessage` wird gesetzt (Z. 206–211).
3. **Keine Überlappungssicherung:** `AcpSession` prüft nicht, ob bereits ein Turn läuft. `_turnInFlight` (Z. 26) wird gesetzt, aber nicht als Zulassungssperre ausgewertet. `_pendingUserEcho` ist ein Einzelfeld (Z. 24); parallele `session/prompt`-Requests würden Echo und Pending-Interaction-Verwaltung korruptieren. Im ACP-Modus laufen manueller UI-Pfad, Promptvorlage und Orchestrierungs-`send_prompt` **nicht** durch `ScmTaskCoordinator` — Überlappung ist heute real möglich.
4. **`ct`-Abbruch bricht nur das Warten:** In `AcpJsonRpcConnection.SendRequestAsync` (Z. 63–89) wird bei Abbruch die korrelierte `TaskCompletionSource` gecancelt — der bereits geschriebene Request bleibt beim Agenten wirksam. Der in-flight-Zustand darf daher nicht an den caller-seitigen await gebunden sein.
5. **Konsolenpfad endet bereits am Übergabepunkt:** `PseudoConsoleSession.WritePromptAsync` (Z. 516–545) endet nach dem Schreiben der Prompt- plus Submit-Bytes in den ConPTY-Eingabestrom. `TerminalReplaySession.WritePromptAsync` (Z. 328) ist ein No-op.
6. **Orchestrierungs-`delivered` ist turn-gekoppelt:** `OrchestrationMcpToolService.SendPromptAsync` (Z. 920–965) meldet `state="delivered"`/`sent=true` erst nach dem await von `OrchestrationExecutionGateway.SendPromptAsync` (`src/Softwareschmiede/Application/Services/IOrchestrationExecutionGateway.cs` Z. 78–90), der im ACP-Modus erst am Turn-Ende endet.
7. **Zeitsteuerung würde doppelt zustellen:** `PromptScheduleDispatchService.SendPromptAsync` (Z. 421–460) wertet **jeden** Fehler — auch einen Turn-internen nach erfolgreicher Übergabe — als Nichtzustellung; der Plan bliebe erhalten und würde erneut zugestellt.
8. **SCM-Adapter haben eigene Vorprüfungen:** `ScmAcpPromptSessionAdapter.WritePromptAsync` (Z. 252–266) und `ScmPromptSessionAdapter.WritePromptAsync` (Z. 292–302) werfen `InvalidOperationException` vor dem Schreiben, wenn Bereitschaft/Kanalzugriff nicht gegeben sind — ein bestehender „Übergabe gar nicht versucht"-Pfad. Bereitschaftsauswertung über `RuntimeStatus`/`PendingInteraction` (`EvaluateReadyStatus`, Z. 268–284).
9. **Testserver-Szenario vorhanden:** `Softwareschmiede.AcpTestServer` (Program.cs Z. 291–292) verzögert bei `ACP_TEST_BUSY:`-Prompts die Antwort um 2,5 s. Der Server verarbeitet NDJSON streng sequenziell in einer Schleife — ein zweiter `session/prompt`-Request würde erst nach dem ersten Turn gelesen. Es gibt **keine** serverseitige Beobachtbarkeit empfangener Prompts (kein Zähler/Log).
10. **E2E-Infrastruktur vorhanden:** `E2E_AcpSessionMode` (konsolidiert, 313 Z.) nutzt den Testserver als Devin-Executable, inkl. `ACP_TEST_BUSY:`-Strecke (Strg+Enter-Nachweis), `CaptureEvidence`-Screenshots und `CaptureEvidence`-Auswertung. `TaskDetailView` bietet `SendAcpPrompt`, `SendAcpPromptWithCtrlEnter`, `WaitForAcpWorkingIndicator` u. a.
11. **Test-Fakes:** `FakeAcpAgent` (`src/Softwareschmiede.Tests/Helpers/FakeAcpAgent.cs`) ist ein streambasiertes In-Memory-Gegenstück für echte `AcpSession`+`AcpJsonRpcConnection`-Tests; `ReplayableFakeAcpSession` (privat in `AcpSessionViewModelTests.cs` Z. 301–360) implementiert `IAcpSession` minimal mit skriptierbarem Eventlog.
12. **Signatur-Ripple:** `ICliSession.WritePromptAsync`/`IAcpSession.SendPromptAsync` werden von vielen Implementierungen und Test-Fakes/Mocks bedient — eine Vertragsänderung erfordert die Migration sämtlicher Implementierungen (`AcpSession`, `PseudoConsoleSession`, `ScmCoordinatedTerminalSession`, `TerminalReplaySession`, `ScmE2ETerminalSessionFactory`-Hülle, diverse Test-Fakes) und aller Aufrufstellen in Produktionscode und Tests.

## Querschnittsliste (repoweite Verwendungsstellen des Prompt-Vertrags)

Produktive Aufrufstellen von `WritePromptAsync`/`SendPromptAsync`:

| Stelle | Datei:Zeile | Schicht |
|---|---|---|
| `AcpSessionViewModel.SendPromptAsync` | `src/Softwareschmiede.App/ViewModels/AcpSessionViewModel.cs:203` | UI (manuell) |
| `TaskDetailViewModel.SelectPromptTemplateAsync` | `src/Softwareschmiede.App/ViewModels/TaskDetailViewModel.cs:962` | Promptvorlage |
| `PromptScheduleDispatchService.SendPromptAsync` | `src/Softwareschmiede/Application/Services/PromptScheduleDispatchService.cs:434` | Zeitsteuerung |
| `ScmAcpPromptSessionAdapter` (Probe + Fachprompt) | `src/Softwareschmiede/Application/Services/ScmAcpPromptSessionAdapter.cs:227,265` | SCM-Adapter (ACP) |
| `ScmPromptSessionAdapter` (Probe + Fachprompt) | `src/Softwareschmiede/Application/Services/ScmPromptSessionAdapter.cs:255,301` | SCM-Adapter (Konsole) |
| `OrchestrationExecutionGateway.SendPromptAsync` | `src/Softwareschmiede/Application/Services/IOrchestrationExecutionGateway.cs:84` | Smarte Orchestrierung |

Implementierungen des Vertrags: `AcpSession`, `PseudoConsoleSession` (über `ITerminalSession : ICliSession`), `ScmCoordinatedTerminalSession`, `TerminalReplaySession`, `ScmE2ETerminalSessionFactory` (Testhülle in der App), plus Test-Fakes (`ReplayableFakeAcpSession` und ggf. Moq-Setups in `OrchestrationMcpToolServiceTests`, `PromptScheduleDispatchServiceTests`, `ScmAcpPromptSessionAdapterTests`, `AiExecutionServiceAcpTests`, `TaskDetailViewModelTests`, `ScmDispatchFixture`).

## Risiken und offene technische Fragen (keine fachlichen)

- Unbeobachtete Task-Exceptions: Wenn niemand das Turn-Ergebnis awaitet und der Turn fehlschlägt, muss die Fehlerbehandlung so gestaltet sein, dass keine `UnobservedTaskException`-Probleme entstehen und die Session-interne Zustandsräumung (`_turnInFlight`, Pending-Interactions, Status) in jedem Fall läuft.
- Der in-flight-Zustand muss intern unabhängig vom caller-seitigen await bis zur korrelierten Response bzw. Verbindungsende gehalten werden — die heutige Ein-await-Struktur von `SendPromptAsync` ist dafür aufzutrennen.
- Der sequenzielle Testserver kann einen zweiten Prompt nicht während des Busy-Turns verarbeiten; der Nachweis „kein zweiter Request" braucht eine serverseitige Beobachtbarkeit (z. B. Prompt-Logdatei über Env-Variable).
