# Projektplan-Prüfung

## Ergebnis

**Status:** Projektplan lückenhaft

## Abgleich Anforderung ↔ Entwicklungsschritte

| Anforderung aus `requirement.md` | Abdeckung im Projektplan | Bewertung |
|---|---|---|
| Datums-Modus: exakte Sortierung `SortTimestamp` desc → `Priority` asc → `Title` asc → `Id` asc | Schritt 4, inkl. Unit- und E2E-Anpassung | Vollständig |
| Priorität wirkt nur bei gleichem bzw. auf 1-ms-Persistenzgenauigkeit gleichem Aktivitätszeitstempel | Schritt 4 und Vorgehensentscheidung 4 | Vollständig |
| Statuswechsel Running/Waiting löst keine zeitstempelübergreifende Umsortierung aus | Schritt 4, Akzeptanzkriterien 1–2 | Vollständig |
| Kein Fallback-Sprung auf `CreatedAt` nach Laufende | Schritt 3 (Feld wird nicht zurückgesetzt) und Schritt 4 (Sortierquelle) | Vollständig |
| Neues persistiertes historisches Feld `LastActivityUtc` | Schritt 3 inkl. `WorkItem`, DbContext/Migration | Vollständig |
| `LastCliStartUtc` ist keine semantische Sortierquelle mehr, darf aber technisch bestehen bleiben | Vorgehensentscheidung 4, Schritt 4 | Vollständig |
| Aktivitätszeitpunkt entsteht erst nach erfolgreicher Übergabe, nicht bei Klick/Versuch und nicht erst am Turn-Ende | Vorgehensentscheidung 1, Schritt 2, Schritt 3 | Grundsätzlich abgedeckt; die konsistente Nutzung des Signals in allen Aufrufschichten ist jedoch nicht vollständig testbar ausgeführt (siehe fehlende Punkte) |
| Manuelle UI-Prompts zählen als Aktivität | Schritt 3 für den ACP-Eingabepfad | Teilweise: direkte manuelle Konsolen-Eingaben sind weder einbezogen noch explizit und begründet ausgenommen |
| Promptvorlagen zählen als Aktivität | Schritt 3 nennt `TaskDetailViewModel`/Promptvorlagen | Vollständig auf Ebene des `WritePromptAsync`-Pfads |
| Initiale Analyse-Prompts zählen als Aktivität | Vorgehensentscheidung 2, Schritt 3 | Vollständig |
| SCM-/Issue-/PR-Folgeprompts mit Ereignisinhalt zählen als Aktivität | Vorgehensentscheidung 2, Schritt 3 | Vollständig auf Klassifikationsebene; Übergabe-/Zustellstatussemantik bleibt unzureichend konkretisiert |
| Zeitgesteuerte Prompts zählen als Aktivität | Vorgehensentscheidung 2, Schritt 3 | Vollständig auf Klassifikationsebene; Doppelzustellungs-/Versandstatussemantik bleibt unzureichend konkretisiert |
| Technische Zugriffs-/Gesundheitsproben zählen niemals | Vorgehensentscheidung 2, Schritt 3; Proben bleiben ohne Pfad zur Aktualisierungsfunktion | Vollständig |
| Retry-/Korrektur-Prompts werden explizit bewertet | Vorgehensentscheidung 2 schließt maschinelle SCM-Retry-/Korrektur-Folgeprompts aus | Vollständig als Entscheidung; die Inventory-Grundlage ist hier allerdings unscharf, weil die vorhandene Korrekturinfrastruktur zumindest teilweise über `error.json` statt über echte Folgeprompts arbeitet |
| Empfangene Antworten, Streaming-Chunks, Tool-Ausgaben, Heartbeats, Statuswechsel und Protokollnachrichten zählen niemals | Vorgehensentscheidung 2, Schritt 3, Akzeptanzkriterium 2 | Vollständig |
| Erfolglose Prompt-Versendungen zählen nicht | Schritt 3 im Kundenanforderungstext | Grundsätzlich abgedeckt, aber ohne expliziten negativen Test „fehlgeschlagene technische Übergabe verändert `LastActivityUtc` nicht“ |
| Monotonie: keine Rückwärtsbewegung auch bei konkurrierenden/verspäteten Schreibvorgängen; atomare Maximum-Aktualisierung | Vorgehensentscheidung 4, Schritt 3, Akzeptanzkriterium 4 und Testmatrix | Vollständig |
| Persistenzgenauigkeit 1 ms und deterministischer Gleichstand | Vorgehensentscheidung 4, Schritt 4 | Vollständig |
| Zwei parallel arbeitende Aufgaben sortieren nur bei neuem fachlichem Prompt um, nicht wegen Ausgaben | Schritt 4, Akzeptanzkriterium 4 | Vollständig, sofern die Aktivitätserfassung in Schritt 3 vollständig gelingt |
| UI-/Dokumentationskonsistenz der Bezeichnung „Datum“ als letzte fachliche Chat-Aktivität | Schritt 4 nennt XML-Kommentare, Hilfetexte und Tooltips | Vollständig |
| EF-Core-Migration per EF-Core-CLI, nicht destruktiv, upgrade-sicher | Schritt 3 | Vollständig |
| Kontrollierter, dokumentierter Backfill | Vorgehensentscheidung 5 und Schritt 3: `LastCliStartUtc ?? CreatedAt`, inkl. dokumentierter Grenzen und Migrationstest | Vollständig |
| Migrationstest/Upgrade-Test gegen Bestandsdatenbank | Schritt 3, erprobtes `MigrationTestSql`/`MigrateAsync(<Migration>)`-Muster | Vollständig |
| Eintragsart-Symbole für Agent, Benutzer, Denkspur und Tool einheitlich theme-tauglich | Schritt 1 | Vollständig |
| Symbolfarbe per Dynamic Resource/zentraler Theme-Ressource, keine feste Ein-Theme-Farbe | Schritt 1 | Vollständig |
| Sichtbarkeit der Eintragsart-Symbole in beiden Themes verifizieren | Schritt 1, Akzeptanzkriterium 4 und Testarten | Vollständig |
| Semantische Statusfarben der Tool-Ausgänge bleiben getrennt betrachtet und müssen ebenfalls in beiden Themes erkennbar sein | Schritt 1 nimmt die Anforderung in den Kundenanforderungstext auf | Teilweise: kein eigenes Akzeptanzkriterium und kein expliziter Nachweis für die Statusfarben in beiden Themes |
| Prompt-Eingabe wird sofort nach erfolgreicher Übergabe geleert, nicht erst nach Turn-Ende | Schritt 2, Akzeptanzkriterium 1 | Vollständig |
| Folgeprompt kann während des laufenden Turns vorbereitet werden | Schritt 2, Akzeptanzkriterium 2 | Vollständig |
| Fehler vor/während der technischen Übergabe lässt den formulierten Text erhalten bzw. stellt ihn wieder her | Schritt 2, Akzeptanzkriterium 3 | Vollständig |
| Späterer Turn-Fehler/Abbruch holt erfolgreich abgesendeten Text nicht zurück | Schritt 2, Akzeptanzkriterium 4 | Vollständig |
| Verhalten beim erneuten Senden während eines laufenden Turns ist festgelegt und abgesichert | Vorgehensentscheidung 6, Schritt 2, Akzeptanzkriterium 5: verständliche Verhinderung bei erhaltenem Text | Vollständig |
| API/Aufrufschicht trennt Übergabe und Turn-Ergebnis | Vorgehensentscheidung 1 und Schritt 2 | Teilweise: der ACP-Übergabepunkt ist klar, aber Vertrag, Weitergabe und Semantik des generischen Signals in allen Aufrufschichten sind nicht ausreichend konkretisiert |
| Zeitmarken sind eigene sparsame Verlaufseinträge/Trenner, nicht Text an jedem Eintrag | Schritt 5 | Vollständig |
| Höchstens eine Zeitmarke pro Minute, genau eine vor der ersten Ausgabe einer neuen Minute | Schritt 5, Akzeptanzkriterien 1–2 | Vollständig |
| Minutenbildung aus lokaler Benutzerzeit auf Basis von `TimestampUtc`; Anzeige typischerweise `HH:mm` | Vorgehensentscheidung 7, Schritt 5 | Vollständig |
| Datum ist bei Datumswechsel/mehrtägigen Verläufen erkennbar | Vorgehensentscheidung 7, Schritt 5 | Vollständig |
| Alle sichtbaren Verlaufsereignisse inkl. lokaler Promptausgabe, Agent, Denkspur, Tool-Aufruf, Tool-Statusupdates, Pläne, Hinweise und Fehler lösen Zeitmarken aus | Schritt 5 übernimmt die Liste ausdrücklich | Teilweise: die ungelöste Interaktion mit dem bestehenden In-place-Merging von Tool-Statusupdates macht die Anforderung für Tool-Updates nicht eindeutig implementierbar |
| Zeitmarke verwendet den Ereigniszeitpunkt, nicht Render-/Öffnungszeitpunkt | Vorgehensentscheidung 7, Schritt 5 | Vollständig |
| Reattach/Hydratisierung rekonstruiert Zeitmarken deterministisch ohne Duplikate oder nachträgliche Veränderung | Schritt 5, Akzeptanzkriterium 4 und Unit-/E2E-Tests | Vollständig für ereignisbasierte normale Einträge und Chunk-Merging; eingeschränkt durch den ungelösten Tool-Update-Fall |
| Streaming-Chunks erzeugen keine Zeitmarkenflut; bei Minutenüberschreitung genau eine neue Marke, nötigenfalls mit Bruch des Chunk-Mergings | Schritt 5, Akzeptanzkriterien 3 und 5 | Vollständig |
| Zeitmarken sind dezent und in beiden Themes lesbar | Schritt 5, Akzeptanzkriterium 6; allgemeine Teststrategie verlangt Theme-Nachweise | Vollständig |
| Lesbarer Automation-Name, z. B. „Ausgaben um 14:37“ | Schritt 5 inkl. Unit-Test | Vollständig |
| Zeitmarken beeinflussen weder `LastActivityUtc` noch die Aufgabenlistensortierung | Schritt 5, Akzeptanzkriterium 7 | Vollständig |
| Issue-Testvorgabe: Sortdeskriptor-Test Zeitstempel vor Priorität | Schritt 4 | Vollständig |
| Issue-Testvorgabe: erfolgreicher Prompt-Versand setzt `LastActivityUtc` | Schritt 3 | Vollständig auf Ebene der genannten fachlichen Pfade, abhängig von der unvollständigen Signalweitergabe |
| Issue-Testvorgabe: Ausgaben/Heartbeats verändern `LastActivityUtc` nicht | Schritt 3 | Vollständig |
| Issue-Testvorgabe: kein Zurücksetzen beim Laufende | Schritt 3 | Vollständig |
| Issue-Testvorgabe: kein Rückwärtslaufen bei verspäteten/konkurrierenden Writes | Schritt 3 | Vollständig |
| Issue-Testvorgabe: UI-sichtbare Reihenfolge konsolidiert per E2E nachweisen | Schritt 4 in `E2E_WorkItemsListModes` | Vollständig |
| Nicht-Ziel/Abgrenzung: eingehende Aktivitäten sind niemals Aktivitätsquelle | Vorgehensentscheidung 2, Schritt 3 | Vollständig |
| Nicht-Ziel/Abgrenzung: Zeitmarken sind reine Anzeigeinformation | Schritt 5 | Vollständig |
| Nicht-Ziel/Abgrenzung: gruppierte Modi sind nicht automatisch im Scope | Vorgehensentscheidung 3 entscheidet begründet, dass sie unverändert bleiben | Vollständig; diese Entscheidung ist durch die Issue-Offenheit gedeckt |
| Nicht-Ziel/Abgrenzung: keine destruktiven Schemaänderungen | Schritt 3 | Vollständig |
| Betroffene Listenbereiche (`WorkItemListLayout`, `MainWindowViewModel`, `WorkItemService`, `ActiveWorkItemPanelItem`) | Schritt 4 | Vollständig |
| Betroffene Promptbereiche (`PromptScheduleDispatchService`, `TaskDetailViewModel`, SCM-Adapter/Orchestrator, Session-Implementierungen) | Schritte 2 und 3 | Teilweise wegen ungeklärter manueller Konsolen-Eingaben und nicht vollständig definierter Vollturn-/Zustellstatussemantik |
| Betroffene ACP-Darstellungsbereiche (`AcpSessionControl.xaml(.cs)`, `AcpSessionViewModel`, Themes) | Schritte 1, 2 und 5 | Vollständig, mit der genannten Tool-Update-Einschränkung bei Zeitmarken |
| Ablauf „Prompt-Übergabe als Aktivitätsauslöser“ | Vorgehensentscheidung 1, Schritte 2–3 | Teilweise wegen der genannten Signal-/Aufrufschichtlücken |
| Ablauf „keine Aktivitätsauslöser durch Ausgaben/Technik“ | Schritt 3 | Vollständig |
| Ablauf „Umsortierungslogik der Aufgabenliste“ | Schritt 4 | Vollständig |
| Ablauf „Prompt-Eingabe-Workflow“ | Schritt 2 | Vollständig |
| Ablauf „Zeitmarken-Auslöser inkl. Hydratisierung“ | Schritt 5 | Teilweise wegen Tool-Statusaktualisierungen |

## Abhängigkeitsprüfung

- Die deklarierten Abhängigkeiten verweisen auf existierende frühere Schritte: Schritt 3 → Schritt 2 und Schritt 4 → Schritt 3. Schritte 1, 2 und 5 sind ohne Abhängigkeit deklariert.
- Der Abhängigkeitsgraph ist zyklenfrei: 1 und 5 sind unabhängig; 2 → 3 → 4 bildet eine lineare Kette.
- Die fachliche Abhängigkeit 4 → 3 ist korrekt, weil die Sortierung erst mit persistent vorhandenem und gepflegtem `LastActivityUtc` sinnvoll umstellbar ist.
- Die Abhängigkeit 3 → 2 ist grundsätzlich nachvollziehbar, weil Schritt 2 die ACP-seitige Trennung von Übergabe und Turn-Ende einführen soll. Sie ist jedoch nicht ausreichend als fachliche Grundlage für alle in Schritt 3 genannten Aufrufschichten: Schritt 2 beschreibt den verbindlichen ACP-Transportpunkt und das UI-Verhalten, aber nicht ausreichend, wie dasselbe Übergabeereignis durch `ICliSession.WritePromptAsync`, SCM-Adapter, Zeitsteuerung und Promptvorlagen hindurch beobachtbar und semantisch einheitlich wird.
- Die Schritte sind formal als Lifecycle-Eingaben erkennbar (Kundenanforderung, Akzeptanzkriterien, Testarten, Abhängigkeiten, betroffene Bereiche) und nicht als unzulässige reine Klassen-Zerlegung formuliert. Schritt 3 und Schritt 5 erfüllen diese Eignung wegen der unten genannten fachlichen Mehrdeutigkeiten jedoch nicht vollständig: Ein Implementierungs-Agent müsste wesentliche Verhaltensfragen erneut selbst entscheiden.
- Schritte 2 und 5 sind fachlich unabhängig, berühren aber beide `AcpSessionViewModel` und den Verlaufsaufbau. Das ist keine fehlende Abhängigkeit, erfordert aber bei paralleler Umsetzung Abstimmung/Merge-Pflege.

## Fehlende oder unvollständige Punkte

1. **Manuelle Konsolen-Prompts sind nicht eindeutig abgedeckt.** Das Requirement zählt „manuell im UI abgesendete Prompts“ grundsätzlich als fachliche Aktivität (`requirement.md`, Zeilen 49–53). Der Plan definiert für den Konsolen-Modus als Übergabepunkt nur das Ende von `PseudoConsoleSession.WritePromptAsync` (`project-plan.md`, Zeilen 26–29). Das Inventory stellt jedoch fest, dass direkte Terminal-Eingaben der Anwenderin über `ITerminalSession.WriteInputAsync` laufen und nicht über `WritePromptAsync` (`inventory.md`, Zeilen 63–64; verifiziert in `src/Softwareschmiede.App/Controls/TerminalControl.cs`, `OnTextInput`/`WriteToInputStreamAsync`, und `src/Softwareschmiede/Infrastructure/Terminal/PseudoConsoleSession.cs`, `WriteInputAsync`). Der Plan entscheidet weder, ob solche per Tastatur oder Paste abgesetzten Konsolen-Prompts Aktivität sind, noch begründet er ihren Ausschluss. Eine naive Nutzung von `MarkInputActivity` wäre zudem unzulässig unscharf, weil sie jeden Tastatur-Input und nicht nur eine tatsächliche Prompt-Übergabe erfasst. Damit ist die Klassifikation „manuelle UI-Prompts“ für den Konsolen-Modus unvollständig.

2. **Das generische Übergabesignal ist nicht ausreichend über alle Aufrufschichten konkretisiert.** Schritt 2 verlangt zwar zutreffend, dass das Signal nicht UI-spezifisch sein darf (`project-plan.md`, Zeile 118), und Schritt 3 spricht von einem einheitlichen Übergabepunkt je Aufrufschicht (Zeile 142). Es bleibt aber offen, welche Vertragsform das Signal hat und wie Aufrufer, die weiterhin `ICliSession.WritePromptAsync` bzw. die SCM-Adapter nutzen, zwischen „Übergabe erfolgt“ und „Turn abgeschlossen/fehlgeschlagen“ unterscheiden. Gerade diese Unterscheidung ist nach dem Inventory heute an keinem Aufrufer beobachtbar (`inventory/prompt-pfade.md`, Zeilen 8–23 und 34–40). Ohne diese Festlegung ist Schritt 3 nicht vollständig als eigenständige, eindeutig implementierbare Lifecycle-Eingabe geeignet.

3. **Die bestehende Vollturn-Semantik der Zeitsteuerung ist nicht testbar korrigiert.** Das Inventory belegt, dass `PromptScheduleDispatchService` jeden Fehler nach Beginn des vollen Turns derzeit als nicht zugestellt behandelt und dadurch eine bereits erfolgreich übergebene Eingabe später erneut zustellen kann (`inventory/prompt-pfade.md`, Zeile 38; verifiziert in `src/Softwareschmiede/Application/Services/PromptScheduleDispatchService.cs`, `SendPromptAsync`). Der Plan nennt die Doppelzustellungsgefahr nur als mitzubehandelnde Nebenwirkung (`project-plan.md`, Zeile 142), legt aber nicht verbindlich fest, ob Löschen des Plans, `PromptSent` und Protokollierung bereits bei erfolgreicher Übergabe erfolgen müssen, und enthält kein Akzeptanzkriterium/keinen Test „erfolgreiche Übergabe + späterer Turn-Fehler führt zu keiner Redelivery“.

4. **Die bestehende Vollturn-Semantik der SCM-Zustellung ist nicht eindeutig korrigiert.** Derzeit wird `Zugestellt` erst nach dem vollen await des Adapter-`WritePromptAsync` gesetzt, bei Ausnahme `ZustellungUngewiss` (`inventory/prompt-pfade.md`, Zeilen 39–40; verifiziert in `src/Softwareschmiede/Application/Services/ScmEventOrchestrator.cs`, generischer und Issue-Aufbereitungs-Zustellpfad). Der Plan sagt lediglich, `ZustellungUngewiss` bleibe die korrekte Antwort auf unbestätigte Übergaben (`project-plan.md`, Zeile 142). Er entscheidet nicht explizit, dass `Zugestellt` bereits bei bestätigter Übergabe — unabhängig vom späteren Turn-Ausgang — gesetzt werden muss, und fordert keine Tests für „Übergabe erfolgreich, Turn schlägt später fehl“ sowie „Transport schlägt bereits fehl“. Dadurch bleibt die fachlich verbindliche Übergabegrenze in einem zentralen automatischen Promptpfad unbestimmt.

5. **Tool-Statusaktualisierungen und Zeitmarken sind konzeptionell unaufgelöst.** Das Requirement verlangt ausdrücklich, dass auch Tool-Statusaktualisierungen als sichtbare Verlaufsereignisse Zeitmarken auslösen (`requirement.md`, Zeile 132). Das bestehende ViewModel merged solche Updates jedoch in-place in die bereits vorhandene Tool-Karte und erzeugt keinen neuen chronologisch positionierten Eintrag (`inventory/acp-darstellung.md`, Zeilen 18–21; verifiziert in `src/Softwareschmiede.App/ViewModels/AcpSessionViewModel.cs`, `AppendEvent`, ToolCall-Merging). Schritt 5 wiederholt zwar die Anforderung und beschreibt Chunk-Merging/Hydratisierung (`project-plan.md`, Zeilen 186–188), entscheidet aber nicht, wo eine Zeitmarke bei einem Update einer älteren Tool-Karte erscheinen soll, ob der Update-Eintrag anders gerendert oder die Karte an der Minutengrenze anders behandelt werden muss. Ohne diese Entscheidung sind die Zeitmarken-Akzeptanzkriterien für Tool-Updates nicht eindeutig implementierbar.

6. **Negativtest für erfolglose technische Übergabe fehlt explizit.** Schritt 3 nennt erfolglose Versendungen im Anforderungstext als Nicht-Aktivität, die Testmatrix enthält aber nur positive Aktualisierung, Nicht-Aktualisierung durch Ausgaben/Heartbeats/Proben, Laufende und Monotonie. Der vom Issue verlangte und fachlich wichtige Fall „technischer Transport schlägt fehl ⇒ kein `LastActivityUtc`-Update“ sollte wegen der neuen Signalarchitektur explizit abgesichert werden.

7. **Statusfarben der Tool-Ausgänge haben keinen eigenen Verifikationsnachweis.** Schritt 1 übernimmt die Anforderung zwar im Text, die Akzeptanzkriterien und Testarten sprechen danach nur noch von den Eintragsart-Symbolen. Da das Issue auch die semantischen Statusfarben ausdrücklich in beiden Themes erkennbar verlangt, fehlt mindestens eine explizite Screenshot-/Test-Assertion bzw. ein dokumentierter manueller Nachweis für diese Farben.

## Hinweise

- Die getroffenen Entscheidungen zu gruppierten Modi, Backfill-Näherung, Prompt-Klassifikation für SCM-Fachprompts/Proben, Monotonie und Verhinderung paralleler ACP-Turns sind jeweils nachvollziehbar begründet und stehen nicht im Widerspruch zu den Issue-Vorgaben.
- Insbesondere die Entscheidung, die gruppierten Modi unverändert zu lassen, ist zulässig, weil das Issue diesen Scope ausdrücklich zur separaten Entscheidung stellt.
- Die Behandlung von Persistenzgenauigkeit (Unix-Millisekunden), Tie-Breakern, Chunk-Merging an Minutengrenzen und deterministischer Hydratisierung normaler Verlaufsereignisse ist im Plan gut erfasst.
- Die Inventory-Feststellung zu SCM-Retry-/Korrektur-„Folgeprompts“ ist gegenüber dem Quellcode nicht ganz scharf: Die sichtbare Korrekturinfrastruktur arbeitet wesentlich über `error.json`-Rückmeldungen im selben Versuch. Das ändert nichts an der grundsätzlich sinnvollen Klassifikationsentscheidung, sollte aber bei der Implementierung nicht als Beleg für einen zusätzlichen nicht vorhandenen Promptpfad missverstanden werden.
