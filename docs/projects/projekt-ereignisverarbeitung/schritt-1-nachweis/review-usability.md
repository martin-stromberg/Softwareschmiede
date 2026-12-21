# Usability-Review

## Ergebnis

**Status:** Keine Befunde

## Befunde

Keine. Der Befund der Vorrunde (`review-usability.2.md`) ist behoben: Der Warnhinweis vor der irreversiblen Deaktivierungskonsequenz steht nun **vor** dem Klick dauerhaft sichtbar im aktivierten Zustand (`ProjectDetailViewModel.cs:402`), nicht erst als Rückmeldung nach der bereits vollzogenen Deaktivierung.

Prüfung aus Sicht einer nicht-technischen Endanwenderin:

- **Verständlichkeit:** „Bei Deaktivierung werden neu eingehende Ereignisse endgültig abgelehnt und nicht nachgeholt" benennt die Konsequenz in klaren Worten — „endgültig" und „nicht nachgeholt" lassen keinen Interpretationsspielraum. „Vorgehaltene Arbeit bleibt erhalten" vermittelt die beruhigende Teilaussage ohne Fachbegriffe wie „durable" oder „Ingestion". Das Wort „orchestriert" ist zwar Projektvokabular, aber im gesamten Bereich (Überschrift „Orchestrierung", Abschnittstitel) konsistent etabliert und damit kontextuell verständlich.
- **Tonalität:** Sachlich-informativ statt alarmistisch; das Wort „Hinweis" rahmt die Warnung angemessen — es ist eine bewusste Opt-in-Funktion für erfahrene Anwender, keine Gefahrensituation. Angemessen.
- **Pause-Kontrast:** „Zum bloßen Vorhalten ohne Verluste steht die projektbezogene Pause bereit" stellt die verlustfreie Alternative klar gegenüber. Der Abschnitt „Projektbezogene Pause" mit eigener Schaltfläche „Pause starten" steht unmittelbar darunter auf derselben Seite (`ProjectDetailView.xaml:431-456`) — die verwiesene Alternative ist ohne Suchen auffindbar und die Begriffe („projektbezogene Pause" ↔ „Projektbezogene Pause") stimmen exakt überein.
- **Symmetrie:** Auch der deaktivierte Zustand (`ProjectDetailViewModel.cs:403`) erklärt vollständig, was gilt (Ablehnung neuer Ereignisse, Erhalt vorgehaltener Arbeit, Fortsetzung ohne Neustart). Die Rückmeldungen nach dem Umschalten (`ProjectDetailViewModel.cs:1017-1019`) wiederholen die Konsequenz konsistent.

## Geprüfte Interaktionen

Liste der aus der Anforderung geprüften Benutzerinteraktionen:

- Schalter „Smarte Orchestrierung für dieses Projekt" in der Projekt-Detailansicht aktivieren/deaktivieren (Anforderung: „bewusster Opt-in des Anwenders je Projekt") → unauffällig — sichtbarer, verständlich beschrifteter Abschnitt mit klarer Umschaltfläche („Aktivieren"/„Deaktivieren"), keine internen Kennungen erforderlich, Handler verdrahtet (`ToggleSmartOrchestrationEnabledCommand` → `SetSmartOrchestrationEnabledAsync`), Wirksamkeit ohne Neustart dokumentiert.
- Konsequenz der Deaktivierung vor dem Klick erkennen (irreversible Ablehnung neuer Ereignisse) → unauffällig — Warnhinweis steht dauerhaft im aktivierten Statustext, Vorrunden-Befund behoben.
- Verlustfreie Alternative (projektbezogene Pause) erkennen → unauffällig — expliziter Verweis im Statustext, Pause-Abschnitt direkt darunter mit passender Beschriftung.
- Nachvollziehbarkeit der Ablehnung im Audit → unauffällig — beide Statustexte und die Deaktivierungs-Rückmeldung benennen den Audit-Verweis („im Audit nachvollziehbar"); der Audit-Bereich mit Filter ist Teil desselben Orchestrierungsabschnitts.
- Fehlerfall beim Umschalten → unauffällig — Fehlermeldung wird als verständliche Rückmeldung angezeigt (`OrchestrationOperationMessage`), der Reaktivierungs-Teilfehler wird ehrlich als Hinweis mit konkreter Fortsetzungsaussage gemeldet statt als irreführender Fehler.

Anmerkung (kein Befund, keine Änderung gefordert): Beide Statustexte sind für Laien relativ lang; dank aktiviertem Textumbruch (`TextWrapping="Wrap"` in `ProjectDetailView.xaml:234`) bleibt die Darstellung aber lesbar, und die Länge ist der vollständigen, geforderten Konsequenzaufklärung geschuldet.

## Geprüfte Dateien

Liste aller geprüften UI-Dateien:

- `src/Softwareschmiede.App/Views/ProjectDetailView.xaml`
- `src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs`

Hinweis zur Diff-Breite: Der Basisbranch ist gemäß Namenskonvention `projekt-ereignisverarbeitung` (Branch endet auf `-schritt-1-projekt-schalter`). Die Diff-Liste umfasst viele Dateien aus dem Gesamtprojekt-Kontext (Dokumentation, Tests, Orchestrierungs-Services); UI-relevant geändert sind ausschließlich die beiden oben geprüften Dateien, die auch die in der Anforderung genannte UI-Stelle (`ProjectDetailView.xaml` / `ProjectDetailViewModel`) exakt abdecken.
