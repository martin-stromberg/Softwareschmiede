# Projektplan-Check

## Ergebnis

**Status:** Projektplan vollständig

## Abgleich Anforderung ↔ Entwicklungsschritte

| Anforderung/Aspekt | geplant in | Bewertung |
|---|---|---|
| Aufgabenliste 1: Datums-Modus mit Reihenfolge `SortTimestamp` desc → `Priority` asc → `Title` asc → `Id` asc | Schritt 4, inkl. Unit-Test-Anpassung und konsolidiertem E2E-Nachweis | Vollständig; die Priorität wirkt nur noch innerhalb auf Persistenzgenauigkeit gleicher Zeitstempel. |
| Aufgabenliste 2: kein Springen allein durch Statuswechsel „läuft“ ↔ „wartet auf Eingabe“ | Schritt 4, Stabilitätsanforderungen und Akzeptanzkriterien 1–2 | Vollständig; gruppierte Modi bleiben begründet unverändert und sind davon nicht betroffen. |
| Aufgabenliste 3: keine Rückkehr auf `CreatedAt` nach Prozessende; `LastActivityUtc` wird nie zurückgesetzt | Schritt 3, Schritt 4 | Vollständig. |
| Aufgabenliste 4/5: erfolgreiche fachliche Prompt-Übergabe aktualisiert `LastActivityUtc`; Ausgaben, Streaming, Heartbeats und technische Protokollinteraktionen niemals | Vorgehensentscheidungen 1–2, Schritt 3 inkl. positiver und negativer Tests | Vollständig. |
| Aufgabenliste 6: parallele Aufgaben sortieren nur bei neuem fachlichem Prompt um | Schritt 3 (Aktivitätsquelle), Schritt 4 (Sortierung) | Vollständig. |
| Aufgabenliste 7: deterministisch stabile Reihenfolge bei Zeitstempel-Gleichstand | Vorgehensentscheidung 4, Schritt 4 | Vollständig; 1-ms-Persistenzgenauigkeit und Tie-Breaker-Kette sind berücksichtigt. |
| Aufgabenliste 8: upgrade-sichere Migration ohne Datenverlust und mit dokumentiertem Initialwert | Vorgehensentscheidung 5, Schritt 3 | Vollständig; Backfill `LastCliStartUtc ?? CreatedAt`, dessen Grenzen und der Migrationstest sind festgelegt. |
| Neues historisches Feld `LastActivityUtc`; `LastCliStartUtc` verliert die Sortiersemantik, darf technisch bestehen bleiben | Vorgehensentscheidung 4, Schritte 3–4 | Vollständig. |
| Aktivitätszeitpunkt erst nach erfolgreicher Übergabe, nicht bei Klick/Versuch und nicht erst am Turn-Ende | Vorgehensentscheidung 1, Schritte 2–3 | Vollständig; der Transport-Schreibvorgang ist verbindlich definiert und vom Turn-Ergebnis getrennt. |
| Klassifikation automatischer Prompts: initialer Analyse-Prompt, SCM-/Issue-/PR-Folgeprompts und zeitgesteuerte Prompts zählen; technische Proben und Korrektur-Steuerinteraktionen nicht | Vorgehensentscheidung 2, Schritt 3 | Vollständig; das Umsortier-Risiko ist bewertet und der Verzicht auf eine benutzer-/systeminitiierte Unterscheidung ist begründet. |
| Fünfte fachliche Aufrufschicht seit `d7a09505`: Orchestrierungs-MCP-`send_prompt` zählt nur bei tatsächlich bestätigter Übergabe | Vorgehensentscheidungen 1–2, Schritte 2–3 | Vollständig und konsistent; Confirmation-Challenges, `NOT_RUNNING`, verweigerte/pausierte Aktionen und fehlgeschlagene Übergaben zählen nicht. |
| Verbindliche MCP-`delivered`-Semantik: `state=delivered` bedeutet bestätigte Transportübergabe, nicht Turn-Ende | Schritt 2 | Vollständig; die Korrektur ist eine notwendige Folge der Übergabe-/Turn-Trennung und widerspruchsfrei beschrieben. |
| Monotonie: kein Rückwärtslaufen bei konkurrierenden oder verspäteten Schreibvorgängen; atomare Maximum-Aktualisierung/Serialisierung | Vorgehensentscheidung 4, Schritt 3 inkl. Test | Vollständig. |
| UI-/Dokumentationskonsistenz: „Datum“ bedeutet letzte fachliche Chat-Aktivität, nicht CLI-Start oder Erstellung | Schritt 4 | Vollständig; einschließlich der verbindlich zu dokumentierenden Ausnahme direkter Konsolen-Tastatur-/Paste-Eingaben. |
| Direkte Tastatur-/Paste-Eingaben im Konsolen-Terminal zählen nicht als Aktivität | Vorgehensentscheidung 2, Schritte 3–4 | Vollständig als begründete, enge und dokumentationspflichtige Auslegung; ein Negativtest ist vorgesehen. |
| Eintragsart-Symbole 1–4: Agent, Benutzer, Denkspur und Tool einheitlich theme-tauglich über Dynamic Resource, in beiden Themes nachgewiesen | Schritt 1 | Vollständig. |
| Semantische Tool-Statusfarben bleiben getrennt und müssen ebenfalls in beiden Themes erkennbar sein | Schritt 1, Akzeptanzkriterium 5 und Testarten | Vollständig; eigener Nachweis ist vorgesehen. |
| Prompt-Eingabe 1–2: sofortiges Leeren nach bestätigter Übergabe; Folgeprompt während des Turns formulierbar | Schritt 2 | Vollständig. |
| Prompt-Eingabe 3–4: Text bleibt bei fehlgeschlagener Übergabe erhalten; späterer Turn-Fehler/Abbruch holt erfolgreich gesendeten Text nicht zurück | Schritt 2 | Vollständig. |
| Prompt-Eingabe 5: Verhalten bei erneutem Senden während eines laufenden Turns ist definiert und abgesichert | Vorgehensentscheidungen 1 und 6, Schritt 2, Schritt 3 | Vollständig; vertragsseitige ACP-Busy-Ablehnung gilt einheitlich für alle fünf Aufrufschichten. |
| Vertragsseitige ACP-Busy-Ablehnung ohne Widerspruch zur Transportdefinition | Vorgehensentscheidungen 1 und 6 | Vollständig; bei Busy wird der Transport-Schreibvorgang vertragsseitig gar nicht begonnen, daher kann keine erfolgreiche Übergabe entstehen. Die Transportdefinition bleibt unverändert. |
| Folgen der Busy-Ablehnung für UI, `LastActivityUtc`, Zeitsteuerung, SCM und MCP | Vorgehensentscheidung 6, Schritte 2–3 | Vollständig; UI erhält Rückmeldung und Text, `LastActivityUtc` bleibt unverändert, Zeitsteuerung behält den Plan ohne `PromptSent`, SCM erhält kein `Zugestellt`, MCP kein `state=delivered`. |
| Zeitsteuerung: keine Doppelzustellung nach bestätigter Übergabe bei späterem Turn-Fehler; Wiederholung nur bei fehlgeschlagener Übergabe | Schritt 3, verbindliche Zustellsemantik und Tests | Vollständig. |
| SCM-Zustellung: `Zugestellt` bei bestätigter Übergabe unabhängig vom Turn-Ausgang; `ZustellungUngewiss` nur bei unbestätigter/abgebrochener Transportübergabe | Schritt 3, verbindliche Zustellsemantik und Tests | Vollständig. |
| Zeitmarken 1–2: genau eine eigene Zeitmarke vor der ersten Ausgabe einer neuen Minute, keine weiteren in derselben Minute | Schritt 5 | Vollständig. |
| Zeitmarken 3: Streaming-Chunks überladen den Verlauf nicht; bei Minutenüberschreitung genau eine neue Zeitmarke | Schritt 5, inkl. zulässigem Bruch des Chunk-Mergings | Vollständig und testbar. |
| Zeitmarken 4: nach Reattach/Hydratisierung dieselben Zeitmarken an denselben Positionen | Vorgehensentscheidungen 7–8, Schritt 5 | Vollständig; die Ableitung ist eine reine Funktion des Ereignisstroms und läuft durch denselben Pfad wie die Live-Anzeige. |
| Zeitmarken 5: Minutenbildung aus lokaler Benutzerzeit auf Basis von `TimestampUtc`; Datum bei Verlaufsbeginn/Tageswechsel erkennbar | Vorgehensentscheidung 7, Schritt 5 | Vollständig; Format und Zeitzonengrundsatz sind festgelegt. |
| Zeitmarken 6: lesbare/theme-taugliche Darstellung in beiden Themes | Schritt 5, Akzeptanzkriterien und Testarten | Vollständig. |
| Zeitmarken 7: kein Einfluss auf `LastActivityUtc` oder Aufgabenlistensortierung | Schritt 5 | Vollständig. |
| Tool-Aufrufe und Tool-Statusaktualisierungen als sichtbare Ausgaben mit eindeutiger Zeitmarkenwirkung | Vorgehensentscheidung 8, Schritt 5 | Vollständig; die einheitliche Verschieberegel ist symmetrisch, duplikatfrei, sequenzbasiert und hydratisierungsdeterministisch. |
| Automation-Name der Zeitmarken, z. B. „Ausgaben um 14:37“ | Vorgehensentscheidung 7, Schritt 5 | Vollständig. |
| Issue-Testvorgaben: Sortdeskriptoren, erfolgreiche/nicht erfolgreiche Aktivitätsaktualisierung, kein Reset beim Laufende, Monotonie, Migrationstest und konsolidierter UI-E2E | Schritte 3–5, Teststrategie in Vorgehensentscheidung 9 | Vollständig; die Testarten sind den vorhandenen Testinfrastrukturen und Konsolidierungsregeln nachvollziehbar zugeordnet. |
| Offene Entscheidungen des Requirements: Gruppenmodi, automatische Prompt-Klassen, technischer Übergabepunkt, Senden während eines Turns, Backfill-Qualität, Zeitmarken-Formatierung | Vorgehensentscheidungen 1–8 | Vollständig; keine verbindliche Verhaltensfrage bleibt unentschieden. |
| Faktischer Stand nach Fast-forward auf `d7a09505`: fünf fachliche Promptschichten und neue Orchestrierungsmigrationen | Plan-Header, Übersicht, Vorgehensentscheidungen 1–2, Schritte 2–3, Übersichtstabelle | Vollständig; es gibt keine verbliebenen Vier-Schichten-Formulierungen oder widersprüchliche Migrationsannahmen. |

## Abhängigkeitsprüfung

Der Abhängigkeitsgraph ist zyklenfrei und fachlich stimmig: Die Schritte 1, 2 und 5 sind unabhängig voneinander als separate UX-/Vertragsarbeiten einordbar. Schritt 3 hängt korrekt von Schritt 2 ab, weil die persistente Aktivitätsaktualisierung und die veränderten Zustellsemantiken das aufrufbezogene Übergabe-Ergebnis voraussetzen. Schritt 4 hängt korrekt von Schritt 3 ab, weil die Sortierung erst mit vorhandenem, migriertem und monoton gepflegtem `LastActivityUtc` verlässlich umstellbar ist. Die Schritte sind als Lifecycle-Eingaben geeignet: Sie enthalten Kundenanforderung, verbindliche Verhaltensentscheidungen, Akzeptanzkriterien, Testarten, Abhängigkeiten und betroffene Bereiche, ohne eine reine Klassen-Zerlegung vorwegzunehmen. Schritte 2 und 5 berühren beide `AcpSessionViewModel`; das ist keine fachliche Abhängigkeit, erfordert bei paralleler Umsetzung aber normale Merge-Abstimmung.

## Fehlende oder unvollständige Punkte

Keine.

## Hinweise

- Die Entscheidung, direkte Tastatur-/Paste-Eingaben im Konsolen-Terminal nicht als Aktivität zu zählen, ist eine enge Auslegung der manuellen UI-Prompts. Sie ist im Plan ausreichend begründet, verbindlich dokumentationspflichtig und durch einen Negativtest abgesichert; bei der Umsetzung kommt der verständlichen Nutzerdokumentation daher besondere Bedeutung zu.
- Die verwaiste Zeitmarke nach dem Wegziehen einer Tool-Karte aus einer sonst leeren Ursprungsminute ist bewusst akzeptiert und in der Testmatrix festgeschrieben. Das ist fachlich vertretbar, weil Zeitmarken nach dem Einfügen unveränderlich sind.
- Das 4096-Einträge-Budget des ACP-Eventlogs kann sehr frühe Minuten langer Sitzungen abschneiden. Der Plan benennt diese geerbte Begrenzung transparent; sie verletzt die Hydratisierungsanforderung nicht, solange Rekonstruktion und Live-Anzeige denselben verfügbaren Ereignisstrom verwenden.
- Die genaue C#-Form des Übergabe-Vertrags (Ergebnisobjekt, Callback oder äquivalente aufrufbezogene Beobachtung) bleibt bewusst Implementierungsdetail. Das ist nicht blockierend, weil fachliche Semantik, Korrelation zum einzelnen Aufruf, Busy-Verhalten und sämtliche Aufruferfolgen verbindlich festgelegt sind.
