# Fachlicher Review – Schritt 5: Zeitmarken

**Status: Vollständig umgesetzt**

## Akzeptanzkriterien des Projektplans

| Kriterium | Nachweis | Ergebnis |
|---|---|---|
| 1. Vor der ersten Ausgabe einer neuen Minute erscheint genau eine Zeitmarke | `TimeMarkers_FirstVisibleOutputPerMinute_ExactlyOnceBeforeAllEntryKinds`; E2E findet `AcpTimeMarker` | erfüllt |
| 2. Mehrere Ausgaben derselben Minute erzeugen keine weiteren Zeitmarken | Dieselbe Unit-Matrix über Benutzer-/Agenten-/Denk-/Plan-/Hinweis-/Fehlerausgaben; Tool-Update-Matrix | erfüllt |
| 3. Schnelle Streaming-Chunks überladen den Verlauf nicht | `TimeMarkers_StreamingChunks_MergeWithinMinuteAndBreakAtMinuteBoundary`: zwei Chunks werden gemergt, keine zusätzliche Marke innerhalb der Minute | erfüllt |
| 4. Reattach zeigt dieselben Zeitmarken an denselben Positionen | `TimeMarkersAndToolMovement_Hydration_ReproducesLiveHistoryExactly`; E2E-Chronologieprobe vor/nach UI-Neuanbindung exakt gleich | erfüllt |
| 5. Ausgabestrom über Minutengrenze erhält genau eine zusätzliche Zeitmarke | Streaming-Unit-Test erwartet genau `10:00`- und `10:01`-Marke zwischen den Textteilen | erfüllt |
| 6. Anzeige in beiden Themes lesbar | `AcpSessionControlTests_Theme` weiterhin grün; E2E-Screenshots `21`/`22` einzeln visuell geprüft | erfüllt |
| 7. Aufgabenlistensortierung bleibt unberührt | Keine Persistenz-/Sortieränderung; `SessionUpdates_DoNotRecordActivity` unverändert grün; stabile Lane inkl. Schritt-4-Tests grün | erfüllt |
| 8. Tool-Update-Verschieberegel inkl. Einmaligkeit, Sequenzreihenfolge und Hydratisierung | Vier dedizierte Unit-Tests zu unmarkierter Minute, bereits markierter Minute, Mehrfachupdates und Hydratisierungsidentität; E2E nutzt realen `tool_call` + `tool_call_update` | erfüllt |

## Zusätzlich verbindlich festgeschriebene Punkte

- **Verwaiste Zeitmarke:** `ToolCallUpdate_OnlyOutputLeavesMinute_OrphanedTimeMarkerIsIntentionallyPreserved` dokumentiert und sichert das akzeptierte Verhalten.
- **Lokale Zeit:** `TimeMarkers_UtcEventTimestamp_IsShownInLocalUserTime` weist die Umrechnung eines UTC-Ereignisses in eine testgesteuerte +2-Zone nach.
- **Automation:** `Ausgaben um HH:mm` wird im Unit-Test exakt und im E2E als sichtbares UIA-Element geprüft.
- **Datum:** Verlaufsbeginn und Datumswechsel enthalten das Datum; spätere Minuten desselben Tages nur `HH:mm`.
- **Aktivitätslogik:** Zeitmarken rufen keinen Aktivitätsrecorder auf und besitzen keinen Persistenzpfad.

## Regressionsschutz der vorherigen Schritte

- Eintragsart-Symbole und Tool-Statusfarben aus Schritt 1 bleiben durch unveränderte zentrale Styles und bestehende Theme-/E2E-Nachweise erhalten.
- Prompt-Leerung/Busy-Verhalten aus Schritt 2 ist im konsolidierten E2E unverändert enthalten und bestanden.
- Aktivitäts-/Sortierverhalten der Schritte 3–4 wurde nicht geändert; die vollständige stabile Testlane inklusive dieser Tests ist grün.

## Ergebnis

Die Schritt-5-Anforderung ist fachlich vollständig umgesetzt. Keine offenen Akzeptanzlücken.
