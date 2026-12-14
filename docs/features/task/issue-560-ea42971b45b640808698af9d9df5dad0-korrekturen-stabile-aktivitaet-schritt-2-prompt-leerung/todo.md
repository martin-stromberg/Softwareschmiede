# Aufgabenliste – Anforderungsbearbeitung

Branch: `task/issue-560-ea42971b45b640808698af9d9df5dad0-korrekturen-stabile-aktivitaet-schritt-2-prompt-leerung`

Hinweis: Diese Umgebung kann technisch keine Unteragenten starten (der ausführende Agent ist selbst ein Subagent ohne Unteragenten-Werkzeug). Alle Schritte werden daher vom Orchestrationsagenten selbst ausgeführt (dokumentierte Abweichung gemäß lifecycle.md).

| Status | Schritt | Beschreibung | Artefakt |
|--------|---------|--------------|----------|
| [x] | 1 | Branch-Name ermitteln | – |
| [x] | 2 | Verzeichnisstruktur vorbereiten | `docs/features/{branchname}/` |
| [x] | – | Einstiegspunkt ermitteln | – |
| [ ] | 3 | Anforderung übersetzen | `requirement.md` |
| [ ] | 4 | Bestandsaufnahme | `inventory.md`, `inventory/` |
| [ ] | 5 | Umsetzungsplanung | `plan.md` |
| [ ] | 5a | Offene Punkte prüfen und ggf. Planung wiederholen | `plan.md` (aktualisiert) |
| [ ] | 5b | Plan gegen Anforderung und Testbedarf prüfen | `plan-check.md` |
| [ ] | 5c | Planungscommit | – |
| [ ] | 6 | Implementierung | Codeänderungen |
| [ ] | 7 | Plan-Review (bedingt) | `review.md` |
| [ ] | 8 | Usability-Review (bei UI-Änderungen) | `review-usability.md` |
| [ ] | 9 | Code-Review | `review-code.md` |
| [ ] | 9b | Lizenzprüfung der Abhängigkeiten | `license-check.md` |
| [ ] | 10 | Tests ausführen inkl. Sichtprüfung der Abnahme-Screenshots | `test-results.md` |
| [ ] | – | Iteration oder Abschluss entscheiden | – |
| [ ] | 11 | Folgeaufgaben dokumentieren (bei Schleifenabbruch) | `continue.md` |
| [ ] | 12 | Dokumentation erstellen | `docs/help/` |
| [ ] | 12b | README aktualisieren | `README.md` |
| [ ] | 12c | Release Notes aktualisieren | `docs/RELEASE_NOTES.md` |
| [ ] | – | Feature-Verzeichnis löschen | – |
| [ ] | – | Commit durchführen | – |
