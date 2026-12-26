# Anforderung: Chatartige Warteschlangen für Zwischenprompts und vorgehaltene Ereignisse

## Fachliche Zusammenfassung

Der Projektchat der smarten Orchestrierung erhält oberhalb des Eingabefelds einen ehrlichen, chatartigen Warteschlangenbereich. Er zeigt durable vorgehaltene Benutzer-Zwischenprompts aus `ProjectOrchestrationUserPrompt` und vorgehaltene bzw. aktuell verarbeitete Orchestrierungsereignisse aus `ProjectOrchestrationEvent` in verständlicher Form, ohne Zustellreihenfolge, Batching, Dedupe oder Zustellmechanik zu verändern. Wartende Zwischenprompts sind einzeln durable löschbar; der Wettlauf mit einer bereits beginnenden Zustellung wird ehrlich gemeldet.

## Betroffene Klassen und Komponenten

- `ProjectOrchestrationUserPromptService` — durable FIFO-Aufnahme und künftig durable Löschung noch wartender Prompts.
- `ProjectOrchestrationUserPrompt` / `ProjectOrchestrationUserPromptStatus` — vorhandener Zustellzustand; Löschung erfolgt bevorzugt ohne Schemaänderung als atomare Pending-only-Löschung.
- `ProjectOrchestrationEventStore` — künftig listenorientierte lesende Abfrage von Pending-/Delivered-/Processing-Ereignissen statt reinem Pending-Zähler.
- `ProjectOrchestrationEvent` / `ProjectOrchestrationEventStatus` — durable Fakten zu lokaler Sequenz, Status, Batch und Zeitpunkt.
- `ProjectOrchestrationEventTranscriptCurator` — einzige Anzeigequelle für kuratierte, geheimnisfreie Ereigniszeilen.
- `ProjectOrchestrationInsightService` / `ProjectOrchestrationInsight` — bestehender strukturierter Turn-/Arbeitsfakt `IsTurnInProgress` für Sichtbarkeit von Turn-Stalls.
- `ProjectDetailViewModel`, `OrchestrationDisplayItems` — Zusammenführung, typsichere Anzeigeitems, Löschkommando und ehrliche Rückmeldungen.
- `ProjectDetailView.xaml` — neuer Warteschlangenbereich oberhalb des Projektchat-Eingabefelds; Rahmen folgt dem Stitch-System, Einträge der Aufgaben-Chat-Referenz.
- `UiStrings.resx` / `UiStrings.en.resx` — alle neuen sichtbaren Texte deutsch und englisch.
- Unit-/Integrations-/FlaUI-E2E-Tests in `Softwareschmiede.Tests`.

## Implementierungsansatz

1. Der bestehende FIFO-Zustellweg bleibt unverändert: `ProjectOrchestrationChatViewModel` ruft ausschließlich `ProjectOrchestrationUserPromptService.EnqueueAsync`; es gibt keinen Direktzustellungsweg aus der UI.
2. `ProjectOrchestrationUserPromptService` erhält eine atomare Löschoperation, die ausschließlich Datensätze im Status `Pending` entfernt. Ein Rückgabewert/ eine verständliche Ausnahme macht den Zustellungs-/Lösch-Wettlauf ehrlich sichtbar.
3. `ProjectOrchestrationEventStore` erhält eine rein lesende, listenorientierte Abfrage der sichtbaren Warteschlangenereignisse (`Pending`, `Delivered`, `Processing`) in fachlich nachvollziehbarer Ordnung.
4. Das Projekt-ViewModel kombiniert Zwischenprompts und Ereignisse zu einem typisierten Warteschlangenbestand. Ereignistexte werden ausschließlich über `ProjectOrchestrationEventTranscriptCurator.Curate` erzeugt; Rohpayload, technischer Batch-Prompt und Boundary-Marker werden niemals in Anzeigeitems übernommen.
5. Die XAML-Darstellung wird chirurgisch im vorhandenen Orchestrierungsbereich verschoben/ersetzt: Warteschlange oberhalb des Projektchats bzw. dessen Eingabefeld, kompakte chatartige Einträge, Statusbadge, Zeit-/Zustandstext, Löschbutton nur bei noch wartendem Prompt.
6. Die Schritt-9-Beobachtung zu Turn-Stalls wird gegen den vorhandenen strukturierten `IsTurnInProgress`-Fakt und die neuen Processing-Einträge bewertet und im Abschluss dokumentiert.

## Konfiguration

Keine neue Konfiguration. Verhalten und Grenzen folgen den bestehenden durable-Orchestrierungsregeln.

## Verbindliche Akzeptanzkriterien

1. Ein abgesendeter Zwischenprompt erscheint bei laufendem Turn unmittelbar als chatartiger wartender Eintrag oberhalb des Eingabefelds; die Zustellung erfolgt ausschließlich turn-sequenziert über die durable FIFO.
2. Jeder noch wartende Prompt ist einzeln löschbar; ein gelöschter Prompt wird niemals zugestellt. Prompts im Zustellungs-/Endzustand sind nicht löschbar; der Zustellungs-/Lösch-Wettlauf wird eindeutig und ehrlich behandelt.
3. Wartende, in Zustellung befindliche und fehlerhaft-rückgestellte Prompts sind ohne technische Rohdaten unterscheidbar; Eingabetexte gehen bei Aufnahmefehlern nicht verloren.
4. Pending- und Processing-/aktuelle Batch-Ereignisse erscheinen als chatartige Warteschlangeneinträge; erkennbar ist, was aktuell verarbeitet wird und was noch ansteht.
5. Ereignis-Einträge verwenden ausschließlich die kuratierte geheimnisfreie Anzeigezeile; Tests weisen nach, dass Rohpayloads, technische Host-Prompts, Boundary-Marker und Geheimnisse nicht sichtbar sind.
6. Alle neuen Texte liegen in deutschen und englischen resx-Ressourcen; Dark- und Light-Theme bleiben lesbar.
7. Batching, Dedupe, Sequenztreue und Zustellpriorität bleiben unverändert; FlaUI-Tests bleiben auf möglichst wenige App-Instanzen konsolidiert.
8. Der Designreferenz-Abgleich ist dokumentiert: Einträge folgen der Aufgaben-Chat-Referenz, der Rahmen dem abgenommenen Stitch-System aus Schritt 10.
9. Vor Abschluss wird bewertet und dokumentiert, ob die Warteschlangen-/Zustandsanzeige die aus Schritt 9 bekannten unsichtbaren Turn-Stalls (Issue #603) sichtbar macht oder warum dies zurückgestellt wird.

## Offene Fragen

Keine. Die Designfestlegung und die Schritt-9-Inputpflicht sind in der Anforderung bereits konkret benannt.
