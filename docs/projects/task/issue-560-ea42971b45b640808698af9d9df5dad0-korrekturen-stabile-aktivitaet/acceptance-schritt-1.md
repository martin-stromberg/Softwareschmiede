# Abnahmeprüfung – Entwicklungsschritt 1

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

Keine.

## Hinweise

Prüfung des vollständigen Diffs `task/issue-560-...-korrekturen-stabile-aktivitaet...HEAD` (18 Dateien, davon 4 Code-/Testdateien, Rest Dokumentation). Keine Builds/Tests selbst ausgeführt (laut Prüfauftrag); die in `test-results.md` dokumentierten Testläufe wurden plausibilisiert, nicht reproduziert.

**Eintragsart-Symbole (Kernanforderung):**
- `src/Softwareschmiede.App/Controls/AcpSessionControl.xaml` Z.24–28: zentraler Style `AcpEntrySymbolStyle` mit `Foreground = {DynamicResource SecondaryTextBrush}`.
- Alle vier linken Eintragsart-Symbole nutzen den Style und setzen keine eigene Farbe: Agentennachricht 💬 (Z.44), Benutzernachricht 🗨 (Z.55), Denkspur 💭 (Z.120), Tool-Aufruf 🛠 (Z.132). Kein weiteres Symboltemplate am linken Rand vorhanden — Plan-/Notice-/Error-Einträge sind Karten ohne linke Symbolspalte und nicht Teil der Anforderung.
- `SecondaryTextBrush` ist in beiden Theme-Dateien gepflegt (`Themes/DarkTheme.xaml` Z.46, `Themes/LightTheme.xaml` Z.46); vorher hatten die Symbole gar keine explizite Farbe (Erbe-Default), jetzt einheitlich theme-tauglich. Keine feste Farbe irgendwo im Symbolbereich.

**Semantische Statusfarben:**
- Der Statusglyph-Block (✓/✗/⊘/⟳, XAML Z.144–165) ist im Diff unverändert und verwendet ausschließlich `DynamicResource` auf `AccentBrush`/`SuccessBrush`/`ErrorBrush`/`SecondaryTextBrush` — die produktiven semantischen Farben wurden nicht verändert und bleiben von den Eintragsart-Symbolen getrennt.

**Tests (Testarten laut Projektplan):**
- `AcpSessionControlTests.cs`: `Xaml_EntrySymbols_UseCentralThemeAwareStyle` prüft nicht trivial, sondern je Glyph das Vorhandensein des Style-Attributs, das Fehlen eigener `Foreground`-Setzungen und exakt 4 Style-Verwendungen; `Xaml_ToolStatusGlyph_UsesOnlyDynamicResourceThemeKeys` prüft alle vier Statusfarben und dass jede Foreground-Setzung eine DynamicResource ist.
- `AcpSessionControlTests_Theme.cs` (neu): lädt die echten Theme-XAMLs per `XamlReader` und rechnet WCAG-Kontraste — SecondaryTextBrush ≥ 4,5:1 sowie Success/Error/Accent/SecondaryText ≥ 3:1 gegen `BackgroundBrush` und `SurfaceBrush` in beiden Themes. Das ist ein echter Ressourcenbindungs-/Erkennbarkeitsnachweis, keine Trivialassertion.
- `E2E_AcpSessionMode.cs`: Erweiterung erfolgt **innerhalb** der bestehenden konsolidierten Treibermethode `AcpSessionMode_StructuredUiPermissionReattachAndTranscriptExport_E2E` — keine neue Einzelmethode, den Projektregeln entsprechend. Ablauf: FAILTOOL-Runde erzeugt neben den abgeschlossenen einen fehlgeschlagenen Tool-Ausgang im selben Verlauf, dann getrennte Screenshots für (a) Eintragsart-Symbole (Viewport `AcpEntriesViewport`, existiert als AutomationProperties.Name in XAML Z.203–205) und (b) Tool-Statusfarben (Panel), im dunklen Theme (10/11) und nach echtem Theme-Wechsel über die Einstellungs-UI im hellen Theme (12/13), inkl. Rückwechsel auf Dark für das zweite Szenario.

**Nachweise:**
- Alle vier PNGs existieren unter `C:\temp\acp-theme-evidence\` mit den im E2E-Test und in `test-results.md` dokumentierten Namen: `10-acp-eintragssymbole-dark.png`, `11-acp-toolstatusfarben-dark.png`, `12-acp-eintragssymbole-light.png`, `13-acp-toolstatusfarben-light.png` (je 25–27 KB, Zeitstempel 14.12. 18:21, passend zum dokumentierten Lauf; das App-Log desselben Tages bestätigt den realen Testserver-Einsatz). Visuelle Bewertung der Bilder war nicht Teil des Prüfauftrags; die dokumentierte Sichtprüfungstabelle in `test-results.md` ist in sich schlüssig und deckt (a) und (b) in beiden Themes ab.
- `test-results.md` dokumentiert Build (0 Fehler/Warnungen), 8/8 Control-Tests, den konsolidierten E2E-Lauf (1/1, dreimal grün) und die stabile Lane (3488/3491, nur plattformspezifische Skips). Nicht unabhängig reproduziert, aber detailliert, mit plausiblen Iterationszwischenbefunden und deren Korrekturen.

**Nebenwirkungen / Testserver:**
- Die Änderung an `src/Softwareschmiede.AcpTestServer/Program.cs` (ACP_TEST_FAILTOOL → Status `failed`; eindeutige `toolCallId` pro Prompt statt festem `tool-1`) ist auf die Testinfrastruktur begrenzt — der AcpTestServer ist ein reines Testprojekt und wird nicht in die App ausgeliefert. Die Begründung ist fachlich plausibel: Die ViewModel-Zusammenführung erfolgt über die ToolCallId, eindeutige IDs entsprechen zudem dem realen ACP-Verhalten; ohne sie könnten ✓- und ✗-Zeilen nicht gleichzeitig im selben Verlauf existieren. Kein produktiver Code außer dem XAML-Style wurde geändert; die produktiven semantischen Statusfarben sind unverändert.
- Die übrigen Diff-Dateien (README, RELEASE_NOTES, Plugin-Doku, Feature-Dokumentation) sind dokumentarische Begleitungen ohne funktionalen Einfluss.

**Einschränkungen der Prüfung:** Tests/Builds wurden nicht eigenständig ausgeführt und die Screenshots nicht erneut visuell bewertet (laut Prüfauftrag); die Aussagen zu grünen Testläufen beruhen auf der dokumentierten, in sich konsistenten und durch Dateizeitstempel/Logs gestützten Nachweislage.
