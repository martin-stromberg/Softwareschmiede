# Umsetzungsplan – Theme-taugliche Eintragsart-Symbole im ACP-Verlauf

## Scope-Klärung
- **Verarbeitungseinheit:** Die vier Eintragsart-Symbole der linken Symbolspalte in `AcpSessionControl.xaml` (💬 🗨 💭 🛠) sowie — nur prüfend/nachweisend, nicht verändernd — die Statusglyphen der Tool-Ausgänge.
- **Auslösendes Ereignis:** Rendering eines ACP-Verlaufseintrags im aktiven Theme (Dark/Light), inkl. Live-Theme-Wechsel über die Einstellungen.
- **Erwartete Wirkung:** Symbole sind in beiden Themes klar erkennbar; Statusfarben unverändert getrennt und erkennbar.
- **Scope-Ausschlüsse:** Keine. (Keine Änderung an den Statusfarben selbst, kein neuer Theme-Schlüssel — `SecondaryTextBrush` wird wiederverwendet, da in beiden Themes gepflegt und auf dem Verlaufshintergrund kontrastreich.)

## Umsetzung

### 1. Zentraler Symbol-Style in `AcpSessionControl.xaml`
Neuer Style `AcpEntrySymbolStyle` (TargetType TextBlock) im UserControl.Resources:
- `Foreground = {DynamicResource SecondaryTextBrush}`, `Margin="0,1,0,0"`, `VerticalAlignment="Top"`.
Alle vier Eintragsart-Symbol-TextBlocks (Agent/User/Thought/ToolCall) erhalten `Style="{StaticResource AcpEntrySymbolStyle}"`; die bisherigen Inline-Layoutattribute ziehen in den Style um, das abweichende `FontSize` bleibt inline am Element. Kein fester Farbwert.

### 2. Theme-Dateien
Keine Änderung nötig: `SecondaryTextBrush` ist in beiden Themes gepflegt. Die Statusfarben (`SuccessBrush`/`ErrorBrush`/`AccentBrush`) sind ebenfalls in beiden Themes definiert.

### 3. Control-Tests (`src/Softwareschmiede.Tests/App/Controls/AcpSessionControlTests.cs`)
Neue Testmethoden (kein FlaUI, reine XAML-/Renderprüfung):
- `Xaml_EntrySymbols_UseCentralThemeAwareStyle`: Alle vier Symbol-TextBlocks nutzen `AcpEntrySymbolStyle`; der Style setzt Foreground ausschließlich per `{DynamicResource SecondaryTextBrush}`; kein Symbol-TextBlock enthält eine feste Farbe.
- `Xaml_ToolStatusGlyph_UsesOnlyDynamicResourceThemeKeys`: Der Statusglyph-Style verwendet in allen Settern (Basis + DataTrigger) ausschließlich `{DynamicResource …}` mit den Schlüsseln AccentBrush/SuccessBrush/ErrorBrush/SecondaryTextBrush — keine feste Farbe.
- `Theme_EntrySymbolBrush_AndStatusBrushes_HaveContrastInBothThemes` (neue Datei `AcpSessionControlTests_Theme.cs`, Muster `ScmEventQueueViewTests_Theme`): lädt Dark- und LightTheme.xaml, prüft Kontrast von SecondaryTextBrush, SuccessBrush, ErrorBrush, AccentBrush gegen BackgroundBrush/SurfaceBrush ≥ 3.0 (Nicht-Text-Kontrast für Glyphen; SecondaryText erfüllt darüber hinaus Textkontrast ≥ 4.5).

### 4. ACP-Testserver: fehlgeschlagener Tool-Ausgang
`src/Softwareschmiede.AcpTestServer/Program.cs`: Beginnt der Prompt-Text mit `ACP_TEST_FAILTOOL`, wird der Tool-Call nach der Permission-Antwort mit Status `failed` statt `completed` abgeschlossen (sonst identischer Ablauf inkl. `ACP_TEST_DONE:`-Abschlussmeldung). Rein testseitige Infrastruktur.

### 5. E2E-Erweiterung (konsolidiert, keine neue Testmethode)
An `AcpSessionMode_StructuredUiPermissionReattachAndTranscriptExport_E2E` angehängt:
1. Nach dem ersten erfolgreichen Tool-Abschluss (✓ sichtbar, Verlauf enthält alle vier Eintragsarten): `CaptureEvidence` `10-acp-eintragssymbole-dark.png` (Eintragsliste) und nach einer `ACP_TEST_FAILTOOL:`-Runde (Permission beantwortet, ✗ sichtbar) `11-acp-toolstatusfarben-dark.png` — Nachweis Eintragssymbole + Statusfarben (✓/✗) im dunklen Theme; Assertion, dass beide Statuszeilen im Verlauf vorhanden sind.
2. Theme-Wechsel über die echte Einstellungs-UI: `SettingsView.SetDesignMode("Light")` + `SaveSettings()`, Rückkehr zur Aufgabe (bestehender Reattach-Pfad), erneut `CaptureEvidence` `12-acp-eintragssymbole-light.png` und `13-acp-toolstatusfarben-light.png`; danach Rückwechsel auf `Dark`. Die Screenshots decken (a) Eintragsart-Symbole und (b) semantische Tool-Statusfarben getrennt in beiden Themes ab. `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR` wird beim Testlauf gesetzt.

## Akzeptanzszenarien (überprüfbar)
- **Happy Path Dark:** Nutzer öffnet ACP-Verlauf im dunklen Theme → alle vier Eintragsart-Symbole und die Statusglyphen ✓ (grün) und ✗ (rot) sind ohne Anstrengung erkennbar (Screenshot 10/11 + Sichtprüfung).
- **Happy Path Light:** Nutzer wechselt über Einstellungen ins helle Theme → derselbe Verlauf bleibt vollständig lesbar (Screenshot 12/13 + Sichtprüfung).
- **Ressourcenvertrag:** Control-Tests verhindern feste Farben an Symbolen und Statusglyphen; Theme-Kontrasttest verhindert kontrastarme Schlüssel in beiden Themes.

## Offene Punkte
Keine.
