# Detail: Lesekompatibilität und kuratierte Ereignisdarstellung

## Erlaubte Ereignisfelder

Aus `ProjectOrchestrationEvent` bzw. dem normalisierten JSON sind für die Anzeige zulässig:

- `Kind` und `EventType` (Ereignisart)
- `Reference.Kind`, `Reference.Number`, `Reference.TitleOrName` (Quellobjekt)
- `Repository.FullName` (Repositoryname)
- `Sender.Login` oder `Actor.Login` (Auslöser, soweit vorhanden)
- `OccurredUtc` (Zeitpunkt)
- `EventKey` ausschließlich als interne `CorrelationId`, nicht als Haupttext erforderlich

Nicht zulässig in der Anzeigezeile sind ausdrücklich:

- `RawPayload` und `RawPayloadSha256` (Hash ist nutzerseitig nutzlos)
- `Body` und sonstige Freitexte (potenziell injizierend/sensibel und nicht angefordert)
- vollständige serialisierte NormalizedPayload
- Host-Prompt, Boundary-Marker, Regelwerk- oder Systempromptinhalte

## Altdaten-Klassifikation

Legacy-Zeilen sind erkennbar an fehlenden neuen Konsolidierungsfeldern (`TurnId`, `Sequence`, `GroupId`, `CorrelationId`). Sie werden nicht verändert.

Leseseitige Regeln:

1. `event-batch`-Zeilen werden niemals mit gespeichertem Prompttext dargestellt.
2. Wenn die `BatchId` zu durable gespeicherten Ereignissen auflösbar ist, entsteht je Ereignis eine kuratierte Ereignisdarstellung aus denselben erlaubten Feldern wie für neue Daten.
3. Wenn die Batch-Zuordnung nicht auflösbar ist, entsteht eine neutrale Karte „Ältere Ereignisaufzeichnung“ ohne Promptinhalt.
4. Technische Initial-/Host-Prompt-Alteinträge werden anhand eindeutiger Host-Vertrags-/Boundary-Marker erkannt und neutral als ältere technische Aufzeichnung dargestellt.
5. Aufeinanderfolgende Legacy-`agent`- oder `thought`-Zeilen desselben Sessions werden nur dann wörtlich konkateniert, wenn sie zeitlich eng und ununterbrochen benachbart sind. Unsichere Gruppen werden zu einer ausdrücklich als ältere Aufzeichnung gekennzeichneten Karte zusammengefasst; Einzelne Tokenfragmente werden in keinem Fall ausgegeben.
6. Kohärente Legacy-Einträge anderer Arten (`user`, eindeutige `system`-Hinweise, `error`, `plan`, `tool`) bleiben inhaltlich unverändert, weil sie nicht zwingend Tokenfragmente sind.

## Sortierung

Neue Einträge besitzen eine monotone `Sequence`; Legacy-Einträge besitzen sie nicht. Der Lesepfad ordnet daher primär stabil nach dem durable Aufzeichnungszeitpunkt und verwendet `Sequence` sowie `Id` als Tiebreaker. Das verändert bestehende Zeitsemantik nicht und nutzt die neue exakte Ordnung dort, wo sie vorhanden ist.

## Darstellungsauswirkung

Schritt 13 ändert nicht die endgültige Chat-UI. Damit die bestehende Timeline jedoch bereits die verbindliche Lesefassung zeigt, muss die Aufbereitung im zentralen `ProjectOrchestrationInsightService.ListTranscriptAsync` erfolgen, nicht in einer späteren neuen UI. Ein neuer EntryType `event` benötigt lediglich einen lokalisierten Typnamen und Farbzuordnung in der vorhandenen Timeline.
