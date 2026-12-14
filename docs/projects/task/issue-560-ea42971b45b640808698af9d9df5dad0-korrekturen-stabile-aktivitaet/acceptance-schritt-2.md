# Abnahmeprüfung – Entwicklungsschritt 2

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

Keine.

## Hinweise

Unabhängige fachliche Abnahme des vollständigen Schritt-Diffs gegen den Projekt-Basisbranch sowie der relevanten Quell- und Testdateien. Build-, Test-, E2E- und Formatnachweise wurden zusätzlich vom Orchestrator unabhängig reproduziert: vollständiger Projektmappe-Build mit 0 Fehlern und 0 Warnungen, stabile Lane 3498 erfolgreich/0 Fehler/3 plattformspezifisch übersprungen, IntegrationTests 477/477, ACP-Integrationstests 19/19, konsolidierter `E2E_AcpSessionMode` 1/1 und `dotnet format Softwareschmiede.slnx --verify-no-changes` ohne Befund. Die beiden Abnahme-Screenshots `19-acp-prompt-leerung-sofort-leer.png` und `20-acp-prompt-leerung-waehrend-busy.png` wurden einzeln sichtgeprüft.

**Zentrale Befunde:**

- `AcpSessionViewModel.SendPromptAsync` leert `PromptInput` unmittelbar nach bestätigter `Handover` und wartet dafür nicht auf `TurnCompletion`; die Eingabe bleibt während eines offenen Turns editierbar.
- Fehler vor oder während der Übergabe sowie synchrone vertragsseitige Ablehnungen lassen den formulierten Text unverändert; ein späterer Turn-Fehler oder Abbruch restauriert bereits gesendeten Text nicht.
- `AcpSession` setzt und prüft den in-flight-Zustand atomar unter `_sync`, bevor Echo, Statusänderung oder erstes Transportbyte entstehen. Dadurch ist ein zweiter `session/prompt` während eines laufenden Turns für alle fünf Aufrufschichten ausgeschlossen.
- Der gemeinsame Vertrag `CliPromptSubmission` trennt `Handover` und `TurnCompletion` auf `ICliSession.WritePromptAsync`/`IAcpSession.SendPromptAsync`; UI, Promptvorlagen, Zeitsteuerung, SCM-Adapter und Orchestrierungs-Gateway sind darauf migriert.
- `OrchestrationExecutionGateway` meldet erfolgreiche Zustellung nach bestätigter Transportübergabe; Busy/Fehlschlag wird nicht als `delivered` ausgegeben.
- Der Integrationstest am echten ACP-Testserver weist über `ACP_TEST_PROMPT_LOG` nach, dass der Server einen vertragsseitig abgelehnten zweiten Prompt nie sieht; der konsolidierte E2E-Test deckt Leerung, Editierbarkeit, Busy-Rückmeldung und Texterhalt sichtbar ab.

**Nicht blockierende Restrisiken/Beobachtungen:**

1. Es gibt keinen direkten Unit-/Integrationstest des realen `OrchestrationExecutionGateway`, der die Rückgabe vor `TurnCompletion` beweist; die Verdrahtung ist code-sichtbar trivial korrekt, und die Bausteine sind separat bewiesen. Für Schritt 3 wird ein kleiner ergänzender Gateway-Test empfohlen.
2. Eine seltene SCM-Access-Probe kann nach bestandener Ready-Prüfung auf die vertragsseitige Busy-Ablehnung treffen. Das Ergebnis bleibt fachlich korrekt (niemals `Zugestellt`, keine Aktivität) und die differenzierte Zustellsemantik ist ausdrücklich Schritt-3-Thema.
3. Bei einem Transport-Schreibfehler kann ein lokales Benutzer-Echo im Chat stehen bleiben, obwohl der Prompt nicht transportiert wurde. Der Eingabetext bleibt erhalten; dieses Bestandsverhalten wurde nicht verschärft und ist ein erwägenswertes separates Follow-up.
4. In Aufrufschichten, die nur `Handover` awaiten, kann ein faultender `TurnCompletion`-Task unbeobachtet bleiben; praktisch ohne Verhaltensfolge.
5. Die Promptvorlagen-Busy-Rückmeldung ist auf Vertragsebene erkennbar (Exception statt stiller Erfolg), aber UI-seitig nur begrenzt sichtbar; dies ist verhaltensgleich zum Bestand und keine Pflichtverletzung.
