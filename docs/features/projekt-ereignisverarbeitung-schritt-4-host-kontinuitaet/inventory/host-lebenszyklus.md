# Ist-Stand: Host-Lebenszyklus und Catch-Block-Escape

## RunAsync-Fehlerpfad (`ProjectOrchestrationSessionHost.cs`, Z. 357–462)

```
while (!ct.IsCancellationRequested)
{
    try { await DeliverPendingEventsAsync(ct); ... }
    catch (Exception ex)
    {
        _consecutiveFailures++;
        ...
        await TeardownSessionAsync();              // Z. 401 — UNABGESICHERT
        await RecordLifecycleAuditAsync(...);      // Z. 402 — intern abgesichert (Z. 1433)
        await RecordTranscriptAsync("error", ...); // Z. 403 — UNABGESICHERT (DB-Schreibzugriff)
        await Task.Delay(backoff, ct);             // Z. 407
        continue;
    }
    ...
    await _wake.WaitAsync(_idleWaitInterval, ct);
}
```

**Escape-Szenario (reproduzierbar):** `TeardownSessionAsync` wirft (z. B. Tokenwiderruf-DB-Zugriff
mit `SqliteException: database is locked`, oder die Session-Entsorgung selbst wirft) oder
`RecordTranscriptAsync` wirft beim Speichern (gleiche Konkurrenzsituation). Die Ausnahme tritt
aus dem Catch-Block heraus, es gibt keinen äußeren Fang um die while-Schleife — `RunAsync`
endet mit dieser Ausnahme. Der `finally`-Block setzt lediglich `_loopEnded`; es erfolgt weder
ein Neustart noch ein sichtbarer eskalierter Fehlerzustand auf Statusebene. Der Host-Eintrag
in der Registry verbleibt mit abgeschlossenem RunTask; erst ein neues externes Ereignis
würde `EnsureHost` erneut aufrufen und den verwaisten Eintrag ersetzen.

**Finally-Escape:** Der finally-Block (Z. 433–461) ruft bei kontrolliertem Abschluss
`TeardownSessionAsync`, `CompleteControlledCompletionAsync` und `RecordLifecycleAuditAsync`
unabgesichert auf — ein Fehler dort maskiert sogar den ursprünglichen Schleifenabbruch und
verhindert u. U. den persistierten Abschluss.

## TeardownSessionAsync

Interne Teilschritte besitzen eigene Timeouts (Session-Dispose-Timeout, Token-Revocation-Timeout),
aber der Gesamtaufruf kann dennoch werfen (DB-Zugriffe, Audit, Dateisystem).

## Turn-Zustellung ohne Frist

Drei Aufrufstellen von `SendPromptAndWaitTurnEndAsync`:
- Z. 652 (Benutzer-Zwischenprompt), Z. 723 (Ereignis-Batch), Z. 988 (Initialprompt).
Alle blockieren bis zum quittierten Turn-Ende. Ein hängender Turn blockiert damit die gesamte
Zustellschleife — FIFO-Serialisierung bedeutet: kein Folge-Batch, kein Folgeprompt, keine
Pause-Beachtung, kein kontrollierter Abschluss. Der Host ist äußerlich „lebendig"
(`RunTask` läuft, Aktivität „Verarbeitet …"), intern aber unbegrenzt blockiert — exakt der
19-Minuten-Erprobungsschaden, der nur durch externes Eingreifen endete.

Wichtig: Das Backend-Cancellation ist kooperativ — bei einem echten Turn-Hänger (Agentenprozess
lebend, aber ohne Turn-Ende-Frame) ist unbekannt, ob das Token überhaupt beachtet wird. Die
Behandlung muss daher nicht auf kooperative Cancellation des Turn-Aufrufs vertrauen, sondern
den Turn verlassen können, ohne auf dessen Rückkehr zu warten, und die Session kontrolliert
entsorgen (Prozessende erzwingt das Ende des hängenden Aufrufs als Nebeneffekt).
