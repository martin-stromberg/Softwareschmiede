# Projektansicht, Ribbon und Audit-Inlinebestand

## `ProjectDetailView.xaml`

Datei: `src/Softwareschmiede.App/Views/ProjectDetailView.xaml`

### Ribbon

Zeilen 15–93: Bestehendes Ribbon im Stitch-Oberflächensystem (`SurfaceBrush`, `BorderBrush`, `RibbonGroup`, `RibbonLargeButton`, `RibbonSmallButton`).

Vorhandene Gruppen:

1. `Navigation` — Zurück
2. `Projekt` — Speichern, Löschen, Aktualisieren
3. `Aufgaben` — Neue Aufgabe, Filter
4. `Repository` — Zuweisen, Öffnen, Arbeitsverzeichnis, Zuordnung entfernen

Es gibt noch keinen Audit-Aufruf. Viele ältere Ribbon-Texte sind bereits hartkodiert; Schritt 16 betrifft verbindlich nur neue bzw. überlebende Texte der Audit-Aufruf-/Dialogfläche, nicht eine Generalüberholung sämtlicher Alt-Oberflächen.

### Orchestrierungskachel

Zeilen 183–586: sichtbar nur bei `IsOrchestrationSectionVisible`.

Reihenfolge der bestehenden Bereiche:

1. Titel/Untertitel und Refresh
2. Schalter smarte Orchestrierung
3. Sessionstatus und Pluginstatus
4. Projektchat (`AcpSessionControl`, Höhe 420)
5. Zwischenprompt-Verfügbarkeit und Zwischenprompt-Verlauf
6. projektbezogener Orchestrierungs-Prompt
7. Pause
8. Audit (zu entfernen)

Der Audit-Inlineblock umfasst aktuell:

- `TextBlock` mit `{loc:Loc Orch_AuditTitle}`
- `TextBlock` mit `{loc:Loc Orch_AuditFilterHint}`
- `TextBox` `AutomationProperties.Name="OrchestrationAuditFilter"` gebunden an `OrchestrationAuditFilterText`
- `ListBox` `AutomationProperties.Name="OrchestrationAuditList"` gebunden an `OrchestrationAuditItems`
- Daten-Template für `OrchestrationAuditDisplayItem` mit Zeit, übersetztem Werkzeug, übersetztem Ergebnis, Fehlercode, Repository und technischen Kurzkennungen
- Scroll-Handler `OnOrchestrationAuditScrollChanged`

Nach dem Entfernen des Blocks endet die Orchestrierungskachel unmittelbar nach der Pause-Kachel. Es entsteht dadurch kein separater leerer Container; die Kachel schließt sauber.

## `ProjectDetailView.xaml.cs`

Datei: `src/Softwareschmiede.App/Views/ProjectDetailView.xaml.cs`

- Zeilen 51–80: `_auditScroller` und die interne `ListEndAutoScroller`-Hilfe halten das Ende der chronologischen Liste sichtbar, solange der Anwender nicht bewusst ältere Einträge liest.
- Diese Hilfe ist audit-spezifisch und kann mit der Liste in die Dialogfläche verlegt werden.

## `ProjectDetailViewModel.cs`

Datei: `src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs`

Relevante Bestandteile:

- `_orchestrationAuditFilterText` und `OrchestrationAuditFilterText` (Zeilen 90, 407–412)
- `ObservableCollection<OrchestrationAuditDisplayItem> OrchestrationAuditItems` (Zeile 430)
- Orchestrierungs-Commands (Zeilen 612–616)
- 2-Sekunden-Refresh-Timer (Zeilen 618–652)
- `LoadOrchestrationDataAsync` lädt aktuell Transkript, Zwischenprompts und Auditdaten gemeinsam (Zeilen 736–772)

Der Auditanteil in `LoadOrchestrationDataAsync` ist die einzige produktive UI-Abrufstelle der Auditdaten in der Projektansicht. Die übrigen Orchestrierungsdaten werden unabhängig davon benötigt und müssen im Refresh bleiben.
