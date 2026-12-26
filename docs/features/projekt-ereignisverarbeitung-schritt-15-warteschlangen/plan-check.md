# Plan-Check

Status: **Plan vollständig**

Geprüft gegen `requirement.md`, `inventory.md`, Detailinventar und die acht verbindlichen Akzeptanzkriterien inklusive Schritt-9-Inputhinweis.

> Technische Abweichung vom Lifecycle: kein Subagenten-Startmechanismus verfügbar; Anforderung, Inventar, Plan und diese Prüfung wurden direkt im selben Agentenlauf erstellt. Zur Kompensation werden Implementierung, Reviews und Testnachweise jeweils gegen den dann aktuellen Endstand separat dokumentiert.

## Abdeckung der Akzeptanzkriterien

| AK | Bewertung |
|----|-----------|
| 1 wartender Zwischenprompt oberhalb Eingabe, ausschließlich FIFO | Geplant durch `PreInputContent`, sofortige durable FIFO-Aufnahme und unveränderten Host-Zustellpfad. |
| 2 einzeln löschbar, niemals zugestellt, Race ehrlich | Geplant durch atomare Pending-only-Löschung und `false`-Rückmeldung bei bereits begonnener Zustellung; keine Scheinlöschung. |
| 3 Zustände verständlich, Eingaben bleiben bei Fehlern erhalten | Geplant durch Statuslabels `wartend`, `in Zustellung`, `erneut anstehend`, Fehlerhinweis sowie unverändertem Input-Erhalt aus Schritt 14. |
| 4 Pending-/Processing-Ereignisse unterscheidbar | Geplant durch `ListQueueVisibleAsync` und gruppierte aktive/wartende Anzeige in Sequenz-/FIFO-Reihenfolge. |
| 5 nur kuratierte geheimnisfreie Ereigniszeile | Geplant durch zwingende Nutzung von `ProjectOrchestrationEventTranscriptCurator.Curate` und negative Inhaltstests. |
| 6 de/en resx, Dark/Light lesbar | Geplant durch ausschließliche DynamicResource-Brushes und neue Ressourcen in beiden resx-Dateien. |
| 7 keine Veränderung von Batching/Dedupe/Sequenz/Zustellpriorität; konsolidierte FlaUI-Tests | Plan ändert nur lesende/löschende Prompt-Pfade; Ereignisbatching bleibt unberührt. Der vorhandene konsolidierte E2E wird erweitert statt eine neue App-Instanz einzuführen. |
| 8 Designreferenz dokumentiert | Plan legt Einträge = Aufgaben-Chat-Referenz und Rahmen = Stitch-/DynamicResource-System fest; Abschlussdokumentation prüft dies explizit. |
| Schritt-9-Input Issue #603 | Plan nutzt den vorhandenen strukturierten `IsTurnInProgress`-Fakt und sichtbare Processing-Einträge; Ergebnis/Begründung wird im Abschluss dokumentiert, ohne auf Schritt 9 zu warten. |

## Prüfung auf Lücken und Risiken

1. **Keine Migration nötig:** Physische Pending-only-Löschung ist mit dem vorhandenen Schema möglich und verletzt keine Bestandsdaten; abgeschlossene Prompts bleiben durch die Transkript-Nutzerkarte nachvollziehbar.
2. **Race-Semantik:** Der Host markiert vor dem eigentlichen Senden durable `Processing`. Dadurch ist die Zustellung fachlich bereits begonnen; ein danach verweigertes Löschen ist ehrlich. Umgekehrt verhindert eine zuerst committed Löschung den Sendepfad, weil der Host die Zeile vor dem Senden nicht mehr erfolgreich fortschreiben kann.
3. **Event-Reihenfolge:** Die UI-Gruppierung ist reine Darstellung. Die Abfrage beeinflusst weder Batchbildung noch Dedupe noch die lokale Zustellsequenz.
4. **Gemeinsames Control:** Die optionale Einschubfläche muss im Aufgaben-Chat unsichtbar bleiben. Das wird durch Null-Content erreicht und im Code-Review geprüft.
5. **Parallelarbeit Schritt 16:** Der XAML-Eingriff bleibt auf den bestehenden Chat-/Zwischenprompt-Block beschränkt; Audit-Blöcke werden nicht geändert.
6. **Keine Stall-Heuristik:** Die Anforderung verlangt Bewertung, nicht zwingend einen neuen Stall-Detektor. Der Plan macht Stalls über dauerhaft sichtbare Processing-/Turn-Zustände erkennbar, ohne unbewiesene Timeout-Schwellen zu erfinden.

## Testbedarf

Unit-/Integrationstests für Löschung, Abfrage, Mapping und Geheimnisfreiheit plus erweiterter realer FlaUI-Nachweis sind vollständig geplant. Beide verbindlichen Testlanes bleiben Pflicht.

## Entscheidung

Der Plan ist vollständig und implementierbar. Keine offenen Punkte.
