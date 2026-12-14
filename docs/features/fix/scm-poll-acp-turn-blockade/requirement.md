# Anforderung

## Ausgangslage

In der produktiven Hostanwendung bleibt der gesamte SCM-Ereignisabruf nach dem ersten erfolgreichen Startzyklus dauerhaft stehen. Einzelne Ereignisse werden unmittelbar nach dem Programmstart noch verarbeitet; später findet kein weiterer vollständiger Gesamtabruf mehr statt.

Die Diagnose der Produktionsinstanz hat ergeben:

- Der blockierte Durchlauf befindet sich nicht mehr im GitHub-Abruf.
- `ScmEventMonitoringService.RunOnceAsync` wartet in `ScmEventOrchestrator.DispatchDueEventsAsync` auf `ScmAcpPromptSessionAdapter.WritePromptAsync`.
- Dieser Aufruf wartet über `AcpSession.SendPromptAsync` auf die JSON-RPC-Antwort von `session/prompt`.
- Diese Antwort enthält die `stopReason` und kommt erst am Ende des kompletten Agenten-Turns.
- Dadurch blockiert jede lange laufende Agentenbearbeitung den sequentiellen SCM-Pollzyklus und verhindert alle folgenden Ereignisabrufe.

## Gewünschtes Verhalten

Die SCM-Ereignisverarbeitung muss von der Laufzeit einzelner Agenten-Turns entkoppelt werden.

- Ein SCM-Poll-/Dispatchzyklus darf nicht für die Dauer einer laufenden Agentenbearbeitung blockieren.
- Das technische Absenden eines Prompts an eine ACP-Session und das fachliche Turn-Ende müssen getrennt behandelt werden.
- Der Zustellstatus darf nicht irreführend erst nach dem kompletten Agenten-Turn gesetzt werden, obwohl der Prompt bereits ausgeführt wird.
- Die Ereignisüberwachung muss auch dann weiterlaufen, wenn ein oder mehrere Agenten gerade lange arbeiten.
- Bestehende Schutzmechanismen gegen parallele oder doppelte Zustellung derselben Aufgabe müssen erhalten bleiben.
- Bereits begonnene oder unsichere Zustellversuche müssen weiterhin über die vorhandene Rekonstruktion/Exchange-Korrelation geklärt werden können.

## Abgrenzung

Diese Korrektur ändert nicht das fachliche Prompt-Protokoll, keine Benutzeroberfläche und keine SCM-Fachlogik der Ereignisinterpretation. Sie betrifft die technische Ausführungskontrolle von ACP-Zustellungen und die Entkopplung des periodischen Monitorings von langlaufenden Turns.
