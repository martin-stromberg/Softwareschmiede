# Übersetzte Anforderung – Theme-taugliche Eintragsart-Symbole im ACP-Verlauf

## Ausgangslage
Die Eintragsart-Symbole am linken Rand der ACP-Verlaufseinträge (Agentennachricht 💬, Benutzernachricht 🗨, Denkspur 💭, Tool-Aufruf 🛠) werden ohne explizite Vordergrundfarbe gerendert und sind im dunklen Theme praktisch unsichtbar.

## Ziel
Alle Eintragsart-Symbole der linken Symbolspalte erhalten einheitlich eine helle, theme-taugliche Vordergrundfarbe, die über eine DynamicResource bzw. zentrale Theme-Ressource aufgelöst wird: im dunklen Theme klar erkennbar, im hellen Theme mit ausreichendem Kontrast. Keine feste Farbe, die nur in einem Theme funktioniert. Die semantischen Statusfarben der Tool-Ausgänge (✓/✗/⊘/⟳ über SuccessBrush/ErrorBrush/AccentBrush/SecondaryTextBrush) bleiben davon getrennt und müssen ebenfalls in beiden Themes erkennbar sein. Die Wiederverwendung der korrekten Ressource wird über einen zentralen Style und einen automatisierten Test gesichert.

## Akzeptanzkriterien
1. Im dunklen Theme sind alle Eintragsart-Symbole ohne Anstrengung erkennbar.
2. Im hellen Theme bleiben die Symbole ebenfalls gut lesbar.
3. Keine feste Farbe, die nur in einem der beiden Themes funktioniert.
4. Sichtbarkeit in beiden Themes verifiziert — Screenshot-Nachweis (`CaptureEvidence`) im konsolidierten ACP-E2E-Lauf; automatisierter Test bzw. zentraler Style sichert die Ressourcenverwendung.
5. Die semantischen Statusfarben der Tool-Ausgänge bleiben von der Eintragsart-Symbol-Färbung getrennt und sind in beiden Themes nachweisbar erkennbar — eigener Screenshot-Nachweis (Verlaufszeile mit erfolgreichem und mit fehlgeschlagenem Tool-Ausgang) in beiden Themes im selben konsolidierten ACP-E2E-Lauf, ergänzt um eine Control-Ebenen-Prüfung, dass die Statusglyphen ausschließlich DynamicResource-Theme-Schlüssel verwenden.

## Testarten
- Control-/View-Tests (`AcpSessionControlTests`) zur Ressourcenbindung der Eintragsart-Symbole und der Statusglyphen-Farben (keine festen Farben, nur Dynamic Resources).
- E2E-/Screenshot-Nachweis in beiden Themes, getrennt für (a) Eintragsart-Symbole und (b) semantische Tool-Statusfarben, angehängt an `E2E_AcpSessionMode`.

## Abhängigkeiten
Keine.

## Betroffene Bereiche
`src/Softwareschmiede.App/Controls/AcpSessionControl.xaml`, `src/Softwareschmiede.App/Themes/DarkTheme.xaml`, `src/Softwareschmiede.App/Themes/LightTheme.xaml`, Testprojekt (`AcpSessionControlTests`, `E2E_AcpSessionMode`), ACP-Testserver (für fehlgeschlagenen Tool-Ausgang).
