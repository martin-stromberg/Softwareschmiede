# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan vollständig

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| AK 1: Eingabefeld sofort leer nach Absenden, auch bei langem Turn | `AcpSessionViewModel` leert nach `await submission.Handover`; `AcpSession` bestätigt Handover nach vollständigem Frame-Schreibvorgang | Unit `SendPrompt_ClearsInputImmediatelyAfterConfirmedHandover`; Integration `SendPrompt_HandoverCompletesBeforeTurnEnd` + Testserver-`ACP_TEST_BUSY:`; E2E mit Screenshot | Abgedeckt |
| AK 2: Während Agentenantwort neuen Text eingeben | Eingabefeld bleibt editierbar (`IsInputEnabled` unverändert); Leerung nur bei bestätigter Übergabe | Unit `SendPrompt_InputEditableDuringOpenTurn`; E2E (Folgeprompt formulierbar) | Abgedeckt |
| AK 3: Fehlgeschlagene technische Übergabe → Text erhalten/wiederhergestellt | Leerung erfolgt ausschließlich nach bestätigter Übergabe; Fehlerfall leert nie | Unit `SendPrompt_HandoverFails_TextPreserved` | Abgedeckt |
| AK 4: Späterer Turn-Fehler/Abbruch → keine Text-Rückkehr | Turn-Beobachtung ist wirkungslos auf `PromptInput`; Vertrag trennt die Phasen | Unit `SendPrompt_TurnFailsAfterConfirmedHandover_InputStaysEmpty`; Integration `SendPrompt_CallerCancellationAfterHandover_TurnContinues` | Abgedeckt |
| AK 5: Sendeversuch während laufendem Turn verhindert, verständliche Rückmeldung, Text erhalten | `IsTurnInFlight`-Vorprüfung in der UI + atomare vertragsseitige Busy-Ablehnung in `AcpSession` vor dem ersten Transportbyte | Unit `SendPrompt_WhileTurnInFlight_PreventedWithMessage` + `SendPrompt_ContractBusyRejection_TreatedAsFailedHandover`; Integration `SendPrompt_SecondPromptDuringTurn_RejectedBeforeTransport` (Fake, `Methods`-Assertion) + Testserver (`ACP_TEST_PROMPT_LOG`, Echo-/Pending-Konsistenz, Wiederzulässigkeit nach Turn-Abschluss); E2E | Abgedeckt |
| Verbindliche `delivered`-Korrektur der Orchestrierung | Gateway awaitet nur `Handover`; `false` bei nicht bestätigter Übergabe → `INTERNAL_ERROR` retriable | `OrchestrationMcpToolServiceTests` `SendPrompt_DeliveredAtConfirmedHandover` inkl. Busy-Pfad | Abgedeckt |
| Vertrag für alle fünf Aufrufschichten | Gemeinsamer Vertrag `ICliSession`/`IAcpSession`; Querschnittsliste mit Migration je Schicht | Schichttests + Migrationstests | Abgedeckt |

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Prompt absenden → sofortige Leerung während Busy-Turn (AK 1) | `E2E_AcpSessionMode`-Erweiterung, `ACP_TEST_BUSY:`-Strecke + Screenshot | Abgedeckt |
| Folgeprompt während Turn formulierbar (AK 2) | dieselbe Strecke | Abgedeckt |
| Sendeversuch während Turn verhindert mit Rückmeldung, Text erhalten (AK 5) | dieselbe Strecke (inkl. Permission-Wartezustand, in dem `IsAgentWorking` falsch läge, `IsTurnInFlight` aber nicht) + Screenshot | Abgedeckt |
| Geometrische Assertions | Bestehendes `AssertAcpElementsWithinPanelBounds` im selben konsolidierten Lauf; keine neuen Container | Abgedeckt |

## Geprüfte Risikopunkte (stichprobenartig vertieft)

- **Atomizität:** Check+Set von `_turnInFlight` unter dem `_sync`-Lock — erfüllt „atomar vor dem ersten Transportbyte"; die Ablehnung erfolgt vor Echo und Statusänderung → Echo-/Pending-Konsistenz per Konstruktion.
- **In-flight-Unabhängigkeit vom Aufrufer-await:** interne Turn-Pipeline ohne caller-`ct` in der Antwortphase erfüllt die Anforderung; `ct` nur in der Schreibphase — exakt die Projektplan-Grenze.
- **Terminales Ende:** Verbindungsende fault alle pending Requests → Pipeline finally räumt in-flight → erneute Prompts scheitern dann am disposed/beendeten Zustand, nicht an einer verklemmten Busy-Sperre.
- **Kein Totpunkt bei Permission:** `IsTurnInFlight` bleibt während Permission-Warten `true` — die verhinderte Absendung im Permission-Zustand ist vertraglich korrekt, weil der Turn erst mit der `session/prompt`-Response endet.
- **Konsolenpfad:** `Handover == TurnCompletion` entspricht exakt dem bisherigen Rückgabepunkt; keine neue Turn-Erkennung — konform zum Scope-Ausschluss.
- **Adapter-Verhaltensgleichheit:** `WaitAsync(ct)` auf `TurnCompletion` erhält das bisherige Abbruchverhalten der SCM-Pfade; die Zustellstatus-Differenzierung bleibt bewusst Schritt 3 vorbehalten (dokumentierter Scope-Ausschluss 4).
- **Unbeobachtete Turn-Fehler:** interne `finally`-Räumung ist await-unabhängig; .NET-(Core-)Task-Unobserved ist nicht prozessfatal — Risiko benannt und begrenzt.
- **Keine wirkungslose Benutzeraktion:** Der Sende-Button bleibt bewusst aktiv klickbar; der Klick erzeugt die geforderte verständliche Rückmeldung statt wirkungslos deaktiviert zu sein.

## Querschnittsliste

Alle elf Fundstellen aus `inventory.md` (Querschnittsliste) erscheinen im Plan mit Entscheidung und Begründung; die beiden „Bewusst unverändert"-Entscheidungen (`ScmEventOrchestrator`-Aufrufstellen über die unveränderte Adapter-Schnittstelle, `TerminalControl`-Direkteingaben) sind nachvollziehbar begründet.

## Fehlende oder unvollständige Planbestandteile

Keine.
