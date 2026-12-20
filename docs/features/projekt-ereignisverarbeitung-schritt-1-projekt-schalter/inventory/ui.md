# UI — Bestandsaufnahme

## `ProjectDetailView.xaml`
Datei: `src/Softwareschmiede.App/Views/ProjectDetailView.xaml` (844 Zeilen)

- **Orchestrierungsbereich** (Zeilen 180–459): `Border` mit `AutomationProperties.Name="OrchestrationSection"`, Sichtbarkeit an `IsOrchestrationSectionVisible` gebunden (`BoolToVisibilityConverter`). Enthält: Aktualisieren-Button (`RefreshOrchestration`), Sessionstatus-Zeile (`OrchestrationStatus`, `OrchestrationSessionId`), Plugin-Diagnose, Aktivitätszeile, Zwischenprompt-Eingabe, projektbezogenen Prompt, **Pause-Block**, Audit-Einsicht mit Freitextfilter.
- **Pause-Block (Zeilen 399–429) — direkte UI-Vorlage für den Schalter:** innerer `Border` mit `Grid` zweispaltig: links `TextBlock`-Titel („Projektbezogene Pause") + Status-`TextBlock` (`AutomationProperties.AutomationId="OrchestrationPauseStatus"`, an `OrchestrationPauseText` gebunden), rechts Umschalt-`Button` (`Content` an `OrchestrationPauseButtonText`, `AutomationProperties.Name="ToggleOrchestrationPause"`, `Command` an `ToggleOrchestrationPauseCommand`).
- Rückmeldungen erscheinen in `OrchestrationOperationMessage` (TextBlock im Bereich).
- Alle Texte sind deutsche Literale; keine resx-Verwendung in der gesamten App.

## Automatisierungs-Muster für E2E

- Bedienelemente werden über `AutomationProperties.Name` (Buttons, Eingaben) bzw. `AutomationProperties.AutomationId` (Status-Texte) angesprochen; die FlaUI-Tests nutzen `WaitForElement(mainWindow, cf => cf.ByName("..."))`, `WaitForTextValue`, `ReadElementText`, `ClickButton`, `AssertWithinWindow` (geometrische Assertions).
- Nachweis-Screenshots über `CaptureEvidence(mainWindow, "<name>.png")`.

## Sichtbarkeitslogik

`IsOrchestrationSectionVisible` (`ProjectDetailViewModel.cs` Zeilen 267–275): Der Orchestrierungsbereich ist bewusst **ausschließlich** im globalen smarten Orchestrierungsmodus und bei bereits persistiertem Projekt sichtbar. Im klassischen Modus ist der Bereich vollständig verborgen (durch E2E-Test `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` abgesichert: `Assert.Null(...ByName("OrchestrationSection"))` im klassischen Modus).
