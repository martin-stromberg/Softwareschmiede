# Bestandsaufnahme

## Ausgangsbefund

Der produktive Hänger ist ein Lifecycle-Kopplungsfehler: Der kurze, sequentielle SCM-Poll-/Dispatchzyklus wartet über `ScmAcpPromptSessionAdapter.WritePromptAsync` und `AcpSession.SendPromptAsync` auf das Ende eines potenziell sehr langen Agenten-Turns. Da der Hintergrunddienst den nächsten Zyklus erst nach Rückkehr des vorherigen startet, blockiert ein einzelnes laufendes Ereignis alle späteren Gesamtabrufe.

## Zentrale Erkenntnisse

1. **Vertragsbruch im ACP-Adapterpfad:** `ICliSession.WritePromptAsync` ist als technische Prompt-Übermittlung zu verstehen. Im Terminalmodus ist sie kurz; im ACP-Modus wartet sie derzeit hingegen bis zur `stopReason` des kompletten Turns.
2. **Fachliche Verarbeitung ist bereits entkoppelt:** Annahme, Abschluss und Fehler eines zugestellten SCM-Ereignisses werden über die Exchange-Dateien und den bestehenden Reconcile-Pfad verfolgt. Der SCM-Dispatcher muss das ACP-Turn-Ende nicht synchron abwarten.
3. **Busy-Schutz bleibt erforderlich und möglich:** Der Adapter und die ACP-Session kennen den laufenden Turn über `CliRuntimeStatus.Running`. Dieser Zustand kann weiterhin parallele oder doppelte Prompts verhindern, ohne dass der Dispatcher synchron blockiert.
4. **Fehlende Transportteilung:** `AcpJsonRpcConnection` kann einen Request aktuell nur als synchronen RPC ausführen. Es fehlt eine Submit-and-Track-Ausführung, die nach erfolgreichem Schreiben zurückkehrt und die spätere Response als Task weitergibt.
5. **Kanalprobe betroffen, aber kompatibel:** Auch die Dateitool-Kanalprobe wird per `session/prompt` gesendet. Ihr Prüfprozess ist bereits pollingfähig und verlangt kein synchrones Turn-Ende.
6. **Bestehende Recovery bleibt notwendig:** Abbruchfenster zwischen Exchange-Vorbereitung, Promptschreiben und Statuspersistierung werden weiterhin über `ZustellungUngewiss` bzw. Exchange-Korrelation behandelt.

## Detaildokumente

- [ACP-Prompt-Lebenszyklus](inventory/acp-prompt-lifecycle.md)

## Bewertung der Korrekturrichtung

Die fachlich sauberste Korrektur liegt nicht im SCM-Orchestrator selbst, sondern in der Wiederherstellung der modusübergreifenden Vertragssemantik: `AcpSession.WritePromptAsync` muss wie die Terminalimplementierung nach der technischen Übermittlung zurückkehren. Die interaktive, bewusst turnumfassende API `SendPromptAsync` bleibt für UI und andere explizite Aufrufer erhalten.

## Risiken

- Die spätere `session/prompt`-Response muss trotz nicht mehr wartendem Aufrufer zuverlässig beobachtet werden; sonst bliebe die Session dauerhaft `Running` oder Fehler gingen verloren.
- Schreibfehler vor bzw. während der Übertragung müssen weiterhin synchron an den SCM-Dispatcher eskalieren, damit `ZustellungUngewiss` korrekt gesetzt wird.
- Nach erfolgreich geschriebenem Prompt kann ein späterer JSON-RPC-Fehler nicht mehr an den ursprünglichen Dispatcher zurückgegeben werden. Er muss sichtbar diagnostiziert und der Laufzeitstatus korrekt beendet werden.
- Bestehende Tests und Mocks dürfen nicht versehentlich weiterhin die alte blockierende Semantik als Vertrag bestätigen.
