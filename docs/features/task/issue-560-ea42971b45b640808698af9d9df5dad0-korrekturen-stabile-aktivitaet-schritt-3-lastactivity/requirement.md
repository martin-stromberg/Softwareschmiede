# Übersetzte Anforderung — Schritt 3: Persistente Aktivitätserfassung

## Fachlicher Kern
Jede Aufgabe erhält den persistenten, nullable Fachwert `LastActivityUtc`: den UTC-Zeitpunkt der letzten bestätigten Übergabe eines fachlichen Chat-Prompts an die Agentensitzung. Der Wert ist historisch, überlebt Prozess- und Anwendungsende und darf pro Aufgabe niemals rückwärtslaufen.

## Fachliche Beobachtungs-/Verarbeitungseinheit
Eine erfolgreiche Übergabe eines fachlichen Prompts genau einer Aufgabe an genau eine aktive Agentensitzung. Auslöser ist ausschließlich das aus Schritt 2 bekannte Übergabeergebnis (`CliPromptSubmission.Handover` erfolgreich), nicht Klick, Versuch, Turn-Ende oder empfangene Ausgabe.

## Auslösende fachliche Aufrufschichten
1. manuelle ACP-UI-Prompts,
2. Promptvorlagen,
3. initiale Issue-Aufbereitungs-Analyse-Prompts,
4. SCM-/Issue-/PR-Folgeprompts mit Ereignisinhalt,
5. zeitgesteuerte Prompts,
6. tatsächlich versendete Orchestrierungs-Prompts über MCP-`send_prompt` (`OrchestrationMcpToolService`/`IOrchestrationExecutionGateway`).

## Verbindliche Ausschlüsse
Keine Aktualisierung durch Zugriffs-/Kanalproben, maschinelle SCM-Korrektur-Steuerinteraktionen, direkte Tastatur-/Paste-Eingaben in Konsolen-Terminals (`WriteInputAsync`), nicht übergebene Orchestrierungsaufrufe (`NOT_RUNNING`, Confirmation-Challenge, verweigerte/nicht bestätigte Ausführung, Gateway `false`/Übergabefehler), Antworten, Streaming, Tool-Ausgaben, Heartbeats, Statuswechsel, Protokollinteraktionen, Busy-Ablehnungen oder erfolglose Versendungen.

## Monotonie und Persistenz
Bei konkurrierenden oder verspäteten Schreibvorgängen bleibt atomar der höchste bekannte UTC-Wert erhalten. Naiver Read-Modify-Write ist unzulässig. Die Persistenz folgt der DbContext-Unix-ms-Konvention (1 ms). Beim Beenden eines CLI-Prozesses wird der Wert niemals zurückgesetzt.

## Migration und Backfill
Eine per EF-Core-CLI erzeugte, upgrade-sichere Migration ergänzt das nullable Feld nicht destruktiv. Backfill für Bestandsdaten: `LastActivityUtc = LastCliStartUtc ?? CreatedAt`. Diese Näherung nutzt den letzten CLI-Start als besten bisher persistierten Aktivitätsnäherungswert; sie kann reine Start-/Wiederherstellungszeitpunkte enthalten und frühere tatsächliche Prompt-Übergaben nicht exakt rekonstruieren. Die Grenze ist dokumentiert.

## Zustellsemantik
- Zeitsteuerung: bestätigte Übergabe schließt den Plan als zugestellt ab (`PromptSent`, Protokoll, kein Redelivery auch bei späterem Turn-Fehler); nur fehlgeschlagene/unbestätigte Übergabe inklusive Busy behält die Wiederholungslogik.
- SCM: `Zugestellt` bei bestätigter Übergabe auch bei späterem Turn-Fehler; `ZustellungUngewiss` nur bei unbestätigter/abgebrochener Transportübergabe/Vorprüfungsfehler; Busy ist nicht bestätigt.
- Orchestrierung: nur erfolgreich versendeter und bestätigt übergebener `send_prompt` aktualisiert `LastActivityUtc` und darf `delivered` melden; Busy niemals als Erfolg.

## Scope-Klärung
### Scope-Ausschlüsse
- Keine UI-Änderung und kein E2E-Nachweis — Status: bestätigt durch den geprüften Projektplan.
- Direkte Konsolen-Tastatur-/Paste-Eingaben zählen nicht als Aktivität — Status: bestätigt durch Vorgehensentscheidung 2 des Projektplans.
- Keine Sortierumstellung in diesem Schritt (Bestandteil von Schritt 4) — Status: bestätigt durch Projektplan.

## Akzeptanzkriterien
Die Akzeptanzkriterien 1–11 aus `docs/projects/task/issue-560-ea42971b45b640808698af9d9df5dad0-korrekturen-stabile-aktivitaet/project-plan.md`, Zeilen 189–201, gelten vollständig und unverändert.
