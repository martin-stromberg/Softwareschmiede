# Aufgabenliste – Anforderungsbearbeitung

Branch: `projekt-ereignisverarbeitung-schritt-10-ui-redesign`

Hinweis: Diese Bearbeitung wurde vom Lifecycle-Agenten ohne Subagenten ausgeführt (Umgebungsbeschränkung, dokumentierte Abweichung). Umfang des Auftrags: Lifecycle **bis zur Planung**, dann Gate/Eskalation an den Anwender.

| Status | Schritt | Beschreibung | Artefakt |
|--------|---------|--------------|----------|
| [x] | 1 | Branch-Name ermitteln | – |
| [x] | 2 | Verzeichnisstruktur vorbereiten | `docs/features/projekt-ereignisverarbeitung-schritt-10-ui-redesign/` |
| [x] | – | Einstiegspunkt ermitteln | – |
| [x] | 3 | Anforderung übersetzen | `requirement.md` |
| [x] | 4 | Bestandsaufnahme | `inventory.md` |
| [x] | 5 | Umsetzungsplanung inkl. Stitch-Entwürfe (Phase 1) | `plan.md`, `design/` |
| [x] | 5a | Offene Punkte beim Anwender geklärt: **Richtung B (Timeline), Scope, resx-Vollumfang und Zeitdarstellung am 2026-12-22 vom Anwender über die Haupt-Session abgenommen** | `plan.md` Abschnitt 3 |
| [x] | 5b | Plan gegen Anforderung und Testbedarf prüfen | `plan-check.md` |
| [x] | 5c | Planungscommit | – |
| [x] | 6 | Implementierung (nach Nutzerabnahme vom 2026-12-22) | Codeänderungen |

## Implementierungsstand

**Design-Abnahme:** Der Anwender hat die **Richtung B (Timeline-orientiert, flach, zeitgruppiert)**
sowie Scope, resx-Vollumfang und Zeitdarstellung am 2026-12-22 über die Haupt-Session ausdrücklich
abgenommen — das Gate aus Akzeptanzkriterium 2 ist damit erfüllt.

Umgesetzt:
- [x] Typisiertes Anzeigemodell `OrchestrationDisplayItems.cs` (Timeline mit Zeitabschnitt-/Datumsheadern,
      typisierte Einträge für Verlauf/Zwischenprompts/Audit; `DisplayListSync` ersetzt `SyncLines`)
- [x] Lokalisierungsinfrastruktur: `Localization/UiStrings.resx` (de neutral) + `UiStrings.en.resx` (en),
      `UiStrings.cs`, `LocExtension.cs` — 85 Schlüssel
- [x] Theme-Brushes Dark/Light für Verlaufsarten (`Transcript*Brush` in beiden Theme-Dateien)
- [x] ProjectDetailView: Session-Verlauf als Timeline-Redesign (Schiene, arttypische Farbmarker,
      kompakte Kopfzeilen mit Badge+Uhrzeit statt Vollzeitstempel je Zeile, umbrechende Texte),
      Zwischenprompt- und Audit-Listen typisiert komponiert, Orchestrierungssektion auf resx umgestellt
- [x] ScmEventQueueView: Statusspalte und Detailstatus mit semantischer Farbtonlage (`StatusTone`
      aus verbindlichem Statuswert), Detailkarte, Monospace-Ursprung/-Body, vollständige resx-Überführung
- [x] SettingsView: SCM-/Orchestrierungsbereiche auf resx umgestellt (22 Bindungen inkl. 6 neuer Schlüssel)
- [x] Tests angepasst: `ProjectDetailViewModelSyncItemsTests` (9/9, Datei umbenannt), Formatierungstests,
      Guard-Tests `OrchestrationPromptUiTextTests` (prüfen resx + loc-Bindungen)
- [x] E2E-Anpassung: UIA-Volltextaggregation der komponierten Einträge in `ReadItemText` (ohne Coverage-Verlust);
      `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` grün
- [x] `dotnet format --verify-no-changes` sauber
- [x] Reviews (plan/code/usability, Selbstprüfung mit dokumentierter Abweichung), license-check (keine neuen
      Abhängigkeiten), Dokumentation (`orchestrierung-ui.md`), Release Notes
- [x] Voller Build 0 Fehler/0 Warnungen; stabile Lane: 3937+ bestanden

Befund ohne Handlungsbedarf für diesen Schritt:
- `ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E` scheitert in dieser Sandbox an der
  Backend-Datei-Wartebedingung `session/end` — nachweislich **vorbestehend und unabhängig vom
  UI-Redesign**: identisches Fehlbild auf dem Basis-Commit 265dd56e (vor allen UI-Änderungen)
  in einem separaten Worktree verifiziert. Details in `test-results.md`.

Verbleibend für die Haupt-Session:
- [ ] Sichtprüfung der laufenden Anwendung mit echten Daten in beiden Themes (Abnahme-Screenshots)

| [x] | 7 | Plan-Review | `review.md` |
| [x] | 8 | Usability-Review | `review-usability.md` |
| [x] | 9 | Code-Review | `review-code.md` |
| [x] | 9b | Lizenzprüfung der Abhängigkeiten | `license-check.md` |
| [x] | 10 | Tests ausgeführt; interaktive Sichtprüfung mit echten Daten als Restpunkt bei der Haupt-Session | `test-results.md` |
| [ ] | 11 | Folgeaufgaben dokumentieren (bei Schleifenabbruch) | `continue.md` |
| [x] | 12 | Dokumentation erstellen | `docs/help/` |
| [x] | 12b | README aktualisieren | `README.md` |
| [x] | 12c | Release Notes aktualisieren | `docs/RELEASE_NOTES.md` |
| [ ] | – | Feature-Verzeichnis löschen | – |
| [ ] | – | Commit durchführen | – |
