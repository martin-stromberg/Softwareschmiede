# Usability-Review

## Ergebnis

**Status:** Keine Befunde

## Geprüfte Interaktionen

Liste der aus der Anforderung geprüften Benutzerinteraktionen:

- **Schalter in der Projekt-Detailansicht aktivieren/deaktivieren** (Anforderung: „Nutzeraktion: Anwender aktiviert/deaktiviert den Schalter in der Projekt-Detailansicht") → unauffällig. Im Orchestrierungsbereich der Projekt-Detailseite gibt es eine eigenständige, klar beschriftete Karte „Smarte Orchestrierung für dieses Projekt" mit Klartext-Zustandsanzeige („Aktiviert — neue Ereignisse dieses Projekts werden orchestriert." / „Deaktiviert — neue Ereignisse dieses Projekts werden nicht verarbeitet und nachvollziehbar in der Audit-Einsicht ausgewiesen.") und einer Schaltfläche, deren Beschriftung sich dem Zustand anpasst („Aktivieren" / „Deaktivieren"). Keine internen Kennungen, keine Ids, kein implizites Datenmodell-Wissen erforderlich.
- **Verständnis der Wirkung des Schalters ohne Vorwissen** → unauffällig. Die Zustandstexte erklären in Alltagssprache, was aktiviert bzw. deaktiviert bedeutet — inklusive des Hinweises, dass Ablehnungen nachvollziehbar ausgewiesen werden statt lautlos verworfen zu werden.
- **Aktionswirksamkeit der Umschaltung** → unauffällig. Der Button ist über `ToggleSmartOrchestrationEnabledCommand` mit `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` verdrahtet (src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs, Zeile 136); nach der Umschaltung wird eine verständliche Bestätigungsmeldung angezeigt („Die smarte Orchestrierung wurde für dieses Projekt aktiviert/deaktiviert. …") und der Orchestrierungsbereich neu geladen, sodass die Zustandsanzeige sofort den neuen Zustand widerspiegelt. Fehler werden als lesbare Meldung im selben Bereich ausgegeben statt still verschluckt.
- **Blockierbarkeit in unpassenden Zuständen** → unauffällig. Der Schalter ist nur innerhalb des Orchestrierungsbereichs sichtbar und nur dann aktivierbar, wenn dieser Bereich angezeigt wird (`IsOrchestrationSectionVisible`); das entspricht dem etablierten Bedienmuster der projektbezogenen Pause, an das die Anforderung die Umsetzung explizit angelehnt haben wollte. Da die Verarbeitung ohnehin nur im Smart-Modus stattfindet, entsteht dadurch für die Anwenderin keine bedienbare Aufgabe ohne Bedienelement.
- **Wiederverwendung etablierter Muster** → unauffällig. Der Schalter folgt exakt dem vorhandenen Muster der Pausensteuerung (Karte mit Überschrift, Zustandstext, umschaltender Button, AutomationProperties-Bezeichner) — kein abweichendes oder primitiveres Bedienmuster.

Zusätzlich geprüfte Aspekte ohne Interaktionsbezug: Die Anforderung enthält keine Auswahl- oder Suchaufgaben (keine Entitätsauswahl, keine Lookup-Anforderungen), daher sind die Kategorien „Interne Kennung", „Fehlende Suche/Auswahl" und „Abweichendes Muster" für Auswahlaufgaben nicht einschlägig.

## Geprüfte Dateien

Liste aller geprüften UI-Dateien:

- `src/Softwareschmiede.App/Views/ProjectDetailView.xaml`
- `src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs`

Hinweis: Die Implementierung liegt uncommitted im Working Tree vor; geprüft wurde der aktuelle Working-Tree-Stand. Als Aktionswirksamkeits-Nachweis wurde zusätzlich der verdrahtete Dienstaufruf in `src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs` (Zeile 136) herangezogen.
