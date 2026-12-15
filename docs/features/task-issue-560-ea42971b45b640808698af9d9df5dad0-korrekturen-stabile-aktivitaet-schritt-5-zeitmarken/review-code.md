# Code-Review – Schritt 5: Zeitmarken

**Status: Keine Befunde**

## Geprüfte zentrale Stellen

- `src/Softwareschmiede.App/ViewModels/AcpSessionViewModel.cs`: Zeitmarkenableitung, Streaming-Merging, Tool-Merge/Verschiebung, Hydratisierungs-Deduplizierung
- `src/Softwareschmiede.App/Controls/AcpSessionControl.xaml(+cs)`: Template, Selector, Automation
- `src/Softwareschmiede.Tests/App/ViewModels/AcpSessionViewModelTests.cs`: Vertragsmatrix
- `src/Softwareschmiede.Tests/E2E/E2E_AcpSessionMode.cs`: konsolidierter Reattach-/Screenshot-Nachweis

## Feststellungen während der Implementierung

1. **Gefunden und behoben:** Bei deltaartigen Tool-Updates hätte der generische Fallbacktext „Der Agent verwendet ein Werkzeug.“ den Originaltext der fortgeschriebenen Karte ersetzen können. Der Merge behandelt diesen Fallback jetzt wie ein fehlendes Textdelta; Titel und Inhalt des ursprünglichen Aufrufs bleiben erhalten.
2. **Gefunden und behoben:** Ungefilterte Bestandsassertions (`Entries.Single()`/Gesamtzahl) hätten Zeitmarken irrtümlich als fachliche Ausgaben interpretiert. Die betroffenen Tests filtern nun ausdrücklich auf den jeweils geprüften Eintragstyp bzw. zählen Nicht-Zeitmarken.
3. **Kein verbleibender Befund:** Die Zeitmarkenableitung erfolgt ausschließlich in `AppendEvent` aus dem Ereignis; Live und Hydratisierung benutzen denselben Pfad. Marken werden nur eingefügt, niemals verändert oder entfernt.
4. **Kein verbleibender Befund:** Die Tool-Kartenposition ist nach Remove/Add eine Funktion der Ereignisreihenfolge; mehrere Updates werden sequenziell verarbeitet und Duplikate je `ToolCallId` sind ausgeschlossen.
5. **Kein verbleibender Befund:** Keine Persistenz-, SCM-, `LastActivityUtc`- oder Sortierlogik wurde angefasst.

## Explizit geprüfte Randfälle

- Chunk-Merging endet an Minutengrenzen, bleibt aber innerhalb einer Minute erhalten.
- Update in unmarkierter Minute: eine neue Marke am Ende, danach die verschobene Karte.
- Update in bereits markierter Minute: keine neue Marke, trotzdem Endposition.
- Ursprungsminute ohne verbleibende Ausgabe: verwaiste Marke bleibt absichtlich bestehen.
- Datumswechsel und Verlaufsbeginn erhalten Datumsanzeige; Folgeminuten desselben Tages bleiben sparsam.
- Das bestehende 4096-Eventlog-Budget wird nicht verändert; der jeweils erste hydratisierte Verlaufsbeginn ist deterministisch.

## Ergebnis

Keine offenen Code-Review-Befunde.
