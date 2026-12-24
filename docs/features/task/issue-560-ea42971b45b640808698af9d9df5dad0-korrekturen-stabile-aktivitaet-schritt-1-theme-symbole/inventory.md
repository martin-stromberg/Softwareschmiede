# Bestandsaufnahme

## Kernbefunde

### `src/Softwareschmiede.App/Controls/AcpSessionControl.xaml`
- Vier Eintrags-Templates mit linker Symbolspalte (`ColumnDefinition Width="22"`):
  - `AgentMessageEntryTemplate` Z.35: `<TextBlock Text="&#x1F4AC;" FontSize="13" .../>` — **kein Foreground**
  - `UserMessageEntryTemplate` Z.46: `<TextBlock Text="&#x1F5E8;" .../>` — **kein Foreground**
  - `ThoughtEntryTemplate` Z.111: `<TextBlock Text="&#x1F4AD;" .../>` — **kein Foreground**
  - `ToolCallEntryTemplate` Z.123: `<TextBlock Text="&#x1F6E0;" FontSize="12" .../>` — **kein Foreground**
- Statusglyph `ToolCallEntryTemplate` Z.135-157: Style mit `<Setter Property="Foreground" Value="{DynamicResource AccentBrush}" />` als Basis plus DataTrigger `completed`→SuccessBrush, `failed`→ErrorBrush, `cancelled`→SecondaryTextBrush — bereits ausschließlich DynamicResource.
- Vorhandene zentrale Styles im selben Resources-Abschnitt: `AcpSelectableTextStyle`, `AcpEntryCardStyle` — Muster für einen zentralen Symbol-Style.

### Themes (`src/Softwareschmiede.App/Themes/DarkTheme.xaml` / `LightTheme.xaml`)
- Beide Themes pflegen die Schlüssel `SecondaryTextBrush` (Dark #A0A0A0, Light #666666), `AccentBrush` (Dark #4CC2FF, Light #0078D4), `SuccessBrush` (Dark #6CCB5F, Light #107C10), `ErrorBrush` (Dark #FF6B6B, Light #C42B1C), `BackgroundBrush` (Dark #1C1C1C, Light #FAFAFA), `SurfaceBrush` (Dark #2D2D2D, Light #FFFFFF) jeweils an identischen Zeilenpositionen.
- `SecondaryTextBrush` ist damit eine in beiden Themes gepflegte, für den Verlaufshintergrund kontrastreiche Ressource (Dark ≈ 7:1 auf #1C1C1C, Light ≈ 5,3:1 auf #FAFAFA) — als Symbolfarbe wiederverwendbar, ohne neue Theme-Schlüssel einführen zu müssen.

### Control-Tests
- `src/Softwareschmiede.Tests/App/Controls/AcpSessionControlTests.cs`: XAML-Stringtests (ReadControlXaml hilfsmethode, sucht slnx-Wurzel).
- `src/Softwareschmiede.Tests/App/Views/ScmEventQueueViewTests_Theme.cs`: Muster für das direkte Laden der Theme-XAMLs als ResourceDictionary plus Kontrastprüfung (Luminance/Contrast-Helfer, STA-Runner `WpfUnitTestHelpers.RunOnSta`).

### E2E
- `src/Softwareschmiede.Tests/E2E/MainTest.cs` Methode `E2E_AcpSessionMode` (Z.51): konsolidierter Lauf, ruft `AcpSessionMode_StructuredUiPermissionReattachAndTranscriptExport_E2E` und `AcpSessionMode_StartErrorVisibleAndConsoleFallbackUsable_E2E` in einem App-Lifecycle.
- `E2E_AcpSessionMode.cs`: der Verlauf erzeugt Tool-Aufrufe mit Statusübergängen running (⟳) → completed (✓). Permission-Beantwortung über `taskDetail.AnswerAcpPermission("Einmal erlauben")`.
- `WpfTestBase.CaptureEvidence(element, fileName)` (Z.1158): schreibt nur, wenn `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR` gesetzt ist.
- Theme-Umschaltung zur Laufzeit: `SettingsView.SetDesignMode("Light"|"Dark")` + `SaveSettings()` (DarkModeService.SetModeAsync tauscht das ResourceDictionary live; DynamicResource aktualisiert alle offenen Fenster). Bestehender Helfer `SettingsView.GetDesignMode/SetDesignMode` bereits vorhanden.

### ACP-Testserver (`src/Softwareschmiede.AcpTestServer/Program.cs`)
- Prompts werden mit `user_message_chunk`-Echo, `agent_thought_chunk` (ACP_TEST_THOUGHT), `plan`, `tool_call` (tool-1, status `running`) beantwortet; nach Permission-Antwort: `tool_call_update` status `completed` (Z.179) — **es gibt keinen Pfad für `failed`**. Für den Nachweis der ErrorBrush-Statusfarbe muss der Testserver für ein Prompt-Präfix (z. B. `ACP_TEST_FAILTOOL`) den Tool-Call mit `failed` abschließen. Abschlussmeldung `ACP_TEST_DONE: {prompt}` via `FinishPromptAsync`.

## Risiken / Hinweise
- Emoji-Glyphen können je nach Font-Farbrasterung farbig dargestellt werden; die Anforderung verlangt dennoch explizit eine theme-taugliche Foreground-Bindung — umgesetzt wie gefordet. Keine neuen Drittanbieter-Abhängigkeiten nötig.
