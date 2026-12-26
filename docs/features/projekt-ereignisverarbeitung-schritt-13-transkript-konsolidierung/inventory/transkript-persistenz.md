# Detail: Transkript-Persistenzpfad

## Aktueller Datenfluss

1. `DeliverBatchAsync`, `TryDeliverNextUserPromptAsync` und der Sessionstart rufen `SendPromptWithTurnTimeoutAsync` auf.
2. Die ACP-Hülle sammelt Session-Updates thread-sicher in einer internen Queue.
3. Erst nach erfolgreichem oder fehlerhaftem Turn-Ende ruft der Host `PersistAgentUpdatesAsync`.
4. Diese Methode entleert die Queue destruktiv und erzeugt je Update genau eine Zeile.

## Konsequenzen

- Ein langer Turn bleibt durable leer, obwohl der Agent bereits Text oder Tool-Fortschritt erzeugt.
- Eine fragmentierte Nachricht entsteht als viele Zeilen; die Lesefassung muss raten.
- Tool-Updates können ohne `ToolCallId` nicht sicher einem Aufruf zugeordnet werden.
- Fehlerpfade persistieren zwar Teilantworten, aber ebenfalls erst am Ende und fragmentiert.

## Geeigneter Eingriffspunkt

`SendPromptWithTurnTimeoutAsync` ist der einzige gemeinsame Flaschenhals aller Turns. Er kennt den Beginn und das Ende eines logischen Turns und kann einen Pump kontrolliert starten und abschließen. Die drei Aufrufstellen decken Initial-, Zwischenprompt- und Batch-Turn ab.

## Schema-Lücke

Benötigt werden mindestens:

- `TurnId`: hostvergebene logische Turn-Kennung, damit keine Minuten-/Nachbarschaftsheuristik nötig ist.
- `Sequence`: projektbezogene monotone Aufzeichnungsreihenfolge, unabhängig von zufällig gleichen Zeitstempeln.
- `GroupId`: Identität eines persistent fortgeschriebenen Gesprächsinhalts (z. B. eine wachsende Agentennachricht oder ein Werkzeugvorgang).
- `CorrelationId`: fachliche Korrelation — bei Werkzeugen die ACP-ToolCall-ID, bei Ereignissen der EventKey, sonst leer.

Der Sessionbezug bleibt in `SessionId`; keine dieser Ergänzungen setzt eine Ein-Session-Welt voraus.

## Konsolidierungsregeln

- `agent_message_chunk` und `agent_thought_chunk` sind Transportfragmente. Ununterbrochen aufeinanderfolgende Chunks derselben Art innerhalb desselben Turns und derselben Session werden in dieselbe persistente Zeile fortgeschrieben.
- Jedes andere sichtbare Update beendet die aktuelle Textgruppe; ein später erneuter Textchunk beginnt eine neue Nachricht.
- `tool_call` und `tool_call_update` werden über `toolCallId`/`id` korreliert. Ein Update schreibt denselben persistenten Werkzeugvorgang fort, statt eine zweite eigenständige Zeile zu erzeugen. Ohne Korrelations-ID wird nicht geraten.
- `host_permission_decision` bleibt eine eigene Notice; die vorhandene Herkunfts- und Replay-Sicherung darf nicht erweicht werden.

## Schreibdisziplin

- Der Pump arbeitet sequenziell innerhalb des Host-Turns und bündelt alle seit dem letzten Lauf eingetroffenen Updates in einem kurzen DbContext/SaveChanges-Zyklus.
- Ein kurzes Intervall (Ziel ca. 500 ms) liegt deutlich unter dem regulären 2-s-Aktualisierungszyklus der Projektansicht und vermeidet tokenweise Schreibtransaktionen.
- Updates wachsender Zeilen werden aktualisiert statt erneut eingefügt; damit bleibt die Anzahl sichtbarer Zeilen klein.
- Bestehende WAL-/Busy-Timeout-Härtung wird nicht verändert.
