# Detail: Verträge und Implementierungen der Prompt-Übergabe

## Verträge (Ist)

- `ICliSession.WritePromptAsync(string, CancellationToken) : Task` — `src/Softwareschmiede/Infrastructure/ICliSession.cs` Z. 27–31. Gemeinsamer Vertrag beider Hosting-Modi.
- `IAcpSession.SendPromptAsync(string, CancellationToken) : Task` — `src/Softwareschmiede/Infrastructure/Acp/IAcpSession.cs` Z. 29–30. `IAcpSession : ICliSession`; `AcpSession.WritePromptAsync` leitet 1:1 an `SendPromptAsync` weiter (`AcpSession.cs` Z. 157).

## `AcpSession.SendPromptAsync` — interner Ablauf (Ist, Z. 160–228)

1. Validierung (leerer Prompt → `ArgumentException`; disposed → `ObjectDisposedException`).
2. `_turnInFlight = true` + RuntimeStatus `Running` — **ohne Prüfung, ob bereits ein Turn läuft** (Z. 165–172).
3. Lokales Echo: `_pendingUserEcho = prompt` (Einzel-Feld!) + `AppendEvent(UserMessage)` (Z. 175–187), **bevor** irgendein Transportbyte geschrieben wurde.
4. `await _connection.SendRequestAsync("session/prompt", …)` — endet erst mit der korrelierten Response nach Turn-Ende (`stopReason`), dann `Notice`-Event mit übersetzter Stop-Reason (Z. 189–202).
5. `finally`: `_turnInFlight = false`, veraltete Pending-Permissions abräumen (nur wenn Response empfangen), RuntimeStatus `WaitingForInput` (Z. 204–227).

Weitere relevante Interna:

- `RespondToInteractionAsync` (Z. 234–274) wertet `_turnInFlight` für die Statusabbildung nach Permission-Antwort aus (Z. 258–260).
- `CancelTurnAsync` sendet `session/cancel` als Notification (Z. 231–232).
- Verbindungsende bricht alle ausstehenden Requests mit `AcpJsonRpcException` ab (`AcpJsonRpcConnection` Z. 136–137).

## `AcpJsonRpcConnection` (Ist)

- `SendRequestAsync` (Z. 63–89): vergibt Id, registriert TCS in `_pendingRequests`, schreibt Frame via `WriteMessageAsync` (unter `_writeLock`, `SemaphoreSlim(1,1)`), awaitet danach die korrelierte Antwort. `ct.Register(() => completion.TrySetCanceled(ct))` — Abbruch bricht nur das Warten, der Request bleibt beim Agenten wirksam.
- Der erfolgreiche Schreibvorgang ist intern der Punkt hinter `await WriteMessageAsync(...)` (Z. 73–80) — nach außen nicht beobachtbar.
- `SendNotificationAsync` für Notifications ohne Antwort.
- Interne Erweiterbarkeit: Die Write-Phase und das Antwort-Warten sind im Code bereits nacheinander separierbar; eine Aufspaltung in „Request schreiben (mit ct)" und „korrelierte Antwort abwarten (ohne caller-ct)" ist ohne Protokolländerung möglich.

## Implementierungen von `ICliSession.WritePromptAsync`

| Implementierung | Datei | Verhalten heute |
|---|---|---|
| `AcpSession` | `src/Softwareschmiede/Infrastructure/Acp/AcpSession.cs:157` | Weiterleitung an `SendPromptAsync`; await = Turn-Ende |
| `PseudoConsoleSession` | `src/Softwareschmiede/Infrastructure/Terminal/PseudoConsoleSession.cs:516` | Tastatur-Simulation inkl. Submit-Bytes; await endet nach dem Schreiben (= Übergabepunkt) |
| `ScmCoordinatedTerminalSession` | `src/Softwareschmiede/Infrastructure/Terminal/ScmCoordinatedTerminalSession.cs:32` | Hülle: serialisiert über `ScmTaskCoordinator.Shared.RunAsync`, feuert `InputStarted` |
| `TerminalReplaySession` | `src/Softwareschmiede/Infrastructure/Terminal/TerminalReplaySession.cs:328` | No-op (`Task.CompletedTask`) |
| `ScmE2ETerminalSessionFactory`-Hülle | `src/Softwareschmiede.App/Services/Testing/ScmE2ETerminalSessionFactory.cs:33` | delegiert an inner |

## UI-Seite (Ist)

`AcpSessionViewModel` (`src/Softwareschmiede.App/ViewModels/AcpSessionViewModel.cs`):

- `SendPromptAsync` (Z. 194–212): trimmt `PromptInput`, awaitet `_session.SendPromptAsync` vollständig, leert erst danach `PromptInput` (Z. 204); Exception → `ErrorMessage`, Text bleibt erhalten.
- `IsAgentWorking` wird aus `RuntimeStatusChanged` (`Running`) abgeleitet (Z. 240–241); während einer Permission ist der Status `WaitingForInput` — `IsAgentWorking` ist dann `false`, obwohl der Turn noch läuft. Für eine frühe Busy-Rückmeldung reicht dieser Indikator allein daher nicht; auch `PendingInteraction` gehört zum selben laufenden Turn.
- `CanSendPrompt` (Z. 178) prüft nur Textvorhandensein und Eingabefähigkeit — keine Busy-Logik.
