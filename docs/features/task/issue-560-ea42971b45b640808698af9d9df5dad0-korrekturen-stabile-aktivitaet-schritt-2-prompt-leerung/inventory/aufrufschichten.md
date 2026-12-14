# Detail: Die fünf fachlichen Aufrufschichten und ihr heutiges await-Ende

## 1. Manueller UI-Prompt (ACP)

`AcpSessionViewModel.SendPromptAsync` (`AcpSessionViewModel.cs` Z. 194–212) → `IAcpSession.SendPromptAsync`. Ende des awaits: Turn-Ende. Leerung danach; Fehler → Text bleibt + `ErrorMessage`. Läuft im ACP-Modus **nicht** über `ScmTaskCoordinator` — Überlappung mit SCM-/Orchestrierungs-Prompts möglich.

## 2. Promptvorlage

`TaskDetailViewModel.SelectPromptTemplateAsync` (`TaskDetailViewModel.cs` Z. 946–968) → `session.WritePromptAsync(prompt, ct)` via `_aiService.GetCliSession`. Ende: Konsole = nach Tastatur-Submit, ACP = Turn-Ende. Erst danach `SelectView(DetailView.Cli)` + `PromptTemplateSent`. Kein eigener Fehlerfang — Exceptions propagieren zum Command-Pfad.

## 3. Zeitsteuerung

`PromptScheduleDispatchService.SendPromptAsync` (`PromptScheduleDispatchService.cs` Z. 421–460) → `session.WritePromptAsync(promptText, CancellationToken.None)`. Ende: voller Turn (ACP). Jeder Fehler ⇒ `false` ⇒ Plan wartet auf nächste Session ⇒ **Doppelzustellungsrisiko** bei erfolgreicher Übergabe mit später fehlschlagendem Turn. Bei Erfolg: `DeleteRecordIfCurrentAsync`, `PromptSent`-Event, `WriteDispatchLogAsync`.

## 4. SCM-Adapter

`ScmAcpPromptSessionAdapter.WritePromptAsync` (Z. 252–266) / `ScmPromptSessionAdapter.WritePromptAsync` (Z. 292–302): serialisiert über `ScmTaskCoordinator`; Vorprüfungen (`CheckExchangeAccessAsync`, Ready-Status) werfen `InvalidOperationException` **vor** dem Schreiben. `SendAccessProbeAsync` (Z. 224–227 / 250–255) sendet Zugriffsproben über denselben Kanal — Proben erzeugen ebenfalls Turns und sind von der Busy-Problematik betroffen (werden aber nur bei `Ready` versendet). Die Aufrufer in `ScmEventOrchestrator` (Z. 435, 932) behandeln Ausnahmen bereits als `ZustellungUngewiss` („Schreibversuch wurde begonnen, konnte aber nicht sicher bestätigt werden. Keine automatische Wiederholung.").

## 5. Smarte Orchestrierung (MCP-`send_prompt`)

`OrchestrationMcpToolService.SendPromptAsync` (Z. 920–965) → `OrchestrationExecutionGateway.SendPromptAsync` (`IOrchestrationExecutionGateway.cs` Z. 78–90) → `session.WritePromptAsync` via `aiExecution.GetCliSession` — **ohne** SCM-Adapter und ohne `ScmTaskCoordinator` (ACP). Rückgabe `false` bei fehlender Session/`ObjectDisposedException` ⇒ `INTERNAL_ERROR` (retryable). `state="delivered"`/`sent=true` (Z. 964) wird heute faktisch erst am Turn-Ende gemeldet — kein reines Übergabesignal. Confirmation-Challenge (ohne `confirm: true`) und `NOT_RUNNING` sind vor dem Versand abgefangen.

## Konsolen-Serialisierung

Im Konsolenmodus laufen **alle** `WriteInputAsync`/`WritePromptAsync` durch die `ScmCoordinatedTerminalSession`-Hülle und damit durch `ScmTaskCoordinator` — dort existiert faktisch eine Serialisierung aller Promptwege. Im ACP-Modus gibt es keine solche Hülle; die vertragsseitige Busy-Ablehnung in `AcpSession` ist der einzige wirksame Schutz.

## Konsequenz für die Vertragsänderung

Alle fünf Schichten awaiten heute implizit das Turn-Ende (ACP). Nach der Vertragsänderung gilt:

- Schichten 1, 3 und 5 brauchen fachlich die **bestätigte Übergabe** (UI-Leerung, `PromptSent`/Plan-Löschung, `delivered`).
- Schicht 2 (Promptvorlage) ist erfolgslogisch ebenfalls an der Übergabe interessiert (Versandbestätigung, kein Turn-Bezug).
- Schicht 4 (SCM-Adapter) bleibt in Schritt 2 verhaltensgleich am Turn-Ende (Zustellstatus-Differenzierung ist Schritt-3-Thema), muss aber die vertragsseitige Busy-Ablehnung als unbestätigte Übergabe korrekt durchreichen.
