# Aufgabenliste – Anforderungsbearbeitung

Branch: `projekt-ereignisverarbeitung-schritt-7-batching`

Hinweis: Die unabhängigen Review-Schritte orchestriert der Hauptagent selbst. Dieser Lifecycle-Teilauftrag erstellt daher nur `requirement.md`, `inventory.md`, `plan.md` und `plan-check.md` als Review-nahe Vorplanungsartefakte und löscht das Feature-Verzeichnis nicht.

| Status | Schritt | Beschreibung | Artefakt |
|--------|---------|--------------|----------|
| [x] | 1 | Branch-Name ermitteln | – |
| [x] | 2 | Verzeichnisstruktur vorbereiten | `docs/features/projekt-ereignisverarbeitung-schritt-7-batching/` |
| [x] | – | Einstiegspunkt ermitteln | – |
| [x] | 3 | Anforderung übersetzen | `requirement.md` |
| [x] | 4 | Bestandsaufnahme | `inventory.md`, `inventory/` |
| [x] | 5 | Umsetzungsplanung | `plan.md` |
| [x] | 5a | Offene Punkte prüfen und ggf. Planung wiederholen | `plan.md` |
| [x] | 5b | Plan gegen Anforderung und Testbedarf prüfen | `plan-check.md` |
| [x] | 5c | Planungscommit | `a71b8227` |
| [x] | 6 | Implementierung | `218ea462` |
| [ ] | 7 | Plan-Review (Hauptagent) | extern orchestriert |
| [ ] | 8 | Usability-Review (Hauptagent; keine UI-Änderung erwartet) | extern orchestriert |
| [ ] | 9 | Code-Review (Hauptagent) | extern orchestriert |
| [ ] | 9b | Lizenzprüfung der Abhängigkeiten (Hauptagent; keine neue Abhängigkeit) | extern orchestriert |
| [x] | 10 | Tests ausführen | `docs/projects/projekt-ereignisverarbeitung/schritt-7-nachweis/test-results.md` |
| [x] | – | Iteration oder Abschluss entscheiden | Implementierungs-/Testnachweis abgeschlossen; fachliche Abschlussentscheidung nach externen Reviews |
| [ ] | 11 | Folgeaufgaben dokumentieren (nur bei Schleifenabbruch) | nicht erforderlich — kein Schleifenabbruch |
| [x] | 12 | Dokumentation erstellen | `docs/help/`, Projektnachweis |
| [x] | 12b | README aktualisieren (nur falls einschlägig) | nicht einschlägig — keine neue Einsteiger-/Setup-Funktion |
| [x] | 12c | Release Notes aktualisieren | `docs/RELEASE_NOTES.md` |
| [ ] | – | Feature-Verzeichnis löschen | entfällt in diesem Teilauftrag ausdrücklich |
| [x] | – | Commit durchführen | Implementierungs- und Dokumentations-/Nachweiscommits erstellt; kein Push/Merge |
