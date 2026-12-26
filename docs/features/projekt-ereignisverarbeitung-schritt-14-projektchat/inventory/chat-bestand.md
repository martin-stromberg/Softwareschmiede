# Inventory-Detail: Bestehende Chat- und Datenarchitektur

## Aufgaben-Chat

- `src/Softwareschmiede.App/Controls/AcpSessionControl.xaml` enthält Templates für Agenten-, Nutzer-, Gedanken-, Tool-, Plan-, Hinweis-/Fehler- und Zeitmarken-Einträge, Eingabezeile, Senden-Button, Berechtigungskarte und Arbeitsanzeige.
- Das Control war vor Schritt 14 faktisch an `AcpSessionViewModel` gekoppelt; Strg+Enter castete konkret auf dieses ViewModel.
- `AcpSessionViewModel` enthielt neben Live-Session-, Berechtigungs-, Sende- und Lifecyclelogik auch die eigentliche Verlaufsaufbereitung (Chunk-Merging, Tool-Korrelation, Zeitmarken, Dedupe). Diese Aufbereitung ist datenquellen-neutral extrahierbar.

## Durable Projektdatenquelle

- Schritt 13 persistiert neue Orchestrierungsbeiträge in `ProjectOrchestrationTranscriptEntries` konsolidiert und mit `TurnId`, `Sequence`, `GroupId`, `CorrelationId` sowie `SessionId`.
- `ProjectOrchestrationInsightService.ListTranscriptAsync` liefert die zentrale, bereits kompatibilisierte Lesefassung; die UI soll keine eigene Altdatenlogik ergänzen.
- `ProjectOrchestrationUserPromptService.EnqueueAsync` ist der einzige fachlich zulässige UI-Zustellweg für Zwischenprompts; die eigentliche ACP-Zustellung erfolgt später hostseitig turn-serialisiert.

## Risiken

- Ein naiver Adapter könnte eigenständige durable Karten wegen aufeinanderfolgender Rendersequenzen erneut streamartig verschmelzen.
- Ein kompletter Listen-Reset bei jedem Refresh zerstört Scrollkontext; der vorhandene `DisplayListSync` deckt zwar Append/Replace ab, nicht aber gleichzeitige Fortschreibung plus Anhängen ohne Reset.
- Tool-Titel und Status liegen in den durable kuratierten deutschen Texten vor; die Anzeige muss sie für die Aufgaben-Chat-Darstellung strukturiert rekonstruieren, ohne neue Rohdaten zu persistieren.
