# Umsetzungsplan

## Ziel

Der SCM-Ereignisabruf wird von der Laufzeit einzelner ACP-Agenten-Turns entkoppelt. Ein Prompt gilt nach erfolgreicher technischer Übertragung in die ACP-Session als zugestellt; die spätere `session/prompt`-Response wird unabhängig vom Dispatchzyklus weiterverfolgt.

## Scope-Klärung

### Verarbeitungseinheit

- Ein SCM-Zustellversuch umfasst im Dispatchzyklus nur noch die vollständige technische Übertragung des JSON-RPC-Requests `session/prompt` an die ACP-Session.
- Das Turn-Ende (`stopReason`) ist eine asynchrone Nachverfolgung der ACP-Session und kein synchroner Teil des SCM-Dispatchs mehr.

### Auslösende Ereignisse

- Periodischer SCM-Poll über `ScmEventMonitoringService`.
- Ereignisgesteuerte Startprüfung über `ScmStartCheckService`.
- Interne Issue-Aufbereitung und generische SCM-Ereigniszustellung.
- Andere `ICliSession.WritePromptAsync`-Aufrufer wie zeitgesteuerte Prompts profitieren von derselben Vertragskorrektur.

### Erwartete Wirkung

- `ScmEventOrchestrator.DispatchDueEventsAsync` kehrt auch dann zurück, wenn ein zugestellter Prompt anschließend minuten- oder stundenlang im Agenten läuft.
- Der Status `Zugestellt` wird nach erfolgreicher technischer Übertragung gesetzt und nicht erst nach dem fachlichen Turn-Ende.
- Die ACP-Session bleibt während des laufenden Turns `Running` bzw. der SCM-Adapter `Busy`; dadurch werden parallele bzw. doppelte Zustellungen an dieselbe Aufgabe weiterhin verhindert.
- Annahme und Abschluss des Ereignisses werden unverändert über die Exchange-Artefakte und den vorhandenen Reconcile-Pfad verfolgt.

### Umgang mit noch nicht vorhandenen Objekten

- Es werden keine neuen persistierten Entitäten und keine Migration erzeugt.
- Es werden keine neuen SCM-Ereignisse erzeugt; nur der technische Lebenszyklus bestehender Zustellversuche wird korrigiert.
- Bereits persistierte Ereignisse in `ZustellungVorbereitet`, `Zugestellt` oder `InBearbeitung` nutzen weiterhin die vorhandenen Reconcile- und Recovery-Pfade.

### Scope-Ausschlüsse

Keine. Die Anforderung wird ohne bewusste fachliche Einschränkung gegenüber naheliegenden Nutzererwartungen umgesetzt. Insbesondere bleiben UI-Verhalten, Prompt-Inhalte, SCM-Fachlogik und Exchange-Protokoll unverändert.

## Designentscheidung

1. **ACP-Vertrag semantisch korrigieren:** `AcpSession.WritePromptAsync` implementiert die dokumentierte `ICliSession`-Semantik als technische Prompt-Übertragung. Sie ist kein Alias der turnumfassenden `SendPromptAsync` mehr.
2. **JSON-RPC Submit-and-Track einführen:** `AcpJsonRpcConnection` erhält eine ergänzende Methode, die den Request registriert und schreibt, nach erfolgreichem Schreiben zurückkehrt und die korrelierte Response als Task bereitstellt.
3. **Turn-Nachverfolgung in der Session:** `AcpSession.WritePromptAsync` startet nach erfolgreicher Übertragung eine interne asynchrone Beobachtung der Response. Diese Beobachtung übernimmt dieselben Status-, Stop-Reason- und Berechtigungs-Abschlussarbeiten wie `SendPromptAsync`.
4. **Fehler differenzieren:** Schreib-/Validierungsfehler vor abgeschlossener Übertragung eskalieren synchron an den Aufrufer und damit an den SCM-Dispatcher. Spätere JSON-RPC-Fehler oder Verbindungsabbrüche können nicht mehr an diesen Aufrufer zurückgegeben werden; sie werden in der Session diagnostiziert und beenden den Turn-Zustand korrekt.
5. **Bestehende synchron-fachliche API bewahren:** `SendPromptAsync` behält ihre bisherige Bedeutung und wartet weiterhin auf das Turn-Ende. Die ACP-UI, die diese API direkt verwendet, bleibt unverändert.
6. **SCM-Orchestrator nicht spezialbehandeln:** Der Orchestrator benötigt keine ACP-spezifische Ausnahme. Durch die Vertragskorrektur kehrt der vorhandene `await adapter.WritePromptAsync(...)` nach der Zustellung zeitnah zurück; Reihenfolge, Lease, Aufgabensperre und Fehlerbehandlung bleiben unverändert.

## Akzeptanzszenarien

### Szenario 1 — Happy Path: langer ACP-Turn blockiert die Zustellung nicht

**Ausgangszustand:** Eine eingabebereite, unterstützte ACP-Session ist an eine Aufgabe gebunden. Ein SCM-Ereignis ist vollständig vorbereitet. Der Agent hält die `session/prompt`-Response für einen langen Turn offen.

**Ablauf:**
1. Der Orchestrator schreibt den SCM-Prompt über den ACP-Adapter.
2. Die JSON-RPC-Nachricht wird vollständig in den ACP-Ausgabestream geschrieben.
3. `WritePromptAsync` und der Orchestrator-Dispatch kehren zurück, obwohl noch keine `stopReason` vorliegt.
4. Das Ereignis wird als `Zugestellt` persistiert.
5. Adapter und Session melden während des offenen Turns weiterhin `Busy`/`Running`.
6. Nach Eintreffen der späten Response verarbeitet die Session die `stopReason`, setzt den Laufzeitstatus zurück und wird wieder eingabebereit.

**Sichtbare Wirkung:** Der Dispatchzyklus endet zeitnah; spätere Pollzyklen können unabhängig vom laufenden Agenten weiterlaufen.

### Szenario 2 — Schreibfehler bleibt synchroner Zustellfehler

**Ausgangszustand:** Wie Szenario 1, aber der ACP-Ausgabestream schlägt beim Schreiben fehl oder der Versand wird vor abgeschlossener Übertragung abgebrochen.

**Ablauf und Wirkung:** `WritePromptAsync` wirft weiterhin synchron. Der Orchestrator setzt den vorhandenen Fehlerpfad (`ZustellungUngewiss` bzw. Wartend nach Fehlerart) fort; es entsteht kein falscher Status `Zugestellt`.

### Szenario 3 — Späte JSON-RPC-Fehlerresponse hinterlässt keinen Dauerzustand

**Ausgangszustand:** Der Request wurde erfolgreich geschrieben, der Agent antwortet später mit einem JSON-RPC-Fehler oder die Verbindung bricht vor der Response ab.

**Ablauf und Wirkung:** Die interne Beobachtung der Response wird fehlerbehaftet beendet, der Turn-In-Flight-Zustand und die Eingabebereitschaft werden aufgeräumt und der Fehler wird im ACP-Ereignisprotokoll sichtbar. Es bleibt kein unbeobachteter Task und kein dauerhaft falsches `Running`.

### Szenario 4 — Kanalprobe bleibt pollingfähig

**Ausgangszustand:** Die Dateitool-Kanalprobe wird als `session/prompt` gesendet und ihr Nachweis liegt noch nicht vor.

**Ablauf und Wirkung:** Der Versand der Probe blockiert nicht bis zum Turn-Ende. Der Zugriffsstatus bleibt zunächst ehrlich `Unknown`; spätere Prüfungen lesen den Nachweis oder senden nach den bestehenden Fristen erneut.

### Szenario 5 — Recovery nach unterbrochenem Zustellversuch

**Ausgangszustand:** Ein Versuch wurde vorbereitet oder zugestellt, danach wurde die Anwendung beendet bzw. die Session verloren.

**Ablauf und Wirkung:** Die vorhandenen Exchange- und Session-Korrelationsregeln bleiben wirksam. Ein nicht sicher zugestellter Versuch wird nicht automatisch doppelt gesendet, sondern weiterhin über `ZustellungUngewiss` bzw. `VerarbeitungUngeklärt` zur Klärung vorgelegt.

## Implementierungsschritte

1. `ICliSession.WritePromptAsync` und relevante ACP-Kommentare semantisch präzisieren: Rückkehr nach technischer Übertragung, nicht nach Turn-Ende.
2. `AcpJsonRpcConnection` um eine Submit-and-Track-Methode erweitern:
   - Pending-Request registrieren,
   - Request serialisieren und schreiben,
   - bei Schreibfehler Registrierung entfernen und synchron werfen,
   - nach erfolgreichem Schreiben die korrelierte Response-Task zurückgeben,
   - Pending-Eintrag beim Eintreffen der Response entfernen.
3. `AcpSession` umbauen:
   - gemeinsame Turn-Start-, Stop-Reason- und Turn-Ende-Logik für `SendPromptAsync` und `WritePromptAsync` wiederverwenden,
   - `SendPromptAsync` unverändert turnumfassend halten,
   - `WritePromptAsync` nach erfolgreicher Übertragung zurückkehren lassen und die Response intern weiterverfolgen,
   - Hintergrundbeobachtung gegen unbeobachtete Fehler absichern und späte Fehler im Session-Ereignisprotokoll sichtbar machen.
4. `ScmAcpPromptSessionAdapter` nur dokumentarisch/präzisierend nachziehen, falls die Vertragskommentare die alte Erwartung implizieren; keine Sonderlogik im Orchestrator.
5. Regressionstests ergänzen und bestehende Tests an die präzisierte Vertragssemantik anpassen.

## Testplan

### Unit- und Integrationstests

- Neuer fokussierter Testbereich `AcpSessionTests_WritePromptAsync`:
  - gehaltene `session/prompt`-Response: `WritePromptAsync` kehrt trotz offenem Turn zurück,
  - späte Response: Statuswechsel zurück zu `WaitingForInput`, Stop-Notice und Berechtigungsaufräumung erfolgen weiterhin,
  - ein vorhandener `SendPromptAsync`-Test bleibt als Beleg der unveränderten turnumfassenden API bestehen.
- Ergänzung/Anpassung in `ScmAcpPromptSessionAdapterTests`:
  - Adapter-Zustellung kehrt bei gehaltenem Turn zurück,
  - Adapter bleibt bis zum Turn-Ende `Busy` und wird danach wieder `Ready`.
- Bestehender Orchestrierungstest `Dispatch_AcpProfile_ProbeGates_ThenDeliversPromptThroughAcpSession` bleibt als Nachweis des vollständigen SCM-Pfads bestehen und wird ausgeführt.
- Bestehende JSON-RPC-, Permission-, Cancel- und User-Echo-Tests werden ausgeführt, um unbeabsichtigte Protokollregressionen auszuschließen.

### Build/Testsuite

- Voller Build vor den Tests.
- Relevante fokussierte Testfilter zuerst, anschließend die stabile reguläre Testlane gemäß Projektregel (`Category!=OsInterface`, mit sandboxbedingt `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`).

### Reale End-to-End-Abnahme

Eine vollständige reale Abnahme mit echter Devin-ACP-CLI und produktivem SCM-Poll ist in dieser Entwicklungsumgebung nicht realistisch automatisierbar, weil sie einen echten externen Agenten, GitHub-Zugriff und einen langlaufenden produktiven Aufgabenkontext erfordert. Die Abnahme wird deshalb auf protokollnahen In-Process-Integrationstests mit echtem `AcpJsonRpcConnection`/`AcpSession`-Stack und bestehender Orchestrationsintegration dokumentiert. Eine manuelle Produktivbeobachtung nach Installation bleibt empfohlen.

## Dokumentation

- Release Notes um die Fehlerbehebung ergänzen.
- README/Hilfe nur anpassen, wenn dort die blockierende `WritePromptAsync`-Semantik explizit beschrieben ist; andernfalls ist keine Anwenderdokumentation erforderlich, weil kein neues Bedienkonzept entsteht.

## Offene Punkte

Keine.
