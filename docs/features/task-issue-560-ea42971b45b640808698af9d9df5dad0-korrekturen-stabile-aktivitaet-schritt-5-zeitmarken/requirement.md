# Anforderung – Schritt 5: Sparsame Zeitmarken im ACP-Verlauf

Verbindlicher Vertrag: `docs/projects/task/issue-560-ea42971b45b640808698af9d9df5dad0-korrekturen-stabile-aktivitaet/project-plan.md`, Abschnitt „Schritt 5: Sparsame Zeitmarken im ACP-Verlauf“ (Zeilen 235–258). Das Projekttracking wird von diesem Schritt nicht verändert.

## Kernziel

Der ACP-Verlauf erhält eigenständige, dezente Zeitmarken-Trenner. Sie geben zeitliche Orientierung, ohne jede Ausgabe mit einem Zeitstempel zu überladen.

## Verbindliches Verhalten

1. Vor der ersten sichtbaren Ausgabe jeder neuen Minute in lokaler Benutzerzeit steht genau eine Zeitmarke; weitere Ausgaben derselben Minute erzeugen keine weitere.
2. Sichtbare Ausgaben umfassen Benutzer-Prompts/lokale Prompt-Ausgaben, Agentennachrichten, Denkspuren, Tool-Aufrufe und sichtbare Tool-Statusaktualisierungen, Pläne, Hinweise und Fehler.
3. Zeitquelle ist ausschließlich `AcpSessionEvent.TimestampUtc`. Anzeige `HH:mm`; Datum beim Verlaufsbeginn und am Datumswechsel. Automation-Name „Ausgaben um HH:mm“.
4. Streaming-Chunks werden weiterhin innerhalb einer Minute zusammengeführt; an einer Minutengrenze wird das Merging gebrochen und genau eine neue Zeitmarke chronologisch eingefügt.
5. Live-Verarbeitung und Reattach-Hydratisierung laufen durch denselben Pfad und erzeugen positionsidentische Zeitmarken und Tool-Karten ausschließlich aus `(Kind, ToolCallId, TimestampUtc, Sequence)`.
6. Tool-Statusaktualisierungen verschieben ihre einmalige fortgeschriebene Karte ans Verlaufsende: in unmarkierter Minute mit genau einer vorher eingefügten Zeitmarke, in bereits markierter Minute ohne neue Marke. Mehrere Updates folgen strikt der Ereignisreihenfolge; je `ToolCallId` existiert höchstens eine Karte.
7. Eine verwaiste Zeitmarke ist explizit akzeptiert, wenn die verschobene Tool-Karte die einzige Ausgabe ihrer Ursprungsminute war. Eingefügte Zeitmarken sind unveränderlich.
8. Zeitmarken beeinflussen weder `LastActivityUtc` noch die Aufgabenlistensortierung.
9. Die Darstellung ist dezent und in beiden Themes lesbar.
10. Akzeptanzkriterien 1–8 des Projektplans sind vollständig nachzuweisen.

## Scope-Ausschlüsse

- Kein Merge, kein Push, kein Branchwechsel.
- Keine Änderung an SCM-, Aktivitäts- oder Aufgabenlisten-Sortierlogik.
- Keine neue Einzel-E2E-Methode pro Teilaspekt; der konsolidierte `E2E_AcpSessionMode`-Lauf wird erweitert.
- Keine neuen Drittanbieter-Abhängigkeiten.
