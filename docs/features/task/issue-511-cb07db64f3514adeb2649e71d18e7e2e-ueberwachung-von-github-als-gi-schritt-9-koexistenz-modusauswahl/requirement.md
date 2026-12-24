# Übersetzte Kundenanforderung – Schritt 9: Koexistenz, Deduplizierung und Modusauswahl (Ablösung des Inbox-Abrufs)

Quelle: `docs/projects/task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi/project-plan.md`, Abschnitt „Schritt 9" — unverändert übernommen.

## Beschreibung (verbindlich, Originaltext)

Der neue GitHub-App-Weg und der bestehende Plugin-/Inbox-Abruf können für dasselbe fachliche Ereignis beide eine Beobachtung liefern. In diesem Schritt wird die Koexistenz abschließend geregelt — die Entscheidung des Anwenders ist verbindlich: Die Deduplizierung erfolgt über den Ereigniskern; während der Koexistenz ist der Kern die Führungsinstanz, d. h. die jeweils zuerst eintreffende Beobachtung (gleich welchen Eingangswegs) gewinnt, die zweite wird dank konsistenter Ereignisidentifikation dedupliziert — es gibt keinen fachlich „führenden" Eingangsweg. Voraussetzung dafür ist, dass die eindeutige Ereignisidentifikation über beide Eingangswege hinweg konsistent vergeben wird (Grundlage wurde in Schritt 5 gelegt, hier wird der Nachweis end-to-end erbracht und etwaige Restlücken geschlossen). Zusätzlich wird die Modusauswahl umgesetzt: In den Einstellungen der Softwareschmiede gibt es eine Auswahl zwischen dem neuen GitHub-App-Weg und dem bisherigen Inbox-Abruf; die Modusauswahl schaltet den Inbox-Abruf als Beobachtungsquelle ab, sobald die App-Einrichtung bestätigt ist — als Bestätigung dient der Status-Endpunkt aus Schritt 1 (vollständige Anbindungsdaten, abrufbar wie in Schritt 2 etabliert), damit der alte Weg nicht abgeschaltet wird, bevor der neue tatsächlich tragen kann. Ziel ist die Ablösung der alten Inbox-Abrufe. Die bestehende Keyword-basierte Auslösung ist explizites Nicht-Ziel und bleibt unberührt; abgelöst wird ausschließlich der Inbox-/Erwähnungs-Abruf als Beobachtungsquelle. Nach diesem Schritt gilt das Endbild des Issues: Repositories melden ihre Ereignisse über die GitHub App an den StatusServer, und die Softwareschmiede verarbeitet sie ereignisbasiert — als Vorbereitung des gemeinsamen Endzustands mit Issue #495 („alle Repositories melden ihre Ereignisse").

## Akzeptanzkriterien (verbindlich, Originaltext)

1. Dasselbe fachliche Ereignis, das über den GitHub-App-Weg und über den Inbox-/Pull-Weg beobachtet wird, führt zu genau einer Bearbeitung (konsistente Ereignisidentifikation über beide Eingangswege, nachweisbar im Test).
2. In den Einstellungen der Softwareschmiede existiert eine Modusauswahl (neuer GitHub-App-Weg vs. bisheriger Inbox-Abruf); die Auswahl ist persistent und wirkt auf die aktiven Beobachtungswege.
3. Der Inbox-Abruf wird im neuen Modus nur abgeschaltet, wenn die App-Einrichtung bestätigt ist (vollständige Anbindungsdaten laut Status-Endpunkt); andernfalls bleibt er aktiv bzw. der Anwender wird auf die fehlende Einrichtung hingewiesen.
4. Im neuen Modus gehen keine Ereignisse verloren.
5. Die Keyword-basierte Auslösung funktioniert in beiden Modi unverändert.
6. Die Übergangs-/Führungsregel (Ereigniskern-Dedup, „zuerst gewinnt") ist dokumentiert.

## Verbindliche Nutzerentscheidungen (aus dem Projekt-Kontext)

- Übergang: Der Ereigniskern ist die Führungsinstanz — Dedup über konsistente Ereignisidentifikation („zuerst gewinnt"), kein fachlich führender Eingangsweg während der Koexistenz.
- Die Modusauswahl schaltet den Inbox-Abruf als Quelle ab, sobald die App-Einrichtung für die betroffenen Repositories bestätigt eingerichtet ist (Einrichtungsbestätigung über den Status-Endpunkt aus Schritt 1/2).

## Bekanntes Restrisiko aus früheren Abnahmen (zu bewerten)

- Ungetestet, ob GitHub Zeilenenden in Webhook-Payload vs. GraphQL-/REST-Body bytegleich ausliefert. Zu prüfen, ob die Schlüsselbildung normalisieren sollte; wenn beide Wege denselben Text durch dieselbe Hash-Funktion laufen lassen, ist ggf. keine Normalisierung nötig — die Entscheidung ist zu dokumentieren.
