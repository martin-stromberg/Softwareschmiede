# Umsetzungsplan: Sofortiges Leeren der Prompt-Eingabe bei erfolgreicher Übergabe (Issue #560, Schritt 2)

## Übersicht

Der gemeinsame Prompt-Vertrag (`ICliSession.WritePromptAsync`/`IAcpSession.SendPromptAsync`) wird von einer einzelnen, erst am Turn-Ende endenden Task auf ein aufrufbezogenes Ergebnisobjekt mit zwei getrennt beobachtbaren Phasen umgestellt: **Übergabe** (Transport-Schreibvorgang) und **Turn** (Abarbeitung bis `stopReason`). `AcpSession` erhält eine atomare Turn-Zulassungsprüfung, die jeden zweiten `session/prompt`-Aufruf während eines in-flight Turns vor dem ersten Transportbyte ablehnt. Die UI leert das Eingabefeld bei bestätigter Übergabe sofort; die Orchestrierungs-`delivered`-Meldung wird an die bestätigte Übergabe gebunden. Betroffen sind der Vertrag selbst, alle Implementierungen, alle fünf fachlichen Aufrufschichten sowie zahlreiche Testbestände (Signatur-Ripple).

## Scope-Klärung

| Feld | Festlegung |
|------|------------|
| Verarbeitungseinheit | Ein einzelner Prompt-Sendeversuch (ein Aufruf des Prompt-Vertrags) gegen eine Agentensitzung, aufgetrennt in Übergabephase und Turn-Phase |
| Auslösende Ereignisse | Nutzeraktion „Prompt absenden" im ACP-Eingabefeld; dieselben Vertragsaufrufe aus Promptvorlage, Zeitsteuerung, SCM-Adaptern und Orchestrierungs-MCP |
| Erwartete Wirkung | Eingabefeld sofort leer nach bestätigter Übergabe; Folgeprompt jederzeit formulierbar; bei fehlgeschlagener Übergabe Text erhalten; Sendeversuch während laufendem Turn mit verständlicher Rückmeldung verhindert; `send_prompt` meldet `delivered` bei bestätigter Übergabe |
| Umgang mit fehlenden Objekten | Keine neuen fachlichen Objekte; bestehende Sessions/Verbindungen werden wiederverwendet. Endet Session/Verbindung terminal, endet ein etwaiger in-flight-Zustand mit |

### Scope-Ausschlüsse

| # | Einschränkung / Ausschluss | Begründung | Status |
|---|----------------------------|------------|--------|
| 1 | Keine Warteschlange für Prompts während eines Turns — der zweite Versand wird verhindert statt zwischengepuffert | Vorgehensentscheidung 6 des Projektplans; es entstehen niemals parallele `session/prompt`-Requests | bestätigt (Projektplan, 2026-12-13) |
| 2 | Konsolenmodus erhält keine Turn-Erkennung/Busy-Ablehnung | Kein protokollierbarer Turn-Zustand; bestehende `ScmTaskCoordinator`-Serialisierung bleibt maßgeblich (Projektplan Entscheidung 1/6) | bestätigt (Projektplan, 2026-12-13) |
| 3 | Turn-Fehler/Abbruch nach bestätigter Übergabe stellt den abgesendeten Text nicht wieder her | Akzeptanzkriterium 4; die Übergabe ist zu diesem Zeitpunkt unumkehrbar wirksam | bestätigt (Projektplan, 2026-12-13) |
| 4 | SCM-Adapter-Zustellstatus (`Zugestellt`/`ZustellungUngewiss`) und `LastActivityUtc`-Erfassung werden in diesem Schritt nicht inhaltlich verändert | Gehören zu Schritt 3 bzw. Schritt 4 des Projektplans; Schritt 2 schafft nur die Vertragsgrundlage | bestätigt (Projektplan/Schritttext) |

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|-----------------|------------|
| Vertragsform des Übergabe-Ergebnisses | Neues Value Object `CliPromptSubmission` (Namespace `Softwareschmiede.Infrastructure`) mit zwei `Task`-Eigenschaften: `Handover` (Übergabe-Ergebnis) und `TurnCompletion` (Turn-Ergebnis). `WritePromptAsync`/`SendPromptAsync` geben `CliPromptSubmission` **synchron** zurück | Der Projektplan verlangt ein dem einzelnen Aufruf eindeutig zugeordnetes Übergabe-Ergebnis, kein losgelöstes Session-Ereignis. Zwei getrennt awaibare Tasks erlauben jedem Aufrufer die für ihn relevante Phase; synchrone Rückgabe macht die atomare Busy-Ablehnung vor dem ersten Transportbyte natürlich (synchrone `InvalidOperationException`) |
| Fehlerkanal der Übergabe | Ausnahmen: Validierung/Busy/Disposed werfen synchron; Schreibfehler/Abbruch während des Schreibens fehlen die `Handover`-Task. Aufrufermuster einheitlich: `try { var s = session.WritePromptAsync(p, ct); await s.Handover; /* bestätigt */ } catch { /* nicht bestätigt */ }` | Projektplan Entscheidung 1 definiert Übergabe-fehlgeschlagen ausdrücklich als „Ausnahme/Abbruch vor oder während des Schreibens, inkl. der Adapter-Vorprüfungen" — Ausnahmen sind der etablierte Fehlerkanal aller bestehenden Vorprüfungen |
| Turn-Verfolgung in `AcpSession` | Interne, vom caller-`ct` entkoppelte Fortsetzungspipeline (`RunPromptTurnAsync`): Schreibphase mit `ct`; Antwortphase ohne caller-`ct` bis zur korrelierten Response oder Verbindungsende | Der Projektplan verlangt: in-flight besteht unabhängig davon, ob der Aufrufer noch wartet; ein `ct`-Abbruch bricht nur das Warten, der Request bleibt beim Agenten wirksam |
| `ct`-Semantik | `ct` gilt ausschließlich für die Übergabephase (vor/während des Schreibens). Nach bestätigter Übergabe ist `ct` wirkungslos; `TurnCompletion` endet mit dem realen Turn-Ausgang | Exakt die fachliche Grenze des Projektplans: Abbruch vor/während des Schreibens = fehlgeschlagene Übergabe; danach ist die Übergabe unumkehrbar |
| Busy-Ablehnung | Synchrone `InvalidOperationException` aus `AcpSession.SendPromptAsync` unter dem `_sync`-Lock (Check+Set von `_turnInFlight` atomar), mit verständlicher deutscher Meldung. Kein eigener Ausnahmetyp | Konsistent mit den `InvalidOperationException`-Vorprüfungen der SCM-Adapter; die Meldung ist selbst bereits anwenderverständlich und wird von der UI durchgereicht |
| Frühe Busy-Rückmeldung in der UI | Neue Property `bool IsTurnInFlight` auf `IAcpSession` (nicht auf `ICliSession` — konsolenseitig ohne Turn-Begriff). `AcpSessionViewModel` prüft sie vor dem Versand und zeigt sofort eine verständliche Rückmeldung; die vertragsseitige Ablehnung wird zusätzlich korrekt als nicht bestätigte Übergabe behandelt | `IsAgentWorking` reicht nicht: Während einer Permission ist der RuntimeStatus `WaitingForInput`, obwohl der Turn noch in-flight ist |
| Konsolenmodus | `Handover` und `TurnCompletion` sind dieselbe Task (Ende des Schreibens der Prompt- plus Submit-Bytes) | Projektplan: Das Übergabe-Ergebnis ist im Konsolenpfad mit dem bisherigen Rückgabepunkt identisch |
| SCM-Adapter (Schritt 2) | Awaiten weiterhin das Turn-Ende (`TurnCompletion` mit `WaitAsync(ct)`) — verhaltensgleich zu heute, inkl. bisheriger `ZustellungUngewiss`-Behandlung bei Ausnahmen; die vertragsseitige Busy-Ablehnung propagiert als nicht bestätigte Übergabe | Die Differenzierung des Zustellstatus auf Übergabe-Ebene ist ausdrücklich Schritt-3-Thema; Schritt 2 darf das SCM-Zustellverhalten nicht verändern |
| Orchestration-Gateway | Awaitet nur noch `Handover`; `true` = Übergabe bestätigt. Exceptions (außer `OperationCanceledException`) ⇒ `false` | Verbindliche Korrektur der `delivered`-Semantik: `delivered` bindet an die bestätigte Transportübergabe, nicht ans Turn-Ende |
| Testserver-Nachweis | Neue Env-Variable `ACP_TEST_PROMPT_LOG` (Pfad): Der Testserver schreibt je eingehendem `session/prompt`-Request eine Zeile mit dem Prompttext in diese Datei | Der Server ist sequenziell und hat keinen anderen Beobachtungskanal; nur so ist „der Testserver sieht nachweislich keinen zweiten Request" prüfbar |

## Programmabläufe

### Manueller UI-Prompt (Happy Path)

1. Anwenderin tippt Text in das ACP-Eingabefeld und betätigt Senden (Button oder Strg+Enter) → `SendPromptCommand` → `AcpSessionViewModel.SendPromptAsync`.
2. ViewModel prüft `_session.IsTurnInFlight` — bei `true`: `ErrorMessage` mit verständlicher Busy-Rückmeldung, Text bleibt vollständig erhalten, kein Vertragsaufruf. Ende.
3. Sonst: `_session.SendPromptAsync(prompt, ct)` → `AcpSession` prüft atomar die Turn-Zulassung, setzt `_turnInFlight`, schreibt das lokale Echo und startet die interne Turn-Pipeline.
4. Die Pipeline schreibt den `session/prompt`-Frame unter `_writeLock` vollständig auf den Prozess-stdin-Stream → `Handover` completes → **Übergabe bestätigt**.
5. ViewModel leert `PromptInput` unmittelbar nach `await submission.Handover` — während der Agent noch arbeitet.
6. Die interne Pipeline wartet unabhängig vom Aufrufer auf die korrelierte Response (`stopReason`), schreibt das `Notice`-Event, räumt Pending-Interactions auf, setzt `_turnInFlight = false` und Status `WaitingForInput`.
7. Das ViewModel beobachtet `TurnCompletion` in einer eigenen Fortsetzung: Ein Turn-Fehler setzt allenfalls `ErrorMessage`, hat aber **keinerlei** Rückwirkung auf `PromptInput`.

Beteiligte Klassen: `AcpSessionViewModel`, `AcpSession`, `AcpJsonRpcConnection`, `CliPromptSubmission`.

### Busy-Ablehnung (vertragsseitig)

1. Ein Turn ist in-flight (`_turnInFlight == true`).
2. Ein beliebiger Aufrufer (alle fünf Schichten) ruft `SendPromptAsync`/`WritePromptAsync`.
3. `AcpSession` wirft unter dem `_sync`-Lock synchron `InvalidOperationException` — **vor** Echo, vor jeder Statusänderung und vor dem ersten Transportbyte.
4. `_pendingUserEcho`, Eventlog und Pending-Interactions bleiben unverändert.
5. Erst mit dem korrelierten Turn-Abschluss (oder terminalem Verbindungsende) wird `_turnInFlight` zurückgesetzt; danach ist ein erneuter Prompt zulässig.

### Fehlgeschlagene Übergabe

1. Der Transport-Schreibvorgang schlägt fehl oder wird abgebrochen (oder Validierung/Disposed/Busy wirft synchron).
2. `Handover` fault (bzw. der Aufruf wirft synchron) — Übergabe nicht bestätigt.
3. `TurnCompletion` fault ebenfalls (kein Turn entstanden); `_turnInFlight` wird zurückgesetzt, Status zurück auf `WaitingForInput`.
4. UI: Text bleibt erhalten, `ErrorMessage` zeigt den Grund. Zeitsteuerung: `false`, Plan bleibt erhalten. Orchestrierung: `INTERNAL_ERROR` (retriable). SCM: Ausnahme propagiert wie heute.

### Zeitgesteuerter Prompt

1. `PromptScheduleDispatchService.SendPromptAsync` ruft `session.WritePromptAsync`.
2. Bei bestätigter Übergabe (`await submission.Handover`): Plan-Datensatz löschen, `PromptSent`, Dispatch-Log — **auch wenn der Turn danach noch läuft oder später fehlschlägt**.
3. Bei nicht bestätigter Übergabe: `false` — Plan wartet auf nächste Session. Das bisherige Doppelzustellungsrisiko entfällt.

### Orchestrierungs-`send_prompt`

1. `OrchestrationMcpToolService` prüft Pause/Größe/NOT_RUNNING/Confirmation unverändert.
2. `OrchestrationExecutionGateway.SendPromptAsync` awaitet nur `submission.Handover` → `true` bei bestätigter Übergabe.
3. MCP-Ergebnis `state="delivered"`, `sent=true` wird gemeldet, sobald die Übergabe bestätigt ist — auch wenn der Turn noch läuft oder später fehlschlägt.

## Neue Klassen

| Klasse | Typ | Zweck |
|--------|-----|-------|
| `CliPromptSubmission` | Value Object (sealed class, `Softwareschmiede.Infrastructure`) | Aufrufbezogenes Prompt-Versandergebnis mit `Handover`- und `TurnCompletion`-Task |

## Änderungen an bestehenden Klassen

### `ICliSession` (Interface)

- **Geänderte Methoden:** `WritePromptAsync` — Rückgabetyp `Task` → `CliPromptSubmission` (synchron). XML-Doku beschreibt die zwei Phasen, die `ct`-Begrenzung auf die Übergabephase und die Bedeutung der Ausnahmefehlerkanäle.

### `IAcpSession` (Interface)

- **Geänderte Methoden:** `SendPromptAsync` — Rückgabetyp `Task` → `CliPromptSubmission` (synchron).
- **Neue Eigenschaften:** `IsTurnInFlight` (`bool`) — `true`, solange ein korrelierter Turn in-flight ist (von der Turn-Zulassung bis zum Turn-Abschluss bzw. terminalen Session-/Verbindungsende), unabhängig davon, ob ein Aufrufer noch wartet.

### `AcpSession` (Klasse)

- **Geänderte Methoden:** `SendPromptAsync` — Auftrag in synchrone Zulassungsphase + interne Fortsetzungspipeline `RunPromptTurnAsync` (Schreibphase mit `ct`, Antwortphase ohne caller-`ct`); atomare Busy-Ablehnung; `Handover` wird nach dem vollständigen Frame-Schreibvorgang bestätigt; `finally`-Räumung (`_turnInFlight`, Pending-Interactions, Status) läuft am Ende der internen Pipeline.
- **Neue Eigenschaften:** `IsTurnInFlight` — Implementierung.
- **Neue Methoden (privat):** `RunPromptTurnAsync` — interne Turn-Pipeline.

### `AcpJsonRpcConnection` (Klasse)

- **Neue Methoden (internal):** `BeginRequestAsync` (oder gleichwertige Aufspaltung) — schreibt den Request-Frame unter `_writeLock` (mit `ct`) und gibt die korrelierte Antwort-Task zurück, ohne sie an das caller-`ct` zu koppeln. `SendRequestAsync` bleibt für Handshake/Permission-Pfade unverändert (ct-gekoppelt).

### `PseudoConsoleSession` (Klasse)

- **Geänderte Methoden:** `WritePromptAsync` — Rückgabe `CliPromptSubmission`; `Handover` == `TurnCompletion` == die bisherige Schreib-Task. Keine inhaltliche Verhaltensänderung.

### `TerminalReplaySession` (Klasse)

- **Geänderte Methoden:** `WritePromptAsync` — gibt sofort abgeschlossene `CliPromptSubmission` zurück.

### `ScmCoordinatedTerminalSession` (Klasse)

- **Geänderte Methoden:** `WritePromptAsync` — koordinierte Schreibphase über `ScmTaskCoordinator` wird zur `Handover`-Task (== `TurnCompletion`, Konsolenmodus); `InputStarted` unverändert.

### `ScmE2ETerminalSessionFactory`-Hülle (App, Testing)

- **Geänderte Methoden:** `WritePromptAsync` — delegiert und reicht die Submission des inneren weiter.

### `AcpSessionViewModel` (ViewModel)

- **Geänderte Methoden:** `SendPromptAsync` — Busy-Vorprüfung über `IsTurnInFlight` mit verständlicher Rückmeldung; Leerung von `PromptInput` ausschließlich nach bestätigter Übergabe; Fehlerfall: Text bleibt erhalten + `ErrorMessage`; separate, eingriffslose Beobachtung des Turn-Ausgangs (Fehler → `ErrorMessage`, niemals Text-Rückwirkung).

### `TaskDetailViewModel` (ViewModel)

- **Geänderte Methoden:** `SelectPromptTemplateAsync` — awaitet `Handover` statt des vollen Turns; `SelectView`/`PromptTemplateSent` bei bestätigter Übergabe.

### `PromptScheduleDispatchService` (Service)

- **Geänderte Methoden:** `SendPromptAsync` — awaitet `Handover` statt des vollen Turns; Erfolgspfad (Plan-Löschung, `PromptSent`) an die bestätigte Übergabe gebunden.

### `ScmAcpPromptSessionAdapter` / `ScmPromptSessionAdapter` (Adapter)

- **Geänderte Methoden:** `WritePromptAsync` und `SendAccessProbeAsync` — awaiten `TurnCompletion` (mit `WaitAsync(ct)`) statt der bisherigen Gesamttask: verhaltensgleich, aber angepasst an den neuen Vertrag.

### `OrchestrationExecutionGateway` (Klasse)

- **Geänderte Methoden:** `SendPromptAsync` — awaitet `Handover`; `true` = bestätigte Übergabe; Exceptions außer `OperationCanceledException` → `false`.

### `OrchestrationMcpToolService` (Service)

- Keine Codeänderung am `delivered`-Ergebnis selbst nötig (entsteht durch die Gateway-Änderung); XML-/Kommentar-Präzisierung der `delivered`-Semantik.

### `Softwareschmiede.AcpTestServer` (Testserver-Programm)

- **Neu:** Env-Variable `ACP_TEST_PROMPT_LOG` — Pfad einer Datei, in die je eingehendem `session/prompt`-Request eine Zeile mit dem Prompttext geschrieben wird.

## Datenbankmigrationen

Keine.

## Validierungsregeln

| Feld / Objekt | Regel | Fehlerfall |
|---------------|-------|------------|
| `prompt` (unverändert) | Nicht leer/nicht whitespace | `ArgumentException` synchron — Übergabe nicht versucht |
| Turn-Zulassung (ACP) | Kein zweiter `session/prompt`, solange ein Turn in-flight ist | `InvalidOperationException` synchron vor dem ersten Transportbyte — Übergabe nicht bestätigt |

## Konfigurationsänderungen

Keine.

## Seiteneffekte und Risiken

- **Signatur-Ripple:** Die Vertragsänderung bricht kompiliertechnisch alle Implementierungen und Aufrufstellen — vollständige Migration in einem Durchgang nötig (inkl. aller Test-Fakes und Moq-Setups).
- **Verhaltensänderung Zeitsteuerung:** `PromptSent`/Plan-Löschung erfolgt nun bei Übergabe statt am Turn-Ende — das ist die fachlich gewollte Zielsemantik (Doppelzustellungsrisiko entfällt), aber eine echte Verhaltensänderung.
- **Verhaltensänderung Orchestrierung:** `delivered` wird früher gemeldet (bei Übergabe) — fachlich verbindlich gefordert.
- **Verhaltensänderung Promptvorlage:** `PromptTemplateSent` bei Übergabe statt Turn-Ende — gewollte Zielsemantik.
- **Unbeobachtete Turn-Fehler:** Wenn kein Aufrufer `TurnCompletion` awaitet, fault die Task unbeobachtet — in .NET (Core) ohne Prozessabsturz; die Session-interne Räumung ist davon unabhängig garantiert (`finally` in der internen Pipeline).
- **Busy-Ablehnung für SCM-Proben:** Eine Access-Probe, die in eine Race mit einem manuellen Prompt gerät, wird jetzt vertragsseitig abgelehnt statt sich zu überlappen — die Adapter-Logik behandelt das als nicht bestätigte Übergabe (bzw. verhindert den Fall über die Ready-Vorprüfung weitestgehend), was der Zielsemantik entspricht.
- **Testserver-Sequenzialität:** Der Prompt-Log-Nachweis muss zeitlich nach dem Turn-Abschluss ausgewertet werden (ein — fälschlich — gesendeter zweiter Request würde erst dann im Log erscheinen).
- Keine neuen Drittanbieter-Abhängigkeiten.

### Querschnittsliste (alle Verwendungsstellen des Prompt-Vertrags)

| Fundstelle | Entscheidung | Begründung |
|------------|-------------|------------|
| `AcpSessionViewModel.cs:203` | Migriert | UI-Schicht: Leerung bei bestätigter Übergabe — Kern des Schritts |
| `TaskDetailViewModel.cs:962` | Migriert | Promptvorlage: Erfolg = bestätigte Übergabe |
| `PromptScheduleDispatchService.cs:434` | Migriert | Zeitsteuerung: Erfolg = bestätigte Übergabe (Doppelzustellungsrisiko entfällt) |
| `ScmAcpPromptSessionAdapter.cs:227,265` | Migriert (awaitet `TurnCompletion`) | SCM-Zustellstatus bleibt Schritt-3-Thema; verhaltensgleiche Migration auf neuen Vertrag |
| `ScmPromptSessionAdapter.cs:255,301` | Migriert (awaitet `TurnCompletion`/`Handover` — im Konsolenpfad identisch) | wie oben; im Konsolenmodus sind beide Tasks ohnehin dieselbe |
| `IOrchestrationExecutionGateway.cs:84` | Migriert | Orchestrierung: `delivered` = bestätigte Übergabe — Kern des Schritts |
| `ScmEventOrchestrator.cs:435,932` | Bewusst unverändert | Ruft den Adapter (`IScmPromptSessionAdapter.WritePromptAsync`) auf, nicht den Session-Vertrag; Adapter-Schnittstelle bleibt `Task` und wird intern migriert |
| `TerminalControl.cs:376` | Bewusst unverändert | Direkte Tastatur-Eingaben (`WriteInputAsync`) — per Projektplan ausdrücklich kein Prompt-Vertragspfad |
| `AcpSession.cs:157` (`WritePromptAsync`-Weiterleitung) | Migriert | Implementierung des Vertrags selbst |
| Test-Fakes/Mocks (`ReplayableFakeAcpSession`, `ScmDispatchFixture`, `AiExecutionServiceAcpTests`, diverse Session-Tests) | Migriert | Signaturfolge |

## Umsetzungsreihenfolge

1. **`CliPromptSubmission` einführen + Verträge umstellen** (`ICliSession`, `IAcpSession` inkl. `IsTurnInFlight`)
   - Voraussetzungen: Keine
   - Beschreibung: Value Object anlegen; Signaturen und XML-Doku ändern.

2. **`AcpJsonRpcConnection`: Schreibphase/Antwortphase trennen** (`BeginRequestAsync`)
   - Voraussetzungen: Keine
   - Beschreibung: Interne Aufspaltung; `SendRequestAsync` bleibt bestehen.

3. **`AcpSession` umstrukturieren** (Zulassung, Busy-Ablehnung, interne Turn-Pipeline, `IsTurnInFlight`)
   - Voraussetzungen: Schritte 1–2
   - Beschreibung: Kern der Vertragsänderung im ACP-Modus.

4. **Konsolen-Implementierungen migrieren** (`PseudoConsoleSession`, `TerminalReplaySession`, `ScmCoordinatedTerminalSession`, `ScmE2ETerminalSessionFactory`)
   - Voraussetzungen: Schritt 1
   - Beschreibung: `CliPromptSubmission` mit identischer Handover-/Turn-Task zurückgeben.

5. **Aufrufschichten migrieren** (`AcpSessionViewModel`, `TaskDetailViewModel`, `PromptScheduleDispatchService`, beide SCM-Adapter, `OrchestrationExecutionGateway`/`OrchestrationMcpToolService`-Kommentar)
   - Voraussetzungen: Schritte 1–4
   - Beschreibung: fachliche Zielsemantik je Schicht gemäß Programmabläufen.

6. **Testserver erweitern** (`ACP_TEST_PROMPT_LOG`)
   - Voraussetzungen: Keine
   - Beschreibung: Logzeile je eingehendem `session/prompt`-Request.

7. **Bestehende Tests migrieren** (alle Signaturbrüche; mechanisch `await ….TurnCompletion` bzw. Submission-Rückgaben in Fakes/Mocks)
   - Voraussetzungen: Schritte 1–5
   - Beschreibung: Kompilierbarkeit und bisherige Assertions wiederherstellen.

8. **Neue Tests schreiben** (ViewModel-Unit-Tests, Integrationstests Übergabesignal + Busy-Ablehnung, Orchestrations-Semantik)
   - Voraussetzungen: Schritte 1–7
   - Beschreibung: gemäß Testplan unten.

9. **E2E-Erweiterung `E2E_AcpSessionMode`** + Screenshot-Nachweise
   - Voraussetzungen: Schritte 1–8
   - Beschreibung: Busy-Szenario in bestehende konsolidierte Methode integrieren.

10. **Voller Build, stabile Lane, OsInterface-Lane, Format-Check, reale E2E-Abnahme**
    - Voraussetzungen: Schritte 1–9

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `SendPrompt_ClearsInputImmediatelyAfterConfirmedHandover` | `AcpSessionViewModelTests` | Eingabefeld leer, sobald `Handover` bestätigt ist, obwohl der Turn noch offen ist (AK 1) |
| `SendPrompt_InputEditableDuringOpenTurn` | `AcpSessionViewModelTests` | Während offenem Turn kann neuer Text gesetzt werden; er bleibt unangetastet (AK 2) |
| `SendPrompt_HandoverFails_TextPreserved` | `AcpSessionViewModelTests` | Fehlgeschlagene Übergabe: Text erhalten, `ErrorMessage` gesetzt (AK 3) |
| `SendPrompt_TurnFailsAfterConfirmedHandover_InputStaysEmpty` | `AcpSessionViewModelTests` | Turn-Fehler nach bestätigter Übergabe: keine Text-Rückkehr (AK 4) |
| `SendPrompt_WhileTurnInFlight_PreventedWithMessage` | `AcpSessionViewModelTests` | Busy-Vorprüfung: verständliche Rückmeldung, Text erhalten, kein zweiter Session-Aufruf (AK 5) |
| `SendPrompt_ContractBusyRejection_TreatedAsFailedHandover` | `AcpSessionViewModelTests` | Vertragsseitige `InvalidOperationException` (Race) wird als nicht bestätigte Übergabe behandelt: Text erhalten (AK 5) |
| `SendPrompt_HandoverCompletesBeforeTurnEnd` | `AcpSessionTests` (neu, mit `FakeAcpAgent` `HoldPromptOpen`) | `Handover` completes, während `TurnCompletion` offen ist; `IsTurnInFlight` korrekt |
| `SendPrompt_SecondPromptDuringTurn_RejectedBeforeTransport` | `AcpSessionTests` (mit `FakeAcpAgent`) | Zweiter Aufruf wirft synchron `InvalidOperationException`; `FakeAcpAgent.Methods` enthält genau ein `session/prompt`; Echo/Eventlog unverändert; nach Turn-Abschluss erneuter Prompt zulässig |
| `SendPrompt_CallerCancellationAfterHandover_TurnContinues` | `AcpSessionTests` | `ct`-Abbruch nach bestätigter Übergabe beendet weder Turn noch in-flight-Zustand |
| Testserver-Integration: `SendPrompt_BusyRejection_TestServerSeesNoSecondPrompt` | `AcpSessionServiceTests` o. ä. (OsInterface) | Echter Testserver mit `ACP_TEST_BUSY:` + `ACP_TEST_PROMPT_LOG`: kein zweiter Request im Server-Log, Übergabe des zweiten Aufrufs nicht bestätigt, Echo/Pending konsistent, nach Turn-Abschluss erneut zulässig |
| Testserver-Integration: `SendPrompt_HandoverConfirmedDuringBusyDelay` | denselben | `Handover` ist bestätigt, während der Server-Turn noch in der 2,5-s-Verzögerung steht |
| `SendPrompt_DeliveredAtConfirmedHandover` (Semantik) | `OrchestrationMcpToolServiceTests` | `state=delivered`/`sent=true` sobald die Übergabe bestätigt ist, auch wenn der Turn noch läuft; Gateway-`false` bei Busy → `INTERNAL_ERROR` retriable, kein `delivered` |
| `SendPrompt_SuccessAtHandover_TurnFailureDoesNotReschedule` | `PromptScheduleDispatchServiceTests` | Bestätigte Übergabe + später fehlschlagender Turn: Plan gilt als versendet (kein erneutes Zustellen) |
| `ReplayableFakeAcpSession`-Erweiterung | `AcpSessionViewModelTests` | Steuerbare Handover-/Turn-TCS, `IsTurnInFlight`, konfigurierbare synchrone Ablehnung |

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `AcpSessionTests`, `AcpSessionTests_UserEcho`, `AcpSessionTests_SessionUpdateVariants` | Signaturänderung: `await session.SendPromptAsync(…)` → `await session.SendPromptAsync(…).TurnCompletion` |
| `PseudoConsoleSessionTests_WritePromptAsync` | Signaturänderung: await auf `Handover`/`TurnCompletion` |
| `PromptScheduleDispatchServiceTests` | Moq-/Fake-Setups auf neue Rückgabe; neue Semantik-Assertions |
| `ScmDispatchFixture` | Moq-Setups `WritePromptAsync` → `CliPromptSubmission` |
| `AiExecutionServiceAcpTests`, `ScmAcpPromptSessionAdapterTests`, `TaskDetailViewModelTests` | Fake-/Setup-Anpassungen |
| `OrchestrationMcpToolServiceTests`, Orchestrationstests unter `Infrastructure/Orchestration/` | Gateway-Fake-Semantik; ggf. Timing-Assertions |
| `TerminalReplaySessionTests`, `SimulatedPseudoConsoleProcessLauncherTests` | Signaturfolge |
| `AcpSessionViewModelTests` (bestehend) | `ReplayableFakeAcpSession` implementiert neuen Vertrag |

### E2E-Tests (primärer Funktionsnachweis)

| Priorität | Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium | Warum E2E nötig ist |
|-----------|----------|------------------------|-------------------------------|-------------------|
| Pflicht | Prompt absenden → Eingabefeld während 2,5-s-Busy-Turn sofort leer; Folgeprompt formulierbar; Sendeversuch während Turn verhindert mit Rückmeldung und erhaltenem Text; nach Turn-Abschluss erneut sendbar | `E2E_AcpSessionMode.cs` (Erweiterung der konsolidierten Methode) | AK 1, 2, 5 | Kern-Nutzerfluss des Schritts; nur im echten UI nachweisbar |
| Pflicht | Screenshot-Nachweise: leeres Eingabefeld während laufendem Turn; verständliche Busy-Rückmeldung mit erhaltenem Text | `E2E_AcpSessionMode.cs` + `CaptureEvidence` | AK 1, 5 | Sichtprüfungspflicht bei UI-Änderung |

Geometrische Assertions: Das Panel-Bounds-Assert (`AssertAcpElementsWithinPanelBounds`) existiert bereits im konsolidierten Lauf und bleibt; die neuen Anteile fügen keine neuen Container hinzu.

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `E2E_AcpSessionMode` | Erweiterung der bestehenden `ACP_TEST_BUSY:`-Strecke um Leerungs-/Formulierungs-/Verhinderungs-Nachweis und Screenshots |

## Akzeptanzszenarien

| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
|---|----------|----------|------------------|----------|-------------------|----------|
| 1 | Happy Path: Prompt absenden, Agent arbeitet lange | Nutzer betätigt Senden im ACP-Chat | Laufende ACP-Session, Eingabefeld gefüllt, kein Turn aktiv | Übergabe wird bestätigt; Agent arbeitet anschließend minutenlang weiter | Eingabefeld sofort leer; neuer Text kann sofort formuliert werden | Unit (`AcpSessionViewModelTests`), Integration (`AcpSessionTests`), E2E + reale Abnahme |
| 2 | Sendeversuch während laufendem Turn (inkl. Permission-Wartezustand) | Nutzer betätigt Senden erneut | Turn in-flight (auch während Permission) | Vorprüfung/Vertrag verhindert Versand | Verständliche Rückmeldung; Text vollständig erhalten; kein zweiter `session/prompt` beim Agenten | Unit, Integration (Fake + Testserver), E2E |
| 3 | Technische Übergabe schlägt fehl | Nutzer betätigt Senden | Session-Verbindung bricht vor/während des Schreibens | Schreibvorgang fault | Text bleibt erhalten bzw. wiederhergestellt; verständliche Fehlermeldung | Unit (`HandoverFails`) |
| 4 | Turn schlägt nach bestätigter Übergabe fehl | Agentenfehler/Abbruch nach erfolgreichem Transport | Übergabe bestätigt, Turn läuft | Turn fault | Abgesendeter Text erscheint **nicht** wieder im Eingabefeld | Unit (`TurnFailsAfterConfirmedHandover`) |
| 5 | Orchestrations-`send_prompt` bei laufendem Turn | MCP-Aufruf `send_prompt` mit `confirm:true` | Turn in-flight | Gateway erhält vertragsseitige Ablehnung | Kein `delivered`; retriable Fehler (`INTERNAL_ERROR`); bei freiem Turn `delivered` bereits während der Turn noch läuft | `OrchestrationMcpToolServiceTests` |

## Offene Punkte

Keine.
