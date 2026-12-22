# Detailinventar: Aktivierung, DF-4 und UI-Kennzeichnung

## Projektaktivierung

`ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` (`src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs:154-161`) persistiert den projektbezogenen Schalter ohne fachliche Vorbedingung. Die UI ruft diese Methode in `ProjectDetailViewModel.ToggleSmartOrchestrationEnabledAsync` (`src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs:985-1032`) und zeigt Ausnahmen als `OrchestrationOperationMessage` an — ein geeigneter Pfad für konkrete behebbare Befunde.

Zur Laufzeit prüfen Host und MCP-Schicht den Schalter frisch:

- kein Sessionstart nur wegen Ereignissen bei deaktiviertem Projekt (`ProjectOrchestrationSessionHost.cs:828-865`),
- keine Batchbildung/Zustellung bei deaktiviertem Projekt (`ProjectOrchestrationSessionHost.cs:924-936`),
- MCP-Ereignisexposition ist fail-closed gesperrt (`OrchestrationMcpToolService` um Zeile 164).

Eine analoge Prüfung des Regelwerks existiert nicht.

## Globale Aktivierung

Der globale Moduswechsel besitzt ein eigenes fail-closed-Gate in `ScmProcessingModeService.ValidateSmartActivationAsync` (`src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs:94-282`) für GitHub-App, Migration, Repository-Konflikte, Pull-Probe und Plugin-Zertifizierung. Der Ergänzungsprompt ist dort nicht Teil der Prüfung.

Für Schritt 6 ist die wirksame fachliche Aktivierung eines Projekts entscheidend: Der globale Modus allein verarbeitet noch kein Projekt. Dennoch soll die UI die Regelwerk-Voraussetzung im smarten Bereich verständlich nennen.

## Globale/projektbezogene Prompt-Eingaben

- globaler Prompt: `SettingsView.xaml:549-571`, `SettingsViewModel.GlobalOrchestrationPrompt`; Speicherung als eigener Datensatz mit 64-KiB-Validierung.
- projektbezogener Prompt: `ProjectDetailView.xaml` um Zeilen 399-427, `ProjectDetailViewModel.OrchestrationPromptText`; Speicherung über `ProjectOrchestrationService.SetOrchestrationPromptAsync`.

## Klassische Prompt-Anhänge

Schlüssel in `AppSettingService.cs:61-73`:

- `scm.prompt.append.general`
- `scm.prompt.append.issue`
- `scm.prompt.append.issuecomment`
- `scm.prompt.append.pr`
- `scm.prompt.append.prcomment`

Einzige fachliche Verwendung: `ScmEventOrchestrator` um Zeile 412 im klassischen Zustellversand. Der smarte Pfad nutzt sie nicht. Die Bereichserklärung in `SettingsView.xaml:659-662` beschreibt die Anhänge neutral; die fünf Feldüberschriften (`Allgemein`, `Issue`, `Issue-Kommentar`, `Pull Request`, `Pull-Request-Kommentar`) nennen die klassische Begrenzung nicht. Der Bereich wird im smarten Modus ausgeblendet (`SettingsViewModel.IsPromptAppendVisible`, Zeilen 899-900), was jedoch keine unmissverständliche Kennzeichnung der Einstellungen selbst ist.
