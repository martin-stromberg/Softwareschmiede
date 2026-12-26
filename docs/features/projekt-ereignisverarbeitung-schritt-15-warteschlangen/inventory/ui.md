# UI und Lokalisierung

## `ProjectDetailViewModel`

Datei: `src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs`

- Besitzt `OrchestrationChat` (`ProjectOrchestrationChatViewModel`) und `OrchestrationUserPromptItems` (`ObservableCollection<OrchestrationUserPromptDisplayItem>`).
- `LoadOrchestrationDataAsync` lädt Einsicht, Transkript, Zwischenpromptliste und Audit im 2-Sekunden-Aktualisierungsrhythmus.
- `ApplyOrchestrationInsight` setzt Status-, Aktivitäts- und Fehlertexte und ruft `OrchestrationChat.UpdateAvailability(promptDeliverable, insight.IsTurnInProgress)` auf.
- `EnqueueIntermediatePromptAsync` ist der einzige UI-Zustellweg und nutzt ausschließlich die durable FIFO.
- Es existiert kein Löschkommando und keine Ereigniswarteschlangenliste.

## `ProjectOrchestrationChatViewModel`

Datei: `src/Softwareschmiede.App/ViewModels/ProjectOrchestrationChatViewModel.cs`

- Kapselt Eingabe, Senden, Fehlermeldung und durable Transkriptdarstellung.
- Leert die Eingabe erst nach erfolgreicher durable FIFO-Aufnahme; bei Fehlern bleibt der Text erhalten und der Fehler wird sichtbar.
- Besitzt keine Live-Berechtigungskarten und keine Direktzustellung.

## `OrchestrationDisplayItems`

Datei: `src/Softwareschmiede.App/ViewModels/OrchestrationDisplayItems.cs`

- `OrchestrationUserPromptDisplayItem` ist ein typisierter Verlaufseintrag mit Statusbadge, Zeitstempel/Versuchszähler, Text und Fehler.
- Er unterscheidet bisher nur die rohen Statuswerte; ein `Pending`-Eintrag mit `DeliveryError` wird nicht gesondert als fehlerhaft-rückgestellt benannt.
- `DisplayListSync.SyncItems` synchronisiert Listen positionsstabil ohne pauschalen Reset.

## `ProjectDetailView.xaml`

Datei: `src/Softwareschmiede.App/Views/ProjectDetailView.xaml`

- Der Projektchat liegt in einer Border-Karte mit `AcpSessionControl`; Höhe aktuell 420. Die Eingabe ist innerhalb des Controls am unteren Ende.
- Unterhalb des Chats existiert bereits „Zwischenprompt-Verlauf“ als `ListBox` mit typisierten Einträgen. Er steht nicht oberhalb des Eingabefelds, enthält keine Ereignisse und keine Löschaktion.
- Der Bereich nutzt konsistent `DynamicResource`-Brushes (`BackgroundBrush`, `SurfaceBrush`, `BorderBrush`, `PrimaryTextBrush`, `SecondaryTextBrush`, `AccentBrush`, `SuccessBrush`, `ErrorBrush`, `WarningBrush`).

## `AcpSessionControl`

Datei: `src/Softwareschmiede.App/Controls/AcpSessionControl.xaml`

- Aufgaben-Chat-Referenz: kompakte, links symbolisierte Nachrichten, wenig Chrome, runde Karten nur für strukturierte Notice-/Plan-/Error-Typen, einheitliche DynamicResource-Farben.
- Das Control enthält Scrollbereich, Fehlerkarte, Arbeitsindikator und Eingabezeile. Es ist generisch und wird auch im Aufgaben-Chat verwendet; projekt-spezifische Warteschlangen gehören nicht unkritisch in dieses gemeinsame Control.

## Lokalisierung

Dateien: `src/Softwareschmiede.App/Localization/UiStrings.resx`, `UiStrings.en.resx`, `UiStrings.cs`

Vorhanden sind u. a. `UserPromptStatusPending`, `UserPromptStatusProcessing`, `UserPromptStatusCompleted`, `UserPromptAttemptsFormat`, `Orch_InterPromptHistory`, `Orch_OpInterPromptEnqueued`. Es fehlen Texte für Warteschlange, Ereignisstatus, Löschen und Wettlauf-/Löschergebnisse.
