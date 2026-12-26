# Inventory-Detail: Schritt-10-Artefakt-Dreiteilung

## Zu entfernen

- `OrchestrationTranscriptDisplayItem.BuildList` samt Zeitabschnitten, Datumstrennern und Timeline-Projektionsmodellen
- Timeline-`ListBox` und alle Timeline-Templates in `ProjectDetailView.xaml`
- timeline-spezifische `TranscriptKind*`-Texte und Theme-Farben/Brushes `Transcript*`
- separate Zwischenprompt-Eingabe außerhalb des Chats (`IntermediatePromptInput`, `SendIntermediatePrompt`)

## Zu behalten

- Ribbon-System und Projektansichts-Container
- Dark-/Light-Theme-System ohne timeline-spezifische Sonderfarben
- Refresh-Timer und `DisplayListSync`
- Sessionstatus-, Pluginstatus-, Pause-, Prompt-Editor- und Smart-Schalter-Kacheln
- Zwischenprompt-FIFO-Anzeige als Bestand bis zur Vollendung in Schritt 15
- Audit-Einsicht bis zur Verlagerung in Schritt 16
- Redesigns von `ScmEventQueueView` und `SettingsView`

## Neu/nachzuziehen

- Wiederverwendung von `AcpSessionControl`
- datenquellen-neutraler Renderingkern für Live- und durable Daten
- Adapter-ViewModel über `ProjectOrchestrationTranscriptEntries`
- de/en-Lokalisierung der bisher hartkodierten sichtbaren Control-Texte
