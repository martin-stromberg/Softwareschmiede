# Projektplan-Prüfung

## Ergebnis

**Status:** Projektplan lückenhaft

Der überarbeitete Plan schließt einen großen Teil der früheren Befunde: Die Übergabe-/Turn-Trennung ist jetzt fachlich und testbar beschrieben, Zeitsteuerung und SCM-Zustellstatus sind verbindlich festgelegt, die Symbol-/Statusfarbennachweise wurden ergänzt, und die Klassifikation der Prompt-Klassen ist deutlich präziser. Der Plan ist aber noch nicht vollständig, weil die neue Tool-Update-Zeitmarkenlogik in sich widersprüchlich bzw. nicht eindeutig implementierbar ist und die wichtige Scope-Grenze für direkte Konsolen-Eingaben nicht verbindlich in der dokumentierten Aktivitätssemantik verankert wird.

## Abgleich Anforderung ↔ Entwicklungsschritte

| Anforderung aus `requirement.md` | Abdeckung im Projektplan | Bewertung |
|---|---|---|
| Datums-Modus: exakte Sortierung `SortTimestamp` desc → `Priority` asc → `Title` asc → `Id` asc | Schritt 4, inkl. Unit- und konsolidiertem E2E-Nachweis | Vollständig |
| Priorität wirkt nur bei gleichem bzw. auf Persistenzgenauigkeit gleichem Zeitstempel | Vorgehensentscheidung 4 und Schritt 4; 1-ms-Konvention berücksichtigt | Vollständig |
| Statuswechsel Running/Waiting löst keine zeitstempelübergreifende Umsortierung aus | Schritt 4, Akzeptanzkriterien 1–2 und E2E-Anpassung | Vollständig |
| Kein Fallback-Sprung auf `CreatedAt` nach Laufende | Schritt 3 (`LastActivityUtc` wird nie zurückgesetzt) und Schritt 4 (Sortierquelle) | Vollständig |
| Neues persistiertes historisches Feld `LastActivityUtc` | Schritt 3 inkl. `WorkItem`, DbContext-Konvention und EF-Migration | Vollständig |
| `LastCliStartUtc` ist keine semantische Sortierquelle mehr, darf technisch bestehen bleiben | Vorgehensentscheidung 4 und Schritt 4 | Vollständig |
| Aktivitätszeitpunkt entsteht erst nach erfolgreicher Übergabe, nicht bei Klick/Versuch und nicht erst am Turn-Ende | Vorgehensentscheidung 1, Schritt 2 und Schritt 3 | Vollständig |
| Späterer Turn-Fehler/Abbruch entwertet eine bestätigte Übergabe nicht | Vorgehensentscheidung 1, Schritt 2 und Schritt 3 ausdrücklich | Vollständig |
| Manuelle UI-Prompts zählen als Aktivität | ACP-Eingabepfad in Schritt 3; direkte Konsolen-Tastatur-/Paste-Eingaben werden in Vorgehensentscheidung 2 begründet ausgenommen | Weitgehend abgedeckt, aber die Grenze ist eine enge Auslegung und ihre Dokumentation ist nicht verbindlich gefordert (siehe fehlende Punkte) |
| Promptvorlagen zählen als Aktivität | Vorgehensentscheidung 2 und Schritt 3 nennen `TaskDetailViewModel`/Promptvorlagen | Vollständig |
| Initiale Analyse-Prompts zählen als Aktivität | Vorgehensentscheidung 2 und Schritt 3 | Vollständig |
| SCM-/Issue-/PR-Folgeprompts mit Ereignisinhalt zählen als Aktivität | Vorgehensentscheidung 2 und Schritt 3; SCM-Zustellsemantik zusätzlich konkretisiert | Vollständig |
| Zeitgesteuerte Prompts zählen als Aktivität | Vorgehensentscheidung 2 und Schritt 3; Zeitsteuerungs-Zustellsemantik zusätzlich konkretisiert | Vollständig |
| Risiko häufigen Umsortierens durch automatische Prompts ist zu bewerten | Vorgehensentscheidung 2 begründet, warum keine benutzer-/systeminitiierte Unterscheidung eingeführt wird | Vollständig |
| Technische Zugriffs-/Gesundheitsproben zählen niemals | Vorgehensentscheidung 2 und Schritt 3; Proben erhalten keinen Pfad zur Aktualisierungsfunktion | Vollständig |
| Retry-/Korrektur-Steuerinteraktionen werden explizit bewertet | Vorgehensentscheidung 2 schließt sie aus und beschreibt den `error.json`-Bezug vorsichtig | Vollständig |
| Empfangene Antworten, Streaming-Chunks, Tool-Ausgaben, Heartbeats, Statuswechsel und Protokollnachrichten zählen niemals | Vorgehensentscheidung 2, Schritt 3, Akzeptanzkriterium 2 | Vollständig |
| Erfolglose Prompt-Versendungen zählen nicht | Schritt 3, Akzeptanzkriterium 6 und expliziter Negativtest | Vollständig |
| Monotonie: kein Rückwärtslaufen auch bei konkurrierenden/verspäteten Schreibvorgängen; atomare Maximum-Aktualisierung oder Serialisierung | Vorgehensentscheidung 4, Schritt 3, Akzeptanzkriterium 4 und Testmatrix | Vollständig |
| Persistenzgenauigkeit 1 ms und deterministischer Gleichstand | Vorgehensentscheidung 4 und Schritt 4 | Vollständig |
| Zwei parallel arbeitende Aufgaben sortieren nur bei neuem fachlichem Prompt um, nicht wegen Ausgaben | Schritt 4, Akzeptanzkriterium 4 | Vollständig |
| UI-/Dokumentationskonsistenz: „Datum“ bedeutet letzte fachliche Chat-Aktivität | Schritt 4 nennt XML-Kommentare, Hilfetexte und Tooltips | Weitgehend abgedeckt; die direkte-Konsolen-Ausnahme ist dort nicht verbindlich als zu dokumentierender Bestandteil benannt |
| EF-Core-Migration per EF-Core-CLI, nicht destruktiv, upgrade-sicher | Schritt 3 | Vollständig |
| Kontrollierter, dokumentierter Backfill | Vorgehensentscheidung 5 und Schritt 3: `LastCliStartUtc ?? CreatedAt`, inkl. Grenzen | Vollständig |
| Prüfung, ob Prompt-Protokolle den Backfill verbessern können | Vorgehensentscheidung 5 verwirft Transkripte begründet als unzureichend verlässlich/persistent | Vollständig; die Begründung ist plausibel, da der Recorder ein flüchtiger Sitzungsmitschnitt ist |
| Migrationstest/Upgrade-Test gegen Bestandsdatenbank | Schritt 3 mit erprobtem `MigrationTestSql`/`MigrateAsync(<Migration>)`-Muster | Vollständig |
| Eintragsart-Symbole für Agent, Benutzer, Denkspur und Tool einheitlich theme-tauglich | Schritt 1 | Vollständig |
| Symbolfarbe per Dynamic Resource/zentraler Theme-Ressource, keine feste Ein-Theme-Farbe | Schritt 1 inkl. Control-/View-Tests | Vollständig |
| Sichtbarkeit der Eintragsart-Symbole in beiden Themes verifizieren | Schritt 1, Akzeptanzkriterien und Screenshot-/E2E-Nachweise | Vollständig |
| Semantische Statusfarben der Tool-Ausgänge bleiben getrennt und sind in beiden Themes erkennbar | Schritt 1, Akzeptanzkriterium 5 mit getrenntem Nachweis | Vollständig |
| Prompt-Eingabe wird sofort nach erfolgreicher Übergabe geleert, nicht erst nach Turn-Ende | Schritt 2, Akzeptanzkriterium 1 und Busy-E2E | Vollständig |
| Folgeprompt kann während des laufenden Turns vorbereitet werden | Schritt 2, Akzeptanzkriterium 2 | Vollständig |
| Fehler vor/während der technischen Übergabe lässt den Text erhalten bzw. stellt ihn wieder her | Schritt 2, Akzeptanzkriterium 3 | Vollständig |
| Späterer Turn-Fehler/Abbruch holt erfolgreich abgesendeten Text nicht zurück | Schritt 2, Akzeptanzkriterium 4 | Vollständig |
| Verhalten beim erneuten Senden während eines laufenden Turns ist festgelegt und abgesichert | Vorgehensentscheidung 6 und Schritt 2: verständliche Verhinderung bei erhaltenem Text | Vollständig |
| API/Aufrufschicht trennt Übergabe und Turn-Ergebnis | Vorgehensentscheidung 1 definiert aufrufbezogenes Übergabe-Ergebnis; Schritt 2 verlangt modeübergreifende Verfügbarkeit für alle vier Aufrufschichten | Vollständig auf Planebene; die genaue C#-Form bleibt bewusst Implementierungsdetail, ohne fachliche Mehrdeutigkeit |
| Zeitmarken sind eigene sparsame Verlaufseinträge/Trenner, nicht Text an jedem Eintrag | Schritt 5 | Vollständig |
| Höchstens eine Zeitmarke pro Minute, genau eine vor der ersten Ausgabe einer neuen Minute | Schritt 5, Akzeptanzkriterien 1–2 | Grundsätzlich abgedeckt, aber für Tool-Statusaktualisierungen nicht eindeutig (siehe fehlende Punkte) |
| Minutenbildung aus lokaler Benutzerzeit auf Basis von `TimestampUtc`; Anzeige typischerweise `HH:mm` | Vorgehensentscheidung 7 und Schritt 5 | Vollständig |
| Datum ist bei Datumswechsel/mehrtägigen Verläufen erkennbar | Vorgehensentscheidung 7 und Schritt 5 | Vollständig |
| Alle sichtbaren Verlaufsereignisse inkl. lokaler Promptausgabe, Agent, Denkspur, Tool-Aufruf, Tool-Statusupdates, Pläne, Hinweise und Fehler lösen Zeitmarken aus | Schritt 5 übernimmt die Liste ausdrücklich | Teilweise: Tool-Statusaktualisierungen sind durch die widersprüchliche Kartenverschiebungsregel nicht eindeutig implementierbar |
| Zeitmarke verwendet den Ereigniszeitpunkt, nicht Render-/Öffnungszeitpunkt | Vorgehensentscheidung 7 und Schritt 5 | Vollständig |
| Reattach/Hydratisierung rekonstruiert Zeitmarken deterministisch ohne Duplikate oder nachträgliche Veränderung | Schritt 5, Akzeptanzkriterien 4 und 8 sowie Tests | Teilweise: prinzipiell ereignisbasiert und nachvollziehbar, aber die widersprüchliche Tool-Update-Regel verhindert eine eindeutige Erwartungsdefinition |
| Streaming-Chunks erzeugen keine Zeitmarkenflut; bei Minutenüberschreitung genau eine neue Marke, nötigenfalls mit Bruch des Chunk-Mergings | Schritt 5, Akzeptanzkriterien 3 und 5 | Vollständig |
| Zeitmarken sind dezent und in beiden Themes lesbar | Schritt 5, Akzeptanzkriterium 6 und Theme-Nachweise | Vollständig |
| Lesbarer Automation-Name, z. B. „Ausgaben um 14:37“ | Schritt 5 inkl. Unit-Test | Vollständig |
| Zeitmarken beeinflussen weder `LastActivityUtc` noch die Aufgabenlistensortierung | Schritt 5, Akzeptanzkriterium 7 | Vollständig |
| Issue-Testvorgabe: Sortdeskriptor-Test Zeitstempel vor Priorität | Schritt 4 | Vollständig |
| Issue-Testvorgabe: erfolgreicher Prompt-Versand setzt `LastActivityUtc` | Schritt 3 je fachlicher Aufrufschicht | Vollständig |
| Issue-Testvorgabe: Ausgaben/Heartbeats verändern `LastActivityUtc` nicht | Schritt 3 | Vollständig |
| Issue-Testvorgabe: kein Zurücksetzen beim Laufende | Schritt 3 | Vollständig |
| Issue-Testvorgabe: kein Rückwärtslaufen bei verspäteten/konkurrierenden Writes | Schritt 3 | Vollständig |
| Issue-Testvorgabe: Migrationstest/Upgrade-Test | Schritt 3 | Vollständig |
| Issue-Testvorgabe: UI-sichtbare Reihenfolge konsolidiert per E2E nachweisen | Schritt 4 in `E2E_WorkItemsListModes` | Vollständig |
| Zeitsteuerung: bestätigte Übergabe darf bei späterem Turn-Fehler nicht zur Doppelzustellung führen | Schritt 3, Akzeptanzkriterium 8 und konkrete Tests | Vollständig |
| Zeitsteuerung: fehlgeschlagene Übergabe behält Wiederholungslogik | Schritt 3, Akzeptanzkriterium 8 und konkrete Tests | Vollständig |
| SCM: `Zugestellt` bei bestätigter Übergabe unabhängig vom Turn-Ausgang | Schritt 3, Akzeptanzkriterium 9 und konkrete Tests | Vollständig |
| SCM: `ZustellungUngewiss` bei unbestätigter/abgebrochener Transportübergabe | Schritt 3, Akzeptanzkriterium 9 und konkrete Tests | Vollständig |
| Nicht-Ziel/Abgrenzung: eingehende Aktivitäten sind niemals Aktivitätsquelle | Vorgehensentscheidung 2 und Schritt 3 | Vollständig |
| Nicht-Ziel/Abgrenzung: Zeitmarken sind reine Anzeigeinformation | Schritt 5 | Vollständig |
| Nicht-Ziel/Abgrenzung: `LastCliStartUtc` ist kein Sortierdatum mehr | Vorgehensentscheidung 4 und Schritt 4 | Vollständig |
| Nicht-Ziel/Abgrenzung: gruppierte Modi sind nicht automatisch im Scope | Vorgehensentscheidung 3 entscheidet begründet, dass sie unverändert bleiben | Vollständig; durch die ausdrücklich offene Issue-Entscheidung gedeckt |
| Nicht-Ziel/Abgrenzung: keine destruktiven Schemaänderungen | Schritt 3 | Vollständig |
| Betroffene Listenbereiche (`WorkItemListLayout`, `MainWindowViewModel`, `WorkItemService`, `ActiveWorkItemPanelItem`) | Schritt 4 | Vollständig |
| Betroffene Promptbereiche (`PromptScheduleDispatchService`, `TaskDetailViewModel`, SCM-Adapter/Orchestrator, Session-Implementierungen) | Schritte 2 und 3 | Vollständig auf Planebene |
| Betroffene ACP-Darstellungsbereiche (`AcpSessionControl.xaml(.cs)`, `AcpSessionViewModel`, Themes) | Schritte 1, 2 und 5 | Teilweise wegen der Tool-Update-Zeitmarkenlücke |
| Ablauf „Prompt-Übergabe als Aktivitätsauslöser“ | Vorgehensentscheidung 1 und Schritte 2–3 | Vollständig |
| Ablauf „keine Aktivitätsauslöser durch Ausgaben/Technik“ | Schritt 3 | Vollständig |
| Ablauf „Umsortierungslogik der Aufgabenliste“ | Schritt 4 | Vollständig |
| Ablauf „Prompt-Eingabe-Workflow“ | Schritt 2 | Vollständig |
| Ablauf „Zeitmarken-Auslöser inkl. Hydratisierung“ | Schritt 5 und Vorgehensentscheidungen 7–8 | Teilweise wegen der Tool-Statusaktualisierungen |

## Abhängigkeitsprüfung

- Die deklarierten Abhängigkeiten verweisen auf existierende frühere Schritte: Schritt 3 → Schritt 2 und Schritt 4 → Schritt 3. Schritte 1, 2 und 5 sind ohne Abhängigkeit deklariert.
- Der Graph ist zyklenfrei: 1 und 5 sind unabhängig; 2 → 3 → 4 bildet eine lineare Kette.
- Die fachliche Abhängigkeit 3 → 2 ist korrekt: Die persistente Aktivitätsaktualisierung benötigt das aufrufbezogene Übergabe-Ergebnis, das Schritt 2 einführen soll.
- Die fachliche Abhängigkeit 4 → 3 ist korrekt: Die Sortierung kann erst sinnvoll auf `LastActivityUtc` umgestellt werden, wenn Feld, Migration, Backfill und monotone Aktualisierung existieren.
- Schritte 1, 2 und 5 sind fachlich unabhängig genug, um ohne formale Abhängigkeit deklariert zu werden. Schritte 2 und 5 berühren jedoch beide `AcpSessionViewModel` und den Verlaufsaufbau; bei paralleler Umsetzung ist Abstimmung/Merge-Pflege erforderlich. Das ist keine fehlende fachliche Abhängigkeit.
- Die Schritte sind formal als Lifecycle-Eingaben geeignet: Sie enthalten Kundenanforderung, Akzeptanzkriterien, Testarten, Abhängigkeiten und betroffene Bereiche und sind keine reine Klassen-Zerlegung.
- Schritt 2 ist trotz der kompakten betroffenen Bereiche ausreichend als Vertragsvorhaben erkennbar, weil der Schritttext ausdrücklich den gemeinsamen modeübergreifenden Vertrag und alle vier Aufrufschichten verbindlich macht.
- Schritt 5 erfüllt die Lifecycle-Eignung nicht vollständig: Ein Implementierungs-Agent muss bei mehreren Tool-Karten in derselben neuen Minute zwei einander widersprechende Regeln selbst auflösen.

## Fehlende oder unvollständige Punkte

1. **Die Tool-Update-Zeitmarkenregeln widersprechen sich für mehrere Tool-Karten in derselben neuen Minute.** Vorgehensentscheidung 8 bzw. Schritt 5 legen fest: Ein Update in einer bereits zeitmarkierten Minute bleibt ein In-place-Update ohne Positionsänderung (`project-plan.md`, Zeilen 98 und 229/231). Zugleich heißt es, bei Updates mehrerer verschiedener Tool-Karten in derselben neuen Minute würden die weiteren Karten ebenfalls an das Ende verschoben (Zeile 101). Nach dem ersten Tool-Update ist die Minute aber bereits zeitmarkiert; damit verlangt die erste Regel In-place-Verhalten, die Sonderregel jedoch Verschiebung. Der Begriff „neue Minute“ ist nicht so definiert, dass eindeutig erkennbar ist, welche Regel Vorrang hat und ob es auf den Auslöser der ersten Zeitmarke, auf eine eventübergreifende Minute-Startbedingung oder auf eine andere Zustandsgröße ankommt. Dadurch sind die Akzeptanzkriterien zu Tool-Updates und Hydratisierungsidentität nicht eindeutig implementierbar. Betroffene Anforderungen: Zeitmarken für Tool-Statusaktualisierungen (`requirement.md`, Zeile 132), deterministische Hydratisierung (Zeile 134) und Akzeptanzkriterium „dieselben Zeitmarken an denselben Positionen“ (Zeile 217). Betroffener Schritt: 5 / Vorgehensentscheidung 8.
2. **Die Verschieberegel ist zusätzlich konzeptionell unsymmetrisch und dadurch nicht nachweislich anforderungskonform.** Wenn eine Minute bereits durch eine beliebige andere Ausgabe zeitmarkiert ist, bleibt ein späteres Tool-Update in-place an seiner alten Position vor der Zeitmarke bzw. im Abschnitt einer früheren Minute. Das Tool-Update ist aber nach dem Requirement selbst ein sichtbares Verlaufsereignis dieser späteren Minute. Dass keine weitere Zeitmarke entstehen muss, ist richtig; daraus folgt jedoch nicht zwingend, dass die veränderte sichtbare Information chronologisch weiterhin im alten Abschnitt stehen darf. Der Plan begründet die In-place-Regel nur mit „die Minute hat ihre Zeitmarke bereits“, während er für eine zuvor unmarkierte Minute genau diese chronologische Zuordnung durch Verschiebung herstellen will. Diese unterschiedliche Behandlung desselben fachlichen Ereignistyps ist nicht konsistent begründet. Auch hier betroffen: Schritt 5 / Vorgehensentscheidung 8 und die Zeitmarken-Anforderungen aus `requirement.md`, Zeilen 130–135.
3. **Die Scope-Grenze für direkte Konsolen-Eingaben ist vertretbar entschieden, aber nicht verbindlich dokumentationspflichtig verankert.** Die Entscheidung, rohe Tastatur-/Paste-Eingaben im Terminal nicht als Aktivität zu zählen, ist technisch nachvollziehbar und fachlich vertretbar: Im PTY-Strom sind Prompt-Grenze, Semantik und technische Rückfragen nicht zuverlässig unterscheidbar; eine naive Zählung jedes Tastatur-Inputs würde das ausdrücklich unerwünschte Dauer-Umsortieren erzeugen. Der Negativtest in Schritt 3 sichert die Grenze ab. Allerdings ist dies eine enge Auslegung von „manuell im UI abgesendete Prompts“, weil das Terminal Teil der Anwendungs-UI ist und die Eingabe fachlich zur Aufgabenkonversation gehören kann. Vorgehensentscheidung 2 sagt nur, die Einschränkung sei „im Hilfetext/XML-Kommentar ... dokumentierbar“ (`project-plan.md`, Zeile 48); Schritt 4 verlangt die Dokumentation der Aktivitätssemantik, ohne diese wesentliche Ausnahme ausdrücklich als Pflichtbestandteil zu nennen. Damit ist nicht abgesichert, dass die für Anwenderinnen sichtbare Semantik vollständig und eindeutig erklärt wird. Betroffene Anforderungen: manuelle UI-Prompts (`requirement.md`, Zeilen 49–53) und UI-/Dokumentationskonsistenz (Zeilen 76–79). Betroffene Schritte: 3 und 4.

## Hinweise

- Der frühere Befund zur Vertragsform des Übergabesignals ist im Wesentlichen geschlossen: Der Plan verlangt jetzt ein dem einzelnen Prompt-Aufruf zugeordnetes, binäres Übergabe-Ergebnis, trennt es vom späteren Turn-Ergebnis und macht es für alle vier Aufrufschichten verbindlich nutzbar. Die offene Wahl zwischen Ergebnisobjekt, Callback oder äquivalenter Form ist auf dieser Planebene vertretbar, weil die fachliche Semantik eindeutig ist.
- Die früheren Befunde zu Zeitsteuerung und SCM-Zustellstatus sind geschlossen: Beide Pfade erhalten explizite Übergabe-/Turn-Statusregeln und konkrete Tests für die Kombinationen „bestätigte Übergabe + späterer Turn-Fehler“ und „fehlgeschlagene/unbestätigte Übergabe“.
- Der frühere Befund zum Negativtest erfolgloser technischer Übergaben ist geschlossen (Schritt 3, Akzeptanzkriterium 6 und Testarten).
- Der frühere Befund zu semantischen Statusfarben ist geschlossen (Schritt 1, Akzeptanzkriterium 5 mit eigenem Nachweis in beiden Themes).
- Die bewusste Kartenverschiebung ist nicht grundsätzlich unzulässig: Sie vermeidet Duplikate und kann als reine Funktion des Ereignisstroms hydratisierungsdeterministisch sein. Der Informationsverlust der ursprünglichen Tool-Position ist im Plan erkannt. Der verbleibende Mangel liegt nicht in der Verschiebung an sich, sondern in ihrer widersprüchlichen bzw. unsymmetrischen Regeldefinition.
- Die geänderte Zustellsemantik ist eine echte Verhaltensänderung gegenüber dem Ist-Zustand, aber keine unbeabsichtigte: Sie folgt zwingend der issue-seitig verbindlichen Unterscheidung zwischen Übergabe und Turn-Ergebnis. Für SCM-Vorprüfungsfehler sollte bei der Implementierung dennoch sorgfältig geprüft werden, ob `ZustellungUngewiss` fachlich immer die richtige Bezeichnung ist, wenn der Schreibversuch nachweislich gar nicht begonnen wurde; der Plan verlangt hier keine neue Entscheidung, übernimmt aber weitgehend die bestehende Grobheit.
- Die Entscheidung, gruppierte Listenmodi unverändert zu lassen, ist durch die Issue-Offenheit gedeckt und nachvollziehbar begründet.
