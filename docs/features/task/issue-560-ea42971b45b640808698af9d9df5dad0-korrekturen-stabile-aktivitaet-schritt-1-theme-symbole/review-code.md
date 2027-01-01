# Code-Review

**Status: Keine Befunde**

## Geprüfte Änderungen
1. `src/Softwareschmiede.App/Controls/AcpSessionControl.xaml`
   - Zentraler Style `AcpEntrySymbolStyle`: DynamicResource ist korrekt (Theme-Wechsel zur Laufzeit); StaticResource für den Style-Verweis ist korrekt, da der Style selbst statisch ist.
   - Kein Symbol-TextBlock setzt mehr eine eigene Farbe; Margin/VerticalAlignment korrekt in den Style verlagert, abweichendes FontSize bleibt inline — minimale, vollständige Verlagerung.
2. `src/Softwareschmiede.AcpTestServer/Program.cs`
   - ACP_TEST_FAILTOOL-Auswertung erfolgt vor `FinishPromptAsync` (das `pendingPromptText` zurücksetzt) — Reihenfolge korrekt.
   - Eindeutige toolCallIds (`tool-{counter}`) pro Prompt: realistischeres Protokollverhalten; alle vier Verwendungsstellen (tool_call, Permission-Params, beide tool_call_update-Pfade) konsistent auf `activeToolCallId` umgestellt. Keine anderen Tests referenzieren die IDs des E2E-Testservers (die `tool-1`-Treffer in Unit-Tests betreffen den unabhängigen FakeAcpAgent).
3. `src/Softwareschmiede.Tests/App/Controls/AcpSessionControlTests.cs`
   - Zähllogik „jede Foreground-Setzung muss DynamicResource sein" korrekt: bei fester Farbe divergieren die Zählwerte.
   - Abschnitts-Extraktion des Statusglyphs endet am ersten `</TextBlock>` nach `{Binding StatusGlyph}` — korrekt für dieses Template.
4. `src/Softwareschmiede.Tests/App/Controls/AcpSessionControlTests_Theme.cs`
   - Lädt die Theme-XAMLs dateibasiert per XamlReader (pack-URIs stehen im Testhost nicht zur Verfügung — anfänglicher Fehler im Lauf erkannt und korrigiert); Kontrastrechnung identisch zum etablierten Muster in `ScmEventQueueViewTests_Theme`.
   - Schwellen fachlich korrekt: 4,5:1 (Text) für die Symbolfarbe, 3:1 (Nicht-Text/Glyphen) für Statusfarben.
5. `src/Softwareschmiede.Tests/E2E/E2E_AcpSessionMode.cs`
   - Nachweise getrennt: (a) `AcpEntriesList` für Eintragsart-Symbole, (b) `AcpSessionPanel` für Statusfarben — keine redundanten byte-identischen Dateien mehr.
   - Theme-Rückwechsel auf Dark am Ende verhindert Seiteneffekte auf das zweite Szenario im selben App-Lifecycle.
   - Kein neuer eigener E2E-Test — konsolidiert angehängt, projektkonform.

## Befunde
Keine.
