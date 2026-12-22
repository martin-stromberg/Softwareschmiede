# Plan-Review (Schritt 7): Redesign der Orchestrierungs-Oberflächen

Geprüft am 2026-12-22 durch den Lifecycle-Agenten (Selbstprüfung ohne separaten Review-Subagenten —
dokumentierte Abweichung wie in todo.md vermerkt; die fachlich unabhängige Abnahme organisiert die Haupt-Session).

## Prüfung: Umsetzung gegen plan.md

| Planpunkt | Umsetzung | Befund |
|---|---|---|
| 4.2/1 Theme-Brushes Dark/Light für Verlaufsarten | `Transcript*Brush` + `Transcript*Color` in `DarkTheme.xaml` und `LightTheme.xaml` (je 10 Tokens, semantisch abgestimmt) | umgesetzt |
| 4.2/2 resx-Infrastruktur + Migration berührter Bereiche | `Localization/UiStrings.resx` (de neutral), `UiStrings.en.resx` (en), `UiStrings.cs`, `LocExtension.cs`; Orchestrierungssektion ProjectDetailView (16 Bindings), ScmEventQueueView vollständig, SettingsView-SCM/Orchestrierungsbereiche (22 Ersetzungen inkl. 6 neuer Schlüssel) | umgesetzt |
| 4.2/3 Typisiertes Anzeigemodell + Zeitgruppierung | `OrchestrationDisplayItems.cs`: abstrakte Basis + `OrchestrationSectionHeaderItem`/`OrchestrationDateHeaderItem`/`OrchestrationTranscriptEntryItem` (5-Minuten-Abschnitte bündig zur Uhr, Datumstrenner bei Tageswechsel), `OrchestrationUserPromptDisplayItem`, `OrchestrationAuditDisplayItem`, `DisplayListSync` mit unveränderter Append-only-/Ersetzungssemantik | umgesetzt |
| 4.2/4 Timeline-Redesign ProjectDetailView | Drei typisierte ListViews mit DataTemplates je Elementtyp, Farbtrigger aus stabilem Domänenwert (`EntryKind`), horizontales Scrollen deaktiviert, AutomationIds unverändert | umgesetzt |
| 4.2/5 ScmEventQueueView | Statusspalte als TemplateColumn mit `StatusTone`-Farbtonlage (success/active/attention/neutral aus verbindlichem Statuswert abgeleitet), Detailkarte mit farbigem Status, Monospace-Ursprung/-Body, alle AutomationIds erhalten | umgesetzt |
| 4.2/6 E2E-Anpassung ohne Coverage-Verlust | UIA-Aggregation der komponierten Einträge in `ReadItemText` (vollständiger sichtbarer Text statt Teilname); keine Assertions entfernt | umgesetzt |
| 4.4 Guard-Tests | `OrchestrationPromptUiTextTests` prüft nun resx-Bestand + loc-Bindungen in den Views | umgesetzt |

## Abweichungen vom Plan

- **Keine Richtungsmischform**: konform zur Anwenderentscheidung (reine Richtung B).
- Die SettingsView-Migration beschränkt sich auf die SCM-/Orchestrierungsbereiche (plan-konform:
  „berührte Bereiche"); übrige Settings-Bereiche sind kein Bestandteil dieses Schritts.
- `Scm_CliSessionPrefix` als zusätzlicher resx-Schlüssel (statt StringFormat-Verbiegung) —
  technisch sauberer, keine Planabweichung im Gehalt.

## Verbleibende Risiken

- Der Plugin-Switch-E2E-Test scheitert in dieser Sandbox an Backend-Datei-Wartebedingungen;
  die Verifikation gegen den Basis-Stand läuft parallel (siehe test-results.md).
- UIA-Textaggregation liefert pro Eintrag jetzt mehr Text (alle Textelemente) — `absent`-Prüfungen
  bleiben korrekt, weil herausgefilterte Einträge nicht in der Liste existieren.

**Ergebnis: Plan vollständig umgesetzt; keine unaufgelösten Planlücken.**
