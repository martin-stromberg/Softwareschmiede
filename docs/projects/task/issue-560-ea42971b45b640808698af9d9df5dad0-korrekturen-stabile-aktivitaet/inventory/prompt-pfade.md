# Detail: Prompt-Wege — welcher Aufruf heute wann endet, und wo technische Proben fließen

## 1. Verträge

- `ICliSession.WritePromptAsync(string, CancellationToken)` — `src/Softwareschmiede/Infrastructure/ICliSession.cs` Z. 27–29: „Übermittelt einen Prompt an die CLI der Session (modusabhängig: Tasten-Simulation im Konsolen-Modus, `session/prompt` im ACP-Modus)". Gemeinsamer Vertrag von Session-Verwaltung, Statusabbildung und Prompt-Zustellung.
- `IAcpSession.SendPromptAsync(string, CancellationToken)` — `src/Softwareschmiede/Infrastructure/Acp/IAcpSession.cs` Z. 29–30: „Sendet einen Benutzerprompt als `session/prompt`-Request". `IAcpSession : ICliSession`; `AcpSession` implementiert `WritePromptAsync` als reine Weiterleitung an `SendPromptAsync` (AcpSession.cs Z. 157).

## 2. ACP-Pfad — Ende des Aufrufs = Turn-Ende

`src/Softwareschmiede/Infrastructure/Acp/AcpSession.cs`, `SendPromptAsync` (Z. 160–228):

1. Validierung, `_turnInFlight = true`, RuntimeStatus → `Running` (Z. 165–172). **Keine Prüfung, ob bereits ein Turn läuft.**
2. Lokales Echo: `_pendingUserEcho = prompt`, `AppendEvent(UserMessage)` — der Prompt erscheint **vor** der technischen Übergabe im eigenen Eventlog (Z. 175–187). Agenten-Echos werden per Präfix-Abgleich (`TryConsumeUserEcho`) verschluckt.
3. `await _connection.SendRequestAsync("session/prompt", …)` (Z. 189–192) — **dieser await endet erst mit der korrelierten JSON-RPC-Response des Agenten**, die bei ACP erst nach dem kompletten Turn inkl. `stopReason` gesendet wird. Erst dann `promptResponseReceived = true` und ein `Notice`-Event mit übersetzter `stopReason` (Z. 193–202).
4. `finally`: `_turnInFlight = false`, veraltete Pending-Permissions werden mit Turn-Ende abgeräumt, RuntimeStatus → `WaitingForInput` (Z. 204–227).

`src/Softwareschmiede/Infrastructure/Acp/AcpJsonRpcConnection.cs`:

- `SendRequestAsync` (Z. 63–89): vergibt fortlaufende Id, registriert `TaskCompletionSource` in `_pendingRequests`, schreibt den Frame via `WriteMessageAsync` und `await`et danach die korrelierte Antwort. **Das erfolgreiche Schreiben des Frames ist nach außen nicht separat beobachtbar** — intern ist es der Punkt hinter `await WriteMessageAsync(...)` (Z. 73–80), transportseitig serialisiert durch `_writeLock` (`SemaphoreSlim(1,1)`, Z. 29/288–297) auf den Prozess-stdin-Stream.
- Ein `ct`-Abbruch während des Wartens bricht nur das Warten (`TrySetCanceled`), der Request bleibt beim Agenten wirksam — relevant für die fachliche Grenze „erfolgreich übergebener Prompt zählt auch bei später fehlschlagendem/abgebrochenem Turn".
- Bei Verbindungsende werden alle ausstehenden Requests mit `AcpJsonRpcException` abgebrochen (Z. 136–137).

**Konsequenz (Fakt):** Kein Aufrufer von `SendPromptAsync`/`WritePromptAsync` kann heute „erfolgreiche Übergabe" von „Turn abgeschlossen" unterscheiden. Alle Aufrufschichten (UI-Leerung, Zeitsteuerung, SCM-Zustellstatus, Orchestrierungs-`delivered`-Meldung) hängen faktisch am Turn-Ende.

## 3. Konsolen-Pfad

`src/Softwareschmiede/Infrastructure/Terminal/PseudoConsoleSession.cs`, `WritePromptAsync` (Z. 516–545):

- Tastatur-Simulation: Prompt-Text wird in UTF-8-`WriteInputAsync`-Chunks geschrieben (Z. 522/533), danach — zeitverzögert, „Zwei-Batch-Submit" (Kommentar Z. 606) — die Submit-Bytes (`\r`, Z. 539). Der Aufruf endet, sobald die Bytes in den ConPTY-Eingabestrom geschrieben sind — **nicht** wenn die CLI den Prompt verarbeitet hat. Für den Konsolenpfad ist „erfolgreiche Übergabe" damit bereits heute ein früher, technisch greifbarer Punkt (Ende des Schreibens), ohne dass es ein explizites Annahmesignal gibt.
- `ScmCoordinatedTerminalSession` (`src/Softwareschmiede/Infrastructure/Terminal/ScmCoordinatedTerminalSession.cs`, komplett gelesen, 46 Z.): interne Hülle, die **alle** `WriteInputAsync`/`WritePromptAsync` — auch manuelle — in `ScmTaskCoordinator.Shared.RunAsync(taskId, …)` serialisiert und `InputStarted` auslöst.

## 4. Aufrufer-Schichten im Überblick

| Aufrufer | Fundstelle | Pfad | Ende des awaits heute |
|---|---|---|---|
| Manueller UI-Prompt (ACP) | `AcpSessionViewModel.SendPromptAsync`, AcpSessionViewModel.cs Z. 194–212 | `IAcpSession.SendPromptAsync` | Turn-Ende (`stopReason`-Response); danach erst `PromptInput = string.Empty` (Z. 204); bei Exception Textwiederherstellung durch Nicht-Leeren + `ErrorMessage` (Z. 206–211) |
| Promptvorlage | `TaskDetailViewModel.SelectPromptTemplateAsync`, TaskDetailViewModel.cs Z. 962 | `session.WritePromptAsync` via `_aiService.GetCliSession` | Konsole: nach Tastatur-Submit; ACP: Turn-Ende |
| Zeitgesteuerte Prompts (Timer/Sofort/Redelivery) | `PromptScheduleDispatchService.SendPromptAsync`, Z. 421–460 | `session.WritePromptAsync(promptText, CancellationToken.None)` | voller Turn; **jeder** Fehler (auch Turn-intern) ⇒ `false` ⇒ „wartet auf nächste Session" und ggf. persistierter Plan — eine erfolgreiche Übergabe mit später fehlschlagendem Turn würde heute zu einer **Doppelzustellung** führen |
| SCM-Ereignis-Folgeprompts (generisch) | `ScmEventOrchestrator` Z. ~435 | `adapter.WritePromptAsync(attempt.Prompt, ct)` | Turn-Ende; bei Ausnahme Status `ZustellungUngewiss` („Schreibversuch wurde begonnen, konnte aber nicht sicher bestätigt werden. Keine automatische Wiederholung.") — der Unsicherheitsstatus existiert bereits und adressiert genau die Übergabe/Turn-Unschärfe |
| Issue-Aufbereitungs-Analyse-Prompt | `ScmEventOrchestrator` Z. ~932 | gleicher Adapterpfad | wie oben; bei Erfolg zusätzlich `task.Kind = WorkItemKind.Instruction` |
| Smarte Orchestrierung: MCP-`send_prompt` (neu seit Issue #549 / `d7a09505`) | `OrchestrationMcpToolService.SendPromptAsync` Z. 920–965 → `OrchestrationExecutionGateway.SendPromptAsync` (`IOrchestrationExecutionGateway.cs`) | `session.WritePromptAsync(promptText, ct)` via `aiExecution.GetCliSession(workItemId)` — **ohne** SCM-Adapter | Konsole: nach Tastatur-Submit; ACP: Turn-Ende. Erst dann `state=delivered`, `sent=true` (Z. 964); `false` bei fehlender Session/`ObjectDisposedException` ⇒ `INTERNAL_ERROR` (Z. 959–962) |

### 4.1 Smarte Orchestrierung — neuer fachlicher Promptweg `send_prompt` (Stand `d7a09505`)

`src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs`, `SendPromptAsync` (Z. 920–965; Werkzeug-Dispatch `"send_prompt"` Z. 534):

1. Projekt-Pause (`CheckPauseAsync`) und Aufgaben-Pause (`IsWorkItemPaused`) werden geprüft; Größenlimit 64 KiB UTF-8 (`PAYLOAD_TOO_LARGE`, Z. 928–931); Aufgabe muss zum Orchestrierungsprojekt gehören (`FindWorkItemInProjectAsync`, Z. 933).
2. Ohne laufende CLI-Session: `NOT_RUNNING` (Z. 946–950).
3. **Verbindliche Confirmations-Sicherheitsschranke:** ohne `confirm: true` wird nicht gesendet, sondern eine einmalige Bestätigung angefordert (`CreateConfirmationRequiredAsync`, Z. 952–957).
4. Versand über `execution.SendPromptAsync(workItem.Id, promptText, ct)` (Z. 959) — das ist `IOrchestrationExecutionGateway.SendPromptAsync`.

Produktivadapter `OrchestrationExecutionGateway` (`src/Softwareschmiede/Application/Services/IOrchestrationExecutionGateway.cs`, Schnittstelle und Implementierung in derselben Datei):

- `SendPromptAsync` holt die Session über `aiExecution.GetCliSession(workItemId)` — dieselbe zentrale Nachschlagestelle wie die Promptvorlage — und ruft `session.WritePromptAsync(promptText, ct)`. Rückgabe `false` bei fehlender Session oder `ObjectDisposedException` (→ MCP-Fehler `INTERNAL_ERROR`, retryable).
- **Sichtbarkeit (Fakt):** Der Prompt durchläuft denselben `ICliSession.WritePromptAsync`-Vertrag wie alle anderen fachlichen Prompts. Im ACP-Modus leitet `AcpSession.WritePromptAsync` an `SendPromptAsync` weiter (AcpSession.cs Z. 157) — mit lokalem `UserMessage`-Echo im Eventlog erscheint der Prompt damit in der sichtbaren Aufgabenkonversation; im Konsolenmodus ist er als Tastatur-Simulation im sichtbaren Terminal.
- **Übergabe/Turn-Unschärfe gilt unverändert:** Da der await im ACP-Fall erst am Turn-Ende endet, wird `state=delivered`/`sent=true` faktisch erst nach dem kompletten Turn gemeldet — „delivered" ist heute kein reines Übergabesignal.
- **Keine SCM-Adapter-Beteiligung:** Der Pfad umgeht `IScmPromptSessionAdapter` mit dessen Bereitschafts-/Kanalzugriffs-Gating. Im Konsolenmodus ist die Eingabe dennoch über die `ScmCoordinatedTerminalSession`-Hülle (alle `WriteInputAsync`/`WritePromptAsync`) in `ScmTaskCoordinator` serialisiert; im ACP-Modus gibt es keine solche Serialisierung — wie beim manuellen UI-Pfad.

## 5. Adapter und deren Gating

`IScmPromptSessionAdapter`-Implementierungen (erzeugt in `AiExecutionService` Z. 404 Konsole / Z. 595 ACP; abrufbar via `GetScmPromptSession`, Z. 788):

- `ScmPromptSessionAdapter.WritePromptAsync` (Z. 292–302): serialisiert über `ScmTaskCoordinator`; verwirft Prompts mit Steuerzeichen; prüft `CheckExchangeAccessAsync` (Datei-Antwortkanal) und `ReadyStatus == Ready`; sonst `InvalidOperationException` **vor** dem Schreiben — ein klarer „Übergabe gar nicht versucht"-Pfad.
- `ScmAcpPromptSessionAdapter.WritePromptAsync` (Z. 252–266): analog; mehrzeilige Prompts erlaubt (ACP transportiert JSON-Strings); Bereitschaft aus `RuntimeStatus`/`PendingInteraction` ausgewertet (`EvaluateReadyStatus`, Z. 268–284); setzt vor dem Schreiben `Ready = Busy`.

## 6. Technische Zugriffsproben — wo sie gesendet werden

In **beiden** Adaptern identisch konzipiert (`ScmPromptSessionAdapter` Z. 72–93/211–255 bzw. `ScmAcpPromptSessionAdapter` Z. 13–23/185–227):

- Zweck: Nachweis, dass die CLI den dateibasierten SCM-Antwortkanal tatsächlich nutzen kann (Dateitool-Zugriff), bevor fachliche Ereignisse zugestellt werden.
- `SendAccessProbeAsync` (Z. 250–255 / 224–227) sendet `ScmEventExchangeProtocol.BuildAccessProbePrompt(_accessProbe!, _sessionName)` **über denselben `_session.WritePromptAsync`-Kanal** wie Fachprompts. Kommentar Z. 250: „der Probe-Prompt enthält niemals Ereignisinhalte".
- Wiederholungslogik: `AccessProbeResendDelay = 60 s`, `AccessProbeMaxSends = 3`; danach wird die CLI-Sitzung als unsicher behandelt (Neustart-Empfehlung im Reason-Text, Z. 236–238 / 209–211).
- Weitere technische Nicht-Aktivitäten auf demselben Kanal: `session/load` (Reattach beim Start, AcpSession), `session/cancel` (`CancelTurnAsync` → Notification, Z. 231–232), Permission-Antworten (`RespondToInteractionAsync`, Z. 234–274 — gehen als JSON-RPC-**Responses**, nicht als `session/prompt`, und sind damit vom Prompt-Pfad strukturell getrennt).

**Zentraler Befund:** Wer den Aktivitätszeitstempel an `WritePromptAsync`/`SendPromptAsync` direkt hängt, erfasst zwangsläufig auch Zugriffsproben. Die Unterscheidung fachlich/technisch existiert heute ausschließlich auf Aufruferseite (Adapter-intern bekannt), nicht im Session-Vertrag.

## 7. Serialisierungs- und Koordinationslandschaft

- `ScmTaskCoordinator.Shared.RunAsync(taskId, …)` — pro-Aufgabe-Serialisierung für SCM- und manuelle Terminal-Eingaben (Konsolenpfad, durch die Hülle für **alle** Eingaben) sowie für Adapter-Prompts beider Modi.
- **Ausnahme:** Der manuelle ACP-UI-Pfad (`AcpSessionViewModel`), die Promptvorlage (`TaskDetailViewModel`) und seit `d7a09505` auch der Orchestrierungs-MCP-`send_prompt` (`OrchestrationExecutionGateway` via `GetCliSession`) laufen im ACP-Modus **nicht** durch `ScmTaskCoordinator` — ein manueller UI-Prompt, ein Orchestrierungs-Prompt und ein gleichzeitig zugestellter SCM-Prompt können sich also heute in derselben ACP-Session überlappen. (Im Konsolenmodus sind alle diese Wege über die `ScmCoordinatedTerminalSession`-Hülle zwangsläufig koordiniert.)
- `AcpSession`-Interna: `_sync`-Lock für Zustand, `_writeLock` in der Verbindung für Transportframes. Parallel geschriebene `session/prompt`-Requests wären transportseitig zwar korreliert, aber `_pendingUserEcho` (ein einzelnes Feld) und die Pending-Interaction-Verwaltung sind nicht überlappungsfest ausgelegt.

## 8. Retry-/Korrekturpfade

- SCM-Exchange persistiert je Zustellversuch `DeliveryAttemptId`, `CliRunId`, `ExchangePath`, `Attempts`, `ExchangeCorrectionCount`, `ExchangeErrorJson` (vgl. Orchestrator-Zustellblöcke und Migration `20261201043847_AddScmEventResponseCorrection`) — fehlerhafte Agentenantworten erzeugen Korrektur-Folgeprompts über denselben Adapterpfad.
- `PromptScheduleDispatchService`: Redelivery nach Session-Start (Z. 328) und Sofortversand (Z. 384) teilen denselben `SendPromptAsync`-Kern; `PromptSent`-Event (Z. 46) existiert bereits als Benachrichtigung „zeitgesteuerter Prompt erfolgreich versendet" — **allerdings erst nach dem vollen Turn**, aktuell u. a. von `TaskDetailViewModel` beobachtet.
