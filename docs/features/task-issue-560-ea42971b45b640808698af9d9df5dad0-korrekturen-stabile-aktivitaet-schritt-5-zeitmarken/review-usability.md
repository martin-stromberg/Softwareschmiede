# Usability-/Sichtprüfung – Schritt 5: Zeitmarken

**Status: Keine Befunde**

Alle im konsolidierten ACP-E2E-Lauf erzeugten neuen bzw. durch die Zeitmarken geänderten Screenshots wurden einzeln visuell geöffnet und geprüft.

## Einzelprüfung

| Screenshot | Sichtprüfung |
|---|---|
| `evidence/21-acp-zeitmarken-dark.png` | Erste Zeitmarke mit Datum ist am Verlaufsanfang zentriert sichtbar; kleine Schrift und feine Linien sind dezent, im dunklen Theme aber lesbar. Keine Überlappung mit Hinweis-, Plan- oder Tool-Einträgen; kein abgeschnittener Text; Tool-Statushäkchen und Eintragsarten bleiben klar erkennbar. |
| `evidence/22-acp-zeitmarken-light.png` | Dieselbe Zeitmarke ist nach dem Scrollen an den Verlaufsanfang im hellen Theme lesbar. Linien und Text bleiben bewusst unaufdringlich, ohne im Hintergrund zu verschwinden. Lange Verlaufsinhalte, Plan-Karten, zugeklappte Prompt-Vorschau und Scrollbar liegen ohne Überlauf oder Clipping. |
| `evidence/07c-acp-startfehler-behoben.png` | Bestandsschutz des ACP-Startfehlerflusses: Das rote Fehlerbanner ist zweizeilig vollständig lesbar, bleibt innerhalb der Aufgabenansicht und überdeckt keine Eingabefelder; Navigation, Aufgabenformular und Protokollbereich bleiben geometrisch korrekt. Deaktivierte Ribbon-Schaltflächen sind erkennbar deaktiviert. |
| `evidence/10-acp-eintragssymbole-dark.png` | Dunkles Theme: Eintragsart-Symbole für Nachricht, Gedanke und Werkzeug sowie Plan-/Hinweis-Karten sind ausgerichtet; erfolgreiche und fehlgeschlagene Tool-Endpunkte sind sichtbar. Keine Überlappung durch eingefügte Verlaufseinträge. |
| `evidence/11-acp-toolstatusfarben-dark.png` | Dunkles Theme: Gesamtpanel inklusive Eingabezeile bleibt innerhalb der Grenzen; grünes Erfolgs- und rotes Fehlersymbol sind eindeutig unterscheidbar. Keine beschnittenen Texte oder horizontale Überläufe. |
| `evidence/12-acp-eintragssymbole-light.png` | Helles Theme: Symbole und Eintragszeilen besitzen ausreichenden Kontrast; Planrahmen und Hinweise bleiben strukturiert. Keine Layoutverschiebung oder abgeschnittene Inhalte. |
| `evidence/13-acp-toolstatusfarben-light.png` | Helles Theme: Erfolgs-/Fehlerfarben sind deutlich, Eingabezeile und Senden-Button bleiben vollständig sichtbar; keine Überlappung. |
| `evidence/19-acp-prompt-leerung-sofort-leer.png` | Die sofort geleerte Prompt-Eingabe ist bei laufendem Agenten nachweisbar leer; Arbeitsanzeige, Verlauf und Eingabe bleiben ohne Überlagerung. Der mehrzeilige aufgeklappte Verlaufstext bricht sauber um. |
| `evidence/20-acp-prompt-leerung-waehrend-busy.png` | Busy-Fehlermeldung ist vollständig lesbar und innerhalb des Panels; Berechtigungskarte, erhaltener Folgeprompt-Entwurf und Senden-Button sind vollständig sichtbar. Keine Clipping- oder Überlaufprobleme. |

## Bewertung

- Die Zeitmarken erzeugen keine visuelle Dominanz: Sie sind schmaler, kleiner und schwächer als die eigentlichen Ausgaben.
- Die erste Marke zeigt Datum und Uhrzeit; dadurch ist der Verlaufsbeginn eindeutig einordnenbar.
- Die Darstellung funktioniert in beiden Themes mit den vorhandenen Sekundär-/Border-Ressourcen.
- Die Verschiebung fortgeschriebener Tool-Karten wirkt im Verlauf konsistent: Das Statussymbol erscheint am jeweils aktuellen chronologischen Ende statt als zusätzliche Karte.
- Keine abgeschnittenen Texte, Überläufe, Overlaps oder theme-spezifischen Lesbarkeitsmängel festgestellt.

## Ergebnis

Usability-Review ohne offenen Befund bestanden.
