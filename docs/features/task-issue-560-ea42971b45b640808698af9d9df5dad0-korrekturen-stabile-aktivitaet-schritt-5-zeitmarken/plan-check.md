# Plan-Check – Schritt 5: Zeitmarken

**Status: Plan vollständig**

## Prüfung gegen den verbindlichen Projektplan

| Anforderung | Planabdeckung |
|---|---|
| Eigene dezente Verlaufseinträge/Trenner, kein Zeitstempel je Ausgabeeintrag | Eigenes `TimeMarkerEntryTemplate` mit Trennlinien und kleinem Sekundärtext |
| Genau eine Zeitmarke vor erster sichtbarer Ausgabe je lokaler Minute | Zentrale `EnsureTimeMarker`-Ableitung vor Verarbeitung jeder sichtbaren Ausgabe; Minute wird höchstens einmal in `_markedLocalMinutes` eingetragen |
| Alle sichtbaren Verlaufsarten zählen | `AppendEvent` behandelt alle gemappten sichtbaren Arten einheitlich vor dem kind-spezifischen Rendering |
| Ausschließlich `TimestampUtc`, nicht Render-/Öffnungszeitpunkt | Keine Zeitmessung im ViewModel; nur Konvertierung des mitgeführten UTC-Ereigniszeitpunkts in die lokale Zone |
| `HH:mm`, Datum bei Verlaufsbeginn/Datumswechsel; Automation-Name | Erste Marke und Tageswechsel mit `dd.MM.yyyy HH:mm`, sonst `HH:mm`; `Ausgaben um HH:mm` |
| Streaming ohne Zeitmarkenflut, genau eine neue Marke an Minutengrenze | Merging nur innerhalb derselben lokalen Minute; neue Minute beginnt eine neue Karte nach genau einer Marke |
| Hydratisierungsidentität ohne Duplikate/nachträgliche Änderungen | Hydratisierung und Live-Events verwenden denselben `AppendEvent`-Pfad; Sequenz-Dedup bleibt bestehen; Marken werden ausschließlich eingefügt und nie verändert |
| Tool-Updates: Karte einmalig, chronologische Endposition, Marke nach Vorgabe | Merge je `ToolCallId`, danach Remove/Add ans Ende; `EnsureTimeMarker` läuft vorher |
| Verwaiste Zeitmarke akzeptiert/testfest | Eigener Unit-Test dokumentiert die unverändert verbleibende Ursprungsmarke |
| Kein Einfluss auf Aktivität/Sortierung | Zeitmarken sind nur zusätzliche UI-Einträge; kein Aufruf des ActivityRecorders und keine Persistenz-/Sortieränderung |
| Beide Themes lesbar | Vorhandene kontrastgetestete `SecondaryTextBrush`/`BorderBrush`; Dark-/Light-Screenshots im konsolidierten E2E |
| E2E-Konsolidierung | Erweiterung des bestehenden `E2E_AcpSessionMode`; keine neue Testmethode |

## Entscheidungen/Annahmen

- Die Minute ist eine chronologische Belegung in lokaler Benutzerzeit, nicht nur ihr angezeigter `HH:mm`-Text. Damit bleibt die Ableitung auch über Tages- und theoretische Zeitzonenwechsel hinweg eindeutig.
- Die erste *im verfügbaren Eventlog* sichtbare Minute ist der Verlaufsbeginn. Das bekannte 4096-Event-Budget bleibt unveränderter Bestandsrahmen.
- Tool-Updates ohne Titel/Text erhalten den generischen Fallback nicht als Ersatz des Originaltexts: Beim Merge wird dieser Fallback als fehlendes Delta erkannt, damit Titel und Inhalt der ursprünglichen Karte erhalten bleiben.

## Ergebnis

Der Plan deckt den Vertrag vollständig ab; keine offenen fachlichen Klärungsfragen.
