# Aufgabenliste – Anforderungsbearbeitung

Branch: `task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki-schritt-5-interner-mcp-server`

Hinweis: Dieser Lauf wird innerhalb eines bereits gestarteten Lifecycle-Subagenten ausgeführt; die Umgebung stellt hier keine weiteren frischen Subagenten zur Verfügung. Die inhaltlichen Schritte werden daher im selben Agenten strikt nacheinander ausgeführt (dokumentierte Abweichung vom Orchestrierungsideal).

| Status | Schritt | Beschreibung | Artefakt |
|--------|---------|--------------|----------|
| [x] | 1 | Branch-Name ermitteln | – |
| [x] | 2 | Verzeichnisstruktur vorbereiten | Feature-Verzeichnis |
| [x] | – | Einstiegspunkt ermitteln | Schritt 3 |
| [x] | 3 | Anforderung übersetzen | `requirement.md` |
| [x] | 4 | Bestandsaufnahme | `inventory.md`, `inventory/` |
| [x] | 5 | Umsetzungsplanung | `plan.md` |
| [x] | 5a | Offene Punkte prüfen | `plan.md` |
| [x] | 5b | Plan gegen Anforderung und Testbedarf prüfen | `plan-check.md` |
| [x] | 5c | Planungscommit | – |
| [x] | 6 | Implementierung | Codeänderungen |
| [x] | 7 | Plan-Review | `review.md` |
| [x] | 8 | Usability-Review (Nicht-anwendbar-Begründung) | `review-usability.md` |
| [x] | 9 | Code-Review | `review-code.md` |
| [x] | 9b | Lizenzprüfung der Abhängigkeiten | `license-check.md` |
| [x] | 10 | Tests ausführen | `test-results.md` |
| [x] | – | Iteration oder Abschluss entscheiden — Abschluss mit dokumentierten Einschränkungen (keine Akzeptanzentscheidung durch den Agenten) | `review.md` |
| [x] | 12 | Dokumentation — nicht erforderlich: rein interne maschinelle Schnittstelle ohne Anwenderoberfläche | – |
| [x] | 12b | README — nicht erforderlich (kein anwendersichtbares Feature) | – |
| [x] | 12c | Release Notes — nicht erforderlich (interner Teilschritt, siehe Schritt 4-Präzedenz) | – |
| [ ] | – | Feature-Verzeichnis löschen — obliegt der Akzeptanzentscheidung (Parent) | – |
| [x] | – | Commit durchführen | – |
