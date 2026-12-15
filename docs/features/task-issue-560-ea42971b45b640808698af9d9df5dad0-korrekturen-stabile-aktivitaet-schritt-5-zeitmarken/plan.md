# Umsetzungsplan – Schritt 5: Sparsame Zeitmarken im ACP-Verlauf

## Entwurf

### 1. Eintragsmodell und zentrale Ableitung

- Neuer Eintragstyp `AcpSessionEntryKind.TimeMarker`.
- `AcpSessionEntry` erhält `TimestampUtc` und `AutomationName` als reine Anzeige-/Testbarkeitsinformationen.
- `AcpSessionViewModel.AppendEvent` bleibt der einzige Verarbeitungspfad für Live-Events und Hydratisierung.
- Vor jeder sichtbaren Ausgabe wird aus `AcpSessionEvent.TimestampUtc` die lokale Minutenbelegung bestimmt. Eine Minute wird höchstens einmal in einem `HashSet` markiert; die erzeugte Zeitmarke wird am aktuellen Ende eingefügt und danach nie verändert.
- Datumsformat: erste Marke des Verlaufs sowie erste Marke nach einem Datumswechsel `dd.MM.yyyy HH:mm`; sonst `HH:mm`. Automation-Name immer `Ausgaben um HH:mm`.
- Zeitzone kommt aus dem injizierbaren `TimeProvider` (produktiv `TimeProvider.System`); die Zeitpunkte selbst kommen ausschließlich aus den Ereignissen.

### 2. Streaming

- Bestehendes Chunk-Merging bleibt innerhalb derselben lokalen Minute erhalten.
- An einer Minutengrenze wird nicht mehr in die vorherige Karte gemergt. Dadurch steht die neue Zeitmarke chronologisch zwischen den Textteilen und es entsteht keine Zeitmarkenflut.

### 3. Tool-Statusaktualisierungen

- Wie bisher wird fachlich je `ToolCallId` nur eine Karte fortgeschrieben (Titel/Text des ursprünglichen Aufrufs bleiben bei deltaartigen Updates erhalten).
- Neu: Nach dem Merge wird diese Karte aus ihrer alten Position entfernt und ans aktuelle Verlaufsende angehängt.
- Die Zeitmarke der Update-Minute wird zuvor durch denselben zentralen Pfad ergänzt, falls die Minute noch nicht markiert ist. Bereits markierte Minuten erhalten keine zusätzliche Marke.
- Der akzeptierte verwaiste-Marken-Randfall ergibt sich deterministisch und wird testfestgeschrieben.

### 4. UI/Theme

- Eigenes `TimeMarkerEntryTemplate`: hauchdünne Trennlinien links/rechts plus kleiner zentrierter Zeittext.
- Farben ausschließlich über `DynamicResource BorderBrush`/`SecondaryTextBrush`; keine festen Farben und kein neuer Theme-Schlüssel nötig.
- `AcpTimeMarker` als AutomationId; `AutomationProperties.Name` gebunden an `AutomationName`.

### 5. Tests

- ViewModel-Unit-Tests mit `ReplayableFakeAcpSession` und `FakeTimeProvider`: Minutenlogik, alle sichtbaren Arten, lokale UTC-Umrechnung, Streaming-Bruch, Datumswechsel, Automation-Name, Tool-Update-Matrix, Sequenzreihenfolge, Einmaligkeit je ToolCallId, Hydratisierungsidentität und verwaiste Marke.
- Control-Tests: Template vorhanden/theme-tauglich; Selector mappt `TimeMarker`.
- Konsolidierter `E2E_AcpSessionMode`: sichtbarer Automation-Nachweis, Screenshots in Dark/Light, Reattach-Vergleich der Zeitmarken und einer positionsgetreuen Chronologieprobe inklusive Tool-Update-Pfad.
- Keine neue E2E-Einzelmethode; keine temporären Runner im Endzustand.

## Verifikation

1. Vollständiger Build `dotnet build Softwareschmiede.slnx`.
2. Stabile Lane synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`.
3. Konsolidierter ACP-E2E separat mit Screenshot-Verzeichnis.
4. Visuelle Einzelprüfung aller neuen/geänderten Screenshots.
5. `dotnet format Softwareschmiede.slnx --verify-no-changes`.

## Offene Punkte

Keine.
