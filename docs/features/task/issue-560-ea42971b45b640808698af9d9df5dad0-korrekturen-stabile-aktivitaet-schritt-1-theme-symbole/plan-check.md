# Planprüfung

**Status: Plan vollständig**

## Prüfung gegen die Anforderung
| Akzeptanzkriterium | Abdeckung im Plan |
|---|---|
| 1. Symbole im dunklen Theme erkennbar | Style `AcpEntrySymbolStyle` mit DynamicResource SecondaryTextBrush (#A0A0A0 auf #1C1C1C ≈ 7:1); Screenshot 10 + Sichtprüfung |
| 2. Symbole im hellen Theme lesbar | SecondaryTextBrush Light #666666 auf #FAFAFA ≈ 5,3:1; Screenshot 12 + Sichtprüfung |
| 3. Keine feste Farbe | Control-Test `Xaml_EntrySymbols_UseCentralThemeAwareStyle` |
| 4. Verifizierung in beiden Themes | CaptureEvidence im konsolidierten `E2E_AcpSessionMode` + Control-/Kontrasttests |
| 5. Statusfarben getrennt + nachweisbar | Keine Änderung am Statusglyph-Style; Testserver-Failtool-Pfad erzeugt ✗; Screenshots 11/13 zeigen ✓ und ✗ in beiden Themes; Control-Test `Xaml_ToolStatusGlyph_UsesOnlyDynamicResourceThemeKeys` |

## Testbedarf
- Control-Tests: abgedeckt (Ressourcenbindung Symbole + Statusglyphen).
- E2E: konsolidiert an `E2E_AcpSessionMode` angehängt, keine neue Einzeltestmethode — konform zur Projektregel.
- Screenshot-Nachweise getrennt für (a) Eintragsart-Symbole und (b) Tool-Statusfarben in beiden Themes — abgedeckt (4 Dateien).
- Sichtprüfung der Screenshots ist in Schritt 10 Pflicht.

## Lücken/Hinweise
- Keine. Hinweis: `ACP_TEST_FAILTOOL`-Erweiterung ist reine Testinfrastruktur und ändert kein Produktivverhalten.
