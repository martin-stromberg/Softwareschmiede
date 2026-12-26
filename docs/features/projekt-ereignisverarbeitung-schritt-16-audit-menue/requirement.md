# Übersetzte Anforderung

Anforderungstyp: Feature-Wunsch / UI-Verlagerung
Titel: Audit-Einsicht über das Menü — volle Funktion ohne Dauerpräsenz in der Projektansicht
Quelle: `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Entwicklungsschritt 16; verbindlicher Nutzerauftrag vom 2026-12-26.

## Fachliche Zusammenfassung

Die projektbezogene Audit-Einsicht der smarten Orchestrierung wird aus der dauerhaft sichtbaren `ProjectDetailView` entfernt und stattdessen über das bereits vorhandene Ribbon-Menü geöffnet. Der Menüaufruf öffnet eine eigene Dialogfläche mit der bisherigen filterbaren Audit-Liste. Datenquelle, fachliche Audit-Datenerfassung, Filterbarkeit sowie die übersetzten Werkzeug- und Ergebnisnamen bleiben unverändert; ausschließlich die Präsentation wird verlagert.

## Gewünschte Wirkung

1. `ProjectDetailView.xaml` enthält keine dauerhaft präsente Audit-Liste und kein Audit-Filterfeld mehr. Nach der Entfernung bleibt kein toter Bereich, Leerraum oder abgeschnittenes Restlayout zurück.
2. Das vorhandene Ribbon der Projektansicht enthält einen Audit-Aufruf. Es wird keine neue Menü-Infrastruktur eingeführt.
3. Der Audit-Aufruf öffnet eine eigene Dialog- oder Ansichtsfläche mit der vollständigen filterbaren Audit-Einsicht.
4. Die menüaufgerufene Einsicht zeigt weiterhin alle technisch relevanten Einträge, mindestens:
   - Absenderprüfungs-Ablehnungen,
   - Werkzeug-/Ergebniseinträge,
   - automatische Permission-Entscheidungen unbeaufsichtigter Sessions.
5. Die überlebenden Projektansichts-Elemente — Status, Pause, projektbezogener Prompt-Editor, Zwischenprompt-Verlauf und Projektchat — bleiben funktional und verständlich angeordnet.
6. Das Layout lässt den parallelen Schritt-15-Warteschlangenbereich oberhalb des Eingabefelds später unbeschadet integrierbar; chirurgische XAML-Änderung zur Konfliktminimierung.
7. Alle neuen und überlebenden statischen Texte der Audit-Aufruf-/Dialogfläche sind in `UiStrings.resx` (de) und `UiStrings.en.resx` (en) lokalisiert. Timeline-spezifische Lokalisierungsnacharbeit wird nicht fortgeführt.
8. Die Dialog- und Ribbon-Integration folgt als umschließendes Oberflächenelement dem abgenommenen Stitch-Redesign-System aus Schritt 10. Die Aufgaben-Chat-Designreferenz gilt hier nicht, weil die Audit-Einsicht keine Chat-Oberfläche ist.

## Betroffene Klassen und Komponenten

Voraussichtlich betroffen bzw. neu:

- `src/Softwareschmiede.App/Views/ProjectDetailView.xaml` — Entfernung des Inline-Auditblocks; Einfügen des Ribbon-Aufrufs.
- `src/Softwareschmiede.App/Views/ProjectDetailView.xaml.cs` — Entfernen oder Verlegen des audit-spezifischen Scroll-Handlers.
- neue `ProjectOrchestrationAuditDialog.xaml/.xaml.cs` — eigenständige Dialogfläche mit Liste, Filter, Refresh und Schließen.
- neue `ProjectOrchestrationAuditDialogViewModel.cs` — lädt und filtert die vorhandene Audit-Datenquelle.
- `src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs` — Ribbon-Command; Entkopplung der Audit-Daten aus dem dauerhaften Projektansichts-Refresh.
- `src/Softwareschmiede.App/Services/IDialogService.cs` und `WpfDialogService.cs` — Anzeige des Dialogs im etablierten MVVM-Muster.
- `src/Softwareschmiede.App/Localization/UiStrings.resx` und `.en.resx` — neue/fehlende Oberflächentexte.
- `src/Softwareschmiede.Tests/E2E/E2E_ProjectOrchestration.cs` — konsolidierte Anpassung des bestehenden FlaUI-E2E auf den Menüpfad, ohne Zerlegung in viele Einzeltests.
- ergänzende Unit-Tests für das neue Dialog-ViewModel bzw. Lokalisierung.

## Implementierungsansatz

- Vorhandene Ribbon-Gruppen wiederverwenden; kein neues Menüsystem.
- Die Audit-Dialogfläche bindet dieselbe Fachdatenquelle `ProjectOrchestrationInsightService.ListAuditAsync` und dasselbe Anzeigemapping `OrchestrationAuditDisplayItem.FromDomain`.
- Filtertext wirkt weiterhin ohne separate Anwenden-Schaltfläche; ein Refresh aktualisiert die Daten explizit.
- Die Inline-Datenpflege für die Audit-Liste wird aus dem dauerhaften 2-Sekunden-Refresh der Projektansicht entfernt, damit die Präsentation tatsächlich entkoppelt ist. Der Dialog lädt seine Daten eigenständig beim Öffnen/Filtern/Aktualisieren.
- Der bisherige ListEndAutoScroller bleibt fachlich erhalten und wird in die Dialogfläche verlegt.
- FlaUI-E2E prüft im selben konsolidierten Test weiterhin alle bisherigen Aspekte; zusätzlich wird geprüft, dass keine Inline-Audit-Liste mehr existiert und der Dialog über das Ribbon geöffnet wird.

## Konfiguration

Keine neue Konfiguration. Der Audit-Aufruf ist ein fester Bestandteil des Projektfenster-Ribbons. Fachlich relevante Audit-Einträge existieren nur im Kontext der smarten Orchestrierung; die Dialogfläche bleibt dennoch eine reine Lesefläche und verändert keine Verarbeitung.

## Offene Fragen

Keine. Platzierung des Ribbon-Buttons, Modalität der Dialogfläche und konkrete visuelle Ausgestaltung werden innerhalb des bestehenden Stitch-Redesign-Systems entschieden; der verbindliche Auftrag verlangt keine Rückfrage.
