# Übersetzte Anforderung – Sofortiges Leeren der Prompt-Eingabe bei erfolgreicher Übergabe (Issue #560, Schritt 2)

## Ausgangslage

Sendet die Anwenderin im ACP-Chat einen Prompt ab, bleibt der Text heute im Eingabefeld stehen, bis der komplette Agenten-Turn endet (`stopReason`), weil der await von `AcpSession.SendPromptAsync` erst am Turn-Ende zurückkehrt. Es existiert kein vom Turn-Ergebnis getrenntes Übergabesignal. Zusätzlich ist `AcpSession` intern nicht überlappungssicher (`_pendingUserEcho` als Einzelfeld, Pending-Interaction-Verwaltung): ein zweiter `session/prompt`-Request während eines laufenden Turns ist vertragsseitig nicht ausgeschlossen.

## Fachliche Zusammenfassung

Der gemeinsame Prompt-Vertrag (`ICliSession.WritePromptAsync` / dahinter `IAcpSession.SendPromptAsync`) wird um eine explizite **Übergabephase** mit einem dem einzelnen Prompt-Aufruf zugeordneten **Übergabe-Ergebnis** (bestätigt/fehlgeschlagen) erweitert, getrennt vom späteren Turn-Ergebnis. Das UI (`AcpSessionViewModel`) leert das Eingabefeld unmittelbar bei **bestätigter** Übergabe (ACP: erfolgreich abgeschlossener Transport-Schreibvorgang des korrelierten `session/prompt`-Frames unter dem Write-Lock; Konsole: abgeschlossenes Schreiben der Prompt- plus Submit-Bytes in den ConPTY-Eingabestrom) — nicht erst am Turn-Ende. Bei **fehlgeschlagener** Übergabe bleibt der Text erhalten bzw. wird wiederhergestellt. Ein späterer Turn-Fehler oder -Abbruch hat keinerlei Rückwirkung auf den Eingabetext. `AcpSession` lehnt jeden zweiten `session/prompt`-Aufruf, solange ein Turn in-flight ist, atomar vor dem ersten Transportbyte als busy/nicht übergabefähig ab (Übergabe-Ergebnis fehlgeschlagen/nicht bestätigt) — für alle fünf fachlichen Aufrufschichten gleichermaßen. Die Orchestrierungs-`delivered`-Semantik (MCP-`send_prompt`, `OrchestrationMcpToolService`) wird verbindlich an die bestätigte Transportübergabe gebunden statt ans Turn-Ende.

## Fachlicher Scope

- **Verarbeitungseinheit:** ein einzelner Prompt-Sendeversuch (ein Aufruf des Prompt-Vertrags) gegen eine Agentensitzung, in zwei getrennten Phasen: Übergabephase (Transport) und Turn-Phase (Abarbeitung bis `stopReason`).
- **Auslösende Ereignisse:** Nutzeraktion „Prompt absenden" im ACP-Eingabefeld; außerdem dieselben Vertragsaufrufe aus den übrigen vier fachlichen Aufrufschichten (Promptvorlagen, Zeitsteuerung, SCM-Adapter, smarte Orchestrierung/MCP-`send_prompt`).
- **Erwartete Wirkung:** Das Eingabefeld ist sofort nach erfolgreicher Übergabe leer, während der Agent weiterarbeitet; die Anwenderin kann sofort einen Folgeprompt formulieren. Bei fehlgeschlagener technischer Übergabe geht der formulierte Text nicht verloren. Ein Sendeversuch während eines laufenden Turns wird mit verständlicher Rückmeldung verhindert, der Text bleibt vollständig erhalten. Orchestrations-`send_prompt` meldet `state=delivered`, sobald die Übergabe bestätigt ist, auch wenn der Turn noch läuft.
- **Umgang mit fehlenden Objekten:** Keine neuen fachlichen Objekte — bestehende Sessions/Verbindungen werden wiederverwendet. Endet Session/Verbindung terminal, endet ein etwaiger in-flight-Zustand mit.
- **Scope-Ausschlüsse:**
  - Keine parallelen `session/prompt`-Requests pro ACP-Session — der zweite Versand während eines Turns wird verhindert statt in eine Warteschlange gestellt (Status: bestätigt durch Vorgehensentscheidung 6 des Projektplans).
  - Der Konsolenmodus erhält keine neue Turn-Erkennung/Busy-Ablehnung; die bestehende Koordinierung/Serialisierung des Konsolenpfads bleibt maßgeblich (Status: bestätigt durch Projektplan, Entscheidung 1/6).
  - Das Turn-Ergebnis (Erfolg/Fehler/Abbruch nach bestätigter Übergabe) hat keine Rückwirkung auf den Eingabetext — kein Wiederherstellen des abgesendeten Textes bei Turn-Fehlern (Status: bestätigt durch Akzeptanzkriterium 4).

## Verbindliches Verhalten bei Sendeversuch während eines laufenden Turns

Der Versand wird mit verständlicher Rückmeldung verhindert; der Text bleibt vollständig erhalten. Das Formulieren des Folgeprompts ist jederzeit möglich, da das Feld nach erfolgreicher Übergabe des vorherigen Prompts frei ist. Die Verhinderung ist nicht nur UI-Disziplin: `AcpSession` lehnt jeden zweiten `session/prompt`-Aufruf, solange ein vorheriger Turn in-flight ist, vertragsseitig und atomar vor dem ersten Transportbyte ab. Der in-flight-Zustand besteht unabhängig davon, ob der jeweilige Aufrufer noch auf das Turn-Ende wartet, und endet frühestens mit dem korrelierten Turn-Abschluss bzw. einem terminalen Session-/Verbindungsende; es entstehen niemals parallele `session/prompt`-Requests einer ACP-Session. Die UI zeigt die verständliche Rückmeldung zusätzlich bereits möglichst früh (bekannter in-flight-Zustand), muss aber die vertragsseitige Ablehnung in jedem Fall korrekt als nicht bestätigte Übergabe behandeln.

## Verbindliche Korrektur der Orchestrierungs-`delivered`-Semantik

Das heutige MCP-Ergebnis `state=delivered`/`sent=true` (`OrchestrationMcpToolService` ca. Z. 964) ist kein reines Übergabesignal, weil der await von `OrchestrationExecutionGateway.SendPromptAsync` im ACP-Modus erst nach dem vollen Turn endet. Nach der Vertragsänderung muss `state=delivered` verbindlich an die **bestätigte Transportübergabe** gebunden sein: Ein erfolgreiches `send_prompt` meldet „delivered", sobald die Übergabe bestätigt ist, auch wenn der Turn danach noch läuft oder später fehlschlägt; ein nach bestätigter Übergabe fehlschlagender Turn ändert das bereits gemeldete Übergabe-Ergebnis nicht mehr. `NOT_RUNNING`, Confirmation-Challenges, verweigerte Aktionen und `INTERNAL_ERROR` bei fehlgeschlagener Übergabe bleiben unverändert keine Übergabeerfolge.

## Akzeptanzkriterien

1. Nach dem Absenden ist das Eingabefeld sofort leer, auch wenn der Agent anschließend noch lange arbeitet.
2. Während der Agent auf den vorherigen Prompt antwortet, kann bereits neuer Text eingegeben werden.
3. Schlägt die technische Übergabe fehl, bleibt der ursprüngliche Text erhalten oder wird wiederhergestellt.
4. Ein späterer Fehler oder Abbruch im bereits angenommenen Turn führt nicht dazu, dass der abgesendete Text erneut im Eingabefeld erscheint.
5. Das Verhalten bei einem weiteren Sendeversuch während eines laufenden Turns ist wie oben definiert und durch Tests abgesichert (Verhinderung mit verständlicher Rückmeldung, Text bleibt erhalten).

## Betroffene Klassen und Komponenten

- Prompt-Übergabe: `AcpSession`, `AcpJsonRpcConnection`, `IAcpSession`-/`ICliSession`-Vertrag
- ACP-Chat-UI: `AcpSessionViewModel` (Leerung/Wiederherstellung/Busy-Rückmeldung)
- Smarte Orchestrierung: `OrchestrationMcpToolService`, `IOrchestrationExecutionGateway` (`delivered`-Semantik)
- Weitere Aufrufschichten (Nutzer des Vertrags): `TaskDetailViewModel` (Promptvorlagen), `PromptScheduleDispatchService` (Zeitsteuerung), SCM-Prompt-Adapter
- Tests: `AcpSessionViewModelTests` mit `ReplayableFakeAcpSession`, Integrationstests am echten `AcpSession`/Testserver-Pfad inkl. Busy-Ablehnungstest (`ACP_TEST_BUSY:`-Szenario), konsolidierter `E2E_AcpSessionMode` inkl. Screenshot-Nachweis
- E2E-Testserver-Infrastruktur: `Softwareschmiede.AcpTestServer` (`ACP_TEST_BUSY:`-Szenario, ggf. Erweiterung um Beobachtbarkeit des zweiten Requests)

## Implementierungsansatz (grober Rahmen)

- Die aktuelle Kapselung von `AcpSession.SendPromptAsync` (await endet erst mit `stopReason`) wird aufgetrennt/ergänzt: ein dem Aufruf zugeordnetes Übergabe-Ergebnis (bestätigt nach erfolgreichem Transport-Schreibvorgang bzw. fehlgeschlagen bei Ausnahme/Abbruch vor oder während des Schreibens inkl. Busy-Ablehnung) plus das bisherige, spätere Turn-Ergebnis. Die konkrete Form (Ergebnisobjekt mit getrennt await-baren Anteilen o. ä.) ist Implementierungssache; verbindlich ist die aufrufbezogene Korrelation.
- `AcpSession` erhält eine atomare Turn-Zulassungsprüfung (in-flight-Zustand), die einen zweiten `session/prompt`-Transport vor dem ersten Transportbyte ablehnt; der Zustand endet mit dem korrelierten Turn-Abschluss oder terminalem Session-/Verbindungsende.
- `AcpSessionViewModel` leert das Eingabefeld ausschließlich bei bestätigter Übergabe; bei fehlgeschlagener Übergabe bleibt der Text erhalten bzw. wird wiederhergestellt; bei Busy zeigt es frühzeitig eine verständliche Rückmeldung.
- `OrchestrationExecutionGateway`/`OrchestrationMcpToolService` binden `delivered` an die bestätigte Übergabe statt ans Turn-Ende.

## Konfiguration

Keine Konfigurierbarkeit vorgesehen.

## Offene Fragen

Keine — alle fachlichen Entscheidungen sind durch die Vorgehensentscheidungen 1 und 6 des Projektplans (`docs/projects/task/issue-560-ea42971b45b640808698af9d9df5dad0-korrekturen-stabile-aktivitaet/project-plan.md`) verbindlich getroffen.
