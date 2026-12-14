# Testergebnisse

## Builds
- `dotnet build Softwareschmiede.slnx` — **erfolgreich, 0 Warnungen, 0 Fehler** (vollständiger Build vor den Tests).

## Control-/Unit-Tests
- `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~AcpSessionControlTests"` (mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`): **8/8 bestanden, 0 Fehler** — darunter die neuen Tests:
  - `Xaml_EntrySymbols_UseCentralThemeAwareStyle` (alle vier Eintragsart-Symbole nutzen den zentralen Style, keine feste Farbe)
  - `Xaml_ToolStatusGlyph_UsesOnlyDynamicResourceThemeKeys` (Statusglyphen ausschließlich DynamicResource-Theme-Schlüssel)
  - `Theme_EntrySymbolBrush_HasTextContrastInBothThemes` (SecondaryTextBrush ≥ 4,5:1 auf Verlaufshintergrund in beiden Themes)
  - `Theme_ToolStatusBrushes_HaveNonTextContrastInBothThemes` (Success/Error/Accent/SecondaryText ≥ 3:1 in beiden Themes)
  - Hinweis: Der erste Lauf der Theme-Tests scheiterte an pack-URI-Auflösung im Testhost (`The URI prefix is not recognized`); auf dateibasiertes XamlReader-Load umgestellt — danach grün.

## E2E (konsolidierter ACP-Lauf)
- `dotnet test … --filter "FullyQualifiedName~End2EndTest.E2E_AcpSessionMode"` mit `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR=C:\temp\acp-theme-evidence`: **1/1 bestanden (Dauer ≈ 1 min 10 s)**, dreimal in Folge grün (Iterationskorrekturen an Testserver-Nachweislogik und Capture-Ziele).
- Zwischenbefund in Iteration 1 (behoben): Der Testserver verwendete für alle Prompts dieselbe toolCallId `tool-1`; die ViewModel-Zusammenführung über die ToolCallId ließ dadurch nur einen einzigen Tool-Eintrag entstehen, dessen Status der FAILTOOL-Lauf von „abgeschlossen" auf „fehlgeschlagen" überschrieb — der Nachweis beider Statusfarben gleichzeitig war unmöglich. Korrektur am Testserver (eindeutige IDs pro Prompt, realistischeres ACP-Verhalten), keine Produktivcode-Änderung.
- Zwischenbefund in Iteration 2 (behoben): CaptureEvidence auf die ItemsControl erfasste deren virtuelles UIA-Rechteck inklusive Fremdfenstern; auf das Clip-fähige ScrollViewer-Element `AcpEntriesViewport` umgestellt.

## Reale End-to-End-Abnahme
Die Akzeptanzszenarien wurden im realen konsolidierten E2E-Lauf (echte App, echter ACP-Testserver-Prozess, echte Theme-Umschaltung über die Einstellungs-UI) durchgespielt:
1. **Dark-Happy-Path** — ACP-Verlauf im dunklen Theme: alle vier Eintragsart-Symbole erkennbar, Tool-Status ✓ (grün) und ✗ (rot) erkennbar. **Bestanden.**
2. **Light-Happy-Path** — Theme-Wechsel über die echte Einstellungs-UI (SetDesignMode + Speichern), erneutes Öffnen derselben Aufgabe mit hydratisiertem Verlauf: Symbole und Statusfarben im hellen Theme lesbar; Rückwechsel auf Dark. **Bestanden.**
3. **Ressourcenvertrag** — keine festen Farben an Symbolen und Statusglyphen (Control-Tests, s. o.). **Bestanden.**

## Sichtprüfung der Abnahme-Screenshots
Jeder Screenshot wurde einzeln geöffnet und geprüft:

| Datei | Inhalt | Ergebnis |
|---|---|---|
| `C:\temp\acp-theme-evidence\10-acp-eintragssymbole-dark.png` | Verlaufsviewport dunkel: vier Eintragsart-Symbole (🗨/💭/🛠/💬) als helle Graustufen-Glyphen klar erkennbar; Texte lesbar | **Bestanden** — keine Layout-Defekte, kein Überlauf, keine Fremdfenster; die am oberen Rand angeschnittene erste Zeile ist normales Scrollverhalten des Viewports, kein Layoutfehler |
| `C:\temp\acp-theme-evidence\11-acp-toolstatusfarben-dark.png` | Panel dunkel inkl. Eingabeleiste: ✓ grün an erfolgreicher, ✗ rot an fehlgeschlagener Werkzeugzeile, beide klar unterscheidbar | **Bestanden** — keine Layout-Defekte |
| `C:\temp\acp-theme-evidence\12-acp-eintragssymbole-light.png` | Verlaufsviewport hell: Symbole als dunkle Glyphen auf hellem Grund gut lesbar | **Bestanden** — keine Layout-Defekte |
| `C:\temp\acp-theme-evidence\13-acp-toolstatusfarben-light.png` | Panel hell inkl. Eingabeleiste: ✓ grün (dunkler Grünton des hellen Themes) und ✗ rot klar erkennbar | **Bestanden** — keine Layout-Defekte |

## Stabile Lane (Regressionsnetz)
- `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` (mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`): **Bestanden: 3488 erfolgreich, 0 Fehler, 3 übersprungen (plattformspezifische Skips), gesamt 3491, Dauer 4 min 34 s.**

## Fehlgeschlagene Tests
Keine.
