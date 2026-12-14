# Detailbestandsaufnahme: ACP-Prompt-Lebenszyklus

## Vertragsebene

- `ICliSession.WritePromptAsync` ist der modusübergreifende Zustellvertrag. Seine Dokumentation beschreibt die Übermittlung eines Prompts an die CLI, nicht das Abwarten der fachlichen Bearbeitung.
- Im Terminalmodus ist `WritePromptAsync` eine kurze Tastatur-/Eingabeübertragung und kehrt nach dem technischen Schreiben zurück.
- In `AcpSession` ist `WritePromptAsync` aktuell nur ein Alias für `SendPromptAsync`.
- `SendPromptAsync` wartet auf die JSON-RPC-Response von `session/prompt`. Diese Response trägt die `stopReason` und ist protokollbedingt erst am Ende des gesamten Agenten-Turns verfügbar.
- Die UI verwendet für interaktive Prompts direkt `IAcpSession.SendPromptAsync`; sie ist daher nicht darauf angewiesen, dass `WritePromptAsync` das Turn-Ende abwartet.

## JSON-RPC-Verbindung

- `AcpJsonRpcConnection.SendRequestAsync` registriert eine korrelierte `TaskCompletionSource`, schreibt den Request und wartet anschließend auf die Response.
- Es existiert keine API, die nach erfolgreichem Schreiben des Requests zurückkehrt und die spätere Response als unabhängig verfolgbare Aufgabe bereitstellt.
- Die Empfangsschleife korreliert Responses bereits anhand der JSON-RPC-ID. Für eine Submit-and-Track-Ausführung muss die Pending-Registrierung beim Eintreffen der Response entfernt werden, damit kein Eintrag liegen bleibt.

## SCM-Zustellpfad

- `ScmEventOrchestrator.DispatchDueEventsAsync` verarbeitet Ereignisse sequentiell.
- Der generische Zustellpfad und der Issue-Aufbereitungspfad setzen `ZustellungVorbereitet`, rufen dann `adapter.WritePromptAsync(...)` und setzen erst nach dessen Rückkehr `Zugestellt`.
- `ScmAcpPromptSessionAdapter.WritePromptAsync` ruft unmittelbar `_session.WritePromptAsync(...)` auf. Im ACP-Modus bedeutet das aktuell: Warten bis zum Turn-Ende.
- `ScmTaskCoordinator` serialisiert alle Operationen einer Aufgabe. Da der koordinierte Dispatch aktuell den gesamten Turn umfasst, blockiert er zusätzlich andere Eingriffe derselben Aufgabe.
- Bereits nach erfolgreicher Zustellung übernimmt der Exchange-Abgleich (`ReconcileAttemptAsync` bzw. `ReconcilePreparationAttemptAsync`) die fachliche Verfolgung über `accepted`, `complete`, Diagnose- und Fehlerartefakte. Der Dispatcher benötigt das ACP-Turn-Ende für diese fachliche Korrelation nicht.
- Bleibt ein Datensatz nach einem Abbruch in `ZustellungVorbereitet` stehen, markiert ihn der bestehende Abgleich als `ZustellungUngewiss`; dieser Wiederanlaufweg bleibt erforderlich.

## Bereitschafts- und Busy-Logik

- Der ACP-Adapter setzt vor dem Schreiben lokal `Busy`.
- `AcpSession` meldet während eines Turns `CliRuntimeStatus.Running` und erst nach der `session/prompt`-Response wieder `WaitingForInput`.
- Dadurch bleibt auch bei einer reinen Submit-and-Track-Zustellung der Schutz gegen parallele Zustellungen erhalten: Der Adapter ist weiterhin busy, bis der Turn protokollseitig endet.
- Die Dateitool-Kanalprobe wird ebenfalls als `session/prompt` gesendet. Ihre Prüfung ist bereits als mehrstufiger Poll-Prozess ausgelegt (`Unknown`, später erneut lesen); sie benötigt kein synchrones Turn-Ende im Schreibaufruf.

## Betroffene weitere Aufrufer

- `PromptScheduleDispatchService` und `OrchestrationExecutionGateway` verwenden `ICliSession.WritePromptAsync` ebenfalls als Zustellung. Für sie ist die Blockade durch einen langen ACP-Turn ebenfalls unerwünscht.
- `TaskDetailViewModel` bzw. die ACP-UI verwenden für interaktive ACP-Prompts `SendPromptAsync` direkt und bleiben daher semantisch unverändert.

## Testbestand

- `ScmEventDispatchAcpTests` prüft den vollständigen SCM-Orchestrierungspfad im ACP-Modus mit gemockter `IAcpSession`.
- `ScmAcpPromptSessionAdapterTests` prüft Ready/Busy, Kanalprobe und Promptversand über eine echte `AcpSession` mit `FakeAcpAgent`.
- `AcpSessionTests` prüft Turn-Events, Berechtigungen, Cancel und Statusübergänge über eine echte `AcpSession`.
- Es fehlt ein Regressionstest, der `WritePromptAsync` bei einem gehaltenen `session/prompt`-Response-Ende aufruft und nachweist, dass die Methode bereits nach der technischen Übertragung zurückkehrt, während der Turn asynchron weiterverfolgt wird.
